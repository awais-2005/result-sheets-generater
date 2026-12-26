using System.Text.Json.Serialization;

namespace ResultSheetGenerator.Models;

/// <summary>One edit to the sheet, proposed by the assistant. The browser applies these and the teacher accepts or undoes them.</summary>
public class SheetOperation
{
    /// <summary>add_student, update_student, remove_student, set_mark, set_mark_all, fill_empty, set_full_marks, adjust_marks, scale_marks, make_pass, clear_mark, sort_students, remove_duplicates, format_names.</summary>
    [JsonPropertyName("op")] public string Op { get; set; } = "";
    [JsonPropertyName("roll")] public string? Roll { get; set; }
    [JsonPropertyName("name")] public string? Name { get; set; }
    [JsonPropertyName("new_roll")] public string? NewRoll { get; set; }
    [JsonPropertyName("new_name")] public string? NewName { get; set; }
    [JsonPropertyName("item")] public string? Item { get; set; }
    [JsonPropertyName("mark")] public double? Mark { get; set; }
    [JsonPropertyName("marks")] public List<MarkEntry>? Marks { get; set; }
    [JsonPropertyName("sort_by")] public string? SortBy { get; set; }
    /// <summary>add_student: give the new student the maximum in every item ("full marks in everything").</summary>
    [JsonPropertyName("full_marks")] public bool? FullMarks { get; set; }
    /// <summary>adjust_marks: how much to add (negative to subtract), in "unit".</summary>
    [JsonPropertyName("amount")] public double? Amount { get; set; }
    /// <summary>adjust_marks: "marks" (default) or "percent_of_max".</summary>
    [JsonPropertyName("unit")] public string? Unit { get; set; }
    /// <summary>scale_marks: multiply by this factor (1.1 = +10%).</summary>
    [JsonPropertyName("factor")] public double? Factor { get; set; }
    /// <summary>Limit to one assessment type: Quiz, Assignment, Project, Presentation, Mid or Final.</summary>
    [JsonPropertyName("kind")] public string? Kind { get; set; }
    /// <summary>make_pass: overall, clo, plo or all.</summary>
    [JsonPropertyName("target")] public string? Target { get; set; }
    /// <summary>make_pass: percentage to reach instead of the template's own pass mark / CLO threshold.</summary>
    [JsonPropertyName("threshold")] public double? Threshold { get; set; }
    /// <summary>make_pass: never raise an assessment by more than this many percent of its maximum.</summary>
    [JsonPropertyName("max_boost")] public double? MaxBoost { get; set; }
    /// <summary>format_names: title, upper or lower.</summary>
    [JsonPropertyName("style")] public string? Style { get; set; }
    /// <summary>sort_students: asc (default) or desc.</summary>
    [JsonPropertyName("order")] public string? Order { get; set; }
    /// <summary>rule: which students. Empty = everyone.</summary>
    [JsonPropertyName("where")] public List<RuleCondition>? Where { get; set; }
    /// <summary>rule: "all" (default) or "any" of the conditions.</summary>
    [JsonPropertyName("match")] public string? Match { get; set; }
    /// <summary>rule: what to do with the matching students' marks.</summary>
    [JsonPropertyName("change")] public RuleChange? Change { get; set; }
}

public class RuleCondition
{
    [JsonPropertyName("scope")] public string Scope { get; set; } = "";
    [JsonPropertyName("unit")] public string? Unit { get; set; }
    [JsonPropertyName("cmp")] public string Cmp { get; set; } = "";
    [JsonPropertyName("value")] public double Value { get; set; }
}

public class RuleChange
{
    [JsonPropertyName("action")] public string? Action { get; set; }
    [JsonPropertyName("scope")] public string Scope { get; set; } = "";
    [JsonPropertyName("unit")] public string? Unit { get; set; }
    [JsonPropertyName("value")] public double Value { get; set; }
}

public class MarkEntry
{
    [JsonPropertyName("item")] public string Item { get; set; } = "";
    [JsonPropertyName("mark")] public double? Mark { get; set; }
}

public class AiChatResponse
{
    [JsonPropertyName("messageId")] public string MessageId { get; set; } = "";
    [JsonPropertyName("reply")] public string Reply { get; set; } = "";
    [JsonPropertyName("operations")] public List<SheetOperation> Operations { get; set; } = new();
}

public class AiHistoryMessage
{
    public string Id { get; set; } = "";
    public string Role { get; set; } = "";
    public string Text { get; set; } = "";
    public string? ChangeSummary { get; set; }
    public string? ChangeStatus { get; set; }
}

public class OutcomeRequest
{
    public string Status { get; set; } = "";      // accepted | undone | applied
    public string? Summary { get; set; }
}

public class CleanTranscriptRequest
{
    public string ResultId { get; set; } = "";
    public string Text { get; set; } = "";
}
