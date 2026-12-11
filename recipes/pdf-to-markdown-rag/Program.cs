using System.Globalization;
using System.Text;
using MuPDF.NET;
using MuPDF.NET.Cookbook.Common;

namespace MuPDF.NET.Cookbook.PdfToMarkdownRag;

internal static class Program
{
    const string Recipe = "pdf-to-markdown-rag";

    static void Main()
    {
        Console.OutputEncoding = new UTF8Encoding(false);
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        string outDir = RecipePaths.OutputDir(Recipe);
        string cwd = Directory.GetCurrentDirectory();
        Directory.SetCurrentDirectory(outDir);
        try
        {
            MakeSample("sample.pdf");
            using (var previewDoc = Document.Open("sample.pdf"))
            {
                Console.WriteLine($"Saved sample.pdf with {previewDoc.PageCount} pages");
                using Pixmap pix = previewDoc[0].GetPixmap(dpi: 72, clipRect: new Rect(30, 30, 545, 330));
                pix.Save("page1.png");
            }

            Console.WriteLine($"layoutEnabled={MuPDF4LLM.LayoutEnabled} layoutAvailable={MuPDF4LLM.LayoutAvailable}");

            using var doc = Document.Open("sample.pdf");
            string md = doc.ToMarkdown(useOcr: false);
            File.WriteAllText("sample.md", md, new UTF8Encoding(false));
            Console.WriteLine();
            Console.WriteLine(md);
            Console.WriteLine();

            try
            {
                ChunkedDocument chunks = doc.ToChunks(maxTokens: 60, useOcr: false);
                Console.WriteLine($"{chunks.Count} chunks");
                Console.WriteLine();
                foreach (Chunk chunk in chunks)
                {
                    ChunkMetadata meta = chunk.Metadata;
                    string path = string.Join(" > ", meta.SectionPath ?? new List<string>());
                    Console.WriteLine($"[{chunk.Id}] page {meta.PageStart} · {path} · {meta.TokenCount} tokens");
                    Console.WriteLine(chunk.Text);
                    Console.WriteLine();
                }
            }
            catch (NotSupportedException)
            {
                Console.WriteLine("ToChunks needs layout analysis. layoutEnabled=false; classic Markdown extract is above.");
            }
        }
        finally
        {
            Directory.SetCurrentDirectory(cwd);
        }

        CopyToRecipe("page1.png");
        Console.WriteLine($"Saved: {RecipePaths.OutputFile(Recipe, "sample.pdf")}");
        Console.WriteLine($"Saved: {RecipePaths.OutputFile(Recipe, "sample.md")}");
        Console.WriteLine($"Saved: {RecipePaths.OutputFile(Recipe, "page1.png")}");
    }

    static void MakeSample(string path)
    {
        using var doc = new Document();

        Page page = doc.NewPage();
        page.InsertHtmlbox(
            new Rect(50, 50, 545, 200),
            "<h1>Quarterly Report</h1>" +
            "<p>Revenue grew <b>18%</b> year over year, driven by strong demand for document AI.</p>" +
            "<h2>Regional results</h2>");

        string[][] rows =
        {
            new[] { "Region", "Revenue ($M)", "Growth" },
            new[] { "EMEA", "42.1", "+21%" },
            new[] { "Americas", "58.7", "+15%" },
            new[] { "APAC", "23.4", "+19%" },
        };
        for (int r = 0; r < rows.Length; r++)
        {
            for (int c = 0; c < rows[r].Length; c++)
            {
                var cell = new Rect(50 + c * 160, 210 + r * 24, 210 + c * 160, 234 + r * 24);
                page.DrawRect(cell, color: new[] { 0f, 0f, 0f }, width: 0.8f);
                page.InsertText(
                    cell.BL + new Point(6, -8),
                    rows[r][c],
                    fontName: r == 0 ? "hebo" : "helv",
                    fontSize: 11,
                    fill: new[] { 0f, 0f, 0f });
            }
        }

        page = doc.NewPage();
        page.InsertHtmlbox(
            new Rect(50, 50, 545, 300),
            "<h2>Outlook</h2>" +
            "<p>We expect continued growth as more teams build retrieval-augmented generation pipelines.</p>" +
            "<ul><li>Expand partner network</li><li>Launch new SDK features</li></ul>");

        doc.Save(path, garbage: 3, deflate: 1);
    }

    static void CopyToRecipe(string fileName)
    {
        string src = RecipePaths.OutputFile(Recipe, fileName);
        if (File.Exists(src))
            File.Copy(src, RecipePaths.RecipeFile(Recipe, fileName), true);
    }
}
