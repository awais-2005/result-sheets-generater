namespace ResultSheetGenerator.Models;

// The classes in this folder are the shapes the browser sends and receives, and what Calculator and ExcelExporter work on.
// The database tables (code first) are defined in /Entities; Data/Mapping.cs converts between the two.

public enum ItemKind { Quiz, Assignment, Project, Presentation, Mid, Final }

/// <summary>One assessed thing: a quiz, an assignment, a mid question, a final question...</summary>
public class Item
{
    public string Id { get; set; } = "";
    public ItemKind Kind { get; set; }
    public string Name { get; set; } = "";
    public double Max { get; set; }
}

public class Clo
{
    public int No { get; set; }
    public string Plo { get; set; } = "";
    public List<Item> Items { get; set; } = new();

    /// <summary>OBE % weight overrides, keyed by ItemKind name. Missing key = auto-calculated.</summary>
    public Dictionary<string, double> KindWeights { get; set; } = new();
}

public class GradeBand
{
    public double MinTotal { get; set; }   // applies to the ROUNDED total
    public string Grade { get; set; } = "";
}

public class Template
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";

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

    public double EvalWeight { get; set; } = 25;
    public double MidWeight { get; set; } = 25;
    public double FinalWeight { get; set; } = 50;
    public double CloThreshold { get; set; } = 50;

    /// <summary>
    /// Marks given to each assessment type (Quiz, Assignment, Project, Presentation, Mid, Final); they total 100.
    /// The items of a type may add up to more or less than this. Their marks are then scaled to it by weight
    /// (four 10-mark quizzes in a 10-mark section: each quiz counts for 2.5).
    /// </summary>
    public Dictionary<string, double> SectionMarks { get; set; } = new();

    public List<Clo> Clos { get; set; } = new();
    public List<GradeBand> Grades { get; set; } = new();
}
