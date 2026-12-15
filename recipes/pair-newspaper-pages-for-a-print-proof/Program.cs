using System.Globalization;
using System.Text;
using MuPDF.NET;
using MuPDF.NET.Cookbook.Common;

namespace MuPDF.NET.Cookbook.PairNewspaperPagesForAPrintProof;

internal static class Program
{
    const string Recipe = "pair-newspaper-pages-for-a-print-proof";
    const float Mm = 72f / 25.4f;
    const float Bleed = 3 * Mm;
    const string Title = "The Dale Courier";
    const string Date = "Wednesday 9 December 2026";
    const int SectionPages = 16;
    const float ToleranceMm = 0.5f;
    const float HeaderBand = 25 * Mm;
    const float Margin = 36;
    const float LabelH = 50;
    static readonly (float W, float H) TrimMm = (289, 380);
    static readonly float[] Red = { 0.85f, 0f, 0f };
    static readonly float[] Grey = { 0.6f, 0.6f, 0.6f };
    static readonly float[] FillGrey = { 0.92f, 0.92f, 0.92f };
    static readonly float[] LineGrey = { 0.75f, 0.75f, 0.75f };
    static readonly float[] Advert = { 0.85f, 0.1f, 0.1f };
    static readonly int NoLigaturesText = Constants.TextFlagsText & ~Constants.TEXT_PRESERVE_LIGATURES;

    static readonly Dictionary<int, string> DeskFiles = new()
    {
        [1] = "front_FINAL.pdf", [2] = "news2.pdf", [3] = "news3_v2.pdf", [4] = "news4.pdf", [5] = "news5.pdf",
        [6] = "opinion.pdf", [7] = "AD_harlow_motors_fullpage.pdf", [8] = "features8.pdf", [9] = "features9.pdf",
        [10] = "whats_on.pdf", [11] = "puzzles.pdf", [13] = "property13.pdf",
        [14] = "classified14.pdf", [15] = "sport15.pdf", [16] = "back_sport.pdf",
    };

    static readonly Dictionary<int, string> Headlines = new()
    {
        [1] = "Bypass plan approved after ten-year wait", [2] = "School places rise across the dale",
        [3] = "Market hall to reopen in spring", [4] = "Flood defences tested by storm", [5] = "Council tax: what changes",
        [6] = "Letters and opinion", [7] = "Harlow Motors winter sale", [8] = "The last hill farmers",
        [9] = "A year at the reservoir", [10] = "What's on this week", [11] = "Puzzles", [13] = "Property",
        [14] = "Classified", [15] = "United hold leaders to a draw", [16] = "Cup run ends in extra time",
    };

    static string PagesDir = "pages";
    static float PageW, PageH;

