using MyReport.Model;
using QRCoder;

namespace MyReport.Engine;

/// <summary>Chart series (engine/chart.ts).</summary>
public static class Charts
{
    /// <summary>Categorical palette, assigned in fixed order.</summary>
    public static readonly string[] SeriesColors = ["#2a78d6", "#eb6834", "#1baf7a", "#eda100", "#e87ba4", "#008300", "#6250d6", "#e34948"];
    public const string OtherColor = "#9a9a96";

    public sealed record Series(string Name, double[] Values, string Color);
    public sealed record Data(string[] Categories, Series[] Series);

    private static double Num(object? v) => Expressions.ToNumber(v) is var d && double.IsFinite(d) ? d : 0;

    public static bool IsPie(ChartSpec s) => s.Type is "pie" or "doughnut";

    public static Data Build(ChartSpec spec, IReadOnlyList<Row> rows)
    {
        var pie = IsPie(spec);
        var fields = spec.ValueFields.Where(f => f != "").ToList();
        if (fields.Count == 0) fields.Add("");
        fields = fields.Take(pie ? 1 : SeriesColors.Length).ToList();

        var groups = new List<(string Name, List<Row> Rows)>();
        var index = new Dictionary<string, int>();
        var dateGroup = spec.DateGroup is "day" or "month" or "quarter" or "year" && spec.CategoryField != "" ? spec.DateGroup : null;
        var bucketOf = new Dictionary<string, DateTime>(); // date buckets: their start, for time order
        foreach (var r in rows)
        {
            var value = spec.CategoryField != "" ? Expressions.GetPath(r, spec.CategoryField) : null;
            string key;
            if (dateGroup != null && Expressions.ToDate(value) is { } d)
            {
                var start = DateBucket(d, dateGroup);
                key = DateBucketLabel(start, dateGroup);
                bucketOf[key] = start;
            }
            else key = spec.CategoryField != "" ? Expressions.Str(value ?? "(blank)") : "All";
            if (!index.TryGetValue(key, out var i)) { i = groups.Count; index[key] = i; groups.Add((key, [])); }
            groups[i].Rows.Add(r);
        }
        var cats = groups.Select(g => (g.Name, g.Rows, Values: fields.Select(f => Num(Expressions.Aggregate(spec.Aggregate, f, g.Rows))).ToArray())).ToList();
        if (dateGroup != null && spec.Sort is "category" or "none" or "")
            cats = cats.OrderBy(c => bucketOf.TryGetValue(c.Name, out var t) ? t : DateTime.MaxValue).ToList(); // time order
        else if (spec.Sort == "category") cats.Sort((a, b) => Expressions.NaturalCompare(a.Name, b.Name));
        else if (spec.Sort == "valueDesc") cats = cats.OrderByDescending(c => c.Values[0]).ToList();
        else if (spec.Sort == "valueAsc") cats = cats.OrderBy(c => c.Values[0]).ToList();

        var max = Math.Max(1, pie ? Math.Min(spec.MaxCategories > 0 ? spec.MaxCategories : SeriesColors.Length, SeriesColors.Length) : spec.MaxCategories > 0 ? spec.MaxCategories : 50);
        if (cats.Count > max)
        {
            if (pie)
            {
                var keep = cats.Take(max - 1).ToList();
                var rest = cats.Skip(max - 1).SelectMany(c => c.Rows).ToList();
                keep.Add(("Other", rest, fields.Select(f => Num(Expressions.Aggregate(spec.Aggregate, f, rest))).ToArray()));
                cats = keep;
            }
            else cats = cats.Take(max).ToList();
        }
        var names = cats.Select(c => c.Name).ToArray();
        if (pie) return new Data(names, [new Series(fields[0] == "" ? "Count" : fields[0], cats.Select(c => c.Values[0]).ToArray(), SeriesColors[0])]);
        return new Data(names, fields.Select((f, i) => new Series(f == "" ? "Count" : f, cats.Select(c => c.Values[i]).ToArray(), SeriesColors[i])).ToArray());
    }

    /// <summary>The start of the day, month, quarter or year a date falls in.</summary>
    public static DateTime DateBucket(DateTime d, string unit) => unit switch
    {
        "year" => new DateTime(d.Year, 1, 1),
        "quarter" => new DateTime(d.Year, (d.Month - 1) / 3 * 3 + 1, 1),
        "month" => new DateTime(d.Year, d.Month, 1),
        _ => d.Date,
    };

