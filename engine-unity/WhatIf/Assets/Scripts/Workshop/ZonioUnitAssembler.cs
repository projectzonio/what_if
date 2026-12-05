using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;

namespace WhatIf.Workshop.Client
{
    /// <summary>
    /// 3D visualizer for Reality 1 Zonio units and links on the current floor (WI-040, WI-052).
    /// Uses pre-allocated shared materials/meshes via ZonioBoardMeshBuilder and rebuilds only when
    /// UnitsVersion, BoardCatalogVersion, or CurrentIndex changes.
    /// Hidden in Reality 2 (Zonio.Reality1Enabled == false).
    /// </summary>
    public sealed class ZonioUnitAssembler : MonoBehaviour
    {
        public WorkshopBootstrap Boot;
        public ZonioWorkshopClient Zonio;
        public Shader LitShader;

        public int ActiveUnitVisualCount { get; private set; }
        public int ActiveLinkVisualCount { get; private set; }
        public int ActiveDupontWireCount { get; private set; }

        GameObject _root;
        ZonioBoardMeshBuilder _builder;
        ZonioDupontWireRenderer _wireRenderer;
        Material _matRemoved;
        Material _matLinkOk;
        Material _matLinkErr;
        Font _font;

        int _lastUnitsVersion = -1;
        int _lastTelemetryVersion = -1;
        int _lastCatalogVersion = -1;
        int _lastMountsVersion = -1;
        int _lastFloorIndex = int.MinValue;

        readonly List<GameObject> _spawned = new List<GameObject>();

        // WI-065: the label of a unit shows its telemetry. A telemetry message rewrites ONLY these texts (no board rebuild, no per-frame work).
        sealed class UnitLabel
        {
            public string UnitId;
            public TextMesh Mesh;
            public string BaseText;          // name + lifecycle + slot (changes only with a units delta, which rebuilds)
            public string LastText = "";
            public float LogDue;             // realtime of the next allowed UI log line for this label
            public bool LogPending;
        }
        readonly List<UnitLabel> _labels = new List<UnitLabel>();
        readonly StringBuilder _sb = new StringBuilder(160);
        const float LabelLogMinIntervalS = 1f;   // navrh, nezmereno: ambient_light publishes ~5x/s, one UI log line per label per second is enough for a reviewer

        /// <summary>Text currently shown on the label of <paramref name="unitId"/> (lines joined by a newline); false when the unit has no label on this floor.</summary>
        public bool TryGetLabelText(string unitId, out string text)
        {
            for (int i = 0; i < _labels.Count; i++)
            {
                if (string.Equals(_labels[i].UnitId, unitId, StringComparison.Ordinal)) { text = _labels[i].LastText; return true; }
            }
            text = "";
            return false;
        }
        readonly Dictionary<string, Vector3> _floorUnitPos = new Dictionary<string, Vector3>(StringComparer.Ordinal);
        readonly Dictionary<string, Vector3> _terminalPositions = new Dictionary<string, Vector3>(StringComparer.Ordinal);

        public bool TryGetTerminalPosition(string terminalUid, out Vector3 worldPos)
        {
            if (string.IsNullOrEmpty(terminalUid))
            {
                worldPos = default;
                return false;
            }
            return _terminalPositions.TryGetValue(terminalUid, out worldPos);
        }

        void Start()
        {
            Shader s = LitShader != null ? LitShader : Shader.Find("Universal Render Pipeline/Lit");
            _builder = new ZonioBoardMeshBuilder(s);
            _wireRenderer = new ZonioDupontWireRenderer(s);
            _matRemoved = MakeMat(s, new Color(0.38f, 0.40f, 0.44f));
            _matLinkOk = MakeMat(s, new Color(0.25f, 0.78f, 0.98f));
            _matLinkErr = MakeMat(s, new Color(0.95f, 0.35f, 0.20f));
            _font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

            _root = new GameObject("ZonioUnitAssembler");
            _root.transform.SetParent(transform, false);
            _root.SetActive(false);
        }

        void OnDestroy()
        {
            ClearVisuals();
            _wireRenderer?.Dispose();
            _wireRenderer = null;
            _builder?.Dispose();
            _builder = null;
            DestroyMat(_matRemoved);
            DestroyMat(_matLinkOk);
            DestroyMat(_matLinkErr);
        }

