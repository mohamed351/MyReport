// Report definition model. This JSON shape is the contract between the
// designer and any renderer (the browser preview here, or a server engine later).

export type BandType =
  | 'reportHeader'
  | 'pageHeader'
  | 'groupHeader'
  | 'detail'
  | 'groupFooter'
  | 'pageFooter'
  | 'reportFooter';

export type ElementKind = 'text' | 'field' | 'line' | 'rect' | 'image' | 'table' | 'chart' | 'barcode' | 'qrcode' | 'crosstab' | 'map';
export type HAlign = 'left' | 'center' | 'right';
export type VAlign = 'top' | 'middle' | 'bottom';

export interface ElementStyle {
  fontFamily: string;
  fontSize: number;
  bold: boolean;
  italic: boolean;
  underline: boolean;
  color: string;
  background: string; // css color or 'transparent'
  align: HAlign;
  vAlign: VAlign;
  borderWidth: number;
  borderColor: string;
  padding: number;
  /** Rounded corners in px (text, fields and rectangles); 0 or empty = square. Also set by the desktop designer. */
  radius?: number;
  /** See-through 0–1 (empty = solid): what lies behind the element shows. Colors may also carry alpha (#rrggbbaa). */
  opacity?: number;
}

export type FormatKind = 'none' | 'number' | 'currency' | 'percent' | 'date' | 'datetime' | 'time';

export interface FormatSpec {
  kind: FormatKind;
  decimals: number;
  currency: string;
}

export interface ReportElement {
  id: string;
  kind: ElementKind;
  x: number;
  y: number;
  w: number;
  h: number;
  /** Template text. `{Field}`, `{sum(Amount)}`, `{PageNumber}`… For images: the URL (may contain {Field}). */
  text: string;
  format: FormatSpec;
  style: ElementStyle;
  /** Text/field grows taller to fit its content (pushing elements below down). Default true. */
  canGrow?: boolean;
  /** Only for kind 'table'. */
  table?: TableSpec;
  /** Only for kind 'chart'. */
  chart?: ChartSpec;
  /** Only for kind 'barcode' (the value is the `text` template). */
  barcode?: BarcodeSpec;
  /** Only for kind 'qrcode' (the value is the `text` template). */
  qr?: QrSpec;
  /** Only for kind 'crosstab'. */
  crosstab?: CrossTabSpec;
  /** Only for kind 'map'. */
  map?: MapSpec;
  /** Expression; the element is hidden when it evaluates to false, e.g. "Amount > 100". */
  visibleWhen?: string;
  /** Extra options for labels and fields. */
  fieldOptions?: FieldOptions;
  /** Lines and rectangles: stroke style. */
  dash?: 'solid' | 'dashed' | 'dotted';
  /** Images: how the picture fits its box. */
  imageFit?: 'contain' | 'cover' | 'fill';
  /** Images: turn the picture clockwise by this many degrees (0, 45, 90, 180, 270 or any angle). */
  rotation?: number;
}

export interface FieldOptions {
  /** Shown when the text evaluates to empty. */
  nullText: string;
  /** In repeating bands, leave the box empty when the value equals the previous row's (per page). */
  hideDuplicates: boolean;
  /** Conditional formatting: first matching rule wins. */
  rules: StyleRule[];
}

export interface StyleRule {
  /** Expression, e.g. "Amount > 1000". */
  when: string;
  color: string;
  /** '' = unchanged */
  background: string;
  bold: boolean;
}

/**
 * What a row rule does with a row that matches:
 *  - style:  colour the row (text colour, background, bold, italic)
 *  - hide:   don't print it; it still counts in totals and groups
 *  - remove: leave it out of the data, so totals, groups and exports don't see it
 */
export type RowAction = 'style' | 'hide' | 'remove';

