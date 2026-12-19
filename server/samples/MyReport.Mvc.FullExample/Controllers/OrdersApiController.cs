using Microsoft.AspNetCore.Mvc;
using MyReport.Mvc.FullExample.Data;

namespace MyReport.Mvc.FullExample.Controllers;

/// <summary>Sample rows for the web designer to design against (the viewer gets its rows through the report server).</summary>
[ApiController]
[Route("api/orders")]
public class OrdersApiController(OrderRepository orders) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Get(string? country, decimal minAmount = 0, CancellationToken ct = default) =>
        new JsonResult(await orders.QueryAsync(country, minAmount, ct), new System.Text.Json.JsonSerializerOptions { PropertyNamingPolicy = null });
}
