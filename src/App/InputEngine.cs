// 키보드 입력을 지켜보고, 교정이 필요하면 지우고 다시 쳐 주는 부분.
//
// 빠른 타이핑에서 글자가 섞이지 않게 하는 방법
//  1) 교정이 결정된 순간부터 새로 들어오는 키는 화면으로 보내지 않고 줄을 세워 둔다(holding).
//  2) 지우기와 다시 치기를 SendInput 묶음으로 보낸다. 한영 전환은 실제로 바뀐 것을 확인하고 다음 묶음을 보낸다.
//  3) 줄 세워 둔 키를 순서대로 처리해 내보낸 뒤 정상 상태로 돌아간다.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using ChanSmartType.Engine;
using N = ChanSmartType.Native;

namespace ChanSmartType
{
    sealed class InputEngine : IDisposable
    {
        static readonly IntPtr Mark = (IntPtr)0x43484E31;               // 우리가 보낸 키라는 표시
        static readonly int InputSize = Marshal.SizeOf(typeof(N.INPUT));
        struct Ev { public ushort Vk, Scan; public bool Ext, Up; }

        readonly Corrector cor; readonly Settings set;
        readonly object gate = new object();
        readonly Queue<Ev> queue = new Queue<Ev>();
        bool holding;                    // 교정하는 중: 새 키는 queue에 쌓는다
        List<Op> job; Ev jobKey; bool jobShift;
        readonly AutoResetEvent jobReady = new AutoResetEvent(false), probe = new AutoResetEvent(false);
        bool shiftL, shiftR, ctrl, alt, win, caps;
        long lastShiftTap; bool shiftAlone;
        Ev lastBoundary; int stamp;     // stamp: 상태가 바뀔 때마다 증가. 늦게 도착한 확인 결과를 버리는 데 쓴다.
        volatile bool focusDirty = true, quit, guardSelection;
        volatile bool enabled; volatile FocusState focus = new FocusState { Reason = "시작 중" };
        IntPtr hook; N.HookProc proc; N.WinEventProc evProc; Thread hookThread; Control pump;
        /// <summary>시험 프로그램이 보낸 가짜 키도 실제 키처럼 처리할지 (평소에는 꺼짐)</summary>
        public bool AcceptInjected;
        public event Action StateChanged, Corrected;
        public int CorrectedCount;       // 이번 실행에서 교정한 횟수(숫자만)

        public InputEngine(Classifier cls, Settings s)
        {
            set = s; cor = new Corrector(cls, s.Rules) { Suspended = true };
            cor.OnCorrected = () => { CorrectedCount++; var h = Corrected; if (h != null) ThreadPool.QueueUserWorkItem(_ => h()); };
            cor.OnCancelled = x => ThreadPool.QueueUserWorkItem(_ => { lock (gate) set.Save(); });
            cor.OnTypoLearned = (bad, good) => set.LearnTypo(bad, good);
        }
        public bool Enabled { get { return enabled; } set { enabled = value; lock (gate) { cor.Reset(); cor.Suspended = true; focusDirty = true; } probe.Set(); Notify(); } }
        public FocusState Focus { get { return focus; } }
        public object Gate { get { return gate; } }
        void Notify() { var h = StateChanged; if (h != null) h(); }

        public void Start()
        {
            hookThread = new Thread(HookLoop) { IsBackground = true, Priority = ThreadPriority.Highest, Name = "키 감지" }; hookThread.SetApartmentState(ApartmentState.STA); hookThread.Start();
            new Thread(SendLoop) { IsBackground = true, Priority = ThreadPriority.AboveNormal, Name = "교정 입력" }.Start();
            new Thread(ProbeLoop) { IsBackground = true, Name = "입력창 확인" }.Start();
        }
        public void Dispose() { quit = true; try { pump.BeginInvoke((Action)Application.ExitThread); } catch { } jobReady.Set(); probe.Set(); }

