using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using MuPDF.NET;
using MuPDF.NET.Cookbook.Common;

namespace MuPDF.NET.Cookbook.DeliverOnlyThePagesACustomerBought;

internal static class Program
{
    const string Recipe = "deliver-only-the-pages-a-customer-bought";
    const float LicenseY = 832;
    static readonly float[] Navy = { 0.1f, 0.2f, 0.4f };
    static readonly float[] Gray = { 0.45f, 0.45f, 0.45f };
    static readonly Rect Header = new(0, 0, 10000, 70);
    static readonly Regex CodeMention = new(@"WP-\d{4}", RegexOptions.CultureInvariant);
    static readonly Regex CodeRe = new(@"\b(WP-\d{4})\b(?:\s*·\s*(.+))?", RegexOptions.CultureInvariant);
    static readonly Regex SheetRe = new(@"Sheet\s+(\d+)\s+of\s+(\d+)", RegexOptions.CultureInvariant);
    static readonly Regex NormalizeRe = new(@"^WP[\s-]?(\d{4})(?:-PDF)?$", RegexOptions.CultureInvariant);

    static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    static readonly Dictionary<string, (string Code, string Name, int Sheets, string Note)[]> Volumes = new()
    {
        ["plans_vol1.pdf"] = new[]
        {
            ("WP-1201", "Shaker side table", 2, ""),
            ("WP-1202", "Garden bench", 3, ""),
            ("WP-1203", "Floating wall shelf", 1, "Pairs well with the WP-1205 step stool."),
            ("WP-1204", "Tool chest", 2, ""),
        },
        ["plans_vol2.pdf"] = new[]
        {
            ("WP-1205", "Step stool", 1, "A good first project before the WP-1207 workbench."),
            ("WP-1206", "Bookcase", 3, ""),
            ("WP-1207", "Workbench", 2, ""),
        },
    };

    static readonly List<string> Collection = Volumes.Keys.ToList();

    static readonly ShopOrder[] SeedOrders =
    {
        new()
        {
            Order = "ORD-5531", Customer = "Rivera Joinery",
            Items = new List<string> { "WP-1202", "wp1206", "WP 1203", "WP-1204-PDF" },
        },
        new()
        {
            Order = "ORD-5532", Customer = "Ana Kowalczyk",
            Items = new List<string> { "WP-1205", "WP-1260", "WP-1207", "WP-1207" },
        },
    };

