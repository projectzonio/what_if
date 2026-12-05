using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.Rendering;

namespace WhatIf.Workshop.Client
{
    /// <summary>
    /// Procedural 3D visuals, per-anchor raycast colliders, and telemetry-driven blind motion
    /// interpolation for WI-087 windows, luminaires, wall touch anchors, and mounted blinds.
    /// </summary>
    public sealed class WorkshopFixtureManager : MonoBehaviour
    {
        public WorkshopBootstrap Boot;
        public ZonioWorkshopClient Zonio;
        public Shader LitShader;

        /// <summary>Oracle mutant (test-the-test): blind ignores STOP/IDLE and keeps closing.</summary>
        public static bool DisableBlindStopForOracle;
        /// <summary>Oracle mutant (test-the-test): window/blind placement targets wrong adjacent opening.</summary>
        public static bool WrongWindowMutantForOracle;

        public sealed class BlindVisualState
        {
            public string UnitId = "";
            public string SpawnId = "";
            public string ParentSpawnId = "";
            public string OpeningId = "";
            public float VisualPos = 100f;      // 0 = closed, 100 = open
            public float ConfirmedPos = 100f;
            public float ConfirmedTarget = 100f;
            public string ConfirmedMotion = "IDLE";
            public string Quality = "stale";
            public float TravelMs = 15000f;
            public float SampleTime;
            public bool StoppedOrStale;
            public string LastSampleSignature = "";
            public Transform CurtainTransform;
            public TextMesh LabelMesh;
            public MeshRenderer CurtainRenderer;
            public float TopY;
            public float Height;
            public float LastLoggedPos = -999f;
            public string LastLoggedMotion = "";
        }

        sealed class LuminaireVisualState
        {
            public string SpawnId = "";
            public MeshRenderer LampBarRenderer;
            public bool LastLit;
        }

        GameObject _root;
        Font _font;
        Material _matFrame;
        Material _matGlass;
        Material _matBracket;
        Material _matBlindSlat;
        Material _matBlindSlatStale;
        Material _matLumBody;
        Material _matLampOff;
        Material _matLampOn;
        Material _matTerminal;
        Material _matTouchPlate;

        int _lastMountsVer = -1;
        int _lastUnitsVer = -1;
        int _lastFloorIdx = int.MinValue;
        int _lastTelemetryVer = -1;

        readonly List<GameObject> _spawned = new List<GameObject>();
        readonly Dictionary<string, BlindVisualState> _blindsByUnitId = new Dictionary<string, BlindVisualState>(StringComparer.Ordinal);
        readonly Dictionary<string, LuminaireVisualState> _luminairesBySpawnId = new Dictionary<string, LuminaireVisualState>(StringComparer.Ordinal);

        void Start()
        {
            string mutant = Environment.GetEnvironmentVariable("WHATIF_ORACLE_MUTANT") ?? "";
            if (string.Equals(mutant, "blind-ignore-stop", StringComparison.Ordinal))
            {
                DisableBlindStopForOracle = true;
                WorkshopUiLog.Warn("oracle", "MUTANT blind-ignore-stop active");
            }
            if (string.Equals(mutant, "fixture-wrong-window", StringComparison.Ordinal))
            {
                WrongWindowMutantForOracle = true;
                WorkshopUiLog.Warn("oracle", "MUTANT fixture-wrong-window active");
            }

            Shader s = LitShader != null ? LitShader : Shader.Find("Universal Render Pipeline/Lit");
            _font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            _matFrame = MakeMat(s, new Color(0.16f, 0.19f, 0.23f), 0.35f, 0.4f);
            _matGlass = MakeTransparentMat(s, new Color(0.55f, 0.80f, 0.94f, 0.35f));
            _matBracket = MakeMat(s, new Color(0.75f, 0.78f, 0.82f), 0.7f, 0.6f);
            _matBlindSlat = MakeMat(s, new Color(0.86f, 0.84f, 0.78f), 0.2f, 0.0f);
            _matBlindSlatStale = MakeMat(s, new Color(0.72f, 0.42f, 0.25f), 0.2f, 0.0f);
            _matLumBody = MakeMat(s, new Color(0.22f, 0.24f, 0.28f), 0.45f, 0.3f);
            _matLampOff = MakeMat(s, new Color(0.45f, 0.48f, 0.52f), 0.1f, 0.0f);
            _matLampOn = MakeMat(s, new Color(1.00f, 0.94f, 0.72f), 0.8f, 0.0f);
            _matTerminal = MakeMat(s, new Color(0.88f, 0.72f, 0.24f), 0.8f, 0.85f);
            _matTouchPlate = MakeMat(s, new Color(0.18f, 0.52f, 0.82f), 0.4f, 0.1f);

            _root = new GameObject("WorkshopFixturesRoot");
            _root.transform.SetParent(transform, false);
        }

