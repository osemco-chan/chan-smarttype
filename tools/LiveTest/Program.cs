// 실제 Windows 입력 시험기. 자기 시험 창에만 키를 보낸다. 시험 창이 앞에 있지 않으면 즉시 멈춘다.
// 사용: LiveTest.exe <사례파일> <결과파일> <키 간격ms> [textbox|rich|both]
using System; using System.Collections.Generic; using System.Drawing; using System.IO; using System.Runtime.InteropServices; using System.Text; using System.Threading; using System.Windows.Forms;
using N = ChanSmartType.Native;
static class P
{
    static Form f; static readonly int Size = Marshal.SizeOf(typeof(N.INPUT)); static StringBuilder log = new StringBuilder(); static int gap;
    [DllImport("winmm.dll")] static extern uint timeBeginPeriod(uint p);
    [DllImport("user32.dll")] static extern uint MapVirtualKey(uint c, uint t);
    [STAThread] static void Main(string[] a)
    {
        gap = int.Parse(a[2]); timeBeginPeriod(1);
        if (a.Length > 3 && (a[3] == "edge" || a[3] == "excel" || a[3].StartsWith("word"))) { try { if (a[3] == "edge") Edge(a[0]); else if (a[3].StartsWith("word")) Word(a[0], a[3] == "word-off"); else Excel(a[0]); } catch (Exception ex) { log.AppendLine("중단: " + ex.Message); } File.WriteAllText(a[1], log.ToString(), new UTF8Encoding(false)); return; }
        f = new Form { Text = "CHAN 입력 시험 (잠시 자동으로 글자가 입력됩니다)", Width = 700, Height = 360, StartPosition = FormStartPosition.CenterScreen, TopMost = true };
        var boxes = new List<TextBoxBase>(); string kind = a.Length > 3 ? a[3] : "textbox";
        if (kind != "rich") boxes.Add(new TextBox { Multiline = true, Dock = DockStyle.Top, Height = 140, AcceptsTab = true, Font = new Font("Malgun Gothic", 14) });
        if (kind != "textbox") boxes.Add(new RichTextBox { Dock = DockStyle.Top, Height = 140, Font = new Font("Malgun Gothic", 14) });
        foreach (var b in boxes) f.Controls.Add(b);
        var pw = new TextBox { UseSystemPasswordChar = true, Dock = DockStyle.Bottom }; f.Controls.Add(pw);
        f.Shown += (s, e) => { f.Activate(); N.SetForegroundWindow(f.Handle); new Thread(() => { try { Run(a[0], boxes, pw); } catch (Exception ex) { log.AppendLine("중단: " + ex.Message); } File.WriteAllText(a[1], log.ToString(), new UTF8Encoding(false)); f.BeginInvoke((Action)f.Close); }) { IsBackground = true }.Start(); };
        Application.Run(f);
    }
    // ── 다른 프로그램 시험: 따로 띄운 Edge(임시 프로필)와 Excel(새 통합문서)에만 입력한다 ──
    static bool HanOf() { uint pid, t = N.GetWindowThreadProcessId(handle, out pid); var g = new N.GUITHREADINFO(); g.cbSize = Marshal.SizeOf(g); N.GetGUIThreadInfo(t, ref g); IntPtr r; N.SendMessageTimeout(N.ImmGetDefaultIMEWnd(g.hwndFocus != IntPtr.Zero ? g.hwndFocus : handle), 0x283, (IntPtr)1, IntPtr.Zero, 2, 500, out r); return ((long)r & 1) != 0; }
    static void Mode(bool han) { if (HanOf() != han) { Tap(0x15); Thread.Sleep(150); } }
    static string Title() { var sb = new StringBuilder(500); N.GetWindowText(handle, sb, 500); return sb.ToString(); }
    static void WaitFront(Func<bool> ok) { for (int i = 0; i < 80; i++) { handle = N.GetForegroundWindow(); if (ok()) return; Thread.Sleep(150); } throw new Exception("창이 앞에 오지 않음: " + Title()); }
    static void Edge(string cases)
    {
        string dir = Path.Combine(Path.GetTempPath(), "chan_edge_test"), page = Path.Combine(Path.GetTempPath(), "chan_test.html");
        File.WriteAllText(page, "<!doctype html><meta charset=utf-8><title>CHANTEST[]</title><textarea id=t autofocus style='font-size:20px;width:90%;height:120px'></textarea><input id=p type=password><script>t.oninput=p.oninput=e=>document.title='CHANTEST['+e.target.value+']';onkeydown=e=>{if(e.key=='F8'){t.value=p.value='';document.title='CHANTEST[]';t.focus();e.preventDefault()}if(e.key=='F9'){t.value=p.value='';document.title='CHANTEST[]';p.focus();e.preventDefault()}}</script>", Encoding.UTF8);
        var pr = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("msedge.exe", "--user-data-dir=\"" + dir + "\" --no-first-run --no-default-browser-check --app=\"file:///" + page.Replace('\\', '/') + "\"") { UseShellExecute = true });
        WaitFront(() => Title().StartsWith("CHANTEST")); Thread.Sleep(2500); int ok = 0, bad = 0;
        foreach (var line in File.ReadAllLines(cases, Encoding.UTF8))
        {
            if (line.Trim() == "" || line[0] == '#') continue; var p = line.Split('\t'); if (p[0] == "C" || p[1].Contains("⏎")) continue;
            Tap(p[0] == "P" ? 0x78 : 0x77); Thread.Sleep(p[0] == "P" ? 900 : 350); Mode(p[0] == "한"); Thread.Sleep(80);
            foreach (char c in p[1]) Char(c, p[0] == "S"); Thread.Sleep(350);
            string g = ""; int late = 0; for (; late < 25; late++) { g = Title(); int i = g.LastIndexOf(']'); g = i >= 9 ? g.Substring(9, i - 9) : g; if (g.TrimEnd() == p[2].TrimEnd()) break; Thread.Sleep(100); }
            if (late > 0 && late < 25) log.AppendLine($"표시가 {late * 100}ms 늦음: {p[1]}"); if (g.TrimEnd() == p[2].TrimEnd()) ok++; else { bad++; log.AppendLine($"실패[Edge] {line.Replace("\t", " | ")} → 실제 [{g}]"); }
        }
        log.AppendLine($"Edge 결과: 성공 {ok}, 실패 {bad}"); PostMessage(handle, 0x10, IntPtr.Zero, IntPtr.Zero);
    }
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
    static void Word(string cases, bool off)
    {
        dynamic x = Activator.CreateInstance(Type.GetTypeFromProgID("Word.Application"));
        bool old = x.AutoCorrect.CorrectHangulAndAlphabet, cap = x.AutoCorrect.CorrectSentenceCaps; log.AppendLine($"Word 한/영 자동 고침 원래 설정: {old}");
        try
        {
            if (off) { x.AutoCorrect.CorrectHangulAndAlphabet = false; x.AutoCorrect.CorrectSentenceCaps = false; }   // 시험 동안만 끄고 아래 finally에서 되돌린다
            x.Visible = true; dynamic d = x.Documents.Add(); x.Activate(); N.SetForegroundWindow((IntPtr)(int)x.ActiveWindow.Hwnd); WaitFront(() => { var sb = new StringBuilder(99); N.GetClassName(handle, sb, 99); return sb.ToString() == "OpusApp"; }); Thread.Sleep(5000); int ok = 0, bad = 0;
            foreach (var line in File.ReadAllLines(cases, Encoding.UTF8))
            {
                if (line.Trim() == "" || line[0] == '#') continue; var p = line.Split('\t'); if (p[0] == "C" || p[0] == "P" || p[1].Contains("⏎")) continue;
                d.Content.Delete(); Tap(0x23); Thread.Sleep(150); Mode(p[0] == "한"); Thread.Sleep(80);
                foreach (char c in p[1]) Char(c, p[0] == "S"); Thread.Sleep(300);
                string g = ((string)d.Content.Text).TrimEnd('\r', ' '); if (g == p[2].TrimEnd()) ok++; else { bad++; log.AppendLine($"결과다름[Word] {line.Replace("\t", " | ")} → 실제 [{g}]"); }
            }
            log.AppendLine($"Word 결과: 성공 {ok}, 실패 {bad}"); d.Close(false);
        }
        finally { x.AutoCorrect.CorrectHangulAndAlphabet = old; x.AutoCorrect.CorrectSentenceCaps = cap; log.AppendLine($"되돌린 뒤 설정: {x.AutoCorrect.CorrectHangulAndAlphabet}"); x.Quit(false); }
    }
    static void Excel(string cases)
    {
        dynamic x = Activator.CreateInstance(Type.GetTypeFromProgID("Excel.Application")); 
        try
        {
            x.Visible = true; dynamic wb = x.Workbooks.Add(); dynamic sh = wb.ActiveSheet; IntPtr h = (IntPtr)(int)x.Hwnd; N.SetForegroundWindow(h); WaitFront(() => handle == h); Thread.Sleep(1500); int ok = 0, bad = 0, row = 0;
            foreach (var t in new[] { "A|ghltk|회사", "A|ghltk wjsdkq|회사 전압", "A|ghltk wjs|회사 전", "A|=SUM(1,2)|=SUM(1,2)", "A|ATSfmf wjawjd|ATS를 점정", "A|220V|220V", "한|hello|hello", "한|dkssudgktpdy|안녕하세요", "A|MCCB|MCCB", "A|gksrmf|한글", "A|ABC-801|ABC-801", "A|xptmxm|테스트" })
            {
                var p = t.Split('|'); row++; sh.Cells[row, 1].Select(); Thread.Sleep(300); Mode(p[0] == "한"); foreach (char c in p[1]) Char(c, false); Tap(13); Thread.Sleep(500);
                string g = Convert.ToString(sh.Cells[row, 1].Formula); if (g == p[2]) ok++; else { bad++; log.AppendLine($"결과다름[Excel] {t} → 실제 [{g}]"); }
            }
            log.AppendLine($"Excel 결과: 성공 {ok}, 실패 {bad}"); wb.Close(false);
        }
        finally { x.DisplayAlerts = false; x.Quit(); }
    }
    static T UI<T>(Func<T> x) { return (T)f.Invoke(x); }
    static IntPtr handle;
    static void Send(params N.INPUT[] i) { if (N.GetForegroundWindow() != handle && !Same()) throw new Exception("시험 창이 앞에 있지 않음: " + Front()); N.SendInput((uint)i.Length, i, Size); }
    // 마우스 아래의 도움말 풍선처럼 같은 프로그램의 작은 창이 뜬 것은 괜찮다
    static bool Same() { uint a, b; N.GetWindowThreadProcessId(handle, out a); N.GetWindowThreadProcessId(N.GetForegroundWindow(), out b); return a == b && Front() == "Net UI Tool Window"; }
    static string Front() { var sb = new StringBuilder(200); N.GetClassName(N.GetForegroundWindow(), sb, 200); return sb.ToString(); }
    static N.INPUT K(int vk, bool up) { var i = new N.INPUT { type = 1 }; i.u.ki = new N.KEYBDINPUT { wVk = (ushort)vk, wScan = (ushort)MapVirtualKey((uint)vk, 0), dwFlags = up ? 2u : 0 }; return i; }
    static void Tap(int vk) { Send(K(vk, false)); Send(K(vk, true)); if (gap > 0) Thread.Sleep(gap); }
    static bool Han() { IntPtr r; var h = N.ImmGetDefaultIMEWnd(UI(() => f.ActiveControl.Handle)); N.SendMessageTimeout(h, 0x283, (IntPtr)1, IntPtr.Zero, 2, 500, out r); return ((long)r & 1) != 0; }
    static void Char(char c, bool hold)
    {
        if (c == '←') { Tap(8); return; } if (c == '⏎') { Tap(13); return; } if (c == '⇄') { Tap(0x15); return; } if (c == '…') { Thread.Sleep(1500); return; }
        if (c == '↶') { Tap(0xA0); Thread.Sleep(60); Tap(0xA0); Thread.Sleep(150); return; }
        string plain = " `1234567890-=[]\\;',./", sh = " ~!@#$%^&*()_+{}|:\"<>?"; int[] vks = { 32, 0xC0, 49, 50, 51, 52, 53, 54, 55, 56, 57, 48, 0xBD, 0xBB, 0xDB, 0xDD, 0xDC, 0xBA, 0xDE, 0xBC, 0xBE, 0xBF };
        int vk; bool shift;
        if (c >= 'a' && c <= 'z') { vk = c - 32; shift = hold; } else if (c >= 'A' && c <= 'Z') { vk = c; shift = true; }
        else { int i = plain.IndexOf(c); shift = i < 0; if (i < 0) i = sh.IndexOf(c); vk = vks[i]; }
        if (shift) Send(K(0xA0, false)); Tap(vk); if (shift) Send(K(0xA0, true));
    }
    static void Run(string cases, List<TextBoxBase> boxes, TextBox pw)
    {
        handle = UI(() => f.Handle); Thread.Sleep(1200); bool capsWas = UI(() => Control.IsKeyLocked(Keys.CapsLock)), caps = capsWas; int ok = 0, bad = 0;
        try
        {
            foreach (var box in boxes)
            {
                UI(() => { box.Focus(); return 0; }); Thread.Sleep(500);
                foreach (var line in File.ReadAllLines(cases, Encoding.UTF8))
                {
                    if (line.Trim() == "" || line[0] == '#') continue; var p = line.Split('\t');
                    bool wantCaps = p[0] == "C"; if (wantCaps != caps) { Tap(0x14); caps = wantCaps; }
                    if (p[0] == "P") { UI(() => { pw.Clear(); pw.Focus(); return 0; }); Thread.Sleep(500); foreach (char c in p[1]) Char(c, false); Thread.Sleep(250); string g = UI(() => pw.Text); UI(() => { box.Focus(); return 0; }); Thread.Sleep(500); Note(box, line, p[2], g, ref ok, ref bad); continue; }
                    Tap(0x23); Thread.Sleep(80); UI(() => { box.Clear(); return 0; }); Thread.Sleep(60);
                    if (Han() != (p[0] == "한")) { Tap(0x15); Thread.Sleep(120); }
                    if (Han() != (p[0] == "한")) { log.AppendLine("한영 상태를 맞추지 못함: " + line); bad++; continue; }
                    Thread.Sleep(80);
                    foreach (char c in p[1]) Char(c, p[0] == "S");
                    Thread.Sleep(gap == 0 ? 400 : 200);
                    Note(box, line, p[2], UI(() => box.Text).Replace("\r\n", "⏎").Replace("\n", "⏎"), ref ok, ref bad);
                }
            }
        }
        finally { if (caps != capsWas) N.SendInput(2, new[] { K(0x14, false), K(0x14, true) }, Size); log.AppendLine($"결과: 성공 {ok}, 실패 {bad}, 키 간격 {gap}ms"); }
    }
    static void Note(Control box, string line, string want, string got, ref int ok, ref int bad)
    { if (got == want) ok++; else { bad++; log.AppendLine($"실패[{box.GetType().Name}] {line.Replace("\t", " | ")} → 실제 [{got}]"); } }
}
