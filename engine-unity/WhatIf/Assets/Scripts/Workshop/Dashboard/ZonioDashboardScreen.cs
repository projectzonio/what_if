using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.UI;

namespace WhatIf.Workshop.Client
{
    /// <summary>
    /// Fullscreen in-game Zonio dashboard (WI-066, no browser / no Application.OpenURL):
    /// displays upstream state, active units (family, slot, lifecycle, telemetry quality and live values via <see cref="ZonioTelemetryText"/>),
    /// and active links. Opened by <c>//dash</c>, closed by Esc / F1 (through <see cref="ConsoleView"/>) or the Close button.
    /// Zero per-frame allocations when closed (<c>Update</c> returns immediately); while open, text is rebuilt only when
    /// <see cref="ZonioWorkshopClient.TelemetryVersion"/>, <c>UnitsVersion</c>, or <c>StateVersion</c> changes.
    /// </summary>
    public sealed class ZonioDashboardScreen : MonoBehaviour
    {
        public const string OracleMutantEnv = "WHATIF_ORACLE_MUTANT";
        public const string MutantEmptyData = "dash-empty";
        public const string MutantEmptyDataAlias = "empty-data";

        const int MaxCards = 12;          // návrh, nezměřeno: pre-allocated 3x4 unit cards
        const int Columns = 3;
        const float CardGap = 14f;

        sealed class UnitCard
        {
            public GameObject Root;
            public Image Accent;
            public Text Header;
            public Text Quality;
            public Text Values;
        }

        WorkshopBootstrap _boot;
        ConsoleView _console;
        GameObject _canvasGo;
        Font _font;
        Text _upstreamText;
        Text _summaryText;
        Text _bannerText;
        Text _linksText;
        readonly UnitCard[] _cards = new UnitCard[MaxCards];
        readonly StringBuilder _sb = new StringBuilder(512);

        bool _open;
        bool _emptyMutant;
        int _lastTelemetryVersion = -1;
        int _lastUnitsVersion = -1;
        int _lastStateVersion = -1;

        public bool IsOpen { get { return _open; } }

        void Awake()
        {
            string mutant = Environment.GetEnvironmentVariable(OracleMutantEnv);
            if (string.Equals(mutant, MutantEmptyData, StringComparison.Ordinal) ||
                string.Equals(mutant, MutantEmptyDataAlias, StringComparison.Ordinal))
            {
                _emptyMutant = true;
                WorkshopUiLog.Warn("ui", "MUTANT " + mutant + " applied (dashboard renders empty unit data)");
            }
        }

        public void Open(ConsoleView console)
        {
            if (console == null || console.Boot == null) return;
            _console = console;
            _boot = console.Boot;
            if (_canvasGo == null) BuildUi();
            _open = true;
            _canvasGo.SetActive(true);
            _lastTelemetryVersion = -1;
            _lastUnitsVersion = -1;
            _lastStateVersion = -1;
            RefreshContent(logOpen: true);
        }

        public void Close(bool closeConsole)
        {
            if (!_open) return;
            _open = false;
            if (_canvasGo != null) _canvasGo.SetActive(false);
            WorkshopUiLog.Info("ui", "dashboard close");
            if (closeConsole && _console != null && _console.IsOpen)
            {
                _console.HandleKey(KeyCode.Escape);
            }
        }

        void Update()
        {
            if (!_open) return;

            if (_console != null && !_console.IsOpen)
            {
                Close(closeConsole: false);
                return;
            }

            var z = _boot != null ? _boot.Zonio : null;
            if (z != null && (z.TelemetryVersion != _lastTelemetryVersion ||
                              z.UnitsVersion != _lastUnitsVersion ||
                              z.StateVersion != _lastStateVersion))
            {
                RefreshContent(logOpen: false);
            }
        }

