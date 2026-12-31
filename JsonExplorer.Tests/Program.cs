using JsonExplorer.Core;
using System.Diagnostics;
using System.Text;
using System.Text.Json;

int failures = 0, checks = 0;

void Check(bool cond, string what)
{
    checks++;
    if (!cond) { failures++; Console.WriteLine("  FAIL: " + what); }
}

JsonSource Load(byte[] b, string name = "t.json") => JsonLoader.Load(name, null, b, null, default);
JsonSource LoadS(string s) => Load(Encoding.UTF8.GetBytes(s));

void Section(string s) => Console.WriteLine("== " + s);

// ───────────── formats ─────────────
Section("formats");
{
    using var s = LoadS("{\"a\":[1,2,{\"b\":null}],\"c\":\"x\"}");
    Check(s.Format == JsonFormat.Json, "strict json");
    Check(s.Root.GetProperty("a").GetArrayLength() == 3, "strict content");
}
{
    using var s = LoadS("{\"a\": 1, // note\n /* block */ \"b\": [1,2,],}");
    Check(s.Format == JsonFormat.JsonWithComments, "jsonc format");
    Check(s.Root.GetProperty("b").GetArrayLength() == 2, "jsonc content");
}
{
    using var s = LoadS("// header\n{unquoted: 'single \\'q\\'', hex: 0xFF, plus: +5, dot: .5, trail: 5., inf: -Infinity, nan: NaN, list: [1,2,],}");
    Check(s.Format == JsonFormat.Json5, "json5 format");
    Check(s.Root.GetProperty("unquoted").GetString() == "single 'q'", "json5 single quote");
    Check(s.Root.GetProperty("hex").GetInt32() == 255, "json5 hex");
    Check(s.Root.GetProperty("plus").GetInt32() == 5, "json5 plus");
    Check(s.Root.GetProperty("dot").GetDouble() == 0.5, "json5 .5");
    Check(s.Root.GetProperty("trail").GetInt32() == 5, "json5 5.");
    Check(s.Root.GetProperty("inf").GetString() == "-Infinity", "json5 infinity");
    Check(s.Root.GetProperty("nan").GetString() == "NaN", "json5 nan");
}
{
    using var s = LoadS("{\"id\":1,\"n\":\"a\"}\n{\"id\":2,\"n\":\"b\"}\n{\"id\":3,\"n\":\"c\"}\n");
    Check(s.Format == JsonFormat.JsonLines, "ndjson format");
    Check(s.Root.ValueKind == JsonValueKind.Array && s.Root.GetArrayLength() == 3, "ndjson wrapped");
    Check(s.Root[2].GetProperty("n").GetString() == "c", "ndjson record 3");
    Check(s.RecordCount == 3, "ndjson record count");
}
{
    using var s = LoadS("{\"id\":1}\r\n{\"id\":2}"); // no trailing newline, CRLF
    Check(s.Format == JsonFormat.JsonLines && s.Root.GetArrayLength() == 2, "ndjson no trailing newline");
}
{
    using var s = LoadS("{\"id\":1}{\"id\":2}[3] 4 \"five\"");
    Check(s.Format == JsonFormat.ConcatenatedJson && s.Root.GetArrayLength() == 5, "concatenated values");
    Check(s.Root[3].GetInt32() == 4 && s.Root[4].GetString() == "five", "concatenated scalars");
}
{
    using var s = LoadS("{\"id\":1,\r\n \"x\":[1,\r\n2]}\n\n{\"id\":2}\n");
    Check(s.Format == JsonFormat.ConcatenatedJson && s.Root.GetArrayLength() == 2, "pretty concatenated");
}
{
    using var s = LoadS("{\"id\":1}\n{broken\n{\"id\":3}\nnot json\n{\"id\":4}\n");
    Check(s.Root.ValueKind == JsonValueKind.Array && s.Root.GetArrayLength() == 3, "damaged ndjson recovery");
    Check(s.Notes.Any(n => n.Contains("skipped")), "recovery note");
}
{
    using var s = LoadS("\x1e{\"a\":1}\n\x1e{\"a\":2}\n");
    Check(s.Root.ValueKind == JsonValueKind.Array && s.Root.GetArrayLength() == 2, "json text sequence");
}
{
    using var s = LoadS(")]}',\n{\"a\":1}");
    Check(s.Root.GetProperty("a").GetInt32() == 1 && s.Notes.Any(n => n.Contains("Anti-hijacking")), "xssi prefix");
}
{
    using var s = LoadS("callback({\"a\":[1,2]});");
    Check(s.Root.GetProperty("a").GetArrayLength() == 2 && s.Notes.Any(n => n.Contains("JSONP")), "jsonp");
}
{
    using var s = LoadS("/**/ cb_1.x({\"a\":1})");
    Check(s.Root.GetProperty("a").GetInt32() == 1, "jsonp with comment prefix");
}
foreach (var (name, enc) in new (string, Encoding)[]
{
    ("utf16le", new UnicodeEncoding(false, true)), ("utf16be", new UnicodeEncoding(true, true)),
    ("utf32le", new UTF32Encoding(false, true)), ("utf8bom", new UTF8Encoding(true)),
})
{
    string txt = "{\"name\":\"café 中文 \U0001F600\"}";
    var bytes = enc.GetPreamble().Concat(enc.GetBytes(txt)).ToArray();
    using var s = Load(bytes);
    Check(s.Root.GetProperty("name").GetString() == "café 中文 \U0001F600", "encoding " + name + " (" + s.Encoding + ")");
}
{
    // UTF-16 without BOM
    var bytes = new UnicodeEncoding(false, false).GetBytes("{\"a\":1}");
    using var s = Load(bytes);
    Check(s.Root.GetProperty("a").GetInt32() == 1, "utf16 without BOM");
}
{
    // Windows-1252 (invalid UTF-8)
    var bytes = new byte[] { (byte)'{', (byte)'"', (byte)'a', (byte)'"', (byte)':', (byte)'"', 0xE9, (byte)'"', (byte)'}' };
    using var s = Load(bytes);
    Check(s.Root.GetProperty("a").GetString() == "é", "ansi fallback");
}
foreach (var (txt, kind) in new (string, JsonValueKind)[]
{
    ("42", JsonValueKind.Number), ("\"str\"", JsonValueKind.String), ("true", JsonValueKind.True),
    ("null", JsonValueKind.Null), ("[]", JsonValueKind.Array), ("{}", JsonValueKind.Object), ("  -1.5e3 ", JsonValueKind.Number),
})
{
    using var s = LoadS(txt);
    Check(s.Root.ValueKind == kind, "root " + txt.Trim());
}
{
    using var s = LoadS("{\"big\":123456789012345678901234567890,\"f\":1.10}");
    Check(JsonSource.Raw(s.Root.GetProperty("big")).SequenceEqual("123456789012345678901234567890"u8), "big number preserved");
}
{
    using var s = LoadS("{\"k\":1,\"k\":2}");
    Check(s.Root.EnumerateObject().Count() == 2, "duplicate keys kept");
}
foreach (var bad in new[] { "", "   ", "{\"a\":", "{'a'", "hello world" })
{
    try { using var s = LoadS(bad); Check(false, "should reject: " + bad); }
    catch (InvalidDataException) { Check(true, "reject"); }
}
{
    var deep = new string('[', 900) + new string(']', 900);
    using var s = LoadS(deep);
    var sch = SchemaAnalyzer.Analyze(s, default);
    Check(sch.Summary.MaxDepth == 899, "deep nesting " + sch.Summary.MaxDepth);
}

