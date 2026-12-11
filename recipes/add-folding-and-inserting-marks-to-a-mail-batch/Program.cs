using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using MuPDF.NET;
using MuPDF.NET.Cookbook.Common;

namespace MuPDF.NET.Cookbook.AddFoldingAndInsertingMarksToAMailBatch;

internal static class Program
{
    const string Recipe = "add-folding-and-inserting-marks-to-a-mail-batch";
    const float Mm = 72f / 25.4f;
    static readonly float[] Navy = { 0.1f, 0.2f, 0.4f };
    static readonly float[] Black = { 0f, 0f, 0f };
    static readonly float[] Sidebar = { 0f, 0.5f, 0.6f };
    static readonly float[] ZoneRed = { 0.85f, 0f, 0f };
    static readonly float[] MarkBlue = { 0.2f, 0.4f, 0.9f };
    static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    static readonly string Body =
        "Thank you for being a customer of Larkmoor Water. This letter sets out the changes to your " +
        "tariff from 1 April, what they mean for your bill, and how to contact us if you have questions. ";

    static readonly (string Id, string Name, string Street, string City, int Pages, string Style)[] Recipients =
    {
        ("C-1043", "R. Thistlewood", "14 Lantern Row", "Fennick FX1 4QA", 2, "standard"),
        ("C-1041", "J. Quillon", "Flat 3, 22 Tumble Lane", "Fennick FX2 0JF", 1, "standard"),
        ("C-1047", "M. Ferrandel", "7 Wickerby Close", "Fennick FX3 1NN", 3, "standard"),
        ("C-1044", "S. Brackwater", "102 Hollin Way", "Fennick FX7 8AE", 2, "sidebar"),
        ("C-1042", "L. Ottomere", "5 Cobble Rise", "Fennick FX7 9LB", 4, "standard"),
        ("C-1046", "D. Wexcombe", "38 Pennyfold Road", "Fennick FX3 1AS", 1, "us_letter"),
        ("C-1045", "H. Pellow", "9 Marrowgate", "Fennick FX6 6PR", 2, "standard"),
    };

    static LayoutInfo Layout = new();
    static Rect Paper = new();
    static Rect ClearZone = new();
    static string[] Tracks = Array.Empty<string>();
    static float SizeTolerance;
    static float Tol;

