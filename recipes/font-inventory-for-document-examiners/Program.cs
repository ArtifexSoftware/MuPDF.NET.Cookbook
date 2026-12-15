using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using MuPDF.NET;
using MuPDF.NET.Cookbook.Common;

namespace MuPDF.NET.Cookbook.FontInventoryForDocumentExaminers;

internal static class Program
{
    const string Recipe = "font-inventory-for-document-examiners";
    const int Dpi = 150;
    const string Out = "font_inventory";
    static readonly Regex Subset = new(@"^([A-Z]{6})\+(.+)$", RegexOptions.Compiled);
    static readonly string[] Palette =
    {
        "#1f77b4", "#d62728", "#2ca02c", "#9467bd", "#ff7f0e", "#17becf",
        "#8c564b", "#e377c2", "#7f7f7f", "#bcbd22",
    };

    const string Css = """
        body { font-family: serif; font-size: 11pt; }
        .head { font-family: sans-serif; font-weight: bold; font-size: 16pt; }
        .mono { font-family: monospace; font-size: 10pt; }
        .sig { font-style: italic; }
        """;

    static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    static void Main()
    {
        Console.OutputEncoding = new UTF8Encoding(false);
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        string outDir = RecipePaths.OutputDir(Recipe);
        string cwd = Directory.GetCurrentDirectory();
        Directory.SetCurrentDirectory(outDir);
        try
        {
            MakeStatement("statement.pdf");
            const string path = "statement.pdf";
            Inventory inventory = BuildInventory(path);

            foreach (FontUse f in inventory.Pages[0].Fonts)
            {
                Console.WriteLine($"{f.Font,-24} xref {f.Xref,-4} tag {(string.IsNullOrEmpty(f.SubsetTag) ? "-" : f.SubsetTag),-7} " +
                                  $"embedded={f.Embedded,-5} {f.Chars,4} chars  sizes [{string.Join(", ", f.Sizes)}]");
            }
            Console.WriteLine("declared but not used: " + (inventory.Pages[0].DeclaredUnused.Count == 0
                ? "(none)" : string.Join(", ", inventory.Pages[0].DeclaredUnused)));
            Console.WriteLine();

            foreach (PageInv p in inventory.Pages)
            {
                Console.WriteLine($"Page {p.Page}");
                foreach (FontUse f in p.Fonts)
                {
                    string embedded = f.Embedded is true ? "embedded" : f.Embedded is false ? "NOT embedded" : "?";
                    Console.WriteLine($"  {f.Font,-24} xref {f.Xref,-4} {embedded,-13} {f.Chars,4} chars  \"{f.Sample}\"");
                }
                foreach (string name in p.DeclaredUnused)
                    Console.WriteLine($"  {name,-24} declared but not used");
            }

            HashSet<string> page1 = inventory.Pages[0].Fonts.Select(f => f.Font).ToHashSet();
            foreach (PageInv p in inventory.Pages.Skip(1))
            {
                var names = p.Fonts.Select(f => f.Font).ToHashSet();
                if (!names.SetEquals(page1))
                    Console.WriteLine($"Page {p.Page} fonts differ from page 1: {string.Join(", ", names.OrderBy(x => x))}");
            }

            inventory.Leads = Leads(inventory);
            foreach (string note in inventory.Leads)
                Console.WriteLine("- " + note);

            Dictionary<string, string> colors = FontColors(inventory);
            RenderPages(path, inventory, colors);
            foreach (PageInv p in inventory.Pages)
                Console.WriteLine($"{p.Image}  {p.ImagePx![0]} x {p.ImagePx[1]} px  sha256 {p.ImageSha256![..16]}...");

            inventory.CreatedUtc = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss+00:00");
            WriteCsv(inventory);
            WriteHtml(inventory, colors);
            File.WriteAllText(Path.Combine(Out, "inventory.json"), JsonSerializer.Serialize(inventory, JsonOpts), new UTF8Encoding(false));
            foreach (string name in Directory.GetFileSystemEntries(Out).Select(Path.GetFileName).OrderBy(n => n))
                Console.WriteLine(name);

            File.Copy(Path.Combine(Out, "page-001.png"), "page1_preview.png", true);
            File.Copy(Path.Combine(Out, "page-002.png"), "page2_preview.png", true);
            File.Copy(Path.Combine(Out, "page-001-fonts.png"), "page1_fonts_preview.png", true);
            File.Copy(Path.Combine(Out, "page-002-fonts.png"), "page2_fonts_preview.png", true);
        }
        finally
        {
            Directory.SetCurrentDirectory(cwd);
        }

        foreach (string name in new[] { "page1_preview.png", "page2_preview.png", "page1_fonts_preview.png", "page2_fonts_preview.png" })
            File.Copy(RecipePaths.OutputFile(Recipe, name), RecipePaths.RecipeFile(Recipe, name), true);
        Console.WriteLine($"Saved: {RecipePaths.OutputFile(Recipe, "statement.pdf")}");
        Console.WriteLine($"Saved: {RecipePaths.OutputFile(Recipe, Path.Combine(Out, "index.html"))}");
    }