// ───────────── schema ─────────────
Section("schema");
{
    var sb = new StringBuilder("{\"users\":[");
    for (int i = 0; i < 100; i++)
    {
        if (i > 0) sb.Append(',');
        sb.Append($"{{\"id\":{i},\"email\":\"u{i}@example.com\",\"when\":\"2024-05-{(i % 28) + 1:00}T10:00:00Z\",\"score\":{i * 1.5:0.0},\"tag\":{(i % 2 == 0 ? "null" : "\"x\"")},\"uid\":\"123e4567-e89b-12d3-a456-4266141740{i % 100:00}\"");
        if (i % 10 == 0) sb.Append(",\"rare\":true");
        sb.Append('}');
    }
    sb.Append("],\"meta\":{\"count\":100}}");
    using var s = LoadS(sb.ToString());
    var sch = SchemaAnalyzer.Analyze(s, default);
    PathStat P(string path) => sch.Flat.First(x => x.FullPath == path);
    Check(P("$.users[]").Objects == 100, "users objects");
    Check(P("$.users").MinItems == 100 && P("$.users").MaxItems == 100, "array length");
    Check(P("$.users[].id").Integers == 100 && P("$.users[].id").Min == 0 && P("$.users[].id").Max == 99, "id stats");
    Check(P("$.users[].id").MaxText == "99", "id max text");
    Check(P("$.users[].email").Semantic == "Email address", "email semantic: " + P("$.users[].email").Semantic);
    Check(P("$.users[].when").Semantic == "Date-time (ISO 8601)", "datetime semantic: " + P("$.users[].when").Semantic);
    Check(P("$.users[].uid").Semantic == "UUID", "uuid semantic: " + P("$.users[].uid").Semantic);
    Check(P("$.users[].score").Floats == 100 || P("$.users[].score").Integers > 0, "score numbers");
    Check(P("$.users[].tag").Nulls == 50 && P("$.users[].tag").Strings == 50, "tag nulls");
    Check(P("$.users[].tag").TypesText == "string | null", "tag types: " + P("$.users[].tag").TypesText);
    Check(P("$.users[].rare").Count == 10 && Math.Abs(P("$.users[].rare").Coverage!.Value - 10) < 0.001, "coverage");
    Check(P("$.users[].email").DistinctCount == 100, "distinct");
    Check(sch.Summary.Objects == 101 + 0 || sch.Summary.Objects == 102, "object count " + sch.Summary.Objects);

    var vc = ValueCollector.Collect(s, sch, P("$.users[].tag"), default).Results();
    Check(vc.Count == 2 && vc.Sum(x => x.Value) == 100, "value collector");
    var vc2 = ValueCollector.Collect(s, sch, P("$.users[].id"), default);
    Check(vc2.Total == 100, "collector total");
}
{
    // dictionary-like object with many keys must not explode the path trie
    var sb = new StringBuilder("{");
    for (int i = 0; i < 5000; i++) { if (i > 0) sb.Append(','); sb.Append($"\"key{i}\":{i}"); }
    sb.Append('}');
    using var s = LoadS(sb.ToString());
    var sch = SchemaAnalyzer.Analyze(s, default);
    Check(sch.Flat.Count < 2100, "path cap " + sch.Flat.Count);
    Check(sch.Flat.Any(x => x.IsOverflow && x.Count == 3000), "overflow bucket");
}
{
    using var s = LoadS("{\"a\":[{\"b\":1},{\"b\":\"x\"}],\"e\\u0041\":1,\"\":2,\"x.y\":3}");
    var sch = SchemaAnalyzer.Analyze(s, default);
    Check(sch.Flat.Any(x => x.FullPath == "$.a[].b" && x.TypesText == "string | integer"), "mixed types");
    Check(sch.Flat.Any(x => x.FullPath == "$.eA"), "escaped key");
    Check(sch.Flat.Any(x => x.FullPath == "$['x.y']"), "special key path");
}

