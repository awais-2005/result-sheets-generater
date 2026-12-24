using ResultSheetGenerator.Models;

namespace ResultSheetGenerator.Services;

public record ItemRef(Clo Clo, Item Item);

public class KindInfo
{
    public string Kind { get; set; } = "";
    public double Weight { get; set; }
}

public class CloInfo
{
    public int No { get; set; }
    public string Plo { get; set; } = "";
    public List<KindInfo> Kinds { get; set; } = new();
}

public class CloCalc
{
    public int No { get; set; }
    public Dictionary<string, double> KindPct { get; set; } = new();
    public double Weighted { get; set; }
    public string Achieved { get; set; } = "N";
}

public class StudentCalc
{
    public string Roll { get; set; } = "";
    public string Name { get; set; } = "";
    public double Internal { get; set; }
    public double Mid { get; set; }
    public double End { get; set; }
    public double Total { get; set; }
    public double TotalRounded { get; set; }
    public string Grade { get; set; } = "";
    public List<CloCalc> Clos { get; set; } = new();
    public Dictionary<string, double> Plos { get; set; } = new();
}

public class ResultCalc
{
    public double EvalWeight { get; set; }
    public double MidWeight { get; set; }
    public double FinalWeight { get; set; }
    public List<CloInfo> Clos { get; set; } = new();
    public List<string> Plos { get; set; } = new();
    public List<StudentCalc> Students { get; set; } = new();
}

/// <summary>
/// Single source of truth for all result maths. The Excel exporter writes equivalent
/// live formulas; keep the two in sync.
/// </summary>
public static class Calculator
{
    public static double Round0(double v) => Math.Round(v, 0, MidpointRounding.AwayFromZero);

    public static string GroupOf(ItemKind k) => k switch
    {
        ItemKind.Mid => "Mid",
        ItemKind.Final => "Final",
        _ => "Internal"
    };

    public static List<ItemKind> KindsOf(Clo c) =>
        c.Items.Select(i => i.Kind).Distinct().OrderBy(k => (int)k).ToList();

    /// <summary>
    /// Factor that turns the raw marks of one assessment type into marks of the department total.
    /// Section marks / sum of the items' max marks: four 10-mark quizzes in a 10-mark section give 10 / 40 = 0.25,
    /// so each quiz is worth 2.5 marks. 1 when the template has no section marks (old templates) or the section has no items.
    /// </summary>
    public static double Scale(Template t, ItemKind k)
    {
        if (t.SectionMarks == null || !t.SectionMarks.TryGetValue(k.ToString(), out var target)) return 1;
        var raw = t.Clos.SelectMany(c => c.Items).Where(i => i.Kind == k).Sum(i => i.Max);
        return raw > 0 ? target / raw : 1;
    }

    /// <summary>OBE % weight of a kind inside a CLO: override if set, else its share of the CLO's max marks.</summary>
    public static double KindWeight(Clo c, ItemKind k)
    {
        if (c.KindWeights != null && c.KindWeights.TryGetValue(k.ToString(), out var w)) return w;
        var total = c.Items.Sum(i => i.Max);
        if (total <= 0) return 0;
        var mine = c.Items.Where(i => i.Kind == k).Sum(i => i.Max);
        return Math.Round(mine / total * 100, 2);
    }

    /// <summary>
    /// Column order of the Input sheet: Internal, then Mid, then Final; inside a group by CLO, then kind.
    /// (Same CLO + same kind therefore sits in contiguous columns, which the Excel formulas rely on.)
    /// </summary>
    public static List<ItemRef> OrderedItems(Template t)
    {
        var order = new[] { "Internal", "Mid", "Final" };
        var list = new List<ItemRef>();
        foreach (var clo in t.Clos)
            foreach (var it in clo.Items)
                list.Add(new ItemRef(clo, it));

        return list
            .OrderBy(x => Array.IndexOf(order, GroupOf(x.Item.Kind)))
            .ThenBy(x => x.Clo.No)
            .ThenBy(x => (int)x.Item.Kind)
            .ToList();
    }

    public static List<GradeBand> DefaultGrades() => new()
    {
        new GradeBand { MinTotal = 0,  Grade = "F" },
        new GradeBand { MinTotal = 50, Grade = "D" },
        new GradeBand { MinTotal = 60, Grade = "C2" },
        new GradeBand { MinTotal = 64, Grade = "C1" },
        new GradeBand { MinTotal = 67, Grade = "B3" },
        new GradeBand { MinTotal = 70, Grade = "B2" },
        new GradeBand { MinTotal = 74, Grade = "B1" },
        new GradeBand { MinTotal = 77, Grade = "A3" },
        new GradeBand { MinTotal = 80, Grade = "A2" },
        new GradeBand { MinTotal = 90, Grade = "A1" },
    };

    /// <summary>Lowest rounded total that is not an F: the first grade band above the failing one (50 if the bands are unusual).</summary>
    public static double PassMark(Template t)
    {
        var band = (t.Grades ?? new()).OrderBy(b => b.MinTotal)
            .FirstOrDefault(b => !string.Equals(b.Grade?.Trim(), "F", StringComparison.OrdinalIgnoreCase) && b.MinTotal > 0);
        return band?.MinTotal ?? 50;
    }

