// 두벌식 한글 조합기.
// 원본: jaeheeko/auto-hanyoung-ime (MIT, Copyright (c) 2026 Jerry Ko) Sources/Engine/Hangul.swift 를 C#으로 옮긴 것.
using System.Collections.Generic;
using System.Text;

namespace ChanSmartType.Engine
{
    /// <summary>키보드 글자(예: "gksrmf")를 한글(예: "한글")로 조립하거나 그 반대로 바꾼다.</summary>
    public static class Hangul
    {
        // 유니코드 한글 음절은 (초성번호*588 + 중성번호*28 + 종성번호) + 0xAC00 으로 계산된다.
        public const string Cho = "ㄱㄲㄴㄷㄸㄹㅁㅂㅃㅅㅆㅇㅈㅉㅊㅋㅌㅍㅎ";
        public const string Jung = "ㅏㅐㅑㅒㅓㅔㅕㅖㅗㅘㅙㅚㅛㅜㅝㅞㅟㅠㅡㅢㅣ";
        public const string Jong = "ㄱㄲㄳㄴㄵㄶㄷㄹㄺㄻㄼㄽㄾㄿㅀㅁㅂㅄㅅㅆㅇㅈㅊㅋㅌㅍㅎ";
        /// <summary>Shift를 눌렀을 때 다른 자모가 나오는 키. 나머지 키는 Shift를 눌러도 같은 자모다.</summary>
        public const string ShiftKeys = "QWERTOP";

        static readonly Dictionary<char, char> KeyToJamo = new Dictionary<char, char>
        {
            {'r','ㄱ'},{'R','ㄲ'},{'s','ㄴ'},{'e','ㄷ'},{'E','ㄸ'},{'f','ㄹ'},{'a','ㅁ'},{'q','ㅂ'},{'Q','ㅃ'},
            {'t','ㅅ'},{'T','ㅆ'},{'d','ㅇ'},{'w','ㅈ'},{'W','ㅉ'},{'c','ㅊ'},{'z','ㅋ'},{'x','ㅌ'},{'v','ㅍ'},{'g','ㅎ'},
            {'k','ㅏ'},{'o','ㅐ'},{'i','ㅑ'},{'O','ㅒ'},{'j','ㅓ'},{'p','ㅔ'},{'u','ㅕ'},{'P','ㅖ'},{'h','ㅗ'},
            {'y','ㅛ'},{'n','ㅜ'},{'b','ㅠ'},{'m','ㅡ'},{'l','ㅣ'},
        };
        // 두 자모가 합쳐져 하나가 되는 조합 (ㅗ+ㅏ=ㅘ, ㄱ+ㅅ=ㄳ ...)
        static readonly Dictionary<string, char> JungPair = new Dictionary<string, char>
        { {"ㅗㅏ",'ㅘ'},{"ㅗㅐ",'ㅙ'},{"ㅗㅣ",'ㅚ'},{"ㅜㅓ",'ㅝ'},{"ㅜㅔ",'ㅞ'},{"ㅜㅣ",'ㅟ'},{"ㅡㅣ",'ㅢ'} };
        static readonly Dictionary<string, char> JongPair = new Dictionary<string, char>
        { {"ㄱㅅ",'ㄳ'},{"ㄴㅈ",'ㄵ'},{"ㄴㅎ",'ㄶ'},{"ㄹㄱ",'ㄺ'},{"ㄹㅁ",'ㄻ'},{"ㄹㅂ",'ㄼ'},{"ㄹㅅ",'ㄽ'},{"ㄹㅌ",'ㄾ'},{"ㄹㅍ",'ㄿ'},{"ㄹㅎ",'ㅀ'},{"ㅂㅅ",'ㅄ'} };
        static readonly Dictionary<char, string> JongSplit = new Dictionary<char, string>();
        static readonly Dictionary<char, string> JamoToKeys = new Dictionary<char, string>();

        static Hangul()
        {
            foreach (var kv in JongPair) JongSplit[kv.Value] = kv.Key;
            foreach (var kv in KeyToJamo) JamoToKeys[kv.Value] = kv.Key.ToString();
            foreach (var kv in JungPair) JamoToKeys[kv.Value] = JamoToKeys[kv.Key[0]] + JamoToKeys[kv.Key[1]];
            foreach (var kv in JongPair) JamoToKeys[kv.Value] = JamoToKeys[kv.Key[0]] + JamoToKeys[kv.Key[1]];
        }