// ───────────── search ─────────────
Section("search");
{
    using var s = LoadS("{\"name\":\"Alice\",\"friends\":[{\"name\":\"bob\"},{\"nick\":\"ALICE2\"}],\"alice\":{\"x\":1},\"n\":12345}");
    var m = TextMatcher.Create("alice", false, false, false);
    var all = TextSearch.Run(s.Root, null, s.ReaderOptions, m, SearchScope.Both, ValueTypes.All, 1000, default);
    Check(all.Hits.Count == 3, "search both: " + all.Hits.Count);
    var keys = TextSearch.Run(s.Root, null, s.ReaderOptions, m, SearchScope.Keys, ValueTypes.All, 1000, default);
    Check(keys.Hits.Count == 1 && keys.Hits[0].IsKey && keys.Hits[0].Kind == JsonValueKind.Object, "search keys");
    var vals = TextSearch.Run(s.Root, null, s.ReaderOptions, m, SearchScope.Values, ValueTypes.All, 1000, default);
    Check(vals.Hits.Count == 2, "search values");
    var cs = TextSearch.Run(s.Root, null, s.ReaderOptions, TextMatcher.Create("Alice", true, false, false), SearchScope.Both, ValueTypes.All, 1000, default);
    Check(cs.Hits.Count == 1, "case sensitive");
    var num = TextSearch.Run(s.Root, null, s.ReaderOptions, TextMatcher.Create("234", false, false, false), SearchScope.Both, ValueTypes.Number, 1000, default);
    Check(num.Hits.Count == 1, "number search");
    var nonum = TextSearch.Run(s.Root, null, s.ReaderOptions, TextMatcher.Create("234", false, false, false), SearchScope.Both, ValueTypes.String, 1000, default);
    Check(nonum.Hits.Count == 0, "type filter");
    var rx = TextSearch.Run(s.Root, null, s.ReaderOptions, TextMatcher.Create("^[A-Z]+\\d$", true, false, true), SearchScope.Values, ValueTypes.All, 1000, default);
    Check(rx.Hits.Count == 1 && rx.Hits[0].PathText == "$.friends[1].nick", "regex + path: " + (rx.Hits.Count > 0 ? rx.Hits[0].PathText : "none"));
    var ww = TextSearch.Run(s.Root, null, s.ReaderOptions, TextMatcher.Create("alice", false, true, false), SearchScope.Values, ValueTypes.All, 1000, default);
    Check(ww.Hits.Count == 1, "whole word: " + ww.Hits.Count);
    var lim = TextSearch.Run(s.Root, null, s.ReaderOptions, TextMatcher.Create("a", false, false, false), SearchScope.Both, ValueTypes.All, 2, default);
    Check(lim.Hits.Count == 2 && lim.Truncated, "hit limit");

    // hit path resolves back to the element
    Check(PathFormat.TryResolve(s.Root, rx.Hits[0].Path, out var el) && el.GetString() == "ALICE2", "path resolve");
    Check(PathFormat.ToPointer(rx.Hits[0].Path) == "/friends/1/nick", "json pointer");

    // subtree search with prefix
    var friends = s.Root.GetProperty("friends");
    var prefix = new[] { new Seg(1, "friends") };
    var sub = TextSearch.Run(friends, prefix, s.ReaderOptions, TextMatcher.Create("bob", false, false, false), SearchScope.Both, ValueTypes.All, 10, default);
    Check(sub.Hits.Count == 1 && sub.Hits[0].PathText == "$.friends[0].name", "subtree search path: " + (sub.Hits.Count > 0 ? sub.Hits[0].PathText : ""));
}
try { TextMatcher.Create("(", false, false, true); Check(false, "bad regex must throw"); }
catch (ArgumentException) { Check(true, "bad regex"); }

