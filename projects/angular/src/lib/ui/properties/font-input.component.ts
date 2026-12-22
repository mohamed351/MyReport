import { ChangeDetectionStrategy, Component, input, output, signal } from '@angular/core';

/** Ready-made choices: a few safe stacks, then common Windows / Mac / web fonts, Arabic fonts included. */
const PRESETS: { value: string; label: string }[] = [
  { value: 'Segoe UI, Arial, sans-serif', label: 'Sans-serif' },
  { value: "Georgia, 'Times New Roman', serif", label: 'Serif' },
  { value: "Consolas, 'Courier New', monospace", label: 'Monospace' },
  { value: 'Tahoma, Arial, sans-serif', label: 'Tahoma (Arabic)' },
];
const COMMON = [
  'Arial', 'Arial Black', 'Bahnschrift', 'Book Antiqua', 'Calibri', 'Cambria', 'Candara', 'Century Gothic', 'Comic Sans MS',
  'Consolas', 'Constantia', 'Corbel', 'Courier New', 'Franklin Gothic Medium', 'Garamond', 'Georgia', 'Helvetica', 'Impact',
  'Lucida Console', 'Lucida Sans Unicode', 'Palatino Linotype', 'Segoe Print', 'Segoe Script', 'Segoe UI', 'Tahoma',
  'Times New Roman', 'Trebuchet MS', 'Verdana', 'Roboto', 'Open Sans', 'Lato', 'Montserrat', 'Poppins', 'Inter',
  // Arabic
  'Arabic Typesetting', 'Sakkal Majalla', 'Simplified Arabic', 'Traditional Arabic', 'Dubai', 'Amiri', 'Cairo', 'Tajawal',
  'Almarai', 'Noto Naskh Arabic', 'Noto Kufi Arabic', 'Noto Sans Arabic',
];

/** Fonts read from this computer (Local Font Access), shared by every font box. */
const localFonts = signal<string[]>([]);
let ids = 0;

/**
 * A font name box: type any font, pick a suggestion, or (Chrome / Edge) "My fonts" lists every font installed on this
 * computer. The font is drawn where the report is shown, so it must be installed there, or loaded by the page as a web
 * font; a list such as "Cairo, Tahoma, sans-serif" falls back to the next one.
 */
@Component({
  selector: 'rpt-font-input',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <input
      [attr.list]="listId"
      [value]="value()"
      [placeholder]="placeholder()"
      [style.font-family]="value() || null"
      (change)="pick($any($event.target).value)"
      title="Any font name; a list such as 'Cairo, Tahoma, sans-serif' falls back to the next one"
    />
    @if (canListLocal) {
      <button type="button" class="small" title="List the fonts installed on this computer (the browser asks first)" (click)="loadLocal()">My fonts</button>
    }
    <datalist [id]="listId">
      @for (p of presets; track p.value) {
        <option [value]="p.value">{{ p.label }}</option>
      }
      @for (f of local(); track f) {
        <option [value]="f"></option>
      }
      @for (f of common; track f) {
        <option [value]="f"></option>
      }
    </datalist>
  `,
  styles: [':host { display: flex; gap: 4px; align-items: center; } input { flex: 1; min-width: 0; }'],
})
export class FontInputComponent {
  readonly value = input('');
  readonly placeholder = input('Font name');
  readonly valueChange = output<string>();

  protected readonly listId = `rpt-fonts-${++ids}`;
  protected readonly presets = PRESETS;
  protected readonly common = COMMON;
  protected readonly local = localFonts;
  protected readonly canListLocal = typeof window !== 'undefined' && 'queryLocalFonts' in window;

  protected pick(v: string): void {
    this.valueChange.emit(v.trim());
  }

  /** Local Font Access API: the browser asks the user for permission, then returns the installed fonts. */
  protected async loadLocal(): Promise<void> {
    if (localFonts().length) return;
    try {
      const query = (window as unknown as { queryLocalFonts: () => Promise<{ family: string }[]> }).queryLocalFonts;
      const fonts = await query();
      localFonts.set([...new Set(fonts.map((f) => f.family))].sort((a, b) => a.localeCompare(b)));
    } catch {
      // permission refused or not supported: the typed name and the suggestions still work
    }
  }
}
