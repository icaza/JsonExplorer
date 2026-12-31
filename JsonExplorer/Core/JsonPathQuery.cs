using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace JsonExplorer.Core;

public readonly record struct PathMatch(Seg[] Path, JsonElement Value);

/// <summary>
/// JSONPath (RFC 9535 flavoured): $ . .. * [n] [-n] [a:b:c] ['name'] [a,b] and filters
/// [?(@.price &lt; 10 &amp;&amp; @.tags)] with ==, !=, &lt;, &lt;=, &gt;, &gt;=, =~ /re/i, !, &amp;&amp;, ||,
/// and the functions length(), count(), match(), search().
/// </summary>
public sealed class JsonPathQuery
{
    private sealed class Link
    {
        public readonly Link? Parent;
        public readonly Seg Seg;
        public Link(Link? parent, Seg seg) { Parent = parent; Seg = seg; }
    }

    private readonly record struct Node(Link? Link, JsonElement El);

    private abstract class Selector { }
    private sealed class NameSel(string name) : Selector { public readonly string Name = name; }
    private sealed class IndexSel(int index) : Selector { public readonly int Index = index; }
    private sealed class WildSel : Selector { }
    private sealed class SliceSel(int? start, int? end, int step) : Selector
    {
        public readonly int? Start = start, End = end;
        public readonly int Step = step;
    }
    private sealed class FilterSel(Expr e) : Selector { public readonly Expr Expr = e; }

    private sealed class Segment(bool descendant, List<Selector> selectors)
    {
        public readonly bool Descendant = descendant;
        public readonly List<Selector> Selectors = selectors;
    }

    private readonly List<Segment> _segments;

    private JsonPathQuery(List<Segment> segments) => _segments = segments;

    public static JsonPathQuery Parse(string text)
    {
        var p = new Parser(text);
        return new JsonPathQuery(p.ParseQuery());
    }

    // ───────────────────────────── evaluation ─────────────────────────────

    private sealed class Run
    {
        public int Max;
        public bool Truncated;
        public CancellationToken Ct;
        public int Steps;
        public JsonElement Root;
    }

    public (List<PathMatch> Matches, bool Truncated) Evaluate(JsonElement root, Seg[]? prefix, int maxResults, CancellationToken ct)
    {
        var run = new Run { Max = maxResults, Ct = ct, Root = root };
        var nodes = new List<Node> { new(null, root) };
        nodes = Apply(_segments, nodes, run, isFinal: true);

        var result = new List<PathMatch>(nodes.Count);
        foreach (var n in nodes)
        {
            var list = new List<Seg>();
            for (var l = n.Link; l is not null; l = l.Parent) list.Add(l.Seg);
            list.Reverse();
            result.Add(new PathMatch(PathFormat.Concat(prefix, list.ToArray()), n.El));
        }
        return (result, run.Truncated);
    }

    private static List<Node> Apply(List<Segment> segs, List<Node> start, Run run, bool isFinal)
    {
        var cur = start;
        for (int i = 0; i < segs.Count; i++)
        {
            var seg = segs[i];
            var next = new List<Node>();
            bool last = isFinal && i == segs.Count - 1;
            foreach (var n in cur)
            {
                if (seg.Descendant) Descend(seg, n, next, run, last);
                else ApplySelectors(seg, n, next, run, last);
                if (run.Truncated) break;
            }
            cur = next;
            if (cur.Count == 0) break;
        }
        return cur;
    }

    private static void Descend(Segment seg, Node n, List<Node> output, Run run, bool last)
    {
        if (run.Truncated) return;
        if ((++run.Steps & 0x3FFF) == 0) run.Ct.ThrowIfCancellationRequested();
        ApplySelectors(seg, n, output, run, last);
        if (n.El.ValueKind == JsonValueKind.Array)
        {
            int i = 0;
            foreach (var c in n.El.EnumerateArray())
                Descend(seg, new Node(new Link(n.Link, new Seg(i++, null)), c), output, run, last);
        }
        else if (n.El.ValueKind == JsonValueKind.Object)
        {
            int i = 0;
            foreach (var p in n.El.EnumerateObject())
                Descend(seg, new Node(new Link(n.Link, new Seg(i++, p.Name)), p.Value), output, run, last);
        }
    }

    private static void Add(List<Node> output, Node n, Run run, bool last)
    {
        if (last && output.Count >= run.Max) { run.Truncated = true; return; }
        output.Add(n);
    }

