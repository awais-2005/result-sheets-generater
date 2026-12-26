using Microsoft.AspNetCore.Identity;
using ResultSheetGenerator.Models;

namespace ResultSheetGenerator.Entities;

// These classes are the SQLite database model (code first).
// The plain classes in /Models are what the browser sends and receives; Data/Mapping.cs converts between the two.

public class ApplicationUser : IdentityUser
{
    public string FullName { get; set; } = "";
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
}

public class TemplateEntity
{
    public Guid Id { get; set; }
    public string OwnerId { get; set; } = "";
    public ApplicationUser? Owner { get; set; }

    /// <summary>True for the private copy a result sheet keeps; those never show up in the template list.</summary>
    public bool IsSnapshot { get; set; }

    public string Name { get; set; } = "";
    public bool IsLab { get; set; }
    /// <summary>Theory template: the linked lab template (for a result sheet's copy, the lab's copy).</summary>
    public Guid? LabTemplateId { get; set; }
    public double LabShare { get; set; } = 25;
    public string University { get; set; } = "";
    public string Faculty { get; set; } = "";
    public string Department { get; set; } = "";
    public string ClassName { get; set; } = "";
    public string Semester { get; set; } = "";
    public string Batch { get; set; } = "";
    public string Session { get; set; } = "";
    public string Subject { get; set; } = "";
    public string Teacher { get; set; } = "";
    public string CrHrs { get; set; } = "";

    public double EvalWeight { get; set; }
    public double MidWeight { get; set; }
    public double FinalWeight { get; set; }
    public double CloThreshold { get; set; } = 50;

    /// <summary>Marks per section as JSON, e.g. {"Quiz":10,"Mid":25}. A tiny settings blob, so one column is enough.</summary>
    public string SectionMarksJson { get; set; } = "{}";

    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedUtc { get; set; } = DateTime.UtcNow;

    public List<CloEntity> Clos { get; set; } = new();
    public List<GradeBandEntity> Grades { get; set; } = new();
}

public class CloEntity
{
    public Guid Id { get; set; }
    public Guid TemplateId { get; set; }
    public TemplateEntity? Template { get; set; }
    public int No { get; set; }
    public string Plo { get; set; } = "";
    /// <summary>OBE weight overrides as JSON, e.g. {"Quiz":30}.</summary>
    public string KindWeightsJson { get; set; } = "{}";
    public List<ItemEntity> Items { get; set; } = new();
}

public class ItemEntity
{
    public Guid Id { get; set; }
    public Guid CloId { get; set; }
    public CloEntity? Clo { get; set; }
    public int Position { get; set; }
    public ItemKind Kind { get; set; }
    public string Name { get; set; } = "";
    public double Max { get; set; }
}

public class GradeBandEntity
{
    public int Id { get; set; }
    public Guid TemplateId { get; set; }
    public TemplateEntity? Template { get; set; }
    public double MinTotal { get; set; }
    public string Grade { get; set; } = "";
}

public class ResultSessionEntity
{
    public Guid Id { get; set; }
    public string OwnerId { get; set; } = "";
    public ApplicationUser? Owner { get; set; }
    public string Title { get; set; } = "";
    /// <summary>Highlight rules as JSON; null = the default (below 50% red).</summary>
    public string? HighlightsJson { get; set; }

    /// <summary>The template this sheet was started from (informational; the template may be edited or deleted later).</summary>
    public Guid? SourceTemplateId { get; set; }

    /// <summary>The sheet's own copy of the template.</summary>
    public Guid TemplateId { get; set; }
    public TemplateEntity? Template { get; set; }

    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedUtc { get; set; } = DateTime.UtcNow;

    public List<StudentEntity> Students { get; set; } = new();
    public List<ChatMessageEntity> Messages { get; set; } = new();
}

public class StudentEntity
{
    public Guid Id { get; set; }
    public Guid ResultSessionId { get; set; }
    public ResultSessionEntity? ResultSession { get; set; }
    public int Position { get; set; }
    public string Roll { get; set; } = "";
    public string Name { get; set; } = "";
    public List<StudentMarkEntity> Marks { get; set; } = new();
}

/// <summary>One entered mark. A missing row means "skipped" (absent / not taken), which is different from 0.</summary>
public class StudentMarkEntity
{
    public Guid StudentId { get; set; }
    public StudentEntity? Student { get; set; }
    public Guid ItemId { get; set; }
    public ItemEntity? Item { get; set; }
    public double Value { get; set; }
}

/// <summary>Assistant chat history of one result sheet, so the AI remembers what it already did.</summary>
public class ChatMessageEntity
{
    public Guid Id { get; set; }
    public Guid ResultSessionId { get; set; }
    public ResultSessionEntity? ResultSession { get; set; }
    /// <summary>"user" or "model".</summary>
    public string Role { get; set; } = "user";
    public string Text { get; set; } = "";
    /// <summary>For model messages that changed the sheet: what changed, and whether the teacher accepted or undid it.</summary>
    public string? ChangeSummary { get; set; }
    public string? ChangeStatus { get; set; }
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
}
