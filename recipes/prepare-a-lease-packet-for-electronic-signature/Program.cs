using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using MuPDF.NET;
using MuPDF.NET.Cookbook.Common;

namespace MuPDF.NET.Cookbook.PrepareALeasePacketForElectronicSignature;

internal static class Program
{
    const string Recipe = "prepare-a-lease-packet-for-electronic-signature";
    const string Landlord = "Harbourview Property Management LLC";
    const float MinFontSize = 7;
    const float Padding = 2;
    static readonly float[] Navy = { 0.1f, 0.2f, 0.4f };
    static readonly float[] LabelGrey = { 0.35f, 0.35f, 0.35f };
    static readonly float[] Border = { 0.6f, 0.6f, 0.6f };
    static readonly float[] Footer = { 0.4f, 0.4f, 0.4f };
    static readonly HashSet<string> SigningFields = new() { "tenant_signature", "landlord_signature", "tenant_sign_date" };
    static readonly Font Helv = new(fontName: "helv");

    static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    static readonly Dictionary<string, string>[] Tenants =
    {
        new()
        {
            ["tenant_id"] = "T-1041", ["name"] = "Maria Delgado", ["email"] = "maria.delgado@example.com",
            ["phone"] = "(360) 555-0142", ["address"] = "4471 West Harbourview Blvd, Port Ellis, WA 98110",
            ["unit"] = "12B", ["start"] = "2027-01-01", ["end"] = "2027-12-31", ["rent"] = "1850",
            ["deposit"] = "1850", ["occupants"] = "2", ["pets"] = "no", ["parking_space"] = "P-14",
        },
        new()
        {
            ["tenant_id"] = "T-1042", ["name"] = "Kwame Asante", ["email"] = "", ["phone"] = "(360) 555-0178",
            ["address"] = "4471 West Harbourview Blvd, Port Ellis, WA 98110", ["unit"] = "7A",
            ["start"] = "2027-02-01", ["end"] = "", ["rent"] = "1725", ["deposit"] = "1725",
            ["occupants"] = "1", ["pets"] = "yes", ["parking_space"] = "",
        },
        new()
        {
            ["tenant_id"] = "T-1043", ["name"] = "Siobhán O'Callaghan-Whitmore",
            ["email"] = "s.ocallaghan@example.org", ["phone"] = "",
            ["address"] = "Harbourview Garden Cottages, Building C, 18 Lighthouse Lane, Upper Harbour District, Port Ellis, WA 98110",
            ["unit"] = "Cottage 3 (Garden)", ["start"] = "2027-01-15", ["end"] = "2028-01-14",
            ["rent"] = "2,100.00", ["deposit"] = "2100", ["occupants"] = "3", ["pets"] = "yes",
            ["parking_space"] = "P-02",
        },
    };

    static readonly Dictionary<string, (string Column, Func<string, object> Format)> FieldMap = new()
    {
        ["tenant_name"] = ("name", s => s),
        ["tenant_email"] = ("email", AsEmail),
        ["tenant_phone"] = ("phone", s => s),
        ["property_address"] = ("address", s => s),
        ["unit"] = ("unit", s => s),
        ["lease_start"] = ("start", AsDate),
        ["lease_end"] = ("end", AsDate),
        ["monthly_rent"] = ("rent", AsMoney),
        ["security_deposit"] = ("deposit", AsMoney),
        ["occupants"] = ("occupants", s => s),
        ["pets"] = ("pets", AsFlag),
        ["parking"] = ("parking_space", AsPresent),
        ["parking_space"] = ("parking_space", s => s),
    };

    static Dictionary<string, FieldInfo> Fields = new();
    static string TemplatePath = "lease_template.pdf";

