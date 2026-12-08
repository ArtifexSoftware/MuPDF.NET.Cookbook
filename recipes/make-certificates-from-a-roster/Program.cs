using System.Globalization;
using System.Text;
using MuPDF.NET;
using MuPDF.NET.Cookbook.Common;

namespace MuPDF.NET.Cookbook.MakeCertificatesFromARoster;

internal static class Program
{
    const string Recipe = "make-certificates-from-a-roster";

    static readonly Rect NameBox = new(121, 230, 721, 300);
    static readonly float[] Navy = { 0.10f, 0.17f, 0.35f };
    static readonly Font NameFont = new(fontName: "tibo");
    const float MaxSize = 40;
    const float MinSize = 20;
    const float Padding = 12;
    static readonly float Available = NameBox.Width - 2 * Padding;
    static readonly float Baseline = NameBox.Y1 - 4;

    static readonly string[] Roster =
    {
        "Ana Li",
        "Tomás O'Connell",
        "María José García-Hernández",
        "Łukasz Brzęczyszczykiewicz",
        "Dr. Oluwaseun Adebayo-Okonkwo",
        "Siobhán  Ní Mhaonaigh",
        "Alexandra Konstantina Papadopoulou-Richardson",
        "Maximiliana Theodora Evangelina Constantinopoulou-Fairweather-Ashworth",
        "陈伟",
    };

    static void Main()
    {
        Console.OutputEncoding = new UTF8Encoding(false);
        string outDir = RecipePaths.OutputDir(Recipe);
        string cwd = Directory.GetCurrentDirectory();
        Directory.SetCurrentDirectory(outDir);
        try
        {
            MakeTemplate("certificate_template.pdf");
            WriteRoster("roster.csv");
            List<string> names = ReadRoster("roster.csv");
            Console.WriteLine($"{names.Count} names in roster.csv");

            var results = names.Select(FitName).ToList();
            foreach (var r in results)
            {
                string size = r.Size is float s
                    ? (s == MaxSize ? $"{s,4:0} pt" : $"{s,4:0.0} pt")
                    : "   --  ";
                string shown = r.Name.Length <= 45 ? r.Name : r.Name[..45];
                Console.WriteLine($"{r.Status,-15} {size}  {shown,-45}  {r.Detail}");
            }

            MakeCertificates(results, "certificate_template.pdf", "certificates.pdf");
            WriteReport(results, "certificates_report.csv");
            SavePreview(results, "certificates.pdf", "certificate_preview.png");
            CheckCertificates("certificates.pdf", results);
        }
        finally
        {
            Directory.SetCurrentDirectory(cwd);
        }

        string preview = RecipePaths.OutputFile(Recipe, "certificate_preview.png");
        File.Copy(preview, RecipePaths.RecipeFile(Recipe, "certificate_preview.png"), true);
        Console.WriteLine($"Saved: {RecipePaths.OutputFile(Recipe, "certificates.pdf")}");
        Console.WriteLine($"Saved: {RecipePaths.OutputFile(Recipe, "certificates_report.csv")}");
        Console.WriteLine($"Saved: {preview}");
    }

    static void Centred(Page page, float y, string text, Font font, float size, float[]? color = null)
    {
        float x = (page.Rect.Width - font.TextLength(text, size)) / 2;
        var writer = new TextWriter(page.Rect);
        writer.Append(new Point(x, y), text, font, fontSize: size);
        writer.WriteText(page, color: color ?? Navy);
    }

