using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using MuPDF.NET;
using MuPDF.NET.Cookbook.Common;

namespace MuPDF.NET.Cookbook.ReuseAFieldMappingAfterATemplateChanges;

internal static class Program
{
    const string Recipe = "reuse-a-field-mapping-after-a-template-changes";
    const float LabelSize = 10;
    static readonly float[] Navy = { 0.1f, 0.2f, 0.4f };
    static readonly float[] White = { 1f, 1f, 1f };
    static readonly float[] Red = { 0.85f, 0f, 0f };
    static readonly float[] Green = { 0f, 0.6f, 0.3f };
    static readonly float[] Grey = { 0.5f, 0.5f, 0.5f };
    static readonly float[] Footer = { 0.4f, 0.4f, 0.4f };

    static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    //            key               label                  page  x    y    input width
    static readonly LayoutRow[] V1 =
    {
        new("customer_name",    "Customer name:",      0,  60, 130, 180),
        new("account_number",   "Account number:",     0, 330, 130, 140),
        new("phone",            "Phone:",              0,  60, 160, 190),
        new("email",            "Email:",              0, 330, 160, 190),
        new("equipment",        "Equipment:",          0,  60, 210, 420),
        new("serial_number",    "Serial number:",      0,  60, 240, 200),
        new("rental_start",     "Rental start:",       0,  60, 290, 120),
        new("rental_end",       "Rental end:",         0, 330, 290, 120),
        new("daily_rate",       "Daily rate:",         0,  60, 320, 100),
        new("deposit",          "Deposit:",            0, 330, 320, 100),
        new("delivery_address", "Delivery address:",   0,  60, 370, 400),
        new(null,               "Customer signature:", 0,  60, 460, 180),
        new("signed_on",        "Date:",               0, 380, 460, 120),
    };

    static readonly LayoutRow[] V2 =
    {
        new(null, "Customer name:", 0, 60, 170, 180), new(null, "Customer ID:", 0, 330, 170, 140),
        new(null, "Email:", 0, 60, 200, 230), new(null, "Phone:", 0, 330, 200, 190),
        new(null, "Equipment:", 0, 60, 250, 240), new(null, "Purchase order:", 0, 380, 250, 100),
        new(null, "Serial number:", 0, 60, 280, 200),
        new(null, "Rental start:", 0, 60, 330, 120), new(null, "Rental end:", 0, 330, 330, 120),
        new(null, "Daily rate:", 0, 60, 360, 100), new(null, "Deposit:", 0, 330, 360, 100),
        new(null, "Date:", 0, 60, 430, 110), new(null, "Time window:", 0, 330, 430, 120),
        new(null, "Customer signature:", 0, 60, 520, 180), new(null, "Date:", 0, 380, 520, 120),
        new(null, "Delivery address:", 1, 60, 130, 400), new(null, "Delivery instructions:", 1, 60, 160, 380),
    };

    static readonly Dictionary<string, Decision> Decisions = new()
    {
        ["account_number"] = new Decision { Label = "Customer ID:" },
        ["signed_on"] = new Decision { Occurrence = 2 },
        ["equipment"] = new Decision { Width = 240 },
    };

    static readonly Dictionary<string, string> Record = new()
    {
        ["customer_name"] = "Harbour Light Marine Supplies",
        ["account_number"] = "C-22071",
        ["phone"] = "(360) 555-0190",
        ["email"] = "dana@harbourlight.example",
        ["equipment"] = "Telehandler, 3.5 t, 13 m reach",
        ["serial_number"] = "JLG-1255-0042817",
        ["rental_start"] = "Jan 4, 2027",
        ["rental_end"] = "Jan 29, 2027",
        ["daily_rate"] = "$310.00",
        ["deposit"] = "$1,500.00",
        ["delivery_address"] = "1200 Quay Street, Port Ellis, WA 98110",
        ["signed_on"] = "Dec 9, 2026",
    };

    static Dictionary<string, MappingEntry> OldMapping = new();
    static Dictionary<string, List<(int Page, Rect Rect)>> OldIndex = new();
    static Dictionary<string, List<(int Page, Rect Rect)>> NewIndex = new();
    static Document? NewDoc;

