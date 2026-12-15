using System.Globalization;
using System.Text;
using MuPDF.NET;
using MuPDF.NET.Cookbook.Common;

namespace MuPDF.NET.Cookbook.PutAClientLogoOnAFilledReport;

internal static class Program
{
    const string Recipe = "put-a-client-logo-on-a-filled-report";
    const int LogoPage = 1; // page two
    const float Pad = 6;
    const float MinDpi = 150;
    const float RenderDpi = 72;
    const int Tolerance = 16;
    static readonly float[] Navy = { 0.1f, 0.2f, 0.4f };
    static readonly float[] Gray = { 0.45f, 0.45f, 0.45f };
    static readonly Rect LogoBox = new(355, 60, 535, 150);

    static void Main()
    {
        Console.OutputEncoding = new UTF8Encoding(false);
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        string outDir = RecipePaths.OutputDir(Recipe);
        string cwd = Directory.GetCurrentDirectory();
        Directory.SetCurrentDirectory(outDir);
        try
        {
            Directory.CreateDirectory("filled");
            Directory.CreateDirectory("logos");

            DrawToPng("logos/harbor_pine.png", 360, 100, Harbor);
            DrawToPng("logos/kestrel.png", 150, 215, Kestrel, alpha: false);
            using (var pix = new Pixmap("logos/kestrel.png"))
                pix.Save("logos/kestrel.jpg");
            File.Delete("logos/kestrel.png");
            DrawToPng("logos/mill_lane.png", 45, 45, MillLane);

            DrawToPng("brightline.png", 180, 52, Brightline);
            DrawToPng("placeholder.png", 200, 100, Placeholder, alpha: false);

            foreach (Dictionary<string, string> record in Records)
                MakeReport($"filled/{record["id"]}.pdf", record);

            var clients = new List<ClientPair>
            {
                new() { Report = "filled/harbor_pine.pdf", Logo = "logos/harbor_pine.png" },
                new() { Report = "filled/kestrel.pdf", Logo = "logos/kestrel.jpg" },
                new() { Report = "filled/mill_lane.pdf", Logo = "logos/mill_lane.png" },
            };
            foreach (ClientPair client in clients)
            {
                using var pix = new Pixmap(client.Logo);
                Console.WriteLine($"{client.Report,-24} logo {client.Logo,-22} {pix.Width} x {pix.Height} px");
            }

            using (var doc = Document.Open(clients[0].Report))
            {
                Dictionary<string, FieldSnap> fields = Snapshot(doc);
                foreach ((string name, FieldSnap f) in fields)
                    Console.WriteLine($"page {f.Page + 1}  {name,-16} {Clip(f.Value, 60)}");

                var (box, placeholderInfo) = FindLogoBox(doc);
                Console.WriteLine();
                Console.WriteLine($"logo box on page 2: {FmtRect(box)} ({box.Width:0} x {box.Height:0} pt)");
                Console.WriteLine($"placeholder xref: {XrefOf(placeholderInfo)}");
                List<Dictionary<string, object>> page1 = ImageInfo(doc[0], xrefs: true);
                Console.WriteLine("images on page 1: [" +
                    string.Join(", ", page1.Select(i => $"({XrefOf(i)}, {FmtRect(BboxOf(i))})")) + "]");

                using Pixmap preview = doc[LogoPage].GetPixmap(dpi: 60, clip: new Rect(0, 0, 595, 420));
                preview.Save("placeholder_preview.png");
            }

            var plans = new List<LogoPlan>();
            foreach (ClientPair client in clients)
            {
                using var doc = Document.Open(client.Report);
                var (box, _) = FindLogoBox(doc);
                LogoPlan plan = PlanLogo(box, client.Logo);
                plans.Add(plan);
                (int w, int h) = plan.Pixels;
                Rect r = plan.Rect;
                string warn = plan.Warnings.Count > 0 ? string.Join("; ", plan.Warnings) : "ok";
                Console.WriteLine($"{plan.Logo,-22} {w,4} x {h,-4} px -> {r.Width,5:0.0} x {r.Height,5:0.0} pt " +
                                  $"at ({r.X0:0.0}, {r.Y0:0.0})  {plan.Dpi,4:0} dpi  {warn}");
            }

            using (var demo = new Document())
            {
                Rect box = plans[0].Box ?? LogoBox;
                Page page = demo.NewPage(width: 2 * box.Width + 60, height: plans.Count * (box.Height + 20) + 20);
                for (int i = 0; i < plans.Count; i++)
                {
                    LogoPlan plan = plans[i];
                    for (int j = 0; j < 2; j++)
                    {
                        bool keep = j == 1;
                        var cell = new Rect(20 + j * (box.Width + 20), 20 + i * (box.Height + 20), 0, 0);
                        cell.X1 = cell.X0 + box.Width;
                        cell.Y1 = cell.Y0 + box.Height;
                        page.DrawRect(cell, color: Gray, dashes: "[3] 0", width: 0.5f);
                        Rect target = keep ? FitRect(cell, plan.Pixels.W, plan.Pixels.H) : cell;
                        page.InsertImage(target, filename: plan.Logo, keepProportion: keep);
                    }
                }
                using Pixmap demoPix = page.GetPixmap(dpi: 110);
                demoPix.Save("fit_demo.png");
            }

            Directory.CreateDirectory("with_logo");
            var results = new List<LogoPlan>();
            foreach (ClientPair client in clients)
            {
                string dest = "with_logo/" + Path.GetFileName(client.Report);
                results.Add(PlaceLogo(client.Report, client.Logo, dest));
                Console.WriteLine($"saved {dest}");
            }

            using (var strip = new Document())
            {
                Page sheet = strip.NewPage(width: 3 * 300 + 40, height: 230);
                for (int i = 0; i < results.Count; i++)
                {
                    var cell = new Rect(10 + i * 310, 10, 310 + i * 310, 220);
                    using (var doc = Document.Open(results[i].Output))
                    using (Pixmap top = doc[LogoPage].GetPixmap(dpi: 150, clip: new Rect(0, 0, 595, 420)))
                        sheet.InsertImage(cell, pixmap: top);
                    sheet.DrawRect(cell, color: Gray, width: 0.5f);
                }
                using Pixmap pix = sheet.GetPixmap(dpi: 100);
                pix.Save("logos_on_page2.png");
            }

            var rows = new List<Dictionary<string, string>>();
            foreach (LogoPlan res in results)
            {
                var (problems, nFields) = CheckReport(res);
                string status = problems.Count > 0 ? "failed" : (res.Warnings.Count > 0 ? "check logo" : "ready");
                if (problems.Count == 0)
                    Console.WriteLine($"{res.Output}: {status} ({nFields} fields unchanged)");
                else
                    Console.WriteLine($"{res.Output}: FAILED");
                foreach (string p in problems.Concat(res.Warnings))
                    Console.WriteLine($"   - {p}");
                Rect r = res.Rect;
                rows.Add(new Dictionary<string, string>
                {
                    ["report"] = res.Output,
                    ["logo"] = res.Logo,
                    ["logo_pixels"] = $"{res.Pixels.W}x{res.Pixels.H}",
                    ["placed_at"] = $"{r.X0:0.0},{r.Y0:0.0},{r.X1:0.0},{r.Y1:0.0}",
                    ["effective_dpi"] = Math.Round(res.Dpi).ToString(CultureInfo.InvariantCulture),
                    ["status"] = status,
                    ["notes"] = string.Join("; ", problems.Concat(res.Warnings)),
                });
            }

            WriteCsv("logo_report.csv",
                new[] { "report", "logo", "logo_pixels", "placed_at", "effective_dpi", "status", "notes" },
                rows.Select(row => new[]
                {
                    row["report"], row["logo"], row["logo_pixels"], row["placed_at"],
                    row["effective_dpi"], row["status"], row["notes"],
                }));

            if (rows.Any(row => row["status"] == "failed"))
                throw new InvalidOperationException("a saved report failed its check");
            Console.WriteLine();
            Console.WriteLine("all reports passed: field values unchanged, pages unchanged outside the box, logos in proportion");

            const string badPath = "bad_copy.pdf";
            using (var src = Document.Open(clients[0].Report))
            {
                var (_, placeholder) = FindLogoBox(src);
                src[LogoPage].ReplaceImage(XrefOf(placeholder), filename: clients[0].Logo);
                using var bad = new Document();
                bad.InsertPdf(src, fromPage: 0, toPage: 0);
                Page stamped = bad.NewPage(width: src[LogoPage].Rect.Width, height: src[LogoPage].Rect.Height);
                stamped.ShowPdfPage(stamped.Rect, src, LogoPage);
                bad.Save(badPath);
            }

            LogoPlan badRes = results[0].Copy();
            badRes.Output = badPath;
            var (badProblems, _) = CheckReport(badRes);
            foreach (string p in badProblems)
                Console.WriteLine($"- {p}");

            foreach (string name in new[] { "placeholder_preview.png", "fit_demo.png", "logos_on_page2.png" })
                File.Copy(name, RecipePaths.RecipeFile(Recipe, name), true);
        }
        finally
        {
            Directory.SetCurrentDirectory(cwd);
        }
    }