// ───────────── jsonpath ─────────────
Section("jsonpath");
{
    using var s = LoadS("""
    {"store":{"book":[
      {"category":"ref","author":"Nigel","title":"Sayings","price":8.95},
      {"category":"fic","author":"Evelyn","title":"Sword","price":12.99},
      {"category":"fic","author":"Herman","title":"Moby","isbn":"0-553","price":8.99},
      {"category":"fic","author":"Tolkien","title":"Rings","isbn":"0-395","price":22.99}],
     "bicycle":{"color":"red","price":19.95}},"expensive":10}
    """);
    int Count(string q) => JsonPathQuery.Parse(q).Evaluate(s.Root, null, 10000, default).Matches.Count;
    Check(Count("$.store.book[*].author") == 4, "wildcard");
    Check(Count("$..author") == 4, "descendant");
    Check(Count("$.store.*") == 2, "store.*");
    Check(Count("$..price") == 5, "all prices");
    Check(Count("$..book[2]") == 1, "index");
    Check(Count("$..book[-1:]") == 1, "slice last");
    Check(Count("$..book[0,1]") == 2, "union");
    Check(Count("$..book[:2]") == 2, "slice start");
    Check(Count("$..book[::2]") == 2, "slice step");
    Check(Count("$..book[?(@.isbn)]") == 2, "exists filter");
    Check(Count("$..book[?(@.price < 10)]") == 2, "numeric filter");
    Check(Count("$..book[?(@.category == 'fic' && @.price > 10)]") == 2, "and filter");
    Check(Count("$..book[?(@.category == 'ref' || @.price > 20)]") == 2, "or filter");
    Check(Count("$..book[?(!@.isbn)]") == 2, "not filter");
    Check(Count("$..book[?(@.author =~ /^(evelyn|herman)$/i)]") == 2, "regex filter");
    Check(Count("$..book[?(@.price <= $.expensive)]") == 2, "root reference");
    Check(Count("$..book[?match(@.author, 'T.*')]") == 1, "match()");
    Check(Count("$..book[?search(@.title, 'ing')]") == 2, "search()");
    Check(Count("$..book[?length(@.title) > 5]") == 1 && Count("$..book[?length(@.title) > 4]") == 3, "length()");
    Check(Count("$['store']['bicycle']['color']") == 1, "bracket names");
    Check(Count("store.bicycle.color") == 1, "implicit root");
    Check(Count("$.store.book[10]") == 0, "out of range");
    Check(Count("$") == 1, "root only");
    var one = JsonPathQuery.Parse("$.store.book[3].title").Evaluate(s.Root, null, 10, default).Matches[0];
    Check(one.Value.GetString() == "Rings" && PathFormat.ToJsonPath(one.Path) == "$.store.book[3].title", "match path");
    var lim = JsonPathQuery.Parse("$..*").Evaluate(s.Root, null, 5, default);
    Check(lim.Matches.Count == 5 && lim.Truncated, "result limit");
    foreach (var bad in new[] { "$.", "$[", "$..book[?(@.a ==)]", "$.a b" })
    {
        try { JsonPathQuery.Parse(bad); Check(false, "should fail: " + bad); }
        catch (FormatException) { Check(true, "bad query"); }
    }
}

