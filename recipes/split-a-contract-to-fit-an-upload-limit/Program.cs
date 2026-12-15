using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using MuPDF.NET;
using MuPDF.NET.Cookbook.Common;

namespace MuPDF.NET.Cookbook.SplitContractToFitUploadLimit;

internal static class Program
{
    const string Recipe = "split-a-contract-to-fit-an-upload-limit";
    const int Limit = 1_000_000;  // bytes per uploaded file
    const int OcrDpi = 300;
    const string PartsDir = "parts";

    static readonly string[] Clauses =
    {
        "Definitions", "Scope of Services", "Payment Terms", "Term and Renewal", "Service Levels",
        "Personnel", "Confidentiality", "Data Protection", "Intellectual Property", "Warranties",
        "Indemnities", "Limitation of Liability", "Termination", "General",
    };

    const string Body =
        "{0}.{1} The Supplier shall perform its obligations under this clause with reasonable skill and care, " +
        "and each party shall notify the other promptly in writing of any matter that may affect performance. " +
        "Nothing in this clause limits any other right or remedy of either party under this Agreement.\n\n";

    static readonly byte[] Grey = Enumerable.Range(0, 256).Select(i => (byte)(215 + i % 41)).ToArray();

    static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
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
            MakeContract("contract.pdf");
            using var doc = Document.Open("contract.pdf");
            Console.WriteLine($"contract.pdf: {doc.PageCount} pages, {new System.IO.FileInfo("contract.pdf").Length:N0} bytes");

            int[] pageBytes = Enumerable.Range(0, doc.PageCount).Select(p => MakePart(doc, p, p).Length).ToArray();
            var oversized = pageBytes
                .Select((size, p) => (p, size))
                .Where(x => x.size > Limit)
                .Select(x => x.p)
                .ToList();

            for (int p = 0; p < pageBytes.Length; p++)
            {
                string flag = pageBytes[p] > Limit ? "  OVER LIMIT on its own" : "";
                Console.WriteLine($"page {p + 1,2}  {pageBytes[p],10:N0} bytes{flag}");
            }
            foreach (int p in oversized)
            {
                using Page page = doc[p];
                string images = string.Join("; ", ImagesOn(page));
                Console.WriteLine();
                Console.WriteLine($"page {p + 1} images: {(images.Length == 0 ? "none" : images)}");
            }

            List<SplitPart> parts = SplitToLimit(doc, Limit);
            foreach (var (part, i) in parts.Select((p, i) => (p, i + 1)))
            {
                string flag = part.Data.Length > Limit ? "  OVER LIMIT" : "";
                Console.WriteLine($"part {i}: pages {part.First + 1}-{part.Last + 1}  {part.Data.Length,10:N0} bytes{flag}");
            }

            Manifest manifest = SaveParts(doc, parts, Limit, pageBytes);
            WriteManifest(manifest);
            foreach (PartRecord p in manifest.Parts)
            {
                string flag = p.OverLimit ? "  OVER LIMIT" : "";
                Console.WriteLine($"{p.File,-32} {p.Bytes,10:N0} bytes  pages {p.FirstPage}-{p.LastPage}{flag}");
            }
            Console.WriteLine();
            Console.WriteLine("oversized pages: " + string.Join(", ",
                manifest.OversizedPages.Select(o => $"page {o.Page} ({o.Bytes:N0} bytes)")));
            PageRef page18 = manifest.PageMap["18"];
            Console.WriteLine($"original page 18 -> part {page18.Part} page {page18.Page}");

            ShrinkOversized(parts, manifest);
            WriteManifest(manifest);

            CheckParts(doc, manifest);

            var ocrResults = new List<OcrHit>();
            foreach (PartRecord p in manifest.Parts)
            {
                using var part = Document.Open(Path.Combine(PartsDir, p.File));
                for (int k = 0; k < part.PageCount; k++)
                {
                    using Page page = part[k];
                    ocrResults.Add(new OcrHit
                    {
                        Part = p.Part,
                        Page = k + 1,
                        Text = (string)page.GetText(),
                    });
                }
            }

            foreach (OcrHit r in ocrResults)
            {
                r.OriginalPage = ToOriginal(manifest, r.Part, r.Page);
                using Page original = doc[r.OriginalPage - 1];
                if (r.Text != (string)original.GetText())
                    throw new InvalidOperationException($"OCR stand-in for contract page {r.OriginalPage} differs");
            }

