using System.Globalization;
using ResultSheetGenerator.Models;

namespace ResultSheetGenerator.Services;

/// <summary>
/// Builds the workbook in the layout of the department's own file, with live formulas.
/// Theory: "AP Paper" (marks are typed here), "AP Theory OBE", "AP" (department result).
/// Lab:    "AP LAB" (marks are typed here), "AP Lab OBE", "APL" (department lab result).
/// Every cell takes its style from the matching cell of the original (see WorkbookAssets).
/// Keep the maths in step with Calculator.
/// </summary>
public static class ExcelExporter
{
    private const int PaperMaxRow = 13, PaperFirst = 14;
    private const int TObeMaxRow = 20, TObeFirst = 21;
    private const int LabMaxRow = 9, LabFirst = 10;
    private const int LObeMaxRow = 19, LObeFirst = 20;
    private const int DeptFirst = 14, LabDeptFirst = 13;

    public static byte[] Build(Template t, List<Student> students, List<HighlightRule>? rules = null)
    {
        rules ??= HighlightRule.Defaults();
        var theory = t.IsLab ? null : t;
        var lab = t.IsLab ? t : t.Lab;
        var ab = Abbreviation(t.Subject);
        string Named(string suffix) => SheetName(ab == "" ? suffix : suffix == "" ? ab : ab + (suffix == "L" ? "L" : " " + suffix));

        Sheet New(string name, string layout) => new(name, WorkbookAssets.Layouts[layout]) { Rules = rules };

        var paper = theory == null ? null : New(Named("Paper"), "paper");
        var theoryObe = theory == null ? null : New(Named("Theory OBE"), "theoryObe");
        var labSheet = lab == null ? null : New(Named("LAB"), "lab");
        var labObe = lab == null ? null : New(Named("Lab OBE"), "labObe");
        var dept = theory == null ? null : New(SheetName(ab == "" ? "Result" : ab), "dept");
        var labDept = lab == null ? null : New(SheetName(ab == "" ? "Lab Result" : ab + "L"), "labDept");

        LabColumns? labColumns = null;
        if (lab != null)
        {
            labColumns = BuildLab(labSheet!, t, lab, students, ab);
            BuildLabObe(labObe!, t, lab, students, labSheet!, labColumns);
            BuildLabDept(labDept!, t, lab, students, labSheet!, labColumns);
        }
        if (theory != null)
        {
            var columns = BuildPaper(paper!, theory, students);
            BuildTheoryObe(theoryObe!, theory, students, paper!, columns);
            BuildDept(dept!, theory, students, paper!, columns, labDept);
        }

        var sheets = new[] { paper, theoryObe, labSheet, labObe, dept, labDept }.Where(s => s != null).Select(s => s!).ToList();
        sheets[0].Selected = true;
        return XlsxWriter.Save(sheets);
    }

    // ------------------------------------------------------------------ helpers

    private static string Col(int n) => Sheet.Col(n);
    private static string At(int r, int c) => Sheet.At(r, c);
    private static string Num(double v) => v.ToString("0.##########", CultureInfo.InvariantCulture);
    private static string Show(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);
    private static string Quote(string s) => "\"" + s.Replace("\"", "\"\"") + "\"";