// ───────────── table ─────────────
Section("table");
{
    using var s = LoadS("""
    [{"id":3,"name":"Zed","addr":{"city":"Paris","geo":{"lat":1.5}},"tags":["a","b"]},
     {"id":1,"name":"amy","addr":{"city":"Lyon"},"extra":true},
     {"id":2,"name":null,"tags":[]},
     {"id":10,"name":"Bob","addr":{"city":"Nice","geo":{"lat":2.5}}}]
    """);
    var t = RecordTable.Build(s.Root, true, s.ReaderOptions, default);
    var heads = t.Columns.Select(c => c.Header).ToArray();
    Check(heads.SequenceEqual(new[] { "id", "name", "addr.city", "addr.geo.lat", "tags", "extra" }), "columns: " + string.Join(",", heads));
    Check(t.CellText(0, 2) == "Paris" && t.CellText(1, 2) == "Lyon" && t.CellText(2, 2) == "", "cells");
    Check(t.CellText(0, 4) == "[2 items]" && t.CellText(2, 1) == "null", "container/null cells");
    var flat = RecordTable.Build(s.Root, false, s.ReaderOptions, default);
    Check(flat.Columns.Select(c => c.Header).Contains("addr") && flat.CellText(0, 2) == "{2 keys}", "no-flatten columns");

    var rows = Enumerable.Range(0, t.Rows.Length).ToArray();
    var byId = t.Sort(rows, 0, false, default);
    Check(byId.SequenceEqual(new[] { 1, 2, 0, 3 }), "numeric sort: " + string.Join(",", byId));
    var byIdDesc = t.Sort(rows, 0, true, default);
    Check(byIdDesc.SequenceEqual(new[] { 3, 0, 2, 1 }), "numeric sort desc");
    var byName = t.Sort(rows, 1, false, default);
    Check(byName.SequenceEqual(new[] { 2, 1, 3, 0 }), "text sort (null first, case-insens): " + string.Join(",", byName));

    var f1 = t.Filter(TextMatcher.Create("paris", false, false, false), -1, default);
    Check(f1.SequenceEqual(new[] { 0 }), "filter all columns");
    var f2 = t.Filter(TextMatcher.Create("o", false, false, false), 1, default);
    Check(f2.SequenceEqual(new[] { 3 }), "filter one column: " + string.Join(",", f2));
    var f3 = t.Filter(TextMatcher.Create("lat", false, false, false), -1, default);
    Check(f3.Length == 0, "filter ignores keys");

    var sw = new StringWriter();
    Exporter.WriteTable(sw, t, new[] { 0, 1 }, ',', true, false, default);
    var lines = sw.ToString().Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
    Check(lines[0] == "id,name,addr.city,addr.geo.lat,tags,extra", "csv header");
    Check(lines[1] == "3,Zed,Paris,1.5,\"[\"\"a\"\",\"\"b\"\"]\",", "csv row: " + lines[1]);
    Check(Exporter.CsvField("a,b", ',') == "\"a,b\"" && Exporter.CsvField("plain", ',') == "plain", "csv escaping");

    using var obj = LoadS("{\"x\":{\"v\":1},\"y\":{\"v\":2}}");
    var ot = RecordTable.Build(obj.Root, true, obj.ReaderOptions, default);
    Check(ot.Columns[0].IsKey && ot.CellText(1, 0) == "y" && ot.CellText(1, 1) == "2", "object as table");
    using var mat = LoadS("[[1,2,3],[4,5],[6]]");
    var mt = RecordTable.Build(mat.Root, true, mat.ReaderOptions, default);
    Check(mt.Columns.Length == 3 && mt.CellText(1, 1) == "5" && mt.CellText(2, 1) == "", "matrix table");
    using var prim = LoadS("[1,\"a\",null]");
    var pt = RecordTable.Build(prim.Root, true, prim.ReaderOptions, default);
    Check(pt.Columns.Length == 1 && pt.Columns[0].IsValue && pt.CellText(1, 0) == "a", "primitive table");

    var (src, path) = RecordTable.FindDefaultSource(JsonDocument.Parse("{\"meta\":{},\"data\":{\"items\":[{\"a\":1},{\"a\":2}]},\"small\":[1]}").RootElement);
    Check(src.GetArrayLength() == 2 && PathFormat.ToJsonPath(path) == "$.data.items", "default source: " + PathFormat.ToJsonPath(path));
}

