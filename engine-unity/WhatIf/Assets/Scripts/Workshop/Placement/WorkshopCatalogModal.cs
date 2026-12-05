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
    /// Alt+G catalog &amp; occurrence search modal (WI-086):
    /// searches catalog definitions/families by name or definitionId, and active occurrences by spawnId or unitId.
    /// Spawns into hand (held=true) or explicitly grabs/releases an existing occurrence via authoritative ConsoleActions.
    /// </summary>
    public sealed class WorkshopCatalogModal : MonoBehaviour
    {
        public WorkshopBootstrap Boot;

        /// <summary>Oracle mutant (test-the-test): when true, Alt+G is ignored.</summary>
        public static bool DisableAltGForOracle;

        public bool IsOpen { get { return _open; } }
        public string Query { get { return _searchInput != null ? _searchInput.text : _query; } }

        Canvas _canvas;
        GameObject _panel;
        InputField _searchInput;
        Text _statusText;
        Transform _catalogListRoot;
        Transform _occurrenceListRoot;
        Font _font;

        bool _open;
        bool _busy;
        string _query = "";
        string _statusMsg = "";
        int _lastUnitsVer = -1;
        int _lastCatalogVer = -1;
        int _lastMountsVer = -1;
        CursorLockMode _cursorBefore = CursorLockMode.Locked;
        bool _cursorSaved;

        readonly List<GameObject> _rows = new List<GameObject>();

        void Start()
        {
            if (string.Equals(Environment.GetEnvironmentVariable("WHATIF_ORACLE_MUTANT"), "catalog-altg-broken", StringComparison.Ordinal))
            {
                DisableAltGForOracle = true;
                WorkshopUiLog.Warn("oracle", "MUTANT catalog-altg-broken active (Alt+G ignored)");
            }
            BuildUi();
        }

        void Update()
        {
            if (Boot == null || _canvas == null) return;

            bool alt = Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt);
            if (alt && Input.GetKeyDown(KeyCode.G))
            {
                HandleAltG();
            }
            else if (_open && Input.GetKeyDown(KeyCode.Escape))
            {
                Close();
            }

            if (_open && Boot.Zonio != null && (Boot.Zonio.UnitsVersion != _lastUnitsVer || Boot.Zonio.BoardCatalogVersion != _lastCatalogVer || Boot.Zonio.MountsVersion != _lastMountsVer))
            {
                RebuildRows();
            }
        }

        /// <summary>Entry point shared by keyboard Alt+G and the oracle key step.</summary>
        public bool HandleAltG()
        {
            if (DisableAltGForOracle)
            {
                WorkshopUiLog.Warn("ui", "catalog Alt+G ignored (mutant)");
                return false;
            }
            if (Boot != null && Boot.Console != null && Boot.Console.Active)
            {
                return false;
            }
            if (_open) Close();
            else Open();
            return true;
        }

        public void Open()
        {
            if (_open) return;
            _open = true;
            _statusMsg = "";
            if (Boot != null && Boot.Walker != null)
            {
                if (!_cursorSaved)
                {
                    _cursorBefore = Cursor.lockState;
                    _cursorSaved = true;
                }
                Boot.Walker.SetConsoleActive(true);
            }
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
            if (_panel != null) _panel.SetActive(true);
            if (_searchInput != null)
            {
                _searchInput.text = _query;
                _searchInput.ActivateInputField();
            }
            RebuildRows();
            WorkshopUiLog.Info("ui", "catalog open");
        }

        public void Close()
        {
            if (!_open) return;
            _open = false;
            if (_panel != null) _panel.SetActive(false);
            if (Boot != null && Boot.Walker != null)
            {
                Boot.Walker.SetConsoleActive(false);
            }
            if (_cursorSaved)
            {
                Cursor.lockState = _cursorBefore;
                Cursor.visible = _cursorBefore != CursorLockMode.Locked;
                _cursorSaved = false;
            }
            WorkshopUiLog.Info("ui", "catalog close");
        }

        public void SetQuery(string q)
        {
            _query = q ?? "";
            if (_searchInput != null && _searchInput.text != _query) _searchInput.text = _query;
            if (_open) RebuildRows();
        }

        void OnQueryChanged(string value)
        {
            _query = value ?? "";
            if (_open) RebuildRows();
        }

        void RebuildRows()
        {
            for (int i = 0; i < _rows.Count; i++)
            {
                if (_rows[i] != null) Destroy(_rows[i]);
            }
            _rows.Clear();

            var z = Boot != null ? Boot.Zonio : null;
            if (z != null)
            {
                _lastUnitsVer = z.UnitsVersion;
                _lastCatalogVer = z.BoardCatalogVersion;
                _lastMountsVer = z.MountsVersion;
            }

            if (_statusText != null)
            {
                string conn = z != null && z.LatestState != null ? z.LatestState.connectionState : "offline";
                _statusText.text = string.IsNullOrEmpty(_statusMsg)
                    ? "Backend: " + conn + " | Reality1: " + (z != null && z.Reality1Enabled ? "on" : "off")
                    : _statusMsg;
            }

            if (z == null || !z.Reality1Enabled) return;

            string q = (_query ?? "").Trim();
            var fams = z.Families ?? Array.Empty<ZonioUnitFamilyDef>();
            var cat = z.BoardCatalog;

            // 1a. Fixture catalog items (WI-087)
            var mounts = z.CurrentMounts;
            if (mounts != null && mounts.catalog != null)
            {
                for (int i = 0; i < mounts.catalog.Length; i++)
                {
                    var item = mounts.catalog[i];
                    if (item == null || !string.Equals(item.itemKind, "fixture", StringComparison.OrdinalIgnoreCase)) continue;
                    string searchable = item.definitionId + " " + item.label + " " + item.targetKind;
                    if (q.Length > 0 && searchable.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0) continue;
                    string rowText = item.label + " | def=" + item.definitionId + " | cíl=" + item.targetKind;
                    string defCapture = item.definitionId;
                    CreateRowButton(_catalogListRoot, "CatalogItem_" + item.definitionId, rowText, new Color(0.20f, 0.30f, 0.42f, 0.95f), () => OnClickCatalogItem(defCapture));
                }
            }

            // 1b. Catalog items (family + board binding)
            for (int i = 0; i < fams.Length; i++)
            {
                var f = fams[i];
                if (f == null || string.IsNullOrEmpty(f.id)) continue;
                ZonioBoardFamilyBinding binding = FindBinding(cat, f.id);
                string boardId = binding != null ? binding.boardId : "";
                string socId = binding != null ? binding.socId : "";
                string label = string.IsNullOrEmpty(f.label) ? f.id : f.label;
                string searchable = f.id + " " + label + " " + boardId + " " + socId;
                if (q.Length > 0 && searchable.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0) continue;

                string defId = !string.IsNullOrEmpty(boardId) ? boardId : f.id;
                string rowText = label + " | def=" + defId + " | rodina=" + f.id + (string.IsNullOrEmpty(socId) ? "" : " (" + socId + ")");
                string famCapture = f.id;
                CreateRowButton(_catalogListRoot, "CatalogItem_" + f.id, rowText, new Color(0.18f, 0.34f, 0.24f, 0.95f), () => OnClickCatalogItem(famCapture));
            }

            // 2. Active occurrences (by spawnId / unitId)
            var units = z.Units;
            for (int i = 0; i < units.Count; i++)
            {
                var u = units[i];
                if (u == null || string.Equals(u.lifecycleState, "removed", StringComparison.OrdinalIgnoreCase)) continue;
                string searchable = (u.spawnId ?? "") + " " + (u.unitId ?? "") + " " + (u.definitionId ?? "") + " " + (u.family ?? "");
                if (q.Length > 0 && searchable.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0) continue;

                bool held = string.Equals(u.placementState, "held", StringComparison.OrdinalIgnoreCase);
                string slotLabel = u.placement != null && !string.IsNullOrEmpty(u.placement.slotId) ? u.placement.slotId : (held ? "held" : "-");
                if (z.TryGetUnitMount(u.unitId, out var mountLink) && mountLink != null && !string.IsNullOrEmpty(mountLink.mountId))
                {
                    slotLabel = mountLink.mountId;
                }
                string rowText = (string.IsNullOrEmpty(u.spawnId) ? "(no-spawnId)" : u.spawnId)
                    + " | " + u.unitId + " | " + u.family + " | " + slotLabel + " | rev=" + u.revision + " [" + u.lifecycleState + "]";
                string uidCapture = u.unitId;
                if (held)
                {
                    CreateRowButton(_occurrenceListRoot, "OccurrenceRelease_" + u.unitId, "Zrušit držení: " + rowText, new Color(0.42f, 0.28f, 0.14f, 0.95f), () => OnClickRelease(uidCapture));
                }
                else
                {
                    CreateRowButton(_occurrenceListRoot, "OccurrenceGrab_" + u.unitId, "Vyzvednout: " + rowText, new Color(0.18f, 0.28f, 0.44f, 0.95f), () => OnClickGrab(uidCapture));
                }
            }

            // 2b. Active fixture occurrences (windows, luminaires, wall touch anchors)
            if (mounts != null && mounts.fixtures != null)
            {
                for (int i = 0; i < mounts.fixtures.Length; i++)
                {
                    var fx = mounts.fixtures[i];
                    if (fx == null) continue;
                    string searchable = (fx.spawnId ?? "") + " " + (fx.definitionId ?? "") + " " + (fx.openingId ?? "");
                    if (q.Length > 0 && searchable.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0) continue;
                    bool held = string.Equals(fx.placementState, "held", StringComparison.OrdinalIgnoreCase);
                    string tgt = !string.IsNullOrEmpty(fx.openingId) ? fx.openingId : (!string.IsNullOrEmpty(fx.slotId) ? fx.slotId : fx.targetKind);
                    string rowText = fx.spawnId + " | " + fx.definitionId + " | " + (held ? "held" : tgt) + " | rev=" + fx.revision;
                    string spnCapture = fx.spawnId;
                    if (held)
                    {
                        CreateRowButton(_occurrenceListRoot, "OccurrenceRelease_" + fx.spawnId, "Zrušit držení: " + rowText, new Color(0.42f, 0.28f, 0.14f, 0.95f), () => OnClickRelease(spnCapture));
                    }
                    else
                    {
                        CreateRowButton(_occurrenceListRoot, "OccurrenceGrab_" + fx.spawnId, "Vyzvednout: " + rowText, new Color(0.18f, 0.28f, 0.44f, 0.95f), () => OnClickGrab(spnCapture));
                    }
                }
            }
        }

        static ZonioBoardFamilyBinding FindBinding(ZonioBoardCatalogResponse cat, string familyId)
        {
            if (cat == null || cat.familyBindings == null) return null;
            for (int i = 0; i < cat.familyBindings.Length; i++)
            {
                var b = cat.familyBindings[i];
                if (b != null && string.Equals(b.familyId, familyId, StringComparison.OrdinalIgnoreCase)) return b;
            }
            return null;
        }

        void OnClickCatalogItem(string familyId)
        {
            if (_busy || Boot == null || Boot.Console == null || Boot.Console.Actions == null) return;
            WorkshopUiLog.Info("ui", "catalog spawn selected family=" + familyId);
            StartCoroutine(RunSpawnHeld(familyId));
        }

        void OnClickGrab(string unitId)
        {
            if (_busy || Boot == null || Boot.Console == null || Boot.Console.Actions == null) return;
            WorkshopUiLog.Info("ui", "catalog grab selected unit=" + unitId);
            StartCoroutine(RunGrab(unitId));
        }

        void OnClickRelease(string unitId)
        {
            if (_busy || Boot == null || Boot.Console == null || Boot.Console.Actions == null) return;
            WorkshopUiLog.Info("ui", "catalog release selected unit=" + unitId);
            StartCoroutine(RunRelease(unitId));
        }

        IEnumerator RunSpawnHeld(string familyId)
        {
            _busy = true;
            _statusMsg = "Vyvolávám " + familyId + " do ruky...";
            RebuildRows();
            var r = new ActionResult();
            yield return Boot.Console.Actions.SpawnHeld(familyId, r);
            _busy = false;
            if (r.Ok)
            {
                Boot.Console.Remember(r.UnitId, r.LinkId, r.SlotId);
                Boot.Console.Say(ChatKind.Ok, "OK " + r.Message);
                Close();
            }
            else
            {
                _statusMsg = "Chyba: " + r.Message;
                Boot.Console.Say(ChatKind.Err, "ERR " + r.Message);
                RebuildRows();
            }
        }

        IEnumerator RunGrab(string unitId)
        {
            _busy = true;
            _statusMsg = "Vyzvedávám " + unitId + "...";
            RebuildRows();
            var r = new ActionResult();
            yield return Boot.Console.Actions.GrabOrReleaseByKey(unitId, "grab", r);
            _busy = false;
            if (r.Ok)
            {
                Boot.Console.Remember(r.UnitId, r.LinkId, r.SlotId);
                Boot.Console.Say(ChatKind.Ok, "OK " + r.Message);
                Close();
            }
            else
            {
                _statusMsg = "Chyba: " + r.Message;
                Boot.Console.Say(ChatKind.Err, "ERR " + r.Message);
                RebuildRows();
            }
        }

        IEnumerator RunRelease(string unitId)
        {
            _busy = true;
            _statusMsg = "Ruším držení " + unitId + "...";
            RebuildRows();
            var r = new ActionResult();
            yield return Boot.Console.Actions.GrabOrReleaseByKey(unitId, "release-hold", r);
            _busy = false;
            if (r.Ok)
            {
                Boot.Console.Remember(r.UnitId, r.LinkId, r.SlotId);
                Boot.Console.Say(ChatKind.Ok, "OK " + r.Message);
                Close();
            }
            else
            {
                _statusMsg = "Chyba: " + r.Message;
                Boot.Console.Say(ChatKind.Err, "ERR " + r.Message);
                RebuildRows();
            }
        }

        void BuildUi()
        {
            if (EventSystem.current == null)
            {
                var es = new GameObject("EventSystem");
                es.AddComponent<EventSystem>();
                es.AddComponent<StandaloneInputModule>();
            }
            _font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

            var canvasGo = new GameObject("CatalogModalCanvas");
            canvasGo.transform.SetParent(transform, false);
            _canvas = canvasGo.AddComponent<Canvas>();
            _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            _canvas.sortingOrder = 50;
            var scaler = canvasGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            canvasGo.AddComponent<GraphicRaycaster>();

            _panel = new GameObject("CatalogPanel");
            _panel.transform.SetParent(canvasGo.transform, false);
            var prt = _panel.AddComponent<RectTransform>();
            prt.anchorMin = new Vector2(0.5f, 0.5f);
            prt.anchorMax = new Vector2(0.5f, 0.5f);
            prt.pivot = new Vector2(0.5f, 0.5f);
            prt.sizeDelta = new Vector2(1100f, 680f);
            var pImg = _panel.AddComponent<Image>();
            pImg.color = new Color(0.08f, 0.10f, 0.14f, 0.94f);

            // Title
            var title = MakeText(_panel.transform, "TitleText", "Katalog předmětů a výskytů (Alt+G)", 24, FontStyle.Bold, Color.white);
            var trt = title.rectTransform;
            trt.anchorMin = new Vector2(0f, 1f); trt.anchorMax = new Vector2(1f, 1f);
            trt.pivot = new Vector2(0.5f, 1f);
            trt.offsetMin = new Vector2(20f, -48f); trt.offsetMax = new Vector2(-130f, -12f);

            // Close button
            CreateButton(_panel.transform, "CloseButton", "Zavřít (Esc)", new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-20f, -12f), new Vector2(110f, 34f), new Color(0.45f, 0.18f, 0.18f, 0.95f), Close);

            // Search input
            var inGo = new GameObject("SearchInput");
            inGo.transform.SetParent(_panel.transform, false);
            var inRt = inGo.AddComponent<RectTransform>();
            inRt.anchorMin = new Vector2(0f, 1f); inRt.anchorMax = new Vector2(1f, 1f);
            inRt.pivot = new Vector2(0.5f, 1f);
            inRt.offsetMin = new Vector2(20f, -96f); inRt.offsetMax = new Vector2(-20f, -56f);
            var inBg = inGo.AddComponent<Image>();
            inBg.color = new Color(0.14f, 0.17f, 0.22f, 1f);
            var inText = MakeText(inGo.transform, "Text", "", 20, FontStyle.Normal, Color.white);
            Stretch(inText.rectTransform, 10f, 4f);
            var ph = MakeText(inGo.transform, "Placeholder", "Hledat podle názvu, definitionId, spawnId nebo unitId...", 20, FontStyle.Italic, new Color(0.6f, 0.65f, 0.72f));
            Stretch(ph.rectTransform, 10f, 4f);
            _searchInput = inGo.AddComponent<InputField>();
            _searchInput.textComponent = inText;
            _searchInput.placeholder = ph;
            _searchInput.onValueChanged.AddListener(OnQueryChanged);

            // Status bar
            _statusText = MakeText(_panel.transform, "StatusText", "", 17, FontStyle.Normal, new Color(0.75f, 0.85f, 0.95f));
            var srt = _statusText.rectTransform;
            srt.anchorMin = new Vector2(0f, 1f); srt.anchorMax = new Vector2(1f, 1f);
            srt.pivot = new Vector2(0.5f, 1f);
            srt.offsetMin = new Vector2(20f, -130f); srt.offsetMax = new Vector2(-20f, -102f);

            // Catalog section
            var catHeader = MakeText(_panel.transform, "CatalogHeader", "Katalog (kliknutím vyvoláš do ruky):", 18, FontStyle.Bold, new Color(0.65f, 0.95f, 0.75f));
            var chrt = catHeader.rectTransform;
            chrt.anchorMin = new Vector2(0f, 1f); chrt.anchorMax = new Vector2(0.5f, 1f);
            chrt.offsetMin = new Vector2(20f, -160f); chrt.offsetMax = new Vector2(-10f, -134f);

            _catalogListRoot = MakeListContainer(_panel.transform, "CatalogList", new Vector2(0f, 0f), new Vector2(0.5f, 1f), new Vector2(20f, 20f), new Vector2(-10f, -166f));

            // Occurrences section
            var occHeader = MakeText(_panel.transform, "OccurrenceHeader", "Výskyty (spawnId / unitId):", 18, FontStyle.Bold, new Color(0.65f, 0.85f, 1f));
            var ohrt = occHeader.rectTransform;
            ohrt.anchorMin = new Vector2(0.5f, 1f); ohrt.anchorMax = new Vector2(1f, 1f);
            ohrt.offsetMin = new Vector2(10f, -160f); ohrt.offsetMax = new Vector2(-20f, -134f);

            _occurrenceListRoot = MakeListContainer(_panel.transform, "OccurrenceList", new Vector2(0.5f, 0f), new Vector2(1f, 1f), new Vector2(10f, 20f), new Vector2(-20f, -166f));

            _panel.SetActive(false);
        }

        Transform MakeListContainer(Transform parent, string name, Vector2 aMin, Vector2 aMax, Vector2 oMin, Vector2 oMax)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var rt = go.AddComponent<RectTransform>();
            rt.anchorMin = aMin; rt.anchorMax = aMax;
            rt.offsetMin = oMin; rt.offsetMax = oMax;
            var img = go.AddComponent<Image>();
            img.color = new Color(0.05f, 0.07f, 0.10f, 0.75f);
            var vlg = go.AddComponent<VerticalLayoutGroup>();
            vlg.padding = new RectOffset(8, 8, 8, 8);
            vlg.spacing = 6f;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;
            vlg.childControlWidth = true;
            vlg.childControlHeight = false;
            return go.transform;
        }

        void CreateRowButton(Transform parent, string name, string label, Color color, Action onClick)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var rt = go.AddComponent<RectTransform>();
            rt.sizeDelta = new Vector2(0f, 36f);
            var img = go.AddComponent<Image>();
            img.color = color;
            var btn = go.AddComponent<Button>();
            btn.targetGraphic = img;
            btn.onClick.AddListener(() =>
            {
                WorkshopUiLog.Info("ui", "click " + WorkshopUiLog.HierarchyPath(go.transform));
                onClick();
            });
            var txt = MakeText(go.transform, "Label", label, 16, FontStyle.Normal, Color.white);
            Stretch(txt.rectTransform, 8f, 2f);
            _rows.Add(go);
        }

        void CreateButton(Transform parent, string name, string label, Vector2 aMin, Vector2 aMax, Vector2 anchoredPos, Vector2 size, Color color, Action onClick)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var rt = go.AddComponent<RectTransform>();
            rt.anchorMin = aMin; rt.anchorMax = aMax;
            rt.pivot = new Vector2(1f, 1f);
            rt.anchoredPosition = anchoredPos;
            rt.sizeDelta = size;
            var img = go.AddComponent<Image>();
            img.color = color;
            var btn = go.AddComponent<Button>();
            btn.targetGraphic = img;
            btn.onClick.AddListener(() =>
            {
                WorkshopUiLog.Info("ui", "click " + WorkshopUiLog.HierarchyPath(go.transform));
                onClick();
            });
            var txt = MakeText(go.transform, "Label", label, 16, FontStyle.Bold, Color.white);
            txt.alignment = TextAnchor.MiddleCenter;
            Stretch(txt.rectTransform, 4f, 2f);
        }

        Text MakeText(Transform parent, string name, string text, int size, FontStyle style, Color color)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var t = go.AddComponent<Text>();
            t.font = _font;
            t.fontSize = size;
            t.fontStyle = style;
            t.color = color;
            t.text = text ?? "";
            t.alignment = TextAnchor.MiddleLeft;
            return t;
        }

        static void Stretch(RectTransform rt, float padX, float padY)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = new Vector2(padX, padY);
            rt.offsetMax = new Vector2(-padX, -padY);
        }
    }
}