    public static string GradeFor(List<GradeBand> bands, double roundedTotal)
    {
        var g = "F";
        foreach (var b in bands.OrderBy(b => b.MinTotal))
            if (roundedTotal >= b.MinTotal) g = b.Grade;
        return g;
    }

    /// <summary>Make a template from the client safe to store: ids, CLO numbers, default grades.</summary>
    public static void Normalize(Template t)
    {
        t.Clos ??= new();
        var n = 1;
        foreach (var c in t.Clos)
        {
            c.No = n++;
            c.Plo ??= "";
            c.Items ??= new();
            c.KindWeights ??= new();
            foreach (var i in c.Items)
            {
                if (string.IsNullOrWhiteSpace(i.Id)) i.Id = Guid.NewGuid().ToString("N");
                i.Name ??= "";
            }
            var present = KindsOf(c).Select(k => k.ToString()).ToHashSet();
            foreach (var key in c.KindWeights.Keys.Where(k => !present.Contains(k)).ToList())
                c.KindWeights.Remove(key);
        }
        t.SectionMarks ??= new();
        if (t.SectionMarks.Count > 0)
        {
            double S(string k) => t.SectionMarks.TryGetValue(k, out var v) ? v : 0;
            t.EvalWeight = S("Quiz") + S("Assignment") + S("Project") + S("Presentation");
            t.MidWeight = S("Mid");
            t.FinalWeight = S("Final");
        }
        if (t.Grades == null || t.Grades.Count == 0) t.Grades = DefaultGrades();
        t.Grades = t.Grades.OrderBy(g => g.MinTotal).ToList();
    }

    public static ResultCalc Calculate(Template t, List<Student> students)
    {
        var calc = new ResultCalc
        {
            EvalWeight = t.EvalWeight,
            MidWeight = t.MidWeight,
            FinalWeight = t.FinalWeight
        };

        foreach (var c in t.Clos)
        {
            calc.Clos.Add(new CloInfo
            {
                No = c.No,
                Plo = c.Plo,
                Kinds = KindsOf(c).Select(k => new KindInfo { Kind = k.ToString(), Weight = KindWeight(c, k) }).ToList()
            });
        }

        var scale = Enum.GetValues<ItemKind>().ToDictionary(k => k, k => Scale(t, k));
        calc.Plos = t.Clos.Select(c => (c.Plo ?? "").Trim()).Where(p => p != "").Distinct().ToList();
        var all = t.Clos.SelectMany(c => c.Items).ToList();

        foreach (var s in students)
        {
            s.Marks ??= new();
            var student = s; // captured by local functions below

            bool Has(Item i) => student.Marks.TryGetValue(i.Id, out var v) && v.HasValue;
            double Mark(Item i) => Has(i) ? student.Marks[i.Id]!.Value : 0;

            var sc = new StudentCalc { Roll = s.Roll, Name = s.Name };
            // Raw marks are scaled to their section: marks x (section marks / total max of the section's items).
            sc.Internal = all.Where(i => GroupOf(i.Kind) == "Internal").Sum(i => Mark(i) * scale[i.Kind]);
            sc.Mid = all.Where(i => i.Kind == ItemKind.Mid).Sum(i => Mark(i) * scale[i.Kind]);
            sc.End = all.Where(i => i.Kind == ItemKind.Final).Sum(i => Mark(i) * scale[i.Kind]);
            sc.Internal = Math.Round(sc.Internal, 9);
            sc.Mid = Math.Round(sc.Mid, 9);
            sc.End = Math.Round(sc.End, 9);
            sc.Total = Math.Round(sc.Internal + sc.Mid + sc.End, 9);
            sc.TotalRounded = Round0(sc.Total);
            sc.Grade = GradeFor(t.Grades, sc.TotalRounded);

            foreach (var c in t.Clos)
            {
                var cc = new CloCalc { No = c.No };
                double weighted = 0;
                foreach (var k in KindsOf(c))
                {
                    // blank marks are skipped: excluded from both numerator and denominator
                    var taken = c.Items.Where(i => i.Kind == k && Has(i)).ToList();
                    var den = taken.Sum(i => i.Max);
                    var num = taken.Sum(i => Mark(i));
                    var pct = den > 0 ? num / den * 100 : 0;
                    cc.KindPct[k.ToString()] = pct;
                    weighted += pct / 100 * KindWeight(c, k);
                }
                cc.Weighted = Round0(weighted);
                cc.Achieved = cc.Weighted >= t.CloThreshold ? "Y" : "N";
                sc.Clos.Add(cc);
            }

            foreach (var plo in calc.Plos)
            {
                var vals = t.Clos
                    .Where(c => (c.Plo ?? "").Trim() == plo)
                    .Select(c => sc.Clos.First(x => x.No == c.No).Weighted)
                    .ToList();
                sc.Plos[plo] = Round0(vals.Average());
            }

            calc.Students.Add(sc);
        }

        return calc;
    }
}