        public static bool IsSyllable(char c) { return c >= 0xAC00 && c <= 0xD7A3; }
        public static bool IsJamo(char c) { return c >= 0x3131 && c <= 0x3163; }
        public static bool IsConsonant(char jamo) { return Cho.IndexOf(jamo) >= 0; }

        /// <summary>키 하나를 자모로. 한글 키가 아니면 '\0'.</summary>
        public static char JamoOfKey(char key)
        {
            char j;
            if (KeyToJamo.TryGetValue(key, out j)) return j;
            if (key >= 'A' && key <= 'Z' && KeyToJamo.TryGetValue((char)(key + 32), out j)) return j;
            return '\0';
        }

        /// <summary>한글 문장을 두벌식 키 문자열로 되돌린다.</summary>
        public static string ToKeys(string text)
        {
            var sb = new StringBuilder();
            foreach (char ch in text)
            {
                string k;
                if (IsSyllable(ch))
                {
                    int code = ch - 0xAC00;
                    sb.Append(JamoToKeys[Cho[code / 588]]).Append(JamoToKeys[Jung[code % 588 / 28]]);
                    if (code % 28 > 0) sb.Append(JamoToKeys[Jong[code % 28 - 1]]);
                }
                else if (JamoToKeys.TryGetValue(ch, out k)) sb.Append(k);
                else sb.Append(ch);
            }
            return sb.ToString();
        }

        public struct Composed
        {
            public string Text;     // 조립 결과
            public int Lone;        // 음절이 되지 못한 낱자모 수
            public int ShiftBad;    // Shift가 의미 없는 키에 Shift를 쓴 횟수
        }

        /// <summary>
        /// 키 문자열을 한글로 조립한다.
        /// mergeLoneConsonants=true 는 Windows 한국어 입력기처럼 모음 없는 "ㄱㅅ"을 "ㄳ" 한 글자로 묶는다(화면 글자 수 계산용).
        /// </summary>
        public static Composed Compose(string keys, bool mergeLoneConsonants = false)
        {
            var sb = new StringBuilder();
            char cho = '\0', jung = '\0', jong = '\0';
            int lone = 0, bad = 0;

            System.Action flush = () =>
            {
                if (cho == '\0' && jung == '\0') return;
                if (cho != '\0' && jung != '\0')
                {
                    int code = 0xAC00 + Cho.IndexOf(cho) * 588 + Jung.IndexOf(jung) * 28;
                    if (jong != '\0') code += Jong.IndexOf(jong) + 1;
                    sb.Append((char)code);
                }
                else { sb.Append(cho != '\0' ? cho : jung); lone++; }
                cho = jung = jong = '\0';
            };

            foreach (char ch in keys)
            {
                char j = JamoOfKey(ch), pair;
                if (j == '\0') { flush(); sb.Append(ch); continue; }
                if (ch >= 'A' && ch <= 'Z' && ShiftKeys.IndexOf(ch) < 0) bad++;

                if (IsConsonant(j))
                {
                    if (jung == '\0')
                    {
                        if (cho != '\0')
                        {
                            if (mergeLoneConsonants && JongPair.TryGetValue("" + cho + j, out pair)) { cho = pair; continue; }
                            flush();
                        }
                        cho = j;
                    }
                    else if (cho == '\0') { flush(); cho = j; }
                    else if (jong == '\0') { if (Jong.IndexOf(j) >= 0) jong = j; else { flush(); cho = j; } }
                    else if (JongPair.TryGetValue("" + jong + j, out pair)) jong = pair;
                    else { flush(); cho = j; }
                }
                else
                {
                    string two;
                    if (jung == '\0')
                    {
                        // "ㄳ" 상태에서 모음이 오면 ㄱ + 사 로 갈라진다
                        if (cho != '\0' && JongSplit.TryGetValue(cho, out two)) { cho = two[0]; flush(); cho = two[1]; }
                        jung = j;
                    }
                    else if (jong == '\0')
                    {
                        if (JungPair.TryGetValue("" + jung + j, out pair)) jung = pair; else { flush(); jung = j; }
                    }
                    else if (JongSplit.TryGetValue(jong, out two)) { jong = two[0]; flush(); cho = two[1]; jung = j; }
                    else { char moved = jong; jong = '\0'; flush(); cho = moved; jung = j; }
                }
            }
            flush();
            return new Composed { Text = sb.ToString(), Lone = lone, ShiftBad = bad };
        }
    }
}
