using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using MuPDF.NET;
using MuPDF.NET.Cookbook.Common;

namespace MuPDF.NET.Cookbook.CatchHallucinatedCitations;

internal static class Program
{
    const string Recipe = "catch-hallucinated-citations";
    static readonly string[] Statuses = { "verified", "wrong page", "close match", "not found", "missing document" };

    static void Main()
    {
        Console.OutputEncoding = new UTF8Encoding(false);
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        string outDir = RecipePaths.OutputDir(Recipe);
        string cwd = Directory.GetCurrentDirectory();
        Directory.SetCurrentDirectory(outDir);
        try
        {
            MakeSamples();
            WriteAnswers("answers.json");

            foreach (Citation c in FromClaude(CannedClaudeContent(), new List<string> { "acme_report.pdf" }))
                Console.WriteLine($"{c.Doc} p{c.Page} {c.Quote}");

            using (var report = Document.Open("acme_report.pdf"))
            {
                string quote = "Management expects revenue growth of 8% to 12% in fiscal 2026";
                var (ratio, page, passage) = ClosestPassage(report, quote);
                Console.WriteLine($"{ratio.ToString("0.00", CultureInfo.InvariantCulture)} page {page}");
                foreach (string d in Differences(quote, passage))
                    Console.WriteLine(d);
            }

            var jsonOpts = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
            List<Answer> answers = JsonSerializer.Deserialize<List<Answer>>(File.ReadAllText("answers.json"), jsonOpts)!;
            var names = answers.SelectMany(a => a.Citations.Select(c => c.Doc)).ToHashSet();
            var docs = names.Where(File.Exists).ToDictionary(n => n, n => Document.Open(n));
            try
            {
                List<Row> rows = answers
                    .SelectMany(a => a.Citations.Select(c => CheckCitation(docs, c, a.Id)))
                    .ToList();
                foreach (Row r in rows)
                    Console.WriteLine(FormatRow(r));

                Dictionary<string, object> summary = Summarize(rows);
                Console.WriteLine(JsonSerializer.Serialize(summary, new JsonSerializerOptions { WriteIndented = true }));

                WriteCsv(rows, "citation_check.csv");
                WriteReport(rows, summary, "citation_check.pdf");

                using (var report = Document.Open("citation_check.pdf"))
                {
                    using Pixmap pix = report[0].GetPixmap(dpi: 90);
                    pix.Save("citation_check.png");
                }

                double rate = Convert.ToDouble(summary["unsupported_rate"], CultureInfo.InvariantCulture);
                if (rate > 0.02)
                    Console.WriteLine($"{(rate * 100).ToString("0", CultureInfo.InvariantCulture)}% of citations were not found in their sources");
            }
            finally
            {
                foreach (Document d in docs.Values)
                    d.Dispose();
            }
        }
        finally
        {
            Directory.SetCurrentDirectory(cwd);
        }

        File.Copy(RecipePaths.OutputFile(Recipe, "citation_check.png"),
            RecipePaths.RecipeFile(Recipe, "citation_check.png"), true);
        Console.WriteLine($"Saved: {RecipePaths.OutputFile(Recipe, "citation_check.pdf")}");
        Console.WriteLine($"Saved: {RecipePaths.OutputFile(Recipe, "citation_check.csv")}");
        Console.WriteLine($"Saved: {RecipePaths.OutputFile(Recipe, "citation_check.png")}");
    }

    static string FormatRow(Row r)
    {
        string sim = r.Similarity is double s ? s.ToString(CultureInfo.InvariantCulture) : "";
        string diff = r.Differences is { Count: > 0 }
            ? "[" + string.Join(", ", r.Differences.Select(d => $"'{d}'")) + "]"
            : "";
        return $"{r.Id,-3} {r.Doc,-16} p{r.Page,-3} {r.Status,-16} {sim} {diff}".TrimEnd();
    }

