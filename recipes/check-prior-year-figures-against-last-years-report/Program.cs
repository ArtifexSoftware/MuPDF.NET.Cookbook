using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using MuPDF.NET;
using MuPDF.NET.Cookbook.Common;

namespace MuPDF.NET.Cookbook.CheckPriorYearFiguresAgainstLastYearsReport;

internal static class Program
{
    const string Recipe = "check-prior-year-figures-against-last-years-report";
    const int Comparative = 2025;
    const string Company = "Quillfern Instruments, Inc.";
    const string Footnote = "* Restated, see note 2: facility costs reclassified between functions.";

    static readonly float[] Navy = { 0.1f, 0.2f, 0.4f };
    static readonly string[] BoldPrefixes = { "Gross", "Operating", "Profit", "Total" };

    static readonly (string Label, string A, string B)[] Income2025 =
    {
        ("Revenue", "48,210", "45,630"),
        ("Cost of sales", "(29,870)", "(28,140)"),
        ("Gross profit", "18,340", "17,490"),
        ("Selling and distribution costs", "(4,120)", "(3,960)"),
        ("Administrative expenses", "(6,350)", "(6,010)"),
        ("Research and development", "(3,980)", "(3,700)"),
        ("Operating profit", "3,890", "3,820"),
        ("Finance costs", "(410)", "(450)"),
        ("Profit before tax", "3,480", "3,370"),
        ("Income tax", "(870)", "(840)"),
        ("Profit for the year", "2,610", "2,530"),
    };

    static readonly (string Label, string A, string B)[] Balance2025 =
    {
        ("Property, plant and equipment", "21,450", "20,980"),
        ("Intangible assets", "3,200", "3,350"),
        ("Inventories", "7,830", "7,410"),
        ("Trade receivables", "9,120", "8,760"),
        ("Assets held for sale", "\u2013", "1,200"),
        ("Cash and cash equivalents", "5,640", "4,180"),
        ("Total assets", "47,240", "45,880"),
        ("Trade payables", "6,310", "6,050"),
        ("Borrowings", "8,000", "9,500"),
        ("Total liabilities", "14,310", "15,550"),
        ("Total equity", "32,930", "30,330"),
    };

    static readonly (string Label, string A, string B)[] Income2026 =
    {
        ("Revenue", "51,960", "48,210"),
        ("Cost of sales", "(31,540)", "(29,870)"),
        ("Gross profit", "20,420", "18,340"),
        ("Distribution costs", "(4,380)", "(4,120)"),
        ("Administrative expenses*", "(6,790)", "(6,520)"),
        ("Research and development*", "(4,050)", "(3,810)"),
        ("Operating profit", "5,200", "3,890"),
        ("Finance costs", "(360)", "(410)"),
        ("Profit before tax", "4,840", "3,480"),
        ("Income tax", "(1,210)", "(780)"),
        ("Profit for the year", "3,630", "2,610"),
    };

    static readonly (string Label, string A, string B)[] Balance2026 =
    {
        ("Property, plant and equipment", "22,310", "21,450"),
        ("Intangible assets*", "3,050", "3,200"),
        ("Inventories", "8,120", "7,830"),
        ("Trade receivables", "9,940", "9,210"),
        ("Assets held for sale", "\u2013", "\u2013"),
        ("Cash and cash equivalents", "7,480", "5,640"),
        ("Total assets", "50,900", "47,240"),
        ("Trade payables", "6,720", "6,310"),
        ("Borrowings", "6,500", "8,000"),
        ("Total liabilities", "13,220", "14,310"),
        ("Total equity", "37,680", "32,930"),
    };

    static readonly Regex NumberRe = new(@"^\(?-?[\d,]+\)?$|^[\u2013\u2014-]$", RegexOptions.Compiled);
    static readonly Regex YearRe = new(@"^(19|20)\d{2}$", RegexOptions.Compiled);

    static readonly Dictionary<string, float[]> Colors = new()
    {
        ["difference"] = new[] { 0.95f, 0.25f, 0.25f },
        ["restated"] = new[] { 1.0f, 0.7f, 0.2f },
        ["marked, unchanged"] = new[] { 0.4f, 0.65f, 1.0f },
        ["not found"] = new[] { 1.0f, 0.95f, 0.2f },
    };

