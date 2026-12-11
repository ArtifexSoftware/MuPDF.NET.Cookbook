using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using MuPDF.NET;
using MuPDF.NET.Cookbook.Common;

namespace MuPDF.NET.Cookbook.BuildLegalExhibitFromMemoCitations;

internal static class Program
{
    const string Recipe = "build-a-legal-exhibit-from-memo-citations";
    const string Letters = "ABCDEFGHIJKLMNOPQRSTUVWXYZ";
    static readonly float[] Blue = { 0f, 0.25f, 0.75f };
    static readonly float[] Red = { 0.8f, 0f, 0f };
    static readonly float[] Grey = { 0.4f, 0.4f, 0.4f };
    static readonly Regex Cite = new(@"\""([^\""]+)\""\s*\(([^)]+)\)", RegexOptions.Compiled);

    static readonly Dictionary<string, string> Sources = new()
    {
        ["Agreement"] = "agreement.pdf",
        ["Hart Email"] = "hart_email.pdf",
    };

    static readonly Dictionary<string, Func<Citation, string>> Flag = new()
    {
        ["multiple matches"] = c => $"{c.Matches} matches",
        ["wrong source"] = c => "wrong source",
        ["not found"] = _ => "NOT FOUND",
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
            MakeSamples();
            using var memo = Document.Open("memo.pdf");
            var docs = Sources.ToDictionary(kv => kv.Key, kv => Document.Open(kv.Value));
            try
            {
                List<Citation> citations = ExtractCitations(memo);
                foreach (Citation c in citations)
                    Console.WriteLine($"{c.N}. ({c.Source}) \"{c.Quote}\"");

                citations = citations.Select(c => Check(c, docs)).ToList();
                foreach (Citation c in citations)
                    Console.WriteLine($"{c.N}  {c.Status,-17} {FoundAt(c),-38} {Trunc(c.Quote, 45)}");

                Dictionary<string, Exhibit> exhibits = AssignExhibits(citations);
                var (bundle, indexPage, where) = BuildBundle(memo, docs, exhibits);
                using (bundle)
                {
                    foreach (var kv in where)
                        Console.WriteLine($"Exhibit {kv.Value.Label}: {kv.Key.Source} page {kv.Key.Page + 1} -> bundle page {kv.Value.Target + 1}");

                    LinkCitations(bundle, citations, where);
                    FillIndex(bundle[indexPage], citations);
                    bundle.Save("memo_with_exhibits.pdf", garbage: 3, deflate: 1);
                    Console.WriteLine($"memo_with_exhibits.pdf: {bundle.PageCount} pages");
                    foreach (Citation c in citations)
                        Console.WriteLine($"{c.N}  Ex. {c.Exhibit ?? "-",-4} {c.Status,-17} {Trunc(c.Quote, 50)}");

                    int exhibitPage = where[new HitKey("Agreement", 1)].Target;
                    foreach (var (pno, name) in new[] { (0, "memo_preview.png"), (indexPage, "index_preview.png"), (exhibitPage, "exhibit_preview.png") })
                    {
                        using Page page = bundle[pno];
                        using Pixmap pix = page.GetPixmap(dpi: 60);
                        pix.Save(name);
                    }
                }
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

        foreach (string name in new[] { "memo_preview.png", "index_preview.png", "exhibit_preview.png" })
            File.Copy(RecipePaths.OutputFile(Recipe, name), RecipePaths.RecipeFile(Recipe, name), true);
        Console.WriteLine($"Saved: {RecipePaths.OutputFile(Recipe, "memo_with_exhibits.pdf")}");
    }

    static string Trunc(string text, int n) => text.Length <= n ? text : text[..n];

    static void MakePdf(string path, params string[] pages)
    {
        using var doc = new Document();
        foreach (string text in pages)
        {
            Page page = doc.NewPage();
            page.InsertFont("helv");
            if (page.InsertTextbox(new Rect(72, 72, 523, 770), text, fontSize: 11, fontName: "helv") < 0)
                throw new InvalidOperationException($"text does not fit on a page of {path}");
        }
        doc.Save(path);
    }

    static void MakeSamples()
    {
        MakePdf("agreement.pdf",
            """
            MASTER SUPPLY AGREEMENT

            This Master Supply Agreement (the "Agreement") is made between Northwind Components Ltd. ("Supplier") and Halden Robotics Inc. ("Buyer").

            1. Definitions

            1.1 "Products" means the servo motor assemblies listed in Schedule A.

            1.2 "Purchase Order Date" means the date on which Buyer issues a Purchase Order.

            1.3 "Delivery Date" means the date by which Products must be delivered under section 2.3.
            """,
            """
            2. Orders and Delivery

            2.1 Buyer may order Products by issuing a written Purchase Order.

            2.2 Supplier shall confirm each Purchase Order within five (5) business days.

            2.3 Supplier shall deliver all Products within forty-five (45) days of the Purchase Order Date.

            2.4 Time is of the essence with respect to all delivery obligations under this Agreement.
            """,
            """
            3. Price and Payment

            3.1 Buyer shall pay each invoice within thirty (30) days of receipt.

            4. Late Delivery

            4.1 If Supplier fails to deliver Products by the Delivery Date, Buyer may cancel the affected Purchase Order without liability and recover any amounts prepaid.

            4.2 Supplier shall notify Buyer promptly of any expected delay and propose a revised Delivery Date.
            """,
            """
            12. General

            12.1 This Agreement is governed by the laws of the State of Delaware.

            12.2 Notices under this Agreement must be given in writing.

            12.3 Time is of the essence with respect to all delivery obligations under this Agreement.

            12.4 This Agreement is the entire agreement between the parties.
            """);

        MakePdf("hart_email.pdf",
            """
            From: Dana Hart, Procurement, Halden Robotics
            To: Order Desk, Northwind Components
            Date: 14 March 2026
            Subject: Purchase Order 4471

            Purchase Order 4471 was issued on 15 January 2026. The forty-five day delivery period ended on 1 March 2026, and the shipment has not arrived and no revised date has been provided.

            Under section 4.1 of the Agreement, if Supplier fails to deliver Products by the Delivery Date, Buyer may cancel the affected Purchase Order without liability and recover any amounts prepaid.
            """,
            """
            Accordingly, we are cancelling Purchase Order 4471 effective immediately. Please refund the prepayment of $84,000 within ten business days.

            Regards,
            Dana Hart
            """);

        MakePdf("memo.pdf",
            """
            MEMORANDUM

            To: Litigation team
            From: Associate
            Date: 20 March 2026
            Re: Halden Robotics v. Northwind Components, cancellation of Purchase Order 4471

            1. The delivery deadline. The Agreement requires that Supplier "shall deliver all Products within forty-five (45) days of the Purchase Order Date" (Agreement). It adds that "Time is of the essence with respect to all delivery obligations under this Agreement" (Agreement).

            2. The right to cancel. If a delivery is late, "Buyer may cancel the affected Purchase Order without liability and recover any amounts prepaid" (Agreement).

            3. Notice of cancellation. Halden's procurement lead wrote that "the shipment has not arrived and no revised date has been provided" (Hart Email). She then confirmed that "we are cancelling Purchase Order 4471 effective immediately" (Hart Email).

            4. Northwind's position. Northwind is expected to argue that it had "sixty (60) days to deliver" (Agreement).
            """);
    }

    static List<Quad> Locate(Page page, string quote)
    {
        string text = string.Join(" ", quote.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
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

    static int CountOnPage(Page page, string quote)
    {
        string text = string.Join(" ", ((string)page.GetText("text", flags: Constants.TextFlagsText | Constants.TEXT_DEHYPHENATE)).Split());
        return text.ToLowerInvariant().Split(string.Join(" ", quote.Split()).ToLowerInvariant()).Length - 1;
    }

    static List<Hit> FindEverywhere(Dictionary<string, Document> docs, string quote)
    {
        var hits = new List<Hit>();
        foreach ((string source, Document doc) in docs)
        {
            for (int pno = 0; pno < doc.PageCount; pno++)
            {
                using Page page = doc[pno];
                List<Quad> quads = Locate(page, quote);
                if (quads.Count == 0)
                    continue;
                hits.Add(new Hit
                {
                    Source = source,
                    Page = pno,
                    Quads = quads,
                    Count = Math.Max(1, CountOnPage(page, quote)),
                });
            }
        }
        return hits;
    }

    static List<Citation> ExtractCitations(Document memo)
    {
        var citations = new List<Citation>();
        for (int pno = 0; pno < memo.PageCount; pno++)
        {
            using Page page = memo[pno];
            string text = string.Join(" ", ((string)page.GetText()).Split());
            foreach (Match m in Cite.Matches(text))
            {
                citations.Add(new Citation
                {
                    N = citations.Count + 1,
                    Quote = m.Groups[1].Value,
                    Source = m.Groups[2].Value,
                    MemoPage = pno,
                });
            }
        }
        return citations;
    }

    static Citation Check(Citation citation, Dictionary<string, Document> docs)
    {
        List<Hit> hits = FindEverywhere(docs, citation.Quote);
        List<Hit> inCited = hits.Where(h => h.Source == citation.Source).ToList();
        int matches = hits.Sum(h => h.Count);
        string status = hits.Count == 0 ? "not found"
            : inCited.Count == 0 ? "wrong source"
            : matches > 1 ? "multiple matches"
            : "ok";
        citation.Hits = hits;
        citation.Matches = matches;
        citation.Hit = inCited.Count > 0 ? inCited[0] : hits.Count > 0 ? hits[0] : null;
        citation.Status = status;
        return citation;
    }

    static string FoundAt(Citation c)
    {
        if (c.Hits.Count == 0)
            return "-";
        return string.Join(", ", c.Hits.Select(h =>
            $"{h.Source} p.{h.Page + 1}" + (h.Count > 1 ? $" (x{h.Count})" : "")));
    }

    static Dictionary<string, Exhibit> AssignExhibits(List<Citation> citations)
    {
        var exhibits = new Dictionary<string, Exhibit>();
        foreach (Citation c in citations)
        {
            if (c.Hit == null)
                continue;
            if (!exhibits.TryGetValue(c.Hit.Source, out Exhibit? ex))
            {
                ex = new Exhibit { Letter = Letters[exhibits.Count].ToString(), Pages = new SortedSet<int>() };
                exhibits[c.Hit.Source] = ex;
            }
            ex.Pages.Add(c.Hit.Page);
        }
        return exhibits;
    }

    static void Link(Page page, Rect rect, int target, float y = 0)
    {
        page.InsertLinkVoid(new Dictionary<string, object>
        {
            ["kind"] = Constants.LINK_GOTO,
            ["from"] = rect,
            ["page"] = target,
            ["to"] = new Point(0, y),
            ["zoom"] = 0,
        });
    }

    static void SlipSheet(Page page, string letter, string source, int nPages)
    {
        page.InsertFont("hebo");
        page.InsertFont("helv");
        page.InsertText(new Point(72, 380), $"EXHIBIT {letter}", fontSize: 40, fontName: "hebo", fill: new[] { 0f, 0f, 0f });
        page.InsertText(new Point(72, 415), source, fontSize: 16, fontName: "helv", fill: new[] { 0f, 0f, 0f });
        string s = nPages != 1 ? "s" : "";
        page.InsertText(new Point(72, 440), $"{nPages} cited page{s} from {Sources[source]}", fontSize: 11, fontName: "helv", fill: Grey);
    }

    static void Stamp(Page page, string label, string source, int pno)
    {
        page.InsertFont("hebo");
        page.InsertFont("helv");
        float w = page.Rect.Width, h = page.Rect.Height;
        string tag = $"EXHIBIT {label}";
        float tw = Utils.GetTextLength(tag, fontName: "hebo", fontSize: 10);
        var box = new Rect(w - 48 - tw, 24, w - 36, 44);
        page.DrawRect(box, color: Blue, width: 1);
        page.InsertText(new Point(box.X0 + 6, box.Y1 - 6), tag, fontSize: 10, fontName: "hebo", fill: Blue);
        page.InsertText(new Point(36, h - 24), $"{source}: page {pno + 1} of {Sources[source]}", fontSize: 8, fontName: "helv", fill: Grey);
        const string back = "Back to memo";
        float bw = Utils.GetTextLength(back, fontName: "helv", fontSize: 8);
        page.InsertText(new Point(w - 36 - bw, h - 24), back, fontSize: 8, fontName: "helv", fill: Blue);
        Link(page, new Rect(w - 36 - bw, h - 34, w - 36, h - 20), 0);
    }

    static (Document Bundle, int IndexPage, Dictionary<HitKey, ExhibitLoc> Where) BuildBundle(
        Document memo,
        Dictionary<string, Document> docs,
        Dictionary<string, Exhibit> exhibits)
    {
        var bundle = new Document();
        bundle.InsertPdf(memo);
        int indexPage = bundle.NewPage().Number;
        var toc = new List<object>
        {
            new List<object> { 1, "Memo", 1 },
            new List<object> { 1, "Citation index", indexPage + 1 },
        };
        var where = new Dictionary<HitKey, ExhibitLoc>();
        foreach ((string source, Exhibit ex) in exhibits)
        {
            Page slip = bundle.NewPage();
            SlipSheet(slip, ex.Letter, source, ex.Pages.Count);
            toc.Add(new List<object> { 1, $"Exhibit {ex.Letter}: {source}", slip.Number + 1 });
            int i = 1;
            foreach (int pno in ex.Pages)
            {
                bundle.InsertPdf(docs[source], fromPage: pno, toPage: pno);
                int target = bundle.PageCount - 1;
                string label = $"{ex.Letter}-{i}";
                where[new HitKey(source, pno)] = new ExhibitLoc(target, label);
                Stamp(bundle[target], label, source, pno);
                toc.Add(new List<object> { 2, $"{label}: {source}, page {pno + 1}", target + 1 });
                i++;
            }
        }
        bundle.SetToc(toc);
        return (bundle, indexPage, where);
    }

    static void MarginLabel(Page page, float y, string text, float[] color, List<float> used, int? target = null)
    {
        page.InsertFont("helv");
        while (used.Any(u => Math.Abs(y - u) < 9))
            y += 9;
        used.Add(y);
        float x = page.Rect.Width - 66;
        page.InsertText(new Point(x, y), text, fontSize: 7.5f, fontName: "helv", fill: color);
        if (target != null)
            Link(page, new Rect(x, y - 8, x + 60, y + 2), target.Value);
    }

    static string Explain(Citation c)
    {
        if (c.Status == "not found")
            return $"Not found in any source document. Check the quote against {c.Source}.";
        string linked = $"Linked to {c.Hit!.Source} p.{c.Hit.Page + 1} (Exhibit {c.Exhibit}).";
        if (c.Status == "wrong source")
            return $"Not in {c.Source}; found in {FoundAt(c)}. {linked}";
        if (c.Status == "multiple matches")
            return $"Quote appears {c.Matches} times: {FoundAt(c)}. {linked} Check which passage is meant.";
        return linked;
    }

    static List<Rect> MemoRects(Page page, string quote)
    {
        List<Rect> rects = page.SearchForRects(quote, maxHits: 32);
        if (rects.Count > 0)
            return rects;
        rects = Locate(page, quote).Select(q => q.Rect).ToList();
        if (rects.Count == 0)
            rects.Add(new Rect(72, 100, 523, 114));
        return rects;
    }

    static void LinkCitations(Document bundle, List<Citation> citations, Dictionary<HitKey, ExhibitLoc> where)
    {
        var used = new Dictionary<int, List<float>>();
        foreach (Citation c in citations)
        {
            using Page page = bundle[c.MemoPage];
            List<Rect> rects = MemoRects(page, c.Quote);
            List<float> labelsHere = used.GetValueOrDefault(page.Number) ?? new List<float>();
            used[page.Number] = labelsHere;
            Annot annot;
            if (c.Hit != null)
            {
                ExhibitLoc loc = where[new HitKey(c.Hit.Source, c.Hit.Page)];
                c.Target = loc.Target;
                c.Exhibit = loc.Label;
                float y = Math.Max(0, c.Hit.Quads[0].Rect.Y0 - 36);
                foreach (Rect r in rects)
                    Link(page, r, c.Target.Value, y);
                annot = page.AddUnderlineAnnot(rects);
                annot.SetColors(stroke: Blue);
                MarginLabel(page, rects[^1].Y1 - 2, $"Ex. {c.Exhibit}", Blue, labelsHere, c.Target);
                using Page exPage = bundle[c.Target.Value];
                Annot exAnnot = exPage.AddHighlightAnnot(c.Hit.Quads);
                exAnnot.SetInfo(content: $"Memo citation {c.N}");
                exAnnot.Update();
            }
            else
            {
                annot = page.AddSquigglyAnnot(rects);
                annot.SetColors(stroke: Red);
            }
            if (c.Status != "ok")
                MarginLabel(page, rects[^1].Y1 - 2, Flag[c.Status](c), Red, labelsHere);
            annot.SetInfo(content: $"Citation {c.N}: {Explain(c)}");
            annot.Update();
        }
    }

    static string Fit(string text, float width, float size = 9)
    {
        if (Utils.GetTextLength(text, fontSize: size) <= width)
            return text;
        while (Utils.GetTextLength(text + "...", fontSize: size) > width)
            text = text[..^1];
        return text.TrimEnd() + "...";
    }

    static void FillIndex(Page page, List<Citation> citations)
    {
        page.InsertFont("hebo");
        page.InsertFont("helv");
        int flagged = citations.Count(c => c.Status != "ok");
        page.InsertText(new Point(72, 72), "Citation index", fontSize: 18, fontName: "hebo", fill: new[] { 0f, 0f, 0f });
        page.InsertText(
            new Point(72, 92),
            $"{citations.Count} quotations checked, {flagged} flagged for review. Click a row to open its exhibit page.",
            fontSize: 9, fontName: "helv", fill: Grey);
        var cols = new Dictionary<string, float>
        {
            ["#"] = 72, ["Quotation"] = 90, ["Cited"] = 330, ["Exhibit"] = 400, ["Status"] = 450,
        };
        foreach ((string name, float x) in cols)
            page.InsertText(new Point(x, 122), name, fontSize: 9, fontName: "hebo", fill: new[] { 0f, 0f, 0f });
        page.DrawLine(new Point(72, 127), new Point(523, 127), color: Grey, width: 0.5f);
        float y = 144;
        foreach (Citation c in citations)
        {
            float[] color = c.Status == "ok" ? new[] { 0f, 0f, 0f } : Red;
            page.InsertText(new Point(cols["#"], y), c.N.ToString(CultureInfo.InvariantCulture), fontSize: 9, fontName: "helv", fill: color);
            page.InsertText(new Point(cols["Quotation"], y), Fit($"\"{c.Quote}\"", 232), fontSize: 9, fontName: "helv", fill: color);
            page.InsertText(new Point(cols["Quotation"], y + 11), Fit($"Found: {FoundAt(c)}", 232, 7.5f), fontSize: 7.5f, fontName: "helv", fill: Grey);
            page.InsertText(new Point(cols["Cited"], y), c.Source, fontSize: 9, fontName: "helv", fill: color);
            page.InsertText(new Point(cols["Exhibit"], y), c.Exhibit ?? "-", fontSize: 9, fontName: "helv", fill: Blue);
            string status = c.Status == "ok" ? "ok" : Flag[c.Status](c);
            page.InsertText(new Point(cols["Status"], y), status, fontSize: 9, fontName: "helv", fill: color);
            Link(page, new Rect(72, y - 10, 523, y + 14), c.Target ?? c.MemoPage);
            y += 30;
            if (y >= page.Rect.Height - 72)
                throw new InvalidOperationException("more citations than fit on one index page");
        }
    }

    sealed class Citation
    {
        public required int N { get; init; }
        public required string Quote { get; init; }
        public required string Source { get; init; }
        public required int MemoPage { get; init; }
        public List<Hit> Hits { get; set; } = new();
        public int Matches { get; set; }
        public Hit? Hit { get; set; }
        public string Status { get; set; } = "";
        public int? Target { get; set; }
        public string? Exhibit { get; set; }
    }

    sealed class Hit
    {
        public required string Source { get; init; }
        public required int Page { get; init; }
        public required List<Quad> Quads { get; init; }
        public required int Count { get; init; }
    }

    sealed class Exhibit
    {
        public required string Letter { get; init; }
        public required SortedSet<int> Pages { get; init; }
    }

    readonly record struct HitKey(string Source, int Page);
    readonly record struct ExhibitLoc(int Target, string Label);
}
