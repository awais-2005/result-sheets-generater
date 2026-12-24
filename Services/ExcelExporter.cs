using System.Globalization;
using ClosedXML.Excel;
using ResultSheetGenerator.Models;

namespace ResultSheetGenerator.Services;

/// <summary>
/// Builds the workbook: Input (the only sheet the teacher edits), Department and OBE (live formulas
/// that read from Input), and Grading (grade lookup table).
/// </summary>
public static class ExcelExporter
{
    private const int InKindRow = 9;      // assessment type of each item (helper row for the scale factors)
    private const int InScaleRow = 11;    // marks scale factor of each item (section marks / total max of the section)
    private const int InHeaderRow = 14;   // item names
    private const int InMaxRow = 15;      // max marks
    private const int InFirstRow = 16;    // first student

    private const int ObeWeightRow = 14;
    private const int ObeFirstRow = 15;

    private static readonly XLColor HeadFill = XLColor.FromHtml("#DCE6F1");
    private static readonly XLColor EditFill = XLColor.FromHtml("#FFF8DC");

    private class InputLayout
    {
        public int InternalCol, MidCol, EndCol, TotalCol;
        public int LastRow;
    }

    public static byte[] Build(Template t, List<Student> students)
    {
        using var wb = new XLWorkbook();
        var items = Calculator.OrderedItems(t);

        var wsIn = wb.Worksheets.Add("Input");
        var wsDept = wb.Worksheets.Add("Department");
        var wsObe = wb.Worksheets.Add("OBE");
        var wsGr = wb.Worksheets.Add("Grading");

        var layout = BuildInput(wsIn, t, students, items);
        BuildGrading(wsGr, t);
        BuildDepartment(wsDept, t, students, layout);
        BuildObe(wsObe, t, students, items);

        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    // ---------------------------------------------------------------- helpers

    private static string Col(int n)
    {
        var s = "";
        while (n > 0)
        {
            n--;
            s = (char)('A' + n % 26) + s;
            n /= 26;
        }
        return s;
    }

    private static string Fmt(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);

    private static string KindLabel(ItemKind k) => k switch
    {
        ItemKind.Mid => "Mid Term",
        ItemKind.Final => "Final Term",
        _ => k.ToString()
    };

    private static void Box(IXLRange r)
    {
        r.Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
        r.Style.Border.InsideBorder = XLBorderStyleValues.Thin;
    }

    private static void Head(IXLRange r)
    {
        r.Style.Font.Bold = true;
        r.Style.Fill.BackgroundColor = HeadFill;
        r.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
        r.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
        r.Style.Alignment.WrapText = true;
    }

    private static void TitleLine(IXLWorksheet ws, int row, int lastCol, string formula, bool bold)
    {
        ws.Cell(row, 1).FormulaA1 = formula;
        var r = ws.Range(row, 1, row, lastCol);
        r.Merge();
        r.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
        r.Style.Font.Bold = bold;
    }

    // ---------------------------------------------------------------- Input

    private static InputLayout BuildInput(IXLWorksheet ws, Template t, List<Student> students, List<ItemRef> items)
    {
        var header = new[]
        {
            ("University", t.University), ("Faculty", t.Faculty), ("Department", t.Department),
            ("Class", t.ClassName), ("Semester", t.Semester), ("Batch", t.Batch),
            ("Session", t.Session), ("Subject", t.Subject), ("Teacher", t.Teacher), ("Cr Hrs", t.CrHrs)
        };
        for (var i = 0; i < header.Length; i++)
        {
            ws.Cell(i + 1, 1).Value = header[i].Item1;
            ws.Cell(i + 1, 1).Style.Font.Bold = true;
            ws.Cell(i + 1, 2).Value = header[i].Item2 ?? "";
            ws.Cell(i + 1, 2).Style.Fill.BackgroundColor = EditFill;
        }

        const int firstItemCol = 4;
        var groupTitle = new Dictionary<string, string>
        {
            { "Internal", "Quizzes / Assignments / Project" },
            { "Mid", "Mid Term" },
            { "Final", "End Term" }
        };

        // column range of each group
        var range = new Dictionary<string, (int First, int Last)>();
        for (var ix = 0; ix < items.Count; ix++)
        {
            var g = Calculator.GroupOf(items[ix].Item.Kind);
            var col = firstItemCol + ix;
            range[g] = range.ContainsKey(g) ? (range[g].First, col) : (col, col);
        }

        // item headers
        for (var ix = 0; ix < items.Count; ix++)
        {
            var col = firstItemCol + ix;
            ws.Cell(13, col).Value = "CLO " + items[ix].Clo.No;
            ws.Cell(InHeaderRow, col).Value = items[ix].Item.Name;
            ws.Cell(InMaxRow, col).Value = items[ix].Item.Max;
        }
        foreach (var kv in range)
        {
            ws.Cell(12, kv.Value.First).Value = groupTitle[kv.Key];
            if (kv.Value.Last > kv.Value.First) ws.Range(12, kv.Value.First, 12, kv.Value.Last).Merge();
        }

        // Marks distribution + scale factors. The items of a section can add up to more or less than the section's marks;
        // each item is then worth (its max) x (section marks / total max of the section). Edit the section marks in F2:F7 to rescale.
        if (items.Count > 0)
        {
            var kinds = items.Select(x => x.Item.Kind).Distinct().OrderBy(k => (int)k).ToList();
            ws.Cell(1, 4).Value = "Marks distribution";
            ws.Range(1, 4, 1, 5).Merge();
            ws.Cell(1, 6).Value = "Marks";
            Head(ws.Range(1, 4, 1, 6));
            for (var ki = 0; ki < kinds.Count; ki++)
            {
                var raw = items.Where(x => x.Item.Kind == kinds[ki]).Sum(x => x.Item.Max);
                var target = t.SectionMarks != null && t.SectionMarks.TryGetValue(kinds[ki].ToString(), out var tv) ? tv : raw;
                ws.Cell(2 + ki, 4).Value = KindLabel(kinds[ki]);
                ws.Range(2 + ki, 4, 2 + ki, 5).Merge();
                ws.Cell(2 + ki, 6).Value = target;
                ws.Cell(2 + ki, 6).Style.Fill.BackgroundColor = EditFill;
            }
            Box(ws.Range(1, 4, 1 + kinds.Count, 6));

            var lastItemCol = firstItemCol + items.Count - 1;
            var kindRange = $"${Col(firstItemCol)}${InKindRow}:${Col(lastItemCol)}${InKindRow}";
            var maxRange = $"${Col(firstItemCol)}${InMaxRow}:${Col(lastItemCol)}${InMaxRow}";
            var labelRange = $"$D$2:$D${1 + kinds.Count}";
            var marksRange = $"$F$2:$F${1 + kinds.Count}";

            ws.Cell(InKindRow, 3).Value = "Item type";
            ws.Cell(InScaleRow, 3).Value = "Scale factor";
            for (var ix = 0; ix < items.Count; ix++)
            {
                var col = firstItemCol + ix;
                var c = Col(col);
                ws.Cell(InKindRow, col).Value = KindLabel(items[ix].Item.Kind);
                ws.Cell(InScaleRow, col).FormulaA1 =
                    $"=IFERROR(INDEX({marksRange},MATCH({c}{InKindRow},{labelRange},0))/SUMIF({kindRange},{c}{InKindRow},{maxRange}),1)";
            }
            var helper = ws.Range(InKindRow, 3, InScaleRow, lastItemCol);
            helper.Style.Font.FontColor = XLColor.Gray;
            helper.Style.Font.Italic = true;
            ws.Range(InKindRow, firstItemCol, InScaleRow, lastItemCol).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
            ws.Range(InScaleRow, firstItemCol, InScaleRow, lastItemCol).Style.NumberFormat.Format = "0.####";
        }

        // fixed columns
        ws.Cell(InHeaderRow, 1).Value = "S #";
        ws.Cell(InHeaderRow, 2).Value = "Roll #";
        ws.Cell(InHeaderRow, 3).Value = "Name";
        ws.Cell(InMaxRow, 3).Value = "Max marks";

        // computed columns
        var lay = new InputLayout();
        var ic = firstItemCol + items.Count;
        lay.InternalCol = ic;
        lay.MidCol = ic + 1;
        lay.EndCol = ic + 2;
        lay.TotalCol = ic + 3;

        ws.Cell(12, ic).Value = "Totals (calculated)";
        ws.Range(12, ic, 12, ic + 3).Merge();
        ws.Cell(InHeaderRow, lay.InternalCol).Value = "Internal";
        ws.Cell(InHeaderRow, lay.MidCol).Value = "Mid Term";
        ws.Cell(InHeaderRow, lay.EndCol).Value = "End Term";
        ws.Cell(InHeaderRow, lay.TotalCol).Value = "Total";

        // Raw marks x scale factor, so a section whose items add up to more (or less) than its marks still totals correctly.
        string GroupSum(string g, int row) =>
            range.ContainsKey(g)
                ? $"=SUMPRODUCT({Col(range[g].First)}{row}:{Col(range[g].Last)}{row},{Col(range[g].First)}${InScaleRow}:{Col(range[g].Last)}${InScaleRow})"
                : "=0";

        ws.Cell(InMaxRow, lay.InternalCol).FormulaA1 = GroupSum("Internal", InMaxRow);
        ws.Cell(InMaxRow, lay.MidCol).FormulaA1 = GroupSum("Mid", InMaxRow);
        ws.Cell(InMaxRow, lay.EndCol).FormulaA1 = GroupSum("Final", InMaxRow);
        ws.Cell(InMaxRow, lay.TotalCol).FormulaA1 =
            $"={Col(lay.InternalCol)}{InMaxRow}+{Col(lay.MidCol)}{InMaxRow}+{Col(lay.EndCol)}{InMaxRow}";

        // students
        for (var si = 0; si < students.Count; si++)
        {
            var r = InFirstRow + si;
            var s = students[si];
            ws.Cell(r, 1).Value = si + 1;
            ws.Cell(r, 2).Value = s.Roll ?? "";
            ws.Cell(r, 3).Value = s.Name ?? "";

            for (var ix = 0; ix < items.Count; ix++)
            {
                if (s.Marks != null &&
                    s.Marks.TryGetValue(items[ix].Item.Id, out var m) && m.HasValue)
                {
                    ws.Cell(r, firstItemCol + ix).Value = m.Value;
                }
            }

            ws.Cell(r, lay.InternalCol).FormulaA1 = GroupSum("Internal", r);
            ws.Cell(r, lay.MidCol).FormulaA1 = GroupSum("Mid", r);
            ws.Cell(r, lay.EndCol).FormulaA1 = GroupSum("Final", r);
            ws.Cell(r, lay.TotalCol).FormulaA1 =
                $"={Col(lay.InternalCol)}{r}+{Col(lay.MidCol)}{r}+{Col(lay.EndCol)}{r}";
        }

        var last = Math.Max(InFirstRow + students.Count - 1, InMaxRow);
        lay.LastRow = last;

        // styling
        Head(ws.Range(12, 1, InHeaderRow, lay.TotalCol));
        ws.Range(InMaxRow, 1, InMaxRow, lay.TotalCol).Style.Font.Bold = true;
        Box(ws.Range(12, 1, last, lay.TotalCol));
        if (items.Count > 0)
            ws.Range(InMaxRow, firstItemCol, InMaxRow, ic - 1).Style.Fill.BackgroundColor = EditFill;
        if (students.Count > 0)
            ws.Range(InFirstRow, 2, last, ic - 1).Style.Fill.BackgroundColor = EditFill;
        ws.Range(InFirstRow, lay.InternalCol, last, lay.TotalCol).Style.NumberFormat.Format = "0.##";

        ws.Column(1).Width = 7;
        ws.Column(2).Width = 16;
        ws.Column(3).Width = 28;
        for (var c = firstItemCol; c <= lay.TotalCol; c++) ws.Column(c).Width = 11;
        ws.SheetView.FreezeColumns(3);

        return lay;
    }

    // ---------------------------------------------------------------- Grading

    private static void BuildGrading(IXLWorksheet ws, Template t)
    {
        ws.Cell(1, 1).Value = "Min total (rounded)";
        ws.Cell(1, 2).Value = "Grade";
        Head(ws.Range(1, 1, 1, 2));
        var bands = t.Grades.OrderBy(g => g.MinTotal).ToList();
        for (var i = 0; i < bands.Count; i++)
        {
            ws.Cell(i + 2, 1).Value = bands[i].MinTotal;
            ws.Cell(i + 2, 2).Value = bands[i].Grade;
        }
        Box(ws.Range(1, 1, bands.Count + 1, 2));
        ws.Column(1).Width = 20;
        ws.Column(2).Width = 10;
    }

    // ---------------------------------------------------------------- Department

    private static void BuildDepartment(IXLWorksheet ws, Template t, List<Student> students, InputLayout lay)
    {
        const int lastCol = 9;
        TitleLine(ws, 1, lastCol, "=Input!B1", true);
        TitleLine(ws, 2, lastCol, "=Input!B2", true);
        TitleLine(ws, 3, lastCol, "=Input!B3", true);
        TitleLine(ws, 4, lastCol, "=Input!B4", true);
        TitleLine(ws, 5, lastCol, "=\"Result - \"&Input!B5", true);

        var info = new[] { ("Subject :", "=Input!B8"), ("Session", "=Input!B7"), ("Teacher", "=Input!B9"), ("Cr Hrs", "=Input!B10") };
        for (var i = 0; i < info.Length; i++)
        {
            ws.Cell(6 + i, 1).Value = info[i].Item1;
            ws.Cell(6 + i, 1).Style.Font.Bold = true;
            ws.Cell(6 + i, 3).FormulaA1 = info[i].Item2;
        }

        const int hr = 11;
        var heads = new[]
        {
            "S #", "Roll #", "Name of the students",
            $"Total Evaluation ({Fmt(t.EvalWeight)})",
            $"Mid Term Marks ({Fmt(t.MidWeight)})",
            $"End Term Marks ({Fmt(t.FinalWeight)})",
            "Total Marks", "Total (rounded)", "Grade"
        };
        for (var c = 0; c < heads.Length; c++) ws.Cell(hr, c + 1).Value = heads[c];
        Head(ws.Range(hr, 1, hr, lastCol));

        var gradeLast = t.Grades.Count + 1;
        for (var si = 0; si < students.Count; si++)
        {
            var r = hr + 1 + si;
            var ir = InFirstRow + si;
            ws.Cell(r, 1).FormulaA1 = $"=Input!A{ir}";
            ws.Cell(r, 2).FormulaA1 = $"=IF(Input!B{ir}=\"\",\"\",Input!B{ir})";
            ws.Cell(r, 3).FormulaA1 = $"=IF(Input!C{ir}=\"\",\"\",Input!C{ir})";
            ws.Cell(r, 4).FormulaA1 = $"=Input!{Col(lay.InternalCol)}{ir}";
            ws.Cell(r, 5).FormulaA1 = $"=Input!{Col(lay.MidCol)}{ir}";
            ws.Cell(r, 6).FormulaA1 = $"=Input!{Col(lay.EndCol)}{ir}";
            ws.Cell(r, 7).FormulaA1 = $"=Input!{Col(lay.TotalCol)}{ir}";
            ws.Cell(r, 8).FormulaA1 = $"=ROUND(G{r},0)";
            ws.Cell(r, 9).FormulaA1 = $"=LOOKUP(H{r},Grading!$A$2:$A${gradeLast},Grading!$B$2:$B${gradeLast})";
        }

        var last = Math.Max(hr + students.Count, hr);
        Box(ws.Range(hr, 1, last, lastCol));
        if (students.Count > 0)
        {
            ws.Range(hr + 1, 4, last, 8).Style.NumberFormat.Format = "0.##";
            ws.Range(hr + 1, 1, last, 2).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
            ws.Range(hr + 1, 9, last, 9).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
        }

        ws.Column(1).Width = 8;
        ws.Column(2).Width = 16;
        ws.Column(3).Width = 28;
        for (var c = 4; c <= lastCol; c++) ws.Column(c).Width = 14;
        ws.Row(hr).Height = 32;
    }

    // ---------------------------------------------------------------- OBE

    private static void BuildObe(IXLWorksheet ws, Template t, List<Student> students, List<ItemRef> items)
    {
        TitleLine(ws, 1, 8, "=Input!B3", true);
        TitleLine(ws, 2, 8, "=Input!B2", false);
        TitleLine(ws, 3, 8, "=Input!B1", false);
        TitleLine(ws, 5, 8, "=\"CLOs / PLOs Direct Assessments (\"&Input!B5&\")\"", true);

        var info = new[] { ("Subject", "=Input!B8"), ("Teacher", "=Input!B9"), ("Semester", "=Input!B5"), ("Batch", "=Input!B6") };
        for (var i = 0; i < info.Length; i++)
        {
            ws.Cell(6 + i, 1).Value = info[i].Item1;
            ws.Cell(6 + i, 1).Style.Font.Bold = true;
            ws.Cell(6 + i, 3).FormulaA1 = info[i].Item2;
        }
        ws.Cell(10, 1).Value = "CLO achieved if weighted total >=";
        ws.Cell(10, 1).Style.Font.Bold = true;
        ws.Cell(10, 3).Value = t.CloThreshold;
        ws.Cell(10, 3).Style.Fill.BackgroundColor = EditFill;

        ws.Cell(13, 1).Value = "S #";
        ws.Cell(13, 2).Value = "Roll #";
        ws.Cell(13, 3).Value = "Name";
        ws.Cell(ObeWeightRow, 3).Value = "% Weightage (editable)";

        var col = 4;
        var weightedCol = new Dictionary<int, int>(); // CLO no -> column of its Weighted Total

        foreach (var clo in t.Clos)
        {
            var kinds = Calculator.KindsOf(clo);
            if (kinds.Count == 0) continue;

            var startCol = col;
            ws.Cell(12, startCol).Value = "CLO " + clo.No + (string.IsNullOrWhiteSpace(clo.Plo) ? "" : " - " + clo.Plo);
            ws.Range(12, startCol, 12, startCol + kinds.Count + 1).Merge();

            var firstKindCol = col;
            foreach (var k in kinds)
            {
                var idx = new List<int>();
                for (var ix = 0; ix < items.Count; ix++)
                    if (ReferenceEquals(items[ix].Clo, clo) && items[ix].Item.Kind == k) idx.Add(ix);

                var inFirst = Col(4 + idx.Min());
                var inLast = Col(4 + idx.Max());

                ws.Cell(13, col).Value = KindLabel(k);
                ws.Cell(ObeWeightRow, col).Value = Calculator.KindWeight(clo, k);
                ws.Cell(ObeWeightRow, col).Style.Fill.BackgroundColor = EditFill;

                for (var si = 0; si < students.Count; si++)
                {
                    var r = ObeFirstRow + si;
                    var ir = InFirstRow + si;
                    var rng = $"Input!{inFirst}{ir}:{inLast}{ir}";
                    var mx = $"Input!{inFirst}${InMaxRow}:{inLast}${InMaxRow}";
                    // blank marks are skipped in both numerator and denominator
                    ws.Cell(r, col).FormulaA1 =
                        $"=IFERROR(SUM({rng})/SUMPRODUCT(--ISNUMBER({rng}),{mx})*100,0)";
                }
                col++;
            }
            var lastKindCol = col - 1;

            var wc = col;
            var ac = col + 1;
            ws.Cell(13, wc).Value = "Weighted Total";
            ws.Cell(13, ac).Value = "CLO Achieved";
            weightedCol[clo.No] = wc;

            for (var si = 0; si < students.Count; si++)
            {
                var r = ObeFirstRow + si;
                ws.Cell(r, wc).FormulaA1 =
                    $"=ROUND(SUMPRODUCT({Col(firstKindCol)}{r}:{Col(lastKindCol)}{r},{Col(firstKindCol)}${ObeWeightRow}:{Col(lastKindCol)}${ObeWeightRow})/100,0)";
                ws.Cell(r, ac).FormulaA1 = $"=IF({Col(wc)}{r}>=$C$10,\"Y\",\"N\")";
            }
            col += 2;
        }

        // PLO attainment
        var plos = t.Clos.Select(c => (c.Plo ?? "").Trim()).Where(p => p != "").Distinct().ToList();
        var lastCol = col - 1;
        if (plos.Count > 0 && weightedCol.Count > 0)
        {
            col++; // spacer column
            var ploStart = col;
            ws.Cell(12, ploStart).Value = "PLO's Attainment";
            if (plos.Count > 1) ws.Range(12, ploStart, 12, ploStart + plos.Count - 1).Merge();

            foreach (var plo in plos)
            {
                ws.Cell(13, col).Value = plo;
                var mapped = t.Clos
                    .Where(c => (c.Plo ?? "").Trim() == plo && weightedCol.ContainsKey(c.No))
                    .Select(c => weightedCol[c.No])
                    .ToList();
                for (var si = 0; si < students.Count; si++)
                {
                    var r = ObeFirstRow + si;
                    var cells = string.Join(",", mapped.Select(m => $"{Col(m)}{r}"));
                    ws.Cell(r, col).FormulaA1 = mapped.Count > 0 ? $"=ROUND(AVERAGE({cells}),0)" : "=0";
                }
                col++;
            }
            lastCol = col - 1;
        }

        if (lastCol < 4) lastCol = 4;
        var last = Math.Max(ObeFirstRow + students.Count - 1, ObeWeightRow);
        Head(ws.Range(12, 1, 13, lastCol));
        Box(ws.Range(12, 1, last, lastCol));
        ws.Range(ObeWeightRow, 1, ObeWeightRow, lastCol).Style.Font.Bold = true;

        for (var si = 0; si < students.Count; si++)
        {
            var r = ObeFirstRow + si;
            ws.Cell(r, 1).FormulaA1 = $"=Input!A{InFirstRow + si}";
            ws.Cell(r, 2).FormulaA1 = $"=IF(Input!B{InFirstRow + si}=\"\",\"\",Input!B{InFirstRow + si})";
            ws.Cell(r, 3).FormulaA1 = $"=IF(Input!C{InFirstRow + si}=\"\",\"\",Input!C{InFirstRow + si})";
        }
        if (students.Count > 0)
            ws.Range(ObeFirstRow, 4, last, lastCol).Style.NumberFormat.Format = "0.#";

        ws.Column(1).Width = 8;
        ws.Column(2).Width = 16;
        ws.Column(3).Width = 28;
        for (var c = 4; c <= lastCol; c++) ws.Column(c).Width = 12;
        ws.Row(13).Height = 32;
        ws.SheetView.FreezeColumns(3);
    }
}
