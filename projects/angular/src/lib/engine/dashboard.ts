import type { DashboardSpec, DashboardTile, ReportDefinition, ReportElement } from '../model/types';
import { createElement, createTable, uid } from '../model/defaults';
import { createChart, createCrosstab, createMap, type FieldRef } from '../model/factories';
import { chartCategory } from './chart';
import { getPath, renderTemplate, type EvalContext, type Row } from './expressions';
import { compareNatural } from './intl';

/**
 * Dashboards: tiles on a grid over the report's rows. Filters come from drop-downs (field = value) and from clicks on
 * tiles (a chart's bar or slice, a cross table's row or column). A tile shows the rows that pass every filter except
 * its own clicks, so the clicked chart keeps all its bars and marks the chosen ones.
 */

export type TileKind = 'kpi' | 'text' | 'chart' | 'table' | 'crosstab' | 'map';

/** A click filter of one tile: the categories picked on it. */
export interface TilePick {
  /** chart: the chart's category (date buckets included); row / col: a cross table's row or column field. */
  by: 'chart' | 'row' | 'col';
  values: string[];
}

export interface DashboardState {
  /** Drop-down filters: field → chosen value ('' = all). */
  drops: Record<string, string>;
  /** Click filters by tile id. */
  picks: Record<string, TilePick>;
}

export const emptyState = (): DashboardState => ({ drops: {}, picks: {} });

export const defaultDashboard = (): DashboardSpec => ({ columns: 12, rowHeight: 80, gap: 12, refreshSeconds: 0, filters: [], tiles: [] });

/** Column count, row height and gap with defaults for missing or nonsense values. */
export function gridOf(d: DashboardSpec): { columns: number; rowHeight: number; gap: number } {
  const columns = Math.max(1, Math.min(48, Math.round(d.columns) || 12));
  const rowHeight = Math.max(24, Math.min(600, Math.round(d.rowHeight) || 80));
  const gap = Math.max(0, Math.min(64, d.gap ?? 12));
  return { columns, rowHeight, gap };
}

export const tileKind = (t: DashboardTile): TileKind => {
  const k = t.el.kind;
  return k === 'field' ? 'kpi' : k === 'chart' || k === 'table' || k === 'crosstab' || k === 'map' ? k : 'text';
};

const blank = (v: unknown) => (v == null ? '(blank)' : String(v));

/** The value a row has for a click filter of the given tile. */
function pickKey(tile: DashboardTile, by: TilePick['by'], row: Row): string {
  const el = tile.el;
  if (by === 'chart') return el.chart ? chartCategory(el.chart, row) : '';
  const x = el.crosstab;
  const f = by === 'row' ? x?.rowField : x?.columnField;
  return f ? blank(getPath(row, f)) : 'All';
}

/** Drop-down filters only (the rows the filter lists offer their values from). */
export function applyDrops(rows: Row[], state: DashboardState): Row[] {
  const drops = Object.entries(state.drops).filter(([f, v]) => f && v !== '' && v != null);
  if (!drops.length) return rows;
  return rows.filter((r) => drops.every(([f, v]) => blank(getPath(r, f)) === v));
}

/** The rows `tileId` shows: every drop-down filter and every other tile's clicks applied (null = the plain filtered rows). */
export function rowsForTile(spec: DashboardSpec, rows: Row[], state: DashboardState, tileId: string | null): Row[] {
  const base = applyDrops(rows, state);
  const picks = Object.entries(state.picks)
    .filter(([id, p]) => id !== tileId && p.values.length)
    .map(([id, p]) => ({ tile: spec.tiles.find((t) => t.id === id), p }))
    .filter((x): x is { tile: DashboardTile; p: TilePick } => !!x.tile);
  if (!picks.length) return base;
  const sets = picks.map((x) => ({ ...x, set: new Set(x.p.values) }));
  return base.filter((r) => sets.every((x) => x.set.has(pickKey(x.tile, x.p.by, r))));
}

/** Toggles a category in a tile's click filter (a second click on it clears it). */
export function togglePick(state: DashboardState, tileId: string, by: TilePick['by'], value: string, add: boolean): DashboardState {
  const cur = state.picks[tileId];
  let values = cur && cur.by === by ? [...cur.values] : [];
  if (values.includes(value)) values = values.filter((v) => v !== value);
  else values = add ? [...values, value] : [value];
  const picks = { ...state.picks };
  if (values.length) picks[tileId] = { by, values };
  else delete picks[tileId];
  return { ...state, picks };
}

/** Distinct values of a field, natural order, at most `max`. */
export function distinctValues(rows: Row[], field: string, max = 500): string[] {
  const seen = new Set<string>();
  for (const r of rows) {
    seen.add(blank(getPath(r, field)));
    if (seen.size > max * 4) break;
  }
  return [...seen].sort(compareNatural).slice(0, max);
}

