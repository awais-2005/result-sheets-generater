using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ClosedXML.Excel;
using ResultSheetGenerator.Data;
using ResultSheetGenerator.Models;

namespace ResultSheetGenerator.Services;

/// <summary>
/// The sheet assistant. It never edits the database: it tells the browser what to change (SheetOperation list),
/// and the browser applies it so the teacher can accept or undo it.
/// </summary>
public class AiAssistant
{
    private const long MaxUploadBytes = 10 * 1024 * 1024;
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web);

    private readonly GeminiService _gemini;
    private readonly ResultStore _results;
    private readonly ILogger<AiAssistant> _log;

    public AiAssistant(GeminiService gemini, ResultStore results, ILogger<AiAssistant> log)
    {
        _gemini = gemini;
        _results = results;
        _log = log;
    }

    // ------------------------------------------------------------------ chat

    public async Task<AiChatResponse> ChatAsync(string userId, Guid resultId, string message, IReadOnlyList<IFormFile> files, CancellationToken ct)
    {
        var sheet = await _results.GetAsync(userId, resultId) ?? throw new AiException("That result sheet no longer exists.", 404);

        var parts = new List<GeminiPart>();
        var userText = new StringBuilder(message.Trim());
        var attached = new List<string>();
        long total = 0;

        foreach (var file in files)
        {
            total += file.Length;
            if (total > MaxUploadBytes) throw new AiException("The attachments are larger than 10 MB in total. Send smaller files.", 413);
            if (file.Length == 0) throw new AiException($"\"{file.FileName}\" is empty.", 400);
            attached.Add(file.FileName);

            var ext = Path.GetExtension(file.FileName).ToLowerInvariant();
            if (ext is ".txt" or ".csv" or ".tsv" or ".md")
            {
                using var reader = new StreamReader(file.OpenReadStream(), Encoding.UTF8, true);
                var content = await reader.ReadToEndAsync(ct);
                if (content.Length > 200_000) throw new AiException($"\"{file.FileName}\" is too long. Send at most about 2000 lines at a time.", 413);
                userText.Append($"\n\n--- Attached file: {file.FileName} ---\n{content}");
            }
            else if (ext == ".xlsx")
            {
                userText.Append($"\n\n--- Attached Excel file: {file.FileName} ---\n{ReadWorkbook(file)}");
            }
            else if (MimeFor(ext) is string mime)
            {
                using var ms = new MemoryStream();
                await file.CopyToAsync(ms, ct);
                parts.Add(new GeminiPart(MimeType: mime, Data: ms.ToArray()));
                userText.Append($"\n\n(Attached {(mime == "application/pdf" ? "PDF" : "image")}: {file.FileName})");
            }
            else
            {
                throw new AiException($"\"{file.FileName}\" is a {(ext == "" ? "file without an extension" : ext + " file")}. Attach a CSV, XLSX, TXT, PDF or image.", 415);
            }
        }

        if (string.IsNullOrWhiteSpace(message) && files.Count == 0)
            throw new AiException("Type a message or attach a file first.", 400);

        parts.Insert(0, new GeminiPart(Text: userText.ToString()));

        var history = await _results.GetMessagesAsync(resultId, 16);
        var turns = BuildHistory(history);
        turns.Add(new GeminiTurn("user", parts));

        var raw = await _gemini.GenerateAsync(ChatSystemPrompt(sheet), MergeSameRole(turns), ChatSchema(), ct);
        _log.LogInformation("Gemini chat answer: {Raw}", raw);
        var parsed = ParseChat(raw);

        // Rules are worked out here, by the app, and become ordinary set_mark changes.
        var (operations, notes) = RuleEngine.Expand(sheet, parsed.Operations);
        parsed.Operations = operations;
        if (notes.Count > 0) parsed.Reply += " " + string.Join(" ", notes);

        var userRecord = message.Trim() + (attached.Count > 0 ? $"\n(Attached: {string.Join(", ", attached)})" : "");
        await _results.AddMessageAsync(resultId, "user", userRecord);
        var summary = parsed.Operations.Count > 0 ? $"{parsed.Operations.Count} change(s) proposed" : null;
        var id = await _results.AddMessageAsync(resultId, "model", parsed.Reply, summary, parsed.Operations.Count > 0 ? "pending" : null);
        parsed.MessageId = id.ToString();
        return parsed;
    }

    private static List<GeminiTurn> BuildHistory(List<AiHistoryMessage> history)
    {
        var turns = new List<GeminiTurn>();
        foreach (var m in history)
        {
            var text = m.Text;
            if (m.Role == "model" && !string.IsNullOrEmpty(m.ChangeSummary))
                text += $"\n[Sheet changes: {m.ChangeSummary}. Teacher's decision: {m.ChangeStatus ?? "pending"}]";
            turns.Add(new GeminiTurn(m.Role == "model" ? "model" : "user", new List<GeminiPart> { new(Text: text) }));
        }
        while (turns.Count > 0 && turns[0].Role != "user") turns.RemoveAt(0);
        return turns;
    }

    private static List<GeminiTurn> MergeSameRole(List<GeminiTurn> turns)
    {
        var merged = new List<GeminiTurn>();
        foreach (var t in turns)
        {
            if (merged.Count > 0 && merged[^1].Role == t.Role)
                merged[^1].Parts.AddRange(t.Parts);
            else
                merged.Add(new GeminiTurn(t.Role, new List<GeminiPart>(t.Parts)));
        }
        return merged;
    }

    private static string ChatSystemPrompt(ResultSession sheet)
    {
        var t = sheet.Template;
        var items = Calculator.SheetItems(t);
        var sb = new StringBuilder();
        sb.AppendLine("You are the assistant built into \"Result Sheet Generator\", a marks-entry tool for university teachers.");
        sb.AppendLine("You edit the open result sheet by returning OPERATIONS. The app applies them to the grid, and the teacher can accept or undo the change.");
        sb.AppendLine("Never claim you changed something unless it is in your operations list.");
        sb.AppendLine();
        sb.AppendLine($"SHEET: {sheet.Title}. Subject: {t.Subject}. Class: {t.ClassName}. Semester: {t.Semester}.");
        sb.AppendLine("ASSESSMENT ITEMS (columns of the grid). Use these names exactly, in the \"item\" field:");
        foreach (var x in items)
            sb.AppendLine($"- \"{x.Label}\" ({(x.Lab ? "LAB" : "theory")}, type {x.Ref.Item.Kind}, CLO {x.Ref.Clo.No}, max {Fmt(x.Ref.Item.Max)})");
        if (items.Any(x => x.Lab) && items.Any(x => !x.Lab))
        {
            sb.AppendLine($"This course has a linked lab: the lab is {Fmt(t.LabShare)}% of the course total. The same students have theory and lab marks.");
            sb.AppendLine("When the teacher says \"lab\" or \"theory\", limit the operation with kind \"lab\" or \"theory\" (works for set_full_marks, fill_empty, clear_mark, adjust_marks, scale_marks, make_pass).");
        }
        sb.AppendLine();
        sb.AppendLine($"STUDENTS NOW IN THE SHEET ({sheet.Students.Count}). Format: roll | name | entered marks. Blank = not entered.");
        if (sheet.Students.Count == 0) sb.AppendLine("(none yet)");
        var nameById = items.ToDictionary(x => x.Ref.Item.Id, x => x.Label);
        foreach (var s in sheet.Students.Take(500))
        {
            var marks = s.Marks.Where(kv => kv.Value.HasValue && nameById.ContainsKey(kv.Key))
                .Select(kv => $"{nameById[kv.Key]}={Fmt(kv.Value!.Value)}");
            sb.AppendLine($"{s.Roll} | {s.Name} | {string.Join(", ", marks)}");
        }
        if (sheet.Students.Count > 500) sb.AppendLine($"(… and {sheet.Students.Count - 500} more)");
        sb.AppendLine();
        AppendResults(sb, sheet);
        sb.AppendLine("""
OPERATIONS (field "op"):
- add_student: roll AND name (always fill both when the teacher gave them), plus either marks [{item, mark}] for the marks given, or full_marks true when the teacher says full/maximum marks in everything. Use it for every new student.
- update_student: identify with roll or name; set new_roll and/or new_name.
- remove_student: identify with roll or name.
- set_mark: identify the student with roll (preferred) or name; item; mark.
- set_mark_all: item; mark. Gives that mark to every student currently in the sheet (overwrites existing marks).
- fill_empty: mark; item optional; roll/name optional. Puts that mark ONLY into cells that are currently empty. With no item it covers every item; with no roll and no name it covers every student. Use it for "fill the empty/blank cells with 0".
- set_full_marks: item optional. With roll or name it affects that student; with NEITHER roll nor name it affects EVERY student in the sheet. Gives the item's maximum, or the maximum in EVERY item when item is empty. Use it for "full marks" / "maximum marks".
- clear_mark: item and/or a student (roll or name). Item only = clear that item for everyone; student only = clear all that student's marks; both = clear one cell. No item and no student = clear every mark in the sheet.
- adjust_marks: amount (negative to subtract); unit "marks" (default) or "percent_of_max" (percent of each item's own maximum). Scope: item, kind (Quiz/Assignment/Project/Presentation/Mid/Final/LabTask/OpenEnded/LabFinal/theory/lab), roll or name, all optional; nothing given = every entered mark of every student. Blank cells stay blank; results are kept between 0 and the item's max. Use it for "add 2 marks to everyone in quiz 1", "give everybody 5% more".
- scale_marks: factor (1.1 = 10% more, 0.9 = 10% less); same optional scope as adjust_marks.
- make_pass: raises the entered marks of students so they reach a pass, giving EVERY assessment the same increase (the same percent of its maximum), as little as needed. target: "overall" (total reaches the pass mark), "clo" (every CLO achieved), "plo" (every PLO reaches the CLO threshold) or "all" (all three). Optional: roll or name (one student; otherwise every student who currently falls short), threshold (percent to reach instead of the template's own), max_boost (never raise an assessment by more than this percent of its maximum), kind or item (raise only those). Use it for "make all failed students pass", "pass everyone in all CLOs, PLOs and overall". The numbers are worked out by the app: never compute them yourself.
- rule: change the marks of students picked by conditions. Use it for any "whoever has X, do Y" request. The app does all the maths.
  "where": list of {scope, unit, cmp, value}; cmp is < <= > >= == !=; unit is "percent" or "marks". "match": "all" (default) or "any".
  "change": {action, scope, unit, value}. action: raise_to / lower_to (move the scope's combined value to the target, as little as needed), set_to / add (each mark in the scope; percent means percent of that item's max), multiply (value is the factor).
  scope is an exact item name, a type (Mid, Final, Quiz, Assignment, Project, LabTask...), "theory", "lab", "total" or "clo:N". "lab", "theory" and "total" are out of 100.
  roll or name may limit it to one student. A rule reads the marks already in the sheet, not changes from other operations in this same answer.
- remove_duplicates: removes later students that repeat an earlier roll number.
- format_names: style "title" (Ali Khan), "upper" or "lower"; roll or name to limit it, otherwise all students.
- sort_students: sort_by "roll", "name" or "total" (total marks); order "asc" (default) or "desc".

EXAMPLES (answer in this shape):
Teacher: "who ever have 70+ in lab and have below 50% in mid, increase till 50% of mid"
{"reply":"Raising Mid to 50% for students with 70 or more in lab and below 50% in Mid.","operations":[{"op":"rule","where":[{"scope":"lab","unit":"percent","cmp":">=","value":70},{"scope":"Mid","unit":"percent","cmp":"<","value":50}],"change":{"action":"raise_to","scope":"Mid","unit":"percent","value":50}}]}
Teacher: "add a student named M. Maaz, roll 2258035, full marks in everything"
{"reply":"Added M. Maaz (roll 2258035) with full marks.","operations":[{"op":"add_student","roll":"2258035","name":"M. Maaz","full_marks":true}]}
Teacher: "Sara Ahmed roll 12 got 8 in quiz 1 and 20 in mid"
{"reply":"Added Sara Ahmed with 2 marks.","operations":[{"op":"add_student","roll":"12","name":"Sara Ahmed","marks":[{"item":"<exact quiz 1 item name>","mark":8},{"item":"<exact mid item name>","mark":20}]}]}
Every add_student operation carries the roll AND the name AND the marks in the same operation. Never add a student with only a roll when a name was given.

RULES:
- "Full marks", "full in everything", "maximum" means each item's own max (see the item list). Never write the numbers yourself for that: use full_marks true (add_student) or set_full_marks.
- A new student in one sentence ("add M. Maaz, roll 2258035, full marks") is ONE add_student operation containing roll, name and the marks or full_marks.
- Marks must be from 0 to the item's max. A mark above the max is a mistake: do not apply it, mention it in your reply and ask.
- Absent or "not taken" means leave the cell blank (do not use 0). Use 0 only when the teacher says zero.
- To answer questions (who failed, averages, top students) use CURRENT RESULTS and return no operations. Never invent numbers.
- Use make_pass only when the goal is passing (overall, CLO or PLO). A request with its own condition or target (for example "up to 50% of mid") is a rule, not make_pass.
- If no operation or rule can express a request (for example "top 5 students" or a comparison with the class average), work it out from the marks listed above and return one set_mark for every cell to change. Say in the reply that the teacher should check these numbers. Never refuse only because there is no matching operation.
- You CAN act on the whole sheet at once (fill_empty, set_mark_all, set_full_marks, clear_mark, sort_students). Never say you cannot do something in bulk: choose the matching operation.
- Never invent students, rolls or marks. If a roll number, name or item is missing or ambiguous, do not guess: leave that part out and ask in your reply.
- Keep roll numbers exactly as written, as text. Turn spoken digits into numerals ("two two five eight" -> "2258").
- A student already in the sheet (same roll) must not be added again: use set_mark / update_student instead.
- For a pasted or attached list of students (names and rolls), add_student for each one. For a table with marks, include them in marks.
- If the teacher only asks a question or chats, return an empty operations list and answer in "reply".
- "reply" is one to three short sentences, plain language, saying what you did, and anything you skipped and why. Mirror the teacher's language.
""");
        return sb.ToString();
    }

    /// <summary>Live results for the current marks, so the assistant can answer "who failed CLO 2?" without guessing.</summary>
    private static void AppendResults(StringBuilder sb, ResultSession sheet)
    {
        var t = sheet.Template;
        if (sheet.Students.Count == 0) return;
        try
        {
            var calc = Calculator.Calculate(t, sheet.Students);
            var pass = Calculator.PassMark(t);
            var itemCount = Calculator.SheetItems(t).Count;
            sb.AppendLine($"CURRENT RESULTS (calculated by the app from the marks above; blank marks count as 0 in totals). Pass mark: {Fmt(pass)} total. CLO achieved at {Fmt(t.CloThreshold)}%. Format: roll | name | entered/{itemCount} | total (grade) | CLOs achieved Y/N | PLO %.");
            var n = 0;
            foreach (var (s, c) in sheet.Students.Zip(calc.Students))
            {
                if (++n > 300) { sb.AppendLine($"(… and {sheet.Students.Count - 300} more)"); break; }
                var entered = s.Marks.Count(kv => kv.Value.HasValue);
                var clos = string.Join(" ", c.Clos.Select(x => $"C{x.No}{x.Achieved}"));
                var plos = string.Join(" ", c.Plos.Select(kv => $"{kv.Key}={Fmt(kv.Value)}"));
                if (c.Lab != null)
                {
                    clos += " lab: " + string.Join(" ", c.Lab.Clos.Select(x => $"C{x.No}{x.Achieved}"));
                    plos += $" theory={Fmt(c.Total)}/100 lab={Fmt(c.Lab.Total)}/100 lab " + string.Join(" ", c.Lab.Plos.Select(kv => $"{kv.Key}={Fmt(kv.Value)}"));
                }
                sb.AppendLine($"{s.Roll} | {s.Name} | {entered}/{itemCount} | {Fmt(c.TotalRounded)} ({c.Grade}) | {clos} | {plos}");
            }
            var failing = calc.Students.Count(c => c.TotalRounded < pass);
            sb.AppendLine($"Students below the pass mark: {failing} of {calc.Students.Count}.");
        }
        catch (Exception)
        {
            sb.AppendLine("(Live results are not available for this sheet.)");
        }
        sb.AppendLine();
    }

    private static JsonNode ChatSchema() => JsonNode.Parse("""
{
  "type": "OBJECT",
  "properties": {
    "reply": { "type": "STRING" },
    "operations": {
      "type": "ARRAY",
      "items": {
        "type": "OBJECT",
        "properties": {
          "op": { "type": "STRING", "enum": ["add_student","update_student","remove_student","set_mark","set_mark_all","fill_empty","set_full_marks","adjust_marks","scale_marks","make_pass","rule","clear_mark","sort_students","remove_duplicates","format_names"] },
          "roll": { "type": "STRING", "nullable": true, "description": "Roll number of the student, as text." },
          "name": { "type": "STRING", "nullable": true, "description": "Full name of the student, exactly as the teacher said it. Always fill it for add_student when a name was given." },
          "new_roll": { "type": "STRING", "nullable": true, "description": "update_student only: the corrected roll number." },
          "new_name": { "type": "STRING", "nullable": true, "description": "update_student only: the corrected name." },
          "item": { "type": "STRING", "nullable": true, "description": "Exact assessment item name from the list." },
          "mark": { "type": "NUMBER", "nullable": true, "description": "Marks obtained, between 0 and the item's max." },
          "full_marks": { "type": "BOOLEAN", "nullable": true, "description": "add_student: true when the teacher gave the maximum in every item." },
          "marks": {
            "type": "ARRAY", "nullable": true,
            "items": { "type": "OBJECT", "properties": { "item": { "type": "STRING" }, "mark": { "type": "NUMBER" } }, "required": ["item", "mark"] }
          },
          "sort_by": { "type": "STRING", "nullable": true, "description": "sort_students: roll, name or total." },
          "order": { "type": "STRING", "nullable": true, "description": "sort_students: asc or desc." },
          "amount": { "type": "NUMBER", "nullable": true, "description": "adjust_marks: amount to add (negative to subtract)." },
          "unit": { "type": "STRING", "nullable": true, "description": "adjust_marks: marks or percent_of_max." },
          "factor": { "type": "NUMBER", "nullable": true, "description": "scale_marks: multiplier, 1.1 = +10%." },
          "kind": { "type": "STRING", "nullable": true, "description": "Limit to Quiz, Assignment, Project, Presentation, Mid, Final, LabTask, OpenEnded, LabFinal, theory or lab." },
          "target": { "type": "STRING", "nullable": true, "description": "make_pass: overall, clo, plo or all." },
          "threshold": { "type": "NUMBER", "nullable": true, "description": "make_pass: percent to reach instead of the template's own." },
          "max_boost": { "type": "NUMBER", "nullable": true, "description": "make_pass: largest allowed increase, in percent of an item's maximum." },
          "style": { "type": "STRING", "nullable": true, "description": "format_names: title, upper or lower." },
          "match": { "type": "STRING", "nullable": true, "description": "rule: all or any." },
          "where": {
            "type": "ARRAY", "nullable": true,
            "items": { "type": "OBJECT", "properties": { "scope": { "type": "STRING" }, "unit": { "type": "STRING", "enum": ["percent","marks"] }, "cmp": { "type": "STRING", "enum": ["<","<=",">",">=","==","!="] }, "value": { "type": "NUMBER" } }, "required": ["scope", "unit", "cmp", "value"] }
          },
          "change": {
            "type": "OBJECT", "nullable": true,
            "properties": { "action": { "type": "STRING", "enum": ["raise_to","lower_to","set_to","add","multiply"] }, "scope": { "type": "STRING" }, "unit": { "type": "STRING", "enum": ["percent","marks"] }, "value": { "type": "NUMBER" } },
            "required": ["action", "scope", "unit", "value"]
          }
        },
        "propertyOrdering": ["op", "roll", "name", "full_marks", "marks", "item", "mark", "new_roll", "new_name", "kind", "amount", "unit", "factor", "target", "threshold", "max_boost", "style", "sort_by", "order", "match", "where", "change"],
        "required": ["op"]
      }
    }
  },
  "required": ["reply", "operations"]
}
""")!;

    private static AiChatResponse ParseChat(string raw)
    {
        try
        {
            var json = StripFences(raw);
            var parsed = JsonSerializer.Deserialize<AiChatResponse>(json, JsonOpts);
            if (parsed == null) throw new JsonException("empty");
            parsed.Reply = string.IsNullOrWhiteSpace(parsed.Reply) ? "Done." : parsed.Reply.Trim();
            parsed.Operations ??= new();
            parsed.Operations = parsed.Operations.Where(o => !string.IsNullOrWhiteSpace(o.Op)).ToList();
            return parsed;
        }
        catch (JsonException)
        {
            throw new AiException("The assistant's answer could not be read. Try rephrasing your request.");
        }
    }

    // ------------------------------------------------------------------ voice

    /// <summary>Step 2 of the voice flow: turn a raw speech-to-text transcript into clean, line-per-student text the teacher can check.</summary>
    public async Task<string> CleanTranscriptAsync(string userId, Guid resultId, string text, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(text)) throw new AiException("There is no text to clean up. Record something first.", 400);
        if (text.Length > 20000) throw new AiException("That recording is too long. Dictate fewer students at a time.", 413);

        var sheet = await _results.GetAsync(userId, resultId) ?? throw new AiException("That result sheet no longer exists.", 404);
        var items = Calculator.SheetItems(sheet.Template);

        var sb = new StringBuilder();
        sb.AppendLine("A teacher dictated marks and student details into a mark sheet. The text below is a raw speech-to-text transcript.");
        sb.AppendLine("Rewrite it as clean, structured text the teacher can proofread. Rules:");
        sb.AppendLine("- One student per line, like: Roll 2258035, Ayesha Siddiqui, Quiz 1: 8, Mid Q1: 20");
        sb.AppendLine("- Turn spoken numbers into digits (\"eight out of ten\" -> 8, \"two two five eight\" -> 2258).");
        sb.AppendLine("- Fix obvious mishearings using the item names and existing student names below.");
        sb.AppendLine("- Keep phrases such as \"full marks\" or \"maximum in everything\" exactly as the teacher said them; do not turn them into numbers.");
        sb.AppendLine("- Keep instructions that are not student data (for example \"remove roll 12\" or \"give everyone 10 in quiz 1\") as their own short line.");
        sb.AppendLine("- Do not add, guess or complete anything that was not said. Keep the teacher's words if unsure.");
        sb.AppendLine("Assessment items: " + string.Join("; ", items.Select(x => $"{x.Label} (max {Fmt(x.Ref.Item.Max)})")));
        if (sheet.Students.Count > 0)
            sb.AppendLine("Students already in the sheet: " + string.Join("; ", sheet.Students.Take(200).Select(s => $"{s.Roll} {s.Name}")));
        sb.AppendLine("Return JSON with a single field \"text\".");

        var schema = JsonNode.Parse("""{"type":"OBJECT","properties":{"text":{"type":"STRING"}},"required":["text"]}""")!;
        var turns = new[] { new GeminiTurn("user", new List<GeminiPart> { new(Text: "TRANSCRIPT:\n" + text.Trim()) }) };
        var raw = await _gemini.GenerateAsync(sb.ToString(), turns, schema, ct, 0.1);

        try
        {
            var cleaned = JsonNode.Parse(StripFences(raw))?["text"]?.GetValue<string>();
            if (!string.IsNullOrWhiteSpace(cleaned)) return cleaned.Trim();
        }
        catch (JsonException) { /* fall through */ }
        throw new AiException("The cleaned-up text could not be read. Try recording again.");
    }

    /// <summary>Fallback speech-to-text with Gemini, for browsers without built-in speech recognition (Firefox).</summary>
    public async Task<string> TranscribeAsync(IFormFile audio, string? language, CancellationToken ct)
    {
        if (audio.Length == 0) throw new AiException("The recording is empty. Hold the microphone button while you speak.", 400);
        if (audio.Length > MaxUploadBytes) throw new AiException("That recording is too long. Keep each recording under a few minutes.", 413);

        var mime = (audio.ContentType ?? "").Split(';')[0].Trim().ToLowerInvariant();
        if (!mime.StartsWith("audio/")) mime = "audio/webm";

        using var ms = new MemoryStream();
        await audio.CopyToAsync(ms, ct);

        var system = "Transcribe the audio exactly as spoken. A teacher is dictating student roll numbers, names and marks. " +
                     "Write numbers as digits. The speech may be English, Urdu or a mix: write Urdu or Hindi words in English letters. " +
                     "Return only the transcript text, nothing else." +
                     (string.IsNullOrWhiteSpace(language) ? "" : $" Expected language: {language}.");
        var turns = new[] { new GeminiTurn("user", new List<GeminiPart> { new(Text: "Transcribe this recording."), new(MimeType: mime, Data: ms.ToArray()) }) };
        var text = (await _gemini.GenerateAsync(system, turns, null, ct, 0)).Trim();
        if (text.Length == 0) throw new AiException("Nothing was heard in the recording. Try again closer to the microphone.", 422);
        return text;
    }

    // ------------------------------------------------------------------ helpers

    private static string Fmt(double v) => v.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);

    private static string StripFences(string raw)
    {
        var s = raw.Trim();
        if (s.StartsWith("```"))
        {
            var nl = s.IndexOf('\n');
            if (nl > 0) s = s[(nl + 1)..];
            if (s.EndsWith("```")) s = s[..^3];
        }
        return s.Trim();
    }

    private static string? MimeFor(string ext) => ext switch
    {
        ".png" => "image/png",
        ".jpg" or ".jpeg" => "image/jpeg",
        ".webp" => "image/webp",
        ".heic" => "image/heic",
        ".pdf" => "application/pdf",
        _ => null
    };

    private static string ReadWorkbook(IFormFile file)
    {
        try
        {
            using var stream = file.OpenReadStream();
            using var wb = new XLWorkbook(stream);
            var sb = new StringBuilder();
            foreach (var ws in wb.Worksheets.Take(3))
            {
                var used = ws.RangeUsed();
                if (used == null) continue;
                sb.AppendLine($"# Sheet: {ws.Name}");
                foreach (var row in used.Rows().Take(2000))
                    sb.AppendLine(string.Join("\t", row.Cells().Select(c => c.GetFormattedString())));
            }
            if (sb.Length == 0) throw new AiException($"\"{file.FileName}\" has no data in it.", 400);
            return sb.ToString();
        }
        catch (AiException) { throw; }
        catch (Exception)
        {
            throw new AiException($"\"{file.FileName}\" could not be read as an Excel workbook. Save it as .xlsx or CSV and try again.", 400);
        }
    }
}
