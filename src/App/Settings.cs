// 설정 저장. 위치: %APPDATA%\CHAN SmartType\settings.json
// 저장하는 것: 켜기/끄기, 보호 단어, 제외 프로그램, 사용자가 취소한 단어, 개인 오타 짝. 입력한 문장은 저장하지 않는다.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using ChanSmartType.Engine;
using Microsoft.Win32;

namespace ChanSmartType
{
    sealed class Settings
    {
        public readonly Rules Rules = new Rules();
        public bool On = true, HideNotice;
        public List<string> Excluded = new List<string>();
        readonly Dictionary<string, int> typoSeen = new Dictionary<string, int>();   // 한 번 고친 오타는 메모리에만. 두 번째부터 저장
        public static string Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CHAN SmartType");
        static string FilePath { get { return Path.Combine(Dir, "settings.json"); } }
        public event Action Changed;

        public static readonly string[] DefaultWords = ("ATS CTTS ACB MCCB MCB ELB PLC HMI UPS SCADA BMS AVR AC DC RMS PCB LCD LED CPU USB LAN IP RS485 MODBUS").Split(' ');
        // 코드·명령어를 치는 프로그램, 비밀번호 관리자, 원격 접속은 처음부터 제외
        static readonly string[] DefaultExcluded = { "WindowsTerminal", "cmd", "powershell", "pwsh", "conhost", "putty", "devenv", "Code", "Arduino IDE", "KeePass", "KeePassXC", "1Password", "Bitwarden", "LastPass", "mstsc", "CredentialUIBroker" };

        public static Settings Load()
        {
            var s = new Settings();
            try
            {
                var d = (Dictionary<string, object>)MiniJson.Parse(File.ReadAllText(FilePath, Encoding.UTF8));
                Func<string, bool, bool> b = (k, v) => d.ContainsKey(k) && d[k] is bool ? (bool)d[k] : v;
                Func<string, IEnumerable<string>> l = k => d.ContainsKey(k) && d[k] is List<object> ? ((List<object>)d[k]).OfType<string>() : new string[0];
                s.On = b("켜짐", true); s.HideNotice = b("안내숨김", false);
                s.Rules.EnToKo = b("영문을한글로", true); s.Rules.KoToEn = b("한글을영문으로", true); s.Rules.Early = b("입력중교정", true); s.Rules.Typo = b("인접키오타", true);
                foreach (var w in l("보호단어")) s.Rules.Protected[w.ToLowerInvariant()] = w;
                s.Excluded = l("제외프로그램").ToList();
                foreach (var w in l("취소한교정")) s.Rules.Cancelled.Add(w);
                foreach (var w in l("개인오타")) { var p = w.Split('>'); if (p.Length == 2) s.Rules.PersonalTypos[p[0]] = p[1]; }
            }
            catch (Exception ex)
            {
                // 파일이 깨졌으면 덮어쓰기 전에 사본을 남긴다
                if (File.Exists(FilePath)) try { File.Copy(FilePath, FilePath + ".손상사본", true); } catch { }
                if (!(ex is FileNotFoundException || ex is DirectoryNotFoundException)) s.LoadError = ex.Message;
                foreach (var w in DefaultWords) s.Rules.Protected[w.ToLowerInvariant()] = w;
                s.Excluded = DefaultExcluded.ToList();
            }
            return s;
        }
        public string LoadError;

        public void Save()
        {
            var d = new Dictionary<string, object>
            {
                {"켜짐", On}, {"안내숨김", HideNotice}, {"영문을한글로", Rules.EnToKo}, {"한글을영문으로", Rules.KoToEn}, {"입력중교정", Rules.Early}, {"인접키오타", Rules.Typo},
                {"보호단어", Rules.Protected.Values.OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList()}, {"제외프로그램", Excluded},
                {"취소한교정", Rules.Cancelled.ToList()}, {"개인오타", Rules.PersonalTypos.Select(p => p.Key + ">" + p.Value).ToList()},
            };
            try
            {
                Directory.CreateDirectory(Dir); string tmp = FilePath + ".tmp";
                File.WriteAllText(tmp, MiniJson.Write(d), new UTF8Encoding(false));
                if (File.Exists(FilePath)) File.Replace(tmp, FilePath, null); else File.Move(tmp, FilePath);   // 저장 도중 꺼져도 원본이 남는다
            }
            catch (IOException) { } catch (UnauthorizedAccessException) { }
            var h = Changed; if (h != null) h();
        }

        /// <summary>같은 오타를 두 번 스스로 고치면 그때부터 자동으로 고쳐 준다.</summary>
        public void LearnTypo(string bad, string good)
        {
            string k = bad + ">" + good; int n; typoSeen.TryGetValue(k, out n); typoSeen[k] = n + 1;
            if (n + 1 >= 2) { Rules.PersonalTypos[bad] = good; System.Threading.ThreadPool.QueueUserWorkItem(_ => Save()); }
        }

        // Windows 로그인 시 자동 실행 (현재 사용자에게만. 관리자 권한 불필요)
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run", RunName = "CHAN SmartType";
        static string Command { get { return "\"" + System.Reflection.Assembly.GetExecutingAssembly().Location + "\" --tray"; } }
        public static bool AutoStart
        {
            get { using (var k = Registry.CurrentUser.OpenSubKey(RunKey)) return k != null && k.GetValue(RunName) != null; }
            set { using (var k = Registry.CurrentUser.CreateSubKey(RunKey)) { if (value) k.SetValue(RunName, Command); else k.DeleteValue(RunName, false); } }
        }
        /// <summary>프로그램 폴더를 옮겼으면 자동 실행 경로도 맞춘다.</summary>
        public static void RefreshAutoStart() { if (AutoStart) AutoStart = true; }
    }
}
