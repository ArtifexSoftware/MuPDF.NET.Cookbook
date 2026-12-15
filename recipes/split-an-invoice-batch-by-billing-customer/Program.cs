using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using MuPDF.NET;
using MuPDF.NET.Cookbook.Common;

namespace MuPDF.NET.Cookbook.SplitAnInvoiceBatchByBillingCustomer;

internal static class Program
{
    const string Recipe = "split-an-invoice-batch-by-billing-customer";
    const int LineItemsPerPage = 12;
    const string BillToLabel = "BILL TO";

    static readonly Regex InvoiceRe = new(
        @"Invoice[ \t]*(?:No\.?|Number|#)[ \t]*:?[ \t]*([A-Z]{0,4}-?\d+)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);
    static readonly Regex PageRe = new(
        @"Page[ \t]+(\d+)[ \t]+of[ \t]+(\d+)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);
    static readonly Regex StoreRe = new(
        @"Store[ \t]*(?:#|No\.?|Number)[ \t]*:?[ \t]*(\d+)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);
    static readonly HashSet<string> Suffixes = new(StringComparer.Ordinal)
    {
        "ltd", "limited", "inc", "incorporated", "co", "company", "corp", "corporation", "llc", "plc",
    };

    static readonly string[] Northwind = { "14 Harbour Road", "Leeds LS1 4AB" };
    static readonly string[] Bluebell = { "2 Mill Lane", "York YO1 7HH" };
    static readonly string[] Harbor = { "88 Quay Street", "Hull HU1 1AA" };

    static readonly InvoiceSpec[] Batch =
    {
        new() { Number = "INV-10231", Customer = "Northwind Traders Ltd", Address = Northwind, Store = "0417", Items = 8 },
        new() { Number = "INV-10232", Customer = "Bluebell Grocers", Address = Bluebell, Store = "22", Items = 20 },
        new() { Number = "INV-10233", Customer = "Harbor Hardware Co.", Address = Harbor, Store = "108", Items = 5 },
        new() { Number = "INV-10234", Customer = "NORTHWIND TRADERS LTD.", Address = Northwind, Store = "0452", Items = 30 },
        new() { Number = "INV-10235", Customer = "Bluebell Grocers", Address = Bluebell, Store = "", Items = 6 },
        new() { Number = "INV-10236", Customer = "Harbor Hardware Co.", Address = Harbor, Items = 15 },
        new() { Number = "INV-10237", Customer = "Northwind Traders Ltd", Address = Northwind, Store = "N/A", Items = 4 },
        new() { Number = "INV-10238", Customer = "Bluebell Grocers", Address = Bluebell, Store = "31", Items = 9 },
        new() { Number = "INV-10239", Customer = "Harbor Hardware Co.", Address = Harbor, Store = "112", Items = 3 },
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
            const string batchPath = "invoice_batch.pdf";
            MakeBatch(batchPath, Batch);
            using var batch = Document.Open(batchPath);
            Console.WriteLine($"{Rel(batchPath)}: {batch.PageCount} pages");

            for (int i = 0; i < 2; i++)
            {
                using Pixmap pix = batch[i].GetPixmap(dpi: 50);
                pix.Save($"batch_page{i + 1}.png");
            }

            var pages = new List<PageRec>();
            for (int i = 0; i < batch.PageCount; i++)
                pages.Add(ReadPage(batch[i]));
            foreach (PageRec p in pages)
            {
                string pageOf = p.PageNo is int n && p.PageCount is int nPages ? $"{n} of {nPages}" : "?";
                Console.WriteLine(
                    $"{p.BatchPage,3}  {p.Invoice ?? "?",-10} {pageOf,-7} {p.Customer ?? "",-24} {p.Store ?? ""}");
            }

            List<InvoiceRec> invoices = GroupInvoices(pages);
            Console.WriteLine($"{invoices.Count} invoices in {batch.PageCount} pages");
            Console.WriteLine();
            foreach (InvoiceRec inv in invoices)
            {
                string span = inv.BatchPages.Count > 1
                    ? $"{inv.BatchPages[0]}-{inv.BatchPages[^1]}"
                    : inv.BatchPages[0].ToString(CultureInfo.InvariantCulture);
                Console.WriteLine(
                    $"{inv.Invoice,-10} pages {span,-6} {inv.Customer ?? "",-24} store {(string.IsNullOrEmpty(inv.Store) ? "--" : inv.Store),-5} {string.Join("; ", inv.Problems)}");
            }

            var byCustomer = new Dictionary<string, List<InvoiceRec>>();
            var displayName = new Dictionary<string, string>();
            foreach (InvoiceRec inv in invoices)
            {
                string key = inv.Customer != null ? CustomerKey(inv.Customer) : "unknown customer";
                inv.CustomerKey = key;
                displayName.TryAdd(key, inv.Customer ?? "Unknown customer");
                if (!byCustomer.TryGetValue(key, out List<InvoiceRec>? invs))
                {
                    invs = new List<InvoiceRec>();
                    byCustomer[key] = invs;
                }
                invs.Add(inv);
            }

            foreach ((string key, List<InvoiceRec> invs) in byCustomer)
            {
                var spellings = invs.Select(i => i.Customer)
                    .Where(c => !string.IsNullOrEmpty(c))
                    .Distinct()
                    .OrderBy(c => c, StringComparer.Ordinal)
                    .ToList();
                string listed = "[" + string.Join(", ", spellings.Select(s => $"'{s}'")) + "]";
                int pageCount = invs.Sum(i => i.Pages.Count);
                Console.WriteLine(
                    $"{displayName[key],-24} {invs.Count} invoices, {pageCount,2} pages   written as: {listed}");
            }

            Directory.CreateDirectory("invoices_by_customer");
            foreach ((string key, List<InvoiceRec> invs) in byCustomer)
            {
                using var dest = new Document();
                var toc = new List<object>();
                foreach (InvoiceRec inv in invs)
                {
                    int first = inv.BatchPages[0] - 1;
                    int last = inv.BatchPages[^1] - 1;
                    int start = dest.PageCount + 1;
                    dest.InsertPdf(batch, fromPage: first, toPage: last);
                    inv.File = Rel(Path.Combine("invoices_by_customer", Slug(key) + ".pdf"));
                    inv.FilePages = dest.PageCount > start
                        ? $"{start}-{dest.PageCount}"
                        : start.ToString(CultureInfo.InvariantCulture);
                    toc.Add(new object[] { 1, inv.Invoice ?? $"Unidentified page {first + 1}", start });
                }
                dest.SetToc(toc);
                dest.SetMetadata(new Dictionary<string, string> { ["title"] = $"Invoices for {displayName[key]}" });
                string outPath = Path.Combine("invoices_by_customer", Slug(key) + ".pdf");
                dest.Save(outPath, garbage: 3, deflate: 1);
                Console.WriteLine($"{Rel(outPath)}: {invs.Count} invoices, {dest.PageCount} pages");
            }

            List<InvoiceRec> toReview = invoices.Where(inv => inv.Problems.Count > 0).ToList();
            using (var csv = new StreamWriter("review_list.csv", false, new UTF8Encoding(false)))
            {
                csv.WriteLine("invoice,customer,problems,batch_pages,file,file_pages");
                foreach (InvoiceRec inv in toReview)
                {
                    string batchPages = inv.BatchPages.Count > 1
                        ? $"{inv.BatchPages[0]}-{inv.BatchPages[^1]}"
                        : inv.BatchPages[0].ToString(CultureInfo.InvariantCulture);
                    csv.WriteLine(string.Join(",",
                        Csv(inv.Invoice ?? ""),
                        Csv(inv.Customer ?? ""),
                        Csv(string.Join("; ", inv.Problems)),
                        Csv(batchPages),
                        Csv(inv.File),
                        Csv(inv.FilePages)));
                }
            }

            using (var review = new Document())
            {
                var toc = new List<object>();
                foreach (InvoiceRec inv in toReview)
                {
                    toc.Add(new object[]
                    {
                        1,
                        $"{inv.Invoice}: {string.Join("; ", inv.Problems)}",
                        review.PageCount + 1,
                    });
                    review.InsertPdf(
                        batch,
                        fromPage: inv.BatchPages[0] - 1,
                        toPage: inv.BatchPages[^1] - 1);
                }
                review.SetToc(toc);
                review.Save("review.pdf", garbage: 3, deflate: 1);
            }

            Console.WriteLine($"{toReview.Count} of {invoices.Count} invoices need review:");
            foreach (InvoiceRec inv in toReview)
            {
                Console.WriteLine(
                    $"  {inv.Invoice}  {inv.Customer,-22} {string.Join("; ", inv.Problems),-22} {inv.File} p.{inv.FilePages}");
            }

            var batchPagesSeen = pages
                .Select(p => (p.Invoice, p.PageNo))
                .OrderBy(t => t.Invoice, StringComparer.Ordinal)
                .ThenBy(t => t.PageNo)
                .ToList();
            var outputPagesSeen = new List<(string? Invoice, int? PageNo)>();
            foreach ((string key, List<InvoiceRec> invs) in byCustomer)
            {
                string path = Path.Combine("invoices_by_customer", Slug(key) + ".pdf");
                using var doc = Document.Open(path);
                var filePages = new List<PageRec>();
                for (int i = 0; i < doc.PageCount; i++)
                    filePages.Add(ReadPage(doc[i]));
                outputPagesSeen.AddRange(filePages.Select(p => (p.Invoice, p.PageNo)));

                List<InvoiceRec> regrouped = GroupInvoices(filePages);
                if (!regrouped.Select(i => i.Invoice).SequenceEqual(invs.Select(i => i.Invoice)))
                    throw new InvalidOperationException($"{Rel(path)}: invoices out of order");
                foreach (InvoiceRec inv in regrouped)
                {
                    if (inv.Problems.Contains("pages incomplete or out of order"))
                        throw new InvalidOperationException($"{Rel(path)}: {inv.Invoice} split or out of order");
                    if (inv.Customer != null && CustomerKey(inv.Customer) != key)
                        throw new InvalidOperationException($"{Rel(path)}: {inv.Invoice} belongs to another customer");
                }
                Console.WriteLine($"{Rel(path)}: {doc.PageCount} pages, {regrouped.Count} invoices, all whole and in order");
            }

            var outputSorted = outputPagesSeen
                .OrderBy(t => t.Invoice, StringComparer.Ordinal)
                .ThenBy(t => t.PageNo)
                .ToList();
            if (!outputSorted.SequenceEqual(batchPagesSeen))
                throw new InvalidOperationException("some batch pages are missing or duplicated");
            Console.WriteLine();
            Console.WriteLine($"all {batchPagesSeen.Count} batch pages are in exactly one customer file");
        }
        finally
        {
            Directory.SetCurrentDirectory(cwd);
        }

        File.Copy(
            RecipePaths.OutputFile(Recipe, "batch_page1.png"),
            RecipePaths.RecipeFile(Recipe, "batch_page1.png"),
            true);
        File.Copy(
            RecipePaths.OutputFile(Recipe, "batch_page2.png"),
            RecipePaths.RecipeFile(Recipe, "batch_page2.png"),
            true);
    }

    static string Rel(string path) => path.Replace('\\', '/');

    static string Csv(string value)
    {
        if (value.Contains('"') || value.Contains(',') || value.Contains('\n') || value.Contains('\r'))
            return $"\"{value.Replace("\"", "\"\"")}\"";
        return value;
    }

