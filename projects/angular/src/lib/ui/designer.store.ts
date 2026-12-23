import { Injectable, computed, effect, signal, untracked } from '@angular/core';
import type { Band, DataSourceDef, DataSourceType, ReportDefinition, ReportElement } from '../model/types';
import { newReport } from '../model/defaults';
import { hasSource, loadData, loadFromServer, type FieldInfo, type ServerSource } from '../engine/dataSources';
import { documentFields, REPORT_URL_KEY, type Row } from '../engine/expressions';
import { applyParamsToDataSource, resolveParams } from '../engine/parameters';

export interface Selection {
  elementIds: string[];
  bandId: string | null;
}

export interface DataState {
  rows: Row[];
  /** The whole loaded document (root.x in formulas) and its scalar fields. */
  root?: unknown;
  docFields?: { name: string; type: string }[];
  fields: FieldInfo[];
  status: 'idle' | 'loading' | 'ready' | 'error';
  error?: string;
}

export type ArrangeHow = 'front' | 'back' | 'forward' | 'backward';

const overlaps = (a: ReportElement, b: ReportElement) =>
  a.x < b.x + b.w && b.x < a.x + a.w && a.y < b.y + b.h && b.y < a.y + a.h;

/** Returns the band's elements reordered; elements whose id is in `ids` are moved. */
export function arrangeList(list: ReportElement[], ids: Set<string>, how: ArrangeHow): ReportElement[] {
  const picked = list.filter((e) => ids.has(e.id));
  if (!picked.length) return list;
  if (how === 'front') return [...list.filter((e) => !ids.has(e.id)), ...picked];
  if (how === 'back') return [...picked, ...list.filter((e) => !ids.has(e.id))];
  const out = [...list];
  const dir = how === 'forward' ? 1 : -1;
  for (const el of dir > 0 ? [...picked].reverse() : picked) {
    const i = out.indexOf(el);
    let target = -1;
    for (let j = i + dir; j >= 0 && j < out.length; j += dir) {
      if (ids.has(out[j].id)) break; // never jump over another selected element
      if (target < 0) target = j; // fallback: the neighbour
      if (overlaps(el, out[j])) {
        target = j;
        break;
      }
    }
    if (target < 0) continue;
    out.splice(i, 1);
    out.splice(target, 0, el);
  }
  return out;
}

export const GRID = 8;
const HISTORY_LIMIT = 100;

/**
 * Data the host page supplies instead of the report's own data source:
 * a URL (JSON file/API, or OData service / entity-set URL), a JSON string, or the data itself.
 */
export interface DataOverride {
  source: unknown;
  type: DataSourceType;
}

