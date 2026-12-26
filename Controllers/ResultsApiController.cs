using Microsoft.AspNetCore.Mvc;
using ResultSheetGenerator.Data;
using ResultSheetGenerator.Models;
using ResultSheetGenerator.Services;

namespace ResultSheetGenerator.Controllers;

/// <summary>JSON and file endpoints used by the result editor.</summary>
[ApiController]
[IgnoreAntiforgeryToken]
[Route("api/results")]
public class ResultsApiController : ControllerBase
{
    private const string XlsxType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    private readonly ResultStore _results;

    public ResultsApiController(ResultStore results) => _results = results;

    private IActionResult Missing() => this.Fail(404, "That result sheet no longer exists. It may have been deleted.");

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Get(Guid id)
    {
        var result = await _results.GetAsync(this.UserId(), id);
        return result == null ? Missing() : Ok(result);
    }

    /// <summary>Save the students and marks (and optionally a new title).</summary>
    [HttpPut("{id:guid}")]
    public async Task<IActionResult> Save(Guid id, [FromBody] ResultSession incoming)
    {
        var saved = await _results.SaveAsync(this.UserId(), id, incoming);
        return saved == null ? Missing() : Ok(saved);
    }

    /// <summary>Save the colour rules used on the web tables and in the Excel file.</summary>
    [HttpPut("{id:guid}/highlights")]
    public async Task<IActionResult> Highlights(Guid id, [FromBody] List<HighlightRule> rules) =>
        await _results.SetHighlightsAsync(this.UserId(), id, rules) ? NoContent() : Missing();

    [HttpGet("{id:guid}/preview")]
    public async Task<IActionResult> Preview(Guid id)
    {
        var result = await _results.GetAsync(this.UserId(), id);
        return result == null ? Missing() : Ok(Calculator.Calculate(result.Template, result.Students));
    }

    /// <summary>Preview of the marks on screen, which may not be saved yet. Nothing is stored.</summary>
    [HttpPost("{id:guid}/preview")]
    public async Task<IActionResult> PreviewUnsaved(Guid id, [FromBody] List<Student> students)
    {
        var result = await _results.GetAsync(this.UserId(), id);
        return result == null ? Missing() : Ok(Calculator.Calculate(result.Template, students));
    }

    [HttpGet("{id:guid}/download")]
    public async Task<IActionResult> Download(Guid id)
    {
        var result = await _results.GetAsync(this.UserId(), id);
        if (result == null) return Missing();

        var bytes = ExcelExporter.Build(result.Template, result.Students, result.Highlights);
        var safe = new string((result.Title ?? "result").Where(ch => char.IsLetterOrDigit(ch) || ch == ' ' || ch == '-').ToArray()).Trim();
        if (safe == "") safe = "result";
        return File(bytes, XlsxType, safe.Replace(' ', '_') + ".xlsx");
    }
}
