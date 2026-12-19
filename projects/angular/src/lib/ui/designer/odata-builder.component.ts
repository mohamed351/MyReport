import { ChangeDetectionStrategy, Component, computed, effect, input, output, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import type { DataSourceDef } from '../../model/types';
import type { FieldType } from '../../engine/dataSources';
import { entityTypeOf, loadODataMetadata, resolvePath, type EdmEntityType, type ODataMetadata } from '../../engine/odataMetadata';
import {
  OPERATORS,
  buildQuery,
  parseFilter,
  parseOrderby,
  parseSelectExpand,
  type FilterOp,
  type ODataFilter,
  type ODataQuerySpec,
  type ODataSort,
} from '../../engine/odataQuery';

/** One row of the field tree. */
interface TreeRow {
  /** "name", "department/name", or the nav path itself for a navigation row. */
  path: string;
  label: string;
  depth: number;
  kind: FieldType | 'nav' | 'list';
  type: string;
  key?: boolean;
}

/** A field that can be filtered or sorted on. */
interface FieldOption {
  path: string;
  label: string;
  kind: FieldType;
}

/** How deep the field tree follows navigation properties (department/manager/name = 2). */
const MAX_DEPTH = 2;

const KIND_ICON: Record<string, string> = { string: 'Ab', number: '#', date: '📅', boolean: '✓', object: '{}', nav: '→', list: '[ ]' };

/**
 * Builds an OData query from the service's $metadata: pick the entity set, tick fields (including fields
 * of related entities), add filters and sorting. It writes the usual $select/$expand/$filter/$orderby text
 * into the data source, and reads it back when the dialog reopens. Queries it can't represent stay as
 * text and can still be edited under "Query text".
 */
@Component({
  selector: 'rpt-odata-builder',
  standalone: true,
  imports: [FormsModule],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="ob-meta">
      @if (scanning()) {
        <span class="muted">Reading $metadata…</span>
      } @else if (md()) {
        <span class="ok">OData v{{ md()!.version }} · {{ md()!.entitySets.length }} entity sets</span>
      } @else if (scanError()) {
        <span class="error">{{ scanError() }}</span>
      } @else {
        <span class="muted">Scan the service to build the query visually.</span>
      }
      <button class="small" [disabled]="!ds().url.trim()" (click)="scan()">{{ md() ? 'Rescan' : 'Scan metadata' }}</button>
    </div>

    @if (md(); as m) {
      <label class="field">
        Entity set
        <select [ngModel]="ds().entitySet" (ngModelChange)="pickSet($event)">
          @if (!ds().entitySet) {
            <option value="">Choose…</option>
          }
          @for (s of m.entitySets; track s.name) {
            <option [value]="s.name">{{ s.name }}</option>
          }
        </select>
      </label>

      @if (type()) {
        <div class="ob-grid">
          <section class="ob-panel">
            <div class="ob-head">
              <b>Fields</b>
              <span class="ob-head-actions">
                <button class="link" (click)="selectAll()">All</button>
                <button class="link" (click)="setSelect([])">None</button>
              </span>
            </div>
            @if (custom().select) {
              <div class="ob-warn">Fields were written by hand (see Query text). Ticking a field here replaces them.</div>
            }
            <div class="ob-tree">
              @for (r of tree(); track r.path) {
                <div class="ob-node" [style.padding-left.px]="6 + r.depth * 16" [class.ob-list]="r.kind === 'list'">
                  @if (r.kind === 'nav') {
                    <button class="ob-twisty" (click)="toggleOpen(r.path)">{{ open().has(r.path) ? '▾' : '▸' }}</button>
                    <input type="checkbox" [checked]="navState(r.path) === 'all'" [indeterminate]="navState(r.path) === 'some'" (change)="toggleNav(r.path)" />
                    <span class="ob-name" (click)="toggleOpen(r.path)">{{ r.label }}</span>
                    <span class="ob-type">{{ icon(r.kind) }}</span>
                  } @else if (r.kind === 'list') {
                    <span class="ob-twisty"></span>
                    <span class="ob-name" title="A list of related records. Reports show one row per record, so lists can't be report fields.">{{ r.label }}</span>
                    <span class="ob-type">{{ icon(r.kind) }}</span>
                  } @else {
                    <span class="ob-twisty"></span>
                    <label class="ob-check">
                      <input type="checkbox" [checked]="selected().has(r.path)" (change)="toggleField(r.path)" />
                      <span class="ob-name">{{ r.label }}</span>
                      @if (r.key) {
                        <span class="ob-key" title="Key">🔑</span>
                      }
                    </label>
                    <span class="ob-type" [title]="r.type">{{ icon(r.kind) }}</span>
                  }
                </div>
              }
            </div>
            <div class="muted ob-foot">{{ spec().select.length ? spec().select.length + ' selected' : 'Nothing ticked = all fields' }}</div>
          </section>

          <div class="ob-side">
            <section class="ob-panel">
              <div class="ob-head">
                <b>Filters</b>
                @if (spec().filters.length > 1) {
                  <select class="ob-match" [ngModel]="spec().match" (ngModelChange)="patch({ match: $event })">
                    <option value="all">Match all</option>
                    <option value="any">Match any</option>
                  </select>
                }
              </div>
              @if (custom().filter) {
                <div class="ob-warn">The filter was written by hand (see Query text). Adding a filter here replaces it.</div>
              }
              @for (f of spec().filters; track $index; let i = $index) {
                <div class="ob-row">
                  <select [ngModel]="f.field" (ngModelChange)="setFilter(i, { field: $event })">
                    @for (o of fieldOptions(); track o.path) {
                      <option [value]="o.path">{{ o.label }}</option>
                    }
                  </select>
                  <select class="ob-op" [ngModel]="f.op" (ngModelChange)="setFilter(i, { op: $event })">
                    @for (o of opsFor(f.field); track o.op) {
                      <option [value]="o.op">{{ o.label }}</option>
                    }
                  </select>
                  @if (f.op !== 'null' && f.op !== 'notnull') {
                    @if (kindOf(f.field) === 'boolean') {
                      <select [ngModel]="f.value" (ngModelChange)="setFilter(i, { value: $event })">
                        <option value="true">true</option>
                        <option value="false">false</option>
                        @for (p of paramNames(); track p) {
                          <option [value]="'@' + p">&#64;{{ p }}</option>
                        }
                      </select>
                    } @else {
                      <input
                        [ngModel]="f.value"
                        (ngModelChange)="setFilter(i, { value: $event })"
                        [attr.list]="paramNames().length ? 'ob-params' : null"
                        [placeholder]="placeholder(f.field)"
                        [class.ob-invalid]="!valid(f)"
                      />
                    }
                  } @else {
                    <span></span>
                  }
                  <button class="small danger" title="Remove" (click)="removeFilter(i)">✕</button>
                </div>
              }
              <button class="link" (click)="addFilter()">+ Add filter</button>
              @if (paramNames().length) {
                <datalist id="ob-params">
                  @for (p of paramNames(); track p) {
                    <option [value]="'@' + p"></option>
                  }
                </datalist>
                <div class="muted ob-foot">Type &#64;{{ paramNames()[0] }} to use a report parameter.</div>
              }
            </section>

            <section class="ob-panel">
              <div class="ob-head"><b>Sort</b></div>
              @if (custom().orderby) {
                <div class="ob-warn">Sorting was written by hand (see Query text). Adding a sort here replaces it.</div>
              }
              @for (o of spec().orderby; track $index; let i = $index) {
                <div class="ob-row ob-row-sort">
                  <select [ngModel]="o.field" (ngModelChange)="setSort(i, { field: $event })">
                    @for (f of fieldOptions(); track f.path) {
                      <option [value]="f.path">{{ f.label }}</option>
                    }
                  </select>
                  <select [ngModel]="o.desc" (ngModelChange)="setSort(i, { desc: $event })">
                    <option [ngValue]="false">Ascending</option>
                    <option [ngValue]="true">Descending</option>
                  </select>
                  <button class="small danger" title="Remove" (click)="removeSort(i)">✕</button>
                </div>
              }
              <button class="link" (click)="addSort()">+ Add sort</button>
            </section>

            <section class="ob-panel ob-limits">
              <label>Top <input type="number" min="1" [ngModel]="ds().top" (ngModelChange)="setTop($event)" placeholder="all" /></label>
              <label>Max rows <input type="number" min="1" [ngModel]="ds().maxRows" (ngModelChange)="setMaxRows($event)" /></label>
            </section>
          </div>
        </div>
      }
    }

    <details class="ob-text" [open]="!md()">
      <summary>Query text</summary>
      @if (!md()) {
        <label class="field">Entity set <input [ngModel]="ds().entitySet" (ngModelChange)="setText('entitySet', $event)" placeholder="e.g. Orders" /></label>
      }
      <div class="grid2">
        <label class="field">$select <input [ngModel]="ds().select" (ngModelChange)="setText('select', $event)" placeholder="OrderID,ShipCountry,Freight" /></label>
        <label class="field">$expand <input [ngModel]="ds().expand" (ngModelChange)="setText('expand', $event)" placeholder="Customer" /></label>
        <label class="field">$filter <input [ngModel]="ds().filter" (ngModelChange)="setText('filter', $event)" placeholder="Freight gt 50" /></label>
        <label class="field">$orderby <input [ngModel]="ds().orderby" (ngModelChange)="setText('orderby', $event)" placeholder="OrderDate desc" /></label>
        @if (!md()) {
          <label class="field">$top <input type="number" min="1" [ngModel]="ds().top" (ngModelChange)="setTop($event)" /></label>
          <label class="field">Max rows (paging cap) <input type="number" min="1" [ngModel]="ds().maxRows" (ngModelChange)="setMaxRows($event)" /></label>
        }
      </div>
    </details>
  `,
})
export class ODataBuilderComponent {
  /** The dialog's working copy. The builder edits it in place and emits `changed`. */
  readonly ds = input.required<DataSourceDef>();
  /** Report parameter names, offered as @Name filter values. */
  readonly paramNames = input<string[]>([]);
  readonly changed = output<void>();

  protected readonly md = signal<ODataMetadata | null>(null);
  protected readonly scanning = signal(false);
  protected readonly scanError = signal('');
  protected readonly spec = signal<ODataQuerySpec>({ select: [], filters: [], match: 'all', orderby: [] });
  /** Parts of the query text the builder couldn't read back; they stay as written until replaced. */
  protected readonly custom = signal({ select: false, filter: false, orderby: false });
  protected readonly open = signal(new Set<string>());
  /** Bumped when the entity set changes, so computeds that read the mutable `ds` re-run. */
  private readonly setVersion = signal(0);
  private scannedUrl = '';
  private scanToken = 0;

  protected readonly type = computed<EdmEntityType | undefined>(() => {
    this.setVersion();
    const m = this.md();
    return m ? entityTypeOf(m, this.ds().entitySet) : undefined;
  });

  protected readonly selected = computed(() => new Set(this.spec().select));

  protected readonly tree = computed<TreeRow[]>(() => {
    const m = this.md();
    const root = this.type();
    if (!m || !root) return [];
    const rows: TreeRow[] = [];
    const walk = (t: EdmEntityType, prefix: string, depth: number) => {
      for (const p of t.properties) {
        rows.push({ path: prefix + p.name, label: p.name, depth, kind: p.kind, type: p.type.replace(/^Edm\./, ''), key: t.keys.includes(p.name) });
      }
      for (const n of t.navigations) {
        const path = prefix + n.name;
        const target = m.types.get(n.target);
        if (n.collection || !target || depth >= MAX_DEPTH) {
          if (n.collection) rows.push({ path, label: n.name, depth, kind: 'list', type: '' });
          continue;
        }
        rows.push({ path, label: n.name, depth, kind: 'nav', type: target.name });
        if (this.open().has(path)) walk(target, path + '/', depth + 1);
      }
    };
    walk(root, '', 0);
    return rows;
  });

  /** Every scalar field reachable through single-valued links, for filters and sorting. */
  protected readonly fieldOptions = computed<FieldOption[]>(() => {
    const m = this.md();
    const root = this.type();
    if (!m || !root) return [];
    const out: FieldOption[] = [];
    const walk = (t: EdmEntityType, prefix: string, depth: number) => {
      for (const p of t.properties) if (p.kind !== 'object') out.push({ path: prefix + p.name, label: (prefix ? prefix.replace(/\//g, ' › ') : '') + p.name, kind: p.kind });
      if (depth >= MAX_DEPTH) return;
      for (const n of t.navigations) {
        const target = m.types.get(n.target);
        if (!n.collection && target) walk(target, `${prefix}${n.name}/`, depth + 1);
      }
    };
    walk(root, '', 0);
    return out;
  });

  constructor() {
    // Scan when the dialog opens and whenever it swaps in a new data source (e.g. after Detect).
    effect(() => {
      const ds = this.ds();
      untracked(() => {
        const url = ds.url.trim();
        const m = this.md();
        // A .json file left over from a JSON source is not an OData service: wait for the user.
        if (url && url !== this.scannedUrl && !/\.json(\?|$)/i.test(url)) this.scan();
        else if (m && !entityTypeOf(m, ds.entitySet)) this.pickSet(m.entitySets[0].name);
        else if (m) {
          this.readText();
          this.setVersion.update((v) => v + 1);
        }
      });
    });
  }

  protected icon(kind: string): string {
    return KIND_ICON[kind] ?? '';
  }

  /** Reads $metadata from the service URL. */
  async scan(): Promise<void> {
    const ds = this.ds();
    if (!ds.url.trim()) return;
    const token = ++this.scanToken; // a newer scan (e.g. after editing the URL) wins over one in flight
    this.scanning.set(true);
    this.scanError.set('');
    try {
      const { metadata, serviceUrl, entitySet } = await loadODataMetadata(ds.url, ds.headers);
      if (token !== this.scanToken) return;
      if (!metadata.entitySets.length) throw new Error('The $metadata lists no entity sets');
      // An entity-set URL (…/odata/Employees) becomes service root + entity set.
      if (ds.url.trim() !== serviceUrl) ds.url = serviceUrl;
      if (entitySet) ds.entitySet = entitySet;
      this.scannedUrl = ds.url.trim();
      this.md.set(metadata);
      if (!entityTypeOf(metadata, ds.entitySet)) {
        this.pickSet(metadata.entitySets[0].name);
      } else {
        this.readText();
        this.setVersion.update((v) => v + 1);
        this.changed.emit();
      }
    } catch (e) {
      if (token !== this.scanToken) return;
      this.md.set(null);
      this.scannedUrl = ds.url.trim();
      this.scanError.set(`Couldn't read $metadata: ${(e as Error).message ?? e}`);
    } finally {
      if (token === this.scanToken) this.scanning.set(false);
    }
  }

  /** Switches entity set and starts a fresh query. */
  protected pickSet(name: string): void {
    const ds = this.ds();
    if (ds.entitySet !== name) Object.assign(ds, { entitySet: name, select: '', expand: '', filter: '', orderby: '' });
    this.readText();
    this.open.set(new Set());
    this.setVersion.update((v) => v + 1);
    this.changed.emit();
  }

  /** Loads the builder from the query text. */
  private readText(): void {
    const ds = this.ds();
    const m = this.md();
    if (!m) return;
    const select = parseSelectExpand(ds.select, ds.expand, m.version);
    const filter = parseFilter(ds.filter);
    const orderby = parseOrderby(ds.orderby);
    this.custom.set({ select: !select, filter: !filter, orderby: !orderby });
    this.spec.set({ select: select ?? [], filters: filter?.filters ?? [], match: filter?.match ?? 'all', orderby: orderby ?? [] });
    // Show related entities that already have ticked fields.
    const open = new Set<string>();
    for (const p of select ?? []) {
      const parts = p.split('/');
      for (let i = 1; i < parts.length; i++) open.add(parts.slice(0, i).join('/'));
    }
    this.open.set(open);
  }

  /** Writes the builder back to the query text. Parts still written by hand are kept unless `touched`. */
  private write(touched: 'select' | 'filter' | 'orderby'): void {
    const m = this.md();
    if (!m) return;
    const custom = { ...this.custom(), [touched]: false };
    this.custom.set(custom);
    const q = buildQuery(this.spec(), m, this.type());
    const ds = this.ds();
    if (!custom.select) Object.assign(ds, { select: q.select, expand: q.expand });
    if (!custom.filter) ds.filter = q.filter;
    if (!custom.orderby) ds.orderby = q.orderby;
    this.changed.emit();
  }

  protected patch(p: Partial<ODataQuerySpec>, touched: 'select' | 'filter' | 'orderby' = 'filter'): void {
    this.spec.update((s) => ({ ...s, ...p }));
    this.write(touched);
  }

  // ---- fields

  protected setSelect(paths: string[]): void {
    this.patch({ select: paths }, 'select');
  }

  protected selectAll(): void {
    this.setSelect(this.type()?.properties.map((p) => p.name) ?? []);
  }

  protected toggleField(path: string): void {
    const s = this.spec().select;
    this.setSelect(s.includes(path) ? s.filter((x) => x !== path) : [...s, path]);
  }

  protected toggleOpen(path: string): void {
    this.open.update((o) => {
      const next = new Set(o);
      if (next.has(path)) next.delete(path);
      else next.add(path);
      return next;
    });
  }

  private navFields(path: string): string[] {
    const m = this.md();
    let t = this.type();
    for (const nav of path.split('/')) {
      const n = t?.navigations.find((x) => x.name === nav);
      t = n && m ? m.types.get(n.target) : undefined;
    }
    return t?.properties.filter((p) => p.kind !== 'object').map((p) => `${path}/${p.name}`) ?? [];
  }

  protected navState(path: string): 'all' | 'some' | 'none' {
    const fields = this.navFields(path);
    const sel = this.spec().select;
    const deep = sel.filter((s) => s.startsWith(path + '/'));
    if (!deep.length) return 'none';
    return fields.every((f) => sel.includes(f)) ? 'all' : 'some';
  }

  /** Ticks every field of a related entity (or unticks all of them). */
  protected toggleNav(path: string): void {
    const sel = this.spec().select;
    if (this.navState(path) === 'all') {
      this.setSelect(sel.filter((s) => !s.startsWith(path + '/')));
    } else {
      this.setSelect([...sel, ...this.navFields(path).filter((f) => !sel.includes(f))]);
      if (!this.open().has(path)) this.toggleOpen(path);
    }
  }

  // ---- filters

  protected kindOf(path: string): FieldType {
    const m = this.md();
    return (m && resolvePath(m, this.type(), path)?.kind) || 'string';
  }

  protected opsFor(path: string) {
    const kind = this.kindOf(path);
    return OPERATORS.filter((o) => o.kinds.includes(kind));
  }

  protected placeholder(path: string): string {
    switch (this.kindOf(path)) {
      case 'number':
        return '100';
      case 'date':
        return 'yyyy-mm-dd';
      default:
        return 'value';
    }
  }

  protected valid(f: ODataFilter): boolean {
    const v = f.value.trim();
    if (!v || /^@\w+$/.test(v)) return true;
    switch (this.kindOf(f.field)) {
      case 'number':
        return /^-?\d+(\.\d+)?$/.test(v);
      case 'date':
        return /^\d{4}-\d{2}-\d{2}(T[\d:.]+(Z|[+-]\d{2}:\d{2})?)?$/.test(v);
      default:
        return true;
    }
  }

  protected addFilter(): void {
    const first = this.fieldOptions().find((o) => o.kind === 'string') ?? this.fieldOptions()[0];
    if (!first) return;
    const op: FilterOp = first.kind === 'string' ? 'contains' : 'eq';
    this.patch({ filters: [...this.spec().filters, { field: first.path, op, value: first.kind === 'boolean' ? 'true' : '' }] });
  }

  protected setFilter(i: number, p: Partial<ODataFilter>): void {
    const filters = this.spec().filters.map((f, j) => (j === i ? { ...f, ...p } : f));
    const f = filters[i];
    // A new field may not support the old operator (e.g. "contains" on a number).
    if (p.field && !this.opsFor(f.field).some((o) => o.op === f.op)) f.op = this.opsFor(f.field)[0].op;
    if (p.field && this.kindOf(f.field) === 'boolean' && !/^(true|false|@\w+)$/.test(f.value)) f.value = 'true';
    this.patch({ filters });
  }

  protected removeFilter(i: number): void {
    this.patch({ filters: this.spec().filters.filter((_, j) => j !== i) });
  }

  // ---- sort

  protected addSort(): void {
    const used = new Set(this.spec().orderby.map((o) => o.field));
    const f = this.fieldOptions().find((o) => !used.has(o.path)) ?? this.fieldOptions()[0];
    if (f) this.patch({ orderby: [...this.spec().orderby, { field: f.path, desc: false }] }, 'orderby');
  }

  protected setSort(i: number, p: Partial<ODataSort>): void {
    this.patch({ orderby: this.spec().orderby.map((o, j) => (j === i ? { ...o, ...p } : o)) }, 'orderby');
  }

  protected removeSort(i: number): void {
    this.patch({ orderby: this.spec().orderby.filter((_, j) => j !== i) }, 'orderby');
  }

  // ---- limits and text

  protected setTop(v: unknown): void {
    this.ds().top = v === '' || v == null ? null : Math.max(1, Number(v)) || null;
    this.changed.emit();
  }

  protected setMaxRows(v: unknown): void {
    this.ds().maxRows = Math.max(1, Number(v)) || 5000;
    this.changed.emit();
  }

  /** A hand edit of the query text: re-read it into the builder. */
  protected setText(key: 'entitySet' | 'select' | 'expand' | 'filter' | 'orderby', value: string): void {
    this.ds()[key] = value;
    if (key === 'entitySet') this.setVersion.update((v) => v + 1);
    this.readText();
    this.changed.emit();
  }
}