    static void MakeBatch(string path, InvoiceSpec[] invoices)
    {
        using var doc = new Document();
        foreach (InvoiceSpec inv in invoices)
        {
            var items = Enumerable.Range(0, inv.Items)
                .Select(i => ($"Item {i + 1:D2}  Stock code SKU-{4100 + i}", (i % 5 + 1) * 12.5))
                .ToList();
            var chunks = new List<List<(string Desc, double Amount)>>();
            for (int i = 0; i < items.Count; i += LineItemsPerPage)
                chunks.Add(items.GetRange(i, Math.Min(LineItemsPerPage, items.Count - i)));
            for (int n = 0; n < chunks.Count; n++)
            {
                Page page = doc.NewPage();
                page.InsertText(new Point(50, 60), "Fairfield Wholesale Supply", fontName: "hebo", fontSize: 16);
                page.InsertText(new Point(400, 60), $"Invoice No: {inv.Number}", fontName: "hebo", fontSize: 11);
                page.InsertText(new Point(400, 76), "Date: 2026-11-28", fontSize: 10);
                float y = 130;
                if (n == 0)
                {
                    page.InsertText(new Point(50, 110), "BILL TO", fontName: "hebo", fontSize: 9);
                    var lines = new List<string> { inv.Customer };
                    lines.AddRange(inv.Address);
                    for (int k = 0; k < lines.Count; k++)
                        page.InsertText(new Point(50, 126 + 14 * k), lines[k], fontSize: 10);
                    if (inv.HasStoreField)
                        page.InsertText(new Point(400, 110), $"Store #: {inv.Store}", fontSize: 10);
                    page.InsertText(new Point(400, 126), "PO: 7781-" + inv.Number[^3..], fontSize: 10);
                    y = 200;
                }
                else
                {
                    page.InsertText(new Point(50, 110), "Continued from previous page", fontName: "heit", fontSize: 9);
                }
                foreach (var (desc, amount) in chunks[n])
                {
                    page.InsertText(new Point(50, y), desc, fontSize: 10);
                    page.InsertText(new Point(480, y), $"{amount,8:F2}", fontName: "cour", fontSize: 10);
                    y += 18;
                }
                page.InsertText(new Point(270, 810), $"Page {n + 1} of {chunks.Count}", fontSize: 9);
            }
        }
        doc.Save(path, garbage: 3, deflate: 1);
    }