    static void Main()
    {
        Console.OutputEncoding = new UTF8Encoding(false);
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        string outDir = RecipePaths.OutputDir(Recipe);
        string cwd = Directory.GetCurrentDirectory();
        Directory.SetCurrentDirectory(outDir);
        try
        {
            MakeTemplate(TemplatePath);
            const string recordsPath = "tenants.csv";
            WriteCsv(recordsPath, Tenants);
            List<Dictionary<string, string>> records = ReadCsv(recordsPath);
            Console.WriteLine($"{records.Count} tenant records in {recordsPath}");

            using var template = Document.Open(TemplatePath);
            Fields = ReadFields(template);
            foreach (var (name, f) in Fields)
            {
                string role = SigningFields.Contains(name) ? "signing service" : f.Required ? "required" : "optional";
                Console.WriteLine($"page {f.Page + 1}  {f.TypeName,-10} {name,-20} {role}");
            }

            HashSet<string> unmapped = Fields.Keys.Except(FieldMap.Keys).Except(SigningFields).ToHashSet();
            if (unmapped.Count > 0)
                throw new InvalidOperationException("form fields with no source in FieldMap: " + string.Join(", ", unmapped));

            foreach (var r in records)
            {
                var (values, _) = ValuesFor(r);
                var shown = new Dictionary<string, object?>();
                foreach (string k in new[] { "lease_start", "monthly_rent", "pets", "parking" })
                    shown[k] = values[k];
                Console.WriteLine($"{r["tenant_id"]} {FormatPyDict(shown)}");
            }

            Directory.CreateDirectory("packets");
            var packets = new List<Packet>();
            foreach (var r in records)
            {
                var (values, problems) = ValuesFor(r);
                string path = Path.Combine("packets", $"lease_{r["tenant_id"]}.pdf");
                FillPacket(r, values, path);
                packets.Add(new Packet { Record = r, Values = values, Problems = problems, Path = path });
                Console.WriteLine($"saved {path.Replace('\\', '/')}");
            }

            foreach (Packet packet in packets)
            {
                packet.Problems = CheckPacket(packet);
                string status = packet.Problems.Count == 0 ? "ready" : $"{packet.Problems.Count} problem(s)";
                Console.WriteLine($"{packet.Path.Replace('\\', '/')}: {status}");
                foreach (string p in packet.Problems)
                    Console.WriteLine($"     {p}");
            }

            using (var doc = Document.Open(packets[2].Path))
            using (Pixmap pix = doc[0].GetPixmap(dpi: 90, clip: new Rect(50, 130, 562, 360)))
                pix.Save("packet_T-1043.png");

            foreach (string folder in new[] { "ready", "needs_attention" })
                Directory.CreateDirectory(folder);

            var requests = new List<object>();
            var report = new List<Dictionary<string, string>>();
            foreach (Packet packet in packets)
            {
                string folder = packet.Problems.Count == 0 ? "ready" : "needs_attention";
                string name = Path.GetFileName(packet.Path);
                string target = Path.Combine(folder, name);
                File.Copy(packet.Path, target, true);
                string file = $"{folder}/{name}";
                if (folder == "ready")
                    requests.Add(SigningRequest(packet, file));
                report.Add(new Dictionary<string, string>
                {
                    ["tenant_id"] = packet.Record["tenant_id"],
                    ["file"] = file,
                    ["status"] = folder,
                    ["problems"] = string.Join("; ", packet.Problems),
                });
            }

            File.WriteAllText("signing_requests.json", JsonSerializer.Serialize(requests, JsonOpts), new UTF8Encoding(false));
            using (var writer = new StreamWriter("packet_report.csv", false, new UTF8Encoding(false)))
            {
                writer.WriteLine("tenant_id,file,status,problems");
                foreach (var row in report)
                    writer.WriteLine(string.Join(",", Csv(row["tenant_id"]), Csv(row["file"]), Csv(row["status"]), Csv(row["problems"])));
            }

            foreach (var row in report)
                Console.WriteLine($"{row["tenant_id"]}  {row["status"],-16} {row["file"]}");
            Console.WriteLine();
            Console.WriteLine($"{requests.Count} signing request(s) in signing_requests.json. The first one:");
            using var first = JsonDocument.Parse(JsonSerializer.Serialize(requests[0], JsonOpts));
            foreach (JsonElement signer in first.RootElement.GetProperty("signers").EnumerateArray())
            {
                string where = string.Join(", ", signer.GetProperty("fields").EnumerateArray()
                    .Select(f => $"{f.GetProperty("field").GetString()} (page {f.GetProperty("page").GetInt32()})"));
                Console.WriteLine($"  {signer.GetProperty("order").GetInt32()}. {signer.GetProperty("role").GetString()}: " +
                                  $"{signer.GetProperty("name").GetString()} <{signer.GetProperty("email").GetString()}>, signs {where}");
            }
        }
        finally
        {
            Directory.SetCurrentDirectory(cwd);
        }

        File.Copy(RecipePaths.OutputFile(Recipe, "packet_T-1043.png"), RecipePaths.RecipeFile(Recipe, "packet_T-1043.png"), true);
        Console.WriteLine($"Saved: {RecipePaths.OutputFile(Recipe, "signing_requests.json")}");
        Console.WriteLine($"Saved: {RecipePaths.OutputFile(Recipe, "packet_report.csv")}");
    }