    static void Main()
    {
        Console.OutputEncoding = new UTF8Encoding(false);
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        string outDir = RecipePaths.OutputDir(Recipe);
        string cwd = Directory.GetCurrentDirectory();
        Directory.SetCurrentDirectory(outDir);
        try
        {
            Layout = new LayoutInfo();
            File.WriteAllText("machine_layout.json", JsonSerializer.Serialize(Layout, JsonOpts));

            WriteCsv("mailing_list.csv",
                new[] { "sequence", "recipient_id", "name", "street", "city" },
                Recipients.Select((r, i) => new[] { (i + 1).ToString(CultureInfo.InvariantCulture), r.Id, r.Name, r.Street, r.City }));

            Directory.CreateDirectory("letters");
            foreach (var (rid, name, street, city, pages, style) in Recipients)
                MakeLetter($"letters/{rid}.pdf", rid, name, street, city, pages, style);

            List<MailRow> mailingList = ReadMailingList("mailing_list.csv");
            string[] letterNames = Directory.GetFiles("letters", "*.pdf")
                .Select(f => Path.GetFileName(f)!)
                .OrderBy(n => n, StringComparer.Ordinal)
                .ToArray();
            Console.WriteLine($"{mailingList.Count} recipients; letters: [{string.Join(", ", letterNames.Select(n => $"'{n}'"))}]");

            Paper = MmRect(0, 0, Layout.PaperMm[0], Layout.PaperMm[1]);
            ClearZone = MmRect(Layout.ClearZoneMm[0], Layout.ClearZoneMm[1], Layout.ClearZoneMm[2], Layout.ClearZoneMm[3]);
            Tracks = Layout.Tracks;
            SizeTolerance = 0.5f * Mm;
            Tol = Layout.ToleranceMm * Mm;

            Console.WriteLine($"paper: {Paper}");
            Console.WriteLine($"clear zone: {ClearZone}");
            for (int i = 0; i < Tracks.Length; i++)
            {
                Rect r = MarkRect(i);
                Console.WriteLine($"  {Tracks[i],-10} y {r.Y0,7:F2} to {r.Y1,7:F2} pt   x {r.X0,6:F2} to {r.X1,6:F2} pt");
            }
            if (!Tracks.Select((_, i) => i).All(i => ClearZone.Contains(MarkRect(i))))
                throw new InvalidOperationException("marks must lie in the clear zone");

            var accepted = new List<MailEntry>();
            var held = new List<MailEntry>();
            foreach (MailRow row in mailingList)
            {
                string path = $"letters/{row.RecipientId}.pdf";
                var (letterProblems, nPages) = Preflight(path);
                var entry = new MailEntry
                {
                    Sequence = row.Sequence,
                    RecipientId = row.RecipientId,
                    Name = row.Name,
                    Street = row.Street,
                    City = row.City,
                    Path = path,
                    Pages = nPages,
                    Problems = letterProblems,
                };
                (letterProblems.Count > 0 ? held : accepted).Add(entry);
                string pagesWord = nPages > 1 ? "pages" : "page ";
                string status = letterProblems.Count > 0 ? "HOLD: " + string.Join("; ", letterProblems) : "ok";
                Console.WriteLine($"{row.Sequence,2} {row.RecipientId}  {nPages} {pagesWord}  {status}");
            }

            using (var conflict = Document.Open("letters/C-1044.pdf"))
            {
                Page page = conflict[0];
                page.DrawRect(ClearZone, color: ZoneRed, width: 0.8f);
                for (int i = 0; i < Tracks.Length; i++)
                    page.DrawRect(MarkRect(i), color: null, fill: MarkBlue, width: 0);
                using Pixmap pix = page.GetPixmap(dpi: 110, clip: new Rect(0, 200, 250, 420));
                pix.Save("clear_zone_conflict.png");
            }

            var sheets = new List<Sheet>();
            using (var batch = new Document())
            {
                foreach (MailEntry entry in accepted)
                {
                    int start = batch.PageCount;
                    using (var letter = Document.Open(entry.Path))
                        batch.InsertPdf(letter);
                    if (Layout.Duplex && entry.Pages % 2 != 0)
                        batch.NewPage(width: Paper.Width, height: Paper.Height);
                    List<int> fronts = Enumerable.Range(0, batch.PageCount)
                        .Skip(start)
                        .Where(p => (p - start) % (Layout.Duplex ? 2 : 1) == 0)
                        .ToList();
                    for (int n = 0; n < fronts.Count; n++)
                    {
                        sheets.Add(new Sheet
                        {
                            Front = fronts[n],
                            Recipient = entry.RecipientId,
                            SheetInLetter = n + 1,
                            Of = fronts.Count,
                        });
                    }
                }

                Console.WriteLine($"{accepted.Count} letters, {batch.PageCount} pages, {sheets.Count} sheets");
                for (int i = 0; i < sheets.Count; i++)
                {
                    Sheet s = sheets[i];
                    Console.WriteLine($"  sheet {i + 1,2}: front is page {s.Front + 1,2}  {s.Recipient}  sheet {s.SheetInLetter} of {s.Of}");
                }

                var rows = new List<string[]>();
                for (int index = 0; index < sheets.Count; index++)
                {
                    Sheet sheet = sheets[index];
                    Page page = batch[sheet.Front];
                    List<string> tracks = MarksForSheet(index, sheet);
                    foreach (string name in tracks)
                        page.DrawRect(MarkRect(Array.IndexOf(Tracks, name)), color: null, fill: Black, width: 0);
                    sheet.Tracks = tracks;
                    rows.Add(new[]
                    {
                        (index + 1).ToString(CultureInfo.InvariantCulture),
                        (sheet.Front + 1).ToString(CultureInfo.InvariantCulture),
                        sheet.Recipient,
                        $"{sheet.SheetInLetter} of {sheet.Of}",
                        string.Join(" ", tracks),
                    });
                }

                batch.Save("batch.pdf", garbage: 3, deflate: 1);

                using var plan = new StreamWriter("mark_plan.csv", false, new UTF8Encoding(false));
                plan.WriteLine("sheet,page,recipient,sheet_in_letter,marks");
                foreach (string[] row in rows)
                    plan.WriteLine(string.Join(",", row));
            }

            using (var doc = Document.Open("batch.pdf"))
            {
                using (Pixmap pix = doc[sheets[1].Front].GetPixmap(dpi: 110, clip: new Rect(0, 230, 200, 400)))
                    pix.Save("marks_closeup.png");
                using (Pixmap pix = doc[sheets[1].Front].GetPixmap(dpi: 40))
                    pix.Save("marks_page.png");
            }

            var (sets, problems) = ReadBatch("batch.pdf", accepted);
            foreach (EnvelopeSet s in sets)
                Console.WriteLine($"envelope: {s.Recipient}  {s.Sheets} sheet(s)");
            foreach (string p in problems)
                Console.WriteLine($"- {p}");
            if (problems.Count > 0)
                throw new InvalidOperationException("batch.pdf failed its check");
            Console.WriteLine();
            Console.WriteLine($"batch.pdf passed: {sets.Count} envelopes in mailing order, every mark within " +
                              $"{Layout.ToleranceMm} mm of the layout, nothing else in the clear zone");

            Remark("batch.pdf", "bad_outline.pdf", outline: true, sheets: sheets, accepted: accepted);
            Remark("batch.pdf", "bad_order.pdf", swap: (0, 2), sheets: sheets, accepted: accepted);
            foreach (string path in new[] { "bad_outline.pdf", "bad_order.pdf" })
            {
                var (_, badProblems) = ReadBatch(path, accepted);
                Console.WriteLine($"{path}: {badProblems.Count} problems");
                foreach (string p in badProblems.Take(3))
                    Console.WriteLine($"   - {p}");
                if (badProblems.Count > 3)
                    Console.WriteLine($"   ... and {badProblems.Count - 3} more");
            }

            foreach (string name in new[] { "clear_zone_conflict.png", "marks_page.png", "marks_closeup.png" })
                File.Copy(name, RecipePaths.RecipeFile(Recipe, name), true);
        }
        finally
        {
            Directory.SetCurrentDirectory(cwd);
        }
    }