        // ───────── 키 감지 ─────────
        sealed class Pump : Form                                         // 마우스 클릭을 받기 위한 보이지 않는 창
        {
            public Action Click_;
            protected override void SetVisibleCore(bool v) { if (!IsHandleCreated) CreateHandle(); base.SetVisibleCore(false); }
            protected override void WndProc(ref Message m)
            {
                if (m.Msg == N.WM_INPUT)
                {
                    uint size = 64; var b = new byte[64];
                    int got = N.GetRawInputData(m.LParam, 0x10000003, b, ref size, (uint)(8 + 2 * IntPtr.Size));
                    int at = 8 + 2 * IntPtr.Size + 4;                    // 마우스 버튼 정보 위치
                    if (got > at + 1 && (BitConverter.ToUInt16(b, at) & 0x155) != 0) Click_();   // 버튼이 눌린 순간만
                }
                base.WndProc(ref m);
            }
        }
        void HookLoop()
        {
            var f = new Pump { Click_ = () => MarkFocus() }; pump = f; var hwnd = f.Handle;
            N.RegisterRawInputDevices(new[] { new N.RAWINPUTDEVICE { usUsagePage = 1, usUsage = 2, dwFlags = 0x100, hwndTarget = hwnd } }, 1, (uint)Marshal.SizeOf(typeof(N.RAWINPUTDEVICE)));
            evProc = (h, ev, w, obj, ch, th, t) =>
            {
                // 같은 입력창에서 되풀이되는 알림은 무시한다 (글자를 칠 때마다 알림을 내는 프로그램이 있다)
                if (ev == 0x8005 && w == lastW && obj == lastObj && ch == lastCh) return;
                if (ev == 0x8005) { lastW = w; lastObj = obj; lastCh = ch; } else lastW = IntPtr.Zero;
                MarkFocus(ev == 0x8005);
            };
            N.SetWinEventHook(3, 3, IntPtr.Zero, evProc, 0, 0, 0);              // 앞쪽 창이 바뀜
            N.SetWinEventHook(0x8005, 0x8005, IntPtr.Zero, evProc, 0, 0, 0);    // 입력 위치(포커스)가 바뀜
            proc = OnKey; Install();
            // Windows는 응답이 늦은 감지기를 말없이 제거할 수 있다. 1분마다 새로 걸어 둔다.
            var timer = new System.Windows.Forms.Timer { Interval = 60000 }; timer.Tick += (s, e) => Install(); timer.Start();
            Application.Run();
            N.UnhookWindowsHookEx(hook);
        }
        IntPtr lastW; int lastObj, lastCh, tries; string lastId = "";
        void Install()
        {
            IntPtr old = hook; hook = N.SetWindowsHookEx(N.WH_KEYBOARD_LL, proc, N.GetModuleHandle(null), 0);
            if (old != IntPtr.Zero) N.UnhookWindowsHookEx(old);
        }
        // 입력 위치가 바뀌었을 수 있다 → 안전 확인이 끝날 때까지 교정을 멈춘다
        // byEvent: 마우스 클릭이 아니라 프로그램이 스스로 입력 위치를 옮겼다고 알려 온 경우
        void MarkFocus(bool byEvent = false)
        {
            lock (gate)
            {
                // 글자를 치는 도중 입력 위치 알림을 내는 프로그램이 많다. 단어를 버리지 않고, 확인 결과 같은 칸이면 이어 간다.
                // Excel은 셀에 첫 글자를 치는 순간 입력 위치를 셀 편집창으로 옮긴다. 이때는 친 글자를 계속 기억한다.
                if (byEvent && !cor.AtWordStart) checkSame = true; else { cor.Reset(); checkSame = false; }
                cor.Suspended = true; focusDirty = true; stamp++;
            }
            probe.Set();
        }
        bool checkSame;                  // 치던 단어가 있는 채로 입력 위치 알림을 받았다 → 같은 칸인지 확인할 것
        int settle = 20;                 // 지우기를 늦게 처리하는 프로그램을 기다리는 시간(ms)
        public int Settle { set { settle = value; } }

        IntPtr OnKey(int code, IntPtr wp, IntPtr lp)
        {
            if (code == 0)
            {
                var k = (N.KBDLLHOOKSTRUCT)Marshal.PtrToStructure(lp, typeof(N.KBDLLHOOKSTRUCT));
                if (k.dwExtraInfo != Mark)
                {
                    var e = new Ev { Vk = (ushort)k.vkCode, Scan = (ushort)k.scanCode, Ext = (k.flags & N.LLKHF_EXTENDED) != 0, Up = (k.flags & N.LLKHF_UP) != 0 };
                    lock (gate)
                    {
                        if (holding) { queue.Enqueue(e); return (IntPtr)1; }
                        if ((k.flags & N.LLKHF_INJECTED) != 0 && !AcceptInjected) { if (!e.Up) cor.Reset(); }   // 다른 자동입력 프로그램의 키는 건드리지 않는다
                        else
                        {
                            var ops = Handle(e);
                            if (ops != null) { holding = true; job = ops; jobKey = e; jobShift = shiftL || shiftR; jobReady.Set(); return (IntPtr)1; }
                        }
                    }
                }
            }
            return N.CallNextHookEx(hook, code, wp, lp);
        }