    static void Main()
    {
        Console.OutputEncoding = new UTF8Encoding(false);
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        string outDir = RecipePaths.OutputDir(Recipe);
        string cwd = Directory.GetCurrentDirectory();
        Directory.SetCurrentDirectory(outDir);
        try
        {
            File.WriteAllText(
                "mapping_v1.json",
                JsonSerializer.Serialize(MakeTemplate("rental_v1.pdf", V1, 1), JsonOpts),
                new UTF8Encoding(false));
            MakeTemplate("rental_v2.pdf", V2, 2);

            const string oldTemplate = "rental_v1.pdf";
            const string newTemplate = "rental_v2.pdf";
            const string oldMappingPath = "mapping_v1.json";
            OldMapping = JsonSerializer.Deserialize<Dictionary<string, MappingEntry>>(
                File.ReadAllText(oldMappingPath), JsonOpts)!;
            Console.WriteLine($"{OldMapping.Count} entries in {oldMappingPath}");

            var oldBoxes = OldMapping.Values.Select(m => (m.Page, ToRect(m.InputRect), Red)).ToList();
            ShowBoxes(oldTemplate, oldBoxes, "old_mapping_on_v1.png");
            ShowBoxes(newTemplate, oldBoxes, "old_mapping_on_v2.png");

            using var oldDoc = Document.Open(oldTemplate);
            NewDoc = Document.Open(newTemplate);
            OldIndex = LabelIndex(oldDoc);
            NewIndex = LabelIndex(NewDoc);

            foreach (var (key, m) in OldMapping)
            {
                var hits = Hits(NewIndex, m.Label);
                string found = hits.Count switch
                {
                    0 => "DISAPPEARED",
                    1 => "found",
                    _ => $"AMBIGUOUS, {hits.Count} times",
                };
                string where = string.Join(", ", hits.Select(h => $"page {h.Page + 1}"));
                Console.WriteLine($"{key,-17} {($"'{m.Label}'"),-22} {found,-20} {where}");
            }

            var newLabels = NewIndex.Keys.Where(t => LooksLikeLabel(t) && !OldIndex.ContainsKey(t)).ToList();
            var moreOften = NewIndex.Keys.Where(t =>
                LooksLikeLabel(t) && OldIndex.ContainsKey(t) && NewIndex[t].Count > OldIndex[t].Count).ToList();
            Console.WriteLine("new labels on the revised form: " + string.Join(", ", newLabels));
            Console.WriteLine("labels that now occur more often: " + string.Join(", ", moreOften));

            Dictionary<string, MovedEntry> moved = MoveAll(new Dictionary<string, Decision>());
            Report(moved);

            var boxes = moved.Values
                .Where(e => e.InputRect != null)
                .Select(e => (e.Page!.Value, ToRect(e.InputRect!), e.Status == "moved" ? Green : Red))
                .ToList();
            ShowBoxes(newTemplate, boxes, "moved_v2_page1.png");

            moved = MoveAll(Decisions);
            Report(moved);
            if (moved.Values.Any(e => e.Status != "moved"))
                throw new InvalidOperationException("some entries still need a decision");

            var newMapping = new Dictionary<string, MappingEntry>();
            foreach (var (key, e) in moved)
            {
                var entry = new MappingEntry
                {
                    Page = e.Page!.Value,
                    Label = e.Label!,
                    LabelRect = e.LabelRect!,
                    InputRect = e.InputRect!,
                };
                if (Decisions.TryGetValue(key, out Decision? d))
                    entry.Decision = d;
                newMapping[key] = entry;
            }
            File.WriteAllText("mapping_v2.json", JsonSerializer.Serialize(newMapping, JsonOpts), new UTF8Encoding(false));
            Console.WriteLine();
            Console.WriteLine("saved mapping_v2.json");

            Fill(newTemplate, newMapping, Record, "filled_v2.pdf");
            using var check = Document.Open("filled_v2.pdf");
            var problems = new List<string>();
            foreach (var (key, m) in newMapping)
            {
                Rect rect = ToRect(m.InputRect);
                string found = string.Join(" ", ((string)check[m.Page].GetText("text", rect)).Split(
                    (char[]?)null, StringSplitOptions.RemoveEmptyEntries));
                if (found != Record[key])
                    problems.Add($"{key}: expected '{Record[key]}', found '{found}'");
            }
            Console.WriteLine(problems.Count == 0
                ? $"filled_v2.pdf passed: all {newMapping.Count} values read back from their input areas"
                : string.Join("\n", problems));

            for (int i = 0; i < check.PageCount; i++)
            {
                using Pixmap pix = check[i].GetPixmap(
                    dpi: 55,
                    clip: new Rect(0, 0, 612, i == 0 ? 560 : 200));
                pix.Save($"filled_v2_page{i + 1}.png");
            }
        }
        finally
        {
            NewDoc?.Close();
            NewDoc?.Dispose();
            NewDoc = null;
            Directory.SetCurrentDirectory(cwd);
        }

        foreach (string name in new[]
        {
            "old_mapping_on_v1.png", "old_mapping_on_v2.png", "moved_v2_page1.png",
            "filled_v2_page1.png", "filled_v2_page2.png",
        })
            File.Copy(RecipePaths.OutputFile(Recipe, name), RecipePaths.RecipeFile(Recipe, name), true);

        Console.WriteLine($"Saved: {RecipePaths.OutputFile(Recipe, "mapping_v2.json")}");
        Console.WriteLine($"Saved: {RecipePaths.OutputFile(Recipe, "filled_v2.pdf")}");
    }