    static Rect MmRect(float x0, float y0, float x1, float y1) =>
        new(x0 * Mm, y0 * Mm, x1 * Mm, y1 * Mm);

    static Rect MarkRect(int track, LayoutInfo? layout = null)
    {
        layout ??= Layout;
        float x0 = layout.MarkXMm;
        float y0 = layout.FirstMarkYMm + track * layout.PitchMm;
        return MmRect(x0, y0, x0 + layout.MarkLengthMm, y0 + layout.MarkThicknessMm);
    }

    static List<int> FrontPages(int pageCount, bool? duplex = null)
    {
        bool dx = duplex ?? Layout.Duplex;
        var pages = new List<int>();
        for (int i = 0; i < pageCount; i += dx ? 2 : 1)
            pages.Add(i);
        return pages;
    }

    static Rect DrawingRect(PathInfo d) => new(d.Rect);

    static float DrawingWidth(PathInfo d) => d.Width;

    static float[]? DrawingColor(PathInfo d) => d.Color;

    static float[]? DrawingFill(PathInfo d) => d.Fill;

    static List<string> InClearZone(Page page)
    {
        var found = new List<string>();
        foreach (WordBlock w in (List<WordBlock>)page.GetText("words"))
        {
            if (new Rect(w.X0, w.Y0, w.X1, w.Y1).Intersects(ClearZone))
                found.Add($"text '{w.Text}'");
        }
        foreach (PathInfo d in page.GetDrawings())
        {
            Rect r = DrawingRect(d);
            float width = DrawingWidth(d);
            if (width != 0)
            {
                float half = width / 2;
                r = r + new Rect(-half, -half, half, half);
            }
            if (r.Intersects(ClearZone))
            {
                Rect raw = DrawingRect(d);
                found.Add($"drawing at ({Round1(raw.X0)}, {Round1(raw.Y0)}, {Round1(raw.X1)}, {Round1(raw.Y1)})");
            }
        }
        foreach (Block img in page.GetImageInfo())
        {
            if (img.Bbox != null && img.Bbox.Intersects(ClearZone))
                found.Add("image");
        }
        return found;
    }

    static string Round1(float v) => Math.Round(v, 1).ToString("0.0", CultureInfo.InvariantCulture);

    static (List<string> Problems, int PageCount) Preflight(string path)
    {
        var problems = new List<string>();
        using var doc = Document.Open(path);
        foreach (int pno in FrontPages(doc.PageCount))
        {
            Page page = doc[pno];
            if (Math.Abs(page.MediaBox.Width - Paper.Width) > SizeTolerance
                || Math.Abs(page.MediaBox.Height - Paper.Height) > SizeTolerance)
            {
                problems.Add($"page {pno + 1} is {page.MediaBox.Width / Mm:F0} x " +
                             $"{page.MediaBox.Height / Mm:F0} mm, not {Layout.PaperMm[0]} x {Layout.PaperMm[1]} mm");
            }
            else if (page.CropBox != page.MediaBox)
                problems.Add($"page {pno + 1} has a crop box smaller than the paper");
            else
            {
                List<string> hits = InClearZone(page);
                if (hits.Count > 0)
                    problems.Add($"page {pno + 1} prints in the clear zone: {string.Join(", ", hits.Take(2))}");
            }
        }
        return (problems, doc.PageCount);
    }

