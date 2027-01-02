"""Who calls whom, with made-up code in several languages. Run: python tests/graph.py <Pebbles.exe>"""
import json, os, subprocess, sys, tempfile
from pathlib import Path
sys.stdout.reconfigure(encoding='utf-8'); EXE = str(Path(sys.argv[1]).resolve()); ok = bad = 0
F = {
'cs/Shop.cs': '''namespace X;
public partial class Shop
{
    private readonly Store _store = new();
    // Hidden() in a comment is no call
    public int Buy(string n) { var t = "Hidden()"; Log($"bought {Price(n):N0} {{Hidden()}}"); return _store.Save(n) + Price(n); }
    private int Price(string n) => n.Length > 3 ? Tax(n) : 0; private static int Tax(string n) => 2;
    void Hidden() { }
    void Wire() { Click += OnClick; list.Add(1); other.Save(2); if (Price("a") > 1) { } }
    void OnClick(object s, int e) { }
    static void Log(string s) { }
    public Shop(int a) { Wire(); }
}
public class Store { public int Save(string n) { return new Other().Work(); } public void Add(int x) { } }
class Other { public int Work() => 1; }
class Maker { Shop Make() => new Shop(3); int R() => (int)Math.Round(2.5) + new Store().Save("a"); object V() => new Vector(1, 2); }
class Sums { int Round(int a) => a; int Vector(int a, int b) => a; }''',
'cs/Main.xaml': '<Window x:Class="X.Shop"><Button Click="OnClick"/></Window>',
'py/util.py': 'def helper(a):\n    """calls ghost()"""\n    return a\n\ndef ghost():\n    pass\n',
'py/app.py': 'import util\nfrom util import helper\n\nclass Car:\n    def __init__(self):\n        self.start()\n\n    def start(self):\n        # ghost()\n        return util.helper(1)\n\ndef run():\n    c = Car()\n    c.start()\n    print(f"{helper(2)} ghost()")\n\nrun()\n',
'web/api.js': 'export async function load(id) { return parse(`x ${fmt(id)} no()`); }\nfunction parse(t) { return t.replace(/no\\(/g, ""); }\nconst fmt = (x) => x + 1;\nfunction no() {}\n',
'web/App.tsx': 'import { load } from "./api";\nexport const App = () => {\n  const go = async () => { await load(1); };\n  return <div><Card onPick={go} /></div>;\n};\nfunction Card({ onPick }: { onPick: () => void }) { return <b onClick={onPick}>text</b>; }\nclass Box {\n  open(a: number): void { this.shut(); }\n  shut() { }\n}\n',
'android/Main.kt': 'class MainActivity : Base() {\n    private val repo = Repo()\n    override fun onCreate(b: Bundle?) {\n        super.onCreate(b)\n        repo.fetch("x")\n        show(title("a"))\n    }\n    private fun title(s: String) = "T ${mark(s)}"\n    private fun mark(s: String): String {\n        return s\n    }\n}\nclass Repo {\n    fun fetch(q: String) { helper(q) }\n}\nfun helper(q: String) {}\nfun show(s: String) {}\n',
'java/A.java': 'class A {\n  private B b = new B();\n  void one() { b.two(); three(); }\n  private void three() throws Exception { }\n}\nclass B { void two() { } }\n',
'go/m.go': 'package main\ntype S struct{}\nfunc (s *S) Do() { step() }\nfunc step() {}\nfunc main() { x := S{}; x.Do() }\n',
'rs/m.rs': 'struct P;\nimpl P { fn new() -> P { P } fn go(&self) { aid(); } }\nfn aid() {}\nfn main() { let p = P::new(); }\n',
'ps/a.ps1': 'function Get-Thing { return 1 }\nfunction Use-Thing { $x = Get-Thing; "Get-Other" }\nfunction Get-Other { }\n'}
def check(n, g, i=''):
    global ok, bad; ok += bool(g); bad += not g; print(('PASS ' if g else 'FAIL ') + n + ('' if g else f'   -> {str(i)[:1500]}'), flush=True)