export interface RowRule {
  /** Condition on the row, e.g. "Status == 'Cancelled'" or "Salary > 4000". */
  when: string;
  action: RowAction;
  /** style: text colour; '' = unchanged */
  color: string;
  /** style: background of the whole row; '' = unchanged */
  background: string;
  bold: boolean;
  italic: boolean;
  /** style: font of the row's fields, any font name (or a CSS list); empty = unchanged */
  fontFamily?: string;
  /** style: font size in px; empty = unchanged */
  fontSize?: number;
  /** style: rounded corners of the row's background, in px; 0 or empty = square */
  radius?: number;
}

export interface TableColumn {
  id: string;
  header: string;
  /** Cell template evaluated per row, e.g. "{Amount}". */
  text: string;
  /** Optional footer (totals) template, e.g. "{sum(Amount)}". */
  footer: string;
  /** Relative width; columns share the table width in proportion. */
  width: number;
  align: HAlign;
  format: FormatSpec;
}

/**
 * A table lists the rows in its band's scope: all rows in Report Header/Footer, the group's
 * rows in Group Header/Footer, the current record in Detail. It flows across pages.
 */
export interface TableSpec {
  columns: TableColumn[];
  showHeader: boolean;
  repeatHeader: boolean;
  showFooter: boolean;
  headerHeight: number;
  rowHeight: number;
  headerBackground: string;
  headerColor: string;
  /** Alternate-row background or 'transparent'. */
  stripeBackground: string;
  /** Grid line color or 'transparent'. */
  gridColor: string;
}

export interface Band {
  id: string;
  type: BandType;
  height: number;
  visible: boolean;
  groupId?: string;
  elements: ReportElement[];
}

export interface Group {
  id: string;
  field: string;
  direction: 'asc' | 'desc';
  /** 'above' (default): the group header has its own line. 'inline': it prints beside the group's first detail row. */
  headerPosition?: 'above' | 'inline';
}

export interface SortSpec {
  field: string;
  direction: 'asc' | 'desc';
}

export interface PageSettings {
  width: number; // px @ 96dpi
  height: number;
  marginTop: number;
  marginBottom: number;
  marginLeft: number;
  marginRight: number;
  /** Receipt roll: one page as long as its content, no page breaks; the page footer follows the content. */
  continuous?: boolean;
}

/**
 * json | odata | sql (named-query endpoint) run in the browser. sqlserver | postgres (direct database, with SQL text or a
 * stored procedure) run on a report server (MyReport.AspNetCore) or in the desktop designer. 'server' marks a report that a
 * report server sent without its data source: its data always comes from that server.
 */
export type DataSourceType = 'json' | 'odata' | 'sql' | 'sqlserver' | 'postgres' | 'server';

export interface DataSourceDef {
  type: DataSourceType;
  /** JSON: file/API URL. OData: service root URL (or full entity-set URL). */
  url: string;
  /** JSON only: pasted JSON used instead of the URL when non-empty. */
  inline: string;
  /** JSON only: dot path to the array inside the response, e.g. "data.items". */
  dataPath: string;
  /** Extra request headers, one "Name: value" per line. */
  headers: string;
  // OData query options
  entitySet: string;
  select: string;
  filter: string;
  orderby: string;
  expand: string;
  top: number | null;
  /** Safety cap when following OData nextLink paging. */
  maxRows: number;
  // SQL: a named query run by the server at `url` (see README, "SQL data source")
  /** SQL: the name of a query the server keeps. The SQL text itself never leaves the server. */
  query?: string;
  /**
   * SQL: the query's parameter values, one "Name = value" per line; {@Param} is filled in. They are sent as values
   * and bound by the server (e.g. SqlParameter), never written into the SQL text.
   */
  queryParams?: string;
  // Database sources (sqlserver / postgres): run by the report server or the desktop designer, never in the browser.
  /** The SELECT to run; report parameters are bound as @Name. */
  sql?: string;
  /** 'text' (run `sql`, default) or 'storedProcedure' (call `procedure`; report parameters go to its parameters by name). */
  commandType?: 'text' | 'storedProcedure';
  /** Stored procedure (SQL Server) or table function (PostgreSQL) name, e.g. dbo.SalesByCountry. */
  procedure?: string;
  /** The name of a connection the report server knows (options.AddConnection("Name", …) or ConnectionStrings:Name). */
  connectionName?: string;
}

