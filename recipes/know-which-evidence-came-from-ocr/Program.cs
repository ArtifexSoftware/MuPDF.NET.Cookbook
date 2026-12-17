using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using MuPDF.NET;
using MuPDF.NET.Cookbook.Common;

namespace MuPDF.NET.Cookbook.KnowWhichEvidenceCameFromOcr;

internal static class Program
{
    const string Recipe = "know-which-evidence-came-from-ocr";

    static readonly Dictionary<string, float[]> Colors = new()
    {
        ["native"] = new float[] { 1f, 1f, 0f },
        ["ocr-layer"] = new float[] { 1f, 0.6f, 0.2f },
        ["ocr-runtime"] = new float[] { 1f, 0.6f, 0.2f },
        ["mixed"] = new float[] { 1f, 0.6f, 0.2f },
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
            MakeSample();
            using var doc = Document.Open("acme_mixed.pdf");
            var quotes = new (int PageIndex, string Quote)[]
            {
                (0, "Net revenue increased 12% to $4.1 billion"),
                (0, "In our opinion, the statements present fairly"),
                (1, "The Board approved a dividend of $1.20 per share"),
                (0, "Revenue in Asia doubled"),
            };
            foreach (var (pageIndex, quote) in quotes)
            {
                var (quads, source) = LocateWithSource(doc[pageIndex], quote);
                Console.WriteLine($"{pageIndex + 1} {source,-13} {quote}");
            }

            var evidence = new (int PageIndex, string Quote, string File)[]
            {
                (0, "In our opinion, the statements present fairly", "evidence_ocr_runtime.png"),
                (1, "The Board approved a dividend of $1.20 per share", "evidence_ocr_layer.png"),
            };
            foreach (var (pageIndex, quote, file) in evidence)
            {
                Page page = doc[pageIndex];
                var (quads, source) = LocateWithSource(page, quote);
                if (quads.Count == 0)
                    continue;
                using Pixmap pix = EvidenceImage(page, quads, source);
                pix.Save(file);
            }

            foreach (Page page in Enumerable.Range(0, doc.PageCount).Select(i => doc[i]))
                Console.WriteLine(FormatReport(PageReport(page)));

            TryLayoutPipeline(doc);
        }
        finally
        {
            Directory.SetCurrentDirectory(cwd);
        }

