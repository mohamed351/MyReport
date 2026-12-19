# SQL endpoint for the MyReport SQL data source

The SQL data source (`type: "sql"`) never sends SQL from the browser. It sends the **name** of a query and the
**values** of its parameters to an endpoint you host; the endpoint runs SQL it keeps itself and binds the values as
parameters. This page is an ASP.NET Core example. Any server works if it follows the same rules.

## Contract

| Request | Body | Response |
|---|---|---|
| `GET <url>` | | `[{ "name": "SalesByDay", "title": "Sales by day", "parameters": [{ "name": "From", "type": "date" }] }]` |
| `POST <url>` | `{ "query": "SalesByDay", "parameters": { "From": "2026-01-01" } }` | `{ "rows": [ … ] }` or `[ … ]` |

Errors: any non-2xx status; an RFC 7807 body (`{ "detail": "…" }`) is shown to the user.

## Rules

1. **The SQL lives on the server**, looked up by name. Unknown names are refused (404).
2. **Values are parameters**, added with their type (`SqlParameter`), never concatenated into the SQL.
3. **Values are converted and checked** against each parameter's type; anything that doesn't fit is a 400.
4. **The server decides who sees what**: permission checks, tenant/user filters (as server-set parameters the
   client can't send), a row cap.
5. **Read only**: a database login that can only `SELECT`; as a second guard, run in a transaction that is rolled back.

## ASP.NET Core example

```csharp
public sealed record ReportQuery(string Name, string Title, string Sql, params (string Name, SqlDbType Type)[] Parameters);

public static class ReportQueries
{
    public static readonly Dictionary<string, ReportQuery> All = new[]
    {
        new ReportQuery("SalesByDay", "Sales by day", """
            SELECT CAST(OrderDate AS date) AS [Day], SUM(Total) AS Total
            FROM Orders
            WHERE (@From IS NULL OR OrderDate >= @From) AND (@To IS NULL OR OrderDate <= @To)
            GROUP BY CAST(OrderDate AS date)
            ORDER BY [Day]
            """,
            ("From", SqlDbType.Date), ("To", SqlDbType.Date)),
    }.ToDictionary(q => q.Name, StringComparer.OrdinalIgnoreCase);
}

public sealed record RunQuery(string Query, Dictionary<string, JsonElement>? Parameters);

[ApiController, Route("api/report-data"), Authorize]
public class ReportDataController(IConfiguration configuration) : ControllerBase
{
    [HttpGet]
    public IActionResult List() => Ok(ReportQueries.All.Values.Select(q => new
    {
        name = q.Name,
        title = q.Title,
        parameters = q.Parameters.Select(p => new { name = p.Name, type = p.Type.ToString().ToLowerInvariant() }),
    }));

    [HttpPost]
    public async Task<IActionResult> Run(RunQuery request, CancellationToken ct)
    {
        if (!ReportQueries.All.TryGetValue(request.Query ?? "", out var query))
            return Problem(detail: $"There is no report query named '{request.Query}'.", statusCode: 404);

        var values = new Dictionary<string, JsonElement>(request.Parameters ?? [], StringComparer.OrdinalIgnoreCase);
        await using var connection = new SqlConnection(configuration.GetConnectionString("ReportsReadOnly"));
        await connection.OpenAsync(ct);
        await using var transaction = connection.BeginTransaction();
        await using var command = new SqlCommand(query.Sql, connection, transaction) { CommandTimeout = 30 };

        foreach (var (name, type) in query.Parameters)
        {
            values.TryGetValue(name, out var raw);
            var text = raw.ValueKind == JsonValueKind.String ? raw.GetString()!.Trim() : raw.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null ? "" : raw.GetRawText();
            object? value;
            try
            {
                value = text.Length == 0 ? null : type switch
                {
                    SqlDbType.Int => int.Parse(text, CultureInfo.InvariantCulture),
                    SqlDbType.Decimal => decimal.Parse(text, CultureInfo.InvariantCulture),
                    SqlDbType.Date => DateOnly.ParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture).ToDateTime(TimeOnly.MinValue),
                    SqlDbType.Bit => bool.Parse(text),
                    _ => text,
                };
            }
            catch (FormatException)
            {
                return Problem(detail: $"Parameter {name} must be a {type}.", statusCode: 400);
            }
            command.Parameters.Add(new SqlParameter("@" + name, type) { Value = value ?? DBNull.Value });
        }

        var rows = new List<Dictionary<string, object?>>();
        await using (var reader = await command.ExecuteReaderAsync(ct))
            while (rows.Count < 10_000 && await reader.ReadAsync(ct))
            {
                var row = new Dictionary<string, object?>();
                for (var i = 0; i < reader.FieldCount; i++)
                    row[reader.GetName(i)] = reader.IsDBNull(i) ? null : reader.GetValue(i);
                rows.Add(row);
            }

        await transaction.RollbackAsync(ct);
        return Ok(new { rows });
    }
}
```

`x' OR 1=1; DROP TABLE Orders --` sent as a text parameter is compared as a value and matches nothing; sent as a
date or number it is refused with 400; as a query name it is an unknown query (404).
