using Microsoft.AspNetCore.Mvc;

namespace CompanyMvc.Controllers;

public class HomeController : Controller
{
    public IActionResult Index() => RedirectToAction("Index", "Employees");

    public IActionResult Error() => View();
}
