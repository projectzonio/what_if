using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.UI;

namespace WhatIf.Workshop.Client
{
    /// <summary>
    /// UI action log of the Workshop client (WI-055). Before it, a player run (2026-11-28) left no trace of whether a button was
    /// clicked, whether a request left the client or why the dashboard did not open.
    ///
    /// File: next to the Unity <c>-logFile</c> as <c>&lt;logFile name&gt;.ui.log</c> (e.g. <c>player.log</c> -> <c>player.ui.log</c>), or
    /// <c>--workshop-ui-log &lt;path&gt;</c>. Without either there is NO file (only the Unity log): never
    /// <c>Application.persistentDataPath</c>, which lives on C: (PD-007).
    ///
    /// Line shape (same as the server <c>RequestLog</c>): <c>&lt;UTC&gt; &lt;LEVEL&gt; &lt;category&gt; &lt;text&gt;</c>. Categories:
    ///   ui      button clicks (every uGUI Button gets a logging listener, panels need no change), dashboard message
    ///   http    every request of WorkshopClient (taken from its "WORKSHOP http" Unity log line; GET 2xx = DEBUG)
    ///   req     assembly request status changes and command errors (ZonioWorkshopClient.RequestsVersion)
    ///   cursor  cursor lock changes (a locked cursor cannot click: defect U2)
    ///   url     dashboard probe and Application.OpenURL
    ///   oracle  --oracle-scenario steps (WorkshopAutomation)
    ///   game    other "WORKSHOP ..." Unity log lines (DEBUG), unity = Unity errors and exceptions
    /// Minimum level: <c>--workshop-log-level debug|info|warn|error</c> (default info). Debug lines stay in the code behind
    /// this switch; they are not deleted when they get noisy (logging convention in <c>.claude/skills/wi-qa/SKILL.md</c>).
    /// No per-frame allocation: Update only compares cached values; text is built only when a line is written.
    /// </summary>
    public sealed class WorkshopUiLog : MonoBehaviour
    {
        public enum Level { Debug = 0, Info = 1, Warn = 2, Error = 3 }

        public static WorkshopUiLog Instance { get; private set; }
        public static string FilePath { get; private set; }
        public static Level MinLevel = Level.Info;

        /// <summary>Last POST seen in the http category (oracle check <c>lastPostStatus</c>); PostCount increments per POST.</summary>
        public static long LastPostStatus { get; private set; }
        public static string LastPostPath { get; private set; } = "";
        public static int PostCount { get; private set; }
        /// <summary>POSTs to the Zonio API only (<c>/v0/zonio/...</c>), WI-082: local POSTs such as <c>/v0/elevator/request</c> are not upstream traffic, so an offline (<c>expectUpstream: none</c>) scenario may send them.</summary>
        public static int ZonioPostCount { get; private set; }
        public static int ClickCount { get; private set; }

        static readonly object Gate = new object();
        static StreamWriter _writer;

        WorkshopBootstrap _boot;
        readonly HashSet<int> _hooked = new HashSet<int>();
        float _nextScan;
        int _scans;
        CursorLockMode _lastLock = (CursorLockMode)(-1);
        int _lastReqVersion = -1;

        // Created only in a scene that has the Workshop entry point, so other players of this Unity project never get the component.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void AutoStart()
        {
            if (Instance != null) return;
            if (FindFirstObjectByType<WorkshopBootstrap>() == null) return;
            var go = new GameObject("WorkshopUiLog");
            DontDestroyOnLoad(go);
            go.AddComponent<WorkshopUiLog>();
        }

        void Awake()
        {
            Instance = this;
            string[] args = Environment.GetCommandLineArgs();
            MinLevel = ParseLevel(ArgValue(args, "--workshop-log-level"), Level.Info);
            Open(ResolvePath(args));
            Application.logMessageReceived += OnUnityLog;
            Write(Level.Info, "ui", "start file=" + (FilePath ?? "(none: no -logFile / --workshop-ui-log)") + " level=" + MinLevel
                + " screen=" + Screen.width + "x" + Screen.height);
        }

        void Start()
        {
            _boot = FindFirstObjectByType<WorkshopBootstrap>();
        }

