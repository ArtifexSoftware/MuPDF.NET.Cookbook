using MuPDF.NET;

namespace MuPDF.NET.Cookbook.Common;

/// <summary>Synthetic PDFs for cookbook recipes. Wording matches the PyMuPDF cookbook stories.</summary>
public static class SampleDocuments
{
    static readonly float[] Ink = { 0.12f, 0.14f, 0.16f };
    static readonly float[] Rule = { 0.25f, 0.25f, 0.25f };

    public static void WriteAcmeReport(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var doc = new Document();
        var helv = new Font(fontName: "helv");
        var hebo = new Font(fontName: "hebo");

        Page page = doc.NewPage();
        var writer = new TextWriter(page.Rect);
        float y = 72;
        y = Line(writer, hebo, y, "Acme Corporation Annual Report 2025", 16);
        y += 8;
        y = Line(writer, hebo, y, "1. Financial highlights", 13);
        y = Line(writer, helv, y, "Net revenue increased 12% to $4.1 billion, driven by growth in the enterprise software segment.");
        y = Line(writer, helv, y, "Operating margin improved to 18.4%, compared with 16.9% in the prior year.");
        y = Line(writer, helv, y, "The company returned $350 million to shareholders through dividends and share repurchases.");
        y += 10;
        y = Line(writer, hebo, y, "2. Outlook", 13);
        y = Line(writer, helv, y, "Management expects revenue growth of 8% to 10% in fiscal 2026.");
        y = Line(writer, helv, y, "Investment continues in cloud infrastructure and data centers in Europe and Asia.");
        y = Line(writer, helv, y, "Capital expenditure is expected to reach $600 million.");
        y += 10;
        y = Line(writer, hebo, y, "3. Risk factors", 13);
        y = Line(writer, helv, y, "The company depends on a small number of large customers.");
        y = Line(writer, helv, y, "In fiscal 2025, the three largest customers accounted for 31% of net revenue.");
        Line(writer, helv, y, "The loss of any of these customers could materially affect results.");
        writer.WriteText(page);

        page = doc.NewPage();
        writer = new TextWriter(page.Rect);
        y = 72;
        y = Line(writer, hebo, y, "4. Supply chain", 13);
        y = Line(writer, helv, y, "Supply chain disruptions in 2024 delayed shipments of hardware appliances by up to six weeks.");
        y = Line(writer, helv, y, "These delays did not recur in 2025, and inventory levels returned to normal by the second quarter.");
        Line(writer, helv, y, "The company returned $350 million to shareholders.");
        writer.WriteText(page);

        doc.Save(path);
    }

    public static void WriteFinancialTable(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var doc = new Document();
        using Page page = doc.NewPage();
        EnsureFonts(page);
        page.InsertText(new Point(72, 72), "Acme Corporation — segment results", fontSize: 14, fontName: "hebo", fill: Ink);
        string[][] rows =
        {
            new[] { "Metric", "FY2024", "FY2025" },
            new[] { "Net revenue ($bn)", "3.66", "4.1" },
            new[] { "Operating margin", "16.9%", "18.4%" },
            new[] { "Capex ($m)", "540", "600" },
        };
        DrawTable(page, new Rect(72, 96, 540, 196), rows);
        page.InsertText(new Point(72, 220), "Figures are as printed in the annual report.", fontSize: 10, fontName: "helv", fill: Ink);
        doc.Save(path);
    }

    public static void WriteInvoice(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var doc = new Document();
        using Page page = doc.NewPage();
        EnsureFonts(page);
        page.InsertText(new Point(72, 64), "North Pier Supplies", fontSize: 16, fontName: "hebo", fill: Ink);
        page.InsertText(new Point(72, 84), "Invoice INV-1042", fontSize: 12, fontName: "hebo", fill: Ink);
        page.InsertText(new Point(72, 108), "Ship to", fontSize: 11, fontName: "hebo", fill: Ink);
        page.InsertText(new Point(72, 124), "Harbor Office", fontSize: 11, fontName: "helv", fill: Ink);
        page.InsertText(new Point(72, 140), "12 Harbor Lane", fontSize: 11, fontName: "helv", fill: Ink);
        page.InsertText(new Point(72, 156), "North Pier, NP1 4BT", fontSize: 11, fontName: "helv", fill: Ink);
        string[][] rows =
        {
            new[] { "Code", "Item", "Qty", "Price" },
            new[] { "NP-BOLT", "Bolt M12", "12", "1.40" },
            new[] { "NP-NUT", "Nut M12", "12", "0.80" },
            new[] { "", "Shackle 2t", "2", "18.50" },
        };
        DrawTable(page, new Rect(72, 180, 540, 280), rows);
        page.InsertText(new Point(72, 304), "Total  $56.20", fontSize: 12, fontName: "hebo", fill: Ink);
        doc.Save(path);
    }

