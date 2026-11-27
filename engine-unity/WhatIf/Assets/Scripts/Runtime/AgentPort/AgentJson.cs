#if !NIGHTRACER_RETAIL
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;

namespace NightRacer.AgentPort
{
    // RG-124: one request line of the agent port. Parsed with JsonUtility on the main thread (fixed fields only: no type names, no code, no reflection by request).
    [Serializable]
    public sealed class AgentRequest
    {
        public long id;
        public string token;
        public string cmd;
        public string[] args;
    }

    // RG-124: minimal JSON writer for the port's answers. Every answer is built field by field from the fixed command table.
    public sealed class JW
    {
        readonly StringBuilder sb;
        readonly List<bool> first = new List<bool>();   // per open container: the next element is the first one
        bool afterKey;

        public JW(int capacity = 512) { sb = new StringBuilder(capacity); }
        public int Length { get { return sb.Length; } }
        public override string ToString() { return sb.ToString(); }

        void Sep()
        {
            if (afterKey) { afterKey = false; return; }
            int n = first.Count;
            if (n == 0) return;
            if (first[n - 1]) first[n - 1] = false; else sb.Append(',');
        }

        public JW Obj() { Sep(); sb.Append('{'); first.Add(true); return this; }
        public JW EndObj() { first.RemoveAt(first.Count - 1); sb.Append('}'); return this; }
        public JW Arr() { Sep(); sb.Append('['); first.Add(true); return this; }
        public JW EndArr() { first.RemoveAt(first.Count - 1); sb.Append(']'); return this; }
        public JW K(string key) { Sep(); Esc(sb, key); sb.Append(':'); afterKey = true; return this; }
        public JW S(string v) { Sep(); if (v == null) sb.Append("null"); else Esc(sb, v); return this; }
        public JW I(long v) { Sep(); sb.Append(v.ToString(CultureInfo.InvariantCulture)); return this; }
        public JW B(bool v) { Sep(); sb.Append(v ? "true" : "false"); return this; }
        public JW Null() { Sep(); sb.Append("null"); return this; }
        public JW N(double v, int dec = 3)
        {
            Sep();
            if (double.IsNaN(v) || double.IsInfinity(v)) sb.Append("null");
            else sb.Append(Math.Round(v, dec).ToString("0.######", CultureInfo.InvariantCulture));
            return this;
        }
        public JW V3(Vector3 v, int dec = 2) { return Arr().N(v.x, dec).N(v.y, dec).N(v.z, dec).EndArr(); }

        public JW KS(string k, string v) { return K(k).S(v); }
        public JW KI(string k, long v) { return K(k).I(v); }
        public JW KB(string k, bool v) { return K(k).B(v); }
        public JW KN(string k, double v, int dec = 3) { return K(k).N(v, dec); }
        public JW KV3(string k, Vector3 v, int dec = 2) { return K(k).V3(v, dec); }

        public static void Esc(StringBuilder o, string s)
        {
            o.Append('"');
            foreach (char c in s)
            {
                switch (c)
                {
                    case '"': o.Append("\\\""); break;
                    case '\\': o.Append("\\\\"); break;
                    case '\n': o.Append("\\n"); break;
                    case '\r': o.Append("\\r"); break;
                    case '\t': o.Append("\\t"); break;
                    default:
                        if (c < 0x20) o.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        else o.Append(c);
                        break;
                }
            }
            o.Append('"');
        }

        public static string Error(long id, string cmd, string error)
        {
            var w = new JW(128);
            w.Obj().KI("id", id).KB("ok", false).KS("cmd", cmd).KS("error", error).EndObj();
            return w.ToString();
        }
    }
}
#endif
