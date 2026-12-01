using System;
using System.Collections.Generic;
using System.Text;

namespace WhatIf.Workshop.Client
{
    /// <summary>One console command. The description lives next to the handler (ConsoleCommands.cs); <c>//help</c> prints exactly these strings.</summary>
    public sealed class ConsoleCommand
    {
        public string Name = "";
        /// <summary>Argument synopsis for //help, e.g. <c>&lt;rodina&gt; [slot]</c>. Empty = no arguments.</summary>
        public string Usage = "";
        /// <summary>One line for the //help list.</summary>
        public string Summary = "";
        /// <summary>Longer text for <c>//help &lt;příkaz&gt;</c> (may be empty).</summary>
        public string Detail = "";
        /// <summary>Minimum number of positional arguments; fewer = error with this command's usage (ConsoleView.Execute).</summary>
        public int MinArgs;
        /// <summary>Maximum number of positional arguments, -1 = unlimited. More = error with this command's usage (a typo must not be silently ignored).</summary>
        public int MaxArgs = -1;
        /// <summary>True = the command talks to the Zonio lab (Reality 1). In Reality 2 it answers "Realita 2: Zonio lab není aktivní" without running.</summary>
        public bool NeedsZonio;
        public Action<ConsoleCall> Handler;
    }

    /// <summary>
    /// The one command registry (brief WI-056: "drž je v jednom registru"). Names are case-insensitive. <see cref="Replace"/> exists for the oracle mutant
    /// (a deliberately broken //spawn handler, test-the-test).
    /// </summary>
    public sealed class ConsoleRegistry
    {
        readonly Dictionary<string, ConsoleCommand> _byName = new Dictionary<string, ConsoleCommand>(StringComparer.OrdinalIgnoreCase);
        readonly List<ConsoleCommand> _ordered = new List<ConsoleCommand>();

        public IReadOnlyList<ConsoleCommand> All { get { return _ordered; } }

        public void Register(ConsoleCommand c)
        {
            if (c == null || string.IsNullOrEmpty(c.Name)) throw new ArgumentException("command without a name");
            if (_byName.ContainsKey(c.Name)) throw new InvalidOperationException("command registered twice: " + c.Name);
            _byName[c.Name] = c;
            _ordered.Add(c);
        }

        public ConsoleCommand Find(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            ConsoleCommand c;
            return _byName.TryGetValue(name, out c) ? c : null;
        }

        /// <summary>Swaps the handler of an existing command; false when the command does not exist.</summary>
        public bool Replace(string name, Action<ConsoleCall> handler)
        {
            var c = Find(name);
            if (c == null) return false;
            c.Handler = handler;
            return true;
        }

        /// <summary>Closest registered name for a typo (edit distance &lt;= 2), or null.</summary>
        public string Suggest(string typed)
        {
            if (string.IsNullOrEmpty(typed)) return null;
            string best = null; int bd = 3;
            for (int i = 0; i < _ordered.Count; i++)
            {
                int d = Distance(typed.ToLowerInvariant(), _ordered[i].Name.ToLowerInvariant());
                if (d < bd) { bd = d; best = _ordered[i].Name; }
            }
            return best;
        }

