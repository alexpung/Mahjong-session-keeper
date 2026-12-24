using System.Globalization;
using System.IO.Compression;
using System.Net;
using System.Text;

namespace MahjongSessionKeeper.App.Services;

/// <summary>How a number looks in its cell. It stays a number, to sort and add up.</summary>
public enum CellStyle
{
    Plain,
    Heading,

    /// <summary>Above a column of numbers: on the right, as they are.</summary>
    NumberHeading,

    /// <summary>4.5</summary>
    Number,

    /// <summary>25,000</summary>
    Whole,

    /// <summary>+120</summary>
    SignedWhole,

    /// <summary>+52.3</summary>
    SignedTenths,
}

/// <summary>A cell: a text, a number, or empty.</summary>
public readonly record struct Cell(string? Text, decimal? Number, CellStyle Style)
{
    public static implicit operator Cell(string? text) => new(text, null, CellStyle.Plain);
    public static implicit operator Cell(int number) => new(null, number, CellStyle.Number);

    public static Cell Of(decimal? number, CellStyle style) => new(null, number, style);
    public static Cell Heading(string text) => new(text, null, CellStyle.Heading);
    public static Cell NumberHeading(string text) => new(text, null, CellStyle.NumberHeading);
}

/// <param name="Frozen">How many rows at the top stay in view.</param>
public sealed record Sheet(string Name, IReadOnlyList<IReadOnlyList<Cell>> Rows, int Frozen);

/// <summary>
/// Writes a small Excel file (.xlsx: a ZIP of XML parts). Texts are kept as texts, so a player's name that looks like
/// a formula isn't one.
/// </summary>
public static class Spreadsheet
{
    public const string MediaType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    private const string Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private const string Relationships = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private const string PackageRelationships = "http://schemas.openxmlformats.org/package/2006/relationships";
    private const string ContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml";

    public static byte[] Write(IReadOnlyList<Sheet> sheets)
    {
        ArgumentNullException.ThrowIfNull(sheets);
        var numbered = sheets.Select((sheet, i) => (Sheet: sheet, Number: i + 1)).ToList();
        var texts = new Dictionary<string, int>();
        using var file = new MemoryStream();
        using (var zip = new ZipArchive(file, ZipArchiveMode.Create, leaveOpen: true))
        {
            Add(zip, "[Content_Types].xml", $"""
                <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Override PartName="/xl/workbook.xml" ContentType="{ContentType}.sheet.main+xml"/><Override PartName="/xl/styles.xml" ContentType="{ContentType}.styles+xml"/><Override PartName="/xl/sharedStrings.xml" ContentType="{ContentType}.sharedStrings+xml"/>{Each(s => $"<Override PartName=\"/xl/worksheets/sheet{s.Number}.xml\" ContentType=\"{ContentType}.worksheet+xml\"/>")}</Types>
                """);
            Add(zip, "_rels/.rels", $"""
                <Relationships xmlns="{PackageRelationships}"><Relationship Id="rId1" Type="{Relationships}/officeDocument" Target="xl/workbook.xml"/></Relationships>
                """);
            Add(zip, "xl/workbook.xml", $"""
                <workbook xmlns="{Main}" xmlns:r="{Relationships}"><sheets>{Each(s => $"<sheet name=\"{Escape(s.Sheet.Name)}\" sheetId=\"{s.Number}\" r:id=\"rId{s.Number}\"/>")}</sheets></workbook>
                """);
            Add(zip, "xl/_rels/workbook.xml.rels", $"""
                <Relationships xmlns="{PackageRelationships}">{Each(s => $"<Relationship Id=\"rId{s.Number}\" Type=\"{Relationships}/worksheet\" Target=\"worksheets/sheet{s.Number}.xml\"/>")}<Relationship Id="rId{sheets.Count + 1}" Type="{Relationships}/styles" Target="styles.xml"/><Relationship Id="rId{sheets.Count + 2}" Type="{Relationships}/sharedStrings" Target="sharedStrings.xml"/></Relationships>
                """);
            // The formats in cellXfs are in the order of CellStyle.
            Add(zip, "xl/styles.xml", $"""
                <styleSheet xmlns="{Main}"><numFmts count="2"><numFmt numFmtId="164" formatCode="+#,##0;-#,##0;0"/><numFmt numFmtId="165" formatCode="+#,##0.0;-#,##0.0;0.0"/></numFmts><fonts count="2"><font><sz val="11"/><name val="Calibri"/></font><font><b/><sz val="11"/><name val="Calibri"/></font></fonts><fills count="2"><fill><patternFill patternType="none"/></fill><fill><patternFill patternType="gray125"/></fill></fills><borders count="1"><border><left/><right/><top/><bottom/><diagonal/></border></borders><cellStyleXfs count="1"><xf numFmtId="0" fontId="0" fillId="0" borderId="0"/></cellStyleXfs><cellXfs count="7"><xf numFmtId="0" fontId="0" fillId="0" borderId="0" xfId="0"/><xf numFmtId="0" fontId="1" fillId="0" borderId="0" xfId="0" applyFont="1"/><xf numFmtId="0" fontId="1" fillId="0" borderId="0" xfId="0" applyNumberFormat="1" applyFont="1" applyAlignment="1"><alignment horizontal="right" indent="1"/></xf><xf numFmtId="0" fontId="0" fillId="0" borderId="0" xfId="0" applyNumberFormat="1" applyFont="1" applyAlignment="1"><alignment horizontal="right" indent="1"/></xf><xf numFmtId="3" fontId="0" fillId="0" borderId="0" xfId="0" applyNumberFormat="1" applyFont="1" applyAlignment="1"><alignment horizontal="right" indent="1"/></xf><xf numFmtId="164" fontId="0" fillId="0" borderId="0" xfId="0" applyNumberFormat="1" applyFont="1" applyAlignment="1"><alignment horizontal="right" indent="1"/></xf><xf numFmtId="165" fontId="0" fillId="0" borderId="0" xfId="0" applyNumberFormat="1" applyFont="1" applyAlignment="1"><alignment horizontal="right" indent="1"/></xf></cellXfs><cellStyles count="1"><cellStyle name="Normal" xfId="0" builtinId="0"/></cellStyles></styleSheet>
                """);
            foreach (var (sheet, number) in numbered) Add(zip, $"xl/worksheets/sheet{number}.xml", Worksheet(sheet, texts));
            // Last: the sheets have collected their texts.
            Add(zip, "xl/sharedStrings.xml", $"""
                <sst xmlns="{Main}">{string.Concat(texts.OrderBy(t => t.Value).Select(t => $"<si><t xml:space=\"preserve\">{Escape(t.Key)}</t></si>"))}</sst>
                """);
        }
        return file.ToArray();

        string Each(Func<(Sheet Sheet, int Number), string> part) => string.Concat(numbered.Select(part));
    }

