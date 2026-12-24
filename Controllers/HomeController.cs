using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ResultSheetGenerator.Data;
using ResultSheetGenerator.Models;

namespace ResultSheetGenerator.Controllers;

public class HomeController : Controller
{
    private readonly TemplateStore _templates;
    private readonly ResultStore _results;

    public HomeController(TemplateStore templates, ResultStore results)
    {
        _templates = templates;
        _results = results;
    }

    /// <summary>Landing page.</summary>
    [AllowAnonymous]
    [HttpGet("")]
    public IActionResult Index() => View();

    /// <summary>The teacher's templates to start from and result sheets to continue.</summary>
    [HttpGet("sheets")]
    public async Task<IActionResult> Sheets()
    {
        var model = new SheetsViewModel
        {
            Templates = await _templates.ListAsync(this.UserId()),
            Results = await _results.ListAsync(this.UserId())
        };
        return View(model);
    }
}