        void OnDestroy()
        {
            ClearVisuals();
            DestroyMat(_matFrame);
            DestroyMat(_matGlass);
            DestroyMat(_matBracket);
            DestroyMat(_matBlindSlat);
            DestroyMat(_matBlindSlatStale);
            DestroyMat(_matLumBody);
            DestroyMat(_matLampOff);
            DestroyMat(_matLampOn);
            DestroyMat(_matTerminal);
            DestroyMat(_matTouchPlate);
        }

        void Update()
        {
            if (Boot == null || Zonio == null || Boot.Floor == null) return;
            if (_root == null) return;

            bool rebuild = Zonio.MountsVersion != _lastMountsVer
                || Zonio.UnitsVersion != _lastUnitsVer
                || Boot.CurrentIndex != _lastFloorIdx;

            if (rebuild)
            {
                _lastMountsVer = Zonio.MountsVersion;
                _lastUnitsVer = Zonio.UnitsVersion;
                _lastFloorIdx = Boot.CurrentIndex;
                _lastTelemetryVer = Zonio.TelemetryVersion;
                Rebuild();
            }
            else if (Zonio.TelemetryVersion != _lastTelemetryVer)
            {
                _lastTelemetryVer = Zonio.TelemetryVersion;
                SyncAllTelemetry();
            }

            AnimateBlinds();
        }

        public bool TryGetBlindVisualState(
            string unitId,
            out float visualPos,
            out float confirmedPos,
            out float confirmedTarget,
            out string motion,
            out string quality,
            out string parentSpawnId)
        {
            if (!string.IsNullOrEmpty(unitId) && _blindsByUnitId.TryGetValue(unitId, out BlindVisualState st))
            {
                visualPos = st.VisualPos;
                confirmedPos = st.ConfirmedPos;
                confirmedTarget = st.ConfirmedTarget;
                motion = st.ConfirmedMotion;
                quality = st.Quality;
                parentSpawnId = st.ParentSpawnId;
                return true;
            }
            visualPos = 0f;
            confirmedPos = 0f;
            confirmedTarget = 0f;
            motion = "";
            quality = "";
            parentSpawnId = "";
            return false;
        }

        void ClearVisuals()
        {
            for (int i = 0; i < _spawned.Count; i++)
            {
                if (_spawned[i] != null) Destroy(_spawned[i]);
            }
            _spawned.Clear();
            _blindsByUnitId.Clear();
            _luminairesBySpawnId.Clear();
        }

        void Rebuild()
        {
            // Preserve existing blind interpolation state across delta rebuilds if the same unit stays mounted
            var prevBlinds = new Dictionary<string, BlindVisualState>(_blindsByUnitId, StringComparer.Ordinal);
            ClearVisuals();

            var mounts = Zonio.CurrentMounts;
            if (mounts == null || mounts.fixtures == null) return;

            var openingById = new Dictionary<string, WorkshopOpeningDef>(StringComparer.Ordinal);
            if (mounts.openings != null)
            {
                for (int i = 0; i < mounts.openings.Length; i++)
                {
                    var o = mounts.openings[i];
                    if (o != null && !string.IsNullOrEmpty(o.openingId)) openingById[o.openingId] = o;
                }
            }

            var unitById = new Dictionary<string, ZonioUnitDescriptor>(StringComparer.Ordinal);
            for (int i = 0; i < Zonio.Units.Count; i++)
            {
                var u = Zonio.Units[i];
                if (u != null && !string.IsNullOrEmpty(u.unitId)) unitById[u.unitId] = u;
            }

            var mountByParentSpawn = new Dictionary<string, List<WorkshopUnitMountLink>>(StringComparer.Ordinal);
            if (mounts.unitMounts != null)
            {
                for (int i = 0; i < mounts.unitMounts.Length; i++)
                {
                    var m = mounts.unitMounts[i];
                    if (m == null || string.IsNullOrEmpty(m.parentSpawnId)) continue;
                    if (!mountByParentSpawn.TryGetValue(m.parentSpawnId, out var list))
                    {
                        list = new List<WorkshopUnitMountLink>();
                        mountByParentSpawn[m.parentSpawnId] = list;
                    }
                    list.Add(m);
                }
            }

            for (int i = 0; i < mounts.fixtures.Length; i++)
            {
                var f = mounts.fixtures[i];
                if (f == null || string.Equals(f.placementState, "held", StringComparison.OrdinalIgnoreCase)) continue;
                if (f.floorIndex != Boot.CurrentIndex) continue;

                if (string.Equals(f.kind, "window", StringComparison.Ordinal))
                {
                    openingById.TryGetValue(f.openingId ?? "", out var opening);
                    BuildWindowVisual(f, opening, mountByParentSpawn, unitById, prevBlinds);
                }
                else if (string.Equals(f.kind, "luminaire", StringComparison.Ordinal))
                {
                    BuildLuminaireVisual(f, mountByParentSpawn, unitById);
                }
                else if (string.Equals(f.kind, "touch_anchor", StringComparison.Ordinal))
                {
                    BuildTouchAnchorVisual(f);
                }
            }

            SyncAllTelemetry();
        }