    static Document StoryPdf(string html)
    {
        using var buf = new MemoryStream();
        using (var story = new Story(html, userCss: Css))
        using (var writer = new DocumentWriter(buf))
        {
            bool more = true;
            Rect pageRect = Utils.PaperRect("A4");
            var where = new Rect(72, 72, 523, 770);
            while (more)
            {
                DeviceWrapper device = writer.BeginPage(pageRect);
                (more, _) = story.Place(where);
                story.Draw(device);
                writer.EndPage();
            }
        }
        return Document.Open(buf.ToArray(), fileType: "pdf");
    }

    static void MakeStatement(string path)
    {
        using Document original = StoryPdf("""
            <p class="head">Halden Robotics Inc.</p>
            <p>Statement of account for Northwind Components Ltd., period ending 28 February 2026.</p>
            <p class="mono">Invoice 1041   15 Jan 2026   8,200.00<br>Invoice 1057   02 Feb 2026   4,280.00</p>
            <p style="page-break-before: always">Payments received during the period are listed below.</p>
            <p>Balance carried forward: 12,480.00. No payments were received during the period.</p>
            <p style="page-break-before: always">Please remit the balance within thirty days.</p>
            <p class="sig">Dana Hart, Accounts</p>
            """);
        using Document replacement = StoryPdf("""
            <p>Payments received during the period are listed below.</p>
            <p>Balance carried forward: 2,480.00. A payment of 10,000.00 was received on 20 February 2026.</p>
            """);
        original.DeletePage(1);
        original.InsertPdf(replacement, startAt: 1);
        using (Page stamp = original[2])
        {
            stamp.InsertFont("helv");
            stamp.InsertText(new Point(380, 120), "RECEIVED 12 MAR 2026", fontSize: 12, fontName: "helv", fill: new[] { 0.8f, 0f, 0f });
        }
        using (Page first = original[0])
            first.InsertFont("tiro");
        original.SubsetFonts();
        original.Save(path);
    }

    static (string Tag, string Name) SplitSubset(string basefont)
    {
        Match m = Subset.Match(basefont);
        return m.Success ? (m.Groups[1].Value, m.Groups[2].Value) : ("", basefont);
    }

