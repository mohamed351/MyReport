using System.Data.Common;
using System.Text;
using System.Text.RegularExpressions;
using MyReport.Model;

namespace MyReport.Data;

public sealed record DbTable(string Schema, string Name, bool IsView)
{
    public string Display => Schema is "" or "dbo" or "public" ? Name : $"{Schema}.{Name}";
}

public sealed record DbColumn(string Name, string DataType, bool Nullable);

/// <summary>A foreign key: Table.Column references RefTable.RefColumn (used to suggest joins).</summary>
public sealed record DbForeignKey(string Table, string Column, string RefTable, string RefColumn);

/// <summary>
/// A stored procedure or a function that returns rows. Kind: PROCEDURE or FUNCTION. Id: the object id (SQL Server) or
/// the specific name (PostgreSQL, tells overloads apart).
/// </summary>
public sealed record DbRoutine(string Schema, string Name, string Kind, string Id)
{
    public string Display => Schema is "" or "dbo" or "public" ? Name : $"{Schema}.{Name}";
    public string Qualified => $"{Schema}.{Name}";
}

/// <summary>A routine's parameter. Name is without the @. Mode: IN, OUT or INOUT.</summary>
public sealed record DbRoutineParameter(string Name, string DataType, string Mode);

/// <summary>Reads databases, tables and columns, and builds the SELECT for the query builder.</summary>
public static class DbSchema
{
    private static async Task<List<T>> QueryAsync<T>(DbConnection conn, string sql, Func<DbDataReader, T> map, CancellationToken ct, params (string, object)[] args)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (n, v) in args)
        {
            var p = cmd.CreateParameter();
            p.ParameterName = n;
            p.Value = v;
            cmd.Parameters.Add(p);
        }
        var o = new List<T>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct)) o.Add(map(r));
        return o;
    }

    /// <summary>Opens and closes a connection: throws with the server's message when it fails.</summary>
    public static async Task<string> TestAsync(string type, DbConnectionDef c, CancellationToken ct = default)
    {
        await using var conn = DataLoader.OpenConnection(type, c);
        await conn.OpenAsync(ct);
        var server = conn.DataSource;
        if (type != "postgres")
        {
            // the instance actually reached: a port can lead to another instance than the name says
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT @@SERVERNAME";
            if (await cmd.ExecuteScalarAsync(ct) is string name && name != "") server = name;
        }
        return $"Connected to {server} ({conn.ServerVersion}){(conn.Database != "" ? ", database " + conn.Database : "")}.";
    }

    /// <summary>
    /// Every database on the server (SQL Server: also offline ones and ones this login has no user in; the error comes
    /// when one of them is opened). System databases last. A login sees only master and tempdb without VIEW ANY DATABASE.
    /// </summary>
    public static async Task<List<string>> ListDatabasesAsync(string type, DbConnectionDef c, CancellationToken ct = default)
    {
        await using var conn = DataLoader.OpenConnection(type, c, type == "postgres" ? (c.Database == "" ? "postgres" : c.Database) : "");
        await conn.OpenAsync(ct);
        var sql = type == "postgres"
            ? "SELECT datname FROM pg_database WHERE NOT datistemplate AND datallowconn ORDER BY datname"
            : "SELECT name FROM sys.databases ORDER BY CASE WHEN database_id <= 4 THEN 1 ELSE 0 END, name";
        return await QueryAsync(conn, sql, r => r.GetString(0), ct);
    }

    public static async Task<List<DbTable>> ListTablesAsync(string type, DbConnectionDef c, CancellationToken ct = default)
    {
        await using var conn = DataLoader.OpenConnection(type, c);
        await conn.OpenAsync(ct);
        var skip = type == "postgres" ? "('pg_catalog','information_schema')" : "('sys','INFORMATION_SCHEMA')";
        return await QueryAsync(conn,
            $"SELECT TABLE_SCHEMA, TABLE_NAME, TABLE_TYPE FROM INFORMATION_SCHEMA.TABLES WHERE TABLE_SCHEMA NOT IN {skip} ORDER BY TABLE_TYPE, TABLE_SCHEMA, TABLE_NAME",
            r => new DbTable(r.GetString(0), r.GetString(1), r.GetString(2).Contains("VIEW", StringComparison.OrdinalIgnoreCase)), ct);
    }

    public static async Task<List<DbColumn>> ListColumnsAsync(string type, DbConnectionDef c, DbTable t, CancellationToken ct = default)
    {
        await using var conn = DataLoader.OpenConnection(type, c);
        await conn.OpenAsync(ct);
        return await QueryAsync(conn,
            "SELECT COLUMN_NAME, DATA_TYPE, IS_NULLABLE FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_SCHEMA = @s AND TABLE_NAME = @t ORDER BY ORDINAL_POSITION",
            r => new DbColumn(r.GetString(0), r.GetString(1), r.GetString(2) == "YES"), ct, ("@s", t.Schema), ("@t", t.Name));
    }

    public static async Task<List<DbForeignKey>> ListForeignKeysAsync(string type, DbConnectionDef c, CancellationToken ct = default)
    {
        await using var conn = DataLoader.OpenConnection(type, c);
        await conn.OpenAsync(ct);
        var sql = type == "postgres"
            ? """
              SELECT kcu.table_schema || '.' || kcu.table_name, kcu.column_name, ccu.table_schema || '.' || ccu.table_name, ccu.column_name
              FROM information_schema.table_constraints tc
              JOIN information_schema.key_column_usage kcu ON tc.constraint_name = kcu.constraint_name AND tc.table_schema = kcu.table_schema
              JOIN information_schema.constraint_column_usage ccu ON ccu.constraint_name = tc.constraint_name AND ccu.table_schema = tc.table_schema
              WHERE tc.constraint_type = 'FOREIGN KEY'
              """
            : """
              SELECT SCHEMA_NAME(t.schema_id) + '.' + t.name, c.name, SCHEMA_NAME(rt.schema_id) + '.' + rt.name, rc.name
              FROM sys.foreign_key_columns fk
              JOIN sys.tables t ON t.object_id = fk.parent_object_id
              JOIN sys.columns c ON c.object_id = fk.parent_object_id AND c.column_id = fk.parent_column_id
              JOIN sys.tables rt ON rt.object_id = fk.referenced_object_id
              JOIN sys.columns rc ON rc.object_id = fk.referenced_object_id AND rc.column_id = fk.referenced_column_id
              """;
        return await QueryAsync(conn, sql, r => new DbForeignKey(r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3)), ct);
    }

    public static string Quote(string type, string name) =>
        type == "postgres" ? "\"" + name.Replace("\"", "\"\"") + "\"" : "[" + name.Replace("]", "]]") + "]";

    /// <summary>schema.table quoted, from "schema.table" or "table".</summary>
    public static string QuoteTable(string type, string qualified)
    {
        var i = qualified.IndexOf('.');
        return i < 0 ? Quote(type, qualified) : Quote(type, qualified[..i]) + "." + Quote(type, qualified[(i + 1)..]);
    }

    /// <summary>
    /// SELECT from the query builder. Columns are "table.column" (or "column" for the main table); Where and
    /// OrderBy are written as SQL by the user and may use report parameters as @Name.
    /// </summary>
    public static string BuildSql(string type, QueryDesign d)
    {
        if (d.Table == "") return "";
        var names = d.Columns.Select(c => c[(c.LastIndexOf('.') + 1)..]).ToList();
        var cols = d.Columns.Count == 0
            ? "*"
            : string.Join(",\n       ", d.Columns.Select(c =>
            {
                var i = c.LastIndexOf('.');
                if (i < 0) return Quote(type, c);
                var col = c[(i + 1)..];
                var table = c[..i];
                // the same column name from two tables: name it Table_Column so both reach the report
                var alias = names.Count(n => n.Equals(col, StringComparison.OrdinalIgnoreCase)) > 1 ? $"{table[(table.LastIndexOf('.') + 1)..]}_{col}" : col;
                return $"{QuoteTable(type, table)}.{Quote(type, col)}" + (d.Joins.Count > 0 || alias != col ? $" AS {Quote(type, alias)}" : "");
            }));
        var sb = new StringBuilder("SELECT ");
        if (type != "postgres" && d.Top is > 0) sb.Append($"TOP ({d.Top}) ");
        sb.Append(cols).Append("\nFROM ").Append(QuoteTable(type, d.Table));
        foreach (var j in d.Joins.Where(j => j.Table != ""))
            sb.Append($"\n{j.Kind} JOIN {QuoteTable(type, j.Table)} ON {j.On}");
        if (d.Where.Trim() != "") sb.Append("\nWHERE ").Append(d.Where.Trim());
        if (d.OrderBy.Trim() != "") sb.Append("\nORDER BY ").Append(d.OrderBy.Trim());
        if (type == "postgres" && d.Top is > 0) sb.Append($"\nLIMIT {d.Top}");
        return sb.ToString();
    }

    // ── stored procedures ───────────────────────────────────────────────────────────────────────────

    /// <summary>Stored procedures and functions that return a table (SQL Server); functions and procedures (PostgreSQL).</summary>
    public static async Task<List<DbRoutine>> ListRoutinesAsync(string type, DbConnectionDef c, CancellationToken ct = default)
    {
        await using var conn = DataLoader.OpenConnection(type, c);
        await conn.OpenAsync(ct);
        var sql = type == "postgres"
            ? """
              SELECT r.routine_schema, r.routine_name, r.routine_type, r.specific_name
              FROM information_schema.routines r
              WHERE r.routine_schema NOT IN ('pg_catalog', 'information_schema') AND r.routine_type IN ('FUNCTION', 'PROCEDURE')
                AND COALESCE(r.data_type, '') NOT IN ('trigger', 'event_trigger')
              ORDER BY r.routine_schema, r.routine_name
              """
            : """
              SELECT SCHEMA_NAME(o.schema_id), o.name, CASE o.type WHEN 'P' THEN 'PROCEDURE' ELSE 'FUNCTION' END, CAST(o.object_id AS varchar(20))
              FROM sys.objects o
              WHERE o.type IN ('P', 'IF', 'TF') AND o.is_ms_shipped = 0
              ORDER BY 1, 2
              """;
        return await QueryAsync(conn, sql, r => new DbRoutine(r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3)), ct);
    }

    public static async Task<List<DbRoutineParameter>> ListRoutineParametersAsync(string type, DbConnectionDef c, DbRoutine routine, CancellationToken ct = default)
    {
        await using var conn = DataLoader.OpenConnection(type, c);
        await conn.OpenAsync(ct);
        if (type == "postgres")
        {
            var list = await QueryAsync(conn,
                "SELECT COALESCE(parameter_name, ''), data_type, COALESCE(parameter_mode, 'IN') FROM information_schema.parameters WHERE specific_schema = @s AND specific_name = @n ORDER BY ordinal_position",
                r => new DbRoutineParameter(r.GetString(0), r.GetString(1), r.GetString(2)), ct, ("@s", routine.Schema), ("@n", routine.Id));
            // unnamed parameters ($1, $2…) get a name the report can use
            return list.Select((p, i) => p.Name == "" ? p with { Name = $"Param{i + 1}" } : p).ToList();
        }
        return await QueryAsync(conn,
            "SELECT p.name, TYPE_NAME(p.user_type_id), CASE WHEN p.is_output = 1 THEN 'INOUT' ELSE 'IN' END FROM sys.parameters p WHERE p.object_id = @id AND p.parameter_id > 0 ORDER BY p.parameter_id",
            r => new DbRoutineParameter(r.GetString(0).TrimStart('@'), r.GetString(1), r.GetString(2)), ct, ("@id", int.Parse(routine.Id)));
    }

    /// <summary>
    /// The routine's source as a script that changes it when run again: CREATE OR ALTER (SQL Server 2016 SP1 and later) or
    /// CREATE OR REPLACE (PostgreSQL). Null when the server does not show it (encrypted, or no VIEW DEFINITION permission).
    /// </summary>
    public static async Task<string?> GetRoutineDefinitionAsync(string type, DbConnectionDef c, DbRoutine routine, CancellationToken ct = default)
    {
        await using var conn = DataLoader.OpenConnection(type, c);
        await conn.OpenAsync(ct);
        if (type == "postgres")
        {
            var oid = Regex.Match(routine.Id, @"_(\d+)$");
            if (!oid.Success) return null;
            var list = await QueryAsync(conn, "SELECT pg_get_functiondef(CAST(@oid AS oid))", r => r.IsDBNull(0) ? null : r.GetString(0), ct, ("@oid", long.Parse(oid.Groups[1].Value)));
            return list.FirstOrDefault()?.TrimEnd() is { } def ? def + ";" : null;
        }
        var defs = await QueryAsync(conn, "SELECT OBJECT_DEFINITION(@id)", r => r.IsDBNull(0) ? null : r.GetString(0), ct, ("@id", int.Parse(routine.Id)));
        var text = defs.FirstOrDefault();
        if (text == null) return null;
        // CREATE PROC[EDURE] / CREATE FUNCTION → CREATE OR ALTER …, after any leading comments
        return Regex.Replace(text, @"^((?:\s|--[^\n]*\n|/\*.*?\*/)*)CREATE\s+(?!OR\s)(PROCEDURE|PROC|FUNCTION)\b",
            m => m.Groups[1].Value + "CREATE OR ALTER " + (m.Groups[2].Value.Equals("FUNCTION", StringComparison.OrdinalIgnoreCase) ? "FUNCTION" : "PROCEDURE"),
            RegexOptions.IgnoreCase | RegexOptions.Singleline).Trim();
    }

    /// <summary>
    /// Runs a script that creates or changes database objects, in one transaction (nothing is kept when a part fails).
    /// SQL Server: batches are split on GO lines.
    /// </summary>
    public static async Task ExecuteScriptAsync(string type, DbConnectionDef c, string script, CancellationToken ct = default)
    {
        var batches = type == "postgres"
            ? [script]
            : Regex.Split(script, @"^[ \t]*GO[ \t]*(?:--[^\n]*)?\r?$", RegexOptions.Multiline | RegexOptions.IgnoreCase);
        await using var conn = DataLoader.OpenConnection(type, c);
        await conn.OpenAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);
        foreach (var batch in batches.Select(b => b.Trim()).Where(b => b != ""))
        {
            await using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = batch;
            cmd.CommandTimeout = 120;
            await cmd.ExecuteNonQueryAsync(ct);
        }
        await tx.CommitAsync(ct);
    }

    /// <summary>The name in a CREATE … PROCEDURE/FUNCTION script ("schema.name" or "name"), to find it after saving.</summary>
    public static string? ScriptRoutineName(string script)
    {
        var m = Regex.Match(script, @"CREATE\s+(?:OR\s+(?:ALTER|REPLACE)\s+)?(?:PROCEDURE|PROC|FUNCTION)\s+((?:(?:\[[^\]]+\]|""[^""]+""|[\w$]+)\.)?(?:\[[^\]]+\]|""[^""]+""|[\w$]+))", RegexOptions.IgnoreCase);
        return m.Success ? Regex.Replace(m.Groups[1].Value, @"[\[\]""]", "") : null;
    }

    /// <summary>The report parameter type for a database type.</summary>
    public static string ReportType(string dbType)
    {
        var t = dbType.ToLowerInvariant();
        if (t is "bit" or "boolean") return "boolean";
        if (t.Contains("date") || (t.Contains("time") && !t.Contains("interval"))) return "date";
        if (t is "int" or "bigint" or "smallint" or "tinyint" or "decimal" or "numeric" or "money" or "smallmoney" or "float" or "real"
            or "integer" or "double precision") return "number";
        return "string";
    }

    /// <summary>
    /// The SQL that runs a routine for the report, passing each input parameter from the report parameter of the same name:
    /// EXEC [dbo].[Proc] @From = @From (SQL Server), SELECT * FROM schema.fn(@From::date) (PostgreSQL function).
    /// </summary>
    public static string CallSql(string type, DbRoutine routine, IReadOnlyList<DbRoutineParameter> parameters)
    {
        var inputs = parameters.Where(p => p.Mode != "OUT").ToList();
        var name = QuoteTable(type, routine.Qualified);
        if (type == "postgres")
        {
            var args = string.Join(", ", inputs.Select(p => $"@{p.Name}::{p.DataType}"));
            return routine.Kind == "PROCEDURE" ? $"CALL {name}({args})" : $"SELECT * FROM {name}({args})";
        }
        if (routine.Kind == "FUNCTION") return $"SELECT * FROM {name}({string.Join(", ", inputs.Select(p => "@" + p.Name))})";
        return inputs.Count == 0 ? $"EXEC {name}" : $"EXEC {name}\n    " + string.Join(",\n    ", inputs.Select(p => $"@{p.Name} = @{p.Name}"));
    }

    private static string SqlType(string type, string reportType) => (type, reportType) switch
    {
        ("postgres", "number") => "numeric",
        ("postgres", "date") => "date",
        ("postgres", "boolean") => "boolean",
        ("postgres", _) => "text",
        (_, "number") => "decimal(18, 4)",
        (_, "date") => "date",
        (_, "boolean") => "bit",
        _ => "nvarchar(200)",
    };

    /// <summary>
    /// A CREATE script for a new routine that returns the rows of <paramref name="select"/> (the report's current query, or an
    /// example), with one parameter per @Name the query uses (typed from the report parameter of that name).
    /// </summary>
    public static string NewRoutineScript(string type, string name, string select, IReadOnlyList<ReportParameter> reportParams)
    {
        select = select.Replace("\r\n", "\n").Trim().TrimEnd(';').TrimEnd();
        var used = DataLoader.SqlParameterNames(select);
        var ps = used.Select(n => reportParams.FirstOrDefault(p => p.Name.Equals(n, StringComparison.OrdinalIgnoreCase)) ?? new ReportParameter { Name = n }).ToList();
        static string Indent(string text) => string.Join("\n", text.Split('\n').Select(l => l.Length == 0 ? l : "    " + l));

        if (type == "postgres")
        {
            // inside the function @Name becomes $1, $2…: a bare name could mean a column of the same name, or be a keyword (From)
            var body = select == "" ? "SELECT 1 AS example" : Regex.Replace(select, @"(?<![@\w])@([A-Za-z_]\w*)",
                m => "$" + (ps.FindIndex(p => p.Name.Equals(m.Groups[1].Value, StringComparison.OrdinalIgnoreCase)) + 1));
            var args = string.Join(",\n", ps.Select(p => $"    {Quote(type, p.Name)} {SqlType(type, p.Type)} DEFAULT NULL"));
            return
                $"CREATE OR REPLACE FUNCTION {QuoteTable(type, name)}({(args == "" ? "" : "\n" + args + "\n")})\n" +
                "RETURNS TABLE (\n" +
                "    -- list the columns the SELECT returns, with their types, e.g. \"OrderId\" integer, \"Customer\" text, \"Total\" numeric\n" +
                "    example integer\n" +
                ")\n" +
                "LANGUAGE sql STABLE\n" +
                "AS $$\n" +
                Indent(body) + ";\n" +
                "$$;";
        }
        var parameters = string.Join(",\n", ps.Select(p => $"    @{p.Name} {SqlType(type, p.Type)} = NULL"));
        return
            $"CREATE OR ALTER PROCEDURE {QuoteTable(type, name)}{(parameters == "" ? "" : "\n" + parameters)}\n" +
            "AS\n" +
            "BEGIN\n" +
            "    SET NOCOUNT ON;\n\n" +
            Indent(select == "" ? "SELECT 1 AS Example;" : select + ";") + "\n" +
            "END";
    }
}