    static void MakeTemplate(string path)
    {
        using var doc = new Document();
        Page page = doc.NewPage();
        page.InsertFont("helv");
        page.InsertFont("hebo");
        page.InsertText(new Point(60, 70), "Residential Lease Agreement", fontName: "hebo", fontSize: 20, fill: Navy);
        page.InsertHtmlbox(
            new Rect(60, 85, 552, 120),
            $"This lease is made between <b>{Landlord}</b> (the Landlord) and the Tenant named below, " +
            "for the property and term set out in this agreement.",
            css: "* {font-family: sans-serif; font-size: 9.5pt}");
        Heading(page, 145, "1. Tenant");
        AddField(page, "tenant_name", new Rect(60, 165, 340, 183), required: true, label: "Full name");
        AddField(page, "tenant_email", new Rect(350, 165, 552, 183), required: true, label: "Email (for signing)");
        AddField(page, "tenant_phone", new Rect(60, 205, 220, 223), label: "Phone");
        Heading(page, 250, "2. Property");
        AddField(page, "property_address", new Rect(60, 270, 380, 288), required: true, label: "Address");
        AddField(page, "unit", new Rect(390, 270, 470, 288), required: true, label: "Unit");
        Heading(page, 315, "3. Term");
        AddField(page, "lease_start", new Rect(60, 335, 220, 353), required: true, label: "Start date");
        AddField(page, "lease_end", new Rect(240, 335, 400, 353), required: true, label: "End date");
        Heading(page, 380, "4. Rent and deposit");
        AddField(page, "monthly_rent", new Rect(60, 400, 220, 418), required: true, label: "Monthly rent, due on the 1st");
        AddField(page, "security_deposit", new Rect(240, 400, 400, 418), required: true, label: "Security deposit");
        Heading(page, 445, "5. Occupancy");
        AddField(page, "occupants", new Rect(60, 465, 140, 483), required: true, label: "Number of occupants");
        AddField(page, "pets", new Rect(160, 467, 174, 481), kind: WidgetType.CheckBox);
        page.InsertText(new Point(180, 478), "Pets allowed", fontSize: 9);
        AddField(page, "parking", new Rect(260, 467, 274, 481), kind: WidgetType.CheckBox);
        page.InsertText(new Point(280, 478), "Parking space included:", fontSize: 9);
        AddField(page, "parking_space", new Rect(385, 465, 465, 483), label: "Space number");

        page = doc.NewPage();
        page.InsertFont("helv");
        page.InsertFont("hebo");
        Heading(page, 70, "6. Terms");
        page.InsertHtmlbox(
            new Rect(60, 80, 552, 330),
            "<p>The Tenant will pay the monthly rent on or before the first day of each month. Rent received after the " +
            "fifth day of the month incurs a late fee of 5% of the monthly rent.</p>" +
            "<p>The security deposit will be returned within 21 days after the end of the lease, less any amounts for " +
            "unpaid rent or damage beyond normal wear and tear.</p>" +
            "<p>The Tenant will keep the property clean and in good condition, and report any needed repairs to the " +
            "Landlord promptly. The Landlord may enter the property with 24 hours' notice, or without notice in an emergency.</p>" +
            "<p>Either party may end the lease at the end of the term by giving 30 days' written notice.</p>",
            css: "* {font-family: sans-serif; font-size: 9.5pt; line-height: 1.35}");
        Heading(page, 370, "7. Signatures");
        AddField(page, "tenant_signature", new Rect(60, 400, 300, 440), kind: WidgetType.Signature, label: "Tenant");
        AddField(page, "tenant_sign_date", new Rect(320, 420, 450, 440), label: "Date signed");
        AddField(page, "landlord_signature", new Rect(60, 480, 300, 520), kind: WidgetType.Signature,
            label: $"For the Landlord, {Landlord}");
        for (int i = 0; i < doc.PageCount; i++)
            doc[i].InsertText(new Point(60, 760), $"Page {i + 1} of {doc.PageCount}", fontSize: 8, fill: Footer);
        doc.Save(path, garbage: 3, deflate: 1);
    }

