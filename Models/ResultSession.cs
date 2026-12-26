namespace ResultSheetGenerator.Models;

public class Student
{
    /// <summary>Database id. Empty for a student that has not been saved yet.</summary>
    public string Id { get; set; } = "";
    /// <summary>Browser-side id, echoed back by the save endpoint so the page can match new rows to their database ids.</summary>
    public string Cid { get; set; } = "";
    public string Roll { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>itemId -> marks. Missing/null = skipped (absent / not taken).</summary>
    public Dictionary<string, double?> Marks { get; set; } = new();
}

/// <summary>A result sheet: a snapshot of a template plus the students and their marks.</summary>
public class ResultSession
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public string TemplateId { get; set; } = "";
    /// <summary>Snapshot of the template at creation time.</summary>
    public Template Template { get; set; } = new();
    public List<Student> Students { get; set; } = new();
    /// <summary>The teacher's colour rules for marks and totals; the first that matches wins.</summary>
    public List<HighlightRule> Highlights { get; set; } = HighlightRule.Defaults();
}

/// <summary>Colour a mark or total by its percentage of the maximum.</summary>
public class HighlightRule
{
    public static readonly string[] Ops = { "below", "atleast", "between" };
    public static readonly string[] Colors = { "red", "orange", "yellow", "green", "blue" };

    public string Op { get; set; } = "below";
    public double From { get; set; } = 50;
    /// <summary>Upper end of "between" (both ends included).</summary>
    public double? To { get; set; }
    public string Color { get; set; } = "red";

    public static List<HighlightRule> Defaults() => new() { new HighlightRule() };

    /// <summary>Null when the rules are fine, otherwise what the teacher has to fix.</summary>
    public static string? Problem(List<HighlightRule>? rules)
    {
        if (rules == null) return "No rules were sent.";
        if (rules.Count > 8) return "A sheet can have at most 8 highlight rules.";
        foreach (var r in rules)
        {
            if (r == null || !Ops.Contains(r.Op) || !Colors.Contains(r.Color)) return "A highlight rule has an unknown condition or colour.";
            if (!(r.From >= 0 && r.From <= 100)) return "Percentages must be from 0 to 100.";
            if (r.Op == "between" && !(r.To >= r.From && r.To <= 100)) return "In a \"between\" rule, the second percentage must be from the first one to 100.";
        }
        return null;
    }
}

/// <summary>What the save endpoint returns: the database ids of the students, in the order they were sent.</summary>
public class SaveResultResponse
{
    public string Title { get; set; } = "";
    public List<SavedStudent> Students { get; set; } = new();
}

public record SavedStudent(string Id, string Cid);