        // 키 하나를 해석해 교정 두뇌에 넘긴다. null이면 그대로 통과.
        List<Op> Handle(Ev e)
        {
            int vk = e.Vk; bool down = !e.Up;
            bool isShift = vk == N.VK_LSHIFT || vk == N.VK_RSHIFT || vk == N.VK_SHIFT;
            if (isShift)
            {
                bool was = shiftL || shiftR;
                if (vk == N.VK_RSHIFT) shiftR = down; else shiftL = down;
                if (down) { if (!was) shiftAlone = true; return null; }
                if (!shiftAlone || !enabled) return null;
                shiftAlone = false; long now = Environment.TickCount & 0x7fffffff;
                if (now - lastShiftTap > 400) { lastShiftTap = now; return null; }
                lastShiftTap = 0;
                if (cor.Suspended) return null;
                var undo = cor.Undo();                                   // Shift 두 번 = 방금 교정 취소
                if (undo != null) { undoing = true; stamp++; }
                return undo;
            }
            if (vk == N.VK_LCONTROL || vk == N.VK_RCONTROL || vk == N.VK_CONTROL) { ctrl = down; return null; }
            if (vk == N.VK_LMENU || vk == N.VK_RMENU || vk == N.VK_MENU) { alt = down; return null; }
            if (vk == N.VK_LWIN || vk == N.VK_RWIN) { win = down; return null; }
            if (!down) return null;
            shiftAlone = false; lastShiftTap = 0;
            // 관리자 권한 창에 있는 동안 놓친 '키 뗌'을 바로잡는다
            if (ctrl && N.GetAsyncKeyState(N.VK_CONTROL) >= 0) ctrl = false;
            if (alt && N.GetAsyncKeyState(N.VK_MENU) >= 0) alt = false;
            if (win && N.GetAsyncKeyState(N.VK_LWIN) >= 0 && N.GetAsyncKeyState(N.VK_RWIN) >= 0) win = false;

            if (vk == N.VK_HANGUL) { cor.UserToggle(); stamp++; probe.Set(); return null; }
            if (vk == N.VK_CAPITAL) return null;
            if (!enabled) return null;
            if (ctrl || alt || win) { cor.Reset(); if (win || alt) { cor.Suspended = true; focusDirty = true; } probe.Set(); return null; }

            bool shift = shiftL || shiftR;
            if (vk >= 'A' && vk <= 'Z')
            {
                caps = (N.GetKeyState(N.VK_CAPITAL) & 1) != 0;
                bool first = cor.AtWordStart;
                var ops = cor.Letter((char)(vk + 32), shift, caps);
                if (ops != null) stamp++;
                else if (first) probe.Set();                            // 단어 첫 글자마다 실제 한영 상태를 확인
                return ops;
            }
            if (vk == N.VK_BACK) { cor.Backspace(); return null; }
            char c = CharOf(vk, shift);
            if (c == '\0') { cor.Reset(focus.App.Equals("excel", StringComparison.OrdinalIgnoreCase) && vk >= 0x25 && vk <= 0x28); return null; }
            lastBoundary = e; boundaryShift = shift;
            var r = cor.Boundary(c);
            if (r != null) stamp++;
            if (c == '\t' || c == '\n') { if (r == null) { cor.Suspended = true; focusDirty = true; stamp++; probe.Set(); } else refocus = true; }
            return r;
        }
        bool undoing, refocus, boundaryShift;

        static char CharOf(int vk, bool sh)
        {
            if (vk == N.VK_SPACE) return ' '; if (vk == N.VK_RETURN) return '\n'; if (vk == N.VK_TAB) return '\t';
            if (vk >= '0' && vk <= '9') return sh ? ")!@#$%^&*("[vk - '0'] : (char)vk;
            if (vk >= 0x60 && vk <= 0x69) return (char)('0' + vk - 0x60);
            switch (vk)
            {
                case 0x6A: return '*'; case 0x6B: return '+'; case 0x6D: return '-'; case 0x6E: return '.'; case 0x6F: return '/';
                case 0xBA: return sh ? ':' : ';'; case 0xBB: return sh ? '+' : '='; case 0xBC: return sh ? '<' : ','; case 0xBD: return sh ? '_' : '-';
                case 0xBE: return sh ? '>' : '.'; case 0xBF: return sh ? '?' : '/'; case 0xC0: return sh ? '~' : '`'; case 0xDB: return sh ? '{' : '[';
                case 0xDC: return sh ? '|' : '\\'; case 0xDD: return sh ? '}' : ']'; case 0xDE: return sh ? '"' : '\'';
            }
            return '\0';
        }

