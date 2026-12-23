using System.Globalization;
using System.Text.RegularExpressions;
using MyReport.Model;

namespace MyReport.Engine;

/// <summary>What a field holds, from its values.</summary>
public sealed class FieldProfile
{
    public required string Name { get; init; }
    /// <summary>number | date | string | boolean.</summary>
    public required string Type { get; init; }
    /// <summary>measure (a number to add up) | dimension (a few repeating values) | date | id | label (names) | latitude | longitude | text.</summary>
    public string Role { get; set; } = "text";
    public int Count { get; init; }
    public int Empty { get; init; }
    public int Distinct { get; init; }
    public double? Min { get; init; }
    public double? Max { get; init; }
    public double? Sum { get; init; }
    public double? Mean { get; init; }
    public double? StdDev { get; init; }
    public DateTime? From { get; init; }
    public DateTime? To { get; init; }
    /// <summary>The most frequent values (up to 5) with their row counts.</summary>
    public List<(string Value, int Count)> Top { get; init; } = new();
}

/// <summary>One finding: what was seen in the data, how notable it is (0–1), and what to add to the report for it.</summary>
public sealed record Insight(string Kind, string Title, string Detail, double Score, string? SuggestionId = null);

/// <summary>A report addition the analysis recommends; <see cref="Insights.Apply"/> adds it.</summary>
public sealed class Suggestion
{
    public required string Id { get; init; }
    /// <summary>kpis | bar | pie | line | crosstab | map | group | highlight.</summary>
    public required string Kind { get; init; }
    public required string Title { get; init; }
    public required string Why { get; init; }
    /// <summary>Adds the elements to the report (see <see cref="Insights.Apply"/>).</summary>
    public required Func<ReportDefinition, bool> Build { get; init; }
}

public sealed class Analysis
{
    public int Rows { get; init; }
    public List<FieldProfile> Fields { get; init; } = new();
    public List<Insight> Insights { get; init; } = new();
    public List<Suggestion> Suggestions { get; init; } = new();
    public string? Measure { get; init; }
    public string? Label { get; init; }
}

/// <summary>
/// Looks at the report's data and finds what is worth showing: concentration (a few customers make most of the sales),
/// trends over time, outliers, correlations, gaps and dominant values; and suggests report elements for them
/// (KPI tiles, charts, a cross table, a map, groups, highlights). No AI: the AI assistant gets this as its starting point.
/// </summary>
public static class Insights
{
    private static readonly CultureInfo Cul = CultureInfo.CurrentCulture;
    private static readonly Regex IdName = new(@"(^id$|id$|_id$|^code$|code$|^no$|^num$|number$|phone|mobile|fax|zip|postal|postcode|^key$|guid|uuid)", RegexOptions.IgnoreCase);
    private static readonly Regex MeasureName = new(@"amount|total|sales|revenue|price|cost|profit|value|qty|quantity|freight|balance|salary|net|gross|tax|discount|paid|due|weight|score|units", RegexOptions.IgnoreCase);
    private static readonly Regex LabelName = new(@"name|title|customer|client|product|item|employee|company|vendor|supplier|description", RegexOptions.IgnoreCase);

