// 한국어/영어/영어+조사 확률 판정기.
// 원본: jaeheeko/auto-hanyoung-ime (MIT, Copyright (c) 2026 Jerry Ko) Sources/Engine/*.swift 를 C#으로 옮긴 것.
// 바꾼 점: 한글용 키열과 영문용 키열을 따로 받는다. (Caps Lock 대문자와 Shift 쌍자음을 구분하기 위해)
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace ChanSmartType.Engine
{
    /// <summary>판정 결과: 한국어 / 영어 / 영어 뒤에 한글 조사(Slack에서)</summary>
    public enum Label { Ko = 0, En = 1, Mix = 2 }

    /// <summary>글자열을 64비트 숫자로 요약(FNV-1a). 모델 파일의 단어는 이 숫자로만 저장되어 있다.</summary>
    static class Fnv
    {
        public const ulong Offset = 0xCBF29CE484222325UL, Prime = 0x100000001B3UL;
        public static ulong Feed(ulong h, char c)
        {
            unchecked
            {
                if (c < 0x80) return (h ^ c) * Prime;
                foreach (byte b in Encoding.UTF8.GetBytes(new[] { c })) h = (h ^ b) * Prime;
                return h;
            }
        }
        public static ulong Hash(string s) { ulong h = Offset; foreach (char c in s) h = Feed(h, c); return h; }
        public static ulong Hash(char[] s, int from, int to) { ulong h = Offset; for (int i = from; i < to; i++) h = Feed(h, s[i]); return h; }
    }

    /// <summary>글자 n-gram 언어모델. "이 글자 다음에 저 글자가 올 확률"을 앞 글자들을 보고 계산한다.</summary>
    public sealed class CharLM
    {
        const char Bos = '\u0002', Eos = '\u0003';     // 단어 시작과 끝 표시
        public readonly int Order;
        double vsize = 1;
        // 큰 모델: 정렬된 배열에서 이진 탐색
        ulong[] ctxKeys, folKeys; double[] ctxTotals; uint[] ctxTypes; float[] folVals;
        // 작은 모델(조사·어미): 사전에 직접 저장
        Dictionary<ulong, double> cnt, tot, typ;

        public CharLM(int order) { Order = order; }

        internal CharLM(ModelReader r)
        {
            r.Align8();
            Order = (int)r.U32(); vsize = r.U32();
            int nCtx = (int)r.U32(), nFol = (int)r.U32();
            ctxKeys = r.Array<ulong>(nCtx, 8); ctxTotals = r.Array<double>(nCtx, 8); ctxTypes = r.Array<uint>(nCtx, 4);
            r.Align8();
            folKeys = r.Array<ulong>(nFol, 8); folVals = r.Array<float>(nFol, 4);
        }

        public void Train(IDictionary<string, double> words)
        {
            cnt = new Dictionary<ulong, double>(); tot = new Dictionary<ulong, double>(); typ = new Dictionary<ulong, double>();
            var vocab = new HashSet<char>();
            foreach (var kv in words)
            {
                char[] s = Pad(kv.Key, true);
                for (int i = Order - 1; i < s.Length; i++)
                {
                    vocab.Add(s[i]);
                    for (int k = 0; k < Order; k++)
                    {
                        ulong h = Fnv.Hash(s, i - k, i), f = Fnv.Feed(Fnv.Feed(h, '\0'), s[i]);
                        double old;
                        if (!cnt.TryGetValue(f, out old)) { double t; typ.TryGetValue(h, out t); typ[h] = t + 1; }
                        cnt[f] = old + kv.Value;
                        double tt; tot.TryGetValue(h, out tt); tot[h] = tt + kv.Value;
                    }
                }
            }
            vsize = vocab.Count + 1;
        }

        char[] Pad(string w, bool eos)
        {
            var s = new char[Order - 1 + w.Length + (eos ? 1 : 0)];
            for (int i = 0; i < Order - 1; i++) s[i] = Bos;
            w.CopyTo(0, s, Order - 1, w.Length);
            if (eos) s[s.Length - 1] = Eos;
            return s;
        }

        double Prob(char[] s, int pos)
        {
            double p = 1.0 / vsize;                         // 아무 정보가 없을 때의 확률에서 시작
            for (int k = 0; k <= Order - 1; k++)            // 앞 글자를 0개, 1개, 2개... 보며 점점 정밀하게
            {
                ulong h = Fnv.Hash(s, pos - k, pos), f = Fnv.Feed(Fnv.Feed(h, '\0'), s[pos]);
                double total, types, c;
                if (ctxKeys != null)
                {
                    int i = System.Array.BinarySearch(ctxKeys, h);
                    if (i < 0) break;
                    total = ctxTotals[i]; types = ctxTypes[i];
                    int j = System.Array.BinarySearch(folKeys, f);
                    c = j >= 0 ? folVals[j] : 0;
                }
                else
                {
                    if (!tot.TryGetValue(h, out total)) break;
                    types = typ[h]; cnt.TryGetValue(f, out c);
                }
                p = (c + types * p) / (total + types);
            }
            return p;
        }

        /// <summary>단어의 로그 확률. eos=false면 "아직 입력 중인 앞부분"으로 본다.</summary>
        public double LogProb(string w, bool eos)
        {
            char[] s = Pad(w, eos);
            double lp = 0;
            for (int i = Order - 1; i < s.Length; i++) lp += Math.Log(Prob(s, i));
            return lp;
        }
    }

    /// <summary>단어 사전(빈도)과 글자 n-gram을 섞은 단어 확률.</summary>
    public sealed class WordModel
    {
        public readonly CharLM Lm;
        readonly ulong[] keys; readonly float[] vals;
        readonly Dictionary<ulong, double> overlay = new Dictionary<ulong, double>();   // 추가로 배운 단어
        readonly double lam, foldWeight; readonly bool caseFold;
        double total;

        internal WordModel(CharLM lm, ModelReader r, double lam, bool caseFold, double foldWeight)
        {
            Lm = lm; r.Align8();
            int n = (int)r.U32(); r.U32(); total = r.F64();
            keys = r.Array<ulong>(n, 8); vals = r.Array<float>(n, 4);
            this.lam = lam; this.caseFold = caseFold; this.foldWeight = foldWeight;
        }

        public void Add(string w, double c)
        {
            ulong h = Fnv.Hash(w); double o; overlay.TryGetValue(h, out o); overlay[h] = o + c; total += c;
        }

        /// <summary>사전에 있는 빈도. 없으면 0.</summary>
        public double Count(string w)
        {
            ulong h = Fnv.Hash(w); int i = System.Array.BinarySearch(keys, h);
            double o; overlay.TryGetValue(h, out o);
            return (i >= 0 ? vals[i] : 0) + o;
        }

        double Prob(string w, bool eos)
        {
            double png = Math.Exp(Lm.LogProb(w, eos));
            return eos ? lam * Count(w) / total + (1 - lam) * png : png;
        }

        public double LogProb(string w, bool eos)
        {
            double p = Prob(w, eos);
            if (caseFold)
            {
                string low = w.ToLowerInvariant();
                if (low != w) p = Math.Max(p, foldWeight * Prob(low, eos));   // 대문자 영어는 소문자형으로도 찾아본다
            }
            return Math.Log(p);
        }
    }

    /// <summary>모델 파일을 앞에서부터 차례로 읽는다.</summary>
    sealed class ModelReader
    {
        readonly byte[] d; int o;
        public ModelReader(byte[] data) { d = data; }
        public void Align8() { o = (o + 7) & ~7; }
        public uint U32() { uint v = BitConverter.ToUInt32(d, o); o += 4; return v; }
        public double F64() { double v = BitConverter.ToDouble(d, o); o += 8; return v; }
        public byte[] Bytes(int n) { var b = new byte[n]; Buffer.BlockCopy(d, o, b, 0, n); o += n; return b; }
        public T[] Array<T>(int n, int size) { var a = new T[n]; Buffer.BlockCopy(d, o, a, 0, n * size); o += n * size; return a; }
    }

    public sealed class Decision
    {
        public Label Label;
        public double[] Scores = new double[3];   // Label 순서대로의 로그 점수
        public int Split = -1;                    // Mix일 때 영어가 끝나는 위치
        /// <summary>한국어 점수 - 영어 점수. 양수면 한국어 쪽.</summary>
        public double KoMinusEn { get { return Scores[0] - Scores[1]; } }
        /// <summary>1위와 2위의 점수 차. 클수록 확신도가 높다.</summary>
        public double Margin;
    }

    public sealed class Classifier
    {
        public WordModel Ko, En;
        CharLM suffixLM; HashSet<char> suffixSyll = new HashSet<char>();
        double lonePenalty, shiftPenalty, mixPenalty, suffixLambda, suffixOov, shortMinCount, shortPenalty, jamoMass, runAttach, repeatDecay, jamoTotal;
        int maxSuffix, shortMaxLen;
        Dictionary<string, double> jamoLex = new Dictionary<string, double>();
        readonly Dictionary<string, double[]> prior = new Dictionary<string, double[]>();

        public static Classifier Load(string path)
        {
            byte[] raw = File.ReadAllBytes(path);
            if (raw[0] == 0x1F && raw[1] == 0x8B)      // 용량을 줄이려고 gzip으로 압축한 파일이면 푼다
                using (var z = new System.IO.Compression.GZipStream(new MemoryStream(raw), System.IO.Compression.CompressionMode.Decompress))
                using (var o = new MemoryStream(30000000)) { z.CopyTo(o); raw = o.ToArray(); }
            var r = new ModelReader(raw);
            if (Encoding.ASCII.GetString(r.Bytes(4)) != "HYM1") throw new InvalidDataException("모델 파일 형식이 다릅니다");
            var head = (Dictionary<string, object>)MiniJson.Parse(Encoding.UTF8.GetString(r.Bytes((int)r.U32())));
            var p = (Dictionary<string, object>)head["params"];
            Func<string, double, double> num = (k, dv) => p.ContainsKey(k) ? Convert.ToDouble(p[k]) : dv;
            var c = new Classifier
            {
                lonePenalty = num("lone_penalty", 4), shiftPenalty = num("shift_penalty", 6), mixPenalty = num("mix_penalty", 3),
                suffixLambda = num("suffix_lambda", .7), suffixOov = num("suffix_oov_penalty", 8), shortMinCount = num("short_prefix_min_count", 5),
                shortPenalty = num("short_prefix_penalty", 8), jamoMass = num("jamo_mass", .01), runAttach = num("run_attach_prob", .02),
                repeatDecay = num("repeat_decay", .3), maxSuffix = (int)num("max_suffix", 24), shortMaxLen = (int)num("short_prefix_max_len", 3),
            };
            if (p.ContainsKey("jamo_lex")) c.jamoLex = ToCounts(p["jamo_lex"]);
            c.jamoTotal = c.jamoLex.Values.Sum();
            foreach (var kv in (Dictionary<string, object>)p["prior"])
            {
                var d = ToCounts(kv.Value);
                c.prior[kv.Key] = new[] { d["KO"], d["EN"], d["MIX"] };
            }
            var suffix = ToCounts(head["suffix_counts"]);
            var koLm = new CharLM(r); var enLm = new CharLM(r);
            c.Ko = new WordModel(koLm, r, num("lex_lambda_ko", .5), false, 0);
            c.En = new WordModel(enLm, r, num("lex_lambda_en", .5), true, num("fold_weight", .3));
            c.suffixLM = new CharLM(koLm.Order); c.suffixLM.Train(suffix);
            foreach (var kv in suffix) if (kv.Value >= 2) foreach (char s in Hangul.Compose(kv.Key).Text) c.suffixSyll.Add(s);
            return c;
        }
        static Dictionary<string, double> ToCounts(object o)
        { return ((Dictionary<string, object>)o).ToDictionary(k => k.Key, k => Convert.ToDouble(k.Value)); }

        /// <summary>Shift가 의미 없는 대문자는 소문자로 통일한다.</summary>
        public static string Canon(string keys)
        {
            var a = keys.ToCharArray();
            for (int i = 0; i < a.Length; i++) if (a[i] >= 'A' && a[i] <= 'Z' && Hangul.ShiftKeys.IndexOf(a[i]) < 0) a[i] += (char)32;
            return new string(a);
        }

        // 조합 중 마지막에 남은 초성 하나는 "아직 덜 친 글자"이므로 낱자모로 벌점을 주지 않는다.
        static bool TrailingCho(string keys, string text)
        {
            if (keys.Length == 0 || text.Length == 0) return false;
            char j = Hangul.JamoOfKey(keys[keys.Length - 1]);
            return j != '\0' && Hangul.IsConsonant(j) && Hangul.IsJamo(text[text.Length - 1]);
        }

        double KoWord(string keys, bool fin)
        {
            var c = Hangul.Compose(keys); int lone = c.Lone;
            if (!fin && TrailingCho(keys, c.Text)) lone--;
            return Ko.LogProb(Canon(keys), fin) - lonePenalty * lone - shiftPenalty * c.ShiftBad;
        }

        // ㅋㅋ, ㅎㅎ, ㅠㅠ 같은 표현
        double Emoticon(string keys, bool fin)
        {
            var col = new StringBuilder(); int extra = 0;
            foreach (char ch in keys)
            {
                int n = col.Length;
                if (n >= 2 && col[n - 1] == ch && col[n - 2] == ch) extra++; else col.Append(ch);
            }
            double w;
            if (jamoLex.TryGetValue(col.ToString(), out w)) return Math.Log(jamoMass * w / jamoTotal) - repeatDecay * extra;
            var rest = new StringBuilder(); double cost = 0; bool any = false, endRun = false;
            for (int i = 0; i < keys.Length;)
            {
                int j = i; while (j < keys.Length && keys[j] == keys[i]) j++;
                if ("zgbn".IndexOf(keys[i]) >= 0 && j - i >= 2) { any = true; cost += Math.Log(runAttach) - repeatDecay * (j - i - 2); endRun = j == keys.Length; }
                else { rest.Append(keys, i, j - i); endRun = false; }
                i = j;
            }
            if (!any) return double.NegativeInfinity;
            return rest.Length == 0 ? Math.Log(jamoMass) + cost : KoWord(rest.ToString(), fin || endRun) + cost;
        }

        double Suffix(string keys, bool fin)
        {
            var c = Hangul.Compose(keys); int lone = c.Lone;
            if (!fin && TrailingCho(keys, c.Text)) lone--;
            if (lone > 0 || c.ShiftBad > 0) return double.NegativeInfinity;
            double lp = Math.Log(suffixLambda * Math.Exp(suffixLM.LogProb(keys, fin)) + (1 - suffixLambda) * Math.Exp(Ko.Lm.LogProb(keys, fin)));
            string body = c.Text;
            if (!fin) body = body.TrimEnd(Hangul.Cho.ToCharArray());
            foreach (char s in body) if (!suffixSyll.Contains(s)) return lp - suffixOov;
            return lp;
        }

        /// <summary>
        /// 한 단어를 판정한다. ko=한글로 볼 때의 키열, en=영문으로 볼 때의 글자. 두 문자열의 길이는 같다.
        /// prevLabel: 앞 단어의 판정("BR"=없음). fin=false면 아직 입력 중인 단어.
        /// </summary>
        public Decision Decide(string ko, string en, string prevLabel, bool fin)
        {
            var d = new Decision();
            double[] pr; if (!prior.TryGetValue(prevLabel ?? "BR", out pr)) pr = prior["BR"];
            d.Scores[0] = Math.Max(KoWord(ko, fin), Emoticon(ko, fin)) + pr[0];
            d.Scores[1] = En.LogProb(en, fin) + pr[1];
            double best = double.NegativeInfinity;
            for (int i = Math.Max(1, ko.Length - maxSuffix); i < ko.Length; i++)
            {
                string pre = en.Substring(0, i); double pen = mixPenalty;
                if (i >= 2 && pre == pre.ToLowerInvariant())
                {
                    double n = En.Count(pre); bool sh = i <= shortMaxLen;
                    if (n <= 0 && sh) continue;
                    if (n <= 0 || (sh && n < shortMinCount)) pen += shortPenalty;
                }
                double s = Suffix(ko.Substring(i), fin);
                if (double.IsNegativeInfinity(s)) continue;
                s += En.LogProb(pre, true) - pen;
                if (s > best) { best = s; d.Split = i; }
            }
            d.Scores[2] = best + pr[2];
            int top = 0; for (int i = 1; i < 3; i++) if (d.Scores[i] > d.Scores[top]) top = i;
            double second = double.NegativeInfinity;
            for (int i = 0; i < 3; i++) if (i != top) second = Math.Max(second, d.Scores[i]);
            d.Label = (Label)top; d.Margin = d.Scores[top] - second;
            return d;
        }
    }
}