        // ───────── 지우고 다시 치기 ─────────
        void SendLoop()
        {
            while (true)
            {
                jobReady.WaitOne(); if (quit) return;
                List<Op> ops; Ev trigger; bool shift, un, rf; Ev bnd; bool bsh, endHan;
                lock (gate) { ops = job; trigger = jobKey; shift = jobShift; un = undoing; undoing = false; bnd = lastBoundary; bsh = boundaryShift; rf = refocus; refocus = false; endHan = cor.Hangul; }
                while (true)
                {
                    if (trigger.Up) SendRaw(trigger);                    // Shift를 뗀 순간의 취소: 막아 둔 '뗌' 신호부터 내보낸다
                    if (ops != null) SendOps(ops, shift, un, bnd, bsh, ops.FindAll(o => o.Kind == OpKind.Toggle).Count % 2 == 0 ? endHan : !endHan); else if (!trigger.Up) { SendRaw(trigger); if (focus.Slow) Thread.Sleep(settle); }
                    lock (gate)
                    {
                        if (rf) { cor.Suspended = true; focusDirty = true; stamp++; }
                        if (queue.Count == 0) { holding = false; break; }
                        trigger = queue.Dequeue(); ops = Handle(trigger); shift = shiftL || shiftR;
                        un = undoing; undoing = false; bnd = lastBoundary; bsh = boundaryShift; rf = refocus; refocus = false; endHan = cor.Hangul;
                    }
                }
                Thread.Sleep(40); probe.Set();                           // 교정 뒤 실제 한영 상태가 기록과 같은지 확인
            }
        }
        static void Put(List<N.INPUT> l, int vk, int scan, bool up, bool ext = false)
        {
            var i = new N.INPUT { type = 1 };
            i.u.ki = new N.KEYBDINPUT { wVk = (ushort)vk, wScan = (ushort)scan, dwFlags = (up ? N.KEYEVENTF_KEYUP : 0) | (ext ? N.KEYEVENTF_EXTENDEDKEY : 0), dwExtraInfo = Mark };
            l.Add(i);
        }
        static void Tap(List<N.INPUT> l, int vk, int scan) { Put(l, vk, scan, false); Put(l, vk, scan, true); }
        static void Flush(List<N.INPUT> l) { if (l.Count > 0) N.SendInput((uint)l.Count, l.ToArray(), InputSize); }
        static void SendRaw(Ev e) { var l = new List<N.INPUT>(); Put(l, e.Vk, e.Scan, e.Up, e.Ext); Flush(l); }
        // 글자 키의 키보드 고유번호 (일부 프로그램은 이 번호를 본다)
        static readonly byte[] Scan = { 0x1E, 0x30, 0x2E, 0x20, 0x12, 0x21, 0x22, 0x23, 0x17, 0x24, 0x25, 0x26, 0x32, 0x31, 0x18, 0x19, 0x10, 0x13, 0x1F, 0x14, 0x16, 0x2F, 0x11, 0x2D, 0x15, 0x2C };

