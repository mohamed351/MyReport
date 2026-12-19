import { ChangeDetectionStrategy, ChangeDetectorRef, Component, DestroyRef, computed, inject, output, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import type { DataSourceDef } from '../../model/types';
import {
  buildODataUrl,
  detectDataSource,
  listSqlQueries,
  loadData,
  parseHeaders,
  parseQueryParams,
  type LoadResult,
  type SqlQueryInfo,
} from '../../engine/dataSources';
import { getPath, type Row } from '../../engine/expressions';
import { applyParamsToDataSource } from '../../engine/parameters';
import { DesignerStore } from '../designer.store';
import { ODataBuilderComponent } from './odata-builder.component';

interface Preview {
  rows?: Row[];
  columns: string[];
  error?: string;
}

@Component({
  selector: 'rpt-data-source-dialog',
  standalone: true,
  imports: [FormsModule, ODataBuilderComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="modal-backdrop" (pointerdown)="onBackdropDown($event)">
      <div class="modal" [class.wide]="ds.type === 'odata'">
        <header>
          <h2>Data source</h2>
          <button class="link" (click)="closed.emit()">✕</button>
        </header>
        <div class="modal-body">
          @if (ds.type === 'sql') {
            <label class="field">
              Endpoint URL — the server that runs the named queries (GET lists them, POST runs one)
              <div class="inline">
                <input [(ngModel)]="ds.url" (keydown.enter)="loadQueries()" placeholder="https://localhost:7001/api/report-data" />
                <button [disabled]="queriesBusy() || !ds.url.trim()" (click)="loadQueries()">{{ queriesBusy() ? 'Loading…' : 'Load queries' }}</button>
              </div>
            </label>
          } @else {
          <label class="field">
            URL — paste a JSON API, OData service or OData entity-set URL to configure everything automatically
            <div class="inline">
              <input
                [(ngModel)]="ds.url"
                (paste)="onPaste($event)"
                (keydown.enter)="detect()"
                placeholder="https://jsonplaceholder.typicode.com/posts  ·  https://services.odata.org/V4/Northwind/Northwind.svc/Orders"
              />
              <button [disabled]="detecting() || !ds.url.trim()" (click)="detect()">{{ detecting() ? 'Detecting…' : 'Detect' }}</button>
            </div>
            @if (detectMsg(); as m) {
              <span [class.ok]="!m.error" [class.error]="m.error">{{ m.text }}</span>
            }
          </label>
          }

          <div class="tabs">
            <span class="muted tabs-label">Type:</span>
            <button [class.on]="ds.type === 'json'" (click)="ds.type = 'json'">JSON</button>
            <button [class.on]="ds.type === 'odata'" (click)="ds.type = 'odata'">OData</button>
            <button [class.on]="ds.type === 'sql'" (click)="ds.type = 'sql'">SQL</button>
          </div>

          @if (ds.type === 'json') {
            <label class="field">
              Or paste JSON (used instead of the URL when filled)
              <textarea rows="6" [(ngModel)]="ds.inline" placeholder='[{"Name":"A","Amount":10}]'></textarea>
            </label>
            <label class="field">
              Array path (optional)
              <input [(ngModel)]="ds.dataPath" placeholder="e.g. data.items — blank = auto-detect" />
            </label>
          } @else if (ds.type === 'odata') {
            <rpt-odata-builder [ds]="ds" [paramNames]="paramNames()" (changed)="onQueryChange()" />
            <div class="muted url-preview">{{ odataUrl() }}</div>
            @if (preview(); as p) {
              <div class="ob-preview">
                @if (p.error) {
                  <div class="error">{{ p.error }}</div>
                } @else if (p.rows) {
                  <div class="ok">Preview: {{ p.rows.length }} row{{ p.rows.length === 1 ? '' : 's' }}{{ p.rows.length >= previewSize ? ' (first ' + previewSize + ')' : '' }}</div>
                  @if (p.rows.length) {
                    <div class="ob-preview-table">
                      <table>
                        <thead>
                          <tr>
                            @for (c of p.columns; track c) {
                              <th>{{ c }}</th>
                            }
                          </tr>
                        </thead>
                        <tbody>
                          @for (r of p.rows; track $index) {
                            <tr>
                              @for (c of p.columns; track c) {
                                <td>{{ cell(r, c) }}</td>
                              }
                            </tr>
                          }
                        </tbody>
                      </table>
                    </div>
                  }
                } @else {
                  <div class="muted">Loading preview…</div>
                }
              </div>
            }
          }

          @if (ds.type === 'sql') {
            @if (queriesError()) {
              <div class="error">{{ queriesError() }}</div>
            }
            <label class="field">
              Query
              @if (queries().length) {
                <select [ngModel]="ds.query" (ngModelChange)="pickQuery($event)">
                  <option value="">— choose a query —</option>
                  @for (q of queries(); track q.name) {
                    <option [value]="q.name">{{ q.title ? q.title + ' (' + q.name + ')' : q.name }}</option>
                  }
                </select>
              } @else {
                <input [(ngModel)]="ds.query" placeholder="e.g. SalesByDay — or click Load queries" />
              }
            </label>
            @if (selectedQuery(); as q) {
              <div class="muted">
                Parameters:
                @for (p of q.parameters; track p.name) {
                  <code>{{ p.name }}</code> ({{ p.type }}){{ $last ? '' : ', ' }}
                } @empty {
                  none
                }
              </div>
            }
            <label class="field">
              Parameter values (one "Name = value" per line; use {{ '{' }}&#64;Param{{ '}' }} for a report parameter)
              <textarea rows="3" [(ngModel)]="ds.queryParams" placeholder="From = {@From}&#10;To = {@To}"></textarea>
            </label>
          }

          <label class="field">
            Request headers (one per line)
            <textarea rows="2" [(ngModel)]="ds.headers" placeholder="Authorization: Bearer …"></textarea>
          </label>

          <div class="test-area">
            <button [disabled]="busy()" (click)="runTest()">{{ busy() ? 'Testing…' : 'Test connection' }}</button>
            @if (error()) {
              <div class="error">{{ error() }}</div>
            }
            @if (result(); as res) {
              <div class="ok">{{ res.rows.length }} rows · fields: {{ fieldSummary(res) }}</div>
              @if (res.warning) {
                <div class="error">{{ res.warning }}</div>
              }
            }
          </div>
          @if (ds.type === 'sql') {
            <p class="hint">
              The SQL stays on the server: only the query name and the parameter values are sent, and the server binds the
              values as parameters. The endpoint must allow CORS from this page.
            </p>
          } @else {
            <p class="hint">The browser fetches the data directly, so the API must allow CORS from this page.</p>
          }
        </div>
        <footer>
          <button (click)="closed.emit()">Cancel</button>
          <button class="primary" (click)="apply()">Apply</button>
        </footer>
      </div>
    </div>
  `,
})
export class DataSourceDialogComponent {
  private readonly store = inject(DesignerStore);
  readonly closed = output<void>();

  /** Working copy, edited with two-way binding and applied on "Apply". */
  protected ds: DataSourceDef = structuredClone(this.store.report().dataSource);
  protected readonly busy = signal(false);
  protected readonly result = signal<LoadResult | null>(null);
  protected readonly error = signal('');
  protected readonly paramNames = computed(() => (this.store.report().parameters ?? []).map((p) => p.name).filter(Boolean));

  /** Live sample of the OData query while it's being built. */
  protected readonly preview = signal<Preview | null>(null);
  protected readonly previewSize = 50;
  private previewTimer: ReturnType<typeof setTimeout> | undefined;
  private previewAbort: AbortController | undefined;

  private readonly cdr = inject(ChangeDetectorRef);

  constructor() {
    inject(DestroyRef).onDestroy(() => {
      clearTimeout(this.previewTimer);
      this.previewAbort?.abort();
    });
    // an SQL source being edited: its endpoint's queries for the drop-down
    if (this.ds.type === 'sql' && this.ds.url.trim()) queueMicrotask(() => void this.loadQueries());
  }

  /**
   * Closes when clicking outside the dialog. Must return nothing: an Angular event handler that
   * returns `false` calls preventDefault(), which would stop clicks from focusing the inputs.
   */
  protected onBackdropDown(e: PointerEvent): void {
    if (e.target === e.currentTarget) this.closed.emit();
  }
  protected readonly detecting = signal(false);
  protected readonly detectMsg = signal<{ text: string; error: boolean } | null>(null);

  /** Pasting a URL into the URL field configures the source straight away. */
  protected onPaste(e: ClipboardEvent): void {
    const text = e.clipboardData?.getData('text').trim() ?? '';
    if (!/^(https?:\/\/|\/)\S+$/i.test(text)) return;
    e.preventDefault();
    this.ds = { ...this.ds, url: text };
    this.detect();
  }

  /** Fetches the URL, decides JSON vs OData, fills in the whole form and tests it. */
  protected async detect(): Promise<void> {
    const url = this.ds.url.trim();
    if (!url || this.detecting()) return;
    this.detecting.set(true);
    this.detectMsg.set(null);
    this.result.set(null);
    this.error.set('');
    try {
      const { dataSource, note } = await detectDataSource(url, this.ds.headers);
      this.ds = dataSource;
      this.cdr.markForCheck();
      this.detectMsg.set({ text: note, error: false });
      // OData: the builder scans $metadata and refreshes its preview; JSON: test straight away.
      if (dataSource.type !== 'odata') await this.runTest();
    } catch (e) {
      this.detectMsg.set({ text: String((e as Error).message ?? e), error: true });
    } finally {
      this.detecting.set(false);
    }
  }

  protected odataUrl(): string {
    return buildODataUrl(this.normalized());
  }

  protected fieldSummary(res: LoadResult): string {
    return res.fields.map((f) => `${f.name} (${f.type})`).join(', ');
  }

  private normalized(): DataSourceDef {
    return { ...this.ds, top: this.ds.top ? Number(this.ds.top) : null, maxRows: Number(this.ds.maxRows) || 5000 };
  }

  /** The data source as it will be requested: {@Param} placeholders filled with the current parameter values. */
  private resolved(): DataSourceDef {
    return applyParamsToDataSource(this.normalized(), this.store.params());
  }

  // ── SQL: the endpoint's named queries ──
  protected readonly queries = signal<SqlQueryInfo[]>([]);
  protected readonly queriesBusy = signal(false);
  protected readonly queriesError = signal('');

  protected selectedQuery(): SqlQueryInfo | undefined {
    return this.queries().find((q) => q.name === this.ds.query);
  }

  /** Lists the queries the endpoint offers (GET), for the Query drop-down. */
  protected async loadQueries(): Promise<void> {
    if (!this.ds.url.trim() || this.queriesBusy()) return;
    this.queriesBusy.set(true);
    this.queriesError.set('');
    try {
      this.queries.set(await listSqlQueries(this.ds.url, { ...parseHeaders(this.ds.headers), ...this.store.requestHeaders() }));
      if (!this.queries().length) this.queriesError.set('The endpoint offers no queries.');
    } catch (e) {
      this.queries.set([]);
      this.queriesError.set(String((e as Error).message ?? e));
    } finally {
      this.queriesBusy.set(false);
      this.cdr.markForCheck();
    }
  }

  /**
   * A query was chosen: one "Name = value" line per parameter it takes, keeping values already typed and linking a
   * report parameter of the same name ({@Name}).
   */
  protected pickQuery(name: string): void {
    const query = this.queries().find((q) => q.name === name);
    const typed = parseQueryParams(this.ds.queryParams ?? '');
    const reportParams = new Set(this.paramNames().map((n) => n.toLowerCase()));
    const lines = (query?.parameters ?? []).map((p) => {
      const value = typed[p.name] ?? (reportParams.has(p.name.toLowerCase()) ? `{@${p.name}}` : '');
      return `${p.name} = ${value}`;
    });
    this.ds = { ...this.ds, query: name, queryParams: lines.join('\n') };
    this.result.set(null);
    this.error.set('');
    this.cdr.markForCheck();
  }

  protected async runTest(): Promise<void> {
    this.busy.set(true);
    this.error.set('');
    this.result.set(null);
    try {
      this.result.set(await loadData(this.resolved(), undefined, this.store.requestHeaders()));
    } catch (e) {
      this.error.set(String((e as Error).message ?? e));
    } finally {
      this.busy.set(false);
    }
  }

  /** The OData builder changed the query: refresh the preview shortly after the user stops editing. */
  protected onQueryChange(): void {
    this.result.set(null);
    this.error.set('');
    this.cdr.markForCheck();
    clearTimeout(this.previewTimer);
    this.previewAbort?.abort();
    if (!this.ds.url.trim() || !this.ds.entitySet.trim()) {
      this.preview.set(null);
      return;
    }
    this.previewTimer = setTimeout(() => this.loadPreview(), 500);
  }

  private async loadPreview(): Promise<void> {
    const ac = new AbortController();
    this.previewAbort = ac;
    const ds = this.resolved();
    ds.top = Math.min(ds.top ?? this.previewSize, this.previewSize);
    this.preview.update((p) => ({ columns: p?.columns ?? [] }));
    try {
      const res = await loadData(ds, ac.signal, this.store.requestHeaders());
      if (!ac.signal.aborted) this.preview.set({ rows: res.rows, columns: res.fields.map((f) => f.name) });
    } catch (e) {
      if (!ac.signal.aborted) this.preview.set({ columns: [], error: String((e as Error).message ?? e) });
    }
  }

  protected cell(row: Row, path: string): string {
    const v = getPath(row, path);
    return v == null ? '' : typeof v === 'object' ? JSON.stringify(v) : String(v);
  }

  protected apply(): void {
    const ds = this.normalized();
    this.store.update((r) => (r.dataSource = ds));
    this.closed.emit();
  }
}