    static void Heading(Page page, float y, string text) =>
        page.InsertText(new Point(60, y), text, fontName: "hebo", fontSize: 11, fill: Navy);

    static void AddField(Page page, string name, Rect rect, WidgetType kind = WidgetType.Text, bool required = false, string? label = null)
    {
        if (label != null)
            page.InsertText(new Point(rect.X0, rect.Y0 - 3), label, fontSize: 7.5f, fill: LabelGrey);
        var w = new Widget
        {
            FieldType = (int)kind,
            FieldName = name,
            Rect = rect,
            FieldFlags = required ? Constants.PDF_FIELD_IS_REQUIRED : 0,
            BorderColor = Border,
            BorderWidth = 0.5f,
        };
        if (kind == WidgetType.Text)
        {
            w.TextFont = "Helv";
            w.TextFontSize = 10;
        }
        page.AddWidget(w);
    }

    static Dictionary<string, FieldInfo> ReadFields(Document doc)
    {
        var fields = new Dictionary<string, FieldInfo>();
        for (int i = 0; i < doc.PageCount; i++)
        {
            foreach (Widget w in doc[i].Widgets())
            {
                fields[w.FieldName] = new FieldInfo
                {
                    Type = w.FieldType,
                    TypeName = w.FieldTypeString,
                    Page = i,
                    Rect = new Rect(w.Rect),
                    Required = (w.FieldFlags & Constants.PDF_FIELD_IS_REQUIRED) != 0,
                    FontSize = w.TextFontSize,
                };
            }
        }
        return fields;
    }