        CopyIfExists("evidence_ocr_runtime.png");
        CopyIfExists("evidence_ocr_layer.png");
        Console.WriteLine($"Saved: {RecipePaths.OutputFile(Recipe, "acme_mixed.pdf")}");
    }

    static void CopyIfExists(string fileName)
    {
        string src = RecipePaths.OutputFile(Recipe, fileName);
        if (File.Exists(src))
            File.Copy(src, RecipePaths.RecipeFile(Recipe, fileName), true);
    }

    static (Pixmap Pix, Rect Clip) TextImage(string text, float width = 400, float fontSize = 11, int dpi = 200)
    {
        using var tmp = new Document();
        Page p = tmp.NewPage(width: width + 20, height: 200);
        SampleDocuments.EnsureFonts(p);
        p.InsertFont("tiro");
        p.DrawRect(p.Rect, color: new float[] { 1, 1, 1 }, fill: new float[] { 1, 1, 1 });
        p.InsertTextbox(new Rect(10, 10, width + 10, 190), text, fontSize: fontSize, fontName: "helv");
        Rect bb = new Rect();
        bool any = false;
        foreach (var b in p.GetTextBlocks())
        {
            var r = new Rect(b.x0, b.y0, b.x1, b.y1);
            if (!any)
            {
                bb = r;
                any = true;
            }
            else
                bb |= r;
        }
        Rect clip = bb + new Rect(-6, -6, 6, 6);
        Pixmap pix = p.GetPixmap(dpi: dpi, clipRect: clip, cs: Colorspace.Gray);
        return (pix, clip);
    }

    static void MakeSample()
    {
        using var doc = new Document();
        Page page = doc.NewPage();
        SampleDocuments.EnsureFonts(page);
        page.InsertFont("tiro");
        page.InsertFont("tibo");
        page.InsertText(new Point(72, 90), "Acme Corporation Annual Report 2025", fontSize: 16, fontName: "hebo");
        page.InsertTextbox(new Rect(72, 110, 500, 200),
            "Net revenue increased 12% to $4.1 billion, driven by growth in the enterprise software segment. "
            + "Operating margin improved to 18.4%, compared with 16.9% in the prior year.",
            fontSize: 11, fontName: "helv");
        page.InsertText(new Point(72, 225), "Appendix: signed auditor's statement (scanned)", fontSize: 11, fontName: "hebo");
        var (pix, clip) = TextImage(
            "We have audited the consolidated financial statements of Acme Corporation. "
            + "In our opinion, the statements present fairly, in all material respects, "
            + "the financial position of the company as of December 31, 2025.");
        using (pix)
            page.InsertImage(new Rect(72, 235, 72 + clip.Width, 235 + clip.Height), pixmap: pix);

        if (!TryInsertOcrPage(doc))
            InsertSyntheticOcrPage(doc);

        doc.Save("acme_mixed.pdf");
    }

    static bool TryInsertOcrPage(Document doc)
    {
        try
        {
            using var scan = new Document();
            Page sp = scan.NewPage();
            SampleDocuments.EnsureFonts(sp);
            sp.InsertFont("tiro");
            sp.InsertFont("tibo");
            sp.InsertText(new Point(72, 90), "Board of Directors' report", fontSize: 16, fontName: "tibo");
            sp.InsertTextbox(new Rect(72, 110, 500, 300),
                "The Board approved a dividend of $1.20 per share, payable in March 2026. "
                + "The Board also authorized a share repurchase program of up to $500 million.",
                fontSize: 11, fontName: "tiro");
            using Pixmap spix = sp.GetPixmap(dpi: 200);
            byte[] ocrBytes = spix.PdfOCR2Bytes(language: "eng", tessdata: null!);
            using var ocrPdf = new Document(ocrBytes, "pdf");
            doc.InsertPdf(ocrPdf);
            return true;
        }
        catch
        {
            return false;
        }
    }

    static void InsertSyntheticOcrPage(Document doc)
    {
        using var scan = new Document();
        Page sp = scan.NewPage();
        SampleDocuments.EnsureFonts(sp);
        sp.InsertFont("tiro");
        sp.InsertFont("tibo");
        const string heading = "Board of Directors' report";
        const string body = "The Board approved a dividend of $1.20 per share, payable in March 2026. "
            + "The Board also authorized a share repurchase program of up to $500 million.";
        sp.InsertText(new Point(72, 90), heading, fontSize: 16, fontName: "tibo");
        sp.InsertTextbox(new Rect(72, 110, 500, 300), body, fontSize: 11, fontName: "tiro");
        using Pixmap spix = sp.GetPixmap(dpi: 200);
        Page page2 = doc.NewPage();
        SampleDocuments.EnsureFonts(page2);
        page2.InsertImage(page2.Rect, pixmap: spix);
        page2.InsertText(new Point(72, 90), heading, fontSize: 16, fontName: "hebo", renderMode: 3);
        page2.InsertTextbox(new Rect(72, 110, 500, 300), body, fontSize: 11, fontName: "helv", renderMode: 3);
    }

    static List<Quad> Locate(Page page, string citedText)
    {
        string text = string.Join(" ", citedText.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        List<Quad> quads = page.SearchFor(text, maxHits: 32);
        return quads.Count > 0 ? quads : LocateByWords(page, text);
    }

    static string NormWord(string word) =>
        Regex.Replace(word, @"[^\w%$.]", "").ToLowerInvariant().TrimEnd('.');

    static List<Quad> LocateByWords(Page page, string text, TextPage? textpage = null)
    {
        List<string> target = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .Select(NormWord).Where(t => t.Length > 0).ToList();
        if (target.Count == 0)
            return new List<Quad>();
        var words = textpage == null
            ? page.GetTextWords(flags: Constants.TextFlagsText | Constants.TEXT_DEHYPHENATE)
            : page.GetTextWords(flags: Constants.TextFlagsText | Constants.TEXT_DEHYPHENATE, textpage: textpage);
        var tokens = words
            .Select(w => (Norm: NormWord(w.word), Rect: new Rect(w.x0, w.y0, w.x1, w.y1)))
            .Where(t => t.Norm.Length > 0)
            .ToList();
        int n = target.Count;
        for (int i = 0; i <= tokens.Count - n; i++)
        {
            bool ok = true;
            for (int k = 0; k < n; k++)
            {
                if (tokens[i + k].Norm != target[k])
                {
                    ok = false;
                    break;
                }
            }
            if (!ok)
                continue;
            var seen = new HashSet<(float, float, float, float)>();
            var quads = new List<Quad>();
            for (int k = 0; k < n; k++)
            {
                Rect r = tokens[i + k].Rect;
                var key = (r.X0, r.Y0, r.X1, r.Y1);
                if (seen.Add(key))
                    quads.Add(r.Quad);
            }
            return quads;
        }
        return new List<Quad>();
    }

    static string TextSource(Page page, Rect rect)
    {
        int visible = 0, invisible = 0;
        foreach (SpanInfo span in page.GetTextTrace())
        {
            if (span.Bbox == null || !span.Bbox.Intersects(rect))
                continue;
            int n = span.Chars?.Count ?? 0;
            if (n == 0 && !string.IsNullOrEmpty(span.Font))
                n = 1;
            if (span.Type == 3)
                invisible += n;
            else
                visible += n;
        }
        if (visible > 0 && invisible > 0)
            return "mixed";
        if (invisible > 0)
            return "ocr-layer";
        return visible > 0 ? "native" : "none";
    }

    static (List<Quad> Quads, string Source) LocateWithSource(Page page, string text, string ocrLanguage = "eng")
    {
        List<Quad> quads = Locate(page, text);
        if (quads.Count > 0)
        {
            Rect box = quads[0].Rect;
            for (int i = 1; i < quads.Count; i++)
                box = box | quads[i].Rect;
            return (quads, TextSource(page, box));
        }

        try
        {
            string needle = string.Join(" ", text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
            quads = SearchOcr(page, needle, full: false, language: ocrLanguage);
            if (quads.Count == 0)
                quads = SearchOcr(page, needle, full: true, language: ocrLanguage);
            return (quads, quads.Count > 0 ? "ocr-runtime" : "not-found");
        }
        catch (Exception ex)
        {
            return (new List<Quad>(), $"ocr-runtime unavailable ({ShortOcrMessage(ex)})");
        }
    }

    static List<Quad> SearchOcr(Page page, string needle, bool full, string language)
    {
        using TextPage tp = page.GetTextPageOcr(full: full, dpi: 300, language: language, tessdata: null!);
        List<Quad> quads = page.SearchFor(needle, maxHits: 32, textpage: tp);
        return quads.Count > 0 ? quads : LocateByWords(page, needle, tp);
    }

    static string ShortOcrMessage(Exception ex)
    {
        string msg = ex.Message.Replace('\n', ' ').Trim();
        if (msg.Length > 80)
            msg = msg[..80] + "...";
        return msg;
    }

    static Pixmap EvidenceImage(Page page, List<Quad> quads, string source, float margin = 24, int dpi = 150)
    {
        Rect box = quads[0].Rect;
        for (int i = 1; i < quads.Count; i++)
            box = box | quads[i].Rect;
        Rect clip = (box + new Rect(-margin, -margin, margin, margin)) & page.Rect;
        Annot annot = page.AddHighlightAnnot(quads);
        if (Colors.TryGetValue(source, out float[]? stroke))
            annot.SetColors(stroke: stroke);
        annot.Update();
        Pixmap pix = page.GetPixmap(clipRect: clip, dpi: dpi);
        page.DeleteAnnot(annot);
        return pix;
    }

    static PageStats PageReport(Page page)
    {
        int native = 0, ocrLayer = 0;
        var textArea = new List<Rect>();
        foreach (SpanInfo span in page.GetTextTrace())
        {
            int n = span.Chars?.Count ?? 0;
            if (span.Type == 3)
                ocrLayer += n;
            else
                native += n;
            if (span.Bbox != null)
                textArea.Add(span.Bbox);
        }
        var untexted = new List<Rect>();
        foreach (Entry img in page.GetImages())
        {
            foreach (Rect rect in page.GetImageRects((object)img.Xref))
            {
                if (!textArea.Any(t => rect.Intersects(t)))
                    untexted.Add(rect);
            }
        }
        return new PageStats
        {
            Page = page.Number + 1,
            NativeChars = native,
            OcrLayerChars = ocrLayer,
            ImagesWithoutText = untexted,
        };
    }

    static string FormatReport(PageStats s)
    {
        string images = "[" + string.Join(", ", s.ImagesWithoutText.Select(r =>
            $"Rect({r.X0.ToString(CultureInfo.InvariantCulture)}, {r.Y0.ToString(CultureInfo.InvariantCulture)}, {r.X1.ToString(CultureInfo.InvariantCulture)}, {r.Y1.ToString(CultureInfo.InvariantCulture)})")) + "]";
        return $"{{'page': {s.Page}, 'native_chars': {s.NativeChars}, 'ocr_layer_chars': {s.OcrLayerChars}, 'images_without_text': {images}}}";
    }

    static void TryLayoutPipeline(Document doc)
    {
        try
        {
            string json = doc.ToMarkdown(pageChunks: true, useOcr: true);
            using JsonDocument parsed = JsonDocument.Parse(json);
            foreach (JsonElement pageDict in parsed.RootElement.EnumerateArray())
            {
                string text = pageDict.GetProperty("text").GetString() ?? "";
                if (!pageDict.TryGetProperty("page_boxes", out JsonElement boxes))
                    continue;
                foreach (JsonElement box in boxes.EnumerateArray())
                {
                    string cls = box.TryGetProperty("class", out JsonElement c) ? c.GetString() ?? "" : "";
                    if (cls != "picture")
                        continue;
                    if (!box.TryGetProperty("pos", out JsonElement pos) || pos.GetArrayLength() < 2)
                        continue;
                    int start = pos[0].GetInt32();
                    int stop = pos[1].GetInt32();
                    if (start < 0 || stop > text.Length || start >= stop)
                        continue;
                    string slice = text[start..stop];
                    if (slice.Contains("Start of picture text", StringComparison.Ordinal))
                    {
                        int pageNumber = pageDict.GetProperty("metadata").GetProperty("page_number").GetInt32();
                        Console.WriteLine($"OCR text from a picture: {pageNumber} {box.GetProperty("bbox")}");
                    }
                }
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"layout pipeline unavailable: {ShortOcrMessage(ex)}");
        }
    }

    sealed class PageStats
    {
        public int Page { get; set; }
        public int NativeChars { get; set; }
        public int OcrLayerChars { get; set; }
        public List<Rect> ImagesWithoutText { get; set; } = new();
    }
}