export function dashContext(rows: Row[], params: Record<string, unknown>, reportName: string, root?: unknown): EvalContext {
  return { row: rows[0], rows, allRows: rows, pageRows: rows, rowNumber: 1, pageNumber: 1, totalPages: 1, reportName, params, root };
}

/** A KPI or text tile's text: its template over the tile's rows ({sum(Amount)}, {count()}…). */
export function tileText(el: ReportElement, ctx: EvalContext): string {
  return renderTemplate(el.text ?? '', ctx, el.format);
}

export interface DashTable {
  header: string[];
  aligns: string[];
  rows: string[][];
  footer: string[] | null;
  /** Rows not shown (the tile lists the first `limit`). */
  more: number;
}

/** A table tile's cells: each column's template per row, the footer templates over all rows. */
export function tableCells(el: ReportElement, ctx: EvalContext, limit = 500): DashTable {
  const t = el.table!;
  const cols = t.columns;
  const shown = ctx.rows.slice(0, limit);
  return {
    header: cols.map((c) => c.header),
    aligns: cols.map((c) => c.align),
    rows: shown.map((row, i) => cols.map((c) => renderTemplate(c.text, { ...ctx, row, rowNumber: i + 1 }, c.format))),
    footer: t.showFooter ? cols.map((c) => (c.footer ? renderTemplate(c.footer, ctx, c.format) : '')) : null,
    more: Math.max(0, ctx.rows.length - limit),
  };
}

/** The first free place for a w×h tile, scanning rows top-down. */
export function placeTile(spec: DashboardSpec, w: number, h: number): { x: number; y: number } {
  const { columns } = gridOf(spec);
  w = Math.min(w, columns);
  const busy = (x: number, y: number) => spec.tiles.some((t) => x < t.x + t.w && t.x < x + w && y < t.y + t.h && t.y < y + h);
  for (let y = 0; y < 500; y++) for (let x = 0; x + w <= columns; x++) if (!busy(x, y)) return { x, y };
  return { x: 0, y: spec.tiles.reduce((m, t) => Math.max(m, t.y + t.h), 0) };
}

/** Number fields worth totalling: not ids, codes, coordinates or date parts; money-like names first. */
const numeric = (fields: FieldRef[]) => {
  const skip = /id$|code$|^(lat|lng|lon|long|latitude|longitude|year|month|day|week|quarter|zip|postal.*|phone.*)$|_(lat|lng|lon)$/i;
  const money = /amount|total|sales|revenue|price|cost|profit|value|salary|income|balance/i;
  const counts = /qty|quantity|units|count/i;
  const rank = (f: FieldRef) => (money.test(f.name) ? 0 : counts.test(f.name) ? 1 : 2);
  return fields.filter((f) => f.type === 'number' && !skip.test(f.name)).sort((a, b) => rank(a) - rank(b));
};
const KPI_STYLE = { fontSize: 30, bold: true, color: '#1f3a68', align: 'center' as const, vAlign: 'middle' as const };

/** A new tile of the given kind, filled from the data's fields (sensible first choice; the user edits it after). */
export function newTile(kind: TileKind, fields: FieldRef[], spec: DashboardSpec): DashboardTile {
  const sizes: Record<TileKind, [number, number]> = { kpi: [3, 2], text: [4, 1], chart: [6, 4], table: [6, 4], crosstab: [6, 4], map: [6, 4] };
  const [w, h] = sizes[kind];
  const { x, y } = placeTile(spec, w, h);
  let el: ReportElement;
  let title = '';
  let subtitle: string | undefined;
  switch (kind) {
    case 'kpi': {
      const v = numeric(fields)[0]?.name;
      el = createElement('field', 0, 0, { text: v ? `{sum(${v})}` : '{count()}', style: KPI_STYLE, format: { kind: 'number', decimals: 0 } });
      title = v ? `Total ${v}` : 'Rows';
      break;
    }
    case 'text':
      el = createElement('text', 0, 0, { text: 'Dashboard', style: { fontSize: 22, bold: true, color: '#1f3a68' } });
      break;
    case 'chart':
      el = createChart(0, 0, 600, fields);
      el.chart!.type = 'bar';
      break;
    case 'table':
      el = createTable(0, 0, 600, fields);
      el.style.fontSize = 12;
      title = 'Details';
      break;
    case 'crosstab':
      el = createCrosstab(0, 0, 600, fields);
      title = el.crosstab!.rowField && el.crosstab!.columnField ? `${el.crosstab!.rowField} × ${el.crosstab!.columnField}` : 'Cross table';
      break;
    case 'map':
      el = createMap(0, 0, 600, fields);
      title = 'Map';
      break;
  }
  return { id: uid('tile'), x, y, w, h, title, subtitle, el };
}