    static readonly Dictionary<(string Order, string Raw), string> Decisions = new()
    {
        [("ORD-5532", "WP-1260")] = "WP-1206",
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
            MakeVolume("plans_vol1.pdf", "Hollow Oak Plans, Volume 1", Volumes["plans_vol1.pdf"]);
            MakeVolume("plans_vol2.pdf", "Hollow Oak Plans, Volume 2", Volumes["plans_vol2.pdf"]);

            File.WriteAllText("orders.json", JsonSerializer.Serialize(SeedOrders, JsonOpts), new UTF8Encoding(false));

            using (var vol = Document.Open("plans_vol1.pdf"))
                Console.WriteLine($"{vol.PageCount} pages in plans_vol1.pdf; search_for('WP-1205') on pages {PyList(HitPages(vol, "WP-1205"))}");
            using (var vol = Document.Open("plans_vol2.pdf"))
                Console.WriteLine($"{vol.PageCount} pages in plans_vol2.pdf; search_for('WP-1205') on pages {PyList(HitPages(vol, "WP-1205"))}");

            var (index, indexProblems) = IndexCollection(Collection);
            foreach (var (code, entry) in index.OrderBy(kv => kv.Key, StringComparer.Ordinal))
            {
                string pages = entry.First == entry.Last
                    ? $"{entry.First + 1}"
                    : $"{entry.First + 1}-{entry.Last + 1}";
                Console.WriteLine($"{code}  {entry.Name,-20} {entry.File}  pages {pages}");
            }
            Console.WriteLine("problems: " + (indexProblems.Count == 0 ? "none" : FormatDict(indexProblems)));

            List<ShopOrder> orders = JsonSerializer.Deserialize<List<ShopOrder>>(File.ReadAllText("orders.json"), JsonOpts)!;
            List<CheckedOrder> firstCheck = orders.Select(o => CheckOrder(o, index, indexProblems)).ToList();
            foreach (CheckedOrder order in firstCheck)
            {
                Console.WriteLine($"{order.Order}  {order.Customer}: {(order.Release ? "release" : "HOLD")}");
                foreach (var (raw, code, status) in order.Lines)
                    Console.WriteLine($"   {$"'{raw}'",-16} -> {code,-9} {status}");
                foreach (string flag in order.Flags)
                    Console.WriteLine($"   flag: {flag}");
                foreach (string note in order.Notes)
                    Console.WriteLine($"   note: {note}");
            }

            List<CheckedOrder> checkedOrders = orders
                .Select(o => CheckOrder(ApplyDecisions(o), index, indexProblems))
                .ToList();
            var held = checkedOrders
                .Where(o => !o.Release)
                .Select(o => new { o.Order, o.Customer, o.Flags })
                .ToList();
            File.WriteAllText("held_orders.json", JsonSerializer.Serialize(held, JsonOpts), new UTF8Encoding(false));

            foreach (CheckedOrder order in checkedOrders)
                Console.WriteLine($"{order.Order}: {(order.Release ? "release" : "HOLD")}  products {PyList(order.Products)}");
            Console.WriteLine($"held orders: {held.Count}");

            Directory.CreateDirectory("delivery");
            var deliveries = new List<(CheckedOrder Order, string Path, List<Placed> Placed)>();
            foreach (CheckedOrder order in checkedOrders)
            {
                if (!order.Release)
                    continue;
                var (path, placed) = BuildDelivery(order, index);
                deliveries.Add((order, path, placed));
                int links = 0;
                using (var doc = Document.Open(path))
                {
                    foreach (Page page in doc)
                        links += page.GetLinks().Count;
                }
                Console.WriteLine($"{Rel(path)}: {placed.Count} products, {placed[^1].Last + 1} pages, {links} links");
            }

            string previewPath = deliveries[0].Path;
            using (var doc = Document.Open(previewPath))
            using (var preview = new Document())
            {
                Page sheet = preview.NewPage(width: 2 * 298 + 30, height: 421 + 20);
                for (int i = 0; i < 2; i++)
                {
                    var cell = new Rect(10 + i * 308, 10, 308 + i * 308, 431);
                    using Pixmap pagePix = doc[i].GetPixmap(dpi: 100);
                    sheet.InsertImage(cell, pixmap: pagePix);
                    sheet.DrawRect(cell, color: Gray, width: 0.5f);
                }
                using Pixmap previewPix = sheet.GetPixmap(dpi: 110);
                previewPix.Save("delivery_preview.png");
            }

            bool allOk = true;
            foreach (var (order, path, _) in deliveries)
            {
                var (problems, nPages) = CheckDelivery(order, path, index);
                allOk &= problems.Count == 0;
                Console.WriteLine($"{Rel(path)}: {(problems.Count == 0 ? "ready to release" : "FAILED")} ({nPages} pages, products {PyList(order.Products)})");
                foreach (string p in problems)
                    Console.WriteLine($"   - {p}");
            }
            if (!allOk)
                throw new InvalidOperationException("a delivery file failed its check");

            CheckedOrder naiveOrder = deliveries[1].Order;
            NaiveDelivery(naiveOrder, "naive_ORD-5532.pdf");
            var (naiveProblems, naivePages) = CheckDelivery(naiveOrder, "naive_ORD-5532.pdf", index);
            Console.WriteLine($"naive_ORD-5532.pdf: {naivePages} pages, {naiveProblems.Count} problems");
            foreach (string p in naiveProblems)
                Console.WriteLine($"   - {p}");
        }
        finally
        {
            Directory.SetCurrentDirectory(cwd);
        }

