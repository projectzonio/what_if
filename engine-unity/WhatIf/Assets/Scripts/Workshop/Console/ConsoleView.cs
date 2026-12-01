using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace WhatIf.Workshop.Client
{
    /// <summary>
    /// Chat/command console of the Workshop (WI-056, L2J admin style): chat panel bottom-left, input line, popup window for results longer than a line.
    /// It replaces the right-hand panels (ZonioBuildPanel, ZonioHudPanel; user 2026-12-01). Keys: Enter (not at an elevator door, where Enter means "ride") or F1 opens,
    /// Esc closes (the popup first), Up/Down = history (scroll inside a popup), mouse wheel / PgUp / PgDn = scroll. While the console or a popup is active the cursor is
    /// released and the walker stands still; closing restores the cursor state from before.
    ///
    /// Hot path: Update compares cached values only. Text is built when a line is added (event time), never per frame; chat rows are pre-allocated.
    /// The oracle (WorkshopAutomation) drives it through the same entry points the keyboard uses: <see cref="HandleKey"/>, <see cref="TypeText"/>.
    /// </summary>
    public sealed class ConsoleView : MonoBehaviour
    {
        public WorkshopBootstrap Boot;
        public ConsoleChat Chat { get; private set; }
        public ConsoleRegistry Registry { get; private set; }
        public ConsoleActions Actions { get; private set; }

        public const int ChatRows = 12;             // návrh, nezměřeno
        const float RowHeight = 26f;
        const int FontSize = 20;
        const float PanelWidth = 940f;
        const float RecentSeconds = 10f;            // návrh, nezměřeno: how long a line stays on screen while the console is closed
        const int HistoryMax = 50;                  // návrh, nezměřeno
        const int PopupFont = 18;
        const float PopupW = 1240f, PopupH = 540f, PopupBodyH = 400f;   // below the HUD box (top-left), above the chat panel (top edge at y = 700 of 1080 from the top)
        const int PopupVisibleLines = 18;           // = PopupBodyH / line height of PopupFont (about 21.4 px at 18 pt Consolas, measured in the run screenshot)
        const int PopupWrapColumns = 112;           // návrh, nezměřeno: fits PopupW - 48 px at 18 pt Consolas so //log lines never overflow right edge

        // --- state the oracle reads
        public bool IsOpen { get { return _open; } }
        public bool PopupOpen { get { return _popupOpen; } }
        public bool Active { get { return _open || _popupOpen; } }
        public string PopupTitle { get; private set; } = "";
        public int CommandsRun { get; private set; }
        public string LastCommand { get; private set; } = "";
        public int Pending { get { return _pending; } }
        /// <summary>Ids from the last successful command answer; the oracle types them back ({lastUnit} {lastLink} {lastSlot}) like a player copying them from the chat.</summary>
        public string LastUnitId { get; private set; } = "";
        /// <summary>The unit answered before <see cref="LastUnitId"/> (a second //spawn pushes the first one here), for commands that need two units.</summary>
        public string PrevUnitId { get; private set; } = "";
        public string LastLinkId { get; private set; } = "";
        public string LastSlot { get; private set; } = "";

        public void Remember(string unitId, string linkId, string slotId)
        {
            if (!string.IsNullOrEmpty(unitId) && unitId != LastUnitId) { PrevUnitId = LastUnitId; LastUnitId = unitId; }
            if (!string.IsNullOrEmpty(linkId)) LastLinkId = linkId;
            if (!string.IsNullOrEmpty(slotId)) LastSlot = slotId;
        }

        Canvas _canvas;
        Image _chatBg;
        Text[] _rows;
        InputField _input;
        GameObject _inputGo;
        GameObject _popupGo;
        Text _popupTitle, _popupBody, _popupHint;
        Font _font;

        bool _open, _popupOpen;
        int _pending;
        CursorLockMode _cursorBefore = CursorLockMode.Locked;
        bool _cursorSaved;
        bool _panelWasEnabled = true;

        readonly List<string> _history = new List<string>(HistoryMax);
        int _histIdx;                                // == _history.Count: editing a fresh line
        string _draft = "";
        int _chatScroll;                             // lines above the newest that are hidden while open
        int _lastShown = -1, _lastChatVersion = -1, _lastScroll = -1;

        readonly List<string> _popupLines = new List<string>(64);
        int _popupOffset;
        readonly StringBuilder _sb = new StringBuilder(2048);

        // Zonio events written to the chat when they change (replaces the status text of the old HUD panel)
        bool _evInit, _evReality1, _evCanAssemble;
        string _evConn = "", _evReject = "";

        void Awake()
        {
            Chat = new ConsoleChat();
            Registry = ConsoleCommands.CreateDefault();
        }

        void Start()
        {
            Actions = new ConsoleActions(Boot);
            BuildUi();
            Chat.Add(ChatKind.Info, "Konzole: Enter nebo F1 otevře, //help = příkazy.", Time.unscaledTime);
        }

        // ------------------------------------------------------------------ per frame

        void Update()
        {
            if (Boot == null || _canvas == null) return;

            WatchZonio();

            if (Input.GetKeyDown(KeyCode.F1)) HandleKey(KeyCode.F1);
            // Enter at an elevator door belongs to the floor selector (ElevatorPanel: "Enter = jet"); there F1 opens the console.
            if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter))
            {
                if (Active || !AtElevatorDoor()) HandleKey(KeyCode.Return);
            }
            if (Input.GetKeyDown(KeyCode.Escape)) HandleKey(KeyCode.Escape);
            if (Input.GetKeyDown(KeyCode.UpArrow)) HandleKey(KeyCode.UpArrow);
            if (Input.GetKeyDown(KeyCode.DownArrow)) HandleKey(KeyCode.DownArrow);
            if (Input.GetKeyDown(KeyCode.PageUp)) HandleKey(KeyCode.PageUp);
            if (Input.GetKeyDown(KeyCode.PageDown)) HandleKey(KeyCode.PageDown);
            float wheel = Input.mouseScrollDelta.y;
            if (wheel != 0f && Active) Scroll(wheel > 0f ? 3 : -3);

            // the InputField drops focus when it handles Enter itself; keep typing possible while the console is open
            if (_open && !_popupOpen && _input != null && !_input.isFocused) _input.ActivateInputField();

            RefreshChat();
        }

        bool AtElevatorDoor()
        {
            return Boot.Panel != null && Boot.Panel.Shaft != null;
        }

        // ------------------------------------------------------------------ keys (keyboard and oracle share this)

        /// <summary>One key of the console. Returns true when the console consumed it. The oracle step <c>key</c> calls this, exactly as <see cref="Update"/> does for the keyboard.</summary>
        public bool HandleKey(KeyCode key)
        {
            switch (key)
            {
                case KeyCode.F1:
                    if (_popupOpen) return true;
                    if (_open) Close(); else Open();
                    return true;
                case KeyCode.Return:
                case KeyCode.KeypadEnter:
                    if (_popupOpen) { ClosePopup(); return true; }
                    if (!_open) { Open(); return true; }
                    Submit(_input.text);
                    return true;
                case KeyCode.Escape:
                    if (_popupOpen) { ClosePopup(); return true; }
                    if (_open) { Close(); return true; }
                    return false;
                case KeyCode.UpArrow:
                    if (_popupOpen) { Scroll(1); return true; }
                    if (_open) { HistoryStep(-1); return true; }
                    return false;
                case KeyCode.DownArrow:
                    if (_popupOpen) { Scroll(-1); return true; }
                    if (_open) { HistoryStep(1); return true; }
                    return false;
                case KeyCode.PageUp:
                    if (Active) { Scroll(_popupOpen ? PopupVisibleLines - 2 : ChatRows - 2); return true; }
                    return false;
                case KeyCode.PageDown:
                    if (Active) { Scroll(-(_popupOpen ? PopupVisibleLines - 2 : ChatRows - 2)); return true; }
                    return false;
            }
            return false;
        }

        /// <summary>Puts <paramref name="text"/> into the input line as if typed. False (and nothing typed) when the console is not open for input.</summary>
        public bool TypeText(string text)
        {
            if (!_open || _popupOpen || _input == null) return false;
            _input.text = text ?? "";
            _input.caretPosition = _input.text.Length;
            _histIdx = _history.Count;
            return true;
        }

        public string InputText { get { return _input != null ? _input.text : ""; } }

        void HistoryStep(int delta)
        {
            if (_history.Count == 0) return;
            if (_histIdx == _history.Count) _draft = _input.text;
            _histIdx = Mathf.Clamp(_histIdx + delta, 0, _history.Count);
            _input.text = _histIdx == _history.Count ? _draft : _history[_histIdx];
            _input.caretPosition = _input.text.Length;
        }

        void Scroll(int lines)
        {
            if (_popupOpen)
            {
                _popupOffset = Mathf.Clamp(_popupOffset - lines, 0, Mathf.Max(0, _popupLines.Count - PopupVisibleLines));
                RenderPopup();
            }
            else
            {
                _chatScroll = Mathf.Clamp(_chatScroll + lines, 0, Mathf.Max(0, Chat.Count - ChatRows));
            }
        }

        // ------------------------------------------------------------------ open / close

        void Open()
        {
            _open = true;
            _inputGo.SetActive(true);
            _input.text = "";
            _histIdx = _history.Count;
            _chatScroll = 0;
            _input.ActivateInputField();
            ApplyActive();
            WorkshopUiLog.Info("ui", "console open cursor=" + Cursor.lockState);
        }

        void Close()
        {
            _open = false;
            _inputGo.SetActive(false);
            _input.DeactivateInputField();
            _chatScroll = 0;
            ApplyActive();
            WorkshopUiLog.Info("ui", "console close cursor=" + Cursor.lockState);
        }

        /// <summary>Cursor, walker and the elevator panel follow <see cref="Active"/>. The cursor goes back to what it was before the console took it.</summary>
        void ApplyActive()
        {
            bool active = Active;
            var walker = Boot.Walker;
            if (active)
            {
                if (!_cursorSaved) { _cursorBefore = Cursor.lockState; _cursorSaved = true; }
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;
                if (walker != null) walker.SetConsoleActive(true);
                if (Boot.Panel != null && Boot.Panel.enabled) { _panelWasEnabled = true; Boot.Panel.enabled = false; }   // its Enter / arrows / digits must not ride while we type
            }
            else
            {
                if (walker != null) walker.SetConsoleActive(false);
                if (_cursorSaved) { Cursor.lockState = _cursorBefore; Cursor.visible = _cursorBefore != CursorLockMode.Locked; _cursorSaved = false; }
                if (Boot.Panel != null && _panelWasEnabled) Boot.Panel.enabled = true;
            }
        }

        // ------------------------------------------------------------------ commands

        /// <summary>Echoes and runs one input line. The result comes back as chat lines (and a popup for more than one line).</summary>
        public void Submit(string rawLine)
        {
            string line = (rawLine ?? "").Trim();
            if (_input != null) { _input.text = ""; }
            if (line.Length == 0) return;
            if (_history.Count == 0 || _history[_history.Count - 1] != line)
            {
                if (_history.Count >= HistoryMax) _history.RemoveAt(0);
                _history.Add(line);
            }
            _histIdx = _history.Count; _draft = "";
            _chatScroll = 0;
            Say(ChatKind.Echo, "> " + line);
            CommandsRun++;
            LastCommand = line;
            WorkshopUiLog.Info("ui", "console exec " + line);
            Execute(line);
        }

        void Execute(string line)
        {
            var p = ConsoleParser.Parse(line);
            if (!p.IsCommand) { Say(ChatKind.Err, "ERR " + p.Error); return; }
            if (p.Error.Length > 0) { Say(ChatKind.Err, "ERR " + p.Error); return; }
            var cmd = Registry.Find(p.Name);
            if (cmd == null)
            {
                string s = Registry.Suggest(p.Name);
                Say(ChatKind.Err, "ERR neznámý příkaz //" + p.Name + (s != null ? " (myslel jsi //" + s + "?)" : "") + ". //help = seznam");
                return;
            }
            string usage = ConsoleParser.Prefix + cmd.Name + (cmd.Usage.Length > 0 ? " " + cmd.Usage : "");
            if (p.Args.Length < cmd.MinArgs) { Say(ChatKind.Err, "ERR chybí argument. Použití: " + usage + "  (" + cmd.Summary + ")"); return; }
            if (cmd.MaxArgs >= 0 && p.Args.Length > cmd.MaxArgs) { Say(ChatKind.Err, "ERR příliš mnoho argumentů. Použití: " + usage); return; }
            if (cmd.NeedsZonio)
            {
                string gate = Actions.GateError(false);
                if (gate != null) { Say(ChatKind.Err, "ERR " + gate); return; }
            }
            var call = new ConsoleCall { View = this, Command = cmd, Args = p.Args };
            try { cmd.Handler(call); }
            catch (Exception e)
            {
                // a broken handler must not take the console down; the text goes to the UI log, not to Debug.LogError (that would count as a client error)
                WorkshopUiLog.Warn("ui", "console handler //" + cmd.Name + " threw " + e.GetType().Name + ": " + e.Message);
                Say(ChatKind.Err, "ERR vnitřní chyba příkazu //" + cmd.Name + ": " + e.Message);
            }
        }

        /// <summary>Runs a handler coroutine; <see cref="Pending"/> is non-zero until it ends (the oracle waits for it).</summary>
        public void RunCommandCoroutine(IEnumerator co)
        {
            StartCoroutine(Tracked(co));
        }

        IEnumerator Tracked(IEnumerator co)
        {
            _pending++;
            yield return co;
            _pending--;
        }

        /// <summary>Adds a chat line (also to the UI log, so the oracle and a reviewer can read the answers from the file).</summary>
        public void Say(ChatKind kind, string text)
        {
            Chat.Add(kind, text, Time.unscaledTime);
            if (kind == ChatKind.Ok || kind == ChatKind.Err || kind == ChatKind.Event)
                WorkshopUiLog.Write(kind == ChatKind.Err ? WorkshopUiLog.Level.Warn : WorkshopUiLog.Level.Info, "ui", "console reply " + text);
        }

        // ------------------------------------------------------------------ popup

        public void ShowPopup(string title, IList<string> lines)
        {
            PopupTitle = title ?? "";
            _popupLines.Clear();
            if (lines != null)
            {
                for (int i = 0; i < lines.Count; i++) AddWrappedPopupLine(lines[i] ?? "");
            }
            _popupOffset = 0;
            _popupOpen = true;
            _popupGo.SetActive(true);
            if (_open) _input.DeactivateInputField();
            RenderPopup();
            ApplyActive();
            WorkshopUiLog.Info("ui", "console popup open title=\"" + PopupTitle + "\" lines=" + _popupLines.Count);
        }

        void AddWrappedPopupLine(string line)
        {
            string t = line.TrimEnd('\r', '\n');
            if (t.Length <= PopupWrapColumns) { _popupLines.Add(t); return; }
            string indent = "";
            do
            {
                int take = t.Length;
                if (take > PopupWrapColumns - indent.Length)
                {
                    take = PopupWrapColumns - indent.Length;
                    int sp = t.LastIndexOf(' ', take - 1, take);
                    if (sp > take / 2) take = sp;
                }
                _popupLines.Add(indent + t.Substring(0, take).TrimEnd());
                t = t.Substring(take).TrimStart();
                indent = "  ";
            } while (t.Length > 0);
        }

        public void ClosePopup()
        {
            if (!_popupOpen) return;
            _popupOpen = false;
            _popupGo.SetActive(false);
            if (_open) _input.ActivateInputField();
            ApplyActive();
            WorkshopUiLog.Info("ui", "console popup close");
        }

        void RenderPopup()
        {
            _popupTitle.text = PopupTitle;
            int max = Mathf.Min(_popupLines.Count, _popupOffset + PopupVisibleLines);
            _sb.Length = 0;
            for (int i = _popupOffset; i < max; i++) _sb.Append(_popupLines[i]).Append('\n');
            _popupBody.text = _sb.ToString();
            _popupHint.text = "Esc / Enter / klik = zavřít" + (_popupLines.Count > PopupVisibleLines
                ? "     šipky, kolečko, PgUp/PgDn = posun     řádky " + (_popupOffset + 1) + "-" + max + " z " + _popupLines.Count : "");
        }

        /// <summary>True when the popup text contains <paramref name="needle"/> (all lines, not only the visible ones). Oracle check <c>popup~</c>.</summary>
        public bool PopupContains(string needle)
        {
            if (!_popupOpen || string.IsNullOrEmpty(needle)) return false;
            for (int i = 0; i < _popupLines.Count; i++) if (_popupLines[i].IndexOf(needle, StringComparison.Ordinal) >= 0) return true;
            return false;
        }

        public int PopupLineCount { get { return _popupLines.Count; } }

        // ------------------------------------------------------------------ chat rendering

        void RefreshChat()
        {
            int shown;
            if (_open || _popupOpen) shown = Mathf.Min(ChatRows, Chat.Count);
            else
            {
                shown = 0;
                float now = Time.unscaledTime;
                int cap = Mathf.Min(ChatRows, Chat.Count);
                for (int i = 0; i < cap; i++)
                {
                    ChatKind k; float at;
                    Chat.Get(i, out k, out at);
                    if (now - at > RecentSeconds) break;
                    shown = i + 1;
                }
            }
            bool bg = _open;
            if (_chatBg.enabled != bg) _chatBg.enabled = bg;
            if (shown == _lastShown && Chat.Version == _lastChatVersion && _chatScroll == _lastScroll) return;
            _lastShown = shown; _lastChatVersion = Chat.Version; _lastScroll = _chatScroll;
            int scroll = Mathf.Clamp(_chatScroll, 0, Mathf.Max(0, Chat.Count - shown));
            for (int row = 0; row < ChatRows; row++)
            {
                var t = _rows[row];
                if (row >= shown) { if (t.gameObject.activeSelf) t.gameObject.SetActive(false); continue; }
                ChatKind kind; float at;
                t.text = Chat.Get(row + scroll, out kind, out at);
                t.color = ColorOf(kind);
                if (!t.gameObject.activeSelf) t.gameObject.SetActive(true);
            }
        }

        static Color ColorOf(ChatKind k)
        {
            switch (k)
            {
                case ChatKind.Ok: return new Color(0.55f, 0.95f, 0.65f);
                case ChatKind.Err: return new Color(1f, 0.50f, 0.42f);
                case ChatKind.Echo: return new Color(0.62f, 0.72f, 1f);
                case ChatKind.Event: return new Color(1f, 0.85f, 0.40f);
                default: return Color.white;
            }
        }

        // ------------------------------------------------------------------ Zonio events in the chat

        /// <summary>
        /// Status that the old HUD panel showed permanently is now a chat event when it CHANGES: reality, upstream connection, canAssemble (with the reason).
        /// Compares cached values every frame; builds text only on a change.
        /// </summary>
        void WatchZonio()
        {
            var z = Boot.Zonio;
            if (z == null || !z.Probed) return;
            if (z.Reality1Enabled && !z.UnitsProbed) return;   // capabilities arrive with the first units snapshot; before it canAssemble is a false "read-only"
            string conn = z.LatestState != null ? z.LatestState.connectionState : "";
            bool can = z.Capabilities != null && z.Capabilities.canAssemble;
            string reject = z.Capabilities != null ? z.Capabilities.rejectReason : "";
            bool r1 = z.Reality1Enabled;
            if (!_evInit)
            {
                _evInit = true; _evReality1 = r1; _evConn = conn; _evCanAssemble = can; _evReject = reject;
                if (r1) Say(ChatKind.Event, "Reality 1: Zonio lab. upstream " + (conn.Length > 0 ? conn : "(zatím bez stavu)") + ", " + (can ? "stavět jde" : "read-only (" + (string.IsNullOrEmpty(reject) ? "upstream-readonly" : reject) + ")") + ". //status, //units");
                else Say(ChatKind.Event, "Reality 2: Zonio lab není aktivní (příkazy Zonia hlásí nedostupnost).");
                return;
            }
            if (!r1) return;
            if (conn != _evConn)
            {
                Say(ChatKind.Event, "upstream: " + (_evConn.Length > 0 ? _evConn : "-") + " -> " + (conn.Length > 0 ? conn : "-"));
                _evConn = conn;
            }
            if (can != _evCanAssemble || reject != _evReject)
            {
                Say(ChatKind.Event, can ? "stavění povoleno (canAssemble)" : "stavění zakázáno: read-only (" + (string.IsNullOrEmpty(reject) ? "upstream-readonly" : reject) + ")");
                _evCanAssemble = can; _evReject = reject;
            }
            if (r1 != _evReality1) _evReality1 = r1;
        }

        // ------------------------------------------------------------------ UI construction

        void BuildUi()
        {
            _font = Font.CreateDynamicFontFromOSFont(new[] { "Consolas", "Courier New" }, FontSize);   // monospace: tables in the popup line up
            if (_font == null) _font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            if (EventSystem.current == null)
            {
                var es = new GameObject("EventSystem");
                es.AddComponent<EventSystem>();
                es.AddComponent<StandaloneInputModule>();
            }

            var canvasGo = new GameObject("ConsoleCanvas");
            canvasGo.transform.SetParent(transform, false);
            _canvas = canvasGo.AddComponent<Canvas>();
            _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            _canvas.sortingOrder = 20;
            var scaler = canvasGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;   // scales with the resolution (1080p reference)
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;
            canvasGo.AddComponent<GraphicRaycaster>();

            // chat panel, bottom-left
            float panelH = ChatRows * RowHeight + 52f;
            var chat = NewRect("Chat", canvasGo.transform, new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(16f, 16f), new Vector2(PanelWidth, panelH));
            _chatBg = chat.gameObject.AddComponent<Image>();
            _chatBg.color = new Color(0.03f, 0.04f, 0.07f, 0.72f);
            _chatBg.raycastTarget = false;          // the chat never blocks a click meant for the world
            _chatBg.enabled = false;

            _rows = new Text[ChatRows];
            for (int i = 0; i < ChatRows; i++)
            {
                var rt = NewRect("Row", chat, new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(10f, 46f + i * RowHeight), new Vector2(PanelWidth - 20f, RowHeight));
                var t = rt.gameObject.AddComponent<Text>();
                StyleText(t, FontSize, FontStyle.Normal, Color.white, TextAnchor.LowerLeft);
                t.raycastTarget = false;
                t.horizontalOverflow = HorizontalWrapMode.Overflow;
                t.verticalOverflow = VerticalWrapMode.Overflow;
                t.gameObject.AddComponent<Shadow>().effectDistance = new Vector2(1.5f, -1.5f);   // readable on the 3D scene without a background
                rt.gameObject.SetActive(false);
                _rows[i] = t;
            }

            // input line (visible only while open)
            var inRt = NewRect("Input", chat, new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(8f, 8f), new Vector2(PanelWidth - 16f, 34f));
            _inputGo = inRt.gameObject;
            var inBg = _inputGo.AddComponent<Image>();
            inBg.color = new Color(0.10f, 0.12f, 0.18f, 0.95f);
            var txtRt = NewRect("Text", inRt, Vector2.zero, Vector2.one, new Vector2(0f, 0.5f), Vector2.zero, Vector2.zero);
            txtRt.offsetMin = new Vector2(10f, 2f); txtRt.offsetMax = new Vector2(-10f, -2f);
            var txt = txtRt.gameObject.AddComponent<Text>();
            StyleText(txt, FontSize, FontStyle.Normal, Color.white, TextAnchor.MiddleLeft);
            txt.supportRichText = false;
            var phRt = NewRect("Placeholder", inRt, Vector2.zero, Vector2.one, new Vector2(0f, 0.5f), Vector2.zero, Vector2.zero);
            phRt.offsetMin = new Vector2(10f, 2f); phRt.offsetMax = new Vector2(-10f, -2f);
            var ph = phRt.gameObject.AddComponent<Text>();
            StyleText(ph, FontSize, FontStyle.Italic, new Color(1f, 1f, 1f, 0.35f), TextAnchor.MiddleLeft);
            ph.text = "//help = seznam příkazů";
            _input = _inputGo.AddComponent<InputField>();
            _input.targetGraphic = inBg;
            _input.textComponent = txt;
            _input.placeholder = ph;
            _input.lineType = InputField.LineType.SingleLine;
            _input.characterLimit = 240;
            _input.caretBlinkRate = 0.85f;
            _input.customCaretColor = true;
            _input.caretColor = Color.white;
            _inputGo.SetActive(false);

            // popup, centred; the whole window is one button: a click anywhere closes it (Esc / Enter too)
            var pop = NewRect("Popup", canvasGo.transform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -150f), new Vector2(PopupW, PopupH));
            _popupGo = pop.gameObject;
            var popBg = _popupGo.AddComponent<Image>();
            popBg.color = new Color(0.04f, 0.06f, 0.10f, 0.97f);
            var popBtn = _popupGo.AddComponent<Button>();
            popBtn.targetGraphic = popBg;
            popBtn.transition = Selectable.Transition.None;
            popBtn.onClick.AddListener(ClosePopup);
            var tRt = NewRect("Title", pop, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(24f, -16f), new Vector2(PopupW - 48f, 34f));
            _popupTitle = tRt.gameObject.AddComponent<Text>();
            StyleText(_popupTitle, 24, FontStyle.Bold, new Color(0.95f, 0.78f, 0.30f), TextAnchor.UpperLeft);
            var bRt = NewRect("Body", pop, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(24f, -62f), new Vector2(PopupW - 48f, PopupBodyH));
            bRt.gameObject.AddComponent<RectMask2D>();
            _popupBody = bRt.gameObject.AddComponent<Text>();
            StyleText(_popupBody, PopupFont, FontStyle.Normal, new Color(0.88f, 0.93f, 1f), TextAnchor.UpperLeft);
            _popupBody.horizontalOverflow = HorizontalWrapMode.Overflow;
            _popupBody.verticalOverflow = VerticalWrapMode.Overflow;
            _popupBody.supportRichText = false;
            var hRt = NewRect("Hint", pop, new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(24f, 12f), new Vector2(PopupW - 48f, 28f));
            _popupHint = hRt.gameObject.AddComponent<Text>();
            StyleText(_popupHint, 16, FontStyle.Italic, new Color(0.65f, 0.72f, 0.85f), TextAnchor.LowerLeft);
            _popupGo.SetActive(false);
        }

        static RectTransform NewRect(string name, Transform parent, Vector2 anchorMin, Vector2 anchorMax, Vector2 pivot, Vector2 pos, Vector2 size)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var rt = go.AddComponent<RectTransform>();
            rt.anchorMin = anchorMin; rt.anchorMax = anchorMax; rt.pivot = pivot;
            rt.anchoredPosition = pos; rt.sizeDelta = size;
            return rt;
        }

        void StyleText(Text t, int size, FontStyle style, Color col, TextAnchor anchor)
        {
            t.font = _font; t.fontSize = size; t.fontStyle = style; t.color = col; t.alignment = anchor;
            t.supportRichText = false;     // texts contain "<jednotka>" style synopses and log lines: no tag parsing
            t.horizontalOverflow = HorizontalWrapMode.Wrap;
            t.verticalOverflow = VerticalWrapMode.Truncate;
        }
    }
}
