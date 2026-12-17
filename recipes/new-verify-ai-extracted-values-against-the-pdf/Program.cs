using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using MuPDF.NET;
using MuPDF.NET.Cookbook.Common;

namespace MuPDF.NET.Cookbook.NewVerifyAiExtractedValuesAgainstThePdf;

internal static class Program
{
    const string Recipe = "new-verify-ai-extracted-values-against-the-pdf";

    static readonly (string Pattern, string Format)[] DatePatterns =
    {
        (@"[A-Z][a-z]+ \d{1,2}, \d{4}", "MMMM d, yyyy"), // October 15, 2026
        (@"\d{1,2} [A-Z][a-z]+ \d{4}", "d MMMM yyyy"),   // 15 October 2026
        (@"\d{4}-\d{2}-\d{2}", "yyyy-MM-dd"),             // 2026-10-15
        (@"\d{1,2}/\d{1,2}/\d{4}", "M/d/yyyy"),           // 10/15/2026
        (@"\d{1,2}\.\d{1,2}\.\d{4}", "d.M.yyyy"),         // 15.10.2026
    };

    static readonly Dictionary<string, float[]> Colors = new()
    {
        ["verified"] = new[] { 0f, 0.6f, 0f },
        ["mismatch"] = new[] { 0.85f, 0f, 0f },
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

            var extracted = new Dictionary<string, object>
            {
                ["vendor"] = "Northwind Cloud Services Ltd.",
                ["invoice_number"] = "INV-2026-0417",
                ["invoice_date"] = "2026-10-15",
                ["due_date"] = "2026-11-14",
                ["po_number"] = "PO-88213",
                ["subtotal"] = 13350.00,
                ["tax"] = 2670.00,
                ["total"] = 16200.00,
                ["bank_account"] = "43210987",
                ["vat_number"] = "GB 123 4567 89",
            };

            using (var preview = Document.Open("invoice.pdf"))
            using (Pixmap pix = preview[0].GetPixmap(dpi: 100))
                pix.Save("invoice.png");
            Console.WriteLine("Wrote invoice.png");

            using (var doc = Document.Open("invoice.pdf"))
            using (Page page = doc[0])
            {
                List<Quad> vendorHits = Locate(page, (string)extracted["vendor"]);
                Console.WriteLine($"vendor: {vendorHits.Count} match(es) on the page");

                Console.WriteLine($"ToNumber(\"13,350.00\") = {ToNumber("13,350.00")}");
                Console.WriteLine($"ToNumber(13350.00) = {ToNumber(13350.00)}");
                List<Rect> subtotalHits = FindAmount(page, extracted["subtotal"]);
                Console.WriteLine($"13350.00 appears {subtotalHits.Count} time(s) as an amount");

                DateOnly invoiceDate = DateOnly.Parse((string)extracted["invoice_date"], CultureInfo.InvariantCulture);
                int dateHits = FindDates(page).Count(t => t.Date == invoiceDate);
                Console.WriteLine($"2026-10-15: {dateHits} match(es) (printed as October 15, 2026)");

                List<Rect> twelveHundred = FindAmount(page, 1200.00);
                List<Rect> vatLabels = page.SearchForRects("VAT (20%)");
                int nextToVat = vatLabels.Count == 0
                    ? 0
                    : twelveHundred.Count(r => SameLineRight(r, vatLabels[0]));
                Console.WriteLine($"1,200.00 appears {twelveHundred.Count} time(s) on the page");
                Console.WriteLine($"of those, {nextToVat} sit next to 'VAT (20%)'");
            }

            var schema = new Dictionary<string, (string Kind, string? Label)>
            {
                ["vendor"] = ("text", null),
                ["invoice_number"] = ("text", "Invoice number:"),
                ["invoice_date"] = ("date", "Invoice date:"),
                ["due_date"] = ("date", "Due date:"),
                ["po_number"] = ("text", "PO number:"),
                ["subtotal"] = ("amount", "Subtotal"),
                ["tax"] = ("amount", "VAT (20%)"),
                ["total"] = ("amount", "Total due (GBP)"),
                ["bank_account"] = ("text", null),
                ["vat_number"] = ("text", "VAT number"),
            };

            using var invoice = Document.Open("invoice.pdf");
            List<FieldResult> results = extracted
                .Select(kv =>
                {
                    var (kind, label) = schema[kv.Key];
                    return VerifyField(invoice, kv.Key, kv.Value, kind, label);
                })
                .ToList();

            foreach (FieldResult r in results)
            {
                string extra = r.Status == "mismatch" ? $"  printed: {r.Printed}" : "";
                string where = r.Page is int p ? $"page {p}" : "";
                Console.WriteLine($"{r.Field,-15} {FormatValue(r.Value),-30} {r.Status,-10} {where}{extra}");
            }

            MarkResults(invoice, results);
            invoice.Save("invoice_checked.pdf");

            using (var checkedDoc = Document.Open("invoice_checked.pdf"))
            using (Pixmap pix = checkedDoc[0].GetPixmap(dpi: 100))
                pix.Save("invoice_checked.png");

            Dictionary<string, object> values = results
                .Where(r => r.Status == "verified")
                .ToDictionary(r => r.Field, r => r.Value);
            if (values.ContainsKey("subtotal") && values.ContainsKey("tax") && values.ContainsKey("total"))
            {
                double subtotal = Convert.ToDouble(values["subtotal"], CultureInfo.InvariantCulture);
                double tax = Convert.ToDouble(values["tax"], CultureInfo.InvariantCulture);
                double total = Convert.ToDouble(values["total"], CultureInfo.InvariantCulture);
                if (Math.Abs(subtotal + tax - total) > 0.005)
                    Console.WriteLine("Totals do not add up");
            }
        }
        finally
        {
            Directory.SetCurrentDirectory(cwd);
        }

