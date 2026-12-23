import type { ReportDefinition, ReportLanguage, ReportLocalization } from '../model/types';
import { contentWidth } from '../model/defaults';
import type { ParamValues } from './parameters';

// Reports in several languages, the same as the desktop engine (MyReport.Core/Engine/Localization.cs). Before a
// report is laid out, its texts are swapped for the chosen language's translations and, for a right-to-left
// language, the layout is mirrored. The language comes from the parameter @Language (the first language when it is
// missing or unknown). In formulas, tr("Total") is the translation in the printed language and tr("Total", "ar") the
// one in a given language, for bilingual reports.

export const LANGUAGE_PARAMETER = 'Language';

const RTL = new Set(['ar', 'he', 'iw', 'fa', 'ur', 'ps', 'ckb', 'yi', 'dv', 'sd', 'ug']);
const baseCode = (code: string) => code.split(/[-_]/)[0].toLowerCase();

export const isRtl = (l: ReportLanguage) => l.rtl ?? RTL.has(baseCode(l.code));

/** The language to print: @Language when it names one of the report's languages, otherwise the first. */
export function pickLanguage(r: ReportDefinition, params?: ParamValues): ReportLanguage | undefined {
  const langs = r.localization?.languages ?? [];
  if (!langs.length) return undefined;
  const wanted = String(params?.[LANGUAGE_PARAMETER] ?? '').trim().toLowerCase();
  if (!wanted) return langs[0];
  return (
    langs.find((l) => l.code.toLowerCase() === wanted || l.name.toLowerCase() === wanted) ??
    langs.find((l) => baseCode(l.code) === baseCode(wanted)) ??
    langs[0]
  );
}

function lookup(loc: ReportLocalization | undefined, text: string, code: string): string | undefined {
  const byLang = code && loc?.texts?.[text];
  if (!byLang) return undefined;
  if (byLang[code]?.trim()) return byLang[code];
  const b = baseCode(code);
  const k = Object.keys(byLang).find((x) => baseCode(x) === b && byLang[x]?.trim());
  return k ? byLang[k] : undefined;
}

const TR_CALL = /\btr\(\s*("(?:[^"\\]|\\.)*"|'(?:[^'\\]|\\.)*')\s*(?:,\s*("[^"]*"|'[^']*')\s*)?\)/g;
const unquote = (q: string) => q.slice(1, -1).replace(/\\(.)/g, (_, c: string) => (c === 'n' ? '\n' : c === 't' ? '\t' : c));

/** A text in a language: its translation when there is one, with tr() calls replaced by the translated string literal. */
export function translate(loc: ReportLocalization | undefined, text: string, code: string): string {
  if (!text) return text;
  const s = lookup(loc, text, code) ?? text;
  return s.includes('tr(')
    ? s.replace(TR_CALL, (_m, key: string, lang?: string) => quote(lookup(loc, unquote(key), lang ? lang.slice(1, -1) : code) ?? unquote(key)))
    : s;
}

/** A "double-quoted" formula string: only \ " and line breaks are escaped (the parser reads \x as x, \n as a line break). */
const quote = (s: string) => '"' + s.replace(/\\/g, '\\\\').replace(/"/g, '\\"').replace(/\n/g, '\\n') + '"';

const usesTr = (r: ReportDefinition) => r.bands.some((b) => b.elements.some((e) => (e.kind === 'text' || e.kind === 'field') && e.text.includes('tr(')));

/** The report as printed in the language chosen by @Language: a translated (and maybe mirrored) copy, or the report itself. */
export function localizeReport(r: ReportDefinition, params?: ParamValues): ReportDefinition {
  const lang = pickLanguage(r, params);
  if (!lang && !usesTr(r)) return r;
  const code = lang?.code ?? '';
  const copy: ReportDefinition = structuredClone(r);
  const loc = copy.localization;
  // lang(Item, Item_ar, Item_fr): the value of the printed language's position
  const index = Math.max(0, loc?.languages.findIndex((l) => l.code.toLowerCase() === code.toLowerCase()) ?? 0);
  const l = (s: string | undefined) => (s && index > 0 && s.includes('lang(') ? s.replace(/\blang\(\s*/g, `langat(${index}, `) : s ?? '');
  const t = (s: string) => l(translate(loc, s, code));
  copy.name = t(copy.name);
  for (const b of copy.bands)
    for (const e of b.elements) {
      if (e.kind === 'text' || e.kind === 'field') e.text = t(e.text);
      else if (e.kind === 'image' || e.kind === 'barcode' || e.kind === 'qrcode') e.text = l(e.text);
      if (e.visibleWhen) e.visibleWhen = l(e.visibleWhen);
      for (const c of e.table?.columns ?? []) {
        c.header = t(c.header);
        c.footer = t(c.footer);
        c.text = l(c.text);
      }
      if (e.chart) e.chart.title = t(e.chart.title);
      if (e.crosstab) e.crosstab.cornerText = t(e.crosstab.cornerText);
      if (e.map) e.map.label = t(e.map.label);
    }
  if (copy.watermark?.kind === 'text') copy.watermark.text = t(copy.watermark.text);

  const design = loc?.languages[0];
  if (design && lang && loc?.mirrorRtl !== false && isRtl(design) !== isRtl(lang)) mirror(copy);
  return copy;
}

const flip = <T extends string>(a: T): T => (a === 'left' ? 'right' : a === 'right' ? 'left' : a) as T;

/** Right to left: elements move to the other side of their band, left/right alignment and borders swap, table columns reverse. */
export function mirror(r: ReportDefinition): void {
  const width = contentWidth(r.page);
  for (const b of r.bands)
    for (const e of b.elements) {
      e.x = Math.max(0, width - e.x - e.w);
      e.style.align = flip(e.style.align);
      // borderSides is written by the desktop designer
      const style = e.style as { borderSides?: string };
      if (style.borderSides) style.borderSides = style.borderSides.split(' ').filter(Boolean).map(flip).join(' ');
      if (e.table) {
        e.table.columns.reverse();
        for (const c of e.table.columns) c.align = flip(c.align);
      }
    }
}
