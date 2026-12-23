using System.Collections;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using MyReport.Model;

namespace MyReport.Engine;

/// <summary>What an expression can see: the current row, the rows in scope, page numbers, parameters.</summary>
public sealed record EvalContext
{
    public Row? Row { get; init; }
    /// <summary>Rows in the current scope (current group, or all rows for report bands).</summary>
    public IReadOnlyList<Row> Rows { get; init; } = [];
    public IReadOnlyList<Row> AllRows { get; init; } = [];
    public IReadOnlyList<Row> PageRows { get; init; } = [];
    public int RowNumber { get; init; }
    public int PageNumber { get; init; } = 1;
    public int TotalPages { get; init; } = 1;
    public string ReportName { get; init; } = "";
    public IReadOnlyDictionary<string, object?>? Params { get; init; }
    /// <summary>The whole loaded document (e.g. a receipt whose items are the rows); read as root.x.</summary>
    public object? Root { get; init; }

    public static readonly EvalContext Empty = new();
}

/// <summary>
/// The formula language of the web designer (engine/expressions.ts):
///   literals 123 1.5 "text" 'text' true false null · fields Customer address.city [Unit Price] · parameters @Country
///   operators + - * / % == = != &lt;&gt; &lt; &lt;= &gt; &gt;= &amp;&amp; and || or ! not  cond ? a : b
///   functions sum(Qty * Price) count() iif(…) upper(…) … · aggregates take an optional scope: report | page | group
///   specials PageNumber TotalPages Now Today RowNumber ReportName ReportUrl
/// </summary>
public static class Expressions
{
    /// <summary>
    /// Where the report server puts this document's link (ReportUrl: scan the QR code, get the PDF). A parameter
    /// name can't start with $, so it never clashes with the report's own parameters.
    /// </summary>
    public const string ReportUrlKey = "$ReportUrl";

    // ── values ──────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Follows a dot path through nested objects/arrays. False when a step is missing.</summary>
    public static bool TryGetPath(object? obj, string path, out object? value)
    {
        value = obj;
        foreach (var part in path.Split('.'))
        {
            switch (value)
            {
                case null:
                    return false;
                case IDictionary<string, object?> d:
                    if (!d.TryGetValue(part, out value))
                    {
                        // case-insensitive fallback (database column names)
                        var k = d.Keys.FirstOrDefault(x => string.Equals(x, part, StringComparison.OrdinalIgnoreCase));
                        if (k == null) { value = null; return false; }
                        value = d[k];
                    }
                    break;
                case IList list when int.TryParse(part, out var i):
                    if (i < 0 || i >= list.Count) { value = null; return false; }
                    value = list[i];
                    break;
                default:
                    value = null;
                    return false;
            }
        }
        return true;
    }

    public static object? GetPath(object? obj, string path) => TryGetPath(obj, path, out var v) ? v : null;