        void BuildWindowVisual(
            WorkshopFixtureDescriptor f,
            WorkshopOpeningDef opening,
            Dictionary<string, List<WorkshopUnitMountLink>> mountByParent,
            Dictionary<string, ZonioUnitDescriptor> unitById,
            Dictionary<string, BlindVisualState> prevBlinds)
        {
            float w = opening != null ? Mathf.Max(1.0f, (float)opening.width) : 7.4f;
            float h = opening != null ? Mathf.Max(0.8f, (float)opening.height) : 5.7f;
            float d = opening != null ? Mathf.Max(0.18f, (float)opening.depth) : 0.30f;
            float cx = opening != null ? (float)opening.centerX : (float)f.x;
            float cz = opening != null ? (float)opening.centerZ : (float)f.z;
            float sillY = opening != null ? (float)opening.y : (float)f.y;
            float nx = opening != null ? (float)opening.inwardNormalX : 0f;
            float nz = opening != null ? (float)opening.inwardNormalZ : 1f;
            float yaw = opening != null ? (float)opening.yawDeg : (float)f.yawDeg;

            var go = new GameObject("Window_" + f.spawnId);
            go.transform.SetParent(_root.transform, false);
            go.transform.position = new Vector3(cx + nx * (d * 0.5f), sillY, cz + nz * (d * 0.5f));
            go.transform.rotation = Quaternion.Euler(0f, yaw, 0f);
            _spawned.Add(go);

            const float FrameBar = 0.14f;
            // Bottom sill, top lintel, left & right jambs, central mullion
            MakeBox(go.transform, "FrameBottom", new Vector3(0f, FrameBar * 0.5f, 0f), new Vector3(w, FrameBar, d + 0.04f), _matFrame, false);
            MakeBox(go.transform, "FrameTop", new Vector3(0f, h - FrameBar * 0.5f, 0f), new Vector3(w, FrameBar, d + 0.04f), _matFrame, false);
            MakeBox(go.transform, "FrameLeft", new Vector3(-w * 0.5f + FrameBar * 0.5f, h * 0.5f, 0f), new Vector3(FrameBar, h, d + 0.04f), _matFrame, false);
            MakeBox(go.transform, "FrameRight", new Vector3(w * 0.5f - FrameBar * 0.5f, h * 0.5f, 0f), new Vector3(FrameBar, h, d + 0.04f), _matFrame, false);
            MakeBox(go.transform, "FrameMullion", new Vector3(0f, h * 0.5f, 0f), new Vector3(0.08f, h - FrameBar * 2f, d * 0.6f), _matFrame, false);

            // Glass pane
            MakeBox(go.transform, "GlassPane", new Vector3(0f, h * 0.5f, 0f), new Vector3(w - FrameBar * 2f, h - FrameBar * 2f, 0.04f), _matGlass, false);

            // Top blind anchor bracket & raycast trigger collider covering the window opening interior
            WorkshopAnchorDef blindAnchor = f.anchors != null && f.anchors.Length > 0 ? f.anchors[0] : null;
            string anchorId = blindAnchor != null ? blindAnchor.anchorId : (f.spawnId + ":blind");
            var bracket = MakeBox(go.transform, "BlindMountBracket_" + f.spawnId,
                new Vector3(0f, h - 0.10f, 0.24f),
                new Vector3(1.2f, 0.14f, 0.18f),
                _matBracket, false);

            var triggerGo = new GameObject("AnchorCollider_" + anchorId);
            triggerGo.transform.SetParent(go.transform, false);
            triggerGo.transform.localPosition = new Vector3(0f, h * 0.5f, 0.22f);
            var bc = triggerGo.AddComponent<BoxCollider>();
            bc.isTrigger = true;
            bc.size = new Vector3(w - 0.2f, h - 0.1f, 0.28f);
            var rt = triggerGo.AddComponent<WorkshopRaycastTarget>();
            rt.TargetKind = "anchor";
            rt.AnchorId = anchorId;
            rt.AnchorKind = "window_blind";
            rt.OpeningId = f.openingId ?? "";
            rt.ParentSpawnId = f.spawnId;
            rt.AnchorPosition = blindAnchor != null
                ? new Vector3((float)blindAnchor.x, (float)blindAnchor.y, (float)blindAnchor.z)
                : go.transform.TransformPoint(new Vector3(0f, h, 0.25f));
            rt.YawDeg = yaw;

            // Label
            MakeWorldLabel(go.transform, "WindowLabel",
                new Vector3(0f, 0.35f, 0.26f),
                "Okno " + f.spawnId + "\n" + ShortOpeningLabel(f.openingId),
                Color.cyan, 0.032f);

            // Check if a blind unit is mounted on this window
            if (mountByParent.TryGetValue(f.spawnId, out var children))
            {
                for (int c = 0; c < children.Count; c++)
                {
                    var m = children[c];
                    if (!string.Equals(m.family, "blind", StringComparison.OrdinalIgnoreCase)) continue;
                    unitById.TryGetValue(m.unitId, out var u);
                    BuildMountedBlindOnWindow(go.transform, f, w, h, m, u, prevBlinds);
                    break;
                }
            }
        }

