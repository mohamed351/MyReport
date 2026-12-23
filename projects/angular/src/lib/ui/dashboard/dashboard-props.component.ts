import { ChangeDetectionStrategy, Component, computed, inject, input } from '@angular/core';
import { FormsModule } from '@angular/forms';
import type { DashboardSpec, DashboardTile } from '../../model/types';
import { gridOf, tileKind } from '../../engine/dashboard';
import { DesignerStore } from '../designer.store';
import { ColorInputComponent } from '../properties/color-input.component';

/** Dashboard settings: grid, refresh, background and the drop-down filters. */
@Component({
  selector: 'rpt-dashboard-props',
  standalone: true,
  imports: [FormsModule, ColorInputComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <h3>Dashboard</h3>
    @if (spec(); as d) {
      @let g = grid();
      <section>
        <h4>Grid</h4>
        <div class="grid2">
          <label class="prop-row"><span>Columns</span>
            <div class="prop-value"><input type="number" min="1" max="48" [ngModel]="g.columns" (ngModelChange)="num($event, setColumns)" /></div>
          </label>
          <label class="prop-row"><span>Row px</span>
            <div class="prop-value"><input type="number" min="24" max="600" [ngModel]="g.rowHeight" (ngModelChange)="num($event, setRowHeight)" /></div>
          </label>
          <label class="prop-row"><span>Gap px</span>
            <div class="prop-value"><input type="number" min="0" max="64" [ngModel]="g.gap" (ngModelChange)="num($event, setGap)" /></div>
          </label>
        </div>
        <div class="prop-row"><span>Background</span>
          <div class="prop-value"><rpt-color-input [value]="d.background || 'transparent'" (valueChange)="edit(setBackground($event))" /></div>
        </div>
      </section>
      <section>
        <h4>Auto-refresh</h4>
        <label class="prop-row" title="Reload the data on a timer while the dashboard is open (0 = off)"><span>Every</span>
          <div class="prop-value">
            <select [ngModel]="'' + (d.refreshSeconds || 0)" (ngModelChange)="edit(setRefresh(+$event))">
              @for (s of refreshChoices; track s.v) { <option [value]="'' + s.v">{{ s.label }}</option> }
            </select>
          </div>
        </label>
      </section>
      <section>
        <h4>Filters <button class="small" (click)="addFilter()">+ Add</button></h4>
        @for (f of d.filters; track $index; let i = $index) {
          <div class="prop-row">
            <span>Field</span>
            <div class="prop-value">
              <input list="field-names" placeholder="Field" [ngModel]="f.field" (ngModelChange)="edit(setFilter(i, 'field', $event))" />
              <button class="link danger" title="Remove" (click)="edit(removeFilter(i))">✕</button>
            </div>
          </div>
          <label class="prop-row"><span>Caption</span>
            <div class="prop-value"><input [placeholder]="f.field || 'Caption'" [ngModel]="f.label ?? ''" (ngModelChange)="edit(setFilter(i, 'label', $event))" /></div>
          </label>
        } @empty {
          <p class="hint">Drop-downs above the tiles, e.g. Country or Year. Viewers can also click a bar, a slice or a cross-table header to filter the other tiles.</p>
        }
      </section>
      <section>
        <button class="danger" (click)="removeDashboard()">Remove dashboard</button>
      </section>
    }
  `,
})
export class DashboardPropsComponent {
  protected readonly store = inject(DesignerStore);
  protected readonly spec = computed(() => this.store.report().dashboard ?? null);
  protected readonly grid = computed(() => gridOf(this.spec()!));
  protected readonly refreshChoices = [
    { v: 0, label: 'Off' },
    { v: 10, label: '10 seconds' },
    { v: 30, label: '30 seconds' },
    { v: 60, label: '1 minute' },
    { v: 300, label: '5 minutes' },
    { v: 900, label: '15 minutes' },
    { v: 3600, label: '1 hour' },
  ];

  protected edit(fn: (d: DashboardSpec) => void): void {
    this.store.update((r) => r.dashboard && fn(r.dashboard));
  }
  protected num(v: number | null, fn: (n: number) => (d: DashboardSpec) => void): void {
    if (v != null && Number.isFinite(v)) this.edit(fn(v));
  }
  protected setColumns = (n: number) => (d: DashboardSpec) => {
    const c = Math.max(1, Math.min(48, Math.round(n)));
    d.columns = c;
    for (const t of d.tiles) {
      t.w = Math.min(t.w, c);
      t.x = Math.min(t.x, c - t.w);
    }
  };
  protected setRowHeight = (n: number) => (d: DashboardSpec) => (d.rowHeight = Math.max(24, Math.min(600, Math.round(n))));
  protected setGap = (n: number) => (d: DashboardSpec) => (d.gap = Math.max(0, Math.min(64, Math.round(n))));
  protected setBackground = (c: string) => (d: DashboardSpec) => (d.background = c === 'transparent' ? undefined : c);
  protected setRefresh = (s: number) => (d: DashboardSpec) => (d.refreshSeconds = s || undefined);
  protected setFilter = (i: number, k: 'field' | 'label', v: string) => (d: DashboardSpec) => {
    const f = d.filters[i];
    if (f) f[k] = v;
  };
  protected removeFilter = (i: number) => (d: DashboardSpec) => d.filters.splice(i, 1);

  protected addFilter(): void {
    const used = new Set(this.spec()?.filters.map((f) => f.field));
    const field = this.store.data().fields.find((f) => f.type === 'string' && !used.has(f.name))?.name ?? '';
    this.edit((d) => d.filters.push({ field }));
  }

  protected removeDashboard(): void {
    if (!confirm('Remove the dashboard and all its tiles? (Undo brings it back.)')) return;
    this.store.update((r) => delete r.dashboard);
  }
}

/** A tile's caption and grid cell (its content is edited with the element properties below). */
@Component({
  selector: 'rpt-tile-props',
  standalone: true,
  imports: [FormsModule],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @let t = tile();
    <section>
      <h4>Tile</h4>
      <label class="prop-row"><span>Title</span>
        <div class="prop-value"><input [ngModel]="t.title ?? ''" placeholder="Caption (empty = none)" (ngModelChange)="edit(setTitle($event))" /></div>
      </label>
      @if (kind() === 'kpi') {
        <label class="prop-row" title="A small line under the number, e.g. {count()} orders"><span>Subtitle</span>
          <div class="prop-value"><input [ngModel]="t.subtitle ?? ''" placeholder="e.g. {count()} orders" (ngModelChange)="edit(setSubtitle($event))" /></div>
        </label>
      }
      <div class="grid2">
        <label class="prop-row"><span>Column</span>
          <div class="prop-value"><input type="number" min="0" [ngModel]="t.x" (ngModelChange)="num($event, 'x')" /></div>
        </label>
        <label class="prop-row"><span>Row</span>
          <div class="prop-value"><input type="number" min="0" [ngModel]="t.y" (ngModelChange)="num($event, 'y')" /></div>
        </label>
        <label class="prop-row"><span>Width</span>
          <div class="prop-value"><input type="number" min="1" [ngModel]="t.w" (ngModelChange)="num($event, 'w')" /></div>
        </label>
        <label class="prop-row"><span>Height</span>
          <div class="prop-value"><input type="number" min="1" [ngModel]="t.h" (ngModelChange)="num($event, 'h')" /></div>
        </label>
      </div>
      @if (kind() === 'kpi') {
        <p class="hint">The number is the Text below: a formula over the filtered rows, e.g. <code>{{ '{' }}sum(Amount){{ '}' }}</code>, <code>{{ '{' }}avg(Price){{ '}' }}</code>, <code>{{ '{' }}count(){{ '}' }}</code>. Set Format to Number or Currency.</p>
      }
    </section>
  `,
})
export class TilePropsComponent {
  private readonly store = inject(DesignerStore);
  readonly tile = input.required<DashboardTile>();
  protected readonly kind = computed(() => tileKind(this.tile()));

  protected edit(fn: (t: DashboardTile, d: DashboardSpec) => void): void {
    const id = this.tile().id;
    this.store.update((r) => {
      const t = r.dashboard?.tiles.find((x) => x.id === id);
      if (t) fn(t, r.dashboard!);
    });
  }
  protected setTitle = (v: string) => (t: DashboardTile) => (t.title = v);
  protected setSubtitle = (v: string) => (t: DashboardTile) => (t.subtitle = v || undefined);
  protected num(v: number | null, k: 'x' | 'y' | 'w' | 'h'): void {
    if (v == null || !Number.isFinite(v)) return;
    this.edit((t, d) => {
      const cols = gridOf(d).columns;
      const n = Math.round(v);
      if (k === 'x') t.x = Math.max(0, Math.min(cols - t.w, n));
      else if (k === 'w') t.w = Math.max(1, Math.min(cols - t.x, n));
      else if (k === 'y') t.y = Math.max(0, n);
      else t.h = Math.max(1, n);
    });
  }
}