        File.Copy(
            RecipePaths.OutputFile(Recipe, "delivery_preview.png"),
            RecipePaths.RecipeFile(Recipe, "delivery_preview.png"),
            true);
    }

    static string Rel(string path) => path.Replace('\\', '/');

    static string PyList(IEnumerable<string> items) =>
        "[" + string.Join(", ", items.Select(s => $"'{s}'")) + "]";

    static string PyList(IEnumerable<int> items) =>
        "[" + string.Join(", ", items) + "]";

    static string FormatDict(Dictionary<string, string> d) =>
        "{" + string.Join(", ", d.OrderBy(kv => kv.Key, StringComparer.Ordinal)
            .Select(kv => $"'{kv.Key}': '{kv.Value}'")) + "}";

    static List<int> HitPages(Document vol, string needle)
    {
        var pages = new List<int>();
        foreach (Page page in vol)
        {
            if (page.SearchFor(needle).Count > 0)
                pages.Add(page.Number + 1);
        }
        return pages;
    }

    static void MakeVolume(string path, string title, (string Code, string Name, int Sheets, string Note)[] plans)
    {
        using var doc = new Document();
        doc.NewPage();
        int nextPage = 1;
        var entries = new List<(float Y, string Text, int Target)>();
        var firstPage = new Dictionary<string, int>();
        var notes = new List<(int Number, string Note)>();
        for (int i = 0; i < plans.Length; i++)
        {
            var (code, name, sheets, note) = plans[i];
            float y = 160 + i * 24;
            entries.Add((y, $"{code}   {name}", nextPage));
            firstPage[code] = nextPage;
            nextPage += sheets;
            for (int sheet = 1; sheet <= sheets; sheet++)
            {
                Page page = doc.NewPage();
                page.InsertText(new Point(60, 50), $"{code}  ·  {name}", fontName: "hebo", fontSize: 11, fill: Navy);
                page.InsertText(new Point(450, 50), $"Sheet {sheet} of {sheets}", fontName: "helv", fontSize: 10, fill: Gray);
                page.DrawLine(new Point(60, 60), new Point(535, 60), color: Gray, width: 0.5f);
                for (int k = 0; k < sheet + 1; k++)
                {
                    var r = new Rect(90 + k * 60, 140 + k * 70, 330 + k * 40, 260 + k * 70);
                    page.DrawRect(r, color: Navy, width: 1.2f);
                    page.InsertText(new Point(r.X0, r.Y1 + 14), $"{(int)(r.Width * 3)} mm", fontName: "helv", fontSize: 8, fill: Gray);
                }
                page.InsertText(new Point(60, 700),
                    $"Cut list and assembly notes for the {name.ToLowerInvariant()}, sheet {sheet}.",
                    fontName: "helv", fontSize: 10);
                if (!string.IsNullOrEmpty(note) && sheet == 1)
                {
                    page.InsertText(new Point(60, 720), note, fontName: "helv", fontSize: 10);
                    notes.Add((page.Number, note));
                }
                page.InsertText(new Point(60, 815), $"{title}  ·  © Hollow Oak Plans", fontName: "helv", fontSize: 7, fill: Gray);
            }
        }

        Page contents = doc[0];
        contents.InsertText(new Point(60, 90), title, fontName: "hebo", fontSize: 22, fill: Navy);
        contents.InsertText(new Point(60, 120), "Contents", fontName: "helv", fontSize: 12, fill: Gray);
        foreach (var (y, text, target) in entries)
        {
            contents.InsertText(new Point(60, y), text, fontName: "helv", fontSize: 11);
            contents.InsertText(new Point(470, y), $"page {target + 1}", fontName: "helv", fontSize: 11, fill: Gray);
            contents.InsertLink(new Dictionary<string, object>
            {
                ["kind"] = Constants.LINK_GOTO,
                ["from"] = new Rect(60, y - 11, 535, y + 3),
                ["page"] = target,
                ["to"] = new Point(0, 0),
            });
        }
        foreach (var (number, note) in notes)
        {
            Match mentioned = CodeMention.Match(note);
            if (!mentioned.Success || !firstPage.ContainsKey(mentioned.Value))
                continue;
            Page page = doc[number];
            Rect rect = page.SearchForRects(mentioned.Value)[0];
            page.InsertLink(new Dictionary<string, object>
            {
                ["kind"] = Constants.LINK_GOTO,
                ["from"] = rect,
                ["page"] = firstPage[mentioned.Value],
                ["to"] = new Point(0, 0),
            });
        }
        doc.SetMetadata(new Dictionary<string, string> { ["title"] = title, ["author"] = "Hollow Oak Plans" });
        doc.Save(path, garbage: 3, deflate: 1);
    }

    static (string Code, int Sheet, int Of, string Name)? ReadHeader(Page page)
    {
        string text = (string)page.GetText("text", Header & page.Rect);
        Match codeMatch = CodeRe.Match(text);
        Match sheetMatch = SheetRe.Match(text);
        if (!codeMatch.Success || !sheetMatch.Success)
            return null;
        string name = codeMatch.Groups[2].Success ? codeMatch.Groups[2].Value.Trim() : "";
        return (codeMatch.Groups[1].Value, int.Parse(sheetMatch.Groups[1].Value, CultureInfo.InvariantCulture),
            int.Parse(sheetMatch.Groups[2].Value, CultureInfo.InvariantCulture), name);
    }

    static (Dictionary<string, IndexEntry> Index, Dictionary<string, string> Problems) IndexCollection(List<string> paths)
    {
        var found = new Dictionary<string, List<(string File, int Page, int Sheet, int Of, string Name)>>();
        foreach (string path in paths)
        {
            using var doc = Document.Open(path);
            foreach (Page page in doc)
            {
                var header = ReadHeader(page);
                if (header is null)
                    continue;
                var (code, sheet, of, name) = header.Value;
                if (!found.TryGetValue(code, out var list))
                {
                    list = new List<(string, int, int, int, string)>();
                    found[code] = list;
                }
                list.Add((path, page.Number, sheet, of, name));
            }
        }

        var index = new Dictionary<string, IndexEntry>();
        var problems = new Dictionary<string, string>();
        foreach (var (code, pages) in found)
        {
            var files = pages.Select(p => p.File).ToHashSet(StringComparer.Ordinal);
            List<int> sheets = pages.Select(p => p.Sheet).ToList();
            List<int> expected = Enumerable.Range(1, pages[0].Of).ToList();
            List<int> pageNumbers = pages.Select(p => p.Page).ToList();
            if (files.Count > 1)
                problems[code] = $"found in {files.Count} files: {PyList(files.OrderBy(f => f, StringComparer.Ordinal))}";
            else if (!sheets.SequenceEqual(expected) || pages.Any(p => p.Of != pages[0].Of))
                problems[code] = $"sheets {PyList(sheets)}, expected {PyList(expected)}";
            else if (!pageNumbers.SequenceEqual(Enumerable.Range(pageNumbers[0], pages.Count)))
                problems[code] = $"sheets are not on consecutive pages: {PyList(pageNumbers.Select(n => n + 1))}";
            else
            {
                index[code] = new IndexEntry
                {
                    File = pages[0].File,
                    First = pageNumbers[0],
                    Last = pageNumbers[^1],
                    Name = pages[0].Name,
                };
            }
        }
        return (index, problems);
    }

    static string Normalize(string raw)
    {
        string text = raw.Trim().ToUpperInvariant();
        Match match = NormalizeRe.Match(text);
        return match.Success ? $"WP-{match.Groups[1].Value}" : text;
    }

    static CheckedOrder CheckOrder(ShopOrder order, Dictionary<string, IndexEntry> index, Dictionary<string, string> indexProblems)
    {
        var lines = new List<(string Raw, string Code, string Status)>();
        var products = new List<string>();
        var flags = new List<string>();
        var notes = new List<string>();
        foreach (string raw in order.Items)
        {
            string code = Normalize(raw);
            string status;
            if (products.Contains(code))
            {
                status = "duplicate";
                notes.Add($"{code} ordered more than once; delivered once");
            }
            else if (index.ContainsKey(code))
            {
                status = "known";
                products.Add(code);
            }
            else if (indexProblems.TryGetValue(code, out string? problem))
            {
                status = "not deliverable";
                flags.Add($"'{raw}': {problem}");
            }
            else
            {
                status = "unknown";
                List<string> close = GetCloseMatches(code, index.Keys, n: 2, cutoff: 0.7);
                string hint = close.Count > 0 ? $"; did they mean {string.Join(" or ", close)}?" : "";
                flags.Add($"'{raw}' is not in the collection{hint}");
            }
            lines.Add((raw, code, status));
        }
        return new CheckedOrder
        {
            Order = order.Order,
            Customer = order.Customer,
            Items = new List<string>(order.Items),
            Lines = lines,
            Products = products,
            Flags = flags,
            Notes = notes,
            Release = flags.Count == 0,
        };
    }

    static ShopOrder ApplyDecisions(ShopOrder order)
    {
        return new ShopOrder
        {
            Order = order.Order,
            Customer = order.Customer,
            Items = order.Items.Select(raw => Decisions.GetValueOrDefault((order.Order, raw), raw)).ToList(),
        };
    }

    static string LicenseText(CheckedOrder order) =>
        $"Licensed to {order.Customer}  ·  Order {order.Order}";

    static (string Path, List<Placed> Placed) BuildDelivery(CheckedOrder order, Dictionary<string, IndexEntry> index)
    {
        using var output = new Document();
        output.NewPage();
        var toc = new List<object> { new object[] { 1, "Order summary", 1 } };
        var sources = new Dictionary<string, Document>();
        var placed = new List<Placed>();
        try
        {
            foreach (string code in order.Products)
            {
                IndexEntry entry = index[code];
                if (!sources.TryGetValue(entry.File, out Document? src))
                {
                    src = Document.Open(entry.File);
                    sources[entry.File] = src;
                }
                int start = output.PageCount;
                output.InsertPdf(src, fromPage: entry.First, toPage: entry.Last);
                placed.Add(new Placed { Code = code, Name = entry.Name, First = start, Last = output.PageCount - 1 });
                toc.Add(new object[] { 1, $"{code}  {entry.Name}", start + 1 });
            }

            Page cover = output[0];
            cover.InsertText(new Point(60, 90), "Your plans", fontName: "hebo", fontSize: 22, fill: Navy);
            cover.InsertText(new Point(60, 120), $"Order {order.Order} for {order.Customer}", fontName: "helv", fontSize: 12);
            for (int i = 0; i < placed.Count; i++)
            {
                Placed item = placed[i];
                string pages = item.First == item.Last
                    ? $"page {item.First + 1}"
                    : $"pages {item.First + 1}-{item.Last + 1}";
                float y = 170 + i * 22;
                cover.InsertText(new Point(60, y), $"{item.Code}   {item.Name}", fontName: "helv", fontSize: 11);
                cover.InsertText(new Point(450, y), pages, fontName: "helv", fontSize: 11, fill: Gray);
            }

            foreach (Page page in output)
                page.InsertText(new Point(60, LicenseY), LicenseText(order), fontName: "helv", fontSize: 7, fill: Gray);

            output.SetToc(toc);
            output.SetMetadata(new Dictionary<string, string>
            {
                ["title"] = $"Hollow Oak Plans, order {order.Order}",
                ["author"] = "Hollow Oak Plans",
                ["subject"] = LicenseText(order),
            });
            string path = Path.Combine("delivery", $"{order.Order}.pdf");
            output.Save(path, garbage: 3, deflate: 1);
            return (path, placed);
        }
        finally
        {
            foreach (Document src in sources.Values)
                src.Dispose();
        }
    }

    static string PageText(Page page, bool skipLicense = true)
    {
        Rect? clip = skipLicense
            ? new Rect(page.Rect.X0, page.Rect.Y0, page.Rect.X1, LicenseY - 8)
            : null;
        return clip is null ? (string)page.GetText("text") : (string)page.GetText("text", clip);
    }

    static (List<string> Problems, int PageCount) CheckDelivery(CheckedOrder order, string path, Dictionary<string, IndexEntry> index)
    {
        var problems = new List<string>();
        using var doc = Document.Open(path);
        var headers = new List<(string Code, int Sheet, int Of, string Name)?>();
        foreach (Page page in doc)
            headers.Add(ReadHeader(page));
        bool hasCover = headers[0] is null && ((string)doc[0].GetText()).Contains($"Order {order.Order}");
        if (!hasCover)
            problems.Add("page 1 is not this order's cover");
        var seen = new List<(string Code, List<int> Sheets)>();
        for (int number = 0; number < headers.Count; number++)
        {
            if (number == 0 && hasCover)
                continue;
            var header = headers[number];
            if (header is null)
            {
                problems.Add($"page {number + 1} belongs to no product");
                continue;
            }
            var (code, sheet, of, _) = header.Value;
            if (seen.Count == 0 || seen[^1].Code != code)
                seen.Add((code, new List<int>()));
            seen[^1].Sheets.Add(sheet);

            index.TryGetValue(code, out IndexEntry? entry);
            if (!order.Products.Contains(code) || entry is null)
            {
                problems.Add($"page {number + 1} is {code}, which was not bought");
                continue;
            }
            using var src = Document.Open(entry.File);
            Page original = src[entry.First + sheet - 1];
            if (PageText(doc[number]) != PageText(original, skipLicense: false))
                problems.Add($"page {number + 1} ({code} sheet {sheet}) text differs from the collection");
            if (doc[number].GetDrawings().Count != original.GetDrawings().Count)
                problems.Add($"page {number + 1} ({code} sheet {sheet}) drawings differ from the collection");
        }

        List<string> found = seen.Select(s => s.Code).ToList();
        if (!found.SequenceEqual(order.Products))
            problems.Add($"products in file {PyList(found)}, ordered {PyList(order.Products)}");
        foreach (var (code, sheets) in seen)
        {
            List<int> expected = index.TryGetValue(code, out IndexEntry? entry)
                ? Enumerable.Range(1, entry.Last - entry.First + 1).ToList()
                : new List<int>();
            if (!sheets.SequenceEqual(expected))
                problems.Add($"{code}: sheets {PyList(sheets)}, expected {PyList(expected)}");
        }

        var unlicensed = new List<int>();
        foreach (Page page in doc)
        {
            if (!((string)page.GetText()).Contains(LicenseText(order)))
                unlicensed.Add(page.Number + 1);
        }
        if (unlicensed.Count > 0)
            problems.Add($"no license line on pages {PyList(unlicensed)}");
        foreach (Page page in doc)
        {
            foreach (LinkInfo link in page.GetLinks())
            {
                if (link.Kind == LinkType.Goto && !(link.Page >= 0 && link.Page < doc.PageCount))
                    problems.Add($"page {page.Number + 1} links to a page that isn't in the file");
            }
        }
        if (doc.EmbeddedFileCount > 0)
            problems.Add($"file has {doc.EmbeddedFileCount} attachments");
        return (problems, doc.PageCount);
    }

    static void NaiveDelivery(CheckedOrder order, string path)
    {
        using var output = new Document();
        foreach (string code in order.Products)
        {
            foreach (string volume in Collection)
            {
                using var src = Document.Open(volume);
                foreach (Page page in src)
                {
                    if (page.SearchFor(code).Count > 0)
                        output.InsertPdf(src, fromPage: page.Number, toPage: page.Number);
                }
            }
        }
        output.Save(path, garbage: 3, deflate: 1);
    }

    static List<string> GetCloseMatches(string word, IEnumerable<string> possibilities, int n = 2, double cutoff = 0.7)
    {
        var scored = new List<(double Ratio, string Word)>();
        foreach (string item in possibilities)
        {
            double ratio = SequenceRatio(item, word);
            if (ratio >= cutoff)
                scored.Add((ratio, item));
        }
        scored.Sort((a, b) =>
        {
            int c = a.Ratio.CompareTo(b.Ratio);
            return c != 0 ? c : string.CompareOrdinal(a.Word, b.Word);
        });
        if (scored.Count > n)
            scored = scored.GetRange(scored.Count - n, n);
        scored.Reverse();
        return scored.Select(s => s.Word).ToList();
    }

    static double SequenceRatio(string a, string b)
    {
        if (a.Length + b.Length == 0)
            return 1;
        return 2.0 * MatchLen(a, 0, a.Length, b, 0, b.Length) / (a.Length + b.Length);
    }

    static int MatchLen(string a, int a0, int a1, string b, int b0, int b1)
    {
        int bestI = 0, bestJ = 0, bestLen = 0;
        for (int i = a0; i < a1; i++)
        {
            for (int j = b0; j < b1; j++)
            {
                int k = 0;
                while (i + k < a1 && j + k < b1 && a[i + k] == b[j + k])
                    k++;
                if (k > bestLen)
                {
                    bestI = i;
                    bestJ = j;
                    bestLen = k;
                }
            }
        }
        if (bestLen == 0)
            return 0;
        return bestLen
            + MatchLen(a, a0, bestI, b, b0, bestJ)
            + MatchLen(a, bestI + bestLen, a1, b, bestJ + bestLen, b1);
    }

    sealed class ShopOrder
    {
        public string Order { get; set; } = "";
        public string Customer { get; set; } = "";
        public List<string> Items { get; set; } = new();
    }

    sealed class CheckedOrder
    {
        public string Order { get; set; } = "";
        public string Customer { get; set; } = "";
        public List<string> Items { get; set; } = new();
        public List<(string Raw, string Code, string Status)> Lines { get; set; } = new();
        public List<string> Products { get; set; } = new();
        public List<string> Flags { get; set; } = new();
        public List<string> Notes { get; set; } = new();
        public bool Release { get; set; }
    }

    sealed class IndexEntry
    {
        public string File = "";
        public int First;
        public int Last;
        public string Name = "";
    }

    sealed class Placed
    {
        public string Code = "";
        public string Name = "";
        public int First;
        public int Last;
    }
}
