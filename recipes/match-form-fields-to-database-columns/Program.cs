using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;
using MuPDF.NET;
using MuPDF.NET.Cookbook.Common;

namespace MuPDF.NET.Cookbook.MatchFormFieldsToDatabaseColumns;

internal static class Program
{
    const string Recipe = "match-form-fields-to-database-columns";
    const float Threshold = 0.6f;
    static readonly float[] Navy = { 0.1f, 0.2f, 0.4f };
    static readonly float[] LabelGrey = { 0.35f, 0.35f, 0.35f };
    static readonly float[] Border = { 0.6f, 0.6f, 0.6f };
    static readonly float[] Red = { 0.85f, 0f, 0f };
    static readonly string[] States = { "AK", "CA", "ID", "MT", "NV", "OR", "WA" };
    static readonly string[] OrgTypes =
        { "Corporation", "Limited liability company", "Partnership", "Sole proprietorship", "Nonprofit" };
    static readonly HashSet<string> Stop = new() { "a", "an", "and", "for", "if", "of", "or", "the", "to" };

    static readonly Dictionary<string, string[]> ColumnHints = new()
    {
        ["legal_name"] = new[] { "legal name", "legal business name", "company name" },
        ["trading_name"] = new[] { "trading name", "doing business as", "dba" },
        ["ein"] = new[] { "ein", "tax id", "federal tax id", "employer identification number" },
        ["org_type"] = new[] { "organization type", "entity type", "business structure" },
        ["street"] = new[] { "street address", "address line 1" },
        ["postal_code"] = new[] { "zip code", "postal code", "postcode" },
        ["contact_name"] = new[] { "contact name", "contact person" },
        ["contact_phone"] = new[] { "phone", "telephone", "phone number" },
        ["contact_email"] = new[] { "email", "email address" },
        ["minority_owned"] = new[] { "minority owned" },
        ["small_business"] = new[] { "small business" },
        ["registered_on"] = new[] { "registered on", "registration date" },
    };

    static readonly Dictionary<string, string> StateCodes = new()
    {
        ["Alaska"] = "AK", ["California"] = "CA", ["Idaho"] = "ID", ["Montana"] = "MT", ["Nevada"] = "NV",
        ["Oregon"] = "OR", ["Washington"] = "WA",
    };

    static readonly Dictionary<string, string> OrgTypeNames = new()
    {
        ["Inc"] = "Corporation", ["Corp"] = "Corporation", ["LLC"] = "Limited liability company",
        ["LP"] = "Partnership", ["Sole prop"] = "Sole proprietorship", ["NPO"] = "Nonprofit",
    };

