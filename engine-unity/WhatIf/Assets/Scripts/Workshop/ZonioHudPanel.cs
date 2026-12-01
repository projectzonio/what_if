using System;
using System.Text;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace WhatIf.Workshop.Client
{
    /// <summary>
    /// Native uGUI side panel for Reality 1 (WI-032): ScreenSpaceOverlay 1920x1080 CanvasScaler,
    /// pre-allocated Texture2D + Color32[] chart, and zero per-frame GC allocations.
    /// Hidden when Reality 1 is disabled (404 zonio-observer-disabled).
    /// </summary>
    public sealed class ZonioHudPanel : MonoBehaviour
    {
        public ZonioWorkshopClient Zonio;
        public bool AutomationMode;
        public string DashboardUrlOverride;

        public const string DefaultDashboardUrl = "https://localhost:3000/home.html";
        const int ChartW = 396;
        const int ChartH = 160;

        Canvas _canvas;
        Text _statusText;
        Text _metricsText;
        Text _btnText;
        Button _openBtn;
        RawImage _chartImg;
        Texture2D _tex;
        Color32[] _pixels;

        readonly StringBuilder _sb = new StringBuilder(512);
        int _lastStateVersion = -1;
        int _lastSeriesVersion = -1;
        string _dashboardUrl = DefaultDashboardUrl;
        bool _cliOverrideValid;
        bool _cliOverrideInvalid;
        string _lastRejectedUrl = "";

        public string ActiveDashboardUrl => (_cliOverrideInvalid || !IsHttpsUrl(_dashboardUrl)) ? "" : _dashboardUrl;
        public string LastRejectedDashboardUrl => _lastRejectedUrl;

        /// <summary>WI-055: last dashboard outcome shown to the player ("opened &lt;url&gt;" or "unreachable &lt;url&gt;: &lt;reason&gt;"); oracle check <c>dashboard~</c>.</summary>
        public string LastDashboardMessage { get; private set; } = "";

        const string DashButtonLabel = "Open Zonio Dashboard (Tab = cursor)";
        bool _dashChecking;
        float _dashLabelUntil;

        static readonly Color32 ColBg = new Color32(16, 20, 28, 235);
        static readonly Color32 ColGrid = new Color32(42, 50, 66, 255);
        static readonly Color32 ColPwm = new Color32(255, 180, 50, 255);
        static readonly Color32 ColLux = new Color32(60, 210, 255, 255);
        static readonly Color32 ColTemp = new Color32(110, 235, 130, 255);
        static readonly Color32 ColGap = new Color32(235, 55, 65, 255);

        void Start()
        {
            BuildUi();
            ApplyCliDashboardOverride();
            if (_canvas != null) _canvas.enabled = false;
        }

        void OnDestroy()
        {
            if (_tex != null) Destroy(_tex);
        }

        void Update()
        {
            if (_dashLabelUntil > 0f && Time.unscaledTime > _dashLabelUntil)
            {
                _dashLabelUntil = 0f;
                if (_btnText != null) _btnText.text = DashButtonLabel;
            }
            if (Zonio == null || !Zonio.Reality1Enabled)
            {
                if (_canvas != null && _canvas.enabled) _canvas.enabled = false;
                return;
            }
            if (_canvas != null && !_canvas.enabled) _canvas.enabled = true;

            if (Zonio.StateVersion != _lastStateVersion && Zonio.LatestState != null)
            {
                _lastStateVersion = Zonio.StateVersion;
                UpdateStateText(Zonio.LatestState);
                Zonio.RecordDisplayed(Zonio.LastSampleRecvTicks);
            }

            if (Zonio.SeriesVersion != _lastSeriesVersion)
            {
                _lastSeriesVersion = Zonio.SeriesVersion;
                RedrawChart(Zonio.Series);
            }
        }

        void BuildUi()
        {
            var font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

            if (EventSystem.current == null)
            {
                var esGo = new GameObject("EventSystem");
                esGo.AddComponent<EventSystem>();
                esGo.AddComponent<StandaloneInputModule>();
            }

            var canvasGo = new GameObject("ZonioReality1Canvas");
            canvasGo.transform.SetParent(transform, false);
            _canvas = canvasGo.AddComponent<Canvas>();
            _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            _canvas.sortingOrder = 10;

            var scaler = canvasGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;
            canvasGo.AddComponent<GraphicRaycaster>();

            var panelGo = CreatePanel("Panel", canvasGo.transform, new Vector2(420f, 520f), new Vector2(-20f, -20f), new Color(0.06f, 0.08f, 0.11f, 0.88f));
            var header = CreateText("Header", panelGo.transform, font, 20, FontStyle.Bold, new Color(0.95f, 0.78f, 0.30f),
                new Vector2(12f, -10f), new Vector2(396f, 28f), "REALITY 1 — ZONIO LAB (READ-ONLY)");

            _statusText = CreateText("Status", panelGo.transform, font, 16, FontStyle.Normal, Color.white,
                new Vector2(12f, -42f), new Vector2(396f, 150f), "Waiting for state...");

            _metricsText = CreateText("Metrics", panelGo.transform, font, 17, FontStyle.Bold, new Color(0.82f, 0.94f, 1.0f),
                new Vector2(12f, -196f), new Vector2(396f, 88f), "PWM: -   Lux: -   Temp: -");

            var chartGo = new GameObject("Chart");
            chartGo.transform.SetParent(panelGo.transform, false);
            var crt = chartGo.AddComponent<RectTransform>();
            crt.anchorMin = new Vector2(0f, 1f);
            crt.anchorMax = new Vector2(0f, 1f);
            crt.pivot = new Vector2(0f, 1f);
            crt.anchoredPosition = new Vector2(12f, -290f);
            crt.sizeDelta = new Vector2(ChartW, ChartH);
            _chartImg = chartGo.AddComponent<RawImage>();

            _tex = new Texture2D(ChartW, ChartH, TextureFormat.RGBA32, false);
            _tex.filterMode = FilterMode.Point;
            _tex.wrapMode = TextureWrapMode.Clamp;
            _pixels = new Color32[ChartW * ChartH];
            _chartImg.texture = _tex;
            ClearPixels();
            _tex.SetPixels32(_pixels);
            _tex.Apply(false);

            var legend = CreateText("Legend", panelGo.transform, font, 13, FontStyle.Normal, new Color(0.75f, 0.80f, 0.88f),
                new Vector2(12f, -454f), new Vector2(396f, 20f), "PWM (amber) | Lux (cyan) | Canopy C (green) | Gap (red)");

            var btnGo = new GameObject("DashboardButton");
            btnGo.transform.SetParent(panelGo.transform, false);
            var brt = btnGo.AddComponent<RectTransform>();
            brt.anchorMin = new Vector2(0f, 1f);
            brt.anchorMax = new Vector2(0f, 1f);
            brt.pivot = new Vector2(0f, 1f);
            brt.anchoredPosition = new Vector2(12f, -478f);
            brt.sizeDelta = new Vector2(396f, 32f);
            var btnBg = btnGo.AddComponent<Image>();
            btnBg.color = new Color(0.18f, 0.38f, 0.62f, 1f);
            _openBtn = btnGo.AddComponent<Button>();
            _openBtn.targetGraphic = btnBg;
            _openBtn.onClick.AddListener(OnOpenDashboardClicked);
            _btnText = CreateText("BtnLabel", btnGo.transform, font, 15, FontStyle.Bold, Color.white,
                Vector2.zero, new Vector2(396f, 32f), DashButtonLabel);
            _btnText.alignment = TextAnchor.MiddleCenter;
            _btnText.resizeTextForBestFit = true;   // the unreachable message (URL + reason) must fit the 32 px button
            _btnText.resizeTextMinSize = 9;
            _btnText.resizeTextMaxSize = 15;
        }

        static bool IsHttpsUrl(string url)
        {
            return !string.IsNullOrWhiteSpace(url)
                && Uri.TryCreate(url, UriKind.Absolute, out var uri)
                && string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase);
        }

        void ApplyCliDashboardOverride()
        {
            if (string.IsNullOrEmpty(DashboardUrlOverride)) return;
            if (IsHttpsUrl(DashboardUrlOverride))
            {
                _dashboardUrl = DashboardUrlOverride;
                _cliOverrideValid = true;
            }
            else
            {
                _cliOverrideInvalid = true;
                RejectDashboardUrl(DashboardUrlOverride);
            }
            UpdateButtonInteractable();
        }

        void RejectDashboardUrl(string url)
        {
            if (!string.Equals(_lastRejectedUrl, url, StringComparison.Ordinal))
            {
                _lastRejectedUrl = url;
                Debug.Log("WORKSHOP zonio dashboardUrl rejected (https-only): " + url);
            }
        }

        void UpdateButtonInteractable()
        {
            if (_openBtn != null)
                _openBtn.interactable = !_cliOverrideInvalid && IsHttpsUrl(_dashboardUrl);
        }

        void OnOpenDashboardClicked()
        {
            if (AutomationMode) return;
            if (_cliOverrideInvalid || !IsHttpsUrl(_dashboardUrl))
            {
                ShowDashboardMessage(WorkshopUiLog.Level.Warn, "Dashboard URL rejected (https only): " + (_cliOverrideInvalid ? DashboardUrlOverride : _dashboardUrl));
                return;
            }
            if (_dashChecking || Zonio == null || Zonio.Client == null) return;
            StartCoroutine(CheckAndOpenDashboard(_dashboardUrl));
        }

        // WI-055 (defect U10): before, the button opened https://localhost:3000 blind and the browser showed "connection refused"
        // with no trace. Now the server probes the URL (TCP per resolved address + HTTPS GET, GET /v0/zonio/dashboard) and the
        // browser opens only when it is reachable; otherwise the button shows URL + reason and the UI log keeps it.
        System.Collections.IEnumerator CheckAndOpenDashboard(string url)
        {
            _dashChecking = true;
            if (_btnText != null) _btnText.text = "Checking " + url + " ...";
            WorkshopUiLog.Info("url", "dashboard check " + url);
            ZonioDashboardProbe probe = null; string err = null;
            yield return Zonio.Client.Get<ZonioDashboardProbe>("/v0/zonio/dashboard?url=" + Uri.EscapeDataString(url), r => { probe = r.Body; err = r.Error; });
            _dashChecking = false;
            if (probe == null)
            {
                ShowDashboardMessage(WorkshopUiLog.Level.Warn, "Dashboard check failed (" + url + "): server " + (err ?? "no answer"));
                yield break;
            }
            string addrs = FormatAddresses(probe.addresses);
            if (!probe.reachable)
            {
                ShowDashboardMessage(WorkshopUiLog.Level.Warn, "Dashboard unreachable " + probe.url + ": " + probe.error + (addrs.Length > 0 ? " [" + addrs + "]" : ""));
                yield break;
            }
            ShowDashboardMessage(WorkshopUiLog.Level.Info, "Dashboard opened " + probe.url + " (HTTP " + probe.httpStatus + ", " + addrs + ")");
            WorkshopUiLog.Info("url", "Application.OpenURL " + probe.url);
            Application.OpenURL(probe.url);
        }

        void ShowDashboardMessage(WorkshopUiLog.Level level, string msg)
        {
            LastDashboardMessage = msg;
            if (_btnText != null) _btnText.text = msg;
            _dashLabelUntil = Time.unscaledTime + 8f;   // návrh, nezměřeno: long enough to read URL + reason
            WorkshopUiLog.Write(level, "ui", "dashboard message: " + msg);
            Debug.Log("WORKSHOP " + msg);
        }

        static string FormatAddresses(ZonioDashboardAddress[] a)
        {
            if (a == null || a.Length == 0) return "";
            var sb = new StringBuilder();
            for (int i = 0; i < a.Length; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append(a[i].address).Append(a[i].tcp ? " ok" : " " + a[i].error);
            }
            return sb.ToString();
        }

        void UpdateStateText(ZonioStateResponse s)
        {
            if (!string.IsNullOrEmpty(s.dashboardUrl))
            {
                if (IsHttpsUrl(s.dashboardUrl))
                {
                    if (!_cliOverrideValid && !_cliOverrideInvalid)
                        _dashboardUrl = s.dashboardUrl;
                }
                else
                {
                    RejectDashboardUrl(s.dashboardUrl);
                }
            }
            UpdateButtonInteractable();

            _sb.Length = 0;
            _sb.Append("Conn: ").Append(s.connectionState).Append("   Sync: ").Append(s.syncMode).Append('\n');
            _sb.Append("Lab: ").Append(s.labActivityState).Append("   Verdict: ").Append(s.verdict).Append('\n');
            _sb.Append("Run: ").Append(string.IsNullOrEmpty(s.runId) ? "-" : s.runId).Append('\n');
            _sb.Append("GapCount: ").Append(s.gapCount).Append("   Resync: ").Append(s.resyncRequired ? "YES" : "no").Append('\n');
            _sb.Append("Safety: ").Append(string.IsNullOrEmpty(s.safetyMode) ? "-" : s.safetyMode)
               .Append("   Quality: ").Append(s.sampleQuality);
            _statusText.text = _sb.ToString();

            _sb.Length = 0;
            _sb.Append("PWM: ").Append(s.pwmPct.ToString("F1")).Append(" %   Lux: ").Append(s.measuredLux.ToString("F0")).Append('\n');
            _sb.Append("Canopy: ").Append(s.canopyTempC.ToString("F1")).Append(" C   Ambient: ").Append(s.ambientTempC.ToString("F1")).Append(" C\n");
            _sb.Append("SimTime: ").Append(s.simTimeSec >= 0 ? s.simTimeSec.ToString("F1") + " s" : "-")
               .Append("   Lat: ").Append(Zonio.LastDisplayLatencyMs.ToString("F2")).Append(" ms");
            _metricsText.text = _sb.ToString();
        }

        void ClearPixels()
        {
            for (int i = 0; i < _pixels.Length; i++) _pixels[i] = ColBg;
            for (int y = 0; y < ChartH; y += 40)
            {
                int row = y * ChartW;
                for (int x = 0; x < ChartW; x++) _pixels[row + x] = ColGrid;
            }
        }

        void RedrawChart(ZonioRingBuffer ring)
        {
            ClearPixels();
            int n = ring.Count;
            if (n <= 0)
            {
                _tex.SetPixels32(_pixels);
                _tex.Apply(false);
                return;
            }

            double maxLux = 100.0;
            for (int i = 0; i < n; i++)
            {
                var pt = ring.GetAt(i);
                if (pt.measuredLux > maxLux) maxLux = pt.measuredLux;
            }

            int prevX = -1, prevPwmY = -1, prevLuxY = -1, prevTempY = -1;
            for (int i = 0; i < n; i++)
            {
                var pt = ring.GetAt(i);
                int x = n == 1 ? ChartW - 1 : (i * (ChartW - 1)) / (n - 1);
                if (string.Equals(pt.quality, "gap", StringComparison.Ordinal))
                {
                    DrawVLine(x, 0, ChartH - 1, ColGap);
                    prevX = -1;
                    continue;
                }

                int pwmY = NormY(pt.pwmPct, 0.0, 100.0);
                int luxY = NormY(pt.measuredLux, 0.0, maxLux);
                int tempY = NormY(pt.canopyTempC, 15.0, 45.0);

                if (prevX >= 0)
                {
                    DrawLine(prevX, prevPwmY, x, pwmY, ColPwm);
                    DrawLine(prevX, prevLuxY, x, luxY, ColLux);
                    DrawLine(prevX, prevTempY, x, tempY, ColTemp);
                }
                else
                {
                    Plot(x, pwmY, ColPwm);
                    Plot(x, luxY, ColLux);
                    Plot(x, tempY, ColTemp);
                }
                prevX = x; prevPwmY = pwmY; prevLuxY = luxY; prevTempY = tempY;
            }

            _tex.SetPixels32(_pixels);
            _tex.Apply(false);
        }

        static int NormY(double val, double min, double max)
        {
            double t = (val - min) / Math.Max(0.001, max - min);
            if (t < 0.0) t = 0.0;
            else if (t > 1.0) t = 1.0;
            return (int)(t * (ChartH - 3)) + 1;
        }

        void Plot(int x, int y, Color32 c)
        {
            if (x < 0 || x >= ChartW || y < 0 || y >= ChartH) return;
            _pixels[y * ChartW + x] = c;
        }

        void DrawVLine(int x, int y0, int y1, Color32 c)
        {
            if (x < 0 || x >= ChartW) return;
            for (int y = y0; y <= y1; y++) _pixels[y * ChartW + x] = c;
        }

        void DrawLine(int x0, int y0, int x1, int y1, Color32 c)
        {
            int dx = Math.Abs(x1 - x0), sx = x0 < x1 ? 1 : -1;
            int dy = -Math.Abs(y1 - y0), sy = y0 < y1 ? 1 : -1;
            int err = dx + dy;
            while (true)
            {
                Plot(x0, y0, c);
                if (x0 == x1 && y0 == y1) break;
                int e2 = 2 * err;
                if (e2 >= dy) { err += dy; x0 += sx; }
                if (e2 <= dx) { err += dx; y0 += sy; }
            }
        }

        static GameObject CreatePanel(string name, Transform parent, Vector2 size, Vector2 pos, Color col)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var rt = go.AddComponent<RectTransform>();
            rt.anchorMin = new Vector2(1f, 1f);
            rt.anchorMax = new Vector2(1f, 1f);
            rt.pivot = new Vector2(1f, 1f);
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
            var img = go.AddComponent<Image>();
            img.color = col;
            return go;
        }

        static Text CreateText(string name, Transform parent, Font font, int size, FontStyle style, Color col, Vector2 pos, Vector2 box, string initial)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var rt = go.AddComponent<RectTransform>();
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = pos;
            rt.sizeDelta = box;
            var txt = go.AddComponent<Text>();
            txt.font = font;
            txt.fontSize = size;
            txt.fontStyle = style;
            txt.color = col;
            txt.text = initial;
            txt.horizontalOverflow = HorizontalWrapMode.Wrap;
            txt.verticalOverflow = VerticalWrapMode.Truncate;
            return txt;
        }
    }

    /// <summary>Body of GET /v0/zonio/dashboard (server DashboardProbeResponse, WI-055).</summary>
    [Serializable]
    public sealed class ZonioDashboardProbe
    {
        public string url = "";
        public bool reachable;
        public string error = "";
        public int httpStatus;
        public bool loopback;
        public double elapsedMs;
        public ZonioDashboardAddress[] addresses = new ZonioDashboardAddress[0];
    }

    [Serializable]
    public sealed class ZonioDashboardAddress
    {
        public string address = "";
        public bool tcp;
        public string error = "";
    }
}
