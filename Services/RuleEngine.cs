using ResultSheetGenerator.Models;

namespace ResultSheetGenerator.Services;

/// <summary>
/// Runs "rule" operations: the assistant says WHO (conditions) and WHAT (the change), the app does the maths.
/// Each rule is turned into plain set_mark operations, so the browser can apply and undo them as usual.
/// </summary>
public static class RuleEngine
{
    private const double Step = 0.5;

    public static (List<SheetOperation> Operations, List<string> Notes) Expand(ResultSession sheet, IEnumerable<SheetOperation> operations)
    {
        var items = Calculator.SheetItems(sheet.Template);
        // A working copy, so a second rule sees what the first one changed.
        var students = sheet.Students.Select(s => new Student { Roll = s.Roll, Name = s.Name, Marks = new(s.Marks) }).ToList();
        var result = new List<SheetOperation>();
        var notes = new List<string>();

        foreach (var op in operations)
        {
            if (op.Op != "rule") { result.Add(op); continue; }
            var change = op.Change;
            if (change == null) { notes.Add("A rule had no change in it, so it was skipped."); continue; }

            var action = change.Action?.ToLowerInvariant() ?? "";
            if (action is not ("raise_to" or "lower_to" or "set_to" or "add" or "multiply"))
            { notes.Add($"Unknown action \"{change.Action}\", so nothing was changed."); continue; }

            var conditions = op.Where ?? new();
            var unknown = conditions.Select(c => c.Scope).Append(change.Scope)
                .FirstOrDefault(scope => !IsKnown(sheet.Template, items, scope));
            if (unknown != null) { notes.Add($"I could not find \"{unknown}\" in this sheet, so nothing was changed."); continue; }

            var targets = Cells(items, change.Scope);
            if (targets.Count == 0) { notes.Add($"\"{change.Scope}\" has no mark columns to change."); continue; }

            int matched = 0, changed = 0, blank = 0, short_ = 0;
            foreach (var s in students)
            {
                if (!string.IsNullOrWhiteSpace(op.Roll) && !string.Equals(s.Roll.Trim(), op.Roll.Trim(), StringComparison.OrdinalIgnoreCase)) continue;
                if (!string.IsNullOrWhiteSpace(op.Name) && !string.Equals(s.Name.Trim(), op.Name.Trim(), StringComparison.OrdinalIgnoreCase)) continue;

                var checks = conditions.Select(c => Compare(Measure(sheet.Template, items, s, c.Scope, c.Unit), c.Cmp, c.Value)).ToList();
                var ok = checks.Count == 0 || (op.Match == "any" ? checks.Any(x => x) : checks.All(x => x));
                if (!ok) continue;
                matched++;

                var before = new Dictionary<string, double?>(s.Marks);
                if (action != "set_to" && !targets.Any(t => Has(s, t.Ref.Item))) { blank++; continue; }

                if (action is "raise_to" or "lower_to")
                {
                    var up = action == "raise_to";
                    double Now() => Measure(sheet.Template, items, s, change.Scope, change.Unit);
                    while (up ? Now() < change.Value - 1e-9 : Now() > change.Value + 1e-9)
                    {
                        // Move the weakest (or, when lowering, the strongest) entered mark that still has room.
                        var cell = targets.Select(t => t.Ref.Item)
                            .Where(i => Has(s, i) && (up ? s.Marks[i.Id] < i.Max : s.Marks[i.Id] > 0))
                            .OrderBy(i => (up ? 1 : -1) * s.Marks[i.Id]!.Value / Math.Max(i.Max, 1e-9))
                            .FirstOrDefault();
                        if (cell == null) { short_++; break; }
                        s.Marks[cell.Id] = Math.Round(Math.Clamp(s.Marks[cell.Id]!.Value + (up ? Step : -Step), 0, cell.Max), 2);
                    }
                }
                else
                {
                    foreach (var t in targets)
                    {
                        var i = t.Ref.Item;
                        if (action != "set_to" && !Has(s, i)) continue;
                        var amount = change.Unit == "percent" && action != "multiply" ? change.Value / 100 * i.Max : change.Value;
                        var v = action switch
                        {
                            "set_to" => amount,
                            "add" => s.Marks[i.Id]!.Value + amount,
                            _ => s.Marks[i.Id]!.Value * amount
                        };
                        s.Marks[i.Id] = Math.Round(Math.Clamp(v, 0, i.Max), 2);
                    }
                }

                var edits = targets.Where(t => s.Marks.GetValueOrDefault(t.Ref.Item.Id) != before.GetValueOrDefault(t.Ref.Item.Id)).ToList();
                if (edits.Count == 0) continue;
                changed++;
                result.AddRange(edits.Select(t => new SheetOperation
                {
                    Op = "set_mark", Roll = s.Roll, Name = s.Name, Item = t.Label, Mark = s.Marks[t.Ref.Item.Id]
                }));
            }

            var note = $"{matched} student(s) matched the rule, {changed} changed.";
            if (blank > 0) note += $" {blank} had no marks entered there, so they were left blank.";
            if (short_ > 0) note += $" {short_} could not fully reach the target.";
            notes.Add(note);
        }
        return (result, notes);
    }