    static readonly Dictionary<string, string>[] Records =
    {
        new()
        {
            ["id"] = "harbor_pine", ["client_name"] = "Harbor & Pine Family Dental",
            ["site_address"] = "41 Quay Street, Port Ellis", ["period"] = "Q3 2026",
            ["account_manager"] = "Dana Whitlock", ["visits"] = "12",
            ["open_issues"] = "1 (HVAC filter backorder)",
            ["summary"] = "All scheduled visits completed. Sterilization room extractor serviced in August. One HVAC filter is on backorder and will be fitted at the next visit.",
            ["next_visit"] = "14 Oct 2026", ["approved_by"] = "R. Osei", ["approved_on"] = "02 Oct 2026",
        },
        new()
        {
            ["id"] = "kestrel", ["client_name"] = "Kestrel Outdoor Co.",
            ["site_address"] = "Unit 7, Fernhill Trading Estate", ["period"] = "Q3 2026",
            ["account_manager"] = "Sam Ortega", ["visits"] = "9", ["open_issues"] = "0",
            ["summary"] = "Warehouse lighting upgrade finished on schedule. Loading bay door sensors recalibrated. No open issues.",
            ["next_visit"] = "21 Oct 2026", ["approved_by"] = "R. Osei", ["approved_on"] = "03 Oct 2026",
        },
        new()
        {
            ["id"] = "mill_lane", ["client_name"] = "Mill Lane Bakery",
            ["site_address"] = "3 Mill Lane, Ashby", ["period"] = "Q3 2026",
            ["account_manager"] = "Dana Whitlock", ["visits"] = "6",
            ["open_issues"] = "2 (oven hood, rear door seal)",
            ["summary"] = "Oven hood grease filters due for replacement. Rear door seal worn; quote sent on 25 Sep.",
            ["next_visit"] = "09 Oct 2026", ["approved_by"] = "M. Fennimore", ["approved_on"] = "03 Oct 2026",
        },
    };