    public static double ToNumber(object? v) => v switch
    {
        null => double.NaN,
        double d => d,
        bool b => b ? 1 : 0,
        DateTime dt => new DateTimeOffset(dt.Kind == DateTimeKind.Utc ? dt.ToLocalTime() : dt).ToUnixTimeMilliseconds(),
        string s => s.Trim() == "" ? double.NaN : double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) ? n : double.NaN,
        IConvertible c when IsNumeric(v) => c.ToDouble(CultureInfo.InvariantCulture),
        _ => double.NaN,
    };

    public static bool IsNumeric(object? v) => v is double or float or int or long or decimal or short or byte or uint or ulong or ushort or sbyte;

    private static double? NumLike(object? v) => v switch
    {
        null => null,
        bool b => b ? 1 : 0,
        DateTime => ToNumber(v),
        string s => s.Trim() != "" && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) && double.IsFinite(n) ? n : null,
        _ when IsNumeric(v) => ToNumber(v),
        _ => null,
    };

    public static bool Truthy(object? v) => v switch
    {
        null => false,
        bool b => b,
        string s => s != "",
        _ when IsNumeric(v) => ToNumber(v) is var d && d != 0 && !double.IsNaN(d),
        _ => true,
    };

    /// <summary>Plain text of a value (like JavaScript's String(v)).</summary>
    public static string Str(object? v) => v switch
    {
        null => "",
        string s => s,
        bool b => b ? "true" : "false",
        DateTime d => d.ToString("G", CultureInfo.CurrentCulture),
        double d => NumText(d),
        _ when IsNumeric(v) => NumText(ToNumber(v)),
        IDictionary or IList => System.Text.Json.JsonSerializer.Serialize(v),
        _ => v.ToString() ?? "",
    };

    private static string NumText(double d) => double.IsNaN(d) ? "NaN" : double.IsInfinity(d) ? (d > 0 ? "Infinity" : "-Infinity") : d.ToString("R", CultureInfo.InvariantCulture);

    private static int Compare(object? a, object? b)
    {
        if (a is DateTime || b is DateTime)
        {
            var da = ToDate(a);
            var db = ToDate(b);
            if (da != null && db != null) return da.Value.CompareTo(db.Value);
        }
        var na = NumLike(a);
        var nb = NumLike(b);
        if (na != null && nb != null) return na.Value.CompareTo(nb.Value);
        return NaturalCompare(Str(a), Str(b));
    }

    /// <summary>Text comparison where "item 2" sorts before "item 10".</summary>
    public static int NaturalCompare(string a, string b)
    {
        int i = 0, j = 0;
        while (i < a.Length && j < b.Length)
        {
            if (char.IsDigit(a[i]) && char.IsDigit(b[j]))
            {
                int si = i, sj = j;
                while (i < a.Length && char.IsDigit(a[i])) i++;
                while (j < b.Length && char.IsDigit(b[j])) j++;
                var x = a[si..i].TrimStart('0');
                var y = b[sj..j].TrimStart('0');
                if (x.Length != y.Length) return x.Length.CompareTo(y.Length);
                var c = string.CompareOrdinal(x, y);
                if (c != 0) return c;
            }
            else
            {
                var c = string.Compare(a[i].ToString(), b[j].ToString(), CultureInfo.CurrentCulture, CompareOptions.IgnoreCase);
                if (c != 0) return c;
                i++;
                j++;
            }
        }
        return (a.Length - i).CompareTo(b.Length - j);
    }

    private static bool Equal(object? a, object? b)
    {
        if (a == null || b == null) return (a == null || a is "") && (b == null || b is "");
        if (a is DateTime || b is DateTime)
        {
            var da = ToDate(a);
            var db = ToDate(b);
            if (da != null && db != null) return da == db;
        }
        var na = NumLike(a);
        var nb = NumLike(b);
        if (na != null && nb != null) return na == nb;
        return Str(a) == Str(b);
    }

    public static DateTime? ToDate(object? v)
    {
        switch (v)
        {
            case DateTime d: return d;
            case DateTimeOffset o: return o.LocalDateTime;
            case DateOnly d: return d.ToDateTime(TimeOnly.MinValue);
            case string s:
            {
                var ms = Regex.Match(s, @"/Date\((-?\d+)"); // OData v2 "/Date(1234567890)/"
                if (ms.Success) return DateTimeOffset.FromUnixTimeMilliseconds(long.Parse(ms.Groups[1].Value)).LocalDateTime;
                if (s.Trim() == "" || NumLike(s) != null) return null;
                if (DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var dto))
                    return Regex.IsMatch(s, @"(Z|[+-]\d{2}:?\d{2})$") ? dto.LocalDateTime : dto.DateTime;
                return null;
            }
            default:
                if (IsNumeric(v) && double.IsFinite(ToNumber(v))) return DateTimeOffset.FromUnixTimeMilliseconds((long)ToNumber(v)).LocalDateTime;
                return null;
        }
    }

    // ── parser ──────────────────────────────────────────────────────────────────────────────────────

    private abstract record Node;
    private sealed record Lit(object? V) : Node;
    private sealed record Id(string Name) : Node;
    private sealed record Param(string Name) : Node;
    private sealed record Un(char Op, Node A) : Node;
    private sealed record Bin(string Op, Node A, Node B) : Node;
    private sealed record Cond(Node C, Node A, Node B) : Node;
    private sealed record Call(string Name, Node[] Args) : Node;

    private enum T { Num, Str, Id, Param, Op, Eof }
    private readonly record struct Tok(T T, string V, double N = 0);

    private static readonly Regex Ident = new(@"\G[A-Za-z_\u00C0-\uFFFF][\w.\u00C0-\uFFFF]*", RegexOptions.Compiled);
    private static readonly Regex Number = new(@"\G\d*\.?\d+(?:[eE][+-]?\d+)?", RegexOptions.Compiled);
    private static readonly string[] Ops = ["==", "!=", "<>", "<=", ">=", "&&", "||", "<", ">", "+", "-", "*", "/", "%", "!", "?", ":", "(", ")", ",", "="];

    private static List<Tok> Tokenize(string s)
    {
        var o = new List<Tok>();
        var i = 0;
        while (i < s.Length)
        {
            var c = s[i];
            if (char.IsWhiteSpace(c)) { i++; continue; }
            if (char.IsAsciiDigit(c) || (c == '.' && i + 1 < s.Length && char.IsAsciiDigit(s[i + 1])))
            {
                var m = Number.Match(s, i);
                o.Add(new Tok(T.Num, m.Value, double.Parse(m.Value, CultureInfo.InvariantCulture)));
                i += m.Length;
                continue;
            }
            if (c is '"' or '\'')
            {
                var j = i + 1;
                var v = new StringBuilder();
                while (j < s.Length && s[j] != c)
                {
                    if (s[j] == '\\' && j + 1 < s.Length) { j++; v.Append(s[j] == 'n' ? '\n' : s[j]); }
                    else v.Append(s[j]);
                    j++;
                }
                if (j >= s.Length) throw new FormatException("Unterminated string");
                o.Add(new Tok(T.Str, v.ToString()));
                i = j + 1;
                continue;
            }
            if (c == '[')
            {
                var j = s.IndexOf(']', i);
                if (j < 0) throw new FormatException("Missing ]");
                o.Add(new Tok(T.Id, s[(i + 1)..j].Trim()));
                i = j + 1;
                continue;
            }
            if (c == '@')
            {
                var m = Ident.Match(s, i + 1);
                if (!m.Success) throw new FormatException("Parameter name expected after @");
                o.Add(new Tok(T.Param, m.Value));
                i += 1 + m.Length;
                continue;
            }
            var id = Ident.Match(s, i);
            if (id.Success) { o.Add(new Tok(T.Id, id.Value)); i += id.Length; continue; }
            var op = Ops.FirstOrDefault(x => string.CompareOrdinal(s, i, x, 0, x.Length) == 0);
            if (op != null) { o.Add(new Tok(T.Op, op)); i += op.Length; continue; }
            throw new FormatException($"Unexpected \"{c}\"");
        }
        o.Add(new Tok(T.Eof, ""));
        return o;
    }

    private sealed class Parser(List<Tok> toks)
    {
        private int _p;
        private Tok Peek => toks[_p];
        private bool IsOp(string v) => Peek.T == T.Op && Peek.V == v;
        private bool IsKw(string v) => Peek.T == T.Id && Peek.V.Equals(v, StringComparison.OrdinalIgnoreCase);
        private static string Text(Tok t) => t.T == T.Eof ? "end" : t.V;
        private void Expect(string v) { if (!IsOp(v)) throw new FormatException($"Expected \"{v}\" but found \"{Text(Peek)}\""); _p++; }

        public Node Parse()
        {
            var n = Ternary();
            if (Peek.T != T.Eof) throw new FormatException($"Unexpected \"{Text(Peek)}\"");
            return n;
        }

        private Node Ternary()
        {
            var c = Or();
            if (!IsOp("?")) return c;
            _p++;
            var a = Ternary();
            Expect(":");
            return new Cond(c, a, Ternary());
        }
        private Node Or() { var a = And(); while (IsOp("||") || IsKw("or")) { _p++; a = new Bin("||", a, And()); } return a; }
        private Node And() { var a = Eq(); while (IsOp("&&") || IsKw("and")) { _p++; a = new Bin("&&", a, Eq()); } return a; }
        private Node Eq()
        {
            var a = Rel();
            for (; ; )
            {
                if (IsOp("==") || IsOp("=")) { _p++; a = new Bin("==", a, Rel()); }
                else if (IsOp("!=") || IsOp("<>")) { _p++; a = new Bin("!=", a, Rel()); }
                else return a;
            }
        }
        private Node Rel() { var a = Add(); while (IsOp("<") || IsOp("<=") || IsOp(">") || IsOp(">=")) { var op = toks[_p++].V; a = new Bin(op, a, Add()); } return a; }
        private Node Add() { var a = Mul(); while (IsOp("+") || IsOp("-")) { var op = toks[_p++].V; a = new Bin(op, a, Mul()); } return a; }
        private Node Mul() { var a = Unary(); while (IsOp("*") || IsOp("/") || IsOp("%")) { var op = toks[_p++].V; a = new Bin(op, a, Unary()); } return a; }
        private Node Unary()
        {
            if (IsOp("-")) { _p++; return new Un('-', Unary()); }
            if (IsOp("!") || IsKw("not")) { _p++; return new Un('!', Unary()); }
            return Primary();
        }
        private Node Primary()
        {
            var t = toks[_p++];
            switch (t.T)
            {
                case T.Num: return new Lit(t.N);
                case T.Str: return new Lit(t.V);
                case T.Param: return new Param(t.V);
                case T.Id:
                {
                    var low = t.V.ToLowerInvariant();
                    if (low is "true" or "false") return new Lit(low == "true");
                    if (low == "null") return new Lit(null);
                    if (!IsOp("(")) return new Id(t.V);
                    _p++;
                    var args = new List<Node>();
                    if (!IsOp(")"))
                    {
                        args.Add(Ternary());
                        while (IsOp(",")) { _p++; args.Add(Ternary()); }
                    }
                    Expect(")");
                    if (!FunctionNames.Contains(low)) throw new FormatException($"Unknown function \"{t.V}\"");
                    return new Call(low, [.. args]);
                }
                case T.Op when t.V == "(":
                {
                    var e = Ternary();
                    Expect(")");
                    return e;
                }
                case T.Op: throw new FormatException($"Unexpected \"{t.V}\"");
                default: throw new FormatException("Incomplete expression");
            }
        }
    }

    private static readonly Dictionary<string, Node> Cache = new();
    private static readonly object CacheLock = new();

    private static Node Compile(string src)
    {
        lock (CacheLock)
        {
            if (Cache.TryGetValue(src, out var n)) return n;
        }
        var node = new Parser(Tokenize(src)).Parse();
        lock (CacheLock)
        {
            if (Cache.Count > 5000) Cache.Clear();
            Cache[src] = node;
        }
        return node;
    }

    // ── evaluation ──────────────────────────────────────────────────────────────────────────────────

    private static object? ParamValue(EvalContext ctx, string name)
    {
        var p = ctx.Params;
        if (p == null) return null;
        if (p.TryGetValue(name, out var v)) return v;
        var key = p.Keys.FirstOrDefault(k => k.Equals(name, StringComparison.OrdinalIgnoreCase));
        return key != null ? p[key] : null;
    }

    private static object? ResolveId(string name, EvalContext ctx)
    {
        if (ctx.Row != null && TryGetPath(ctx.Row, name, out var v)) return v;
        var low = name.ToLowerInvariant();
        switch (low)
        {
            case "pagenumber": return (double)ctx.PageNumber;
            case "totalpages": return (double)ctx.TotalPages;
            case "now": return DateTime.Now;
            case "today": return DateTime.Today;
            case "rownumber": return (double)ctx.RowNumber;
            case "reportname": return ctx.ReportName;
            case "reporturl": return ctx.Params != null && ctx.Params.TryGetValue(ReportUrlKey, out var url) ? url ?? "" : "";
            case "root": return ctx.Root;
        }
        if (low.StartsWith("parameters.")) return ParamValue(ctx, name["parameters.".Length..]);
        if (low.StartsWith("root.")) return GetPath(ctx.Root, name[5..]);
        return null;
    }

    private static object? Eval(Node n, EvalContext ctx)
    {
        switch (n)
        {
            case Lit l: return l.V;
            case Param p: return ParamValue(ctx, p.Name);
            case Id i: return ResolveId(i.Name, ctx);
            case Un u:
            {
                var v = Eval(u.A, ctx);
                return u.Op == '-' ? -ToNumber(v) : !Truthy(v);
            }
            case Cond c: return Truthy(Eval(c.C, ctx)) ? Eval(c.A, ctx) : Eval(c.B, ctx);
            case Bin b:
            {
                if (b.Op == "&&") return Truthy(Eval(b.A, ctx)) && Truthy(Eval(b.B, ctx));
                if (b.Op == "||") return Truthy(Eval(b.A, ctx)) || Truthy(Eval(b.B, ctx));
                var x = Eval(b.A, ctx);
                var y = Eval(b.B, ctx);
                switch (b.Op)
                {
                    case "==": return Equal(x, y);
                    case "!=": return !Equal(x, y);
                    case "<": return Compare(x, y) < 0;
                    case "<=": return Compare(x, y) <= 0;
                    case ">": return Compare(x, y) > 0;
                    case ">=": return Compare(x, y) >= 0;
                    case "+":
                        // text joins; numbers add
                        if ((x is string && NumLike(x) == null) || (y is string && NumLike(y) == null) || x == null || y == null || x is DateTime || y is DateTime)
                        {
                            if (x == null && y == null) return null;
                            if (NumLike(x) != null && x is not DateTime && y == null) return ToNumber(x);
                            if (NumLike(y) != null && y is not DateTime && x == null) return ToNumber(y);
                            return Str(x) + Str(y);
                        }
                        return ToNumber(x) + ToNumber(y);
                    case "-": return ToNumber(x) - ToNumber(y);
                    case "*": return ToNumber(x) * ToNumber(y);
                    case "/": { var d = ToNumber(y); return d == 0 ? null : ToNumber(x) / d; }
                    case "%": return ToNumber(x) % ToNumber(y);
                }
                throw new FormatException($"Unknown operator {b.Op}");
            }
            case Call call: return CallFunction(call.Name, call.Args, ctx);
        }
        throw new InvalidOperationException();
    }

    private static readonly HashSet<string> Scopes = ["report", "all", "page", "group"];
    public static readonly string[] Aggregates = ["sum", "avg", "min", "max", "count", "first", "last", "distinctcount"];

    private static object? CallFunction(string name, Node[] args, EvalContext ctx)
    {
        if (Aggregates.Contains(name))
        {
            var last = args.Length > 0 ? args[^1] : null;
            var scope = last is Id id && Scopes.Contains(id.Name.ToLowerInvariant()) ? id.Name.ToLowerInvariant() : null;
            var a = scope != null ? args[..^1] : args;
            if (name is "min" or "max" && a.Length >= 2)
            {
                var nums = a.Select(x => ToNumber(Eval(x, ctx))).Where(x => !double.IsNaN(x)).ToList();
                return nums.Count == 0 ? null : name == "min" ? nums.Min() : nums.Max();
            }
            var set = scope is "report" or "all" ? ctx.AllRows : scope == "page" ? ctx.PageRows : ctx.Rows;
            if (name == "count" && a.Length == 0) return (double)set.Count;
            if (a.Length == 0) throw new FormatException($"{name}() needs a field or expression");
            var values = set.Select(r => Eval(a[0], ctx with { Row = r })).ToList();
            return Reduce(name, values);
        }

        var v = args.Select(x => Eval(x, ctx)).ToArray();
        string S(int i) => i < v.Length ? Str(v[i]) : "";
        double N(int i) => i < v.Length ? ToNumber(v[i]) : double.NaN;
        DateTime? D(int i) => i < v.Length ? ToDate(v[i]) : null;
        switch (name)
        {
            case "tr": return v.ElementAtOrDefault(0); // translated before layout (Localization); the design shows the text itself
            case "lang": return v.ElementAtOrDefault(0); // rewritten to langat(i, …) before layout; the design shows the first language
            case "langat":
            {
                var picked = v.ElementAtOrDefault((int)ToNumber(v.ElementAtOrDefault(0)) + 1);
                return picked is null or "" ? v.ElementAtOrDefault(1) : picked; // no value in that language: the design language's
            }
            case "iif" or "if": return Truthy(v.ElementAtOrDefault(0)) ? v.ElementAtOrDefault(1) : v.ElementAtOrDefault(2);
            case "isnull" or "coalesce":
                return v.FirstOrDefault(x => x != null && x is not "") ?? (name == "isnull" ? v.ElementAtOrDefault(1) : null);
            case "isempty": return v.ElementAtOrDefault(0) is null or "";
            case "upper": return S(0).ToUpper();
            case "lower": return S(0).ToLower();
            case "trim": return S(0).Trim();
            case "len" or "length": return (double)S(0).Length;
            case "left": { var s = S(0); var k = (int)Math.Clamp(N(1), 0, s.Length); return s[..k]; }
            case "right": { var s = S(0); var k = (int)Math.Clamp(N(1), 0, s.Length); return k > 0 ? s[^k..] : ""; }
            case "substr":
            {
                var s = S(0);
                var start = (int)Math.Clamp(N(1), 0, s.Length);
                var len = args.Length > 2 ? (int)Math.Clamp(N(2), 0, s.Length - start) : s.Length - start;
                return s.Substring(start, len);
            }
            case "replace": return S(1) == "" ? S(0) : S(0).Replace(S(1), S(2));
            case "concat": return string.Concat(v.Select(Str));
            case "contains": return S(0).Contains(S(1), StringComparison.CurrentCultureIgnoreCase);
            case "startswith": return S(0).StartsWith(S(1), StringComparison.CurrentCultureIgnoreCase);
            case "endswith": return S(0).EndsWith(S(1), StringComparison.CurrentCultureIgnoreCase);
            case "padleft": { var pad = args.Length > 2 && S(2) != "" ? S(2)[0] : ' '; return S(0).PadLeft(Math.Max(0, (int)N(1)), pad); }
            case "tostring": return S(0);
            case "round":
            {
                var f = Math.Pow(10, args.Length > 1 ? N(1) : 0);
                return Math.Round(N(0) * f, MidpointRounding.AwayFromZero) / f;
            }
            case "floor": return Math.Floor(N(0));
            case "ceil": return Math.Ceiling(N(0));
            case "abs": return Math.Abs(N(0));
            case "sqrt": return Math.Sqrt(N(0));
            case "pow": return Math.Pow(N(0), N(1));
            case "tonumber": return N(0);
            case "now": return DateTime.Now;
            case "today": return DateTime.Today;
            case "year": return D(0) is { } y ? (double)y.Year : null;
            case "month": return D(0) is { } m ? (double)m.Month : null;
            case "day": return D(0) is { } d ? (double)d.Day : null;
            case "dateadd":
            {
                if (D(0) is not { } t) return null;
                var unit = (S(2) == "" ? "day" : S(2)).ToLowerInvariant();
                var k = (int)N(1);
                return unit.StartsWith("year") ? t.AddYears(k) : unit.StartsWith("month") ? t.AddMonths(k) : t.AddDays(N(1));
            }
            case "datediff":
            {
                if (D(0) is not { } a || D(1) is not { } b) return null;
                var unit = (S(2) == "" ? "day" : S(2)).ToLowerInvariant();
                if (unit.StartsWith("year")) return (double)(b.Year - a.Year);
                if (unit.StartsWith("month")) return (double)((b.Year - a.Year) * 12 + b.Month - a.Month);
                return Math.Round((b - a).TotalDays);
            }
            case "formatdate": return D(0) is { } fd ? Formatter.DatePattern(fd, S(1) == "" ? "yyyy-MM-dd" : S(1)) : "";
            case "format":
                return Formatter.Format(v.ElementAtOrDefault(0), new FormatSpec
                {
                    Kind = S(1) == "" ? "number" : S(1),
                    Decimals = args.Length > 2 ? (int)N(2) : 2,
                    Currency = args.Length > 3 ? S(3) : "USD",
                });
        }
        throw new FormatException($"Unknown function {name}");
    }

    private static object? Reduce(string fn, List<object?> values)
    {
        switch (fn)
        {
            case "count": return (double)values.Count(x => x != null && x is not "");
            case "first": return values.FirstOrDefault();
            case "last": return values.LastOrDefault();
            case "distinctcount": return (double)values.Select(Str).Distinct().Count();
        }
        var nums = values.Select(ToNumber).Where(x => !double.IsNaN(x)).ToList();
        return fn switch
        {
            "sum" => nums.Sum(),
            "avg" => nums.Count > 0 ? nums.Average() : null,
            "min" => nums.Count > 0 ? nums.Min() : null,
            "max" => nums.Count > 0 ? nums.Max() : null,
            _ => throw new FormatException($"Unknown aggregate {fn}"),
        };
    }

    private static readonly Regex SimplePath = new(@"^[A-Za-z_\u00C0-\uFFFF][\w.\u00C0-\uFFFF]*$", RegexOptions.Compiled);

    /// <summary>Aggregates a field (or expression) over rows: used by charts and cross tables.</summary>
    public static object? Aggregate(string fn, string field, IReadOnlyList<Row> rows)
    {
        if (string.IsNullOrEmpty(field)) return fn == "count" ? (double)rows.Count : null;
        var arg = SimplePath.IsMatch(field) ? field : $"[{field}]";
        return Evaluate($"{fn}({arg})", new EvalContext { Rows = rows, AllRows = rows, PageRows = rows });
    }

    /// <summary>Evaluates one expression (the part inside {}).</summary>
    public static object? Evaluate(string expr, EvalContext ctx)
    {
        var e = expr.Trim();
        return e == "" ? "" : Eval(Compile(e), ctx);
    }

    /// <summary>Parse error message, or null when valid.</summary>
    public static string? Check(string expr)
    {
        if (string.IsNullOrWhiteSpace(expr)) return null;
        try { Compile(expr.Trim()); return null; }
        catch (FormatException e) { return e.Message; }
    }

    private static readonly Regex Braces = new(@"\{([^{}]*)\}", RegexOptions.Compiled);

    /// <summary>First parse error among the {…} parts of a template, or null.</summary>
    public static string? CheckTemplate(string template)
    {
        var open = template.Count(c => c == '{');
        var close = template.Count(c => c == '}');
        if (open != close) return open > close ? "Missing }" : "Unexpected }";
        foreach (Match m in Braces.Matches(template))
        {
            var err = Check(m.Groups[1].Value);
            if (err != null) return $"{{{m.Groups[1].Value}}}: {err}";
        }
        return null;
    }

    private static readonly Regex Placeholder = new(@"\{([^{}]+)\}", RegexOptions.Compiled);

    /// <summary>Replaces every {expr} in the template with its formatted value.</summary>
    public static string Render(string template, EvalContext ctx, FormatSpec format)
    {
        if (string.IsNullOrEmpty(template) || !template.Contains('{')) return template ?? "";
        return Placeholder.Replace(template, m =>
        {
            try { return Formatter.Format(Evaluate(m.Groups[1].Value, ctx), format); }
            catch { return "#ERR"; }
        });
    }

    // ── catalogue (formula editor) ──────────────────────────────────────────────────────────────────

    public sealed record FunctionInfo(string Name, string Signature, string Description, string Group);

    public static readonly FunctionInfo[] Functions =
    [
        new("sum", "sum(expr [, report|page])", "Total over the rows in scope", "Aggregate"),
        new("avg", "avg(expr [, scope])", "Average", "Aggregate"),
        new("min", "min(expr [, scope]) | min(a, b)", "Smallest value", "Aggregate"),
        new("max", "max(expr [, scope]) | max(a, b)", "Largest value", "Aggregate"),
        new("count", "count([expr] [, scope])", "Number of rows / non-empty values", "Aggregate"),
        new("distinctcount", "distinctcount(expr)", "Number of different values", "Aggregate"),
        new("first", "first(expr)", "Value in the first row of the scope", "Aggregate"),
        new("last", "last(expr)", "Value in the last row of the scope", "Aggregate"),
        new("tr", "tr(\"text\" [, \"ar\"])", "The text in the printed language (or the given one): Report › Languages and translations", "Text"),
        new("lang", "lang(value, value_ar, value_fr…)", "The value in the printed language, one per report language in order, e.g. lang(Item, Item_ar)", "Text"),
        new("iif", "iif(condition, then, else)", "Pick a value by condition", "Logic"),
        new("isnull", "isnull(value, fallback)", "Fallback when empty", "Logic"),
        new("coalesce", "coalesce(a, b, …)", "First non-empty value", "Logic"),
        new("isempty", "isempty(value)", "True when empty", "Logic"),
        new("upper", "upper(text)", "UPPER CASE", "Text"),
        new("lower", "lower(text)", "lower case", "Text"),
        new("trim", "trim(text)", "Remove surrounding spaces", "Text"),
        new("len", "len(text)", "Length", "Text"),
        new("left", "left(text, n)", "First n characters", "Text"),
        new("right", "right(text, n)", "Last n characters", "Text"),
        new("substr", "substr(text, start, [length])", "Part of text (start at 0)", "Text"),
        new("replace", "replace(text, find, with)", "Replace all occurrences", "Text"),
        new("concat", "concat(a, b, …)", "Join text", "Text"),
        new("contains", "contains(text, part)", "True if text contains part", "Text"),
        new("startswith", "startswith(text, part)", "True if text starts with part", "Text"),
        new("endswith", "endswith(text, part)", "True if text ends with part", "Text"),
        new("padleft", "padleft(text, width, [char])", "Pad on the left, e.g. 00042", "Text"),
        new("tostring", "tostring(value)", "Convert to text", "Text"),
        new("round", "round(number, [decimals])", "Round", "Math"),
        new("floor", "floor(number)", "Round down", "Math"),
        new("ceil", "ceil(number)", "Round up", "Math"),
        new("abs", "abs(number)", "Absolute value", "Math"),
        new("sqrt", "sqrt(number)", "Square root", "Math"),
        new("pow", "pow(number, power)", "Power", "Math"),
        new("tonumber", "tonumber(text)", "Convert to number", "Math"),
        new("now", "now()", "Current date and time", "Date"),
        new("today", "today()", "Today at 00:00", "Date"),
        new("year", "year(date)", "Year", "Date"),
        new("month", "month(date)", "Month 1–12", "Date"),
        new("day", "day(date)", "Day of month", "Date"),
        new("dateadd", "dateadd(date, n, \"day\"|\"month\"|\"year\")", "Add to a date", "Date"),
        new("datediff", "datediff(from, to, \"day\"|\"month\"|\"year\")", "Difference between dates", "Date"),
        new("formatdate", "formatdate(date, \"dd/MM/yyyy\")", "Date as text: yyyy MM MMM dd HH mm ss", "Date"),
        new("format", "format(value, \"currency\"|\"number\"|\"percent\"|\"date\", [decimals], [currency])", "Format a value", "Format"),
    ];

    private static readonly HashSet<string> FunctionNames = [.. Functions.Select(f => f.Name), "if", "length", "langat" /* lang() as rewritten by Localization */];

    public static readonly string[] SpecialFields = ["PageNumber", "TotalPages", "Now", "Today", "RowNumber", "ReportName", "ReportUrl"];
}