        void RefreshContent(bool logOpen)
        {
            var z = _boot != null ? _boot.Zonio : null;
            if (z != null)
            {
                _lastTelemetryVersion = z.TelemetryVersion;
                _lastUnitsVersion = z.UnitsVersion;
                _lastStateVersion = z.StateVersion;
            }

            string conn = z != null && z.LatestState != null ? (z.LatestState.connectionState ?? "offline") : "offline";
            string sync = z != null && z.LatestState != null ? (z.LatestState.syncMode ?? "offline") : "offline";
            string runId = z != null && !string.IsNullOrEmpty(z.UnitsRunId) ? z.UnitsRunId
                : (z != null && z.LatestState != null ? (z.LatestState.runId ?? "-") : "-");
            string labState = z != null && z.LatestState != null ? (z.LatestState.labActivityState ?? "-") : "-";
            long tick = z != null && z.LatestState != null ? z.LatestState.simTick : 0;
            bool r1 = z != null && z.Reality1Enabled;
            bool canAssemble = z != null && z.Capabilities != null && z.Capabilities.canAssemble;
            string reject = z != null && z.Capabilities != null ? z.Capabilities.rejectReason : "";
            string upKind = z != null && z.Capabilities != null ? z.Capabilities.upstreamKind : "offline";

            _sb.Length = 0;
            _sb.Append("Upstream: ").Append(conn)
               .Append(" (").Append(upKind).Append(')')
               .Append("   |   Režim: ").Append(sync)
               .Append("   |   Stavění: ").Append(canAssemble ? "povoleno" : "read-only (" + (string.IsNullOrEmpty(reject) ? "readonly" : reject) + ")")
               .Append("   |   Run: ").Append(string.IsNullOrEmpty(runId) ? "-" : runId)
               .Append("   |   Lab: ").Append(labState)
               .Append("   |   Tick: ").Append(tick);
            _upstreamText.text = _sb.ToString();

            int activeUnits = 0, okCnt = 0, staleCnt = 0, unavailCnt = 0, faultCnt = 0;
            int activeLinks = 0;
            int cardIdx = 0;

            if (!_emptyMutant && z != null && r1 && z.Units != null)
            {
                IReadOnlyList<ZonioUnitDescriptor> units = z.Units;
                for (int i = 0; i < units.Count; i++)
                {
                    var u = units[i];
                    if (u == null || string.Equals(u.lifecycleState, "removed", StringComparison.OrdinalIgnoreCase)) continue;
                    activeUnits++;
                    string q = ZonioTelemetryText.QualityOf(u);
                    if (q == ZonioTelemetryQuality.Ok) okCnt++;
                    else if (q == ZonioTelemetryQuality.Stale) staleCnt++;
                    else if (q == ZonioTelemetryQuality.Unreadable) unavailCnt++;
                    else if (q == ZonioTelemetryQuality.Fault) faultCnt++;

                    if (cardIdx < MaxCards)
                    {
                        PopulateCard(_cards[cardIdx], u, q);
                        _cards[cardIdx].Root.SetActive(true);
                        cardIdx++;
                    }
                }
            }

            for (int i = cardIdx; i < MaxCards; i++)
            {
                _cards[i].Root.SetActive(false);
            }

            if (!_emptyMutant && z != null && r1 && z.Links != null)
            {
                _sb.Length = 0;
                _sb.Append("Vazby: ");
                int shownLinks = 0;
                for (int i = 0; i < z.Links.Count; i++)
                {
                    var l = z.Links[i];
                    if (!ConsoleActions.IsActive(l)) continue;
                    activeLinks++;
                    if (shownLinks < 6)
                    {
                        if (shownLinks > 0) _sb.Append("   |   ");
                        _sb.Append(l.linkId).Append(": ").Append(l.sourceUnitId).Append(" -> ").Append(l.targetUnitId)
                           .Append(" (").Append(l.kind).Append(", ").Append(l.state).Append(')');
                        shownLinks++;
                    }
                }
                if (activeLinks == 0) _sb.Append("(žádné aktivní vazby)");
                else if (activeLinks > shownLinks) _sb.Append("   (+").Append(activeLinks - shownLinks).Append(" dalších)");
                _linksText.text = _sb.ToString();
            }
            else
            {
                _linksText.text = "Vazby: (žádné)";
            }

            _sb.Length = 0;
            _sb.Append("Jednotek: ").Append(activeUnits)
               .Append("   |   Vazeb: ").Append(activeLinks)
               .Append("   |   Telemetrie: ok ").Append(okCnt)
               .Append(", stale ").Append(staleCnt)
               .Append(", unreadable ").Append(unavailCnt)
               .Append(", fault ").Append(faultCnt);
            if (activeUnits > MaxCards) _sb.Append("   (zobrazeno prvních ").Append(MaxCards).Append(')');
            _summaryText.text = _sb.ToString();

            if (_emptyMutant)
            {
                _bannerText.gameObject.SetActive(true);
                _bannerText.color = new Color32(255, 150, 60, 255);
                _bannerText.text = "MUTANT: prázdná data dashboardu";
            }
            else if (!r1)
            {
                _bannerText.gameObject.SetActive(true);
                _bannerText.color = new Color32(255, 150, 60, 255);
                _bannerText.text = "Realita 2: Zonio lab není aktivní.";
            }
            else if (string.Equals(conn, "offline", StringComparison.OrdinalIgnoreCase))
            {
                _bannerText.gameObject.SetActive(true);
                _bannerText.color = new Color32(255, 90, 80, 255);
                _bannerText.text = "UPSTREAM OFFLINE — stav offline, čekám na spojení se Zonio simulací.";
            }
            else if (activeUnits == 0)
            {
                _bannerText.gameObject.SetActive(true);
                _bannerText.color = new Color32(190, 200, 215, 255);
                _bannerText.text = "Žádné aktivní jednotky. Použij //spawn <rodina> v konzoli.";
            }
            else
            {
                _bannerText.gameObject.SetActive(false);
            }

            if (logOpen)
            {
                WorkshopUiLog.Info("ui", "dashboard open units=" + activeUnits + " connection=" + conn + " r1=" + r1);
            }
        }