    static void MakeTemplate(string path)
    {
        using var doc = new Document();
        Page page = doc.NewPage(width: 842, height: 595);
        page.DrawRect(page.Rect + new Rect(24, 24, -24, -24), color: Navy, width: 3);
        page.DrawRect(page.Rect + new Rect(32, 32, -32, -32), color: Navy, width: 0.75f);
        var bold = new Font(fontName: "tibo");
        var roman = new Font(fontName: "tiro");
        var italic = new Font(fontName: "tiit");
        Centred(page, 140, "Certificate of Completion", bold, 40);
        Centred(page, 200, "This certifies that", italic, 18);
        page.DrawLine(
            new Point(NameBox.X0, NameBox.Y1 + 4),
            new Point(NameBox.X1, NameBox.Y1 + 4),
            color: new[] { 0.6f, 0.6f, 0.6f },
            width: 0.75f);
        Centred(page, 350, "has completed the course", italic, 18);
        Centred(page, 390, "Advanced PDF Processing", bold, 24);
        foreach (var (x, label) in new[] { (150f, "Date"), (512f, "Course Director") })
        {
            page.DrawLine(new Point(x, 480), new Point(x + 180, 480), color: Navy, width: 0.75f);
            var writer = new TextWriter(page.Rect);
            writer.Append(
                new Point(x + (180 - roman.TextLength(label, 12)) / 2, 498),
                label,
                roman,
                fontSize: 12);
            writer.WriteText(page, color: Navy);
        }
        doc.Save(path, garbage: 3, deflate: 1);
    }

    static void WriteRoster(string path)
    {
        var sb = new StringBuilder();
        sb.Append("name\n");
        foreach (string name in Roster)
            sb.Append(name).Append('\n');
        File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
    }

    static List<string> ReadRoster(string path)
    {
        using var reader = new StreamReader(path, new UTF8Encoding(false), detectEncodingFromByteOrderMarks: true);
        string? header = reader.ReadLine();
        var names = new List<string>();
        while (reader.ReadLine() is string line)
        {
            string name = string.Join(" ", line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
            if (name.Length > 0)
                names.Add(name);
        }
        _ = header;
        return names;
    }

    static FitResult FitName(string name)
    {
        var missing = name.Where(c => NameFont.HasGlyph(c) == 0).Distinct().ToList();
        if (missing.Count > 0)
        {
            return new FitResult
            {
                Name = name,
                Status = "missing glyphs",
                Detail = "font has no glyph for " + string.Join(" ", missing),
            };
        }

        float width1pt = NameFont.TextLength(name, 1);
        float size = Math.Min(MaxSize, (float)(Math.Floor(Available / width1pt * 2) / 2));
        if (size < MinSize)
        {
            float need = NameFont.TextLength(name, MinSize);
            return new FitResult
            {
                Name = name,
                Status = "too long",
                Detail = $"{need:0} pt wide at {MinSize:0} pt, space is {Available:0} pt",
            };
        }

        float drawn = NameFont.TextLength(name, size);
        if (drawn > Available)
            throw new InvalidOperationException($"{name}: {drawn} pt exceeds {Available} pt");
        return new FitResult
        {
            Name = name,
            Status = size == MaxSize ? "fits" : "reduced",
            Size = size,
            Detail = $"{drawn:0} of {Available:0} pt",
        };
    }

    static void WriteName(Page page, string name, float size)
    {
        float x = NameBox.X0 + (NameBox.Width - NameFont.TextLength(name, size)) / 2;
        var writer = new TextWriter(page.Rect);
        writer.Append(new Point(x, Baseline), name, NameFont, fontSize: size);
        writer.WriteText(page, color: Navy);
    }

    static void MakeCertificates(List<FitResult> results, string templatePath, string outPath)
    {
        using var template = Document.Open(templatePath);
        using var output = new Document();
        var toc = new List<Toc>();
        foreach (var r in results)
        {
            if (r.Size is null)
                continue;
            output.InsertPdf(template);
            using (Page page = output[output.PageCount - 1])
                WriteName(page, r.Name, r.Size.Value);
            r.Page = output.PageCount;
            toc.Add(new Toc { Level = 1, Title = r.Name, Page = output.PageCount });
        }
        output.SetToc(toc);
        output.SetMetadata(new Dictionary<string, string> { ["title"] = "Certificates of Completion" });
        output.Save(outPath, garbage: 3, deflate: 1);
        Console.WriteLine($"certificates.pdf: {output.PageCount} certificates");
    }

    static void WriteReport(List<FitResult> results, string path)
    {
        var sb = new StringBuilder();
        sb.Append("name,status,size,page,detail\n");
        foreach (var r in results)
        {
            string size = r.Size is float s ? s.ToString(CultureInfo.InvariantCulture) : "";
            string page = r.Page is int p ? p.ToString(CultureInfo.InvariantCulture) : "";
            sb.Append(Csv(r.Name)).Append(',')
                .Append(Csv(r.Status)).Append(',')
                .Append(Csv(size)).Append(',')
                .Append(Csv(page)).Append(',')
                .Append(Csv(r.Detail)).Append('\n');
        }
        File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));

