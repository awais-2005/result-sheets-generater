using System.Globalization;
using System.IO.Compression;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;

namespace ResultSheetGenerator.Services;

/// <summary>Style numbers, column widths and row heights of one sheet of the department's workbook.</summary>
public sealed class SheetLayout
{
    public Dictionary<string, int> Cells { get; set; } = new();
    public Dictionary<string, double> Heights { get; set; } = new();
    /// <summary>Column letter -> [width, default style].</summary>
    public Dictionary<string, double[]> Widths { get; set; } = new();

    public int Style(string address) => Cells.TryGetValue(address, out var s) ? s : 0;
}

/// <summary>
/// The look of the department's workbook (Resources/): its own style table, theme, logo and the layout of each sheet.
/// Generated cells point at the very same styles, so fonts, fills and borders match the original.
/// </summary>
public static class WorkbookAssets
{
    private static byte[] Read(string name)
    {
        var asm = Assembly.GetExecutingAssembly();
        var full = asm.GetManifestResourceNames().Single(n => n.EndsWith("." + name, StringComparison.OrdinalIgnoreCase));
        using var s = asm.GetManifestResourceStream(full)!;
        using var ms = new MemoryStream();
        s.CopyTo(ms);
        return ms.ToArray();
    }

    public static readonly byte[] Styles = Read("styles.xml");
    public static readonly byte[] Theme = Read("theme1.xml");
    public static readonly byte[] Logo = Read("logo.jpg");
    public static readonly Dictionary<string, SheetLayout> Layouts =
        JsonSerializer.Deserialize<Dictionary<string, SheetLayout>>(Read("layout.json"), new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
}

/// <summary>The looks of the conditional formats found in the department's workbook.</summary>
public enum Highlight { Green = 0, Red = 1, RedBlackText = 2, Pink = 3, StrongRed = 4, RedText = 5 }

public sealed class Sheet
{
    internal sealed class Cell
    {
        public int Style;
        public string? Text;
        public double? Number;
        public string? Formula;
    }

    public string Name { get; }
    public SheetLayout Layout { get; }
    internal readonly SortedDictionary<int, SortedDictionary<int, Cell>> Rows = new();
    internal readonly List<string> Merges = new();
    internal readonly Dictionary<int, double> ColWidths = new();
    internal readonly Dictionary<int, double> RowHeights = new();
    internal readonly List<(string Range, string Operator, string[] Values, Highlight Look)> Conditions = new();
    /// <summary>Logo size in EMU; null = no logo.</summary>
    public (int Cx, int Cy)? Logo { get; set; }
    public int Zoom { get; set; } = 90;
    public bool Selected { get; set; }

    public Sheet(string name, SheetLayout layout)
    {
        Name = name;
        Layout = layout;
    }

    /// <summary>The sheet name as it is written inside a formula.</summary>
    public string Ref => "'" + Name.Replace("'", "''") + "'!";

    public static string Col(int n)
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

    public static int Index(string letters) => letters.Aggregate(0, (a, c) => a * 26 + (c - 'A' + 1));

    public static string At(int row, int col) => Col(col) + row.ToString(CultureInfo.InvariantCulture);

    private Cell Get(int row, int col)
    {
        if (!Rows.TryGetValue(row, out var cells)) Rows[row] = cells = new();
        if (!cells.TryGetValue(col, out var cell)) cells[col] = cell = new();
        return cell;
    }

    /// <summary>Gives a cell the style of a cell of the original sheet.</summary>
    public void Style(int row, int col, string proto) => Get(row, col).Style = Layout.Style(proto);
    public void StyleIndex(int row, int col, int style) => Get(row, col).Style = style;
    public void Text(int row, int col, string? value) { var c = Get(row, col); c.Text = value ?? ""; c.Number = null; c.Formula = null; }
    public void Number(int row, int col, double value) { var c = Get(row, col); c.Number = value; c.Text = null; c.Formula = null; }
    public void Formula(int row, int col, string formula) { var c = Get(row, col); c.Formula = formula.TrimStart('='); c.Text = null; c.Number = null; }

    /// <summary>
    /// Styles a block like a block of the original (first and last rows/columns keep their own borders), and merges it.
    /// </summary>
    public void Block(int r1, int c1, int r2, int c2, string protoFrom, string? protoTo = null, bool merge = true)
    {
        var (pr1, pc1) = Split(protoFrom);
        var (pr2, pc2) = Split(protoTo ?? protoFrom);
        for (var r = r1; r <= r2; r++)
            for (var c = c1; c <= c2; c++)
            {
                var pr = r == r1 ? pr1 : r == r2 ? pr2 : Math.Min(pr1 + 1, pr2);
                var pc = c == c1 ? pc1 : c == c2 ? pc2 : Math.Min(pc1 + 1, pc2);
                Style(r, c, Col(pc) + pr);
            }
        if (merge && (r2 > r1 || c2 > c1)) Merges.Add(At(r1, c1) + ":" + At(r2, c2));
    }