        CopyIfExists("invoice.png");
        CopyIfExists("invoice_checked.png");
        Console.WriteLine($"Saved: {RecipePaths.OutputFile(Recipe, "invoice.pdf")}");
        Console.WriteLine($"Saved: {RecipePaths.OutputFile(Recipe, "invoice.png")}");
        Console.WriteLine($"Saved: {RecipePaths.OutputFile(Recipe, "invoice_checked.pdf")}");
        Console.WriteLine($"Saved: {RecipePaths.OutputFile(Recipe, "invoice_checked.png")}");
    }

    static void CopyIfExists(string fileName)
    {
        string src = RecipePaths.OutputFile(Recipe, fileName);
        if (File.Exists(src))
            File.Copy(src, RecipePaths.RecipeFile(Recipe, fileName), true);
    }

    static string FormatValue(object value)
    {
        if (value is double d)
        {
            string s = d.ToString(CultureInfo.InvariantCulture);
            return s.Contains('.') ? s : d.ToString("0.0", CultureInfo.InvariantCulture);
        }
        return Convert.ToString(value, CultureInfo.InvariantCulture) ?? "";
    }

    static void MakeSample()
    {
        using var doc = new Document();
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

    static double? ToNumber(object? text)
    {
        string t = Regex.Replace(Convert.ToString(text, CultureInfo.InvariantCulture) ?? "", @"[,$€£\s]", "");
        if (Regex.IsMatch(t, @"^\(\d+(\.\d+)?\)$"))
            t = "-" + t[1..^1];
        return double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out double n) ? n : null;
    }

    static List<Rect> FindAmount(Page page, object value)
    {
        double? target = ToNumber(value);
        if (target is null)
            return new List<Rect>();
        return page.GetTextWords()
            .Select(w => (n: ToNumber(w.word), Rect: new Rect(w.x0, w.y0, w.x1, w.y1)))
            .Where(t => t.n is double n && Math.Abs(n - target.Value) < 0.005)
            .Select(t => t.Rect)
            .ToList();
    }

    static List<(DateOnly Date, Rect Rect)> FindDates(Page page)
    {
        var found = new List<(DateOnly, Rect)>();
        var info = (PageInfo)page.GetText("dict");
        foreach (Block block in info.Blocks)
        {
            if (block.Lines == null)
                continue;
            foreach (Line line in block.Lines)
            {
                string text = string.Concat(line.Spans.Select(s => s.Text ?? ""));
                foreach (var (pattern, fmt) in DatePatterns)
                {
                    foreach (Match m in Regex.Matches(text, pattern))
                    {
                        if (!DateTime.TryParseExact(m.Value, fmt, CultureInfo.InvariantCulture,
                                DateTimeStyles.None, out DateTime dt))
                            continue;
                        DateOnly d = DateOnly.FromDateTime(dt);
                        foreach (Rect rect in page.SearchForRects(m.Value, clip: line.Bbox.Quad))
                            found.Add((d, rect));
                    }
                }
            }
        }
        return found;
    }

    static List<Rect> FindValue(Page page, object value, string kind)
    {
        if (kind == "amount")
            return FindAmount(page, value);
        if (kind == "date")
        {
            DateOnly target = DateOnly.Parse(Convert.ToString(value, CultureInfo.InvariantCulture)!, CultureInfo.InvariantCulture);
            return FindDates(page).Where(t => t.Date == target).Select(t => t.Rect).ToList();
        }
        return Locate(page, Convert.ToString(value, CultureInfo.InvariantCulture) ?? "").Select(q => q.Rect).ToList();
    }

    static bool SameLineRight(Rect rect, Rect label)
    {
        float middle = (rect.Y0 + rect.Y1) / 2;
        return rect.X0 >= label.X1 - 1 && label.Y0 <= middle && middle <= label.Y1;
    }

    static (string? Text, Rect? Rect) PrintedNextTo(Page page, Rect labelRect)
    {
        var words = page.GetTextWords()
            .Where(w => SameLineRight(new Rect(w.x0, w.y0, w.x1, w.y1), labelRect))
            .OrderBy(w => w.x0)
            .ToList();
        if (words.Count == 0)
            return (null, null);
        var rect = new Rect();
        foreach (var w in words)
            rect |= new Rect(w.x0, w.y0, w.x1, w.y1);
        return (string.Join(" ", words.Select(w => w.word)), rect);
    }

    static FieldResult VerifyField(Document doc, string name, object value, string kind = "text", string? label = null)
    {
        FieldResult? elsewhere = null;
        for (int i = 0; i < doc.PageCount; i++)
        {
            using Page page = doc[i];
            List<Rect> rects = FindValue(page, value, kind);
            List<Rect> labels = label != null ? page.SearchForRects(label) : new List<Rect>();
            if (label != null && labels.Count > 0)
            {
                List<Rect> near = rects.Where(r => SameLineRight(r, labels[0])).ToList();
                if (near.Count > 0)
                {
                    return new FieldResult
                    {
                        Field = name, Value = value, Status = "verified",
                        Page = page.Number + 1, Rect = near[0],
                    };
                }
                var (printed, rect) = PrintedNextTo(page, labels[0]);
                return new FieldResult
                {
                    Field = name, Value = value, Status = "mismatch",
                    Printed = printed, Page = page.Number + 1, Rect = rect,
                    FoundElsewhere = rects.Count > 0,
                };
            }
            if (rects.Count > 0 && elsewhere == null)
            {
                elsewhere = new FieldResult
                {
                    Field = name, Value = value, Status = "verified",
                    Page = page.Number + 1, Rect = rects[0],
                };
            }
        }
        if (elsewhere != null)
        {
            if (label != null)
                elsewhere.Note = "label not found";
            return elsewhere;
        }
        return new FieldResult { Field = name, Value = value, Status = "not found" };
    }

    static void MarkResults(Document doc, List<FieldResult> results)
    {
        foreach (FieldResult r in results)
        {
            if (r.Rect == null)
                continue;
            using Page page = doc[r.Page!.Value - 1];
            Annot annot = page.AddRectAnnot(r.Rect + new Rect(-2, -2, 2, 2));
            annot.SetColors(stroke: Colors[r.Status]);
            annot.SetBorder(width: 1.2f);
            string note = $"{r.Field}: extracted {FormatValue(r.Value)}";
            if (r.Status == "mismatch")
                note += $", document says {r.Printed}";
            annot.SetInfo(content: note);
            annot.Update();
        }
    }

    sealed class FieldResult
    {
        public string Field { get; set; } = "";
        public object Value { get; set; } = "";
        public string Status { get; set; } = "";
        public int? Page { get; set; }
        public Rect? Rect { get; set; }
        public string? Printed { get; set; }
        public bool FoundElsewhere { get; set; }
        public string? Note { get; set; }
    }
}