with tempfile.TemporaryDirectory(ignore_cleanup_errors=True) as td:
    root = Path(td) / 'code'; env = {**os.environ, 'PEBBLES_HOME': str(Path(td) / 'home'), 'PEBBLES_DATA': str(Path(td) / 'data')}
    for f, t in F.items(): p = root / f; p.parent.mkdir(parents=True, exist_ok=True); p.write_text(t, encoding='utf-8')
    def run(*a, inp=None): r = subprocess.run([EXE, *map(str, a)], env=env, input=inp, capture_output=True, timeout=60); return r.stdout.decode('utf-8')
    for d, want in {'cs': 'Shop.Buy>Shop.Price Shop.Buy>Shop.Log Shop.Buy>Store.Save Shop.Price>Shop.Tax Shop.Wire>Shop.OnClick Shop.Wire>Shop.Price Shop.Shop>Shop.Wire Store.Save>Other.Work Maker.Make>Shop Maker.R>Store Maker.R>Store.Save Shop>Shop.OnClick Store.Save>Other',
                    'py': 'Car.__init__>Car.start Car.start>helper run>Car run>Car.start run>helper app.py>run', 'web': 'load>parse load>fmt App>Card App>go go>load Box.open>Box.shut', 'android': 'MainActivity.onCreate>Repo.fetch MainActivity.onCreate>show MainActivity.onCreate>MainActivity.title MainActivity.title>MainActivity.mark Repo.fetch>helper MainActivity>Repo',
                    'java': 'A.one>B.two A.one>A.three A>B', 'go': 'S.Do>step main>S.Do', 'rs': 'P.go>aid main>P.new', 'ps': 'Use-Thing>Get-Thing'}.items():
        o = run('--test-graph', root / d, 'all'); got = {l.split(' ?')[0].replace(' -> ', '>') for l in o.splitlines() if ' -> ' in l}; w = set(want.split()); check(f'{d}: all calls and no invented ones', got == w, f'missing {w - got} extra {got - w}\n{o}')
    new = "class Big { void A() { x.ToString(); foreach (var y in z) { if (Q(y)) continue; } } bool Q(int y) => y switch { > 1 when Q2() => true, _ => false }; bool Q2() => true; (int, int) Two() => (1, 2); public string Name => Q2() ? \"\" : \"\"; }"; (root / 'one').mkdir(); (root / 'one/a.cs').write_text(new); o = run('--test-graph', root / 'one', 'all'); check('C# in dense lines', all(x in o for x in ('Big.A -> Big.Q', 'Big.Q -> Big.Q2', 'Big.Two', 'Big -> Big.Q2')) and o.count('@ function') == 4, o)
    (root / 'doc').mkdir(); (root / 'doc/a.py').write_text('class A:\n    def go(self):\n        \"\"\"First line.\n\n        More text\nat the start of a line.\n        \"\"\"\n        return aid()\n\ndef aid():\n    return 1\n'); o = run('--test-graph', root / 'doc', 'all'); check('Python: a description of several lines does not end the function', 'A.go -> aid' in o and 'a.py -> aid' not in o, o)
    (root / 'pack').mkdir(); (root / 'pack/index-Ab12.js').write_text('\n'.join(f'function {a}{b}(e){{return {b}{a}(e)}}' for a in 'abcdefghij' for b in 'klmnopqr')); (root / 'pack/own.js').write_text('function own(){ return mine(); }\nfunction mine(){}'); o = run('--test-graph', root / 'pack', 'all'); check('files packed by a tool are left out', 'own -> mine' in o and 'index-Ab12' not in o, o)
    (root / 'app/screens').mkdir(parents=True); (root / 'app/screens/SignIn.kt').write_text('class SignInScreen {\n    fun submit(mail: String) { Api().openSession(mail); track(mail) }\n    fun showError() { }\n}\n'); (root / 'app/Api.kt').write_text('class Api {\n    fun openSession(mail: String) { send(mail) }\n    fun send(x: String) { }\n    fun weather() { }\n}\nfun track(x: String) { }\n'); (root / 'app/Cart.kt').write_text('class Cart {\n    fun total(): Int = 1\n}\n')
    o = run('--test-feature', root / 'app', 'change', 'the', 'login', 'feature'); check('a feature: its functions, what they need, other words for it, nothing else', all(x in o for x in ('SignInScreen.submit', 'SignInScreen.showError', 'Api.openSession', '2 SignInScreen.submit')) and 'Cart' not in o and 'weather' not in o, o); o = run('--test-feature', root / 'app', 'zebra'); check('a feature that is not there says so', "mentions 'zebra'" in o, o)
    (root / 'cs/x.csproj').write_text('<Project/>'); run('--test-codemap', root / 'cs'); run('--test-access', 'graph-test', 'technical'); call = lambda tool='trace_calls', **k: json.loads(run('--mcp', '--app', 'graph-test', inp=(json.dumps(dict(jsonrpc='2.0', id=1, method='tools/call', params=dict(name=tool, arguments=k))) + '\n').encode()))['result']['content'][0]['text']
    t = call(name='Price', project='cs'); check('an AI app gets callers, calls and reach', all(x in t for x in ('Shop.Price', 'Shop.Buy', 'Shop.Tax', 'A change here can reach', 'Shop.cs:')), t); t = call('find_feature', feature='price tax', project='cs'); check('an AI app gets a whole feature', 'Shop.Price' in t and 'Shop.cs' in t and 'Read only the lines' in t, t); sc = call('search_code', query='Tax(n)', project='cs'); check('search_code includes enclosing function name', '[Price]' in sc and 'Shop.cs:' in sc, sc); rm = call('get_repo_map', project='cs'); check('get_repo_map shows Graphify God Nodes', 'God Nodes' in rm and 'Shop.cs' in rm, rm); t = call(name='Nothere', project='cs'); check('an unknown name says so', "No function 'Nothere'" in t, t)
    (root / 'html').mkdir(); (root / 'html/index.html').write_text('<html><head><title>App</title></head><body><script>\nfunction loadBoard(){ return drawCell(); }\nconst drawCell = () => 1;\n</script></body></html>', 'utf-8'); o = run('--test-graph', root / 'html', 'all'); check('HTML inline script functions and calls work', 'loadBoard -> drawCell' in o, o)
print(f'{ok} passed, {bad} failed'); sys.exit(bad > 0)
