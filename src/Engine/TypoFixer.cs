// 인접 키 오타 교정. 실제 키보드에서 이웃한 키로 바꿔 보고, 사전에 있는 단어가 "하나만" 또렷하게 나올 때만 고친다.
using System;
using System.Collections.Generic;
using System.Linq;

namespace ChanSmartType.Engine
{
    public sealed class TypoFixer
    {
        // 키보드의 실제 위치. 아랫줄로 갈수록 오른쪽으로 조금씩 밀려 있다(단위: 키 한 칸).
        static readonly Dictionary<char, double[]> Pos = new Dictionary<char, double[]>();
        static readonly Dictionary<char, string> Near = new Dictionary<char, string>();
        static TypoFixer()
        {
            string[] rows = { "qwertyuiop", "asdfghjkl", "zxcvbnm" }; double[] off = { 0, 0.25, 0.75 };
            for (int r = 0; r < 3; r++) for (int i = 0; i < rows[r].Length; i++) Pos[rows[r][i]] = new[] { i + off[r], r };
            foreach (var a in Pos.Keys) Near[a] = new string(Pos.Keys.Where(b => b != a && Distance(a, b) < 1.3).ToArray());
        }
        /// <summary>두 키 사이의 물리적 거리 (1 = 바로 옆 키)</summary>
        public static double Distance(char a, char b)
        {
            double[] p = Pos[char.ToLowerInvariant(a)], q = Pos[char.ToLowerInvariant(b)];
            return Math.Sqrt((p[0] - q[0]) * (p[0] - q[0]) + (p[1] - q[1]) * (p[1] - q[1]));
        }

        readonly Classifier cls;
        public TypoFixer(Classifier c) { cls = c; }

        static IEnumerable<KeyValuePair<string, double>> Candidates(string ko)
        {
            for (int i = 0; i < ko.Length; i++)
            {
                char low = char.ToLowerInvariant(ko[i]);
                foreach (char n in Near[low])      // 옆 키를 잘못 누름: 멀수록 가능성이 낮다
                    yield return new KeyValuePair<string, double>(ko.Substring(0, i) + n + ko.Substring(i + 1), 5.5 + 1.5 * Distance(low, n));
                if (i > 0 && ko[i] == ko[i - 1])   // 같은 글자를 두 번 누름
                    yield return new KeyValuePair<string, double>(ko.Remove(i, 1), 4.5);
            }
        }

        /// <summary>오타라고 확신하면 고친 키열, 아니면 null.</summary>
        public string Suggest(string ko)
        {
            if (ko.Length < Min || ko.Length > 24) return null;
            if (cls.Ko.Count(ko) > 0) return null;                          // 사전에 있는 단어는 절대 고치지 않는다
            if (ko.Any(c => Hangul.JamoOfKey(c) == '\0')) return null;
            var self = Hangul.Compose(ko);
            double own = cls.Ko.LogProb(ko, true) - 4 * self.Lone;
            string best = null; double b1 = double.NegativeInfinity, b2 = b1;
            foreach (var kv in Candidates(ko))
            {
                double n = cls.Ko.Count(kv.Key);
                if (n < MinCount) continue;
                if (Hangul.Compose(kv.Key).Lone > 0) continue;
                double s = cls.Ko.LogProb(kv.Key, true) - kv.Value;
                if (s > b1) { b2 = b1; b1 = s; best = kv.Key; } else if (s > b2) b2 = s;
            }
            if (best == null) return null;
            // 원래 단어도 그럴듯하거나(뜻이 바뀔 위험), 후보가 둘 이상 비슷하면 보류한다
            double need = self.Lone > 0 ? NeedLone : NeedClean;
            if (b1 - own < need || b1 - b2 < Gap) return null;
            return best;
        }
        public static int Min = 5; public static double MinCount = 10, NeedLone = 2, NeedClean = 7, Gap = 2;

        /// <summary>잘못 친 키열과 스스로 고친 키열이 이웃 키 하나 차이인가</summary>
        public bool IsPersonalTypo(string wrong, string right)
        {
            return cls.Ko.Count(wrong) <= 0 && cls.Ko.Count(right) > 0 && Candidates(wrong).Any(c => c.Key == right);
        }
    }
}
