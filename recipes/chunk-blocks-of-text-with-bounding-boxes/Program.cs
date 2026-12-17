using System.Globalization;
using System.Text;
using System.Text.Json;
using MuPDF.NET;
using MuPDF.NET.Cookbook.Common;

namespace MuPDF.NET.Cookbook.ChunkBlocksOfTextWithBoundingBoxes;

internal static class Program
{
    const string Recipe = "chunk-blocks-of-text-with-bounding-boxes";
    const int MaxWords = 200;
    const string SourcePdf = "sample.pdf";

    static readonly string[] Words =
        "alpha beta gamma delta river stone light market signal method data figure result value system process"
            .Split(' ');

    static void Main()
    {
        Console.OutputEncoding = new UTF8Encoding(false);
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        string outDir = RecipePaths.OutputDir(Recipe);
        string cwd = Directory.GetCurrentDirectory();
        Directory.SetCurrentDirectory(outDir);
        try
        {
            MakeSample(SourcePdf);
            Console.WriteLine($"Wrote {SourcePdf}");
            Console.WriteLine($"layoutEnabled={MuPDF4LLM.LayoutEnabled} layoutAvailable={MuPDF4LLM.LayoutAvailable}");

            try
            {
                List<ChunkRecord> chunks = ChunkDocument(SourcePdf);
                Console.WriteLine($"{chunks.Count} chunks");

                foreach (ChunkRecord c in chunks)
                {
                    string pages = c.PageStart == c.PageEnd
                        ? $"p{c.PageStart}"
                        : $"p{c.PageStart}-{c.PageEnd}";
                    Dictionary<int, List<double>> unions = PageUnionBoxes(c);
                    string unionText = "{" + string.Join(", ", unions.Select(kv =>
                        $"{kv.Key}: [{string.Join(", ", kv.Value.Select(v => v.ToString("0.0", CultureInfo.InvariantCulture)))}]")) + "}";
                    Console.WriteLine($"{c.Id,4}  {pages,-7} {c.WordCount,4} words  {c.Bboxes.Count} box(es)  {unionText}");
                }

                File.WriteAllText("chunks.json", JsonSerializer.Serialize(chunks, new JsonSerializerOptions
                {
                    WriteIndented = true,
                    PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                }), new UTF8Encoding(false));
                Console.WriteLine("Wrote chunks.json");

                DrawChunkBoxes(SourcePdf, chunks, "chunks-outlined.pdf");
                using (var outlined = Document.Open("chunks-outlined.pdf"))
                {
                    using Pixmap pix = outlined[0].GetPixmap(dpi: 72);
                    pix.Save("chunks-page1.png");
                }
                Console.WriteLine("Wrote chunks-outlined.pdf and chunks-page1.png");

                using var doc = Document.Open(SourcePdf);
                ChunkedDocument chunked = doc.ToChunks(
                    maxTokens: MaxWords,
                    tokenizer: (Func<string, int>)CountWords,
                    useOcr: false);
                foreach (int size in new[] { 100, 200, 300 })
                {
                    ChunkedDocument resized = chunked.ReassembleChunks(maxTokens: size, minTokens: size / 4);
                    List<int> counts = resized.Select(c => CountWords(c.Text)).ToList();
                    int largest = counts.Count == 0 ? 0 : counts.Max();
                    Console.WriteLine($"max {size,3} words -> {resized.Count} chunks, largest {largest} words");
                }
            }
            catch (NotSupportedException)
            {
                Console.WriteLine("ToChunks needs layout analysis (layoutEnabled=false). Limits: Document.ToChunks is layout-mode only; this notebook still generated the sample PDF.");
            }
        }
        finally
        {
            Directory.SetCurrentDirectory(cwd);
        }

        CopyToRecipe("chunks-page1.png");
        Console.WriteLine($"Saved: {RecipePaths.OutputFile(Recipe, SourcePdf)}");
        Console.WriteLine($"Saved: {RecipePaths.OutputFile(Recipe, "chunks.json")}");
        Console.WriteLine($"Saved: {RecipePaths.OutputFile(Recipe, "chunks-outlined.pdf")}");
        Console.WriteLine($"Saved: {RecipePaths.OutputFile(Recipe, "chunks-page1.png")}");
    }

