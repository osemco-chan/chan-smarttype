// 교정 엔진 자동 시험. 실제 Windows 입력기 대신 "가상 화면"에 타이핑하고 결과 문장을 비교한다.
using System; using System.Collections.Generic; using System.Diagnostics; using System.IO; using System.Linq; using System.Text;
using System.Threading.Tasks;
using ChanSmartType.Engine;

/// Windows 한국어 입력기를 흉내 낸 화면: 조합 중 글자, 확정, 자모 단위 지우기까지 재현
class Screen
{
    public StringBuilder Text = new StringBuilder(); public string Comp = ""; public bool Han;
    void Commit() { Text.Append(Hangul.Compose(Comp, true).Text); Comp = ""; }
    public void Toggle() { Commit(); Han = !Han; }
    public void Back() { if (Comp != "") Comp = Comp.Substring(0, Comp.Length - 1); else if (Text.Length > 0) Text.Length--; }
    public void Letter(Key k)
    {
        if (k.Letter == ' ') { Char(' '); return; }
        if (!Han) { Text.Append(k.EnChar); return; }
        string next = Comp + (k.Shift ? (char)(k.Letter - 32) : k.Letter);
        string r = Hangul.Compose(next, true).Text;
        if (r.Length > 1) { Text.Append(r, 0, r.Length - 1); // 앞 글자는 확정, 마지막 글자만 조합 상태로 남긴다
            for (int i = 1; i <= next.Length; i++) if (Hangul.Compose(next.Substring(i), true).Text == r.Substring(r.Length - 1)) { next = next.Substring(i); break; } }
        Comp = next;
    }
    public void Char(char c) { Commit(); Text.Append(c); }
    public string All { get { return Text + Hangul.Compose(Comp, true).Text; } }
}
class Sim
{
    public Screen S = new Screen(); public Corrector C; public int Early = -1, Pos; public int Fixes;
    char lastB;
    public Sim(Classifier c, Rules r, bool han) { C = new Corrector(c, r) { Hangul = han }; S.Han = han; }
    void Run(List<Op> ops, char b)
    {
        Fixes++;
        foreach (var o in ops) switch (o.Kind)
            { case OpKind.Toggle: S.Toggle(); break; case OpKind.Back: S.Back(); break; case OpKind.Type: S.Letter(o.Key); break; default: S.Char(b); break; }
    }
    public void Key(char ch, bool caps = false, bool physShift = false)
    {
        if (ch >= 'a' && ch <= 'z' || ch >= 'A' && ch <= 'Z')
        {
            bool shift = ch < 'a'; if (physShift) shift = true;
            var k = new Key { Letter = char.ToLower(ch), Shift = shift, Caps = caps };
            var ops = C.Letter(k.Letter, k.Shift, k.Caps); Pos++;
            if (ops == null) S.Letter(k); else { if (Early < 0) Early = Pos; Run(ops, ' '); }
        }
        else { var ops = C.Boundary(ch); if (ops == null) S.Char(ch); else Run(ops, ch); lastB = ch; Pos = 0; Early = -1; }
        if (S.Han != C.Hangul) throw new Exception("모드 불일치");
    }
    public void Back() { C.Backspace(); S.Back(); }
    public void Toggle() { C.UserToggle(); S.Toggle(); }
    public void Undo() { var o = C.Undo(); if (o != null) Run(o, C.UndoSeparator); }
    public void Type(string keys, bool caps = false, bool ps = false) { foreach (char c in keys) Key(c, caps, ps); }
}
static class P
{
    static Classifier cls; static Rules rules = new Rules();
    static int Main(string[] a)
    {
        string root = a[0], data = a[1];
        var sw = Stopwatch.StartNew(); cls = Classifier.Load(root + "/src/hanyoung.model"); Console.WriteLine($"모델 읽기 {sw.ElapsedMilliseconds}ms");
        foreach (var p in "ATS CTTS ACB MCCB MCB ELB PLC HMI UPS SCADA BMS AVR AC DC RMS PCB LCD LED CPU USB LAN IP RS485 MODBUS".Split(' ')) { rules.Protected[p.ToLower()] = p; }
        if (a.Length > 2 && a[2] == "cases") return Cases();
        if (a.Length > 2 && a[2] == "fuzz") return Fuzz();
        if (a.Length > 2 && a[2] == "baseline") { Baseline(a[3], data); return 0; }
        if (a.Length > 2 && a[2] == "try") { foreach (var t in a.Skip(3)) foreach (bool h in new[] { false, true }) { var s = new Sim(cls, rules, h); s.Type(t); Console.WriteLine($"{(h ? "한" : "A")} {t} → {s.S.All}"); } return 0; }
        int bad = Cases();
        var ko = Sent(data + "/ko_kaist.conllu").Concat(Sent(data + "/ko_gsd.conllu")).Select(s => s.Where(x => x.All(Hangul.IsSyllable)).ToArray()).Where(s => s.Length > 1).ToList();
        var en = Sent(data + "/en_ewt.conllu").Select(s => s.Where(x => x.All(c => c < 128 && char.IsLetter(c))).ToArray()).Where(s => s.Length > 1).ToList();
        Bench("한글을 영문 상태로", ko, false, true); Bench("한글을 영문+CapsLock", ko, false, true, true); Bench("한글을 한글 상태로", ko, true, true);
        Bench("영어를 영문 상태로", en, false, false); Bench("영어를 한글 상태로", en, true, false);
        MixBench(ko, en); 
        TypoBench(ko);
        return bad;
    }
    // 비교용: UNIM(from104/unim)의 자동 교정 규칙(영어 사전 + 완성 음절 2개 이상)을 같은 말뭉치에 재현
    static void Baseline(string dictFile, string data)
    {
        var words = new HashSet<string>(File.ReadAllLines(dictFile)); var sorted = words.ToArray(); Array.Sort(sorted, StringComparer.Ordinal);
        Func<string, bool> prefix = w => { int i = Array.BinarySearch(sorted, w, StringComparer.Ordinal); if (i < 0) i = ~i; return i < sorted.Length && sorted[i].StartsWith(w, StringComparison.Ordinal); };
        Func<string, bool> conv = w =>
        {
            for (int n = 2; n <= w.Length; n++) { string k = w.Substring(0, n), l = k.ToLowerInvariant(); if (words.Contains(l) || prefix(l)) continue; var t = Hangul.Compose(k).Text; if (t.Count(Hangul.IsSyllable) >= 2 && t.Take(t.Length - 1).All(Hangul.IsSyllable)) return true; }
            var f = Hangul.Compose(w).Text; return !words.Contains(w.ToLowerInvariant()) && f.Length >= 2 && f.All(Hangul.IsSyllable);
        };
        var ko = Sent(data + "/ko_kaist.conllu").Concat(Sent(data + "/ko_gsd.conllu")).SelectMany(x => x).Where(x => x.All(Hangul.IsSyllable)).ToList(); var en = Sent(data + "/en_ewt.conllu").SelectMany(x => x).Where(x => x.All(c => c < 128 && char.IsLetter(c))).ToList();
        Console.WriteLine($"사전 규칙 방식: 한글을 영문 상태로 {ko.Count}단어 중 교정 {100.0 * ko.Count(w => conv(Hangul.ToKeys(w))) / ko.Count:F2}%, 영어 {en.Count}단어 중 잘못 교정 {100.0 * en.Count(conv) / en.Count:F2}%");
        Console.WriteLine(string.Join(" ", ko.Where(w => !conv(Hangul.ToKeys(w))).GroupBy(x => x).OrderByDescending(g => g.Count()).Take(15).Select(g => g.Key)));
    }
    static List<string[]> Sent(string f)
    {
        var l = new List<string[]>();
        foreach (var line in File.ReadLines(f)) if (line.StartsWith("# text = ")) l.Add(line.Substring(9).Split(' ', '.', ',', '?', '!', '"', '(', ')').Where(x => x != "").ToArray());
        return l;
    }
    static void Bench(string name, List<string[]> sents, bool han, bool isKo, bool caps = false)
    {
        int n = 0, ok = 0, early = 0, earlyWrong = 0; long keysAt = 0; var miss = new System.Collections.Concurrent.ConcurrentDictionary<string, int>(); object L = new object(); var sw = Stopwatch.StartNew(); long nk = 0;
        Parallel.ForEach(sents, s =>
        {
            foreach (var wd in new[] { 0 })
            {
                var sim = new Sim(cls, rules, han);
                var outp = new List<string>(); string want = string.Join(" ", s) + " ";
                foreach (var word in s)
                {
                    // 매 단어를 "잘못된 상태"에서 시작시킨다 (가장 불리한 조건)
                    if (sim.C.Hangul != han) { sim.C.Hangul = han; sim.S.Toggle(); }
                    string keys = isKo ? Hangul.ToKeys(word) : word; int f0 = sim.Fixes; int e = -1;
                    foreach (char ch in keys) { sim.Key(ch, caps); if (sim.Early > 0) e = sim.Early; }
                    lock (L) { nk += keys.Length; if (e > 0) { early++; keysAt += e; if (han == isKo) earlyWrong++; } }
                    sim.Key(' ');
                }
                var got = sim.S.All.Split(' ');
                for (int i = 0; i < s.Length; i++) lock (L) { n++; if (got[i] == s[i]) ok++; else miss.AddOrUpdate(s[i] + "→" + got[i], 1, (k, v) => v + 1); }
            }
        });
        Console.WriteLine($"{name}: 단어 {n}, 정확 {100.0 * ok / n:F2}%, 도중교정 {100.0 * early / n:F1}% (평균 {(early > 0 ? (double)keysAt / early : 0):F1}키째), 도중오교정 {100.0 * earlyWrong / n:F2}%, {sw.ElapsedMilliseconds * 4000.0 / nk:F0}us/키");
        Console.WriteLine("   " + string.Join(" ", miss.OrderByDescending(x => x.Value).Take(45).Select(x => x.Key + (x.Value > 1 ? "x" + x.Value : ""))));
    }
    // 한영 혼용: 영어 단어는 영문으로 바르게 치고, 이어서 한글 단어를 영문 상태로 잘못 친다. 앞의 영어가 망가지지 않아야 한다.
    static void MixBench(List<string[]> ko, List<string[]> en)
    {
        var r = new Random(3); int n = 0, bad = 0; var ex = new List<string>();
        foreach (var e in en.Take(1500)) foreach (bool h in new[] { false, true })
        {
            var s = new Sim(cls, rules, h); var k = ko[r.Next(ko.Count)]; string a = e[r.Next(e.Length)], b = k[r.Next(k.Length)]; if (a.Length < 2) continue;
            if (h) { string t = a; a = b; b = t; s.Type(Hangul.ToKeys(a) + " " + b + " "); } else s.Type(a + " " + Hangul.ToKeys(b) + " ");
            n++; string got = s.S.All.Split(' ')[0]; if (got != a) { bad++; ex.Add($"{a} {b}→{s.S.All}"); }
        }
        Console.WriteLine($"혼용 문장에서 바르게 친 앞 단어 {n}개 중 망가짐 {bad} ({100.0 * bad / n:F2}%)  " + string.Join(" | ", ex.Take(20)));
    }
    static void TypoBench(List<string[]> sents)
    {
        var rnd = new Random(1); int n = 0, right = 0, wrong = 0, tn = 0, tf = 0; var fx = new TypoFixer(cls); var ex = new List<string>(); var ex2 = new List<string>();
        foreach (var w in sents.SelectMany(s => s).Distinct().Where(w => w.Length > 1).OrderBy(x => rnd.Next()).Take(6000))
        {
            string k = Hangul.ToKeys(w); if (k.Length < 5) continue;
            tn++; var c = fx.Suggest(k); if (c != null) { tf++; ex.Add(w + "→" + Hangul.Compose(c).Text); }
            int i = rnd.Next(k.Length); var near = "qwertyuiopasdfghjklzxcvbnm".Where(x => x != char.ToLower(k[i]) && TypoFixer.Distance(x, k[i]) < 1.3).ToArray();
            string t = rnd.Next(4) == 0 ? k.Insert(i, k[i].ToString()) : k.Substring(0, i) + near[rnd.Next(near.Length)] + k.Substring(i + 1);
            n++; c = fx.Suggest(t); if (c == k) right++; else if (c != null && c != t) { wrong++; ex2.Add(w + ":" + Hangul.Compose(t).Text + "→" + Hangul.Compose(c).Text); }
        }
        Console.WriteLine($"오타: 바른 단어 {tn}개 중 잘못 고침 {tf} ({100.0 * tf / tn:F2}%) / 오타 {n}개 중 바르게 {100.0 * right / n:F1}%, 엉뚱하게 {100.0 * wrong / n:F2}%");
        Console.WriteLine("   " + string.Join(" ", ex.Take(25))); Console.WriteLine("   " + string.Join(" ", ex2.Take(15)));
    }
    static int Cases()
    {
        int bad = 0;
        foreach (var line in File.ReadAllLines(AppContext.BaseDirectory + "/../../../cases.txt"))
        {
            if (line.Trim() == "" || line[0] == '#') continue;
            var f = line.Split('\t'); // 상태(A/C/S/한) \t 키 \t 기대
            var s = new Sim(cls, rules, f[0] == "한"); s.Type(f[1].Replace("⏎", "\n"), f[0] == "C", f[0] == "S");
            string got = s.S.All.Replace("\n", "⏎"); if (got != f[2]) { bad++; Console.WriteLine($"실패 [{f[0]}] {f[1]} → {got} (기대 {f[2]})"); }
        }
        Console.WriteLine($"요구사항 사례 실패 {bad}건"); return bad;
    }
    static int Fuzz()
    {
        int fail = 0; long steps = 0;
        Parallel.For(0, 4000, seed =>
        {
            var r = new Random(seed); var s = new Sim(cls, rules, r.Next(2) == 0); var log = new StringBuilder(s.S.Han ? "한:" : "A:");
            string[] pool = { "dkssud", "gksrmf", "hello", "ATS", "wjsdkq", "slackdptj", "rkrk", "the", "ghltk", "rtrt", "qtrk", "sms", "rkatk", "Rkcl", "dhksfy", "gksrmff", "ghlwk" };
            for (int i = 0; i < 60; i++)
            {
                int x = r.Next(100);
                if (x < 45) { var w = pool[r.Next(pool.Length)]; log.Append(w); s.Type(w); }
                else if (x < 55) { char c = "qwertyuiopasdfghjklzxcvbnmQWERTOP"[r.Next(33)]; log.Append(c); s.Key(c); }
                else if (x < 72) { log.Append("_"); s.Key(' '); }
                else if (x < 88) { log.Append("←"); s.Back(); }
                else if (x < 92) { log.Append("⇄"); s.Toggle(); }
                else if (x < 96) { log.Append("↶"); s.Undo(); }
                else { char c = ".3@-("[r.Next(5)]; log.Append(c); s.Key(c); }
                System.Threading.Interlocked.Increment(ref steps);
                if (!s.S.All.EndsWith(s.C.CurrentText)) { if (System.Threading.Interlocked.Increment(ref fail) < 8) Console.WriteLine($"불일치 {log} 화면[{s.S.All}] 기록[{s.C.CurrentText}]"); return; }
            }
        });
        Console.WriteLine($"무작위 입력 {steps}회, 화면-기록 불일치 {fail}건"); return fail;
    }
}
