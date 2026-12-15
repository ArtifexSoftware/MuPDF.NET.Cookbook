using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using MuPDF.NET;
using MuPDF.NET.Cookbook.Common;

namespace MuPDF.NET.Cookbook.EmailToPdf;

internal static class Program
{
    const string Recipe = "email-to-pdf";
    static readonly Rect PageRect = Utils.PaperRect("A4");
    const float Margin = 50;

    const string BaseCss = """
        body   { font-family: sans-serif; font-size: 10pt; }
        table.hdr { width: 100%; border-collapse: collapse; margin-bottom: 12pt; }
        table.hdr td { padding: 2pt 4pt; vertical-align: top; }
        table.hdr td.k { font-weight: bold; width: 60pt; color: #555; }
        hr.sep { margin: 6pt 0 12pt 0; }
        pre    { font-family: monospace; font-size: 9pt; white-space: pre-wrap; }
        img    { max-width: 100%; }
        """;

    static void Main()
    {
        Console.OutputEncoding = new UTF8Encoding(false);
        string outDir = RecipePaths.OutputDir(Recipe);
        string cwd = Directory.GetCurrentDirectory();
        Directory.SetCurrentDirectory(outDir);
        try
        {
            WriteSampleEml("test.eml");
            EmlToPdf("test.eml", "test.pdf");
            Console.WriteLine("wrote test.pdf");

            using var doc = Document.Open("test.pdf");
            Console.WriteLine($"test.pdf: {doc.PageCount} page(s), {new System.IO.FileInfo("test.pdf").Length:N0} bytes");
            Console.WriteLine($"title: {doc.Metadata.GetValueOrDefault("title")}");
            Console.WriteLine($"author: {doc.Metadata.GetValueOrDefault("author")}");
            List<string> attached = doc.GetEmbeddedFileNames();
            Console.WriteLine("embedded: " + (attached.Count == 0 ? "(none)" : string.Join(", ", attached)));

            using Page page = doc[0];
            using Pixmap pix = page.GetPixmap(dpi: 72);
            pix.Save("email_preview.png");
        }
        finally
        {
            Directory.SetCurrentDirectory(cwd);
        }

        File.Copy(
            RecipePaths.OutputFile(Recipe, "email_preview.png"),
            RecipePaths.RecipeFile(Recipe, "email_preview.png"),
            true);
        Console.WriteLine($"Saved: {RecipePaths.OutputFile(Recipe, "test.pdf")}");
        Console.WriteLine($"Saved: {RecipePaths.OutputFile(Recipe, "test.eml")}");
        Console.WriteLine($"Saved: {RecipePaths.OutputFile(Recipe, "email_preview.png")}");
    }

    static void WriteSampleEml(string path)
    {
        var msg = new StringBuilder();
        msg.Append("From: Dana Hart <dana.hart@halden.example>\r\n");
        msg.Append("To: Order Desk <orders@northwind.example>\r\n");
        msg.Append("Cc: accounts@halden.example\r\n");
        msg.Append("Date: Sat, 14 Mar 2026 09:14:00 +0000\r\n");
        msg.Append("Subject: Purchase Order 4471\r\n");
        msg.Append("MIME-Version: 1.0\r\n");
        msg.Append("Content-Type: multipart/mixed; boundary=\"===============mupdfnet==\"\r\n");
        msg.Append("\r\n");
        msg.Append("--===============mupdfnet==\r\n");
        msg.Append("Content-Type: text/html; charset=\"utf-8\"\r\n");
        msg.Append("Content-Transfer-Encoding: 7bit\r\n");
        msg.Append("\r\n");
        msg.Append("<html><body>\r\n");
        msg.Append("<p>Hello,</p>\r\n");
        msg.Append("<p>Purchase Order 4471 was issued on 15 January 2026. The forty-five day\r\n");
        msg.Append("delivery period ended on 1 March 2026, and the shipment has not arrived.</p>\r\n");
        msg.Append("<p>Please refund the prepayment of $84,000 within ten business days.</p>\r\n");
        msg.Append("<p>Regards,<br/>Dana Hart<br/>Procurement, Halden Robotics</p>\r\n");
        msg.Append("</body></html>\r\n");
        msg.Append("--===============mupdfnet==\r\n");
        msg.Append("Content-Type: text/plain; charset=\"utf-8\"\r\n");
        msg.Append("Content-Disposition: attachment; filename=\"po-4471-notes.txt\"\r\n");
        msg.Append("Content-Transfer-Encoding: 7bit\r\n");
        msg.Append("\r\n");
        msg.Append("PO 4471 cancellation notes.\r\nRefund $84,000 within ten business days.\r\n");
        msg.Append("--===============mupdfnet==--\r\n");
        File.WriteAllBytes(path, Encoding.ASCII.GetBytes(msg.ToString()));
    }