            foreach (OcrHit r in ocrResults.Skip(13))
            {
                var lines = r.Text.Split('\n')
                    .Select(l => l.Trim())
                    .Where(l => l.Length > 0 && l != "MASTER SERVICES AGREEMENT")
                    .ToList();
                string firstLine = lines.Count > 0 ? lines[0] : "(no text layer: scanned)";
                Console.WriteLine($"part {r.Part} page {r.Page} -> contract page {r.OriginalPage,2}  {firstLine}");
            }
        }
        finally
        {
            Directory.SetCurrentDirectory(cwd);
        }

        Console.WriteLine($"Saved: {RecipePaths.OutputFile(Recipe, "contract.pdf")}");
        Console.WriteLine($"Saved: {RecipePaths.OutputFile(Recipe, Path.Combine(PartsDir, "manifest.json"))}");
    }

    static void TextPage(Document doc, string title, int n)
    {
        Page page = doc.NewPage();
        page.InsertFont("helv");
        var sb = new StringBuilder();
        sb.Append("MASTER SERVICES AGREEMENT\n\n").Append(title).Append("\n\n");
        for (int k = 1; k <= 6; k++)
            sb.AppendFormat(CultureInfo.InvariantCulture, Body, n, k);
        if (page.InsertTextbox(new Rect(72, 72, 523, 770), sb.ToString(), fontSize: 11) < 0)
            throw new InvalidOperationException($"clause {n} did not fit");
    }

    static byte[] GreyNoise(int width, int height, int seed)
    {
        var rng = new Random(seed);
        byte[] samples = new byte[width * height];
        rng.NextBytes(samples);
        for (int i = 0; i < samples.Length; i++)
            samples[i] = Grey[samples[i]];
        return samples;
    }

    static void ScannedPage(Document doc, string caption, Rect rect, int width, int height, int seed)
    {
        Page page = doc.NewPage();
        page.InsertFont("hebo");
        page.InsertText(new Point(72, 72), caption, fontSize: 14, fontName: "hebo", fill: new[] { 0f, 0f, 0f });
        using var pix = new Pixmap(Colorspace.Gray, width, height, GreyNoise(width, height, seed), false);
        page.InsertImage(rect, pixmap: pix);
    }

    static void MakeContract(string path)
    {
        using var doc = new Document();
        for (int n = 0; n < Clauses.Length; n++)
            TextPage(doc, $"{n + 1}. {Clauses[n]}", n + 1);
        ScannedPage(doc, "Signature page (scanned)", new Rect(72, 100, 523, 400), 900, 600, seed: 1);
        ScannedPage(doc, "Exhibit A: Certificate of insurance (scanned)", new Rect(72, 100, 523, 500), 800, 700, seed: 2);
        ScannedPage(doc, "Exhibit B: Bank details (scanned)", new Rect(72, 100, 523, 500), 800, 700, seed: 3);
        ScannedPage(doc, "Exhibit C: Site plan (scanned at 600 dpi)", new Rect(72, 100, 360, 316), 2400, 1800, seed: 4);
        TextPage(doc, "Schedule 1: Pricing", 15);
        TextPage(doc, "Schedule 2: Contacts", 16);
        doc.SetMetadata(new Dictionary<string, string> { ["title"] = "Master Services Agreement" });
        doc.Save(path, garbage: 3, deflate: 1);
    }

    static byte[] MakePart(Document doc, int first, int last)
    {
        using var part = new Document();
        part.InsertPdf(doc, fromPage: first, toPage: last);
        string? metaTitle = doc.Metadata.GetValueOrDefault("title");
        string title = string.IsNullOrEmpty(metaTitle) ? Path.GetFileName(doc.Name) : metaTitle;
        string fileName = Path.GetFileName(doc.Name);
        part.SetMetadata(new Dictionary<string, string>
        {
            ["title"] = $"{title} (pages {first + 1}-{last + 1})",
            ["subject"] = $"Pages {first + 1}-{last + 1} of {fileName}",
        });
        part.SetPageLabels(new List<Dictionary<string, object>>
        {
            new()
            {
                ["startpage"] = 0,
                ["prefix"] = "",
                ["style"] = "D",
                ["firstpagenum"] = first + 1,
            },
        });
        using var ms = new MemoryStream();
        part.Save(ms, garbage: 3, deflate: 1);
        return ms.ToArray();
    }

    static List<string> ImagesOn(Page page)
    {
        var outList = new List<string>();
        foreach (Block info in page.GetImageInfo())
        {
            float widthIn = info.Bbox.Width / 72;
            int dpi = widthIn > 0 ? (int)Math.Round(info.Width / widthIn) : 0;
            outList.Add($"{info.Width} x {info.Height} px at {dpi} dpi");
        }
        return outList;
    }

    static List<SplitPart> SplitToLimit(Document doc, int limit, int? maxPages = null)
    {
        var parts = new List<SplitPart>();
        int first = 0;
        while (first < doc.PageCount)
        {
            int last = first;
            byte[] data = MakePart(doc, first, first);
            while (last + 1 < doc.PageCount && (maxPages is null || last + 2 - first <= maxPages))
            {
                byte[] bigger = MakePart(doc, first, last + 1);
                if (bigger.Length > limit)
                    break;
                last += 1;
                data = bigger;
            }
            parts.Add(new SplitPart { First = first, Last = last, Data = data });
            first = last + 1;
        }
        return parts;
    }

    static Manifest SaveParts(Document doc, List<SplitPart> parts, int limit, int[] pageBytes)
    {
        Directory.CreateDirectory(PartsDir);
        string stem = Path.GetFileNameWithoutExtension(doc.Name);
        foreach (string name in Directory.GetFiles(PartsDir))
        {
            string fileName = Path.GetFileName(name);
            if (fileName.StartsWith($"{stem}_part", StringComparison.Ordinal) && fileName.EndsWith(".pdf", StringComparison.Ordinal))
                File.Delete(name);
        }

        var manifest = new Manifest
        {
            Source = Path.GetFileName(doc.Name),
            SourcePages = doc.PageCount,
            SourceSha256 = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(doc.Name))).ToLowerInvariant(),
            LimitBytes = limit,
            OversizedPages = pageBytes
                .Select((b, p) => (p, b))
                .Where(x => x.b > limit)
                .Select(x => new OversizedPage { Page = x.p + 1, Bytes = x.b })
                .ToList(),
            Parts = new List<PartRecord>(),
            PageMap = new Dictionary<string, PageRef>(),
        };

        for (int i = 0; i < parts.Count; i++)
        {
            SplitPart p = parts[i];
            int partNo = i + 1;
            string name = $"{stem}_part{partNo:00}_p{p.First + 1:000}-{p.Last + 1:000}.pdf";
            File.WriteAllBytes(Path.Combine(PartsDir, name), p.Data);
            manifest.Parts.Add(new PartRecord
            {
                Part = partNo,
                File = name,
                FirstPage = p.First + 1,
                LastPage = p.Last + 1,
                Pages = p.Last - p.First + 1,
                Bytes = p.Data.Length,
                Sha256 = Convert.ToHexString(SHA256.HashData(p.Data)).ToLowerInvariant(),
                OverLimit = p.Data.Length > limit,
            });
            int k = 1;
            for (int pno = p.First; pno <= p.Last; pno++, k++)
                manifest.PageMap[(pno + 1).ToString(CultureInfo.InvariantCulture)] = new PageRef { Part = partNo, Page = k };
        }
        return manifest;
    }

    static void WriteManifest(Manifest manifest)
    {
        File.WriteAllText(
            Path.Combine(PartsDir, "manifest.json"),
            JsonSerializer.Serialize(manifest, JsonOpts),
            new UTF8Encoding(false));
    }

    static byte[] ShrinkImages(byte[] data, int dpi = OcrDpi)
    {
        using var part = Document.Open(data, fileType: "pdf");
        part.RewriteImages(dpiThreshold: dpi + 1, dpiTarget: dpi);
        using var ms = new MemoryStream();
        part.Save(ms, garbage: 3, deflate: 1);
        return ms.ToArray();
    }

    static void ShrinkOversized(List<SplitPart> parts, Manifest manifest)
    {
        for (int i = 0; i < manifest.Parts.Count; i++)
        {
            PartRecord entry = manifest.Parts[i];
            if (!entry.OverLimit)
                continue;
            byte[] smaller = ShrinkImages(parts[i].Data);
            Console.Write($"part {entry.Part}: {parts[i].Data.Length:N0} -> {smaller.Length:N0} bytes at {OcrDpi} dpi");
            if (smaller.Length <= Limit)
            {
                parts[i].Data = smaller;
                File.WriteAllBytes(Path.Combine(PartsDir, entry.File), smaller);
                entry.BytesBefore = entry.Bytes;
                entry.Bytes = smaller.Length;
                entry.Sha256 = Convert.ToHexString(SHA256.HashData(smaller)).ToLowerInvariant();
                entry.OverLimit = false;
                entry.ImagesDownsampledToDpi = OcrDpi;
                Console.WriteLine(", now fits");
            }
            else
            {
                Console.WriteLine(", still over the limit: send it another way");
            }
        }
    }

    static void CheckParts(Document doc, Manifest manifest)
    {
        var covered = new List<int>();
        foreach (PartRecord p in manifest.Parts)
        {
            string file = Path.Combine(PartsDir, p.File);
            using var part = Document.Open(file);
            if (new System.IO.FileInfo(file).Length != p.Bytes)
                throw new InvalidOperationException($"{p.File}: size differs from manifest");
            if (part.PageCount != p.Pages)
                throw new InvalidOperationException($"{p.File}: page count differs");
            for (int k = 0; k < part.PageCount; k++)
            {
                int original = p.FirstPage + k;
                using Page page = part[k];
                using Page src = doc[original - 1];
                if (page.GetLabel() != original.ToString(CultureInfo.InvariantCulture))
                    throw new InvalidOperationException($"{p.File}: wrong page label");
                if ((string)page.GetText() != (string)src.GetText())
                    throw new InvalidOperationException($"{p.File}: page {original} differs");
                covered.Add(original);
            }
            string status = p.OverLimit ? "OVER LIMIT" : "ok";
            int pct = (int)Math.Round(100.0 * p.Bytes / manifest.LimitBytes);
            Console.WriteLine($"{p.File,-32} {p.Bytes,10:N0} bytes  {pct,4}% of limit  {status}");
        }
        var expected = Enumerable.Range(1, doc.PageCount).ToList();
        if (!covered.SequenceEqual(expected))
            throw new InvalidOperationException("parts do not cover every page exactly once");
        Console.WriteLine();
        Console.WriteLine($"{manifest.Parts.Count} parts, {covered.Count} pages, all checks passed");
    }

    static int ToOriginal(Manifest manifest, int part, int page)
    {
        PartRecord p = manifest.Parts[part - 1];
        if (page < 1 || page > p.Pages)
            throw new InvalidOperationException($"part {part} has {p.Pages} pages, not {page}");
        return p.FirstPage + page - 1;
    }

    sealed class SplitPart
    {
        public required int First { get; init; }
        public required int Last { get; init; }
        public required byte[] Data { get; set; }
    }

    sealed class Manifest
    {
        public required string Source { get; init; }
        public required int SourcePages { get; init; }
        public required string SourceSha256 { get; init; }
        public required int LimitBytes { get; init; }
        public required List<OversizedPage> OversizedPages { get; init; }
        public required List<PartRecord> Parts { get; init; }
        public required Dictionary<string, PageRef> PageMap { get; init; }
    }

    sealed class OversizedPage
    {
        public required int Page { get; init; }
        public required int Bytes { get; init; }
    }

    sealed class PartRecord
    {
        public required int Part { get; init; }
        public required string File { get; init; }
        public required int FirstPage { get; init; }
        public required int LastPage { get; init; }
        public required int Pages { get; init; }
        public required int Bytes { get; set; }
        public required string Sha256 { get; set; }
        public required bool OverLimit { get; set; }
        public int? BytesBefore { get; set; }
        public int? ImagesDownsampledToDpi { get; set; }
    }

    sealed class PageRef
    {
        public required int Part { get; init; }
        public required int Page { get; init; }
    }

    sealed class OcrHit
    {
        public required int Part { get; init; }
        public required int Page { get; init; }
        public required string Text { get; init; }
        public int OriginalPage { get; set; }
    }
}
