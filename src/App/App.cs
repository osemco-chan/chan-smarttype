// 프로그램 시작, 작업표시줄 트레이, 설정 창.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media.Imaging;
using ChanSmartType.Engine;
using F = System.Windows.Forms;

namespace ChanSmartType
{
    static class App
    {
        static Settings set; static InputEngine engine; static F.NotifyIcon tray; static Application app; static MainWindow win;
        static System.Drawing.Icon icoOn, icoOff; static F.ToolStripMenuItem miOn;
        public static readonly string Folder = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);

        [STAThread]
        static int Main(string[] args)
        {
            bool first; EventWaitHandle show;
            using (var one = new Mutex(true, @"Local\ChanSmartType.One", out first))
            {
                show = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\ChanSmartType.Show");
                if (!first) { if (!args.Contains("--tray")) show.Set(); return 0; }                         // 이미 실행 중이면 그 창을 띄우고 끝낸다
                int sd = Array.IndexOf(args, "--settings"); if (sd >= 0 && sd + 1 < args.Length) Settings.Dir = args[sd + 1];   // 시험할 때 실제 설정을 건드리지 않기 위한 선택 항목
                app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                Classifier cls;
                try { cls = Classifier.Load(Path.Combine(Folder, "hanyoung.model")); }
                catch (Exception ex) { MessageBox.Show("언어 모델 파일(hanyoung.model)을 읽지 못했습니다.\n프로그램 폴더의 파일을 모두 함께 두었는지 확인하세요.\n\n" + ex.Message, "CHAN SmartType AI"); return 1; }
                set = Settings.Load(); foreach (var w in set.Rules.Protected.Values) Boost(cls, w);
                try { Settings.RefreshAutoStart(); } catch { }
                engine = new InputEngine(cls, set) { AcceptInjected = args.Contains("--accept-injected") };
                int se = Array.IndexOf(args, "--settle"); if (se >= 0) engine.Settle = int.Parse(args[se + 1]);
                icoOn = Icon("app.ico"); icoOff = Icon("off.ico");
                BuildTray();
                engine.StateChanged += () => app.Dispatcher.BeginInvoke((Action)Refresh);
                engine.Start(); engine.Enabled = set.On;
                ThreadPool.RegisterWaitForSingleObject(show, (o, t) => app.Dispatcher.BeginInvoke((Action)ShowWindow), null, -1, false);
                if (set.LoadError != null) tray.ShowBalloonTip(5000, "설정을 초기화했습니다", "설정 파일을 읽지 못해 기본값으로 시작합니다. 이전 파일의 사본은 남겨 두었습니다.", F.ToolTipIcon.Warning);
                // 창은 맨 처음 한 번만 저절로 보인다. 그 뒤에는 트레이 아이콘을 누르거나 실행 중에 다시 실행했을 때만 보인다.
                if (!args.Contains("--tray") && !set.HideNotice) ShowWindow();
                app.Run();
                tray.Visible = false; tray.Dispose(); engine.Dispose();
            }
            return 0;
        }
        // 보호 단어 뒤에 조사가 붙은 경우(ATS를)를 잘 알아보도록 영어 사전에 더한다
        static void Boost(Classifier c, string w) { if (w.All(x => x < 128 && char.IsLetter(x))) c.En.Add(w, 50); }
        public static Stream Res(string n) { return Assembly.GetExecutingAssembly().GetManifestResourceStream(n); }
        static System.Drawing.Icon Icon(string n) { using (var s = Res(n)) return new System.Drawing.Icon(s, F.SystemInformation.SmallIconSize); }