        void BuildMountedBlindOnWindow(
            Transform windowRoot,
            WorkshopFixtureDescriptor win,
            float winWidth,
            float winHeight,
            WorkshopUnitMountLink link,
            ZonioUnitDescriptor unit,
            Dictionary<string, BlindVisualState> prevBlinds)
        {
            float usableH = Mathf.Max(0.4f, winHeight - 0.28f);
            float blindW = Mathf.Max(0.8f, winWidth - 0.32f);

            // Headbox at top of window
            MakeBox(windowRoot, "BlindHeadbox_" + link.unitId,
                new Vector3(0f, winHeight - 0.18f, 0.26f),
                new Vector3(blindW, 0.18f, 0.16f),
                _matFrame, false);

            // Movable slat curtain anchored at top edge (pivot via parent scaled in Y)
            var curtainPivot = new GameObject("BlindCurtainPivot_" + link.unitId);
            curtainPivot.transform.SetParent(windowRoot, false);
            curtainPivot.transform.localPosition = new Vector3(0f, winHeight - 0.26f, 0.24f);

            var slatMesh = MakeBox(curtainPivot.transform, "BlindSlats_" + link.unitId,
                new Vector3(0f, -0.5f, 0f),
                new Vector3(blindW - 0.08f, 1.0f, 0.05f),
                _matBlindSlat, false);

            var lbl = MakeWorldLabel(windowRoot, "BlindLabel_" + link.unitId,
                new Vector3(0f, winHeight - 0.55f, 0.32f),
                "Žaluzie " + (string.IsNullOrEmpty(link.spawnId) ? link.unitId : link.spawnId),
                Color.white, 0.036f);

            BlindVisualState st;
            if (prevBlinds.TryGetValue(link.unitId, out var old))
            {
                st = old;
                st.CurtainTransform = curtainPivot.transform;
                st.CurtainRenderer = slatMesh.GetComponent<MeshRenderer>();
                st.LabelMesh = lbl;
                st.TopY = winHeight - 0.26f;
                st.Height = usableH;
                st.ParentSpawnId = win.spawnId;
                st.OpeningId = win.openingId ?? "";
            }
            else
            {
                st = new BlindVisualState
                {
                    UnitId = link.unitId,
                    SpawnId = link.spawnId ?? "",
                    ParentSpawnId = win.spawnId,
                    OpeningId = win.openingId ?? "",
                    CurtainTransform = curtainPivot.transform,
                    CurtainRenderer = slatMesh.GetComponent<MeshRenderer>(),
                    LabelMesh = lbl,
                    TopY = winHeight - 0.26f,
                    Height = usableH,
                    SampleTime = Time.realtimeSinceStartup
                };
            }

            _blindsByUnitId[link.unitId] = st;
            if (unit != null) ApplyBlindTelemetry(st, unit);
            ApplyBlindCurtainGeometry(st);
        }