    /// <summary>2026 · Q1 2026 · Jan 2026 · the short date (same labels as engine/chart.ts).</summary>
    public static string DateBucketLabel(DateTime start, string unit) => unit switch
    {
        "year" => start.Year.ToString(System.Globalization.CultureInfo.InvariantCulture),
        "quarter" => $"Q{(start.Month - 1) / 3 + 1} {start.Year}",
        "month" => start.ToString("MMM yyyy", System.Globalization.CultureInfo.CurrentCulture),
        _ => start.ToString("d", System.Globalization.CultureInfo.CurrentCulture),
    };

    public static string SliceColor(string name, int i) => name == "Other" ? OtherColor : SeriesColors[i % SeriesColors.Length];

    /// <summary>"Nice" axis: rounded bounds and tick step.</summary>
    public static (double Min, double Max, double Step) NiceScale(double min, double max, int ticks = 5)
    {
        var lo = Math.Min(0, min);
        var hi = Math.Max(0, max);
        if (hi == lo) return (lo, lo + 1, 0.2);
        var raw = (hi - lo) / ticks;
        var mag = Math.Pow(10, Math.Floor(Math.Log10(raw)));
        var norm = raw / mag;
        var step = (norm <= 1 ? 1 : norm <= 2 ? 2 : norm <= 2.5 ? 2.5 : norm <= 5 ? 5 : 10) * mag;
        return (Math.Floor(lo / step) * step, Math.Ceiling(hi / step) * step, step);
    }

    /// <summary>Short tick label: 1.2K, 3.4M.</summary>
    public static string Compact(double n)
    {
        var a = Math.Abs(n);
        string F(double x) => Math.Round(x, 1).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture);
        if (a >= 1e9) return F(n / 1e9) + "B";
        if (a >= 1e6) return F(n / 1e6) + "M";
        if (a >= 1e3) return F(n / 1e3) + "K";
        return Math.Round(n, 2).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
    }
}

/// <summary>Code 128 and EAN-13 (engine/barcode.ts).</summary>
public static class Barcodes
{
    public sealed record Result(string Modules, string Text, string? Error = null);

    private static readonly string[] Code128 =
    [
        "212222", "222122", "222221", "121223", "121322", "131222", "122213", "122312", "132212", "221213",
        "221312", "231212", "112232", "122132", "122231", "113222", "123122", "123221", "223211", "221132",
        "221231", "213212", "223112", "312131", "311222", "321122", "321221", "312212", "322112", "322211",
        "212123", "212321", "232121", "111323", "131123", "131321", "112313", "132113", "132311", "211313",
        "231113", "231311", "112133", "112331", "132131", "113123", "113321", "133121", "313121", "211331",
        "231131", "213113", "213311", "213131", "311123", "311321", "331121", "312113", "312311", "332111",
        "314111", "221411", "431111", "111224", "111422", "121124", "121421", "141122", "141221", "112214",
        "112412", "122114", "122411", "142112", "142211", "241211", "221114", "413111", "241112", "134111",
        "111242", "121142", "121241", "114212", "124112", "124211", "411212", "421112", "421211", "212141",
        "214121", "412121", "111143", "111341", "131141", "114113", "114311", "411113", "411311", "113141",
        "114131", "311141", "411131", "211412", "211214", "211232", "2331112",
    ];
    private const int StartB = 104, StartC = 105, CodeB = 100, CodeC = 99, Stop = 106;

    private static string Modules(string widths) =>
        string.Concat(widths.Select((n, i) => new string(i % 2 == 0 ? '1' : '0', n - '0')));

    public static Result EncodeCode128(string value)
    {
        if (value == "") return new("", "", "Empty value");
        if (!value.All(c => c >= 32 && c <= 126)) return new("", value, "Code 128 supports printable ASCII only");
        int DigitRun(int i) { var n = 0; while (i + n < value.Length && char.IsAsciiDigit(value[i + n])) n++; return n; }
        var codes = new List<int>();
        var setC = DigitRun(0) >= 4;
        codes.Add(setC ? StartC : StartB);
        var k = 0;
        while (k < value.Length)
        {
            var run = DigitRun(k);
            if (setC)
            {
                if (run >= 2) { codes.Add(int.Parse(value.AsSpan(k, 2))); k += 2; continue; }
                codes.Add(CodeB);
                setC = false;
            }
            if (run >= 4)
            {
                if (run % 2 == 1) { codes.Add(value[k] - 32); k++; }
                codes.Add(CodeC);
                setC = true;
                continue;
            }
            codes.Add(value[k] - 32);
            k++;
        }
        var checksum = codes.Select((c, idx) => c * (idx == 0 ? 1 : idx)).Sum() % 103;
        codes.Add(checksum);
        codes.Add(Stop);
        return new(string.Concat(codes.Select(c => Modules(Code128[c]))), value);
    }