    static void MakeSample(string path)
    {
        var rng = new Random(1);
        using var sample = new Document();
        for (int pageNo = 0; pageNo < 3; pageNo++)
        {
            Page page = sample.NewPage();
            SampleDocuments.EnsureFonts(page);
            float y = 72;
            page.InsertText(new Point(72, y), $"Section {pageNo + 1}", fontSize: 16);
            y += 30;
            for (int p = 0; p < 6; p++)
            {
                int n = rng.Next(40, 91);
                var parts = new List<string>(n);
                for (int i = 0; i < n; i++)
                    parts.Add(Words[rng.Next(Words.Length)]);
                string text = string.Join(" ", parts) + ".";
                var box = new Rect(72, y, 540, y + 110);
                float spare = page.InsertTextbox(box, text, fontSize: 10);
                y += 110 + spare + 12;
            }
        }
        sample.Save(path);
    }

    static int CountWords(string text) =>
        text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;

    static List<ChunkRecord> ChunkDocument(string path, int maxWords = MaxWords)
    {
        using var doc = Document.Open(path);
        ChunkedDocument chunked = doc.ToChunks(
            maxTokens: maxWords,
            minTokens: maxWords / 4,
            tokenizer: (Func<string, int>)CountWords,
            headerFooterMode: "exclude",
            useOcr: false);

        var records = new List<ChunkRecord>();
        foreach (Chunk chunk in chunked)
        {
            ChunkMetadata md = chunk.Metadata;
            records.Add(new ChunkRecord
            {
                Id = chunk.Id,
                Text = chunk.Text,
                WordCount = CountWords(chunk.Text),
                PageStart = md.PageStart,
                PageEnd = md.PageEnd,
                SectionPath = md.SectionPath?.ToList() ?? new List<string>(),
                Bboxes = (md.Bboxes ?? new List<double[]>())
                    .Where(b => b != null && b.Length >= 5)
                    .Select(b => new BoxRef
                    {
                        Page = (int)b[0],
                        Rect = new[] { b[1], b[2], b[3], b[4] },
                    })
                    .ToList(),
            });
        }
        return records;
    }

    static Dictionary<int, List<double>> PageUnionBoxes(ChunkRecord record)
    {
        var outRects = new Dictionary<int, Rect>();
        foreach (BoxRef b in record.Bboxes)
        {
            var r = new Rect((float)b.Rect[0], (float)b.Rect[1], (float)b.Rect[2], (float)b.Rect[3]);
            if (outRects.TryGetValue(b.Page, out Rect? existing) && existing != null)
                outRects[b.Page] = existing | r;
            else
                outRects[b.Page] = r;
        }
        return outRects.ToDictionary(
            kv => kv.Key,
            kv => new List<double>
            {
                Math.Round(kv.Value.X0, 1),
                Math.Round(kv.Value.Y0, 1),
                Math.Round(kv.Value.X1, 1),
                Math.Round(kv.Value.Y1, 1),
            });
    }

    static void DrawChunkBoxes(string path, List<ChunkRecord> records, string outPath)
    {
        float[][] colors =
        {
            new[] { 1f, 0f, 0f },
            new[] { 0f, 0.5f, 1f },
            new[] { 0f, 0.7f, 0f },
            new[] { 1f, 0.5f, 0f },
        };
        using var doc = Document.Open(path);
        for (int i = 0; i < records.Count; i++)
        {
            ChunkRecord rec = records[i];
            float[] color = colors[i % colors.Length];
            foreach (BoxRef b in rec.Bboxes)
            {
                using Page page = doc[b.Page - 1];
                SampleDocuments.EnsureFonts(page);
                var rect = new Rect((float)b.Rect[0], (float)b.Rect[1], (float)b.Rect[2], (float)b.Rect[3]);
                page.DrawRect(rect, color: color, width: 1);
                page.InsertText(rect.TL + new Point(2, -2), rec.Id, fontSize: 7, fill: color);
            }
        }
        doc.Save(outPath);
    }

    static void CopyToRecipe(string fileName)
    {
        string src = RecipePaths.OutputFile(Recipe, fileName);
        if (File.Exists(src))
            File.Copy(src, RecipePaths.RecipeFile(Recipe, fileName), true);
    }

    sealed class ChunkRecord
    {
        public string Id { get; set; } = "";
        public string Text { get; set; } = "";
        public int WordCount { get; set; }
        public int PageStart { get; set; }
        public int PageEnd { get; set; }
        public List<string> SectionPath { get; set; } = new();
        public List<BoxRef> Bboxes { get; set; } = new();
    }

    sealed class BoxRef
    {
        public int Page { get; set; }
        public double[] Rect { get; set; } = Array.Empty<double>();
    }
}
