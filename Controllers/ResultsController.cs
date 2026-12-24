using Microsoft.AspNetCore.Mvc;
using ResultSheetGenerator.Data;
using ResultSheetGenerator.Models;

namespace ResultSheetGenerator.Controllers;

/// <summary>Pages and actions for result sheets. The marks grid is filled in by JavaScript through ResultsApiController.</summary>
[Route("results")]
public class ResultsController : Controller
{
    private readonly ResultStore _results;

    public ResultsController(ResultStore results) => _results = results;

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Edit(Guid id)
    {
        if (!await _results.ExistsAsync(this.UserId(), id)) return NotFound();
        return View("Editor", new EditorViewModel(id.ToString()));
    }

    [HttpPost("{id:guid}/delete")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(Guid id)
    {
        var deleted = await _results.DeleteAsync(this.UserId(), id);
        if (deleted) this.Toast("success", "Result sheet deleted.");
        else this.Toast("error", "That result sheet was already deleted.");
        return RedirectToAction("Sheets", "Home");
    }
}
