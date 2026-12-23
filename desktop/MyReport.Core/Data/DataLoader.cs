using System.Data;
using System.Data.Common;
using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;
using MyReport.Engine;
using MyReport.Model;
using Npgsql;

namespace MyReport.Data;

public sealed class LoadResult
{
    public List<Row> Rows { get; init; } = [];
    public List<FieldInfo> Fields { get; init; } = [];
    public string RequestUrl { get; init; } = "";
    public string? Warning { get; init; }
    public object? Root { get; init; }
}

/// <summary>The database needs a password that is not saved in the report; ask the user and set Connection.Password.</summary>
public sealed class PasswordRequiredException(DbConnectionDef connection) : Exception("The database password is needed.")
{
    public DbConnectionDef Connection { get; } = connection;
}

/// <summary>How a report's data is loaded on a server (all optional).</summary>
public sealed class DataLoadOptions
{
    /// <summary>
    /// A connection string used instead of the report's own connection (sqlserver / postgres reports). With
    /// <see cref="Provider"/> it also turns a json/odata report into a database report when it has SQL or a procedure.
    /// </summary>
    public string? ConnectionString { get; init; }
    /// <summary>"sqlserver" or "postgres": the provider of <see cref="ConnectionString"/>. Default: the report's type.</summary>
    public string? Provider { get; init; }
    /// <summary>Most rows read (0 = the data source's MaxRows).</summary>
    public int MaxRows { get; init; }
    /// <summary>Command timeout in seconds (0 = the data source's, or 60).</summary>
    public int CommandTimeout { get; init; }
    /// <summary>Lets a json data source read local files (relative to the report's folder). Default true.</summary>
    public bool AllowLocalFiles { get; init; } = true;
}