    public static void WriteCustomerForm(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var doc = new Document();
        using Page page = doc.NewPage();
        EnsureFonts(page);
        page.InsertText(new Point(72, 72), "Customer information", fontSize: 16, fontName: "hebo", fill: Ink);
        AddLabeledField(page, "Full name", "fullName", "Ada Lovelace", 110);
        AddLabeledField(page, "Country", "country", "United Kingdom", 150);
        AddLabeledField(page, "Language", "language", "C#", 190);
        doc.Save(path);
    }

    public static void WriteCertificateTemplate(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var doc = new Document();
        using Page page = doc.NewPage(width: 792, height: 612);
        EnsureFonts(page);
        page.DrawRect(new Rect(36, 36, 756, 576), color: Rule, width: 2);
        page.InsertText(new Point(220, 160), "Certificate of Completion", fontSize: 28, fontName: "hebo", fill: Ink);
        page.InsertText(new Point(280, 220), "This certifies that", fontSize: 14, fontName: "helv", fill: Ink);
        page.DrawLine(new Point(180, 310), new Point(612, 310), color: Rule, width: 0.8f);
        page.InsertText(new Point(300, 360), "North Pier training", fontSize: 12, fontName: "helv", fill: Ink);
        doc.Save(path);
    }

    public static void WriteContract(string path, int pages = 8)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var doc = new Document();
        var helv = new Font(fontName: "helv");
        var hebo = new Font(fontName: "hebo");
        for (int i = 0; i < pages; i++)
        {
            Page page = doc.NewPage();
            var writer = new TextWriter(page.Rect);
            float y = 72;
            y = Line(writer, hebo, y, $"North Pier berth agreement — page {i + 1}", 14);
            y = Line(writer, helv, y, "The tenant shall keep the berth clear and file the noon report.");
            y = Line(writer, helv, y, $"Clause {i + 1} restates standing orders for timber, bolts, nuts, and shackles.");
            Line(writer, helv, y, "Inspect the crane rail before each shift.");
            writer.WriteText(page);
        }

