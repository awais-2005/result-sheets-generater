using System.Diagnostics;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ResultSheetGenerator.Models;
using ResultSheetGenerator.Services;

namespace ResultSheetGenerator.Controllers;

/// <summary>Friendly pages for 404s and server errors (wired up in Program.cs).</summary>
[AllowAnonymous]
[Route("error")]
public class ErrorController : Controller
{
    [Route("{code:int}")]
    public IActionResult Index(int code, string? kind = null)
    {
        var (title, message) = code switch
        {
            404 => ("This page does not exist", "The link may be old, or the sheet or template was deleted. Go back to your result sheets to find what you need."),
            401 => ("Sign in to continue", "Your session ended. Sign in again to pick up where you left off."),
            403 => ("You do not have access to this", "This page belongs to another account."),
            413 => ("That upload is too large", "Send smaller files and try again."),
            503 when kind == ErrorMessages.DbKind => ("The database is not reachable",
                "The app could not talk to MySQL. Check that the MySQL server is running and that ConnectionStrings:DefaultConnection in appsettings.json is correct, then reload. If the tables do not exist yet, run dotnet ef database update."),
            _ => ("Something went wrong", "The server hit an unexpected problem. Nothing you entered was lost. Try again; if it keeps happening, check the server log for the reference below.")
        };

        Response.StatusCode = code;
        return View(new ErrorViewModel { Status = code, Title = title, Message = message, TraceId = Activity.Current?.Id ?? HttpContext.TraceIdentifier });
    }
}