        void BuildLuminaireVisual(
            WorkshopFixtureDescriptor f,
            Dictionary<string, List<WorkshopUnitMountLink>> mountByParent,
            Dictionary<string, ZonioUnitDescriptor> unitById)
        {
            var go = new GameObject("Luminaire_" + f.spawnId);
            go.transform.SetParent(_root.transform, false);
            go.transform.position = new Vector3((float)f.x, (float)f.y, (float)f.z);
            go.transform.rotation = Quaternion.Euler(0f, (float)f.yawDeg, 0f);
            _spawned.Add(go);

            // Ceiling mounting plate + side rails (open bottom relay bay so the light PCB inside is visible)
            MakeBox(go.transform, "CeilingPlate", new Vector3(0f, -0.03f, 0f), new Vector3(1.50f, 0.06f, 0.62f), _matLumBody, false);
            MakeBox(go.transform, "SideRailN", new Vector3(0f, -0.14f, 0.28f), new Vector3(1.50f, 0.22f, 0.05f), _matLumBody, false);
            MakeBox(go.transform, "SideRailS", new Vector3(0f, -0.14f, -0.28f), new Vector3(1.50f, 0.22f, 0.05f), _matLumBody, false);

            var lampBar = MakeBox(go.transform, "LampBar", new Vector3(0.28f, -0.18f, 0f), new Vector3(0.75f, 0.06f, 0.36f), _matLampOff, false);

            // Electrical terminals for WI-041 / WI-090 / WI-092
            if (f.terminals != null)
            {
                for (int t = 0; t < f.terminals.Length; t++)
                {
                    var term = f.terminals[t];
                    if (term == null) continue;
                    MakeBox(go.transform, "Term_" + term.pinId,
                        new Vector3(term.localX, term.localY - 0.04f, term.localZ),
                        new Vector3(0.05f, 0.06f, 0.05f),
                        _matTerminal, false);
                }
            }

            // Relay anchor collider inside the luminaire bay
            WorkshopAnchorDef relayAnchor = f.anchors != null && f.anchors.Length > 0 ? f.anchors[0] : null;
            string anchorId = relayAnchor != null ? relayAnchor.anchorId : (f.spawnId + ":relay");
            var trigGo = new GameObject("AnchorCollider_" + anchorId);
            trigGo.transform.SetParent(go.transform, false);
            trigGo.transform.localPosition = new Vector3(0f, -0.15f, 0f);
            var bc = trigGo.AddComponent<BoxCollider>();
            bc.isTrigger = true;
            bc.size = new Vector3(1.65f, 0.45f, 0.75f);
            var rt = trigGo.AddComponent<WorkshopRaycastTarget>();
            rt.TargetKind = "anchor";
            rt.AnchorId = anchorId;
            rt.AnchorKind = "luminaire_relay";
            rt.ParentSpawnId = f.spawnId;
            rt.AnchorPosition = relayAnchor != null
                ? new Vector3((float)relayAnchor.x, (float)relayAnchor.y, (float)relayAnchor.z)
                : go.transform.TransformPoint(new Vector3(0f, -0.14f, 0f));
            rt.YawDeg = (float)f.yawDeg;

            MakeWorldLabel(go.transform, "LuminaireLabel",
                new Vector3(0f, -0.35f, 0f),
                "Svítidlo " + f.spawnId,
                new Color(1f, 0.92f, 0.55f), 0.032f);

            var lumSt = new LuminaireVisualState
            {
                SpawnId = f.spawnId,
                LampBarRenderer = lampBar.GetComponent<MeshRenderer>()
            };
            _luminairesBySpawnId[f.spawnId] = lumSt;

            // Check if a light relay is mounted inside
            if (mountByParent.TryGetValue(f.spawnId, out var children))
            {
                for (int c = 0; c < children.Count; c++)
                {
                    var m = children[c];
                    if (string.Equals(m.family, "light", StringComparison.OrdinalIgnoreCase)
                        && unitById.TryGetValue(m.unitId, out var u))
                    {
                        UpdateLuminaireFromRelay(lumSt, u);
                        break;
                    }
                }
            }
        }