    /// <summary>"Advanced Programming" -> "AP", "AP-Lab" -> "AP", "Databases" -> "Data".</summary>
    private static string Abbreviation(string? subject)
    {
        var words = (subject ?? "").Split(new[] { ' ', '-', '_', '/', '.', ',', '(', ')' }, StringSplitOptions.RemoveEmptyEntries)
            .Where(w => char.IsLetter(w[0]) && !w.Equals("lab", StringComparison.OrdinalIgnoreCase) && !w.Equals("and", StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (words.Count == 0) return "";
        if (words.Count == 1)
        {
            var w = words[0];
            return w.Length <= 5 && w == w.ToUpperInvariant() ? w : w[..Math.Min(4, w.Length)];
        }
        return new string(words.Take(5).Select(w => char.ToUpperInvariant(w[0])).ToArray());
    }

    private static string SheetName(string name)
    {
        var clean = new string(name.Where(c => !"[]:*?/\\".Contains(c)).ToArray()).Trim('\'', ' ');
        if (clean.Length > 31) clean = clean[..31];
        return clean == "" ? "Sheet" : clean;
    }

    private static int LastRow(int first, List<Student> students) => first + Math.Max(students.Count, 1) - 1;

    /// <summary>The teacher's rules, as percentages of <paramref name="max"/> (a number or a cell). Earlier rules win.</summary>
    private static void Shade(Sheet s, int col, int first, int last, string max)
    {
        var cell = At(first, col);
        foreach (var rule in s.Rules)
        {
            var test = rule.Op switch
            {
                "atleast" => $"{cell}*100>={Num(rule.From)}*{max}",
                "between" => $"{cell}*100>={Num(rule.From)}*{max},{cell}*100<={Num(rule.To ?? rule.From)}*{max}",
                _ => $"{cell}*100<{Num(rule.From)}*{max}"
            };
            s.When($"{cell}:{At(last, col)}", $"AND(ISNUMBER({cell}),ISNUMBER({max}),{test})",
                Enum.Parse<Highlight>(rule.Color, ignoreCase: true));
        }
    }

    /// <summary>The rules against the maximum held in <paramref name="maxRow"/> of the same column.</summary>
    private static void ShadeByRow(Sheet s, int col, int first, int last, int maxRow) =>
        Shade(s, col, first, last, $"{Col(col)}${maxRow}");

    /// <summary>Red fill for a number below a fixed value.</summary>
    private static void RedBelow(Sheet s, int col, int first, int last, double limit) =>
        s.When($"{At(first, col)}:{At(last, col)}", $"AND(ISNUMBER({At(first, col)}),{At(first, col)}<{Num(limit)})", Highlight.Red);

    private static void RedWhenEquals(Sheet s, int col, int first, int last, string text) =>
        s.When($"{At(first, col)}:{At(last, col)}", $"{At(first, col)}={Quote(text)}", Highlight.Red);

    private static double SectionTarget(Template t, ItemKind k)
    {
        var raw = t.Clos.SelectMany(c => c.Items).Where(i => i.Kind == k).Sum(i => i.Max);
        return raw * Calculator.Scale(t, k);
    }

    private static string Scaled(string expr, Template t, ItemKind k)
    {
        if (Math.Abs(Calculator.Scale(t, k) - 1) < 1e-9) return expr;
        var raw = t.Clos.SelectMany(c => c.Items).Where(i => i.Kind == k).Sum(i => i.Max);
        return $"{expr}*{Num(t.SectionMarks[k.ToString()])}/{Num(raw)}";
    }

    private static string Grade(Template t, string total)
    {
        var bands = t.Grades.OrderBy(g => g.MinTotal).ToList();
        var mins = string.Join(",", bands.Select(b => Num(b.MinTotal)));
        var names = string.Join(",", bands.Select(b => Quote(b.Grade)));
        return $"IFERROR(LOOKUP({total},{{{mins}}},{{{names}}}),\"F\")";
    }

    /// <summary>Roll number and name, read from the sheet where they are typed.</summary>
    private static void Who(Sheet s, int row, int rollCol, int nameCol, Sheet source, int sourceRow)
    {
        s.Formula(row, rollCol, $"IF({source.Ref}B{sourceRow}=\"\",\"\",{source.Ref}B{sourceRow})");
        s.Formula(row, nameCol, $"IF({source.Ref}C{sourceRow}=\"\",\"\",{source.Ref}C{sourceRow})");
    }

    private static double? MarkOf(Student s, Item i) => s.Marks != null && s.Marks.TryGetValue(i.Id, out var v) ? v : null;

    /// <summary>Items with their CLO, in column order: by assessment type, then CLO.</summary>
    private static List<ItemRef> Ordered(Template t) =>
        t.Clos.SelectMany(c => c.Items.Select(i => new ItemRef(c, i)))
            .OrderBy(x => (int)x.Item.Kind).ThenBy(x => x.Clo.No).ToList();

    // ------------------------------------------------------------------ AP Paper (theory marks)

    private class PaperColumns
    {
        public readonly Dictionary<string, int> Item = new();   // item id -> column
        public int MidTotal, Sessional, FinalTotal, Total;
    }

    private static PaperColumns BuildPaper(Sheet s, Template t, List<Student> students)
    {
        var lay = new PaperColumns();
        var items = Ordered(t);
        List<ItemRef> Of(ItemKind k) => items.Where(x => x.Item.Kind == k).ToList();
        var last = LastRow(PaperFirst, students);
        var col = 4;

        for (var r = 1; r <= 13; r++) s.Height(r, r);
        for (var c = 1; c <= 3; c++) s.Width(c, Col(c));
        s.Style(1, 1, "A1");
        foreach (var (row, label, value) in new[] { (4, "Teacher:", t.Teacher), (5, "Subject:", t.Subject), (6, "Course:", t.ClassName) })
        {
            s.Style(row, 1, "A" + row); s.Text(row, 1, label);
            s.Style(row, 2, "B" + row);
            s.Style(row, 3, "C" + row); s.Text(row, 3, value);
        }
        foreach (var (c, label, max) in new[] { (1, "S #", "Sr No"), (2, "Roll#", "Registration No"), (3, "Name of the Student", "Name") })
        {
            s.Block(7, c, 12, c, Col(c) + "7", Col(c) + "12");
            s.Text(7, c, label);
            s.Style(13, c, Col(c) + "13"); s.Text(13, c, max);
        }

        // One column per prototype column of the original; returns the column it was put in.
        int Column(string proto, int dataRow = 16)
        {
            var c = col++;
            s.Width(c, proto);
            for (var r = 8; r <= 13; r++) s.Style(r, c, proto + r);
            for (var r = PaperFirst; r <= last; r++) s.Style(r, c, proto + dataRow);
            return c;
        }
        // A group heading: the coloured title cell(s) and the section's marks above them.
        void Title(int row, int c, string proto, string text) { s.Style(row, c, proto); s.Text(row, c, text); }

        void ItemColumn(int c, ItemRef x, string heading)
        {
            lay.Item[x.Item.Id] = c;
            s.Text(12, c, heading);
            s.Number(PaperMaxRow, c, x.Item.Max);
            for (var i = 0; i < students.Count; i++)
                if (MarkOf(students[i], x.Item) is double m) s.Number(PaperFirst + i, c, m);
            ShadeByRow(s, c, PaperFirst, last, PaperMaxRow);
        }

        // mid term questions
        var mids = Of(ItemKind.Mid);
        var midCols = new List<int>();
        for (var i = 0; i < mids.Count; i++)
        {
            var c = Column(new[] { "D", "E", "F", "G" }[Math.Min(i, 3)]);
            midCols.Add(c);
            ItemColumn(c, mids[i], $"{i + 1}- CLO {mids[i].Clo.No}");
        }
        Column("H");
        lay.MidTotal = Column("I");
        for (var i = 0; i < midCols.Count; i++) s.Style(10, midCols[i], i == 0 ? "D10" : "F10");
        if (midCols.Count > 0)
        {
            Title(10, midCols[Math.Min(2, midCols.Count - 1)], "F10", "MID Term");
            s.Number(8, midCols[^1], SectionTarget(t, ItemKind.Mid)); s.Style(8, midCols[^1], "G8");
        }
        Title(10, lay.MidTotal, "I10", "MID Total");
        Column("J");

        // quizzes, assignments, project, presentation
        var quizzes = Of(ItemKind.Quiz);
        var assignments = Of(ItemKind.Assignment);
        var parts = new List<string>();
        var sessionalMax = new List<string>();
        var titleAt = 0;

        void Section(List<ItemRef> list, ItemKind kind, string[] protos, Func<int, ItemRef, string> heading, string markProto)
        {
            if (list.Count == 0) return;
            var first = col;
            for (var i = 0; i < list.Count; i++)
            {
                var c = Column(protos[Math.Min(i, protos.Length - 1)]);
                ItemColumn(c, list[i], heading(i, list[i]));
            }
            var mark = first + (list.Count - 1) / 2;
            s.Style(8, mark, markProto); s.Number(8, mark, SectionTarget(t, kind));
            if (titleAt == 0) titleAt = first;
            string Sum(int row) => Scaled($"SUM({At(row, first)}:{At(row, col - 1)})", t, kind);
            parts.Add(Sum(-1));
            sessionalMax.Add(Sum(PaperMaxRow));
        }

        Section(quizzes, ItemKind.Quiz, new[] { "K", "L", "M" }, (_, x) => x.Item.Name, "K8");
        Section(assignments, ItemKind.Assignment, new[] { "N", "O", "P" }, (_, x) => x.Item.Name, "O8");
        Column("Q");
        var spare = Column("R"); s.Text(12, spare, "g #");
        Section(Of(ItemKind.Project), ItemKind.Project, new[] { "S" }, (_, x) => x.Item.Name, "S8");
        Section(Of(ItemKind.Presentation), ItemKind.Presentation, new[] { "T" }, (_, x) => x.Item.Name, "S8");
        Column("U");
        var reference = Column("V");               // the sessional maximum, as in the original
        s.Text(12, reference, "Sessional");
        s.Number(PaperMaxRow, reference, t.EvalWeight);
        Column("W");
        lay.Sessional = Column("X");
        s.Text(12, lay.Sessional, "Sessional");
        if (titleAt > 0)
        {
            s.Style(11, titleAt, "K11"); s.Text(11, titleAt, "Quiz  and   Assignment");
        }
        Column("Y");

        // final term
        var finals = Of(ItemKind.Final);
        var finalStart = col;
        var finalProtos = new[] { "Z", "AA", "AB", "AC", "AD" };
        for (var i = 0; i < finals.Count; i++)
        {
            var c = Column(finalProtos[Math.Min(i, 4)]);
            ItemColumn(c, finals[i], finals[i].Item.Name);
        }
        if (finals.Count > 0)
        {
            Title(11, finalStart, "Z11", "Final Term ");
            var mid = finalStart + (finals.Count - 1) / 2;
            s.Style(8, mid, "AB8"); s.Number(8, mid, SectionTarget(t, ItemKind.Final));
        }
        lay.FinalTotal = Column("AE");
        Title(11, lay.FinalTotal, "AE11", "Endterm-Total ");
        Column("AF");
        lay.Total = Column("AG");
        Title(11, lay.Total, "AG11", "Total");

        // totals
        string RangeSum(List<ItemRef> list, int row) => $"SUM({At(row, lay.Item[list[0].Item.Id])}:{At(row, lay.Item[list[^1].Item.Id])})";
        for (var r = PaperMaxRow; r <= last; r++)
        {
            if (r >= PaperFirst && students.Count == 0) break;
            s.Formula(r, lay.MidTotal, mids.Count == 0 ? "0" : Scaled(RangeSum(mids, r), t, ItemKind.Mid));
            var sum = r == PaperMaxRow ? sessionalMax : parts.Select(p => p.Replace("-1", r.ToString(CultureInfo.InvariantCulture))).ToList();
            s.Formula(r, lay.Sessional, sum.Count == 0 ? "0" : string.Join("+", sum));
            s.Formula(r, lay.FinalTotal, finals.Count == 0 ? "0" : Scaled(RangeSum(finals, r), t, ItemKind.Final));
            s.Formula(r, lay.Total, $"{At(r, lay.MidTotal)}+{At(r, lay.Sessional)}+{At(r, lay.FinalTotal)}");
        }
        for (var i = 0; i < students.Count; i++)
        {
            var r = PaperFirst + i;
            s.Style(r, 1, "A16"); s.Number(r, 1, i + 1);
            s.Style(r, 2, "B16"); s.Text(r, 2, students[i].Roll);
            s.Style(r, 3, "C16"); s.Text(r, 3, students[i].Name);
        }

        if (students.Count > 0)
        {
            foreach (var c in new[] { lay.MidTotal, lay.Sessional, lay.FinalTotal }) ShadeByRow(s, c, PaperFirst, last, PaperMaxRow);
            Shade(s, lay.Total, PaperFirst, last, "100");
            var top = At(PaperFirst, lay.Total);
            s.When($"{top}:{At(last, lay.Total)}", $"AND(ISNUMBER({top}),{top}>=79)", Highlight.Green);
        }
        return lay;
    }

    // ------------------------------------------------------------------ title block of the OBE sheets

    private static void ObeTitle(Sheet s, Template t, int lastCol, string firstLineStart)
    {
        var (university, campus) = SplitCampus(t.University);
        var lines = new[]
        {
            t.Department, t.Faculty, university, campus,
            "CLOs / PLOs Direct Assessments" + (string.IsNullOrWhiteSpace(t.Semester) ? "" : $" ({t.Semester})")
        };
        var from = Sheet.Index(firstLineStart);
        for (var i = 0; i < lines.Length; i++)
        {
            var r = i + 1;
            var c1 = r == 1 ? from : 1;
            if (r == 1 && c1 > 1) s.Style(1, 1, "A1");
            s.Block(r, c1, r, lastCol, Col(c1) + r, "B" + r);
            s.Text(r, c1, lines[i]);
            s.Height(r, r);
        }
        var info = new[] { ("Subject", t.Subject), ("Teacher", t.Teacher), ("Semester", t.ClassName), ("Batch", t.Batch) };
        for (var i = 0; i < info.Length; i++)
        {
            var r = 6 + i;
            s.Block(r, 1, r, 2, "A" + r, "B" + r); s.Text(r, 1, info[i].Item1);
            s.Block(r, 3, r, lastCol, "C" + r, "D" + r); s.Text(r, 3, info[i].Item2);
            s.Height(r, r);
        }
    }

    /// <summary>"National University ..., Faisalabad Campus" is printed on two lines, as in the original.</summary>
    private static (string University, string Campus) SplitCampus(string university)
    {
        var comma = university.LastIndexOf(',');
        return comma > 0 && university[comma..].Contains("campus", StringComparison.OrdinalIgnoreCase)
            ? (university[..comma].Trim(), university[(comma + 1)..].Trim())
            : (university, "");
    }

    // ------------------------------------------------------------------ AP Theory OBE

    private static void BuildTheoryObe(Sheet s, Template t, List<Student> students, Sheet paper, PaperColumns pc)
    {
        var last = LastRow(TObeFirst, students);
        for (var r = 10; r <= 20; r++) s.Height(r, r);
        for (var c = 1; c <= 3; c++) s.Width(c, Col(c));

        foreach (var (row, label) in new[] { (13, "CLO-PLO"), (14, "Activity"), (17, "Question Number"), (18, "% Weightage") })
        {
            if (row == 14) s.Block(14, 3, 16, 3, "C14", "C16"); else s.Style(row, 3, "C" + row);
            s.Text(row, 3, label);
        }
        s.Style(19, 3, "C19");
        foreach (var (c, label) in new[] { (1, "Sr No"), (2, "Registration No"), (3, "Name") })
        {
            s.Style(20, c, Col(c) + "20");
            s.Text(20, c, label);
        }

        var ordered = Ordered(t);
        var col = 4;
        var weighted = new Dictionary<int, int>(); // CLO no -> column of its Weighted Total
        var block = 0;
        var always = new[] { ItemKind.Assignment, ItemKind.Quiz, ItemKind.Mid, ItemKind.Final };
        var allKinds = new[] { ItemKind.Assignment, ItemKind.Quiz, ItemKind.Project, ItemKind.Presentation, ItemKind.Mid, ItemKind.Final };

        foreach (var clo in t.Clos)
        {
            var present = Calculator.KindsOf(clo);
            if (present.Count == 0) continue;
            var kinds = allKinds.Where(k => always.Contains(k) || present.Contains(k)).ToList();
            var proto = 4 + 6 * (block++ % 3);             // D, J, P: the three colour blocks of the original
            var start = col;
            var end = start + kinds.Count + 1;

            s.Block(13, start, 13, end, Col(proto) + "13", Col(proto + 5) + "13");
            s.Text(13, start, $"CLO {clo.No}" + (string.IsNullOrWhiteSpace(clo.Plo) ? "" : "-" + clo.Plo));

            var terms = new Dictionary<int, List<string>>();
            foreach (var kind in kinds)
            {
                var p = Col(proto + kind switch { ItemKind.Assignment => 0, ItemKind.Mid => 2, ItemKind.Final => 3, _ => 1 });
                s.Width(col, p);
                s.Block(14, col, 16, col, p + "14", p + "16");
                s.Text(14, col, kind == ItemKind.Mid ? "Mid Term" : kind == ItemKind.Final ? "Final Term" : kind.ToString());
                s.Style(17, col, p + "17"); s.Style(18, col, p + "18"); s.Style(19, col, p + "19"); s.Style(20, col, p + "20");

                var mine = ordered.Where(x => ReferenceEquals(x.Clo, clo) && x.Item.Kind == kind).ToList();
                var numbers = ordered.Where(x => x.Item.Kind == kind).Select((x, i) => (x, i)).Where(y => ReferenceEquals(y.x.Clo, clo)).Select(y => y.i + 1);
                s.Text(17, col, mine.Count == 0 ? "" : "Q" + string.Join(",", numbers));
                var weight = mine.Count == 0 ? 0 : Calculator.KindWeight(t, clo, kind);
                s.Number(18, col, weight);

                var from = mine.Count == 0 ? "" : Col(pc.Item[mine[0].Item.Id]);
                var to = mine.Count == 0 ? "" : Col(pc.Item[mine[^1].Item.Id]);
                var maxRange = $"{paper.Ref}{from}${PaperMaxRow}:{to}${PaperMaxRow}";
                if (mine.Count == 0) s.Number(TObeMaxRow, col, 0);
                else s.Formula(TObeMaxRow, col, $"SUM({maxRange})");

                for (var r = TObeFirst; r <= last; r++)
                {
                    s.Style(r, col, p + "22");
                    if (students.Count == 0 || mine.Count == 0) continue;
                    var pr = PaperFirst + (r - TObeFirst);
                    var range = $"{paper.Ref}{from}{pr}:{to}{pr}";
                    s.Formula(r, col, $"IF(COUNT({range})=0,\"\",SUM({range}))");
                    if (!terms.TryGetValue(r, out var list)) terms[r] = list = new();
                    // blank marks are skipped in both the marks obtained and the marks available
                    list.Add($"IFERROR(SUM({range})/SUMPRODUCT(--ISNUMBER({range}),{maxRange}),0)*{Col(col)}$18");
                }
                if (mine.Count > 0 && students.Count > 0) ShadeByRow(s, col, TObeFirst, last, TObeMaxRow);
                col++;
            }

            var wt = col;
            var achieved = col + 1;
            var wtProto = Col(proto + 4);
            var acProto = Col(proto + 5);
            s.Width(wt, wtProto); s.Width(achieved, acProto);
            s.Block(14, wt, 18, wt, wtProto + "14", wtProto + "18"); s.Text(14, wt, "Weighted Total");
            s.Block(14, achieved, 18, achieved, acProto + "14", acProto + "18"); s.Text(14, achieved, "CLO Achieved");
            s.Block(19, wt, 19, achieved, "H19", "I19"); s.Text(19, wt, $"KPI {Show(t.CloThreshold)}%");
            s.Style(20, wt, wtProto + "20"); s.Style(20, achieved, acProto + "20");
            weighted[clo.No] = wt;

            for (var r = TObeFirst; r <= last; r++)
            {
                s.Style(r, wt, wtProto + "22"); s.Style(r, achieved, acProto + "22");
                if (students.Count == 0) continue;
                s.Formula(r, wt, $"ROUND({string.Join("+", terms.GetValueOrDefault(r) ?? new() { "0" })},0)");
                s.Formula(r, achieved, $"IF({At(r, wt)}>={Num(t.CloThreshold)},\"Y\",\"N\")");
            }
            if (students.Count > 0)
            {
                RedBelow(s, wt, TObeFirst, last, t.CloThreshold);
                RedWhenEquals(s, achieved, TObeFirst, last, "N");
            }
            col += 2;
        }

        PloBlock(s, t, students, weighted, ref col, TObeFirst, last, titleRow: 13, labelRow: 14, kpiRow: 19, maxRow: 20,
            title: "PLO'S Attainment", protoTitle: "W13", protoLabel: "W14", protoKpi: "W19", protoMax: "W20", protoData: "W22", gap: "V");

        ObeTitle(s, t, 15, "A");
        for (var i = 0; i < students.Count; i++)
        {
            var r = TObeFirst + i;
            s.Style(r, 1, "A22"); s.Number(r, 1, i + 1);
            s.Style(r, 2, "B22"); s.Style(r, 3, "C22");
            Who(s, r, 2, 3, paper, PaperFirst + i);
        }
        s.Logo = (2266950, 1181100);
        s.Zoom = 70;
    }

    private static void PloBlock(Sheet s, Template t, List<Student> students, Dictionary<int, int> weighted, ref int col, int first, int last,
        int titleRow, int labelRow, int kpiRow, int maxRow, string title, string protoTitle, string protoLabel, string protoKpi,
        string protoMax, string protoData, string gap)
    {
        var plos = t.Clos.Select(c => (c.Plo ?? "").Trim()).Where(p => p != "").Distinct().ToList();
        if (plos.Count == 0 || weighted.Count == 0) return;
        s.Width(col, gap);
        col++;
        var start = col;
        var letters = new string(protoTitle.TakeWhile(char.IsLetter).ToArray());
        string Shift(string proto, int by) => Col(Sheet.Index(new string(proto.TakeWhile(char.IsLetter).ToArray())) + by) + new string(proto.SkipWhile(char.IsLetter).ToArray());

        s.Block(titleRow, start, titleRow, start + plos.Count - 1, protoTitle, Shift(protoTitle, 1));
        s.Text(titleRow, start, title);
        foreach (var plo in plos)
        {
            s.Width(col, letters);
            var labelEnd = kpiRow == labelRow + 1 ? labelRow : kpiRow - 1;
            s.Block(labelRow, col, labelEnd, col, protoLabel, Shift(protoLabel.Replace(labelRow.ToString(CultureInfo.InvariantCulture), labelEnd.ToString(CultureInfo.InvariantCulture)), 0));
            s.Text(labelRow, col, plo);
            var mapped = t.Clos.Where(c => (c.Plo ?? "").Trim() == plo && weighted.ContainsKey(c.No)).Select(c => weighted[c.No]).ToList();
            for (var r = first; r <= last; r++)
            {
                s.Style(r, col, protoData);
                if (students.Count > 0 && mapped.Count > 0)
                    s.Formula(r, col, $"ROUND(AVERAGE({string.Join(",", mapped.Select(m => At(r, m)))}),0)");
            }
            if (students.Count > 0) RedBelow(s, col, first, last, t.CloThreshold);
            col++;
        }
        s.Block(kpiRow, start, maxRow, col - 1, protoKpi, Shift(protoMax, 1));
        s.Text(kpiRow, start, $"KPI {Show(t.CloThreshold)}%");
    }

    // ------------------------------------------------------------------ AP LAB (lab marks)

    private class LabColumns
    {
        public readonly Dictionary<string, int> Item = new();   // item id -> column
        public int TaskTotal, Tasks, Open, Final, Total;
    }

    private static LabColumns BuildLab(Sheet s, Template t, Template lab, List<Student> students, string ab)
    {
        var lay = new LabColumns();
        var items = lab.Clos.SelectMany(c => c.Items.Select(i => new ItemRef(c, i))).OrderBy(x => x.Clo.No).ToList();
        var tasks = items.Where(x => x.Item.Kind == ItemKind.LabTask).ToList();
        var open = items.Where(x => x.Item.Kind == ItemKind.OpenEnded).ToList();
        var finals = items.Where(x => x.Item.Kind == ItemKind.LabFinal).ToList();
        var last = LastRow(LabFirst, students);
        var col = 4;

        // A section with one item worth exactly the section's marks is typed straight into its total column.
        bool Direct(List<ItemRef> list, ItemKind k) => list.Count == 1 && Math.Abs(Calculator.Scale(lab, k) - 1) < 1e-9;
        var openDirect = Direct(open, ItemKind.OpenEnded);
        var finalDirect = Direct(finals, ItemKind.LabFinal);

        s.Width(1, "A"); s.Width(2, "B"); s.Width(3, "C");
        for (var r = 1; r <= 9; r++) s.Height(r, r);
        foreach (var (c, label) in new[] { (1, "Sr #"), (2, "Roll #"), (3, "Student Name") })
        {
            s.Block(6, c, 9, c, Col(c) + "6", Col(c) + "9");
            s.Text(6, c, label);
        }

        var protos = new[] { "D", "E", "F", "G", "H", "I", "J", "K", "L", "M", "N", "O" };
        int Column(string proto)
        {
            var c = col++;
            s.Width(c, proto);
            for (var r = 7; r <= 9; r++) s.Style(r, c, proto + r);
            for (var r = LabFirst; r <= last; r++) s.Style(r, c, proto + "12");
            return c;
        }
        void Fill(int c, ItemRef x)
        {
            lay.Item[x.Item.Id] = c;
            for (var i = 0; i < students.Count; i++)
                if (MarkOf(students[i], x.Item) is double m) s.Number(LabFirst + i, c, m);
            if (students.Count > 0) ShadeByRow(s, c, LabFirst, last, LabMaxRow);
        }
        void Raw(ItemRef x, string proto, int number)
        {
            var c = Column(proto);
            s.Text(7, c, x.Item.Name);
            s.Number(8, c, number);
            s.Number(LabMaxRow, c, x.Item.Max);
            Fill(c, x);
        }

        for (var i = 0; i < tasks.Count; i++)
        {
            // widths as in the original, but never so narrow that the task name is cut to nothing
            var proto = protos[i % protos.Length];
            Raw(tasks[i], proto, i + 1);
            s.ColWidths[col - 1] = Math.Max(s.ColWidths.GetValueOrDefault(col - 1, 8), 7);
        }
        lay.TaskTotal = Column("P");
        s.Text(8, lay.TaskTotal, "Total");
        s.Block(6, 4, 6, lay.TaskTotal, "D6", "P6");
        s.Text(6, 4, "Lab Task");

        var number = tasks.Count;
        var extraStart = col;
        if (!openDirect) foreach (var x in open) { Raw(x, "M", ++number); s.ColWidths[col - 1] = 12; }
        if (!finalDirect) foreach (var x in finals) { Raw(x, "M", ++number); s.ColWidths[col - 1] = 12; }
        if (col > extraStart)
        {
            s.Block(6, extraStart, 6, col - 1, "E6", "O6");
            s.Text(6, extraStart, "Open ended / Final parts");
        }

        int Summary(string proto, string label)
        {
            var c = col++;
            s.Width(c, proto);
            s.ColWidths[c] = Math.Max(s.ColWidths.GetValueOrDefault(c, 8), 8);
            s.Block(6, c, 9, c, proto + "6", proto + "9");
            s.Text(6, c, label);
            for (var r = LabFirst; r <= last; r++)
                s.StyleIndex(r, c, s.Layout.Style(proto + "12") + (proto == "Q" ? 0 : XlsxWriter.NoFill));
            return c;
        }
        double Marks(ItemKind k) => SectionTarget(lab, k);
        lay.Tasks = Summary("Q", $"Lab Task ({Show(Marks(ItemKind.LabTask))})");
        lay.Open = Summary("R", $"Pro/Open ({Show(Marks(ItemKind.OpenEnded))})");
        lay.Final = Summary("S", $"Final ({Show(Marks(ItemKind.LabFinal))})");
        lay.Total = Summary("T", $"Total ({Show(Marks(ItemKind.LabTask) + Marks(ItemKind.OpenEnded) + Marks(ItemKind.LabFinal))})");

        if (openDirect) { lay.Item[open[0].Item.Id] = lay.Open; }
        if (finalDirect) { lay.Item[finals[0].Item.Id] = lay.Final; }

        string Sum(List<ItemRef> list, int r) => $"SUM({At(r, lay.Item[list[0].Item.Id])}:{At(r, lay.Item[list[^1].Item.Id])})";
        void SectionCell(int r, int c, List<ItemRef> list, ItemKind k, bool direct)
        {
            if (direct)
            {
                if (MarkOf(students[r - LabFirst], list[0].Item) is double m) s.Number(r, c, m);
            }
            else s.Formula(r, c, list.Count == 0 ? "0" : Scaled(Sum(list, r), lab, k));
        }

        // row 9 holds the maximum of every column; the section columns show it in their heading instead
        if (tasks.Count > 0) s.Formula(LabMaxRow, lay.TaskTotal, Sum(tasks, LabMaxRow));
        else s.Number(LabMaxRow, lay.TaskTotal, 0);

        for (var i = 0; i < students.Count; i++)
        {
            var r = LabFirst + i;
            s.Style(r, 1, "A12"); s.Number(r, 1, i + 1);
            s.Style(r, 2, "B12"); s.Text(r, 2, students[i].Roll);
            s.Style(r, 3, "C12"); s.Text(r, 3, students[i].Name);
            s.Formula(r, lay.TaskTotal, tasks.Count == 0 ? "0" : Sum(tasks, r));
            s.Formula(r, lay.Tasks, tasks.Count == 0 ? "0" : Scaled(At(r, lay.TaskTotal), lab, ItemKind.LabTask));
            SectionCell(r, lay.Open, open, ItemKind.OpenEnded, openDirect);
            SectionCell(r, lay.Final, finals, ItemKind.LabFinal, finalDirect);
            s.Formula(r, lay.Total, $"SUM({At(r, lay.Tasks)},{At(r, lay.Open)},{At(r, lay.Final)})");
        }

        if (students.Count > 0)
        {
            ShadeByRow(s, lay.TaskTotal, LabFirst, last, LabMaxRow);
            foreach (var (c, max) in new[] { (lay.Tasks, Marks(ItemKind.LabTask)), (lay.Open, Marks(ItemKind.OpenEnded)), (lay.Final, Marks(ItemKind.LabFinal)) })
                Shade(s, c, LabFirst, last, Num(max));
            var top = At(LabFirst, lay.Final);
            s.When($"{top}:{At(last, lay.Final)}", $"AND(ISNUMBER({top}),{top}>={Num(Marks(ItemKind.LabFinal) / 2)})", Highlight.Green);
            Shade(s, lay.Total, LabFirst, last, "100");
            top = At(LabFirst, lay.Total);
            s.When($"{top}:{At(last, lay.Total)}", $"AND(ISNUMBER({top}),{top}>=79)", Highlight.Green);
        }

        // heading
        var end = Math.Max(lay.Total, 14);
        var titles = new[] { t.University.Replace(",", "").ToUpperInvariant(), t.Department.ToUpperInvariant(), "Assessment Record" + (string.IsNullOrWhiteSpace(t.Semester) ? "" : $" ({t.Semester})") };
        for (var i = 0; i < titles.Length; i++)
        {
            s.Block(i + 1, 1, i + 1, end, "A" + (i + 1), "B" + (i + 1));
            s.Text(i + 1, 1, titles[i]);
        }
        var infoCol = Math.Max(end - 7, 8);
        var teacher = !t.IsLab && !string.IsNullOrWhiteSpace(lab.Teacher) ? lab.Teacher : t.Teacher;
        var subject = t.IsLab ? t.Subject : ab == "" ? "Lab" : ab + "-Lab";

        s.Block(4, 1, 4, 2, "A4", "B4"); s.Text(4, 1, "Class:");
        s.Style(4, 3, "C4"); s.Text(4, 3, t.ClassName);
        s.Block(4, 4, 4, 7, "D4", "G4"); s.Text(4, 4, "Session:");
        s.Style(4, 8, "H4");
        if (infoCol > 8) s.Text(4, 8, t.Session);
        s.Block(5, 1, 5, 2, "A5", "B5"); s.Text(5, 1, "Semester:");
        s.Style(5, 3, "C5"); s.Text(5, 3, t.Batch);
        s.Block(5, 4, 5, 7, "D5", "G5"); s.Text(5, 4, "Course Code:");
        s.Block(4, infoCol, 4, infoCol + 1, "M4", "N4", merge: false); s.Text(4, infoCol, "Subject:");
        s.Block(4, infoCol + 2, 4, end, "O4", "T4"); s.Text(4, infoCol + 2, subject);
        s.Block(5, infoCol, 5, infoCol + 1, "M5", "N5", merge: false); s.Text(5, infoCol, "Subject Teacher:");
        s.Block(5, infoCol + 2, 5, end, "O5", "T5"); s.Text(5, infoCol + 2, teacher);
        return lay;
    }

    // ------------------------------------------------------------------ AP Lab OBE

    private static void BuildLabObe(Sheet s, Template t, Template lab, List<Student> students, Sheet marks, LabColumns lc)
    {
        var last = LastRow(LObeFirst, students);
        for (var r = 10; r <= 19; r++) s.Height(r, r);
        for (var c = 1; c <= 3; c++) s.Width(c, Col(c));

        foreach (var (row, text) in new[] { (13, "CLO-PLO"), (14, "Activity"), (17, "Question Number") })
        {
            if (row == 14) s.Block(14, 3, 16, 3, "C14", "C16"); else s.Style(row, 3, "C" + row);
            s.Text(row, 3, text);
        }
        s.Style(18, 3, "C18");
        foreach (var (c, text) in new[] { (1, "Sr No"), (2, "Registration No"), (3, "Name") })
        {
            s.Style(19, c, Col(c) + "19");
            s.Text(19, c, text);
        }

        var all = lab.Clos.SelectMany(c => c.Items).ToList();
        var openItems = all.Where(i => i.Kind == ItemKind.OpenEnded).ToList();
        var plans = Math.Max(1, lab.Clos.Max(c => c.Items.Count(i => i.Kind == ItemKind.LabTask)));
        var col = 4;
        var weighted = new Dictionary<int, int>();
        var block = 0;
        var end = 3;

        foreach (var clo in lab.Clos)
        {
            var cloItems = Calculator.CloItems(lab, clo);
            if (cloItems.Count == 0) continue;
            var tasks = clo.Items.Where(i => i.Kind == ItemKind.LabTask).ToList();
            var finals = clo.Items.Where(i => i.Kind == ItemKind.LabFinal).ToList();
            var shared = cloItems.Where(x => x.Item.Kind == ItemKind.OpenEnded).ToList();
            var proto = 4 + 9 * (block++ % 3);             // D, M, V
            var start = col;

            // data columns: lab plans, final exam, open ended / project
            var columns = new List<(string Label, string Proto, List<Item> Items, double Share, ItemKind Kind)>();
            for (var i = 0; i < plans; i++)
                columns.Add(($"Lab Plan {i + 1}", Col(proto + Math.Min(i, 3)), i < tasks.Count ? new() { tasks[i] } : new(), 1, ItemKind.LabTask));
            columns.Add(("Final Exam", Col(proto + 4), finals, 1, ItemKind.LabFinal));
            columns.Add(("Project/Open Ended Lab", Col(proto + 5), shared.Select(x => x.Item).ToList(),
                shared.Count > 0 ? shared[0].Share : 1, ItemKind.OpenEnded));

            var total = start + columns.Count;
            var score = total + 1;
            var achieved = total + 2;
            end = achieved;

            s.Block(13, start, 13, achieved, Col(proto) + "13", Col(proto + 8) + "13");
            s.Text(13, start, $"CLO {clo.No}" + (string.IsNullOrWhiteSpace(clo.Plo) ? "" : "-" + clo.Plo));

            foreach (var column in columns)
            {
                var p = column.Proto;
                s.Width(col, p);
                s.Block(14, col, 16, col, p + "14", p + "16");
                s.Text(14, col, column.Label);
                s.Style(17, col, p + "17"); s.Style(18, col, p + "18"); s.Style(19, col, p + "19");
                if (column.Items.Count > 0) s.Text(17, col, "Q1");

                var max = column.Items.Sum(i => i.Max) * column.Share;
                s.Number(LObeMaxRow, col, max);
                for (var r = LObeFirst; r <= last; r++)
                {
                    s.Style(r, col, p + "21");
                    if (students.Count == 0 || column.Items.Count == 0) continue;
                    var mr = LabFirst + (r - LObeFirst);
                    var cells = column.Items.Select(i => marks.Ref + At(mr, lc.Item[i.Id])).ToList();
                    var list = string.Join(",", cells);
                    var sum = column.Share == 1 ? $"SUM({list})" : $"SUM({list})/{Num(Math.Round(1 / column.Share))}";
                    s.Formula(r, col, $"IF(COUNT({list})=0,\"\",{sum})");
                }
                if (column.Items.Count > 0 && students.Count > 0) ShadeByRow(s, col, LObeFirst, last, LObeMaxRow);
                col++;
            }

            var tp = Col(proto + 6);
            var sp = Col(proto + 7);
            var ap = Col(proto + 8);
            foreach (var (c, p, text) in new[] { (total, tp, "Weighted Total Score"), (score, sp, "Score Out of 100"), (achieved, ap, "CLO Achieved") })
            {
                s.Width(c, p);
                s.Block(14, c, 17, c, p + "14", p + "17");
                s.Text(14, c, text);
                s.Style(18, c, p + "18"); s.Style(19, c, p + "19");
            }
            s.Block(18, total, 18, achieved, "J18", "L18");
            s.Text(18, total, $"KPI {Show(t.CloThreshold)}%");
            var dataStart = At(LObeMaxRow, start);
            s.Formula(LObeMaxRow, total, $"SUM({dataStart}:{At(LObeMaxRow, total - 1)})");
            s.Number(LObeMaxRow, score, 100);
            weighted[clo.No] = score;

            var kinds = Calculator.KindsOf(lab, clo);
            for (var r = LObeFirst; r <= last; r++)
            {
                s.Style(r, total, tp + "21"); s.Style(r, score, sp + "21"); s.Style(r, achieved, ap + "21");
                if (students.Count == 0) continue;
                s.Formula(r, total, $"SUM({At(r, start)}:{At(r, total - 1)})");
                var terms = kinds.Select(kind =>
                {
                    var first = kind == ItemKind.LabTask ? start : kind == ItemKind.LabFinal ? start + plans : start + plans + 1;
                    var to = kind == ItemKind.LabTask ? start + plans - 1 : first;
                    var range = $"{At(r, first)}:{At(r, to)}";
                    var maxRange = $"{Col(first)}${LObeMaxRow}:{Col(to)}${LObeMaxRow}";
                    return $"IFERROR(SUM({range})/SUMPRODUCT(--ISNUMBER({range}),{maxRange}),0)*{Num(Calculator.KindWeight(lab, clo, kind))}";
                });
                s.Formula(r, score, $"ROUND({string.Join("+", terms)},0)");
                s.Formula(r, achieved, $"IF({At(r, score)}>={Num(t.CloThreshold)},\"Y\",\"N\")");
            }
            if (students.Count > 0)
            {
                ShadeByRow(s, total, LObeFirst, last, LObeMaxRow);
                RedBelow(s, score, LObeFirst, last, t.CloThreshold);
                RedWhenEquals(s, achieved, LObeFirst, last, "N");
            }
            col = achieved + 1;
        }

        // The PLO block reads the CLO threshold of the course.
        var withThreshold = new Template { Clos = lab.Clos, CloThreshold = t.CloThreshold };
        PloBlock(s, withThreshold, students, weighted, ref col, LObeFirst, last, titleRow: 13, labelRow: 14, kpiRow: 15, maxRow: 19,
            title: "PLO's Attainment", protoTitle: "AF13", protoLabel: "AF14", protoKpi: "AF15", protoMax: "AF19", protoData: "AF21", gap: "AE");

        ObeTitle(s, t.IsLab ? t : new Template
        {
            Department = t.Department, Faculty = t.Faculty, University = t.University, Semester = t.Semester, Subject = t.Subject,
            Teacher = string.IsNullOrWhiteSpace(lab.Teacher) ? t.Teacher : lab.Teacher, ClassName = t.ClassName, Batch = t.Batch
        }, Math.Min(Math.Max(end, 9), 18), "B");

        for (var i = 0; i < students.Count; i++)
        {
            var r = LObeFirst + i;
            s.Style(r, 1, "A21"); s.Number(r, 1, i + 1);
            s.Style(r, 2, "B21"); s.Style(r, 3, "C21");
            Who(s, r, 2, 3, marks, LabFirst + i);
        }
        s.Logo = (2085975, 1571625);
        s.Zoom = 70;
    }

    // ------------------------------------------------------------------ APL (department lab result)

    private static void DeptHeading(Sheet s, Template t, int lastCol)
    {
        var titles = new[]
        {
            t.University, t.Faculty, t.Department,
            "Result" + (string.IsNullOrWhiteSpace(t.Semester) ? "" : " - " + t.Semester),
            string.Join("  ", new[] { t.ClassName, t.Batch }.Where(x => !string.IsNullOrWhiteSpace(x)))
        };
        for (var i = 0; i < titles.Length; i++)
        {
            s.Block(i + 1, 1, i + 1, lastCol, "A" + (i + 1), "B" + (i + 1));
            s.Text(i + 1, 1, titles[i]);
        }
        var info = new[] { ("Subject : ", t.Subject), ("Session", t.Session), ("Teacher", t.Teacher), ("Cr Hrs", t.CrHrs) };
        for (var i = 0; i < info.Length; i++)
        {
            var r = 6 + i;
            s.Block(r, 1, r, 2, "A" + r, "B" + r); s.Text(r, 1, info[i].Item1);
            s.Style(r, 3, "C" + r); s.Text(r, 3, info[i].Item2);
        }
    }

    private static void BuildLabDept(Sheet s, Template t, Template lab, List<Student> students, Sheet marks, LabColumns lc)
    {
        var last = LastRow(LabDeptFirst, students);
        for (var r = 1; r <= 12; r++) s.Height(r, r);
        for (var c = 1; c <= 8; c++) s.Width(c, Col(c));

        var head = t.IsLab ? t : new Template
        {
            University = t.University, Faculty = t.Faculty, Department = t.Department, Semester = t.Semester, ClassName = t.ClassName,
            Batch = t.Batch, Session = t.Session, Subject = t.Subject + " (Lab)", CrHrs = t.CrHrs,
            Teacher = string.IsNullOrWhiteSpace(lab.Teacher) ? t.Teacher : lab.Teacher
        };
        DeptHeading(s, head, 8);

        foreach (var (c, text) in new[] { (1, "S #"), (2, "Roll#"), (3, "Name of the students") })
        {
            s.Block(10, c, 12, c, Col(c) + "10", Col(c) + "12");
            s.Text(10, c, text);
        }
        var tasks = SectionTarget(lab, ItemKind.LabTask);
        var open = SectionTarget(lab, ItemKind.OpenEnded);
        var final = SectionTarget(lab, ItemKind.LabFinal);
        var heads = new[] { $"Total Evaluation ({Show(tasks)})", $"OEL ({Show(open)})", $"Final Exam ({Show(final)})", "Total Marks", "Grade" };
        for (var i = 0; i < heads.Length; i++)
        {
            var c = 4 + i;
            s.Block(6, c, 12, c, Col(c) + "6", Col(c) + "12");
            s.Text(6, c, heads[i]);
        }

        for (var i = 0; i < students.Count; i++)
        {
            var r = LabDeptFirst + i;
            var mr = LabFirst + i;
            s.Height(r, 14);
            for (var c = 1; c <= 8; c++) s.Style(r, c, Col(c) + "14");
            s.Number(r, 1, i + 1);
            Who(s, r, 2, 3, marks, mr);
            s.Formula(r, 4, marks.Ref + At(mr, lc.Tasks));
            s.Formula(r, 5, marks.Ref + At(mr, lc.Open));
            s.Formula(r, 6, marks.Ref + At(mr, lc.Final));
            s.Formula(r, 7, $"SUM(D{r}:F{r})");
            s.Formula(r, 8, Grade(t, $"ROUND(G{r},0)"));
        }
        if (students.Count > 0)
        {
            foreach (var (c, max) in new[] { (4, tasks), (5, open), (6, final) }) Shade(s, c, LabDeptFirst, last, Num(max));
            Shade(s, 7, LabDeptFirst, last, "100");
            RedWhenEquals(s, 8, LabDeptFirst, last, "F");
        }
    }

    // ------------------------------------------------------------------ AP (department result)

    private static void BuildDept(Sheet s, Template t, List<Student> students, Sheet paper, PaperColumns pc, Sheet? labDept)
    {
        var last = LastRow(DeptFirst, students);
        for (var r = 1; r <= 13; r++) s.Height(r, r);
        for (var c = 1; c <= 10; c++) s.Width(c, Col(c));
        DeptHeading(s, t, 10);

        foreach (var (c, text) in new[] { (1, "S #"), (2, "Roll#"), (3, "Name of the students") })
        {
            s.Block(10, c, 13, c, Col(c) + "10", Col(c) + "13");
            s.Text(10, c, text);
        }
        var share = labDept == null ? 0 : t.LabShare;
        var keep = 100 - share;
        string Head(string name, double max) => $"{name} ({Show(max)})";
        var heads = new[]
        {
            Head("Total Evaluation", t.EvalWeight), Head("Mid Term Marks", t.MidWeight), Head("End Term Marks", t.FinalWeight),
            "Total Marks", labDept == null ? "Not Required" : $"Lab Work ({Show(share)}%)", "Total", "Grade"
        };
        for (var i = 0; i < heads.Length; i++)
        {
            var c = 4 + i;
            s.Block(6, c, 12, c, Col(c) + "6", Col(c) + "12");
            s.Text(6, c, heads[i]);
        }
        s.Block(13, 4, 13, 10, "D13", "J13");

        for (var i = 0; i < students.Count; i++)
        {
            var r = DeptFirst + i;
            var pr = PaperFirst + i;
            s.Height(r, 15);
            for (var c = 1; c <= 10; c++) s.Style(r, c, Col(c) + "15");
            s.Number(r, 1, i + 1);
            Who(s, r, 2, 3, paper, pr);
            s.Formula(r, 4, paper.Ref + At(pr, pc.Sessional));
            s.Formula(r, 5, paper.Ref + At(pr, pc.MidTotal));
            s.Formula(r, 6, paper.Ref + At(pr, pc.FinalTotal));
            s.Formula(r, 7, share == 0 ? $"SUM(D{r}:F{r})" : $"SUM(D{r}:F{r})*{Num(keep)}/100");
            if (labDept != null) s.Formula(r, 8, $"{labDept.Ref}G{LabDeptFirst + i}*{Num(share)}/100");
            s.Formula(r, 9, $"ROUND(G{r}+H{r},0)");
            s.Formula(r, 10, Grade(t, $"I{r}"));
        }
        if (students.Count > 0)
        {
            foreach (var (c, max) in new[] { (4, t.EvalWeight), (5, t.MidWeight), (6, t.FinalWeight), (7, keep), (8, share) })
                if (max > 0) Shade(s, c, DeptFirst, last, Num(max));
            Shade(s, 9, DeptFirst, last, "100");
            RedWhenEquals(s, 10, DeptFirst, last, "F");
        }
    }
}
