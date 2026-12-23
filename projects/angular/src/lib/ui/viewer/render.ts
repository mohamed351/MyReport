import type { ElementStyle, ReportDefinition, ReportElement } from '../../model/types';
import { defaultBackground, defaultWatermark } from '../../model/defaults';
import { contextFor, paginate, type PlacedElement } from '../../engine/renderer';
import { evaluate, getPath, renderTemplate, truthy, type EvalContext, type Row } from '../../engine/expressions';
import { resolveImage } from '../../engine/images';
import { mapPoints, type MapPoint } from '../../engine/map';
import { localizeReport } from '../../engine/localization';
import type { TableRenderData } from '../../engine/table';
import type { ParamValues } from '../../engine/parameters';
import { applyRowStyle, hasRowRules, rowBackground, rowRadius, rowStyleFor } from '../../engine/rowRules';
import type { RowRule } from '../../model/types';
import { qrContentMode } from '../../engine/qrContents';
import { REPORT_URL_KEY } from '../../engine/expressions';

export interface ViewItem {
  /** Unique within the document: page:band:element. Used for find highlights. */
  key: string;
  el: ReportElement;
  rows?: Row[];
  /** Maps: the evaluated markers. */
  mapPoints?: MapPoint[];
  top: number;
  height: number;
  content: string;
  tableData?: TableRenderData;
  /** Plain text of the item (content or table cells), for Find. */
  text: string;
}

export interface ViewBand {
  top: number;
  height: number;
  items: ViewItem[];
  /** A Detail row's background from a row rule (drawn behind its elements). */
  background?: string;
  /** Rounded corners of `background`, in px. */
  backgroundRadius?: number;
}

export interface ViewPage {
  index: number;
  height: number;
  background: boolean;
  watermark: boolean;
  bands: ViewBand[];
}

/** Group headers as a navigable tree. */
export interface Bookmark {
  label: string;
  page: number;
  top: number;
  children: Bookmark[];
}

export interface ViewDocument {
  pages: ViewPage[];
  bookmarks: Bookmark[];
  rowCount: number;
  watermarkText: string;
  /** The background picture, {@Param} / {root.x} filled in and base64 / bytes turned into a data: URL. */
  backgroundImage: string;
  /** The watermark picture, resolved the same way. */
  watermarkImage: string;
}

const NO_FORMAT = { kind: 'none', decimals: 0, currency: '' } as const;

/** Condition check that treats an invalid expression as "true" (never hides content by accident). */
function holds(expr: string | undefined, ctx: EvalContext): boolean {
  if (!expr?.trim()) return true;
  try {
    return truthy(evaluate(expr, ctx));
  } catch {
    return true;
  }
}

/** Evaluates the visible slice of a table into cell strings. */
function tableData(report: ReportDefinition, item: PlacedElement, ctx: EvalContext): TableRenderData | undefined {
  const p = item.table;
  const t = item.el.table;
  if (!p || !t) return undefined;
  const all = ctx.rows;
  const rules = !p.pivoted && hasRowRules(report);
  return {
    header: p.header ? t.columns.map((c) => renderTemplate(c.header, ctx, NO_FORMAT)) : null,
    headerHeight: p.headerHeight,
    rows: p.rows.map((row, i) => {
      const rctx = { ...ctx, row, rowNumber: p.startIndex + i + 1 };
      return {
        cells: t.columns.map((c) => renderTemplate(c.text, rctx, c.format)),
        height: p.rowHeights[i],
        index: p.startIndex + i,
        style: rules ? rowStyleFor(report, rctx) : undefined,
      };
    }),
    footer: p.footer ? t.columns.map((c) => renderTemplate(c.footer, { ...ctx, rows: all, row: all[all.length - 1] }, c.format)) : null,
    footerHeight: p.footerHeight,
  };
}

function evaluateItem(
  report: ReportDefinition,
  key: string,
  it: PlacedElement,
  ctx: EvalContext,
  lastValue: Map<string, string>,
  rowStyle: RowRule | undefined,
  detail = false,
): ViewItem {
  let el: ReportElement = applyRowStyle(it.el, rowStyle);
  // Images: a URL, a file, base64 text or bytes from the data (a database image column), turned into something <img> shows.
  let content = ['line', 'rect', 'table', 'chart', 'map'].includes(el.kind) ? '' : el.kind === 'image' ? resolveImage(el.text, ctx) : renderTemplate(el.text, ctx, el.format);

  const opts = el.fieldOptions;
  if (opts && (el.kind === 'text' || el.kind === 'field')) {
    if (!content.trim() && opts.nullText) content = renderTemplate(opts.nullText, ctx, el.format);
    if (opts.hideDuplicates) {
      if (lastValue.get(el.id) === content) content = '';
      else lastValue.set(el.id, content);
    }
    const rule = opts.rules.find((r) => r.when.trim() && holds(r.when, ctx));
    if (rule) {
      const style: Partial<ElementStyle> = { color: rule.color };
      if (rule.background) style.background = rule.background;
      if (rule.bold) style.bold = true;
      el = { ...el, style: { ...el.style, ...style } };
    }
  }
  // Chart titles may contain fields, e.g. "Sales in {Country}".
  if (el.chart) el = { ...el, chart: { ...el.chart, title: renderTemplate(el.chart.title, ctx, NO_FORMAT) } };

  const td = tableData(report, it, ctx);
  const text =
    el.kind === 'barcode' || el.kind === 'qrcode' || el.kind === 'image'
      ? ''
      : td
        ? [...(td.header ?? []), ...td.rows.flatMap((r) => r.cells), ...(td.footer ?? [])].join(' ')
        : el.chart?.title ?? content;
  // Maps: a map in Detail shows its row; elsewhere the rows of the band's scope.
  const points = el.kind === 'map' && el.map ? mapPoints(el.map, detail && ctx.row ? [ctx.row] : ctx.rows, ctx) : undefined;
  return { key, el, rows: el.kind === 'chart' ? ctx.rows : undefined, mapPoints: points, top: it.top, height: it.height, content, tableData: td, text };
}

