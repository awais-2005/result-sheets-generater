using ResultSheetGenerator.Models;

namespace ResultSheetGenerator.Services;

public static class TemplateValidator
{
    public const double TotalMarks = 100;

    private static readonly Dictionary<string, string> Labels = new()
    {
        ["Quiz"] = "Quizzes", ["Assignment"] = "Assignments", ["Project"] = "Project",
        ["Presentation"] = "Presentation", ["Mid"] = "Mid term", ["Final"] = "Final term",
        ["LabTask"] = "Lab tasks", ["OpenEnded"] = "Open ended lab / project", ["LabFinal"] = "Final lab"
    };

    /// <summary>Returns one plain-language message per problem; an empty list means the template can be saved.</summary>
    public static List<string> Validate(Template t)
    {
        var errors = new List<string>();

        if (string.IsNullOrWhiteSpace(t.Name)) errors.Add("Enter a template name.");
        else if (t.Name.Trim().Length > 200) errors.Add("The template name can be at most 200 characters.");

        if (t.Clos.Count == 0) errors.Add("Add at least one CLO.");
        if (t.Clos.All(c => c.Items.Count == 0)) errors.Add("Add at least one assessment (a quiz, assignment, mid or final question).");

        if (t.Clos.SelectMany(c => c.Items).Any(i => Calculator.IsLabKind(i.Kind) != t.IsLab))
            errors.Add(t.IsLab ? "A lab template can only hold lab tasks, open ended lab and final lab items."
                               : "Lab items belong in the lab template, not in the theory template.");

        foreach (var c in t.Clos)
            foreach (var i in c.Items)
            {
                if (string.IsNullOrWhiteSpace(i.Name)) { errors.Add($"CLO {c.No} has an assessment without a name."); break; }
            }

        foreach (var i in t.Clos.SelectMany(c => c.Items))
        {
            if (double.IsNaN(i.Max) || double.IsInfinity(i.Max) || i.Max < 0)
                errors.Add($"\"{i.Name}\" has invalid max marks. Use a number of 0 or more.");
        }

        if (t.SectionMarks.Count > 0)
        {
            var total = t.SectionMarks.Values.Sum();
            if (Math.Abs(total - TotalMarks) > 1e-9)
                errors.Add($"The sections add up to {Math.Round(total, 2)} marks. They must total {TotalMarks}.");

            foreach (var (kind, label) in Labels)
            {
                var target = t.SectionMarks.TryGetValue(kind, out var v) ? v : 0;
                if (target < 0) errors.Add($"{label}: marks cannot be negative.");
                var items = t.Clos.SelectMany(c => c.Items).Where(i => i.Kind.ToString() == kind).ToList();
                var raw = items.Sum(i => i.Max);
                if (items.Count > 0 && target <= 0)
                    errors.Add($"{label} has {items.Count} item(s) but 0 marks in the distribution. Give the section some marks or remove its items.");
                if (target > 0 && items.Count == 0)
                    errors.Add($"{label} has {Math.Round(target, 2)} marks but no items. Add at least one item to it.");
                if (target > 0 && items.Count > 0 && raw <= 0)
                    errors.Add($"{label}: the items need max marks above 0 so they can be weighted.");
            }
        }
        return errors;
    }
}