/**
 * A starter dashboard for the loaded data: KPI tiles for the main numbers, a bar chart by the best category, a trend by
 * month when there is a date, a pie, a map when there are coordinates, the rows as a table, and drop-down filters on the
 * short text columns.
 */
export function autoDashboard(fields: FieldRef[], rows: Row[]): DashboardSpec {
  const d = defaultDashboard();
  const add = (t: DashboardTile, x: number, y: number, w: number, h: number) => d.tiles.push({ ...t, x, y, w, h });
  const distinct = (f: string) => new Set(rows.slice(0, 5000).map((r) => blank(getPath(r, f)))).size;
  const nums = numeric(fields).slice(0, 3);
  const texts = fields.filter((f) => f.type === 'string').map((f) => ({ f, n: distinct(f.name) })).filter((x) => x.n > 1 && x.n <= Math.max(60, rows.length / 3));
  texts.sort((a, b) => Math.abs(a.n - 8) - Math.abs(b.n - 8));
  const date = fields.find((f) => f.type === 'date')?.name;
  const value = nums[0]?.name;

  // KPIs: rows + up to three totals
  const kpis: DashboardTile[] = [];
  const kpi = (text: string, title: string, decimals = 0) =>
    kpis.push({ id: uid('tile'), x: 0, y: 0, w: 3, h: 2, title, el: createElement('field', 0, 0, { text, style: KPI_STYLE, format: { kind: 'number', decimals } }) });
  kpi('{count()}', 'Rows');
  for (const n of nums) kpi(`{sum(${n.name})}`, `Total ${n.name}`);
  const kw = Math.floor(12 / kpis.length);
  kpis.forEach((t, i) => add(t, i * kw, 0, i === kpis.length - 1 ? 12 - i * kw : kw, 2));

  let y = 2;
  const chart = (type: 'bar' | 'hbar' | 'line' | 'pie' | 'doughnut', category: string, title: string, extra: Partial<NonNullable<ReportElement['chart']>> = {}) => {
    const el = createChart(0, 0, 600, fields);
    Object.assign(el.chart!, {
      type,
      title,
      categoryField: category,
      valueFields: value ? [value] : [],
      aggregate: value ? 'sum' : 'count',
      sort: type === 'line' ? 'category' : 'valueDesc',
      maxCategories: type === 'pie' || type === 'doughnut' ? 6 : 12,
      ...extra,
    });
    return { id: uid('tile'), x: 0, y: 0, w: 6, h: 4, title: '', el } as DashboardTile;
  };
  const what = value ?? 'Rows';
  const main = texts[0]?.f.name;
  const second = texts[1]?.f.name;
  const charts: DashboardTile[] = [];
  if (main) charts.push(chart('bar', main, `${what} by ${main}`));
  if (date) charts.push(chart('line', date, `${what} by month`, { dateGroup: 'month' }));
  if (second) charts.push(chart('doughnut', second, `${what} by ${second}`));
  else if (main && charts.length < 2) charts.push(chart('pie', main, `Share by ${main}`));
  charts.forEach((t, i) => add(t, (i % 2) * 6, y + Math.floor(i / 2) * 4, 6, 4));
  // an odd number of charts leaves the right half of their last row free: the map or the table goes there
  const free = charts.length % 2 ? { x: 6, y: y + Math.floor(charts.length / 2) * 4 } : null;
  y += Math.ceil(charts.length / 2) * 4;

  const map = createMap(0, 0, 600, fields);
  const table = createTable(0, 0, 600, fields);
  table.style.fontSize = 12;
  const tableTile = (x: number, ty: number, w: number, h: number) => add({ id: uid('tile'), x: 0, y: 0, w, h, title: 'Details', el: table }, x, ty, w, h);
  if (map.map!.latField && map.map!.lngField) {
    const mapTile: DashboardTile = { id: uid('tile'), x: 0, y: 0, w: 6, h: 5, title: 'Map', el: map };
    if (free) {
      add(mapTile, free.x, free.y, 6, 4);
      tableTile(0, y, 12, 5);
    } else {
      add(mapTile, 0, y, 6, 5);
      tableTile(6, y, 6, 5);
    }
  } else if (free) tableTile(free.x, free.y, 6, 4);
  else tableTile(0, y, 12, 5);

  d.filters = texts.filter((x) => x.n <= 50).slice(0, 3).map((x) => ({ field: x.f.name }));
  return d;
}

/** Tiles whose element id is `id` (selection in the designer works on the tile's element). */
export const tileOfElement = (r: ReportDefinition, id: string) => r.dashboard?.tiles.find((t) => t.el.id === id) ?? null;
