import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';
import { FormsModule } from '@angular/forms';
import type { PageBackground, ParameterType, ReportParameter, RowRule, Watermark } from '../../model/types';
import { defaultBackground, defaultWatermark } from '../../model/defaults';
import { newRowRule } from '../../engine/rowRules';
import { DesignerStore } from '../designer.store';
import { ExprInputComponent } from './expr-input.component';
import { ImagePickerComponent } from './image-picker.component';
import { FontInputComponent } from './font-input.component';

/** Report-level settings: parameters, row filter, row rules, watermark and page background. */
@Component({
  selector: 'rpt-report-extras',
  standalone: true,
  imports: [FormsModule, ExprInputComponent, ImagePickerComponent, FontInputComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <section>
      <h4>Parameters</h4>
      @for (p of parameters(); track $index; let i = $index) {
        <div class="col-card">
          <div class="col-head">
            <strong>&#64;{{ p.name || '?' }}</strong><span class="spacer"></span>
            <button class="small danger" title="Remove parameter" (click)="removeParam(i)">✕</button>
          </div>
          <div class="grid2">
            <label class="prop-row"><span>Name</span>
              <div class="prop-value"><input [ngModel]="p.name" placeholder="Country" (ngModelChange)="setParam(i, 'name', clean($event))" /></div>
            </label>
            <label class="prop-row"><span>Type</span>
              <div class="prop-value">
                <select [ngModel]="p.type" (ngModelChange)="setParam(i, 'type', $event)">
                  @for (t of types; track t) { <option [value]="t">{{ t }}</option> }
                </select>
              </div>
            </label>
          </div>
          <label class="prop-row"><span>Label</span>
            <div class="prop-value"><input [ngModel]="p.label" placeholder="Shown in the preview" (ngModelChange)="setParam(i, 'label', $event)" /></div>
          </label>
          <label class="prop-row"><span>Default</span>
            <div class="prop-value"><input [ngModel]="p.defaultValue" (ngModelChange)="setParam(i, 'defaultValue', $event)" /></div>
          </label>
          <label class="prop-row"><span>Choices</span>
            <div class="prop-value"><input [ngModel]="p.options" placeholder="Egypt, USA, France (optional)" (ngModelChange)="setParam(i, 'options', $event)" /></div>
          </label>
        </div>
      }
      <button (click)="addParam()">+ Add parameter</button>
      <p class="hint">
        Use as <code>&#64;Name</code> in formulas, <code>{{ '{' }}&#64;Name{{ '}' }}</code> in the data source URL or OData filter
        (e.g. <code>Country eq '{{ '{' }}&#64;Country{{ '}' }}'</code>), or pass in the page address: <code>?Country=Egypt</code>.
      </p>
    </section>

    <section>
      <h4>Filter rows</h4>
      <rpt-expr-input mode="expression" [value]="filter()" placeholder="e.g. Country == @Country" (valueChange)="setFilter($event)" />
      <p class="hint">Only rows where this is true are printed. Empty = all rows.</p>
    </section>

    <section>
      <h4>Row rules</h4>
      @for (rr of rowRules(); track $index; let i = $index) {
        <div class="col-card">
          <div class="col-head">
            <strong>When</strong><span class="spacer"></span>
            <button class="small danger" title="Remove rule" (click)="removeRowRule(i)">✕</button>
          </div>
          <rpt-expr-input mode="expression" [value]="rr.when" placeholder="e.g. Status == 'Cancelled'" (valueChange)="setRowRule(i, 'when', $event)" />
          <label class="prop-row"><span>Then</span>
            <div class="prop-value">
              <select [ngModel]="rr.action" (ngModelChange)="setRowRule(i, 'action', $event)">
                <option value="style">Colour the row</option>
                <option value="hide">Hide the row (still in totals)</option>
                <option value="remove">Remove the row (and from totals)</option>
              </select>
            </div>
          </label>
          @if (rr.action === 'style') {
            <div class="prop-row"><span>Text color</span>
              <div class="prop-value">
                <input type="color" [ngModel]="rr.color || '#111111'" (ngModelChange)="setRowRule(i, 'color', $event)" />
                <button class="small" [class.on]="!rr.color" (click)="setRowRule(i, 'color', '')">Same</button>
              </div>
            </div>
            <div class="prop-row"><span>Fill</span>
              <div class="prop-value">
                <input type="color" [ngModel]="rr.background || '#ffffff'" (ngModelChange)="setRowRule(i, 'background', $event)" />
                <button class="small" [class.on]="!rr.background" (click)="setRowRule(i, 'background', '')">None</button>
              </div>
            </div>
            <div class="prop-row"><span></span>
              <div class="prop-value">
                <label class="check"><input type="checkbox" [ngModel]="rr.bold" (ngModelChange)="setRowRule(i, 'bold', $event)" /> Bold</label>
                <label class="check"><input type="checkbox" [ngModel]="rr.italic" (ngModelChange)="setRowRule(i, 'italic', $event)" /> Italic</label>
              </div>
            </div>
            <div class="prop-row"><span>Font</span>
              <div class="prop-value">
                <rpt-font-input [value]="rr.fontFamily ?? ''" placeholder="Same font" (valueChange)="setRowRule(i, 'fontFamily', $event || undefined)" />
              </div>
            </div>
            <label class="prop-row"><span>Font size</span>
              <div class="prop-value">
                <input type="number" min="0" placeholder="Same" [ngModel]="rr.fontSize ?? null" (ngModelChange)="setRowRule(i, 'fontSize', $event > 0 ? $event : undefined)" />
              </div>
            </label>
            <label class="prop-row" title="Rounded corners of the row's fill, in pixels (0 = square)"><span>Rounded corners</span>
              <div class="prop-value">
                <input type="number" min="0" [ngModel]="rr.radius ?? 0" (ngModelChange)="setRowRule(i, 'radius', $event > 0 ? $event : undefined)" />
              </div>
            </label>
          }
        </div>
      }
      <button (click)="addRowRule()">+ Add row rule</button>
      <p class="hint">For each data row (Detail and table rows) the first rule that matches decides. Hide keeps the row in sums and counts; Remove drops it like the filter.</p>
    </section>

    <section>
      @let w = watermark();
      <h4>Watermark</h4>
      <label class="check"><input type="checkbox" [ngModel]="w.enabled" (ngModelChange)="setWm('enabled', $event)" /> Show watermark</label>
      @if (w.enabled) {
        <div class="tabs">
          <button [class.on]="w.kind === 'text'" (click)="setWm('kind', 'text')">Text</button>
          <button [class.on]="w.kind === 'image'" (click)="setWm('kind', 'image')">Image</button>
        </div>
        @if (w.kind === 'text') {
          <rpt-expr-input [value]="w.text" placeholder="CONFIDENTIAL" (valueChange)="setWm('text', $event)" />
          <div class="grid2">
            <label class="prop-row"><span>Size</span>
              <div class="prop-value"><input type="number" min="8" [ngModel]="w.fontSize" (ngModelChange)="num($event, 'fontSize', 8)" /></div>
            </label>
            <div class="prop-row"><span>Color</span>
              <div class="prop-value">
                <input type="color" [ngModel]="w.color" (ngModelChange)="setWm('color', $event)" />
                <label class="check"><input type="checkbox" [ngModel]="w.bold" (ngModelChange)="setWm('bold', $event)" /> Bold</label>
              </div>
            </div>
          </div>
        } @else {
          <rpt-image-picker [value]="w.image" placeholder="https://…/logo.png" (valueChange)="setWm('image', $event)" />
          <label class="prop-row"><span>Width %</span>
            <div class="prop-value"><input type="number" min="5" max="200" [ngModel]="w.imageScale" (ngModelChange)="num($event, 'imageScale', 5)" /></div>
          </label>
        }
        <label class="prop-row"><span>Opacity</span>
          <div class="prop-value">
            <input type="range" min="0.02" max="1" step="0.01" [ngModel]="w.opacity" (ngModelChange)="setWm('opacity', +$event)" />
            <span class="muted">{{ (w.opacity * 100).toFixed(0) }}%</span>
          </div>
        </label>
        <label class="prop-row"><span>Angle</span>
          <div class="prop-value">
            <input type="range" min="-90" max="90" step="1" [ngModel]="w.angle" (ngModelChange)="setWm('angle', +$event)" />
            <span class="muted">{{ w.angle }}°</span>
          </div>
        </label>
        <div class="grid2">
          <label class="prop-row"><span>Layer</span>
            <div class="prop-value">
              <select [ngModel]="w.layer" (ngModelChange)="setWm('layer', $event)">
                <option value="front">In front</option>
                <option value="behind">Behind</option>
              </select>
            </div>
          </label>
          <label class="prop-row"><span>Pages</span>
            <div class="prop-value">
              <select [ngModel]="w.pages" (ngModelChange)="setWm('pages', $event)">
                <option value="all">All</option>
                <option value="first">First only</option>
              </select>
            </div>
          </label>
        </div>
      }
    </section>

    <section>
      @let b = background();
      <h4>Background image</h4>
      <label class="check"><input type="checkbox" [ngModel]="b.enabled" (ngModelChange)="setBg('enabled', $event)" /> Page background</label>
      @if (b.enabled) {
        <rpt-image-picker [value]="b.image" placeholder="https://…/letterhead.png or {@Logo}" (valueChange)="setBg('image', $event)" />
        <p class="hint">
          Upload a file (kept inside the report), a URL, or a parameter: <code>{{ '{' }}&#64;Logo{{ '}' }}</code> with a URL or base64 value
          passed at run time.
        </p>
        <div class="prop-row"><span>Rotate</span>
          <div class="prop-value bg-rotate">
            <button class="small" title="Turn left 90°" (click)="turnBg(-90)">⟲</button>
            @for (a of angles; track a) {
              <button class="small" [class.on]="(b.rotation ?? 0) === a" (click)="setBg('rotation', a || undefined)">{{ a }}°</button>
            }
            <button class="small" title="Turn right 90°" (click)="turnBg(90)">⟳</button>
            <input type="number" step="1" title="Any angle" [ngModel]="b.rotation ?? 0" (ngModelChange)="setAngle($event)" />
          </div>
        </div>
        <label class="prop-row"><span>Opacity</span>
          <div class="prop-value">
            <input type="range" min="0.05" max="1" step="0.01" [ngModel]="b.opacity ?? 1" (ngModelChange)="setBg('opacity', +$event >= 1 ? undefined : +$event)" />
            <span class="muted">{{ ((b.opacity ?? 1) * 100).toFixed(0) }}%</span>
          </div>
        </label>
        <div class="grid2">
          <label class="prop-row"><span>Fit</span>
            <div class="prop-value">
              <select [ngModel]="b.fit" (ngModelChange)="setBg('fit', $event)">
                <option value="cover">Cover page</option>
                <option value="contain">Contain</option>
                <option value="stretch">Stretch</option>
                <option value="center">Center (actual size)</option>
              </select>
            </div>
          </label>
          <label class="prop-row"><span>Pages</span>
            <div class="prop-value">
              <select [ngModel]="b.pages" (ngModelChange)="setBg('pages', $event)">
                <option value="all">All</option>
                <option value="first">First only</option>
              </select>
            </div>
          </label>
          <label class="prop-row"><span>Layer</span>
            <div class="prop-value">
              <select [ngModel]="b.layer ?? 'behind'" (ngModelChange)="setBg('layer', $event === 'behind' ? undefined : $event)">
                <option value="behind">Behind the report</option>
                <option value="front">In front (frame, stamp)</option>
              </select>
            </div>
          </label>
        </div>
        <label class="check"><input type="checkbox" [ngModel]="b.print !== false" (ngModelChange)="setBg('print', $event ? undefined : false)" /> Print the picture</label>
        <label class="check"><input type="checkbox" [ngModel]="b.showInDesigner !== false" (ngModelChange)="setBg('showInDesigner', $event ? undefined : false)" /> Show it in the designer</label>
        <p class="hint">
          A letterhead fills the sheet behind everything. For <strong>pre-printed paper</strong> (cheques, bills of lading), untick
          <em>Print the picture</em>: the scan helps you place the fields, but only the fields print. Rotate 90° to fit a landscape
          scan on a portrait page.
        </p>
      }
    </section>
  `,
})
export class ReportExtrasComponent {
  private readonly store = inject(DesignerStore);
  protected readonly types: ParameterType[] = ['string', 'number', 'date', 'boolean'];
  protected readonly parameters = computed(() => this.store.report().parameters ?? []);
  protected readonly filter = computed(() => this.store.report().filter ?? '');
  protected readonly rowRules = computed(() => this.store.report().rowRules ?? []);
  protected readonly watermark = computed(() => ({ ...defaultWatermark(), ...this.store.report().watermark }));
  protected readonly background = computed(() => ({ ...defaultBackground(), ...this.store.report().background }));

  /** Parameter names: letters, digits and _ only (they are used as @Name). */
  protected clean(v: string): string {
    return v.replace(/[^\wÀ-￿]/g, '');
  }

  protected addParam(): void {
    this.store.update((r) => {
      const n = (r.parameters?.length ?? 0) + 1;
      r.parameters = [...(r.parameters ?? []), { name: `Param${n}`, label: '', type: 'string', defaultValue: '', options: '' }];
    });
  }

  protected setParam<K extends keyof ReportParameter>(i: number, k: K, v: ReportParameter[K]): void {
    this.store.update((r) => {
      const p = r.parameters?.[i];
      if (p) p[k] = v;
    });
  }

  protected removeParam(i: number): void {
    this.store.update((r) => r.parameters?.splice(i, 1));
  }

  protected setFilter(v: string): void {
    this.store.update((r) => (r.filter = v || undefined));
  }

  protected addRowRule(): void {
    this.store.update((r) => (r.rowRules = [...(r.rowRules ?? []), newRowRule()]));
  }

  protected setRowRule<K extends keyof RowRule>(i: number, k: K, v: RowRule[K]): void {
    this.store.update((r) => {
      const rule = r.rowRules?.[i];
      if (rule) rule[k] = v;
    });
  }

  protected removeRowRule(i: number): void {
    this.store.update((r) => {
      r.rowRules?.splice(i, 1);
      if (!r.rowRules?.length) r.rowRules = undefined; // nothing left: not saved
    });
  }

  protected setWm<K extends keyof Watermark>(k: K, v: Watermark[K]): void {
    this.store.update((r) => (r.watermark = { ...defaultWatermark(), ...r.watermark, [k]: v }));
  }

  protected num(v: number | null, k: 'fontSize' | 'imageScale', min: number): void {
    if (v != null && Number.isFinite(v)) this.setWm(k, Math.max(min, v));
  }

  protected readonly angles = [0, 45, 90, 180, 270];

  protected setBg<K extends keyof PageBackground>(k: K, v: PageBackground[K]): void {
    this.store.update((r) => {
      const b: PageBackground = { ...defaultBackground(), ...r.background, [k]: v };
      if (v === undefined) delete b[k]; // defaults are left out of the file
      r.background = b;
    });
  }

  protected turnBg(delta: number): void {
    const cur = this.background().rotation ?? 0;
    this.setAngle((((cur + delta) % 360) + 360) % 360);
  }

  protected setAngle(v: number | null): void {
    const a = Number(v);
    if (!Number.isFinite(a)) return;
    const n = ((a % 360) + 360) % 360;
    this.setBg('rotation', n === 0 ? undefined : n);
  }
}
