using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using MuPDF.NET;
using MuPDF.NET.Cookbook.Common;

namespace MuPDF.NET.Cookbook.KeepPageCoordinatesWithYourRagChunks;

internal static class Program
{
    const string Recipe = "keep-page-coordinates-with-your-rag-chunks";
    static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false,
    };

    static void Main()
    {
        Console.OutputEncoding = new UTF8Encoding(false);
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        string outDir = RecipePaths.OutputDir(Recipe);
        string cwd = Directory.GetCurrentDirectory();
        Directory.SetCurrentDirectory(outDir);
        string boxSource = "unknown";
        try
        {
            MakeSample("acme_report.pdf");
            Console.WriteLine($"layoutEnabled={MuPDF4LLM.LayoutEnabled} layoutAvailable={MuPDF4LLM.LayoutAvailable}");

            List<PageDict> pages = LoadPageDicts("acme_report.pdf", out boxSource);
            foreach (PageDict pageDict in pages)
            {
                foreach (PageBox box in pageDict.PageBoxes)
                {
                    int start = Math.Clamp(box.PosStart, 0, pageDict.Text.Length);
                    int stop = Math.Clamp(box.PosStop, start, pageDict.Text.Length);
                    string snippet = pageDict.Text[start..stop];
                    if (snippet.Length > 45)
                        snippet = snippet[..45];
                    string bbox = $"({string.Join(", ", box.Bbox.Select(v => v.ToString("0.###", CultureInfo.InvariantCulture)))})";
                    Console.WriteLine($"{pageDict.PageNumber} {box.ClassName} {bbox} {JsonSerializer.Serialize(snippet)}");
                }
            }

            const string path = "acme_report.pdf";
            List<RagChunk> chunks = ChunksWithCoordinates(path, pages);
            Console.WriteLine($"{chunks.Count} chunks");

            if (chunks.Count > 0)
            {
                Dictionary<string, object> meta = ChunkMetadata(path, chunks[0]);
                Console.WriteLine(JsonSerializer.Serialize(meta, new JsonSerializerOptions
                {
                    WriteIndented = true,
                    Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
                }));
            }

            // LangChain Document equivalent: page content plus flat metadata.
            List<RagDocument> documents = chunks
                .Select(c => new RagDocument(c.Text, ChunkMetadata(path, c)))
                .ToList();
            // LlamaIndex TextNode equivalent: keep coordinates out of embeddings and prompts.
            List<TextNode> nodes = chunks
                .Select(c => new TextNode(c.Text, ChunkMetadata(path, c)))
                .ToList();
            Console.WriteLine($"{documents.Count} LangChain-style Document records");
            Console.WriteLine($"{nodes.Count} LlamaIndex-style TextNode records");

            RagDocument hit = documents.First(d => d.PageContent.Contains("Net revenue", StringComparison.Ordinal));
            List<string> images = ChunkImages(hit.Metadata);
            for (int i = 0; i < images.Count; i++)
                Console.WriteLine($"Wrote {images[i]}");

            using var doc = Document.Open(path);
            (int? pageNumber, List<Quad> quads) = LocateInChunk(doc, hit.Metadata, "Net revenue increased 12%");
            Console.WriteLine($"{pageNumber} [{string.Join(", ", quads.Select(q => q.Rect.ToString()))}]");
            Console.WriteLine($"boxSource={boxSource}");
        }
        finally
        {
            Directory.SetCurrentDirectory(cwd);
        }

        CopyToRecipe("source_0.png");
        Console.WriteLine($"Saved: {RecipePaths.OutputFile(Recipe, "acme_report.pdf")}");
        Console.WriteLine($"Saved: {RecipePaths.OutputFile(Recipe, "source_0.png")}");
    }

    static void MakeSample(string path)
    {
        using var doc = new Document();
        var sections = new (string Heading, string? Body)[]
        {
            ("Acme Corporation Annual Report 2025", null),
            ("1. Financial highlights", "Net revenue increased 12% to $4.1 billion, driven by growth in the enterprise software segment. Operating margin improved to 18.4%, compared with 16.9% in the prior year. The company returned $350 million to shareholders through dividends and share repurchases."),
            ("2. Outlook", "Management expects revenue growth of 8% to 10% in fiscal 2026, with continued investment in cloud infrastructure and data centers in Europe and Asia. Capital expenditure is expected to reach $600 million."),
            ("3. Risk factors", "The company depends on a small number of large customers. In fiscal 2025, the three largest customers accounted for 31% of net revenue. The loss of any of these customers could materially affect results."),
            ("4. Supply chain", "Supply chain disruptions in 2024 delayed shipments of hardware appliances by up to six weeks. These delays did not recur in 2025, and inventory levels returned to normal by the second quarter."),
        };
        Page page = doc.NewPage();
        SampleDocuments.EnsureFonts(page);
        float y = 72;
        for (int i = 0; i < sections.Length; i++)
        {
            if (i == 3)
            {
                page = doc.NewPage();
                SampleDocuments.EnsureFonts(page);
                y = 72;
            }
            float size = i == 0 ? 18 : 14;
            page.InsertText(new Point(72, y + size), sections[i].Heading, fontSize: size, fontName: "hebo");
            y += size + 14;
            if (sections[i].Body != null)
            {
                var r = new Rect(72, y, 400, y + 200);
                float rc = page.InsertTextbox(r, sections[i].Body!, fontSize: 11, fontName: "helv");
                y += 200 - rc + 18;
            }
        }
        doc.Save(path);
    }

    static List<PageDict> LoadPageDicts(string path, out string boxSource)
    {
        using var doc = Document.Open(path);
        string markdown = doc.ToMarkdown(pageChunks: true, useOcr: false) ?? "";
        if (TryParsePageChunkJson(markdown, out List<PageDict> fromMarkdown) && fromMarkdown.Any(p => p.PageBoxes.Count > 0))
        {
            boxSource = "ToMarkdown(pageChunks: true)";
            return fromMarkdown;
        }

        try
        {
            string json = doc.ToJson(useOcr: false) ?? "";
            List<PageDict> fromJson = ParseLayoutJson(json);
            if (fromJson.Any(p => p.PageBoxes.Count > 0))
            {
                boxSource = "ToJson";
                return fromJson;
            }
        }
        catch (NotSupportedException)
        {
            // Layout JSON is unavailable when layout analysis is off.
        }

        boxSource = "GetTextBlocks";
        return FromTextBlocks(doc);
    }

    static bool TryParsePageChunkJson(string raw, out List<PageDict> pages)
    {
        pages = new List<PageDict>();
        string trimmed = raw.TrimStart();
        if (trimmed.Length == 0 || trimmed[0] != '[')
            return false;
        try
        {
            using var parsed = JsonDocument.Parse(raw);
            if (parsed.RootElement.ValueKind != JsonValueKind.Array)
                return false;
            foreach (JsonElement page in parsed.RootElement.EnumerateArray())
            {
                int pageNumber = 0;
                if (page.TryGetProperty("metadata", out JsonElement meta)
                    && meta.TryGetProperty("page_number", out JsonElement pn))
                    pageNumber = pn.GetInt32();
                string text = page.TryGetProperty("text", out JsonElement textEl) ? textEl.GetString() ?? "" : "";
                var boxes = new List<PageBox>();
                if (page.TryGetProperty("page_boxes", out JsonElement pageBoxes) && pageBoxes.ValueKind == JsonValueKind.Array)
                {
                    foreach (JsonElement box in pageBoxes.EnumerateArray())
                    {
                        string cls = box.TryGetProperty("class", out JsonElement c) ? c.GetString() ?? "text" : "text";
                        var bbox = ReadFloats(box, "bbox");
                        int start = 0, stop = 0;
                        if (box.TryGetProperty("pos", out JsonElement pos) && pos.ValueKind == JsonValueKind.Array)
                        {
                            var posVals = pos.EnumerateArray().Select(v => v.GetInt32()).ToList();
                            if (posVals.Count >= 2)
                            {
                                start = posVals[0];
                                stop = posVals[1];
                            }
                        }
                        boxes.Add(new PageBox(cls, bbox, start, stop, text.Length >= stop && stop >= start ? text[start..stop] : ""));
                    }
                }
                pages.Add(new PageDict(pageNumber, text, boxes));
            }
            return pages.Count > 0;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    static List<PageDict> ParseLayoutJson(string json)
    {
        var pages = new List<PageDict>();
        using var parsed = JsonDocument.Parse(string.IsNullOrWhiteSpace(json) ? "{}" : json);
        if (!parsed.RootElement.TryGetProperty("pages", out JsonElement pagesEl) || pagesEl.ValueKind != JsonValueKind.Array)
            return pages;
        foreach (JsonElement page in pagesEl.EnumerateArray())
        {
            int pageNumber = page.TryGetProperty("page_number", out JsonElement pn) ? pn.GetInt32() : 0;
            var boxes = new List<PageBox>();
            var text = new StringBuilder();
            if (page.TryGetProperty("boxes", out JsonElement boxesEl) && boxesEl.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement box in boxesEl.EnumerateArray())
                {
                    string cls = box.TryGetProperty("boxclass", out JsonElement c) ? c.GetString() ?? "text" : "text";
                    var bbox = new List<float>
                    {
                        GetFloat(box, "x0"),
                        GetFloat(box, "y0"),
                        GetFloat(box, "x1"),
                        GetFloat(box, "y1"),
                    };
                    string boxText = TextFromLayoutBox(box);
                    int start = text.Length;
                    text.Append(boxText);
                    int stop = text.Length;
                    boxes.Add(new PageBox(cls, bbox, start, stop, boxText));
                }
            }
            pages.Add(new PageDict(pageNumber, text.ToString(), boxes));
        }
        return pages;
    }

    static List<PageDict> FromTextBlocks(Document doc)
    {
        var pages = new List<PageDict>();
        for (int i = 0; i < doc.PageCount; i++)
        {
            using Page page = doc[i];
            var boxes = new List<PageBox>();
            var text = new StringBuilder();
            foreach (var block in page.GetTextBlocks())
            {
                if (block.blockType != 0)
                    continue;
                string boxText = block.text ?? "";
                int start = text.Length;
                text.Append(boxText);
                int stop = text.Length;
                boxes.Add(new PageBox(
                    "text",
                    new List<float> { block.x0, block.y0, block.x1, block.y1 },
                    start,
                    stop,
                    boxText));
            }
            pages.Add(new PageDict(page.Number + 1, text.ToString(), boxes));
        }
        return pages;
    }

    static List<RagChunk> ChunksWithCoordinates(string path, List<PageDict> pages, int maxChars = 1500)
    {
        _ = path;
        var chunks = new List<RagChunk>();
        RagChunk? current = null;
        foreach (PageDict pageDict in pages)
        {
            foreach (PageBox box in pageDict.PageBoxes)
            {
                bool isHeader = box.ClassName is "title" or "section-header";
                bool newSection = isHeader && current != null && current.HasBody;
                bool tooLong = current != null && current.Text.Length + box.Text.Length > maxChars;
                if (current == null || newSection || tooLong)
                {
                    current = new RagChunk();
                    chunks.Add(current);
                }
                current.Text += box.Text;
                current.HasBody |= !isHeader;
                current.Boxes.Add(new BoxRef { Page = pageDict.PageNumber, Bbox = box.Bbox });
            }
        }
        return chunks;
    }

    static Dictionary<string, object> ChunkMetadata(string path, RagChunk chunk)
    {
        return new Dictionary<string, object>
        {
            ["source"] = path,
            ["page"] = chunk.Boxes[0].Page,
            ["boxes"] = JsonSerializer.Serialize(chunk.Boxes, JsonOpts),
        };
    }

    static List<string> ChunkImages(Dictionary<string, object> metadata, int dpi = 150, float margin = 12)
    {
        using var doc = Document.Open((string)metadata["source"]);
        var regions = new Dictionary<int, Rect>();
        foreach (BoxRef b in JsonSerializer.Deserialize<List<BoxRef>>((string)metadata["boxes"], JsonOpts)!)
        {
            var box = new Rect(b.Bbox[0], b.Bbox[1], b.Bbox[2], b.Bbox[3]);
            if (regions.TryGetValue(b.Page, out Rect? existing) && existing != null)
                regions[b.Page] = existing | box;
            else
                regions[b.Page] = box;
        }
        var images = new List<string>();
        int i = 0;
        foreach (KeyValuePair<int, Rect> kv in regions)
        {
            using Page page = doc[kv.Key - 1];
            Rect clip = (kv.Value + new Rect(-margin, -margin, margin, margin)) & page.Rect;
            string name = $"source_{i}.png";
            using Pixmap pix = page.GetPixmap(clipRect: clip, dpi: dpi);
            pix.Save(name);
            images.Add(name);
            i++;
        }
        return images;
    }

    static (int? Page, List<Quad> Quads) LocateInChunk(Document doc, Dictionary<string, object> metadata, string quote)
    {
        foreach (BoxRef b in JsonSerializer.Deserialize<List<BoxRef>>((string)metadata["boxes"], JsonOpts)!)
        {
            using Page page = doc[b.Page - 1];
            var clip = new Rect(b.Bbox[0], b.Bbox[1], b.Bbox[2], b.Bbox[3]);
            List<Quad> quads = page.SearchFor(quote, clip: clip.Quad, maxHits: 32);
            if (quads.Count > 0)
                return (b.Page, quads);
        }
        return (null, new List<Quad>());
    }

    static string TextFromLayoutBox(JsonElement box)
    {
        if (!box.TryGetProperty("textlines", out JsonElement lines) || lines.ValueKind != JsonValueKind.Array)
            return "";
        var sb = new StringBuilder();
        foreach (JsonElement line in lines.EnumerateArray())
        {
            if (!line.TryGetProperty("spans", out JsonElement spans) || spans.ValueKind != JsonValueKind.Array)
                continue;
            foreach (JsonElement span in spans.EnumerateArray())
            {
                if (span.TryGetProperty("text", out JsonElement value))
                    sb.Append(value.GetString());
            }
            sb.Append('\n');
        }
        return sb.ToString();
    }

    static List<float> ReadFloats(JsonElement parent, string name)
    {
        var list = new List<float>();
        if (!parent.TryGetProperty(name, out JsonElement el) || el.ValueKind != JsonValueKind.Array)
            return list;
        foreach (JsonElement v in el.EnumerateArray())
            list.Add((float)v.GetDouble());
        return list;
    }

    static float GetFloat(JsonElement parent, string name) =>
        parent.TryGetProperty(name, out JsonElement el) ? (float)el.GetDouble() : 0;

    static void CopyToRecipe(string fileName)
    {
        string src = RecipePaths.OutputFile(Recipe, fileName);
        if (File.Exists(src))
            File.Copy(src, RecipePaths.RecipeFile(Recipe, fileName), true);
    }

    sealed record PageDict(int PageNumber, string Text, List<PageBox> PageBoxes);

    sealed record PageBox(string ClassName, List<float> Bbox, int PosStart, int PosStop, string Text);

    sealed class BoxRef
    {
        [JsonPropertyName("page")]
        public int Page { get; set; }
        [JsonPropertyName("bbox")]
        public List<float> Bbox { get; set; } = new();
    }

    sealed class RagChunk
    {
        public string Text { get; set; } = "";
        public List<BoxRef> Boxes { get; set; } = new();
        public bool HasBody { get; set; }
    }

    // Equivalent of langchain_core.documents.Document
    sealed record RagDocument(string PageContent, Dictionary<string, object> Metadata);

    // Equivalent of llama_index.core.schema.TextNode
    sealed record TextNode(string Text, Dictionary<string, object> Metadata)
    {
        public static readonly string[] ExcludedEmbedMetadataKeys = { "boxes" };
        public static readonly string[] ExcludedLlmMetadataKeys = { "boxes" };
    }
}