        var flagged = results.Where(r => r.Size is null).ToList();
        Console.WriteLine($"{results.Count - flagged.Count} certificates made, {flagged.Count} names need attention:");
        foreach (var r in flagged)
            Console.WriteLine($"  {r.Name}: {r.Status} ({r.Detail})");
    }

    static void SavePreview(List<FitResult> results, string pdfPath, string pngPath)
    {
        var longest = results.Where(r => r.Size is not null).OrderByDescending(r => r.Name.Length).First();
        using var doc = Document.Open(pdfPath);
        using Page page = doc[longest.Page!.Value - 1];
        using Pixmap pix = page.GetPixmap(dpi: 60);
        pix.Save(pngPath);
    }

    static void CheckCertificates(string pdfPath, List<FitResult> results)
    {
        using var check = Document.Open(pdfPath);
        var fitted = results.Where(r => r.Size is not null).ToList();
        if (check.PageCount != fitted.Count)
            throw new InvalidOperationException("one page per fitted name");
        foreach (var r in fitted)
        {
            using Page page = check[r.Page!.Value - 1];
            var spans = NameOnPage(page);
            string text = string.Concat(spans.Select(s => s.Text));
            float left = spans.Min(s => s.Bbox.X0);
            float right = spans.Max(s => s.Bbox.X1);
            if (text != r.Name)
                throw new InvalidOperationException($"page {r.Page}: found '{text}'");
            if (spans.Any(s => Math.Abs(s.Size - r.Size!.Value) >= 0.01f))
                throw new InvalidOperationException($"page {r.Page}: wrong size");
            if (left < NameBox.X0 || right > NameBox.X1)
                throw new InvalidOperationException($"page {r.Page}: name outside the name area");
            Console.WriteLine(
                $"page {r.Page}  {FormatSize(r.Size!.Value),4} pt  {left - NameBox.X0,5:0.0} pt clear left, {NameBox.X1 - right,5:0.0} pt clear right  {r.Name}");
        }
        Console.WriteLine();
        Console.WriteLine("all certificates passed");
    }

    static List<(string Text, float Size, Rect Bbox)> NameOnPage(Page page)
    {
        var found = new List<(string, float, Rect)>();
        var info = (PageInfo)page.GetText("dict");
        foreach (Block block in info.Blocks ?? new List<Block>())
        {
            if (block.Lines == null)
                continue;
            foreach (Line line in block.Lines)
            {
                if (line.Spans == null)
                    continue;
                foreach (Span span in line.Spans)
                {
                    if (span.Origin == null)
                        continue;
                    if (NameBox.Y0 <= span.Origin.Y && span.Origin.Y <= NameBox.Y1)
                        found.Add((span.Text, span.Size, span.Bbox));
                }
            }
        }
        return found;
    }

    static string FormatSize(float size) =>
        size == MaxSize ? $"{size,4:0}" : $"{size,4:0.0}";

    static string Csv(string value)
    {
        if (value.IndexOfAny(new[] { ',', '"', '\n', '\r' }) >= 0)
            return "\"" + value.Replace("\"", "\"\"") + "\"";
        return value;
    }

    sealed class FitResult
    {
        public required string Name { get; init; }
        public required string Status { get; init; }
        public float? Size { get; init; }
        public required string Detail { get; init; }
        public int? Page { get; set; }
    }
}
