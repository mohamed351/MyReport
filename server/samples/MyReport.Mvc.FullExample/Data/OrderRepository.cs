using System.Text.Json;

namespace MyReport.Mvc.FullExample.Data;

public sealed record Order(int OrderID, DateOnly OrderDate, string Customer, string Country, string Product, int Quantity, decimal UnitPrice, decimal Amount);

/// <summary>
/// The app's own data. Here it is a list read from Data/orders.json; in a real app this is your DbContext:
/// <code>db.Orders.Where(o => o.Country == country &amp;&amp; o.Amount >= minAmount).OrderBy(o => o.OrderDate).ToListAsync(ct)</code>
/// </summary>
public sealed class OrderRepository
{
    private readonly List<Order> _orders;

    public OrderRepository(IWebHostEnvironment env)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(env.ContentRootPath, "Data", "orders.json")));
        _orders = doc.RootElement.GetProperty("data").GetProperty("items").EnumerateArray().Select(e => new Order(
            e.GetProperty("OrderID").GetInt32(),
            DateOnly.Parse(e.GetProperty("OrderDate").GetString()!),
            e.GetProperty("Customer").GetString()!,
            e.GetProperty("Country").GetString()!,
            e.GetProperty("Product").GetString()!,
            e.GetProperty("Quantity").GetInt32(),
            e.GetProperty("UnitPrice").GetDecimal(),
            e.GetProperty("Amount").GetDecimal())).ToList();
    }

    public Task<List<Order>> QueryAsync(string? country, decimal minAmount, CancellationToken ct = default) =>
        Task.FromResult(_orders
            .Where(o => string.IsNullOrWhiteSpace(country) || o.Country.Equals(country, StringComparison.OrdinalIgnoreCase))
            .Where(o => o.Amount >= minAmount)
            .OrderBy(o => o.OrderDate)
            .ToList());

    public IReadOnlyList<string> Countries() => _orders.Select(o => o.Country).Distinct().Order().ToList();
}