    static (List<FontUse> Fonts, List<string> Unused) PageFonts(Page page)
    {
        var declared = new Dictionary<string, Declared>(StringComparer.Ordinal);
        foreach (var (xref, ext, ftype, basefont, resource, encoding, _) in page.GetFonts(full: true))
        {
            var (tag, name) = SplitSubset(basefont);
            declared[name] = new Declared
            {
                Xref = xref,
                SubsetTag = tag,
                Embedded = ext != "n/a",
                Type = ftype,
                Encoding = encoding,
                Resource = resource,
            };
        }

        var used = new Dictionary<string, UsedFont>(StringComparer.Ordinal);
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
                    string text = (span.Text ?? "").Trim();
                    if (text.Length == 0)
                        continue;
                    var (_, spanName) = SplitSubset(span.Font ?? "");
                    if (spanName.Length == 0)
                        spanName = span.Font ?? "?";
                    if (!used.TryGetValue(spanName, out UsedFont? f))
                    {
                        f = new UsedFont();
                        used[spanName] = f;
                    }
                    f.Chars += text.Length;
                    f.Sizes.Add(MathF.Round(span.Size, 1));
                    f.Colors.Add($"#{span.Color:x6}");
                    f.Boxes.Add(new[]
                    {
                        MathF.Round(span.Bbox.X0, 1), MathF.Round(span.Bbox.Y0, 1),
                        MathF.Round(span.Bbox.X1, 1), MathF.Round(span.Bbox.Y1, 1),
                    });
                    if (f.Sample.Length < 40)
                        f.Sample = (f.Sample + " " + text).Trim();
                    if (f.Sample.Length > 40)
                        f.Sample = f.Sample[..40];
                }
            }
        }

        var fonts = new List<FontUse>();
        foreach (string name in used.Keys.OrderBy(n => n, StringComparer.Ordinal))
        {
            UsedFont f = used[name];
            declared.TryGetValue(name, out Declared? d);
            fonts.Add(new FontUse
            {
                Font = name,
                Xref = d?.Xref,
                SubsetTag = d?.SubsetTag ?? "",
                Embedded = d?.Embedded,
                Type = d?.Type ?? "?",
                Encoding = d?.Encoding ?? "?",
                Resource = d?.Resource ?? "?",
                Chars = f.Chars,
                Sizes = f.Sizes.OrderBy(s => s).ToList(),
                Colors = f.Colors.OrderBy(c => c).ToList(),
                Sample = f.Sample,
                Boxes = f.Boxes,
            });
        }
        List<string> unused = declared.Keys.Where(n => !used.ContainsKey(n)).OrderBy(n => n).ToList();
        return (fonts, unused);
    }

    static string Sha256(string path) =>
        Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant();

    static Inventory BuildInventory(string path)
    {
        using var doc = Document.Open(path);
        var pages = new List<PageInv>();
        for (int i = 0; i < doc.PageCount; i++)
        {
            using Page page = doc[i];
            var (fonts, unused) = PageFonts(page);
            pages.Add(new PageInv
            {
                Page = i + 1,
                SizePt = new[] { MathF.Round(page.Rect.Width, 1), MathF.Round(page.Rect.Height, 1) },
                Fonts = fonts,
                DeclaredUnused = unused,
            });
        }
        return new Inventory
        {
            Source = path,
            Sha256 = Sha256(path),
            PageCount = doc.PageCount,
            Mupdfnet = typeof(Document).Assembly.GetName().Version?.ToString() ?? "4.2",
            Pages = pages,
        };
    }

    static List<string> Leads(Inventory inventory)
    {
        var notes = new List<string>();
        var pagesOf = new Dictionary<string, List<int>>();
        var objectsOf = new Dictionary<string, Dictionary<int?, List<int>>>();
        var notEmbedded = new Dictionary<string, List<int>>();
        foreach (PageInv p in inventory.Pages)
        {
            foreach (FontUse f in p.Fonts)
            {
                if (!pagesOf.TryGetValue(f.Font, out List<int>? pages))
                    pagesOf[f.Font] = pages = new List<int>();
                pages.Add(p.Page);
                if (!objectsOf.TryGetValue(f.Font, out Dictionary<int?, List<int>>? objects))
                    objectsOf[f.Font] = objects = new Dictionary<int?, List<int>>();
                if (!objects.TryGetValue(f.Xref, out List<int>? at))
                    objects[f.Xref] = at = new List<int>();
                at.Add(p.Page);
                if (f.Embedded is false)
                {
                    if (!notEmbedded.TryGetValue(f.Font, out List<int>? ne))
                        notEmbedded[f.Font] = ne = new List<int>();
                    ne.Add(p.Page);
                }
            }
        }
        bool manyPages = inventory.PageCount > 1;
        foreach ((string font, List<int> pages) in pagesOf)
        {
            if (manyPages && pages.Count == 1)
                notes.Add($"{font} is used only on page {pages[0]}.");
        }
        foreach ((string font, Dictionary<int?, List<int>> objects) in objectsOf)
        {
            if (objects.Count > 1)
            {
                string where = string.Join("; ", objects.Select(kv =>
                    $"xref {kv.Key} on page{(kv.Value.Count > 1 ? "s" : "")} {string.Join(", ", kv.Value)}"));
                notes.Add($"{font} is embedded as {objects.Count} separate font objects: {where}.");
            }
        }
        foreach ((string font, List<int> pages) in notEmbedded)
            notes.Add($"{font} is not embedded (page {string.Join(", ", pages)}); viewers substitute a local font.");
        foreach (PageInv p in inventory.Pages)
        {
            foreach (string name in p.DeclaredUnused)
                notes.Add($"Page {p.Page} declares {name}, but none of its text uses it.");
        }

        HashSet<string> page1 = inventory.Pages[0].Fonts.Select(f => f.Font).ToHashSet();
        foreach (PageInv p in inventory.Pages.Skip(1))
        {
            var names = p.Fonts.Select(f => f.Font).ToHashSet();
            if (!names.SetEquals(page1))
                notes.Add($"Page {p.Page} uses a different font set from page 1.");
        }
        return notes;
    }

    static Dictionary<string, string> FontColors(Inventory inventory)
    {
        var names = inventory.Pages.SelectMany(p => p.Fonts.Select(f => f.Font)).Distinct().OrderBy(n => n).ToList();
        return names.Select((name, i) => (name, Palette[i % Palette.Length])).ToDictionary(x => x.name, x => x.Item2);
    }

    static float[] Rgb(string hex) =>
        new[] { Convert.ToInt32(hex[1..3], 16) / 255f, Convert.ToInt32(hex[3..5], 16) / 255f, Convert.ToInt32(hex[5..7], 16) / 255f };

    static void RenderPages(string path, Inventory inventory, Dictionary<string, string> colors)
    {
        Directory.CreateDirectory(Out);
        float scale = Dpi / 72f;
        using var doc = Document.Open(path);
        using var work = Document.Open(path);
        inventory.Dpi = Dpi;
        inventory.PxPerPt = Math.Round(scale, 4);
        foreach (PageInv p in inventory.Pages)
        {
            string stem = $"page-{p.Page:000}";
            using Page src = doc[p.Page - 1];
            using Pixmap pix = src.GetPixmap(dpi: Dpi);
            pix.Save(Path.Combine(Out, $"{stem}.png"));
            using Page page = work[p.Page - 1];
            foreach (FontUse f in p.Fonts)
            {
                foreach (float[] box in f.Boxes)
                    page.DrawRect(new Rect(box[0], box[1], box[2], box[3]), color: Rgb(colors[f.Font]), width: 0.8f);
                f.BoxesPx = f.Boxes.Select(b => b.Select(v => (float)Math.Round(v * scale)).ToArray()).ToList();
            }
            using Pixmap overlay = page.GetPixmap(dpi: Dpi);
            overlay.Save(Path.Combine(Out, $"{stem}-fonts.png"));
            p.Image = $"{stem}.png";
            p.Overlay = $"{stem}-fonts.png";
            p.ImagePx = new[] { pix.Width, pix.Height };
            p.ImageSha256 = Sha256(Path.Combine(Out, $"{stem}.png"));
        }
    }

    static void WriteCsv(Inventory inventory)
    {
        string[] fields = { "page", "font", "subset_tag", "embedded", "type", "encoding", "xref", "chars", "sizes", "colors", "sample", "image" };
        using var w = new StreamWriter(Path.Combine(Out, "fonts.csv"), false, new UTF8Encoding(false));
        w.WriteLine(string.Join(",", fields));
        foreach (PageInv p in inventory.Pages)
        {
            foreach (FontUse f in p.Fonts)
            {
                w.WriteLine(string.Join(",", new[]
                {
                    p.Page.ToString(CultureInfo.InvariantCulture), Csv(f.Font), Csv(f.SubsetTag),
                    f.Embedded is true ? "True" : f.Embedded is false ? "False" : "",
                    Csv(f.Type), Csv(f.Encoding), f.Xref?.ToString(CultureInfo.InvariantCulture) ?? "",
                    f.Chars.ToString(CultureInfo.InvariantCulture),
                    Csv(string.Join(" ", f.Sizes.Select(s => s.ToString(CultureInfo.InvariantCulture)))),
                    Csv(string.Join(" ", f.Colors)), Csv(f.Sample), Csv(p.Image ?? ""),
                }));
            }
            foreach (string name in p.DeclaredUnused)
            {
                w.WriteLine(string.Join(",", new[]
                {
                    p.Page.ToString(CultureInfo.InvariantCulture), Csv(name), "", "", "", "", "", "", "", "",
                    Csv("(declared, not used)"), Csv(p.Image ?? ""),
                }));
            }
        }
    }

    static string Csv(string value)
    {
        if (value.Contains(',') || value.Contains('"') || value.Contains('\n'))
            return "\"" + value.Replace("\"", "\"\"") + "\"";
        return value;
    }

    const string Style = """
        <style>
        body { font: 14px/1.4 system-ui, sans-serif; margin: 24px; color: #222; background: #fff; }
        .page { display: grid; grid-template-columns: minmax(0, 1fr) minmax(0, 1fr); gap: 24px;
                border-top: 1px solid #ccc; padding: 16px 0; }
        @media (max-width: 800px) { .page { grid-template-columns: 1fr; } }
        img { max-width: 100%; border: 1px solid #ccc; cursor: pointer; }
        table { border-collapse: collapse; width: 100%; }
        th, td { text-align: left; padding: 4px 6px; border-bottom: 1px solid #eee; vertical-align: top; }
        .sw { display: inline-block; width: 12px; height: 12px; margin-right: 6px; vertical-align: -1px; }
        .muted { color: #666; } .flag { color: #b00; }
        </style>
        """;

    static void WriteHtml(Inventory inventory, Dictionary<string, string> colors)
    {
        string E(string s) => WebUtility.HtmlEncode(s);
        var parts = new List<string>
        {
            $"<!doctype html><meta charset='utf-8'><title>Font inventory: {E(inventory.Source)}</title>",
            Style,
            $"<h1>Font inventory: {E(inventory.Source)}</h1>",
            $"<p class='muted'>SHA-256 {inventory.Sha256}<br>{inventory.PageCount} pages, images at " +
            $"{inventory.Dpi} dpi ({inventory.PxPerPt} px per point). MuPDF.NET {inventory.Mupdfnet}. " +
            $"Created {inventory.CreatedUtc}.</p>",
            "<h2>Leads</h2><ul>" + string.Concat(inventory.Leads.Select(n => $"<li>{E(n)}</li>")) + "</ul>",
        };
        foreach (PageInv p in inventory.Pages)
        {
            var rows = new List<string>();
            foreach (FontUse f in p.Fonts)
            {
                string embedded = f.Embedded is true ? "yes" : f.Embedded is false ? "<span class='flag'>no</span>" : "?";
                rows.Add($"<tr><td><span class='sw' style='background:{colors[f.Font]}'></span>{E(f.Font)}</td>" +
                         $"<td>{E(string.IsNullOrEmpty(f.SubsetTag) ? "-" : f.SubsetTag)}</td><td>{embedded}</td><td>{E(f.Type)}</td>" +
                         $"<td>{f.Xref}</td><td>{f.Chars}</td><td>{string.Join(", ", f.Sizes)}</td>" +
                         $"<td class='muted'>{E(f.Sample)}</td></tr>");
            }
            rows.AddRange(p.DeclaredUnused.Select(n => $"<tr><td colspan='8' class='flag'>{E(n)}: declared, not used</td></tr>"));
            parts.Add(
                $"<section class='page' id='page-{p.Page}'><div>" +
                $"<img src='{p.Image}' data-alt='{p.Overlay}' alt='Page {p.Page}' " +
                "onclick='[this.src, this.dataset.alt] = [this.dataset.alt, this.src]'>" +
                $"<p class='muted'>{p.Image}, {p.ImagePx![0]} x {p.ImagePx[1]} px. " +
                "Click to show or hide font boxes.</p></div>" +
                $"<div><h2>Page {p.Page}</h2><p class='muted'>{p.SizePt[0]} x {p.SizePt[1]} pt</p>" +
                "<table><tr><th>Font</th><th>Subset</th><th>Embedded</th><th>Type</th><th>Xref</th>" +
                "<th>Chars</th><th>Sizes</th><th>Sample</th></tr>" + string.Join("", rows) + "</table></div></section>");
        }
        File.WriteAllText(Path.Combine(Out, "index.html"), string.Join("\n", parts), new UTF8Encoding(false));
    }

    sealed class Declared
    {
        public int Xref { get; init; }
        public string SubsetTag { get; init; } = "";
        public bool Embedded { get; init; }
        public string Type { get; init; } = "";
        public string Encoding { get; init; } = "";
        public string Resource { get; init; } = "";
    }

    sealed class UsedFont
    {
        public int Chars { get; set; }
        public HashSet<float> Sizes { get; } = new();
        public HashSet<string> Colors { get; } = new();
        public string Sample { get; set; } = "";
        public List<float[]> Boxes { get; } = new();
    }

    sealed class Inventory
    {
        public required string Source { get; init; }
        public required string Sha256 { get; init; }
        public required int PageCount { get; init; }
        public required string Mupdfnet { get; init; }
        public required List<PageInv> Pages { get; init; }
        public List<string> Leads { get; set; } = new();
        public int Dpi { get; set; }
        public double PxPerPt { get; set; }
        public string? CreatedUtc { get; set; }
    }

    sealed class PageInv
    {
        public required int Page { get; init; }
        public required float[] SizePt { get; init; }
        public required List<FontUse> Fonts { get; init; }
        public required List<string> DeclaredUnused { get; init; }
        public string? Image { get; set; }
        public string? Overlay { get; set; }
        public int[]? ImagePx { get; set; }
        public string? ImageSha256 { get; set; }
    }

    sealed class FontUse
    {
        public required string Font { get; init; }
        public int? Xref { get; init; }
        public string SubsetTag { get; init; } = "";
        public bool? Embedded { get; init; }
        public string Type { get; init; } = "?";
        public string Encoding { get; init; } = "?";
        public string Resource { get; init; } = "?";
        public int Chars { get; init; }
        public List<float> Sizes { get; init; } = new();
        public List<string> Colors { get; init; } = new();
        public string Sample { get; init; } = "";
        public List<float[]> Boxes { get; init; } = new();
        public List<float[]>? BoxesPx { get; set; }
    }
}
