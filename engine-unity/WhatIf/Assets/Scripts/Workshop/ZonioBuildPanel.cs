using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace WhatIf.Workshop.Client
{
    /// <summary>
    /// uGUI unit assembly panel for Reality 1 (WI-040, Krok 3): allows selecting a family and free floor slot,
    /// creating/removing units, linking two units, and observing live request status.
    /// Hidden in Reality 2 (Zonio.Reality1Enabled == false); shows explicit read-only mode when canAssemble == false.
    /// </summary>
    public sealed class ZonioBuildPanel : MonoBehaviour
    {
        public WorkshopBootstrap Boot;
        public ZonioWorkshopClient Zonio;

        Canvas _canvas;
        Text _headerText;
        Text _capText;
        Text _familyText;
        Text _slotText;
        Text _unitText;
        Text _targetText;
        Text _linkText;
        Text _requestText;

        Button _createBtn;
        Button _removeBtn;
        Button _linkBtn;
        Button _unlinkBtn;

        readonly List<SlotDef> _freeSlots = new List<SlotDef>();
        readonly List<ZonioUnitDescriptor> _activeUnits = new List<ZonioUnitDescriptor>();
        readonly List<ZonioUnitLinkDef> _activeLinks = new List<ZonioUnitLinkDef>();
        readonly HashSet<string> _occupiedSlotIds = new HashSet<string>(StringComparer.Ordinal);
        readonly StringBuilder _sb = new StringBuilder(512);

        int _familyIdx;
        int _slotIdx;
        int _unitIdx;
        int _targetIdx;
        int _linkIdx;

        int _lastUnitsVersion = -1;
        int _lastCatalogVersion = -1;
        int _lastRequestsVersion = -1;
        int _lastFloorIndex = int.MinValue;

        void Start()
        {
            BuildUi();
            if (_canvas != null) _canvas.enabled = false;
        }

        void Update()
        {
            bool show = Zonio != null && Zonio.Reality1Enabled && Boot != null && Boot.Floor != null;
            if (_canvas != null && _canvas.enabled != show) _canvas.enabled = show;
            if (!show) return;

            int floorIdx = Boot.CurrentIndex;
            bool dirtyUnits = Zonio.UnitsVersion != _lastUnitsVersion || Zonio.BoardCatalogVersion != _lastCatalogVersion || floorIdx != _lastFloorIndex;
            bool dirtyReq = Zonio.RequestsVersion != _lastRequestsVersion;

            if (dirtyUnits)
            {
                _lastUnitsVersion = Zonio.UnitsVersion;
                _lastCatalogVersion = Zonio.BoardCatalogVersion;
                _lastFloorIndex = floorIdx;
                RefreshModelLists();
                RefreshUi();
            }
            if (dirtyReq)
            {
                _lastRequestsVersion = Zonio.RequestsVersion;
                RefreshRequestStatus();
            }
        }

        void RefreshModelLists()
        {
            _occupiedSlotIds.Clear();
            _activeUnits.Clear();
            var units = Zonio.Units;
            int floorIdx = Boot != null ? Boot.CurrentIndex : -1;
            for (int i = 0; i < units.Count; i++)
            {
                var u = units[i];
                if (u == null || string.Equals(u.lifecycleState, "removed", StringComparison.OrdinalIgnoreCase)) continue;
                _activeUnits.Add(u);
                if (u.placement != null && u.placement.floorIndex == floorIdx && !string.IsNullOrEmpty(u.placement.slotId))
                {
                    _occupiedSlotIds.Add(u.placement.slotId);
                }
            }

            _freeSlots.Clear();
            var floor = Boot != null ? Boot.Floor : null;
            if (floor != null && floor.slots != null)
            {
                for (int i = 0; i < floor.slots.Length; i++)
                {
                    var s = floor.slots[i];
                    if (s != null && !string.IsNullOrEmpty(s.id) && !_occupiedSlotIds.Contains(s.id))
                    {
                        _freeSlots.Add(s);
                    }
                }
            }

            var fams = Zonio.Families;
            _familyIdx = fams != null && fams.Length > 0 ? Mathf.Clamp(_familyIdx, 0, fams.Length - 1) : 0;
            _slotIdx = _freeSlots.Count > 0 ? Mathf.Clamp(_slotIdx, 0, _freeSlots.Count - 1) : 0;
            _unitIdx = _activeUnits.Count > 0 ? Mathf.Clamp(_unitIdx, 0, _activeUnits.Count - 1) : 0;
            _targetIdx = _activeUnits.Count > 0 ? Mathf.Clamp(_targetIdx, 0, _activeUnits.Count - 1) : 0;

            _activeLinks.Clear();
            var links = Zonio.Links;
            if (links != null)
            {
                for (int i = 0; i < links.Count; i++)
                {
                    var l = links[i];
                    if (l == null || string.IsNullOrEmpty(l.linkId)) continue;
                    if (!string.Equals(l.kind, "link_bridge", StringComparison.Ordinal)) continue;
                    if (string.Equals(l.state, "removed", StringComparison.OrdinalIgnoreCase)) continue;
                    _activeLinks.Add(l);
                }
            }
            _linkIdx = _activeLinks.Count > 0 ? Mathf.Clamp(_linkIdx, 0, _activeLinks.Count - 1) : 0;
        }

        void RefreshUi()
        {
            int wireCount = Boot != null && Boot.UnitAssembler != null ? Boot.UnitAssembler.ActiveDupontWireCount : 0;
            bool canAssemble = Zonio.Capabilities != null && Zonio.Capabilities.canAssemble;
            if (!canAssemble)
            {
                string reason = Zonio.Capabilities != null && !string.IsNullOrEmpty(Zonio.Capabilities.rejectReason)
                    ? Zonio.Capabilities.rejectReason
                    : "upstream-readonly";
                _capText.color = new Color(1.0f, 0.55f, 0.35f);
                _capText.text = "READ-ONLY (" + reason + ") | Units: " + _activeUnits.Count + " | Links: " + Zonio.Links.Count + " | Wires: " + wireCount;
            }
            else
            {
                _capText.color = new Color(0.55f, 0.95f, 0.65f);
                _capText.text = "ASSEMBLY READY | Units: " + _activeUnits.Count + " | Links: " + Zonio.Links.Count + " | Wires: " + wireCount + " | Rev: " + Zonio.CatalogRevision;
            }

            var fams = Zonio.Families;
            if (fams != null && fams.Length > 0)
            {
                var f = fams[_familyIdx];
                _familyText.text = "Family: " + f.id + " (" + f.mode + (f.requiresGateProvisioning ? ", gate" : "") + ")";
            }
            else
            {
                _familyText.text = "Family: (none)";
            }

            if (_freeSlots.Count > 0)
            {
                var s = _freeSlots[_slotIdx];
                string kindTag = s.allowedKinds != null && s.allowedKinds.Length > 0 ? s.allowedKinds[0] : "slot";
                _slotText.text = "Slot (F" + Boot.CurrentIndex + "): " + s.id + " [" + kindTag + "] (" + (_slotIdx + 1) + "/" + _freeSlots.Count + ")";
            }
            else
            {
                _slotText.text = "Slot (F" + Boot.CurrentIndex + "): (no free slots)";
            }

            if (_activeUnits.Count > 0)
            {
                var u = _activeUnits[_unitIdx];
                _unitText.text = "Unit: " + u.unitId + " (" + u.family + ", " + u.lifecycleState + ")";
                var t = _activeUnits[_targetIdx];
                _targetText.text = "Target: " + t.unitId + " (" + t.family + ")";
            }
            else
            {
                _unitText.text = "Unit: (none)";
                _targetText.text = "Target: (none)";
            }

            if (_activeLinks.Count > 0)
            {
                var l = _activeLinks[_linkIdx];
                _linkText.text = "Link: " + l.linkId + " (" + l.sourceUnitId + " -> " + l.targetUnitId + ") (" + (_linkIdx + 1) + "/" + _activeLinks.Count + ")";
            }
            else
            {
                _linkText.text = "Link: (none)";
            }

            bool hasFam = fams != null && fams.Length > 0;
            bool hasSlot = _freeSlots.Count > 0;
            bool hasUnit = _activeUnits.Count > 0;
            bool canLink = canAssemble && _activeUnits.Count >= 2 && Zonio.Capabilities != null
                && (Zonio.Capabilities.canLinkHttp || Zonio.Capabilities.canLinkHome);
            bool canUnlink = canAssemble && _activeLinks.Count > 0 && Zonio.Capabilities != null
                && Zonio.Capabilities.canLinkHttp;

            if (_createBtn != null) _createBtn.interactable = canAssemble && hasFam && hasSlot;
            if (_removeBtn != null) _removeBtn.interactable = canAssemble && hasUnit;
            if (_linkBtn != null) _linkBtn.interactable = canLink;
            if (_unlinkBtn != null) _unlinkBtn.interactable = canUnlink;
        }

        void RefreshRequestStatus()
        {
            _sb.Length = 0;
            var req = Zonio.LatestRequest;
            if (req != null)
            {
                _sb.Append("Req ").Append(req.requestId).Append(" [").Append(req.operation).Append("]: ").Append(req.status);
                if (!string.IsNullOrEmpty(req.unitId)) _sb.Append('\n').Append("Unit: ").Append(req.unitId);
                if (!string.IsNullOrEmpty(req.errorCode)) _sb.Append('\n').Append("Err: ").Append(req.errorCode);
                if (!string.IsNullOrEmpty(req.message)) _sb.Append(" - ").Append(req.message);
            }
            else if (!string.IsNullOrEmpty(Zonio.LastCommandError))
            {
                _sb.Append("Error: ").Append(Zonio.LastCommandError);
            }
            else
            {
                _sb.Append("No assembly requests yet.");
            }
            _requestText.text = _sb.ToString();
        }

        void OnPrevFamily() { Cycle(ref _familyIdx, Zonio != null && Zonio.Families != null ? Zonio.Families.Length : 0, -1); }
        void OnNextFamily() { Cycle(ref _familyIdx, Zonio != null && Zonio.Families != null ? Zonio.Families.Length : 0, 1); }
        void OnPrevSlot() { Cycle(ref _slotIdx, _freeSlots.Count, -1); }
        void OnNextSlot() { Cycle(ref _slotIdx, _freeSlots.Count, 1); }
        void OnPrevUnit() { Cycle(ref _unitIdx, _activeUnits.Count, -1); }
        void OnNextUnit() { Cycle(ref _unitIdx, _activeUnits.Count, 1); }
        void OnPrevTarget() { Cycle(ref _targetIdx, _activeUnits.Count, -1); }
        void OnNextTarget() { Cycle(ref _targetIdx, _activeUnits.Count, 1); }
        void OnPrevLink() { Cycle(ref _linkIdx, _activeLinks.Count, -1); }
        void OnNextLink() { Cycle(ref _linkIdx, _activeLinks.Count, 1); }

        void Cycle(ref int idx, int count, int delta)
        {
            if (count <= 0) return;
            idx = (idx + delta + count) % count;
            RefreshUi();
        }

        void OnCreateClicked()
        {
            if (Zonio == null || Zonio.Capabilities == null || !Zonio.Capabilities.canAssemble) return;
            if (Zonio.Families == null || Zonio.Families.Length == 0 || _freeSlots.Count == 0 || Boot == null || Boot.Header == null || Boot.Floor == null) return;
            var fam = Zonio.Families[_familyIdx];
            var slot = _freeSlots[_slotIdx];
            bool provision = fam.requiresGateProvisioning || string.Equals(fam.mode, "gate", StringComparison.OrdinalIgnoreCase);
            Zonio.CreateUnit(fam.id, slot, Boot.Floor, Boot.Header.id, provision, provision);
        }

        void OnRemoveClicked()
        {
            if (Zonio == null || Zonio.Capabilities == null || !Zonio.Capabilities.canAssemble) return;
            if (_activeUnits.Count == 0) return;
            var u = _activeUnits[_unitIdx];
            Zonio.RemoveUnit(u.unitId, "unity-build-panel");
        }

        void OnLinkClicked()
        {
            if (Zonio == null || Zonio.Capabilities == null || !Zonio.Capabilities.canAssemble) return;
            if (_activeUnits.Count < 2) return;
            var src = _activeUnits[_unitIdx];
            var dst = _activeUnits[_targetIdx];
            if (string.Equals(src.unitId, dst.unitId, StringComparison.Ordinal)) return;
            string kind = Zonio.Capabilities.canLinkHttp ? "link_bridge" : "home_binding";
            Zonio.CreateLink(src.unitId, dst.unitId, kind);
        }

        void OnUnlinkClicked()
        {
            if (Zonio == null || Zonio.Capabilities == null || !Zonio.Capabilities.canAssemble || !Zonio.Capabilities.canLinkHttp) return;
            if (_activeLinks.Count == 0) return;
            var l = _activeLinks[_linkIdx];
            Zonio.RemoveLink(l.linkId);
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

            var canvasGo = new GameObject("ZonioBuildPanelCanvas");
            canvasGo.transform.SetParent(transform, false);
            _canvas = canvasGo.AddComponent<Canvas>();
            _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            _canvas.sortingOrder = 11;

            var scaler = canvasGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;
            canvasGo.AddComponent<GraphicRaycaster>();

            var panel = CreatePanel("BuildPanel", canvasGo.transform, new Vector2(420f, 520f), new Vector2(-20f, -520f), new Color(0.06f, 0.08f, 0.11f, 0.90f));
            _headerText = CreateText("Header", panel.transform, font, 18, FontStyle.Bold, new Color(0.95f, 0.78f, 0.30f),
                new Vector2(12f, -10f), new Vector2(396f, 24f), "REALITY 1 — UNIT ASSEMBLY (Tab = cursor)");

            _capText = CreateText("Capabilities", panel.transform, font, 14, FontStyle.Bold, Color.white,
                new Vector2(12f, -38f), new Vector2(396f, 22f), "Probing assembly capabilities...");

            _familyText = CreateSelectorRow(panel.transform, font, -70f, "Family: -", OnPrevFamily, OnNextFamily);
            _slotText = CreateSelectorRow(panel.transform, font, -108f, "Slot: -", OnPrevSlot, OnNextSlot);
            _createBtn = CreateActionButton(panel.transform, font, new Vector2(12f, -148f), new Vector2(396f, 32f),
                new Color(0.18f, 0.52f, 0.32f, 1f), "Build Unit in Slot", OnCreateClicked);

            _unitText = CreateSelectorRow(panel.transform, font, -192f, "Unit: -", OnPrevUnit, OnNextUnit);
            _targetText = CreateSelectorRow(panel.transform, font, -230f, "Target: -", OnPrevTarget, OnNextTarget);

            _removeBtn = CreateActionButton(panel.transform, font, new Vector2(12f, -270f), new Vector2(192f, 32f),
                new Color(0.62f, 0.22f, 0.22f, 1f), "Remove Unit", OnRemoveClicked);
            _linkBtn = CreateActionButton(panel.transform, font, new Vector2(216f, -270f), new Vector2(192f, 32f),
                new Color(0.20f, 0.42f, 0.68f, 1f), "Link Unit -> Target", OnLinkClicked);

            _linkText = CreateSelectorRow(panel.transform, font, -312f, "Link: -", OnPrevLink, OnNextLink);
            _unlinkBtn = CreateActionButton(panel.transform, font, new Vector2(12f, -350f), new Vector2(396f, 30f),
                new Color(0.58f, 0.32f, 0.18f, 1f), "Unlink Selected", OnUnlinkClicked);

            _requestText = CreateText("RequestStatus", panel.transform, font, 14, FontStyle.Normal, new Color(0.85f, 0.92f, 1.0f),
                new Vector2(12f, -390f), new Vector2(396f, 118f), "No assembly requests yet.");
        }

        static Text CreateSelectorRow(Transform parent, Font font, float y, string initial, UnityEngine.Events.UnityAction onPrev, UnityEngine.Events.UnityAction onNext)
        {
            CreateActionButton(parent, font, new Vector2(12f, y), new Vector2(34f, 28f), new Color(0.22f, 0.26f, 0.34f, 1f), "<", onPrev);
            var txt = CreateText("SelText", parent, font, 14, FontStyle.Normal, Color.white, new Vector2(52f, y - 3f), new Vector2(316f, 24f), initial);
            CreateActionButton(parent, font, new Vector2(374f, y), new Vector2(34f, 28f), new Color(0.22f, 0.26f, 0.34f, 1f), ">", onNext);
            return txt;
        }

        static Button CreateActionButton(Transform parent, Font font, Vector2 pos, Vector2 size, Color col, string label, UnityEngine.Events.UnityAction onClick)
        {
            var go = new GameObject("Btn_" + label);
            go.transform.SetParent(parent, false);
            var rt = go.AddComponent<RectTransform>();
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
            var img = go.AddComponent<Image>();
            img.color = col;
            var btn = go.AddComponent<Button>();
            btn.targetGraphic = img;
            btn.onClick.AddListener(onClick);
            var txt = CreateText("Lbl", go.transform, font, 14, FontStyle.Bold, Color.white, Vector2.zero, size, label);
            txt.alignment = TextAnchor.MiddleCenter;
            return btn;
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
}
