import type { DataSourceDef } from '../model/types';
import { emptyDataSource } from '../model/defaults';
import { getPath, type Row } from './expressions';

export type FieldType = 'string' | 'number' | 'boolean' | 'date' | 'object';
export interface FieldInfo {
  name: string;
  type: FieldType;
}
export interface LoadResult {
  rows: Row[];
  fields: FieldInfo[];
  requestUrl: string;
  /** Non-fatal note, e.g. the array path was not found and auto-detect was used. */
  warning?: string;
  /** The whole JSON document (first page for OData), readable in formulas as root.x. */
  root?: unknown;
}

export function parseHeaders(text: string): Record<string, string> {
  const h: Record<string, string> = {};
  for (const line of text.split(/\r?\n/)) {
    const i = line.indexOf(':');
    if (i > 0) h[line.slice(0, i).trim()] = line.slice(i + 1).trim();
  }
  return h;
}

/** Host-supplied headers: an object, or "Name: value" lines. Empty values are left out. */
export function toHeaders(value: Record<string, unknown> | string | null | undefined): Record<string, string> {
  if (!value) return {};
  const raw = typeof value === 'string' ? parseHeaders(value) : value;
  const out: Record<string, string> = {};
  for (const [k, v] of Object.entries(raw)) if (v != null && v !== '') out[k] = String(v);
  return out;
}

export const hasSource = (ds: DataSourceDef) =>
  ds.type === 'sql' ? !!(ds.url.trim() && ds.query?.trim()) : !!(ds.url.trim() || (ds.type === 'json' && ds.inline.trim()));

// ── SQL: named queries run by a server ───────────────────────────────────────────────────────────────────────
// The browser never sends SQL. It sends the name of a query the server keeps and the parameter values; the server
// binds the values as parameters (never into the SQL text), so a value like  x' OR 1=1 --  is only ever a value.
//   GET  <url>                                   → [{ name, title?, parameters: [{ name, type }] }]
//   POST <url>  { query, parameters: {…} }       → rows: [...]  or  { rows: [...] }

/** A query the server offers, as listed by GET <url>. */
export interface SqlQueryInfo {
  name: string;
  title?: string;
  parameters: { name: string; type: string }[];
}

/** "Name = value" (or "Name: value") lines → { Name: value }. Values are plain text; the server converts them. */
export function parseQueryParams(text: string): Record<string, string> {
  const out: Record<string, string> = {};
  for (const line of text.split(/\r?\n/)) {
    const m = /^\s*@?([A-Za-z_][\w]*)\s*[=:]\s*(.*?)\s*$/.exec(line);
    if (m) out[m[1]] = m[2];
  }
  return out;
}

async function errorText(res: Response, url: string): Promise<string> {
  // RFC 7807 problem details ({ title, detail, errors }) or plain text, when the server says why
  let reason = '';
  try {
    const body = await res.text();
    try {
      const p = JSON.parse(body);
      reason = p.detail || (p.errors ? Object.values(p.errors).flat().join(' ') : '') || p.title || '';
    } catch {
      reason = body.slice(0, 300);
    }
  } catch {
    /* no body */
  }
  return `HTTP ${res.status} ${res.statusText}${reason ? ': ' + reason : ''} — ${url}`;
}

/** The queries a SQL endpoint offers (GET <url>). */
export async function listSqlQueries(url: string, headers: Record<string, string> = {}, signal?: AbortSignal): Promise<SqlQueryInfo[]> {
  const res = await fetch(url.trim(), { headers: { Accept: 'application/json', ...headers }, signal });
  if (!res.ok) throw new Error(await errorText(res, url));
  const json = await res.json();
  const list = Array.isArray(json) ? json : json?.queries ?? json?.value;
  if (!Array.isArray(list)) throw new Error(`The endpoint did not return a list of queries — ${url}`);
  return list.map((q: any) => ({ name: String(q.name), title: q.title ?? undefined, parameters: Array.isArray(q.parameters) ? q.parameters : [] }));
}