    static void Main()
    {
        Console.OutputEncoding = new UTF8Encoding(false);
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        string outDir = RecipePaths.OutputDir(Recipe);
        string cwd = Directory.GetCurrentDirectory();
        Directory.SetCurrentDirectory(outDir);
        try
        {
            Directory.CreateDirectory(PagesDir);
            foreach (var (number, name) in DeskFiles)
                MakePage(Path.Combine(PagesDir, name), number, number == 7 ? (280, 380) : TrimMm);

            string[] files = Directory.GetFiles(PagesDir, "*.pdf")
                .Select(f => Path.GetFileName(f)!)
                .OrderBy(n => n, StringComparer.Ordinal)
                .ToArray();
            Console.WriteLine($"{files.Length} page files in {PagesDir}/ for a {SectionPages}-page section:");
            Console.WriteLine(string.Join(", ", files));

            var pages = files.Select(f => ReadPage(Path.Combine(PagesDir, f))).ToList();
            foreach (PageInfo p in pages.OrderBy(p => p.Folio ?? 0))
                Console.WriteLine($"page {p.Folio,4}  {p.WMm:g} × {p.HMm:g} mm  {p.File}");

            var byFolio = new Dictionary<int, PageInfo>();
            var problems = new List<string>();
            foreach (PageInfo p in pages)
            {
                if (p.PagesInFile != 1)
                    problems.Add($"{p.File}: has {p.PagesInFile} pages, expected one page per file");
                if (p.Folio is null)
                    problems.Add($"{p.File}: no page number found in the header");
                else if (p.Folio < 1 || p.Folio > SectionPages)
                    problems.Add($"{p.File}: page {p.Folio} is outside a {SectionPages}-page section");
                else if (byFolio.ContainsKey(p.Folio.Value))
                    problems.Add($"{p.File}: page {p.Folio} is also in {byFolio[p.Folio.Value].File}");
                else
                    byFolio[p.Folio.Value] = p;
            }
            Console.WriteLine($"{byFolio.Count} of {SectionPages} pages placed");
            Console.WriteLine(problems.Count == 0 ? "no file problems" : string.Join("\n", problems));

            List<(int Sheet, string Side, int Left, int Right)> pairs = PrinterPairs(SectionPages);
            foreach (var (sheet, side, left, right) in pairs)
                Console.WriteLine($"sheet {sheet} {side,-8} {left,2} | {right}");

            var results = new List<PairResult>();
            foreach (var (sheet, side, left, right) in pairs)
            {
                var flags = new List<string>();
                PageInfo? leftPage = byFolio.GetValueOrDefault(left);
                PageInfo? rightPage = byFolio.GetValueOrDefault(right);
                foreach (var (number, p) in new[] { (left, leftPage), (right, rightPage) })
                {
                    if (p is null)
                        flags.Add($"page {number} missing");
                    else if (SizeOff(p))
                        flags.Add($"page {number} is {p.WMm:g} × {p.HMm:g} mm, job is {TrimMm.W} × {TrimMm.H} mm");
                }
                if (leftPage is not null && rightPage is not null && SizeOff(leftPage, (rightPage.WMm, rightPage.HMm)))
                    flags.Add($"pages {left} and {right} differ in size");
                results.Add(new PairResult
                {
                    Sheet = sheet, Side = side, Left = left, Right = right,
                    LeftFile = leftPage?.File, RightFile = rightPage?.File, Flags = flags,
                });
            }
            foreach (PairResult r in results)
                Console.WriteLine($"sheet {r.Sheet} {r.Side,-8} {r.Left,2} | {r.Right,-3} " +
                                  (r.Flags.Count == 0 ? "ok" : string.Join("; ", r.Flags)));

            PageW = TrimMm.W * Mm;
            PageH = TrimMm.H * Mm;
            using var proof = new Document();
            var toc = new List<object>();
            foreach (PairResult r in results)
            {
                Page spread = proof.NewPage(width: 2 * PageW + 2 * Margin, height: PageH + 2 * Margin + LabelH);
                spread.InsertFont("helv");
                spread.InsertFont("hebo");
                float top = Margin + LabelH;
                var leftRect = new Rect(Margin, top, Margin + PageW, top + PageH);
                Rect rightRect = Shift(leftRect, PageW, 0, PageW, 0);
                Place(spread, leftRect, byFolio.GetValueOrDefault(r.Left), r.Left);
                Place(spread, rightRect, byFolio.GetValueOrDefault(r.Right), r.Right);
                spread.DrawLine(
                    new Point(Margin + PageW, top - 10), new Point(Margin + PageW, top + PageH + 10),
                    color: Grey, width: 0.5f, dashes: "[2 2] 0");
                string label = $"Sheet {r.Sheet} {r.Side}:  {r.Left} | {r.Right}";
                string flags = string.Join("  ·  ", r.Flags);
                spread.InsertHtmlbox(
                    new Rect(Margin, Margin - 6, spread.Rect.Width - Margin, top),
                    $"<b>{label}</b>&nbsp;&nbsp;&nbsp;&nbsp;<span class=\"bad\">{HtmlEscape(flags)}</span>",
                    css: "* {font-family: sans-serif; font-size: 26pt;} .bad {color: #d90000;}");
                toc.Add(new object[] { 1, label + (r.Flags.Count > 0 ? "  (check)" : ""), proof.PageCount });
            }
            proof.SetToc(toc);
            proof.SetMetadata(new Dictionary<string, string> { ["title"] = $"{Title} {Date}: press proof" });
            proof.Save("proof.pdf", garbage: 3, deflate: 1);
            Console.WriteLine($"proof.pdf: {proof.PageCount} spreads");

            var previewNames = new List<string>();
            for (int i = 0; i < results.Count; i++)
            {
                if (results[i].Flags.Count == 0)
                    continue;
                string name = $"proof_sheet{results[i].Sheet}_{results[i].Side}.png";
                using Pixmap pix = proof[i].GetPixmap(dpi: 36);
                pix.Save(name);
                previewNames.Add(name);
            }

            MakeJobSheet(byFolio, results, problems);

            using var check = Document.Open("proof.pdf");
            if (check.PageCount != results.Count)
                throw new InvalidOperationException("one spread per printer's pair");
            for (int i = 0; i < results.Count; i++)
            {
                PairResult r = results[i];
                Page page = check[i];
                float top = Margin + LabelH;
                var leftHalf = new Rect(Margin, top, Margin + PageW, top + PageH);
                Rect rightHalf = Shift(leftHalf, PageW, 0, PageW, 0);
                object foundLeft = FolioIn(page, leftHalf);
                object foundRight = FolioIn(page, rightHalf);
                object expectedLeft = byFolio.ContainsKey(r.Left) ? r.Left : "MISSING";
                object expectedRight = byFolio.ContainsKey(r.Right) ? r.Right : "MISSING";
                if (!Equals(foundLeft, expectedLeft) || !Equals(foundRight, expectedRight))
                    throw new InvalidOperationException(
                        $"sheet {r.Sheet} {r.Side}: found ({foundLeft}, {foundRight}), expected ({expectedLeft}, {expectedRight})");
                string labelText = (string)page.GetText(
                    "text", new Rect(0, 0, page.Rect.Width, top), flags: NoLigaturesText);
                foreach (string f in r.Flags)
                {
                    if (!labelText.Contains(f))
                        throw new InvalidOperationException($"sheet {r.Sheet} {r.Side}: flags not on the spread");
                }
                Console.WriteLine($"sheet {r.Sheet} {r.Side,-8} {foundLeft,7} | {foundRight,-7} {(r.Flags.Count > 0 ? "flagged" : "ok")}");
            }
            Console.WriteLine();
            Console.WriteLine("proof passed");

            foreach (string name in previewNames.Append("job_sheet.png"))
                File.Copy(name, RecipePaths.RecipeFile(Recipe, name), true);
        }
        finally
        {
            Directory.SetCurrentDirectory(cwd);
        }
    }

