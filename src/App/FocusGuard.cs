// 지금 글자를 입력하는 곳이 교정해도 되는 곳인지 확인한다.
// 원칙: "안전하다고 확인된 입력창"에서만 교정한다. 확인할 수 없으면 교정하지 않는다.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows.Automation;

namespace ChanSmartType
{
    sealed class FocusState
    {
        public bool Safe, Hangul; public string Reason = "", App = ""; public bool GuardSelection, Slow;
        /// <summary>아직 확인이 안 되었을 뿐이라 잠시 뒤 다시 확인할 가치가 있는지</summary>
        public bool Retry;
        /// <summary>입력칸의 고유번호. 입력 위치 알림이 와도 같은 칸이면 치던 단어를 이어 간다.</summary>
        public string Id = "";
    }

    static class FocusGuard
    {
        static readonly string[] Browsers = { "chrome", "msedge", "whale", "firefox", "brave", "opera", "vivaldi" };
        // 창 제목에 이 말이 있으면 금융·보안 화면으로 보고 멈춘다
        static readonly string[] SensitiveTitles = { "은행", "뱅킹", "인증서", "공동인증", "금융인증", "증권", "카드결제", "결제하기", "비밀번호", "로그인 암호", "password", "banking", "1password", "bitwarden", "lastpass", "keepass" };

