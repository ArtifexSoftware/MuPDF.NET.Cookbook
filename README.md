# MuPDF.NET Cookbook

Document-processing recipes for **[MuPDF.NET](https://mupdf.com/mupdf-dotnet) 4.2.0**.

This repo is **not** the API catalog. For “how do I call this method?”, use **[MuPDF.NET.Examples](https://github.com/ArtifexSoftware/MuPDF.NET.Examples)** and the [examples docs](https://mupdfnet.readthedocs.io/en/latest/examples/index.html).

Each recipe lives under `recipes/` with `notebook.ipynb` and `meta.json`, the same per-folder layout as [pymupdf/cookbook](https://github.com/pymupdf/cookbook). The card catalog at [pymupdf.io/cookbook](https://pymupdf.io/cookbook) is a separate website that renders those notebooks. It is not part of the cookbook repo.

C# extra in each folder: `Program.cs` is the program that produces the captured notebook output. Run with `dotnet`.

PyMuPDF cookbook (same stories): [pymupdf.io/cookbook](https://pymupdf.io/cookbook) · [github.com/pymupdf/cookbook](https://github.com/pymupdf/cookbook)

## Recipes

| Folder | Story | PyMuPDF |
|---|---|---|
| [`recipes/add-folding-and-inserting-marks-to-a-mail-batch`](recipes/add-folding-and-inserting-marks-to-a-mail-batch) | Combine letters in mailing order, draw OMR marks for a folding and inserting machine, and verify every mark in the saved batch | [Add Folding and Inserting Marks to a Print-and-Mail Batch](https://pymupdf.io/cookbook/add-folding-and-inserting-marks-to-a-mail-batch) |
| [`recipes/apply-approved-redactions-across-copies`](recipes/apply-approved-redactions-across-copies) | Find each approved passage in every copy by its text, flag multi-match and missing approvals, and check that each saved copy lost exactly that text | [Apply Approved Redactions Across Copies of a Document](https://pymupdf.io/cookbook/apply-approved-redactions-across-copies) |
| [`recipes/ask-pdf-with-citations`](recipes/ask-pdf-with-citations) | Answer questions from a PDF with page citations, verify each quoted passage, and highlight the evidence | [Ask a PDF and Highlight the Evidence](https://pymupdf.io/cookbook/ask-pdf-with-citations) |
| [`recipes/build-a-legal-exhibit-from-memo-citations`](recipes/build-a-legal-exhibit-from-memo-citations) | Collect cited pages from source PDFs into one exhibit, flag multi-match quotes | [Build a Legal Exhibit from the Citations in a Memo](https://pymupdf.io/cookbook/build-a-legal-exhibit-from-memo-citations) |
| [`recipes/build-an-evidence-pack-for-an-ai-answer`](recipes/build-an-evidence-pack-for-an-ai-answer) | Turn an AI answer and its located citations into one PDF a reviewer can check | [Build an Evidence Pack for an AI Answer](https://pymupdf.io/cookbook/build-an-evidence-pack-for-an-ai-answer) |
| [`recipes/catch-hallucinated-citations`](recipes/catch-hallucinated-citations) | Run every quote an AI answer cites through the source PDF, classify each citation, and write a CSV and PDF report | [Catch Hallucinated Citations](https://pymupdf.io/cookbook/catch-hallucinated-citations) |
| [`recipes/check-prior-year-figures-against-last-years-report`](recipes/check-prior-year-figures-against-last-years-report) | Match this year's comparatives to last year's published figures, highlight restatements and unexplained differences, then verify every highlight | [Check a Financial Statement's Prior-Year Figures Against Last Year's Report](https://pymupdf.io/cookbook/check-prior-year-figures-against-last-years-report) |
| [`recipes/chunk-blocks-of-text-with-bounding-boxes`](recipes/chunk-blocks-of-text-with-bounding-boxes) | Split a PDF into retrieval chunks and keep the bounding box of every chunk | [Chunked Documents with PyMuPDF](https://pymupdf.io/cookbook/chunk-blocks-of-text-with-bounding-boxes) |
| [`recipes/cite-claude-answers`](recipes/cite-claude-answers) | Locate citations with exact search then SearchForFuzzy, and export page coordinates with review status | [Cite Claude Answers](https://pymupdf.io/cookbook/cite-claude-answers) |
| [`recipes/cite-the-table-cell-not-the-page`](recipes/cite-the-table-cell-not-the-page) | Point an AI figure at the table cell, with its row and column labels | [Cite the Table Cell, Not the Page](https://pymupdf.io/cookbook/cite-the-table-cell-not-the-page) |
| [`recipes/deliver-only-the-pages-a-customer-bought`](recipes/deliver-only-the-pages-a-customer-bought) | Index a PDF collection by product code, hold orders with unknown codes, and build a delivery file with only the bought pages | [Deliver Only the Pages a Customer Bought from a PDF Collection](https://pymupdf.io/cookbook/deliver-only-the-pages-a-customer-bought) |
| [`recipes/email-to-pdf`](recipes/email-to-pdf) | Render an `.eml` to PDF with Story and DocumentWriter | [Convert an email to a PDF](https://pymupdf.io/cookbook/email-to-pdf) |
| [`recipes/font-inventory-for-document-examiners`](recipes/font-inventory-for-document-examiners) | List fonts per page and flag replacements, unused, and unembedded fonts | [Build a Page-by-Page Font Inventory](https://pymupdf.io/cookbook/font-inventory-for-document-examiners) |
| [`recipes/form-fields`](recipes/form-fields) | Export fields to CSV, import new values, repair field-widgets and flat radio groups | [Editing Form Fields in a PDF](https://pymupdf.io/cookbook/form-fields) |
| [`recipes/fuzzy-number-matching-with-the-grounding-skill`](recipes/fuzzy-number-matching-with-the-grounding-skill) | Match numbers in AI quotes against their word equivalents in a PDF | [Fuzzy Number Matching with the PyMuPDF Grounding Skill](https://pymupdf.io/cookbook/fuzzy-number-matching-with-the-grounding-skill) |
| [`recipes/keep-page-coordinates-with-your-rag-chunks`](recipes/keep-page-coordinates-with-your-rag-chunks) | Keep page number and bbox with every RAG chunk so a hit can be shown on the PDF | [Keep Page Coordinates with Your RAG Chunks](https://pymupdf.io/cookbook/keep-page-coordinates-with-your-rag-chunks) |
| [`recipes/know-which-evidence-came-from-ocr`](recipes/know-which-evidence-came-from-ocr) | Tell born-digital text from an OCR layer, and flag OCR evidence for review | [Know Which Evidence Came from OCR](https://pymupdf.io/cookbook/know-which-evidence-came-from-ocr) |
| [`recipes/make-certificates-from-a-roster`](recipes/make-certificates-from-a-roster) | Measure each name, shrink the font until it fits, flag overflow and missing glyphs | [Make Certificates from a Roster](https://pymupdf.io/cookbook/make-certificates-from-a-roster) |
| [`recipes/match-form-fields-to-database-columns`](recipes/match-form-fields-to-database-columns) | List a form's internal field names, propose a database column for each, and check what a filled field actually saves | [Match Unfamiliar PDF Form Fields to Database Columns](https://pymupdf.io/cookbook/match-form-fields-to-database-columns) |
| [`recipes/measurement-report-summary`](recipes/measurement-report-summary) | Read every table, append a summary page of min/max/mean and out-of-spec rows | [Turning a PDF Measurement Report into a Reviewable Summary](https://pymupdf.io/cookbook/measurement-report-summary) |
| [`recipes/pair-newspaper-pages-for-a-print-proof`](recipes/pair-newspaper-pages-for-a-print-proof) | Arrange page PDFs into printer's pairs, and flag missing partners and pages at the wrong size | [Pair Newspaper Pages for a Print Proof](https://pymupdf.io/cookbook/pair-newspaper-pages-for-a-print-proof) |
| [`recipes/pdf-to-markdown-rag`](recipes/pdf-to-markdown-rag) | Convert a PDF to Markdown and token-sized chunks for embedding | [Convert a PDF to Markdown for RAG](https://pymupdf.io/cookbook/pdf-to-markdown-rag) |
| [`recipes/prepare-a-lease-packet-for-electronic-signature`](recipes/prepare-a-lease-packet-for-electronic-signature) | Fill a lease form from tenant records, reopen each saved PDF, and flag missing required fields and cut-off values before signing | [Prepare a Lease Packet for Electronic Signature](https://pymupdf.io/cookbook/prepare-a-lease-packet-for-electronic-signature) |
| [`recipes/put-a-client-logo-on-a-filled-report`](recipes/put-a-client-logo-on-a-filled-report) | Replace a logo placeholder on page two of each filled report with the client's logo, fitted without stretching, then check fields and other pages | [Put a Different Client Logo on Page Two of a Filled Report](https://pymupdf.io/cookbook/put-a-client-logo-on-a-filled-report) |
| [`recipes/put-translated-paragraphs-back-in-place`](recipes/put-translated-paragraphs-back-in-place) | Write translations back into each paragraph's box and list overflows | [Put Translated Paragraphs Back in Their Original Positions](https://pymupdf.io/cookbook/put-translated-paragraphs-back-in-place) |
| [`recipes/reuse-a-field-mapping-after-a-template-changes`](recipes/reuse-a-field-mapping-after-a-template-changes) | Move a coordinate mapping with the labels when a template is revised | [Reuse a Field Mapping After a PDF Template Changes](https://pymupdf.io/cookbook/reuse-a-field-mapping-after-a-template-changes) |
| [`recipes/split-a-contract-to-fit-an-upload-limit`](recipes/split-a-contract-to-fit-an-upload-limit) | Split a PDF into parts whose saved size fits an upload limit, keep a page map | [Split a Contract to Fit an OCR Service's Upload Limit](https://pymupdf.io/cookbook/split-a-contract-to-fit-an-upload-limit) |
| [`recipes/split-an-invoice-batch-by-billing-customer`](recipes/split-an-invoice-batch-by-billing-customer) | Split one PDF of invoices into a file per billing customer, keep multipage invoices together, and list missing store numbers | [Split an Invoice Batch by Billing Customer and Catch Missing Store Numbers](https://pymupdf.io/cookbook/split-an-invoice-batch-by-billing-customer) |
| [`recipes/supplier-invoice-email-to-shopify-draft-order`](recipes/supplier-invoice-email-to-shopify-draft-order) | Pull the PDF from the email, clip SHIP TO, map the table to Shopify draft-order JSON | [Turn an Emailed Supplier Invoice into a Shopify Draft-Order Payload](https://pymupdf.io/cookbook/supplier-invoice-email-to-shopify-draft-order) |
| [`recipes/verify-ai-extracted-values-against-the-pdf`](recipes/verify-ai-extracted-values-against-the-pdf) | Check each value an LLM extracted against the PDF, next to its label | [Verify AI-Extracted Values Against the PDF](https://pymupdf.io/cookbook/verify-ai-extracted-values-against-the-pdf) |

## Clone and run

```powershell
git clone https://github.com/ArtifexSoftware/MuPDF.NET.Cookbook.git
cd MuPDF.NET.Cookbook
dotnet restore
dotnet run --project recipes/form-fields
```

Package version is pinned in [`Versions.props`](Versions.props). [`NuGet.Config`](NuGet.Config) restores from repo-local `LocalNuget/`, then nuget.org.

## Prerequisites

- .NET 8 SDK (Windows, Linux, or macOS)
- [MuPDF.NET](https://www.nuget.org/packages/MuPDF.NET) **4.2.0** from nuget.org

## Layout of this repo

| Path | Role |
|------|------|
| `recipes/` | One story per folder: `notebook.ipynb`, `meta.json`, `Program.cs` |
| `Common/` | Sample PDF writer and output paths |
| `Output/` | Generated files (gitignored) |
| `LICENSE.md` | Artifex Community License |

## License

[Artifex Community License](LICENSE.md). Commercial use needs a commercial license from [Artifex](https://artifex.com/contact).