    static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };

    static void Main()
    {
        Console.OutputEncoding = new UTF8Encoding(false);
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        string outDir = RecipePaths.OutputDir(Recipe);
        string cwd = Directory.GetCurrentDirectory();
        Directory.SetCurrentDirectory(outDir);
        try
        {
            const string formPath = "supplier_registration.pdf";
            const string databasePath = "suppliers.db";
            MakeForm(formPath);
            MakeDatabase(databasePath);

            using var form = Document.Open(formPath);
            List<FieldInfo> fields = ListFields(form);
            Console.WriteLine($"{fields.Count} fields in {formPath}");
            Console.WriteLine();
            foreach (FieldInfo f in fields)
            {
                var extra = new List<string>();
                if (!string.IsNullOrEmpty(f.Tooltip))
                    extra.Add($"tooltip \"{f.Tooltip}\"");
                if (f.MaxLen is int max)
                    extra.Add($"max {max} characters");
                if (f.Choices is { Count: > 0 })
                    extra.Add($"{f.Choices.Count} choices");
                Console.WriteLine($"{f.Name,-11} {f.TypeName,-9} p{f.Page}  \"{f.Label}\"" +
                                  (extra.Count > 0 ? $"   ({string.Join("; ", extra)})" : ""));
            }

            FieldMap(formPath, "field_map.png");

            using var con = new SqliteConnection($"Data Source={databasePath}");
            con.Open();
            List<string> columns = TableColumns(con, "suppliers");
            Dictionary<string, Proposal> proposal = ProposeMapping(fields, columns);
            foreach (FieldInfo f in fields)
            {
                string prefix = $"{f.Name,-11} \"{Clip(f.Label, 32)}\"";
                if (prefix.Length < 48)
                    prefix = prefix.PadRight(48);
                if (proposal.TryGetValue(f.Name, out Proposal? m))
                    Console.WriteLine($"{prefix}-> {m.Column,-15} score {m.Score.ToString("0.0#", CultureInfo.InvariantCulture)}");
                else
                    Console.WriteLine($"{prefix}-> ?  no match");
            }

            var decisions = new Dictionary<string, string?> { ["Text10"] = "registered_on" };
            var mapping = proposal.ToDictionary(kv => kv.Key, kv => kv.Value.Column);
            foreach (var (name, column) in decisions)
            {
                if (column is null)
                    mapping.Remove(name);
                else
                    mapping[name] = column;
            }
            List<string> unmappedFields = fields.Select(f => f.Name).Where(n => !mapping.ContainsKey(n)).ToList();
            List<string> unusedColumns = columns.Where(c => !mapping.ContainsValue(c)).ToList();
            if (mapping.Values.Distinct().Count() != mapping.Count)
                throw new InvalidOperationException("a column is mapped to more than one field");

            File.WriteAllText("mapping.json", JsonSerializer.Serialize(new
            {
                form = formPath,
                table = "suppliers",
                fields = mapping,
            }, JsonOpts));
            Console.WriteLine($"{mapping.Count} of {fields.Count} fields mapped; saved to mapping.json");
            Console.WriteLine("fields left empty: " + (unmappedFields.Count == 0 ? "none" : string.Join(", ", unmappedFields)));
            Console.WriteLine("columns not on the form: " + string.Join(", ", unusedColumns));

            FieldMap(formPath, "column_map.png", name => mapping.GetValueOrDefault(name, "(not mapped)"));

            Dictionary<string, object?> record = LoadRecord(con, 2207);
            Dictionary<string, object> sent = Fill(formPath, mapping, record, "test_fill.pdf");
            List<FillRow> rows = TestFill("test_fill.pdf", mapping, sent);
            Show(rows);

            var convert = new Dictionary<string, Func<object?, object?>>
            {
                ["postal_code"] = v => Clip(AsString(v), 5),
                ["state"] = v => StateCodes.GetValueOrDefault(AsString(v), AsString(v)),
                ["org_type"] = v => OrgTypeNames.GetValueOrDefault(AsString(v), AsString(v)),
                ["registered_on"] = v =>
                {
                    string s = AsString(v);
                    return $"{s[5..7]}/{s[8..10]}/{s[..4]}";
                },
            };
            sent = Fill(formPath, mapping, record, "test_fill.pdf", convert);
            rows = TestFill("test_fill.pdf", mapping, sent);
            Show(rows);
            if (rows.Any(r => r.Problems.Count > 0))
                throw new InvalidOperationException("the test still finds problems");

            File.WriteAllText("mapping.json", JsonSerializer.Serialize(new
            {
                form = formPath,
                table = "suppliers",
                fields = mapping,
                conversions = convert.Keys.ToDictionary(c => c, _ => "see CONVERT in the notebook"),
            }, JsonOpts));
            Console.WriteLine();
            Console.WriteLine("all fields pass; mapping.json updated");

            using (var filled = Document.Open("test_fill.pdf"))
            using (Pixmap pix = filled[0].GetPixmap(dpi: 70, clip: new Rect(40, 40, 572, 560)))
                pix.Save("test_fill.png");

            foreach (string name in new[] { "field_map.png", "column_map.png", "test_fill.png" })
                File.Copy(name, RecipePaths.RecipeFile(Recipe, name), true);
        }
        finally
        {
            Directory.SetCurrentDirectory(cwd);
        }
    }

    static void MakeForm(string path)
    {
        using var doc = new Document();
        Page page = doc.NewPage();
        page.InsertFont("helv");
        page.InsertFont("hebo");
        page.InsertText(new Point(60, 60), "County of Port Ellis: Office of Procurement", fontSize: 9, fill: Navy);
        page.InsertText(new Point(60, 85), "Supplier Registration Form", fontName: "hebo", fontSize: 20, fill: Navy);
        var sections = new Dictionary<float, string>
        {
            [125] = "A. Business", [235] = "B. Address", [330] = "C. Contact", [425] = "D. Certifications",
        };
        foreach (var (y, title) in sections)
            page.InsertText(new Point(60, y), title, fontName: "hebo", fontSize: 11, fill: Navy);
        AddField(page, "Text1", WidgetType.Text, new Rect(60, 145, 330, 163), "Legal business name", tooltip: "Legal name");
        AddField(page, "Text2", WidgetType.Text, new Rect(340, 145, 552, 163), "Doing business as (if different)");
        AddField(page, "Text3", WidgetType.Text, new Rect(60, 190, 200, 208), "Federal tax ID (EIN)",
            tooltip: "EIN, format 00-0000000", maxLen: 10);
        AddField(page, "Dropdown2", WidgetType.ComboBox, new Rect(210, 190, 400, 208), "Type of organization",
            choices: OrgTypes);
        AddField(page, "Text4", WidgetType.Text, new Rect(60, 255, 552, 273), "Street address");
        AddField(page, "Text5", WidgetType.Text, new Rect(60, 295, 300, 313), "City");
        AddField(page, "Dropdown1", WidgetType.ComboBox, new Rect(310, 295, 380, 313), "State", choices: States);
        AddField(page, "Text6", WidgetType.Text, new Rect(390, 295, 470, 313), "ZIP code", tooltip: "5-digit ZIP", maxLen: 5);
        AddField(page, "Text7", WidgetType.Text, new Rect(60, 350, 300, 368), "Contact person");
        AddField(page, "Text8", WidgetType.Text, new Rect(310, 350, 430, 368), "Telephone");
        AddField(page, "Text9", WidgetType.Text, new Rect(60, 390, 330, 408), "Email address");
        AddField(page, "Check Box1", WidgetType.CheckBox, new Rect(60, 440, 72, 452), "Minority-owned business");
        AddField(page, "Check Box2", WidgetType.CheckBox, new Rect(60, 460, 72, 472), "Small business (fewer than 50 employees)");
        page.InsertHtmlbox(
            new Rect(60, 490, 552, 530),
            "I certify that the information on this form is correct.",
            css: "* {font-family: sans-serif; font-size: 9pt}");
        AddField(page, "Text10", WidgetType.Text, new Rect(380, 530, 480, 548), "Date");
        doc.Save(path, garbage: 3, deflate: 1);
    }

    static void AddField(Page page, string name, WidgetType kind, Rect rect, string label,
        string? tooltip = null, int maxLen = 0, IReadOnlyList<string>? choices = null)
    {
        if (kind == WidgetType.CheckBox)
            page.InsertText(new Point(rect.X1 + 6, rect.Y1 - 2), label, fontSize: 9);
        else
            page.InsertText(new Point(rect.X0, rect.Y0 - 3), label, fontSize: 7.5f, fill: LabelGrey);
        var w = new Widget
        {
            FieldType = (int)kind,
            FieldName = name,
            Rect = rect,
            BorderColor = Border,
            BorderWidth = 0.5f,
        };
        if (tooltip != null)
            w.FieldLabel = tooltip;
        if (kind != WidgetType.CheckBox)
        {
            w.TextFont = "Helv";
            w.TextFontSize = 10;
        }
        if (maxLen > 0)
            w.TextMaxLen = maxLen;
        if (choices != null)
            w.ChoiceValues = choices.ToList();
        page.AddWidget(w);
    }

    static void MakeDatabase(string path)
    {
        if (File.Exists(path))
            File.Delete(path);
        using var con = new SqliteConnection($"Data Source={path}");
        con.Open();
        using (var cmd = con.CreateCommand())
        {
            cmd.CommandText = """
                CREATE TABLE suppliers (
                    supplier_id INTEGER PRIMARY KEY, legal_name TEXT, trading_name TEXT, ein TEXT, org_type TEXT,
                    street TEXT, city TEXT, state TEXT, postal_code TEXT, contact_name TEXT, contact_phone TEXT,
                    contact_email TEXT, minority_owned INTEGER, small_business INTEGER, registered_on TEXT,
                    account_manager TEXT, notes TEXT);
                """;
            cmd.ExecuteNonQuery();
        }
        using (var cmd = con.CreateCommand())
        {
            cmd.CommandText = "INSERT INTO suppliers VALUES (@id,@legal,@trading,@ein,@org,@street,@city,@state,@zip,@contact,@phone,@email,@min,@small,@reg,@mgr,@notes)";
            cmd.Parameters.AddWithValue("@id", 2207);
            cmd.Parameters.AddWithValue("@legal", "Harbour Light Marine Supplies, Inc.");
            cmd.Parameters.AddWithValue("@trading", "Harbour Light");
            cmd.Parameters.AddWithValue("@ein", "91-4417720");
            cmd.Parameters.AddWithValue("@org", "LLC");
            cmd.Parameters.AddWithValue("@street", "1200 Quay Street, Suite 4");
            cmd.Parameters.AddWithValue("@city", "Port Ellis");
            cmd.Parameters.AddWithValue("@state", "Washington");
            cmd.Parameters.AddWithValue("@zip", "98110-2231");
            cmd.Parameters.AddWithValue("@contact", "Dana Whitfield");
            cmd.Parameters.AddWithValue("@phone", "(360) 555-0190");
            cmd.Parameters.AddWithValue("@email", "dana@harbourlight.example");
            cmd.Parameters.AddWithValue("@min", 0);
            cmd.Parameters.AddWithValue("@small", 1);
            cmd.Parameters.AddWithValue("@reg", "2026-11-30");
            cmd.Parameters.AddWithValue("@mgr", "J. Ortiz");
            cmd.Parameters.AddWithValue("@notes", "Prefers email");
            cmd.ExecuteNonQuery();
        }
    }

    static int FieldXref(Document doc, Widget w)
    {
        int xref = w.Xref;
        while (doc.XrefGetKey(xref, "T").type == "null")
        {
            string parent = doc.XrefGetKey(xref, "Parent").value;
            xref = int.Parse(parent.Split()[0], CultureInfo.InvariantCulture);
        }
        return xref;
    }

    static int FieldMaxLen(Document doc, Widget w)
    {
        var (kind, value) = doc.XrefGetKey(FieldXref(doc, w), "MaxLen");
        if (kind == "int" && int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n))
            return n;
        return w.TextMaxLen;
    }

    static string WordsIn(Page page, Rect rect)
    {
        var words = (List<WordBlock>)page.GetText("words", rect, sort: true);
        return string.Join(" ", words.Select(w => w.Text));
    }

    static string NearbyLabel(Page page, Rect rect, WidgetFieldType kind)
    {
        var above = new Rect(rect.X0, rect.Y0 - 14, rect.X1, rect.Y0);
        var left = new Rect(rect.X0 - 160, rect.Y0, rect.X0 - 2, rect.Y1);
        var right = new Rect(rect.X1 + 2, rect.Y0 - 2, rect.X1 + 260, rect.Y1 + 2);
        Rect[] order = kind == (int)WidgetType.CheckBox
            ? new[] { right, left, above }
            : new[] { above, left, right };
        foreach (Rect area in order)
        {
            string text = WordsIn(page, area);
            if (!string.IsNullOrEmpty(text))
                return text;
        }
        return "";
    }

    static List<FieldInfo> ListFields(Document doc)
    {
        var fields = new List<FieldInfo>();
        for (int i = 0; i < doc.PageCount; i++)
        {
            Page page = doc[i];
            foreach (Widget w in page.Widgets())
            {
                int maxLen = FieldMaxLen(doc, w);
                List<string> choices = w.ChoiceValues;
                fields.Add(new FieldInfo
                {
                    Name = w.FieldName,
                    Type = w.FieldType,
                    TypeName = w.FieldTypeString,
                    Page = i + 1,
                    Rect = new Rect(w.Rect),
                    Tooltip = w.FieldLabel ?? "",
                    MaxLen = maxLen > 0 ? maxLen : null,
                    Choices = choices.Count > 0 ? choices : null,
                    Label = NearbyLabel(page, w.Rect, w.FieldType),
                });
            }
        }
        return fields;
    }

    static void FieldMap(string path, string outPng, Func<string, string>? label = null)
    {
        label ??= name => name;
        using var doc = Document.Open(path);
        for (int i = 0; i < doc.PageCount; i++)
        {
            Page page = doc[i];
            foreach (Widget w in page.Widgets().ToList())
            {
                if (w.FieldType == (int)WidgetType.CheckBox)
                {
                    w.FieldValue = w.OnState();
                    page.InsertText(new Point(w.Rect.X0 - 2, w.Rect.Y0 - 2), label(w.FieldName), fontSize: 6, fill: Red);
                }
                else if (w.FieldType == (int)WidgetType.Text || w.FieldType == (int)WidgetType.ComboBox)
                    w.FieldValue = label(w.FieldName);
                w.Update();
            }
        }
        using Pixmap pix = doc[0].GetPixmap(dpi: 70, clip: new Rect(40, 40, 572, 560));
        pix.Save(outPng);
    }

    static HashSet<string> Words(string s) =>
        Regex.Matches(s.ToLowerInvariant(), "[a-z0-9]+").Select(m => m.Value).Where(w => !Stop.Contains(w)).ToHashSet();

    static float Similarity(string a, string b)
    {
        HashSet<string> wa = Words(a), wb = Words(b);
        if (wa.Count == 0 || wb.Count == 0)
            return 0;
        int both = wa.Intersect(wb).Count();
        int either = wa.Union(wb).Count();
        return (float)both / either;
    }

    static float Score(FieldInfo field, string column)
    {
        string stripped = Regex.Replace(field.Label, @"\(.*?\)", "");
        string[] descriptions = { field.Label, stripped, field.Tooltip };
        IEnumerable<string> names = new[] { column.Replace("_", " ") }.Concat(
            ColumnHints.GetValueOrDefault(column, Array.Empty<string>()));
        return descriptions.SelectMany(d => names.Select(n => Similarity(d, n))).Max();
    }

    static Dictionary<string, Proposal> ProposeMapping(List<FieldInfo> fields, List<string> columns)
    {
        var pairs = (from f in fields from c in columns select (Score: Score(f, c), f.Name, Column: c))
            .OrderByDescending(p => p.Score)
            .ThenByDescending(p => p.Name, StringComparer.Ordinal)
            .ThenByDescending(p => p.Column, StringComparer.Ordinal)
            .ToList();
        var mapping = new Dictionary<string, Proposal>();
        var used = new HashSet<string>();
        foreach (var (score, name, column) in pairs)
        {
            if (score >= Threshold && !mapping.ContainsKey(name) && used.Add(column))
                mapping[name] = new Proposal { Column = column, Score = Math.Round(score, 2) };
        }
        return mapping;
    }

    static List<string> TableColumns(SqliteConnection con, string table)
    {
        using var cmd = con.CreateCommand();
        cmd.CommandText = $"PRAGMA table_info({table})";
        using var reader = cmd.ExecuteReader();
        var columns = new List<string>();
        while (reader.Read())
            columns.Add(reader.GetString(1));
        return columns;
    }

    static Dictionary<string, object?> LoadRecord(SqliteConnection con, int supplierId)
    {
        using var cmd = con.CreateCommand();
        cmd.CommandText = "SELECT * FROM suppliers WHERE supplier_id = $id";
        cmd.Parameters.AddWithValue("$id", supplierId);
        using var reader = cmd.ExecuteReader();
        if (!reader.Read())
            throw new InvalidOperationException($"no supplier {supplierId}");
        var record = new Dictionary<string, object?>();
        for (int i = 0; i < reader.FieldCount; i++)
            record[reader.GetName(i)] = reader.IsDBNull(i) ? null : reader.GetValue(i);
        return record;
    }

    static Dictionary<string, object> Fill(string formPath, Dictionary<string, string> mapping,
        Dictionary<string, object?> record, string outPath, Dictionary<string, Func<object?, object?>>? convert = null)
    {
        convert ??= new Dictionary<string, Func<object?, object?>>();
        using var doc = Document.Open(formPath);
        var sent = new Dictionary<string, object>();
        for (int i = 0; i < doc.PageCount; i++)
        {
            foreach (Widget w in doc[i].Widgets().ToList())
            {
                if (!mapping.TryGetValue(w.FieldName, out string? column))
                    continue;
                object? value = record.GetValueOrDefault(column);
                if (convert.TryGetValue(column, out Func<object?, object?>? fn))
                    value = fn(value);
                if (w.FieldType == (int)WidgetType.CheckBox)
                {
                    bool on = IsTruthy(value);
                    sent[w.FieldName] = on;
                    w.FieldValue = on ? w.OnState() : "Off";
                }
                else
                {
                    string text = value is null ? "" : AsString(value);
                    sent[w.FieldName] = text;
                    w.FieldValue = text;
                }
                w.Update();
            }
        }
        doc.Save(outPath, garbage: 3, deflate: 1);
        return sent;
    }

    static List<FillRow> TestFill(string path, Dictionary<string, string> mapping, Dictionary<string, object> sent)
    {
        using var doc = Document.Open(path);
        var rows = new List<FillRow>();
        for (int i = 0; i < doc.PageCount; i++)
        {
            Page page = doc[i];
            foreach (Widget w in page.Widgets())
            {
                if (!sent.ContainsKey(w.FieldName))
                    continue;
                object want = sent[w.FieldName];
                string saved = w.FieldValue ?? "";
                var problems = new List<string>();
                string shown;
                if (w.FieldType == (int)WidgetType.CheckBox)
                {
                    bool on = saved is not ("Off" or "" or null);
                    shown = on ? $"on ({saved})" : "off";
                    if (on != (bool)want)
                        problems.Add("checkbox state differs");
                }
                else
                {
                    shown = string.Join(" ", ((string)page.GetText("text", w.Rect)).Split(
                        (char[]?)null, StringSplitOptions.RemoveEmptyEntries));
                    if (saved != (string)want)
                        problems.Add("saved value differs from sent");
                    if (shown != saved)
                        problems.Add("page does not show the saved value");
                    int maxLen = FieldMaxLen(doc, w);
                    if (maxLen > 0 && saved.Length > maxLen)
                        problems.Add($"{saved.Length} characters, field allows {maxLen}");
                    List<string> choices = w.ChoiceValues;
                    if (choices.Count > 0 && !choices.Contains(saved))
                        problems.Add("not one of the field's choices");
                }
                rows.Add(new FillRow
                {
                    Field = w.FieldName, Column = mapping[w.FieldName], Sent = want,
                    Saved = saved ?? "", Shown = shown, Problems = problems,
                });
            }
        }
        return rows;
    }

    static void Show(List<FillRow> rows)
    {
        foreach (FillRow r in rows)
        {
            string status = r.Problems.Count == 0 ? "ok" : string.Join("; ", r.Problems);
            string saved = AsString(r.Saved);
            if (saved.Length > 36)
                saved = saved[..36];
            string repr = "'" + saved + "'";
            Console.WriteLine($"{r.Field,-11} {r.Column,-15} saved {repr,-40} {status}");
        }
    }

    static bool IsTruthy(object? value) => value switch
    {
        null => false,
        bool b => b,
        string s => s is not ("" or "0" or "Off"),
        IConvertible c => Convert.ToInt64(c, CultureInfo.InvariantCulture) != 0,
        _ => true,
    };

    static string AsString(object? value) => value?.ToString() ?? "";

    static string Clip(string s, int n) => s.Length <= n ? s : s[..n];

    sealed class FieldInfo
    {
        public string Name { get; set; } = "";
        public WidgetFieldType Type { get; set; }
        public string TypeName { get; set; } = "";
        public int Page { get; set; }
        public Rect Rect { get; set; } = new();
        public string Tooltip { get; set; } = "";
        public int? MaxLen { get; set; }
        public List<string>? Choices { get; set; }
        public string Label { get; set; } = "";
    }

    sealed class Proposal
    {
        public string Column { get; set; } = "";
        public double Score { get; set; }
    }

    sealed class FillRow
    {
        public string Field { get; set; } = "";
        public string Column { get; set; } = "";
        public object Sent { get; set; } = "";
        public string Saved { get; set; } = "";
        public string Shown { get; set; } = "";
        public List<string> Problems { get; set; } = new();
    }
}