    private static (int Row, int Col) Split(string address)
    {
        var letters = new string(address.TakeWhile(char.IsLetter).ToArray());
        return (int.Parse(address[letters.Length..], CultureInfo.InvariantCulture), Index(letters));
    }

    public void Width(int col, string protoColumn)
    {
        if (Layout.Widths.TryGetValue(protoColumn, out var w)) ColWidths[col] = w[0];
    }

    public void Height(int row, int protoRow)
    {
        if (Layout.Heights.TryGetValue(protoRow.ToString(CultureInfo.InvariantCulture), out var h)) RowHeights[row] = h;
    }

    /// <summary>A "cell value is ..." rule, as the department's workbook uses them.</summary>
    public void When(string range, string op, Highlight look, params string[] values) => Conditions.Add((range, op, values, look));
}

/// <summary>Writes sheets to an .xlsx file using the department workbook's style table.</summary>
public static class XlsxWriter
{
    private static readonly XNamespace Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace Rel = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace PackageRel = "http://schemas.openxmlformats.org/package/2006/relationships";
    private static readonly XNamespace Types = "http://schemas.openxmlformats.org/package/2006/content-types";
    private const string OfficeRel = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/";

    private static string N(double v) => v.ToString("0.##########", CultureInfo.InvariantCulture);

    /// <summary>Drops characters that XML cannot hold (they can arrive in pasted names).</summary>
    private static string Clean(string s) => new(s.Where(c => c is '\t' or '\n' or '\r' || (c >= ' ' && c != '\uFFFE' && c != '\uFFFF' && !char.IsSurrogate(c))).ToArray());