    static readonly Dictionary<string, Font> Fonts = new()
    {
        ["helv"] = new Font("helv"),
        ["hebo"] = new Font("hebo"),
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
            MakeReport("annual_report_2025.pdf", 2025, Income2025, Balance2025, incomePage: 1, balancePage: 2);
            MakeReport("annual_report_2026.pdf", 2026, Income2026, Balance2026, incomePage: 2, balancePage: 3,
                footnote: Footnote);
            Console.WriteLine("made annual_report_2025.pdf and annual_report_2026.pdf");

            using (var doc = Document.Open("annual_report_2026.pdf"))
            using (Page page = doc[2])
            using (Pixmap pix = page.GetPixmap(dpi: 80, clipRect: new Rect(50, 60, 560, 380)))
                pix.Save("income_2026.png");

            Dictionary<string, StatementTable> lastYear = ReadStatements("annual_report_2025.pdf");
            Dictionary<string, StatementTable> thisYear = ReadStatements("annual_report_2026.pdf");
            foreach (var (name, tables) in new[] { ("last year", lastYear), ("this year", thisYear) })
            {
                foreach (var (title, table) in tables)
                {
                    int[] periods = table.Lines.SelectMany(l => l.Figures.Keys).Distinct().OrderByDescending(y => y).ToArray();
                    Console.WriteLine(
                        $"{name}: '{title}' page {table.Page + 1}, '{table.Units}', {table.Lines.Count} lines, periods [{string.Join(", ", periods)}]");
                }
            }

            var aliases = new Dictionary<string, string>();
            var (findings, unmatchedLast) = Compare(thisYear, lastYear, aliases);
            Show(findings, unmatchedLast);

            aliases = new Dictionary<string, string>
            {
                ["Distribution costs"] = "Selling and distribution costs",
            };
            (findings, unmatchedLast) = Compare(thisYear, lastYear, aliases);
            Show(findings, unmatchedLast);

            int total = thisYear.Values.Sum(t => t.Lines.Count);
            Console.WriteLine($"lines different by position: {ByPosition(thisYear, lastYear, aliases)} of {total}");

            List<Finding> marked = Highlight("annual_report_2026.pdf", "annual_report_2026_reviewed.pdf", findings);
            using (var csv = new StreamWriter("prior_year_review.csv", false, new UTF8Encoding(false)))
            {
                csv.WriteLine("table,line,result,this_report,last_report,last_report_page,change,page");
                foreach (Finding m in marked)
                {
                    csv.WriteLine(string.Join(",",
                        Csv(m.Table), Csv(m.Label), Csv(m.Result), Csv(m.Cell!.Text),
                        Csv(m.LastText ?? ""),
                        m.LastPage is int lp ? (lp + 1).ToString(CultureInfo.InvariantCulture) : "",
                        m.Change is int ch ? ch.ToString(CultureInfo.InvariantCulture) : "",
                        (m.Page + 1).ToString(CultureInfo.InvariantCulture)));
                }
            }
            Console.WriteLine($"{marked.Count} findings highlighted in annual_report_2026_reviewed.pdf");

            using (var doc = Document.Open("annual_report_2026_reviewed.pdf"))
            {
                foreach (int pno in new[] { 2, 3 })
                {
                    using Page page = doc[pno];
                    using Pixmap pix = page.GetPixmap(dpi: 80, clipRect: new Rect(50, 60, 560, 380));
                    pix.Save($"reviewed_page{pno + 1}.png");
                }
            }

            List<string> problems = CheckReviewed("annual_report_2026_reviewed.pdf", "annual_report_2026.pdf", findings);
            foreach (string p in problems)
                Console.WriteLine($"- {p}");
            if (problems.Count > 0)
                throw new InvalidOperationException("the reviewed PDF failed its check");
            var counts = Colors.Keys.ToDictionary(r => r, r => findings.Count(f => f.Result == r));
            string listed = string.Join(", ", counts.Where(kv => kv.Value > 0).Select(kv => $"{kv.Value} {kv.Key}"));
            int agrees = findings.Count(f => f.Result == "agrees");
            Console.WriteLine($"annual_report_2026_reviewed.pdf passed: {listed} - {agrees} lines agree and have no highlight");
        }
        finally
        {
            Directory.SetCurrentDirectory(cwd);
        }