    static void MakePage(string path, int number, (float W, float H) trimMm)
    {
        float w = trimMm.W * Mm, h = trimMm.H * Mm;
        using var doc = new Document();
        Page page = doc.NewPage(width: w + 2 * Bleed, height: h + 2 * Bleed);
        page.InsertFont("helv");
        page.InsertFont("hebo");
        var trim = new Rect(Bleed, Bleed, Bleed + w, Bleed + h);
        page.SetTrimBox(trim);
        Rect inner = Shift(trim, 12 * Mm, 10 * Mm, -12 * Mm, -12 * Mm);
        float folioX = number % 2 == 0 ? inner.X0 : inner.X1 - 8;
        page.InsertText(new Point(folioX, inner.Y0), number.ToString(CultureInfo.InvariantCulture),
            fontName: "hebo", fontSize: 11);
        string label = $"{Title}  |  {Date}";
        page.InsertText(
            new Point(trim.X0 + (w - Utils.GetTextLength(label, "helv", 8)) / 2, inner.Y0),
            label, fontSize: 8);
        page.DrawLine(new Point(inner.X0, inner.Y0 + 6), new Point(inner.X1, inner.Y0 + 6), width: 0.5f);
        if (number == 7)
        {
            page.DrawRect(Shift(inner, 0, 20, 0, 0), fill: Advert, width: 0);
            page.InsertHtmlbox(
                Shift(inner, 20, 120, -20, -100),
                $"<h1>{Headlines[number]}</h1><p>0% finance on every car in stock</p>",
                css: "* {font-family: sans-serif; color: white; text-align: center; font-size: 34pt}");
        }
        else
        {
            page.InsertHtmlbox(
                Shift(inner, 0, 20, 0, 0),
                $"<h1>{Headlines[number]}</h1>",
                css: "* {font-family: serif; font-size: 28pt}");
            float colW = (inner.Width - 4 * 12) / 5;
            for (int c = 0; c < 5; c++)
            {
                float x = inner.X0 + c * (colW + 12);
                for (int y = (int)(inner.Y0 + 150); y < (int)inner.Y1; y += 9)
                    page.DrawLine(new Point(x, y), new Point(x + colW, y), color: LineGrey, width: 3);
            }
        }
        doc.Save(path, garbage: 3, deflate: 1);
    }