    private static readonly string[] EanL = ["0001101", "0011001", "0010011", "0111101", "0100011", "0110001", "0101111", "0111011", "0110111", "0001011"];
    private static readonly string[] EanR = EanL.Select(p => new string(p.Select(b => b == '1' ? '0' : '1').ToArray())).ToArray();
    private static readonly string[] EanG = EanR.Select(p => new string(p.Reverse().ToArray())).ToArray();
    private static readonly string[] EanParity = ["LLLLLL", "LLGLGG", "LLGGLG", "LLGGGL", "LGLLGG", "LGGLLG", "LGGGLL", "LGLGLG", "LGLGGL", "LGGLGL"];

    public static int Ean13CheckDigit(string first12) => (10 - first12.Select((d, i) => (d - '0') * (i % 2 == 0 ? 1 : 3)).Sum() % 10) % 10;

    public static Result EncodeEan13(string value)
    {
        var v = string.Concat(value.Where(c => !char.IsWhiteSpace(c)));
        if (v.Length is < 12 or > 13 || !v.All(char.IsAsciiDigit)) return new("", value, "EAN-13 needs 12 or 13 digits");
        var check = Ean13CheckDigit(v[..12]);
        if (v.Length == 13 && v[12] - '0' != check) return new("", value, $"Invalid check digit (expected {check})");
        var digits = v[..12] + check;
        var parity = EanParity[digits[0] - '0'];
        var m = "101";
        for (var i = 1; i <= 6; i++) m += (parity[i - 1] == 'L' ? EanL : EanG)[digits[i] - '0'];
        m += "01010";
        for (var i = 7; i <= 12; i++) m += EanR[digits[i] - '0'];
        return new(m + "101", digits);
    }

    public static Result Encode(string symbology, string value) => symbology == "ean13" ? EncodeEan13(value) : EncodeCode128(value);
}

/// <summary>
/// QR codes: text as UTF-8 (so Arabic text scans correctly). A value starting with "!" is a message shown instead of a code.
/// </summary>
public static class QrCodes
{
    public sealed record Result(bool[,] Modules, int Size, string? Error = null);

    /// <summary>The most bytes one QR code (version 40) holds at each error correction level.</summary>
    public static int Capacity(string level) => level switch { "L" => 2953, "Q" => 1663, "H" => 1273, _ => 2331 };

    /// <summary>The content options of a QR code element (QrSpec.Content).</summary>
    public static readonly string[] Contents = ["text", "link", "data"];

    public static Result Encode(string value, string level)
    {
        if (value == "") return new(new bool[0, 0], 0, "Empty value");
        if (value.StartsWith("!", StringComparison.Ordinal)) return new(new bool[0, 0], 0, value[1..]); // a message instead of a code
        try
        {
            var ecc = level switch { "L" => QRCodeGenerator.ECCLevel.L, "Q" => QRCodeGenerator.ECCLevel.Q, "H" => QRCodeGenerator.ECCLevel.H, _ => QRCodeGenerator.ECCLevel.M };
            using var gen = new QRCodeGenerator();
            using var data = gen.CreateQrCode(value, ecc, forceUtf8: true);
            const int quiet = 4; // QRCoder adds a 4-module quiet zone; the box is the quiet zone
            var full = data.ModuleMatrix;
            var size = full.Count - quiet * 2;
            var m = new bool[size, size];
            for (var r = 0; r < size; r++)
            for (var c = 0; c < size; c++)
                m[r, c] = full[r + quiet][c + quiet];
            return new(m, size);
        }
        catch
        {
            return new(new bool[0, 0], 0, $"Too long for a QR code ({System.Text.Encoding.UTF8.GetByteCount(value):N0} bytes; at most {Capacity(level):N0} at level {level})");
        }
    }
}