        /// <param name="deep">바로 알 수 없을 때 화면 구조를 더 깊이 찾아볼지 (느리므로 가끔만)</param>
        public static FocusState Check(Settings set, bool deep = false)
        {
            var st = new FocusState();
            IntPtr fg = Native.GetForegroundWindow();
            if (fg == IntPtr.Zero) return Later(st, "활성 창 없음");
            uint pid, tid = Native.GetWindowThreadProcessId(fg, out pid);
            st.App = ProcessName(pid);
            if (st.App == "") return No(st, "프로그램을 확인할 수 없음 (관리자 권한 창 등)");
            var gi = new Native.GUITHREADINFO(); gi.cbSize = System.Runtime.InteropServices.Marshal.SizeOf(gi);
            IntPtr focus = Native.GetGUIThreadInfo(tid, ref gi) && gi.hwndFocus != IntPtr.Zero ? gi.hwndFocus : IntPtr.Zero;
            // Windows 스토어 앱은 겉 창과 입력 창의 프로그램이 다르다. 0을 넣으면 지금 키보드를 받는 창을 알려 준다.
            if (focus == IntPtr.Zero && Native.GetGUIThreadInfo(0, ref gi)) focus = gi.hwndFocus;
            if (focus == IntPtr.Zero) focus = fg;
            uint ftid = Native.GetWindowThreadProcessId(focus, out pid);

            if (set.Excluded.Any(x => string.Equals(x, st.App, StringComparison.OrdinalIgnoreCase))) return No(st, "제외 프로그램");
            string title = Text(fg, true).ToLowerInvariant();
            if (SensitiveTitles.Any(t => title.Contains(t))) return No(st, "금융·보안 화면");

            // 한국어 입력기인지, 지금 한글 상태인지
            if (((long)Native.GetKeyboardLayout(ftid) & 0xFFFF) != 0x412) return No(st, "한국어 입력기가 아님");
            // 한컴 한글의 본문은 자체 입력기를 써서 Windows에 항상 '영문'이라고 알려 준다. 상태를 모르고 고치면 글이 망가진다.
            if (Text(focus, false).StartsWith("HwpMainEdit", StringComparison.OrdinalIgnoreCase)) return No(st, "한글 문서는 자체 입력기 사용");
            bool? han = ReadHangul(focus);
            if (han == null) return Later(st, "한영 상태를 확인할 수 없음");
            st.Hangul = han.Value;

            // 비밀번호 입력창 확인 1: 일반 Windows 입력창
            string cls = Text(focus, false);
            if (cls.IndexOf("edit", StringComparison.OrdinalIgnoreCase) >= 0 && cls.IndexOf("rich", StringComparison.OrdinalIgnoreCase) < 0 && (Native.GetWindowLong(focus, -16) & 0x20) != 0) return No(st, "비밀번호 입력창");
            // 일반 Windows 입력칸은 위의 확인만으로 비밀번호 칸이 아님을 알 수 있다
            bool plain = cls.IndexOf("edit", StringComparison.OrdinalIgnoreCase) >= 0;
            // 비밀번호 입력창 확인 2: 브라우저를 포함한 모든 입력창 (화면 읽기 기능 UI Automation)
            bool web = Browsers.Contains(st.App.ToLowerInvariant()) || cls.StartsWith("Chrome_") || cls.StartsWith("Mozilla");
            try
            {
                var el = AutomationElement.FocusedElement;
                if (el == null) { if (!plain) return Later(st, "입력창을 확인할 수 없음"); }
                else
                {
                    if (el.Current.IsPassword) return No(st, "비밀번호 입력창");
                    st.Id = IdOf(el);
                    // 크롬 계열로 만든 앱(ChatGPT, Notion, Teams 등)은 처음 물으면 바깥 틀만 알려 주고 정보는 늦게 준비한다.
                    if ((web || cls.StartsWith("InputSite")) && Frame(el))
                    {
                        // 앱 안에 웹 화면을 끼워 넣은 경우(WebView2): 끼워 넣은 화면에 직접 묻는다
                        uint app; Native.GetWindowThreadProcessId(fg, out app);
                        var inner = WebHost.Focused(app);
                        if (inner == null && web && deep) { inner = new List<AutomationElement>(); var x = AutomationElement.FromHandle(focus).FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.HasKeyboardFocusProperty, true)); if (x != null) inner.Add(x); }
                        if (inner != null || web)
                        {
                            if (inner != null && inner.Any(x => x.Current.IsPassword)) return No(st, "비밀번호 입력창");
                            if (inner == null || !inner.Any(x => !Frame(x))) return Later(st, "입력창 종류를 확인하는 중");
                            st.Id = string.Join("/", inner.Select(IdOf));
                        }
                    }
                }
            }
            catch (Exception) { if (!plain) return Later(st, "입력창을 확인할 수 없음"); }
            if (Native.GetForegroundWindow() != fg) return Later(st, "창 전환 중");
            // 자동완성으로 뒷글자가 선택되어 있을 수 있는 프로그램
            st.GuardSelection = web || st.App.Equals("excel", StringComparison.OrdinalIgnoreCase);
            // Windows 11 메모장의 입력칸은 글자를 늦게 화면에 넣는다
            st.Slow = cls == "RichEditD2DPT";
            st.Safe = true; st.Reason = "교정 중";
            return st;
        }
        static string IdOf(AutomationElement e) { var id = e.GetRuntimeId(); return id == null ? "" : string.Join(".", id); }
        static bool Frame(AutomationElement e) { var c = e.Current.ControlType; return c == ControlType.Pane || c == ControlType.Window; }
        static FocusState Later(FocusState s, string why) { s.Retry = true; return No(s, why); }
        static FocusState No(FocusState s, string why) { s.Safe = false; s.Reason = why; return s; }

        /// <summary>입력기의 현재 상태. true=한글, false=영문, null=알 수 없음</summary>
        public static bool? ReadHangul(IntPtr focus, uint ms = 100)
        {
            IntPtr ime = Native.ImmGetDefaultIMEWnd(focus), r;
            if (ime == IntPtr.Zero) return null;
            // WM_IME_CONTROL(0x283) / IMC_GETCONVERSIONMODE(1). 상대 창이 멈춰 있으면 100ms 안에 포기한다.
            if (Native.SendMessageTimeout(ime, 0x283, (IntPtr)1, IntPtr.Zero, 2, ms, out r) == IntPtr.Zero) return null;
            return ((long)r & 1) != 0;
        }
        public static bool? ReadHangul(uint ms = 100)
        {
            uint pid, tid = Native.GetWindowThreadProcessId(Native.GetForegroundWindow(), out pid);
            var gi = new Native.GUITHREADINFO(); gi.cbSize = System.Runtime.InteropServices.Marshal.SizeOf(gi);
            if (!Native.GetGUIThreadInfo(tid, ref gi)) return null;
            return ReadHangul(gi.hwndFocus != IntPtr.Zero ? gi.hwndFocus : Native.GetForegroundWindow(), ms);
        }

        static string Text(IntPtr h, bool title)
        {
            var sb = new StringBuilder(260);
            if (title) Native.GetWindowText(h, sb, 260); else Native.GetClassName(h, sb, 260);
            return sb.ToString();
        }
        static string ProcessName(uint pid)
        {
            IntPtr h = Native.OpenProcess(0x1000, false, pid);
            if (h == IntPtr.Zero) return "";
            try { var sb = new StringBuilder(1024); int n = 1024; return Native.QueryFullProcessImageName(h, 0, sb, ref n) ? Path.GetFileNameWithoutExtension(sb.ToString()) : ""; }
            finally { Native.CloseHandle(h); }
        }
    }
}
