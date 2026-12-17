using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using MuPDF.NET;
using MuPDF.NET.Cookbook.Common;

namespace MuPDF.NET.Cookbook.CiteClaudeAnswers;

internal static class Program
{
    const string Recipe = "cite-claude-answers";

    static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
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
            using var doc = Document.Open("acme_annual_report.pdf");
            RunLocalQuotes(doc[0]);
            RunCannedClaude(doc);
            using Pixmap pix = doc[0].GetPixmap(dpi: 100);
            pix.Save("acme_highlighted.png");
        }
        finally
        {
            Directory.SetCurrentDirectory(cwd);
        }

        File.Copy(RecipePaths.OutputFile(Recipe, "acme_highlighted.png"),
            RecipePaths.RecipeFile(Recipe, "acme_highlighted.png"), true);
        Console.WriteLine($"Saved: {RecipePaths.OutputFile(Recipe, "acme_annual_report.pdf")}");
        Console.WriteLine($"Saved: {RecipePaths.OutputFile(Recipe, "acme_highlighted.pdf")}");
        Console.WriteLine($"Saved: {RecipePaths.OutputFile(Recipe, "acme_highlighted.png")}");
    }

    static void MakeSample()
    {
        using var doc = new Document();
        string p1 = "Acme Corporation Annual Report 2025\n\n"
            + "Financial highlights. Net revenue increased 12% to $4.1 billion, driven by growth in the enterprise software segment. Operating margin improved to 18.4%, compared with 16.9% in the prior year. The company returned $350 million to shareholders through dividends and share repurchases.\n\n"
            + "Outlook. Management expects revenue growth of 8% to 10% in fiscal 2026, with continued invest-\nment in cloud infrastructure and data centers in Europe and Asia. Capital expenditure is expected to reach $600 million.";
        string p2 = "Risk factors. The company depends on a small number of large customers. In fiscal 2025, the three largest customers accounted for 31% of net revenue. The loss of any of these customers could materially affect results.\n\n"
            + "Supply chain disruptions in 2024 delayed shipments of hardware appliances by up to six weeks. These delays did not recur in 2025.";
        foreach (string txt in new[] { p1, p2 })
        {
            Page page = doc.NewPage();
            SampleDocuments.EnsureFonts(page);
            page.InsertTextbox(new Rect(72, 72, 400, 760), txt, fontSize: 11, fontName: "helv");
        }
        doc.Save("acme_annual_report.pdf");
    }

    static List<LocateHit> Locate(Page page, string citedText, int maxEdits = 0)
    {
        string text = string.Join(" ", citedText.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (string.IsNullOrEmpty(text))
            return new List<LocateHit>();
        List<Quad> quads = page.SearchFor(text, maxHits: 32);
        if (quads.Count > 0)
            return new List<LocateHit> { new LocateHit { Status = "exact", Quads = quads } };
        // PyMuPDF SearchFor matches across line breaks; MuPDF.NET may not.
        // Word-by-word is the same fallback as the rest of this series.
        List<Quad> byWords = LocateByWords(page, text);
        if (byWords.Count > 0)
            return new List<LocateHit> { new LocateHit { Status = "exact", Quads = byWords } };
        return maxEdits > 0 ? LocateFuzzy(page, citedText, maxEdits) : new List<LocateHit>();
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

    static List<LocateHit> LocateFuzzy(Page page, string text, int maxEdits)
    {
        string folded = string.Join(" ", text.ToLowerInvariant().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        int length = folded.Length;
        int hyphenJoins = 0;
        for (int i = 1; i < text.Length - 2; i++)
        {
            if (text[i] == '-' && text[i + 1] == '\n'
                && char.IsLetter(text[i - 1]) && char.IsLetter(text[i + 2]))
                hyphenJoins++;
        }
        length -= 2 * hyphenJoins;
        int budget = Math.Min(maxEdits, length - 1);
        if (budget < 0)
            return new List<LocateHit>();
        var hits = new List<LocateHit>();
        foreach (FuzzySearchHit match in page.SearchForFuzzy(text, maxEdits: budget))
        {
            hits.Add(new LocateHit
            {
                Status = "fuzzy",
                Quads = match.Quads ?? new List<Quad>(),
                Text = match.Text,
                Distance = match.Distance,
            });
        }
        return hits;
    }

    static void RunLocalQuotes(Page page)
    {
        string[] quotes =
        {
            "Net revenue increased 12% to $4.1 billion",
            "Net revenue increasd 12% to $4.1 billion",
            "Operating margin improved to 18.9%",
            "The company acquired a solar energy business.",
        };
        foreach (string quote in quotes)
        {
            List<LocateHit> matches = Locate(page, quote, maxEdits: 2);
            Console.WriteLine($"{PyRepr(quote)}: {(matches.Count > 0 ? matches[0].Status : "not_found")}");
            foreach (LocateHit match in matches)
            {
                if (match.Status == "fuzzy")
                    Console.WriteLine($"  REVIEW: distance {match.Distance}, matched {PyRepr(match.Text ?? "")}");
            }
        }
    }

    static List<LocateHit> GroundCitations(ClaudeResponse response, List<Document> docs, int maxEdits = 2)
    {
        var results = new List<LocateHit>();
        foreach (ClaudeBlock block in response.Content)
        {
            if (block.Type != "text" || block.Citations == null)
                continue;
            foreach (ClaudeCitation cit in block.Citations)
            {
                if (cit.Type != "page_location")
                    continue;
                Document doc = docs[cit.DocumentIndex];
                var hits = new List<LocateHit>();
                foreach (int budget in new[] { 0, maxEdits })
                {
                    for (int pno = cit.StartPageNumber - 1; pno < cit.EndPageNumber - 1; pno++)
                    {
                        foreach (LocateHit match in Locate(doc[pno], cit.CitedText, budget))
                        {
                            hits.Add(new LocateHit
                            {
                                Status = match.Status,
                                Quads = match.Quads,
                                Text = match.Text,
                                Distance = match.Distance,
                                Page = pno,
                            });
                        }
                    }
                    if (hits.Count > 0 || maxEdits == 0)
                        break;
                }
                if (hits.Count == 0)
                    hits.Add(new LocateHit { Page = null, Status = "not_found", Quads = new List<Quad>() });
                foreach (LocateHit hit in hits)
                {
                    hit.Claim = block.Text;
                    hit.CitedText = cit.CitedText;
                    hit.Doc = cit.DocumentIndex;
                    results.Add(hit);
                }
            }
        }
        return results;
    }

    static void Highlight(List<Document> docs, List<LocateHit> results)
    {
        foreach (LocateHit r in results)
        {
            if (r.Quads == null || r.Quads.Count == 0 || r.Page == null)
                continue;
            Page page = docs[r.Doc][r.Page.Value];
            Annot annot = page.AddHighlightAnnot(r.Quads);
            string note = r.Claim ?? "";
            if (r.Status == "fuzzy")
            {
                annot.SetColors(stroke: new float[] { 1f, 0.6f, 0f });
                note = $"REVIEW CANDIDATE (edit distance {r.Distance})\n"
                    + $"Quoted: {r.CitedText}\nMatched: {r.Text}\n"
                    + $"Claim: {r.Claim}";
            }
            annot.SetInfo(content: note);
            annot.Update();
        }
    }

    static List<JsonHit> ToJson(List<LocateHit> results)
    {
        var outList = new List<JsonHit>();
        foreach (LocateHit r in results)
        {
            var item = new JsonHit
            {
                Claim = r.Claim,
                CitedText = r.CitedText,
                Found = r.Quads != null && r.Quads.Count > 0,
                Status = r.Status,
                NeedsReview = r.Status != "exact",
            };
            if (r.Status == "fuzzy")
            {
                item.MatchedText = r.Text;
                item.Distance = r.Distance;
            }
            if (r.Quads != null && r.Quads.Count > 0)
            {
                Rect box = UnionQuads(r.Quads);
                item.PageNumber = r.Page + 1;
                item.Rect = new[]
                {
                    Math.Round(box.X0, 1),
                    Math.Round(box.Y0, 1),
                    Math.Round(box.X1, 1),
                    Math.Round(box.Y1, 1),
                };
            }
            outList.Add(item);
        }
        return outList;
    }

    static Rect UnionQuads(List<Quad> quads)
    {
        Rect box = quads[0].Rect;
        for (int i = 1; i < quads.Count; i++)
            box = box | quads[i].Rect;
        return box;
    }

    static void RunCannedClaude(Document doc)
    {
        ClaudeResponse response = JsonSerializer.Deserialize<ClaudeResponse>(CannedClaudeJson, JsonOpts)!;
        var docs = new List<Document> { doc };
        List<LocateHit> results = GroundCitations(response, docs);
        Highlight(docs, results);
        doc.Save("acme_highlighted.pdf");

        foreach (LocateHit r in results)
        {
            string location = r.Quads != null && r.Quads.Count > 0 ? $"page {r.Page + 1}" : "no location";
            string cited = r.CitedText ?? "";
            if (cited.Length > 60)
                cited = cited[..60];
            Console.WriteLine($"{r.Status,-9} {location,-12} {cited}");
            if (r.Status == "fuzzy")
                Console.WriteLine($"  REVIEW: distance {r.Distance}, matched {PyRepr(r.Text ?? "")}");
        }
        Console.WriteLine(JsonSerializer.Serialize(ToJson(results), JsonOpts));
    }

    static string PyRepr(string s)
    {
        string inner = s.Replace("\\", "\\\\").Replace("'", "\\'").Replace("\n", "\\n").Replace("\r", "\\r");
        return "'" + inner + "'";
    }

    // Simulated Claude Citations API payload. 1-based start_page_number, exclusive end_page_number.
    // A live Anthropic key is not required.
    const string CannedClaudeJson = """
        {
          "content": [
            {
              "type": "text",
              "text": "Acme's net revenue increased 12% to $4.1 billion and operating margin improved to 18.4%. Customer concentration is a reported risk: the three largest customers accounted for 31% of net revenue.",
              "citations": [
                {
                  "type": "page_location",
                  "document_index": 0,
                  "start_page_number": 1,
                  "end_page_number": 2,
                  "cited_text": "Net revenue increased 12% to $4.1 billion"
                },
                {
                  "type": "page_location",
                  "document_index": 0,
                  "start_page_number": 1,
                  "end_page_number": 2,
                  "cited_text": "Operating margin improved to 18.4%"
                },
                {
                  "type": "page_location",
                  "document_index": 0,
                  "start_page_number": 2,
                  "end_page_number": 3,
                  "cited_text": "the three largest customers accounted for 31% of net revenue"
                }
              ]
            }
          ]
        }
        """;

    sealed class LocateHit
    {
        public string Status { get; set; } = "";
        public List<Quad> Quads { get; set; } = new();
        public string? Text { get; set; }
        public int? Distance { get; set; }
        public int? Page { get; set; }
        public string? Claim { get; set; }
        public string? CitedText { get; set; }
        public int Doc { get; set; }
    }

    sealed class JsonHit
    {
        public string? Claim { get; set; }
        public string? CitedText { get; set; }
        public bool Found { get; set; }
        public string Status { get; set; } = "";
        public bool NeedsReview { get; set; }
        public string? MatchedText { get; set; }
        public int? Distance { get; set; }
        public int? PageNumber { get; set; }
        public double[]? Rect { get; set; }
    }

    sealed class ClaudeResponse
    {
        public List<ClaudeBlock> Content { get; set; } = new();
    }

    sealed class ClaudeBlock
    {
        public string Type { get; set; } = "";
        public string Text { get; set; } = "";
        public List<ClaudeCitation>? Citations { get; set; }
    }

    sealed class ClaudeCitation
    {
        public string Type { get; set; } = "";
        public int DocumentIndex { get; set; }
        public int StartPageNumber { get; set; }
        public int EndPageNumber { get; set; }
        public string CitedText { get; set; } = "";
    }
}