        void Update()
        {
            bool show = Zonio != null && Zonio.Reality1Enabled && Boot != null && Boot.Floor != null;
            if (_root != null && _root.activeSelf != show) _root.SetActive(show);
            if (!show) return;

            int floorIdx = Boot.CurrentIndex;
            if (Zonio.UnitsVersion != _lastUnitsVersion || Zonio.BoardCatalogVersion != _lastCatalogVersion || Zonio.MountsVersion != _lastMountsVersion || floorIdx != _lastFloorIndex)
            {
                _lastUnitsVersion = Zonio.UnitsVersion;
                _lastCatalogVersion = Zonio.BoardCatalogVersion;
                _lastMountsVersion = Zonio.MountsVersion;
                _lastFloorIndex = floorIdx;
                Rebuild(floorIdx);
                _lastTelemetryVersion = Zonio.TelemetryVersion;
            }
            else if (Zonio.TelemetryVersion != _lastTelemetryVersion)
            {
                _lastTelemetryVersion = Zonio.TelemetryVersion;
                RefreshLabels(false);
            }
            FlushLabelLog();
        }

        ZonioUnitDescriptor FindUnit(string unitId)
        {
            var units = Zonio.Units;
            for (int i = 0; i < units.Count; i++)
                if (units[i] != null && string.Equals(units[i].unitId, unitId, StringComparison.Ordinal)) return units[i];
            return null;
        }

        /// <summary>Rewrites the label texts whose telemetry changed. Allocates only when a label text really changes (event time), never per frame.</summary>
        void RefreshLabels(bool initial)
        {
            for (int i = 0; i < _labels.Count; i++)
            {
                var l = _labels[i];
                var u = FindUnit(l.UnitId);
                if (u == null || l.Mesh == null) continue;
                bool removed = string.Equals(u.lifecycleState, "removed", StringComparison.OrdinalIgnoreCase);
                _sb.Length = 0;
                _sb.Append(l.BaseText);
                string q = ZonioTelemetryText.QualityOf(u);
                if (!removed)
                {
                    _sb.Append('\n');
                    ZonioTelemetryText.AppendLabelBlock(_sb, u);
                }
                string text = _sb.ToString();
                if (string.Equals(text, l.LastText, StringComparison.Ordinal)) continue;
                l.LastText = text;
                l.Mesh.text = text;
                l.Mesh.color = removed ? new Color(0.7f, 0.7f, 0.7f) : (Color)ZonioTelemetryText.ColorOf(q);
                l.LogPending = true;
                if (initial) l.LogDue = 0f;
            }
        }

        // One UI log line per label text change, at most one per second per label, but the LAST change is never lost (the oracle reads the log).
        void FlushLabelLog()
        {
            for (int i = 0; i < _labels.Count; i++)
            {
                var l = _labels[i];
                if (!l.LogPending || Time.realtimeSinceStartup < l.LogDue) continue;
                l.LogPending = false;
                l.LogDue = Time.realtimeSinceStartup + LabelLogMinIntervalS;
                WorkshopUiLog.Info("ui", "unit label " + l.UnitId + ": " + l.LastText.Replace("\n", " | "));
            }
        }