        static void BuildTray()
        {
            var m = new F.ContextMenuStrip();
            miOn = new F.ToolStripMenuItem("자동교정 켜기", null, (s, e) => SetOn(!set.On)); m.Items.Add(miOn);
            m.Items.Add("설정 열기", null, (s, e) => ShowWindow());
            m.Items.Add("사용설명서", null, (s, e) => OpenManual());
            m.Items.Add(new F.ToolStripSeparator());
            m.Items.Add("종료", null, (s, e) => { tray.Visible = false; app.Shutdown(); });
            tray = new F.NotifyIcon { ContextMenuStrip = m, Visible = true };
            tray.MouseClick += (s, e) => { if (e.Button == F.MouseButtons.Left) ShowWindow(); };
            Refresh();
        }
        public static void SetOn(bool on) { set.On = on; engine.Enabled = on; set.Save(); Refresh(); }
        static void Refresh()
        {
            tray.Icon = set.On ? icoOn : icoOff; tray.Text = "CHAN SmartType AI - 자동교정 " + (set.On ? "켜짐" : "꺼짐"); miOn.Checked = set.On;
            if (win != null) win.Refresh();
        }
        static void ShowWindow()
        {
            if (win == null) win = new MainWindow(set, engine);
            win.Refresh(); win.W.Show(); if (win.W.WindowState == WindowState.Minimized) win.W.WindowState = WindowState.Normal; win.W.Activate();
        }
        public static void OpenManual()
        {
            string p = Path.Combine(Folder, "사용설명서.html");
            try { Process.Start(new ProcessStartInfo(p) { UseShellExecute = true }); }     // 기본 브라우저에서 열린다
            catch (Exception ex) { MessageBox.Show("사용설명서를 열지 못했습니다.\n" + p + "\n" + ex.Message, "CHAN SmartType AI"); }
        }
    }

    sealed class MainWindow
    {
        public readonly Window W; readonly Settings set; readonly InputEngine eng; bool loading;
        T Get<T>(string n) { return (T)W.FindName(n); }
        public MainWindow(Settings s, InputEngine e)
        {
            set = s; eng = e; W = (Window)XamlReader.Load(App.Res("MainWindow.xaml"));
            W.Icon = BitmapFrame.Create(App.Res("app.ico")); Get<Image>("Logo").Source = BitmapFrame.Create(App.Res("logo.png"));
            W.Closing += (o, a) => { a.Cancel = true; W.Hide(); if (!set.HideNotice) { set.HideNotice = true; set.Save(); MessageBox.Show("창을 닫아도 작업표시줄 오른쪽 아래(트레이)에서 계속 동작합니다.\n완전히 끄려면 트레이 아이콘을 오른쪽 클릭해 '종료'를 누르세요.", "CHAN SmartType AI"); } };
            OnSwitch("Power", () => App.SetOn(Get<CheckBox>("Power").IsChecked == true));
            Bind("EnKo", v => set.Rules.EnToKo = v); Bind("KoEn", v => set.Rules.KoToEn = v); Bind("Early", v => set.Rules.Early = v); Bind("Typo", v => set.Rules.Typo = v);
            OnSwitch("Auto", () => { try { Settings.AutoStart = Get<CheckBox>("Auto").IsChecked == true; } catch (Exception ex) { MessageBox.Show(W, "자동 실행을 바꾸지 못했습니다.\n" + ex.Message); } Refresh(); });
            Get<Button>("Manual").Click += (o, a) => App.OpenManual();
            Get<Button>("WAdd").Click += (o, a) => { int n = AddWords(Get<TextBox>("WNew").Text); if (n > 0) Get<TextBox>("WNew").Clear(); };
            Get<TextBox>("WFind").TextChanged += (o, a) => Words();
            Get<Button>("WEdit").Click += (o, a) => EditWord(); Get<ListBox>("WList").MouseDoubleClick += (o, a) => EditWord();
            Get<Button>("WDel").Click += (o, a) => { lock (eng.Gate) foreach (string w in Get<ListBox>("WList").SelectedItems) set.Rules.Protected.Remove(w.ToLowerInvariant()); Done(); };
            Get<Button>("WIn").Click += (o, a) => Import(); Get<Button>("WOut").Click += (o, a) => Export();
            Get<ComboBox>("XPick").DropDownOpened += (o, a) => Get<ComboBox>("XPick").ItemsSource = Running();
            Get<Button>("XAdd").Click += (o, a) => { var p = Get<ComboBox>("XPick").SelectedItem as string; if (p != null && !set.Excluded.Contains(p, StringComparer.OrdinalIgnoreCase)) { set.Excluded = set.Excluded.Concat(new[] { p }).ToList(); Done(); } };
            Get<Button>("XDel").Click += (o, a) => { var del = Get<ListBox>("XList").SelectedItems.Cast<string>().ToList(); set.Excluded = set.Excluded.Except(del).ToList(); Done(); };
            Get<Button>("LDel").Click += (o, a) =>
            {
                lock (eng.Gate) foreach (ListBoxItem i in Get<ListBox>("LList").SelectedItems) { var key = (string)i.Tag; if (key[0] == '>') set.Rules.PersonalTypos.Remove(key.Substring(1)); else set.Rules.Cancelled.Remove(key); }
                Done();
            };
            Get<ComboBox>("XPick").ItemsSource = Running();
            set.Changed += () => W.Dispatcher.BeginInvoke((Action)Lists);
            Lists();
        }
        void Bind(string n, Action<bool> f) { var c = Get<CheckBox>(n); OnSwitch(n, () => { lock (eng.Gate) f(c.IsChecked == true); Save(); }); }
        // 마우스, 키보드, 화면 읽기 프로그램 중 무엇으로 바꾸어도 저장되게 한다. 화면을 새로 그리는 중(loading)의 변화는 무시한다.
        void OnSwitch(string n, Action f) { var c = Get<CheckBox>(n); RoutedEventHandler h = (o, a) => { if (!loading) f(); }; c.Checked += h; c.Unchecked += h; }
        void Save() { lock (eng.Gate) set.Save(); }
        void Done() { Save(); Lists(); }
        static List<string> Running()
        { return Process.GetProcesses().Where(p => { try { return p.MainWindowHandle != IntPtr.Zero && p.ProcessName != "ChanSmartType"; } catch { return false; } }).Select(p => p.ProcessName).Distinct().OrderBy(x => x).ToList(); }

        public void Refresh()
        {
            if (loading) return; loading = true;
            Get<CheckBox>("Power").IsChecked = set.On; Get<CheckBox>("EnKo").IsChecked = set.Rules.EnToKo; Get<CheckBox>("KoEn").IsChecked = set.Rules.KoToEn;
            Get<CheckBox>("Early").IsChecked = set.Rules.Early; Get<CheckBox>("Typo").IsChecked = set.Rules.Typo; Get<CheckBox>("Auto").IsChecked = Settings.AutoStart;
            var f = eng.Focus;
            Get<TextBlock>("Status").Text = !set.On ? "꺼져 있습니다" : f.Safe ? "켜져 있습니다. 실행 후 " + eng.CorrectedCount + "번 교정" : "켜져 있음 · 이 창에서는 쉼 (" + f.Reason + ")";
            loading = false;
        }
        void Lists()
        {
            Words(); Get<ListBox>("XList").ItemsSource = set.Excluded.OrderBy(x => x).ToList();
            var l = new List<ListBoxItem>();
            lock (eng.Gate)
            {
                foreach (var c in set.Rules.Cancelled)
                {
                    int i = c.IndexOf(':'); string dir = c.Substring(0, i), k = c.Substring(i + 1), ko = Hangul.Compose(k.Split('<')[0]).Text;
                    if (dir == "typo" && k.Contains("<")) continue;
                    l.Add(new ListBoxItem { Tag = c, Content = dir == "en" ? k + " → " + ko + "  (바꾸지 않음)" : dir == "ko" ? ko + " → " + k + "  (바꾸지 않음)" : ko + "  (오타로 보지 않음)" });
                }
                foreach (var p in set.Rules.PersonalTypos) l.Add(new ListBoxItem { Tag = ">" + p.Key, Content = Hangul.Compose(p.Key).Text + " → " + Hangul.Compose(p.Value).Text + "  (개인 오타)" });
            }
            Get<ListBox>("LList").ItemsSource = l;
        }
        void Words()
        {
            string q = Get<TextBox>("WFind").Text.Trim(); List<string> all; lock (eng.Gate) all = set.Rules.Protected.Values.OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList();
            Get<ListBox>("WList").ItemsSource = all.Where(x => x.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0).ToList(); Get<TextBlock>("WCount").Text = all.Count + "개";
        }
        int AddWords(string text)
        {
            var ws = text.Split(new[] { ',', '\n', '\r', '\t', ';' }, StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim()).Where(x => x.Length > 1 && x.Length <= 40).ToList();
            lock (eng.Gate) foreach (var w in ws) set.Rules.Protected[w.ToLowerInvariant()] = w;
            if (ws.Count > 0) Done(); return ws.Count;
        }
        void EditWord()
        {
            var old = Get<ListBox>("WList").SelectedItem as string; if (old == null) return;
            var box = new TextBox { Text = old, Margin = new Thickness(0, 0, 0, 12), Padding = new Thickness(8, 6, 8, 6) }; var ok = new Button { Content = "저장", IsDefault = true, Padding = new Thickness(16, 6, 16, 6), HorizontalAlignment = HorizontalAlignment.Right };
            var d = new Window { Title = "보호 단어 수정", Owner = W, Width = 300, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.CenterOwner, FontFamily = W.FontFamily, FontSize = 13, Content = new StackPanel { Margin = new Thickness(16), Children = { box, ok } } };
            ok.Click += (o, a) => d.DialogResult = true; box.Focus(); box.SelectAll();
            string nw = d.ShowDialog() == true ? box.Text.Trim() : ""; if (nw.Length < 2) return;
            lock (eng.Gate) { set.Rules.Protected.Remove(old.ToLowerInvariant()); set.Rules.Protected[nw.ToLowerInvariant()] = nw; } Done();
        }
        void Import()
        {
            var d = new Microsoft.Win32.OpenFileDialog { Filter = "텍스트·CSV (*.txt;*.csv)|*.txt;*.csv", Title = "보호 단어 가져오기" }; if (d.ShowDialog(W) != true) return;
            try { byte[] b = File.ReadAllBytes(d.FileName); string t; try { t = new UTF8Encoding(false, true).GetString(b); } catch (ArgumentException) { t = Encoding.GetEncoding(949).GetString(b); }   // 메모장 옛 형식(ANSI)도 읽는다
                MessageBox.Show(W, AddWords(t.TrimStart('\uFEFF')) + "개를 가져왔습니다. 이미 있던 단어는 그대로입니다.", "보호 단어"); }
            catch (IOException ex) { MessageBox.Show(W, "파일을 읽지 못했습니다.\n" + ex.Message); }
        }
        void Export()
        {
            var d = new Microsoft.Win32.SaveFileDialog { Filter = "텍스트 (*.txt)|*.txt", FileName = "보호단어_" + DateTime.Now.ToString("yyyy-MM-dd") + ".txt" }; if (d.ShowDialog(W) != true) return;
            try { lock (eng.Gate) File.WriteAllLines(d.FileName, set.Rules.Protected.Values.OrderBy(x => x), new UTF8Encoding(true)); } catch (Exception ex) { MessageBox.Show(W, "저장하지 못했습니다.\n" + ex.Message); }
        }
    }
}