// ───────────── export ─────────────
Section("export");
{
    using var s = LoadS("{\"b\":2,\"a\":{\"z\":1,\"y\":[3,{\"q\":1,\"p\":2}]},\"big\":123456789012345678901234567890}");
    string sorted = Exporter.ToJsonText(s.Root, false, true, int.MaxValue, out _);
    Check(sorted == "{\"a\":{\"y\":[3,{\"p\":2,\"q\":1}],\"z\":1},\"b\":2,\"big\":123456789012345678901234567890}", "sorted keys: " + sorted);
    string pretty = Exporter.ToJsonText(s.Root, true, false, int.MaxValue, out _);
    Check(pretty.Contains("\n  \"b\": 2") && JsonDocument.Parse(pretty).RootElement.GetProperty("b").GetInt32() == 2, "pretty");
    string clip = Exporter.ToJsonText(s.Root, true, false, 20, out bool trunc);
    Check(trunc && clip.Length <= 20, "truncated preview");

    string tmp = Path.Combine(Path.GetTempPath(), "jx_test_" + Guid.NewGuid().ToString("N"));
    Exporter.WriteJsonLinesFile(new[] { s.Root.GetProperty("a"), s.Root.GetProperty("a") }, tmp, false);
    var lines = File.ReadAllLines(tmp);
    Check(lines.Length == 2 && lines.All(l => l.StartsWith("{\"z\":1")), "json lines export");
    using var round = JsonLoader.LoadFile(tmp, null, default);
    Check(round.Format == JsonFormat.JsonLines && round.Root.GetArrayLength() == 2, "json lines roundtrip");
    File.Delete(tmp);
}