export interface ReportDefinition {
  version: 1;
  name: string;
  page: PageSettings;
  dataSource: DataSourceDef;
  groups: Group[];
  sort: SortSpec[];
  bands: Band[];
  /** Values the user supplies at run time; used as @Name in formulas and {@Name} in the data source. */
  parameters?: ReportParameter[];
  /** Expression applied to every data row; rows where it is false are left out, e.g. "Country == @Country". */
  filter?: string;
  /** Rules for whole data rows (Detail rows and table rows): colour, hide or remove a row. The first rule that matches wins. */
  rowRules?: RowRule[];
  watermark?: Watermark;
  background?: PageBackground;
  /** Languages the report prints in and the translations of its texts; the parameter @Language picks one at run time. */
  localization?: ReportLocalization;
  /** An interactive web dashboard over the report's data: tiles on a grid, filter drop-downs, click-to-filter, auto-refresh. */
  dashboard?: DashboardSpec;
}

/**
 * A dashboard: tiles placed on a grid of `columns` columns and rows `rowHeight` px tall. Every tile shows the rows that
 * pass the dashboard's filters (drop-downs plus categories clicked on charts), so the tiles stay in step.
 */
export interface DashboardSpec {
  /** Grid columns (default 12). */
  columns: number;
  /** Height of one grid row in px (default 80). */
  rowHeight: number;
  /** Space between tiles in px (default 12). */
  gap?: number;
  /** Reload the data every so many seconds; 0 or empty = never. */
  refreshSeconds?: number;
  /** Page background behind the tiles; empty = theme. */
  background?: string;
  /** Drop-down filters shown above the tiles. */
  filters: DashboardFilter[];
  tiles: DashboardTile[];
}

export interface DashboardFilter {
  /** Data field filtered on. */
  field: string;
  /** Caption; empty = the field name. */
  label?: string;
}

/**
 * One tile. `el` is an ordinary report element (field = KPI number, text, chart, table, crosstab, map), so the
 * designer's property editors work on it; its x/y/w/h are not used: the grid cell (x, y, w, h in grid units) is.
 */
export interface DashboardTile {
  id: string;
  x: number;
  y: number;
  w: number;
  h: number;
  /** Caption at the top of the tile; empty = none (charts show their own title). */
  title?: string;
  /** KPI tiles: a smaller line under the number, a template like "{count()} orders". */
  subtitle?: string;
  el: ReportElement;
}

/**
 * A report in two, three or more languages. Texts are written in the first (design) language; `texts` gives each
 * one in the other languages, keyed by the design text, formulas included:
 * "Page {PageNumber} of {TotalPages}" → { ar: "صفحة {PageNumber} من {TotalPages}" }.
 */
export interface ReportLocalization {
  languages: ReportLanguage[];
  /** design text → language code → translation */
  texts: Record<string, Record<string, string>>;
  /** Mirror the layout when the printed language's direction differs from the design language's. Default true. */
  mirrorRtl?: boolean;
}

export interface ReportLanguage {
  /** ISO code: en, ar, fr, ur… */
  code: string;
  name: string;
  /** Right to left; empty = from the code (ar, he, fa, ur…). */
  rtl?: boolean;
}

export type ParameterType = 'string' | 'number' | 'date' | 'boolean';

export interface ReportParameter {
  name: string;
  label: string;
  type: ParameterType;
  defaultValue: string;
  /** Comma-separated choices; empty = free input. */
  options: string;
}

export interface Watermark {
  enabled: boolean;
  kind: 'text' | 'image';
  text: string;
  /** URL or data: URL. */
  image: string;
  /** 0–1 */
  opacity: number;
  /** Degrees, e.g. -45. */
  angle: number;
  fontSize: number;
  color: string;
  bold: boolean;
  /** Image width as % of the page width. */
  imageScale: number;
  layer: 'behind' | 'front';
  pages: 'all' | 'first';
}

