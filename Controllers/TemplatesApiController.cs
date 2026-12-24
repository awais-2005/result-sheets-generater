using Microsoft.AspNetCore.Mvc;
using ResultSheetGenerator.Data;
using ResultSheetGenerator.Models;
using ResultSheetGenerator.Services;

namespace ResultSheetGenerator.Controllers;

/// <summary>JSON endpoints used by the template editor.</summary>
[ApiController]
[IgnoreAntiforgeryToken]
[Route("api/templates")]
public class TemplatesApiController : ControllerBase
{
    private readonly TemplateStore _templates;

    public TemplatesApiController(TemplateStore templates) => _templates = templates;

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Get(Guid id)
    {
        var template = await _templates.GetAsync(this.UserId(), id);
        return template == null ? this.Fail(404, "That template no longer exists. It may have been deleted.") : Ok(template);
    }

    [HttpPost]
    public async Task<IActionResult> Save([FromBody] Template template)
    {
        Calculator.Normalize(template);
        var errors = TemplateValidator.Validate(template);
        if (errors.Count > 0) return this.Fail(422, "The template needs a few fixes before it can be saved.", errors);

        var saved = await _templates.SaveAsync(this.UserId(), template);
        return saved == null ? this.Fail(404, "That template no longer exists, so it could not be saved. Create it again as a new template.") : Ok(saved);
    }
}