    public static Analysis Analyze(IReadOnlyList<FieldInfo> fields, IReadOnlyList<Row> rows)
    {
        var profiles = fields.Select(f => Profile(f, rows)).ToList();
        AssignRoles(profiles, rows.Count);
        var measures = profiles.Where(p => p.Role == "measure").OrderByDescending(p => MeasureName.IsMatch(p.Name)).ThenByDescending(p => Math.Abs(p.Sum ?? 0)).ToList();
        var measure = measures.FirstOrDefault();
        var dims = profiles.Where(p => p.Role == "dimension").OrderBy(p => p.Distinct).ToList();
        var dates = profiles.Where(p => p.Role == "date").ToList();
        var label = profiles.Where(p => p.Role == "label").OrderByDescending(p => LabelName.IsMatch(p.Name)).ThenByDescending(p => p.Distinct).FirstOrDefault()
                    ?? dims.LastOrDefault();

        var insights = new List<Insight>();
        var sugg = new List<Suggestion>();
        string Add(Suggestion s) { if (sugg.All(x => x.Id != s.Id)) sugg.Add(s); return s.Id; }

        // Overview + KPI tiles.
        if (rows.Count > 0)
        {
            var parts = new List<string> { $"{rows.Count:N0} rows" };
            foreach (var m in measures.Take(2)) parts.Add($"{m.Name} total {Fmt(m.Sum)} (average {Fmt(m.Mean)})");
            if (dates.FirstOrDefault() is { From: not null } d0) parts.Add($"{d0.Name} from {d0.From:d} to {d0.To:d}");
            var sid = Add(Kpis(measures, dims, label));
            insights.Add(new Insight("overview", "Overview", string.Join(" · ", parts) + ".", 0.3, sid));
        }

        // Concentration and dominance per dimension.
        foreach (var dim in dims.Concat(label != null && label.Role == "label" ? [label] : []))
        {
            var groups = GroupSum(rows, dim.Name, measure?.Name);
            if (groups.Count < 2) continue;
            var total = groups.Sum(g => g.Value);
            if (total <= 0) continue;
            var what = measure?.Name ?? "rows";
            var top = groups[0];
            var topShare = top.Value / total;
            var k80 = 0;
            for (double acc = 0; k80 < groups.Count && acc < total * 0.8; k80++) acc += groups[k80].Value;
            var share80 = (double)k80 / groups.Count;
            if (groups.Count >= 5 && share80 <= 0.3)
            {
                var top3 = groups.Take(3).ToList();
                var sid = dim.Role == "dimension" ? Add(Bar(dim, measure, groups.Count)) : null;
                insights.Add(new Insight("concentration", $"A few {Plural(dim.Name)} make most of the {what}",
                    $"{k80} of {groups.Count} {Plural(dim.Name)} ({share80:P0}) make 80% of {what}. The top 3 — {string.Join(", ", top3.Select(g => $"{g.Key} ({g.Value / total:P0})"))} — make {top3.Sum(g => g.Value) / total:P0}.",
                    0.6 + (0.3 - share80), sid));
            }
            else if (topShare >= 0.5 && groups.Count <= 20)
            {
                insights.Add(new Insight("dominant", $"{top.Key} dominates {dim.Name}",
                    $"{top.Key} is {topShare:P0} of {what}; the next is {groups[1].Key} with {groups[1].Value / total:P0}.", 0.45 + topShare * 0.3,
                    dim.Role == "dimension" ? Add(groups.Count <= 6 ? Pie(dim, measure) : Bar(dim, measure, groups.Count)) : null));
            }
            else if (dim.Role == "dimension" && groups.Count <= 30)
            {
                insights.Add(new Insight("breakdown", $"{what} by {dim.Name}",
                    $"Largest: {top.Key} ({topShare:P0}); smallest: {groups[^1].Key} ({groups[^1].Value / total:P0}) across {groups.Count} {Plural(dim.Name)}.", 0.25,
                    Add(groups.Count <= 6 ? Pie(dim, measure) : Bar(dim, measure, groups.Count))));
            }
        }

        // Segment gaps: averages that differ a lot between the values of a dimension.
        if (measure != null)
            foreach (var dim in dims.Where(d => d.Distinct is >= 2 and <= 20))
            {
                var avgs = rows.GroupBy(r => Str(r.GetValueOrDefault(dim.Name))).Where(g => g.Key != "" && g.Count() >= 3)
                    .Select(g => (Key: g.Key, Avg: g.Select(r => Num(r.GetValueOrDefault(measure.Name))).Where(v => v != null).Select(v => v!.Value).DefaultIfEmpty().Average()))
                    .OrderByDescending(x => x.Avg).ToList();
                if (avgs.Count < 2 || avgs[^1].Avg <= 0) continue;
                var ratio = avgs[0].Avg / avgs[^1].Avg;
                if (ratio >= 2)
                    insights.Add(new Insight("segments", $"Average {measure.Name} differs by {dim.Name}",
                        $"Average {measure.Name} for {avgs[0].Key} is {Fmt(avgs[0].Avg)}, {ratio:0.#}× {avgs[^1].Key}'s {Fmt(avgs[^1].Avg)}.", Math.Min(0.75, 0.4 + ratio / 20)));
            }

        // Trend over time.
        if (measure != null || rows.Count > 0)
            foreach (var date in dates.Take(1))
                if (Trend(rows, date, measure) is { } t)
                {
                    var sid = Add(Line(date, measure));
                    insights.Add(t with { SuggestionId = sid });
                }

        // Outliers.
        foreach (var m in measures.Take(3))
        {
            if (m.StdDev is not > 0 || m.Count < 20) continue;
            var limit = m.Mean!.Value + 3 * m.StdDev.Value;
            var high = rows.Select(r => (Row: r, V: Num(r.GetValueOrDefault(m.Name)))).Where(x => x.V > limit).OrderByDescending(x => x.V).ToList();
            if (high.Count == 0 || high.Count > m.Count * 0.02) continue;
            var examples = high.Take(3).Select(x => Fmt(x.V) + (label != null ? $" ({Str(x.Row.GetValueOrDefault(label.Name))})" : ""));
            insights.Add(new Insight("outliers", $"{high.Count} unusually large {m.Name} value{(high.Count == 1 ? "" : "s")}",
                $"Above {Fmt(limit)} (3 standard deviations over the average {Fmt(m.Mean)}): {string.Join(", ", examples)}.", 0.55,
                Add(Highlight(m, limit))));
        }

        // Correlations between measures.
        var nums = profiles.Where(p => p.Role == "measure").Take(8).ToList();
        for (var i = 0; i < nums.Count; i++)
            for (var j = i + 1; j < nums.Count; j++)
                if (Pearson(rows, nums[i].Name, nums[j].Name) is { } r && Math.Abs(r) >= 0.7)
                    insights.Add(new Insight("correlation", $"{nums[i].Name} and {nums[j].Name} move together",
                        $"Correlation {r:0.00}: {(r > 0 ? "when one is higher, so is the other" : "when one is higher, the other is lower")}.", 0.35 + Math.Abs(r) * 0.2));

        // Two dimensions + a measure → cross table.
        if (dims.Count >= 2 && dims[0].Distinct <= 12 && dims[1].Distinct <= 40)
            Add(Crosstab(dims[1], dims[0], measure));
        // A map when there are coordinates.
        if (profiles.FirstOrDefault(p => p.Role == "latitude") is { } lat && profiles.FirstOrDefault(p => p.Role == "longitude") is { } lng)
        {
            var sid = Add(MapSug(lat, lng, label));
            insights.Add(new Insight("map", "The data has locations", $"{lat.Name} / {lng.Name} can be shown on a map.", 0.4, sid));
        }
        // Grouping by the main dimension.
        if (dims.Where(d => d.Distinct is >= 2 and <= 40).OrderBy(d => Math.Abs(d.Distinct - 8)).FirstOrDefault() is { } gdim)
            Add(GroupSug(gdim, measure));

        // Missing data.
        foreach (var p in profiles.Where(p => p.Count > 0 && p.Empty > 0))
        {
            var share = (double)p.Empty / p.Count;
            if (share >= 0.05)
                insights.Add(new Insight("missing", $"{p.Name} is often empty", $"{p.Empty:N0} of {p.Count:N0} rows ({share:P0}) have no {p.Name}.", 0.2 + Math.Min(0.3, share / 2)));
        }

        return new Analysis
        {
            Rows = rows.Count,
            Fields = profiles,
            Insights = insights.OrderByDescending(x => x.Score).Take(14).ToList(),
            Suggestions = sugg,
            Measure = measure?.Name,
            Label = label?.Name,
        };
    }

