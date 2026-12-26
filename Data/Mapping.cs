using System.Text.Json;
using ResultSheetGenerator.Entities;
using ResultSheetGenerator.Models;

namespace ResultSheetGenerator.Data;

/// <summary>Converts between database entities and the plain models used by the browser, Calculator and ExcelExporter.</summary>
public static class Mapping
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static Dictionary<string, double> ParseMap(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return new();
        try { return JsonSerializer.Deserialize<Dictionary<string, double>>(json, Json) ?? new(); }
        catch (JsonException) { return new(); }
    }

    public static string ToJson(Dictionary<string, double>? map) => JsonSerializer.Serialize(map ?? new(), Json);

    public static string Cut(string? s, int max)
    {
        s = (s ?? "").Trim();
        return s.Length <= max ? s : s[..max];
    }

    // ------------------------------------------------------------ template

    public static Template ToModel(TemplateEntity e) => new()
    {
        Id = e.Id.ToString(),
        Name = e.Name,
        IsLab = e.IsLab,
        LabTemplateId = e.LabTemplateId?.ToString(),
        LabShare = e.LabShare,
        University = e.University, Faculty = e.Faculty, Department = e.Department,
        ClassName = e.ClassName, Semester = e.Semester, Batch = e.Batch, Session = e.Session,
        Subject = e.Subject, Teacher = e.Teacher, CrHrs = e.CrHrs,
        EvalWeight = e.EvalWeight, MidWeight = e.MidWeight, FinalWeight = e.FinalWeight, CloThreshold = e.CloThreshold,
        SectionMarks = ParseMap(e.SectionMarksJson),
        Clos = e.Clos.OrderBy(c => c.No).Select(c => new Clo
        {
            No = c.No,
            Plo = c.Plo,
            KindWeights = ParseMap(c.KindWeightsJson),
            Items = c.Items.OrderBy(i => i.Position).Select(i => new Item
            {
                Id = i.Id.ToString(), Kind = i.Kind, Name = i.Name, Max = i.Max
            }).ToList()
        }).ToList(),
        Grades = e.Grades.OrderBy(g => g.MinTotal).Select(g => new GradeBand { MinTotal = g.MinTotal, Grade = g.Grade }).ToList()
    };

    /// <summary>Copies the plain fields and rebuilds the CLOs, items and grade bands (new ids) from the model.</summary>
    public static void Apply(Template m, TemplateEntity e)
    {
        e.Name = Cut(m.Name, 200);
        e.IsLab = m.IsLab;
        e.LabTemplateId = !m.IsLab && Guid.TryParse(m.LabTemplateId, out var lab) ? lab : null;
        e.LabShare = m.LabShare;
        e.University = Cut(m.University, 200);
        e.Faculty = Cut(m.Faculty, 200);
        e.Department = Cut(m.Department, 200);
        e.ClassName = Cut(m.ClassName, 100);
        e.Semester = Cut(m.Semester, 100);
        e.Batch = Cut(m.Batch, 100);
        e.Session = Cut(m.Session, 100);
        e.Subject = Cut(m.Subject, 200);
        e.Teacher = Cut(m.Teacher, 150);
        e.CrHrs = Cut(m.CrHrs, 50);
        e.EvalWeight = m.EvalWeight;
        e.MidWeight = m.MidWeight;
        e.FinalWeight = m.FinalWeight;
        e.CloThreshold = m.CloThreshold;
        e.SectionMarksJson = ToJson(m.SectionMarks);
        e.UpdatedUtc = DateTime.UtcNow;
    }

    public static List<CloEntity> BuildClos(Template m) =>
        m.Clos.Select(c => new CloEntity
        {
            Id = Guid.NewGuid(),
            No = c.No,
            Plo = Cut(c.Plo, 100),
            KindWeightsJson = ToJson(c.KindWeights),
            Items = c.Items.Select((i, ix) => new ItemEntity
            {
                Id = Guid.NewGuid(), Position = ix, Kind = i.Kind, Name = Cut(i.Name, 150), Max = i.Max
            }).ToList()
        }).ToList();

    public static List<GradeBandEntity> BuildGrades(Template m) =>
        m.Grades.Select(g => new GradeBandEntity { MinTotal = g.MinTotal, Grade = Cut(g.Grade, 10) }).ToList();

    public static TemplateEntity FromModel(Template m, string ownerId, bool snapshot)
    {
        var e = new TemplateEntity { Id = Guid.NewGuid(), OwnerId = ownerId, IsSnapshot = snapshot, CreatedUtc = DateTime.UtcNow };
        Apply(m, e);
        e.Clos = BuildClos(m);
        e.Grades = BuildGrades(m);
        return e;
    }

    // ------------------------------------------------------------ result sheet

    public static ResultSession ToModel(ResultSessionEntity e)
    {
        var students = e.Students.OrderBy(s => s.Position).Select(s => new Student
        {
            Id = s.Id.ToString(),
            Roll = s.Roll,
            Name = s.Name,
            Marks = s.Marks.ToDictionary(m => m.ItemId.ToString(), m => (double?)m.Value)
        }).ToList();

        return new ResultSession
        {
            Id = e.Id.ToString(),
            Title = e.Title,
            TemplateId = (e.SourceTemplateId ?? e.TemplateId).ToString(),
            Template = e.Template != null ? ToModel(e.Template) : new Template(),
            Students = students,
            Highlights = e.HighlightsJson == null
                ? HighlightRule.Defaults()
                : System.Text.Json.JsonSerializer.Deserialize<List<HighlightRule>>(e.HighlightsJson) ?? HighlightRule.Defaults()
        };
    }
}
