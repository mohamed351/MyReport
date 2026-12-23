# MyReport Render Server

Draws the documents of **data QR codes**. A phone scans the code on a printed invoice or bill of lading, which is a
link like `https://render.example.com/r/Invoice#<data>`. This server checks the data's signature, draws the report
layout `Reports/Invoice.report.json` with the data from the code, and offers Print and Download PDF.
It has no database: everything the document shows travels in the code.

## Run it

```
dotnet run --project server/MyReport.RenderServer        # http://localhost:5299/r
```

The PDF button uses Edge, Chrome or Chromium on the server (already on Windows; on Linux install `chromium`).

## Settings (`appsettings.json`, section `RenderServer`)

| Setting | Default | |
|---|---|---|
| `Keys` | none | Signing keys by id, the same as the apps that print the codes. **Put them in user secrets, environment variables (`RenderServer__Keys__k1`) or a key vault.** |
| `RequireSignature` | `true` | Refuse unsigned links. Turn off only for tests. |
| `ReportsPath` | `Reports` | The layouts. Their data sources are ignored: the data comes from the code. |
| `BasePath` | `/r` | Where the pages are served. |
| `EnablePdf` | `true` | The Download PDF button. |
| `MaxDataLength` | 8000 | The longest data accepted, in characters. |
| `Title` | `Render server` | The name at the top of the page. |
| `PdfBrowserPath` | found | Edge / Chrome / Chromium for PDFs. |

`appsettings.Development.json` holds a **test key** (`dev`) shared with `samples/MyReport.Mvc.Sample`, so the sample's
invoice (`/myreport/view/Invoice.report.json`) prints a code that opens here. Never use that key in production.

## The apps that print the codes

- Report server (MyReport.AspNetCore): `RenderServerUrl`, `RenderServerKeyId`, `RenderServerKey` in `AddMyReport`.
- Desktop designer: Report › Render server (data QR codes).
- In the report: the QR code's Content `data`, Report `Invoice`.

See [docs/integration.md, section 15](../../docs/integration.md#15-qr-code-scan-it-get-the-pdf).
