import { ChangeDetectionStrategy, Component, ElementRef, computed, effect, inject, input, signal, untracked, viewChild } from '@angular/core';
import type { DashboardSpec, DashboardTile, ReportElement } from '../../model/types';
import { filterRows } from '../../engine/parameters';
import { formatValue, renderTemplate } from '../../engine/expressions';
import { pivot, type Pivot } from '../../engine/crosstab';
import { mapPoints, type MapPoint } from '../../engine/map';
import {
  applyDrops,
  autoDashboard,
  dashContext,
  defaultDashboard,
  distinctValues,
  emptyState,
  gridOf,
  newTile,
  rowsForTile,
  tableCells,
  tileKind,
  tileText,
  togglePick,
  type DashTable,
  type DashboardState,
  type TileKind,
  type TilePick,
} from '../../engine/dashboard';
import { DesignerStore } from '../designer.store';
import { ChartViewComponent } from '../designer/graphics.components';
import { MapViewComponent } from '../designer/map-view.component';

interface Box {
  left: number;
  top: number;
  width: number;
  height: number;
}

interface TileView {
  tile: DashboardTile;
  kind: TileKind;
  /** Inner size of the content area (px). */
  inner: { w: number; h: number };
  text?: string;
  sub?: string;
  chartEl?: ReportElement;
  rows?: unknown[];
  table?: DashTable;
  pivot?: Pivot;
  pivotCells?: string[][];
  pivotRowTotals?: string[];
  pivotColTotals?: string[];
  pivotGrand?: string;
  mapEl?: ReportElement;
  points?: MapPoint[];
  pick?: TilePick;
}

const NO_FORMAT = { kind: 'none', decimals: 0, currency: '' } as const;
const PAD = 12;
const TITLE_H = 26;
const NARROW = 640;

/**
 * An interactive dashboard: the report's `dashboard` tiles over its data. Drop-down filters and clicks on charts or cross
 * tables filter every other tile; the data reloads every `refreshSeconds`. With `design`, tiles are selected, moved and
 * resized on the grid, and the toolbar adds tiles.
 */