    private static string Worksheet(Sheet sheet, Dictionary<string, int> texts)
    {
        var xml = new StringBuilder($"<worksheet xmlns=\"{Main}\"><sheetPr><pageSetUpPr fitToPage=\"1\"/></sheetPr>");
        xml.Append($"<sheetViews><sheetView workbookViewId=\"0\"><pane ySplit=\"{sheet.Frozen}\" topLeftCell=\"A{sheet.Frozen + 1}\" activePane=\"bottomLeft\" state=\"frozen\"/></sheetView></sheetViews><cols>");
        // As wide as the table below the title.
        var table = sheet.Rows.Skip(sheet.Frozen - 1).ToList();
        for (var column = 0; column < table.Max(r => r.Count); column++)
        {
            var width = table.Max(r => column < r.Count ? Width(r[column]) : 0) + 2;
            xml.Append(CultureInfo.InvariantCulture, $"<col min=\"{column + 1}\" max=\"{column + 1}\" width=\"{width}\" customWidth=\"1\"/>");
        }
        xml.Append("</cols><sheetData>");
        for (var row = 0; row < sheet.Rows.Count; row++)
        {
            xml.Append(CultureInfo.InvariantCulture, $"<row r=\"{row + 1}\">");
            for (var column = 0; column < sheet.Rows[row].Count; column++)
            {
                var cell = sheet.Rows[row][column];
                var at = $"r=\"{ColumnName(column)}{row + 1}\" s=\"{(int)cell.Style}\"";
                if (cell.Number is { } number) xml.Append(CultureInfo.InvariantCulture, $"<c {at}><v>{number}</v></c>");
                else if (!string.IsNullOrEmpty(cell.Text))
                {
                    if (!texts.TryGetValue(cell.Text, out var index)) texts[cell.Text] = index = texts.Count;
                    xml.Append(CultureInfo.InvariantCulture, $"<c {at} t=\"s\"><v>{index}</v></c>");
                }
            }
            xml.Append("</row>");
        }
        return xml.Append("</sheetData><pageSetup orientation=\"landscape\" fitToHeight=\"0\"/></worksheet>").ToString();
    }

    /// <summary>About how many digits wide: Chinese and Japanese characters take two.</summary>
    private static int Width(Cell cell) => cell.Number is not null ? 8 : (cell.Text ?? "").EnumerateRunes().Sum(r => r.Value >= 0x1100 ? 2 : 1);

    /// <summary>A, B, … Z, AA, AB, …</summary>
    private static string ColumnName(int column) => (column >= 26 ? ColumnName(column / 26 - 1) : "") + (char)('A' + column % 26);

    /// <summary>Text for XML, without the control characters it can't hold.</summary>
    private static string Escape(string text) =>
        WebUtility.HtmlEncode(string.Concat(text.EnumerateRunes().Where(r => r.Value is (>= 0x20 or '\t' or '\n') and not (0xFFFE or 0xFFFF))));

    private static void Add(ZipArchive zip, string path, string xml)
    {
        using var part = new StreamWriter(zip.CreateEntry(path).Open(), new UTF8Encoding(false));
        part.Write("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\n" + xml);
    }
}