async function loadSql(ds: DataSourceDef, headers: Record<string, string>, signal?: AbortSignal): Promise<Row[]> {
  const url = ds.url.trim();
  const res = await fetch(url, {
    method: 'POST',
    headers: { Accept: 'application/json', 'Content-Type': 'application/json', ...headers },
    body: JSON.stringify({ query: ds.query?.trim() ?? '', parameters: parseQueryParams(ds.queryParams ?? '') }),
    signal,
  });
  if (!res.ok) throw new Error(await errorText(res, url));
  const json: any = await res.json();
  const rows = Array.isArray(json) ? json : json?.rows ?? json?.value;
  if (!Array.isArray(rows)) throw new Error(`The endpoint did not return rows — ${url}`);
  return rows;
}

export function buildODataUrl(ds: DataSourceDef): string {
  let base = ds.url.trim().replace(/\/+$/, '');
  if (ds.entitySet.trim()) base += '/' + ds.entitySet.trim();
  const q: string[] = [];
  const add = (k: string, v: string) => v.trim() && q.push(`${k}=${encodeURIComponent(v.trim())}`);
  add('$select', ds.select);
  add('$filter', ds.filter);
  add('$orderby', ds.orderby);
  add('$expand', ds.expand);
  if (ds.top) q.push(`$top=${ds.top}`);
  return q.length ? base + (base.includes('?') ? '&' : '?') + q.join('&') : base;
}

async function fetchJson(url: string, headers: Record<string, string>, signal?: AbortSignal): Promise<any> {
  const res = await fetch(url, { headers: { Accept: 'application/json', ...headers }, signal });
  if (!res.ok) throw new Error(`HTTP ${res.status} ${res.statusText} — ${url}`);
  const text = await res.text();
  try {
    return JSON.parse(text);
  } catch {
    throw new Error(`Response is not valid JSON — ${url}`);
  }
}

function extractArray(data: unknown, path: string, onWarn: (w: string) => void = () => {}): Row[] {
  let cur: any = path.trim() ? getPath(data, path.trim()) : data;
  // A path that doesn't exist in this response (e.g. left over from another URL) falls back to auto-detect.
  if (cur === undefined && path.trim()) {
    onWarn(`Array path "${path.trim()}" not found in the response; auto-detected the data instead. Clear the Array path field.`);
    cur = data;
    path = '';
  }
  if (Array.isArray(cur)) return cur;
  if (cur && typeof cur === 'object') {
    for (const key of ['value', 'items', 'data', 'results', 'rows', 'records']) {
      if (Array.isArray(cur[key])) return cur[key];
    }
    const firstArray = Object.values(cur).find(Array.isArray);
    if (firstArray) return firstArray as Row[];
    return [cur];
  }
  throw new Error(path ? `No array found at "${path}"` : 'Data is not an array or object');
}

/**
 * Loads the data source's rows. `extraHeaders` come from the host page at run time (e.g. a sign-in token) and are
 * never saved in the report; they win over the report's own headers.
 */
