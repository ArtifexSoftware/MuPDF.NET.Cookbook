using System.Globalization;
using System.Text;
using MuPDF.NET;
using MuPDF.NET.Cookbook.Common;

namespace MuPDF.NET.Cookbook.ApplyApprovedRedactionsAcrossCopies;

internal static class Program
{
    const string Recipe = "apply-approved-redactions-across-copies";
    const string Address = "14 Larkspur Close, Harrogate HG2 7QT";
    const float Trim = 0.25f;
    static readonly float[] Black = { 0, 0, 0 };
    static readonly float[] Magenta = { 1, 0, 1 };

    const string Agreement = """
        <h1>Employment Agreement</h1>
        <p>This agreement is made on 12 January 2026 between Northgate Analytics Ltd (the "Company") and Priya Raman
        of {address} (the "Employee").</p>
        <h2>1. Role and start date</h2>
        <p>The Employee will be employed as Senior Data Engineer from 2 February 2026. The Employee will report to the
        Head of Platform and will work from the Leeds office, with up to two days a week at home.</p>
        <h2>2. Pay</h2>
        <p>The Company will pay the Employee an annual base salary of £84,500, paid monthly in arrears on the last
        working day of each month. Salary is reviewed each April. Any bonus is at the Company's discretion and does
        not form part of base salary.</p>
        <h2>3. Health and adjustments</h2>
        <p>The Company acknowledges the Employee's diagnosis of type 1 diabetes and will make the adjustments described
        in the occupational health report dated 3 March 2026, prepared by Dr. Helen Marsh. These include flexible
        break times and a private space for medication.</p>
        <p>The adjustments will be reviewed after six months with Dr. Helen Marsh and the Employee's line manager.</p>
        <h2>4. Hours</h2>
        <p>Normal working hours are 37.5 a week, Monday to Friday. The Employee may be asked to work additional hours
        during release periods, and will receive time off in lieu for any hours worked at weekends.</p>
        <h2>5. Holidays</h2>
        <p>The Employee is entitled to 25 days of paid holiday each year plus public holidays. Holiday must be booked
        through the HR system at least two weeks in advance. Up to five unused days may be carried into the next year.</p>
        <h2>6. Sickness absence</h2>
        <p>The Employee must tell their line manager before 10am on the first day of any sickness absence. Absences of
        more than seven days need a fit note. Company sick pay is paid at full salary for up to ten days in any year.</p>
        <h2>7. Notice</h2>
        <p>After the probationary period either party may end this agreement by giving three months' written notice.
        During the probationary period of six months, one week's notice applies.</p>
        <h2>8. Confidentiality</h2>
        <p>The Employee must not disclose confidential information about the Company, its clients or its staff, during
        or after employment, except as required by law.</p>
        <h2>9. Data protection</h2>
        <p>The Company processes the Employee's personal data in line with its employee privacy notice, which the
        Employee confirms they have read. Health information is held separately and seen only by HR.</p>
        <h2>10. Governing law</h2>
        <p>This agreement is governed by the law of England and Wales.</p>
        <h2>Schedule 1: Payroll details</h2>
        <p>Bank: Pennine Building Society. Sort code 40-12-76. Account 31926604. Payroll reference NGA-0417.</p>
        <p>Starting salary for payroll set-up: £84,500. Pension contribution: 5% employee, 3% employer.</p>
        """;

