using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using MuPDF.NET;
using MuPDF.NET.Cookbook.Common;

namespace MuPDF.NET.Cookbook.CiteTheTableCellNotThePage;

internal static class Program
{
    const string Recipe = "cite-the-table-cell-not-the-page";

    static void Main()
    {
        Console.OutputEncoding = new UTF8Encoding(false);
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        string outDir = RecipePaths.OutputDir(Recipe);
        string cwd = Directory.GetCurrentDirectory();
        Directory.SetCurrentDirectory(outDir);
        try
        {
            MakeSample();

            using var doc = Document.Open("acme_financials.pdf");
            using Page page = doc[0];

            foreach (CellHit hit in FindValue(page, "754"))
                Console.WriteLine($"{hit.Text}: {hit.RowLabel}, {hit.ColLabel} (page {page.Number + 1}, table {hit.Table + 1})");

            CellHit? cell = Lookup(page, "Net revenue", "2025");
            int claimed = 4100;
            Console.WriteLine($"{cell!.Text} {ToNumber(cell.Text) == claimed}");

            cell = Lookup(page, "Operating income", "2025");
            Console.WriteLine($"{cell!.Text} {ToNumber(cell.Text) == 760}");

            using (Pixmap pix = CellImage(page, Lookup(page, "Net revenue", "2025")!))
                pix.Save("evidence_cell.png");
        }
        finally
        {
            Directory.SetCurrentDirectory(cwd);
        }

        File.Copy(RecipePaths.OutputFile(Recipe, "evidence_cell.png"),
            RecipePaths.RecipeFile(Recipe, "evidence_cell.png"), true);
        Console.WriteLine($"Saved: {RecipePaths.OutputFile(Recipe, "evidence_cell.png")}");
    }

    static void MakeSample()
    {
        using var doc = new Document();
        Page page = doc.NewPage();
        SampleDocuments.EnsureFonts(page);
        page.InsertText(new Point(72, 90), "Acme Corporation Annual Report 2025", fontSize: 16, fontName: "hebo");
        page.InsertText(new Point(72, 125), "Consolidated statement of operations (in $ millions)", fontSize: 12, fontName: "hebo");
        string[][] rows =
        {
            new[] { "", "2025", "2024", "Change" },
            new[] { "Net revenue", "4,100", "3,661", "12%" },
            new[] { "Gross profit", "2,870", "2,490", "15%" },
            new[] { "Operating income", "754", "619", "22%" },
            new[] { "Net income", "512", "430", "19%" },
        };
        float[] x = { 72, 232, 322, 412, 502 };
        float y0 = 140, h = 22;
        for (int i = 0; i < rows.Length; i++)
        {
            for (int j = 0; j < rows[i].Length; j++)
            {
                var r = new Rect(x[j], y0 + i * h, x[j + 1], y0 + (i + 1) * h);
                page.DrawRect(r, color: new[] { 0f, 0f, 0f }, width: 0.5f);
                string cell = rows[i][j];
                if (cell.Length > 0)
                {
                    string font = i == 0 || j == 0 ? "hebo" : "helv";
                    int align = j == 0 ? Constants.TEXT_ALIGN_LEFT : Constants.TEXT_ALIGN_RIGHT;
                    page.InsertTextbox(r + new Rect(4, 5, -4, 0), cell, fontSize: 10, fontName: font, align: align);
                }
            }
        }
        page.InsertTextbox(new Rect(72, 270, 502, 400),
            "Net revenue increased 12% to $4.1 billion, driven by growth in the enterprise software segment. Operating income rose 22%, and the operating margin improved to 18.4%.",
            fontSize: 11, fontName: "helv");
        doc.Save("acme_financials.pdf");
    }

    static List<List<GridCell?>> TableGrid(Page page, Table table)
    {
        var grid = new List<List<GridCell?>>();
        foreach (TableRow row in table.Rows)
        {
            var cells = new List<GridCell?>();
            foreach (Rect? bbox in row.cells)
            {
                if (bbox == null)
                {
                    cells.Add(null);
                    continue;
                }
                var rect = new Rect(bbox);
                string text = string.Join(" ", ((string)page.GetText("text", rect) ?? "")
                    .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
                cells.Add(new GridCell { Text = text, Bbox = rect });
            }
            grid.Add(cells);
        }
        return grid;
    }

    static double? ToNumber(string? text)
    {
        string t = (text ?? "").Replace(",", "").Replace("$", "").Replace("%", "").Trim();
        if (Regex.IsMatch(t, @"^\(\d+(\.\d+)?\)$"))
            t = "-" + t[1..^1];
        return double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out double n) ? n : null;
    }