        void BuildTouchAnchorVisual(WorkshopFixtureDescriptor f)
        {
            var go = new GameObject("TouchAnchor_" + f.spawnId);
            go.transform.SetParent(_root.transform, false);
            go.transform.position = new Vector3((float)f.x, (float)f.y, (float)f.z);
            go.transform.rotation = Quaternion.Euler(0f, (float)f.yawDeg, 0f);
            _spawned.Add(go);

            MakeBox(go.transform, "WallBackplate", new Vector3(0f, 0f, 0.02f), new Vector3(0.28f, 0.28f, 0.04f), _matFrame, false);
            MakeBox(go.transform, "TouchBezel", new Vector3(0f, 0f, 0.05f), new Vector3(0.20f, 0.20f, 0.03f), _matTouchPlate, false);

            WorkshopAnchorDef touchAnchor = f.anchors != null && f.anchors.Length > 0 ? f.anchors[0] : null;
            string anchorId = touchAnchor != null ? touchAnchor.anchorId : (f.spawnId + ":touch");
            var trigGo = new GameObject("AnchorCollider_" + anchorId);
            trigGo.transform.SetParent(go.transform, false);
            trigGo.transform.localPosition = new Vector3(0f, 0f, 0.04f);
            var bc = trigGo.AddComponent<BoxCollider>();
            bc.isTrigger = true;
            bc.size = new Vector3(0.36f, 0.36f, 0.16f);
            var rt = trigGo.AddComponent<WorkshopRaycastTarget>();
            rt.TargetKind = "anchor";
            rt.AnchorId = anchorId;
            rt.AnchorKind = "wall_touch";
            rt.ParentSpawnId = f.spawnId;
            rt.AnchorPosition = new Vector3((float)f.x, (float)f.y, (float)f.z);
            rt.YawDeg = (float)f.yawDeg;

            MakeWorldLabel(go.transform, "TouchLabel",
                new Vector3(0f, 0.22f, 0.06f),
                "Kotva dotyku " + f.spawnId,
                new Color(0.55f, 0.85f, 1f), 0.024f);
        }

        void SyncAllTelemetry()
        {
            if (Zonio == null) return;
            var unitById = new Dictionary<string, ZonioUnitDescriptor>(StringComparer.Ordinal);
            for (int i = 0; i < Zonio.Units.Count; i++)
            {
                var u = Zonio.Units[i];
                if (u != null && !string.IsNullOrEmpty(u.unitId)) unitById[u.unitId] = u;
            }

            foreach (var kv in _blindsByUnitId)
            {
                if (unitById.TryGetValue(kv.Key, out var u))
                {
                    ApplyBlindTelemetry(kv.Value, u);
                }
            }

            var mounts = Zonio.CurrentMounts;
            if (mounts != null && mounts.unitMounts != null)
            {
                for (int i = 0; i < mounts.unitMounts.Length; i++)
                {
                    var m = mounts.unitMounts[i];
                    if (m != null && !string.IsNullOrEmpty(m.parentSpawnId)
                        && _luminairesBySpawnId.TryGetValue(m.parentSpawnId, out var lum)
                        && unitById.TryGetValue(m.unitId, out var u))
                    {
                        UpdateLuminaireFromRelay(lum, u);
                    }
                }
            }
        }