    // ── profiling ────────────────────────────────────────────────────────────────────────────────

    private static FieldProfile Profile(FieldInfo f, IReadOnlyList<Row> rows)
    {
        int empty = 0, numbers = 0, dates = 0, bools = 0, texts = 0;
        var distinct = new Dictionary<string, int>();
        double sum = 0, sumSq = 0, min = double.MaxValue, max = double.MinValue;
        DateTime from = DateTime.MaxValue, to = DateTime.MinValue;
        foreach (var r in rows)
        {
            var v = r.GetValueOrDefault(f.Name);
            if (v is null || v is string { Length: 0 }) { empty++; continue; }
            var s = Str(v);
            if (distinct.Count < 5000 || distinct.ContainsKey(s)) distinct[s] = distinct.GetValueOrDefault(s) + 1;
            if (v is bool) { bools++; continue; }
            if (Expressions.IsNumeric(v) || (f.Type == "number" && Num(v) != null))
            {
                var n = Num(v)!.Value;
                numbers++; sum += n; sumSq += n * n;
                if (n < min) min = n;
                if (n > max) max = n;
                continue;
            }
            if (v is DateTime or DateTimeOffset || (f.Type is "date" or "datetime" && Expressions.ToDate(v) != null) || (v is string str && LooksLikeDate(str)))
            {
                var d = Expressions.ToDate(v);
                if (d != null) { dates++; if (d < from) from = d.Value; if (d > to) to = d.Value; continue; }
            }
            texts++;
        }
        var filled = rows.Count - empty;
        var type = filled == 0 ? f.Type : numbers >= filled * 0.95 ? "number" : dates >= filled * 0.95 ? "date" : bools >= filled * 0.95 ? "boolean" : "string";
        var mean = numbers > 0 ? sum / numbers : (double?)null;
        var sd = numbers > 1 ? Math.Sqrt(Math.Max(0, (sumSq - numbers * mean!.Value * mean.Value) / (numbers - 1))) : (double?)null;
        return new FieldProfile
        {
            Name = f.Name, Type = type, Count = rows.Count, Empty = empty, Distinct = distinct.Count,
            Min = numbers > 0 ? min : null, Max = numbers > 0 ? max : null, Sum = type == "number" ? sum : null, Mean = type == "number" ? mean : null,
            StdDev = type == "number" ? sd : null,
            From = dates > 0 ? from : null, To = dates > 0 ? to : null,
            Top = distinct.OrderByDescending(kv => kv.Value).Take(5).Select(kv => (kv.Key, kv.Value)).ToList(),
        };
    }