    public static byte[] Save(IReadOnlyList<Sheet> sheets)
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, true))
        {
            var withLogo = sheets.Select((s, i) => (s, i)).Where(x => x.s.Logo != null).ToList();

            var types = new XElement(Types + "Types",
                Default("rels", "application/vnd.openxmlformats-package.relationships+xml"),
                Default("xml", "application/xml"),
                Default("jpg", "image/jpeg"),
                Override("/xl/workbook.xml", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"),
                Override("/xl/styles.xml", "application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml"),
                Override("/xl/theme/theme1.xml", "application/vnd.openxmlformats-officedocument.theme+xml"),
                sheets.Select((_, i) => Override($"/xl/worksheets/sheet{i + 1}.xml", "application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml")),
                withLogo.Select(x => Override($"/xl/drawings/drawing{x.i + 1}.xml", "application/vnd.openxmlformats-officedocument.drawing+xml")));
            Write(zip, "[Content_Types].xml", types);

            Write(zip, "_rels/.rels", Relationships(("rId1", "officeDocument", "xl/workbook.xml")));

            Write(zip, "xl/workbook.xml", new XElement(Main + "workbook", new XAttribute(XNamespace.Xmlns + "r", Rel),
                new XElement(Main + "bookViews", new XElement(Main + "workbookView")),
                new XElement(Main + "sheets", sheets.Select((s, i) => new XElement(Main + "sheet",
                    new XAttribute("name", s.Name), new XAttribute("sheetId", i + 1), new XAttribute(Rel + "id", "rId" + (i + 1))))),
                // Excel works the formulas out when the file is opened.
                new XElement(Main + "calcPr", new XAttribute("calcId", 191029), new XAttribute("fullCalcOnLoad", 1))));

            Write(zip, "xl/_rels/workbook.xml.rels", Relationships(sheets
                .Select((_, i) => ("rId" + (i + 1), "worksheet", $"worksheets/sheet{i + 1}.xml"))
                .Append(("rId" + (sheets.Count + 1), "styles", "styles.xml"))
                .Append(("rId" + (sheets.Count + 2), "theme", "theme/theme1.xml"))
                .ToArray()));

            var (styles, noFill) = BuildStyles(sheets);
            Write(zip, "xl/styles.xml", styles);
            WriteBytes(zip, "xl/theme/theme1.xml", WorkbookAssets.Theme);
            if (withLogo.Count > 0) WriteBytes(zip, "xl/media/logo.jpg", WorkbookAssets.Logo);

            for (var i = 0; i < sheets.Count; i++)
            {
                var s = sheets[i];
                Write(zip, $"xl/worksheets/sheet{i + 1}.xml", Worksheet(s, noFill));
                if (s.Logo is not { } size) continue;
                Write(zip, $"xl/worksheets/_rels/sheet{i + 1}.xml.rels", Relationships(("rId1", "drawing", $"../drawings/drawing{i + 1}.xml")));
                Write(zip, $"xl/drawings/_rels/drawing{i + 1}.xml.rels", Relationships(("rId1", "image", "../media/logo.jpg")));
                Write(zip, $"xl/drawings/drawing{i + 1}.xml", Drawing(size.Cx, size.Cy));
            }
        }
        return ms.ToArray();
    }

    /// <summary>Cells marked with this style number bit lose their fill (colours that were painted by hand in the original).</summary>
    public const int NoFill = 1 << 20;

    private static (XElement, Dictionary<int, int>) BuildStyles(IReadOnlyList<Sheet> sheets)
    {
        var root = XDocument.Load(new MemoryStream(WorkbookAssets.Styles)).Root!;

        XElement Dxf(string? fill, string? font) => new(Main + "dxf",
            font == null ? null : new XElement(Main + "font", new XElement(Main + "color", new XAttribute("rgb", font))),
            fill == null ? null : new XElement(Main + "fill", new XElement(Main + "patternFill", new XAttribute("patternType", "solid"),
                new XElement(Main + "fgColor", new XAttribute("rgb", fill)), new XElement(Main + "bgColor", new XAttribute("rgb", fill)))));

        // Order must match the Highlight enum. These are the looks of the original workbook.
        root.Element(Main + "dxfs")!.ReplaceWith(new XElement(Main + "dxfs", new XAttribute("count", 6),
            Dxf("FFB7E1CD", null), Dxf("FFF4CCCC", null), Dxf("FFF4CCCC", "FF000000"),
            Dxf("FFFFC7CE", "FF9C0006"), Dxf("FFFF8080", null), Dxf(null, "FF9C0006")));

        var xfs = root.Element(Main + "cellXfs")!;
        var list = xfs.Elements(Main + "xf").ToList();
        var map = new Dictionary<int, int>();
        foreach (var style in sheets.SelectMany(s => s.Rows.Values).SelectMany(r => r.Values).Select(c => c.Style).Where(s => s >= NoFill).Distinct())
        {
            var copy = new XElement(list[style - NoFill]);
            copy.SetAttributeValue("fillId", 0);
            xfs.Add(copy);
            map[style] = xfs.Elements(Main + "xf").Count() - 1;
        }
        xfs.SetAttributeValue("count", xfs.Elements(Main + "xf").Count());
        return (root, map);
    }

    private static XElement Worksheet(Sheet s, Dictionary<int, int> noFill)
    {
        var view = new XElement(Main + "sheetView", new XAttribute("zoomScale", s.Zoom), new XAttribute("zoomScaleNormal", s.Zoom),
            s.Selected ? new XAttribute("tabSelected", 1) : null, new XAttribute("workbookViewId", 0));

        var data = new XElement(Main + "sheetData",
            s.Rows.Keys.Union(s.RowHeights.Keys).OrderBy(r => r).Select(r => new XElement(Main + "row",
                new XAttribute("r", r),
                s.RowHeights.TryGetValue(r, out var h) ? new object[] { new XAttribute("ht", N(h)), new XAttribute("customHeight", 1) } : null,
                s.Rows.TryGetValue(r, out var cells) ? cells.Select(kv => CellXml(r, kv.Key, kv.Value, noFill)) : null)));

        var priority = 1;
        return new XElement(Main + "worksheet", new XAttribute(XNamespace.Xmlns + "r", Rel),
            new XElement(Main + "sheetPr", new XElement(Main + "pageSetUpPr", new XAttribute("fitToPage", 1))),
            new XElement(Main + "sheetViews", view),
            new XElement(Main + "sheetFormatPr", new XAttribute("defaultColWidth", "12.625"), new XAttribute("defaultRowHeight", 15)),
            s.ColWidths.Count == 0 ? null : new XElement(Main + "cols", s.ColWidths.OrderBy(k => k.Key).Select(k => new XElement(Main + "col",
                new XAttribute("min", k.Key), new XAttribute("max", k.Key), new XAttribute("width", N(k.Value)), new XAttribute("customWidth", 1)))),
            data,
            s.Merges.Count == 0 ? null : new XElement(Main + "mergeCells", new XAttribute("count", s.Merges.Count),
                s.Merges.Select(m => new XElement(Main + "mergeCell", new XAttribute("ref", m)))),
            s.Conditions.Select(c => new XElement(Main + "conditionalFormatting", new XAttribute("sqref", c.Range),
                new XElement(Main + "cfRule", new XAttribute("type", "cellIs"), new XAttribute("dxfId", (int)c.Look),
                    new XAttribute("priority", priority++), new XAttribute("operator", c.Operator),
                    c.Values.Select(v => new XElement(Main + "formula", v))))),
            new XElement(Main + "pageMargins", new XAttribute("left", 0.3), new XAttribute("right", 0.3), new XAttribute("top", 0.5),
                new XAttribute("bottom", 0.5), new XAttribute("header", 0.3), new XAttribute("footer", 0.3)),
            new XElement(Main + "pageSetup", new XAttribute("paperSize", 9), new XAttribute("orientation", "landscape"),
                new XAttribute("fitToWidth", 1), new XAttribute("fitToHeight", 0)),
            s.Logo == null ? null : new XElement(Main + "drawing", new XAttribute(Rel + "id", "rId1")));
    }

    private static XElement CellXml(int row, int col, Sheet.Cell c, Dictionary<int, int> noFill)
    {
        var e = new XElement(Main + "c", new XAttribute("r", Sheet.At(row, col)),
            new XAttribute("s", noFill.TryGetValue(c.Style, out var mapped) ? mapped : c.Style));
        if (c.Formula != null) e.Add(new XElement(Main + "f", Clean(c.Formula)));
        else if (c.Number is double n) e.Add(new XElement(Main + "v", N(n)));
        else if (!string.IsNullOrEmpty(c.Text))
        {
            // Inline text is always text: a name such as "=1+1" can never become a formula.
            e.Add(new XAttribute("t", "inlineStr"),
                new XElement(Main + "is", new XElement(Main + "t", new XAttribute(XNamespace.Xml + "space", "preserve"), Clean(c.Text))));
        }
        return e;
    }

    private static XElement Drawing(int cx, int cy)
    {
        XNamespace xdr = "http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing";
        XNamespace a = "http://schemas.openxmlformats.org/drawingml/2006/main";
        return new XElement(xdr + "wsDr", new XAttribute(XNamespace.Xmlns + "xdr", xdr), new XAttribute(XNamespace.Xmlns + "a", a),
            new XElement(xdr + "oneCellAnchor",
                new XElement(xdr + "from", new XElement(xdr + "col", 0), new XElement(xdr + "colOff", 19050),
                    new XElement(xdr + "row", 0), new XElement(xdr + "rowOff", 38100)),
                new XElement(xdr + "ext", new XAttribute("cx", cx), new XAttribute("cy", cy)),
                new XElement(xdr + "pic",
                    new XElement(xdr + "nvPicPr",
                        new XElement(xdr + "cNvPr", new XAttribute("id", 2), new XAttribute("name", "University logo")),
                        new XElement(xdr + "cNvPicPr")),
                    new XElement(xdr + "blipFill",
                        new XElement(a + "blip", new XAttribute(XNamespace.Xmlns + "r", Rel), new XAttribute(Rel + "embed", "rId1")),
                        new XElement(a + "stretch", new XElement(a + "fillRect"))),
                    new XElement(xdr + "spPr", new XElement(a + "prstGeom", new XAttribute("prst", "rect"), new XElement(a + "avLst")))),
                new XElement(xdr + "clientData")));
    }

    private static XElement Default(string ext, string type) =>
        new(Types + "Default", new XAttribute("Extension", ext), new XAttribute("ContentType", type));

    private static XElement Override(string part, string type) =>
        new(Types + "Override", new XAttribute("PartName", part), new XAttribute("ContentType", type));

    private static XElement Relationships(params (string Id, string Type, string Target)[] items) =>
        new(PackageRel + "Relationships", items.Select(i => new XElement(PackageRel + "Relationship",
            new XAttribute("Id", i.Id), new XAttribute("Type", OfficeRel + i.Type), new XAttribute("Target", i.Target))));

    private static void Write(ZipArchive zip, string path, XElement root)
    {
        using var stream = zip.CreateEntry(path, CompressionLevel.Optimal).Open();
        new XDocument(new XDeclaration("1.0", "UTF-8", "yes"), root).Save(stream, SaveOptions.DisableFormatting);
    }

    private static void WriteBytes(ZipArchive zip, string path, byte[] bytes)
    {
        using var stream = zip.CreateEntry(path, CompressionLevel.Optimal).Open();
        stream.Write(bytes);
    }
}
