using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.UI;

namespace WhatIf.Workshop.Client
{
    /// <summary>
    /// Held item display, slot anchor highlighting, raycast targeting, and visual flight placement (WI-086).
    /// All mutations route through <see cref="ConsoleActions.MutatePlacement"/> (authoritative WI-084 server endpoint).
    /// </summary>
    public sealed class WorkshopPlacementController : MonoBehaviour
    {
        public WorkshopBootstrap Boot;
        public Shader LitShader;

        const float FlightDurationS = 0.35f;   // návrh, nezměřeno: short visual flight arc to target slot
        const float RaycastMaxDist = 80f;      // návrh, nezměřeno

        public string ActiveHeldUnitId { get; private set; } = "";
        public string ActiveHeldSpawnId { get; private set; } = "";
        public string LastFeedback { get; private set; } = "";
        public string AimedSlotId { get; private set; } = "";
        public bool AimedSlotOccupied { get; private set; }
        public bool IsFlightActive { get { return _flightInProgress || _placeInFlight; } }

        Canvas _hudCanvas;
        GameObject _hudPanel;
        Text _hudText;
        Font _font;

        GameObject _handVisual;
        GameObject _anchorsRoot;
        readonly Dictionary<string, MeshRenderer> _anchorRenderers = new Dictionary<string, MeshRenderer>(StringComparer.Ordinal);
        Material _matHand, _matFlight, _matAnchorFree, _matAnchorValid, _matAnchorOccupied;

        bool _flightInProgress;
        bool _placeInFlight;
        int _lastUnitsVer = -1;
        int _lastFloorIdx = int.MinValue;
        string _lastHudText = "";

        void Start()
        {
            Shader s = LitShader != null ? LitShader : Shader.Find("Universal Render Pipeline/Lit");
            _matHand = MakeMat(s, new Color(0.20f, 0.65f, 0.35f));
            _matFlight = MakeMat(s, new Color(0.95f, 0.78f, 0.18f));
            _matAnchorFree = MakeMat(s, new Color(0.20f, 0.55f, 0.85f));
            _matAnchorValid = MakeMat(s, new Color(0.18f, 0.92f, 0.32f));
            _matAnchorOccupied = MakeMat(s, new Color(0.92f, 0.22f, 0.18f));
            BuildHud();
        }

        void OnDestroy()
        {
            DestroyMat(_matHand);
            DestroyMat(_matFlight);
            DestroyMat(_matAnchorFree);
            DestroyMat(_matAnchorValid);
            DestroyMat(_matAnchorOccupied);
        }

        void Update()
        {
            if (Boot == null || Boot.Zonio == null) return;

            var held = Boot.Zonio.FindHeldUnit("player");
            ActiveHeldUnitId = held != null ? held.unitId : "";
            ActiveHeldSpawnId = held != null ? held.spawnId : "";

            bool holding = held != null && Boot.Zonio.Reality1Enabled;
            EnsureHandVisual(holding);
            EnsureSlotAnchors(holding);

            if (holding)
            {
                UpdateAim(held);
                bool uiBlocking = (Boot.Console != null && Boot.Console.Active)
                    || (Boot.CatalogModal != null && Boot.CatalogModal.IsOpen);
                if (!uiBlocking && Cursor.lockState == CursorLockMode.Locked && Input.GetMouseButtonDown(0))
                {
                    HandleFireInput();
                }
            }
            else
            {
                AimedSlotId = "";
                AimedSlotOccupied = false;
            }

            RefreshHud(held);
        }

        /// <summary>Shared entry point for real Left Mouse Click and oracle <c>Mouse0</c> step.</summary>
        public bool HandleFireInput()
        {
            if (Boot == null || Boot.Zonio == null) return false;
            var held = Boot.Zonio.FindHeldUnit("player");
            if (held == null) return false;

            if (_flightInProgress || _placeInFlight)
            {
                WorkshopUiLog.Info("ui", "placement input ignored: in-flight unit=" + held.unitId);
                return false;
            }

            UpdateAim(held);
            if (string.IsNullOrEmpty(AimedSlotId))
            {
                LastFeedback = "Minutí: žádný platný slot pod zaměřovačem (vráceno do ruky)";
                WorkshopUiLog.Info("ui", "placement miss unit=" + held.unitId + " spawn=" + held.spawnId + " reason=no-slot");
                return true;
            }

            SlotDef targetSlot = FindSlot(Boot.Floor, AimedSlotId);
            if (targetSlot == null)
            {
                LastFeedback = "Neplatný cíl: slot nenalezen (vráceno do ruky)";
                WorkshopUiLog.Info("ui", "placement miss unit=" + held.unitId + " spawn=" + held.spawnId + " reason=slot-missing");
                return true;
            }

            StartCoroutine(FlyAndPlaceRoutine(held, targetSlot));
            return true;
        }