/** Applies a host-supplied data source on top of the report's data source definition. */
export function overrideDataSource(ds: DataSourceDef, o: DataOverride | null): DataSourceDef {
  if (!o || o.source == null || o.source === '') return ds;
  const src = o.source;
  if (typeof src === 'string' && !/^\s*[[{]/.test(src)) {
    const url = src.trim();
    if (o.type === 'odata') {
      // A full entity-set URL (…/Orders) already names the set; don't append the report's entitySet again.
      const path = url.split('?')[0].replace(/\/+$/, '').toLowerCase();
      const set = ds.entitySet.trim().toLowerCase();
      const entitySet = set && path.endsWith('/' + set) ? '' : ds.entitySet;
      return { ...ds, type: 'odata', url, inline: '', entitySet };
    }
    return { ...ds, type: 'json', url, inline: '' };
  }
  // Inline data: a JSON string, or an array/object passed as a property.
  return { ...ds, type: 'json', url: '', inline: typeof src === 'string' ? src : JSON.stringify(src) };
}

function prune(r: ReportDefinition, s: Selection): Selection {
  const ids = new Set(r.bands.flatMap((b) => b.elements.map((e) => e.id)));
  r.dashboard?.tiles.forEach((t) => ids.add(t.el.id)); // dashboard tiles are selected by their element
  return {
    elementIds: s.elementIds.filter((id) => ids.has(id)),
    bandId: r.bands.some((b) => b.id === s.bandId) ? s.bandId : null,
  };
}

export function findElement(r: ReportDefinition, id: string): { band: Band; el: ReportElement } | null {
  for (const band of r.bands) {
    const el = band.elements.find((e) => e.id === id);
    if (el) return { band, el };
  }
  // A dashboard tile's element: a stand-in band that holds the tiles' elements (nothing grows it).
  const tile = r.dashboard?.tiles.find((t) => t.el.id === id);
  if (tile) return { band: { id: DASHBOARD_BAND, type: 'detail', height: 1e6, visible: true, elements: r.dashboard!.tiles.map((t) => t.el) }, el: tile.el };
  return null;
}

/** The band id findElement reports for a dashboard tile's element. */
export const DASHBOARD_BAND = '$dashboard';

/**
 * All designer/viewer state: the report (with undo/redo), selection, view options and loaded data.
 * Provided per component (myreport-designer / myreport-viewer), so several can live on one page.
 */
@Injectable()
export class DesignerStore {
  readonly report = signal<ReportDefinition>(newReport());
  readonly selection = signal<Selection>({ elementIds: [], bandId: null });
  readonly zoom = signal(1);
  readonly snap = signal(true);
  /** Designer: editing the report's dashboard instead of its bands. */
  readonly dashboardMode = signal(false);
  readonly data = signal<DataState>({ rows: [], fields: [], status: 'idle' });
  /** localStorage key the report is autosaved to; null = no autosave. */
  readonly persistKey = signal<string | null>(null);
  /** Data supplied by the host page, replacing the report's data source. */
  readonly dataOverride = signal<DataOverride | null>(null);
  /** Parameter values supplied by the host page (below values typed in the parameter bar). */
  readonly externalParams = signal<Record<string, unknown>>({});
  /**
   * Request headers supplied by the host page at run time (e.g. Authorization with the signed-in user's token): sent
   * with every data request, never saved in the report. Changing them doesn't reload the data by itself.
   */
  readonly requestHeaders = signal<Record<string, string>>({});
  /**
   * A report server (MyReport.AspNetCore) the report and its data come from. When set, the report's own data source is not
   * used: the server runs it (SQL, stored procedures, its connections) and sends the rows.
   */
  readonly server = signal<ServerSource | null>(null);
  /** The last report a server sent (null until one arrives). */
  readonly serverReport = signal<ReportDefinition | null>(null);
  /** Parameter values the server fixed (locked by a token or set by server rules). They win and can't be edited. */
  readonly lockedParams = signal<Record<string, unknown>>({});
  /** The server source whose report is loaded, and a load key to skip once (the reload caused by loading that report). */
  private serverReportFor: string | null = null;
  private skipKey: string | null = null;

  private readonly past = signal<ReportDefinition[]>([]);
  private readonly future = signal<ReportDefinition[]>([]);
  readonly canUndo = computed(() => this.past().length > 0);
  readonly canRedo = computed(() => this.future().length > 0);

  private readonly reloadToken = signal(0);
  /** Values typed in the preview's parameter bar (raw text), on top of host values and defaults. */
  readonly paramInput = signal<Record<string, unknown>>({});
  /** Effective, typed parameter values. */
  readonly params = computed(() => {
    const p = resolveParams(this.report(), { ...this.externalParams(), ...this.paramInput(), ...this.lockedParams() });
    // the document link for {ReportUrl}: the server's, or one the host passes as params['$ReportUrl']
    const url = this.reportUrl() ?? this.externalParams()[REPORT_URL_KEY];
    if (url) p[REPORT_URL_KEY] = url;
    return p;
  });
  /** This document's PDF link from the report server (ReportUrl). A new one comes with every run: not a reload reason. */
  readonly reportUrl = signal<string | undefined>(undefined);
  /** QR contents the report server made (a PDF inside the code, the data as JSON), by "mode:level". */
  readonly serverQr = signal<Record<string, string> | undefined>(undefined);
  /** The data source actually used: the report's own, or the host's override. */
  readonly effectiveDataSource = computed(() => overrideDataSource(this.report().dataSource, this.dataOverride()));
  /** Data source with {@Param} placeholders filled in; reloads when they change. */
  private readonly dsKey = computed(() => JSON.stringify(applyParamsToDataSource(this.effectiveDataSource(), this.params())));
  /** Parameter values sent to a report server: what the host and the user gave, typed where the report declares them. */
  private readonly serverParams = computed(() => {
    const all: Record<string, unknown> = { ...this.externalParams(), ...this.paramInput(), ...this.params() };
    for (const k of Object.keys(all)) if (k.startsWith('$')) delete all[k]; // the server's own values (ReportUrl)
    return all;
  });
  /** What the data depends on: the data source (browser) or the server request (server mode). */
  private readonly loadKey = computed(() => {
    const s = this.server();
    return s ? JSON.stringify({ server: s, params: this.serverParams() }) : 'ds:' + this.dsKey();
  });

  constructor() {
    // Autosave to the browser (only when a persist key is set).
    effect((onCleanup) => {
      const r = this.report();
      const key = this.persistKey();
      if (!key) return;
      const t = setTimeout(() => {
        try {
          localStorage.setItem(key, JSON.stringify(r));
        } catch {
          /* ignore */
        }
      }, 400);
      onCleanup(() => clearTimeout(t));
    });

    // (Re)load data whenever the data source definition (or the server request) changes.
    effect((onCleanup) => {
      const key = this.loadKey();
      this.reloadToken();
      untracked(() => {
        const server = this.server();
        if (server) {
          if (key === this.skipKey) {
            this.skipKey = null; // the report from the server just arrived with its data
            return;
          }
          this.loadServer(server, key, onCleanup);
          return;
        }
        const ds = JSON.parse(key.slice(3));
        if (!hasSource(ds)) {
          this.data.set({ rows: [], fields: [], status: 'idle' });
          return;
        }
        const ac = new AbortController();
        this.data.update((d) => ({ ...d, status: 'loading', error: undefined }));
        const t = setTimeout(() => {
          loadData(ds, ac.signal, this.requestHeaders())
            .then((res) => this.data.set({ rows: res.rows, fields: res.fields, status: 'ready', root: res.root, docFields: documentFields(res.root) }))
            .catch((e) => {
              if (!ac.signal.aborted) this.data.set({ rows: [], fields: [], status: 'error', error: String(e?.message ?? e) });
            });
        }, 300);
        onCleanup(() => {
          clearTimeout(t);
          ac.abort();
        });
      });
    });
  }

  private loadServer(server: ServerSource, key: string, onCleanup: (fn: () => void) => void): void {
    const id = JSON.stringify(server);
    const includeDefinition = this.serverReportFor !== id;
    const ac = new AbortController();
    this.data.update((d) => ({ ...d, status: 'loading', error: undefined }));
    const t = setTimeout(() => {
      loadFromServer(server, this.serverParams(), includeDefinition, ac.signal, this.requestHeaders())
        .then((res) => {
          if (res.report) {
            const def = validateReport(res.report);
            this.serverReportFor = id;
            this.load(def);
            this.serverReport.set(def);
          }
          if (res.locked && JSON.stringify(res.locked) !== JSON.stringify(this.lockedParams())) this.lockedParams.set(res.locked);
          if (res.report || res.locked) {
            // Loading the report changes the parameters, hence the load key: skip that one reload, the data is here.
            const next = this.loadKey();
            this.skipKey = next !== key ? next : null;
          }
          this.reportUrl.set(res.reportUrl);
          this.serverQr.set(res.qr);
          this.data.set({ rows: res.rows, fields: res.fields, status: 'ready', root: res.root, docFields: documentFields(res.root) });
        })
        .catch((e) => {
          if (!ac.signal.aborted) this.data.set({ rows: [], fields: [], status: 'error', error: String(e?.message ?? e) });
        });
    }, includeDefinition ? 0 : 300);
    onCleanup(() => {
      clearTimeout(t);
      ac.abort();
    });
  }

  /** Applies a change to a copy of the report. `history=false` for live drag updates (after `checkpoint()`). */
  update(recipe: (r: ReportDefinition) => void, history = true): void {
    const cur = this.report();
    const next = structuredClone(cur);
    recipe(next);
    if (history) {
      this.past.update((p) => [...p.slice(-HISTORY_LIMIT), cur]);
      this.future.set([]);
    }
    this.report.set(next);
    this.selection.update((s) => prune(next, s));
  }

  checkpoint(): void {
    const cur = this.report();
    this.past.update((p) => [...p.slice(-HISTORY_LIMIT), cur]);
    this.future.set([]);
  }

  undo(): void {
    const p = this.past();
    if (!p.length) return;
    const prev = p[p.length - 1];
    this.future.update((f) => [this.report(), ...f]);
    this.past.set(p.slice(0, -1));
    this.report.set(prev);
    this.selection.update((s) => prune(prev, s));
  }

  redo(): void {
    const [next, ...rest] = this.future();
    if (!next) return;
    this.past.update((p) => [...p, this.report()]);
    this.future.set(rest);
    this.report.set(next);
    this.selection.update((s) => prune(next, s));
  }

  load(r: ReportDefinition): void {
    this.report.set(r);
    this.past.set([]);
    this.future.set([]);
    this.selection.set({ elementIds: [], bandId: null });
  }

  /** Loads the report autosaved under `key` (if any) and keeps autosaving there. */
  restore(key: string): boolean {
    let ok = false;
    try {
      const saved = localStorage.getItem(key);
      if (saved) {
        this.load(JSON.parse(saved));
        ok = true;
      }
    } catch {
      /* ignore */
    }
    this.persistKey.set(key);
    return ok;
  }

  select(s: Selection): void {
    this.selection.set(s);
  }

  /**
   * Changes the drawing order of the selected elements inside their band (later = on top).
   * forward/backward step past the next overlapping element, like most drawing tools.
   */
  arrange(how: ArrangeHow): void {
    const ids = new Set(this.selection().elementIds);
    if (!ids.size) return;
    const cur = this.report();
    const changed = cur.bands.some((b) => {
      const next = arrangeList(b.elements, ids, how);
      return next.some((el, i) => el !== b.elements[i]);
    });
    if (!changed) return;
    this.update((r) => r.bands.forEach((b) => (b.elements = arrangeList(b.elements, ids, how))));
  }

  snapValue(v: number): number {
    return this.snap() ? Math.round(v / GRID) * GRID : Math.round(v);
  }

  reloadData(): void {
    this.reloadToken.update((n) => n + 1);
  }
}

/** Fetches a .report.json and checks it looks like a report definition. */
export async function fetchReport(path: string, signal?: AbortSignal): Promise<ReportDefinition> {
  const res = await fetch(path, { headers: { Accept: 'application/json' }, signal });
  if (!res.ok) throw new Error(`HTTP ${res.status} ${res.statusText} — ${path}`);
  return validateReport(await res.json());
}

export function validateReport(r: unknown): ReportDefinition {
  const def = r as ReportDefinition;
  if (!def || def.version !== 1 || !Array.isArray(def.bands)) throw new Error('Not a report definition (expected version 1 with bands)');
  return def;
}