    static List<string> MarksForSheet(int index, Sheet sheet)
    {
        var on = new HashSet<string> { "benchmark", "safety" };
        if (sheet.SheetInLetter == sheet.Of)
            on.Add("end_of_set");
        int counter = (index + 1) % 8;
        foreach (var (bit, name) in new[] { (1, "seq1"), (2, "seq2"), (4, "seq4") })
        {
            if ((counter & bit) != 0)
                on.Add(name);
        }
        if (on.Count % 2 == 1)
            on.Add("parity");
        return Tracks.Where(on.Contains).ToList();
    }

    static Rect PrintedRect(PathInfo drawing)
    {
        Rect r = DrawingRect(drawing);
        float[]? color = DrawingColor(drawing);
        float half = (color != null && color.Length > 0) ? DrawingWidth(drawing) / 2 : 0;
        return r + new Rect(-half, -half, half, half);
    }

    static bool Fits(Rect r, Rect expected)
    {
        float[] a = { r.X0, r.Y0, r.X1, r.Y1 };
        float[] b = { expected.X0, expected.Y0, expected.X1, expected.Y1 };
        for (int i = 0; i < 4; i++)
        {
            if (Math.Abs(a[i] - b[i]) > Tol)
                return false;
        }
        return Math.Abs(r.Width - expected.Width) <= Tol && Math.Abs(r.Height - expected.Height) <= Tol;
    }

    static bool IsFilledBlack(float[]? fill)
    {
        if (fill == null || fill.Length < 3)
            return false;
        return fill[0] == 0f && fill[1] == 0f && fill[2] == 0f;
    }

    static (List<string> Found, List<string> Problems) MeasureMarks(Page page)
    {
        var found = new List<string>();
        var problems = new List<string>();
        foreach (PathInfo d in page.GetDrawings())
        {
            Rect r = PrintedRect(d);
            if (!r.Intersects(ClearZone))
                continue;
            int match = -1;
            for (int i = 0; i < Tracks.Length; i++)
            {
                if (Fits(r, MarkRect(i)))
                {
                    match = i;
                    break;
                }
            }
            if (match < 0)
            {
                int off = 0;
                float best = float.MaxValue;
                for (int i = 0; i < Tracks.Length; i++)
                {
                    float dist = Math.Abs(r.Y0 - MarkRect(i).Y0);
                    if (dist < best)
                    {
                        best = dist;
                        off = i;
                    }
                }
                Rect e = MarkRect(off);
                problems.Add($"mark at y {r.Y0 / Mm:F2} mm, {r.Width / Mm:F2} x {r.Height / Mm:F2} mm, doesn't match " +
                             $"{Tracks[off]} at y {e.Y0 / Mm:F2} mm, {e.Width / Mm:F2} x {e.Height / Mm:F2} mm");
            }
            else if (!IsFilledBlack(DrawingFill(d)))
                problems.Add($"{Tracks[match]} mark is not filled black");
            else
                found.Add(Tracks[match]);
        }
        foreach (WordBlock w in (List<WordBlock>)page.GetText("words"))
        {
            if (new Rect(w.X0, w.Y0, w.X1, w.Y1).Intersects(ClearZone))
                problems.Add($"text '{w.Text}' in the clear zone");
        }
        return (Tracks.Where(found.Contains).ToList(), problems);
    }

