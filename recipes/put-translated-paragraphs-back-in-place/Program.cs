using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using MuPDF.NET;
using MuPDF.NET.Cookbook.Common;

namespace MuPDF.NET.Cookbook.PutTranslatedParagraphsBackInPlace;

internal static class Program
{
    const string Recipe = "put-translated-paragraphs-back-in-place";
    const string Footer = "Northgate Tools Ltd  ·  CD-18  ·  Document EN-0426";
    const float Gutter = 12;
    const float Pad = 0.25f;
    const float MinScale = 0.85f;
    const float BottomMargin = 50;
    static readonly float[] Blue = { 0.05f, 0.25f, 0.5f };
    static readonly float[] Grey = { 0.35f, 0.35f, 0.35f };
    static readonly float[] Red = { 0.85f, 0f, 0f };
    static readonly float[] Yellow = { 1f, 0.93f, 0.6f };
    static readonly float[] FigureFill = { 0.93f, 0.93f, 0.93f };
    static readonly string[] SansNames = { "sans", "helvetica", "arial", "verdana", "calibri", "segoe", "gothic" };

    static readonly int NoLigaturesDict = Constants.TextFlagsDict & ~Constants.TEXT_PRESERVE_LIGATURES;
    static readonly int NoLigaturesText = Constants.TextFlagsText & ~Constants.TEXT_PRESERVE_LIGATURES;
    const int Bold = Constants.TEXT_FONT_BOLD;
    const int Italic = Constants.TEXT_FONT_ITALIC;
    const int Serif = Constants.TEXT_FONT_SERIFED;