    private static bool LooksLikeDate(string s) => s.Length is >= 8 and <= 33 && Regex.IsMatch(s, @"^\d{4}-\d{2}-\d{2}([T ]\d{2}:\d{2}(:\d{2}(\.\d+)?)?(Z|[+-]\d{2}:?\d{2})?)?$");

    private static void AssignRoles(List<FieldProfile> ps, int rows)
    {
        foreach (var p in ps)
        {
            var name = p.Name;
            p.Role = p.Type switch
            {
                "date" => "date",
                "boolean" => "dimension",
                "number" when Regex.IsMatch(name, @"^(lat|latitude)$|_lat$|latitude$", RegexOptions.IgnoreCase) && p.Min >= -90 && p.Max <= 90 => "latitude",
                "number" when Regex.IsMatch(name, @"^(lng|lon|long|longitude)$|_(lng|lon)$|longitude$", RegexOptions.IgnoreCase) && p.Min >= -180 && p.Max <= 180 => "longitude",
                "number" when IdName.IsMatch(name) || (p.Distinct == p.Count - p.Empty && p.Count > 20 && p.Min >= 0 && IsWhole(p) && !MeasureName.IsMatch(name)) => "id",
                "number" when Regex.IsMatch(name, @"^(year|month|quarter|week|day)$", RegexOptions.IgnoreCase) => "dimension",
                "number" when p.Distinct <= 12 && rows > 50 && IsWhole(p) && !MeasureName.IsMatch(name) => "dimension",
                "number" => "measure",
                _ when IdName.IsMatch(name) => "id",
                _ when p.Distinct >= 2 && p.Distinct <= Math.Max(12, Math.Min(60, rows / 4)) => "dimension",
                _ when p.Distinct > 1 && p.Top.FirstOrDefault().Value.Length <= 80 => "label",
                _ => "text",
            };
        }
    }