    static (List<EnvelopeSet> Sets, List<string> Problems) ReadBatch(string path, List<MailEntry> expectedLetters)
    {
        var problems = new List<string>();
        using var doc = Document.Open(path);
        var fronts = new HashSet<int>(FrontPages(doc.PageCount));
        var sets = new List<EnvelopeSet>();
        EnvelopeSet? current = null;
        for (int pno = 0; pno < doc.PageCount; pno++)
        {
            Page page = doc[pno];
            string where = $"page {pno + 1}";
            if (Math.Abs(page.MediaBox.Width - Paper.Width) > SizeTolerance
                || Math.Abs(page.MediaBox.Height - Paper.Height) > SizeTolerance
                || page.CropBox != page.MediaBox)
                problems.Add($"{where}: not the machine's paper size");
            var (tracks, markProblems) = MeasureMarks(page);
            problems.AddRange(markProblems.Select(p => $"{where}: {p}"));
            if (!fronts.Contains(pno))
            {
                if (tracks.Count > 0)
                    problems.Add($"{where}: marks on a back page");
                continue;
            }

            int sheetNo = fronts.Count(f => f < pno) + 1;
            if (!tracks.Contains("benchmark") || !tracks.Contains("safety"))
                problems.Add($"{where}: benchmark or safety mark missing");
            if (tracks.Count % 2 != 0)
                problems.Add($"{where}: parity is odd");
            int counter = 0;
            foreach (var (bit, name) in new[] { (1, "seq1"), (2, "seq2"), (4, "seq4") })
            {
                if (tracks.Contains(name))
                    counter += bit;
            }
            if (counter != sheetNo % 8)
                problems.Add($"{where}: sheet counter reads {counter}, expected {sheetNo % 8}");

            if (current == null)
            {
                string text = (string)page.GetText();
                string? reference = text.Contains("Our ref: ")
                    ? text.Split("Our ref: ")[1].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)[0]
                    : null;
                current = new EnvelopeSet { Recipient = reference, Sheets = 0 };
            }
            current.Sheets += 1;
            if (tracks.Contains("end_of_set"))
            {
                sets.Add(current);
                current = null;
            }
        }
        if (current != null)
            problems.Add("the batch ends without an end_of_set mark");