        void PopulateCard(UnitCard card, ZonioUnitDescriptor u, string q)
        {
            Color32 qCol = ZonioTelemetryText.ColorOf(q);
            card.Accent.color = qCol;

            _sb.Length = 0;
            _sb.Append(u.unitId).Append("  (").Append(u.family).Append(")  [")
               .Append(ConsoleActions.SlotLabel(u)).Append("]  ").Append(u.lifecycleState);
            card.Header.text = _sb.ToString();

            _sb.Length = 0;
            _sb.Append("Telemetrie: ").Append(ZonioTelemetryText.QualityWord(q))
               .Append("   čas: ").Append(string.IsNullOrEmpty(u.lastTelemetryUtc) ? "-" : u.lastTelemetryUtc);
            card.Quality.color = qCol;
            card.Quality.text = _sb.ToString();

            _sb.Length = 0;
            if (q == ZonioTelemetryQuality.Unreadable)
            {
                _sb.Append("[NEČITELNÉ] bez hodnoty (nikdy 0)");
            }
            else if (q == ZonioTelemetryQuality.Fault)
            {
                _sb.Append("[PORUCHA] bez hodnoty (nikdy 0)");
            }
            else
            {
                if (q == ZonioTelemetryQuality.Stale) _sb.Append("[zastaralé] ");
                bool any = false;
                if (u.values != null && u.values.Length > 0)
                {
                    for (int i = 0; i < u.values.Length; i++)
                    {
                        var m = u.values[i];
                        if (m == null) continue;
                        if (any) _sb.Append(i % 2 == 0 ? '\n' : ' ');
                        _sb.Append(m.key).Append(" = ");
                        ZonioTelemetryText.AppendMetricValue(_sb, m);
                        if (i % 2 == 0) _sb.Append("  ");
                        any = true;
                    }
                }
                if (u.actuators != null && u.actuators.Length > 0)
                {
                    if (any) _sb.Append('\n');
                    _sb.Append("Aktuátory: ");
                    for (int i = 0; i < u.actuators.Length; i++)
                    {
                        var a = u.actuators[i];
                        if (a == null) continue;
                        if (i > 0) _sb.Append(", ");
                        ZonioTelemetryText.AppendActuator(_sb, a);
                    }
                    any = true;
                }
                if (!any) _sb.Append("(zatím žádné metriky)");
            }
            card.Values.text = _sb.ToString();
        }