        int w = 400, h = 500;
        byte[] samples = new byte[w * h * 3];
        new Random(1).NextBytes(samples);
        using var scanPix = new Pixmap(Colorspace.Rgb, w, h, samples, false);
        Page scan = doc.NewPage();
        scan.InsertImage(scan.Rect, pixmap: scanPix);
        doc.Save(path);
    }

    public static void WriteMemo(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var doc = new Document();
        using Page page = doc.NewPage();
        EnsureFonts(page);
        page.InsertText(new Point(72, 72), "Internal memo", fontSize: 16, fontName: "hebo", fill: Ink);
        page.InsertText(new Point(72, 108), "Counsel relies on two passages:", fontSize: 12, fontName: "helv", fill: Ink);
        page.InsertText(new Point(72, 140), "\"Net revenue increased 12% to $4.1 billion\"", fontSize: 12, fontName: "helv", fill: Ink);
        page.InsertText(new Point(72, 172), "\"inventory levels returned to normal by the second quarter\"", fontSize: 12, fontName: "helv", fill: Ink);
        page.InsertText(new Point(72, 204), "A third quote is repeated on two pages in the source set.", fontSize: 12, fontName: "helv", fill: Ink);
        page.InsertText(new Point(72, 236), "\"The company returned $350 million to shareholders\"", fontSize: 12, fontName: "helv", fill: Ink);
        doc.Save(path);
    }

    public static void WriteMixedDigitalAndScan(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string slip = Path.Combine(Path.GetTempPath(), "cookbook-ocr-slip.png");
        using (var slipDoc = new Document())
        {
            using Page slipPage = slipDoc.NewPage(width: 400, height: 80);
            EnsureFonts(slipPage);
            slipPage.InsertText(new Point(18, 48), "Unload timber before noon.", fontSize: 16, fontName: "helv", fill: Ink);
            using Pixmap pix = slipPage.GetPixmap(matrix: new Matrix(2, 2));
            pix.Save(slip);
        }

        using var doc = new Document();
        Page native = doc.NewPage();
        EnsureFonts(native);
        native.InsertText(new Point(72, 72), "Acme Corporation Annual Report 2025", fontSize: 14, fontName: "hebo", fill: Ink);
        native.InsertText(new Point(72, 108), "Net revenue increased 12% to $4.1 billion.", fontSize: 12, fontName: "helv", fill: Ink);

        Page scan = doc.NewPage();
        EnsureFonts(scan);
        scan.InsertText(new Point(72, 72), "Scanned slip (image only)", fontSize: 12, fontName: "hebo", fill: Ink);
        scan.InsertImage(new Rect(72, 100, 472, 180), filename: slip);
        doc.Save(path);
        File.Delete(slip);
    }

    public static void WriteMeasurementReport(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var doc = new Document();
        using Page page = doc.NewPage();
        EnsureFonts(page);
        page.InsertText(new Point(72, 64), "Crane-rail gauge readings (mm)", fontSize: 14, fontName: "hebo", fill: Ink);
        string[][] rows =
        {
            new[] { "Station", "Reading" },
            new[] { "A1", "12.0" },
            new[] { "A2", "12.4" },
            new[] { "A3", "11.1" },
            new[] { "A4", "12.2" },
            new[] { "A5", "19.8" },
            new[] { "A6", "12.1" },
        };
        DrawTable(page, new Rect(72, 88, 320, 268), rows);
        page.InsertText(new Point(72, 292), "Spec 11.5–13.0 mm.", fontSize: 11, fontName: "helv", fill: Ink);
        doc.Save(path);
    }

    public static void WriteEmail(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var doc = new Document();
        using Page page = doc.NewPage();
        EnsureFonts(page);
        page.InsertText(new Point(72, 72), "From: stores@northpier.example", fontSize: 11, fontName: "helv", fill: Ink);
        page.InsertText(new Point(72, 90), "To: orders@northpier.example", fontSize: 11, fontName: "helv", fill: Ink);
        page.InsertText(new Point(72, 108), "Subject: Invoice INV-1042", fontSize: 11, fontName: "hebo", fill: Ink);
        page.InsertText(new Point(72, 140), "Please find invoice INV-1042 for this week's berth stores.", fontSize: 11, fontName: "helv", fill: Ink);
        page.InsertText(new Point(72, 158), "Ship to Harbor Office, 12 Harbor Lane, North Pier.", fontSize: 11, fontName: "helv", fill: Ink);
        doc.Save(path);
    }

    public static void WriteFontMix(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var doc = new Document();
        using (Page p = doc.NewPage())
        {
            var font = new Font(fontName: "helv");
            var writer = new TextWriter(p.Rect);
            writer.Append(new Point(72, 108), "North Pier standing orders — Helvetica", font, fontSize: 16);
            writer.WriteText(p);
        }
        using (Page p = doc.NewPage())
        {
            var font = new Font(fontName: "tiro");
            var writer = new TextWriter(p.Rect);
            writer.Append(new Point(72, 108), "North Pier standing orders — Times", font, fontSize: 16);
            writer.WriteText(p);
        }
        using (Page p = doc.NewPage())
        {
            var font = new Font(fontName: "cour");
            var writer = new TextWriter(p.Rect);
            writer.Append(new Point(72, 108), "North Pier standing orders — Courier", font, fontSize: 16);
            writer.WriteText(p);
        }
        doc.Save(path);
    }

    public static void EnsureFonts(Page page)
    {
        page.InsertFont("helv");
        page.InsertFont("hebo");
    }

    static void AddLabeledField(Page page, string label, string name, string value, float y)
    {
        page.InsertText(new Point(72, y + 14), label, fontSize: 11, fontName: "helv", fill: Ink);
        var widget = new Widget
        {
            FieldType = (int)PdfWidgetType.PDF_WIDGET_TYPE_TEXT,
            FieldName = name,
            FieldValue = value,
            Rect = new Rect(200, y, 520, y + 22),
            TextFont = "Helv",
            TextFontSize = 11,
        };
        page.AddWidget(widget);
    }

    static void DrawTable(Page page, Rect box, string[][] rows)
    {
        int cols = rows[0].Length;
        int n = rows.Length;
        float rowH = box.Height / n;
        float colW = box.Width / cols;
        page.DrawRect(box, color: Rule, width: 0.8f);
        for (int r = 1; r < n; r++)
        {
            float y = box.Y0 + r * rowH;
            page.DrawLine(new Point(box.X0, y), new Point(box.X1, y), color: Rule, width: 0.6f);
        }
        for (int c = 1; c < cols; c++)
        {
            float x = box.X0 + c * colW;
            page.DrawLine(new Point(x, box.Y0), new Point(x, box.Y1), color: Rule, width: 0.6f);
        }
        for (int r = 0; r < n; r++)
        {
            for (int c = 0; c < cols; c++)
            {
                string text = rows[r][c];
                if (string.IsNullOrEmpty(text))
                    continue;
                float x = box.X0 + c * colW + 6;
                float y = box.Y0 + r * rowH + 14;
                page.InsertText(new Point(x, y), text, fontSize: 10, fontName: r == 0 ? "hebo" : "helv", fill: Ink);
            }
        }
    }

    static float Line(TextWriter writer, Font font, float y, string text, float fontSize = 11)
    {
        writer.Append(new Point(72, y + fontSize), text, font, fontSize: fontSize);
        return y + fontSize + 6;
    }
}