        void OnDestroy()
        {
            Application.logMessageReceived -= OnUnityLog;
            Write(Level.Info, "ui", "stop clicks=" + ClickCount + " posts=" + PostCount);
            lock (Gate)
            {
                if (_writer != null) { _writer.Dispose(); _writer = null; }
            }
            if (Instance == this) Instance = null;
        }

        /// <summary>Explicit <c>--workshop-ui-log</c>, else <c>&lt;dir of -logFile&gt;/&lt;name&gt;.ui.log</c>, else null (no file).</summary>
        public static string ResolvePath(string[] args)
        {
            string explicitPath = ArgValue(args, "--workshop-ui-log");
            if (!string.IsNullOrEmpty(explicitPath)) return Path.GetFullPath(explicitPath);
            string logFile = ArgValue(args, "-logFile");
            if (string.IsNullOrEmpty(logFile) || logFile == "-") return null;   // "-" = stdout, no directory to sit next to
            string full = Path.GetFullPath(logFile);
            return Path.Combine(Path.GetDirectoryName(full) ?? ".", Path.GetFileNameWithoutExtension(full) + ".ui.log");
        }

        static string ArgValue(string[] args, string name)
        {
            for (int i = 0; i + 1 < args.Length; i++)
                if (string.Equals(args[i], name, StringComparison.Ordinal)) return args[i + 1];
            return null;
        }

        public static Level ParseLevel(string raw, Level fallback)
        {
            if (string.IsNullOrEmpty(raw)) return fallback;
            switch (raw.Trim().ToLowerInvariant())
            {
                case "debug": return Level.Debug;
                case "info": return Level.Info;
                case "warn": case "warning": return Level.Warn;
                case "error": return Level.Error;
                default: return fallback;
            }
        }