    private static void ApplySelectors(Segment seg, Node n, List<Node> output, Run run, bool last)
    {
        var el = n.El;
        foreach (var sel in seg.Selectors)
        {
            if ((++run.Steps & 0x3FFF) == 0) run.Ct.ThrowIfCancellationRequested();
            switch (sel)
            {
                case NameSel ns:
                    if (el.ValueKind == JsonValueKind.Object)
                    {
                        int i = 0;
                        foreach (var p in el.EnumerateObject())
                        {
                            if (p.NameEquals(ns.Name)) Add(output, new Node(new Link(n.Link, new Seg(i, p.Name)), p.Value), run, last);
                            i++;
                        }
                    }
                    break;
                case IndexSel ix:
                    if (el.ValueKind == JsonValueKind.Array)
                    {
                        int len = el.GetArrayLength();
                        int k = ix.Index < 0 ? len + ix.Index : ix.Index;
                        if (k >= 0 && k < len) Add(output, new Node(new Link(n.Link, new Seg(k, null)), el[k]), run, last);
                    }
                    break;
                case WildSel:
                    foreach (var c in Children(n)) Add(output, c, run, last);
                    break;
                case SliceSel sl:
                    if (el.ValueKind == JsonValueKind.Array) Slice(sl, n, output, run, last);
                    break;
                case FilterSel fs:
                    foreach (var c in Children(n))
                    {
                        if (run.Truncated) break;
                        if (fs.Expr.Test(new Ctx(run.Root, c.El, run))) Add(output, c, run, last);
                    }
                    break;
            }
            if (run.Truncated) return;
        }
    }

    private static IEnumerable<Node> Children(Node n)
    {
        if (n.El.ValueKind == JsonValueKind.Array)
        {
            int i = 0;
            foreach (var c in n.El.EnumerateArray()) yield return new Node(new Link(n.Link, new Seg(i++, null)), c);
        }
        else if (n.El.ValueKind == JsonValueKind.Object)
        {
            int i = 0;
            foreach (var p in n.El.EnumerateObject()) yield return new Node(new Link(n.Link, new Seg(i++, p.Name)), p.Value);
        }
    }

    private static void Slice(SliceSel s, Node n, List<Node> output, Run run, bool last)
    {
        int len = n.El.GetArrayLength();
        int step = s.Step == 0 ? 1 : s.Step;
        int Norm(int v) => v >= 0 ? v : len + v;
        int lower, upper;
        if (step > 0)
        {
            lower = Math.Clamp(s.Start is { } a ? Norm(a) : 0, 0, len);
            upper = Math.Clamp(s.End is { } b ? Norm(b) : len, 0, len);
            for (int i = lower; i < upper; i += step) Add(output, At(n, i), run, last);
        }
        else
        {
            lower = Math.Clamp(s.End is { } b ? Norm(b) : -1, -1, len - 1);
            upper = Math.Clamp(s.Start is { } a ? Norm(a) : len - 1, -1, len - 1);
            for (int i = upper; i > lower; i += step) Add(output, At(n, i), run, last);
        }
    }

    private static Node At(Node n, int i) => new(new Link(n.Link, new Seg(i, null)), n.El[i]);

    // ───────────────────────────── filter values ─────────────────────────────

    private readonly record struct Ctx(JsonElement Root, JsonElement Current, Run Run);

    private enum VT : byte { Nothing, Null, Bool, Num, Str, Container }

    private readonly struct Val
    {
        public readonly VT T;
        public readonly double Num;
        public readonly string? Str;
        public readonly bool Bool;

        public Val(VT t, double num = 0, string? str = null, bool b = false)
        {
            T = t; Num = num; Str = str; Bool = b;
        }

        public static readonly Val Nothing = new(VT.Nothing);

        public static Val From(JsonElement e) => e.ValueKind switch
        {
            JsonValueKind.Null => new Val(VT.Null),
            JsonValueKind.True => new Val(VT.Bool, b: true),
            JsonValueKind.False => new Val(VT.Bool, b: false),
            JsonValueKind.Number => new Val(VT.Num, num: e.TryGetDouble(out var d) ? d : double.NaN),
            JsonValueKind.String => new Val(VT.Str, str: e.GetString()),
            _ => new Val(VT.Container),
        };
    }

    private static bool Equal(Val a, Val b)
    {
        if (a.T != b.T) return false;
        return a.T switch
        {
            VT.Nothing or VT.Null => true,
            VT.Bool => a.Bool == b.Bool,
            VT.Num => a.Num == b.Num,
            VT.Str => string.Equals(a.Str, b.Str, StringComparison.Ordinal),
            _ => false,
        };
    }

