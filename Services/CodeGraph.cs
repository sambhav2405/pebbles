using System.Collections.Concurrent;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace Pebbles.Services;

/// <summary>
/// Which function calls which, read from the code itself on this PC. No server, no database, nothing is sent anywhere.
/// It reads the text and does not compile it, so a call through an object whose type is not written down is marked as likely, and an unclear one is left out.
/// </summary>
public sealed class CodeGraph
{
    public sealed class Fn
    {
        public int Id, Line, Args, From, To, Body; public string Name = "", Owner = "", Kind = "function", File = "", Sig = "", Lang = "";
        public bool IsType => Kind is "type" or "screen" or "file";
        public string Full => Owner == "" ? Name : Owner + "." + Name;
    }
    public string Root = ""; public List<Fn> Fns = new(); public List<string> Files = new(); public bool Cut;
    /// <summary>For each function who it calls and who calls it. Sure is false where the type of the object is not known.</summary>
    public List<(int To, bool Sure)>[] Out = Array.Empty<List<(int, bool)>>(); public List<(int From, bool Sure)>[] In = Array.Empty<List<(int, bool)>>();
    public int Calls => Out.Sum(x => x.Count);

    // ---- text without comments and strings, same length, so places stay right ----

    private static string Family(string lang) => lang switch { "js" or "ts" or "html" => "js", "c" or "cpp" => "c", "java" or "kotlin" => "jvm", "csharp" or "xaml" => "cs", _ => lang };
    private static readonly Regex HtmlScriptRx = new(@"<script(?![^>]*\bsrc\s*=)(?![^>]*\btype\s*=\s*[""'](?:application/(?:ld\+)?json|text/plain|text/html|importmap)[""'])[^>]*>(?<body>[\s\S]*?)</script\s*>", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    /// <summary>Masks non-script parts of HTML with spaces while keeping line breaks so line numbers stay exact.</summary>
    internal static string HtmlScripts(string s)
    {
        var o = new char[s.Length];
        for (int i = 0; i < s.Length; i++) o[i] = s[i] is '\n' or '\r' ? s[i] : ' ';
        foreach (Match m in HtmlScriptRx.Matches(s))
        {
            var g = m.Groups["body"];
            for (int i = g.Index; i < g.Index + g.Length; i++) o[i] = s[i];
        }
        return new string(o);
    }
    internal static string Blank(string s, string lang)
    {
        if (lang == "html") return Blank(HtmlScripts(s), "js");
        var o = s.ToCharArray(); int n = s.Length; bool hash = lang is "python" or "powershell" or "php", slash = lang is not ("python" or "powershell"), js = Family(lang) == "js", back = js || lang == "go"; char fill = ' '; // a string leaves marks behind, so it still counts as something that was handed over
        void Out(int a, int b) { for (int k = a; k < b && k < n; k++) if (o[k] is not ('\n' or '\r')) o[k] = fill; }
        bool At(int k, string t) => string.CompareOrdinal(s, k, t, 0, t.Length) == 0;
        int Code(int i, bool inner)
        {
            int depth = 0;
            while (i < n)
            {
                char c = s[i];
                if (inner && c == '{') depth++; if (inner && c == '}' && depth-- == 0) return i;
                if (slash && c == '/' && At(i, "//") || hash && c == '#' && !(lang == "php" && At(i, "#["))) { if (lang == "powershell" && i > 0 && s[i - 1] == '<') { int z = s.IndexOf("#>", i, StringComparison.Ordinal); z = z < 0 ? n : z + 2; Out(i - 1, z); i = z; continue; } int e = s.IndexOf('\n', i); e = e < 0 ? n : e; Out(i, e); i = e; continue; }
                if (slash && c == '/' && At(i, "/*")) { int e = s.IndexOf("*/", i + 2, StringComparison.Ordinal); e = e < 0 ? n : e + 2; Out(i, e); i = e; continue; }
                if (js && c == '/') { int p = i - 1; while (p >= 0 && s[p] is ' ' or '\t') p--; if (p < 0 || "(,=:[!&|?{};\n\r".Contains(s[p])) { int e = i + 1; bool set = false; while (e < n && s[e] != '\n' && (set || s[e] != '/')) { if (s[e] == '\\') e++; else if (s[e] == '[') set = true; else if (s[e] == ']') set = false; e++; } if (e < n && s[e] == '/') { Out(i, e + 1); i = e + 1; continue; } } }
                if (c == '\'' && lang is "csharp" or "java" or "kotlin" or "go" or "rust" or "c" or "cpp" or "swift") { int e = i + 1 < n && s[i + 1] == '\\' ? s.IndexOf('\'', Math.Min(n - 1, i + 3)) : i + 2; if (c == '\'' && e > 0 && e < n && e - i < 12 && s[e] == '\'') { Out(i, e + 1); i = e + 1; continue; } if (c == '\'') { i++; continue; } }
                if (c == '"' || c == '\'' || c == '`' && back) { i = Text(i); continue; }
                i++;
            }
            return n;
        }
        int Text(int i) { fill = '\u0001'; try { return Inside(i); } finally { fill = ' '; } }
        int Inside(int i)
        {
            char c = s[i]; bool three = At(i, new string(c, 3)) && lang is "python" or "csharp" or "kotlin" or "java" or "swift" && At(i, new string(c, 3)); int pre = i; while (pre > 0 && s[pre - 1] is '$' or '@') pre--; var mark = s[pre..i];
            bool verbatim = lang == "csharp" && mark.Contains('@'), dollars = mark.Count(x => x == '$') > 1; char f = lang == "python" && i > 0 && char.ToLowerInvariant(s[i - 1]) == 'f' ? 'p' : lang == "csharp" && mark.Contains('$') && !dollars ? 'c' : c == '`' && js || lang == "kotlin" && c == '"' ? 'j' : lang == "powershell" && c == '"' ? 's' : '-';
            int q = 1; if (three) { q = 3; while (lang == "csharp" && i + q < n && s[i + q] == c) q++; } int k = i + q; Out(i, k);
            while (k < n)
            {
                if (three ? At(k, new string(c, q)) : s[k] == c) { if (verbatim && !three && k + 1 < n && s[k + 1] == c) { Out(k, k + 2); k += 2; continue; } Out(k, k + q); return k + q; }
                if (!three && !verbatim && c != '`' && lang is not ("php" or "powershell") && s[k] == '\n') return k;
                if (s[k] == (lang == "powershell" ? '`' : '\\') && !verbatim && !(three && lang is "csharp" or "kotlin") && !(c == '`' && lang == "go")) { Out(k, k + 2); k += 2; continue; }
                if (f is 'c' or 'p' && s[k] == '{') { if (k + 1 < n && s[k + 1] == '{') { Out(k, k + 2); k += 2; continue; } Out(k, k + 1); fill = ' '; k = Code(k + 1, true); fill = '\u0001'; Out(k, k + 1); k++; continue; }
                if (f == 'j' && s[k] == '$' && k + 1 < n && s[k + 1] == '{') { Out(k, k + 2); fill = ' '; k = Code(k + 2, true); fill = '\u0001'; Out(k, k + 1); k++; continue; }
                Out(k, k + 1); k++;
            }
            return n;
        }
        try { System.Runtime.CompilerServices.RuntimeHelpers.EnsureSufficientExecutionStack(); Code(0, false); } catch (InsufficientExecutionStackException) { }
        return new string(o);
    }

    // ---- where functions and types are ----

    private const RegexOptions Rx = RegexOptions.Compiled | RegexOptions.CultureInvariant;
    private static readonly HashSet<string> Words = new(("if for foreach while switch catch using lock return new throw sizeof typeof nameof else when default checked unchecked fixed await yield in is as not and or out ref var let const do try finally case goto base this super self " +
        "function func fun def fn class assert print elif except with lambda del raise import from export extends implements synchronized loop unsafe impl where guard defer panic require include echo isset empty unset async static void int string bool float double char byte long short object extern").Split(' '), StringComparer.Ordinal);
    private static readonly HashSet<string> NotType = new("return new await else throw in is yield case when or and not out ref as goto typeof default using lock with delete void0 print echo from select where orderby import package assert do".Split(' '), StringComparer.Ordinal);
    private static readonly Regex TypeRx = new(@"(?<![\w.$@])(?:class|interface|struct|enum|record|object|trait|protocol|extension|mixin|actor|namespace(?=\s+\w+\s*\{\s*(?:export|const|function)))\s+(?:struct\s+|class\s+)?(?<n>[A-Za-z_]\w*)", Rx);
    private static readonly Regex ImplRx = new(@"(?<!\w)impl\b(?:<[^>{]*>)?\s+(?:[\w:<>,\s&']+?\s+for\s+)?(?<n>[A-Za-z_]\w*)", Rx);
    private static readonly Regex OpenRx = new(@"(?<![\w$])(?<n>[A-Za-z_$~][\w$]*)\s*(?:<[^<>(){};]*(?:<[^<>(){};]*>[^<>(){};]*)*>)?\s*\(", Rx);
    private static readonly Regex WordFn = new(@"(?<![\w.])(?:function\s*\*?|fun(?:\s*<[^>]*>)?|func(?:\s*\([^)]*\))?|fn)\s+(?:(?<o>[A-Za-z_]\w*)(?:<[^>]*>)?\??\.)?(?<n>[A-Za-z_$][\w$]*)\s*(?:<[^(){}]*>)?\s*\(", Rx);
    private static readonly Regex GoOwner = new(@"func\s*\(\s*\w*\s*\*?\s*([A-Za-z_]\w*)", Rx);
    private static readonly Regex JsVar = new(@"(?<![\w$])(?<n>[A-Za-z_$][\w$]*)\s*(?::\s*[\w$<>\[\]., |]+?)?\s*[=:]\s*(?:React\.)?(?:(?:useCallback|memo|forwardRef|asyncHandler|useMemo)\s*(?:<[^()]*>)?\(\s*)?(?:async\s+)?(?:function\b[^(]*\(|\((?=[^()]*(?:\([^()]*\)[^()]*)*\)\s*(?::[^=;{}]+)?=>)|[A-Za-z_$][\w$]*\s*=>)", Rx);
    private static readonly Regex PyRx = new(@"^(?<i>[ \t]*)(?:async[ \t]+)?(?<k>def|class)[ \t]+(?<n>\w+)", Rx | RegexOptions.Multiline);
    private static readonly Regex PsRx = new(@"(?<![\w-])function\s+(?:global:|script:)?(?<n>[A-Za-z_][\w-]*)", Rx | RegexOptions.IgnoreCase);

    private static int Close(string t, int i, char a, char b) { int d = 0, z = a == '(' ? Math.Min(t.Length, i + 20_000) : t.Length; for (; i < z; i++) if (t[i] == a) d++; else if (t[i] == b && --d == 0) return i; return -1; }
    private static int Skip(string t, int i) { while (i < t.Length && char.IsWhiteSpace(t[i])) i++; return i; }
    /// <summary>End of a body without braces: the ; or the end of the line, outside of all brackets.</summary>
    private static int Tail(string t, int i, bool line)
    {
        int d = 0; i = Skip(t, i);
        for (; i < t.Length; i++) { var c = t[i]; if (c is '(' or '[' or '{') d++; else if (c is ')' or ']' or '}') { if (--d < 0) return i; } else if (d == 0 && (c == ';' || c == ',' && !line)) return i; else if (line && d == 0 && c == '\n') { int k = Skip(t, i); if (k >= t.Length || !(t[k] is '.' or '?' or '+' or '&' or '|')) return i; } }
        return t.Length;
    }
    private static int Count(string t, int open, int close) { int d = 0, n = 0; bool any = false; for (int i = open + 1; i < close; i++) { var c = t[i]; if (c is '(' or '[' or '{' or '<') d++; else if (c is ')' or ']' or '}' || c == '>' && t[i - 1] is not ('=' or '-')) d--; else if (c == ',' && d <= 0) n++; if (!char.IsWhiteSpace(c)) any = true; } return any ? n + 1 : 0; }

    /// <summary>All functions and types of one file.</summary>
    internal static List<Fn> Definitions(string file, string lang, string src, string t)
    {
        var l = new List<Fn>(); var starts = new List<int> { 0 }; for (int i = 0; i < src.Length; i++) if (src[i] == '\n') starts.Add(i + 1);
        int LineOf(int p) { int k = starts.BinarySearch(p); return k >= 0 ? k + 1 : ~k; }
        void Add(string kind, string name, string owner, int at, int body, int to, int args) { int s = starts[LineOf(at) - 1], e = src.IndexOf('\n', at); if (e < 0) e = src.Length; if (e - s > 500) s = Math.Max(s, at - 40); var sig = Regex.Replace(src[s..e], @"\s+", " ").Trim(); l.Add(new() { Kind = kind, Name = name, Owner = owner, File = file, Lang = lang, Line = LineOf(at), From = at, Body = body, To = Math.Max(at, to), Args = args, Sig = sig.Length > 160 ? sig[..160] + "…" : sig }); }
        if (lang == "python")
        {
            var m = PyRx.Matches(t).ToList();
            foreach (var x in m)
            {
                int ind = x.Groups["i"].Length, line = LineOf(x.Groups["n"].Index), end = t.Length, open = t.IndexOf('(', x.Index), close = x.Groups["k"].Value == "def" && open >= 0 ? Close(t, open, '(', ')') : -1, from = close > 0 ? LineOf(close) : line;
                for (int k = from; k < starts.Count; k++) { int a = starts[k], b = a; if (a < t.Length && t[a] == '\u0001') continue; /* inside a text of several lines, like the description of a function */ while (b < t.Length && t[b] is ' ' or '\t') b++; if (b >= t.Length || t[b] is '\n' or '\r' or ')') continue; if (b - a <= ind) { end = a - 1; break; } }
                Add(x.Groups["k"].Value == "class" ? "type" : "function", x.Groups["n"].Value, "", x.Groups["n"].Index, close > 0 ? close : x.Index + x.Length, end, close > 0 ? Count(t, open, close) : 0);
            }
        }
        else if (lang == "powershell") foreach (Match x in PsRx.Matches(t)) { int b = t.IndexOf('{', x.Index); int e = b < 0 ? -1 : Close(t, b, '{', '}'); if (e > 0) Add("function", x.Groups["n"].Value, "", x.Groups["n"].Index, b, e, -1); }
        else if (lang is not ("xaml" or "sql"))
        {
            foreach (Match x in TypeRx.Matches(t).Concat(lang == "rust" ? ImplRx.Matches(t) : Enumerable.Empty<Match>()))
            {
                var g = x.Groups["n"]; if (Words.Contains(g.Value)) continue; int i = g.Index + g.Length, d = 0; while (i < t.Length && !(d == 0 && t[i] is '{' or ';' or '=' or ')')) { if (d == 0 && lang == "kotlin" && t[i] == '\n' && Skip(t, i) is var q && (q >= t.Length || t[q] is not ('{' or ':' or '('))) break; if (t[i] == '(') d++; else if (t[i] == ')') d--; i++; }
                if (i >= t.Length || t[i] is '=' or ')') continue; int e = t[i] == '{' ? Close(t, i, '{', '}') : i; if (e > 0) Add("type", g.Value, "", g.Index, i, e, -1);
            }
            var taken = new HashSet<int>();
            if (lang is "js" or "ts" or "html" or "kotlin" or "swift" or "go" or "rust" or "php") foreach (Match x in WordFn.Matches(t))
            {
                var g = x.Groups["n"]; int open = x.Index + x.Length - 1, close = Close(t, open, '(', ')'); if (close < 0) continue; int i = close + 1; while (i < t.Length && t[i] is not ('{' or ';' or '=' or '}')) { if (t[i] == '\n' && lang is "kotlin" or "swift" && Skip(t, i) is var k && (k >= t.Length || t[k] is not ('{' or '=' or ':' or '-' or 'w'))) break; i++; }
                if (i >= t.Length || t[i] is not ('{' or '=')) { if (lang is "kotlin" or "swift" or "rust" or "go") Add("function", g.Value, x.Groups["o"].Value, g.Index, i, i, Count(t, open, close)); continue; }
                int e = t[i] == '{' ? Close(t, i, '{', '}') : Tail(t, i + 1, true); if (e > 0 && taken.Add(g.Index)) Add("function", g.Value, lang == "go" && GoOwner.Match(x.Value) is { Success: true } go ? go.Groups[1].Value : x.Groups["o"].Value, g.Index, i, e, Count(t, open, close));
            }
            if (Family(lang) == "js") foreach (Match x in JsVar.Matches(t))
            {
                var g = x.Groups["n"]; if (Words.Contains(g.Value) || !taken.Add(g.Index)) continue; int open = x.Index + x.Length - 1, i, args = 1; if (t[open] == '(') { int c = Close(t, open, '(', ')'); if (c < 0) continue; args = Count(t, open, c); i = c + 1; } else i = open - 1;
                int ar = x.Value.Contains("function") ? t.IndexOf('{', i) - 2 : t.IndexOf("=>", i, StringComparison.Ordinal); if (ar < 0) continue; int b = Skip(t, ar + 2); if (x.Value.Contains(':') && Regex.IsMatch(t[b..Math.Min(t.Length, b + 12)], @"^(?:void|any|string|number|boolean|unknown|never|Promise|JSX|React)\b")) continue; int e = b < t.Length && t[b] == '{' ? Close(t, b, '{', '}') : Tail(t, b, false); if (e > 0) Add("function", g.Value, "", g.Index, b, e, args);
            }
            if (lang is "csharp" or "java" or "c" or "cpp" or "dart" or "js" or "ts" or "html" or "php") foreach (Match x in OpenRx.Matches(t))
            {
                var g = x.Groups["n"]; if (Words.Contains(g.Value) || taken.Contains(g.Index)) continue; int p = g.Index - 1; while (p >= 0 && t[p] is ' ' or '\t') p--; string owner = "";
                if (lang is "cpp" && p > 1 && t[p] == ':' && t[p - 1] == ':') { int z = p - 2; int a = z; while (a >= 0 && (char.IsLetterOrDigit(t[a]) || t[a] == '_')) a--; owner = t[(a + 1)..(z + 1)]; p = a; while (p >= 0 && char.IsWhiteSpace(t[p])) p--; }
                if (p >= 0 && Family(lang) == "js")
                {   // a method stands at the start of a line of a class or an object
                    int w = p; while (w >= 0 && char.IsLetter(t[w])) w--; var before = p >= 0 ? t[(w + 1)..(p + 1)] : ""; if (!(p < 0 || t[p] is '\n' or '{' or '}' or ';' or ',' or '*' || before is "async" or "static" or "get" or "set" or "public" or "private" or "protected" or "override")) continue;
                }
                else
                {
                    int q = p; while (q >= 0 && char.IsWhiteSpace(t[q])) q--; if (q < 0 || !(char.IsLetterOrDigit(t[q]) || t[q] is '_' or '>' or ']' or '?' or '*' or '&' or ')')) continue; if (t[q] == '>' && q > 0 && t[q - 1] is '=' or '-') continue;
                    int w = q; while (w >= 0 && (char.IsLetterOrDigit(t[w]) || t[w] == '_')) w--; var before = t[(w + 1)..(q + 1)]; if (NotType.Contains(before) || before != "" && char.IsDigit(before[0])) continue;
                    if (t[q] == ')' && lang != "csharp") continue; if (t[q] == ')' && Regex.IsMatch(t[Math.Max(0, q - 200)..(q + 1)], @"\b(if|for|foreach|while|using|lock|switch|catch|fixed)\s*\([^;{}]*\)$")) continue;
                }
                int open = x.Index + x.Length - 1, close = Close(t, open, '(', ')'); if (close < 0) continue; int i = Skip(t, close + 1);
                if (lang is "ts" && i < t.Length && t[i] == ':') while (i < t.Length && t[i] is not ('{' or ';' or '\n')) i++;
                else if (i < t.Length && (t[i] == ':' || string.CompareOrdinal(t, i, "where ", 0, 6) == 0 || string.CompareOrdinal(t, i, "throws ", 0, 7) == 0 || lang is "cpp" && char.IsLetter(t[i]) || lang == "dart" && string.CompareOrdinal(t, i, "async", 0, 5) == 0)) { int d = 0; while (i < t.Length && (d > 0 || t[i] is not ('{' or ';') && !(t[i] == '=' && i + 1 < t.Length && t[i + 1] == '>'))) { if (t[i] == '(') d++; else if (t[i] == ')' && --d < 0) break; i++; } }
                if (i >= t.Length) continue; int e; if (t[i] == '{') e = Close(t, i, '{', '}'); else if (t[i] == '=' && i + 1 < t.Length && t[i + 1] == '>' && lang is "csharp" or "dart") e = Tail(t, i + 2, false); else continue;
                if (e > 0 && taken.Add(g.Index)) Add("function", g.Value, owner, g.Index, i, e, Count(t, open, close));
            }
        }
        l = l.OrderBy(x => x.From).ThenByDescending(x => x.To).ToList(); var open2 = new Stack<Fn>();
        foreach (var x in l) { while (open2.Count > 0 && open2.Peek().To < x.From) open2.Pop(); if (x.Owner == "") x.Owner = open2.FirstOrDefault(o => o.Kind == "type")?.Name ?? ""; open2.Push(x); }
        return l;
    }

    // ---- who calls whom ----

    // names that every library has: without the type of the object they say nothing
    private static readonly HashSet<string> Common = new("add get set remove tostring equals contains select where first last any all open close read write run start stop dispose map filter push pop foreach then log join split format append update items keys values find replace clear insert delete load save create init send on off emit call apply bind next reset show hide test exec match index indexof slice concat sort reverse reduce size length count min max sum print parse stringify json text use end begin copy move trim put post fetch query execute commit rollback render draw build invoke wait lock release is has of from to as with let also setup main skip take order orderby groupby distinct union zip chunk cast oftype tolist toarray todictionary tohashset aggregate average single contains sync pack search merge match replaceall".Split(' '), StringComparer.OrdinalIgnoreCase);
    private static readonly Regex Typed = new(@"(?<![\w.])(?<t>[A-Z]\w*)(?:<[^<>;(){}]*>)?\??\s+(?<v>[A-Za-z_]\w*)\s*(?=[=;,){]|in\b)|(?<![\w.])(?<v>[A-Za-z_]\w*)\s*(?::\s*(?:\w+\.)*[A-Z]\w*[^=;,(){}\n]*)?=\s*(?:await\s+)?(?:new\s+)?(?:\w+\.)*(?<t>[A-Z]\w*)\s*(?:<[^<>;(){}]*>)?\(|(?<![\w.?])(?<v>[A-Za-z_]\w*)\s*:\s*(?<t>[A-Z]\w*)", Rx);
    private static readonly Regex Jsx = new(@"<(?<n>[A-Z][\w$]*)[\s/>]", Rx); private static readonly Regex Refer = new(@"(?:\+=|[(,={:]|=>)\s*(?:(?:this|self)\.)?(?<n>[A-Za-z_$][\w$]*)\s*(?=[,;)}\]])", Rx);
    private static readonly Regex Handler = new(@"\s(?<a>[A-Z]\w*(?:\.\w+)?)=""(?<n>[A-Za-z_]\w*)""", Rx); private static readonly Regex XClass = new(@"x:Class=""(?:[\w.]*\.)?(\w+)""", Rx); private static readonly Regex PsWord = new(@"(?<![\w$.-])[A-Za-z_][\w]*(?:-\w+)*(?![\w-])", Rx);

    internal static Action<string>? Slow;
    private sealed record Src(string File, string Lang, string Text, List<Fn> Defs, Dictionary<string, HashSet<string>> Vars);

    public static CodeGraph Read(string root, IEnumerable<string>? only = null)
    {
        var all = (only ?? ProjectScanner.SourceFiles(root)).Where(f => !CodeMap.Secret(f) && !Regex.IsMatch(f, @"\.(?:min|bundle|designer|g)\.\w+$", RegexOptions.IgnoreCase)).ToList(); var g = new CodeGraph { Root = root, Cut = all.Count > 3000 }; var bag = new ConcurrentBag<Src>();
        Parallel.ForEach(all.Take(3000), new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount / 2) }, f =>
        {
            var sw = System.Diagnostics.Stopwatch.StartNew(); try
            {
                if (new FileInfo(f).Length > 512_000 || CodeMap.LanguageOf(f) is not { } lang || lang == "sql") return; var src = File.ReadAllText(f); if (src.Length > 4000 && src.Length / (1 + src.Count(c => c == '\n')) > 1500) return; // packed by a tool
                var rel = Path.GetRelativePath(root, f).Replace('\\', '/'); var t = lang == "xaml" ? src : Blank(src, lang); var defs = Definitions(rel, lang, src, t); var vars = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
                if (lang is not ("python" or "powershell" or "xaml")) foreach (Match m in Typed.Matches(t)) { if (!vars.TryGetValue(m.Groups["v"].Value, out var h)) vars[m.Groups["v"].Value] = h = new(); h.Add(m.Groups["t"].Value); } else if (lang == "python") foreach (Match m in Typed.Matches(t)) if (!m.Groups["t"].Success || m.Value.Contains('=') || m.Value.Contains(':')) { if (!vars.TryGetValue(m.Groups["v"].Value, out var h)) vars[m.Groups["v"].Value] = h = new(); h.Add(m.Groups["t"].Value); }
                if (Family(lang) == "js" && defs.Count > 60 && defs.Count(x => x.Name.Length <= 2) * 2 > defs.Count) return; // names shortened by a tool: a built copy, not the code itself
                if (lang == "xaml") defs.Add(new() { Kind = "screen", Name = XClass.Match(src) is { Success: true } c ? c.Groups[1].Value : Path.GetFileNameWithoutExtension(f), File = rel, Lang = lang, Line = 1, To = src.Length, Args = -1, Sig = rel });
                // code outside of every function belongs to the file
                else if (lang is "python" or "js" or "ts" or "html" or "powershell" or "php") defs.Insert(0, new() { Kind = "file", Name = Path.GetFileName(f), File = rel, Lang = lang, Line = 1, To = src.Length, Args = -1, Sig = rel });
                bag.Add(new(rel, lang, t, defs, vars)); if (Slow != null && sw.ElapsedMilliseconds > 700) Slow($"{sw.ElapsedMilliseconds} ms {src.Length} {rel}");
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or RegexMatchTimeoutException) { }
        });
        var srcs = bag.OrderBy(x => x.File, StringComparer.OrdinalIgnoreCase).ToList(); foreach (var s in srcs) foreach (var d in s.Defs) { d.Id = g.Fns.Count; g.Fns.Add(d); } g.Files = srcs.Where(x => x.Defs.Count > 0).Select(x => x.File).ToList();
        var byName = g.Fns.Where(x => x.Kind is "function" or "type").GroupBy(x => Family(x.Lang) + "|" + x.Name).ToDictionary(x => x.Key, x => x.ToList(), StringComparer.Ordinal); var types = g.Fns.Where(x => x.Kind == "type").Select(x => Family(x.Lang) + "|" + x.Name).ToHashSet(StringComparer.Ordinal);
        // fields that are used in another file of the same class, and names given in a screen file
        var fields = srcs.SelectMany(s => s.Vars.Where(v => v.Key[0] == '_').SelectMany(v => v.Value.Select(t => (Key: Family(s.Lang) + "|" + v.Key, t)))).GroupBy(x => x.Key).ToDictionary(x => x.Key, x => x.Select(y => y.t).ToHashSet(), StringComparer.Ordinal);
        var named = srcs.Where(s => s.Lang == "xaml").SelectMany(s => Regex.Matches(s.Text, @"x:Name=""(\w+)""").Select(m => m.Groups[1].Value)).ToHashSet(StringComparer.Ordinal);
        var edges = new ConcurrentDictionary<(int, int), bool>(); void Link(int a, int b, bool sure) { if (a != b) edges.AddOrUpdate((a, b), sure, (_, was) => was || sure); }
        Parallel.ForEach(srcs, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount / 2) }, s =>
        {
            var fam = Family(s.Lang) + "|"; if (s.Defs.Count == 0) return;
            // the innermost function around each place, walked along with the text
            var order = s.Defs.OrderBy(x => x.From).ThenByDescending(x => x.To).ToList(); var stack = new Stack<Fn>(); int at = 0;
            Fn? Around(int p) { while (at < order.Count && order[at].From <= p) { while (stack.Count > 0 && stack.Peek().To < order[at].From) stack.Pop(); stack.Push(order[at++]); } while (stack.Count > 0 && stack.Peek().To < p) stack.Pop(); return stack.Count > 0 ? stack.Peek() : null; }
            void Again() { stack.Clear(); at = 0; }
            var names = s.Defs.Where(x => !x.IsType).Select(x => x.From).ToHashSet();
            if (s.Lang == "xaml") { foreach (Match m in Handler.Matches(s.Text)) if (byName.TryGetValue(fam + m.Groups["n"].Value, out var c) && c.FirstOrDefault(x => x.Owner == s.Defs[0].Name && x.Kind == "function") is { } h) Link(s.Defs[0].Id, h.Id, true); return; }
            if (s.Lang == "powershell") { foreach (Match m in PsWord.Matches(s.Text)) if (!names.Contains(m.Index) && byName.TryGetValue(fam + m.Value, out var c) && Around(m.Index) is { } a) Link(a.Id, (c.FirstOrDefault(x => x.File == s.File) ?? c[0]).Id, c.Count == 1 || c.Any(x => x.File == s.File)); return; }
            foreach (Match m in OpenRx.Matches(s.Text))
            {
                var g2 = m.Groups["n"]; var name = g2.Value; if (Words.Contains(name) && !(name == "new" && s.Lang == "rust") || names.Contains(g2.Index) || !byName.TryGetValue(fam + name, out var c) || Around(g2.Index) is not { } from) continue;
                int open = m.Index + m.Length - 1, close = Close(s.Text, open, '(', ')'), args = close < 0 ? -1 : Count(s.Text, open, close); int p = g2.Index - 1; while (p >= 0 && char.IsWhiteSpace(s.Text[p])) p--; string? q = null; bool dot = false, made = p > 2 && s.Text[p] == 'w' && Regex.IsMatch(s.Text[Math.Max(0, p - 3)..(p + 1)], @"(?<!\w)new$");
                if (p >= 0 && (s.Text[p] == '.' || p > 0 && s.Text[p] is ':' or '>' && s.Text[p - 1] is ':' or '-')) { dot = true; p -= s.Text[p] == '.' ? 1 : 2; if (p >= 0 && s.Text[p] is '?' or '!') p--; while (p >= 0 && char.IsWhiteSpace(s.Text[p])) p--; int z = p; while (p >= 0 && (char.IsLetterOrDigit(s.Text[p]) || s.Text[p] is '_' or '$')) p--; q = s.Text[(p + 1)..(z + 1)].TrimStart('$'); if (q == "") q = null;
                    if (q == null && z >= 0 && s.Text[z] == ')') { int d = 0, o = z; while (o >= 0 && z - o < 3000) { if (s.Text[o] == ')') d++; else if (s.Text[o] == '(' && --d == 0) break; o--; } if (d == 0 && o > 0 && Regex.Match(s.Text[Math.Max(0, o - 80)..o], @"(?<!\w)new\s+([A-Za-z_]\w*)\s*$") is { Success: true } mk) q = mk.Groups[1].Value; } }
                if (made) { if (c.FirstOrDefault(x => x.Kind == "type") is { } t0) Link(from.Id, (c.FirstOrDefault(x => x.Kind == "type" && x.File == s.File) ?? t0).Id, true); continue; }
                if (Pick(c, name, q, dot, args, from, s) is var (to, sure)) Link(from.Id, to.Id, sure);
            }
            Again(); if (Family(s.Lang) == "js") foreach (Match m in Jsx.Matches(s.Text)) if (byName.TryGetValue(fam + m.Groups["n"].Value, out var c) && Around(m.Index) is { } a && (c.FirstOrDefault(x => x.File == s.File) ?? (c.Count == 1 ? c[0] : null)) is { } to) Link(a.Id, to.Id, true);
            // a function handed over by its name, like a click handler
            Again(); foreach (Match m in Refer.Matches(s.Text)) { var n = m.Groups["n"]; if (names.Contains(n.Index) || Words.Contains(n.Value) || !byName.TryGetValue(fam + n.Value, out var c) || Around(n.Index) is not { } a) continue; if (c.FirstOrDefault(x => x.Kind == "function" && x.File == s.File && (x.Owner == a.Owner || x.Owner == "" || x.Owner == a.Name)) is { } to && !(s.Vars.ContainsKey(n.Value) && Family(s.Lang) != "js")) Link(a.Id, to.Id, true); }

            (Fn, bool)? Pick(List<Fn> c, string name, string? q, bool dot, int args, Fn from, Src s)
            {
                (Fn, bool)? Best(IEnumerable<Fn> x, bool sure) { var l = x.ToList(); return l.Count == 0 ? null : (l.FirstOrDefault(f => f.Args == args) ?? l.Where(f => f.Args >= args).MinBy(f => f.Args) ?? l[0], sure); }
                var fns = c.Where(x => x.Kind == "function"); var owner = from.Kind == "type" ? from.Name : from.Owner;
                if (!dot || q is "this" or "self" or "super" or "base" or "cls" or "Self")
                {
                    if (owner != "" && Best(fns.Where(x => x.Owner == owner), true) is { } own) return own; if (dot && q != "super" && q != "base") return c.Count == 1 && !Common.Contains(name) ? (c[0], false) : null;
                    if (Best(fns.Where(x => x.File == s.File && x.Owner == ""), true) is { } here) return here; if (c.FirstOrDefault(x => x.Kind == "type") is { } type) return (c.FirstOrDefault(x => x.Kind == "type" && x.File == s.File) ?? type, true);
                    var free = fns.Where(x => x.Owner == "" || s.Lang is "csharp" or "java" or "kotlin" or "swift").ToList(); if (free.Select(x => x.Owner + "|" + (x.Owner == "" ? x.File : "")).Distinct().Count() == 1) return Best(free, free[0].Owner == ""); return null;
                }
                if (q != null)
                {
                    if (Best(fns.Where(x => x.Owner == q), true) is { } st) return st; if (types.Contains(Family(s.Lang) + "|" + q) && s.Lang != "go") return null;
                    if (Best(fns.Where(x => x.Owner == "" && Path.GetFileNameWithoutExtension(x.File).Equals(q, StringComparison.OrdinalIgnoreCase)), true) is { } mod) return mod;
                    if (s.Lang == "go" && Best(fns.Where(x => x.Owner == "" && Path.GetFileName(Path.GetDirectoryName(x.File) ?? "") == q), true) is { } pack) return pack;
                    if (s.Vars.TryGetValue(q, out var ts) || fields.TryGetValue(Family(s.Lang) + "|" + q, out ts)) { if (Best(fns.Where(x => ts.Contains(x.Owner)), true) is { } typed) return typed; if (!ts.Any(t => types.Contains(Family(s.Lang) + "|" + t))) return null; }
                    if (Best(fns.Where(x => x.Owner.Equals(q.TrimStart('_'), StringComparison.OrdinalIgnoreCase)), false) is { } alike) return alike;
                    // a capital letter that nobody here declared: a type of the system or of a library
                    if (ts == null && Family(s.Lang) is "cs" or "jvm" && ts == null && char.IsUpper(q[0]) && !named.Contains(q)) return null;
                }
                return !Common.Contains(name) && fns.Select(x => x.Owner + "|" + (x.Owner == "" ? x.File : "")).Distinct().Count() == 1 ? Best(fns, false) : null;
            }
        });
        // a file on its own says something only when its loose code calls a function
        g.Out = Enumerable.Range(0, g.Fns.Count).Select(_ => new List<(int, bool)>()).ToArray(); g.In = Enumerable.Range(0, g.Fns.Count).Select(_ => new List<(int, bool)>()).ToArray();
        foreach (var (e, sure) in edges.OrderBy(x => x.Key)) { g.Out[e.Item1].Add((e.Item2, sure)); g.In[e.Item2].Add((e.Item1, sure)); }
        return g;
    }

    private static readonly ConcurrentDictionary<string, (long Mark, CodeGraph G)> Kept = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Reads the project again only when a file changed.</summary>
    public static CodeGraph Of(string root)
    {
        root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)); var files = ProjectScanner.SourceFiles(root); long mark = files.Count; foreach (var f in files) try { var i = new FileInfo(f); mark = mark * 31 + i.LastWriteTimeUtc.Ticks + i.Length; } catch (IOException) { }
        if (Kept.TryGetValue(root, out var k) && k.Mark == mark) return k.G; var g = Read(root, files); if (Kept.Count > 3) Kept.Clear(); Kept[root] = (mark, g); return g;
    }

    // ---- answers ----

    /// <summary>Everything that reaches this function, with the number of steps.</summary>
    public Dictionary<int, int> Reach(int id, int depth = 6) { var d = new Dictionary<int, int> { [id] = 0 }; var q = new Queue<int>(); q.Enqueue(id); while (q.Count > 0) { var x = q.Dequeue(); if (d[x] >= depth) continue; foreach (var (f, _) in In[x]) if (d.TryAdd(f, d[x] + 1)) q.Enqueue(f); } d.Remove(id); return d; }
    public string Impact(int id) { var r = Reach(id); return r.Count == 0 ? "Nothing else in this project was found to use it." : $"A change here can reach {r.Count} {(r.Count == 1 ? "function" : "functions")} in {r.Keys.Select(x => Fns[x].File).Distinct().Count()} {(r.Keys.Select(x => Fns[x].File).Distinct().Count() == 1 ? "file" : "files")}."; }
    public List<Fn> Search(string q, int max = 40) { q = q.Trim(); return q == "" ? new() : Fns.Where(x => x.Kind != "file" && x.Full.Contains(q, StringComparison.OrdinalIgnoreCase)).OrderBy(x => x.Name.Equals(q, StringComparison.OrdinalIgnoreCase) || x.Full.Equals(q, StringComparison.OrdinalIgnoreCase) ? 0 : x.Name.StartsWith(q, StringComparison.OrdinalIgnoreCase) ? 1 : 2).ThenByDescending(x => In[x.Id].Count).Take(max).ToList(); }

    /// <summary>Short text for an AI: where a function is, who calls it, what it calls and what a change can reach.</summary>
    public string Trace(string name, int depth = 2, int max = 60, bool includeCode = false)
    {
        var hits = Search(name, 200).Where(x => x.Name.Equals(name.Trim(), StringComparison.OrdinalIgnoreCase) || x.Full.Equals(name.Trim(), StringComparison.OrdinalIgnoreCase)).ToList(); if (hits.Count == 0) { var near = Search(name, 6); return $"No function '{name}' was found." + (near.Count > 0 ? " Close: " + string.Join(", ", near.Select(x => x.Full)) : ""); }
        return (hits.Count > 3 ? $"{hits.Count} have this name, the 3 most used are shown.\n" : "") + string.Join("\n", hits.Take(3).Select(x => Trace(x.Id, depth, max, includeCode))) + "\nRead from the text of the code, not compiled. Calls made by name at run time are not seen.";
    }
    public string Trace(int id, int depth = 2, int max = 60, bool includeCode = false)
    {
        var sb = new StringBuilder(); depth = Math.Clamp(depth, 1, 5); var f = Fns[id]; int left = max;
        string hub = In[id].Count >= 5 ? $" [God Node: {In[id].Count} callers]" : "";
        sb.AppendLine($"{f.Full} [{f.Kind}] {f.File}:{f.Line}{hub}").AppendLine("  " + f.Sig).AppendLine("  " + Impact(id));
        sb.AppendLine($"  Called by ({In[id].Count}):"); Tree(id, 1, In, new() { id }); left = max; sb.AppendLine($"  Calls ({Out[id].Count}):"); Tree(id, 1, Out, new() { id });
        if (includeCode)
        {
            var pick = new[] { id }.Concat(In[id].Take(2).Select(x => x.From)).Concat(Out[id].Take(2).Select(x => x.To)).Distinct().ToList();
            int budget = 110;
            foreach (var fid in pick)
            {
                if (budget <= 0) break;
                var fn = Fns[fid]; var full = Path.Combine(Root, fn.File);
                if (!File.Exists(full) || CodeMap.Secret(full)) continue;
                try
                {
                    int take = Math.Min(budget, fid == id ? 45 : 22);
                    var slice = File.ReadLines(full).Skip(Math.Max(0, fn.Line - 1)).Take(take).Select((ln, idx) => $"{fn.Line + idx}: {ln}").ToList();
                    sb.AppendLine($"\n--- {fn.File}:{fn.Line}-{fn.Line + slice.Count - 1} ({fn.Full}) ---").AppendLine(string.Join("\n", slice));
                    budget -= slice.Count;
                }
                catch { }
            }
        }
        return sb.ToString().TrimEnd();
        void Tree(int at, int d, List<(int, bool)>[] side, HashSet<int> seen) { foreach (var (x, sure) in side[at]) { if (left-- <= 0) { if (left == -1) sb.AppendLine("    … more"); return; } var n = Fns[x]; sb.AppendLine($"{new string(' ', 2 + d * 2)}{n.Full} {n.File}:{n.Line}{(sure ? "" : " (likely)")}"); if (d < depth && seen.Add(x)) Tree(x, d + 1, side, seen); } }
    }

    // ---- a whole feature ----

    public sealed record Part(Fn F, double Score, bool Core, string Why, int Lines, int Copies, string Spots = "");
    private static readonly HashSet<string> Filler = new("the a an and or of in on to for with from by is are be it this that my our your how what where which when do does can i we you change changes update updates fix add new make edit modify improve feature features function functions code file files app project part all related work works working please want need use using".Split(' '), StringComparer.Ordinal);
    private static readonly string[][] Alike = { new[] { "login", "signin", "logon", "auth" }, new[] { "logout", "signout" }, new[] { "signup", "register", "registration" }, new[] { "delete", "remove", "erase" }, new[] { "payment", "pay", "checkout", "billing" }, new[] { "notification", "notify", "push" }, new[] { "settings", "preferences", "prefs" }, new[] { "picture", "image", "photo" }, new[] { "language", "locale", "translate", "translation" } };
    private static readonly Regex Piece = new(@"[A-Z]+(?![a-z])|[A-Z]?[a-z]+|\p{Lo}[\p{Lo}\p{M}]*|\d+", Rx);
    private static string Stem(string w) { w = w.ToLowerInvariant(); foreach (var e in new[] { "ing", "ions", "ion", "ers", "er", "ed", "es", "s" }) if (w.Length - e.Length >= 4 && w.EndsWith(e, StringComparison.Ordinal)) return w[..^e.Length]; return w.Length > 4 && w[^1] == 'e' ? w[..^1] : w; }
    /// <summary>The words of a name. Two neighbours also count as one word, so signIn is found with signin.</summary>
    private static HashSet<string> Split(string s) { var l = Piece.Matches(s).Select(m => m.Value).ToList(); var h = l.Select(Stem).ToHashSet(StringComparer.Ordinal); for (int i = 1; i < l.Count; i++) h.Add(Stem(l[i - 1] + l[i])); return h; }
    private static bool Test(string f) => Regex.IsMatch(f, @"(^|/)(tests?|specs?|__tests__|androidTest)/|[._-](test|spec)s?\.|(^|/)test_|Tests?\.\w+$"); private static readonly Regex Older = new(@"backup|(^|[/_-])(old|copy|archive|snapshot|extracted|bak)([/_. -]|$)|\d{4}-?\d{2}-?\d{2}", Rx | RegexOptions.IgnoreCase);

    /// <summary>All functions that belong to a feature, described in a few words: the ones that name it, and the ones directly connected to them.</summary>
    public List<Part> Feature(string about, int max = 40)
    {
        var words = Piece.Matches(about).Select(m => m.Value.ToLowerInvariant()).Where(w => w.Length > 1 && !Filler.Contains(w)).Distinct().Take(8).ToList(); if (words.Count == 0) return new();
        var terms = words.Select(w => Alike.FirstOrDefault(a => a.Contains(w)) is { } a ? a.Select(Stem).ToHashSet() : new HashSet<string> { Stem(w) }).ToList(); var score = new double[Fns.Count]; var lines = new int[Fns.Count]; var hits = new int[Fns.Count]; var named = new bool[Fns.Count]; var spots = new ConcurrentDictionary<int, string>();
        var body = new int[Fns.Count, terms.Count]; var name = new bool[Fns.Count, terms.Count]; var place = new bool[Fns.Count, terms.Count];
        Parallel.ForEach(Fns.GroupBy(x => x.File), new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount / 2) }, g =>
        {
            string t; try { t = File.ReadAllText(Path.Combine(Root, g.Key)); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return; } var at = Split(g.Key); var found = Piece.Matches(t).Select(m => (m.Index, m.Length)).ToArray(); var where = terms.Select(_ => new List<int>()).ToArray();
            for (int i = 0; i < found.Length; i++) { var one = Stem(t.Substring(found[i].Index, found[i].Length)); var two = i > 0 && found[i].Index - (found[i - 1].Index + found[i - 1].Length) <= 1 ? Stem(t.Substring(found[i - 1].Index, found[i - 1].Length) + t.Substring(found[i].Index, found[i].Length)) : null; for (int k = 0; k < terms.Count; k++) if (terms[k].Contains(one) || two != null && terms[k].Contains(two)) where[k].Add(found[i].Index); }
            foreach (var f in g) { int a = Math.Min(f.From, t.Length), b = Math.Min(Math.Max(f.To, f.From), t.Length); lines[f.Id] = t.AsSpan(a, b - a).Count('\n') + 1; var own = Split(f.Name); var cls = Split(f.Owner); for (int k = 0; k < terms.Count; k++) { name[f.Id, k] = own.Overlaps(terms[k]); place[f.Id, k] = cls.Overlaps(terms[k]) || at.Overlaps(terms[k]); if (f.Kind == "function") body[f.Id, k] = where[k].Count(p => p >= a && p < b); }
                // of a very long function only the places that speak about the feature
                if (lines[f.Id] > 120 && f.Kind != "file") { int LineAt(int p) => t.AsSpan(a, p - a).Count('\n') + f.Line; var on = where.SelectMany(x => x).Where(p => p >= a && p < b).Take(400).Select(LineAt).Distinct().Order().ToList(); var part = new List<(int A, int B)>(); foreach (var x in on) if (part.Count > 0 && x - part[^1].B <= 14) part[^1] = (part[^1].A, x + 3); else part.Add((Math.Max(f.Line, x - 3), x + 3)); if (part.Count > 0) spots[f.Id] = string.Join(", ", part.OrderByDescending(x => x.B - x.A).Take(6).OrderBy(x => x.A).Select(x => $"{x.A}-{Math.Min(x.B, f.Line + lines[f.Id] - 1)}")); } }
        });
        // a word that is everywhere in this project says little
        var weight = Enumerable.Range(0, terms.Count).Select(k => { int n = Fns.Count(f => name[f.Id, k] || place[f.Id, k] || body[f.Id, k] > 0); return n == 0 ? 0 : 1 + Math.Log((double)Fns.Count / n); }).ToArray(); double full = weight.Sum(); if (full == 0) return new();
        foreach (var f in Fns) { double sum = 0; for (int k = 0; k < terms.Count; k++) { double s = (name[f.Id, k] ? 6 : 0) + (place[f.Id, k] ? 3 : 0) + Math.Min(3, body[f.Id, k] * 0.75); if (s > 0) hits[f.Id]++; if (name[f.Id, k]) named[f.Id] = true; sum += s * weight[k]; } if (f.Kind == "file") sum *= 0.4; if (Test(f.File)) sum *= 0.55; if (Older.IsMatch(f.File)) sum *= 0.5; score[f.Id] = sum * hits[f.Id] / terms.Count; }
        // copies of the same function in backup folders are shown once
        var copies = Fns.Where(x => score[x.Id] > 0).GroupBy(x => x.Full + "|" + Path.GetFileName(x.File) + "|" + x.Args).ToDictionary(x => x.Key, x => x.OrderByDescending(y => score[y.Id]).ThenBy(y => y.File.Length).ToList()); string Key(Fn f) => f.Full + "|" + Path.GetFileName(f.File) + "|" + f.Args; bool First(Fn f) => !copies.TryGetValue(Key(f), out var c) || c[0] == f; int More(Fn f) => copies.TryGetValue(Key(f), out var c) ? c.Count - 1 : 0;
        var top = Fns.Where(x => score[x.Id] > 0 && First(x)).OrderByDescending(x => score[x.Id]).ToList(); if (top.Count == 0) return new(); double floor = score[top[0].Id] * 0.3; var core = top.Where(x => score[x.Id] >= floor).Take(Math.Max(6, max * 2 / 3)).ToList(); var r = core.Select(f => new Part(f, score[f.Id], true, named[f.Id] ? "name" : place[f.Id, 0] ? "place" : "text", lines[f.Id], More(f), spots.GetValueOrDefault(f.Id, ""))).ToDictionary(x => x.F.Id);
        // one step further: who starts it and what it needs, without helpers that everything uses
        var near = new Dictionary<int, (double S, string Why)>(); foreach (var f in core) { foreach (var (x, sure) in In[f.Id]) Near(x, f, sure, "calls "); foreach (var (x, sure) in Out[f.Id]) if (In[x].Count <= 12) Near(x, f, sure, "used by "); }
        void Near(int x, Fn f, bool sure, string how) { if (r.ContainsKey(x) || !First(Fns[x]) || Fns[x].Kind == "file" && Test(Fns[x].File)) return; double s = score[f.Id] / (4 + Math.Max(In[f.Id].Count, Out[f.Id].Count) / 4.0) + score[x]; if (!sure) { s *= 0.6; how = "likely " + how; } near[x] = near.TryGetValue(x, out var o) ? (o.S + s, o.Why) : (s, how + f.Name); }
        foreach (var (x, n) in near.OrderByDescending(x => x.Value.S).Take(max - r.Count)) r[x] = new(Fns[x], n.S, false, n.Why, lines[x], More(Fns[x]), spots.GetValueOrDefault(x, "")); return r.Values.OrderByDescending(x => x.Core).ThenByDescending(x => x.Score).ToList();
    }

    /// <summary>The same as short text for an AI: files, lines and reasons, so it opens only these parts.</summary>
    public string FeatureText(string about, int max = 40, bool includeCode = false)
    {
        var l = Feature(about, max); if (l.Count == 0) return $"Nothing in this project mentions '{about.Trim()}'. Try the words that the code uses, in English, for example the name of a screen or a button."; var sb = new StringBuilder(); long bytes = l.Select(x => x.F.File).Distinct().Sum(f => { try { return new FileInfo(Path.Combine(Root, f)).Length; } catch (IOException) { return 0; } });
        sb.AppendLine($"'{about.Trim()}': {l.Count} parts in {l.Select(x => x.F.File).Distinct().Count()} files. Whole files: about {bytes / 4:N0} tokens. These functions: {Shown(l):N0} lines. Read only the lines you need. Folder: {Root}"); Block("Belongs to it", l.Where(x => x.Core && !Test(x.F.File))); Block("Connected to it", l.Where(x => !x.Core && !Test(x.F.File))); Block("Tests", l.Where(x => Test(x.F.File)));
        var wide = l.Where(x => x.Core && In[x.F.Id].Count > 0).Select(x => (x.F, N: Reach(x.F.Id).Count)).OrderByDescending(x => x.N).Take(3).Where(x => x.N > 15).ToList(); if (wide.Count > 0) sb.AppendLine("Careful, used widely: " + string.Join(", ", wide.Select(x => $"{x.F.Full} (reaches {x.N})")));
        if (includeCode)
        {
            int left = 220;
            sb.AppendLine("\nCode slices (module-balanced core & connected functions):");
            static string Mod(string f) { var n = f.Replace('\\', '/'); int k = n.IndexOf('/'); return k > 0 ? n[..k] : "(root)"; }
            var candidates = l.Where(p => !Test(p.F.File) && p.F.Kind != "file" && !p.F.IsType).ToList();
            var sliceTargets = new List<Part>();
            // Round-robin across top-level folders/modules so cross-platform (e.g. laptop + android) repos get full coverage in 1 call
            var buckets = candidates.GroupBy(p => Mod(p.F.File), StringComparer.OrdinalIgnoreCase).Select(g => new Queue<Part>(g.Take(4))).ToList();
            while (sliceTargets.Count < 10 && buckets.Any(q => q.Count > 0))
                foreach (var q in buckets)
                    if (q.Count > 0 && sliceTargets.Count < 10) sliceTargets.Add(q.Dequeue());
            foreach (var x in sliceTargets)
            {
                if (left <= 0) break;
                var full = Path.Combine(Root, x.F.File);
                if (!File.Exists(full) || CodeMap.Secret(full)) continue;
                try
                {
                    int from = Math.Max(1, x.F.Line), take = Math.Min(left, Math.Clamp(x.Lines, 4, 42));
                    var lines = File.ReadLines(full).Skip(from - 1).Take(take).Select((ln, idx) => $"{from + idx}: {ln}");
                    sb.AppendLine($"--- {x.F.File}:{from}-{from + take - 1} ({x.F.Full}) ---");
                    sb.AppendLine(string.Join("\n", lines));
                    left -= take;
                }
                catch { }
            }
        }
        return sb.Append("Found by names, words and calls in the code. A part that uses other words can be missing: check with search_code or trace_calls before a large change.").ToString();
        static int Shown(List<Part> p) => p.Where(x => x.F.Kind != "file" && !x.F.IsType).Sum(x => x.Spots == "" ? x.Lines : x.Spots.Split(", ").Sum(r => { var e = r.Split('-'); return int.Parse(e[1]) - int.Parse(e[0]) + 1; }));
        void Block(string head, IEnumerable<Part> p) { var g = p.GroupBy(x => x.F.File).ToList(); if (g.Count == 0) return; sb.AppendLine(head + ":"); foreach (var f in g) { sb.AppendLine("  " + f.Key); foreach (var x in f.OrderBy(x => x.F.Line)) sb.AppendLine($"    {x.F.Line}{(x.Lines > 1 && x.F.Kind != "file" ? "-" + (x.F.Line + x.Lines - 1) : "")} {(x.F.Kind == "file" ? "code outside of functions" : x.F.IsType ? x.F.Kind + " " + x.F.Name : x.F.Full)}{(x.Core ? "" : " (" + x.Why + ")")}{(x.Copies > 0 ? $" [+{x.Copies} {(x.Copies == 1 ? "copy" : "copies")} elsewhere]" : "")}{(x.Spots == "" || x.F.IsType ? "" : ": long, read " + x.Spots)}");
                // the other functions of a file that is mostly about this
                if (f.Count(x => x.Core && x.F.Kind == "function") >= 3) { var rest = Fns.Where(x => x.File == f.Key && x.Kind == "function" && !l.Any(y => y.F == x)).ToList(); if (rest.Count > 0) sb.AppendLine("    also here: " + string.Join(", ", rest.Take(60).Select(x => $"{x.Name} {x.Line}")) + (rest.Count > 60 ? " …" : "")); } } }
    }
}