        static void ApplyBlindTelemetry(BlindVisualState st, ZonioUnitDescriptor u)
        {
            float pos = st.ConfirmedPos;
            float target = st.ConfirmedTarget;
            string motion = "IDLE";
            float travelMs = st.TravelMs > 0f ? st.TravelMs : 15000f;
            bool hasPos = false;

            if (u.values != null)
            {
                for (int i = 0; i < u.values.Length; i++)
                {
                    var m = u.values[i];
                    if (m == null) continue;
                    if (string.Equals(m.key, "position", StringComparison.Ordinal) && m.hasNum)
                    {
                        pos = Mathf.Clamp((float)m.numValue, 0f, 100f);
                        hasPos = true;
                    }
                    else if (string.Equals(m.key, "target", StringComparison.Ordinal) && m.hasNum)
                    {
                        target = Mathf.Clamp((float)m.numValue, 0f, 100f);
                    }
                    else if (string.Equals(m.key, "motion", StringComparison.Ordinal))
                    {
                        motion = string.IsNullOrEmpty(m.textValue) ? "IDLE" : m.textValue;
                    }
                    else if (string.Equals(m.key, "travel_ms", StringComparison.Ordinal) && m.hasNum && m.numValue >= 100.0)
                    {
                        travelMs = (float)m.numValue;
                    }
                }
            }

            if (!hasPos && u.actuators != null)
            {
                for (int i = 0; i < u.actuators.Length; i++)
                {
                    var a = u.actuators[i];
                    if (a != null && string.Equals(a.id, "blind", StringComparison.Ordinal) && a.hasLevel)
                    {
                        pos = Mathf.Clamp((float)a.level, 0f, 100f);
                        hasPos = true;
                        if (!string.IsNullOrEmpty(a.state)) motion = a.state;
                    }
                }
            }

            string q = string.IsNullOrEmpty(u.telemetryQuality) ? ZonioTelemetryQuality.Stale : u.telemetryQuality;
            bool unhealthy = string.Equals(u.lifecycleState, "removed", StringComparison.OrdinalIgnoreCase)
                || string.Equals(u.lifecycleState, "fault", StringComparison.OrdinalIgnoreCase)
                || string.Equals(u.lifecycleState, "offline", StringComparison.OrdinalIgnoreCase)
                || !string.Equals(q, ZonioTelemetryQuality.Ok, StringComparison.Ordinal);

            string sig = string.Format(CultureInfo.InvariantCulture, "{0:F1}|{1:F1}|{2}|{3}|{4}|{5}",
                pos, target, motion, q, u.lifecycleState, u.lastTelemetryUtc);
            if (!string.Equals(sig, st.LastSampleSignature, StringComparison.Ordinal))
            {
                st.LastSampleSignature = sig;
                st.ConfirmedPos = pos;
                st.ConfirmedTarget = target;
                st.ConfirmedMotion = motion;
                st.Quality = q;
                st.TravelMs = travelMs;
                st.SampleTime = Time.realtimeSinceStartup;
                st.StoppedOrStale = unhealthy || string.Equals(motion, "IDLE", StringComparison.OrdinalIgnoreCase);

                if (hasPos && !unhealthy && string.Equals(motion, "IDLE", StringComparison.OrdinalIgnoreCase))
                {
                    if (!DisableBlindStopForOracle)
                    {
                        st.VisualPos = pos;
                    }
                }
                else if (hasPos && st.LastLoggedPos < -100f)
                {
                    st.VisualPos = pos;
                }

                if (Mathf.Abs(st.ConfirmedPos - st.LastLoggedPos) >= 1f || !string.Equals(st.ConfirmedMotion, st.LastLoggedMotion, StringComparison.Ordinal))
                {
                    st.LastLoggedPos = st.ConfirmedPos;
                    st.LastLoggedMotion = st.ConfirmedMotion;
                    WorkshopUiLog.Info("ui",
                        "blind model unit=" + st.UnitId + " parent=" + st.ParentSpawnId
                        + " pos=" + st.ConfirmedPos.ToString("F0", CultureInfo.InvariantCulture)
                        + " target=" + st.ConfirmedTarget.ToString("F0", CultureInfo.InvariantCulture)
                        + " motion=" + st.ConfirmedMotion
                        + " quality=" + st.Quality);
                }
            }
        }