// ───────────── performance ─────────────
Section("performance");
{
    var sb = new StringBuilder(80_000_000);
    sb.Append('[');
    for (int i = 0; i < 400_000; i++)
    {
        if (i > 0) sb.Append(',');
        sb.Append("{\"id\":").Append(i).Append(",\"name\":\"user ").Append(i).Append("\",\"email\":\"user").Append(i)
          .Append("@example.com\",\"active\":").Append(i % 3 == 0 ? "true" : "false")
          .Append(",\"score\":").Append(i * 0.37).Append(",\"addr\":{\"city\":\"City").Append(i % 500).Append("\",\"zip\":\"").Append(10000 + i % 9000).Append("\"}}");
    }
    sb.Append(']');
    var bytes = Encoding.UTF8.GetBytes(sb.ToString());
    sb.Clear();
    Console.WriteLine($"  generated {bytes.Length / 1048576.0:N1} MB");
    long before = GC.GetTotalMemory(true);
    var sw = Stopwatch.StartNew();
    using var s = Load(bytes);
    Console.WriteLine($"  load+parse: {sw.ElapsedMilliseconds} ms, managed heap +{(GC.GetTotalMemory(true) - before) / 1048576.0:N0} MB (includes the {bytes.Length / 1048576.0:N0} MB buffer)");
    sw.Restart();
    var sch = SchemaAnalyzer.Analyze(s, default);
    Console.WriteLine($"  schema analysis: {sw.ElapsedMilliseconds} ms ({sch.Summary.Values:N0} values, {sch.Flat.Count} paths)");
    sw.Restart();
    var res = TextSearch.Run(s.Root, null, s.ReaderOptions, TextMatcher.Create("City42", false, false, false), SearchScope.Both, ValueTypes.All, 100000, default);
    Console.WriteLine($"  text search: {sw.ElapsedMilliseconds} ms ({res.Hits.Count:N0} hits)");
    sw.Restart();
    var t = RecordTable.Build(s.Root, true, s.ReaderOptions, default);
    Console.WriteLine($"  table build: {sw.ElapsedMilliseconds} ms ({t.Rows.Length:N0} rows, {t.Columns.Length} columns)");
    sw.Restart();
    var order = t.Sort(Enumerable.Range(0, t.Rows.Length).ToArray(), 1, true, default);
    Console.WriteLine($"  sort by text column: {sw.ElapsedMilliseconds} ms");
    sw.Restart();
    var order2 = t.Sort(Enumerable.Range(0, t.Rows.Length).ToArray(), 4, false, default);
    Console.WriteLine($"  sort by number column: {sw.ElapsedMilliseconds} ms");
    sw.Restart();
    var f = t.Filter(TextMatcher.Create("user39999", false, false, false), -1, default);
    Console.WriteLine($"  filter all columns: {sw.ElapsedMilliseconds} ms ({f.Length} rows)");
    sw.Restart();
    var stat = sch.Flat.First(x => x.FullPath == "$[].addr.city");
    var vc = ValueCollector.Collect(s, sch, stat, default);
    Console.WriteLine($"  collect values: {sw.ElapsedMilliseconds} ms ({vc.Results().Count} distinct)");
    Console.WriteLine($"  process working set: {Process.GetCurrentProcess().WorkingSet64 / 1048576.0:N0} MB");
}

Console.WriteLine();
Console.WriteLine($"{checks - failures}/{checks} checks passed");
return failures == 0 ? 0 : 1;
