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

        public WorkshopFixtureManager FixtureManager { get; private set; }
        public string ActiveHeldUnitId { get; private set; } = "";
        public string ActiveHeldSpawnId { get; private set; } = "";
        public string LastFeedback { get; private set; } = "";
        public string AimedSlotId { get; private set; } = "";
        public bool AimedSlotOccupied { get; private set; }
        public string AimedTargetKind { get; private set; } = "";
        public string AimedTargetId { get; private set; } = "";
        public bool AimedTargetCompatible { get; private set; }
        public bool IsFlightActive { get { return _flightInProgress || _placeInFlight; } }

        Canvas _hudCanvas;
        GameObject _hudPanel;
        Text _hudText;
        Font _font;

        GameObject _handVisual;
        GameObject _anchorsRoot;
        GameObject _aimPreviewGo;
        MeshRenderer _aimPreviewRenderer;
        readonly Dictionary<string, MeshRenderer> _anchorRenderers = new Dictionary<string, MeshRenderer>(StringComparer.Ordinal);
        Material _matHand, _matFlight, _matAnchorFree, _matAnchorValid, _matAnchorOccupied;

        Vector3 _aimedPoint;
        float _aimedYaw;
        string _aimedOpeningId = "";
        string _aimedAnchorId = "";
        string _aimedParentSpawnId = "";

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
            if (Boot != null)
            {
                FixtureManager = Boot.GetComponent<WorkshopFixtureManager>();
                if (FixtureManager == null)
                {
                    FixtureManager = Boot.gameObject.AddComponent<WorkshopFixtureManager>();
                    FixtureManager.Boot = Boot;
                    FixtureManager.Zonio = Boot.Zonio;
                    FixtureManager.LitShader = LitShader;
                }
            }
            BuildHud();
        }

        void OnDestroy()
        {
            if (_aimPreviewGo != null) Destroy(_aimPreviewGo);
            DestroyMat(_matHand);
            DestroyMat(_matFlight);
            DestroyMat(_matAnchorFree);
            DestroyMat(_matAnchorValid);
            DestroyMat(_matAnchorOccupied);
        }

        void Update()
        {
            if (Boot == null || Boot.Zonio == null) return;
            if (FixtureManager != null && FixtureManager.Zonio == null) FixtureManager.Zonio = Boot.Zonio;

            var heldUnit = Boot.Zonio.FindHeldUnit("player");
            var heldFixture = heldUnit == null ? Boot.Zonio.FindHeldFixture("player") : null;
            ActiveHeldUnitId = heldUnit != null ? heldUnit.unitId : (heldFixture != null ? heldFixture.spawnId : "");
            ActiveHeldSpawnId = heldUnit != null ? heldUnit.spawnId : (heldFixture != null ? heldFixture.spawnId : "");

            bool holdingUnit = heldUnit != null && Boot.Zonio.Reality1Enabled;
            bool holdingFixture = heldFixture != null;
            bool holding = holdingUnit || holdingFixture;
            bool showFloorSlots = holdingUnit && !string.Equals(heldUnit.family, "blind", StringComparison.OrdinalIgnoreCase);

            EnsureHandVisual(holding);
            EnsureSlotAnchors(showFloorSlots);

            if (holding)
            {
                UpdateAim(heldUnit, heldFixture);
                bool uiBlocking = (Boot.Console != null && Boot.Console.Active)
                    || (Boot.CatalogModal != null && Boot.CatalogModal.IsOpen);
                if (!uiBlocking && Cursor.lockState == CursorLockMode.Locked && Input.GetMouseButtonDown(0))
                {
                    HandleFireInput();
                }
            }
            else
            {
                ClearAimState();
                UpdateAimPreview(false, Vector3.zero, false);
            }

            RefreshHud(heldUnit, heldFixture);
        }

        /// <summary>Shared entry point for real Left Mouse Click and oracle <c>Mouse0</c> step.</summary>
        public bool HandleFireInput()
        {
            if (Boot == null || Boot.Zonio == null) return false;
            var heldUnit = Boot.Zonio.FindHeldUnit("player");
            var heldFixture = heldUnit == null ? Boot.Zonio.FindHeldFixture("player") : null;
            if (heldUnit == null && heldFixture == null) return false;

            if (_flightInProgress || _placeInFlight)
            {
                WorkshopUiLog.Info("ui", "placement input ignored: in-flight id=" + ActiveHeldUnitId);
                return false;
            }

            UpdateAim(heldUnit, heldFixture);

            if (heldFixture != null)
            {
                if (string.IsNullOrEmpty(AimedTargetKind))
                {
                    LastFeedback = "Minutí: žádný platný cíl pro " + heldFixture.definitionId + " (vráceno do ruky)";
                    WorkshopUiLog.Info("ui", "placement miss fixture=" + heldFixture.spawnId + " kind=" + heldFixture.kind + " reason=no-target");
                    return true;
                }
                StartCoroutine(FlyAndPlaceFixtureRoutine(heldFixture));
                return true;
            }

            if (string.IsNullOrEmpty(AimedSlotId) && string.IsNullOrEmpty(AimedTargetKind))
            {
                LastFeedback = "Minutí: žádný platný slot/kotva pod zaměřovačem (vráceno do ruky)";
                WorkshopUiLog.Info("ui", "placement miss unit=" + heldUnit.unitId + " spawn=" + heldUnit.spawnId + " reason=no-slot");
                return true;
            }

            if (string.Equals(AimedTargetKind, "anchor", StringComparison.Ordinal)
                || string.Equals(AimedTargetKind, "opening", StringComparison.Ordinal)
                || (string.Equals(heldUnit.family, "blind", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(AimedSlotId)))
            {
                StartCoroutine(FlyAndPlaceAnchorRoutine(heldUnit));
                return true;
            }

            SlotDef targetSlot = FindSlot(Boot.Floor, AimedSlotId);
            if (targetSlot == null)
            {
                LastFeedback = "Neplatný cíl: slot nenalezen (vráceno do ruky)";
                WorkshopUiLog.Info("ui", "placement miss unit=" + heldUnit.unitId + " spawn=" + heldUnit.spawnId + " reason=slot-missing");
                return true;
            }

            StartCoroutine(FlyAndPlaceRoutine(heldUnit, targetSlot));
            return true;
        }

        IEnumerator FlyAndPlaceFixtureRoutine(WorkshopFixtureDescriptor fxSnapshot)
        {
            _flightInProgress = true;
            _placeInFlight = true;
            string spawnId = fxSnapshot.spawnId;
            long expectedRev = fxSnapshot.revision;
            string targetKind = AimedTargetKind;
            string openingId = _aimedOpeningId;
            Vector3 endPos = _aimedPoint;
            float yaw = _aimedYaw;

            WorkshopUiLog.Info("ui", "placement flight start fixture=" + spawnId + " kind=" + fxSnapshot.kind + " target=" + targetKind + " id=" + (!string.IsNullOrEmpty(openingId) ? openingId : AimedTargetId) + " rev=" + expectedRev);

            Vector3 startPos = _handVisual != null
                ? _handVisual.transform.position
                : (Camera.main != null ? Camera.main.transform.position + Camera.main.transform.forward * 0.6f : Vector3.zero);
            var flyGo = CreateFlightCube("PlacementFlight_" + spawnId);

            var result = new ActionResult();
            bool serverDone = false;
            StartCoroutine(RunFixturePlaceCoroutine(spawnId, targetKind, openingId, endPos, yaw, expectedRev, result, () => serverDone = true));

            yield return AnimateFlightCube(flyGo, startPos, endPos);
            _flightInProgress = false;
            while (!serverDone) yield return null;
            _placeInFlight = false;

            if (result.Ok)
            {
                string tgt = !string.IsNullOrEmpty(openingId) ? openingId : targetKind;
                LastFeedback = "Umístěno " + tgt + " (spawn=" + spawnId + " rev=" + result.Revision + ")";
                WorkshopUiLog.Info("ui", "placement confirmed fixture=" + spawnId + " target=" + tgt + " rev=" + result.Revision);
                if (Boot.Console != null) Boot.Console.Say(ChatKind.Ok, "OK " + result.Message);
            }
            else
            {
                LastFeedback = "Odmítnuto (" + result.Message + ") — vráceno do ruky (" + spawnId + ")";
                WorkshopUiLog.Warn("ui", "placement rejected fixture=" + spawnId + " reason=" + result.Message);
                if (Boot.Console != null) Boot.Console.Say(ChatKind.Err, "ERR " + result.Message);
            }
        }

        IEnumerator RunFixturePlaceCoroutine(string spawnId, string targetKind, string openingId, Vector3 pt, float yaw, long expectedRev, ActionResult r, Action onDone)
        {
            if (Boot != null && Boot.Console != null && Boot.Console.Actions != null)
            {
                yield return Boot.Console.Actions.MutateFixturePlacement(spawnId, "place", targetKind, openingId, "", pt.x, pt.y, pt.z, yaw, expectedRev, r);
            }
            else
            {
                r.Fail("konzole není připravena");
            }
            onDone?.Invoke();
        }

        IEnumerator FlyAndPlaceAnchorRoutine(ZonioUnitDescriptor heldSnapshot)
        {
            _flightInProgress = true;
            _placeInFlight = true;
            string unitId = heldSnapshot.unitId;
            string spawnId = heldSnapshot.spawnId;
            long expectedRev = heldSnapshot.revision;
            string targetKind = AimedTargetKind;
            string openingId = _aimedOpeningId;
            string mountId = _aimedAnchorId;
            string parentSpawnId = _aimedParentSpawnId;
            Vector3 endPos = _aimedPoint;
            float yaw = _aimedYaw;

            WorkshopUiLog.Info("ui", "placement flight start unit=" + unitId + " spawn=" + spawnId + " target=" + targetKind + " mount=" + mountId + " opening=" + openingId + " rev=" + expectedRev);

            Vector3 startPos = _handVisual != null
                ? _handVisual.transform.position
                : (Camera.main != null ? Camera.main.transform.position + Camera.main.transform.forward * 0.6f : Vector3.zero);
            var flyGo = CreateFlightCube("PlacementFlight_" + unitId);

            var result = new ActionResult();
            bool serverDone = false;
            StartCoroutine(RunAnchorPlaceCoroutine(unitId, targetKind, openingId, mountId, parentSpawnId, endPos, yaw, expectedRev, result, () => serverDone = true));

            yield return AnimateFlightCube(flyGo, startPos, endPos);
            _flightInProgress = false;
            while (!serverDone) yield return null;
            _placeInFlight = false;

            if (result.Ok)
            {
                string tgt = !string.IsNullOrEmpty(mountId) ? mountId : AimedTargetId;
                LastFeedback = "Namontováno " + tgt + " (spawn=" + spawnId + " rev=" + result.Revision + ")";
                WorkshopUiLog.Info("ui", "placement confirmed unit=" + unitId + " spawn=" + spawnId + " mount=" + mountId + " parent=" + parentSpawnId + " rev=" + result.Revision);
                if (Boot.Console != null) Boot.Console.Say(ChatKind.Ok, "OK " + result.Message);
            }
            else
            {
                LastFeedback = "Odmítnuto (" + result.Message + ") — vráceno do ruky (" + spawnId + ")";
                WorkshopUiLog.Warn("ui", "placement rejected unit=" + unitId + " spawn=" + spawnId + " mount=" + mountId + " reason=" + result.Message);
                if (Boot.Console != null) Boot.Console.Say(ChatKind.Err, "ERR " + result.Message);
            }
        }

        IEnumerator RunAnchorPlaceCoroutine(string unitId, string targetKind, string openingId, string mountId, string parentSpawnId, Vector3 pt, float yaw, long expectedRev, ActionResult r, Action onDone)
        {
            if (Boot != null && Boot.Console != null && Boot.Console.Actions != null)
            {
                yield return Boot.Console.Actions.MutatePlacementToAnchor(unitId, "place", targetKind, openingId, mountId, parentSpawnId, pt.x, pt.y, pt.z, yaw, expectedRev, r);
            }
            else
            {
                r.Fail("konzole není připravena");
            }
            onDone?.Invoke();
        }

        GameObject CreateFlightCube(string name)
        {
            var flyGo = GameObject.CreatePrimitive(PrimitiveType.Cube);
            flyGo.name = name;
            flyGo.transform.localScale = new Vector3(0.24f, 0.05f, 0.34f);
            var col = flyGo.GetComponent<Collider>();
            if (col != null) Destroy(col);
            var mr = flyGo.GetComponent<MeshRenderer>();
            if (mr != null)
            {
                mr.sharedMaterial = _matFlight;
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }
            return flyGo;
        }

        IEnumerator AnimateFlightCube(GameObject flyGo, Vector3 startPos, Vector3 endPos)
        {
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

        void ClearAimState()
        {
            AimedSlotId = "";
            AimedSlotOccupied = false;
            AimedTargetKind = "";
            AimedTargetId = "";
            AimedTargetCompatible = false;
            _aimedOpeningId = "";
            _aimedAnchorId = "";
            _aimedParentSpawnId = "";
            _aimedPoint = Vector3.zero;
            _aimedYaw = 0f;
        }

        void UpdateAim(ZonioUnitDescriptor heldUnit, WorkshopFixtureDescriptor heldFixture)
        {
            ClearAimState();
            Camera cam = Camera.main;
            FloorDef floor = Boot != null ? Boot.Floor : null;
            if (cam == null || floor == null)
            {
                UpdateAimPreview(false, Vector3.zero, false);
                return;
            }

            Ray ray = cam.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f));
            RaycastHit[] hits = Physics.RaycastAll(ray, RaycastMaxDist, ~0, QueryTriggerInteraction.Collide);
            if (hits != null && hits.Length > 1)
            {
                Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));
            }

            bool showPreview = false;
            bool previewDanger = false;

            if (heldFixture != null)
            {
                if (string.Equals(heldFixture.kind, "window", StringComparison.Ordinal) && hits != null)
                {
                    for (int i = 0; i < hits.Length; i++)
                    {
                        var rt = hits[i].collider != null ? hits[i].collider.GetComponent<WorkshopRaycastTarget>() : null;
                        if (rt != null && string.Equals(rt.TargetKind, "opening", StringComparison.Ordinal))
                        {
                            string openingId = rt.OpeningId;
                            if (WorkshopFixtureManager.WrongWindowMutantForOracle)
                            {
                                openingId = PickWrongOpeningMutant(openingId);
                            }
                            AimedTargetKind = "opening";
                            AimedTargetId = openingId;
                            _aimedOpeningId = openingId;
                            _aimedPoint = rt.AnchorPosition;
                            _aimedYaw = rt.YawDeg;
                            bool occ = IsOpeningOccupied(openingId);
                            AimedSlotOccupied = occ;
                            AimedTargetCompatible = !occ;
                            showPreview = true;
                            previewDanger = occ;
                            break;
                        }
                    }
                }
                else if (string.Equals(heldFixture.kind, "luminaire", StringComparison.Ordinal) && hits != null)
                {
                    for (int i = 0; i < hits.Length; i++)
                    {
                        var h = hits[i];
                        if (h.collider != null && !h.collider.isTrigger && h.normal.y < -0.5f)
                        {
                            AimedTargetKind = "ceiling";
                            AimedTargetId = "ceiling";
                            _aimedPoint = h.point;
                            _aimedYaw = 0f;
                            bool occ = IsLuminaireCollision(h.point);
                            AimedSlotOccupied = occ;
                            AimedTargetCompatible = !occ;
                            showPreview = true;
                            previewDanger = occ;
                            break;
                        }
                    }
                }
                else if (string.Equals(heldFixture.kind, "touch_anchor", StringComparison.Ordinal) && hits != null)
                {
                    for (int i = 0; i < hits.Length; i++)
                    {
                        var h = hits[i];
                        if (h.collider != null && !h.collider.isTrigger && Mathf.Abs(h.normal.y) < 0.45f)
                        {
                            AimedTargetKind = "wall";
                            AimedTargetId = "wall";
                            _aimedPoint = new Vector3(h.point.x, Mathf.Max((float)floor.elevation + 1.2f, h.point.y), h.point.z);
                            _aimedYaw = Mathf.Atan2(h.normal.x, h.normal.z) * Mathf.Rad2Deg;
                            AimedTargetCompatible = true;
                            showPreview = true;
                            previewDanger = false;
                            break;
                        }
                    }
                }
            }
            else if (heldUnit != null)
            {
                bool isBlind = string.Equals(heldUnit.family, "blind", StringComparison.OrdinalIgnoreCase);
                bool isLight = string.Equals(heldUnit.family, "light", StringComparison.OrdinalIgnoreCase);

                if ((isBlind || isLight) && hits != null)
                {
                    // 1) Check dedicated anchor colliders first
                    for (int i = 0; i < hits.Length; i++)
                    {
                        var rt = hits[i].collider != null ? hits[i].collider.GetComponent<WorkshopRaycastTarget>() : null;
                        if (rt != null && string.Equals(rt.TargetKind, "anchor", StringComparison.Ordinal))
                        {
                            string anchorId = rt.AnchorId;
                            string parentId = rt.ParentSpawnId;
                            if (isBlind && WorkshopFixtureManager.WrongWindowMutantForOracle)
                            {
                                ShiftWrongAnchorMutant(ref anchorId, ref parentId);
                            }
                            AimedTargetKind = "anchor";
                            AimedTargetId = anchorId;
                            _aimedAnchorId = anchorId;
                            _aimedOpeningId = rt.OpeningId;
                            _aimedParentSpawnId = parentId;
                            _aimedPoint = rt.AnchorPosition;
                            _aimedYaw = rt.YawDeg;
                            bool compat = (isBlind && string.Equals(rt.AnchorKind, "window_blind", StringComparison.Ordinal))
                                || (isLight && string.Equals(rt.AnchorKind, "luminaire_relay", StringComparison.Ordinal));
                            bool occ = IsAnchorOccupied(anchorId, heldUnit.unitId);
                            AimedSlotOccupied = occ;
                            AimedTargetCompatible = compat && !occ;
                            showPreview = true;
                            previewDanger = !AimedTargetCompatible;
                            break;
                        }
                    }

                    // 2) For blind: if no anchor hit, detect opening or floor slot as incompatible target
                    if (string.IsNullOrEmpty(AimedTargetKind) && isBlind)
                    {
                        for (int i = 0; i < hits.Length; i++)
                        {
                            var rt = hits[i].collider != null ? hits[i].collider.GetComponent<WorkshopRaycastTarget>() : null;
                            if (rt != null && string.Equals(rt.TargetKind, "opening", StringComparison.Ordinal))
                            {
                                AimedTargetKind = "opening";
                                AimedTargetId = rt.OpeningId;
                                _aimedOpeningId = rt.OpeningId;
                                _aimedPoint = rt.AnchorPosition;
                                _aimedYaw = rt.YawDeg;
                                AimedTargetCompatible = false;
                                showPreview = true;
                                previewDanger = true;
                                break;
                            }
                        }
                    }
                }

                // 3) Floor slot fallback (for light, other units, and blind incompatible-slot check)
                if (string.IsNullOrEmpty(AimedTargetKind) && floor.slots != null && hits != null)
                {
                    for (int i = 0; i < hits.Length; i++)
                    {
                        var h = hits[i];
                        if (h.collider == null || h.collider.isTrigger || h.normal.y <= 0.5f) continue;
                        float hx = h.point.x;
                        float hz = h.point.z;
                        for (int sIdx = 0; sIdx < floor.slots.Length; sIdx++)
                        {
                            var s = floor.slots[sIdx];
                            if (s == null || string.IsNullOrEmpty(s.id)) continue;
                            if (hx >= s.x && hx <= s.x + s.width && hz >= s.z && hz <= s.z + s.depth)
                            {
                                AimedSlotId = s.id;
                                AimedSlotOccupied = IsSlotOccupied(s.id, floor.index, heldUnit.unitId);
                                if (isBlind)
                                {
                                    AimedTargetKind = "slot";
                                    AimedTargetId = s.id;
                                    _aimedPoint = h.point;
                                    AimedTargetCompatible = false;
                                    showPreview = true;
                                    previewDanger = true;
                                }
                                break;
                            }
                        }
                        if (!string.IsNullOrEmpty(AimedSlotId)) break;
                    }
                }
            }

            UpdateAimPreview(showPreview, _aimedPoint, previewDanger);

            foreach (var kv in _anchorRenderers)
            {
                if (kv.Value == null) continue;
                bool aimed = string.Equals(kv.Key, AimedSlotId, StringComparison.Ordinal);
                bool occ = heldUnit != null && IsSlotOccupied(kv.Key, floor.index, heldUnit.unitId);
                if (aimed) kv.Value.sharedMaterial = occ ? _matAnchorOccupied : _matAnchorValid;
                else kv.Value.sharedMaterial = occ ? _matAnchorOccupied : _matAnchorFree;
            }
        }

        string PickWrongOpeningMutant(string openingId)
        {
            var mounts = Boot.Zonio.CurrentMounts;
            if (mounts == null || mounts.openings == null || mounts.openings.Length < 2) return openingId;
            for (int i = 0; i < mounts.openings.Length; i++)
            {
                if (mounts.openings[i] != null && string.Equals(mounts.openings[i].openingId, openingId, StringComparison.Ordinal))
                {
                    return mounts.openings[(i + 1) % mounts.openings.Length].openingId;
                }
            }
            return openingId;
        }

        void ShiftWrongAnchorMutant(ref string anchorId, ref string parentSpawnId)
        {
            var mounts = Boot.Zonio.CurrentMounts;
            if (mounts == null || mounts.anchors == null) return;
            for (int i = 0; i < mounts.anchors.Length; i++)
            {
                var a = mounts.anchors[i];
                if (a != null && string.Equals(a.anchorKind, "window_blind", StringComparison.Ordinal)
                    && !string.Equals(a.anchorId, anchorId, StringComparison.Ordinal))
                {
                    anchorId = a.anchorId;
                    parentSpawnId = a.ownerSpawnId;
                    return;
                }
            }
        }

        void UpdateAimPreview(bool show, Vector3 pos, bool danger)
        {
            if (!show)
            {
                if (_aimPreviewGo != null && _aimPreviewGo.activeSelf) _aimPreviewGo.SetActive(false);
                return;
            }
            if (_aimPreviewGo == null)
            {
                _aimPreviewGo = GameObject.CreatePrimitive(PrimitiveType.Cube);
                _aimPreviewGo.name = "PlacementAimPreview";
                _aimPreviewGo.transform.localScale = new Vector3(0.45f, 0.25f, 0.45f);
                var col = _aimPreviewGo.GetComponent<Collider>();
                if (col != null) Destroy(col);
                _aimPreviewRenderer = _aimPreviewGo.GetComponent<MeshRenderer>();
                if (_aimPreviewRenderer != null) _aimPreviewRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }
            _aimPreviewGo.transform.position = pos;
            if (_aimPreviewRenderer != null) _aimPreviewRenderer.sharedMaterial = danger ? _matAnchorOccupied : _matAnchorValid;
            if (!_aimPreviewGo.activeSelf) _aimPreviewGo.SetActive(true);
        }

        bool IsOpeningOccupied(string openingId)
        {
            var mounts = Boot.Zonio.CurrentMounts;
            if (mounts == null || mounts.fixtures == null || string.IsNullOrEmpty(openingId)) return false;
            for (int i = 0; i < mounts.fixtures.Length; i++)
            {
                var f = mounts.fixtures[i];
                if (f != null && string.Equals(f.placementState, "placed", StringComparison.OrdinalIgnoreCase)
                    && string.Equals(f.openingId, openingId, StringComparison.Ordinal))
                    return true;
            }
            return false;
        }

        bool IsLuminaireCollision(Vector3 pt)
        {
            var mounts = Boot.Zonio.CurrentMounts;
            if (mounts == null || mounts.fixtures == null || Boot.Floor == null) return false;
            for (int i = 0; i < mounts.fixtures.Length; i++)
            {
                var f = mounts.fixtures[i];
                if (f != null && string.Equals(f.placementState, "placed", StringComparison.OrdinalIgnoreCase)
                    && string.Equals(f.kind, "luminaire", StringComparison.Ordinal)
                    && f.floorIndex == Boot.Floor.index)
                {
                    float dx = (float)f.x - pt.x;
                    float dz = (float)f.z - pt.z;
                    if (dx * dx + dz * dz < 1.44f) return true;
                }
            }
            return false;
        }

        bool IsAnchorOccupied(string anchorId, string excludeUnitId)
        {
            var a = Boot.Zonio.FindAnchor(anchorId);
            return a != null && !string.IsNullOrEmpty(a.occupiedByUnitId) && !string.Equals(a.occupiedByUnitId, excludeUnitId, StringComparison.Ordinal);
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

        void RefreshHud(ZonioUnitDescriptor heldUnit, WorkshopFixtureDescriptor heldFixture)
        {
            if (_hudPanel == null || _hudText == null) return;
            bool show = heldUnit != null || heldFixture != null || !string.IsNullOrEmpty(LastFeedback);
            if (_hudPanel.activeSelf != show) _hudPanel.SetActive(show);
            if (!show) return;

            string conn = Boot.Zonio.LatestState != null ? Boot.Zonio.LatestState.connectionState : "offline";
            string text;
            if (heldUnit != null)
            {
                string aimText;
                if (!string.IsNullOrEmpty(AimedTargetKind))
                {
                    aimText = "Cíl (" + AimedTargetKind + "): " + AimedTargetId
                        + (AimedTargetCompatible ? " [PLATNÝ - LMB vystřel]" : " [NEKOMPATIBILNÍ / OBSAZENO]");
                }
                else
                {
                    aimText = string.IsNullOrEmpty(AimedSlotId)
                        ? "Cíl: (žádný slot/kotva)"
                        : ("Cíl: " + AimedSlotId + (AimedSlotOccupied ? " [OBSAZENO]" : " [VOLNÝ - LMB vystřel]"));
                }
                text = "V ruce: " + (string.IsNullOrEmpty(heldUnit.definitionId) ? heldUnit.family : heldUnit.definitionId)
                    + " (" + heldUnit.family + ")\n"
                    + "spawn=" + heldUnit.spawnId + " unit=" + heldUnit.unitId + " rev=" + heldUnit.revision + "\n"
                    + "Twin: " + heldUnit.lifecycleState + " | Backend: " + conn + "\n"
                    + (string.IsNullOrEmpty(LastFeedback) ? aimText : aimText + " | " + LastFeedback);
            }
            else if (heldFixture != null)
            {
                string aimText = string.IsNullOrEmpty(AimedTargetKind)
                    ? "Cíl: (žádný platný cíl pro " + heldFixture.kind + ")"
                    : ("Cíl (" + AimedTargetKind + "): " + AimedTargetId + (AimedSlotOccupied ? " [OBSAZENO]" : " [VOLNÝ - LMB vystřel]"));
                text = "V ruce: " + heldFixture.definitionId + " (" + heldFixture.kind + ")\n"
                    + "spawn=" + heldFixture.spawnId + " rev=" + heldFixture.revision + "\n"
                    + "Backend: " + conn + "\n"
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