    static void Main()
    {
        Console.OutputEncoding = new UTF8Encoding(false);
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        string outDir = RecipePaths.OutputDir(Recipe);
        string cwd = Directory.GetCurrentDirectory();
        Directory.SetCurrentDirectory(outDir);
        try
        {
            MakeCopy("agreement_signed.pdf", "a4", 11, 1.35f);
            MakeCopy("agreement_counterpart.pdf", "a4", 11, 0.95f,
                address: "14 Larkspur Close, Harrogate, HG2 7QT",
                cover: "<h1>Counterpart</h1><p>Employment Agreement<br>Northgate Analytics Ltd and Priya Raman</p>");
            MakeCopy("agreement_hr_file.pdf", "letter", 17, 1.45f);

            var approvalsSeed = new List<Approval>
            {
                new() { Id = "R1", Text = Address, Context = "", Reason = "home address" },
                new() { Id = "R2", Text = "£84,500", Context = "an annual base salary of £84,500", Reason = "salary" },
                new()
                {
                    Id = "R3",
                    Text = "the Employee's diagnosis of type 1 diabetes and will make the adjustments described " +
                           "in the occupational health report dated 3 March 2026",
                    Context = "",
                    Reason = "health information",
                },
                new() { Id = "R4", Text = "Dr. Helen Marsh", Context = "", Reason = "third-party name" },
                new() { Id = "R5", Text = "Sort code 40-12-76. Account 31926604.", Context = "", Reason = "bank details" },
            };
            WriteCsv("approved_redactions.csv",
                new[] { "id", "text", "context", "reason" },
                approvalsSeed.Select(a => new[] { a.Id, a.Text, a.Context, a.Reason }));

            string[] copyPaths = { "agreement_signed.pdf", "agreement_counterpart.pdf", "agreement_hr_file.pdf" };
            const string approvalsPath = "approved_redactions.csv";
            List<Approval> approvals = ReadApprovals(approvalsPath);
            foreach (string path in copyPaths)
            {
                using var doc = Document.Open(path);
                Console.WriteLine($"{path}: {doc.PageCount} pages");
            }
            Console.WriteLine($"{approvals.Count} approved redactions in {approvalsPath}");

            foreach (string path in copyPaths)
            {
                using var doc = Document.Open(path);
                Console.WriteLine(path);
                foreach (Approval a in approvals)
                {
                    var (hits, elsewhere) = Locate(doc, a);
                    string where = hits.Count == 0
                        ? "no match"
                        : string.Join(", ", hits.Select(h => $"page {h.Page + 1}"));
                    string extra = elsewhere > 0 ? $"  (text also {elsewhere}x outside its context)" : "";
                    Console.WriteLine($"  {a.Id}  {where}{extra}");
                }
            }

            var plans = new Dictionary<string, List<PlanRow>>();
            foreach (string path in copyPaths)
                plans[path] = PlanCopy(path, approvals);
            foreach ((string path, List<PlanRow> plan) in plans)
            {
                Console.WriteLine(path);
                foreach (PlanRow p in plan)
                    Console.WriteLine($"  {p.Id}  {p.Status,-10} {p.Detail}");
            }

            foreach (var (pageNo, expected, after) in LostNeighbours(
                         "agreement_counterpart.pdf", plans["agreement_counterpart.pdf"], trim: 0))
            {
                int lost = expected.Replace(" ", "").Length - after.Replace(" ", "").Length;
                var kept = new HashSet<string>(after.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
                Console.WriteLine($"page {pageNo}: {lost} characters removed that were not approved");
                Console.WriteLine("words damaged: " + string.Join(", ",
                    expected.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Where(w => !kept.Contains(w))));
            }

            foreach (string path in copyPaths)
            {
                var lost = LostNeighbours(path, plans[path], trim: Trim);
                Console.WriteLine($"{path}: {(lost.Count == 0 ? "no" : lost.Count.ToString())} page(s) with damaged neighbouring text");
            }

            Directory.CreateDirectory("redacted");
            var redactedPaths = new Dictionary<string, string>();
            foreach (string path in copyPaths)
                redactedPaths[path] = Rel(RedactCopy(path, plans[path]));
            foreach ((string path, string outPath) in redactedPaths)
            {
                int done = plans[path].Count(p => p.Status == "redacted");
                Console.WriteLine($"{outPath}: {done} of {approvals.Count} approvals applied");
            }

            using (var doc = Document.Open(redactedPaths["agreement_hr_file.pdf"]))
            {
                PlanRow r3 = plans["agreement_hr_file.pdf"].First(p => p.Id == "R3");
                Page page = doc[r3.Hits[0].Page];
                Rect heading = page.SearchForRects("3. Health and adjustments")[0];
                var clip = new Rect(page.Rect.X0 + 50, heading.Y0 - 6, page.Rect.X1 - 50, heading.Y0 + 150);
                using Pixmap pix = page.GetPixmap(dpi: 110, clip: clip);
                pix.Save("redacted_preview.png");
            }

            foreach ((string path, string outPath) in redactedPaths)
            {
                List<string> problems = CheckCopy(path, outPath, plans[path], approvals);
                foreach (PlanRow p in plans[path])
                    p.Verified = problems.Count == 0;
                Console.WriteLine($"{outPath}: " + (problems.Count == 0 ? "passed" : "FAILED"));
                foreach (string problem in problems)
                    Console.WriteLine($"    {problem}");
            }

            WriteCsv("redaction_report.csv",
                new[] { "copy", "id", "reason", "status", "detail", "verified" },
                plans.Values.SelectMany(plan => plan.Select(p => new[]
                {
                    p.Copy, p.Id, p.Reason, p.Status, p.Detail, p.Verified ? "True" : "False",
                })));

            foreach ((string path, List<PlanRow> plan) in plans)
            {
                List<PlanRow> flagged = plan.Where(p => p.Status != "redacted").ToList();
                bool ready = flagged.Count == 0 && plan.All(p => p.Verified);
                Console.WriteLine($"{redactedPaths[path]}: {(ready ? "ready to release" : "needs review")}");
                foreach (PlanRow p in flagged)
                    Console.WriteLine($"    {p.Id} ({p.Reason}): {p.Status}, {p.Detail}");
            }
        }
        finally
        {
            Directory.SetCurrentDirectory(cwd);
        }

        File.Copy(
            RecipePaths.OutputFile(Recipe, "redacted_preview.png"),
            RecipePaths.RecipeFile(Recipe, "redacted_preview.png"),
            true);
    }

    static string Rel(string path) => path.Replace('\\', '/');

    static void MakeCopy(string path, string paper, float fontSize, float lineHeight,
        string address = Address, string? cover = null)
    {
        string css = $"* {{font-family: sans-serif; font-size: {fontSize.ToString(CultureInfo.InvariantCulture)}pt; " +
                     $"line-height: {lineHeight.ToString(CultureInfo.InvariantCulture)};}}" +
                     $"h1 {{font-size: {(fontSize * 1.8f).ToString(CultureInfo.InvariantCulture)}pt;}} " +
                     $"h2 {{font-size: {(fontSize * 1.15f).ToString(CultureInfo.InvariantCulture)}pt; margin-top: 8pt;}}";
        string html = Agreement.Replace("{address}", address);
        using var buf = new MemoryStream();
        using (var story = new Story(html, userCss: css))
        using (var writer = new DocumentWriter(buf))
        {
            Rect mediabox = Utils.PaperRect(paper);
            bool more = true;
            while (more)
            {
                DeviceWrapper device = writer.BeginPage(mediabox);
                (more, _) = story.Place(mediabox + new Rect(60, 60, -60, -60));
                story.Draw(device);
                writer.EndPage();
            }
        }

        using var doc = Document.Open(buf.ToArray(), fileType: "pdf");
        Rect box = Utils.PaperRect(paper);
        if (cover != null)
        {
            Page page = doc.NewPage(0, width: box.Width, height: box.Height);
            page.InsertHtmlbox(box + new Rect(60, 250, -60, -250), cover,
                css: "* {font-family: sans-serif; text-align: center;}");
        }
        for (int i = 0; i < doc.PageCount; i++)
        {
            Page page = doc[i];
            page.InsertText(new Point(box.Width / 2 - 25, box.Height - 30),
                $"Page {page.Number + 1} of {doc.PageCount}", fontSize: 8);
        }
        doc.Save(path, garbage: 3, deflate: 1);
    }

    static string Normalize(string s) =>
        string.Join(" ", s.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    static (string Text, List<Rect?> Boxes) PageChars(Page page)
    {
        var chars = new List<string>();
        var boxes = new List<Rect?>();

        void Space()
        {
            if (chars.Count > 0 && chars[^1] != " ")
            {
                chars.Add(" ");
                boxes.Add(null);
            }
        }

        var info = (PageInfo)page.GetText("rawdict", flags: 0);
        foreach (Block block in info.Blocks ?? new List<Block>())
        {
            foreach (Line line in block.Lines ?? new List<Line>())
            {
                foreach (Span span in line.Spans ?? new List<Span>())
                {
                    foreach (Char ch in span.Chars ?? new List<Char>())
                    {
                        if (char.IsWhiteSpace(ch.C))
                            Space();
                        else
                        {
                            chars.Add(ch.C.ToString());
                            boxes.Add(new Rect(ch.Bbox));
                        }
                    }
                }
                Space();
            }
        }
        return (string.Concat(chars), boxes);
    }

    static IEnumerable<int> FindAll(string haystack, string needle)
    {
        int start = haystack.IndexOf(needle, StringComparison.Ordinal);
        while (start >= 0)
        {
            yield return start;
            start = haystack.IndexOf(needle, start + 1, StringComparison.Ordinal);
        }
    }

    static (List<(int Page, int Start, int End)> Hits, int Elsewhere) Locate(Document doc, Approval approval)
    {
        string text = Normalize(approval.Text);
        string context = Normalize(approval.Context);
        if (string.IsNullOrEmpty(context))
            context = text;
        int offset = context.IndexOf(text, StringComparison.Ordinal);
        if (offset < 0)
            throw new InvalidOperationException($"{approval.Id}: context does not contain the text");

        var hits = new List<(int Page, int Start, int End)>();
        int elsewhere = 0;
        for (int i = 0; i < doc.PageCount; i++)
        {
            Page page = doc[i];
            var (pageText, _) = PageChars(page);
            List<int> starts = FindAll(pageText, context).Select(s => s + offset).ToList();
            hits.AddRange(starts.Select(s => (page.Number, s, s + text.Length)));
            elsewhere += FindAll(pageText, text).Count(pos => !starts.Contains(pos));
        }
        return (hits, elsewhere);
    }

    static List<PlanRow> PlanCopy(string path, List<Approval> approvals)
    {
        using var doc = Document.Open(path);
        var plan = new List<PlanRow>();
        foreach (Approval a in approvals)
        {
            var (hits, elsewhere) = Locate(doc, a);
            string status;
            string detail;
            if (hits.Count == 1)
            {
                status = "redacted";
                detail = $"page {hits[0].Page + 1}";
                if (elsewhere > 0)
                    detail += $"; the text also appears {elsewhere}x outside the approved context, not redacted";
            }
            else if (hits.Count > 0)
            {
                status = "ambiguous";
                detail = $"{hits.Count} matches ({string.Join(", ", hits.Select(h => $"page {h.Page + 1}"))}); none redacted";
            }
            else
            {
                status = "not found";
                detail = "approved text not in this copy; nothing redacted";
            }
            plan.Add(new PlanRow
            {
                Copy = path,
                Id = a.Id,
                Reason = a.Reason,
                Status = status,
                Detail = detail,
                Hits = status == "redacted" ? hits : new List<(int, int, int)>(),
            });
        }
        return plan;
    }

    static List<Rect> LineBoxes(List<Rect?> boxes, int start, int end, float trim = 0)
    {
        var merged = new List<Rect>();
        for (int i = start; i < end; i++)
        {
            Rect? box = boxes[i];
            if (box is null)
                continue;
            if (merged.Count > 0
                && Math.Abs(merged[^1].Y0 - box.Y0) < 1
                && Math.Abs(merged[^1].Y1 - box.Y1) < 1)
                merged[^1] = merged[^1] | box;
            else
                merged.Add(new Rect(box));
        }
        return merged.Select(b => new Rect(b.X0, b.Y0 + b.Height * trim, b.X1, b.Y1 - b.Height * trim)).ToList();
    }

    static List<(int PageNo, string Expected, string After)> LostNeighbours(string path, List<PlanRow> plan, float trim)
    {
        using var doc = Document.Open(path);
        var lost = new List<(int, string, string)>();
        for (int i = 0; i < doc.PageCount; i++)
        {
            Page page = doc[i];
            var (text, boxes) = PageChars(page);
            var spans = plan.SelectMany(p => p.Hits)
                .Where(h => h.Page == page.Number)
                .Select(h => (h.Start, h.End))
                .ToList();
            foreach (var (s, e) in spans)
            {
                foreach (Rect box in LineBoxes(boxes, s, e, trim))
                    page.AddRedactAnnot(box, text: "redaction made by ...", fillColor: Black, textColor: Magenta);
            }
            page.ApplyRedactions();
            string expected = text;
            foreach (var (s, e) in spans.OrderByDescending(sp => sp.Start))
                expected = expected[..s] + expected[e..];
            var (after, _) = PageChars(page);
            if (expected.Replace(" ", "") != after.Replace(" ", ""))
                lost.Add((page.Number + 1, expected, after));
        }
        return lost;
    }

    static string RedactCopy(string path, List<PlanRow> plan, float trim = Trim)
    {
        using var doc = Document.Open(path);
        for (int i = 0; i < doc.PageCount; i++)
        {
            Page page = doc[i];
            var (_, boxes) = PageChars(page);
            foreach (PlanRow p in plan)
            {
                foreach (var (pno, s, e) in p.Hits)
                {
                    if (pno != page.Number)
                        continue;
                    foreach (Rect box in LineBoxes(boxes, s, e, trim))
                        page.AddRedactAnnot(box, text: "redaction made by ...", fillColor: Black, textColor: Magenta);
                }
            }
            page.ApplyRedactions();
        }
        string outPath = Path.Combine("redacted", path);
        doc.Save(outPath, garbage: 4, deflate: 1);
        return outPath;
    }

    static List<string> CheckCopy(string path, string outPath, List<PlanRow> plan, List<Approval> approvals)
    {
        using var original = Document.Open(path);
        using var saved = Document.Open(outPath);
        var problems = new List<string>();
        if (original.PageCount != saved.PageCount)
            return new List<string> { $"page count changed from {original.PageCount} to {saved.PageCount}" };
        for (int i = 0; i < original.PageCount; i++)
        {
            Page before = original[i];
            Page after = saved[i];
            var (text, _) = PageChars(before);
            var spans = plan.SelectMany(p => p.Hits)
                .Where(h => h.Page == before.Number)
                .Select(h => (h.Start, h.End))
                .ToList();
            foreach (var (s, e) in spans.OrderByDescending(sp => sp.Start))
                text = text[..s] + text[e..];
            var (savedText, _) = PageChars(after);
            if (text.Replace(" ", "") != savedText.Replace(" ", ""))
                problems.Add($"page {before.Number + 1}: text differs from original minus approved redactions");
            if (after.Annots(AnnotationType.Redact).Any())
                problems.Add($"page {before.Number + 1}: redaction annotation not applied");
        }
        foreach (PlanRow p in plan)
        {
            if (p.Status != "redacted")
                continue;
            Approval a = approvals.First(x => x.Id == p.Id);
            var (hits, _) = Locate(saved, a);
            if (hits.Count > 0)
                problems.Add($"{p.Id}: approved text still found on page {hits[0].Page + 1}");
        }
        return problems;
    }

    static List<Approval> ReadApprovals(string path)
    {
        var rows = new List<Approval>();
        using var reader = new StreamReader(path, new UTF8Encoding(true));
        string? header = reader.ReadLine();
        if (header == null)
            return rows;
        while (reader.ReadLine() is string line)
        {
            List<string> fields = ParseCsvLine(line);
            rows.Add(new Approval
            {
                Id = fields[0],
                Text = fields[1],
                Context = fields[2],
                Reason = fields[3],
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

    sealed class Approval
    {
        public string Id = "";
        public string Text = "";
        public string Context = "";
        public string Reason = "";
    }

    sealed class PlanRow
    {
        public string Copy = "";
        public string Id = "";
        public string Reason = "";
        public string Status = "";
        public string Detail = "";
        public List<(int Page, int Start, int End)> Hits = new();
        public bool Verified;
    }
}
