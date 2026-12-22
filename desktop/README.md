# MyReport Designer for Windows

A desktop report designer and engine in C# (.NET 8, WinForms), in the style of Crystal Reports and Stimulsoft.
Reports are saved as **JSON in the same format as the MyReport web designer**: a report made here opens on the
web and the other way round. The web projects are not changed.

```
desktop/
  MyReport.Desktop.sln
  MyReport.Core/        engine library (no UI): model, JSON, formulas, layout, data sources
  MyReport.Designer/    the WinForms app: designer, preview, print, export
```

## Build and run

```
dotnet build desktop/MyReport.Desktop.sln
dotnet run --project desktop/MyReport.Designer            # or: MyReportDesigner.exe report.json
```

Or open `MyReport.Desktop.sln` in Visual Studio 2022 and press F5. **File › Open the sample report** opens the
web's "Sales Orders" sample.

## Designing

- **Bands**: Report Header, Page Header, Group Header/Footer (one pair per group), Detail, Page Footer,
  Report Footer. Drag a band's bottom edge to resize it. Show or hide bands with **Insert › Band**.
- **Elements**: label, field/formula, line, box, image, table, chart (bar, horizontal bar, line, area, pie,
  doughnut), barcode (Code 128, EAN-13), QR code, cross table. Pick a tool, then click or drag on a band.
- **Fields**: drag a field from the left panel onto a band. A field dropped in Detail also gets its column
  title in the Page Header. Double-click a field to add it to the selected text. **Totals** has ready-made `sum()`s.
- **Editing**: move with the mouse or the arrow keys (Shift = grid step, Ctrl = resize); use the handles to
  resize; Ctrl/Shift+click or drag a rectangle to select several elements; copy, paste, duplicate, undo and
  redo; align elements from the right-click menu.
- **Properties** (right panel) show only what the selected element uses. Formulas open in an editor with
  the fields, parameters and functions, and check for errors as you type.
- **Report › Groups**, **Report › Parameters**; sorting, filter, row rules, watermark, background and page size
  are in the report's properties (click an empty area).
- **Row rules** (report properties › Data › Row rules): when a row matches a condition such as
  `Status == "Cancelled"` or `Salary == 0`, the first matching rule decides what happens. They apply to Detail rows
  and to table rows, in the desktop, the web viewer and server exports alike (`rowRules` in the JSON):
  - **style** colours the row: text colour, background of the whole row (with rounded corners if you like), bold,
    italic, and any font and size (the row grows to fit a bigger font). A field's own conditional formatting still wins.
    The font must be installed where the report is shown (or loaded by the web page); a list such as
    `Cairo, Tahoma` falls back to the next one.
  - **hide** doesn't print the row, but it still counts in `sum()`, `count()` and the groups.
  - **remove** drops the row from the data, like the filter, so the totals and the CSV/Excel exports leave it out.
- **Borders** (the border button on the format bar): all sides, none, or just top, bottom, left or right
  (or pairs); thickness, solid/dashed/dotted, color and rounded corners. Works on boxes and text/fields.
  Saved as `borderSides` and `radius` in the style; the web designer ignores them and draws a full, square border.
  Full example: **File › Open the borders example**, or open `samples/borders-example.json`.
- **Deleting a group or band**: click its caption on the canvas, then press Delete or right-click › Delete
  group. A group's header and footer bands, and everything on them, are removed together; Ctrl+Z brings them back.
- **Table columns** (Ctrl+T, the **Columns** button, the Table tool on Detail, or right-click a band › Insert
  table columns): tick the fields, set their titles, widths, formats and totals. The titles go in the
  Page Header (repeated on every page) or another band you choose, the fields in Detail, and the totals in a
  footer, all lined up in the same columns.
- **Dark mode** (**View › Theme**): Light, Dark, or Use Windows setting (the default: it follows Windows'
  app mode, also when that changes while the designer is open). Switching takes effect at once and keeps the
  open report, unsaved changes and undo. The report page stays white in both: it is the paper. The choice is
  saved in `%AppData%\MyReport\designer.json`.

## Pictures (the picture editor)

Every picture (image elements, the watermark, the page background) opens in the picture editor: double-click an
image element, or press **…** next to a picture in the properties.

- **Size**: width and height in pixels (proportions kept), or 25 / 50 / 75 / 200 %. A smaller picture makes a
  smaller report file.
- **Turn**: rotate left or right, flip horizontally or vertically.
- **Remove background**: the background color starts as the corners' color; **Pick from picture** and click to
  choose another. **Tolerance** sets how close a color must be to go, **Soft edge** fades the border smoothly.
  *Only the area touching the edges* keeps the same color inside the picture (white text in a logo);
  *Every pixel of that color* removes it everywhere.
- **Trim edges** cuts off the transparent border. **Undo** (Ctrl+Z) and **Back to the original**.

An edited picture is stored in the report: PNG when it has transparent parts, otherwise JPEG if it came from a JPEG.

An image element can also show a picture from the data: `{Photo}` for a `varbinary` / `image` / `bytea` column, or a field
or parameter holding base64 text, hex (`0x89504E47…`) or a URL. **Rotation** (properties) turns it by 0, 45, 90, 180 or
270 degrees.

## Pre-printed forms (cheques, bills of lading)

**Report › Background / pre-printed form…**: choose a scan of the blank form and pick **Pre-printed paper**. The
scan shows behind the bands in the designer and in the preview, so the fields can be placed on its boxes, but it
is **not printed or exported**: only the fields go onto the paper in the printer. The **Form** button in the preview
hides it to show exactly what prints. Set the paper size in mm (A4, A5 or Cheque presets) and, if needed, **No
margins**. The scan is placed from the top margin in band order, so a one-band form lines up exactly.

