using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using MuPDF.NET;
using MuPDF.NET.Cookbook.Common;

namespace MuPDF.NET.Cookbook.SupplierInvoiceToShopify;

internal static class Program
{
    const string Recipe = "supplier-invoice-email-to-shopify-draft-order";
    const float ShipToWidth = 225;
    const float ShipToHeight = 90;

    static readonly (string Code, string Desc, int Qty, decimal Price)[] Items =
    {
        ("KH-1042", "Linen cushion cover, 45 x 45 cm, sage", 6, 12.50m),
        ("KH-2210", "Stoneware mug, speckled white", 12, 6.75m),
        ("", "Oak serving board with leather hanging strap, large", 2, 34.00m),
        ("KH-3305", "Wool throw, charcoal", 3, 48.00m),
        ("KH-0871", "Beeswax candle, set of 3", 10, 9.20m),
    };

    static readonly Dictionary<string, string> ColumnMap = new(StringComparer.OrdinalIgnoreCase)
    {
        ["item code"] = "sku",
        ["sku"] = "sku",
        ["product code"] = "sku",
        ["description"] = "title",
        ["item"] = "title",
        ["qty"] = "quantity",
        ["quantity"] = "quantity",
        ["unit price"] = "unit_price",
        ["price"] = "unit_price",
        ["amount"] = "amount",
        ["line total"] = "amount",
    };

    static readonly Dictionary<char, string> Currencies = new()
    {
        ['£'] = "GBP",
        ['€'] = "EUR",
        ['$'] = "USD",
    };