    static Dictionary<string, MappingEntry> MakeTemplate(string path, LayoutRow[] layout, int version)
    {
        using var doc = new Document();
        int pages = 1 + layout.Max(e => e.Page);
        for (int i = 0; i < pages; i++)
            doc.NewPage();

        float header = version == 1 ? 60 : 100;
        Page page0 = doc[0];
        page0.InsertFont("helv");
        page0.InsertFont("hebo");
        page0.DrawRect(new Rect(0, 0, 612, header), fill: Navy, width: 0);
        page0.InsertText(new Point(60, header - 22), "Equipment Rental Agreement",
            fontName: "hebo", fontSize: 18, fill: White);
        if (version == 2)
        {
            page0.InsertText(new Point(60, header - 50), "Port Ellis Plant Hire", fontSize: 10, fill: White);
            page0.InsertText(new Point(60, 405), "Delivery", fontName: "hebo", fontSize: 11, fill: Navy);
            Page page1 = doc[1];
            page1.InsertFont("helv");
            page1.InsertFont("hebo");
            page1.InsertText(new Point(60, 90), "Delivery details", fontName: "hebo", fontSize: 11, fill: Navy);
        }

        var mapping = new Dictionary<string, MappingEntry>();
        foreach (LayoutRow row in layout)
        {
            Page page = doc[row.Page];
            page.InsertFont("helv");
            page.InsertText(new Point(row.X, row.Y), row.Label, fontSize: LabelSize);
            float x0 = row.X + Utils.GetTextLength(row.Label, "helv", LabelSize) + 6;
            page.DrawLine(new Point(x0, row.Y + 2), new Point(x0 + row.Width, row.Y + 2), color: Grey, width: 0.5f);
            if (row.Key != null)
            {
                List<Quad> found = page.SearchFor(row.Label, maxHits: 32);
                Rect labelRect = found[^1].Rect;
                mapping[row.Key] = new MappingEntry
                {
                    Page = row.Page,
                    Label = row.Label,
                    LabelRect = ToArray(labelRect),
                    InputRect = new[]
                    {
                        MathF.Round(x0, 1), row.Y - 11, MathF.Round(x0 + row.Width, 1), row.Y + 3,
                    },
                };
            }
        }

        for (int i = 0; i < doc.PageCount; i++)
        {
            Page page = doc[i];
            page.InsertText(
                new Point(60, 760),
                $"Form PE-R{version}   Page {page.Number + 1} of {doc.PageCount}",
                fontSize: 8, fill: Footer);
        }

        doc.Save(path, garbage: 3, deflate: 1);
        return mapping;
    }