    static object AsDate(string s)
    {
        if (!DateTime.TryParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime d))
            throw new Invalid($"'{s}' is not a date in YYYY-MM-DD form");
        return $"{d.ToString("MMMM", CultureInfo.InvariantCulture)} {d.Day}, {d.Year}";
    }

    static object AsMoney(string s)
    {
        if (!double.TryParse(s.Replace(",", "").Replace("$", ""), NumberStyles.Float, CultureInfo.InvariantCulture, out double amount))
            throw new Invalid($"'{s}' is not an amount");
        return "$" + amount.ToString("#,##0.00", CultureInfo.InvariantCulture);
    }

    static object AsEmail(string s)
    {
        if (!Regex.IsMatch(s, @"^[^@\s]+@[^@\s]+\.[^@\s]+$"))
            throw new Invalid($"'{s}' is not an email address");
        return s;
    }

    static object AsFlag(string s) =>
        s.ToLowerInvariant() is "yes" or "y" or "true" or "1";

    static object AsPresent(string s) => !string.IsNullOrEmpty(s);

    static (Dictionary<string, object> Values, List<string> Problems) ValuesFor(Dictionary<string, string> record)
    {
        var values = new Dictionary<string, object>();
        var problems = new List<string>();
        foreach (var (field, (column, fmt)) in FieldMap)
        {
            string raw = record.GetValueOrDefault(column, "");
            if (raw == "" && fmt != AsFlag && fmt != AsPresent)
            {
                values[field] = "";
                continue;
            }
            try
            {
                values[field] = fmt(raw);
            }
            catch (Invalid e)
            {
                values[field] = "";
                problems.Add($"{field}: {e.Message}");
            }
        }
        string start = record.GetValueOrDefault("start", "");
        string end = record.GetValueOrDefault("end", "");
        if (start != "" && end != "" && string.CompareOrdinal(end, start) <= 0)
            problems.Add("lease_end: the lease ends before it starts");
        return (values, problems);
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

    static void SetFieldKeys(Document doc, Widget w, int flags, float? fontSize = null)
    {
        int xref = FieldXref(doc, w);
        doc.XrefSetKey(xref, "Ff", flags.ToString(CultureInfo.InvariantCulture));
        if (fontSize is float size)
        {
            var (kind, da) = doc.XrefGetKey(xref, "DA");
            da = kind == "string"
                ? Regex.Replace(da, @"[\d.]+\s+Tf", $"{size:g} Tf")
                : $"0 0 0 rg /Helv {size:g} Tf";
            doc.XrefSetKey(xref, "DA", Utils.GetPdfStr(da));
        }
    }

    static float FitFontSize(string value, Rect rect, float size)
    {
        float available = rect.Width - 2 * Padding;
        while (size > MinFontSize && Helv.TextLength(value, size) > available)
            size -= 0.5f;
        return size;
    }

    static void FillPacket(Dictionary<string, string> record, Dictionary<string, object> values, string path)
    {
        using var doc = Document.Open(TemplatePath);
        for (int i = 0; i < doc.PageCount; i++)
        {
            foreach (Widget w in doc[i].Widgets().ToList())
            {
                if (SigningFields.Contains(w.FieldName))
                    continue;
                object value = values[w.FieldName];
                int flags = w.FieldFlags | Constants.PDF_FIELD_IS_READ_ONLY;
                if (w.FieldType == Constants.PDF_WIDGET_TYPE_CHECKBOX)
                {
                    w.FieldValue = (bool)value ? w.OnState() : "Off";
                    w.Update();
                    SetFieldKeys(doc, w, flags);
                }
                else
                {
                    string text = (string)value;
                    float size = FitFontSize(text, w.Rect, Fields[w.FieldName].FontSize);
                    SetFieldKeys(doc, w, flags, size);
                    w.TextFontSize = size;
                    w.FieldValue = text;
                    w.Update();
                }
            }
        }
        doc.SetMetadata(new Dictionary<string, string>
        {
            ["title"] = $"Residential Lease: {(string.IsNullOrEmpty(record["name"]) ? record["tenant_id"] : record["name"])}",
            ["subject"] = $"tenant {record["tenant_id"]}",
            ["creator"] = "lease packet notebook",
        });
        doc.Save(path, garbage: 3, deflate: 1);
    }

    static List<string> CheckPacket(Packet packet)
    {
        var problems = new List<string>(packet.Problems);
        Dictionary<string, object> values = packet.Values;
        using var doc = Document.Open(packet.Path);
        var seen = new HashSet<string>();
        for (int i = 0; i < doc.PageCount; i++)
        {
            Page page = doc[i];
            foreach (Widget w in page.Widgets())
            {
                string name = w.FieldName;
                seen.Add(name);
                bool readOnly = (w.FieldFlags & Constants.PDF_FIELD_IS_READ_ONLY) != 0;
                if (SigningFields.Contains(name))
                {
                    if (!string.IsNullOrEmpty(w.FieldValue) || readOnly)
                        problems.Add($"{name}: signing field is not empty and open");
                    continue;
                }
                object expected = values[name];
                if (w.FieldType == Constants.PDF_WIDGET_TYPE_CHECKBOX)
                {
                    bool isOn = w.FieldValue is not ("Off" or "" or null);
                    if (isOn != (bool)expected)
                        problems.Add($"{name}: checkbox is {w.FieldValue}, expected {((bool)expected ? "on" : "off")}");
                }
                else
                {
                    string want = (string)expected;
                    if (w.FieldValue != want)
                        problems.Add($"{name}: stored value is '{w.FieldValue}', expected '{want}'");
                    string shown = string.Join(" ", ((string)page.GetText("text", w.Rect)).Split(
                        (char[]?)null, StringSplitOptions.RemoveEmptyEntries));
                    if (want != "" && shown != want)
                        problems.Add($"{name}: does not fit the field; the signer sees '{shown}'");
                }
                if (!readOnly)
                    problems.Add($"{name}: not read-only");
                bool required = Fields[name].Required || (name == "parking_space" && (bool)values["parking"]);
                bool blank = expected is string s ? s == "" : expected is bool b && !b;
                if (required && blank)
                    problems.Add($"{name}: required field is blank");
            }
        }
        foreach (string name in Fields.Keys.Except(seen).OrderBy(n => n))
            problems.Add($"{name}: field missing from the saved packet");
        return problems;
    }

    static object SigningRequest(Packet packet, string file)
    {
        var r = packet.Record;
        return new
        {
            document = file,
            title = $"Residential Lease: {r["name"]}, {r["address"]} unit {r["unit"]}",
            signers = new object[]
            {
                new
                {
                    order = 1, role = "tenant", name = r["name"], email = r["email"],
                    fields = SignerFields("tenant_signature", "tenant_sign_date"),
                },
                new
                {
                    order = 2, role = "landlord", name = Landlord, email = "leasing@example.com",
                    fields = SignerFields("landlord_signature"),
                },
            },
        };
    }

    static object SignerFields(params string[] names) =>
        names.Select(n => new
        {
            field = n,
            page = Fields[n].Page + 1,
            rect = new[]
            {
                MathF.Round(Fields[n].Rect.X0, 1), MathF.Round(Fields[n].Rect.Y0, 1),
                MathF.Round(Fields[n].Rect.X1, 1), MathF.Round(Fields[n].Rect.Y1, 1),
            },
        }).ToArray();

    static string FormatPyDict(Dictionary<string, object?> d)
    {
        string Item(KeyValuePair<string, object?> kv)
        {
            string v = kv.Value switch
            {
                bool b => b ? "True" : "False",
                string s => $"'{s}'",
                _ => kv.Value?.ToString() ?? "None",
            };
            return $"'{kv.Key}': {v}";
        }
        return "{" + string.Join(", ", d.Select(Item)) + "}";
    }

    static void WriteCsv(string path, IEnumerable<Dictionary<string, string>> rows)
    {
        var list = rows.ToList();
        string[] headers = list[0].Keys.ToArray();
        using var writer = new StreamWriter(path, false, new UTF8Encoding(false));
        writer.WriteLine(string.Join(",", headers));
        foreach (var row in list)
            writer.WriteLine(string.Join(",", headers.Select(h => Csv(row[h]))));
    }

    static List<Dictionary<string, string>> ReadCsv(string path)
    {
        var lines = File.ReadAllLines(path);
        string[] headers = SplitCsvLine(lines[0]).ToArray();
        var rows = new List<Dictionary<string, string>>();
        foreach (string line in lines.Skip(1))
        {
            if (string.IsNullOrWhiteSpace(line))
                continue;
            string[] cells = SplitCsvLine(line).ToArray();
            var row = new Dictionary<string, string>();
            for (int i = 0; i < headers.Length; i++)
                row[headers[i]] = (i < cells.Length ? cells[i] : "").Trim();
            rows.Add(row);
        }
        return rows;
    }

    static IEnumerable<string> SplitCsvLine(string line)
    {
        var cell = new StringBuilder();
        bool quoted = false;
        for (int i = 0; i < line.Length; i++)
        {
            char c = line[i];
            if (quoted)
            {
                if (c == '"' && i + 1 < line.Length && line[i + 1] == '"')
                {
                    cell.Append('"');
                    i++;
                }
                else if (c == '"')
                    quoted = false;
                else
                    cell.Append(c);
            }
            else if (c == '"')
                quoted = true;
            else if (c == ',')
            {
                yield return cell.ToString();
                cell.Clear();
            }
            else
                cell.Append(c);
        }
        yield return cell.ToString();
    }

    static string Csv(string value)
    {
        if (value.Contains('"') || value.Contains(',') || value.Contains('\n'))
            return "\"" + value.Replace("\"", "\"\"") + "\"";
        return value;
    }

    sealed class Invalid : Exception
    {
        public Invalid(string message) : base(message) { }
    }

    sealed class FieldInfo
    {
        public int Type { get; set; }
        public string TypeName { get; set; } = "";
        public int Page { get; set; }
        public Rect Rect { get; set; } = new();
        public bool Required { get; set; }
        public float FontSize { get; set; }
    }

    sealed class Packet
    {
        public Dictionary<string, string> Record { get; set; } = new();
        public Dictionary<string, object> Values { get; set; } = new();
        public List<string> Problems { get; set; } = new();
        public string Path { get; set; } = "";
    }
}
