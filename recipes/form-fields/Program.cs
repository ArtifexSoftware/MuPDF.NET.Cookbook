using MuPDF.NET;
using MuPDF.NET.Cookbook.Common;

namespace MuPDF.NET.Cookbook.FormFieldsRecipe;

internal static class Program
{
    const string Recipe = "form-fields";

    static void Main()
    {
        string outDir = RecipePaths.OutputDir(Recipe);
        foreach (string name in new[] { "Customer-Info-1.pdf", "field-widgets.pdf", "flat-rbg.pdf" })
            File.Copy(RecipePaths.RecipeFile(Recipe, name), Path.Combine(outDir, name), true);

        string cwd = Directory.GetCurrentDirectory();
        Directory.SetCurrentDirectory(outDir);
        try
        {
            ExportToCsv();
            ImportFromCsv();
            RepairForms();
        }
        finally
        {
            Directory.SetCurrentDirectory(cwd);
        }

        Console.WriteLine($"Saved: {RecipePaths.OutputFile(Recipe, "Customer-Info-2.pdf")}");
        Console.WriteLine($"Saved: {RecipePaths.OutputFile(Recipe, "temp.csv")}");
    }

    static void ExportToCsv()
    {
        using var doc = Document.Open("Customer-Info-1.pdf");
        FormFields fields = doc.GetFormFields(repair: true, verbose: true);
        PrintTerminal(fields);
        fields.ToCsv("temp.csv");

        var newValues = new Dictionary<string, string>
        {
            ["Customer.Name.First"] = "Jane",
            ["Customer.Name.Last"] = "Miller",
            ["Customer.MaritalStatus"] = "single",
        };
        SetCsvNewValues("temp.csv", newValues);
        Console.Write(File.ReadAllText("temp.csv"));
    }

    static void ImportFromCsv()
    {
        using var doc = Document.Open("Customer-Info-1.pdf");
        FormFields fields = doc.GetFormFields(repair: true, verbose: true);
        PrintTerminal(fields);
        fields.FromCsv("temp.csv");
        PrintTerminal(fields);
        doc.Save("Customer-Info-2.pdf", garbage: 3, pretty: 1);
    }

    static void RepairForms()
    {
        using (var doc = Document.Open("field-widgets.pdf"))
        {
            FormFields fields = doc.GetFormFields(verbose: true);
            foreach (string name in fields.Fields.Keys.ToList())
            {
                if (Flag(fields.Fields[name], "is_widget"))
                    fields.RepairFieldWidget(name);
            }
            fields.Refresh();
            Console.WriteLine($"{fields.CountFieldWidgets} remaining field-widgets");
        }

        using (var doc = Document.Open("field-widgets.pdf"))
            doc.GetFormFields(repair: true, verbose: true);

        using (var doc = Document.Open("flat-rbg.pdf"))
            doc.GetFormFields(repair: true, verbose: true);

        using (var doc = Document.Open("flat-rbg.pdf"))
        {
            FormFields fields = doc.GetFormFields();
            foreach (string name in fields.Fields.Keys.ToList())
            {
                if (GetString(fields.Fields[name], "rbg_type") == "flat")
                    fields.RepairFlatRbg(name);
            }
            fields.Refresh();
            Console.WriteLine($"{fields.CountFlatRbgs} remaining flat RBGs");
        }

        using (var doc = Document.Open("flat-rbg.pdf"))
        {
            FormFields fields = doc.GetFormFields();
            foreach (string name in fields.Fields.Keys.ToList())
            {
                if (Flag(fields.Fields[name], "invalid_parent_structure"))
                    fields.RepairFlatField(name);
            }
            fields.Refresh();
        }
    }

    static void PrintTerminal(FormFields fields)
    {
        foreach (var kv in fields.Fields)
        {
            if (Flag(kv.Value, "terminal"))
                Console.WriteLine($"{kv.Key,-25} '{kv.Value["value"]}'");
        }
    }

    static void SetCsvNewValues(string csvPath, Dictionary<string, string> newValues)
    {
        string[] lines = File.ReadAllLines(csvPath);
        if (lines.Length == 0)
            return;
        string[] header = lines[0].Split(',');
        int fieldIdx = Array.IndexOf(header, "field");
        int newIdx = Array.IndexOf(header, "new_value");
        var updated = new List<string> { lines[0] };
        for (int i = 1; i < lines.Length; i++)
        {
            if (string.IsNullOrWhiteSpace(lines[i]))
                continue;
            string[] cols = lines[i].Split(',');
            if (fieldIdx >= 0 && fieldIdx < cols.Length && newValues.TryGetValue(cols[fieldIdx], out string? value))
                cols[newIdx] = value;
            updated.Add(string.Join(",", cols));
        }
        File.WriteAllText(csvPath, string.Join("\n", updated) + "\n");
    }

    static bool Flag(Dictionary<string, object> entry, string key) =>
        entry != null && entry.TryGetValue(key, out var v) && v != null && Convert.ToBoolean(v);

    static string? GetString(Dictionary<string, object> entry, string key) =>
        entry != null && entry.TryGetValue(key, out var v) && v != null ? Convert.ToString(v) : null;
}