    static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
    };

    static readonly (Rect Rect, string Html, string Css)[] Page1 =
    {
        (new Rect(50, 50, 545, 80), "<b>CD-18 Cordless Drill</b>", "font-size: 22pt; color: #0d4080"),
        (new Rect(50, 84, 545, 100), "Quick start and safety guide", "font-size: 12pt; color: #595959"),
        (new Rect(50, 125, 290, 141), "<b>Before first use</b>", "font-size: 12pt; color: #0d4080"),
        (new Rect(50, 143, 290, 230),
            "Unpack the drill and check that the battery, charger and bit set are in the box. " +
            "Charge the battery fully before you use the drill for the first time. A new battery reaches its full " +
            "capacity after three to five charges.",
            "font-size: 10pt; line-height: 1.3"),
        (new Rect(50, 240, 290, 256), "<b>Charging the battery</b>", "font-size: 12pt; color: #0d4080"),
        (new Rect(50, 258, 290, 345),
            "Slide the battery into the charger until it clicks. The green light flashes while the " +
            "battery charges and stays on when it is full. A full charge takes about 60 minutes.",
            "font-size: 10pt; line-height: 1.3"),
        (new Rect(305, 125, 545, 141), "<b>Drilling</b>", "font-size: 12pt; color: #0d4080"),
        (new Rect(305, 143, 545, 215),
            "Set the speed selector to 1 for screws and to 2 for drilling. Press the trigger gently " +
            "to start slowly, and press harder to go faster.",
            "font-size: 10pt; line-height: 1.3"),
        (new Rect(305, 225, 545, 241), "<b>Changing bits</b>", "font-size: 12pt; color: #0d4080"),
        (new Rect(305, 243, 545, 300),
            "Open the chuck by turning it to the left, insert the bit, and turn the chuck to the " +
            "right until it is tight.",
            "font-size: 10pt; line-height: 1.3"),
        (new Rect(317, 316, 533, 346),
            "<b>Warning:</b> remove the battery before you change bits or clean the drill.",
            "font-size: 10pt"),
        (new Rect(50, 520, 290, 534),
            "Figure 1: battery release (A) and speed selector (B).",
            "font-size: 8pt; color: #595959"),
    };

    static readonly (Rect Rect, string Html, string Css)[] Page2 =
    {
        (new Rect(50, 50, 545, 66), "<b>Care and storage</b>", "font-size: 12pt; color: #0d4080"),
        (new Rect(50, 68, 545, 120),
            "Clean the drill with a dry cloth. Do not use water or solvents. Store the drill and " +
            "battery in a dry place between 5 °C and 30 °C, and charge the battery every three months if you do not use it.",
            "font-size: 10pt; line-height: 1.3"),
        (new Rect(50, 130, 545, 146), "<b>Disposal</b>", "font-size: 12pt; color: #0d4080"),
        (new Rect(50, 148, 545, 185),
            "Do not put the drill or the battery in household waste. Take them to a recycling point " +
            "for electrical equipment.",
            "font-size: 10pt; line-height: 1.3"),
        (new Rect(50, 195, 545, 211), "<b>Warranty</b>", "font-size: 12pt; color: #0d4080"),
        (new Rect(50, 213, 545, 250),
            "The drill has a two-year warranty from the date of purchase. Keep your receipt as proof " +
            "of the date.",
            "font-size: 10pt; line-height: 1.3"),
    };

    static readonly Dictionary<string, string> De = new()
    {
        ["CD-18 Cordless Drill"] = "CD-18 Akku-Bohrschrauber",
        ["Quick start and safety guide"] = "Kurzanleitung und Sicherheitshinweise",
        ["Before first use"] = "Vor dem ersten Gebrauch",
        ["Unpack the drill and check that the battery, charger and bit set are in the box. Charge the battery fully before you use the drill for the first time. A new battery reaches its full capacity after three to five charges."] =
            "Packen Sie den Bohrschrauber aus und prüfen Sie, ob Akku, Ladegerät und Bit-Satz im Karton enthalten sind. Laden Sie den Akku vollständig auf, bevor Sie den Bohrschrauber zum ersten Mal verwenden. Ein neuer Akku erreicht seine volle Kapazität nach drei bis fünf Ladevorgängen.",
        ["Charging the battery"] = "Akku laden",
        ["Slide the battery into the charger until it clicks. The green light flashes while the battery charges and stays on when it is full. A full charge takes about 60 minutes."] =
            "Schieben Sie den Akku in das Ladegerät, bis er einrastet. Die grüne Leuchte blinkt während des Ladevorgangs und leuchtet dauerhaft, wenn der Akku voll ist. Eine vollständige Ladung dauert etwa 60 Minuten.",
        ["Drilling"] = "Bohren",
        ["Set the speed selector to 1 for screws and to 2 for drilling. Press the trigger gently to start slowly, and press harder to go faster."] =
            "Stellen Sie den Drehzahlwahlschalter für Schrauben auf 1 und zum Bohren auf 2. Drücken Sie den Schalter leicht, um langsam zu beginnen, und fester, um schneller zu werden.",
        ["Changing bits"] = "Bits wechseln",
        ["Open the chuck by turning it to the left, insert the bit, and turn the chuck to the right until it is tight."] =
            "Öffnen Sie das Bohrfutter durch Drehen nach links, setzen Sie das Bit ein und drehen Sie das Bohrfutter nach rechts, bis es fest sitzt.",
        ["<b>Warning:</b> remove the battery before you change bits or clean the drill."] =
            "<b>Warnung:</b> Nehmen Sie den Akku heraus, bevor Sie Bits wechseln oder den Bohrschrauber reinigen.",
        ["Figure 1: battery release (A) and speed selector (B)."] =
            "Abbildung 1: Akku-Entriegelungstaste (A) und Drehzahlwahlschalter (B).",
        ["Care and storage"] = "Pflege und Aufbewahrung",
        ["Clean the drill with a dry cloth. Do not use water or solvents. Store the drill and battery in a dry place between 5 °C and 30 °C, and charge the battery every three months if you do not use it."] =
            "Reinigen Sie den Bohrschrauber mit einem trockenen Tuch. Verwenden Sie weder Wasser noch Lösungsmittel. Lagern Sie Bohrschrauber und Akku an einem trockenen Ort zwischen 5 °C und 30 °C, und laden Sie den Akku alle drei Monate, wenn Sie ihn nicht benutzen.",
        ["Disposal"] = "Entsorgung",
        ["Do not put the drill or the battery in household waste. Take them to a recycling point for electrical equipment."] =
            "Entsorgen Sie Bohrschrauber und Akku nicht im Hausmüll. Bringen Sie sie zu einer Sammelstelle für Elektrogeräte.",
        ["Warranty"] = "Garantie",
        ["The drill has a two-year warranty from the date of purchase. Keep your receipt as proof of the date."] =
            "Auf den Bohrschrauber gibt es zwei Jahre Garantie ab Kaufdatum. Bewahren Sie den Kassenbon als Nachweis des Kaufdatums auf.",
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
            MakeLeaflet("leaflet_en.pdf");
            const string sourcePath = "leaflet_en.pdf";

            using var source = Document.Open(sourcePath);
            List<Paragraph> paragraphs = ExtractParagraphs(source);
            File.WriteAllText(
                "paragraphs_en.json",
                JsonSerializer.Serialize(paragraphs.Select(p => new { p.Id, p.Text }), JsonOpts),
                new UTF8Encoding(false));

            foreach (Paragraph p in paragraphs)
            {
                string style = $"{p.Size:g} pt{(p.Bold ? " bold" : "")} {p.ColorHex}";
                string preview = p.Text.Length <= 62 ? p.Text : p.Text[..62];
                Console.WriteLine($"{p.Id}  {style,-17} {preview}");
            }

            var translations = new Dictionary<string, string>();
            foreach (Paragraph p in paragraphs)
            {
                if (De.TryGetValue(p.Text, out string? de))
                    translations[p.Id] = de;
            }
            File.WriteAllText(
                "translations_de.json",
                JsonSerializer.Serialize(translations, JsonOpts),
                new UTF8Encoding(false));
            HashSet<string> ids = paragraphs.Select(p => p.Id).ToHashSet();
            List<string> unknown = translations.Keys.Where(k => !ids.Contains(k)).ToList();
            if (unknown.Count > 0)
                throw new InvalidOperationException("translations for ids that are not in the document: " + string.Join(", ", unknown));
            Console.WriteLine($"{translations.Count} of {paragraphs.Count} paragraphs translated");

            for (int i = 0; i < source.PageCount; i++)
            {
                List<Rect> panels = FilledPanels(source[i]);
                foreach (Paragraph p in paragraphs)
                {
                    if (p.Page == i)
                        p.Box = ParagraphBox(p, paragraphs, panels);
                }
            }

            using (var preview = Document.Open(sourcePath))
            {
                foreach (Paragraph p in paragraphs)
                    preview[p.Page].DrawRect(p.Box!, color: new[] { 0f, 0.6f, 0.3f }, width: 0.75f);
                using (Pixmap pix = preview[0].GetPixmap(dpi: 60))
                    pix.Save("boxes_page1.png");
                using (Pixmap pix = preview[1].GetPixmap(dpi: 60))
                    pix.Save("boxes_page2.png");
            }

            using (var scratch = new Document())
            {
                foreach (Paragraph p in paragraphs)
                {
                    Page srcPage = source[p.Page];
                    Page page = scratch.NewPage(width: srcPage.Rect.Width, height: srcPage.Rect.Height);
                    (float spare, float _) = page.InsertHtmlbox(p.Box!, p.Text, css: CssFor(p), scaleLow: 1);
                    if (spare < 0)
                        throw new InvalidOperationException($"{p.Id}: the original text does not fit its box at full size");
                }
            }
            Console.WriteLine($"all {paragraphs.Count} original paragraphs fit their boxes at full size");

            using var output = Document.Open(sourcePath);
            for (int i = 0; i < output.PageCount; i++)
            {
                Page page = output[i];
                List<Paragraph> todo = paragraphs.Where(p => p.Page == i && translations.ContainsKey(p.Id)).ToList();
                foreach (Paragraph p in todo)
                    page.AddRedactAnnot(p.Bbox);
                page.ApplyRedactions(images: 0, graphics: 0);

                foreach (Paragraph p in todo)
                {
                    string text = translations[p.Id];
                    Rect box = p.Box!;
                    (float spare, float scale) = page.InsertHtmlbox(box, text, css: CssFor(p), scaleLow: MinScale);
                    if (spare >= 0)
                    {
                        p.Status = scale > 0.999f ? "fits" : "reduced";
                        p.Scale = scale;
                        p.Placed = box;
                        p.NeedsPt = 0;
                        continue;
                    }

                    var room = new Rect(box.X0, box.Y0, box.X1, page.Rect.Y1 - BottomMargin);
                    (spare, _) = page.InsertHtmlbox(room, text, css: CssFor(p, MinScale), scaleLow: 1);
                    Rect mark;
                    string note;
                    if (spare < 0)
                    {
                        p.Status = "no room";
                        p.Scale = null;
                        p.Placed = null;
                        p.NeedsPt = null;
                        note = $"{p.Id}: translation does not fit on the page at {MinScale:0%}; not placed";
                        mark = box;
                    }
                    else
                    {
                        var placed = new Rect(box.X0, box.Y0, box.X1, room.Y1 - spare);
                        float needs = placed.Height - box.Height;
                        p.Status = "overflow";
                        p.Scale = MinScale;
                        p.Placed = placed;
                        p.NeedsPt = MathF.Round(needs, 1);
                        note = $"{p.Id}: translation needs {needs:0} pt more height than the original box at {MinScale:0%}";
                        mark = box | placed;
                    }
                    Annot annot = page.AddRectAnnot(mark + new Rect(-2, -2, 2, 2));
                    annot.SetColors(stroke: Red);
                    annot.SetBorder(width: 1.5f);
                    annot.SetInfo(title: "Translation fit", content: note);
                    annot.Update();
                }
            }
            output.Save("leaflet_de.pdf", garbage: 3, deflate: 1);

            foreach (Paragraph p in paragraphs)
            {
                if (!translations.TryGetValue(p.Id, out string? de))
                    continue;
                string scale = p.Scale is float s ? $"{s:0%}" : "-";
                string preview = de.Length <= 55 ? de : de[..55];
                Console.WriteLine($"{p.Id}  {p.Status,-9} {scale,5}  {preview}");
            }

            for (int i = 0; i < output.PageCount; i++)
            {
                using Pixmap pix = output[i].GetPixmap(dpi: 60);
                pix.Save($"leaflet_de_page{i + 1}.png");
            }

            var rows = new List<FitRow>();
            foreach (Paragraph p in paragraphs)
            {
                bool translated = translations.ContainsKey(p.Id);
                rows.Add(new FitRow
                {
                    Id = p.Id,
                    Page = p.Page + 1,
                    Status = translated ? p.Status ?? "" : "not translated",
                    Scale = translated && p.Scale is float sc ? sc.ToString("0.00", CultureInfo.InvariantCulture) : "",
                    ExtraHeightPt = translated && p.NeedsPt is float n and not 0
                        ? n.ToString("0.0", CultureInfo.InvariantCulture) : "",
                    Box = string.Join(", ", new[] { p.Box!.X0, p.Box.Y0, p.Box.X1, p.Box.Y1 }.Select(v => v.ToString("0"))),
                    Original = Plain(p.Text),
                    Translation = translated ? Plain(translations[p.Id]) : "",
                });
            }
            WriteCsv("translation_fit.csv", rows);
            List<FitRow> overflow = rows.Where(r => r.Status is "overflow" or "no room").ToList();
            Console.WriteLine($"{overflow.Count} of {translations.Count} translated paragraphs need an editor:");
            Console.WriteLine();
            foreach (FitRow r in overflow)
            {
                string need = r.Status == "overflow"
                    ? $"needs {r.ExtraHeightPt} pt more height"
                    : "no room on the page";
                Console.WriteLine($"{r.Id} on page {r.Page}: {need} at {MinScale:0%}");
                Console.WriteLine($"    original:    {Clip(r.Original, 70)}");
                Console.WriteLine($"    translation: {Clip(r.Translation, 70)}");
            }

            using var check = Document.Open("leaflet_de.pdf");
            var problems = new List<string>();
            foreach (Paragraph p in paragraphs)
            {
                Page page = check[p.Page];
                if (!translations.ContainsKey(p.Id))
                {
                    if (!TextOf(page).Contains(Plain(p.Text)))
                        problems.Add($"{p.Id}: untranslated text is missing");
                    continue;
                }
                if (p.Placed != null && !TextOf(page, p.Placed + new Rect(-1, -1, 1, 1)).Contains(Plain(translations[p.Id])))
                    problems.Add($"{p.Id}: translation not found in its box");
                if (TextOf(page).Contains(Plain(p.Text)))
                    problems.Add($"{p.Id}: original text still on the page");
            }
            int marked = 0;
            for (int i = 0; i < check.PageCount; i++)
            {
                foreach (Annot a in check[i].Annots())
                {
                    if (a.GetInfo().TryGetValue("title", out string? title) && title == "Translation fit")
                        marked++;
                }
            }
            if (marked != overflow.Count)
                problems.Add($"{marked} overflow marks on the pages, {overflow.Count} paragraphs on the overflow list");

            Console.WriteLine(problems.Count == 0
                ? $"leaflet_de.pdf passed: {translations.Count} translations placed and checked, " +
                  $"{paragraphs.Count - translations.Count} untranslated paragraphs kept, {marked} overflows marked"
                : string.Join("\n", problems));
        }
        finally
        {
            Directory.SetCurrentDirectory(cwd);
        }

        foreach (string name in new[]
        {
            "boxes_page1.png", "boxes_page2.png", "leaflet_de_page1.png", "leaflet_de_page2.png", "translations_de.json",
        })
        {
            string src = RecipePaths.OutputFile(Recipe, name);
            if (File.Exists(src))
                File.Copy(src, RecipePaths.RecipeFile(Recipe, name), true);
        }
        Console.WriteLine($"Saved: {RecipePaths.OutputFile(Recipe, "leaflet_de.pdf")}");
        Console.WriteLine($"Saved: {RecipePaths.OutputFile(Recipe, "translation_fit.csv")}");
    }

    static void MakeLeaflet(string path)
    {
        using var doc = new Document();
        foreach (var boxes in new[] { Page1, Page2 })
        {
            Page page = doc.NewPage(width: 595, height: 842);
            page.InsertFont("helv");
            page.InsertFont("hebo");
            if (ReferenceEquals(boxes, Page1))
            {
                page.DrawRect(new Rect(305, 308, 545, 354), fill: Yellow, width: 0);
                page.DrawRect(new Rect(50, 360, 290, 512), color: Grey, fill: FigureFill, width: 0.5f);
                page.DrawCircle(new Point(120, 430), 30, color: Grey, width: 1);
                page.DrawRect(new Rect(190, 410, 250, 450), color: Grey, width: 1);
                page.InsertText(new Point(115, 435), "A", fontSize: 12, fill: Grey);
                page.InsertText(new Point(215, 435), "B", fontSize: 12, fill: Grey);
            }
            page.DrawLine(new Point(50, 800), new Point(545, 800), color: Blue, width: 0.75f);
            page.InsertText(new Point(50, 815), Footer, fontSize: 8, fill: Grey);
            foreach (var (rect, html, css) in boxes)
            {
                (float spare, float scale) = page.InsertHtmlbox(rect, html, css: $"* {{font-family: sans-serif; {css}}}");
                if (spare < 0 || scale < 0.999f)
                    throw new InvalidOperationException(html);
            }
        }
        doc.Save(path, garbage: 3, deflate: 1);
    }

    static bool IsSerif(Span span)
    {
        string font = (span.Font ?? "").ToLowerInvariant();
        if (SansNames.Any(name => font.Contains(name)))
            return false;
        return ((int)span.Flags & Serif) != 0;
    }

    static List<Paragraph> ExtractParagraphs(Document doc)
    {
        var paragraphs = new List<Paragraph>();
        for (int i = 0; i < doc.PageCount; i++)
        {
            Page page = doc[i];
            var info = (PageInfo)page.GetText("dict", flags: NoLigaturesDict);
            List<Block> blocks = (info.Blocks ?? new List<Block>()).Where(b => b.Type == 0).ToList();
            int n = 0;
            foreach (Block block in blocks)
            {
                n++;
                List<Line> lines = block.Lines ?? new List<Line>();
                List<Span> spans = lines.SelectMany(l => l.Spans ?? new List<Span>())
                    .Where(s => !string.IsNullOrWhiteSpace(s.Text)).ToList();
                if (spans.Count == 0)
                    continue;
                var weights = new Dictionary<(float Size, int Bold, int Italic, int Color), int>();
                foreach (Span s in spans)
                {
                    int flags = (int)s.Flags;
                    var key = (MathF.Round(s.Size, 1), flags & Bold, flags & Italic, s.Color);
                    weights[key] = weights.GetValueOrDefault(key) + (s.Text?.Length ?? 0);
                }
                (float size, int bold, int italic, int color) = weights.MaxBy(kv => kv.Value).Key;
                var parts = new List<string>();
                foreach (Line line in lines)
                {
                    foreach (Span s in line.Spans ?? new List<Span>())
                    {
                        string t = HtmlEscape(s.Text ?? "");
                        int flags = (int)s.Flags;
                        if (!string.IsNullOrWhiteSpace(t) && (flags & Bold) != 0 && bold == 0)
                            t = $"<b>{t}</b>";
                        if (!string.IsNullOrWhiteSpace(t) && (flags & Italic) != 0 && italic == 0)
                            t = $"<i>{t}</i>";
                        parts.Add(t);
                    }
                    parts.Add(" ");
                }
                string text = string.Join(" ", string.Concat(parts).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
                    .Replace("</b> <b>", " ").Replace("</i> <i>", " ");
                float? lineHeight = null;
                if (lines.Count > 1)
                    lineHeight = (lines[^1].Bbox.Y0 - lines[0].Bbox.Y0) / (lines.Count - 1) / size;
                paragraphs.Add(new Paragraph
                {
                    Id = $"p{page.Number + 1}-{n:00}",
                    Page = page.Number,
                    Bbox = new Rect(block.Bbox),
                    Text = text,
                    Size = size,
                    Bold = bold != 0,
                    Italic = italic != 0,
                    Serif = IsSerif(spans[0]),
                    ColorHex = $"#{color:x6}",
                    LineHeight = lineHeight,
                });
            }
        }
        return paragraphs;
    }

    static List<Rect> FilledPanels(Page page) =>
        page.GetDrawings()
            .Where(d => d.Fill != null && d.Fill.Length > 0)
            .Select(d => d.Rect)
            .ToList();

    static Rect ParagraphBox(Paragraph p, List<Paragraph> paragraphs, List<Rect> panels)
    {
        Rect box = new(p.Bbox);
        List<Rect> onPage = paragraphs.Where(q => q.Page == p.Page).Select(q => new Rect(q.Bbox)).ToList();
        float right = onPage.Max(r => r.X1);
        foreach (Rect r in onPage)
        {
            if (r.X0 >= box.X1 && r.Y0 < box.Y1 && r.Y1 > box.Y0)
                right = Math.Min(right, r.X0 - Gutter);
        }
        foreach (Rect panel in panels)
        {
            if (panel.Contains(box))
                right = Math.Min(right, panel.X1 - (box.X0 - panel.X0));
        }
        box.X1 = Math.Max(box.X1, right);
        box.Y1 += Pad * p.Size;
        return box;
    }

    static string CssFor(Paragraph p, float scale = 1f) =>
        $"* {{font-family: {(p.Serif ? "serif" : "sans-serif")}; " +
        $"font-size: {p.Size * scale:0.00}pt; color: {p.ColorHex}; " +
        $"font-weight: {(p.Bold ? "bold" : "normal")}; " +
        $"font-style: {(p.Italic ? "italic" : "normal")}; " +
        $"line-height: {p.LineHeight ?? 1.2f:0.00};}}";

    static string HtmlEscape(string s) =>
        s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");

    static string Plain(string s) =>
        string.Join(" ", WebUtility.HtmlDecode(Regex.Replace(s, "<[^>]+>", "")).Split(
            (char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    static string TextOf(Page page, Rect? clip = null)
    {
        string raw = clip is Rect r
            ? (string)page.GetText("text", r, flags: NoLigaturesText)
            : (string)page.GetText("text", flags: NoLigaturesText);
        return string.Join(" ", raw.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }

    static void WriteCsv(string path, List<FitRow> rows)
    {
        using var writer = new StreamWriter(path, false, new UTF8Encoding(false));
        writer.WriteLine("id,page,status,scale,extra_height_pt,box,original,translation");
        foreach (FitRow r in rows)
        {
            writer.WriteLine(string.Join(",",
                Csv(r.Id), r.Page.ToString(CultureInfo.InvariantCulture), Csv(r.Status), Csv(r.Scale),
                Csv(r.ExtraHeightPt), Csv(r.Box), Csv(r.Original), Csv(r.Translation)));
        }
    }

    static string Csv(string value)
    {
        if (value.Contains('"') || value.Contains(',') || value.Contains('\n'))
            return "\"" + value.Replace("\"", "\"\"") + "\"";
        return value;
    }

    static string Clip(string s, int n) => s.Length <= n ? s : s[..n];

    sealed class Paragraph
    {
        public string Id { get; set; } = "";
        public int Page { get; set; }
        public Rect Bbox { get; set; } = new();
        public Rect? Box { get; set; }
        public string Text { get; set; } = "";
        public float Size { get; set; }
        public bool Bold { get; set; }
        public bool Italic { get; set; }
        public bool Serif { get; set; }
        public string ColorHex { get; set; } = "#000000";
        public float? LineHeight { get; set; }
        public string? Status { get; set; }
        public float? Scale { get; set; }
        public Rect? Placed { get; set; }
        public float? NeedsPt { get; set; }
    }

    sealed class FitRow
    {
        public string Id { get; set; } = "";
        public int Page { get; set; }
        public string Status { get; set; } = "";
        public string Scale { get; set; } = "";
        public string ExtraHeightPt { get; set; } = "";
        public string Box { get; set; } = "";
        public string Original { get; set; } = "";
        public string Translation { get; set; } = "";
    }
}