        // ------------------------------------------------------------------ UI construction

        void BuildUi()
        {
            _font = Font.CreateDynamicFontFromOSFont(new[] { "Consolas", "Courier New" }, 18);
            if (_font == null) _font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

            _canvasGo = new GameObject("DashboardCanvas");
            _canvasGo.transform.SetParent(transform, false);
            var canvas = _canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 25;
            var scaler = _canvasGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;
            _canvasGo.AddComponent<GraphicRaycaster>();

            var bgRt = MakeRect("Backdrop", _canvasGo.transform, Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
            var bgImg = bgRt.gameObject.AddComponent<Image>();
            bgImg.color = new Color(0.04f, 0.06f, 0.10f, 1.0f);

            // Header bar (positioned below WorkshopHud IMGUI box at top-left so HUD never overlaps the dashboard title)
            var hdrRt = MakeRect("Header", bgRt, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -156f), new Vector2(-48f, 104f));
            var hdrImg = hdrRt.gameObject.AddComponent<Image>();
            hdrImg.color = new Color(0.08f, 0.11f, 0.17f, 1.0f);

            var titleRt = MakeRect("TitleText", hdrRt, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, 1f), new Vector2(20f, -10f), new Vector2(-220f, 34f));
            var title = MakeText(titleRt, 26, FontStyle.Bold, new Color(0.95f, 0.97f, 1f), TextAnchor.MiddleLeft);
            title.text = "Zonio Dashboard — Dílna (herní přehled bez prohlížeče)";

            var upRt = MakeRect("UpstreamText", hdrRt, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, 1f), new Vector2(20f, -46f), new Vector2(-220f, 26f));
            _upstreamText = MakeText(upRt, 17, FontStyle.Normal, new Color(0.75f, 0.88f, 1f), TextAnchor.MiddleLeft);