    static string DrawToPng(string path, float width, float height, Action<Page> draw, bool alpha = true)
    {
        using var tmp = new Document();
        Page page = tmp.NewPage(width: width, height: height);
        draw(page);
        using Pixmap pix = page.GetPixmap(dpi: 144, alpha: alpha);
        pix.Save(path);
        return path;
    }

    static void Harbor(Page page)
    {
        page.DrawCircle(new Point(40, 55), 30, fill: new float[] { 0.05f, 0.35f, 0.45f });
        page.DrawPolyline(new[] { new Point(22, 70), new Point(40, 32), new Point(58, 70) },
            color: new float[] { 1, 1, 1 }, width: 4);
        page.InsertText(new Point(85, 58), "Harbor & Pine", fontName: "hebo", fontSize: 34,
            fill: new float[] { 0.05f, 0.35f, 0.45f });
        page.InsertText(new Point(87, 82), "FAMILY DENTAL", fontName: "helv", fontSize: 14,
            fill: new float[] { 0.3f, 0.5f, 0.3f });
    }

    static void Kestrel(Page page)
    {
        page.DrawRect(page.Rect, fill: new float[] { 1, 1, 1 });
        page.DrawPolyline(new[]
        {
            new Point(15, 15), new Point(135, 15), new Point(135, 120),
            new Point(75, 190), new Point(15, 120), new Point(15, 15),
        }, color: new float[] { 0.45f, 0.2f, 0.05f }, fill: new float[] { 0.85f, 0.55f, 0.2f }, width: 4);
        page.DrawPolyline(new[]
        {
            new Point(40, 80), new Point(75, 55), new Point(110, 80), new Point(75, 70), new Point(40, 80),
        }, color: new float[] { 0.3f, 0.12f, 0.02f }, fill: new float[] { 0.3f, 0.12f, 0.02f });
        page.InsertText(new Point(40, 140), "KESTREL", fontName: "hebo", fontSize: 15,
            fill: new float[] { 0.3f, 0.12f, 0.02f });
        page.InsertText(new Point(33, 205), "OUTDOOR CO.", fontName: "helv", fontSize: 12,
            fill: new float[] { 0.3f, 0.12f, 0.02f });
    }