    static PageInfo ReadPage(string path)
    {
        using var doc = Document.Open(path);
        var info = new PageInfo { File = Path.GetFileName(path), PagesInFile = doc.PageCount };
        Page page = doc[0];
        Rect trim = page.TrimBox;
        info.WMm = (float)Math.Round(trim.Width / Mm, 1);
        info.HMm = (float)Math.Round(trim.Height / Mm, 1);
        var band = new Rect(trim.X0, trim.Y0, trim.X1, trim.Y0 + HeaderBand);
        var numbers = ((List<WordBlock>)page.GetText("words", band))
            .Where(w => w.Text.Length > 0 && w.Text.All(char.IsDigit))
            .ToList();
        if (numbers.Count > 0)
        {
            WordBlock nearest = numbers.MinBy(w => Math.Min(w.X0 - trim.X0, trim.X1 - w.X1))!;
            info.Folio = int.Parse(nearest.Text, CultureInfo.InvariantCulture);
        }
        return info;
    }

    static List<(int Sheet, string Side, int Left, int Right)> PrinterPairs(int n)
    {
        if (n % 4 != 0)
            throw new InvalidOperationException("a folded section has a multiple of 4 pages");
        var pairs = new List<(int, string, int, int)>();
        for (int sheet = 1; sheet <= n / 4; sheet++)
        {
            int low = 2 * sheet - 1;
            pairs.Add((sheet, "outside", n + 1 - low, low));
            pairs.Add((sheet, "inside", low + 1, n - low));
        }
        return pairs;
    }

    static bool SizeOff(PageInfo p, (float W, float H)? size = null)
    {
        (float w, float h) = size ?? TrimMm;
        return Math.Abs(p.WMm - w) > ToleranceMm || Math.Abs(p.HMm - h) > ToleranceMm;
    }

    static void Place(Page spread, Rect rect, PageInfo? p, int number)
    {
        if (p is null)
        {
            spread.DrawRect(rect, color: Grey, fill: FillGrey, width: 1);
            spread.InsertHtmlbox(
                Shift(rect, 20, rect.Height / 2 - 60, -20, 0),
                $"<h1>PAGE {number}<br>MISSING</h1>",
                css: "* {font-family: sans-serif; text-align: center; color: #999; font-size: 40pt}");
            return;
        }
        using var src = Document.Open(Path.Combine(PagesDir, p.File));
        float w = p.WMm * Mm, h = p.HMm * Mm;
        float atSpineLeft = number % 2 == 0 ? rect.X1 - w : rect.X0;
        spread.ShowPdfPage(
            new Rect(atSpineLeft, rect.Y0, atSpineLeft + w, rect.Y0 + h),
            src, 0, clip: src[0].TrimBox);
        if (SizeOff(p))
            spread.DrawRect(rect, color: Red, width: 2, dashes: "[8 4] 0");
    }

