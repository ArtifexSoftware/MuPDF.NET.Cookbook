using System.Globalization;
using System.Net;
using System.Text;
using MuPDF.NET;
using MuPDF.NET.Cookbook.Common;

namespace MuPDF.NET.Cookbook.MeasurementReportSummary;

internal static class Program
{
    const string Recipe = "measurement-report-summary";
    const string Input = "sample_report.pdf";
    const string Output = "sample_report_summarised.pdf";
    const string ValueCol = "Thickness";
    const string UnitCol = "Unit";
    const float SpecLo = 20.0f;
    const float SpecHi = 30.0f;

    static readonly string[] Parts = Enumerable.Range(401, 30).Select(n => $"BRK-{n:0000}").ToArray();
    static readonly string[] Locations = { "Flange A", "Flange B", "Flange C", "Web" };
    const int RowsPerPage = 24;

    static void Main()
    {
        Console.OutputEncoding = new UTF8Encoding(false);
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        string outDir = RecipePaths.OutputDir(Recipe);
        string cwd = Directory.GetCurrentDirectory();
        Directory.SetCurrentDirectory(outDir);
        try
        {
            MakeSample(Input);
            string unit = Norm("µm");
            using var doc = Document.Open(Input);
            List<Reading> readings = ReadMeasurements(doc, ValueCol, UnitCol).ToList();
            var (good, missing, wrongUnit) = Classify(readings, unit);
            List<Reading> outOfSpec = good.Where(r => r.Value < SpecLo || r.Value > SpecHi).ToList();

            Console.WriteLine($"{readings.Count} rows read: {good.Count} in {unit}, " +
                              $"{missing.Count} missing, {wrongUnit.Count} in other units, " +
                              $"{outOfSpec.Count} out of spec ({SpecLo:0.0}–{SpecHi:0.0} {unit})");
            foreach (Reading r in missing.Concat(wrongUnit).Concat(outOfSpec))
                Console.WriteLine($"  page {r.Page}: {r.Label} -> {r.Raw} {r.Unit}");

            using (Page preview = doc[2])
            using (Pixmap pix = preview.GetPixmap(dpi: 80))
                pix.Save("page3_preview.png");

            float width = doc[doc.PageCount - 1].Rect.Width;
            float height = doc[doc.PageCount - 1].Rect.Height;
            Page page = doc.NewPage(width: width, height: height);
            var box = page.Rect + new Rect(50, 50, -50, -50);
            const string css =
                "* {font-family: sans-serif; font-size: 10pt;} h2 {font-size: 15pt;} h3 {font-size: 12pt;}" +
                " table {border-collapse: collapse; width: 100%;} td {border: 1px solid #999; padding: 3pt 6pt;}";
            var (_, scale) = page.InsertHtmlbox(box, SummaryHtml(good, missing, wrongUnit, outOfSpec, unit, ValueCol), css: css);
            if (scale < 1)
                Console.WriteLine($"Note: summary was scaled to {scale:0%} to fit on one page.");

            doc.Save(Output, garbage: 3, deflate: 1);
            Console.WriteLine($"Summary added as page {page.Number + 1} of {Output}");

            using (Pixmap pix = page.GetPixmap(dpi: 100, clip: new Rect(30, 30, 565, 420)))
                pix.Save("summary_preview.png");
        }
        finally
        {
            Directory.SetCurrentDirectory(cwd);
        }

        CopyPreview("page3_preview.png");
        CopyPreview("summary_preview.png");
        Console.WriteLine($"Saved: {RecipePaths.OutputFile(Recipe, Output)}");
        Console.WriteLine($"Saved: {RecipePaths.OutputFile(Recipe, "summary_preview.png")}");
    }

    static void CopyPreview(string name)
    {
        File.Copy(RecipePaths.OutputFile(Recipe, name), RecipePaths.RecipeFile(Recipe, name), true);
    }

