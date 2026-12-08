# MuPDF.NET Cookbook

Grounding and document-processing recipes for **[MuPDF.NET](https://mupdf.com/mupdf-dotnet) 4.2.0**.

This repo is **not** the API catalog. For “how do I call this method?”, use **[MuPDF.NET.Examples](https://github.com/ArtifexSoftware/MuPDF.NET.Examples)** and the [examples docs](https://mupdfnet.readthedocs.io/en/latest/examples/index.html).

Each recipe lives under `recipes/` with `notebook.ipynb` and `meta.json`, the same per-folder layout as [pymupdf/cookbook](https://github.com/pymupdf/cookbook). The card catalog at [pymupdf.io/cookbook](https://pymupdf.io/cookbook) is a separate website that renders those notebooks. It is not part of the cookbook repo.

C# extra in each folder: `Program.cs` is the program that produces the captured notebook output. Run with `dotnet`.

PyMuPDF cookbook (same stories): [pymupdf.io/cookbook](https://pymupdf.io/cookbook) · [github.com/pymupdf/cookbook](https://github.com/pymupdf/cookbook)

## Recipes

| Folder | Story | PyMuPDF |
|---|---|---|
| [`recipes/form-fields`](recipes/form-fields) | Export fields to CSV, import new values, repair field-widgets and flat radio groups | [Editing Form Fields in a PDF](https://pymupdf.io/cookbook/form-fields) |
| [`recipes/make-certificates-from-a-roster`](recipes/make-certificates-from-a-roster) | Measure each name, shrink the font until it fits, flag overflow and missing glyphs | [Make Certificates from a Roster](https://pymupdf.io/cookbook/make-certificates-from-a-roster) |
| [`recipes/supplier-invoice-email-to-shopify-draft-order`](recipes/supplier-invoice-email-to-shopify-draft-order) | Pull the PDF from the email, clip SHIP TO, map the table to Shopify draft-order JSON | [Turn an Emailed Supplier Invoice into a Shopify Draft-Order Payload](https://pymupdf.io/cookbook/supplier-invoice-email-to-shopify-draft-order) |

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