export async function loadData(ds: DataSourceDef, signal?: AbortSignal, extraHeaders: Record<string, string> = {}): Promise<LoadResult> {
  const headers = { ...parseHeaders(ds.headers), ...extraHeaders };
  let rows: Row[];
  let requestUrl = '';
  let warning: string | undefined;
  let root: unknown;

  if (ds.type === 'sql') {
    requestUrl = ds.url.trim();
    rows = await loadSql(ds, headers, signal);
    root = rows;
  } else if (ds.type === 'json') {
    let data: unknown;
    if (ds.inline.trim()) {
      try {
        data = JSON.parse(ds.inline);
      } catch (e) {
        throw new Error('Pasted JSON is invalid: ' + (e as Error).message);
      }
    } else {
      requestUrl = ds.url.trim();
      data = await fetchJson(requestUrl, headers, signal);
    }
    root = data;
    rows = extractArray(data, ds.dataPath, (w) => (warning = w));
  } else {
    requestUrl = buildODataUrl(ds);
    rows = [];
    let next: string | undefined = requestUrl;
    const max = ds.maxRows || 100_000;
    while (next && rows.length < max) {
      const json: any = await fetchJson(next, headers, signal);
      root ??= json;
      const page: Row[] = json.value ?? json.d?.results ?? (Array.isArray(json.d) ? json.d : json.d ? [json.d] : []);
      for (const r of page) rows.push(r); // push(...page) overflows the stack on very large pages
      const link: string | undefined = json['@odata.nextLink'] ?? json['odata.nextLink'] ?? json.d?.__next;
      next = link && !ds.top ? new URL(link, next).toString() : undefined;
    }
    // more rows than the cap (a cap of 1,000 or less is a sample: no warning)
    if ((rows.length > max || (rows.length === max && next)) && max > 1000)
      warning = `Only the first ${max.toLocaleString()} rows were read: the data has more. Raise Max rows in the data source to read them all.`;
    rows = rows.slice(0, max);
  }
  return { rows, fields: inferFields(rows), requestUrl, warning, root };
}