        void ClearVisuals()
        {
            for (int i = 0; i < _spawned.Count; i++)
            {
                if (_spawned[i] != null) Destroy(_spawned[i]);
            }
            _spawned.Clear();
            _labels.Clear();
            _floorUnitPos.Clear();
            _terminalPositions.Clear();
            ActiveUnitVisualCount = 0;
            ActiveLinkVisualCount = 0;
            ActiveDupontWireCount = 0;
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

        static Vector3 ResolveUnitPosition(ZonioUnitDescriptor u, FloorDef floor, bool ignoreSlot, out SlotDef matchedSlot, out bool insideSlot)
        {
            const double EdgeMarginM = 0.5; // návrh, nezměřeno: clearance from slot edges/columns
            matchedSlot = FindSlot(floor, u.placement.slotId);
            Vector3 rawPos = new Vector3((float)u.placement.x, (float)u.placement.y, (float)u.placement.z);
            Vector3 pos;
            if (ignoreSlot || matchedSlot == null)
            {
                pos = rawPos;
            }
            else
            {
                bool hasInterior = matchedSlot.width > EdgeMarginM * 2.0 && matchedSlot.depth > EdgeMarginM * 2.0;
                bool rawInInterior = hasInterior
                    && u.placement.x >= matchedSlot.x + EdgeMarginM && u.placement.x <= matchedSlot.x + matchedSlot.width - EdgeMarginM
                    && u.placement.z >= matchedSlot.z + EdgeMarginM && u.placement.z <= matchedSlot.z + matchedSlot.depth - EdgeMarginM;
                pos = rawInInterior
                    ? new Vector3((float)u.placement.x, (float)floor.elevation, (float)u.placement.z)
                    : new Vector3((float)(matchedSlot.x + matchedSlot.width * 0.5), (float)floor.elevation, (float)(matchedSlot.z + matchedSlot.depth * 0.5));
            }
            insideSlot = matchedSlot != null
                && pos.x > matchedSlot.x && pos.x < matchedSlot.x + matchedSlot.width
                && pos.z > matchedSlot.z && pos.z < matchedSlot.z + matchedSlot.depth;
            return pos;
        }

        void Rebuild(int floorIndex)
        {
            ClearVisuals();
            if (_root == null || Zonio == null) return;

            bool ignoreSlotMutant = string.Equals(Environment.GetEnvironmentVariable("WHATIF_ORACLE_MUTANT"), "placement-ignore-slot", StringComparison.Ordinal);
            if (ignoreSlotMutant)
            {
                WorkshopUiLog.Warn("oracle", "MUTANT placement-ignore-slot active");
            }
            FloorDef floor = Boot != null ? Boot.Floor : null;

            var units = Zonio.Units;
            for (int i = 0; i < units.Count; i++)
            {
                var u = units[i];
                if (u == null || u.placement == null || u.placement.floorIndex != floorIndex) continue;
                if (string.Equals(u.placementState, "held", StringComparison.OrdinalIgnoreCase)) continue;

                WorkshopUnitMountLink mountLink = null;
                WorkshopAnchorDef mountAnchor = null;
                if (Zonio.TryGetUnitMount(u.unitId, out mountLink) && mountLink != null && !string.IsNullOrEmpty(mountLink.mountId))
                {
                    mountAnchor = Zonio.FindAnchor(mountLink.mountId);
                }

                Vector3 pos;
                Quaternion rot;
                SlotDef matchedSlot = null;
                bool insideSlot = false;
                if (mountAnchor != null)
                {
                    pos = new Vector3((float)mountAnchor.x, (float)mountAnchor.y, (float)mountAnchor.z);
                    rot = Quaternion.Euler(0f, (float)mountAnchor.yawDeg, 0f);
                }
                else
                {
                    pos = ResolveUnitPosition(u, floor, ignoreSlotMutant, out matchedSlot, out insideSlot);
                    rot = Quaternion.Euler(0f, (float)u.placement.yawDeg, 0f);
                }
                bool isRemoved = string.Equals(u.lifecycleState, "removed", StringComparison.OrdinalIgnoreCase);

                var unitGo = new GameObject("Unit_" + u.unitId);
                unitGo.transform.SetParent(_root.transform, false);
                unitGo.transform.position = pos;
                unitGo.transform.rotation = rot;
                _spawned.Add(unitGo);

                if (isRemoved)
                {
                    MakeBox(unitGo.transform, "RemovedPad", new Vector3(0f, 0.08f, 0f), new Vector3(0.9f, 0.16f, 0.9f), _matRemoved);
                }
                else
                {
                    Transform buildTarget = unitGo.transform;
                    if (mountAnchor != null)
                    {
                        var mountContainer = new GameObject("MountedBoard");
                        mountContainer.transform.SetParent(unitGo.transform, false);
                        mountContainer.transform.localScale = new Vector3(0.45f, 0.45f, 0.45f);
                        if (string.Equals(mountAnchor.anchorKind, "luminaire_relay", StringComparison.Ordinal))
                        {
                            mountContainer.transform.localPosition = new Vector3(-0.30f, -0.02f, 0f);
                        }
                        buildTarget = mountContainer.transform;
                    }
                    _builder?.BuildUnit(u, Zonio.BoardCatalog, buildTarget, _terminalPositions);
                    _floorUnitPos[u.unitId] = pos;
                    if (mountAnchor != null && mountLink != null)
                    {
                        WorkshopUiLog.Info("ui",
                            "unit mount " + u.unitId + " family=" + u.family
                            + " mount=" + mountLink.mountId + " parent=" + mountLink.parentSpawnId
                            + (string.IsNullOrEmpty(mountLink.openingId) ? "" : " opening=" + mountLink.openingId));
                    }
                    else if (matchedSlot != null)
                    {
                        WorkshopUiLog.Info("ui",
                            "unit pos " + u.unitId + " slot=" + matchedSlot.id
                            + " pos=(" + pos.x.ToString("F2", CultureInfo.InvariantCulture) + "," + pos.y.ToString("F2", CultureInfo.InvariantCulture) + "," + pos.z.ToString("F2", CultureInfo.InvariantCulture) + ")"
                            + " slotRect=[" + matchedSlot.x.ToString("F2", CultureInfo.InvariantCulture) + ".." + (matchedSlot.x + matchedSlot.width).ToString("F2", CultureInfo.InvariantCulture)
                            + "," + matchedSlot.z.ToString("F2", CultureInfo.InvariantCulture) + ".." + (matchedSlot.z + matchedSlot.depth).ToString("F2", CultureInfo.InvariantCulture) + "]"
                            + " inside=" + (insideSlot ? "true" : "false"));
                    }
                }

                var lblGo = new GameObject("Label");
                lblGo.transform.SetParent(unitGo.transform, false);
                lblGo.transform.localPosition = new Vector3(0f, isRemoved ? 0.45f : (mountAnchor != null ? -0.45f : 0.72f), 0f);
                var tm = lblGo.AddComponent<TextMesh>();
                tm.font = _font;
                tm.fontSize = 32;
                tm.characterSize = mountAnchor != null ? 0.032f : 0.045f;
                tm.anchor = TextAnchor.LowerCenter;      // grows upwards when telemetry lines are added
                tm.alignment = TextAlignment.Center;
                tm.color = isRemoved ? new Color(0.7f, 0.7f, 0.7f) : Color.white;
                string label = string.IsNullOrEmpty(u.displayLabel) ? u.family : u.displayLabel;
                string placeLabel = mountAnchor != null ? mountAnchor.anchorId : (u.placement.slotId ?? "");
                string baseText = label + "\n[" + (u.lifecycleState ?? "") + "] " + placeLabel;
                tm.text = baseText;
                _labels.Add(new UnitLabel { UnitId = u.unitId, Mesh = tm, BaseText = baseText, LastText = baseText });

                ActiveUnitVisualCount++;
            }

            RefreshLabels(true);

            var links = Zonio.Links;
            for (int i = 0; i < links.Count; i++)
            {
                var l = links[i];
                if (l == null || string.IsNullOrEmpty(l.sourceUnitId) || string.IsNullOrEmpty(l.targetUnitId)) continue;
                if (!_floorUnitPos.TryGetValue(l.sourceUnitId, out var pA) || !_floorUnitPos.TryGetValue(l.targetUnitId, out var pB)) continue;

                Vector3 a = pA + new Vector3(0f, 0.25f, 0f);
                Vector3 b = pB + new Vector3(0f, 0.25f, 0f);
                Vector3 delta = b - a;
                float dist = delta.magnitude;
                if (dist < 0.05f) continue;

                bool isErr = string.Equals(l.state, "error", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(l.state, "fault", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(l.state, "rejected", StringComparison.OrdinalIgnoreCase);

                var linkGo = GameObject.CreatePrimitive(PrimitiveType.Cube);
                linkGo.name = "Link_" + l.linkId;
                linkGo.transform.SetParent(_root.transform, false);
                linkGo.transform.position = (a + b) * 0.5f;
                linkGo.transform.rotation = Quaternion.LookRotation(delta.normalized);
                linkGo.transform.localScale = new Vector3(0.08f, 0.08f, dist);
                var mr = linkGo.GetComponent<MeshRenderer>();
                mr.sharedMaterial = isErr ? _matLinkErr : _matLinkOk;
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                var col = linkGo.GetComponent<Collider>();
                if (col != null) Destroy(col);
                _spawned.Add(linkGo);
                ActiveLinkVisualCount++;
            }

            if (_wireRenderer != null)
            {
                ActiveDupontWireCount = _wireRenderer.BuildWiresForFloor(units, links, Zonio.BoardCatalog, floorIndex, this, _root.transform, _spawned);
            }
        }

        static void MakeBox(Transform parent, string name, Vector3 localPos, Vector3 scale, Material mat)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localScale = scale;
            var mr = go.GetComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            var col = go.GetComponent<Collider>();
            if (col != null) Destroy(col);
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