/** Lays out and evaluates the whole report into ready-to-draw pages, plus group bookmarks. */
export function buildDocument(report: ReportDefinition, rows: Row[], params: ParamValues, root: unknown, serverQr?: Record<string, string>): ViewDocument {
  report = localizeReport(report, params); // the language chosen by @Language: translated texts, mirrored for right to left
  const layout = paginate(report, rows, params, root);
  const wm = { ...defaultWatermark(), ...report.watermark };
  const bg = { ...defaultBackground(), ...report.background };

  const pages: ViewPage[] = layout.map((pg) => {
    const lastValue = new Map<string, string>(); // hide-duplicates state, per page
    return {
      index: pg.index,
      height: pg.height ?? report.page.height,
      background: bg.enabled && !!bg.image && (bg.pages === 'all' || pg.index === 0),
      watermark: wm.enabled && (wm.kind === 'image' ? !!wm.image : !!wm.text) && (wm.pages === 'all' || pg.index === 0),
      bands: pg.bands.map((pb, bi) => {
        const ctx = contextFor(pb, pg, layout.length);
        // A Detail band is one data row: a "style" row rule colours it.
        const rowStyle = pb.band.type === 'detail' && hasRowRules(report) ? rowStyleFor(report, ctx) : undefined;
        return {
          top: pb.top,
          height: pb.height,
          background: rowBackground(rowStyle),
          backgroundRadius: rowRadius(rowStyle) || undefined,
          items: pb.items
            .filter((it) => holds(it.el.visibleWhen, ctx))
            .map((it) => evaluateItem(report, `${pg.index}:${bi}:${it.el.id}`, it, ctx, lastValue, rowStyle, pb.band.type === 'detail')),
        };
      }),
    };
  });

  // Bookmarks: one per group header, nested by group level.
  const bookmarks: Bookmark[] = [];
  const stack: Bookmark[] = [];
  for (const pg of layout) {
    for (const pb of pg.bands) {
      if (pb.band.type !== 'groupHeader' || !pb.band.groupId) continue;
      const level = report.groups.findIndex((g) => g.id === pb.band.groupId);
      if (level < 0) continue;
      const g = report.groups[level];
      const bm: Bookmark = { label: String(getPath(pb.ctx.row, g.field) ?? '(blank)'), page: pg.index, top: pb.top, children: [] };
      stack.length = level;
      (level > 0 && stack[level - 1] ? stack[level - 1].children : bookmarks).push(bm);
      stack[level] = bm;
    }
  }

  fillQrContents(pages, params, serverQr);

  const ctx: EvalContext = { row: undefined, rows: [], allRows: [], pageRows: [], rowNumber: 0, pageNumber: 1, totalPages: 1, reportName: report.name, params, root };
  return {
    pages,
    bookmarks,
    rowCount: layout.reduce((n, p) => n + p.rows.length, 0),
    watermarkText: renderTemplate(wm.text, ctx, NO_FORMAT),
    backgroundImage: resolveImage(bg.image, ctx),
    watermarkImage: resolveImage(wm.image, ctx),
  };
}

/**
 * QR codes whose content is not their text: link = the server's {ReportUrl}; data = the render link the report server
 * made (payload "qr", by element id; it is signed with the server's key, which the browser must not have).
 * "!message" when it can't be made here.
 */
function fillQrContents(pages: ViewPage[], params: ParamValues, serverQr?: Record<string, string>): void {
  for (const pg of pages)
    for (const b of pg.bands)
      b.items = b.items.map((it) => {
        const mode = it.el.kind === 'qrcode' ? qrContentMode(it.el) : 'text';
        if (mode === 'text') return it;
        const url = params[REPORT_URL_KEY];
        const content =
          mode === 'link'
            ? typeof url === 'string' && url ? url : '!The link is made by the report server (MyReport.AspNetCore): run the report there'
            : serverQr?.[it.el.id] ?? '!The data link is made by the report server or the desktop designer (it is signed with their key)';
        return { ...it, content, text: content.startsWith('!') ? '' : content };
      });
}
