using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Options;

namespace ResultSheetGenerator.Services;

public class GeminiOptions
{
    public string ApiKey { get; set; } = "";
    /// <summary>Any Gemini model that has a free tier. "gemini-flash-latest" always points at the newest Flash model.</summary>
    public string Model { get; set; } = "gemini-flash-latest";
}

/// <summary>An error with a message that can be shown to the teacher as it is.</summary>
public class AiException : Exception
{
    public int Status { get; }
    public AiException(string message, int status = 502) : base(message) => Status = status;
}

public record GeminiPart(string? Text = null, string? MimeType = null, byte[]? Data = null);

public record GeminiTurn(string Role, List<GeminiPart> Parts);

/// <summary>Thin client for the Gemini REST API (generateContent). The API key stays on the server.</summary>
public class GeminiService
{
    private readonly HttpClient _http;
    private readonly GeminiOptions _options;
    private readonly ILogger<GeminiService> _log;

    public GeminiService(HttpClient http, IOptions<GeminiOptions> options, ILogger<GeminiService> log)
    {
        _http = http;
        _options = options.Value;
        _log = log;
    }

    public bool IsConfigured => !string.IsNullOrWhiteSpace(_options.ApiKey);

    /// <param name="schema">A Gemini response schema; when given, the answer is JSON that follows it.</param>
    public async Task<string> GenerateAsync(string system, IEnumerable<GeminiTurn> turns, JsonNode? schema, CancellationToken ct, double temperature = 0.2)
    {
        if (!IsConfigured)
            throw new AiException("The AI assistant is not set up yet. Add a free Gemini API key as Gemini:ApiKey (see the README, step 3), then restart the app.", 503);

        var body = new JsonObject
        {
            ["systemInstruction"] = new JsonObject { ["parts"] = new JsonArray(new JsonObject { ["text"] = system }) },
            ["contents"] = new JsonArray(turns.Select(ToJson).ToArray()),
            ["generationConfig"] = BuildConfig(schema, temperature)
        };

        var url = $"v1beta/models/{Uri.EscapeDataString(_options.Model)}:generateContent";
        var payload = body.ToJsonString();

        for (var attempt = 1; ; attempt++)
        {
            HttpResponseMessage response;
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Post, url)
                {
                    Content = new StringContent(payload, Encoding.UTF8, "application/json")
                };
                request.Headers.Add("x-goog-api-key", _options.ApiKey);
                response = await _http.SendAsync(request, ct);
            }
            catch (HttpRequestException ex)
            {
                _log.LogWarning(ex, "Could not reach Gemini");
                throw new AiException("Could not reach Gemini. Check that this computer is online, then try again.", 503);
            }
            catch (TaskCanceledException) when (!ct.IsCancellationRequested)
            {
                throw new AiException("Gemini took too long to answer. Try again, or send a shorter message.", 504);
            }

            using (response)
            {
                var text = await response.Content.ReadAsStringAsync(ct);
                if (response.IsSuccessStatusCode) return ExtractText(text);

                if ((int)response.StatusCode >= 500 && attempt == 1)
                {
                    await Task.Delay(1500, ct);
                    continue;
                }
                throw MapError(response.StatusCode, text);
            }
        }
    }

    private static JsonObject BuildConfig(JsonNode? schema, double temperature)
    {
        var cfg = new JsonObject { ["temperature"] = temperature };
        if (schema != null)
        {
            cfg["responseMimeType"] = "application/json";
            cfg["responseSchema"] = schema.DeepClone();
        }
        return cfg;
    }

    private static JsonNode ToJson(GeminiTurn turn)
    {
        var parts = new JsonArray();
        foreach (var p in turn.Parts)
        {
            if (p.Text != null) parts.Add(new JsonObject { ["text"] = p.Text });
            else if (p.Data != null)
                parts.Add(new JsonObject
                {
                    ["inlineData"] = new JsonObject { ["mimeType"] = p.MimeType, ["data"] = Convert.ToBase64String(p.Data) }
                });
        }
        return new JsonObject { ["role"] = turn.Role, ["parts"] = parts };
    }

    private static string ExtractText(string json)
    {
        JsonNode? root;
        try { root = JsonNode.Parse(json); }
        catch (JsonException) { throw new AiException("Gemini sent an answer the app could not read. Try again."); }

        var block = root?["promptFeedback"]?["blockReason"]?.GetValue<string>();
        if (block != null)
            throw new AiException($"Gemini declined this request ({block}). Rephrase your message and try again.", 422);

        var candidate = root?["candidates"]?[0];
        var sb = new StringBuilder();
        if (candidate?["content"]?["parts"] is JsonArray parts)
            foreach (var part in parts)
                if (part?["text"] is JsonNode t) sb.Append(t.GetValue<string>());

        if (sb.Length == 0)
        {
            var reason = candidate?["finishReason"]?.GetValue<string>();
            throw new AiException(reason is "SAFETY" or "RECITATION" or "PROHIBITED_CONTENT"
                ? $"Gemini stopped without an answer ({reason}). Rephrase your message and try again."
                : "Gemini returned an empty answer. Try again.");
        }
        return sb.ToString();
    }

    private AiException MapError(HttpStatusCode status, string body)
    {
        string? message = null, code = null;
        try
        {
            var err = JsonNode.Parse(body)?["error"];
            message = err?["message"]?.GetValue<string>();
            code = err?["status"]?.GetValue<string>();
        }
        catch (JsonException) { /* not JSON */ }

        _log.LogWarning("Gemini returned {Status} {Code}: {Message}", (int)status, code, message);

        if (status == HttpStatusCode.TooManyRequests)
            return new AiException("Gemini's free usage limit was reached. Wait a minute and try again.", 429);
        if (status == HttpStatusCode.NotFound)
            return new AiException($"Gemini does not know the model \"{_options.Model}\". Set Gemini:Model to a current model name (see ai.google.dev/gemini-api/docs/models).", 503);
        if (status is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden ||
            (message?.Contains("API key", StringComparison.OrdinalIgnoreCase) ?? false))
            return new AiException("Gemini did not accept the API key. Check Gemini:ApiKey, and that the Gemini API is enabled for it.", 503);
        if ((int)status >= 500)
            return new AiException("Gemini is busy right now. Try again in a moment.", 503);
        return new AiException("Gemini could not process the request" + (message != null ? ": " + message : ".") , 502);
    }
}
