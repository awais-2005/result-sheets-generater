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

    /// <summary>The teacher's lab templates, for the "use an existing lab template" list.</summary>
    [HttpGet("labs")]
    public async Task<IActionResult> Labs() => Ok((await _templates.ListAsync(this.UserId())).Where(t => t.IsLab));

    [HttpPost]
    public async Task<IActionResult> Save([FromBody] Template template)
    {
        if (template.IsLab) template.Lab = null;
        Calculator.Normalize(template);
        var errors = TemplateValidator.Validate(template);
        if (template.Lab != null)
        {
            template.Lab.IsLab = true;
            Calculator.Normalize(template.Lab);
            errors.AddRange(TemplateValidator.Validate(template.Lab).Select(e => "Lab: " + e));
            if (double.IsNaN(template.LabShare) || template.LabShare < 0 || template.LabShare > 100)
                errors.Add("The lab share of the course total must be between 0 and 100%.");
        }
        if (errors.Count > 0) return this.Fail(422, "The template needs a few fixes before it can be saved.", errors);

        var saved = await _templates.SaveAsync(this.UserId(), template);
        return saved == null ? this.Fail(404, "That template no longer exists, so it could not be saved. Create it again as a new template.") : Ok(saved);
    }
}