    private static bool Has(Student s, Item i) => s.Marks.TryGetValue(i.Id, out var v) && v.HasValue;

    private static bool Is(string scope, string name) => string.Equals(scope, name, StringComparison.OrdinalIgnoreCase);

    /// <summary>The mark columns behind a scope: one item, a type (Mid, Quiz…), theory, lab, total or clo:N.</summary>
    private static List<(ItemRef Ref, string Label, bool Lab)> Cells(List<(ItemRef Ref, string Label, bool Lab)> items, string scope)
    {
        var exact = items.Where(x => Is(scope, x.Label)).ToList();
        if (exact.Count > 0) return exact;
        if (Is(scope, "total")) return items;
        if (Is(scope, "lab")) return items.Where(x => x.Lab).ToList();
        if (Is(scope, "theory")) return items.Where(x => !x.Lab).ToList();
        if (scope.StartsWith("clo:", StringComparison.OrdinalIgnoreCase))
            return items.Where(x => !x.Lab && x.Ref.Clo.No.ToString() == scope[4..].Trim()).ToList();
        return items.Where(x => Is(scope, x.Ref.Item.Kind.ToString())).ToList();
    }

    private static bool IsKnown(Template t, List<(ItemRef Ref, string Label, bool Lab)> items, string? scope) =>
        !string.IsNullOrWhiteSpace(scope) && (Is(scope, "total") || Cells(items, scope).Count > 0);

    /// <summary>A student's current value for a scope. Blank marks count as 0.</summary>
    private static double Measure(Template t, List<(ItemRef Ref, string Label, bool Lab)> items, Student s, string scope, string? unit)
    {
        var isItem = items.Any(x => Is(scope, x.Label));
        if (!isItem && (Is(scope, "total") || Is(scope, "lab") || Is(scope, "theory") || scope.StartsWith("clo:", StringComparison.OrdinalIgnoreCase)))
        {
            var c = Calculator.Calculate(t, new List<Student> { s }).Students[0];
            if (Is(scope, "total")) return c.TotalRounded;
            if (Is(scope, "lab")) return c.Lab?.Total ?? c.Total;
            if (Is(scope, "theory")) return c.Total;
            return c.Clos.FirstOrDefault(x => x.No.ToString() == scope[4..].Trim())?.Weighted ?? 0;
        }
        var cells = Cells(items, scope);
        var got = cells.Sum(x => s.Marks.GetValueOrDefault(x.Ref.Item.Id) ?? 0);
        var max = cells.Sum(x => x.Ref.Item.Max);
        return unit == "percent" ? (max > 0 ? got / max * 100 : 0) : got;
    }

    private static bool Compare(double a, string? cmp, double b) => cmp switch
    {
        "<" => a < b - 1e-9,
        "<=" => a <= b + 1e-9,
        ">" => a > b + 1e-9,
        ">=" => a >= b - 1e-9,
        "!=" => Math.Abs(a - b) > 1e-9,
        _ => Math.Abs(a - b) <= 1e-9
    };
}