    static readonly Dictionary<string, string> CountryCodes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["united kingdom"] = "GB",
        ["uk"] = "GB",
        ["ireland"] = "IE",
        ["france"] = "FR",
        ["germany"] = "DE",
    };

    static readonly Regex UkPostcode = new(
        @"^(?<city>.+?)\s+(?<zip>[A-Z]{1,2}\d[A-Z\d]?\s*\d[A-Z]{2})$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    static void Main()
    {
        Console.OutputEncoding = new UTF8Encoding(false);
        string outDir = RecipePaths.OutputDir(Recipe);
        string cwd = Directory.GetCurrentDirectory();
        Directory.SetCurrentDirectory(outDir);
        try
        {
            MakeInvoice("SI-4471.pdf");
            WriteEmail("SI-4471.pdf", "supplier_invoice.eml");

            var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            byte[] eml = File.ReadAllBytes("supplier_invoice.eml");
            (string pdfName, byte[] pdfBytes) = FirstPdf(eml, headers);
            using var invoice = Document.Open(pdfBytes, fileType: "pdf");
            using Page page = invoice[0];
            Console.WriteLine($"From:    {headers["From"]}");
            Console.WriteLine($"Subject: {headers["Subject"]}");
            Console.WriteLine($"Attachment: {pdfName}, {invoice.PageCount} page, {pdfBytes.Length.ToString("N0", CultureInfo.InvariantCulture)} bytes");

            using (Pixmap pix = page.GetPixmap(dpi: 60))
                pix.Save("invoice_preview.png");

            List<string> shipLines = AddressLines(page, "SHIP TO");
            Console.WriteLine("Text in the SHIP TO box:");
            foreach (string line in shipLines)
                Console.WriteLine($"  {line}");
            Dictionary<string, string> shippingAddress = ParseAddress(shipLines);
            Console.WriteLine();
            foreach (var kv in shippingAddress)
                Console.WriteLine($"  {kv.Key,-12} {kv.Value}");

            List<LineItem> items = ReadLineItems(page);
            foreach (LineItem it in items)
            {
                string sku = string.IsNullOrEmpty(it.Sku) ? "(blank)" : it.Sku;
                Console.WriteLine($"{sku,-9} {it.Quantity,3} x {it.UnitPrice.ToString("0.00", CultureInfo.InvariantCulture),6} {it.Currency}  {it.Title}");
            }

            string text = (string)page.GetText();
            string invoiceNo = Regex.Match(text, @"Invoice No:[ \t]*(\S+)").Groups[1].Value;
            string po = Regex.Match(text, @"Your PO:[ \t]*(\S+)").Groups[1].Value;
            string supplier = DisplayName(headers["From"]);
            var payload = BuildPayload(shippingAddress, items, invoiceNo, supplier, po);
            string json = JsonSerializer.Serialize(payload, JsonOpts);
            File.WriteAllText("draft_order.json", json, new UTF8Encoding(false));
            Console.WriteLine(json);
            var missingSku = payload.Input.LineItems.Where(li => string.IsNullOrEmpty(li.Sku)).Select(li => li.Title).ToList();
            Console.WriteLine();
            Console.WriteLine($"{missingSku.Count} line(s) with no item code, sent with a blank sku: [{string.Join(", ", missingSku.Select(t => $"'{t}'"))}]");

            CheckPayload(page, payload, items, shippingAddress);
        }
        finally
        {
            Directory.SetCurrentDirectory(cwd);
        }

        File.Copy(
            RecipePaths.OutputFile(Recipe, "invoice_preview.png"),
            RecipePaths.RecipeFile(Recipe, "invoice_preview.png"),
            true);
        Console.WriteLine($"Saved: {RecipePaths.OutputFile(Recipe, "draft_order.json")}");
        Console.WriteLine($"Saved: {RecipePaths.OutputFile(Recipe, "invoice_preview.png")}");
        Console.WriteLine($"Saved: {RecipePaths.OutputFile(Recipe, "supplier_invoice.eml")}");
    }

    static void Right(Page page, float x, float y, string text, string font = "helv", float size = 9)
    {
        float left = x - Utils.GetTextLength(text, font, size);
        page.InsertText(new Point(left, y), text, fontSize: size, fontName: font, fill: new[] { 0f, 0f, 0f });
    }

    static void MakeInvoice(string path)
    {
        using var doc = new Document();
        Page page = doc.NewPage();
        SampleDocuments.EnsureFonts(page);
        float[] black = { 0f, 0f, 0f };
        float[] grey = { 0.7f, 0.7f, 0.7f };
        float[] rule = { 0.4f, 0.4f, 0.4f };

        page.InsertText(new Point(50, 60), "Grassland Supplies Ltd", fontSize: 16, fontName: "hebo", fill: black);
        page.InsertText(new Point(50, 76), "1 Udderly Way, Cowbury ZZ99 3CC  |  VAT GB 000 0000 00", fontSize: 8, fontName: "helv", fill: black);
        page.InsertText(new Point(400, 60), "INVOICE", fontSize: 16, fontName: "hebo", fill: black);
        page.InsertText(new Point(400, 78), "Invoice No: SI-4471", fontSize: 10, fontName: "helv", fill: black);
        page.InsertText(new Point(400, 92), "Date: 2026-12-02", fontSize: 10, fontName: "helv", fill: black);
        page.InsertText(new Point(400, 106), "Your PO: PO-0098", fontSize: 10, fontName: "helv", fill: black);

        var boxes = new Dictionary<string, (float X, string[] Lines)>
        {
            ["BILL TO"] = (50, new[]
            {
                "The Cowshed Homeware Ltd",
                "21 Pasture Street",
                "Lowing-on-the-Wold ZZ99 1AA",
                "United Kingdom",
            }),
            ["SHIP TO"] = (300, new[]
            {
                "Daisy Moofield",
                "Unit 4, Buttercup Barns",
                "12 Clover Lane",
                "Moocaster ZZ99 2BB",
                "United Kingdom",
                "Tel: +44 113 496 0123",
            }),
        };
        foreach (var (label, box) in boxes)
        {
            page.DrawRect(new Rect(box.X - 6, 128, box.X + 224, 228), color: grey, width: 0.5f);
            page.InsertText(new Point(box.X, 142), label, fontSize: 9, fontName: "hebo", fill: black);
            for (int k = 0; k < box.Lines.Length; k++)
                page.InsertText(new Point(box.X, 158 + 13 * k), box.Lines[k], fontSize: 10, fontName: "helv", fill: black);
        }

        float[] cols = { 50, 120, 330, 380, 460, 545 };
        string[] heads = { "Item Code", "Description", "Qty", "Unit Price", "Amount" };
        var rows = Items
            .Select(it => new[]
            {
                it.Code,
                it.Desc,
                it.Qty.ToString(CultureInfo.InvariantCulture),
                $"£{it.Price:0.00}",
                $"£{it.Qty * it.Price:0.00}",
            })
            .ToList();
        float y = 260;
        var heights = new List<float> { 20 };
        heights.AddRange(rows.Select(r => r[1].Length > 40 ? 34f : 20f));
        for (int i = 0; i < 1 + rows.Count; i++)
        {
            string[] cells = i == 0 ? heads : rows[i - 1];
            float h = heights[i];
            string font = i == 0 ? "hebo" : "helv";
            for (int j = 0; j < cells.Length; j++)
            {
                var cell = new Rect(cols[j], y, cols[j + 1], y + h);
                page.DrawRect(cell, color: rule, width: 0.5f);
                if (h > 20 && j == 1)
                    page.InsertTextbox(cell + new Rect(4, 3, -4, 0), cells[j], fontSize: 9, fontName: font);
                else if (j >= 2)
                    Right(page, cell.X1 - 7, y + 14, cells[j], font);
                else
                    page.InsertText(new Point(cell.X0 + 4, y + 14), cells[j], fontSize: 9, fontName: font, fill: black);
            }
            y += h;
        }

        decimal subtotal = Items.Sum(it => it.Qty * it.Price);
        decimal shipping = 8.50m;
        decimal vat = decimal.Round((subtotal + shipping) * 0.2m, 2, MidpointRounding.AwayFromZero);
        var totals = new (string Label, decimal Amount)[]
        {
            ("Subtotal", subtotal),
            ("Shipping", shipping),
            ("VAT 20%", vat),
            ("Total", subtotal + shipping + vat),
        };
        for (int k = 0; k < totals.Length; k++)
        {
            string font = totals[k].Label == "Total" ? "hebo" : "helv";
            page.InsertText(new Point(380, y + 22 + 15 * k), totals[k].Label, fontSize: 10, fontName: font, fill: black);
            Right(page, 538, y + 22 + 15 * k, $"£{totals[k].Amount:0.00}", "helv", 10);
        }
        page.InsertText(new Point(50, 800), "Payment terms: 30 days. Bank: 00-00-00 00000000", fontSize: 8, fontName: "helv", fill: black);
        doc.Save(path, garbage: 3, deflate: 1);
    }

    static void WriteEmail(string pdfPath, string emlPath)
    {
        byte[] pdf = File.ReadAllBytes(pdfPath);
        string b64 = Convert.ToBase64String(pdf);
        var wrap = new StringBuilder();
        for (int i = 0; i < b64.Length; i += 76)
            wrap.Append(b64.AsSpan(i, Math.Min(76, b64.Length - i))).Append("\r\n");

        var msg = new StringBuilder();
        msg.Append("From: Grassland Supplies <accounts@grassland.example>\r\n");
        msg.Append("To: orders@the-cowshed.example\r\n");
        msg.Append("Subject: Invoice SI-4471 for PO-0098\r\n");
        msg.Append("Date: Wed, 02 Dec 2026 09:14:00 +0000\r\n");
        msg.Append("MIME-Version: 1.0\r\n");
        msg.Append("Content-Type: multipart/mixed; boundary=\"===============mupdfnet==\"\r\n");
        msg.Append("\r\n");
        msg.Append("--===============mupdfnet==\r\n");
        msg.Append("Content-Type: text/plain; charset=\"utf-8\"\r\n");
        msg.Append("Content-Transfer-Encoding: 7bit\r\n");
        msg.Append("\r\n");
        msg.Append("Hello,\r\n\r\nPlease find attached invoice SI-4471 for your order PO-0098, ");
        msg.Append("shipping direct to your customer.\r\n\r\nKind regards,\r\nMoo-tual Supplies Accounts\r\n");
        msg.Append("--===============mupdfnet==\r\n");
        msg.Append("Content-Type: application/pdf\r\n");
        msg.Append("Content-Disposition: attachment; filename=\"SI-4471.pdf\"\r\n");
        msg.Append("Content-Transfer-Encoding: base64\r\n");
        msg.Append("\r\n");
        msg.Append(wrap);
        msg.Append("--===============mupdfnet==--\r\n");
        File.WriteAllBytes(emlPath, Encoding.ASCII.GetBytes(msg.ToString()));
    }

    static (string Name, byte[] Bytes) FirstPdf(byte[] eml, Dictionary<string, string> topHeaders)
    {
        string raw = Encoding.ASCII.GetString(eml);
        raw = raw.Replace("\r\n", "\n");
        int split = raw.IndexOf("\n\n", StringComparison.Ordinal);
        if (split < 0)
            throw new InvalidOperationException("the email has no header block");
        foreach (var kv in ParseHeaders(raw[..split]))
            topHeaders[kv.Key] = kv.Value;
        string contentType = topHeaders.GetValueOrDefault("Content-Type") ?? "";
        string? boundary = HeaderParam(contentType, "boundary");
        if (boundary == null)
            throw new InvalidOperationException("the email is not multipart");
        string body = raw[(split + 2)..];
        foreach (string chunk in body.Split($"--{boundary}", StringSplitOptions.None))
        {
            string part = chunk.Trim('\n');
            if (part.Length == 0 || part == "--" || part.StartsWith("--", StringComparison.Ordinal))
                continue;
            int partSplit = part.IndexOf("\n\n", StringComparison.Ordinal);
            if (partSplit < 0)
                continue;
            var headers = ParseHeaders(part[..partSplit]);
            string partType = headers.GetValueOrDefault("Content-Type") ?? "";
            string disposition = headers.GetValueOrDefault("Content-Disposition") ?? "";
            string name = HeaderParam(disposition, "filename")
                ?? HeaderParam(partType, "name")
                ?? "";
            bool isPdf = partType.StartsWith("application/pdf", StringComparison.OrdinalIgnoreCase)
                || name.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase);
            if (!isPdf)
                continue;
            string payload = part[(partSplit + 2)..].Trim();
            string encoding = headers.GetValueOrDefault("Content-Transfer-Encoding") ?? "";
            byte[] bytes = encoding.Equals("base64", StringComparison.OrdinalIgnoreCase)
                ? Convert.FromBase64String(Regex.Replace(payload, @"\s+", ""))
                : Encoding.Latin1.GetBytes(payload);
            return (name, bytes);
        }
        throw new InvalidOperationException("the email has no PDF attachment");
    }

    static Dictionary<string, string> ParseHeaders(string block)
    {
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string? current = null;
        foreach (string line in block.Split('\n'))
        {
            if (line.Length > 0 && (line[0] == ' ' || line[0] == '\t') && current != null)
            {
                headers[current] += " " + line.Trim();
                continue;
            }
            int colon = line.IndexOf(':');
            if (colon <= 0)
                continue;
            current = line[..colon].Trim();
            headers[current] = line[(colon + 1)..].Trim();
        }
        return headers;
    }

    static string? HeaderParam(string header, string name)
    {
        var m = Regex.Match(header, $@"(?:^|;\s*){Regex.Escape(name)}\s*=\s*""?([^"";]+)""?", RegexOptions.IgnoreCase);
        return m.Success ? m.Groups[1].Value.Trim() : null;
    }

    static string DisplayName(string from)
    {
        var m = Regex.Match(from, @"^(?<name>.+?)\s*<[^>]+>$");
        return m.Success ? m.Groups["name"].Value.Trim() : from;
    }

    static List<string> AddressLines(Page page, string label = "SHIP TO")
    {
        List<Rect> hits = page.SearchForRects(label);
        if (hits.Count == 0)
            throw new InvalidOperationException($"no '{label}' label on the page");
        Rect r = hits[0];
        var box = new Rect(r.X0, r.Y1, r.X0 + ShipToWidth, r.Y1 + ShipToHeight);
        string text = (string)page.GetText("text", box);
        return text.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
    }

    static Dictionary<string, string> ParseAddress(List<string> source)
    {
        var lines = source.ToList();
        string phone = lines.FirstOrDefault(l => Regex.IsMatch(l, @"^(tel|phone)\b", RegexOptions.IgnoreCase)) ?? "";
        if (phone.Length > 0)
        {
            lines.Remove(phone);
            phone = Regex.Replace(phone, @"^(tel|phone)\.?:?", "", RegexOptions.IgnoreCase);
            phone = Regex.Replace(phone, @"[^\d+]", "");
            if (!Regex.IsMatch(phone, @"^\+\d{8,15}$"))
                phone = "";
        }
        if (lines.Count == 0)
            throw new InvalidOperationException("empty address");
        string country = lines[^1];
        lines.RemoveAt(lines.Count - 1);
        if (!CountryCodes.TryGetValue(country, out string? countryCode))
            throw new InvalidOperationException($"unknown country '{country}': add it to CountryCodes");
        if (lines.Count == 0)
            throw new InvalidOperationException("no city and postcode line in the address");
        string cityLine = lines[^1];
        lines.RemoveAt(lines.Count - 1);
        Match cityMatch = UkPostcode.Match(cityLine);
        if (!cityMatch.Success)
            throw new InvalidOperationException("no city and postcode line in the address");
        if (lines.Count == 0)
            throw new InvalidOperationException("expected a recipient name");
        string name = lines[0];
        var street = lines.Skip(1).ToList();
        if (street.Count is < 1 or > 2)
            throw new InvalidOperationException($"expected one or two street lines, found [{string.Join(", ", street)}]");
        int lastSpace = name.LastIndexOf(' ');
        string first = lastSpace < 0 ? "" : name[..lastSpace];
        string last = lastSpace < 0 ? name : name[(lastSpace + 1)..];
        return new Dictionary<string, string>
        {
            ["firstName"] = first,
            ["lastName"] = last,
            ["address1"] = street[0],
            ["address2"] = street.Count > 1 ? street[1] : "",
            ["city"] = cityMatch.Groups["city"].Value,
            ["zip"] = cityMatch.Groups["zip"].Value.ToUpperInvariant(),
            ["countryCode"] = countryCode,
            ["phone"] = phone,
        };
    }

    static List<LineItem> ReadLineItems(Page page)
    {
        TableFinder finder = page.FindTables(useLayout: false);
        List<List<string?>>? rows = null;
        string?[]? fields = null;
        foreach (Table table in finder.Tables)
        {
            List<List<string?>> extracted = table.Extract();
            if (extracted.Count == 0)
                continue;
            string[] header = extracted[0]
                .Select(h => (h ?? "").Replace('\n', ' ').Trim().ToLowerInvariant())
                .ToArray();
            string?[] mapped = header.Select(h => ColumnMap.TryGetValue(h, out string? f) ? f : null).ToArray();
            if (mapped.Contains("sku") && mapped.Contains("title") && mapped.Contains("quantity") && mapped.Contains("unit_price"))
            {
                rows = extracted;
                fields = mapped;
                break;
            }
        }
        if (rows == null || fields == null)
            throw new InvalidOperationException("no table with item code, description, quantity and price columns");

        var items = new List<LineItem>();
        for (int r = 1; r < rows.Count; r++)
        {
            var cell = new Dictionary<string, string>();
            for (int c = 0; c < fields.Length && c < rows[r].Count; c++)
            {
                if (fields[c] == null)
                    continue;
                cell[fields[c]!] = (rows[r][c] ?? "").Trim();
            }
            if (cell.Count == 0 || cell.Values.All(string.IsNullOrEmpty))
                continue;
            string unitPrice = cell.GetValueOrDefault("unit_price") ?? "";
            string? currency = unitPrice.Select(ch => Currencies.TryGetValue(ch, out string? code) ? code : null)
                .FirstOrDefault(c => c != null);
            string amountText = cell.GetValueOrDefault("amount") ?? "";
            items.Add(new LineItem
            {
                Sku = cell.GetValueOrDefault("sku") ?? "",
                Title = string.Join(" ", (cell.GetValueOrDefault("title") ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)),
                Quantity = int.Parse(cell["quantity"], CultureInfo.InvariantCulture),
                UnitPrice = Money(unitPrice),
                Amount = string.IsNullOrEmpty(amountText) ? null : Money(amountText),
                Currency = currency,
            });
        }
        return items;
    }

    static decimal Money(string text)
    {
        string cleaned = Regex.Replace(text, @"[^\d.\-]", "");
        return decimal.Parse(cleaned, CultureInfo.InvariantCulture);
    }

    static DraftOrderPayload BuildPayload(
        Dictionary<string, string> shippingAddress,
        List<LineItem> items,
        string invoiceNo,
        string supplier,
        string po)
    {
        var currencies = items.Select(it => it.Currency).Distinct().ToList();
        if (currencies.Count != 1 || currencies[0] == null)
            throw new InvalidOperationException($"expected one currency on the invoice, found {string.Join(",", currencies)}");
        return new DraftOrderPayload
        {
            Input = new DraftOrderInput
            {
                Note = $"From supplier invoice {invoiceNo} ({supplier}), PO {po}",
                ShippingAddress = shippingAddress,
                LineItems = items.Select(it => new DraftLineItem
                {
                    Title = it.Title,
                    Sku = it.Sku,
                    Quantity = it.Quantity,
                    OriginalUnitPriceWithCurrency = new PriceWithCurrency
                    {
                        Amount = it.UnitPrice.ToString("0.00", CultureInfo.InvariantCulture),
                        CurrencyCode = it.Currency!,
                    },
                }).ToList(),
            },
        };
    }

    static void CheckPayload(Page page, DraftOrderPayload payload, List<LineItem> items, Dictionary<string, string> shippingAddress)
    {
        List<DraftLineItem> lines = payload.Input.LineItems;
        for (int i = 0; i < lines.Count; i++)
        {
            decimal price = decimal.Parse(lines[i].OriginalUnitPriceWithCurrency.Amount, CultureInfo.InvariantCulture);
            decimal expected = items[i].Amount ?? 0;
            if (lines[i].Quantity * price != expected)
                throw new InvalidOperationException($"{lines[i].Title}: {lines[i].Quantity} x {price} != {expected}");
        }

        string pageText = (string)page.GetText("text", sort: true);
        Match subtotalMatch = Regex.Match(pageText, @"Subtotal\s*\n?\s*(£[\d,.]+)");
        if (!subtotalMatch.Success)
            throw new InvalidOperationException("no subtotal on the invoice");
        decimal subtotal = Money(subtotalMatch.Groups[1].Value);
        decimal lineTotal = lines.Sum(li => li.Quantity * decimal.Parse(li.OriginalUnitPriceWithCurrency.Amount, CultureInfo.InvariantCulture));
        if (lineTotal != subtotal)
            throw new InvalidOperationException($"line items add up to {lineTotal}, invoice subtotal is {subtotal}");

        foreach (DraftLineItem li in lines)
        {
            if (li.Sku != "" && page.SearchFor(li.Sku).Count == 0)
                throw new InvalidOperationException($"sku {li.Sku} is not on the invoice");
        }

        HashSet<string> billTo = AddressLines(page, "BILL TO").ToHashSet();
        if (billTo.Overlaps(shippingAddress.Values.Where(v => v.Length > 0)))
            throw new InvalidOperationException("billing address details in the shipping address");
        if (!Regex.IsMatch(shippingAddress["phone"], @"^(\+\d{8,15})?$"))
            throw new InvalidOperationException("phone number is not in E.164 format");

        Console.WriteLine($"{lines.Count} line items, {lines.Sum(li => li.Quantity)} units, total {lineTotal:0.00} = invoice subtotal {subtotal:0.00}");
        Console.WriteLine("all checks passed");
    }

    sealed class LineItem
    {
        public required string Sku { get; init; }
        public required string Title { get; init; }
        public required int Quantity { get; init; }
        public required decimal UnitPrice { get; init; }
        public decimal? Amount { get; init; }
        public string? Currency { get; init; }
    }

    sealed class DraftOrderPayload
    {
        public required DraftOrderInput Input { get; init; }
    }

    sealed class DraftOrderInput
    {
        public required string Note { get; init; }
        public required Dictionary<string, string> ShippingAddress { get; init; }
        public required List<DraftLineItem> LineItems { get; init; }
    }

    sealed class DraftLineItem
    {
        public required string Title { get; init; }
        public required string Sku { get; init; }
        public required int Quantity { get; init; }
        public required PriceWithCurrency OriginalUnitPriceWithCurrency { get; init; }
    }

    sealed class PriceWithCurrency
    {
        public required string Amount { get; init; }
        public required string CurrencyCode { get; init; }
    }
}