    static void MillLane(Page page)
    {
        page.DrawRect(page.Rect, fill: new float[] { 0.6f, 0.15f, 0.2f });
        page.InsertText(new Point(6, 28), "ML", fontName: "hebo", fontSize: 24, fill: new float[] { 1, 1, 1 });
    }

    static void Brightline(Page page)
    {
        page.DrawRect(new Rect(4, 8, 40, 44), fill: new float[] { 0.95f, 0.65f, 0.1f });
        page.InsertText(new Point(50, 36), "Brightline", fontName: "hebo", fontSize: 26, fill: Navy);
    }

    static void Placeholder(Page page)
    {
        page.DrawRect(page.Rect + new Rect(2, 2, -2, -2), color: Gray, fill: new float[] { 0.93f, 0.93f, 0.93f },
            dashes: "[6] 0", width: 2);
        page.InsertText(new Point(48, 56), "CLIENT LOGO", fontName: "helv", fontSize: 18, fill: Gray);
    }

    static void AddTextField(Page page, string name, Rect rect, string value, bool multiline = false)
    {
        var widget = new Widget
        {
            FieldType = (int)WidgetType.Text,
            FieldName = name,
            Rect = new Rect(rect),
            TextFontSize = 10,
            FieldValue = value,
        };
        if (multiline)
            widget.FieldFlags = Constants.PDF_TX_FIELD_IS_MULTILINE;
        page.AddWidget(widget);
    }

    static void Label(Page page, float x, float y, string text) =>
        page.InsertText(new Point(x, y), text, fontName: "helv", fontSize: 9, fill: Gray);

    static void MakeReport(string path, Dictionary<string, string> record)
    {
        using var doc = new Document();
        doc.NewPage();
        doc.NewPage();
        Page p1 = doc[0];
        Page p2 = doc[1];

        p1.InsertImage(new Rect(60, 50, 240, 102), filename: "brightline.png");
        p1.InsertText(new Point(60, 150), "Quarterly Facilities Report", fontName: "hebo", fontSize: 22, fill: Navy);
        var rows = new (string Key, string Text)[]
        {
            ("client_name", "Client"), ("site_address", "Site"), ("period", "Period"),
            ("account_manager", "Account manager"), ("visits", "Visits completed"),
            ("open_issues", "Open issues"),
        };
        for (int i = 0; i < rows.Length; i++)
        {
            float y = 200 + i * 40;
            Label(p1, 60, y + 13, rows[i].Text);
            AddTextField(p1, rows[i].Key, new Rect(170, y, 535, y + 18), record[rows[i].Key]);
        }
        p1.InsertText(new Point(60, 800), "Brightline Facilities · Page 1", fontName: "helv", fontSize: 8, fill: Gray);

        p2.InsertText(new Point(60, 85), "Prepared for", fontName: "helv", fontSize: 11, fill: Gray);
        p2.InsertText(new Point(60, 112), record["client_name"], fontName: "hebo", fontSize: 16, fill: Navy);
        p2.DrawLine(new Point(60, 170), new Point(535, 170), color: Gray, width: 0.5f);
        p2.InsertImage(LogoBox, filename: "placeholder.png", keepProportion: false);
        Label(p2, 60, 200, "Summary");
        AddTextField(p2, "summary", new Rect(60, 206, 535, 300), record["summary"], multiline: true);
        Label(p2, 60, 330, "Next visit");
        AddTextField(p2, "next_visit", new Rect(170, 317, 330, 335), record["next_visit"]);
        Label(p2, 60, 370, "Approved by");
        AddTextField(p2, "approved_by", new Rect(170, 357, 400, 375), record["approved_by"]);
        Label(p2, 410, 370, "Date");
        AddTextField(p2, "approved_on", new Rect(440, 357, 535, 375), record["approved_on"]);
        p2.InsertText(new Point(60, 800), "Brightline Facilities · Page 2", fontName: "helv", fontSize: 8, fill: Gray);
        doc.Save(path);
    }