    static void MakeJobSheet(Dictionary<int, PageInfo> byFolio, List<PairResult> results, List<string> problems)
    {
        string CellFor(int number)
        {
            if (!byFolio.TryGetValue(number, out PageInfo? p))
                return "<span class=\"bad\">missing</span>";
            string size = $"{p.WMm:g} × {p.HMm:g} mm";
            if (SizeOff(p))
                size = $"<span class=\"bad\">{size}</span>";
            return $"{HtmlEscape(p.File)}<br><small>{size}</small>";
        }

        var flagged = results.Where(r => r.Flags.Count > 0).ToList();
        string rows = string.Concat(results.Select(r =>
            $"<tr><td>{r.Sheet}&nbsp;{r.Side}</td><td class=\"pair\"><b>{r.Left}&nbsp;|&nbsp;{r.Right}</b></td>" +
            $"<td>{CellFor(r.Left)}</td><td>{CellFor(r.Right)}</td>" +
            $"<td>{(r.Flags.Count == 0 ? "ready" : string.Join("<br>", r.Flags.Select(f => $"<span class=bad>{HtmlEscape(f)}</span>")))}</td></tr>"));
        string extra = string.Concat(problems.Select(p => $"<li>{HtmlEscape(p)}</li>"));
        string badClass = flagged.Count > 0 || problems.Count > 0 ? "bad" : "";
        string warning = flagged.Count > 0 ? "Do not send to press until the pairs marked in red are fixed." : "";
        string body =
            $"<h1>Press job sheet</h1>" +
            $"<p><b>{Title}</b>, {Date}. {SectionPages}-page section, {SectionPages / 4} sheets, " +
            $"trimmed page {TrimMm.W} × {TrimMm.H} mm.</p>" +
            $"<p class=\"{badClass}\"><b>{results.Count - flagged.Count} of {results.Count} pairs ready. {warning}</b></p>" +
            "<table>" +
            "<tr><th>Sheet</th><th>Pair</th><th>Left page</th><th>Right page</th><th>Status</th></tr>" +
            rows +
            "</table>" +
            (extra.Length > 0 ? $"<h2>File problems</h2><ul>{extra}</ul>" : "");
        const string css = """
            * {font-family: sans-serif; font-size: 10pt;}
            h1 {font-size: 18pt;} .bad {color: #d00000;}
            table {border-collapse: collapse; width: 100%;}
            th, td {border: 0.5pt solid #999; padding: 4pt; text-align: left; vertical-align: top;}
            th {background-color: #eee;}
            small {color: #555;} .pair {white-space: nowrap;}
            """;
        using var jobSheet = new Document();
        Rect a4 = Utils.PaperRect("a4");
        Page page = jobSheet.NewPage(width: a4.Width, height: a4.Height);
        page.InsertFont("helv");
        var (spareHeight, _) = page.InsertHtmlbox(Shift(page.Rect, 40, 40, -40, -40), body, css: css);
        if (spareHeight < 0)
            throw new InvalidOperationException("the job sheet doesn't fit on one page");
        jobSheet.Save("job_sheet.pdf", garbage: 3, deflate: 1);
        using Pixmap pix = page.GetPixmap(dpi: 60);
        pix.Save("job_sheet.png");
    }

    static object FolioIn(Page page, Rect rect)
    {
        var band = new Rect(rect.X0, rect.Y0, rect.X1, rect.Y0 + HeaderBand);
        var numbers = ((List<WordBlock>)page.GetText("words", band))
            .Where(w => w.Text.Length > 0 && w.Text.All(char.IsDigit))
            .ToList();
        if (numbers.Count == 0)
        {
            string text = (string)page.GetText("text", rect);
            return text.Contains("MISSING") ? "MISSING" : (object?)"None"!;
        }
        WordBlock nearest = numbers.MinBy(w => Math.Min(w.X0 - rect.X0, rect.X1 - w.X1))!;
        return int.Parse(nearest.Text, CultureInfo.InvariantCulture);
    }

    static Rect Shift(Rect r, float left, float top, float right, float bottom) =>
        new(r.X0 + left, r.Y0 + top, r.X1 + right, r.Y1 + bottom);

    static string HtmlEscape(string s) =>
        s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");

    sealed class PageInfo
    {
        public string File { get; set; } = "";
        public int? Folio { get; set; }
        public int PagesInFile { get; set; }
        public float WMm { get; set; }
        public float HMm { get; set; }
    }

    sealed class PairResult
    {
        public int Sheet { get; set; }
        public string Side { get; set; } = "";
        public int Left { get; set; }
        public int Right { get; set; }
        public string? LeftFile { get; set; }
        public string? RightFile { get; set; }
        public List<string> Flags { get; set; } = new();
    }
}