        void AnimateBlinds()
        {
            float now = Time.realtimeSinceStartup;
            foreach (var kv in _blindsByUnitId)
            {
                var st = kv.Value;
                if (st.CurtainTransform == null) continue;

                if (DisableBlindStopForOracle)
                {
                    // Mutant: ignores IDLE/STOP and keeps closing toward 0%
                    st.VisualPos = Mathf.MoveTowards(st.VisualPos, 0f, 35f * Time.deltaTime);
                }
                else if (!st.StoppedOrStale && string.Equals(st.Quality, ZonioTelemetryQuality.Ok, StringComparison.Ordinal))
                {
                    float travelSec = Mathf.Max(0.2f, st.TravelMs / 1000f);
                    float elapsed = Mathf.Max(0f, now - st.SampleTime);
                    if (elapsed > travelSec + 3.0f)
                    {
                        // Lost confirmation while moving -> stop pretending movement
                        st.StoppedOrStale = true;
                    }
                    else if (string.Equals(st.ConfirmedMotion, "CLOSING", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(st.ConfirmedMotion, "OPENING", StringComparison.OrdinalIgnoreCase))
                    {
                        float ratePerSec = 100f / travelSec;
                        float projected = Mathf.MoveTowards(st.ConfirmedPos, st.ConfirmedTarget, ratePerSec * elapsed);
                        st.VisualPos = projected;
                    }
                }

                ApplyBlindCurtainGeometry(st);
            }
        }

        void ApplyBlindCurtainGeometry(BlindVisualState st)
        {
            if (st.CurtainTransform != null)
            {
                // 0% = closed (full curtain height), 100% = open (compact stack at top)
                float closedFraction = Mathf.Clamp01((100f - st.VisualPos) / 100f);
                float curtainH = Mathf.Max(0.10f, closedFraction * st.Height);
                st.CurtainTransform.localScale = new Vector3(1f, curtainH, 1f);
            }
            if (st.CurtainRenderer != null)
            {
                bool staleOrFault = !string.Equals(st.Quality, ZonioTelemetryQuality.Ok, StringComparison.Ordinal) && st.LastLoggedPos > -100f;
                st.CurtainRenderer.sharedMaterial = staleOrFault ? _matBlindSlatStale : _matBlindSlat;
            }
            if (st.LabelMesh != null)
            {
                string id = string.IsNullOrEmpty(st.SpawnId) ? st.UnitId : st.SpawnId;
                st.LabelMesh.text = "Žaluzie " + id + "\npos=" + st.VisualPos.ToString("F0", CultureInfo.InvariantCulture)
                    + "% target=" + st.ConfirmedTarget.ToString("F0", CultureInfo.InvariantCulture)
                    + "% [" + st.ConfirmedMotion + " | " + st.Quality + "]";
            }
        }

        void UpdateLuminaireFromRelay(LuminaireVisualState lum, ZonioUnitDescriptor u)
        {
            if (lum.LampBarRenderer == null) return;
            bool on = false;
            if (string.Equals(u.telemetryQuality, ZonioTelemetryQuality.Ok, StringComparison.Ordinal) && u.values != null)
            {
                for (int i = 0; i < u.values.Length; i++)
                {
                    if (string.Equals(u.values[i].key, "relay", StringComparison.Ordinal)
                        && string.Equals(u.values[i].textValue, "ON", StringComparison.OrdinalIgnoreCase))
                    {
                        on = true;
                        break;
                    }
                }
            }
            lum.LampBarRenderer.sharedMaterial = on ? _matLampOn : _matLampOff;
            if (on != lum.LastLit)
            {
                lum.LastLit = on;
                WorkshopUiLog.Info("ui", "luminaire " + lum.SpawnId + " relay=" + (on ? "ON" : "OFF"));
            }
        }

        static string ShortOpeningLabel(string openingId)
        {
            if (string.IsNullOrEmpty(openingId)) return "-";
            int idx = openingId.IndexOf(":opening:", StringComparison.Ordinal);
            return idx >= 0 ? openingId.Substring(idx + 9) : openingId;
        }

        TextMesh MakeWorldLabel(Transform parent, string name, Vector3 localPos, string text, Color color, float charSize)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            var tm = go.AddComponent<TextMesh>();
            tm.font = _font;
            tm.fontSize = 28;
            tm.characterSize = charSize;
            tm.anchor = TextAnchor.MiddleCenter;
            tm.alignment = TextAlignment.Center;
            tm.color = color;
            tm.text = text;
            return tm;
        }

        static GameObject MakeBox(Transform parent, string name, Vector3 localPos, Vector3 scale, Material mat, bool keepCollider)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localScale = scale;
            var mr = go.GetComponent<MeshRenderer>();
            if (mr != null)
            {
                mr.sharedMaterial = mat;
                mr.shadowCastingMode = ShadowCastingMode.Off;
                mr.receiveShadows = false;
            }
            if (!keepCollider)
            {
                var col = go.GetComponent<Collider>();
                if (col != null) Destroy(col);
            }
            return go;
        }

        static Material MakeMat(Shader s, Color c, float smoothness, float metallic)
        {
            var m = new Material(s);
            m.SetColor("_BaseColor", c);
            m.SetColor("_Color", c);
            m.SetFloat("_Smoothness", smoothness);
            m.SetFloat("_Metallic", metallic);
            return m;
        }

        static Material MakeTransparentMat(Shader s, Color c)
        {
            var m = new Material(s);
            m.SetColor("_BaseColor", c);
            m.SetColor("_Color", c);
            m.SetFloat("_Surface", 1f);
            m.SetFloat("_Smoothness", 0.9f);
            m.SetOverrideTag("RenderType", "Transparent");
            m.renderQueue = (int)RenderQueue.Transparent;
            return m;
        }

        static void DestroyMat(Material m)
        {
            if (m != null) Destroy(m);
        }
    }
}
