// 교정 두뇌: 키가 하나 들어올 때마다 "그대로 둘지, 바꿔 칠지"를 결정한다.
// 이 파일은 Windows 기능을 쓰지 않는다. 그래서 가상 화면으로 수십만 단어를 자동 시험할 수 있다.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace ChanSmartType.Engine
{
    /// <summary>글자 키 하나. Letter는 항상 소문자, Shift/Caps는 누른 순간의 상태.</summary>
    public struct Key
    {
        public char Letter; public bool Shift, Caps;
        public bool Han;     // 지금 화면에 한글로 표시되어 있는가
        public bool Break;   // 이 키부터 한글 조합이 새로 시작되는가 (앞 글자와 합쳐지지 않음)
        public char EnChar { get { return Shift ^ Caps ? (char)(Letter - 32) : Letter; } }
    }

    public enum OpKind { Toggle, Back, Type, Boundary }
    /// <summary>화면을 고치는 동작 하나. Toggle=한영 전환(조합 중 글자 확정), Back=지우기 1회, Type=글자 키, Boundary=스페이스 등 원래 키</summary>
    public struct Op
    {
        public OpKind Kind; public Key Key;
        public Op(OpKind k) { Kind = k; Key = new Key(); }
        public Op(Key k) { Kind = OpKind.Type; Key = k; }
    }

    public sealed class Rules
    {
        /// <summary>보호 단어. 키=소문자, 값=등록한 표기(ATS, CTTS-801 ...)</summary>
        public Dictionary<string, string> Protected = new Dictionary<string, string>();
        /// <summary>사용자가 취소한 교정. "en:rms" = 영문 rms를 한글로 바꾸지 말 것, "ko:..." = 한글을 영문으로 바꾸지 말 것</summary>
        public HashSet<string> Cancelled = new HashSet<string>();
        /// <summary>개인 오타. 잘못 친 키열 → 바르게 친 키열</summary>
        public Dictionary<string, string> PersonalTypos = new Dictionary<string, string>();
        public bool Early = true, Typo = true, EnToKo = true, KoToEn = true;
    }

    public sealed class Corrector
    {
        sealed class Word
        {
            public List<Key> Keys = new List<Key>();
            public string PrevLabel = "BR";     // 앞 단어 판정
            public bool Manual;                 // 사용자가 직접 정한 단어 → 자동교정 금지
            public bool Toggled;                // 이 단어 직전에 사용자가 한영키를 눌렀다
            public bool[] Before;               // 자동교정하기 전의 한글/영문 표시 상태 (취소용)
            public string BeforeTypo;           // 오타교정 전 키열
            public int Flips;                   // 자동으로 뒤집은 횟수
            public double KoMinusEn;            // 판정 점수 차
            public string Label = "BR";
            public string Longest = "";         // 지우기 전 가장 길었던 키열 (개인 오타 학습용)
            public bool AfterDigits;            // 숫자 바로 뒤 (3개월, 220V)
            public bool ShiftHeld;              // 단어 전체를 Shift를 누른 채 치는 중 (DUSTMQ)
            public bool AfterJoint;             // 하이픈·괄호 바로 뒤
        }

        readonly Classifier cls; public readonly Rules Rules;
        readonly TypoFixer typo;
        Word w = new Word(), prev;             // 지금 단어, 바로 앞 단어
        char prevSep = '\0';                   // 앞 단어와 지금 단어 사이 글자
        bool tokenLocked;                      // 이메일·경로·코드처럼 띄어쓰기 전까지 손대지 않을 상태
        bool lineLocked;                       // '='로 시작한 수식: Enter/Tab 전까지
        bool atLineStart = true, tokenEmpty = true, togglePending;
        string erased;                         // 자동교정됐다가 전부 지워진 단어

        /// <summary>현재 한영 상태. 실제 입력기 상태와 맞춰 주는 것은 호출하는 쪽의 책임이다.</summary>
        public bool Hangul;
        /// <summary>사용자가 취소한 교정을 저장해야 할 때 (방향:키열)</summary>
        public Action<string> OnCancelled;
        /// <summary>개인 오타를 새로 배웠을 때 (잘못, 바름)</summary>
        public Action<string, string> OnTypoLearned;
        /// <summary>교정했을 때 알림 (화면 표시용. 저장하지 않는다)</summary>
        public Action OnCorrected;

        /// <summary>true면 기록만 따라가고 교정하지 않는다. (입력창이 안전한지 확인하는 짧은 순간)</summary>
        public bool Suspended;
        /// <summary>글자를 기억하고 있는가</summary>
        public bool AtWordStart { get { return w.Keys.Count == 0; } }

        /// <summary>단어 앞부분을 놓쳤을 때: 띄어쓰기 전까지 손대지 않는다.</summary>
        public void LockWord() { tokenLocked = true; tokenEmpty = false; }

        /// <summary>실제 입력기의 한영 상태를 확인한 결과를 반영한다.</summary>
        public void SyncMode(bool hangul)
        {
            if (Hangul == hangul) return;
            Hangul = hangul;
            // 막 시작한 단어면 기록을 고쳐 쓰고, 아니면 안전하게 처음부터 다시 본다
            // 입력창 확인을 기다리는 동안(Suspended) 친 글자는 모두 같은 한영 상태로 들어갔으므로 길이와 상관없이 고쳐 쓴다
            if (w.Keys.Count > 0 && (w.Keys.Count <= 2 || Suspended && !w.Manual) && w.Before == null)
                for (int i = 0; i < w.Keys.Count; i++) { var k = w.Keys[i]; k.Han = hangul; k.Break = false; w.Keys[i] = k; }
            else if (w.Keys.Count > 0) { Reset(true); tokenLocked = true; }
        }

        public Corrector(Classifier c, Rules r) { cls = c; Rules = r; typo = new TypoFixer(c); }

        // ───────────────────────── 문자열 만들기 ─────────────────────────
        static string En(List<Key> k) { var sb = new StringBuilder(); foreach (var x in k) sb.Append(x.EnChar); return sb.ToString(); }

        /// <summary>한글로 볼 때의 키열. Caps Lock은 무시하고, Shift는 쌍자음으로 본다.</summary>
        string Ko(List<Key> k)
        {
            var sb = new StringBuilder(); foreach (var x in k) sb.Append(x.Shift ? (char)(x.Letter - 32) : x.Letter);
            string s = sb.ToString();
            // 단어 전체를 Shift를 누른 채 쳤다면(DUSTMQ) 쌍자음이 아니라 대문자를 치려던 것으로 본다.
            if (k.Count >= 2 && k.All(x => x.Shift)) return s.ToLowerInvariant();
            return s;
        }
        static bool AllUpper(string en) { return en.Length >= 2 && en.All(c => c >= 'A' && c <= 'Z'); }

        /// <summary>화면에 보이는 글자. Windows 한국어 입력기의 조합 규칙과 같아야 지울 글자 수가 맞는다.</summary>
        static string Render(List<Key> keys)
        {
            var sb = new StringBuilder(); var run = new StringBuilder();
            foreach (var k in keys)
            {
                if (run.Length > 0 && (!k.Han || k.Break)) { sb.Append(Engine.Hangul.Compose(run.ToString(), true).Text); run.Clear(); }
                if (k.Han) run.Append(k.Shift ? (char)(k.Letter - 32) : k.Letter); else sb.Append(k.EnChar);
            }
            if (run.Length > 0) sb.Append(Engine.Hangul.Compose(run.ToString(), true).Text);
            return sb.ToString();
        }
        /// <summary>시험용: 지금 단어가 화면에 어떻게 보이는지</summary>
        public string CurrentText { get { return Render(w.Keys); } }

        // ───────────────────────── 외부에서 부르는 함수 ─────────────────────────

        /// <summary>커서 이동, 마우스 클릭, 창 전환 등으로 앞 글자를 알 수 없게 됐을 때.</summary>
        public void Reset(bool keepFormula = false)
        {
            w = new Word(); prev = null; prevSep = '\0'; tokenLocked = false; tokenEmpty = true; erased = null; togglePending = false;
            if (!keepFormula) { lineLocked = false; atLineStart = true; }
        }

        /// <summary>사용자가 한영키를 직접 눌렀을 때.</summary>
        public void UserToggle()
        {
            Hangul = !Hangul; togglePending = true; composing = false;   // 한영키를 누르면 조합 중 글자가 확정된다
            if (w.Keys.Count > 0) w.Manual = true;       // 단어 중간에 직접 바꾸면 그 단어는 사용자 뜻대로 둔다
        }

        /// <summary>글자 키. null이면 그대로 통과, 아니면 그 키를 막고 대신 실행할 동작 목록.</summary>
        public List<Op> Letter(char letter, bool shift, bool caps)
        {
            if (w.Keys.Count == 0)
            {
                w.PrevLabel = prev != null && prevSep == ' ' ? prev.Label : "BR";
                w.Toggled = togglePending;
                if (erased != null && togglePending) w.Manual = true;   // 지우고 한영키를 누른 뒤 다시 치는 중 → 취소 의사
            }
            var k = new Key { Letter = letter, Shift = shift, Caps = caps, Han = Hangul };
            if (w.Keys.Count > 0)
            {
                var last = w.Keys[w.Keys.Count - 1];
                k.Break = togglePending || pendingBreak || last.Han != k.Han;
            }
            togglePending = false; pendingBreak = false; tokenEmpty = false; atLineStart = false;
            bool drop = w.ShiftHeld && shift && Hangul;     // 이미 한글로 바꾼 뒤에도 Shift를 계속 누르고 있다 → 쌍자음이 아니다
            if (!shift) w.ShiftHeld = false;
            if (drop) k.Shift = false;
            w.Keys.Add(k); composing = k.Han;
            if (w.Keys.Count > w.Longest.Length) w.Longest = Ko(w.Keys);
            if (Suspended || tokenLocked || lineLocked || w.Manual || !Rules.Early || w.AfterDigits || w.AfterJoint || w.Keys.Count > 40) return Pass(k, drop);

            bool? target = JudgeEarly();
            if (target == null) return Pass(k, drop);
            LastNotOnScreen = true;      // 방금 누른 키는 아직 화면에 나가지 않았다
            try { return Rewrite(Enumerable.Repeat(target.Value, w.Keys.Count).ToArray(), null, false, true); }
            finally { LastNotOnScreen = false; }
        }
        // 보통은 그대로 통과. Shift를 떼고 쳐야 할 때만 대신 쳐 준다.
        static List<Op> Pass(Key k, bool drop)
        { return drop && Engine.Hangul.ShiftKeys.IndexOf((char)(k.Letter - 32)) >= 0 ? new List<Op> { new Op(k) } : null; }
        // 화면의 마지막 글자가 몇 번째 키부터 시작되는지
        static int LastCharStart(List<Key> keys)
        {
            string full = Render(keys), head = full.Substring(0, full.Length - 1), tail = full.Substring(full.Length - 1);
            for (int i = 0; i < keys.Count; i++) if (Render(keys.GetRange(0, i)) == head && Render(keys.GetRange(i, keys.Count - i)) == tail) return i;
            return 0;
        }
        bool pendingBreak;      // 다음 글자부터 조합이 새로 시작됨
        bool composing;         // 마지막 한글이 아직 조합 중(밑줄 상태)
        bool LastNotOnScreen;

        /// <summary>
        /// 스페이스·문장부호·숫자·Enter처럼 단어를 끝내는 키. c는 입력될 글자('\n'=Enter, '\t'=Tab).
        /// 반환된 동작 목록 끝에는 그 키 자신(Boundary)이 들어 있다.
        /// </summary>
        public List<Op> Boundary(char c)
        {
            List<Op> ops = null;
            bool white = c == ' ' || c == '\n' || c == '\t', digit = c >= '0' && c <= '9';
            bool had = w.Keys.Count > 0;
            if (had && !Suspended && !tokenLocked && !lineLocked)
            {
                if ("@\\_".IndexOf(c) >= 0 && w.Before != null && !w.Before.Any(x => x))
                {
                    // 이메일 아이디·경로를 한글로 바꿔 버린 경우: 원래 영문으로 되돌린다
                    ops = Rewrite(new bool[w.Keys.Count], null, true);
                }
                else ops = FinishWord(c, digit);
            }
            bool wasEn = had && !w.Keys[w.Keys.Count - 1].Han;

            // 띄어쓰기 전까지 보호할지 결정
            if (!tokenLocked)
            {
                if (tokenEmpty && atLineStart && c == '=') lineLocked = true;                      // Excel 수식
                else if ("@\\_={}$#`|^".IndexOf(c) >= 0) tokenLocked = true;                // 이메일·경로·코드
                else if (":/.+".IndexOf(c) >= 0 && (wasEn || (tokenEmpty && c != '.'))) tokenLocked = true;  // http:, C:, naver.com
                else if (c == '-' && wasEn && AllUpper(En(w.Keys))) tokenLocked = true;            // CTTS-801, ACD-A
                else if (digit && wasEn) tokenLocked = true;                                       // RS485
            }
            LearnFromWord();
            if (had) { prev = w; prevSep = c; } else { prevSep = '\0'; prev = null; }
            var carry = white ? new Word() : new Word { AfterDigits = digit, AfterJoint = "-(".IndexOf(c) >= 0 && had };
            w = carry; erased = had ? null : erased; tokenEmpty = false;
            if (white) { tokenLocked = false; tokenEmpty = true; }
            else atLineStart = false;
            if (c == ' ') atLineStart = false;
            if (c == '\n' || c == '\t') { lineLocked = false; atLineStart = true; prev = null; prevSep = '\0'; }
            if (ops != null) ops.Add(new Op(OpKind.Boundary));
            return ops;
        }

        /// <summary>지우기 키. 화면과 기록을 똑같이 맞춘다.</summary>
        public void Backspace()
        {
            if (w.Keys.Count == 0)
            {
                // "회사 " 까지 친 뒤 띄어쓰기를 지우고 조사를 붙이는 경우: 앞 단어를 다시 이어 간다
                if (prev != null && prevSep == ' ' && !w.AfterDigits) { w = prev; prev = null; prevSep = '\0'; pendingBreak = true; composing = false; tokenEmpty = false; }
                else Reset(true);
                return;
            }
            var last = w.Keys[w.Keys.Count - 1];
            if (!last.Han) w.Keys.RemoveAt(w.Keys.Count - 1);
            else if (composing && !pendingBreak)
            {
                // 조합 중인 글자는 자모 하나씩 지워진다
                int before = Render(w.Keys).Length, st = LastCharStart(w.Keys);
                var b = w.Keys[st]; b.Break = st > 0; w.Keys[st] = b;      // 앞 글자는 이미 확정되어 다시 합쳐지지 않는다
                w.Keys.RemoveAt(w.Keys.Count - 1);
                if (w.Keys.Count == 0 || Render(w.Keys).Length < before) { composing = false; pendingBreak = true; }
            }
            else
            {
                // 이미 확정된 글자는 한 글자가 통째로 지워진다
                string full = Render(w.Keys); string want = full.Substring(0, full.Length - 1);
                do w.Keys.RemoveAt(w.Keys.Count - 1); while (w.Keys.Count > 0 && Render(w.Keys) != want);
                pendingBreak = true;
            }
            if (w.Keys.Count == 0)
            {
                if (w.Before != null || w.BeforeTypo != null) erased = w.Longest;
                string longest = w.Longest;
                w = new Word { AfterDigits = w.AfterDigits, AfterJoint = w.AfterJoint, Longest = longest };
                pendingBreak = false;
            }
        }

        /// <summary>방금 한 자동교정을 취소한다(Shift 두 번). 취소할 것이 없으면 null.</summary>
        public List<Op> Undo()
        {
            Word t = w.Keys.Count > 0 ? w : prev;
            if (t == null || (t.Before == null && t.BeforeTypo == null)) return null;
            bool past = t != w;
            if (past && (prevSep == '\0' || prevSep == '\n' || prevSep == '\t' || w.AfterDigits && w.Keys.Count > 0)) return null;
            List<Op> ops;
            if (t.BeforeTypo != null)
            {
                Learn("typo:" + Ko(t.Keys) + "<" + t.BeforeTypo);
                Learn("typo:" + t.BeforeTypo);
                var old = t.BeforeTypo; t.BeforeTypo = null;
                ops = Replace(t, FromKo(old, true), past ? 1 : 0);
            }
            else
            {
                var flags = t.Before; t.Before = null;
                Learn((flags[0] ? "ko:" : "en:") + En(t.Keys).ToLowerInvariant());
                if (flags.Length < t.Keys.Count) flags = flags.Concat(Enumerable.Repeat(flags[flags.Length - 1], t.Keys.Count - flags.Length)).ToArray();
                ops = Replace(t, WithFlags(t.Keys, flags), past ? 1 : 0);
            }
            t.Manual = true; t.Label = t.Keys[t.Keys.Count - 1].Han ? "KO" : "EN";
            if (past) { ops.Add(new Op(OpKind.Boundary)); }
            return ops;
        }
        /// <summary>취소할 교정이 띄어쓰기 앞 단어라면 그 구분 글자</summary>
        public char UndoSeparator { get { return w.Keys.Count > 0 ? '\0' : prevSep; } }

        // ───────────────────────── 판정 ─────────────────────────

        // 입력 도중 판정. 확신이 높을 때만 목표 상태(true=한글)를 돌려준다.
        bool? JudgeEarly()
        {
            int n = w.Keys.Count;
            if (n < 3) return null;
            bool han = w.Keys[n - 1].Han;
            if (w.Keys.Any(x => x.Han != han)) return null;
            if (han ? !Rules.KoToEn : !Rules.EnToKo) return null;
            string en = En(w.Keys), ko = Ko(w.Keys), low = en.ToLowerInvariant();
            if (Blocked(han, low)) return null;
            if (!han)
            {
                // 보호 단어를 치는 중일 수 있으면 기다린다
                foreach (var p in Rules.Protected.Keys) if (p.StartsWith(low, StringComparison.Ordinal)) return null;
                if (AllUpper(en) && n < 5) return null;                     // 짧은 대문자는 약어일 수 있으니 단어 끝까지 본다
            }
            var d = cls.Decide(ko, en, w.PrevLabel, false);
            double need = n == 3 ? Tuning.Early3 : n == 4 ? Tuning.Early4 : Tuning.Early5;
            if (w.Toggled) need += 3;                                       // 방금 한영키를 직접 눌렀다면 더 신중하게
            if (w.Flips > 0) need = Math.Max(need, 9);                      // 한 번 뒤집은 단어를 다시 뒤집으려면 아주 확실해야 한다
            if (w.Flips > 1) return null;
            if (!han)
            {
                if (d.Label != Label.Ko || d.Margin < need) return null;
                var c = Engine.Hangul.Compose(ko);
                if (c.Lone > 1 || (c.Lone == 1 && !Engine.Hangul.IsConsonant(c.Text[c.Text.Length - 1]))) return null;
                return true;
            }
            if (d.KoMinusEn > -(need + Tuning.EarlyKoExtra)) return null;
            if (d.Label == Label.Mix && d.Margin > 1) return null;          // "ATS를"처럼 영어+조사일 수 있으면 단어 끝에서 판단
            return false;
        }

        bool Blocked(bool han, string low) { return Rules.Cancelled.Contains((han ? "ko:" : "en:") + low); }

        // 단어가 끝났을 때의 최종 판정
        List<Op> FinishWord(char c, bool digit)
        {
            int n = w.Keys.Count;
            string en = En(w.Keys), ko = Ko(w.Keys), low = en.ToLowerInvariant();
            bool han = w.Keys[n - 1].Han, uniform = w.Keys.All(x => x.Han == han), upper = AllUpper(en);
            if (w.Manual) { w.Label = han ? "KO" : "EN"; return null; }
            if (Blocked(han, low) || !uniform || n > 40) { w.Label = han ? "KO" : "EN"; return null; }

            // 1) 보호 단어와 똑같으면 영문으로 확정
            string shown;
            if (Rules.Protected.TryGetValue(low, out shown))
            {
                w.Label = "EN";
                bool cleanSyllables = Engine.Hangul.Compose(ko).Lone == 0;
                bool wasHan = w.Before != null && w.Before.All(x => x) && !w.Keys.Any(x => x.Shift || x.Caps);
                if (!han) return wasHan && en != shown && shown.Length == n ? Rewrite(new bool[n], shown, false) : null;   // ats → ATS
                if (cleanSyllables && !upper) { w.Label = "KO"; return null; }        // 한글 상태의 rms는 "근"
                if (!Rules.KoToEn) return null;
                return Rewrite(new bool[n], shown.Length == n && shown.ToLowerInvariant() == low && !w.Keys.Any(x => x.Shift || x.Caps) ? shown : null, false);
            }
            // 2) 보호 단어 + 조사 (ATS를, PLC에서)
            for (int i = n - 1; i >= 2; i--)
            {
                if (!Rules.Protected.TryGetValue(low.Substring(0, i), out shown)) continue;
                string tail = ko.Substring(i);
                bool caseSame = en.Substring(0, i) == shown;
                if (!Particles.Contains(tail) || (!caseSame && Engine.Hangul.Compose(ko.Substring(0, i)).Lone == 0)) continue;
                w.Label = "MIX";
                var f = new bool[n]; for (int k = i; k < n; k++) f[k] = true;
                if (han ? !Rules.KoToEn : !Rules.EnToKo) return null;
                return Rewrite(f, caseSame || w.Keys.Any(x => x.Shift || x.Caps) ? null : shown, false);
            }

            var d = cls.Decide(ko, en, w.PrevLabel, true);
            var comp = Engine.Hangul.Compose(ko);
            w.KoMinusEn = d.KoMinusEn;
            double need = w.Toggled ? 4 : w.Flips > 0 ? 2 : 0;
            if (w.AfterJoint) need += 3;
            if (n == 2 && !han) need += 2;
            if (n == 1 && han && prev != null && prevSep == ' ' && prev.Label == "EN" && (low == "a" || low == "i")) { w.Label = "EN"; return Rewrite(new bool[1], null, false); }
            if (n == 1) { w.Label = han ? "KO" : "EN"; return null; }                  // 한 글자는 근거가 부족하다

            if (!han)
            {
                w.Label = "EN";
                if (!Rules.EnToKo) return null;
                bool particle = d.Split > 0 && Particles.Contains(ko.Substring(d.Split));
                if (d.Label == Label.Mix && (particle || (d.Margin > 4 && !upper && d.Split > 3)) && d.Margin >= need + Tuning.FinalMix && !w.AfterDigits && !(digit || c == '-'))
                {
                    var f = new bool[n]; for (int k = d.Split; k < n; k++) f[k] = true;
                    w.Label = "MIX"; return Rewrite(f, null, false);
                }
                if (d.Label != Label.Ko || d.Margin < need + Tuning.FinalKo) { return null; }
                bool emoticon = comp.Lone == comp.Text.Length;
                if (comp.Lone > 0 && !emoticon) need += 4;
                if (upper)
                {
                    // 등록되지 않은 대문자: 한글 의도가 확실할 때만
                    bool capsContext = prev != null && prevSep == ' ' && prev.Label == "KO" && AllUpper(En(prev.Keys));
                    if (comp.Lone > 0 || comp.ShiftBad > 0) return null;
                    if (digit || c == '-') return null;                                 // 모델명·부품번호
                    if (n <= 3 && !capsContext) return null;
                    if (n == 4 && !capsContext && (cls.Ko.Count(ko) <= 0 || d.Margin < 5)) return null;
                }
                if (digit) need += 8;
                if (w.AfterDigits && (Units.Contains(low) || (cls.Ko.Count(ko) <= 0 && n < 4))) return null;
                if (w.AfterDigits) need += 1;
                if (d.Margin < need + Tuning.FinalKo) return null;
                w.Label = "KO";
                var flags = Enumerable.Repeat(true, n).ToArray();
                string fixedKo = FixTypo(ko);
                if (fixedKo != null) return ReplaceTypo(ko, fixedKo);
                return Rewrite(flags, null, false, true);
            }

            // 한글 상태로 친 단어
            w.Label = "KO";
            if (!Rules.KoToEn) return null;
            if (w.AfterDigits && Units.Contains(low) && comp.Lone > 0) { w.Label = "EN"; return Rewrite(new bool[n], Units.Proper(low), false); }
            if (d.Label == Label.En && d.Margin >= need + Tuning.FinalEn)
            {
                bool known = cls.En.Count(en) + cls.En.Count(low) > 0;
                // 한글로도 완전한 글자이고 영어 사전에 없으면 이름·신조어일 수 있으니 건드리지 않는다
                if (comp.Lone == 0 && !known) return KoTypo(ko);
                if (comp.Lone == 0 && d.Margin < 3) return null;
                w.Label = "EN"; return Rewrite(new bool[n], null, false, true);
            }
            if (d.Label == Label.Mix && d.Margin >= need + Tuning.FinalEn + 1 && d.Split > 0 && (comp.Lone > 0 || d.Margin > 6))
            {
                var f = new bool[n]; for (int k = d.Split; k < n; k++) f[k] = true;
                w.Label = "MIX"; return Rewrite(f, null, false);
            }
            return KoTypo(ko);
        }

        List<Op> KoTypo(string ko)
        {
            string fx = FixTypo(ko);
            return fx == null ? null : ReplaceTypo(ko, fx);
        }
        string FixTypo(string ko)
        {
            if (!Rules.Typo || w.Keys.Any(x => x.Break)) return null;
            string mine;
            if (Rules.Cancelled.Contains("typo:" + ko)) return null;
            if (Rules.PersonalTypos.TryGetValue(ko, out mine)) return mine;
            return typo.Suggest(ko);
        }

        // ───────────────────────── 화면 고치기 ─────────────────────────

        static List<Key> WithFlags(List<Key> src, bool[] han)
        {
            var l = new List<Key>();
            for (int i = 0; i < src.Count; i++) { var k = src[i]; k.Han = han[i]; k.Break = false; l.Add(k); }
            return l;
        }
        static List<Key> FromKo(string ko, bool han)
        {
            return ko.Select(c => new Key { Letter = char.ToLowerInvariant(c), Shift = c >= 'A' && c <= 'Z', Han = han }).ToList();
        }

        // 지금 단어의 한글/영문 상태를 바꾼다. shown이 있으면 영문 부분을 그 대소문자로 바꾼다.
        List<Op> Rewrite(bool[] han, string shown, bool undo, bool withPrev = false)
        {
            if (!undo && shown == null && w.Keys.Select(k => k.Han).SequenceEqual(han)) return null;
            var old = w.Keys.Select(k => k.Han).ToArray();
            var target = WithFlags(w.Keys, han);
            bool dropShift = target.Count >= 2 && target.All(x => x.Shift);
            if (dropShift && han[0]) w.ShiftHeld = true;
            for (int i = 0; i < target.Count; i++)
            {
                var k = target[i];
                if (k.Han && (dropShift || Engine.Hangul.ShiftKeys.IndexOf((char)(k.Letter - 32)) < 0)) k.Shift = false;   // DUSTMQ → 연습
                if (!k.Han && shown != null && i < shown.Length) { k.Shift = shown[i] >= 'A' && shown[i] <= 'Z'; k.Caps = false; }
                target[i] = k;
            }
            List<Op> ops;
            bool toHan = target[0].Han;
            if (withPrev && !undo && CanFixPrev(toHan))
            {
                // 앞 단어도 애매해서 놔두었는데 이번 단어가 확정됐다 → 앞 단어까지 함께 고친다
                var pk = WithFlags(prev.Keys, Enumerable.Repeat(toHan, prev.Keys.Count).ToArray());
                prev.Before = prev.Keys.Select(k => k.Han).ToArray();
                ops = new List<Op>(); mode_ = Hangul;
                Erase(ops, w.Keys, 0); ops.Add(new Op(OpKind.Back));      // 단어와 그 앞 띄어쓰기를 지우고
                Erase(ops, prev.Keys, 0, true);
                TypeKeys(ops, pk);
                ops.Add(new Op(new Key { Letter = ' ' }));
                TypeKeys(ops, target);
                prev.Keys = pk; prev.Label = toHan ? "KO" : "EN"; w.Keys = target; Hangul = mode_;
            }
            else ops = Replace(w, target, 0);
            composing = w.Keys[w.Keys.Count - 1].Han;
            if (!undo) { w.Before = w.Before ?? old; w.Flips++; if (OnCorrected != null) OnCorrected(); }
            else { w.Before = null; w.Manual = true; }
            return ops;
        }

        // 앞 단어를 지금 단어와 같은 언어로 바꿔도 되는가
        bool CanFixPrev(bool toHan)
        {
            if (prev == null || prevSep != ' ' || prev.Manual || prev.Before != null || prev.BeforeTypo != null || prev.AfterDigits || prev.AfterJoint) return false;
            if (prev.Keys.Any(k => k.Han == toHan || k.Break)) return false;
            string en = En(prev.Keys), low = en.ToLowerInvariant(), ko = Ko(prev.Keys);
            if (Rules.Protected.ContainsKey(low) || Blocked(!toHan, low)) return false;
            if (!toHan) return prev.Keys.Count == 1 ? low == "a" || low == "i" : prev.Keys.Count <= 3 && prev.KoMinusEn < Tuning.PrevToEn && cls.En.Count(low) > 0;
            if (prev.Keys.Count < 2 || prev.Keys.Count > 3 && !AllUpper(en) || Engine.Hangul.Compose(ko).Lone > 0 || cls.Ko.Count(ko) <= 0) return false;
            if (AllUpper(en)) return AllUpper(En(w.Keys)) && prev.KoMinusEn > -2;      // 둘 다 대문자로 쳤을 때만
            return !prev.Keys.Any(k => k.Shift && Engine.Hangul.ShiftKeys.IndexOf((char)(k.Letter - 32)) < 0) && prev.KoMinusEn > -Tuning.PrevContext;
        }

        List<Op> ReplaceTypo(string ko, string fixedKo)
        {
            var target = FromKo(fixedKo, true);
            w.BeforeTypo = ko;
            var ops = Replace(w, target, 0);
            if (OnCorrected != null) OnCorrected();
            return ops;
        }

        bool mode_;
        // 단어 t의 화면 글자를 지우고 target으로 다시 친다. after = 단어 뒤에 이미 입력된 글자 수(띄어쓰기)
        List<Op> Replace(Word t, List<Key> target, int after)
        {
            var ops = new List<Op>(); mode_ = Hangul;
            // 영문 앞부분이 그대로 남는다면 지우지 않는다 (Slack + 에서)
            int keep = 0;
            if (after == 0) while (keep < t.Keys.Count - 1 && keep < target.Count && !t.Keys[keep].Han && !target[keep].Han && t.Keys[keep].EnChar == target[keep].EnChar) keep++;
            if (after > 0) { for (int i = 0; i < after; i++) ops.Add(new Op(OpKind.Back)); Erase(ops, t.Keys, keep, true); }
            else Erase(ops, t.Keys, keep);
            TypeKeys(ops, target.Skip(keep).ToList());
            t.Keys = target; Hangul = mode_; composing = after == 0 && target[target.Count - 1].Han;
            if (after == 0) { pendingBreak = false; togglePending = false; }
            return ops;
        }

        void Erase(List<Op> ops, List<Key> keys, int keep, bool committed = false)
        {
            var on = LastNotOnScreen && !committed ? keys.Take(keys.Count - 1).ToList() : keys;
            if (on.Count > 0 && on[on.Count - 1].Han && !committed) { ops.Add(new Op(OpKind.Toggle)); mode_ = !mode_; }   // 조합 중 글자를 확정시켜야 한 글자씩 지워진다
            int count = Render(on).Length - keep;
            for (int i = 0; i < count; i++) ops.Add(new Op(OpKind.Back));
        }
        void TypeKeys(List<Op> ops, List<Key> keys)
        {
            foreach (var k in keys)
            {
                if (k.Han != mode_) { ops.Add(new Op(OpKind.Toggle)); mode_ = k.Han; }
                ops.Add(new Op(k));
            }
        }

        // ───────────────────────── 학습 ─────────────────────────
        void Learn(string item) { if (Rules.Cancelled.Add(item) && OnCancelled != null) OnCancelled(item); }

        void LearnFromWord()
        {
            if (w.Keys.Count == 0) return;
            string ko = Ko(w.Keys), low = En(w.Keys).ToLowerInvariant();
            bool han = w.Keys[w.Keys.Count - 1].Han;
            // 자동교정된 단어를 지우고, 한영키를 눌러 같은 키를 다시 쳤다 = 교정 취소
            if (erased != null && w.Manual && erased.ToLowerInvariant() == low) Learn((han ? "ko:" : "en:") + low);
            // 스스로 고친 인접 키 오타를 기억한다
            else if (Rules.Typo && han && w.BeforeTypo == null && w.Longest.Length >= 4 && ko.Length >= 4 && w.Longest != ko && typo.IsPersonalTypo(w.Longest, ko)
                     && !Rules.PersonalTypos.ContainsKey(w.Longest) && OnTypoLearned != null) OnTypoLearned(w.Longest, ko);
        }
    }

    /// <summary>확신도 기준값. 공개 말뭉치 시험 결과로 정했다.</summary>
    public static class Tuning
    {
        public static double Early3 = 7, Early4 = 5, Early5 = 4, EarlyKoExtra = 2;
        public static double FinalKo = 1, FinalMix = 1.5, FinalEn = 1.5, PrevContext = 3, PrevToEn = 3;
    }

    /// <summary>숫자 뒤에 붙는 단위</summary>
    static class Units
    {
        static readonly Dictionary<string, string> U = ("V A W kV mV mA kA kW MW kVA MVA kVar kWh Wh Ah mAh Hz kHz MHz GHz mm cm m km kg g mg t ms s sec min h MB GB TB KB Mbps "
            + "P AF AT Pa kPa MPa bar rpm dB lx VA VAC VDC AC DC ohm nF uF mF mH uH bit byte px pt EA ea SQ sq Nm").Split(' ')
            .GroupBy(x => x.ToLowerInvariant()).ToDictionary(g => g.Key, g => g.First());
        public static bool Contains(string low) { return U.ContainsKey(low); }
        public static string Proper(string low) { return U[low]; }
    }

    /// <summary>영문 약어 뒤에 붙는 조사·어미</summary>
    static class Particles
    {
        static readonly HashSet<string> P = new HashSet<string>(("은 는 이 가 을 를 의 에 와 과 도 만 로 으로 에서 에게 한테 부터 까지 보다 처럼 마다 이나 나 이랑 랑 하고 에는 에도 에만 에서는 에서도 에서의 "
            + "으로는 으로도 로는 로도 로서 로써 으로서 으로써 라고 이라고 이라는 라는 이란 란 인 인데 입니다 이다 이며 이고 고 며 인지 일 이면 면 이라 라 이라면 라면 용 형 식 용은 용으로 용의 형은 "
            + "들 들은 들이 들을 들의 만의 만을 만은 만이 까지는 까지의 부터는 와의 과의 와는 과는 및 이에요 예요 이었다 였다 등 등의 등을 등은").Split(' ').Select(Hangul.ToKeys));
        public static bool Contains(string keys) { return P.Contains(keys); }
    }
}