    static void ShowBoxes(string path, List<(int Page, Rect Rect, float[] Color)> boxes, string outPng, int pageNo = 0)
    {
        using var doc = Document.Open(path);
        Page page = doc[pageNo];
        foreach (var (pno, rect, color) in boxes)
        {
            if (pno == pageNo)
                page.DrawRect(rect, color: color, width: 1.2f);
        }
        using Pixmap pix = page.GetPixmap(dpi: 55, clip: new Rect(0, 0, 612, 560));
        pix.Save(outPng);
    }

    static Dictionary<string, List<(int Page, Rect Rect)>> LabelIndex(Document doc)
    {
        var index = new Dictionary<string, List<(int, Rect)>>(StringComparer.Ordinal);
        for (int i = 0; i < doc.PageCount; i++)
        {
            Page page = doc[i];
            var info = (PageInfo)page.GetText("dict", sort: true);
            foreach (Block block in info.Blocks ?? new List<Block>())
            {
                foreach (Line line in block.Lines ?? new List<Line>())
                {
                    string raw = string.Concat((line.Spans ?? new List<Span>()).Select(s => s.Text ?? ""));
                    string text = string.Join(" ", raw.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
                    if (text.Length == 0)
                        continue;
                    if (!index.TryGetValue(text, out List<(int, Rect)>? list))
                    {
                        list = new List<(int, Rect)>();
                        index[text] = list;
                    }
                    list.Add((page.Number, new Rect(line.Bbox)));
                }
            }
        }
        return index;
    }

    static bool LooksLikeLabel(string text) => text.EndsWith(":", StringComparison.Ordinal);

    static List<(float X0, float X1, float Y)> BlankLines(Page page)
    {
        var lines = new List<(float, float, float)>();
        foreach (PathInfo d in page.GetDrawings())
        {
            foreach (Item item in d.Items ?? new List<Item>())
            {
                if (item.Type == "l" && item.P1 != null && item.LastPoint != null
                    && Math.Abs(item.P1.Y - item.LastPoint.Y) < 0.5f)
                {
                    lines.Add((
                        Math.Min(item.P1.X, item.LastPoint.X),
                        Math.Max(item.P1.X, item.LastPoint.X),
                        item.P1.Y));
                }
            }
        }
        return lines;
    }

    static List<string> CheckArea(Page page, Rect rect)
    {
        var problems = new List<string>();
        if (!page.Rect.Contains(rect))
            problems.Add("input area is outside the page");
        var overlapping = new List<string>();
        foreach (var w in page.GetTextWords())
        {
            if (new Rect(w.x0, w.y0, w.x1, w.y1).Intersects(rect))
                overlapping.Add(w.word);
        }
        if (overlapping.Count > 0)
            problems.Add($"input area overlaps text: {string.Join(" ", overlapping)}");
        bool onLine = BlankLines(page).Any(l =>
            l.X0 <= rect.X0 + 1 && rect.X1 - 1 <= l.X1 && rect.Y0 < l.Y && l.Y <= rect.Y1 + 3);
        if (!onLine)
            problems.Add("input area is not on a blank line");
        return problems;
    }

    static MovedEntry MoveEntry(MappingEntry m, string label, int? occurrence = null, float? width = null)
    {
        var hits = Hits(NewIndex, label);
        if (hits.Count == 0)
            return new MovedEntry { Status = "disappeared", Problems = { $"label '{label}' not on the revised form" } };
        if (hits.Count > 1 && occurrence is null)
        {
            string places = string.Join(", ", hits.Select(h => $"page {h.Page + 1} at y={h.Rect.Y0:0}"));
            return new MovedEntry
            {
                Status = "ambiguous",
                Problems = { $"label '{label}' occurs {hits.Count} times: {places}" },
            };
        }

        var (pageNo, newLabel) = hits[(occurrence ?? 1) - 1];
        Rect oldLabel = ToRect(m.LabelRect);
        Rect oldInput = ToRect(m.InputRect);
        float dx = oldInput.X0 >= oldLabel.X1
            ? newLabel.X1 - oldLabel.X1
            : newLabel.X0 - oldLabel.X0;
        float dy = newLabel.Y0 - oldLabel.Y0;
        Rect newInput = oldInput + new Rect(dx, dy, dx, dy);
        if (width is float w)
            newInput.X1 = newInput.X0 + w;
        List<string> problems = CheckArea(NewDoc![pageNo], newInput);
        var moved = new MovedEntry
        {
            Status = problems.Count == 0 ? "moved" : "check",
            Page = pageNo,
            Label = label,
            LabelRect = ToArray(newLabel),
            InputRect = ToArray(newInput),
            Shift = (Round1(dx), Round1(dy)),
        };
        moved.Problems.AddRange(problems);
        return moved;
    }

    static Dictionary<string, MovedEntry> MoveAll(Dictionary<string, Decision> decisions)
    {
        var moved = new Dictionary<string, MovedEntry>();
        foreach (var (key, m) in OldMapping)
        {
            decisions.TryGetValue(key, out Decision? d);
            moved[key] = MoveEntry(m, d?.Label ?? m.Label, d?.Occurrence, d?.Width);
        }
        return moved;
    }

    static void Report(Dictionary<string, MovedEntry> moved)
    {
        foreach (var (key, e) in moved)
        {
            string where = e.Page is int p
                ? $"page {p + 1}, shifted ({e.Shift!.Value.Dx.ToString("0.0", CultureInfo.InvariantCulture)}, {e.Shift.Value.Dy.ToString("0.0", CultureInfo.InvariantCulture)})"
                : "";
            Console.WriteLine($"{key,-17} {e.Status,-12} {where}");
            foreach (string problem in e.Problems)
                Console.WriteLine($"{"",-18}{problem}");
        }
    }

    static void Fill(string template, Dictionary<string, MappingEntry> mapping, Dictionary<string, string> record, string outPath)
    {
        using var doc = Document.Open(template);
        foreach (var (key, m) in mapping)
        {
            Rect rect = ToRect(m.InputRect);
            doc[m.Page].InsertText(new Point(rect.X0 + 2, rect.Y1 - 4), record[key], fontSize: 10, fill: Navy);
        }
        doc.Save(outPath, garbage: 3, deflate: 1);
    }

    static List<(int Page, Rect Rect)> Hits(Dictionary<string, List<(int Page, Rect Rect)>> index, string label) =>
        index.TryGetValue(label, out List<(int, Rect)>? list) ? list : new List<(int, Rect)>();

    static Rect ToRect(float[] r) => new(r[0], r[1], r[2], r[3]);

    static float[] ToArray(Rect r) =>
        new[] { MathF.Round(r.X0, 1), MathF.Round(r.Y0, 1), MathF.Round(r.X1, 1), MathF.Round(r.Y1, 1) };

    static float Round1(float v)
    {
        float r = MathF.Round(v, 1);
        return r == 0 ? 0 : r;
    }

    readonly record struct LayoutRow(string? Key, string Label, int Page, float X, float Y, float Width);

    sealed class MappingEntry
    {
        public int Page { get; set; }
        public string Label { get; set; } = "";
        public float[] LabelRect { get; set; } = Array.Empty<float>();
        public float[] InputRect { get; set; } = Array.Empty<float>();
        public Decision? Decision { get; set; }
    }

    sealed class Decision
    {
        public string? Label { get; set; }
        public int? Occurrence { get; set; }
        public float? Width { get; set; }
    }

    sealed class MovedEntry
    {
        public string Status { get; set; } = "";
        public int? Page { get; set; }
        public string? Label { get; set; }
        public float[]? LabelRect { get; set; }
        public float[]? InputRect { get; set; }
        public (float Dx, float Dy)? Shift { get; set; }
        public List<string> Problems { get; } = new();
    }
}