        var expected = expectedLetters
            .Select(e => (e.RecipientId, FrontPages(e.Pages).Count))
            .ToList();
        var read = sets.Select(s => (s.Recipient ?? "", s.Sheets)).ToList();
        if (!ReadEquals(read, expected))
            problems.Add($"sets read from marks {PyPairs(sets)}, expected {PyExpected(expected)}");
        return (sets, problems);
    }

    static bool ReadEquals(List<(string Recipient, int Sheets)> read, List<(string RecipientId, int Sheets)> expected)
    {
        if (read.Count != expected.Count)
            return false;
        for (int i = 0; i < read.Count; i++)
        {
            if (read[i].Sheets != expected[i].Sheets)
                return false;
            string got = read[i].Recipient;
            string exp = expected[i].RecipientId;
            if (string.IsNullOrEmpty(got) && string.IsNullOrEmpty(exp))
                continue;
            if (got != exp)
                return false;
        }
        return true;
    }

    static string PyPairs(List<EnvelopeSet> sets) =>
        "[" + string.Join(", ", sets.Select(s =>
            s.Recipient == null ? $"(None, {s.Sheets})" : $"('{s.Recipient}', {s.Sheets})")) + "]";

    static string PyExpected(List<(string RecipientId, int Sheets)> expected) =>
        "[" + string.Join(", ", expected.Select(e => $"('{e.RecipientId}', {e.Sheets})")) + "]";

    static void Remark(string path, string outPath, List<Sheet> sheets, List<MailEntry> accepted,
        bool outline = false, (int I, int J)? swap = null)
    {
        var order = accepted.ToList();
        if (swap is { } pair)
            (order[pair.I], order[pair.J]) = (order[pair.J], order[pair.I]);
        using var doc = new Document();
        foreach (MailEntry entry in order)
        {
            using (var letter = Document.Open(entry.Path))
                doc.InsertPdf(letter);
            if (entry.Pages % 2 != 0)
                doc.NewPage(width: Paper.Width, height: Paper.Height);
        }
        for (int index = 0; index < sheets.Count; index++)
        {
            Sheet sheet = sheets[index];
            foreach (string name in sheet.Tracks)
            {
                doc[sheet.Front].DrawRect(
                    MarkRect(Array.IndexOf(Tracks, name)),
                    color: outline ? Black : null,
                    fill: Black,
                    width: outline ? 1 : 0);
            }
        }
        doc.Save(outPath, garbage: 3, deflate: 1);
    }

    static void MakeLetter(string path, string rid, string name, string street, string city, int pages, string style)
    {
        Rect size = style == "us_letter" ? Utils.PaperRect("letter") : Utils.PaperRect("a4");
        using var doc = new Document();
        string body = Body + Body + Body;
        for (int n = 1; n <= pages; n++)
        {
            Page page = doc.NewPage(width: size.Width, height: size.Height);
            page.InsertText(new Point(72, 60), "Larkmoor Water", fontName: "hebo", fontSize: 16, color: Navy);
            if (n == 1)
            {
                page.InsertHtmlbox(
                    new Rect(72, 130, 300, 200),
                    $"<p style='font-family:sans-serif;font-size:10pt'>{name}<br>{street}<br>{city}</p>");
                page.InsertText(new Point(400, 140), $"Our ref: {rid}", fontName: "helv", fontSize: 9);
            }
            page.InsertHtmlbox(
                new Rect(72, 230, size.Width - 72, size.Height - 120),
                $"<p style='font-family:sans-serif;font-size:10.5pt;line-height:1.4'>{body}</p>");
            page.InsertText(
                new Point(72, size.Height - 50),
                $"{rid}  ·  page {n} of {pages}",
                fontName: "helv",
                fontSize: 8);
            if (style == "sidebar")
                page.DrawLine(new Point(40, 40), new Point(40, size.Height - 40), color: Sidebar, width: 3);
        }
        doc.Save(path, garbage: 3, deflate: 1);
    }

    static List<MailRow> ReadMailingList(string path)
    {
        var rows = new List<MailRow>();
        using var reader = new StreamReader(path, new UTF8Encoding(false));
        reader.ReadLine();
        while (reader.ReadLine() is string line)
        {
            List<string> fields = ParseCsvLine(line);
            rows.Add(new MailRow
            {
                Sequence = fields[0],
                RecipientId = fields[1],
                Name = fields[2],
                Street = fields[3],
                City = fields[4],
            });
        }
        return rows;
    }

    static void WriteCsv(string path, IReadOnlyList<string> header, IEnumerable<string[]> rows)
    {
        using var writer = new StreamWriter(path, false, new UTF8Encoding(false));
        writer.WriteLine(string.Join(",", header.Select(Csv)));
        foreach (string[] row in rows)
            writer.WriteLine(string.Join(",", row.Select(Csv)));
    }

    static string Csv(string value)
    {
        if (value.Contains('"') || value.Contains(',') || value.Contains('\n') || value.Contains('\r'))
            return $"\"{value.Replace("\"", "\"\"")}\"";
        return value;
    }

    static List<string> ParseCsvLine(string line)
    {
        var fields = new List<string>();
        var sb = new StringBuilder();
        bool quoted = false;
        for (int i = 0; i < line.Length; i++)
        {
            char c = line[i];
            if (quoted)
            {
                if (c == '"')
                {
                    if (i + 1 < line.Length && line[i + 1] == '"')
                    {
                        sb.Append('"');
                        i++;
                    }
                    else
                        quoted = false;
                }
                else
                    sb.Append(c);
            }
            else if (c == '"')
                quoted = true;
            else if (c == ',')
            {
                fields.Add(sb.ToString());
                sb.Clear();
            }
            else
                sb.Append(c);
        }
        fields.Add(sb.ToString());
        return fields;
    }

    sealed class LayoutInfo
    {
        public string Machine { get; set; } = "7-track OMR, read from the front side";
        public float[] PaperMm { get; set; } = { 210, 297 };
        public bool Duplex { get; set; } = true;
        public float MarkXMm { get; set; } = 6.0f;
        public float MarkLengthMm { get; set; } = 10.0f;
        public float MarkThicknessMm { get; set; } = 0.5f;
        public float FirstMarkYMm { get; set; } = 100.0f;
        public float PitchMm { get; set; } = 4.233f;
        public string[] Tracks { get; set; } =
            { "benchmark", "end_of_set", "seq1", "seq2", "seq4", "parity", "safety" };
        public string Parity { get; set; } = "even";
        public float[] ClearZoneMm { get; set; } = { 2.0f, 94.0f, 22.0f, 132.0f };
        public float ToleranceMm { get; set; } = 0.2f;
    }

    sealed class MailRow
    {
        public string Sequence = "";
        public string RecipientId = "";
        public string Name = "";
        public string Street = "";
        public string City = "";
    }

    sealed class MailEntry
    {
        public string Sequence = "";
        public string RecipientId = "";
        public string Name = "";
        public string Street = "";
        public string City = "";
        public string Path = "";
        public int Pages;
        public List<string> Problems = new();
    }

    sealed class Sheet
    {
        public int Front;
        public string Recipient = "";
        public int SheetInLetter;
        public int Of;
        public List<string> Tracks = new();
    }

    sealed class EnvelopeSet
    {
        public string? Recipient;
        public int Sheets;
    }
}
