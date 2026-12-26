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

    /// <summary>Only for a course with a linked lab: the lab result, and how the course total is made up.</summary>
    public StudentCalc? Lab { get; set; }
    public double TheoryPart { get; set; }
    public double LabPart { get; set; }
    public double CourseTotal { get; set; }
}

public class ResultCalc
{
    public double EvalWeight { get; set; }
    public double MidWeight { get; set; }
    public double FinalWeight { get; set; }
    public List<CloInfo> Clos { get; set; } = new();
    public List<string> Plos { get; set; } = new();
    public List<StudentCalc> Students { get; set; } = new();

    /// <summary>Set when the course has a linked lab. Students are in the same order as above.</summary>
    public ResultCalc? Lab { get; set; }
    public double LabShare { get; set; }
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
        ItemKind.Mid or ItemKind.OpenEnded => "Mid",
        ItemKind.Final or ItemKind.LabFinal => "Final",
        _ => "Internal"
    };

    public static bool IsLabKind(ItemKind k) => k is ItemKind.LabTask or ItemKind.OpenEnded or ItemKind.LabFinal;

    /// <summary>
    /// The items that count towards one CLO, each with the share that goes to this CLO.
    /// In a lab the open ended lab / project is split equally between the CLOs (as in the department workbook);
    /// every other item belongs wholly to its own CLO.
    /// </summary>
    public static List<(Item Item, double Share)> CloItems(Template t, Clo c)
    {
        if (!t.IsLab) return c.Items.Select(i => (i, 1d)).ToList();

        var own = c.Items.Where(i => i.Kind != ItemKind.OpenEnded).Select(i => (i, 1d)).ToList();
        var takers = t.Clos.Where(x => x.Items.Any(i => i.Kind != ItemKind.OpenEnded)).ToList();
        if (takers.Count == 0) takers = t.Clos;
        if (takers.Contains(c))
            own.AddRange(t.Clos.SelectMany(x => x.Items).Where(i => i.Kind == ItemKind.OpenEnded).Select(i => (i, 1d / takers.Count)));
        return own;
    }

    public static List<ItemKind> KindsOf(Clo c) =>
        c.Items.Select(i => i.Kind).Distinct().OrderBy(k => (int)k).ToList();

    public static List<ItemKind> KindsOf(Template t, Clo c) =>
        CloItems(t, c).Select(x => x.Item.Kind).Distinct().OrderBy(k => (int)k).ToList();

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
    public static double KindWeight(Template t, Clo c, ItemKind k)
    {
        if (c.KindWeights != null && c.KindWeights.TryGetValue(k.ToString(), out var w)) return w;
        var items = CloItems(t, c);
        var total = items.Sum(x => x.Item.Max * x.Share);
        if (total <= 0) return 0;
        var mine = items.Where(x => x.Item.Kind == k).Sum(x => x.Item.Max * x.Share);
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

    /// <summary>
    /// Every item of a sheet, theory then lab, with the name the assistant uses for it
    /// (a lab item that shares its name with a theory item gets "Lab: " in front, as in the browser).
    /// </summary>
    public static List<(ItemRef Ref, string Label, bool Lab)> SheetItems(Template t)
    {
        var list = new List<(ItemRef, string, bool)>();
        if (!t.IsLab) list.AddRange(OrderedItems(t).Select(x => (x, x.Item.Name, false)));
        var used = list.Select(x => x.Item2.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var lab = t.IsLab ? t : t.Lab;
        if (lab != null)
            list.AddRange(OrderedItems(lab).Select(x => (x, used.Contains(x.Item.Name.Trim()) ? "Lab: " + x.Item.Name : x.Item.Name, true)));
        return list;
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
            if (t.IsLab) c.KindWeights.Clear();   // lab CLO scores are plain marks obtained / marks available
            var present = KindsOf(c).Select(k => k.ToString()).ToHashSet();
            foreach (var key in c.KindWeights.Keys.Where(k => !present.Contains(k)).ToList())
                c.KindWeights.Remove(key);
        }
        t.SectionMarks ??= new();
        if (t.SectionMarks.Count > 0)
        {
            double S(string k) => t.SectionMarks.TryGetValue(k, out var v) ? v : 0;
            t.EvalWeight = S("Quiz") + S("Assignment") + S("Project") + S("Presentation") + S("LabTask");
            t.MidWeight = S("Mid") + S("OpenEnded");
            t.FinalWeight = S("Final") + S("LabFinal");
        }
        if (t.Grades == null || t.Grades.Count == 0) t.Grades = DefaultGrades();
        t.Grades = t.Grades.OrderBy(g => g.MinTotal).ToList();
    }

    /// <summary>Results of a sheet. With a linked lab, the total and grade are for the whole course.</summary>
    public static ResultCalc Calculate(Template t, List<Student> students)
    {
        var calc = CalculatePart(t, students);
        if (t.Lab == null) return calc;

        var lab = CalculatePart(t.Lab, students, t.CloThreshold);
        calc.Lab = lab;
        calc.LabShare = t.LabShare;
        for (var i = 0; i < calc.Students.Count; i++)
        {
            var s = calc.Students[i];
            s.Lab = lab.Students[i];
            s.TheoryPart = Math.Round(s.Total * (100 - t.LabShare) / 100, 9);
            s.LabPart = Math.Round(s.Lab.Total * t.LabShare / 100, 9);
            s.CourseTotal = Math.Round(s.TheoryPart + s.LabPart, 9);
            s.TotalRounded = Round0(s.CourseTotal);
            s.Grade = GradeFor(t.Grades, s.TotalRounded);
        }
        return calc;
    }

    private static ResultCalc CalculatePart(Template t, List<Student> students, double? threshold = null)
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
                Kinds = KindsOf(t, c).Select(k => new KindInfo { Kind = k.ToString(), Weight = KindWeight(t, c, k) }).ToList()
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
            sc.Mid = all.Where(i => GroupOf(i.Kind) == "Mid").Sum(i => Mark(i) * scale[i.Kind]);
            sc.End = all.Where(i => GroupOf(i.Kind) == "Final").Sum(i => Mark(i) * scale[i.Kind]);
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
                var cloItems = CloItems(t, c);
                foreach (var k in KindsOf(t, c))
                {
                    // blank marks are skipped: excluded from both numerator and denominator
                    var taken = cloItems.Where(x => x.Item.Kind == k && Has(x.Item)).ToList();
                    var den = taken.Sum(x => x.Item.Max * x.Share);
                    var num = taken.Sum(x => Mark(x.Item) * x.Share);
                    var pct = den > 0 ? num / den * 100 : 0;
                    cc.KindPct[k.ToString()] = pct;
                    weighted += pct / 100 * KindWeight(t, c, k);
                }
                cc.Weighted = Round0(weighted);
                cc.Achieved = cc.Weighted >= (threshold ?? t.CloThreshold) ? "Y" : "N";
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