    static string? BillTo(Page page)
    {
        List<Rect> hits = page.SearchForRects(BillToLabel);
        if (hits.Count == 0)
            return null;
        Rect label = hits[0];
        var below = new Rect(label.X0, label.Y1, label.X0 + 250, label.Y1 + 20);
        string[] lines = ((string)page.GetText("text", below)).Split('\n');
        if (lines.Length == 0)
            return null;
        string line = lines[0].Trim();
        return line.Length == 0 ? null : line;
    }

    static PageRec ReadPage(Page page)
    {
        string text = (string)page.GetText("text", sort: true);
        Match invoice = InvoiceRe.Match(text);
        Match pageNo = PageRe.Match(text);
        Match store = StoreRe.Match(text);
        return new PageRec
        {
            BatchPage = page.Number + 1,
            Invoice = invoice.Success ? invoice.Groups[1].Value : null,
            PageNo = pageNo.Success ? int.Parse(pageNo.Groups[1].Value, CultureInfo.InvariantCulture) : null,
            PageCount = pageNo.Success ? int.Parse(pageNo.Groups[2].Value, CultureInfo.InvariantCulture) : null,
            Customer = BillTo(page),
            Store = store.Success ? store.Groups[1].Value : null,
        };
    }

    static List<InvoiceRec> GroupInvoices(List<PageRec> pages)
    {
        var invoices = new List<InvoiceRec>();
        foreach (PageRec p in pages)
        {
            InvoiceRec? current = invoices.Count > 0 ? invoices[^1] : null;
            bool continues = current != null
                && p.Invoice != null
                && p.Invoice == current.Invoice
                && p.PageNo != 1;
            if (continues)
                current!.Pages.Add(p);
            else
                invoices.Add(new InvoiceRec { Invoice = p.Invoice, Pages = { p } });
        }

        foreach (InvoiceRec inv in invoices)
        {
            List<PageRec> ps = inv.Pages;
            inv.BatchPages = ps.Select(p => p.BatchPage).ToList();
            inv.Customer = ps.Select(p => p.Customer).FirstOrDefault(c => !string.IsNullOrEmpty(c));
            inv.Store = ps.Select(p => p.Store).FirstOrDefault(s => !string.IsNullOrEmpty(s));
            var expected = Enumerable.Range(1, ps[0].PageCount ?? 0).ToList();
            var problems = new List<string>();
            if (inv.Invoice == null)
                problems.Add("page not identified");
            if (!ps.Select(p => p.PageNo).SequenceEqual(expected.Select(n => (int?)n))
                || ps.Any(p => p.PageCount != ps.Count))
                problems.Add("pages incomplete or out of order");
            if (inv.Customer == null)
                problems.Add("billing customer missing");
            if (inv.Store == null)
                problems.Add("store number missing");
            inv.Problems = problems;
        }
        return invoices;
    }

    static string CustomerKey(string name)
    {
        var words = Regex.Replace(name.ToLowerInvariant(), @"[^\w\s]", " ")
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .ToList();
        while (words.Count > 1 && Suffixes.Contains(words[^1]))
            words.RemoveAt(words.Count - 1);
        return string.Join(" ", words);
    }

    static string Slug(string text) =>
        Regex.Replace(text.ToLowerInvariant(), @"[^a-z0-9]+", "-").Trim('-');

    sealed class InvoiceSpec
    {
        public string Number = "";
        public string Customer = "";
        public string[] Address = Array.Empty<string>();
        public string? Store;
        public int Items;
        public bool HasStoreField => Store != null;
    }

    sealed class PageRec
    {
        public int BatchPage;
        public string? Invoice;
        public int? PageNo;
        public int? PageCount;
        public string? Customer;
        public string? Store;
    }

    sealed class InvoiceRec
    {
        public string? Invoice;
        public List<PageRec> Pages = new();
        public List<int> BatchPages = new();
        public string? Customer;
        public string? Store;
        public List<string> Problems = new();
        public string CustomerKey = "";
        public string File = "";
        public string FilePages = "";
    }
}