    static void MakeSamples()
    {
        using (var doc = new Document())
        {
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

        using (var doc = new Document())
        {
            Page p = doc.NewPage();
            SampleDocuments.EnsureFonts(p);
            const string B = "hebo", R = "helv";
            p.InsertText(new Point(72, 80), "Northwind Cloud Services Ltd.", fontSize: 16, fontName: B);
            p.InsertText(new Point(72, 98), "12 Harbour Street, London EC2A 4BX, United Kingdom", fontSize: 9, fontName: R);
            p.InsertText(new Point(400, 80), "INVOICE", fontSize: 20, fontName: B);
            var labels = new (string L, string V)[]
            {
                ("Invoice number:", "INV-2026-0417"),
                ("Invoice date:", "October 15, 2026"),
                ("Due date:", "November 14, 2026"),
                ("PO number:", "PO-88213"),
            };
            float y = 120;
            foreach (var (l, v) in labels)
            {
                p.InsertText(new Point(360, y), l, fontSize: 10, fontName: B);
                p.InsertText(new Point(450, y), v, fontSize: 10, fontName: R);
                y += 16;
            }
            p.InsertText(new Point(72, 140), "Bill to:", fontSize: 10, fontName: B);
            p.InsertText(new Point(72, 156), "Acme Corporation", fontSize: 10, fontName: R);
            p.InsertText(new Point(72, 170), "500 Market Street, San Francisco, CA 94105", fontSize: 10, fontName: R);
            string[][] rows =
            {
                new[] { "Description", "Qty", "Unit price", "Amount" },
                new[] { "Cloud hosting, October 2026", "1", "8,400.00", "8,400.00" },
                new[] { "Managed database service", "3", "1,250.00", "3,750.00" },
                new[] { "Premium support plan", "1", "1,200.00", "1,200.00" },
            };
            float[] x = { 72, 312, 362, 442, 522 };
            float y0 = 210, h = 20;
            float[] grey = { 0.6f, 0.6f, 0.6f };
            for (int i = 0; i < rows.Length; i++)
            {
                for (int j = 0; j < rows[i].Length; j++)
                {
                    var rect = new Rect(x[j], y0 + i * h, x[j + 1], y0 + (i + 1) * h);
                    p.DrawRect(rect, color: grey, width: 0.5f);
                    string font = i == 0 ? B : R;
                    float w = Utils.GetTextLength(rows[i][j], font, 9);
                    float xpos = j == 0 ? rect.X0 + 4 : rect.X1 - 4 - w;
                    p.InsertText(new Point(xpos, rect.Y1 - 6), rows[i][j], fontSize: 9, fontName: font);
                }
            }
            var tot = new (string L, string V)[]
            {
                ("Subtotal", "13,350.00"),
                ("VAT (20%)", "2,670.00"),
                ("Total due (GBP)", "16,020.00"),
            };
            y = 310;
            foreach (var (l, v) in tot)
            {
                string font = l.StartsWith("Total", StringComparison.Ordinal) ? B : R;
                p.InsertText(new Point(362, y), l, fontSize: 10, fontName: font);
                float w = Utils.GetTextLength(v, font, 10);
                p.InsertText(new Point(518 - w, y), v, fontSize: 10, fontName: font);
                y += 18;
            }
            p.InsertText(new Point(72, 400), "Payment terms: 30 days. Bank: Barclays, sort code 20-00-00, account 43210987.", fontSize: 9, fontName: R);
            doc.Save("invoice.pdf");
        }
    }

    static void WriteAnswers(string path)
    {
        File.WriteAllText(path, AnswersJson, new UTF8Encoding(false));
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

    static List<ClaudeBlock> CannedClaudeContent() =>
        new()
        {
            new ClaudeBlock
            {
                Type = "text",
                Citations = new List<ClaudeCitation>
                {
                    new()
                    {
                        Type = "page_location",
                        DocumentIndex = 0,
                        StartPageNumber = 1,
                        CitedText = "Net revenue increased 12% to $4.1 billion",
                    },
                    new()
                    {
                        Type = "page_location",
                        DocumentIndex = 0,
                        StartPageNumber = 1,
                        CitedText = "Operating margin improved to 18.4%",
                    },
                },
            },
        };

    // Claude page_location citations as {doc, page, quote}; names lists the PDFs in the order sent.
    static List<Citation> FromClaude(List<ClaudeBlock> content, List<string> names)
    {
        var list = new List<Citation>();
        foreach (ClaudeBlock b in content)
        {
            if (b.Type != "text" || b.Citations == null)
                continue;
            foreach (ClaudeCitation c in b.Citations)
            {
                if (c.Type != "page_location")
                    continue;
                list.Add(new Citation
                {
                    Doc = names[c.DocumentIndex],
                    Page = c.StartPageNumber,
                    Quote = c.CitedText,
                });
            }
        }
        return list;
    }

    // Classify one citation: verified, wrong page, close match, not found, or missing document.
    static Row CheckCitation(Dictionary<string, Document> docs, Citation cit, string id, double close = 0.7)
    {
        var row = new Row { Id = id, Doc = cit.Doc, Page = cit.Page, Quote = cit.Quote };
        if (!docs.TryGetValue(cit.Doc, out Document? doc))
        {
            row.Status = "missing document";
            return row;
        }
        Page? cited = (1 <= cit.Page && cit.Page <= doc.PageCount) ? doc[cit.Page - 1] : null;
        if (cited != null && Locate(cited, cit.Quote).Count > 0)
        {
            row.Status = "verified";
            row.FoundPage = cit.Page;
            return row;
        }
        for (int i = 0; i < doc.PageCount; i++)
        {
            Page page = doc[i];
            if (cited != null && page.Number == cited.Number)
                continue;
            if (Locate(page, cit.Quote).Count > 0)
            {
                row.Status = "wrong page";
                row.FoundPage = page.Number + 1;
                return row;
            }
        }
        var (ratio, pno, passage) = ClosestPassage(doc, cit.Quote);
        row.Similarity = Math.Round(ratio, 2);
        row.Closest = passage;
        row.ClosestPage = pno;
        if (ratio >= close)
        {
            row.Status = "close match";
            row.Differences = Differences(cit.Quote, passage);
            return row;
        }
        row.Status = "not found";
        return row;
    }

    static List<string> Words(string text) =>
        text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .Select(NormWord).Where(w => w.Length > 0).ToList();

    static (double Ratio, int? Page, string Text) ClosestPassage(Document doc, string quote)
    {
        List<string> target = Words(quote);
        double bestRatio = 0;
        int? bestPage = null;
        string bestText = "";
        int n = target.Count;
        for (int p = 0; p < doc.PageCount; p++)
        {
            Page page = doc[p];
            var pageWords = page.GetTextWords(flags: Constants.TextFlagsText | Constants.TEXT_DEHYPHENATE);
            List<string> tokens = pageWords.Select(w => w.word).ToList();
            int last = Math.Max(1, tokens.Count - n + 1);
            for (int i = 0; i < last; i++)
            {
                var window = tokens.Skip(i).Take(n).ToList();
                double ratio = SeqMatcher.Ratio(target, Words(string.Join(" ", window)));
                if (ratio > bestRatio)
                {
                    bestRatio = ratio;
                    bestPage = page.Number + 1;
                    bestText = string.Join(" ", window);
                }
            }
        }
        return (bestRatio, bestPage, bestText);
    }

    static List<string> Differences(string quote, string passage)
    {
        List<string> a = Words(quote), b = Words(passage);
        if (a.OrderBy(x => x).SequenceEqual(b.OrderBy(x => x)))
            return new List<string> { "same words, different order" };
        var outList = new List<string>();
        foreach (var (op, i1, i2, j1, j2) in SeqMatcher.Opcodes(a, b))
        {
            if (op == "equal")
                continue;
            string left = string.Join(" ", a.Skip(i1).Take(i2 - i1));
            string right = string.Join(" ", b.Skip(j1).Take(j2 - j1));
            outList.Add($"{(left.Length == 0 ? "(nothing)" : left)} -> {(right.Length == 0 ? "(nothing)" : right)}");
        }
        return outList;
    }

    static Dictionary<string, object> Summarize(List<Row> rows)
    {
        var counts = Statuses.ToDictionary(s => s, s => rows.Count(r => r.Status == s));
        int unsupported = counts["close match"] + counts["not found"] + counts["missing document"];
        return new Dictionary<string, object>
        {
            ["citations"] = rows.Count,
            ["verified"] = counts["verified"],
            ["wrong page"] = counts["wrong page"],
            ["close match"] = counts["close match"],
            ["not found"] = counts["not found"],
            ["missing document"] = counts["missing document"],
            ["unsupported_rate"] = rows.Count == 0 ? 0.0 : Math.Round(unsupported / (double)rows.Count, 3),
        };
    }

    static void WriteCsv(List<Row> rows, string path)
    {
        using var f = new StreamWriter(path, false, new UTF8Encoding(false));
        f.WriteLine("id,doc,page,quote,status,found_page,similarity,closest_page,closest,differences");
        foreach (Row r in rows)
        {
            string[] cells =
            {
                r.Id, r.Doc, r.Page.ToString(CultureInfo.InvariantCulture), r.Quote, r.Status,
                r.FoundPage?.ToString(CultureInfo.InvariantCulture) ?? "",
                r.Similarity?.ToString(CultureInfo.InvariantCulture) ?? "",
                r.ClosestPage?.ToString(CultureInfo.InvariantCulture) ?? "",
                r.Closest ?? "",
                r.Differences is null ? "" : string.Join("; ", r.Differences),
            };
            f.WriteLine(string.Join(",", cells.Select(Csv)));
        }
    }

    static string Csv(string s)
    {
        if (s.Contains(',') || s.Contains('"') || s.Contains('\n'))
            return "\"" + s.Replace("\"", "\"\"") + "\"";
        return s;
    }

    static readonly Dictionary<string, string> Colors = new()
    {
        ["verified"] = "#1a7f37",
        ["wrong page"] = "#9a6700",
        ["close match"] = "#bc4c00",
        ["not found"] = "#cf222e",
        ["missing document"] = "#cf222e",
    };

    static void WriteReport(List<Row> rows, Dictionary<string, object> summary, string path, string title = "Citation check")
    {
        int citations = Convert.ToInt32(summary["citations"], CultureInfo.InvariantCulture);
        int verified = Convert.ToInt32(summary["verified"], CultureInfo.InvariantCulture);
        int wrongPage = Convert.ToInt32(summary["wrong page"], CultureInfo.InvariantCulture);
        double rate = Convert.ToDouble(summary["unsupported_rate"], CultureInfo.InvariantCulture);
        int unsupported = citations - verified - wrongPage;
        var html = new StringBuilder();
        html.Append($"<h2>{HtmlEscape(title)}</h2>");
        html.Append($"<p>{citations} citations checked. ");
        html.Append($"<b>{unsupported} ({(rate * 100).ToString("0", CultureInfo.InvariantCulture)}%) were not found in the cited documents.</b></p>");
        html.Append("<p>" + string.Join(", ", Statuses.Select(s => $"{s}: {summary[s]}")) + "</p>");
        html.Append("<table><tr><th>ID</th><th>Cited</th><th>Quote</th><th>Result</th></tr>");
        foreach (Row r in rows)
        {
            string detail = r.Status switch
            {
                "wrong page" => $"found on page {r.FoundPage}",
                "close match" => $"closest text, page {r.ClosestPage}: &quot;{HtmlEscape(r.Closest ?? "")}&quot; ({HtmlEscape(string.Join("; ", r.Differences ?? new List<string>()))})",
                "not found" => $"best match only {(r.Similarity!.Value * 100).ToString("0", CultureInfo.InvariantCulture)}% similar",
                _ => "",
            };
            html.Append($"<tr><td>{HtmlEscape(r.Id)}</td><td>{HtmlEscape(r.Doc)}, p. {r.Page}</td>");
            html.Append($"<td>{HtmlEscape(r.Quote)}</td>");
            html.Append($"<td><b style='color:{Colors[r.Status]}'>{r.Status}</b> {detail}</td></tr>");
        }
        html.Append("</table>");
        const string css = "* {font-family: sans-serif; font-size: 9pt;} h2 {font-size: 14pt;}"
            + "table {border-collapse: collapse;} th, td {border: 0.5px solid #999; padding: 3px; vertical-align: top;}"
            + "th {background-color: #eee;}";
        using var story = new Story(html.ToString(), userCss: css);
        using var writer = new DocumentWriter(path);
        Rect mediabox = Utils.PaperRect("A4");
        Rect where = mediabox + new Rect(36, 36, -36, -36);
        bool more = true;
        while (more)
        {
            DeviceWrapper device = writer.BeginPage(mediabox);
            (more, _) = story.Place(where);
            story.Draw(device);
            writer.EndPage();
        }
    }

    static string HtmlEscape(string s) =>
        s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");

    // Sample JSON matches the PyMuPDF notebook. The last answer cites a file that is never provided.
    const string AnswersJson = """
        [
          {
            "id": "q1",
            "question": "How did Acme perform in 2025?",
            "answer": "Revenue grew 12% to $4.1 billion and operating margin rose to 18.4%.",
            "citations": [
              { "doc": "acme_report.pdf", "page": 1, "quote": "Net revenue increased 12% to $4.1 billion" },
              { "doc": "acme_report.pdf", "page": 1, "quote": "Operating margin improved to 18.4%" }
            ]
          },
          {
            "id": "q2",
            "question": "What does Acme expect for 2026?",
            "answer": "Acme expects 8% to 12% growth, capital expenditure of $600 million and a new data center in South America.",
            "citations": [
              { "doc": "acme_report.pdf", "page": 1, "quote": "Management expects revenue growth of 8% to 12% in fiscal 2026" },
              { "doc": "acme_report.pdf", "page": 1, "quote": "Capital expenditure is expected to reach $600 million" },
              { "doc": "acme_report.pdf", "page": 1, "quote": "The company plans to open a data center in South America in 2026" }
            ]
          },
          {
            "id": "q3",
            "question": "What are the main risks?",
            "answer": "Customer concentration: the three largest customers make up 31% of revenue. Supply chain delays in 2024 have been resolved.",
            "citations": [
              { "doc": "acme_report.pdf", "page": 1, "quote": "the three largest customers accounted for 31% of net revenue" },
              { "doc": "acme_report.pdf", "page": 2, "quote": "Supply chain disruptions in 2024 delayed shipments of hardware appliances by up to six weeks" },
              { "doc": "acme_report.pdf", "page": 2, "quote": "Inventory returned to normal levels by the second quarter" }
            ]
          },
          {
            "id": "q4",
            "question": "What does Acme owe Northwind?",
            "answer": "GBP 16,020.00, due on November 14, 2026, with 45-day payment terms.",
            "citations": [
              { "doc": "invoice.pdf", "page": 1, "quote": "Total due (GBP) 16,020.00" },
              { "doc": "invoice.pdf", "page": 1, "quote": "Due date: November 14, 2026" },
              { "doc": "invoice.pdf", "page": 1, "quote": "Payment terms: 45 days" }
            ]
          },
          {
            "id": "q5",
            "question": "Who audits Acme?",
            "answer": "Acme is audited by Baker & Lowe LLP.",
            "citations": [
              { "doc": "acme_10k.pdf", "page": 54, "quote": "Baker & Lowe LLP has served as the company's auditor since 2011" }
            ]
          }
        ]
        """;

    sealed class Answer
    {
        public string Id { get; set; } = "";
        public string Question { get; set; } = "";
        [System.Text.Json.Serialization.JsonPropertyName("answer")]
        public string AnswerText { get; set; } = "";
        public List<Citation> Citations { get; set; } = new();
    }

    sealed class Citation
    {
        public string Doc { get; set; } = "";
        public int Page { get; set; }
        public string Quote { get; set; } = "";
    }

    sealed class Row
    {
        public string Id { get; set; } = "";
        public string Doc { get; set; } = "";
        public int Page { get; set; }
        public string Quote { get; set; } = "";
        public string Status { get; set; } = "";
        public int? FoundPage { get; set; }
        public double? Similarity { get; set; }
        public int? ClosestPage { get; set; }
        public string? Closest { get; set; }
        public List<string>? Differences { get; set; }
    }

    sealed class ClaudeBlock
    {
        public string Type { get; set; } = "";
        public List<ClaudeCitation>? Citations { get; set; }
    }

    sealed class ClaudeCitation
    {
        public string Type { get; set; } = "";
        public int DocumentIndex { get; set; }
        public int StartPageNumber { get; set; }
        public string CitedText { get; set; } = "";
    }

    static class SeqMatcher
    {
        public static double Ratio(IList<string> a, IList<string> b)
        {
            if (a.Count + b.Count == 0)
                return 1;
            int matches = 0;
            foreach (var (i, j, n) in MatchingBlocks(a, b))
                matches += n;
            return 2.0 * matches / (a.Count + b.Count);
        }

        public static List<(string Op, int I1, int I2, int J1, int J2)> Opcodes(IList<string> a, IList<string> b)
        {
            var ops = new List<(string, int, int, int, int)>();
            int qi = 0, qj = 0;
            foreach (var (i, j, n) in MatchingBlocks(a, b))
            {
                if (qi < i || qj < j)
                {
                    string op = qi < i && qj < j ? "replace" : qi < i ? "delete" : "insert";
                    ops.Add((op, qi, i, qj, j));
                }
                if (n > 0)
                    ops.Add(("equal", i, i + n, j, j + n));
                qi = i + n;
                qj = j + n;
            }
            return ops;
        }

        static List<(int I, int J, int N)> MatchingBlocks(IList<string> a, IList<string> b)
        {
            var blocks = new List<(int, int, int)>();
            void Recurse(int alo, int ahi, int blo, int bhi)
            {
                var (i, j, n) = FindLongestMatch(a, b, alo, ahi, blo, bhi);
                if (n == 0)
                    return;
                if (alo < i && blo < j)
                    Recurse(alo, i, blo, j);
                blocks.Add((i, j, n));
                if (i + n < ahi && j + n < bhi)
                    Recurse(i + n, ahi, j + n, bhi);
            }
            Recurse(0, a.Count, 0, b.Count);
            blocks.Add((a.Count, b.Count, 0));
            return blocks;
        }

        static (int I, int J, int N) FindLongestMatch(IList<string> a, IList<string> b, int alo, int ahi, int blo, int bhi)
        {
            int bestI = alo, bestJ = blo, bestN = 0;
            var j2len = new Dictionary<int, int>();
            for (int i = alo; i < ahi; i++)
            {
                var newJ2len = new Dictionary<int, int>();
                for (int j = blo; j < bhi; j++)
                {
                    if (!Equals(a[i], b[j]))
                        continue;
                    int k = j2len.GetValueOrDefault(j - 1) + 1;
                    newJ2len[j] = k;
                    if (k > bestN)
                    {
                        bestI = i - k + 1;
                        bestJ = j - k + 1;
                        bestN = k;
                    }
                }
                j2len = newJ2len;
            }
            return (bestI, bestJ, bestN);
        }
    }
}