    static Dictionary<string, FieldSnap> Snapshot(Document doc)
    {
        var fields = new Dictionary<string, FieldSnap>();
        for (int i = 0; i < doc.PageCount; i++)
        {
            Page page = doc[i];
            foreach (Widget widget in page.Widgets())
            {
                string shown = ((string)page.GetText("text", widget.Rect) ?? "").Trim();
                fields[widget.FieldName] = new FieldSnap
                {
                    Page = page.Number,
                    Type = widget.FieldTypeString,
                    Rect = (
                        MathF.Round(widget.Rect.X0, 2),
                        MathF.Round(widget.Rect.Y0, 2),
                        MathF.Round(widget.Rect.X1, 2),
                        MathF.Round(widget.Rect.Y1, 2)),
                    Flags = widget.FieldFlags,
                    Value = widget.FieldValue ?? "",
                    Shown = string.Join(" ", shown.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)),
                };
            }
        }
        return fields;
    }

    static (Rect Box, Dictionary<string, object> Info) FindLogoBox(Document doc, int pageNumber = LogoPage)
    {
        List<Dictionary<string, object>> images = ImageInfo(doc[pageNumber], xrefs: true);
        if (images.Count != 1)
            throw new InvalidOperationException(
                $"page {pageNumber + 1} has {images.Count} images, expected one placeholder");
        return (BboxOf(images[0]), images[0]);
    }

    static Rect FitRect(Rect box, float width, float height, float pad = Pad)
    {
        Rect inner = box + new Rect(pad, pad, -pad, -pad);
        float scale = Math.Min(inner.Width / width, inner.Height / height);
        float w = width * scale, h = height * scale;
        float x0 = inner.X0 + (inner.Width - w) / 2;
        float y0 = inner.Y0 + (inner.Height - h) / 2;
        return new Rect(x0, y0, x0 + w, y0 + h);
    }

    static LogoPlan PlanLogo(Rect box, string logoPath)
    {
        using var pix = new Pixmap(logoPath);
        Rect target = FitRect(box, pix.Width, pix.Height);
        float dpi = pix.Width / (target.Width / 72f);
        var warnings = new List<string>();
        if (dpi < MinDpi)
            warnings.Add($"low resolution: {dpi:0} dpi at this size (want {MinDpi}+)");
        return new LogoPlan
        {
            Logo = logoPath,
            Pixels = (pix.Width, pix.Height),
            Rect = target,
            Dpi = dpi,
            Warnings = warnings,
            Box = box,
        };
    }

    static LogoPlan PlaceLogo(string reportPath, string logoPath, string outPath)
    {
        using var doc = Document.Open(reportPath);
        var (box, placeholder) = FindLogoBox(doc);
        LogoPlan plan = PlanLogo(box, logoPath);

        Page page = doc[LogoPage];
        page.AddRedactAnnot(box);
        page.ApplyRedactions(images: 1, graphics: 0, text: 1);
        page = doc[LogoPage];
        if (page.GetImageInfo().Count > 0)
            throw new InvalidOperationException($"{reportPath}: the placeholder is still on page {LogoPage + 1}");

        page.InsertImage(plan.Rect, filename: logoPath);
        doc.Save(outPath, garbage: 3, deflate: 1);
        plan.Report = reportPath;
        plan.Output = outPath;
        plan.Box = box;
        plan.PlaceholderDigest = DigestOf(placeholder);
        return plan;
    }

    static byte[] Render(Document doc, int pageNumber, Rect? blank = null)
    {
        using Pixmap pix = doc[pageNumber].GetPixmap(dpi: RenderDpi);
        if (blank != null)
        {
            IRect area = (blank * new Matrix(RenderDpi / 72f, RenderDpi / 72f)).IRect;
            area = area + new IRect(-2, -2, 2, 2);
            int n = pix.N;
            var white = Enumerable.Repeat(1f, n).ToArray();
            pix.SetRect(area, white);
        }
        return pix.Samples;
    }

    static (List<string> Problems, int FieldCount) CheckReport(LogoPlan res)
    {
        var problems = new List<string>();
        using var original = Document.Open(res.Report);
        using var saved = Document.Open(res.Output);

        Dictionary<string, FieldSnap> before = Snapshot(original), after = Snapshot(saved);
        foreach (string name in before.Keys.Union(after.Keys).OrderBy(n => n, StringComparer.Ordinal))
        {
            if (!after.ContainsKey(name))
                problems.Add($"field {name} is missing");
            else if (!before.ContainsKey(name))
                problems.Add($"field {name} is new");
            else
            {
                FieldSnap b = before[name], a = after[name];
                if (a.Page != b.Page)
                    problems.Add($"field {name}: page changed from {b.Page} to {a.Page}");
                if (a.Type != b.Type)
                    problems.Add($"field {name}: type changed from {Repr(b.Type)} to {Repr(a.Type)}");
                if (a.Rect != b.Rect)
                    problems.Add($"field {name}: rect changed from {Repr(b.Rect)} to {Repr(a.Rect)}");
                if (a.Flags != b.Flags)
                    problems.Add($"field {name}: flags changed from {b.Flags} to {a.Flags}");
                if (a.Value != b.Value)
                    problems.Add($"field {name}: value changed from {Repr(b.Value)} to {Repr(a.Value)}");
                if (a.Shown != b.Shown)
                    problems.Add($"field {name}: shown changed from {Repr(b.Shown)} to {Repr(a.Shown)}");
            }
        }

        if (saved.PageCount != original.PageCount)
            problems.Add($"page count changed to {saved.PageCount}");
        for (int pno = 0; pno < original.PageCount; pno++)
        {
            Rect? blank = pno == LogoPage ? res.Box : null;
            byte[] oldPixels = Render(original, pno, blank);
            byte[] newPixels = Render(saved, pno, blank);
            int changed = 0;
            int n = Math.Min(oldPixels.Length, newPixels.Length);
            for (int i = 0; i < n; i++)
            {
                if (Math.Abs(oldPixels[i] - newPixels[i]) > Tolerance)
                    changed++;
            }
            if (oldPixels.Length != newPixels.Length)
                changed += Math.Abs(oldPixels.Length - newPixels.Length);
            if (changed > 0)
                problems.Add($"page {pno + 1} looks different outside the logo box ({changed} color values)");
            if (pno != LogoPage)
            {
                List<string> oldDigests = ImageInfo(original[pno], hashes: true)
                    .Select(DigestKey).OrderBy(s => s, StringComparer.Ordinal).ToList();
                List<string> newDigests = ImageInfo(saved[pno], hashes: true)
                    .Select(DigestKey).OrderBy(s => s, StringComparer.Ordinal).ToList();
                if (!oldDigests.SequenceEqual(newDigests))
                    problems.Add($"images on page {pno + 1} changed");
            }
        }

        List<Dictionary<string, object>> images = ImageInfo(saved[LogoPage], hashes: true);
        if (images.Count != 1)
            problems.Add($"page {LogoPage + 1} has {images.Count} images, expected 1");
        else
        {
            Dictionary<string, object> image = images[0];
            Rect placed = BboxOf(image);
            if (!res.Box!.Contains(placed))
                problems.Add($"logo at {placed} is not inside the box {res.Box}");
            float fileRatio = (float)res.Pixels.W / res.Pixels.H;
            float placedRatio = placed.Width / placed.Height;
            if (Math.Abs(placedRatio / fileRatio - 1) > 0.005f)
                problems.Add($"logo is stretched: ratio {placedRatio:0.000}, file {fileRatio:0.000}");
            byte[] digest = DigestOf(image);
            if (res.PlaceholderDigest != null && digest.SequenceEqual(res.PlaceholderDigest))
                problems.Add("the placeholder is still there");
            int width = Convert.ToInt32(image["width"], CultureInfo.InvariantCulture);
            int height = Convert.ToInt32(image["height"], CultureInfo.InvariantCulture);
            if (width != res.Pixels.W || height != res.Pixels.H)
                problems.Add($"logo is {width} x {height} px, file is {res.Pixels}");
        }
        return (problems, after.Count);
    }

    static List<Dictionary<string, object>> ImageInfo(Page page, bool hashes = false, bool xrefs = false) =>
        page.GetImageInfoDict(hashes, xrefs);

    static Rect BboxOf(Dictionary<string, object> info)
    {
        if (!info.TryGetValue("bbox", out object? bbox))
            throw new InvalidOperationException("image info has no bbox");
        if (bbox is Rect r)
            return new Rect(r);
        if (bbox is float[] f && f.Length >= 4)
            return new Rect(f[0], f[1], f[2], f[3]);
        throw new InvalidOperationException($"unexpected bbox type {bbox.GetType().Name}");
    }

    static int XrefOf(Dictionary<string, object> info) =>
        info.TryGetValue("xref", out object? xref) ? Convert.ToInt32(xref, CultureInfo.InvariantCulture) : 0;

    static byte[] DigestOf(Dictionary<string, object> info)
    {
        if (info.TryGetValue("digest", out object? d) && d is byte[] b)
            return b;
        return Array.Empty<byte>();
    }

    static string DigestKey(Dictionary<string, object> info) => Convert.ToHexString(DigestOf(info));

    static string FmtRect(Rect r) =>
        $"Rect({r.X0:0.0}, {r.Y0:0.0}, {r.X1:0.0}, {r.Y1:0.0})";

    static string Clip(string s, int n) => s.Length <= n ? s : s[..n];

    static string Repr(object value) => value switch
    {
        string s => "'" + s + "'",
        _ => value.ToString() ?? "",
    };

    static void WriteCsv(string path, IReadOnlyList<string> header, IEnumerable<string[]> rows)
    {
        using var writer = new StreamWriter(path, false, new UTF8Encoding(false));
        writer.WriteLine(string.Join(",", header));
        foreach (string[] row in rows)
            writer.WriteLine(string.Join(",", row.Select(Csv)));
    }

    static string Csv(string value)
    {
        if (value.Contains('"') || value.Contains(',') || value.Contains('\n') || value.Contains('\r'))
            return $"\"{value.Replace("\"", "\"\"")}\"";
        return value;
    }

    sealed class ClientPair
    {
        public string Report = "";
        public string Logo = "";
    }

    sealed class FieldSnap
    {
        public int Page;
        public string Type = "";
        public (float X0, float Y0, float X1, float Y1) Rect;
        public int Flags;
        public string Value = "";
        public string Shown = "";
    }

    sealed class LogoPlan
    {
        public string Logo = "";
        public (int W, int H) Pixels;
        public Rect Rect = new();
        public float Dpi;
        public List<string> Warnings = new();
        public string Report = "";
        public string Output = "";
        public Rect? Box;
        public byte[]? PlaceholderDigest;

        public LogoPlan Copy() => new()
        {
            Logo = Logo,
            Pixels = Pixels,
            Rect = new Rect(Rect),
            Dpi = Dpi,
            Warnings = new List<string>(Warnings),
            Report = Report,
            Output = Output,
            Box = Box == null ? null : new Rect(Box),
            PlaceholderDigest = PlaceholderDigest,
        };
    }
}
