using Microsoft.AspNetCore.Mvc;
using ResultSheetGenerator.Data;
using ResultSheetGenerator.Models;

namespace ResultSheetGenerator.Controllers;

/// <summary>Pages and actions for templates. The editor itself is filled in by JavaScript through TemplatesApiController.</summary>
[Route("templates")]
public class TemplatesController : Controller
{
    private readonly TemplateStore _templates;

    public TemplatesController(TemplateStore templates) => _templates = templates;

    [HttpGet("new")]
    public IActionResult New([FromQuery] bool lab = false) => View("Editor", new EditorViewModel(null, lab));

    [HttpGet("{id:guid}/edit")]
    public async Task<IActionResult> Edit(Guid id)
    {
        if (await _templates.GetAsync(this.UserId(), id) == null) return NotFound();
        return View("Editor", new EditorViewModel(id.ToString()));
    }

    [HttpPost("{id:guid}/duplicate")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Duplicate(Guid id)
    {
        var copy = await _templates.DuplicateAsync(this.UserId(), id);
        if (copy == null) this.Toast("error", "That template no longer exists, so it could not be duplicated.");
        else this.Toast("success", $"Created \"{copy.Name}\".");
        return RedirectToAction("Sheets", "Home");
    }

    [HttpPost("{id:guid}/delete")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(Guid id)
    {
        var deleted = await _templates.DeleteAsync(this.UserId(), id);
        if (deleted) this.Toast("success", "Template deleted. Result sheets made from it keep their own copy.");
        else this.Toast("error", "That template was already deleted.");
        return RedirectToAction("Sheets", "Home");
    }

    /// <summary>Start a result sheet from a template. The result keeps its own copy of the template.</summary>
    [HttpPost("{id:guid}/use")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Use(Guid id, string? title)
    {
        var resultId = await _templates.StartResultAsync(this.UserId(), id, title);
        if (resultId == null)
        {
            this.Toast("error", "That template no longer exists, so no result sheet was created.");
            return RedirectToAction("Sheets", "Home");
        }
        return RedirectToAction("Edit", "Results", new { id = resultId });
    }
}