    static Dictionary<string, string> ParseHeaders(string block)
    {
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string? current = null;
        foreach (string line in block.Split('\n'))
        {
            if (line.Length > 0 && (line[0] == ' ' || line[0] == '\t') && current != null)
            {
                headers[current] += " " + line.Trim();
                continue;
            }
            int colon = line.IndexOf(':');
            if (colon <= 0)
                continue;
            current = line[..colon].Trim();
            headers[current] = line[(colon + 1)..].Trim();
        }
        return headers;
    }

    static string? HeaderParam(string header, string name)
    {
        Match m = Regex.Match(header, $@"(?:^|;\s*){Regex.Escape(name)}\s*=\s*""?([^"";]+)""?", RegexOptions.IgnoreCase);
        return m.Success ? m.Groups[1].Value.Trim() : null;
    }

    static MimeMessage ParseEml(byte[] eml)
    {
        string raw = Encoding.ASCII.GetString(eml).Replace("\r\n", "\n");
        int split = raw.IndexOf("\n\n", StringComparison.Ordinal);
        if (split < 0)
            throw new InvalidOperationException("the email has no header block");
        var msg = new MimeMessage { Headers = ParseHeaders(raw[..split]) };
        string contentType = msg.Headers.GetValueOrDefault("Content-Type") ?? "";
        string? boundary = HeaderParam(contentType, "boundary");
        string body = raw[(split + 2)..];
        if (boundary == null)
        {
            msg.Parts.Add(new MimePart { Headers = msg.Headers, Payload = body.TrimEnd() });
            return msg;
        }
        foreach (string chunk in body.Split($"--{boundary}", StringSplitOptions.None))
        {
            string part = chunk.Trim('\n');
            if (part.Length == 0 || part == "--" || part.StartsWith("--", StringComparison.Ordinal))
                continue;
            int partSplit = part.IndexOf("\n\n", StringComparison.Ordinal);
            if (partSplit < 0)
                continue;
            msg.Parts.Add(new MimePart
            {
                Headers = ParseHeaders(part[..partSplit]),
                Payload = part[(partSplit + 2)..].TrimEnd(),
            });
        }
        return msg;
    }

    static string HeaderHtml(MimeMessage msg)
    {
        var rows = new StringBuilder();
        foreach (string key in new[] { "From", "To", "Cc", "Date", "Subject" })
        {
            if (!msg.Headers.TryGetValue(key, out string? val) || string.IsNullOrEmpty(val))
                continue;
            rows.Append("<tr><td class=\"k\">").Append(WebUtility.HtmlEncode(key)).Append(":</td><td>")
                .Append(WebUtility.HtmlEncode(val)).Append("</td></tr>");
        }
        List<string> attachments = msg.Attachments().Select(p => p.FileName!).ToList();
        if (attachments.Count > 0)
        {
            rows.Append("<tr><td class=\"k\">Attached:</td><td>")
                .Append(WebUtility.HtmlEncode(string.Join(", ", attachments)))
                .Append("</td></tr>");
        }
        return $"<table class=\"hdr\">{rows}</table><hr class=\"sep\"/>";
    }