    static string Norm(string? text)
    {
        return string.Join(" ", (text ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            .Replace("\u03bc", "\u00b5");
    }

    static double Gauss(Random rng, double mean, double std)
    {
        double u1 = Math.Max(rng.NextDouble(), 1e-12);
        double u2 = rng.NextDouble();
        return mean + std * Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Sin(2.0 * Math.PI * u2);
    }

    static void MakeSample(string path)
    {
        var rng = new Random(7);
        var rows = new List<string[]>();
        foreach (string part in Parts)
        {
            foreach (string loc in Locations)
            {
                double value = Math.Round(Math.Min(Math.Max(Gauss(rng, 25.2, 2.0), 20.4), 29.6), 1);
                rows.Add(new[] { part, loc, value.ToString("0.0", CultureInfo.InvariantCulture), "µm" });
            }
        }

        rows[7][2] = "31.4"; rows[7][3] = "µm";
        rows[33][2] = ""; rows[33][3] = "";
        rows[38][2] = "0.98"; rows[38][3] = "mil";
        rows[41][2] = "1.03"; rows[41][3] = "mil";
        rows[66][2] = "19.8"; rows[66][3] = "µm";
        rows[101][2] = "n/a"; rows[101][3] = "";

        using var doc = new Document();
        Page cover = doc.NewPage();
        cover.InsertHtmlbox(
            new Rect(60, 80, 535, 400),
            """
            <h1 style="font-family:sans-serif">Coating Thickness Inspection Report</h1>
            <p style="font-family:sans-serif">Part: Anodised bracket, drawing BRK-200 rev C<br>
            Batch: 2026-11-B<br>
            Specification: 25 µm ± 5 µm (20.0 to 30.0 µm)<br>
            Instrument: eddy-current coating thickness gauge<br>
            Readings: 30 parts × 4 locations</p>
            """);

        string[] headers = { "Part ID", "Location", "Thickness", "Unit" };
        float[] colX = { 60, 180, 320, 430, 535 };
        const float rowH = 22;
        float[] black = { 0f, 0f, 0f };

        for (int start = 0; start < rows.Count; start += RowsPerPage)
        {
            Page page = doc.NewPage();
            page.InsertFont("helv");
            page.InsertFont("hebo");
            page.InsertText(new Point(60, 60), "Measurements", fontSize: 14, fontName: "hebo", fill: black);
            var chunk = new List<string[]> { headers };
            chunk.AddRange(rows.Skip(start).Take(RowsPerPage));
            const float top = 80;
            for (int i = 0; i < chunk.Count; i++)
            {
                float y0 = top + i * rowH;
                string font = i == 0 ? "hebo" : "helv";
                for (int j = 0; j < chunk[i].Length; j++)
                    page.InsertText(new Point(colX[j] + 6, y0 + 15), chunk[i][j], fontSize: 10, fontName: font, fill: black);
            }
            float bottom = top + chunk.Count * rowH;
            for (int i = 0; i <= chunk.Count; i++)
            {
                float y = top + i * rowH;
                page.DrawLine(new Point(colX[0], y), new Point(colX[^1], y), width: 0.5f);
            }
            foreach (float x in colX)
                page.DrawLine(new Point(x, top), new Point(x, bottom), width: 0.5f);
        }

        doc.Save(path, garbage: 3, deflate: 1);
        Console.WriteLine($"Wrote {path} with {doc.PageCount} pages and {rows.Count} readings");
    }

    static IEnumerable<Reading> ReadMeasurements(Document doc, string valueCol, string unitCol)
    {
        for (int pno = 0; pno < doc.PageCount; pno++)
        {
            using Page page = doc[pno];
            TableFinder finder = page.FindTables(useLayout: false);
            foreach (Table table in finder.Tables)
            {
                List<List<string?>> extracted = table.Extract();
                if (extracted.Count == 0)
                    continue;
                string[] header = extracted[0].Select(Norm).ToArray();
                int vi = Array.IndexOf(header, valueCol);
                int ui = Array.IndexOf(header, unitCol);
                if (vi < 0 || ui < 0)
                    continue;
                for (int r = 1; r < extracted.Count; r++)
                {
                    string[] cells = extracted[r].Select(Norm).ToArray();
                    var labelParts = new List<string>();
                    for (int i = 0; i < cells.Length; i++)
                    {
                        if (i != vi && i != ui && cells[i].Length > 0)
                            labelParts.Add(cells[i]);
                    }
                    yield return new Reading
                    {
                        Page = pno + 1,
                        Label = string.Join(" ", labelParts),
                        Raw = vi < cells.Length ? cells[vi] : "",
                        Unit = ui < cells.Length ? cells[ui] : "",
                    };
                }
            }
        }
    }

    static (List<Reading> Good, List<Reading> Missing, List<Reading> WrongUnit) Classify(List<Reading> readings, string unit)
    {
        var good = new List<Reading>();
        var missing = new List<Reading>();
        var wrongUnit = new List<Reading>();
        foreach (Reading r in readings)
        {
            if (!float.TryParse(r.Raw, NumberStyles.Float, CultureInfo.InvariantCulture, out float value))
            {
                missing.Add(r);
                continue;
            }
            r.Value = value;
            if (r.Unit == unit)
                good.Add(r);
            else
                wrongUnit.Add(r);
        }
        return (good, missing, wrongUnit);
    }

    static string Esc(string text) => WebUtility.HtmlEncode(text);

    static string SummaryHtml(
        List<Reading> good,
        List<Reading> missing,
        List<Reading> wrongUnit,
        List<Reading> outOfSpec,
        string unit,
        string valueCol)
    {
        Reading lo = good.MinBy(r => r.Value)!;
        Reading hi = good.MaxBy(r => r.Value)!;
        double mean = good.Average(r => (double)r.Value);

        string Where(Reading r) => $"page {r.Page}, {Esc(r.Label)}";

        string ItemList(List<Reading> items, bool showValue)
        {
            if (items.Count == 0)
                return "<p>None.</p>";
            var lis = new StringBuilder();
            foreach (Reading r in items)
            {
                lis.Append("<li>Page ").Append(r.Page).Append(": ").Append(Esc(r.Label));
                if (showValue)
                    lis.Append(", ").Append(Esc(r.Raw)).Append(' ').Append(Esc(r.Unit));
                lis.Append("</li>");
            }
            return $"<ul>{lis}</ul>";
        }

        return $"""
            <h2>Measurement Summary: {Esc(valueCol)} ({Esc(unit)})</h2>
            <table>
              <tr><td>Readings in {Esc(unit)}</td><td>{good.Count}</td></tr>
              <tr><td>Minimum</td><td>{lo.Value.ToString("g", CultureInfo.InvariantCulture)} {Esc(unit)} ({Where(lo)})</td></tr>
              <tr><td>Maximum</td><td>{hi.Value.ToString("g", CultureInfo.InvariantCulture)} {Esc(unit)} ({Where(hi)})</td></tr>
              <tr><td>Mean</td><td>{mean.ToString("0.0", CultureInfo.InvariantCulture)} {Esc(unit)}</td></tr>
              <tr><td>Out of spec ({SpecLo:0.0}–{SpecHi:0.0} {Esc(unit)})</td><td>{outOfSpec.Count}</td></tr>
            </table>
            <h3>Missing values ({missing.Count})</h3>
            {ItemList(missing, showValue: false)}
            <h3>Unexpected units ({wrongUnit.Count}): excluded from statistics</h3>
            {ItemList(wrongUnit, showValue: true)}
            <h3>Out of spec ({outOfSpec.Count})</h3>
            {ItemList(outOfSpec, showValue: true)}
            """;
    }

    sealed class Reading
    {
        public required int Page { get; init; }
        public required string Label { get; init; }
        public required string Raw { get; init; }
        public required string Unit { get; init; }
        public float Value { get; set; }
    }
}