            var sumRt = MakeRect("SummaryText", hdrRt, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, 1f), new Vector2(20f, -74f), new Vector2(-220f, 26f));
            _summaryText = MakeText(sumRt, 17, FontStyle.Normal, new Color(0.85f, 0.89f, 0.94f), TextAnchor.MiddleLeft);

            var closeRt = MakeRect("CloseButton", hdrRt, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-18f, 0f), new Vector2(170f, 46f));
            var closeImg = closeRt.gameObject.AddComponent<Image>();
            closeImg.color = new Color(0.22f, 0.28f, 0.38f, 1f);
            var closeBtn = closeRt.gameObject.AddComponent<Button>();
            closeBtn.targetGraphic = closeImg;
            closeBtn.onClick.AddListener(() => Close(closeConsole: true));
            var closeLblRt = MakeRect("Label", closeRt, Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
            var closeLbl = MakeText(closeLblRt, 18, FontStyle.Bold, Color.white, TextAnchor.MiddleCenter);
            closeLbl.text = "Zavřít (Esc)";

            // Body area
            var bodyRt = MakeRect("Body", bgRt, Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
            bodyRt.offsetMin = new Vector2(24f, 94f);
            bodyRt.offsetMax = new Vector2(-24f, -274f);

            var bannerRt = MakeRect("BannerText", bodyRt, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -20f), new Vector2(0f, 44f));
            _bannerText = MakeText(bannerRt, 22, FontStyle.Bold, new Color32(255, 150, 60, 255), TextAnchor.MiddleCenter);
            _bannerText.gameObject.SetActive(false);

            var gridRt = MakeRect("UnitsGrid", bodyRt, Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
            float totalW = 1920f - 48f;
            float totalH = 1080f - 274f - 94f;
            int rows = (MaxCards + Columns - 1) / Columns;
            float cardW = (totalW - CardGap * (Columns - 1)) / Columns;
            float cardH = (totalH - CardGap * (rows - 1)) / rows;

            for (int i = 0; i < MaxCards; i++)
            {
                int col = i % Columns;
                int row = i / Columns;
                float x = col * (cardW + CardGap);
                float y = -row * (cardH + CardGap);

                var cardRt = MakeRect("Card_" + i, gridRt, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(x, y), new Vector2(cardW, cardH));
                var cardBg = cardRt.gameObject.AddComponent<Image>();
                cardBg.color = new Color(0.09f, 0.12f, 0.18f, 0.96f);

                var accRt = MakeRect("Accent", cardRt, new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(0f, 0.5f), Vector2.zero, new Vector2(6f, 0f));
                var accImg = accRt.gameObject.AddComponent<Image>();
                accImg.color = Color.white;

                var chRt = MakeRect("HeaderText", cardRt, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, 1f), new Vector2(16f, -10f), new Vector2(-24f, 28f));
                var chTxt = MakeText(chRt, 18, FontStyle.Bold, Color.white, TextAnchor.MiddleLeft);

                var cqRt = MakeRect("QualityText", cardRt, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, 1f), new Vector2(16f, -38f), new Vector2(-24f, 24f));
                var cqTxt = MakeText(cqRt, 15, FontStyle.Normal, Color.white, TextAnchor.MiddleLeft);

                var cvRt = MakeRect("ValuesText", cardRt, new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(0f, 1f), new Vector2(16f, -66f), new Vector2(-24f, -74f));
                var cvTxt = MakeText(cvRt, 17, FontStyle.Normal, new Color(0.90f, 0.93f, 0.98f), TextAnchor.UpperLeft);

                _cards[i] = new UnitCard { Root = cardRt.gameObject, Accent = accImg, Header = chTxt, Quality = cqTxt, Values = cvTxt };
                cardRt.gameObject.SetActive(false);
            }

            // Footer bar
            var ftrRt = MakeRect("Footer", bgRt, new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 16f), new Vector2(-48f, 64f));
            var ftrImg = ftrRt.gameObject.AddComponent<Image>();
            ftrImg.color = new Color(0.08f, 0.11f, 0.17f, 0.98f);

            var lnkRt = MakeRect("LinksText", ftrRt, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, 1f), new Vector2(20f, -6f), new Vector2(-40f, 26f));
            _linksText = MakeText(lnkRt, 16, FontStyle.Normal, new Color(0.75f, 0.88f, 1f), TextAnchor.MiddleLeft);

            var hntRt = MakeRect("HintText", ftrRt, new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0f, 0f), new Vector2(20f, 6f), new Vector2(-40f, 24f));
            var hntTxt = MakeText(hntRt, 15, FontStyle.Normal, new Color(1f, 1f, 1f, 0.55f), TextAnchor.MiddleLeft);
            hntTxt.text = "Esc / F1 / klik na Zavřít = návrat do Dílny (kurzor se uzamkne)   |   Žádný prohlížeč (WI-066)";

            _canvasGo.SetActive(false);
        }

        static RectTransform MakeRect(string name, Transform parent, Vector2 anchorMin, Vector2 anchorMax, Vector2 pivot, Vector2 anchoredPos, Vector2 sizeDelta)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var rt = go.AddComponent<RectTransform>();
            rt.anchorMin = anchorMin;
            rt.anchorMax = anchorMax;
            rt.pivot = pivot;
            rt.anchoredPosition = anchoredPos;
            rt.sizeDelta = sizeDelta;
            return rt;
        }

        Text MakeText(RectTransform rt, int size, FontStyle style, Color color, TextAnchor align)
        {
            var t = rt.gameObject.AddComponent<Text>();
            t.font = _font;
            t.fontSize = size;
            t.fontStyle = style;
            t.color = color;
            t.alignment = align;
            t.supportRichText = false;
            t.horizontalOverflow = HorizontalWrapMode.Wrap;
            t.verticalOverflow = VerticalWrapMode.Truncate;
            t.raycastTarget = false;
            return t;
        }
    }
}
