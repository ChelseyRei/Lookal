using System.Diagnostics;
using Lookal.Web.Models;
using Microsoft.AspNetCore.Mvc;

namespace Lookal.Web.Controllers;

public class HomeController : Controller
{
    public IActionResult Index()
    {
        if (User.Identity?.IsAuthenticated != true)
            return RedirectToAction("Login", "Account");

        // deretso na sa live community feed pag naka-login
        return RedirectToAction("Index", "Requests");
    }

    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public IActionResult Error()
    {
        return View(new ErrorViewModel { RequestId = Activity.Current?.Id ?? HttpContext.TraceIdentifier });
    }
}