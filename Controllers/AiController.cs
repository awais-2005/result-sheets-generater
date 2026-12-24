using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using ResultSheetGenerator.Data;
using ResultSheetGenerator.Models;
using ResultSheetGenerator.Services;

namespace ResultSheetGenerator.Controllers;

public class ChatForm
{
    public string ResultId { get; set; } = "";
    public string? Message { get; set; }
    public List<IFormFile>? Files { get; set; }
}

/// <summary>Endpoints of the sheet assistant sidebar. Gemini is only ever called from here, so the API key stays on the server.</summary>
[ApiController]
[IgnoreAntiforgeryToken]
[Route("api/ai")]
public class AiController : ControllerBase
{
    private readonly AiAssistant _ai;
    private readonly ResultStore _results;
    private readonly GeminiService _gemini;
    private readonly GeminiOptions _options;

    public AiController(AiAssistant ai, ResultStore results, GeminiService gemini, IOptions<GeminiOptions> options)
    {
        _ai = ai;
        _results = results;
        _gemini = gemini;
        _options = options.Value;
    }

    private IActionResult BadId() => this.Fail(400, "That result sheet id is not valid. Reload the page.");
    private IActionResult Missing() => this.Fail(404, "That result sheet no longer exists. It may have been deleted.");

    [HttpGet("status")]
    public IActionResult Status() => Ok(new { configured = _gemini.IsConfigured, model = _options.Model });

    [HttpGet("history/{resultId:guid}")]
    public async Task<IActionResult> History(Guid resultId)
    {
        if (!await _results.ExistsAsync(this.UserId(), resultId)) return Missing();
        return Ok(await _results.GetMessagesAsync(resultId, 60));
    }

    [HttpDelete("history/{resultId:guid}")]
    public async Task<IActionResult> ClearHistory(Guid resultId)
    {
        if (!await _results.ExistsAsync(this.UserId(), resultId)) return Missing();
        await _results.ClearMessagesAsync(resultId);
        return NoContent();
    }

    [HttpPost("chat")]
    [RequestSizeLimit(14_000_000)]
    public async Task<IActionResult> Chat([FromForm] ChatForm form, CancellationToken ct)
    {
        if (!Guid.TryParse(form.ResultId, out var id)) return BadId();
        var reply = await _ai.ChatAsync(this.UserId(), id, form.Message ?? "", form.Files ?? new List<IFormFile>(), ct);
        return Ok(reply);
    }

    /// <summary>Voice step 2: raw transcript in, clean editable text out.</summary>
    [HttpPost("clean")]
    public async Task<IActionResult> Clean([FromBody] CleanTranscriptRequest request, CancellationToken ct)
    {
        if (!Guid.TryParse(request.ResultId, out var id)) return BadId();
        var text = await _ai.CleanTranscriptAsync(this.UserId(), id, request.Text ?? "", ct);
        return Ok(new { text });
    }

    /// <summary>Speech to text with Gemini, for browsers that have no built-in speech recognition.</summary>
    [HttpPost("transcribe")]
    [RequestSizeLimit(14_000_000)]
    public async Task<IActionResult> Transcribe([FromForm] IFormFile audio, [FromForm] string? language, CancellationToken ct)
    {
        var text = await _ai.TranscribeAsync(audio, language, ct);
        return Ok(new { text });
    }

    /// <summary>Records whether the teacher accepted or undid the changes of a message, so the assistant remembers.</summary>
    [HttpPost("messages/{messageId:guid}/outcome")]
    public async Task<IActionResult> Outcome(Guid messageId, [FromBody] OutcomeRequest request)
    {
        if (request.Status is not ("accepted" or "undone" or "applied"))
            return this.Fail(400, "Unknown status. Use accepted, undone or applied.");
        var ok = await _results.SetOutcomeAsync(this.UserId(), messageId, request.Status, request.Summary);
        return ok ? NoContent() : this.Fail(404, "That message no longer exists.");
    }
}