        IEnumerator FlyAndPlaceRoutine(ZonioUnitDescriptor heldSnapshot, SlotDef targetSlot)
        {
            _flightInProgress = true;
            _placeInFlight = true;
            string unitId = heldSnapshot.unitId;
            string spawnId = heldSnapshot.spawnId;
            long expectedRev = heldSnapshot.revision;

            WorkshopUiLog.Info("ui", "placement flight start unit=" + unitId + " spawn=" + spawnId + " slot=" + targetSlot.id + " rev=" + expectedRev);

            Vector3 startPos = _handVisual != null
                ? _handVisual.transform.position
                : (Camera.main != null ? Camera.main.transform.position + Camera.main.transform.forward * 0.6f : Vector3.zero);
            Vector3 endPos = new Vector3(
                (float)(targetSlot.x + targetSlot.width * 0.5),
                (float)(Boot.Floor != null ? Boot.Floor.elevation : 0.0) + 0.12f,
                (float)(targetSlot.z + targetSlot.depth * 0.5));

            var flyGo = GameObject.CreatePrimitive(PrimitiveType.Cube);
            flyGo.name = "PlacementFlight_" + unitId;
            flyGo.transform.localScale = new Vector3(0.24f, 0.05f, 0.34f);
            var col = flyGo.GetComponent<Collider>();
            if (col != null) Destroy(col);
            var mr = flyGo.GetComponent<MeshRenderer>();
            if (mr != null)
            {
                mr.sharedMaterial = _matFlight;
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }

            // Start authoritative placement request in parallel with visual flight
            var result = new ActionResult();
            bool serverDone = false;
            StartCoroutine(RunPlaceCoroutine(unitId, targetSlot, expectedRev, result, () => serverDone = true));

            float elapsed = 0f;
            while (elapsed < FlightDurationS)
            {
                elapsed += Time.deltaTime;
                float t = Mathf.Clamp01(elapsed / FlightDurationS);
                Vector3 pos = Vector3.Lerp(startPos, endPos, t);
                pos.y += Mathf.Sin(t * Mathf.PI) * 0.45f;
                flyGo.transform.position = pos;
                flyGo.transform.Rotate(0f, 360f * Time.deltaTime, 0f);
                yield return null;
            }
            Destroy(flyGo);
            _flightInProgress = false;

            while (!serverDone) yield return null;
            _placeInFlight = false;

            if (result.Ok)
            {
                LastFeedback = "Umístěno " + targetSlot.id + " (spawn=" + spawnId + " rev=" + result.Revision + ")";
                WorkshopUiLog.Info("ui", "placement confirmed unit=" + unitId + " spawn=" + spawnId + " slot=" + targetSlot.id + " rev=" + result.Revision);
                if (Boot.Console != null) Boot.Console.Say(ChatKind.Ok, "OK " + result.Message);
            }
            else
            {
                LastFeedback = "Odmítnuto (" + result.Message + ") — vráceno do ruky (" + spawnId + ")";
                WorkshopUiLog.Warn("ui", "placement rejected unit=" + unitId + " spawn=" + spawnId + " slot=" + targetSlot.id + " reason=" + result.Message);
                if (Boot.Console != null) Boot.Console.Say(ChatKind.Err, "ERR " + result.Message);
            }
        }

        IEnumerator RunPlaceCoroutine(string unitId, SlotDef targetSlot, long expectedRev, ActionResult r, Action onDone)
        {
            if (Boot != null && Boot.Console != null && Boot.Console.Actions != null)
            {
                yield return Boot.Console.Actions.MutatePlacement(unitId, "place", targetSlot, expectedRev, r);
            }
            else
            {
                r.Fail("konzole není připravena");
            }
            onDone?.Invoke();
        }

