import type { ReportDefinition, ReportElement, RowRule } from '../model/types';
import { evaluate, truthy, type EvalContext } from './expressions';

/**
 * The report's row rules (ReportDefinition.rowRules). The first rule whose condition holds for a row decides:
 *   remove: the row leaves the data (filterRows), so totals, groups and exports don't see it;
 *   hide:   the row is not printed (paginate), but still counts in totals and groups;
 *   style:  the row is printed with the rule's colours (buildDocument).
 * MyReport.Core/Engine/RowRules.cs is the same for the server and the desktop.
 */
export const hasRowRules = (r: ReportDefinition) => !!r.rowRules?.length;

/** The first rule that holds for ctx.row, or undefined. */
export function matchRowRule(r: ReportDefinition, ctx: EvalContext): RowRule | undefined {
  if (!r.rowRules?.length || !ctx.row) return undefined;
  for (const rule of r.rowRules) {
    if (!rule.when?.trim()) continue;
    try {
      if (truthy(evaluate(rule.when, ctx))) return rule;
    } catch {
      // an invalid condition never hides or colours a row
    }
  }
  return undefined;
}

export const isRowRemoved = (r: ReportDefinition, ctx: EvalContext) => matchRowRule(r, ctx)?.action === 'remove';
export const isRowHidden = (r: ReportDefinition, ctx: EvalContext) => matchRowRule(r, ctx)?.action === 'hide';

/** The style rule for the row, or undefined when the first matching rule hides or removes it. */
export function rowStyleFor(r: ReportDefinition, ctx: EvalContext): RowRule | undefined {
  const m = matchRowRule(r, ctx);
  return m && m.action !== 'hide' && m.action !== 'remove' ? m : undefined;
}

export const rowBackground = (s: RowRule | undefined): string | undefined =>
  s && s.background?.trim() && s.background !== 'transparent' ? s.background : undefined;

/** A text or field element with the row's colours (the element's own conditional rules still win). */
export function applyRowStyle(el: ReportElement, s: RowRule | undefined): ReportElement {
  if (!s || (el.kind !== 'text' && el.kind !== 'field')) return el;
  const style = { ...el.style };
  if (s.color?.trim()) style.color = s.color;
  if (s.bold) style.bold = true;
  if (s.italic) style.italic = true;
  if (s.fontFamily?.trim()) style.fontFamily = s.fontFamily.trim();
  if (s.fontSize && s.fontSize > 0) style.fontSize = s.fontSize;
  return { ...el, style };
}

/** True when the rule changes the font, so its rows are measured with it. */
export const changesFont = (s: RowRule | undefined) => !!s && (!!s.fontFamily?.trim() || (s.fontSize ?? 0) > 0);

/** The rule's corner radius for the row background (0 = square). */
export const rowRadius = (s: RowRule | undefined): number => (s?.radius && s.radius > 0 ? s.radius : 0);

/** A new rule as the designers add it. */
export const newRowRule = (): RowRule => ({ when: '', action: 'style', color: '', background: '#fde8e8', bold: false, italic: false });