/// <summary>Loads a data source's rows: JSON, OData, web named query, SQL Server, PostgreSQL (text or stored procedure).</summary>
public static class DataLoader
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(60) };

    /// <summary>
    /// Loads rows. Parameters are applied first ({@Name} in URLs; @Name bound in SQL).
    /// <paramref name="baseDirectory"/> resolves relative JSON file paths (the report file's folder).
    /// </summary>
    public static Task<LoadResult> LoadAsync(ReportDefinition report, IReadOnlyDictionary<string, object?> ps, string? baseDirectory = null, CancellationToken ct = default) =>
        LoadAsync(report, ps, baseDirectory, null, ct);

    /// <summary>Loads rows with server <paramref name="options"/> (connection string override, row cap…).</summary>
    public static async Task<LoadResult> LoadAsync(ReportDefinition report, IReadOnlyDictionary<string, object?> ps, string? baseDirectory, DataLoadOptions? options, CancellationToken ct = default)
    {
        var ds = Parameters.Apply(report.DataSource, ps);
        if (options != null)
        {
            if (options.Provider is "sqlserver" or "postgres" && (ds.IsDatabase || !string.IsNullOrWhiteSpace(ds.Sql) || !string.IsNullOrWhiteSpace(ds.Procedure)))
                ds.Type = options.Provider;
            if (options.MaxRows > 0) ds.MaxRows = ds.MaxRows > 0 ? Math.Min(ds.MaxRows, options.MaxRows) : options.MaxRows;
            if (options.CommandTimeout > 0) ds.CommandTimeout = options.CommandTimeout;
            if (!options.AllowLocalFiles && ds.Type == "json" && ds.Inline.Trim() == "" && ds.Url.Trim() != "" && Parameters.LooksLikeFile(ds.Url))
                throw new UnauthorizedAccessException("This report reads a local file, which the server does not allow.");
        }
        return ds.Type switch
        {
            "sqlserver" or "postgres" => await LoadDatabaseAsync(ds, report.Parameters ?? [], ps, options?.ConnectionString, ct),
            "sql" => await LoadNamedQueryAsync(ds, ct),
            "odata" => await LoadODataAsync(ds, ct),
            _ => await LoadJsonAsync(ds, baseDirectory, ct),
        };
    }

    // ── JSON ────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>A JSON value as plain .NET values: Row (case-insensitive keys), List, string, double, bool, null.</summary>
    public static object? FromJson(JsonElement e) => e.ValueKind switch
    {
        JsonValueKind.Object => e.EnumerateObject().Aggregate(new Row(StringComparer.OrdinalIgnoreCase), (d, p) => { d[p.Name] = FromJson(p.Value); return d; }),
        JsonValueKind.Array => e.EnumerateArray().Select(FromJson).ToList(),
        JsonValueKind.String => e.GetString(),
        JsonValueKind.Number => e.GetDouble(),
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        _ => null,
    };

    public static object? ParseJson(string text)
    {
        using var doc = JsonDocument.Parse(text, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
        return FromJson(doc.RootElement);
    }

    public static Dictionary<string, string> ParseHeaders(string text)
    {
        var o = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in (text ?? "").Split('\n'))
        {
            var i = line.IndexOf(':');
            if (i > 0) o[line[..i].Trim()] = line[(i + 1)..].Trim();
        }
        return o;
    }

    private static HttpRequestMessage Request(HttpMethod method, string url, string headers)
    {
        var req = new HttpRequestMessage(method, url);
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        foreach (var (k, v) in ParseHeaders(headers))
            if (!req.Headers.TryAddWithoutValidation(k, v)) req.Content?.Headers.TryAddWithoutValidation(k, v);
        return req;
    }

    private static async Task<string> ErrorText(HttpResponseMessage res, string url)
    {
        var reason = "";
        try
        {
            var body = await res.Content.ReadAsStringAsync();
            try
            {
                using var doc = JsonDocument.Parse(body);
                var r = doc.RootElement;
                reason = r.TryGetProperty("detail", out var d) ? d.ToString() : r.TryGetProperty("title", out var t) ? t.ToString() : "";
            }
            catch { reason = body.Length > 300 ? body[..300] : body; }
        }
        catch { /* no body */ }
        return $"HTTP {(int)res.StatusCode} {res.ReasonPhrase}{(reason != "" ? ": " + reason : "")} — {url}";
    }

    private static async Task<object?> FetchJsonAsync(string url, string headers, CancellationToken ct)
    {
        using var req = Request(HttpMethod.Get, url, headers);
        using var res = await Http.SendAsync(req, ct);
        if (!res.IsSuccessStatusCode) throw new InvalidOperationException(await ErrorText(res, url));
        var text = await res.Content.ReadAsStringAsync(ct);
        try { return ParseJson(text); }
        catch (JsonException) { throw new InvalidDataException($"Response is not valid JSON — {url}"); }
    }

    public static string ResolvePath(string path, string? baseDirectory)
    {
        if (path.StartsWith("file:", StringComparison.OrdinalIgnoreCase)) path = new Uri(path).LocalPath;
        return Path.IsPathRooted(path) || baseDirectory == null ? path : Path.GetFullPath(Path.Combine(baseDirectory, path));
    }

    private static async Task<LoadResult> LoadJsonAsync(DataSourceDef ds, string? baseDirectory, CancellationToken ct)
    {
        object? data;
        var url = ds.Url.Trim();
        if (ds.Inline.Trim() != "")
        {
            try { data = ParseJson(ds.Inline); }
            catch (JsonException e) { throw new InvalidDataException("Pasted JSON is invalid: " + e.Message); }
            url = "";
        }
        else if (url == "") return new LoadResult();
        else if (Parameters.LooksLikeFile(url))
        {
            var path = ResolvePath(url, baseDirectory);
            if (!File.Exists(path)) throw new FileNotFoundException($"JSON file not found: {path}");
            try { data = ParseJson(await File.ReadAllTextAsync(path, ct)); }
            catch (JsonException e) { throw new InvalidDataException($"{path} is not valid JSON: {e.Message}"); }
        }
        else data = await FetchJsonAsync(url, ds.Headers, ct);

        string? warning = null;
        var rows = ExtractArray(data, ds.DataPath, w => warning = w);
        return new LoadResult { Rows = rows, Fields = InferFields(rows), RequestUrl = url, Warning = warning, Root = data };
    }

    private static List<Row> AsRows(IEnumerable<object?> items) =>
        items.Select(x => x as Row ?? new Row(StringComparer.OrdinalIgnoreCase) { ["value"] = x }).ToList();

    public static List<Row> ExtractArray(object? data, string path, Action<string>? onWarn = null)
    {
        var cur = data;
        path = (path ?? "").Trim();
        if (path != "" && !Expressions.TryGetPath(data, path, out cur))
        {
            onWarn?.Invoke($"Array path \"{path}\" not found in the response; the data was detected automatically instead.");
            cur = data;
        }
        if (cur is List<object?> list) return AsRows(list);
        if (cur is Row obj)
        {
            foreach (var key in new[] { "value", "items", "data", "results", "rows", "records" })
                if (obj.TryGetValue(key, out var v) && v is List<object?> l) return AsRows(l);
            var first = obj.Values.OfType<List<object?>>().FirstOrDefault();
            return first != null ? AsRows(first) : [obj];
        }
        if (cur == null) return [];
        throw new InvalidDataException("Data is not an array or object");
    }

    // ── OData ───────────────────────────────────────────────────────────────────────────────────────

    public static string BuildODataUrl(DataSourceDef ds)
    {
        var b = ds.Url.Trim().TrimEnd('/');
        if (ds.EntitySet.Trim() != "") b += "/" + ds.EntitySet.Trim();
        var q = new List<string>();
        void Add(string k, string v) { if (v.Trim() != "") q.Add($"{k}={Uri.EscapeDataString(v.Trim())}"); }
        Add("$select", ds.Select);
        Add("$filter", ds.Filter);
        Add("$orderby", ds.Orderby);
        Add("$expand", ds.Expand);
        if (ds.Top is > 0) q.Add($"$top={ds.Top}");
        return q.Count > 0 ? b + (b.Contains('?') ? "&" : "?") + string.Join("&", q) : b;
    }

    private static async Task<LoadResult> LoadODataAsync(DataSourceDef ds, CancellationToken ct)
    {
        var requestUrl = BuildODataUrl(ds);
        var rows = new List<Row>();
        object? root = null;
        var next = requestUrl;
        var max = ds.MaxRows > 0 ? ds.MaxRows : 100_000;
        while (next != null && rows.Count < max)
        {
            var json = await FetchJsonAsync(next, ds.Headers, ct) as Row ?? throw new InvalidDataException("Not an OData response — " + next);
            root ??= json;
            var d = json.GetValueOrDefault("d");
            IEnumerable<object?> page = json.GetValueOrDefault("value") as List<object?>
                ?? (d as Row)?.GetValueOrDefault("results") as List<object?>
                ?? d as List<object?>
                ?? (d is Row one ? [one] : []);
            rows.AddRange(AsRows(page));
            var link = json.GetValueOrDefault("@odata.nextLink") as string ?? json.GetValueOrDefault("odata.nextLink") as string ?? (d as Row)?.GetValueOrDefault("__next") as string;
            next = link != null && ds.Top is not > 0 ? new Uri(new Uri(next), link).ToString() : null;
        }
        var cut = rows.Count > max || (rows.Count == max && next != null);
        if (rows.Count > max) rows = rows.GetRange(0, max);
        return new LoadResult { Rows = rows, Fields = InferFields(rows), RequestUrl = requestUrl, Root = root, Warning = cut ? CapWarning(max) : null };
    }

    /// <summary>Entity sets of an OData service (service document), for the data source dialog.</summary>
    public static async Task<List<string>> ListEntitySetsAsync(string serviceUrl, string headers, CancellationToken ct = default)
    {
        var url = Regex.Replace(serviceUrl.Trim(), @"/\$metadata/?$", "", RegexOptions.IgnoreCase);
        var json = await FetchJsonAsync(url, headers, ct) as Row;
        if (json?.GetValueOrDefault("value") is List<object?> v4)
            return v4.OfType<Row>().Where(x => x.GetValueOrDefault("kind") is null or "EntitySet").Select(x => Expressions.Str(x.GetValueOrDefault("url") ?? x.GetValueOrDefault("name"))).ToList();
        if ((json?.GetValueOrDefault("d") as Row)?.GetValueOrDefault("EntitySets") is List<object?> v2) return v2.Select(Expressions.Str).ToList();
        return [];
    }

    // ── web named query (POST {query, parameters}) ──────────────────────────────────────────────────

    public static Dictionary<string, string> ParseQueryParams(string text)
    {
        var o = new Dictionary<string, string>();
        foreach (var line in (text ?? "").Split('\n'))
        {
            var m = Regex.Match(line, @"^\s*@?([A-Za-z_]\w*)\s*[=:]\s*(.*?)\s*$");
            if (m.Success) o[m.Groups[1].Value] = m.Groups[2].Value;
        }
        return o;
    }

    private static async Task<LoadResult> LoadNamedQueryAsync(DataSourceDef ds, CancellationToken ct)
    {
        var url = ds.Url.Trim();
        using var req = Request(HttpMethod.Post, url, ds.Headers);
        req.Content = new StringContent(JsonSerializer.Serialize(new { query = ds.Query?.Trim() ?? "", parameters = ParseQueryParams(ds.QueryParams ?? "") }), Encoding.UTF8, "application/json");
        using var res = await Http.SendAsync(req, ct);
        if (!res.IsSuccessStatusCode) throw new InvalidOperationException(await ErrorText(res, url));
        var json = ParseJson(await res.Content.ReadAsStringAsync(ct));
        var list = json as List<object?> ?? (json as Row)?.GetValueOrDefault("rows") as List<object?> ?? (json as Row)?.GetValueOrDefault("value") as List<object?>
            ?? throw new InvalidDataException($"The endpoint did not return rows — {url}");
        var rows = AsRows(list);
        return new LoadResult { Rows = rows, Fields = InferFields(rows), RequestUrl = url, Root = rows };
    }

    // ── SQL Server / PostgreSQL ─────────────────────────────────────────────────────────────────────

    public static string ConnectionString(string type, DbConnectionDef c)
    {
        if (!c.IntegratedSecurity && c.UserName != "" && c.Password == "") throw new PasswordRequiredException(c);
        string cs;
        if (type == "postgres")
        {
            var b = new NpgsqlConnectionStringBuilder
            {
                Host = c.Server == "" ? "localhost" : c.Server, Port = c.Port ?? 5432, Database = c.Database,
                Timeout = 15, ApplicationName = "MyReport Designer",
            };
            if (!c.IntegratedSecurity) { b.Username = c.UserName; b.Password = c.Password; }
            if (c.Encrypt) b.SslMode = SslMode.Require;
            cs = b.ConnectionString;
        }
        else
        {
            var b = new SqlConnectionStringBuilder
            {
                DataSource = SqlServerAddress(c.Server, c.Port),
                InitialCatalog = c.Database, IntegratedSecurity = c.IntegratedSecurity, TrustServerCertificate = c.TrustServerCertificate,
                Encrypt = c.Encrypt, ConnectTimeout = 15, ApplicationName = "MyReport Designer",
            };
            if (!c.IntegratedSecurity) { b.UserID = c.UserName; b.Password = c.Password; }
            cs = b.ConnectionString;
        }
        return c.Options.Trim() == "" ? cs : cs + ";" + c.Options.Trim().Trim(';');
    }

    /// <summary>
    /// server[,port]. A port wins over an instance name (SERVER\SQL2022,1433 is whatever listens on 1433, usually the
    /// default instance), so 1433 with an instance name is dropped: that is the default port, not a choice, and the
    /// SQL Browser finds the instance's own port.
    /// </summary>
    public static string SqlServerAddress(string server, int? port)
    {
        var s = server.Trim() == "" ? "." : server.Trim();
        if (s.Contains(',')) return s;                 // the port is already in the server box
        if (port is not > 0 || (port == 1433 && s.Contains('\\'))) return s;
        return s + "," + port;
    }

    public static DbConnection OpenConnection(string type, DbConnectionDef c, string? database = null)
    {
        var copy = ReportJson.Clone(c);
        copy.Password = c.Password;
        if (database != null) copy.Database = database;
        DbConnection conn = type == "postgres" ? new NpgsqlConnection(ConnectionString(type, copy)) : new SqlConnection(ConnectionString(type, copy));
        return conn;
    }

    private static readonly Regex SqlParam = new(@"(?<![@\w])@([A-Za-z_]\w*)", RegexOptions.Compiled);

    /// <summary>@Name placeholders in SQL, skipping strings and comments.</summary>
    public static HashSet<string> SqlParameterNames(string sql)
    {
        var stripped = Regex.Replace(sql, @"'([^']|'')*'|--[^\n]*|/\*.*?\*/", " ", RegexOptions.Singleline);
        return SqlParam.Matches(stripped).Select(m => m.Groups[1].Value).ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    private static object ParamValue(ReportParameter? p, object? v)
    {
        if (v == null || v is "") return DBNull.Value;
        if (p?.Type == "date" && Expressions.ToDate(v) is { } d) return d;
        if (p?.Type == "number" || Expressions.IsNumeric(v)) return Convert.ToDecimal(Expressions.ToNumber(v), CultureInfo.InvariantCulture);
        if (v is bool b) return b;
        return Expressions.Str(v);
    }

    /// <summary>A .NET value from a data reader as a report value.</summary>
    public static object? Normalize(object? v) => v switch
    {
        null or DBNull => null,
        string or bool or DateTime => v,
        double d => d,
        decimal or float or int or long or short or byte or uint or ulong or ushort or sbyte => Convert.ToDouble(v, CultureInfo.InvariantCulture),
        DateTimeOffset o => o.LocalDateTime,
        DateOnly d => d.ToDateTime(TimeOnly.MinValue),
        TimeSpan t => t.ToString(),
        TimeOnly t => t.ToString(),
        Guid g => g.ToString(),
        byte[] bytes => Images.ToDataUrl(bytes), // pictures in varbinary / image / bytea, typed from their first bytes
        _ => v.ToString(),
    };

    /// <summary>Opens a connection from a connection string (server side: options.ConnectionString).</summary>
    public static DbConnection OpenConnection(string type, string connectionString) =>
        type == "postgres" ? new NpgsqlConnection(connectionString) : new SqlConnection(connectionString);

    /// <summary>A procedure name as quoted SQL: dbo.Sales → [dbo].[Sales] or "public"."sales". Already quoted parts are kept.</summary>
    public static string QuoteProcedure(string type, string name)
    {
        var parts = Regex.Matches(name.Trim(), @"\[[^\]]+\]|""[^""]+""|[^.\s]+").Select(m => m.Value.Trim('[', ']', '"')).ToList();
        if (parts.Count == 0 || parts.Any(p => p.Length == 0)) throw new InvalidOperationException($"\"{name}\" is not a procedure name.");
        return string.Join(".", parts.Select(p => type == "postgres" ? "\"" + p.Replace("\"", "\"\"") + "\"" : "[" + p.Replace("]", "]]") + "]"));
    }

    /// <summary>
    /// The parameter names of a stored procedure (SQL Server: without @). Null when the server doesn't say (no
    /// permission to read its definition); then every report parameter is passed.
    /// </summary>
    private static async Task<List<string>?> ProcedureParametersAsync(DbConnection conn, string type, string procedure, CancellationToken ct)
    {
        try
        {
            await using var cmd = conn.CreateCommand();
            if (type == "postgres")
            {
                cmd.CommandText = """
                    SELECT p.proargnames, p.proargmodes::text[] FROM pg_proc p JOIN pg_namespace n ON n.oid = p.pronamespace
                    WHERE p.proname = @name AND (@schema IS NULL OR n.nspname = @schema) LIMIT 1
                    """;
                var parts = procedure.Split('.').Select(p => p.Trim('"')).ToArray();
                AddValue(cmd, "@name", parts[^1], true);
                AddValue(cmd, "@schema", parts.Length > 1 ? parts[^2] : null, true);
                await using var r = await cmd.ExecuteReaderAsync(ct);
                if (!await r.ReadAsync(ct)) return null;
                var names = r.IsDBNull(0) ? [] : (string[])r.GetValue(0);
                var modes = r.IsDBNull(1) ? null : (string[])r.GetValue(1);
                return names.Where((n, i) => n != "" && (modes == null || modes[i] is "i" or "b")).ToList();
            }
            cmd.CommandText = "SELECT name FROM sys.parameters WHERE object_id = OBJECT_ID(@proc) AND is_output = 0 AND name <> '' ORDER BY parameter_id";
            AddValue(cmd, "@proc", procedure);
            var list = new List<string>();
            await using (var r = await cmd.ExecuteReaderAsync(ct))
                while (await r.ReadAsync(ct)) list.Add(r.GetString(0).TrimStart('@'));
            return list.Count > 0 ? list : await ProcedureExistsAsync(conn, procedure, ct) ? list : null;
        }
        catch (DbException) { return null; }
    }

    private static async Task<bool> ProcedureExistsAsync(DbConnection conn, string procedure, CancellationToken ct)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT CASE WHEN OBJECT_ID(@proc) IS NULL THEN 0 ELSE 1 END";
        AddValue(cmd, "@proc", procedure);
        return Convert.ToInt32(await cmd.ExecuteScalarAsync(ct)) == 1;
    }

    private static void AddValue(DbCommand cmd, string name, object? value, bool text = false)
    {
        var p = cmd.CreateParameter();
        p.ParameterName = name;
        p.Value = value ?? DBNull.Value;
        if (text) p.DbType = DbType.String;
        cmd.Parameters.Add(p);
    }

    private static async Task<LoadResult> LoadDatabaseAsync(DataSourceDef ds, List<ReportParameter> defs, IReadOnlyDictionary<string, object?> ps, string? connectionString, CancellationToken ct)
    {
        if (ds.Connection == null && string.IsNullOrWhiteSpace(connectionString))
            throw new InvalidOperationException("The data source has no database connection.");
        var procedure = (ds.Procedure ?? "").Trim();
        var useProcedure = ds.IsStoredProcedure && procedure != "";
        var sql = (ds.Sql ?? "").Trim();
        if (!useProcedure && sql == "") return new LoadResult();
        await using var conn = string.IsNullOrWhiteSpace(connectionString) ? OpenConnection(ds.Type, ds.Connection!) : OpenConnection(ds.Type, connectionString);
        await conn.OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandTimeout = ds.CommandTimeout ?? 60;

        if (useProcedure)
        {
            // Report parameters go to the procedure's parameters with the same name. Parameters the report has no value for
            // are left out, so the procedure's own defaults apply.
            var names = await ProcedureParametersAsync(conn, ds.Type, procedure, ct);
            var values = new List<(string Name, object Value)>();
            foreach (var name in names ?? [.. ps.Keys])
            {
                var key = ps.Keys.FirstOrDefault(k => k.Equals(name, StringComparison.OrdinalIgnoreCase));
                if (key == null) continue;
                var def = defs.FirstOrDefault(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
                values.Add((name, ParamValue(def, ps[key])));
            }
            if (ds.Type == "postgres")
            {
                // A PostgreSQL function returning a table: SELECT * FROM fn(a => @a, …) (named notation: order doesn't matter)
                cmd.CommandText = $"SELECT * FROM {QuoteProcedure("postgres", procedure)}({string.Join(", ", values.Select(v => $"\"{v.Name}\" => @{v.Name}"))})";
            }
            else
            {
                cmd.CommandType = CommandType.StoredProcedure;
                cmd.CommandText = QuoteProcedure("sqlserver", procedure);
            }
            foreach (var (name, value) in values) AddValue(cmd, "@" + name, value);
        }
        else
        {
            cmd.CommandText = sql;
            foreach (var name in SqlParameterNames(sql))
            {
                var def = defs.FirstOrDefault(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
                if (def == null && !ps.ContainsKey(name)) continue; // e.g. a variable DECLAREd in the script
                AddValue(cmd, "@" + name, ParamValue(def, ps.GetValueOrDefault(name)));
            }
        }
        var rows = new List<Row>();
        var max = ds.MaxRows > 0 ? ds.MaxRows : 100_000;
        await using (var reader = await cmd.ExecuteReaderAsync(ct))
        {
            var names = Enumerable.Range(0, reader.FieldCount).Select(reader.GetName).ToArray();
            while (rows.Count < max && await reader.ReadAsync(ct))
            {
                var row = new Row(StringComparer.OrdinalIgnoreCase);
                for (var i = 0; i < names.Length; i++) row[names[i] == "" ? $"Column{i + 1}" : names[i]] = Normalize(reader.GetValue(i));
                rows.Add(row);
            }
            if (rows.Count == 0) // no rows: still report the columns, so the designer can list the fields
            {
                var schema = names.Select((n, i) => new FieldInfo(n, TypeOf(reader.GetFieldType(i)))).ToList();
                return new LoadResult { Rows = rows, Fields = schema, RequestUrl = Describe(ds), Root = rows };
            }
            var cut = rows.Count >= max && await reader.ReadAsync(ct); // one more row exists: the cap cut the data
            if (cut) return new LoadResult { Rows = rows, Fields = InferFields(rows), RequestUrl = Describe(ds), Root = rows, Warning = CapWarning(max) };
        }
        return new LoadResult { Rows = rows, Fields = InferFields(rows), RequestUrl = Describe(ds), Root = rows };
    }

    /// <summary>
    /// The data had more rows than the data source's Max rows. A cap of 1,000 or less is a sample (the designer reads one
    /// to design with), so it gets no warning.
    /// </summary>
    public static string? CapWarning(int max) => max <= 1000 ? null
        : $"Only the first {max:N0} rows were read: the data has more. Raise Max rows in the data source to read them all.";

    private static string Describe(DataSourceDef ds) => $"{(ds.Type == "postgres" ? "PostgreSQL" : "SQL Server")} {ds.Connection?.Server}/{ds.Connection?.Database}";

    private static string TypeOf(Type t) =>
        t == typeof(bool) ? "boolean" : t == typeof(DateTime) || t == typeof(DateTimeOffset) || t == typeof(DateOnly) ? "date"
        : t == typeof(string) || t == typeof(Guid) ? "string" : t.IsPrimitive || t == typeof(decimal) ? "number" : "string";

    // ── fields ──────────────────────────────────────────────────────────────────────────────────────

    private static string? TypeOfValue(object? v) => v switch
    {
        null => null,
        bool => "boolean",
        DateTime => "date",
        string s when Regex.IsMatch(s, @"^\d{4}-\d{2}-\d{2}([T ][\d:.]+)?(Z|[+-]\d{2}:?\d{2})?$") || s.StartsWith("/Date(") => "date",
        string => "string",
        _ when Expressions.IsNumeric(v) => "number",
        _ => "object",
    };

    /// <summary>Field names (nested objects flattened to dot paths) from a sample of rows.</summary>
    public static List<FieldInfo> InferFields(IReadOnlyList<Row> rows)
    {
        var types = new Dictionary<string, string?>();
        void Visit(Row obj, string prefix, int depth)
        {
            foreach (var (k, v) in obj)
            {
                if (k.StartsWith('@') || k.StartsWith("__")) continue;
                var name = prefix + k;
                if (v is Row nested && depth < 2) { Visit(nested, name + ".", depth + 1); continue; }
                if (v is List<object?>) continue;
                var t = TypeOfValue(v);
                if (!types.TryGetValue(name, out var existing) || (existing == null && t != null)) types[name] = t;
            }
        }
        foreach (var r in rows.Take(50)) Visit(r, "", 0);
        return types.Select(kv => new FieldInfo(kv.Key, kv.Value ?? "string")).ToList();
    }

    /// <summary>Scalar values of the whole document as root.x paths (arrays skipped).</summary>
    public static List<FieldInfo> DocumentFields(object? root)
    {
        var o = new List<FieldInfo>();
        void Visit(object? v, string prefix, int depth)
        {
            if (v is not Row obj || depth > 3) return;
            foreach (var (k, x) in obj)
            {
                if (k.StartsWith('@') || k.StartsWith("__") || x is List<object?>) continue;
                if (x is Row) Visit(x, prefix + k + ".", depth + 1);
                else o.Add(new FieldInfo(prefix + k, TypeOfValue(x) ?? "string"));
            }
        }
        Visit(root, "root.", 0);
        return o;
    }
}