function typeOf(v: unknown): FieldType | null {
  if (v == null) return null;
  if (typeof v === 'number') return 'number';
  if (typeof v === 'boolean') return 'boolean';
  if (typeof v === 'string') {
    if (/^\d{4}-\d{2}-\d{2}([T ][\d:.]+)?(Z|[+-]\d{2}:?\d{2})?$/.test(v) || /^\/Date\(-?\d+/.test(v)) return 'date';
    return 'string';
  }
  return 'object';
}

/** Infers field names (flattening nested objects into dot paths) from a sample of rows. */
export function inferFields(rows: Row[]): FieldInfo[] {
  const types = new Map<string, FieldType | null>();
  const visit = (obj: Record<string, unknown>, prefix: string, depth: number) => {
    for (const [k, v] of Object.entries(obj)) {
      if (k.startsWith('@') || k.startsWith('__')) continue;
      const name = prefix + k;
      if (v && typeof v === 'object' && !Array.isArray(v) && depth < 2) {
        visit(v as Record<string, unknown>, name + '.', depth + 1);
        continue;
      }
      if (Array.isArray(v)) continue;
      const t = typeOf(v);
      if (!types.has(name) || (types.get(name) === null && t)) types.set(name, t);
    }
  };
  for (const r of rows.slice(0, 50)) if (r && typeof r === 'object') visit(r, '', 0);
  return [...types].map(([name, type]) => ({ name, type: type ?? 'string' }));
}

export interface DetectedSource {
  dataSource: DataSourceDef;
  /** Human-readable summary of what was detected. */
  note: string;
}

/**
 * Builds a data source from a pasted URL: fetches it once and decides between plain JSON and OData
 * (OData responses carry @odata.context / odata.metadata / a "d" wrapper). An OData service root
 * is resolved to its first entity set. Previous settings (array path, query options) are reset.
 */
export async function detectDataSource(rawUrl: string, headers = ''): Promise<DetectedSource> {
  let url = rawUrl.trim();
  if (!url) throw new Error('Enter a URL');
  url = url.replace(/\/\$metadata\/?$/i, ''); // a $metadata link means the service root
  const base = { ...emptyDataSource(), headers };
  const json: any = await fetchJson(url, parseHeaders(headers));

  const isOData = json && typeof json === 'object' && !Array.isArray(json) && ('@odata.context' in json || 'odata.metadata' in json || 'd' in json);
  if (!isOData) {
    const rows = extractArray(json, '');
    return { dataSource: { ...base, type: 'json', url }, note: `JSON · ${rows.length} rows` };
  }

  // Service document: lists entity sets instead of data rows.
  const ctx: string = json['@odata.context'] ?? json['odata.metadata'] ?? '';
  const v4Sets = /\$metadata$/.test(ctx) && Array.isArray(json.value) ? json.value.filter((x: any) => !x.kind || x.kind === 'EntitySet') : null;
  const v2Sets: string[] | null = Array.isArray(json.d?.EntitySets) ? json.d.EntitySets : null;
  const sets: string[] = v4Sets ? v4Sets.map((x: any) => x.url ?? x.name) : v2Sets ?? [];
  if (sets.length) {
    return {
      dataSource: { ...base, type: 'odata', url: url.replace(/\/+$/, ''), entitySet: sets[0], top: 100 },
      note: `OData service · using entity set "${sets[0]}" (${sets.length} available, first 100 rows) — pick another under Entity set`,
    };
  }
  const rows = json.value ?? json.d?.results ?? json.d;
  return {
    dataSource: { ...base, type: 'odata', url },
    note: `OData · ${Array.isArray(rows) ? rows.length : 1} rows${json['@odata.nextLink'] ? ' (more pages will be fetched)' : ''}`,
  };
}

// ── Report server (MyReport.AspNetCore) ─────────────────────────────────────────────────────────────────────
// The server keeps the report, the SQL and the connection; the browser names the report (or carries a token a server
// page made) and sends parameter values.
//   POST <url>/data  { report?, token?, connection?, connectionString?, provider?, parameters, includeDefinition }
//                  → { report?, rows, fields, root?, parameters, warning? }

/** Where and what a viewer asks a report server for. */
export interface ServerSource {
  /** The report server's base URL, e.g. "/myreport" or "https://reports.example.com/myreport". */
  url: string;
  /** The report's path on the server, e.g. "Sales/Orders.report.json". */
  report?: string;
  /** A token made by a server page (tag helper): it names the report and connection, and may lock parameters. */
  token?: string;
  /** A connection name the server knows. */
  connection?: string;
  /** A raw connection string (only if the server allows it; prefer a name or a token). */
  connectionString?: string;
  /** sqlserver | postgres, for connectionString. */
  provider?: string;
}

export interface ServerLoadResult extends LoadResult {
  /** The report's layout (when asked for with includeDefinition). */
  report?: unknown;
  /** The parameter values the server used. */
  parameters?: Record<string, unknown>;
  /** Values the server fixed (a token's locked parameters, server rules): shown, not editable. */
  locked?: Record<string, unknown>;
  /** A signed link to this document's PDF on the server (when the report uses {ReportUrl}). */
  reportUrl?: string;
  /** "data" QR codes' render links, made (and signed) by the server, by element id. */
  qr?: Record<string, string>;
}

/** Runs a report on a report server and returns its rows (and, the first time, its layout). */
export async function loadFromServer(
  s: ServerSource,
  parameters: Record<string, unknown>,
  includeDefinition: boolean,
  signal?: AbortSignal,
  headers: Record<string, string> = {},
): Promise<ServerLoadResult> {
  const url = s.url.trim().replace(/\/+$/, '') + '/data';
  const body = {
    report: s.report || undefined,
    token: s.token || undefined,
    connection: s.connection || undefined,
    connectionString: s.connectionString || undefined,
    provider: s.provider || undefined,
    parameters,
    includeDefinition,
  };
  const res = await fetch(url, {
    method: 'POST',
    headers: { Accept: 'application/json', 'Content-Type': 'application/json', ...headers },
    body: JSON.stringify(body),
    signal,
  });
  if (!res.ok) throw new Error(await errorText(res, url));
  const json: any = await res.json();
  const rows: Row[] = Array.isArray(json?.rows) ? json.rows : [];
  const fields: FieldInfo[] = Array.isArray(json?.fields) && json.fields.length ? json.fields : inferFields(rows);
  return { rows, fields, requestUrl: url, warning: json?.warning ?? undefined, root: json?.root ?? rows, report: json?.report ?? undefined, parameters: json?.parameters, locked: json?.locked ?? {}, reportUrl: json?.reportUrl ?? undefined, qr: json?.qr ?? undefined };
}
