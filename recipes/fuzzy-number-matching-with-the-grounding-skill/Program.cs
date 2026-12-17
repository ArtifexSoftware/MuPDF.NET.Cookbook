using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using MuPDF.NET;
using MuPDF.NET.Cookbook.Common;

namespace MuPDF.NET.Cookbook.FuzzyNumberMatchingWithTheGroundingSkill;

internal static class Program
{
    const string Recipe = "fuzzy-number-matching-with-the-grounding-skill";

    static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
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
            using var doc = Document.Open("northwind_agreement.pdf");
            Page page = doc[0];

            string quote = "Refunds are issued within 14 days";
            List<Quad> exact = Locate(page, quote);
            Console.WriteLine(exact.Count == 0 ? "[]" : exact.Count.ToString(CultureInfo.InvariantCulture));

            List<Quad> quads = Locate(page, quote, fuzzy: true);
            Console.WriteLine($"{quads.Count} quads");
            Console.WriteLine(JsonSerializer.Serialize(
                ToJson(new List<GroundResult>
                {
                    new() { Claim = null, CitedText = quote, Doc = 0, Page = 0, Quads = quads },
                })[0], JsonOpts));

            string[] quotes =
            {
                "runs for 24 months from the effective date", // twenty-four
                "periods of 12 months unless either party gives 90 days' written notice",
                "The annual fee is 250,000 dollars, rising by 3% each year", // two hundred and fifty thousand, three per cent
                "The annual fee is 250 thousand dollars", // digits followed by a scale word
                "maintain availability of 99 percent", // ninety-nine per cent
                "Support is provided in 3 8-hour shifts, 5 days a week", // eight-hour, kept apart from three
                "Records are retained for 7 years after termination",
            };
            Console.WriteLine($"{"quote",-72} default  fuzzy");
            foreach (string q in quotes)
            {
                bool def = Locate(page, q).Count > 0;
                bool fuzz = Locate(page, q, fuzzy: true).Count > 0;
                Console.WriteLine($"{q,-72} {PyBool(def),-8} {PyBool(fuzz)}");
            }

            string[] wrong =
            {
                "Refunds are issued within 30 days", // the page says fourteen
                "maintain availability of 99.9%", // the page says ninety-nine per cent
                "Support is provided in 38-hour shifts", // three eight-hour shifts is 3 and 8, not 38
                "renews for further periods of 24 months", // the page says twelve
            };
            foreach (string q in wrong)
                Console.WriteLine($"{q,-48} fuzzy={PyBool(Locate(page, q, fuzzy: true).Count > 0)}");

            var result = new GroundResult
            {
                Claim = "Refunds take 14 days.",
                CitedText = quote,
                Doc = 0,
                Page = 0,
                Quads = quads,
            };
            using (Pixmap pix = Snippet(new List<Document> { doc }, result))
                pix.Save("refunds.png");