        static int Distance(string a, string b)
        {
            var prev = new int[b.Length + 1]; var cur = new int[b.Length + 1];
            for (int j = 0; j <= b.Length; j++) prev[j] = j;
            for (int i = 1; i <= a.Length; i++)
            {
                cur[0] = i;
                for (int j = 1; j <= b.Length; j++)
                    cur[j] = Math.Min(Math.Min(cur[j - 1] + 1, prev[j] + 1), prev[j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
                var t = prev; prev = cur; cur = t;
            }
            return prev[b.Length];
        }
    }

    /// <summary>Result of <see cref="ConsoleParser.Parse"/>: command name (without the leading //) and positional arguments, or an error text.</summary>
    public sealed class ConsoleParseResult
    {
        public string Name = "";
        public string[] Args = new string[0];
        public string Error = "";
        public bool IsCommand;
    }

    /// <summary>
    /// Splits a console line. Commands start with <c>//</c>; arguments are separated by spaces, an argument with spaces is written in double quotes
    /// (<c>"a b"</c>), a backslash escapes a quote inside quotes. An unterminated quote is an error, never silently closed.
    /// </summary>
    public static class ConsoleParser
    {
        public const string Prefix = "//";

        public static ConsoleParseResult Parse(string line)
        {
            var r = new ConsoleParseResult();
            string s = (line ?? "").Trim();
            if (s.Length == 0) { r.Error = "prázdný řádek"; return r; }
            if (!s.StartsWith(Prefix, StringComparison.Ordinal)) { r.Error = "příkazy začínají //, zkus //help"; return r; }
            r.IsCommand = true;
            var toks = new List<string>(8);
            var sb = new StringBuilder(32);
            bool inQ = false, have = false;
            for (int i = Prefix.Length; i < s.Length; i++)
            {
                char c = s[i];
                if (inQ)
                {
                    if (c == '\\' && i + 1 < s.Length && s[i + 1] == '"') { sb.Append('"'); i++; }
                    else if (c == '"') inQ = false;
                    else sb.Append(c);
                }
                else if (c == '"') { inQ = true; have = true; }
                else if (char.IsWhiteSpace(c)) { if (have) { toks.Add(sb.ToString()); sb.Length = 0; have = false; } }
                else { sb.Append(c); have = true; }
            }
            if (inQ) { r.Error = "chybí koncová uvozovka"; return r; }
            if (have) toks.Add(sb.ToString());
            if (toks.Count == 0) { r.Error = "za // chybí název příkazu, zkus //help"; return r; }
            r.Name = toks[0];
            toks.RemoveAt(0);
            r.Args = toks.ToArray();
            return r;
        }
    }

    public enum ChatKind { Info, Ok, Err, Echo, Event }

    /// <summary>
    /// Chat buffer of the console: a fixed ring (no allocation when a line is added beyond the first fill of the ring), plain text per line.
    /// A long message is split at <see cref="WrapColumns"/> when it is added (event time, never per frame).
    /// </summary>
    public sealed class ConsoleChat
    {
        public const int Capacity = 256;       // návrh, nezměřeno
        public const int WrapColumns = 84;     // návrh, nezměřeno: fits the 920 px panel at 20 px monospace

        readonly string[] _text = new string[Capacity];
        readonly ChatKind[] _kind = new ChatKind[Capacity];
        readonly float[] _at = new float[Capacity];
        int _head;      // next write position
        int _count;

        public int Version { get; private set; }
        /// <summary>Lines ever added (does not wrap with the ring): the oracle asks "which lines are new since my last step".</summary>
        public int Total { get; private set; }
        public int Count { get { return _count; } }

        /// <summary>Line <paramref name="back"/> positions from the newest (0 = newest).</summary>
        public string Get(int back, out ChatKind kind, out float atRealtime)
        {
            int idx = ((_head - 1 - back) % Capacity + Capacity) % Capacity;
            kind = _kind[idx]; atRealtime = _at[idx];
            return _text[idx];
        }

        public void Add(ChatKind kind, string text, float now)
        {
            if (text == null) text = "";
            string[] parts = text.Split('\n');
            for (int p = 0; p < parts.Length; p++)
            {
                string t = parts[p].TrimEnd('\r');
                string indent = "";
                do
                {
                    int take = t.Length;
                    if (take > WrapColumns - indent.Length)
                    {
                        take = WrapColumns - indent.Length;
                        int sp = t.LastIndexOf(' ', take - 1, take);
                        if (sp > take / 2) take = sp;       // break at a space when there is one in the right half
                    }
                    Push(kind, indent + t.Substring(0, take).TrimEnd(), now);
                    t = t.Substring(take).TrimStart();
                    indent = "  ";
                } while (t.Length > 0);
            }
            Version++;
        }

        void Push(ChatKind kind, string text, float now)
        {
            _text[_head] = text; _kind[_head] = kind; _at[_head] = now;
            _head = (_head + 1) % Capacity;
            if (_count < Capacity) _count++;
            Total++;
        }

        /// <summary>True when any of the last <paramref name="lastN"/> lines contains <paramref name="needle"/> (ordinal). Oracle check <c>chat~</c>.</summary>
        public bool Contains(string needle, int lastN)
        {
            if (string.IsNullOrEmpty(needle)) return false;
            int n = Math.Min(lastN, _count);
            for (int i = 0; i < n; i++)
            {
                ChatKind k; float at;
                if (Get(i, out k, out at).IndexOf(needle, StringComparison.Ordinal) >= 0) return true;
            }
            return false;
        }
    }
}
