import { ChangeDetectionStrategy, Component, computed, input, output } from '@angular/core';

/** Splits '#rgb', '#rrggbb', '#rrggbbaa' or 'transparent' into a picker color and an alpha 0–100. */
export function splitColor(v: string | undefined | null): { hex: string; alpha: number; none: boolean } {
  const s = (v ?? '').trim().toLowerCase();
  if (!s || s === 'transparent' || s === 'none') return { hex: '#ffffff', alpha: 0, none: true };
  let m = /^#([0-9a-f]{3})$/.exec(s);
  if (m) return { hex: '#' + [...m[1]].map((c) => c + c).join(''), alpha: 100, none: false };
  m = /^#([0-9a-f]{6})([0-9a-f]{2})?$/.exec(s);
  if (m) return { hex: '#' + m[1], alpha: m[2] ? Math.round((parseInt(m[2], 16) / 255) * 100) : 100, none: false };
  m = /^rgba?\(\s*(\d+)\s*,\s*(\d+)\s*,\s*(\d+)\s*(?:,\s*([\d.]+)\s*)?\)$/.exec(s);
  if (m) {
    const hex = '#' + [m[1], m[2], m[3]].map((n) => Math.min(255, +n).toString(16).padStart(2, '0')).join('');
    return { hex, alpha: m[4] != null ? Math.round(Math.min(1, +m[4]) * 100) : 100, none: false };
  }
  return { hex: '#000000', alpha: 100, none: false }; // a named color: the picker can't show it
}

/** '#rrggbb' when solid, '#rrggbbaa' when see-through, 'transparent' at 0 %. */
export function joinColor(hex: string, alpha: number): string {
  if (alpha <= 0) return 'transparent';
  if (alpha >= 100) return hex;
  return hex + Math.round((alpha / 100) * 255).toString(16).padStart(2, '0');
}

/**
 * A color with transparency: the browser's color picker plus an opacity slider (and an optional "None").
 * Colors with alpha (#rrggbbaa) let what lies behind show through.
 */
@Component({
  selector: 'rpt-color-input',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @let p = parts();
    <span class="color-input">
      <span class="swatch" [title]="value() || 'transparent'">
        <input type="color" [value]="p.hex" (input)="pick($any($event.target).value)" />
        <span class="tint" [style.background]="p.none ? 'transparent' : value()"></span>
      </span>
      <input class="alpha" type="range" min="0" max="100" step="5" [value]="p.none ? 0 : p.alpha"
             [title]="'Opacity ' + (p.none ? 0 : p.alpha) + ' %'" (input)="alpha(+$any($event.target).value)" />
      <span class="muted pct">{{ p.none ? 0 : p.alpha }}%</span>
      @if (allowNone()) {
        <button class="small" [class.on]="p.none" (click)="valueChange.emit('transparent')">None</button>
      }
    </span>
  `,
  styles: `
    .color-input { display: inline-flex; align-items: center; gap: 6px; min-width: 0; }
    .swatch { position: relative; width: 30px; height: 22px; border: 1px solid var(--border, #ccd); border-radius: 4px; overflow: hidden; flex: none;
      background: repeating-conic-gradient(#d6d9de 0 25%, #fff 0 50%) 0 0 / 8px 8px; }
    .swatch input { position: absolute; inset: 0; opacity: 0; width: 100%; height: 100%; cursor: pointer; border: 0; padding: 0; }
    .tint { position: absolute; inset: 0; pointer-events: none; }
    .alpha { width: 70px; min-width: 40px; flex: 1 1 70px; }
    .pct { width: 32px; font-size: 11px; text-align: right; }
  `,
})
export class ColorInputComponent {
  readonly value = input<string | undefined>('');
  readonly allowNone = input(false);
  readonly valueChange = output<string>();

  protected readonly parts = computed(() => splitColor(this.value()));

  protected pick(hex: string): void {
    const p = this.parts();
    this.valueChange.emit(joinColor(hex, p.none ? 100 : p.alpha)); // picking on "None" means: show this color
  }

  protected alpha(a: number): void {
    this.valueChange.emit(joinColor(this.parts().hex, a));
  }
}