            List<Quad> cliQuads = Locate(page, "within 14 days", fuzzy: true);
            Console.WriteLine(JsonSerializer.Serialize(
                ToJson(new List<GroundResult>
                {
                    new() { Claim = null, CitedText = "within 14 days", Doc = 0, Page = cliQuads.Count > 0 ? 0 : null, Quads = cliQuads },
                })[0], JsonOpts));
        }
        finally
        {
            Directory.SetCurrentDirectory(cwd);
        }

        File.Copy(RecipePaths.OutputFile(Recipe, "refunds.png"),
            RecipePaths.RecipeFile(Recipe, "refunds.png"), true);
        Console.WriteLine($"Saved: {RecipePaths.OutputFile(Recipe, "northwind_agreement.pdf")}");
        Console.WriteLine($"Saved: {RecipePaths.OutputFile(Recipe, "refunds.png")}");
    }

    static void MakeSample()
    {
        const string text = """
            Northwind Services Agreement

            1. Term. This agreement runs for twenty-four months from the effective date and renews for further periods of twelve months unless either party gives ninety days' written notice.

            2. Fees. The annual fee is two hundred and fifty thousand dollars, rising by three per cent each year.

            3. Refunds. Refunds are issued within fourteen days of a valid request.

            4. Service levels. The provider will respond to critical incidents within four hours and maintain availability of ninety-nine per cent.

            5. Support. Support is provided in three eight-hour shifts, five days a week.

            6. Records. Records are retained for seven years after termination.
            """;
        using var doc = new Document();
        Page page = doc.NewPage();
        SampleDocuments.EnsureFonts(page);
        page.InsertTextbox(new Rect(72, 72, 523, 770), text, fontSize: 11, fontName: "helv");
        doc.Save("northwind_agreement.pdf");
    }

    static List<Quad> Locate(Page page, string citedText, bool fuzzy = false)
    {
        string text = string.Join(" ", citedText.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        List<Quad> quads = page.SearchFor(text, maxHits: 32);
        return quads.Count > 0 ? quads : LocateByWords(page, text, fuzzy);
    }

    static string NormWord(string word) =>
        Regex.Replace(word, @"[^\w%$.]", "").ToLowerInvariant().TrimEnd('.');

    static List<Quad> LocateByWords(Page page, string text, bool fuzzy = false)
    {
        List<string> target = Tokens(SplitWords(text).Select(w => ((string Word, Rect? Rect))(w, null)), fuzzy)
            .Select(t => t.Word).ToList();
        var words = page.GetTextWords(flags: Constants.TextFlagsText | Constants.TEXT_DEHYPHENATE);
        List<(string Word, List<Rect> Rects)> tokens = Tokens(
            words.Select(w => ((string Word, Rect? Rect))(w.word, new Rect(w.x0, w.y0, w.x1, w.y1))),
            fuzzy);
        int n = target.Count;
        if (n == 0)
            return new List<Quad>();
        for (int i = 0; i <= tokens.Count - n; i++)
        {
            bool ok = true;
            for (int k = 0; k < n; k++)
            {
                if (tokens[i + k].Word != target[k])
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
                foreach (Rect r in tokens[i + k].Rects)
                {
                    var key = (r.X0, r.Y0, r.X1, r.Y1);
                    if (seen.Add(key))
                        quads.Add(r.Quad);
                }
            }
            return quads;
        }
        return new List<Quad>();
    }

    static IEnumerable<string> SplitWords(string text) =>
        text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

    static readonly Dictionary<string, int> Units = "zero one two three four five six seven eight nine"
        .Split(' ').Select((w, i) => (Key: w, Value: i)).ToDictionary(x => x.Key, x => x.Value);
    static readonly Dictionary<string, int> Teens = "ten eleven twelve thirteen fourteen fifteen sixteen seventeen eighteen nineteen"
        .Split(' ').Select((w, i) => (Key: w, Value: i + 10)).ToDictionary(x => x.Key, x => x.Value);
    static readonly Dictionary<string, int> Tens = "twenty thirty forty fifty sixty seventy eighty ninety"
        .Split(' ').Select((w, i) => (Key: w, Value: (i + 2) * 10)).ToDictionary(x => x.Key, x => x.Value);
    static readonly Dictionary<string, long> Scales = new()
    {
        ["thousand"] = 1_000,
        ["million"] = 1_000_000,
        ["billion"] = 1_000_000_000,
        ["trillion"] = 1_000_000_000_000,
    };
    static readonly HashSet<string> NumberWords = new(
        Units.Keys.Concat(Teens.Keys).Concat(Tens.Keys).Concat(Scales.Keys).Append("hundred"));
    static readonly Regex Digits = new(@"^\$?\d+(\.\d+)?$", RegexOptions.CultureInvariant);
    static readonly char[] QuoteTail = { ')', '"', '\'', '\u201d', '\u2019' };

    static List<string> SplitCompound(string word)
    {
        foreach (string tens in Tens.Keys)
        {
            if (word.StartsWith(tens, StringComparison.Ordinal) && word.Length > tens.Length)
            {
                string rest = word[tens.Length..];
                if (Units.ContainsKey(rest) && rest != "zero")
                    return new List<string> { tens, rest };
            }
        }
        return new List<string> { word };
    }

    static List<(string Word, List<Rect> Rects)> Tokens(IEnumerable<(string Word, Rect? Rect)> words, bool fuzzy)
    {
        if (!fuzzy)
        {
            var plain = new List<(string Word, List<Rect> Rects)>();
            foreach (var (w, r) in words)
            {
                string t = NormWord(w);
                if (t.Length == 0)
                    continue;
                plain.Add((t, r != null ? new List<Rect> { r } : new List<Rect>()));
            }
            return plain;
        }

        var raw = new List<(string Word, List<Rect> Rects)>();
        foreach (var (text, rect) in words)
        {
            List<Rect> rects = rect != null ? new List<Rect> { rect } : new List<Rect>();
            string[] parts = text.Split('-').Select(NormWord).ToArray();
            List<string> pieces;
            if (parts.Length > 1 && parts.Any(p => NumberWords.Contains(p) || Digits.IsMatch(p)))
                pieces = parts.ToList();
            else
                pieces = new List<string> { NormWord(text) };
            foreach (string p in pieces)
            {
                if (string.IsNullOrEmpty(p))
                    continue;
                foreach (string q in SplitCompound(p))
                    raw.Add((q, rects));
            }
            if (raw.Count > 0 && EndsNumber(text))
                raw.Add(("", new List<Rect>()));
        }
        return MergePercent(WordsToNumbers(raw).Where(t => t.Word.Length > 0).ToList());
    }

    static bool EndsNumber(string text)
    {
        string t = text.TrimEnd(QuoteTail);
        return t.Length > 0 && t[^1] is ',' or ';' or ':' or '.' or '!' or '?';
    }

    static List<(string Word, List<Rect> Rects)> WordsToNumbers(List<(string Word, List<Rect> Rects)> tokens)
    {
        var output = new List<(string Word, List<Rect> Rects)>();
        int i = 0;
        while (i < tokens.Count)
        {
            string word = tokens[i].Word;
            List<Rect> rects = tokens[i].Rects;
            string nxt = i + 1 < tokens.Count ? tokens[i + 1].Word : "";
            if (Digits.IsMatch(word) && (Scales.ContainsKey(nxt) || nxt == "hundred"))
            {
                string sign = word.StartsWith('$') ? "$" : "";
                decimal value = decimal.Parse(word.TrimStart('$'), CultureInfo.InvariantCulture) * NumberWordValue(nxt);
                output.Add((sign + FormatNumber(value), rects.Concat(tokens[i + 1].Rects).ToList()));
                i += 2;
                continue;
            }
            var (parsed, end) = ParseNumber(tokens, i);
            if (end > i)
            {
                var allRects = new List<Rect>();
                for (int k = i; k < end; k++)
                    allRects.AddRange(tokens[k].Rects);
                output.Add((FormatNumber(parsed), allRects));
                i = end;
            }
            else
            {
                output.Add(tokens[i]);
                i += 1;
            }
        }
        return output;
    }

    static decimal NumberWordValue(string w)
    {
        if (w == "hundred")
            return 100;
        return Scales[w];
    }

    static (decimal Value, int End) ParseNumber(List<(string Word, List<Rect> Rects)> tokens, int i)
    {
        decimal total = 0, current = 0;
        string? prev = null;
        int end = i, j = i;
        while (j < tokens.Count)
        {
            string w = tokens[j].Word;
            if (Units.ContainsKey(w) || Teens.ContainsKey(w))
            {
                bool afterTens = prev == "tens" && Units.ContainsKey(w) && w != "zero";
                if (prev != null && prev != "hundred" && prev != "scale" && prev != "and" && !afterTens)
                    break;
                current += Units.TryGetValue(w, out int u) ? u : Teens[w];
                prev = "unit";
            }
            else if (Tens.ContainsKey(w))
            {
                if (prev != null && prev != "hundred" && prev != "scale" && prev != "and")
                    break;
                current += Tens[w];
                prev = "tens";
            }
            else if (w == "hundred")
            {
                if (prev != "unit" || current % 100 == 0 || current >= 100)
                    break;
                current *= 100;
                prev = "hundred";
            }
            else if (Scales.ContainsKey(w))
            {
                if (prev != "unit" && prev != "tens" && prev != "hundred")
                    break;
                total += current * Scales[w];
                current = 0;
                prev = "scale";
            }
            else if (w == "and" && (prev == "hundred" || prev == "scale"))
            {
                prev = "and";
                j += 1;
                continue;
            }
            else
                break;
            j += 1;
            end = j;
        }
        return (total + current, end);
    }

    static List<(string Word, List<Rect> Rects)> MergePercent(List<(string Word, List<Rect> Rects)> tokens)
    {
        var output = new List<(string Word, List<Rect> Rects)>();
        int i = 0;
        while (i < tokens.Count)
        {
            string word = tokens[i].Word;
            List<Rect> rects = tokens[i].Rects;
            var nxt = tokens.Skip(i + 1).Take(2).Select(t => t.Word).ToList();
            if (Digits.IsMatch(word) && nxt.Count >= 1 && nxt[0] == "percent")
            {
                output.Add((word + "%", rects.Concat(tokens[i + 1].Rects).ToList()));
                i += 2;
            }
            else if (Digits.IsMatch(word) && nxt.Count >= 2 && nxt[0] == "per" && nxt[1] == "cent")
            {
                output.Add((word + "%", rects.Concat(tokens[i + 1].Rects).Concat(tokens[i + 2].Rects).ToList()));
                i += 3;
            }
            else
            {
                output.Add((word, rects));
                i += 1;
            }
        }
        return output;
    }

    static string FormatNumber(decimal value)
    {
        if (value == decimal.Truncate(value))
            return decimal.Truncate(value).ToString(CultureInfo.InvariantCulture);
        return value.ToString(CultureInfo.InvariantCulture);
    }

    static List<JsonHit> ToJson(List<GroundResult> results)
    {
        var outList = new List<JsonHit>();
        foreach (GroundResult r in results)
        {
            var item = new JsonHit { Claim = r.Claim, CitedText = r.CitedText, Found = r.Quads.Count > 0 };
            if (r.Quads.Count > 0 && r.Page != null)
            {
                Rect box = r.Quads[0].Rect;
                for (int i = 1; i < r.Quads.Count; i++)
                    box = box | r.Quads[i].Rect;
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

    static Pixmap Snippet(List<Document> docs, GroundResult r, float margin = 24, int dpi = 150, bool fullWidth = false)
    {
        Page page = docs[r.Doc][r.Page!.Value];
        Rect box = r.Quads[0].Rect;
        for (int i = 1; i < r.Quads.Count; i++)
            box = box | r.Quads[i].Rect;
        Rect clip = box + new Rect(-margin, -margin, margin, margin);
        var words = page.GetTextWords(flags: Constants.TextFlagsText | Constants.TEXT_DEHYPHENATE);
        foreach (var g in words.GroupBy(w => (w.blockNo, w.lineNo)))
        {
            Rect line = new Rect(g.First().x0, g.First().y0, g.First().x1, g.First().y1);
            foreach (var w in g.Skip(1))
                line |= new Rect(w.x0, w.y0, w.x1, w.y1);
            if (clip.Intersects(line))
                clip |= line;
        }
        clip += new Rect(-4, -4, 4, 4);
        if (fullWidth)
        {
            clip.X0 = page.Rect.X0;
            clip.X1 = page.Rect.X1;
        }
        clip &= page.Rect;
        Annot annot = page.AddHighlightAnnot(r.Quads);
        Pixmap pix = page.GetPixmap(clipRect: clip, dpi: dpi);
        page.DeleteAnnot(annot);
        return pix;
    }

    static string PyBool(bool v) => v ? "True" : "False";

    sealed class GroundResult
    {
        public string? Claim { get; set; }
        public string CitedText { get; set; } = "";
        public int Doc { get; set; }
        public int? Page { get; set; }
        public List<Quad> Quads { get; set; } = new();
    }

    sealed class JsonHit
    {
        public string? Claim { get; set; }
        public string CitedText { get; set; } = "";
        public bool Found { get; set; }
        public int? PageNumber { get; set; }
        public double[]? Rect { get; set; }
    }
}