    private static bool Less(Val a, Val b) =>
        a.T == b.T && (a.T == VT.Num ? a.Num < b.Num : a.T == VT.Str && string.CompareOrdinal(a.Str, b.Str) < 0);

    private abstract class Expr
    {
        public abstract Val Value(Ctx c);
        public virtual bool Test(Ctx c) => Value(c) is { T: VT.Bool, Bool: true };
    }

    private sealed class Lit(Val v) : Expr
    {
        public override Val Value(Ctx c) => v;
    }

    private sealed class RegexLit(Regex re) : Expr
    {
        public readonly Regex Re = re;
        public override Val Value(Ctx c) => Val.Nothing;
    }

    private sealed class PathExpr(bool fromRoot, List<Segment> segs) : Expr
    {
        public List<Node> Nodes(Ctx c)
        {
            var start = new List<Node> { new(null, fromRoot ? c.Root : c.Current) };
            return Apply(segs, start, new Run { Max = int.MaxValue, Ct = c.Run.Ct, Root = c.Root }, isFinal: false);
        }

        public override Val Value(Ctx c)
        {
            var n = Nodes(c);
            return n.Count == 1 ? Val.From(n[0].El) : Val.Nothing;
        }

        public override bool Test(Ctx c) => Nodes(c).Count > 0;
    }

    private sealed class Not(Expr e) : Expr
    {
        public override Val Value(Ctx c) => new(VT.Bool, b: !e.Test(c));
        public override bool Test(Ctx c) => !e.Test(c);
    }

    private sealed class And(Expr a, Expr b) : Expr
    {
        public override Val Value(Ctx c) => new(VT.Bool, b: Test(c));
        public override bool Test(Ctx c) => a.Test(c) && b.Test(c);
    }

    private sealed class Or(Expr a, Expr b) : Expr
    {
        public override Val Value(Ctx c) => new(VT.Bool, b: Test(c));
        public override bool Test(Ctx c) => a.Test(c) || b.Test(c);
    }

    private sealed class Cmp(string op, Expr a, Expr b) : Expr
    {
        public override Val Value(Ctx c) => new(VT.Bool, b: Test(c));

        public override bool Test(Ctx c)
        {
            if (op == "=~")
            {
                var l = a.Value(c);
                if (l.T != VT.Str || l.Str is null) return false;
                if (b is RegexLit rl) return Safe(rl.Re, l.Str);
                var r = b.Value(c);
                if (r.T != VT.Str || r.Str is null) return false;
                try { return Regex.IsMatch(l.Str, r.Str, RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1)); }
                catch (ArgumentException) { return false; }
                catch (RegexMatchTimeoutException) { return false; }
            }
            var x = a.Value(c);
            var y = b.Value(c);
            return op switch
            {
                "==" => Equal(x, y),
                "!=" => !Equal(x, y),
                "<" => Less(x, y),
                ">" => Less(y, x),
                "<=" => Less(x, y) || Equal(x, y),
                ">=" => Less(y, x) || Equal(x, y),
                _ => false,
            };
        }