        void SendOps(List<Op> ops, bool shiftHeld, bool undo, Ev boundary, bool boundaryShift, bool startHan)
        {
            var l = new List<N.INPUT>(); bool erased = false, sys = caps, sh = shiftHeld, guarded = false, han = startHan;
            Action<bool> want = s => { if (s != sh) { Put(l, N.VK_LSHIFT, 0x2A, !s); if (!s) Put(l, N.VK_RSHIFT, 0x36, true, true); sh = s; } };
            int wait = focus.Slow ? settle * 3 : settle;
            // 바로 앞에 통과시킨 글자가 화면에 들어간 뒤에 지우기를 시작한다
            if (focus.Slow) Thread.Sleep(wait);
            foreach (var o in ops)
            {
                // 메모장 등은 지우기를 늦게 처리한다. 기다리지 않으면 새로 친 글자가 지워진다.
                if (erased && o.Kind != OpKind.Back && wait > 0) { Flush(l); l.Clear(); Thread.Sleep(wait); erased = false; }
                switch (o.Kind)
                {
                    case OpKind.Toggle:
                        want(false); Tap(l, N.VK_HANGUL, 0xF2); Flush(l); l.Clear();
                        // Excel처럼 한영 전환을 늦게 처리하는 프로그램이 있다. 실제로 바뀐 것을 확인한 뒤 다음 글자를 보낸다.
                        han = !han;
                        var t0 = System.Diagnostics.Stopwatch.StartNew(); while (t0.ElapsedMilliseconds < 250 && FocusGuard.ReadHangul(25) != han) Thread.Sleep(2);   // 길어도 0.25초만 기다린다
                        break;
                    case OpKind.Back:
                        want(false);
                        // 자동완성으로 선택된 글자가 있으면 지우기 1회가 그쪽에 쓰인다. 글자 x를 넣었다 지워 개수를 맞춘다.
                        // (빈칸을 쓰면 Office의 '한/영 자동 고침'이 단어가 끝난 줄 알고 끼어든다)
                        if (guardSelection && !guarded) { Tap(l, 'X', 0x2D); Tap(l, N.VK_BACK, 0x0E); }
                        guarded = erased = true; Tap(l, N.VK_BACK, 0x0E);
                        if (focus.Slow) { Flush(l); l.Clear(); Thread.Sleep(settle); }
                        break;
                    case OpKind.Type:
                        if (o.Key.Letter == ' ') { want(false); Tap(l, N.VK_SPACE, 0x39); break; }
                        want(o.Key.Han ? o.Key.Shift : char.IsUpper(o.Key.EnChar) ^ sys);
                        Tap(l, o.Key.Letter - 32, Scan[o.Key.Letter - 'a']);
                        if (focus.Slow) { Flush(l); l.Clear(); Thread.Sleep(settle); }          // 한꺼번에 보내면 자모 순서가 뒤바뀌는 입력칸
                        break;
                    case OpKind.Boundary:
                        want(undo ? boundaryShift : shiftHeld); Put(l, boundary.Vk, boundary.Scan, false, boundary.Ext); if (undo) Put(l, boundary.Vk, boundary.Scan, true, boundary.Ext); break;
                }
            }
            // Shift를 다시 누른 상태로 되돌리기 전에 잠깐 기다린다. Word는 글자를 처리하는 순간의 Shift 상태를 본다.
            if (sh != shiftHeld) { Flush(l); l.Clear(); Thread.Sleep(15); }
            want(shiftHeld);
            Flush(l);
        }

        // ───────── 입력창·한영 상태 확인 (느릴 수 있어 별도 작업으로) ─────────
        void ProbeLoop()
        {
            while (!quit)
            {
                // 아직 확인하지 못한 입력창은 포기하지 않고 다시 확인한다. 처음 1초는 자주, 그 뒤에는 1초마다.
                probe.WaitOne(focusDirty ? 30 : focus.Retry && tries < 10 ? 100 : 1000);
                if (quit) return;
                if (!enabled) continue;
                int st; bool dirty;
                lock (gate) { if (holding) continue; st = stamp; if (focusDirty) tries = 0; dirty = focusDirty || !focus.Safe; focusDirty = false; }
                try
                {
                    if (dirty)
                    {
                        tries++; bool news = true;
                        var f = FocusGuard.Check(set, tries % 5 == 0);
                        lock (gate)
                        {
                            if (st != stamp || holding || focusDirty) { focusDirty = true; continue; }   // 확인하는 사이 상태가 바뀌었다 → 다시
                            if (checkSame && !f.Retry)
                            {
                                checkSame = false;
                                bool excel = f.App.Equals("excel", StringComparison.OrdinalIgnoreCase) && focus.App == f.App;
                                if (!excel && (f.Id == "" || f.Id != lastId)) { cor.Reset(); cor.LockWord(); }
                            }
                            if (f.Safe) lastId = f.Id;
                            news = f.Safe != focus.Safe || f.Reason != focus.Reason || f.App != focus.App; focus = f; guardSelection = f.GuardSelection;
                            if (f.Safe) { cor.SyncMode(f.Hangul); cor.Suspended = false; } else { if (!f.Retry) { cor.Reset(); cor.LockWord(); } cor.Suspended = true; }
                        }
                        if (news) Notify();
                    }
                    else if (focus.Safe)
                    {
                        bool? h = FocusGuard.ReadHangul();
                        lock (gate)
                        {
                            if (st != stamp || holding) continue;
                            if (h == null) focusDirty = true; else if (h.Value != cor.Hangul) { cor.SyncMode(h.Value); }
                        }
                    }
                }
                catch (Exception) { lock (gate) { cor.Suspended = true; focusDirty = true; } Thread.Sleep(200); }
            }
        }
    }
}