    private static bool IsWhole(FieldProfile p) => p.Min is { } a && p.Max is { } b && a == Math.Floor(a) && b == Math.Floor(b) && (p.Sum ?? 0) == Math.Floor(p.Sum ?? 0);

    // ── computations ─────────────────────────────────────────────────────────────────────────────

    private static List<(string Key, double Value)> GroupSum(IReadOnlyList<Row> rows, string dim, string? measure)
    {
        var d = new Dictionary<string, double>();
        foreach (var r in rows)
        {
            var k = Str(r.GetValueOrDefault(dim));
            if (k == "") continue;
            d[k] = d.GetValueOrDefault(k) + (measure == null ? 1 : Num(r.GetValueOrDefault(measure)) ?? 0);
        }
        return d.Select(kv => (kv.Key, kv.Value)).OrderByDescending(x => x.Value).ToList();
    }

    private static Insight? Trend(IReadOnlyList<Row> rows, FieldProfile date, FieldProfile? measure)
    {
        if (date.From is not { } from || date.To is not { } to) return null;
        var span = to - from;
        if (span.TotalDays < 2) return null;
        var unit = span.TotalDays > 3 * 365 ? "year" : span.TotalDays > 62 ? "month" : "day";
        string Key(DateTime d) => unit == "year" ? d.ToString("yyyy", Cul) : unit == "month" ? d.ToString("MMM yyyy", Cul) : d.ToString("d", Cul);
        DateTime Bucket(DateTime d) => unit == "year" ? new DateTime(d.Year, 1, 1) : unit == "month" ? new DateTime(d.Year, d.Month, 1) : d.Date;
        var buckets = new SortedDictionary<DateTime, double>();
        foreach (var r in rows)
        {
            if (Expressions.ToDate(r.GetValueOrDefault(date.Name)) is not { } d) continue;
            var b = Bucket(d);
            buckets[b] = buckets.GetValueOrDefault(b) + (measure == null ? 1 : Num(r.GetValueOrDefault(measure.Name)) ?? 0);
        }
        if (buckets.Count < 3) return null;
        var list = buckets.ToList();
        var what = measure?.Name ?? "Rows";
        var last = list[^1];
        var prev = list[^2];
        var best = list.MaxBy(x => x.Value);
        var worst = list.MinBy(x => x.Value);
        // Least-squares slope over the buckets, as % of the average per bucket.
        var n = list.Count;
        var xm = (n - 1) / 2.0;
        var ym = list.Average(x => x.Value);
        var slope = list.Select((x, i) => (i - xm) * (x.Value - ym)).Sum() / Math.Max(1e-9, list.Select((_, i) => (i - xm) * (i - xm)).Sum());
        var pct = ym != 0 ? slope / Math.Abs(ym) : 0;
        var direction = pct > 0.02 ? "rising" : pct < -0.02 ? "falling" : "flat";
        var change = prev.Value != 0 ? (last.Value - prev.Value) / Math.Abs(prev.Value) : (double?)null;
        var detail = $"{what} per {unit} is {direction} ({(pct >= 0 ? "+" : "")}{pct:P1} per {unit} on average). " +
                     $"Best {unit}: {Key(best.Key)} ({Fmt(best.Value)}); weakest: {Key(worst.Key)} ({Fmt(worst.Value)})." +
                     (change != null ? $" Last {unit} ({Key(last.Key)}) vs the one before: {(change >= 0 ? "+" : "")}{change:P0}." : "");
        if (unit != "year" && last.Key == Bucket(to) && to.Day < (unit == "month" ? DateTime.DaysInMonth(to.Year, to.Month) : 1))
            detail += $" ({Key(last.Key)} may not be complete.)";
        return new Insight("trend", $"{what} over time: {direction}", detail, 0.5 + Math.Min(0.3, Math.Abs(pct) * 2));
    }

    private static double? Pearson(IReadOnlyList<Row> rows, string a, string b)
    {
        double sx = 0, sy = 0, sxx = 0, syy = 0, sxy = 0;
        var n = 0;
        foreach (var r in rows)
        {
            if (Num(r.GetValueOrDefault(a)) is not { } x || Num(r.GetValueOrDefault(b)) is not { } y) continue;
            n++; sx += x; sy += y; sxx += x * x; syy += y * y; sxy += x * y;
        }
        if (n < 10) return null;
        var den = Math.Sqrt((n * sxx - sx * sx) * (n * syy - sy * sy));
        return den > 0 ? (n * sxy - sx * sy) / den : null;
    }