        foreach (string name in new[] { "income_2026.png", "reviewed_page3.png", "reviewed_page4.png" })
            File.Copy(RecipePaths.OutputFile(Recipe, name), RecipePaths.RecipeFile(Recipe, name), true);
        Console.WriteLine($"Saved: {RecipePaths.OutputFile(Recipe, "annual_report_2026_reviewed.pdf")}");
        Console.WriteLine($"Saved: {RecipePaths.OutputFile(Recipe, "prior_year_review.csv")}");
        Console.WriteLine($"Saved: {RecipePaths.OutputFile(Recipe, "income_2026.png")}");
        Console.WriteLine($"Saved: {RecipePaths.OutputFile(Recipe, "reviewed_page3.png")}");
        Console.WriteLine($"Saved: {RecipePaths.OutputFile(Recipe, "reviewed_page4.png")}");
    }

    static string Csv(string? text)
    {
        string s = text ?? "";
        if (s.Contains('"') || s.Contains(',') || s.Contains('\n') || s.Contains('\r'))
            return "\"" + s.Replace("\"", "\"\"") + "\"";
        return s;
    }

    static void Put(Page page, float x, float y, string text, string font = "helv", float size = 10,
        float[]? color = null, bool alignRight = false)
    {
        Font f = Fonts[font];
        if (alignRight)
            x -= f.TextLength(text, size);
        using var writer = new TextWriter(page.Rect);
        writer.Append(new Point(x, y), text, f, fontSize: size);
        writer.WriteText(page, color: color ?? new[] { 0f, 0f, 0f });
    }

    static void Right(Page page, float x, float y, string text, string font = "helv", float size = 10)
    {
        Put(page, x, y, text, font, size, alignRight: true);
    }

    static void Statement(Page page, float top, string title, string[] headers,
        (string Label, string A, string B)[] rows, string? footnote = null)
    {
        Put(page, 72, top, title, "hebo", 13, Navy);
        Put(page, 72, top + 18, "In thousands of dollars", size: 9);
        float[] xs = { 430, 520 };
        for (int i = 0; i < headers.Length; i++)
            Right(page, xs[i], top + 40, headers[i], font: "hebo");
        page.DrawLine(new Point(72, top + 46), new Point(523, top + 46), width: 0.5f);
        float y = top + 64;
        foreach (var (label, a, b) in rows)
        {
            bool bold = BoldPrefixes.Any(p => label.StartsWith(p, StringComparison.Ordinal));
            string font = bold ? "hebo" : "helv";
            Put(page, 72, y, label, font);
            Right(page, 430, y, a, font: font);
            Right(page, 520, y, b, font: font);
            y += 18;
        }
        if (footnote != null)
            Put(page, 72, y + 14, footnote, size: 8);
    }

    static void MakeReport(string path, int year, (string Label, string A, string B)[] income,
        (string Label, string A, string B)[] balance, int incomePage, int balancePage, string? footnote = null)
    {
        using var doc = new Document();
        int pages = Math.Max(incomePage, balancePage) + 1;
        for (int i = 0; i < pages; i++)
            doc.NewPage();
        Page cover = doc[0];
        cover.InsertText(new Point(72, 200), Company, fontName: "hebo", fontSize: 22, fill: Navy);
        cover.InsertText(new Point(72, 230), $"Annual report {year}", fontName: "helv", fontSize: 14);
        for (int n = 1; n < doc.PageCount; n++)
        {
            if (n == incomePage || n == balancePage)
                continue;
            Page notes = doc[n];
            notes.InsertText(new Point(72, 80), "Notes to the financial statements", fontName: "hebo", fontSize: 13, fill: Navy);
            notes.InsertText(new Point(72, 110), $"Note {n}: accounting policies for {year} (sample text).", fontName: "helv", fontSize: 10);
        }
        Statement(doc[incomePage], 90, "Consolidated income statement",
            new[] { year.ToString(CultureInfo.InvariantCulture), (year - 1).ToString(CultureInfo.InvariantCulture) },
            income, income.Any(r => r.Label.Contains('*')) ? footnote : null);
        Statement(doc[balancePage], 90, "Consolidated balance sheet",
            new[] { $"Dec 31, {year}", $"Dec 31, {year - 1}" },
            balance, balance.Any(r => r.Label.Contains('*')) ? footnote : null);
        doc.Save(path, garbage: 3, deflate: 1);
    }

    static int ToNumber(string text)
    {
        if (text is "\u2013" or "\u2014" or "-")
            return 0;
        int value = int.Parse(text.Trim('(', ')').Replace(",", ""), CultureInfo.InvariantCulture);
        return text.StartsWith('(') ? -value : value;
    }

    static List<List<(Rect Rect, string Word)>> RowsOf(Page page)
    {
        var rows = new Dictionary<int, List<(Rect Rect, string Word)>>();
        foreach (var w in page.GetTextWords())
        {
            int key = (int)Math.Round(w.y1);
            if (!rows.TryGetValue(key, out List<(Rect, string)>? row)
                && !rows.TryGetValue(key - 1, out row)
                && !rows.TryGetValue(key + 1, out row))
            {
                row = new List<(Rect, string)>();
                rows[key] = row;
            }
            row.Add((new Rect(w.x0, w.y0, w.x1, w.y1), w.word));
        }
        return rows.OrderBy(kv => kv.Key)
            .Select(kv => kv.Value.OrderBy(item => item.Rect.X0).ToList())
            .ToList();
    }

    static Dictionary<string, StatementTable> ReadStatements(string path)
    {
        var tables = new Dictionary<string, StatementTable>();
        using var doc = Document.Open(path);
        for (int pno = 0; pno < doc.PageCount; pno++)
        {
            using Page page = doc[pno];
            List<List<(Rect Rect, string Word)>> rows = RowsOf(page);
            for (int i = 0; i < rows.Count; i++)
            {
                var headings = new List<(float X1, int Year)>();
                foreach (var (rect, word) in rows[i])
                {
                    if (YearRe.IsMatch(word))
                        headings.Add((rect.X1, int.Parse(word, CultureInfo.InvariantCulture)));
                }
                if (headings.Count < 2 || i < 2)
                    continue;
                string title = string.Join(" ", rows[i - 2].Select(w => w.Word));
                string units = string.Join(" ", rows[i - 1].Select(w => w.Word));
                if (!tables.TryGetValue(title, out StatementTable? table))
                {
                    table = new StatementTable { Title = title, Units = units, Page = page.Number };
                    tables[title] = table;
                }
                for (int r = i + 1; r < rows.Count; r++)
                {
                    var line = new List<(Rect Rect, string Word)>(rows[r]);
                    var figures = new List<(Rect Rect, string Word)>();
                    while (line.Count > 0 && NumberRe.IsMatch(line[^1].Word))
                    {
                        figures.Insert(0, line[^1]);
                        line.RemoveAt(line.Count - 1);
                    }
                    if (figures.Count == 0 || line.Count == 0)
                    {
                        if (table.Lines.Count > 0)
                            break;
                        continue;
                    }
                    string label = string.Join(" ", line.Select(w => w.Word));
                    var entry = new LineItem
                    {
                        Label = label.TrimEnd('*').Trim(),
                        Restated = label.EndsWith('*'),
                        Page = page.Number,
                        Figures = new Dictionary<int, Figure>(),
                    };
                    foreach (var (rect, word) in figures)
                    {
                        (float _, int year) = headings.MinBy(h => Math.Abs(h.X1 - rect.X1));
                        entry.Figures[year] = new Figure { Text = word, Value = ToNumber(word), Rect = rect };
                    }
                    table.Lines.Add(entry);
                }
            }
        }
        return tables;
    }

    static string Normalize(string label)
    {
        label = label.Replace("&", "and").TrimEnd('*').ToLowerInvariant();
        return string.Join(" ", label.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }

    static (List<Finding> Findings, List<Unmatched> UnmatchedLast) Compare(
        Dictionary<string, StatementTable> thisYear,
        Dictionary<string, StatementTable> lastYear,
        Dictionary<string, string> aliases)
    {
        var findings = new List<Finding>();
        var unmatchedLast = new List<Unmatched>();
        foreach (var (title, table) in thisYear)
        {
            if (!lastYear.TryGetValue(title, out StatementTable? old))
            {
                findings.Add(new Finding { Table = title, Result = "table not found" });
                continue;
            }
            if (Normalize(old.Units) != Normalize(table.Units))
            {
                findings.Add(new Finding { Table = title, Result = $"units differ: '{old.Units}' / '{table.Units}'" });
                continue;
            }
            var oldLines = new Dictionary<string, LineItem>();
            foreach (LineItem line in old.Lines)
                oldLines[Normalize(line.Label)] = line;
            var used = new HashSet<string>();
            foreach (LineItem line in table.Lines)
            {
                string mapped = aliases.TryGetValue(line.Label, out string? alias) ? alias : line.Label;
                string key = Normalize(mapped);
                line.Figures.TryGetValue(Comparative, out Figure? cell);
                var finding = new Finding
                {
                    Table = title,
                    Label = line.Label,
                    Restated = line.Restated,
                    Page = line.Page,
                    Cell = cell,
                    Result = "",
                };
                if (!oldLines.TryGetValue(key, out LineItem? prior) || !prior.Figures.ContainsKey(Comparative))
                {
                    finding.Result = "not found";
                }
                else
                {
                    used.Add(key);
                    Figure published = prior.Figures[Comparative];
                    finding.LastText = published.Text;
                    finding.LastPage = prior.Page;
                    finding.Change = cell!.Value - published.Value;
                    if (finding.Change == 0)
                        finding.Result = line.Restated ? "marked, unchanged" : "agrees";
                    else
                        finding.Result = line.Restated ? "restated" : "difference";
                }
                findings.Add(finding);
            }
            foreach (var (k, line) in oldLines)
            {
                if (!used.Contains(k))
                    unmatchedLast.Add(new Unmatched { Table = title, Label = line.Label, Page = line.Page });
            }
        }
        return (findings, unmatchedLast);
    }

    static void Show(List<Finding> findings, List<Unmatched> unmatchedLast)
    {
        foreach (Finding f in findings)
        {
            if (f.Result == "agrees")
                continue;
            if (f.Label is null)
            {
                Console.WriteLine($"{f.Table}: {f.Result}");
                continue;
            }
            string was = f.LastText is string last
                ? $" was {last} (last year p.{f.LastPage!.Value + 1})"
                : "";
            Console.WriteLine($"{f.Result,-18} {f.Label,-32} {f.Cell!.Text,9}{was}");
        }
        foreach (Unmatched u in unmatchedLast)
            Console.WriteLine($"{"unused last year",-18} {u.Label,-32} (last year p.{u.Page + 1})");
        int agrees = findings.Count(f => f.Result == "agrees");
        int lines = findings.Count(f => f.Label != null);
        Console.WriteLine();
        Console.WriteLine($"{agrees} of {lines} lines agree");
    }

    static int ByPosition(
        Dictionary<string, StatementTable> thisYear,
        Dictionary<string, StatementTable> lastYear,
        Dictionary<string, string> aliases)
    {
        int differences = 0;
        foreach (var (title, table) in thisYear)
        {
            var old = lastYear[title].Lines.ToDictionary(
                l => Normalize(aliases.TryGetValue(l.Label, out string? a) ? a : l.Label),
                l => l);
            foreach (LineItem line in table.Lines)
            {
                string mapped = aliases.TryGetValue(line.Label, out string? alias) ? alias : line.Label;
                if (!old.TryGetValue(Normalize(mapped), out LineItem? prior))
                    continue;
                int secondNow = line.Figures.Values.ElementAt(1).Value;
                int secondThen = prior.Figures.Values.ElementAt(1).Value;
                if (secondNow != secondThen)
                    differences++;
            }
        }
        return differences;
    }

    static string NoteFor(Finding f)
    {
        var lines = new List<string>
        {
            $"Prior-year check: {f.Result}",
            $"{f.Table}, {f.Label}, {Comparative}",
        };
        if (f.LastText != null)
        {
            lines.Add($"This report: {f.Cell!.Text}. Last year's report: {f.LastText} (page {f.LastPage!.Value + 1}).");
            if (f.Change is int ch && ch != 0)
                lines.Add($"Change: {ch.ToString("+#,0;-#,0", CultureInfo.InvariantCulture)}");
        }
        if (f.Restated)
            lines.Add("Marked as restated in this report.");
        return string.Join("\n", lines);
    }

    static Rect LabelRect(Page page, string label) => page.SearchForRects(label)[0];

    static List<Finding> Highlight(string source, string outPath, List<Finding> findings)
    {
        var marked = new List<Finding>();
        using var doc = Document.Open(source);
        foreach (Finding f in findings)
        {
            if (!Colors.ContainsKey(f.Result))
                continue;
            using Page page = doc[f.Page];
            Rect rect = f.Result != "not found" ? f.Cell!.Rect : LabelRect(page, f.Label!);
            Annot annot = page.AddHighlightAnnot(rect);
            annot.SetColors(stroke: Colors[f.Result]);
            annot.SetInfo(title: "Prior-year check", subject: f.Result, content: NoteFor(f));
            annot.Update();
            f.Rect = rect;
            marked.Add(f);
        }
        doc.Save(outPath, garbage: 3, deflate: 1);
        return marked;
    }

    static List<string> CheckReviewed(string path, string original, List<Finding> findings)
    {
        var problems = new List<string>();
        List<Finding> expected = findings.Where(f => Colors.ContainsKey(f.Result)).ToList();
        using var doc = Document.Open(path);
        using var orig = Document.Open(original);
        var seen = new List<Finding>();
        for (int pno = 0; pno < doc.PageCount; pno++)
        {
            using Page page = doc[pno];
            foreach (Annot annot in page.Annots())
            {
                Dictionary<string, string> info = annot.GetInfo();
                Finding? match = expected.FirstOrDefault(f =>
                    f.Page == page.Number
                    && f.Result == info["subject"]
                    && annot.Rect.Intersects(f.Result != "not found" ? f.Cell!.Rect : LabelRect(page, f.Label!)));
                if (match is null)
                {
                    problems.Add($"page {page.Number + 1}: highlight '{info["subject"]}' at {annot.Rect} matches no finding");
                    continue;
                }
                seen.Add(match);
                string under = ((string)page.GetText("text", annot.Rect)).Trim();
                string wanted = match.Result != "not found" ? match.Cell!.Text : match.Label!;
                if (!under.Contains(wanted))
                    problems.Add($"{match.Label}: highlight covers '{under}', expected '{wanted}'");
                float[] stroke = annot.Colors.Stroke;
                float[] wantColor = Colors[match.Result];
                bool colorOk = stroke.Length == wantColor.Length
                    && stroke.Zip(wantColor, (a, b) => Math.Round(a, 2) == Math.Round(b, 2)).All(x => x);
                if (!colorOk)
                {
                    string color = "(" + string.Join(", ", stroke.Select(c => Math.Round(c, 2))) + ")";
                    problems.Add($"{match.Label}: color {color} for {match.Result}");
                }
                string content = info["content"] ?? "";
                if (!content.Contains(match.Cell!.Text) || !content.Contains(match.LastText ?? ""))
                    problems.Add($"{match.Label}: note doesn't quote both figures");
            }
        }
        foreach (Finding f in expected)
        {
            int n = seen.Count(s => ReferenceEquals(s, f));
            if (n != 1)
                problems.Add($"{f.Label}: highlighted {n} times");
        }
        for (int i = 0; i < doc.PageCount; i++)
        {
            using Page a = doc[i];
            using Page b = orig[i];
            if ((string)a.GetText() != (string)b.GetText())
                problems.Add($"page {a.Number + 1}: text differs from the original report");
        }
        return problems;
    }

    sealed class Figure
    {
        public required string Text { get; init; }
        public required int Value { get; init; }
        public required Rect Rect { get; init; }
    }

    sealed class LineItem
    {
        public required string Label { get; init; }
        public required bool Restated { get; init; }
        public required int Page { get; init; }
        public required Dictionary<int, Figure> Figures { get; init; }
    }

    sealed class StatementTable
    {
        public required string Title { get; init; }
        public required string Units { get; init; }
        public required int Page { get; init; }
        public List<LineItem> Lines { get; } = new();
    }

    sealed class Finding
    {
        public required string Table { get; init; }
        public string? Label { get; set; }
        public required string Result { get; set; }
        public bool Restated { get; set; }
        public int Page { get; set; }
        public Figure? Cell { get; set; }
        public string? LastText { get; set; }
        public int? LastPage { get; set; }
        public int? Change { get; set; }
        public Rect? Rect { get; set; }
    }

    sealed class Unmatched
    {
        public required string Table { get; init; }
        public required string Label { get; init; }
        public required int Page { get; init; }
    }
}
