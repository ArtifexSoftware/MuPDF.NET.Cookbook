using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using MuPDF.NET;
using MuPDF.NET.Cookbook.Common;

namespace MuPDF.NET.Cookbook.BuildAnEvidencePackForAnAiAnswer;

internal static class Program
{
    const string Recipe = "build-an-evidence-pack-for-an-ai-answer";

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

            const string path = "acme_report.pdf";
            using var doc = Document.Open(path);

            ClaudeResponse response = CannedResponse();
            List<Located> results = GroundCitations(response, new[] { doc });

            BuildEvidencePack(
                "How did Acme perform in 2025, and what are the risks?",
                results, new[] { doc }, new[] { path }, "evidence_pack.pdf");

            using var pack = Document.Open("evidence_pack.pdf");
            Console.WriteLine($"{pack.PageCount} pages");
            for (int i = 0; i < pack.PageCount; i++)
            {
                using Pixmap pix = pack[i].GetPixmap(dpi: 80);
                pix.Save($"pack_page{i + 1}.png");
            }
        }
        finally
        {
            Directory.SetCurrentDirectory(cwd);
        }

        for (int i = 1; i <= 8; i++)
        {
            string name = $"pack_page{i}.png";
            string src = RecipePaths.OutputFile(Recipe, name);
            if (File.Exists(src))
                File.Copy(src, RecipePaths.RecipeFile(Recipe, name), true);
        }
        Console.WriteLine($"Saved: {RecipePaths.OutputFile(Recipe, "evidence_pack.pdf")}");
    }

    static void MakeSample()
    {
        using var doc = new Document();
        var sections = new (string Heading, string? Body)[]
        {
            ("Acme Corporation Annual Report 2025", null),
            ("1. Financial highlights", "Net revenue increased 12% to $4.1 billion, driven by growth in the enterprise software segment. Operating margin improved to 18.4%, compared with 16.9% in the prior year. The company returned $350 million to shareholders through dividends and share repurchases."),
            ("2. Outlook", "Management expects revenue growth of 8% to 10% in fiscal 2026, with continued investment in cloud infrastructure and data centers in Europe and Asia. Capital expenditure is expected to reach $600 million."),
            ("3. Risk factors", "The company depends on a small number of large customers. In fiscal 2025, the three largest customers accounted for 31% of net revenue. The loss of any of these customers could materially affect results."),
            ("4. Supply chain", "Supply chain disruptions in 2024 delayed shipments of hardware appliances by up to six weeks. These delays did not recur in 2025, and inventory levels returned to normal by the second quarter."),
        };
        Page page = doc.NewPage();
        SampleDocuments.EnsureFonts(page);
        float y = 72;
        for (int i = 0; i < sections.Length; i++)
        {
            if (i == 3)
            {
                page = doc.NewPage();
                SampleDocuments.EnsureFonts(page);
                y = 72;
            }
            float size = i == 0 ? 18 : 14;
            page.InsertText(new Point(72, y + size), sections[i].Heading, fontSize: size, fontName: "hebo");
            y += size + 14;
            if (sections[i].Body != null)
            {
                var r = new Rect(72, y, 400, y + 200);
                float rc = page.InsertTextbox(r, sections[i].Body!, fontSize: 11, fontName: "helv");
                y += 200 - rc + 18;
            }
        }
        doc.Save("acme_report.pdf");
    }

    static ClaudeResponse CannedResponse()
    {
        ClaudeCitation Cit(string text, int start, int end) => new()
        {
            Type = "page_location",
            CitedText = text,
            DocumentIndex = 0,
            StartPageNumber = start,
            EndPageNumber = end,
        };

        return new ClaudeResponse
        {
            Content =
            {
                new ClaudeBlock
                {
                    Type = "text",
                    Text = "Acme's revenue grew 12% to $4.1 billion in 2025.",
                    Citations = { Cit("Net revenue increased 12% to $4.1 billion, driven by growth in the enterprise software segment. ", 1, 2) },
                },
                new ClaudeBlock
                {
                    Type = "text",
                    Text = "It expects revenue growth of 8% to 10% in 2026.",
                    Citations = { Cit("Management expects revenue growth of 8% to 10% in fiscal 2026", 1, 2) },
                },
                new ClaudeBlock
                {
                    Type = "text",
                    Text = "Three customers account for 31% of revenue.",
                    Citations = { Cit("In fiscal 2025, the three largest customers accounted for 31% of net revenue.", 2, 3) },
                },
                new ClaudeBlock
                {
                    Type = "text",
                    Text = "Revenue in Asia doubled.",
                    Citations = { Cit("Revenue in Asia doubled compared with the prior year.", 1, 3) },
                },
            },
        };
    }

    static List<Quad> Locate(Page page, string citedText)
    {
        string text = string.Join(" ", citedText.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        List<Quad> quads = page.SearchFor(text, maxHits: 32);
        return quads.Count > 0 ? quads : LocateByWords(page, text);
    }

    static string NormWord(string word) =>
        Regex.Replace(word, @"[^\w%$.]", "").ToLowerInvariant().TrimEnd('.');

    static List<Quad> LocateByWords(Page page, string text)
    {
        List<string> target = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .Select(NormWord).Where(t => t.Length > 0).ToList();
        if (target.Count == 0)
            return new List<Quad>();
        var words = page.GetTextWords(flags: Constants.TextFlagsText | Constants.TEXT_DEHYPHENATE);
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

    static List<Located> GroundCitations(ClaudeResponse response, IReadOnlyList<Document> docs)
    {
        var results = new List<Located>();
        foreach (ClaudeBlock block in response.Content)
        {
            if (block.Type != "text" || block.Citations.Count == 0)
                continue;
            foreach (ClaudeCitation cit in block.Citations)
            {
                if (cit.Type != "page_location")
                    continue;
                Document doc = docs[cit.DocumentIndex];
                Located? found = null;
                for (int pno = cit.StartPageNumber - 1; pno < cit.EndPageNumber - 1; pno++)
                {
                    using Page page = doc[pno];
                    List<Quad> quads = Locate(page, cit.CitedText);
                    if (quads.Count > 0)
                    {
                        found = new Located
                        {
                            Claim = block.Text, CitedText = cit.CitedText,
                            Doc = cit.DocumentIndex, Page = pno, Quads = quads,
                        };
                        break;
                    }
                }
                results.Add(found ?? new Located
                {
                    Claim = block.Text, CitedText = cit.CitedText,
                    Doc = cit.DocumentIndex, Page = null, Quads = new List<Quad>(),
                });
            }
        }
        return results;
    }

    static Pixmap Snippet(IReadOnlyList<Document> docs, Located r, float margin = 24, int dpi = 150, bool fullWidth = false)
    {
        using Page page = docs[r.Doc][r.Page!.Value];
        var box = new Rect();
        foreach (Quad q in r.Quads)
            box |= q.Rect;
        Rect clip = box + new Rect(-margin, -margin, margin, margin);
        var info = (PageInfo)page.GetText("dict");
        foreach (Block block in info.Blocks)
        {
            if (block.Lines == null)
                continue;
            foreach (Line line in block.Lines)
            {
                if (clip.Intersects(line.Bbox))
                    clip |= line.Bbox;
            }
        }
        clip += new Rect(-4, -4, 4, 4);
        if (fullWidth)
        {
            clip.X0 = page.Rect.X0;
            clip.X1 = page.Rect.X1;
        }
        clip &= page.Rect;
        Annot annot = page.AddHighlightAnnot(r.Quads.ToArray());
        Pixmap pix = page.GetPixmap(clipRect: clip, dpi: dpi);
        page.DeleteAnnot(annot);
        return pix;
    }

    static void Highlight(IReadOnlyList<Document> docs, List<Located> results)
    {
        foreach (Located r in results)
        {
            if (r.Quads.Count == 0)
                continue;
            using Page page = docs[r.Doc][r.Page!.Value];
            Annot annot = page.AddHighlightAnnot(r.Quads.ToArray());
            annot.SetInfo(content: r.Claim);
            annot.Update();
        }
    }

    static string BuildEvidencePack(string question, List<Located> results, IReadOnlyList<Document> docs, IReadOnlyList<string> paths, string outPath)
    {
        using var pack = new Document();
        float width = 595, height = 842, margin = 50;
        Page? page = null;
        float y = height;

        void NewPage()
        {
            page = pack.NewPage(width: width, height: height);
            y = margin;
        }

        void Write(string htmlText, float boxHeight = 90)
        {
            var rect = new Rect(margin, y, width - margin, y + boxHeight);
            (float spare, _) = page!.InsertHtmlbox(rect, htmlText);
            if (spare < 0)
                spare = 0;
            y += boxHeight - spare + 6;
        }

        NewPage();
        int located = results.Count(r => r.Quads.Count > 0);
        Write($"<h2>Evidence pack</h2><p><b>Question:</b> {WebUtility.HtmlEncode(question)}</p>"
              + $"<p>{located} of {results.Count} citations located in the source.</p>", 110);
        foreach (string srcPath in paths)
        {
            string digest = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(srcPath))).ToLowerInvariant();
            Write($"<p style='font-size:9px'>Source: {WebUtility.HtmlEncode(srcPath)}<br>SHA-256: <span style='font-family:monospace'>{digest}</span></p>", 40);
        }
        string created = DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm UTC", CultureInfo.InvariantCulture);
        Write($"<p style='font-size:9px'>Created {created}</p>", 24);

        List<Pixmap?> images = results.Select(r => r.Quads.Count > 0 ? Snippet(docs, r) : null).ToList();
        Highlight(docs, results);
        var appended = new Dictionary<(int Doc, int Page), int>();
        var links = new List<(int PageNumber, Rect Rect, (int Doc, int Page) Key)>();

        for (int n = 0; n < results.Count; n++)
        {
            Located r = results[n];
            Pixmap? pix = images[n];
            float needed = 120 + (pix != null ? pix.Height * 72f / 150f : 0);
            if (y + needed > height - margin)
                NewPage();
            bool found = r.Quads.Count > 0;
            string status = found ? "Found" : "<span style='color:#c00'>NOT FOUND, review needed</span>";
            Write($"<p><b>Claim {n + 1}.</b> {WebUtility.HtmlEncode(r.Claim)}<br>"
                  + $"<span style='font-size:9px'>Cited text: “{WebUtility.HtmlEncode(r.CitedText.Trim())}”<br>"
                  + $"Status: {status}</span></p>", 72);
            if (found && pix != null)
            {
                float scale = Math.Min(1, (width - 2 * margin) / (pix.Width * 72f / 150f));
                float w = pix.Width * 72f / 150f * scale;
                float h = pix.Height * 72f / 150f * scale;
                var imgRect = new Rect(margin, y, margin + w, y + h);
                PlacePixmap(page!, imgRect, pix);
                y += h + 4;
                string refText = $"{paths[r.Doc]}, page {r.Page!.Value + 1}";
                Write($"<p style='font-size:9px'>{WebUtility.HtmlEncode(refText)} (click the image to open the highlighted page)</p>", 30);
                links.Add((page!.Number, imgRect, (r.Doc, r.Page.Value)));
            }
            y += 8;
        }

        foreach ((int docIndex, int pno) in links.Select(l => l.Key).Distinct().OrderBy(k => k.Doc).ThenBy(k => k.Page))
        {
            pack.InsertPdf(docs[docIndex], fromPage: pno, toPage: pno);
            appended[(docIndex, pno)] = pack.PageCount - 1;
        }
        foreach (var (pageNumber, rect, key) in links)
        {
            pack[pageNumber].InsertLink(new Dictionary<string, object>
            {
                ["kind"] = Constants.LINK_GOTO,
                ["from"] = rect,
                ["page"] = appended[key],
                ["to"] = new Point(0, 0),
            });
        }

        pack.Save(outPath, garbage: 3, deflate: 1);
        foreach (Pixmap? pix in images)
            pix?.Dispose();
        return outPath;
    }

    static void PlacePixmap(Page page, Rect dest, Pixmap pix)
    {
        using var tmp = new Document();
        Page tp = tmp.NewPage(width: dest.Width, height: dest.Height);
        tp.InsertImage(tp.Rect, pixmap: pix);
        page.ShowPdfPage(dest, tmp, 0);
    }

    sealed class ClaudeResponse
    {
        public List<ClaudeBlock> Content { get; } = new();
    }

    sealed class ClaudeBlock
    {
        public string Type { get; set; } = "";
        public string Text { get; set; } = "";
        public List<ClaudeCitation> Citations { get; } = new();
    }

    sealed class ClaudeCitation
    {
        public string Type { get; set; } = "";
        public string CitedText { get; set; } = "";
        public int DocumentIndex { get; set; }
        public int StartPageNumber { get; set; }
        public int EndPageNumber { get; set; }
    }

    sealed class Located
    {
        public string Claim { get; set; } = "";
        public string CitedText { get; set; } = "";
        public int Doc { get; set; }
        public int? Page { get; set; }
        public List<Quad> Quads { get; set; } = new();
    }
}