        static void Open(string path)
        {
            if (string.IsNullOrEmpty(path)) return;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path) ?? ".");
                var fs = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
                _writer = new StreamWriter(fs, new UTF8Encoding(false)) { AutoFlush = true };
                FilePath = path;
            }
            catch (Exception e)
            {
                Debug.LogWarning("WORKSHOP ui-log cannot open " + path + ": " + e.Message);
            }
        }

        public static bool IsEnabled(Level level) { return level >= MinLevel; }

        public static void Debugf(string category, string text) { Write(Level.Debug, category, text); }
        public static void Info(string category, string text) { Write(Level.Info, category, text); }
        public static void Warn(string category, string text) { Write(Level.Warn, category, text); }

        /// <summary>One line; never throws (a broken log must not break the game).</summary>
        public static void Write(Level level, string category, string text)
        {
            if (level < MinLevel) return;
            string line = DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture)
                + " " + Tag(level).PadRight(5) + " " + (category ?? "misc").PadRight(5) + " " + text;
            lock (Gate)
            {
                if (_writer == null) return;
                try { _writer.WriteLine(line); }
                catch (IOException) { }
                catch (ObjectDisposedException) { }
            }
        }

        static string Tag(Level l)
        {
            switch (l)
            {
                case Level.Debug: return "DEBUG";
                case Level.Info: return "INFO";
                case Level.Warn: return "WARN";
                default: return "ERROR";
            }
        }

        void Update()
        {
            // cursor lock: a click with a locked cursor never reaches the UI (U2), so every change is evidence
            CursorLockMode lk = Cursor.lockState;
            if (lk != _lastLock)
            {
                if ((int)_lastLock >= 0) Write(Level.Info, "cursor", "lock " + _lastLock + " -> " + lk + " visible=" + Cursor.visible);
                else Write(Level.Info, "cursor", "initial " + lk);
                _lastLock = lk;
            }

            if (_boot != null && _boot.Zonio != null && _boot.Zonio.RequestsVersion != _lastReqVersion)
            {
                _lastReqVersion = _boot.Zonio.RequestsVersion;
                LogRequestState(_boot.Zonio);
            }

            // panels build their buttons in Start; rescan 1x/s for the first 30 s, then every 5 s (allocates only here)
            if (Time.unscaledTime >= _nextScan)
            {
                _scans++;
                _nextScan = Time.unscaledTime + (_scans < 30 ? 1f : 5f);
                HookAllButtons();
            }
        }

        static void LogRequestState(ZonioWorkshopClient z)
        {
            var r = z.LatestRequest;
            if (r != null)
            {
                Level lv = string.Equals(r.status, "rejected", StringComparison.Ordinal) || !string.IsNullOrEmpty(r.errorCode) ? Level.Warn : Level.Info;
                Write(lv, "req", "request " + r.requestId + " op=" + r.operation + " status=" + r.status
                    + (string.IsNullOrEmpty(r.unitId) ? "" : " unitId=" + r.unitId)
                    + (string.IsNullOrEmpty(r.errorCode) ? "" : " err=" + r.errorCode + " msg=" + r.message));
            }
            else if (!string.IsNullOrEmpty(z.LastCommandError))
            {
                Write(Level.Warn, "req", "command error: " + z.LastCommandError);
            }
        }

        void HookAllButtons()
        {
            var buttons = FindObjectsByType<Button>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            for (int i = 0; i < buttons.Length; i++) HookButton(buttons[i]);
        }

        /// <summary>Adds the logging listener once per button. The oracle mutant calls it again after RemoveAllListeners.</summary>
        public static void HookButton(Button b, bool force = false)
        {
            if (b == null || Instance == null) return;
            int id = b.GetInstanceID();
            if (!force && Instance._hooked.Contains(id)) return;
            Instance._hooked.Add(id);
            b.onClick.AddListener(() => OnButtonClicked(b));
        }

        static void OnButtonClicked(Button b)
        {
            ClickCount++;
            Write(Level.Info, "ui", "click " + HierarchyPath(b.transform) + " label=\"" + Label(b) + "\" interactable=" + b.interactable
                + " cursor=" + Cursor.lockState);
        }

        public static string Label(Button b)
        {
            var t = b != null ? b.GetComponentInChildren<Text>(true) : null;
            return t != null ? t.text.Replace('\n', ' ') : "";
        }

        public static string HierarchyPath(Transform t)
        {
            var parts = new List<string>(8);
            for (var x = t; x != null; x = x.parent) parts.Add(x.name);
            parts.Reverse();
            return string.Join("/", parts);
        }

        // WorkshopClient writes "WORKSHOP http <METHOD> <path>[ body=...] -> <code> ok|ERROR <msg> <n> ms" for every request
        // (WorkshopClient.cs Send); the UI log keeps it without the body so the file shows what the UI actually sent.
        void OnUnityLog(string message, string stack, LogType type)
        {
            if (message == null) return;
            if (message.StartsWith("WORKSHOP http ", StringComparison.Ordinal))
            {
                LogHttp(message.Substring(14));
                return;
            }
            if (type == LogType.Error || type == LogType.Exception || type == LogType.Assert)
            {
                Write(Level.Error, "unity", type + ": " + message);
                return;
            }
            if (message.StartsWith("WORKSHOP ", StringComparison.Ordinal) && IsEnabled(Level.Debug))
                Write(Level.Debug, "game", message.Substring(9));
        }

        static void LogHttp(string rest)
        {
            int sp1 = rest.IndexOf(' ');
            if (sp1 <= 0) { Write(Level.Info, "http", rest); return; }
            string method = rest.Substring(0, sp1);
            int arrow = rest.LastIndexOf(" -> ", StringComparison.Ordinal);
            int bodyAt = rest.IndexOf(" body=", StringComparison.Ordinal);
            int pathEnd = bodyAt > 0 && (arrow < 0 || bodyAt < arrow) ? bodyAt : (arrow > 0 ? arrow : rest.Length);
            string path = rest.Substring(sp1 + 1, Math.Max(0, pathEnd - sp1 - 1));
            string result = arrow > 0 ? rest.Substring(arrow + 4) : "";
            long status = 0;
            int sp = result.IndexOf(' ');
            if (sp > 0) long.TryParse(result.Substring(0, sp), NumberStyles.Integer, CultureInfo.InvariantCulture, out status);
            bool error = result.IndexOf(" ERROR ", StringComparison.Ordinal) >= 0;
            if (string.Equals(method, "POST", StringComparison.Ordinal))
            {
                PostCount++;
                if (path.StartsWith("/v0/zonio", StringComparison.Ordinal)) ZonioPostCount++;
                LastPostStatus = status;
                LastPostPath = path;
            }
            Level lv = error ? Level.Warn : (string.Equals(method, "GET", StringComparison.Ordinal) ? Level.Debug : Level.Info);
            if (!IsEnabled(lv)) return;
            Write(lv, "http", method + " " + path + " -> " + result);
        }
    }
}