        void UpdateAim(ZonioUnitDescriptor held)
        {
            AimedSlotId = "";
            AimedSlotOccupied = false;
            Camera cam = Camera.main;
            FloorDef floor = Boot != null ? Boot.Floor : null;
            if (cam == null || floor == null || floor.slots == null) return;

            Ray ray = cam.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f));
            if (Physics.Raycast(ray, out RaycastHit hit, RaycastMaxDist) && hit.normal.y > 0.5f)
            {
                float hx = hit.point.x;
                float hz = hit.point.z;
                for (int i = 0; i < floor.slots.Length; i++)
                {
                    var s = floor.slots[i];
                    if (s == null || string.IsNullOrEmpty(s.id)) continue;
                    if (hx >= s.x && hx <= s.x + s.width && hz >= s.z && hz <= s.z + s.depth)
                    {
                        AimedSlotId = s.id;
                        AimedSlotOccupied = IsSlotOccupied(s.id, floor.index, held.unitId);
                        break;
                    }
                }
            }

            foreach (var kv in _anchorRenderers)
            {
                if (kv.Value == null) continue;
                bool aimed = string.Equals(kv.Key, AimedSlotId, StringComparison.Ordinal);
                bool occ = IsSlotOccupied(kv.Key, floor.index, held.unitId);
                if (aimed) kv.Value.sharedMaterial = occ ? _matAnchorOccupied : _matAnchorValid;
                else kv.Value.sharedMaterial = occ ? _matAnchorOccupied : _matAnchorFree;
            }
        }

        bool IsSlotOccupied(string slotId, int floorIndex, string excludeUnitId)
        {
            var units = Boot.Zonio.Units;
            for (int i = 0; i < units.Count; i++)
            {
                var u = units[i];
                if (u == null || string.Equals(u.lifecycleState, "removed", StringComparison.OrdinalIgnoreCase)) continue;
                if (string.Equals(u.unitId, excludeUnitId, StringComparison.Ordinal)) continue;
                if (u.placement != null && u.placement.floorIndex == floorIndex
                    && string.Equals(u.placement.slotId, slotId, StringComparison.Ordinal))
                    return true;
            }
            return false;
        }

        void EnsureHandVisual(bool show)
        {
            if (!show || Boot.Walker == null || Boot.Walker.Head == null)
            {
                if (_handVisual != null && _handVisual.activeSelf) _handVisual.SetActive(false);
                return;
            }
            if (_handVisual == null)
            {
                _handVisual = GameObject.CreatePrimitive(PrimitiveType.Cube);
                _handVisual.name = "HeldUnitPreview";
                _handVisual.transform.SetParent(Boot.Walker.Head, false);
                _handVisual.transform.localPosition = new Vector3(0.36f, -0.24f, 0.68f);
                _handVisual.transform.localRotation = Quaternion.Euler(10f, -18f, 0f);
                _handVisual.transform.localScale = new Vector3(0.18f, 0.04f, 0.26f);
                var col = _handVisual.GetComponent<Collider>();
                if (col != null) Destroy(col);
                var mr = _handVisual.GetComponent<MeshRenderer>();
                if (mr != null)
                {
                    mr.sharedMaterial = _matHand;
                    mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                }
            }
            if (!_handVisual.activeSelf) _handVisual.SetActive(true);
        }

        void EnsureSlotAnchors(bool show)
        {
            if (!show || Boot.Floor == null || Boot.Floor.slots == null)
            {
                if (_anchorsRoot != null && _anchorsRoot.activeSelf) _anchorsRoot.SetActive(false);
                return;
            }
            if (_anchorsRoot == null || _lastFloorIdx != Boot.CurrentIndex || _lastUnitsVer != Boot.Zonio.UnitsVersion)
            {
                if (_anchorsRoot != null) Destroy(_anchorsRoot);
                _anchorRenderers.Clear();
                _lastFloorIdx = Boot.CurrentIndex;
                _lastUnitsVer = Boot.Zonio.UnitsVersion;

                _anchorsRoot = new GameObject("PlacementSlotAnchors");
                _anchorsRoot.transform.SetParent(transform, false);
                float elev = (float)Boot.Floor.elevation;
                for (int i = 0; i < Boot.Floor.slots.Length; i++)
                {
                    var s = Boot.Floor.slots[i];
                    if (s == null || string.IsNullOrEmpty(s.id)) continue;
                    var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    go.name = "SlotAnchor_" + s.id;
                    go.transform.SetParent(_anchorsRoot.transform, false);
                    go.transform.position = new Vector3((float)(s.x + s.width * 0.5), elev + 0.02f, (float)(s.z + s.depth * 0.5));
                    go.transform.localScale = new Vector3(Mathf.Min(1.2f, (float)s.width * 0.6f), 0.03f, Mathf.Min(1.2f, (float)s.depth * 0.6f));
                    var col = go.GetComponent<Collider>();
                    if (col != null) Destroy(col);
                    var mr = go.GetComponent<MeshRenderer>();
                    if (mr != null)
                    {
                        mr.sharedMaterial = _matAnchorFree;
                        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                        _anchorRenderers[s.id] = mr;
                    }
                }
            }
            if (_anchorsRoot != null && !_anchorsRoot.activeSelf) _anchorsRoot.SetActive(true);
        }

        void BuildHud()
        {
            _font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            var canvasGo = new GameObject("HeldHudCanvas");
            canvasGo.transform.SetParent(transform, false);
            _hudCanvas = canvasGo.AddComponent<Canvas>();
            _hudCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
            _hudCanvas.sortingOrder = 25;
            var scaler = canvasGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);

            _hudPanel = new GameObject("HeldHudPanel");
            _hudPanel.transform.SetParent(canvasGo.transform, false);
            var rt = _hudPanel.AddComponent<RectTransform>();
            rt.anchorMin = new Vector2(1f, 1f);
            rt.anchorMax = new Vector2(1f, 1f);
            rt.pivot = new Vector2(1f, 1f);
            rt.anchoredPosition = new Vector2(-20f, -20f);
            rt.sizeDelta = new Vector2(560f, 128f);
            var img = _hudPanel.AddComponent<Image>();
            img.color = new Color(0.06f, 0.09f, 0.13f, 0.85f);

            var txtGo = new GameObject("HeldText");
            txtGo.transform.SetParent(_hudPanel.transform, false);
            var trt = txtGo.AddComponent<RectTransform>();
            trt.anchorMin = Vector2.zero; trt.anchorMax = Vector2.one;
            trt.offsetMin = new Vector2(12f, 8f); trt.offsetMax = new Vector2(-12f, -8f);
            _hudText = txtGo.AddComponent<Text>();
            _hudText.font = _font;
            _hudText.fontSize = 18;
            _hudText.color = Color.white;
            _hudText.alignment = TextAnchor.UpperLeft;

            _hudPanel.SetActive(false);
        }

        void RefreshHud(ZonioUnitDescriptor held)
        {
            if (_hudPanel == null || _hudText == null) return;
            bool show = held != null || !string.IsNullOrEmpty(LastFeedback);
            if (_hudPanel.activeSelf != show) _hudPanel.SetActive(show);
            if (!show) return;

            string conn = Boot.Zonio.LatestState != null ? Boot.Zonio.LatestState.connectionState : "offline";
            string text;
            if (held != null)
            {
                string aimText = string.IsNullOrEmpty(AimedSlotId)
                    ? "Cíl: (žádný slot)"
                    : ("Cíl: " + AimedSlotId + (AimedSlotOccupied ? " [OBSAZENO]" : " [VOLNÝ - LMB vystřel]"));
                text = "V ruce: " + (string.IsNullOrEmpty(held.definitionId) ? held.family : held.definitionId)
                    + " (" + held.family + ")\n"
                    + "spawn=" + held.spawnId + " unit=" + held.unitId + " rev=" + held.revision + "\n"
                    + "Twin: " + held.lifecycleState + " | Backend: " + conn + "\n"
                    + (string.IsNullOrEmpty(LastFeedback) ? aimText : aimText + " | " + LastFeedback);
            }
            else
            {
                text = "Backend: " + conn + "\n" + LastFeedback;
            }

            if (!string.Equals(text, _lastHudText, StringComparison.Ordinal))
            {
                _lastHudText = text;
                _hudText.text = text;
            }
        }

        static SlotDef FindSlot(FloorDef floor, string slotId)
        {
            if (floor == null || floor.slots == null || string.IsNullOrEmpty(slotId)) return null;
            for (int i = 0; i < floor.slots.Length; i++)
            {
                var s = floor.slots[i];
                if (s != null && string.Equals(s.id, slotId, StringComparison.Ordinal)) return s;
            }
            return null;
        }

        static Material MakeMat(Shader s, Color c)
        {
            var m = new Material(s);
            m.SetColor("_BaseColor", c);
            m.SetColor("_Color", c);
            m.SetFloat("_Smoothness", 0.2f);
            m.SetFloat("_Metallic", 0f);
            return m;
        }

        static void DestroyMat(Material m)
        {
            if (m != null) Destroy(m);
        }
    }
}
