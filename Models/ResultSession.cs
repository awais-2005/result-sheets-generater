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
}

/// <summary>What the save endpoint returns: the database ids of the students, in the order they were sent.</summary>
public class SaveResultResponse
{
    public string Title { get; set; } = "";
    public List<SavedStudent> Students { get; set; } = new();
}

public record SavedStudent(string Id, string Cid);