    // ── suggestions ──────────────────────────────────────────────────────────────────────────────

    private static Suggestion Kpis(List<FieldProfile> measures, List<FieldProfile> dims, FieldProfile? label) => new()
    {
        Id = "kpis",
        Kind = "kpis",
        Title = "Key figures at the top (KPI tiles)",
        Why = "The totals a reader looks for first, in tiles at the top of the report.",
        Build = r =>
        {
            var tiles = new List<(string Label, string Value, FormatSpec Format)> { ("Rows", "{count()}", new FormatSpec { Kind = "number", Decimals = 0 }) };
            foreach (var m in measures.Take(2))
                tiles.Add(($"Total {Humanize(m.Name)}", $"{{sum({Defaults.FieldRef(m.Name)})}}", new FormatSpec { Kind = "number", Decimals = IsWhole(m) ? 0 : 2 }));
            if (measures.FirstOrDefault() is { } m0) tiles.Add(($"Average {Humanize(m0.Name)}", $"{{avg({Defaults.FieldRef(m0.Name)})}}", new FormatSpec { Kind = "number", Decimals = 2 }));
            var who = label ?? dims.LastOrDefault();
            if (who != null && tiles.Count < 4) tiles.Add(($"{Plural(Humanize(who.Name))}", $"{{distinctcount({Defaults.FieldRef(who.Name)})}}", new FormatSpec { Kind = "number", Decimals = 0 }));
            var band = Band(r, "reportHeader");
            var cw = Defaults.ContentWidth(r.Page);
            var y = Bottom(band) + 8;
            const double gap = 10, h = 58;
            var w = (cw - gap * (tiles.Count - 1)) / tiles.Count;
            for (var i = 0; i < tiles.Count; i++)
            {
                var x = i * (w + gap);
                var box = Defaults.CreateElement("rect", x, y);
                (box.W, box.H) = (w, h);
                box.Style.Background = "#f3f6fb";
                box.Style.BorderWidth = 1;
                box.Style.BorderColor = "#dbe3ef";
                box.Style.Radius = 8;
                var cap = Defaults.CreateElement("text", x + 10, y + 6);
                (cap.W, cap.H, cap.Text) = (w - 20, 16, tiles[i].Label);
                cap.Style.FontSize = 11;
                cap.Style.Color = "#5b6b82";
                var val = Defaults.CreateElement("field", x + 10, y + 22);
                (val.W, val.H, val.Text, val.Format) = (w - 20, 30, tiles[i].Value, tiles[i].Format);
                val.Style.FontSize = 20;
                val.Style.Bold = true;
                val.Style.Color = "#1f3a68";
                band.Elements.AddRange([box, cap, val]);
            }
            band.Height = Math.Max(band.Height, y + h + 8);
            return true;
        },
    };

    private static Suggestion Bar(FieldProfile dim, FieldProfile? m, int count) => new()
    {
        Id = $"bar:{dim.Name}",
        Kind = "bar",
        Title = $"Bar chart: {(m != null ? Humanize(m.Name) : "rows")} by {Humanize(dim.Name)}{(count > 10 ? " (top 10)" : "")}",
        Why = $"Compares the {Plural(dim.Name)}, largest first.",
        Build = r => AddChart(r, dim.Name, m?.Name, count > 8 ? "hbar" : "bar", "valueDesc", Math.Min(10, count), full: true, null),
    };

    private static Suggestion Pie(FieldProfile dim, FieldProfile? m) => new()
    {
        Id = $"pie:{dim.Name}",
        Kind = "pie",
        Title = $"Doughnut chart: share of {(m != null ? Humanize(m.Name) : "rows")} by {Humanize(dim.Name)}",
        Why = "Few values: shows each one's share of the whole.",
        Build = r => AddChart(r, dim.Name, m?.Name, "doughnut", "valueDesc", 8, full: false, null),
    };