export interface PageBackground {
  enabled: boolean;
  /**
   * The picture: a URL, a data: URL (an uploaded file), plain base64, or a template such as {@Logo} (a parameter whose
   * value is a URL or base64) or {root.logo}.
   */
  image: string;
  fit: 'cover' | 'contain' | 'stretch' | 'center';
  pages: 'all' | 'first';
  /** Turn the picture clockwise: 0, 45, 90, 180, 270 or any angle. 90/270 fit a landscape picture on a portrait page. Default 0. */
  rotation?: number;
  /** 0–1. Lower it to see the report over the picture. Default 1. */
  opacity?: number;
  /** behind the report (default) or in front of it (a frame or a stamp). */
  layer?: 'behind' | 'front';
  /** Print and export the picture. Off for pre-printed paper: only the fields are printed. Default true. */
  print?: boolean;
  /** Show the picture behind the bands in the designer, to place fields on it. Default true. */
  showInDesigner?: boolean;
}

export type AggregateKind = 'sum' | 'count' | 'avg' | 'min' | 'max';
export type ChartType = 'bar' | 'hbar' | 'line' | 'area' | 'pie' | 'doughnut';

/**
 * A street map with one marker per row (latitude / longitude columns) on OpenStreetMap-style tiles.
 * The tiles load from the tile server when the report is shown (internet needed).
 */
export interface MapSpec {
  latField: string;
  lngField: string;
  /** Text beside each marker, e.g. "{City}" ('' = no labels). */
  label: string;
  markerColor: string;
  /** Marker diameter in px. */
  markerSize: number;
  /** Tile URL with {z}, {x}, {y} (and optionally {s}). */
  tileUrl: string;
  /** The tile provider's credit, shown in the corner (required by OpenStreetMap). */
  attribution: string;
  /** 0 = fit all markers; 1 (world) to 19 (street) = fixed zoom centred on the markers. */
  zoom: number;
  /** The closest zoom when fitting. */
  maxZoom: number;
}

/** A chart over the rows in its band's scope, grouped by a category field. */
export interface ChartSpec {
  type: ChartType;
  title: string;
  categoryField: string;
  /** One series per value field (pie/doughnut use the first). */
  valueFields: string[];
  aggregate: AggregateKind;
  sort: 'none' | 'category' | 'valueDesc' | 'valueAsc';
  /** When the category is a date: one category per day, month, quarter or year, in time order. */
  dateGroup?: 'day' | 'month' | 'quarter' | 'year';
  /** Extra categories fold into "Other". */
  maxCategories: number;
  showLegend: boolean;
  showValues: boolean;
  showGrid: boolean;
  valueFormat: FormatSpec;
}

export type BarcodeSymbology = 'code128' | 'ean13';

export interface BarcodeSpec {
  symbology: BarcodeSymbology;
  showText: boolean;
  color: string;
}

export interface QrSpec {
  errorCorrection: 'L' | 'M' | 'Q' | 'H';
  color: string;
  /**
   * What the code holds. text (default): the element's text template. link: the document's PDF link from the
   * report server ({ReportUrl}). data: a link to the render server that carries the document's data (parameters and
   * rows, compressed and signed); any phone camera opens it and the render server draws the document from it.
   * The report server or the desktop designer makes it (it is signed with their key).
   */
  content?: QrContent;
  /** Content data: the render server's address, e.g. https://render.example.com/r. Empty: the app's default. */
  server?: string;
  /** Content data: the report's name on the render server. Empty: the report's name. */
  report?: string;
}

export type QrContent = 'text' | 'link' | 'data';

/** Pivot: one row per rowField value, one column per columnField value, cells = aggregate(valueField). */
export interface CrossTabSpec {
  rowField: string;
  columnField: string;
  valueField: string;
  aggregate: AggregateKind;
  cornerText: string;
  showRowTotals: boolean;
  showColumnTotals: boolean;
  valueFormat: FormatSpec;
  headerHeight: number;
  rowHeight: number;
  headerBackground: string;
  headerColor: string;
  stripeBackground: string;
  gridColor: string;
  repeatHeader: boolean;
}
