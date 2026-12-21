using MyReport.Model;

namespace MyReport.Engine;

/// <summary>
/// The report's row rules (<see cref="ReportDefinition.RowRules"/>). The first rule whose condition holds for a row decides:
///   remove: the row leaves the data (Parameters.FilterRows), so totals, groups and exports don't see it;
///   hide:   the row is not printed (Paginator), but still counts in totals and groups;
///   style:  the row is printed with the rule's colours (DocumentBuilder).
/// engine/rowRules.ts is the same for the web.
/// </summary>
public static class RowRules
{
    public static bool Any(ReportDefinition r) => r.RowRules is { Count: > 0 };

    /// <summary>The first rule that holds for <paramref name="ctx"/>.Row, or null.</summary>
    public static RowRule? Match(ReportDefinition r, EvalContext ctx)
    {
        if (r.RowRules is not { Count: > 0 } rules || ctx.Row == null) return null;
        foreach (var rule in rules)
        {
            if (string.IsNullOrWhiteSpace(rule.When)) continue;
            try
            {
                if (Expressions.Truthy(Expressions.Evaluate(rule.When, ctx))) return rule;
            }
            catch { /* an invalid condition never hides or colours a row */ }
        }
        return null;
    }

    public static bool IsRemoved(ReportDefinition r, EvalContext ctx) => Match(r, ctx)?.Action == "remove";
    public static bool IsHidden(ReportDefinition r, EvalContext ctx) => Match(r, ctx)?.Action == "hide";

    /// <summary>The style rule for the row, or null when the first matching rule is not a style rule.</summary>
    public static RowRule? StyleFor(ReportDefinition r, EvalContext ctx) => Match(r, ctx) is { IsStyle: true } m ? m : null;

    /// <summary>A text or field element with the row's colours (the element's own conditional rules still win).</summary>
    public static ReportElement Apply(ReportElement el, RowRule? style)
    {
        if (style == null || el.Kind is not ("text" or "field")) return el;
        el = el.Copy();
        el.Style = el.Style.Copy();
        if (style.Color.Trim() != "") el.Style.Color = style.Color;
        if (style.Bold) el.Style.Bold = true;
        if (style.Italic) el.Style.Italic = true;
        if (!string.IsNullOrWhiteSpace(style.FontFamily)) el.Style.FontFamily = style.FontFamily.Trim();
        if (style.FontSize is double size && size > 0) el.Style.FontSize = size;
        return el;
    }

    public static bool HasBackground(RowRule? style) => style is { } s && s.Background.Trim() is { Length: > 0 } b && b != "transparent";

    /// <summary>The rule's corner radius for the row background (0 = square).</summary>
    public static double Radius(RowRule? style) => style?.Radius is double r && r > 0 ? r : 0;
}
