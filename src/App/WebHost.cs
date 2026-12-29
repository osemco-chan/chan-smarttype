// 앱 안에 끼워 넣은 웹 화면(WebView2)에서 지금 입력 중인 칸을 찾는다.
// 이런 앱(뮤즈 등)은 바깥 창에 입력칸 정보를 알려 주지 않고, 실제 입력칸은 앱이 띄운 msedgewebview2 프로그램 안에 있다.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Automation;

namespace ChanSmartType
{
    static class WebHost
    {
        delegate bool EnumProc(IntPtr h, IntPtr l);
        [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc e, IntPtr l);
        [DllImport("user32.dll")] static extern bool EnumChildWindows(IntPtr p, EnumProc e, IntPtr l);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string title);
        [DllImport("kernel32.dll")] static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint pid);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool Process32FirstW(IntPtr s, ref PE e);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool Process32NextW(IntPtr s, ref PE e);
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct PE { public int size; public uint usage, pid; public IntPtr heap; public uint module, threads, parent; public int pri; public uint flags; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string exe; }

        /// <summary>앱이 띄운 웹 화면에서 키보드를 받는 칸들. 웹 화면이 없으면 null, 있지만 아직 모르면 빈 목록.</summary>
        public static List<AutomationElement> Focused(uint appPid)
        {
            var hosts = new HashSet<uint>(); IntPtr snap = CreateToolhelp32Snapshot(2, 0);
            if (snap == (IntPtr)(-1)) return null;
            try
            {
                var e = new PE(); e.size = Marshal.SizeOf(typeof(PE));
                for (bool ok = Process32FirstW(snap, ref e); ok; ok = Process32NextW(snap, ref e))
                    if (e.parent == appPid && string.Equals(e.exe, "msedgewebview2.exe", StringComparison.OrdinalIgnoreCase)) hosts.Add(e.pid);
            }
            finally { Native.CloseHandle(snap); }
            if (hosts.Count == 0) return null;
            var pages = new List<IntPtr>();
            EnumProc child = (h, l) => { if (Class(h) == "Chrome_RenderWidgetHostHWND") pages.Add(h); return true; };
            EnumProc top = (h, l) => { uint p; Native.GetWindowThreadProcessId(h, out p); if (hosts.Contains(p)) EnumChildWindows(h, child, IntPtr.Zero); return true; };
            EnumWindows(top, IntPtr.Zero);
            for (IntPtr m = IntPtr.Zero; (m = FindWindowEx((IntPtr)(-3), m, null, null)) != IntPtr.Zero;) top(m, IntPtr.Zero);   // 화면에 보이지 않는 전달용 창
            var found = new List<AutomationElement>(); var cond = new PropertyCondition(AutomationElement.HasKeyboardFocusProperty, true);
            foreach (var h in pages)
                try { var el = AutomationElement.FromHandle(h).FindFirst(TreeScope.Descendants, cond); if (el != null) found.Add(el); } catch (Exception) { }
            return found;
        }
        static string Class(IntPtr h) { var b = new StringBuilder(64); Native.GetClassName(h, b, 64); return b.ToString(); }
    }
}