    private static Suggestion Line(FieldProfile date, FieldProfile? m)
    {
        var days = date.From is { } a && date.To is { } b ? (b - a).TotalDays : 0;
        var unit = days > 3 * 365 ? "year" : days > 62 ? "month" : "day";
        return new()
        {
            Id = $"line:{date.Name}",
            Kind = "line",
            Title = $"Line chart: {(m != null ? Humanize(m.Name) : "rows")} per {unit} ({Humanize(date.Name)})",
            Why = "Shows the trend over time.",
            Build = r => AddChart(r, date.Name, m?.Name, "line", "category", 400, full: true, unit),
        };
    }

    private static bool AddChart(ReportDefinition r, string category, string? measure, string type, string sort, int max, bool full, string? dateGroup)
    {
        var band = Band(r, "reportFooter");
        var cw = Defaults.ContentWidth(r.Page);
        var w = full ? cw : Math.Min(cw, Math.Floor((cw - 12) / 2));
        // A half-width chart goes beside the last half-width chart when there is room on its right.
        var last = band.Elements.LastOrDefault();
        var beside = !full && last is { Kind: "chart" } && last.X + last.W + 12 + w <= cw + 0.5 && last.W < cw - 1;
        var el = Defaults.CreateElement("chart", beside ? last!.X + last.W + 12 : 0, beside ? last!.Y : Bottom(band) + 10);
        el.W = w;
        el.H = 240;
        el.Chart = new ChartSpec
        {
            Type = type,
            Title = $"{(measure != null ? Humanize(measure) : "Rows")} {(dateGroup != null ? "per " + dateGroup : "by " + Humanize(category))}",
            DateGroup = dateGroup,
            CategoryField = category,
            ValueFields = measure != null ? [measure] : [],
            Aggregate = measure != null ? "sum" : "count",
            Sort = sort,
            MaxCategories = max,
            ShowLegend = type is "pie" or "doughnut",
            ShowValues = type is "bar" or "hbar",
        };
        band.Elements.Add(el);
        band.Height = Math.Max(band.Height, el.Y + el.H + 8);
        return true;
    }

    private static Suggestion Crosstab(FieldProfile rowDim, FieldProfile colDim, FieldProfile? m) => new()
    {
        Id = $"crosstab:{rowDim.Name}:{colDim.Name}",
        Kind = "crosstab",
        Title = $"Cross table: {(m != null ? Humanize(m.Name) : "rows")} by {Humanize(rowDim.Name)} and {Humanize(colDim.Name)}",
        Why = "Two breakdowns at once, with totals.",
        Build = r =>
        {
            var band = Band(r, "reportFooter");
            var el = Defaults.CreateElement("crosstab", 0, Bottom(band) + 10);
            el.W = Defaults.ContentWidth(r.Page);
            el.H = 120;
            el.Crosstab = new CrossTabSpec { RowField = rowDim.Name, ColumnField = colDim.Name, ValueField = m?.Name ?? "", Aggregate = m != null ? "sum" : "count" };
            band.Elements.Add(el);
            band.Height = Math.Max(band.Height, el.Y + el.H + 8);
            return true;
        },
    };

    private static Suggestion MapSug(FieldProfile lat, FieldProfile lng, FieldProfile? label) => new()
    {
        Id = "map",
        Kind = "map",
        Title = "Map of the locations",
        Why = "Every row as a marker on a street map.",
        Build = r =>
        {
            var band = Band(r, "reportFooter");
            var el = Defaults.CreateElement("map", 0, Bottom(band) + 10);
            el.W = Defaults.ContentWidth(r.Page);
            el.H = 300;
            el.Style.BorderWidth = 1;
            el.Style.BorderColor = "#c9d1dd";
            el.Map = new MapSpec { LatField = lat.Name, LngField = lng.Name, Label = label != null ? $"{{{Defaults.FieldRef(label.Name)}}}" : "" };
            band.Elements.Add(el);
            band.Height = Math.Max(band.Height, el.Y + el.H + 8);
            return true;
        },
    };