**Rotate** turns the picture clockwise (⟲ / ⟳ by 90°, or 0, 45, 90, 180, 270 or any angle): 90 / 270 put a landscape scan or
letterhead on a portrait page. **Or from data** takes the picture from a parameter or a root field (`{@Logo}`): a URL or
base64 passed when the report runs. In JSON: `background.rotation`.

Also there: **opacity** (to see fields over a dark scan) and **layer**: *in front of the report* draws the picture
over the content, for a frame or a stamp. In JSON: `background.print` (false = not printed), `opacity`, `layer`
and `showInDesigner`. The web designer ignores these and prints the background.

Formulas are the web engine's: `{sum(Amount)}`, `{iif(Amount > 100, "High", "Low")}`, `@Country`,
`Page {PageNumber} of {TotalPages}`, `sum(Amount, report)` … (Help › Formula reference).

## AI assistant (AI › AI assistant, Ctrl+Shift+A)

Describe a change in the right-hand panel ("group by country with subtotals", "make it look like an
invoice", "add a bar chart of Amount") and the assistant rewrites the design in the designer. Each answer is
one undo step, and the panel has an **Undo** link. Formulas in the answer are checked, and a broken answer is
sent back once for a fix.

Choose the service in **AI › AI settings**:

- **Claude (Anthropic)**: sign in once with `ant auth login` (the Anthropic CLI) or set `ANTHROPIC_API_KEY`,
  and leave the key box empty. Or paste an API key from platform.claude.com. The default model is
  `claude-opus-5-5`; **Effort** (low … max) trades speed for care. Refusals fall back to another model on
  the server, and the long instructions are cached so later requests cost less.
- **OpenRouter**: paste a key from openrouter.ai/keys, press **Load list** and pick any model
  (for example `anthropic/claude-opus-5-5`).

Press **Test** to check the key and model. What is sent: the report design, the field names and, if
ticked, 3 sample rows. The data source, connection and password are never sent. Keys are stored in
`%AppData%\MyReport\ai.json`, encrypted for your Windows user.

## Data sources (Report › Data source)

| Type | What you enter |
|---|---|
| **Microsoft SQL Server** | server, port, Windows or SQL login (user name and password), database |
| **PostgreSQL** | host, port, user name, password, database |
| **JSON** | a file path (relative to the report file) or URL, an array path, headers; or pasted JSON |
| **OData** | service URL, entity set (read from the service), `$select`/`$filter`/`$orderby`/`$expand`/`$top` |
| **Web SQL endpoint** | the web designer's named-query endpoint (`docs/sql-endpoint.md`) |

For SQL Server and PostgreSQL: **Test connection**, choose the database, then **tick the tables and
columns**. A second table is joined through its foreign key. You can add Where, Order by and Top, or tick
**Write the SQL myself**. **Preview data** shows the first rows.

**Stored procedures** (the **Stored procedures…** button; **Functions…** for PostgreSQL) list the database's
procedures and table functions with their parameters and source:

- **New procedure** starts from the report's current query, with one parameter per `@Name` it uses. Rename it,
  change it and press **Save to database**: the script runs as `CREATE OR ALTER` (SQL Server 2016 SP1 and later)
  or `CREATE OR REPLACE` (PostgreSQL), in a transaction, after you confirm. `GO` separates SQL Server batches.
  The login must be allowed to create procedures, unlike the read-only login suggested for reports.
- Pick an existing one to see and change its source (when the server shows it).
- **Use in report** makes the query run it (`EXEC [dbo].[Proc] @From = @From`, or `SELECT * FROM fn(@From::date)`
  on PostgreSQL) and adds the report parameters it needs. On PostgreSQL write a `FUNCTION … RETURNS TABLE`;
  procedures there return no rows.

**Calling it as a stored procedure**: after *Use in report* the report is saved with `commandType: "storedProcedure"` and
the procedure name (the `EXEC` text stays in the SQL box). On a report server (MyReport.AspNetCore) the server reads the
procedure's parameters and passes the report parameters of the same name; parameters the report doesn't have keep their
defaults. Edit the SQL by hand to go back to plain SQL. Add `"connectionName": "Northwind"` to the data source so a server
uses its own connection string instead of the one saved here (see `docs/integration.md`).

Report parameters are written as `@Name` in the SQL (`WHERE Country = @Country`) and sent as real
command parameters, never pasted into the SQL text.

**The password** is not saved in the report unless you tick *Save password*. It is then encrypted with
Windows DPAPI, so only the same Windows user can read it. Without it, the designer asks for the password
when the report runs. Use a login that can only read.

## Preview, print, export

**Preview (F5)** asks for the parameter values and shows the pages, with zoom and a group tree.
**Print** uses the report's own page size. **Export PDF** writes each page as a 200 dpi image, so the
PDF looks exactly like the preview, including Arabic text and receipt rolls. For a PDF with selectable
text, print to *Microsoft Print to PDF*. **Export PNG** saves one image per page.

## Compatibility with the web designer

- Same JSON shape and names. Properties this app does not know are kept when you save.
- The same formulas, the same layout rules (fields grow, tables split across pages with a repeated
  header, keep-with-detail for group headers, receipt mode), and the same line height (1.2).
- `sqlserver` and `postgres` sources run only in this app: the web designer has no direct database
  connection. To run such a report on the web, change its source to the web SQL endpoint.
