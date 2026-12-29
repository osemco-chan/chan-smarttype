// 외부 부품 없이 JSON을 읽고 쓰는 최소 도구. (모델 머리말과 설정 파일에 사용)
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace ChanSmartType.Engine
{
    public static class MiniJson
    {
        // ---------- 읽기 ----------
        public static object Parse(string s)
        {
            int i = 0;
            object v = Value(s, ref i);
            Skip(s, ref i);
            if (i != s.Length) throw new FormatException("JSON 끝에 불필요한 내용이 있습니다");
            return v;
        }
        static void Skip(string s, ref int i) { while (i < s.Length && char.IsWhiteSpace(s[i])) i++; }
        static object Value(string s, ref int i)
        {
            Skip(s, ref i);
            if (i >= s.Length) throw new FormatException("JSON이 중간에 끝났습니다");
            char c = s[i];
            if (c == '{')
            {
                var d = new Dictionary<string, object>(); i++; Skip(s, ref i);
                if (s[i] == '}') { i++; return d; }
                while (true)
                {
                    Skip(s, ref i); string k = Str(s, ref i); Skip(s, ref i);
                    if (s[i++] != ':') throw new FormatException("':' 필요");
                    d[k] = Value(s, ref i); Skip(s, ref i);
                    char e = s[i++];
                    if (e == '}') return d;
                    if (e != ',') throw new FormatException("',' 필요");
                }
            }
            if (c == '[')
            {
                var l = new List<object>(); i++; Skip(s, ref i);
                if (s[i] == ']') { i++; return l; }
                while (true)
                {
                    l.Add(Value(s, ref i)); Skip(s, ref i);
                    char e = s[i++];
                    if (e == ']') return l;
                    if (e != ',') throw new FormatException("',' 필요");
                }
            }
            if (c == '"') return Str(s, ref i);
            if (string.CompareOrdinal(s, i, "true", 0, 4) == 0) { i += 4; return true; }
            if (string.CompareOrdinal(s, i, "false", 0, 5) == 0) { i += 5; return false; }
            if (string.CompareOrdinal(s, i, "null", 0, 4) == 0) { i += 4; return null; }
            int st = i;
            while (i < s.Length && "+-0123456789.eE".IndexOf(s[i]) >= 0) i++;
            return double.Parse(s.Substring(st, i - st), CultureInfo.InvariantCulture);
        }
        static string Str(string s, ref int i)
        {
            if (s[i] != '"') throw new FormatException("문자열 필요");
            var sb = new StringBuilder(); i++;
            while (s[i] != '"')
            {
                char c = s[i++];
                if (c != '\\') { sb.Append(c); continue; }
                c = s[i++];
                switch (c)
                {
                    case 'n': sb.Append('\n'); break;
                    case 't': sb.Append('\t'); break;
                    case 'r': sb.Append('\r'); break;
                    case 'b': sb.Append('\b'); break;
                    case 'f': sb.Append('\f'); break;
                    case 'u': sb.Append((char)Convert.ToInt32(s.Substring(i, 4), 16)); i += 4; break;
                    default: sb.Append(c); break;
                }
            }
            i++;
            return sb.ToString();
        }

        // ---------- 쓰기 ----------
        public static string Write(object v)
        {
            var sb = new StringBuilder(); Put(sb, v, 0); return sb.ToString();
        }
        static void Put(StringBuilder sb, object v, int depth)
        {
            string pad = new string(' ', depth * 2 + 2), end = new string(' ', depth * 2);
            if (v == null) sb.Append("null");
            else if (v is string) Quote(sb, (string)v);
            else if (v is bool) sb.Append((bool)v ? "true" : "false");
            else if (v is IDictionary)
            {
                var d = (IDictionary)v; bool first = true; sb.Append('{');
                foreach (DictionaryEntry e in d)
                {
                    sb.Append(first ? "\n" : ",\n").Append(pad); first = false;
                    Quote(sb, (string)e.Key); sb.Append(": "); Put(sb, e.Value, depth + 1);
                }
                if (!first) sb.Append('\n').Append(end);
                sb.Append('}');
            }
            else if (v is IEnumerable)
            {
                bool first = true; sb.Append('[');
                foreach (var e in (IEnumerable)v) { if (!first) sb.Append(", "); first = false; Put(sb, e, depth + 1); }
                sb.Append(']');
            }
            else sb.Append(Convert.ToString(v, CultureInfo.InvariantCulture));
        }
        static void Quote(StringBuilder sb, string s)
        {
            sb.Append('"');
            foreach (char c in s)
            {
                if (c == '"' || c == '\\') sb.Append('\\').Append(c);
                else if (c < 32) sb.Append("\\u").Append(((int)c).ToString("x4"));
                else sb.Append(c);
            }
            sb.Append('"');
        }
    }
}