        private static bool Safe(Regex re, string s)
        {
            try { return re.IsMatch(s); }
            catch (RegexMatchTimeoutException) { return false; }
        }
    }

    private sealed class Func(string name, List<Expr> args) : Expr
    {
        public override Val Value(Ctx c)
        {
            switch (name)
            {
                case "length":
                {
                    if (args.Count != 1) return Val.Nothing;
                    if (args[0] is PathExpr pe)
                    {
                        var n = pe.Nodes(c);
                        if (n.Count != 1) return Val.Nothing;
                        var e = n[0].El;
                        return e.ValueKind switch
                        {
                            JsonValueKind.String => new Val(VT.Num, num: new System.Globalization.StringInfo(e.GetString()!).LengthInTextElements),
                            JsonValueKind.Array => new Val(VT.Num, num: e.GetArrayLength()),
                            JsonValueKind.Object => new Val(VT.Num, num: e.GetPropertyCount()),
                            _ => Val.Nothing,
                        };
                    }
                    var v = args[0].Value(c);
                    return v.T == VT.Str ? new Val(VT.Num, num: v.Str!.Length) : Val.Nothing;
                }
                case "count":
                    return args is [PathExpr p] ? new Val(VT.Num, num: p.Nodes(c).Count) : Val.Nothing;
                case "match":
                case "search":
                {
                    if (args.Count != 2) return new Val(VT.Bool, b: false);
                    var s = args[0].Value(c);
                    var r = args[1].Value(c);
                    if (s.T != VT.Str || r.T != VT.Str) return new Val(VT.Bool, b: false);
                    try
                    {
                        string pat = name == "match" ? "^(?:" + r.Str + ")$" : r.Str!;
                        return new Val(VT.Bool, b: Regex.IsMatch(s.Str!, pat, RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1)));
                    }
                    catch (ArgumentException) { return new Val(VT.Bool, b: false); }
                    catch (RegexMatchTimeoutException) { return new Val(VT.Bool, b: false); }
                }
            }
            return Val.Nothing;
        }
    }

    // ───────────────────────────── parser ─────────────────────────────

    private sealed class Parser(string s)
    {
        private int _p;

        private FormatException Err(string msg) => new($"{msg} (at position {_p + 1})");

        private void Ws() { while (_p < s.Length && char.IsWhiteSpace(s[_p])) _p++; }

        private bool Peek(char c) => _p < s.Length && s[_p] == c;

        private bool Eat(string t)
        {
            if (string.CompareOrdinal(s, _p, t, 0, t.Length) == 0) { _p += t.Length; return true; }
            return false;
        }

        public List<Segment> ParseQuery()
        {
            Ws();
            if (_p < s.Length && s[_p] == '$') _p++;
            else if (_p < s.Length && (char.IsLetter(s[_p]) || s[_p] == '_')) _p = ImplicitName();
            var segs = ParseSegments();
            Ws();
            if (_p < s.Length) throw Err("Unexpected '" + s[_p] + "'");
            return segs;
        }

        // A query like "users[0].name" (no leading $) is treated as "$.users[0].name".
        private int ImplicitName()
        {
            var tmp = new List<Segment>();
            string name = ReadName();
            tmp.Add(new Segment(false, new List<Selector> { new NameSel(name) }));
            _implicit = tmp;
            return _p;
        }

        private List<Segment>? _implicit;

        private List<Segment> ParseSegments()
        {
            var segs = _implicit is null ? new List<Segment>() : new List<Segment>(_implicit);
            _implicit = null;
            while (true)
            {
                if (_p >= s.Length) break;
                if (Eat(".."))
                {
                    if (Peek('[')) segs.Add(new Segment(true, ParseBracket()));
                    else if (Peek('*')) { _p++; segs.Add(new Segment(true, new List<Selector> { new WildSel() })); }
                    else segs.Add(new Segment(true, new List<Selector> { new NameSel(ReadName()) }));
                }
                else if (Peek('.'))
                {
                    _p++;
                    if (Peek('*')) { _p++; segs.Add(new Segment(false, new List<Selector> { new WildSel() })); }
                    else segs.Add(new Segment(false, new List<Selector> { new NameSel(ReadName()) }));
                }
                else if (Peek('[')) segs.Add(new Segment(false, ParseBracket()));
                else break;
            }
            return segs;
        }

        private string ReadName()
        {
            int st = _p;
            while (_p < s.Length && (char.IsLetterOrDigit(s[_p]) || s[_p] is '_' or '$' or '-' || s[_p] > 127)) _p++;
            if (_p == st) throw Err("A property name was expected");
            return s[st.._p];
        }

        private List<Selector> ParseBracket()
        {
            _p++; // [
            var list = new List<Selector>();
            while (true)
            {
                Ws();
                list.Add(ParseSelector());
                Ws();
                if (Peek(',')) { _p++; continue; }
                if (Peek(']')) { _p++; break; }
                throw Err("Expected ',' or ']'");
            }
            return list;
        }

        private Selector ParseSelector()
        {
            if (Peek('*')) { _p++; return new WildSel(); }
            if (Peek('\'') || Peek('"')) return new NameSel(ReadQuoted());
            if (Peek('?'))
            {
                _p++;
                var e = ParseOr();
                return new FilterSel(e);
            }
            int? a = ReadInt();
            Ws();
            if (Peek(':'))
            {
                _p++; Ws();
                int? b = ReadInt(); Ws();
                int step = 1;
                if (Peek(':')) { _p++; Ws(); step = ReadInt() ?? 1; }
                return new SliceSel(a, b, step);
            }
            if (a is null) throw Err("A selector was expected");
            return new IndexSel(a.Value);
        }

        private int? ReadInt()
        {
            int st = _p;
            if (Peek('-')) _p++;
            while (_p < s.Length && char.IsAsciiDigit(s[_p])) _p++;
            if (_p == st || (_p == st + 1 && s[st] == '-')) { _p = st; return null; }
            return int.Parse(s.AsSpan(st, _p - st), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
        }

        private string ReadQuoted()
        {
            char q = s[_p++];
            var sb = new System.Text.StringBuilder();
            while (true)
            {
                if (_p >= s.Length) throw Err("Unterminated string");
                char c = s[_p++];
                if (c == q) break;
                if (c == '\\' && _p < s.Length)
                {
                    char e = s[_p++];
                    if (e == 'u' && _p + 4 <= s.Length
                        && int.TryParse(s.AsSpan(_p, 4), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int cp))
                    {
                        sb.Append((char)cp);
                        _p += 4;
                        continue;
                    }
                    sb.Append(e switch { 'n' => '\n', 't' => '\t', 'r' => '\r', 'b' => '\b', 'f' => '\f', _ => e });
                }
                else sb.Append(c);
            }
            return sb.ToString();
        }

        private Expr ParseOr()
        {
            var l = ParseAnd();
            while (true)
            {
                Ws();
                if (Eat("||")) l = new Or(l, ParseAnd());
                else return l;
            }
        }

        private Expr ParseAnd()
        {
            var l = ParseCmp();
            while (true)
            {
                Ws();
                if (Eat("&&")) l = new And(l, ParseCmp());
                else return l;
            }
        }

        private Expr ParseCmp()
        {
            var l = ParseUnary();
            Ws();
            foreach (var op in new[] { "==", "!=", "<=", ">=", "=~", "<", ">" })
            {
                if (Eat(op))
                {
                    Ws();
                    return new Cmp(op, l, ParseUnary());
                }
            }
            return l;
        }

        private Expr ParseUnary()
        {
            Ws();
            if (Peek('!') && !(_p + 1 < s.Length && s[_p + 1] == '=')) { _p++; return new Not(ParseUnary()); }
            if (Peek('('))
            {
                _p++;
                var e = ParseOr();
                Ws();
                if (!Peek(')')) throw Err("Expected ')'");
                _p++;
                return e;
            }
            if (Peek('\'') || Peek('"')) return new Lit(new Val(VT.Str, str: ReadQuoted()));
            if (Peek('/')) return ReadRegex();
            if (Peek('@') || Peek('$'))
            {
                bool root = s[_p] == '$';
                _p++;
                return new PathExpr(root, ParseSegments());
            }
            if (_p < s.Length && (char.IsAsciiDigit(s[_p]) || s[_p] == '-' || s[_p] == '+' || s[_p] == '.'))
            {
                int st = _p;
                _p++;
                while (_p < s.Length && (char.IsAsciiDigit(s[_p]) || s[_p] is '.' or 'e' or 'E' or '+' or '-')) _p++;
                if (!double.TryParse(s.AsSpan(st, _p - st), NumberStyles.Float, CultureInfo.InvariantCulture, out var d))
                    throw Err("Invalid number");
                return new Lit(new Val(VT.Num, num: d));
            }
            if (_p < s.Length && char.IsAsciiLetter(s[_p]))
            {
                int st = _p;
                while (_p < s.Length && char.IsAsciiLetterOrDigit(s[_p])) _p++;
                string word = s[st.._p];
                switch (word)
                {
                    case "true": return new Lit(new Val(VT.Bool, b: true));
                    case "false": return new Lit(new Val(VT.Bool, b: false));
                    case "null": return new Lit(new Val(VT.Null));
                }
                Ws();
                if (!Peek('(')) throw Err($"Unknown identifier '{word}'");
                _p++;
                var args = new List<Expr>();
                Ws();
                if (!Peek(')'))
                {
                    while (true)
                    {
                        args.Add(ParseOr());
                        Ws();
                        if (Peek(',')) { _p++; continue; }
                        break;
                    }
                }
                if (!Peek(')')) throw Err("Expected ')'");
                _p++;
                return new Func(word, args);
            }
            throw Err("An expression was expected");
        }

        private Expr ReadRegex()
        {
            _p++; // /
            int st = _p;
            while (_p < s.Length && !(s[_p] == '/' && s[_p - 1] != '\\')) _p++;
            if (_p >= s.Length) throw Err("Unterminated regular expression");
            string pat = s[st.._p];
            _p++;
            var opts = RegexOptions.CultureInvariant;
            while (_p < s.Length && char.IsAsciiLetter(s[_p]))
            {
                if (s[_p] == 'i') opts |= RegexOptions.IgnoreCase;
                else if (s[_p] == 'm') opts |= RegexOptions.Multiline;
                else if (s[_p] == 's') opts |= RegexOptions.Singleline;
                _p++;
            }
            try { return new RegexLit(new Regex(pat, opts, TimeSpan.FromSeconds(1))); }
            catch (ArgumentException ex) { throw Err("Invalid regular expression: " + ex.Message); }
        }
    }
}