    private static Suggestion GroupSug(FieldProfile dim, FieldProfile? m) => new()
    {
        Id = $"group:{dim.Name}",
        Kind = "group",
        Title = $"Group the rows by {Humanize(dim.Name)} with subtotals",
        Why = "Each group with its own header and total.",
        Build = r =>
        {
            if (r.Groups.Any(g => g.Field == dim.Name)) return false;
            var g = Defaults.AddGroup(r, dim.Name);
            if (m != null && r.Bands.FirstOrDefault(b => b.Type == "groupFooter" && b.GroupId == g.Id) is { } footer)
            {
                var cw = Defaults.ContentWidth(r.Page);
                var detail = r.Bands.FirstOrDefault(b => b.Type == "detail");
                var col = detail?.Elements.FirstOrDefault(e => e.Text.Contains(m.Name) && e.Kind == "field");
                var el = Defaults.CreateElement("field", col?.X ?? cw - 160, 4);
                el.W = col?.W ?? 160;
                el.H = 20;
                el.Text = $"{{sum({Defaults.FieldRef(m.Name)})}}";
                el.Format = col?.Format != null ? ReportJson.Clone(col.Format) : new FormatSpec { Kind = "number", Decimals = 2 };
                el.Style.Bold = true;
                el.Style.Align = "right";
                el.Style.BorderWidth = 1;
                el.Style.BorderSides = "top";
                el.Style.BorderColor = "#9aa5b5";
                footer.Elements.Add(el);
                footer.Height = Math.Max(footer.Height, 28);
            }
            return true;
        },
    };

    private static Suggestion Highlight(FieldProfile m, double limit) => new()
    {
        Id = $"highlight:{m.Name}",
        Kind = "highlight",
        Title = $"Highlight {Humanize(m.Name)} above {Fmt(limit)}",
        Why = "Outliers stand out in the list (red, bold).",
        Build = r =>
        {
            var targets = r.Bands.Where(b => b.Type == "detail").SelectMany(b => b.Elements)
                .Where(e => e.Kind == "field" && Regex.IsMatch(e.Text, @"\{\s*\[?" + Regex.Escape(m.Name) + @"\]?\s*\}")).ToList();
            if (targets.Count == 0) return false;
            foreach (var e in targets)
            {
                var opts = e.FieldOptions ??= new FieldOptions();
                opts.Rules ??= new();
                opts.Rules.Insert(0, new StyleRule { When = $"{Defaults.FieldRef(m.Name)} > {limit.ToString("0.##", CultureInfo.InvariantCulture)}", Color = "#c4372f", Bold = true });
            }
            return true;
        },
    };

    /// <summary>Adds the suggestion to the report. False when it does not apply (already there, or nothing to change).</summary>
    public static bool Apply(ReportDefinition r, Suggestion s) => s.Build(r);

    private static Band Band(ReportDefinition r, string type)
    {
        var b = r.Bands.FirstOrDefault(x => x.Type == type) ?? Defaults.AddBand(r, type);
        if (!b.Visible) b.Visible = true;
        return b;
    }

    private static double Bottom(Band b) => b.Elements.Count > 0 ? b.Elements.Max(e => e.Y + e.H) : 0;

    // ── helpers ──────────────────────────────────────────────────────────────────────────────────

    private static double? Num(object? v)
    {
        if (v is null) return null;
        if (Expressions.IsNumeric(v)) return Expressions.ToNumber(v);
        return v is string s && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : null;
    }

    private static string Str(object? v) => v is null ? "" : Expressions.Str(v).Trim();

    public static string Fmt(double? v) => v is not { } d ? "–" : Math.Abs(d) >= 100 || d == Math.Floor(d) ? d.ToString("N0", Cul) : d.ToString("N2", Cul);

    private static string Humanize(string name) => ColumnLayout.Humanize(name);

    private static string Plural(string name)
    {
        var n = Humanize(name).ToLower(Cul);
        return n.EndsWith('s') ? n : n.EndsWith('y') && n.Length > 2 && !"aeiou".Contains(n[^2]) ? n[..^1] + "ies" : n + "s";
    }
}