@Component({
  selector: 'rpt-dashboard-view',
  standalone: true,
  imports: [ChartViewComponent, MapViewComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @if (spec(); as d) {
      @if (design()) {
        <div class="dash-tools">
          <span class="muted">Add tile:</span>
          <button (click)="add('kpi')" title="A big number: a total, count or average">▣ KPI</button>
          <button (click)="add('chart')">📊 Chart</button>
          <button (click)="add('table')">▦ Table</button>
          <button (click)="add('crosstab')">⊞ Cross table</button>
          <button (click)="add('map')">📍 Map</button>
          <button (click)="add('text')">T Text</button>
          <span class="sep"></span>
          <button (click)="rebuild()" title="Replace the tiles with a starter dashboard made from the data">✨ Auto-build</button>
          <span class="spacer"></span>
          <span class="muted">Drag a tile to move it, its corner to resize. Click it to edit its properties.</span>
        </div>
      }
      @if (d.filters.length || hasPicks() || d.refreshSeconds) {
        <div class="dash-filters">
          @for (f of d.filters; track $index) {
            @if (f.field) {
              <label>
                <span>{{ f.label || f.field }}</span>
                <select [value]="state().drops[f.field] || ''" (change)="setDrop(f.field, $any($event.target).value)">
                  <option value="">All</option>
                  @for (v of choices()[$index]; track v) {
                    <option [value]="v" [selected]="state().drops[f.field] === v">{{ v }}</option>
                  }
                </select>
              </label>
            }
          }
          @for (c of chips(); track c.id) {
            <span class="chip" [title]="c.values.join(', ')">{{ c.label }}: {{ c.values.length > 2 ? c.values.length + ' selected' : c.values.join(', ') }}
              <button class="link" title="Remove this filter" (click)="clearPick(c.id)">✕</button>
            </span>
          }
          @if (filtered()) {
            <button class="link" (click)="clearAll()">Clear filters</button>
          }
          <span class="spacer"></span>
          @if (d.refreshSeconds) {
            <span class="muted" title="The data reloads every {{ d.refreshSeconds }} s">⟳ {{ updated() }}</span>
          }
        </div>
      }
      <div class="dash-scroll" #scroll [style.background]="d.background || null" (pointerdown)="design() && deselect($event)">
        <div class="dash-grid" [class.design]="design()" [style.height.px]="height()" [style.background-size]="gridBg()">
          @for (v of views(); track v.tile.id) {
            @let b = box(v.tile);
            <div class="tile k-{{ v.kind }}" [class.sel]="isSelected(v.tile)" [style.left.px]="b.left" [style.top.px]="b.top" [style.width.px]="b.width" [style.height.px]="b.height"
                 (pointerdown)="down($event, v.tile, 'move')">
              @if (v.tile.title) {
                <div class="tile-title">{{ v.tile.title }}</div>
              }
              <div class="tile-body" [style.height.px]="v.inner.h">
                @switch (v.kind) {
                  @case ('kpi') {
                    <div class="kpi" [style.color]="v.tile.el.style.color" [style.font-size.px]="v.tile.el.style.fontSize" [style.font-family]="v.tile.el.style.fontFamily" [style.font-weight]="v.tile.el.style.bold ? 700 : 400" [style.text-align]="v.tile.el.style.align">{{ v.text }}</div>
                    @if (v.sub) { <div class="kpi-sub" [style.text-align]="v.tile.el.style.align">{{ v.sub }}</div> }
                  }
                  @case ('text') {
                    <div class="txt" [style.color]="v.tile.el.style.color" [style.font-size.px]="v.tile.el.style.fontSize" [style.font-family]="v.tile.el.style.fontFamily" [style.font-weight]="v.tile.el.style.bold ? 700 : 400" [style.font-style]="v.tile.el.style.italic ? 'italic' : null" [style.text-align]="v.tile.el.style.align" [style.justify-content]="vAlign(v.tile.el)">{{ v.text }}</div>
                  }
                  @case ('chart') {
                    <div class="chart-box" (pointerdown)="noteMulti($event)">
                      <rpt-chart-view [el]="v.chartEl!" [rows]="$any(v.rows)" [interactive]="!design()" [selected]="v.pick?.values ?? []" (pick)="pick(v.tile, 'chart', $event)" />
                    </div>
                  }
                  @case ('table') {
                    @let t = v.table!;
                    @let spec = v.tile.el.table!;
                    <div class="tbl-wrap">
                      <table [style.font-size.px]="v.tile.el.style.fontSize" [style.font-family]="v.tile.el.style.fontFamily" [style.--grid]="spec.gridColor">
                        @if (spec.showHeader) {
                          <thead><tr>@for (h of t.header; track $index) { <th [style.background]="spec.headerBackground" [style.color]="spec.headerColor" [style.text-align]="t.aligns[$index]">{{ h }}</th> }</tr></thead>
                        }
                        <tbody>
                          @for (r of t.rows; track $index; let odd = $odd) {
                            <tr [style.background]="odd && spec.stripeBackground !== 'transparent' ? spec.stripeBackground : null">
                              @for (c of r; track $index) { <td [style.text-align]="t.aligns[$index]">{{ c }}</td> }
                            </tr>
                          }
                        </tbody>
                        @if (t.footer) {
                          <tfoot><tr>@for (f of t.footer; track $index) { <td [style.text-align]="t.aligns[$index]">{{ f }}</td> }</tr></tfoot>
                        }
                      </table>
                      @if (t.more) { <div class="more">Showing the first {{ t.rows.length }} of {{ t.rows.length + t.more }} rows</div> }
                    </div>
                  }
                  @case ('crosstab') {
                    @let p = v.pivot!;
                    @let x = v.tile.el.crosstab!;
                    <div class="tbl-wrap" (pointerdown)="noteMulti($event)">
                      <table class="xt" [style.font-size.px]="v.tile.el.style.fontSize" [style.font-family]="v.tile.el.style.fontFamily" [style.--grid]="x.gridColor">
                        <thead><tr>
                          <th [style.background]="x.headerBackground" [style.color]="x.headerColor">{{ x.cornerText || (x.rowField + ' / ' + x.columnField) }}</th>
                          @for (ck of p.colKeys; track ck) {
                            <th class="pickable" [class.on]="picked(v, 'col', ck)" [class.off]="dimmed(v, 'col', ck)" [style.background]="x.headerBackground" [style.color]="x.headerColor" (click)="pick(v.tile, 'col', ck)">{{ ck }}</th>
                          }
                          @if (x.showRowTotals) { <th [style.background]="x.headerBackground" [style.color]="x.headerColor">Total</th> }
                        </tr></thead>
                        <tbody>
                          @for (rk of p.rowKeys; track rk; let i = $index; let odd = $odd) {
                            <tr [style.background]="odd && x.stripeBackground !== 'transparent' ? x.stripeBackground : null" [class.off]="dimmed(v, 'row', rk)">
                              <th class="pickable rk" [class.on]="picked(v, 'row', rk)" (click)="pick(v.tile, 'row', rk)">{{ rk }}</th>
                              @for (c of v.pivotCells![i]; track $index) { <td>{{ c }}</td> }
                              @if (x.showRowTotals) { <td class="tot">{{ v.pivotRowTotals![i] }}</td> }
                            </tr>
                          }
                        </tbody>
                        @if (x.showColumnTotals) {
                          <tfoot><tr>
                            <th class="rk">Total</th>
                            @for (c of v.pivotColTotals!; track $index) { <td>{{ c }}</td> }
                            @if (x.showRowTotals) { <td>{{ v.pivotGrand }}</td> }
                          </tr></tfoot>
                        }
                      </table>
                    </div>
                  }
                  @case ('map') {
                    <div class="map-box"><rpt-map-view [el]="v.mapEl!" [points]="v.points ?? []" [design]="design()" /></div>
                  }
                }
              </div>
              @if (design() && isSelected(v.tile)) {
                <button class="tile-del" title="Remove tile (Delete)" (pointerdown)="$event.stopPropagation()" (click)="remove(v.tile)">✕</button>
                <span class="tile-resize" title="Drag to resize" (pointerdown)="down($event, v.tile, 'resize')"></span>
              }
            </div>
          }
          @if (!d.tiles.length) {
            <div class="dash-empty">{{ design() ? 'Add tiles with the buttons above, or ✨ Auto-build a dashboard from the data.' : 'This dashboard has no tiles yet.' }}</div>
          }
        </div>
      </div>
    } @else if (design()) {
      <div class="dash-start">
        <h3>Dashboard</h3>
        <p class="muted">A dashboard shows the report's data as tiles: big numbers, charts, tables, cross tables and maps.<br />
          Viewers filter it with drop-downs and by clicking bars, slices or table headers; it can reload its data on a timer.</p>
        <div class="btns">
          <button class="primary" [disabled]="!store.data().rows.length" (click)="create(true)">✨ Build from the data</button>
          <button (click)="create(false)">Start empty</button>
        </div>
        @if (!store.data().rows.length) { <p class="hint">Load data first (Data source…) to build a dashboard from it.</p> }
      </div>
    }
  `,
  styles: `
    :host { display: flex; flex-direction: column; min-height: 0; min-width: 0; flex: 1; background: var(--bg); }
    .dash-tools, .dash-filters { display: flex; align-items: center; gap: 6px; padding: 6px 12px; background: var(--panel); border-bottom: 1px solid var(--border); flex-wrap: wrap; }
    .dash-filters label { display: inline-flex; align-items: center; gap: 6px; }
    .dash-filters label span { color: var(--muted); }
    .dash-filters select { max-width: 200px; }
    .chip { display: inline-flex; align-items: center; gap: 2px; background: var(--accent-soft); border: 1px solid var(--accent); border-radius: 12px; padding: 1px 4px 1px 10px; font-size: 12px; }
    .dash-scroll { flex: 1; overflow: auto; padding: ${PAD}px; position: relative; }
    .dash-grid { position: relative; min-height: 100%; }
    .dash-grid.design { background-image: linear-gradient(to right, rgba(47,111,222,.07) 1px, transparent 1px), linear-gradient(to bottom, rgba(47,111,222,.07) 1px, transparent 1px); }
    .tile { position: absolute; background: #fff; border: 1px solid var(--border); border-radius: 8px; box-shadow: 0 1px 3px rgba(20,30,50,.08); padding: ${PAD}px; display: flex; flex-direction: column; overflow: hidden; }
    .design .tile { cursor: move; }
    .tile.sel { outline: 2px solid var(--accent); outline-offset: 1px; }
    .tile-title { font-weight: 600; font-size: 13px; color: var(--text); height: ${TITLE_H}px; line-height: 18px; white-space: nowrap; overflow: hidden; text-overflow: ellipsis; flex-shrink: 0; }
    .tile-body { position: relative; flex-shrink: 0; min-height: 0; }
    .kpi { line-height: 1.1; white-space: nowrap; overflow: hidden; text-overflow: ellipsis; padding-top: 2px; }
    .kpi-sub { color: var(--muted); font-size: 12px; margin-top: 4px; }
    .k-kpi .tile-body { display: flex; flex-direction: column; justify-content: center; }
    .txt { display: flex; flex-direction: column; height: 100%; white-space: pre-wrap; overflow: hidden; }
    .chart-box, .map-box { position: absolute; inset: 0; }
    .map-box { border-radius: 4px; overflow: hidden; }
    .tbl-wrap { position: absolute; inset: 0; overflow: auto; }
    table { border-collapse: collapse; width: 100%; }
    th, td { padding: 4px 8px; border-bottom: 1px solid var(--grid, #e3e7ed); white-space: nowrap; }
    thead th { position: sticky; top: 0; z-index: 1; font-weight: 600; }
    tfoot td, tfoot th { font-weight: 700; border-top: 2px solid var(--grid, #c9d1dd); background: #fff; position: sticky; bottom: 0; }
    .xt td { text-align: right; }
    .xt th.rk { text-align: left; font-weight: 600; background: inherit; }
    .xt .tot { font-weight: 600; }
    .pickable { cursor: pointer; }
    .pickable:hover { text-decoration: underline; }
    .pickable.on { box-shadow: inset 0 -3px 0 #eda100; }
    .off { opacity: .35; }
    .more { color: var(--muted); font-size: 11.5px; padding: 4px 2px; }
    .design .tile-body { pointer-events: none; }
    .tile-del { position: absolute; top: 4px; right: 4px; padding: 0 6px; font-size: 12px; z-index: 3; }
    .tile-resize { position: absolute; right: 0; bottom: 0; width: 16px; height: 16px; cursor: nwse-resize; z-index: 3; background: linear-gradient(135deg, transparent 50%, var(--accent) 50%); border-bottom-right-radius: 8px; }
    .dash-empty { position: absolute; inset: 40px 0 auto; text-align: center; color: var(--muted); }
    .dash-start { margin: 48px auto; max-width: 520px; text-align: center; padding: 24px; background: var(--panel); border: 1px solid var(--border); border-radius: 8px; }
    .dash-start .btns { display: flex; gap: 8px; justify-content: center; margin-top: 12px; }
  `,
})
export class DashboardViewComponent {
  protected readonly store = inject(DesignerStore);
  /** Designer: select, move and resize tiles; filters still work, chart clicks don't. */
  readonly design = input(false);

  private readonly scroll = viewChild<ElementRef<HTMLElement>>('scroll');
  protected readonly state = signal<DashboardState>(emptyState());
  private readonly width = signal(1000);
  private readonly lastUpdated = signal<Date | null>(null);
  /** The tile being dragged, at its preview cell. */
  private readonly ghost = signal<{ id: string; x: number; y: number; w: number; h: number } | null>(null);
  private multi = false;

  protected readonly spec = computed(() => this.store.report().dashboard ?? null);
  private readonly grid = computed(() => gridOf(this.spec() ?? defaultDashboard()));
  /** The report's rows after its own filter and parameters. */
  private readonly baseRows = computed(() => filterRows(this.store.report(), this.store.data().rows, this.store.params()));
  private readonly narrow = computed(() => !this.design() && this.width() < NARROW);
  private readonly colW = computed(() => {
    const { columns, gap } = this.grid();
    return Math.max(10, (this.width() - gap * (columns - 1)) / columns);
  });

  /** Tile → box in px. Narrow screens stack the tiles in one column (reading order). */
  private readonly boxes = computed(() => {
    const d = this.spec();
    const out = new Map<string, Box>();
    if (!d) return out;
    const { rowHeight, gap } = this.grid();
    const g = this.ghost();
    if (this.narrow()) {
      let top = 0;
      for (const t of [...d.tiles].sort((a, b) => a.y - b.y || a.x - b.x)) {
        const height = t.h * rowHeight + (t.h - 1) * gap;
        out.set(t.id, { left: 0, top, width: this.width(), height });
        top += height + gap;
      }
      return out;
    }
    const cw = this.colW();
    for (const t0 of d.tiles) {
      const t = g && g.id === t0.id ? g : t0;
      out.set(t0.id, { left: t.x * (cw + gap), top: t.y * (rowHeight + gap), width: t.w * cw + (t.w - 1) * gap, height: t.h * rowHeight + (t.h - 1) * gap });
    }
    return out;
  });

  protected readonly height = computed(() => {
    let h = 0;
    for (const b of this.boxes().values()) h = Math.max(h, b.top + b.height);
    return h + (this.design() ? this.grid().rowHeight * 2 : 0);
  });
  protected readonly gridBg = computed(() => `${this.colW() + this.grid().gap}px ${this.grid().rowHeight + this.grid().gap}px`);

  /** Every tile's content over its rows (drag previews only move boxes: contents are not recomputed). */
  protected readonly views = computed<TileView[]>(() => {
    const d = this.spec();
    if (!d) return [];
    const rows = this.baseRows();
    const state = this.state();
    const params = this.store.params();
    const name = this.store.report().name;
    const root = this.store.data().root;
    const sizes = this.innerSizes();
    return d.tiles.map((tile) => {
      const kind = tileKind(tile);
      const own = rowsForTile(d, rows, state, tile.id);
      const ctx = dashContext(own, params, name, root);
      const inner = sizes.get(tile.id) ?? { w: 100, h: 100 };
      const v: TileView = { tile, kind, inner, pick: state.picks[tile.id] };
      try {
        switch (kind) {
          case 'kpi':
            v.text = tileText(tile.el, ctx);
            v.sub = tile.subtitle ? renderTemplate(tile.subtitle, ctx, NO_FORMAT) : '';
            break;
          case 'text':
            v.text = tileText(tile.el, ctx);
            break;
          case 'chart':
            v.chartEl = { ...tile.el, w: inner.w, h: inner.h };
            v.rows = own;
            break;
          case 'table':
            v.table = tableCells(tile.el, ctx);
            break;
          case 'crosstab': {
            const x = tile.el.crosstab!;
            const p = pivot(tile.el, own);
            const f = (n: number | null) => (n == null ? '' : formatValue(n, x.valueFormat));
            v.pivot = p;
            v.pivotCells = p.cells.map((r) => r.map(f));
            v.pivotRowTotals = p.rowTotals.map(f);
            v.pivotColTotals = p.colTotals.map(f);
            v.pivotGrand = f(p.grandTotal);
            break;
          }
          case 'map':
            v.mapEl = { ...tile.el, w: inner.w, h: inner.h };
            v.points = mapPoints(tile.el.map!, own, ctx);
            break;
        }
      } catch (e) {
        v.kind = 'text';
        v.text = '#ERR ' + ((e as Error)?.message ?? e);
      }
      return v;
    });
  });

  /** Content sizes from the committed layout (not the drag preview), so dragging doesn't redraw charts. */
  private readonly innerSizes = computed(() => {
    const d = this.spec();
    const out = new Map<string, { w: number; h: number }>();
    if (!d) return out;
    const { rowHeight, gap } = this.grid();
    const cw = this.colW();
    for (const t of d.tiles) {
      const width = this.narrow() ? this.width() : t.w * cw + (t.w - 1) * gap;
      const height = t.h * rowHeight + (t.h - 1) * gap;
      out.set(t.id, { w: Math.max(20, Math.floor(width - 2 * PAD - 2)), h: Math.max(20, Math.floor(height - 2 * PAD - 2 - (t.title ? TITLE_H : 0))) });
    }
    return out;
  });

  /** Drop-down choices: each filter offers the values left by the other drop-downs. */
  protected readonly choices = computed(() => {
    const d = this.spec();
    if (!d) return [];
    const rows = this.baseRows();
    const st = this.state();
    return d.filters.map((f) => {
      const others = { ...st, drops: { ...st.drops, [f.field]: '' } };
      return f.field ? distinctValues(applyDrops(rows, others), f.field) : [];
    });
  });

  protected readonly chips = computed(() => {
    const d = this.spec();
    return Object.entries(this.state().picks).map(([id, p]) => {
      const t = d?.tiles.find((x) => x.id === id);
      const x = t?.el.crosstab;
      const label = p.by === 'row' ? x?.rowField : p.by === 'col' ? x?.columnField : t?.el.chart?.categoryField || t?.el.chart?.title;
      return { id, label: label || t?.title || 'Filter', values: p.values };
    });
  });
  protected readonly hasPicks = computed(() => Object.keys(this.state().picks).length > 0);
  protected readonly filtered = computed(() => this.hasPicks() || Object.values(this.state().drops).some((v) => v));
  protected readonly updated = computed(() => {
    const t = this.lastUpdated();
    return t ? 'updated ' + t.toLocaleTimeString() : 'loading…';
  });

  constructor() {
    // The tiles fill the scroll box's width (without its scrollbar); the box comes and goes with the dashboard.
    effect((onCleanup) => {
      const el = this.scroll()?.nativeElement;
      if (!el) return;
      const ro = new ResizeObserver(() => this.width.set(Math.max(200, el.clientWidth - 2 * PAD)));
      ro.observe(el);
      onCleanup(() => ro.disconnect());
    });

    // Auto-refresh (viewer only): reload the data every refreshSeconds while the page is visible.
    effect((onCleanup) => {
      const secs = this.spec()?.refreshSeconds ?? 0;
      if (this.design() || !(secs > 0)) return;
      const t = setInterval(() => {
        if (!document.hidden && this.store.data().status !== 'loading') this.store.reloadData();
      }, Math.max(5, secs) * 1000);
      onCleanup(() => clearInterval(t));
    });
    effect(() => {
      if (this.store.data().status === 'ready') untracked(() => this.lastUpdated.set(new Date()));
    });
    // Filters on fields or tiles that are gone are dropped.
    effect(() => {
      const d = this.spec();
      untracked(() => {
        const st = this.state();
        const ids = new Set(d?.tiles.map((t) => t.id) ?? []);
        if (Object.keys(st.picks).some((id) => !ids.has(id))) {
          const picks = Object.fromEntries(Object.entries(st.picks).filter(([id]) => ids.has(id)));
          this.state.set({ ...st, picks });
        }
      });
    });
  }

  protected box(t: DashboardTile): Box {
    return this.boxes().get(t.id) ?? { left: 0, top: 0, width: 100, height: 100 };
  }

  protected vAlign(el: ReportElement): string {
    return el.style.vAlign === 'top' ? 'flex-start' : el.style.vAlign === 'bottom' ? 'flex-end' : 'center';
  }

  // --- Filters ----------------------------------------------------------------------------------

  protected setDrop(field: string, value: string): void {
    this.state.update((s) => ({ ...s, drops: { ...s.drops, [field]: value } }));
  }

  /** Ctrl/Shift-click adds to a tile's selection instead of replacing it. */
  protected noteMulti(e: PointerEvent): void {
    this.multi = e.ctrlKey || e.metaKey || e.shiftKey;
  }

  protected pick(tile: DashboardTile, by: TilePick['by'], value: string): void {
    if (this.design()) return;
    this.state.update((s) => togglePick(s, tile.id, by, value, this.multi));
  }

  protected picked(v: TileView, by: TilePick['by'], value: string): boolean {
    return !!v.pick && v.pick.by === by && v.pick.values.includes(value);
  }

  protected dimmed(v: TileView, by: TilePick['by'], value: string): boolean {
    return !!v.pick && v.pick.by === by && !v.pick.values.includes(value);
  }

  protected clearPick(id: string): void {
    this.state.update((s) => {
      const picks = { ...s.picks };
      delete picks[id];
      return { ...s, picks };
    });
  }

  protected clearAll(): void {
    this.state.set(emptyState());
  }

  // --- Design -----------------------------------------------------------------------------------

  protected isSelected(t: DashboardTile): boolean {
    return this.design() && this.store.selection().elementIds.includes(t.el.id);
  }

  protected deselect(e: PointerEvent): void {
    if (e.target === e.currentTarget || (e.target as HTMLElement).classList.contains('dash-grid')) this.store.select({ elementIds: [], bandId: null });
  }

  protected create(fromData: boolean): void {
    const fields = this.store.data().fields;
    const d = fromData ? autoDashboard(fields, this.store.data().rows) : defaultDashboard();
    this.store.update((r) => (r.dashboard = d));
  }

  protected rebuild(): void {
    if (this.spec()?.tiles.length && !confirm('Replace all tiles with a dashboard built from the data?')) return;
    this.create(true);
  }

  protected add(kind: TileKind): void {
    const d = this.spec();
    if (!d) return;
    const t = newTile(kind, this.store.data().fields, d);
    this.store.update((r) => r.dashboard!.tiles.push(t));
    this.store.select({ elementIds: [t.el.id], bandId: null });
  }

  protected remove(t: DashboardTile): void {
    this.store.update((r) => (r.dashboard!.tiles = r.dashboard!.tiles.filter((x) => x.id !== t.id)));
  }

  /** Move (drag the tile) or resize (drag the corner), snapping to grid cells; one undo step on release. */
  protected down(e: PointerEvent, tile: DashboardTile, mode: 'move' | 'resize'): void {
    if (!this.design() || e.button !== 0) return;
    e.stopPropagation();
    e.preventDefault();
    this.store.select({ elementIds: [tile.el.id], bandId: null });
    const { columns, rowHeight, gap } = this.grid();
    const cw = this.colW() + gap;
    const rh = rowHeight + gap;
    const start = { px: e.clientX, py: e.clientY, x: tile.x, y: tile.y, w: tile.w, h: tile.h };
    const move = (ev: PointerEvent) => {
      const dx = Math.round((ev.clientX - start.px) / cw);
      const dy = Math.round((ev.clientY - start.py) / rh);
      const g =
        mode === 'move'
          ? { id: tile.id, x: Math.max(0, Math.min(columns - start.w, start.x + dx)), y: Math.max(0, start.y + dy), w: start.w, h: start.h }
          : { id: tile.id, x: start.x, y: start.y, w: Math.max(1, Math.min(columns - start.x, start.w + dx)), h: Math.max(1, start.h + dy) };
      this.ghost.set(g);
    };
    const up = () => {
      window.removeEventListener('pointermove', move);
      window.removeEventListener('pointerup', up);
      const g = this.ghost();
      this.ghost.set(null);
      if (g && (g.x !== tile.x || g.y !== tile.y || g.w !== tile.w || g.h !== tile.h))
        this.store.update((r) => {
          const t = r.dashboard?.tiles.find((x) => x.id === tile.id);
          if (t) Object.assign(t, { x: g.x, y: g.y, w: g.w, h: g.h });
        });
    };
    window.addEventListener('pointermove', move);
    window.addEventListener('pointerup', up);
  }
}

/** Removes a report's dashboard tiles whose element ids are given (designer Delete key). */
export function removeTiles(d: DashboardSpec | undefined, ids: string[]): void {
  if (d) d.tiles = d.tiles.filter((t) => !ids.includes(t.el.id));
}