    static (string RowLabel, string ColLabel) Labels(List<List<GridCell?>> grid, int r, int c)
    {
        string rowLabel = grid[r][0]?.Text ?? "";
        string colLabel = grid[0][c]?.Text ?? "";
        return (rowLabel, colLabel);
    }

    static List<Table> PageTables(Page page) => page.FindTables(useLayout: false).Tables;

    static List<CellHit> FindValue(Page page, object value)
    {
        double? target = ToNumber(Convert.ToString(value, CultureInfo.InvariantCulture));
        var hits = new List<CellHit>();
        List<Table> tables = PageTables(page);
        for (int tIndex = 0; tIndex < tables.Count; tIndex++)
        {
            Table table = tables[tIndex];
            List<List<GridCell?>> grid = TableGrid(page, table);
            for (int r = 0; r < grid.Count; r++)
            {
                for (int c = 0; c < grid[r].Count; c++)
                {
                    GridCell? cell = grid[r][c];
                    if (cell == null)
                        continue;
                    double? n = ToNumber(cell.Text);
                    bool same = target is double t
                        ? n is double nv && nv == t
                        : cell.Text == Convert.ToString(value, CultureInfo.InvariantCulture);
                    if (!same)
                        continue;
                    var (rowLabel, colLabel) = Labels(grid, r, c);
                    hits.Add(new CellHit
                    {
                        Table = tIndex, Row = r, Col = c, Text = cell.Text, Bbox = cell.Bbox,
                        RowLabel = rowLabel, ColLabel = colLabel, TableBbox = new Rect(table.bbox),
                    });
                }
            }
        }
        return hits;
    }

    static CellHit? Lookup(Page page, string rowLabel, string colLabel)
    {
        List<Table> tables = PageTables(page);
        for (int tIndex = 0; tIndex < tables.Count; tIndex++)
        {
            Table table = tables[tIndex];
            List<List<GridCell?>> grid = TableGrid(page, table);
            if (grid.Count == 0)
                continue;
            List<string> header = grid[0].Select(cell => cell?.Text.ToLowerInvariant() ?? "").ToList();
            List<int> cols = header
                .Select((h, c) => (h, c))
                .Where(t => t.h.Contains(colLabel.ToLowerInvariant()))
                .Select(t => t.c)
                .ToList();
            for (int r = 1; r < grid.Count; r++)
            {
                List<GridCell?> row = grid[r];
                if (row[0] != null && row[0]!.Text.ToLowerInvariant().Contains(rowLabel.ToLowerInvariant()))
                {
                    foreach (int c in cols)
                    {
                        if (c < row.Count && row[c] != null)
                        {
                            return new CellHit
                            {
                                Table = tIndex, Row = r, Col = c, Text = row[c]!.Text, Bbox = row[c]!.Bbox,
                                RowLabel = row[0]!.Text, ColLabel = grid[0][c]!.Text,
                                TableBbox = new Rect(table.bbox),
                            };
                        }
                    }
                }
            }
        }
        return null;
    }

    static Pixmap CellImage(Page page, CellHit hit, int dpi = 150, float margin = 8)
    {
        Annot annot = page.AddRectAnnot(hit.Bbox);
        annot.SetColors(stroke: new[] { 0.9f, 0.5f, 0f }, fill: new[] { 1f, 0.9f, 0f });
        annot.SetBorder(width: 1.5f);
        annot.SetOpacity(0.5f);
        annot.Update();
        Rect clip = (hit.TableBbox + new Rect(-margin, -margin, margin, margin)) & page.Rect;
        Pixmap pix = page.GetPixmap(clip: clip, dpi: dpi);
        page.DeleteAnnot(annot);
        return pix;
    }

    sealed class GridCell
    {
        public string Text { get; set; } = "";
        public Rect Bbox { get; set; } = new();
    }

    sealed class CellHit
    {
        public int Table { get; set; }
        public int Row { get; set; }
        public int Col { get; set; }
        public string Text { get; set; } = "";
        public Rect Bbox { get; set; } = new();
        public string RowLabel { get; set; } = "";
        public string ColLabel { get; set; } = "";
        public Rect TableBbox { get; set; } = new();
    }
}