    static Dictionary<string, string> InlineImages(MimeMessage msg)
    {
        var images = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (MimePart part in msg.Parts)
        {
            string cid = part.Headers.GetValueOrDefault("Content-ID") ?? "";
            string type = part.Headers.GetValueOrDefault("Content-Type") ?? "";
            if (cid.Length == 0 || !type.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
                continue;
            byte[] data = part.DecodedBytes();
            string b64 = Convert.ToBase64String(data);
            string mime = type.Split(';')[0].Trim();
            images[cid.Trim('<', '>')] = $"data:{mime};base64,{b64}";
        }
        return images;
    }

    static string CleanHtml(string body, Dictionary<string, string> images)
    {
        Match m = Regex.Match(body, @"<body[^>]*>(.*)</body>", RegexOptions.Singleline | RegexOptions.IgnoreCase);
        if (m.Success)
            body = m.Groups[1].Value;
        body = Regex.Replace(body, @"<meta\b[^>]*>", "", RegexOptions.Singleline | RegexOptions.IgnoreCase);
        body = Regex.Replace(body, @"<script\b.*?</script>", "", RegexOptions.Singleline | RegexOptions.IgnoreCase);
        body = Regex.Replace(
            body,
            @"src=([""'])cid:([^""']+)\1",
            mm => $"src=\"{images.GetValueOrDefault(mm.Groups[2].Value) ?? ""}\"",
            RegexOptions.IgnoreCase);
        body = Regex.Replace(body, @"<img\b[^>]*src=[""']https?://[^>]*>", "", RegexOptions.IgnoreCase);
        return body;
    }

    static string BodyHtml(MimeMessage msg)
    {
        MimePart? html = msg.Parts.FirstOrDefault(p => (p.Headers.GetValueOrDefault("Content-Type") ?? "")
            .StartsWith("text/html", StringComparison.OrdinalIgnoreCase));
        MimePart? plain = msg.Parts.FirstOrDefault(p => (p.Headers.GetValueOrDefault("Content-Type") ?? "")
            .StartsWith("text/plain", StringComparison.OrdinalIgnoreCase) && p.FileName == null);
        if (html != null)
            return CleanHtml(html.Payload, InlineImages(msg));
        if (plain != null)
            return $"<pre>{WebUtility.HtmlEncode(plain.Payload)}</pre>";
        return "<p><i>(no message body)</i></p>";
    }

    static byte[]? WriteStory(string pageHtml, bool flattenTables = false)
    {
        if (flattenTables)
        {
            pageHtml = Regex.Replace(
                pageHtml,
                @"<(/?)(?:table|tr|td|th)\b[^>]*>",
                m => m.Groups[1].Value.Length > 0 ? "</div>" : "<div>",
                RegexOptions.IgnoreCase);
        }

        using var buf = new MemoryStream();
        using (var story = new Story(html: pageHtml, userCss: BaseCss))
        using (var writer = new DocumentWriter(buf))
        {
            var where = PageRect + new Rect(Margin, Margin, -Margin, -Margin);
            bool more = true;
            while (more)
            {
                var positions = new List<StoryElementPositionInfo>();
                (more, _) = story.Place(where);
                story.ElementPositions(p => positions.Add(p));
                if (more && positions.Count == 0)
                    return null;
                DeviceWrapper device = writer.BeginPage(PageRect);
                story.Draw(device);
                writer.EndPage();
            }
        }
        return buf.ToArray();
    }

    static void EmlToPdf(string emlPath, string pdfPath)
    {
        MimeMessage msg = ParseEml(File.ReadAllBytes(emlPath));
        string pageHtml = $"<html><body>{HeaderHtml(msg)}{BodyHtml(msg)}</body></html>";
        byte[]? pdf = WriteStory(pageHtml) ?? WriteStory(pageHtml, flattenTables: true);
        if (pdf == null || pdf.Length == 0)
            throw new InvalidOperationException("Unable to paginate email body");

        using var written = Document.Open(pdf, fileType: "pdf");
        using var doc = new Document();
        doc.InsertPdf(written);
        doc.SetMetadata(new Dictionary<string, string>
        {
            ["title"] = msg.Headers.GetValueOrDefault("Subject") ?? "",
            ["author"] = msg.Headers.GetValueOrDefault("From") ?? "",
        });
        foreach (MimePart part in msg.Attachments())
        {
            string name = part.FileName ?? "attachment";
            doc.AddEmbeddedFile(name, part.DecodedBytes(), filename: name);
        }
        doc.Save(pdfPath, garbage: 3, deflate: 1);
    }

    sealed class MimeMessage
    {
        public Dictionary<string, string> Headers { get; init; } = new(StringComparer.OrdinalIgnoreCase);
        public List<MimePart> Parts { get; } = new();

        public IEnumerable<MimePart> Attachments() =>
            Parts.Where(p => p.FileName != null);
    }

    sealed class MimePart
    {
        public Dictionary<string, string> Headers { get; init; } = new(StringComparer.OrdinalIgnoreCase);
        public string Payload { get; init; } = "";

        public string? FileName
        {
            get
            {
                string disposition = Headers.GetValueOrDefault("Content-Disposition") ?? "";
                string type = Headers.GetValueOrDefault("Content-Type") ?? "";
                return HeaderParam(disposition, "filename") ?? HeaderParam(type, "name");
            }
        }

        public byte[] DecodedBytes()
        {
            string encoding = Headers.GetValueOrDefault("Content-Transfer-Encoding") ?? "";
            return encoding.Equals("base64", StringComparison.OrdinalIgnoreCase)
                ? Convert.FromBase64String(Regex.Replace(Payload, @"\s+", ""))
                : Encoding.Latin1.GetBytes(Payload);
        }
    }
}
