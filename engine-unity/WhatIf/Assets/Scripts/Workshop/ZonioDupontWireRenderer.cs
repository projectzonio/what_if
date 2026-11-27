using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace WhatIf.Workshop.Client
{
    /// <summary>
    /// Procedural 3D renderer for Reality 1 Dupont jumper wires (DupontWireSpec) with M/F housings
    /// and signal-based color coding (WI-053). Uses pre-allocated shared meshes and materials with
    /// zero per-frame allocations and zero Colliders.
    /// All physical wire dimensions (segments, radiusMm, archHeightMm, housing size) are provisional ("návrh, nezměřeno").
    /// </summary>
    public sealed class ZonioDupontWireRenderer : IDisposable
    {
        // návrh, nezměřeno: provisional wire geometry constants.
        public const int DefaultSegments = 10;
        public const float DefaultRadiusMm = 0.65f;
        public const float DefaultArchHeightMm = 12.0f;
        const float InterUnitMinArchMm = 18.0f;
        const float InterUnitMaxArchMm = 48.0f;
        const float HousingWidthMm = 2.54f;
        const float HousingLengthMm = 10.0f;
        const float MalePinRadiusMm = 0.32f;
        const float MalePinLengthMm = 6.0f;

        readonly Mesh _unitCubeMesh;
        readonly Mesh _unitCylinderMesh;

        readonly Material _matHousing;
        readonly Material _matGoldPin;
        readonly Material _matPowerRed;
        readonly Material _matGndBlack;
        readonly Material _matI2cYellow;
        readonly Material _matI2cGreen;
        readonly Material _matPwmOrange;
        readonly Material _matGpioBlue;
        readonly Material _matFallbackWhite;

        readonly Dictionary<string, ZonioUnitDescriptor> _activeFloorUnits = new Dictionary<string, ZonioUnitDescriptor>(StringComparer.Ordinal);
        readonly List<DupontWireSpec> _wireSpecs = new List<DupontWireSpec>(64);

        public ZonioDupontWireRenderer(Shader litShader)
        {
            Shader s = litShader != null ? litShader : Shader.Find("Universal Render Pipeline/Lit");
            _unitCubeMesh = CreateUnitCubeMesh();
            _unitCylinderMesh = CreateUnitCylinderMesh(8);

            _matHousing = MakeMat(s, new Color(0.08f, 0.08f, 0.10f), 0.25f, 0.0f);
            _matGoldPin = MakeMat(s, new Color(0.88f, 0.72f, 0.24f), 0.80f, 0.90f);
            _matPowerRed = MakeMat(s, new Color(0.90f, 0.22f, 0.21f), 0.30f, 0.0f);
            _matGndBlack = MakeMat(s, new Color(0.11f, 0.11f, 0.12f), 0.25f, 0.0f);
            _matI2cYellow = MakeMat(s, new Color(0.99f, 0.85f, 0.21f), 0.30f, 0.0f);
            _matI2cGreen = MakeMat(s, new Color(0.26f, 0.63f, 0.28f), 0.30f, 0.0f);
            _matPwmOrange = MakeMat(s, new Color(0.98f, 0.55f, 0.00f), 0.30f, 0.0f);
            _matGpioBlue = MakeMat(s, new Color(0.12f, 0.53f, 0.90f), 0.30f, 0.0f);
            _matFallbackWhite = MakeMat(s, new Color(0.95f, 0.95f, 0.95f), 0.30f, 0.0f);
        }

        public void Dispose()
        {
            DestroyObj(_unitCubeMesh);
            DestroyObj(_unitCylinderMesh);
            DestroyObj(_matHousing);
            DestroyObj(_matGoldPin);
            DestroyObj(_matPowerRed);
            DestroyObj(_matGndBlack);
            DestroyObj(_matI2cYellow);
            DestroyObj(_matI2cGreen);
            DestroyObj(_matPwmOrange);
            DestroyObj(_matGpioBlue);
            DestroyObj(_matFallbackWhite);
        }

        /// <summary>
        /// Generates and renders deterministic DupontWireSpec arcs for all active units on <paramref name="floorIndex"/>
        /// (internal board-to-module/protoboard wiring) and inter-unit ZonioUnitLinkDef connections.
        /// Returns the number of rendered Dupont wires.
        /// </summary>
        public int BuildWiresForFloor(
            IReadOnlyList<ZonioUnitDescriptor> units,
            IReadOnlyList<ZonioUnitLinkDef> links,
            ZonioBoardCatalogResponse catalog,
            int floorIndex,
            ZonioUnitAssembler assembler,
            Transform parent,
            List<GameObject> spawnedOut)
        {
            if (units == null || catalog == null || assembler == null || parent == null) return 0;

            _activeFloorUnits.Clear();
            _wireSpecs.Clear();

            for (int i = 0; i < units.Count; i++)
            {
                var u = units[i];
                if (u == null || u.placement == null || u.placement.floorIndex != floorIndex) continue;
                if (string.Equals(u.lifecycleState, "removed", StringComparison.OrdinalIgnoreCase)) continue;
                if (!string.IsNullOrEmpty(u.unitId))
                {
                    _activeFloorUnits[u.unitId] = u;
                }
                CollectInternalUnitWires(u, catalog, assembler, _wireSpecs);
            }

            if (links != null)
            {
                for (int i = 0; i < links.Count; i++)
                {
                    var l = links[i];
                    if (l == null || string.IsNullOrEmpty(l.sourceUnitId) || string.IsNullOrEmpty(l.targetUnitId)) continue;
                    if (string.Equals(l.state, "removed", StringComparison.OrdinalIgnoreCase)) continue;
                    if (!_activeFloorUnits.TryGetValue(l.sourceUnitId, out var srcUnit)) continue;
                    if (!_activeFloorUnits.TryGetValue(l.targetUnitId, out var dstUnit)) continue;

                    CollectInterUnitLinkWires(l, srcUnit, dstUnit, catalog, assembler, _wireSpecs);
                }
            }

            int rendered = 0;
            for (int i = 0; i < _wireSpecs.Count; i++)
            {
                var spec = _wireSpecs[i];
                if (!assembler.TryGetTerminalPosition(spec.sourceTerminalUid, out var p0)) continue;
                if (!assembler.TryGetTerminalPosition(spec.targetTerminalUid, out var p2)) continue;
                if ((p2 - p0).sqrMagnitude < 1e-7f) continue;

                var wireGo = RenderWire(spec, p0, p2, parent);
                if (wireGo != null)
                {
                    spawnedOut?.Add(wireGo);
                    rendered++;
                }
            }

            return rendered;
        }

        static void CollectInternalUnitWires(
            ZonioUnitDescriptor unit,
            ZonioBoardCatalogResponse catalog,
            ZonioUnitAssembler assembler,
            List<DupontWireSpec> wiresOut)
        {
            var binding = FindBinding(catalog, unit.family);
            if (binding == null) return;
            var board = FindBoard(catalog, binding.boardId);
            if (board == null || board.pins == null || board.pins.Length == 0) return;

            int wireIdx = 0;
            int modCount = binding.moduleIds != null ? binding.moduleIds.Length : 0;
            for (int m = 0; m < modCount; m++)
            {
                var mod = FindModule(catalog, binding.moduleIds[m]);
                if (mod == null || mod.pins == null) continue;

                for (int p = 0; p < mod.pins.Length; p++)
                {
                    var mp = mod.pins[p];
                    if (mp == null || string.IsNullOrEmpty(mp.pinId)) continue;

                    string modUid = unit.unitId + ":" + mod.moduleId + ":pin:" + mp.pinId;
                    if (!assembler.TryGetTerminalPosition(modUid, out _)) continue;

                    var bp = MatchBoardPinForModulePin(board.pins, mp);
                    if (bp == null) continue;

                    string boardUid = unit.unitId + ":pin:" + bp.pinId;
                    if (!assembler.TryGetTerminalPosition(boardUid, out _)) continue;

                    wiresOut.Add(new DupontWireSpec
                    {
                        wireId = unit.unitId + "_w" + (++wireIdx),
                        sourceTerminalUid = boardUid,
                        targetTerminalUid = modUid,
                        sourceGender = OppositeGender(bp.gender),
                        targetGender = OppositeGender(mp.gender),
                        colorHex = ColorHexForSignal(mp.poleRole, mp.pinId),
                        radiusMm = DefaultRadiusMm,
                        archHeightMm = DefaultArchHeightMm,
                        linkedZonioLinkId = ""
                    });
                }
            }

            var proto = FindProtoBoard(catalog, binding.protoId);
            if (proto != null && proto.holes != null && proto.holes.Length > 0)
            {
                for (int h = 0; h < proto.holes.Length; h++)
                {
                    var hole = proto.holes[h];
                    if (hole == null || string.IsNullOrEmpty(hole.pinId)) continue;
                    bool isPosRail = string.Equals(hole.pinId, "rail_top_pos", StringComparison.OrdinalIgnoreCase);
                    bool isNegRail = string.Equals(hole.pinId, "rail_top_neg", StringComparison.OrdinalIgnoreCase);
                    if (!isPosRail && !isNegRail) continue;

                    string holeUid = unit.unitId + ":" + proto.protoId + ":pin:" + hole.pinId;
                    if (!assembler.TryGetTerminalPosition(holeUid, out _)) continue;

                    TerminalPinSpec bp = isPosRail ? FindPowerPin(board.pins, 3.3) : FindGndPin(board.pins);
                    if (bp == null) continue;

                    string boardUid = unit.unitId + ":pin:" + bp.pinId;
                    if (!assembler.TryGetTerminalPosition(boardUid, out _)) continue;

                    wiresOut.Add(new DupontWireSpec
                    {
                        wireId = unit.unitId + "_proto_" + (++wireIdx),
                        sourceTerminalUid = boardUid,
                        targetTerminalUid = holeUid,
                        sourceGender = OppositeGender(bp.gender),
                        targetGender = OppositeGender(hole.gender),
                        colorHex = ColorHexForSignal(hole.poleRole, hole.pinId),
                        radiusMm = DefaultRadiusMm,
                        archHeightMm = DefaultArchHeightMm,
                        linkedZonioLinkId = ""
                    });
                }
            }
        }

        static void CollectInterUnitLinkWires(
            ZonioUnitLinkDef link,
            ZonioUnitDescriptor srcUnit,
            ZonioUnitDescriptor dstUnit,
            ZonioBoardCatalogResponse catalog,
            ZonioUnitAssembler assembler,
            List<DupontWireSpec> wiresOut)
        {
            var srcBinding = FindBinding(catalog, srcUnit.family);
            var dstBinding = FindBinding(catalog, dstUnit.family);
            var srcBoard = srcBinding != null ? FindBoard(catalog, srcBinding.boardId) : null;
            var dstBoard = dstBinding != null ? FindBoard(catalog, dstBinding.boardId) : null;
            if (srcBoard == null || dstBoard == null || srcBoard.pins == null || dstBoard.pins == null) return;

            var srcSig = FindInterUnitSignalPin(srcBoard.pins, true);
            var dstSig = FindInterUnitSignalPin(dstBoard.pins, false);
            if (srcSig != null && dstSig != null)
            {
                string srcUid = srcUnit.unitId + ":pin:" + srcSig.pinId;
                string dstUid = dstUnit.unitId + ":pin:" + dstSig.pinId;
                if (assembler.TryGetTerminalPosition(srcUid, out var pA) && assembler.TryGetTerminalPosition(dstUid, out var pB))
                {
                    float distMm = Vector3.Distance(pA, pB) / ZonioBoardMeshBuilder.MmToMeters;
                    float archMm = Mathf.Clamp(distMm * 0.25f, InterUnitMinArchMm, InterUnitMaxArchMm);
                    wiresOut.Add(new DupontWireSpec
                    {
                        wireId = "link_" + link.linkId + "_sig",
                        sourceTerminalUid = srcUid,
                        targetTerminalUid = dstUid,
                        sourceGender = OppositeGender(srcSig.gender),
                        targetGender = OppositeGender(dstSig.gender),
                        colorHex = ColorHexForSignal(srcSig.poleRole, srcSig.pinId),
                        radiusMm = DefaultRadiusMm,
                        archHeightMm = archMm,
                        linkedZonioLinkId = link.linkId ?? ""
                    });
                }
            }

            var srcGnd = FindGndPin(srcBoard.pins);
            var dstGnd = FindGndPin(dstBoard.pins);
            if (srcGnd != null && dstGnd != null)
            {
                string srcGndUid = srcUnit.unitId + ":pin:" + srcGnd.pinId;
                string dstGndUid = dstUnit.unitId + ":pin:" + dstGnd.pinId;
                if (assembler.TryGetTerminalPosition(srcGndUid, out var gA) && assembler.TryGetTerminalPosition(dstGndUid, out var gB))
                {
                    float distMm = Vector3.Distance(gA, gB) / ZonioBoardMeshBuilder.MmToMeters;
                    float archMm = Mathf.Clamp(distMm * 0.22f, InterUnitMinArchMm, InterUnitMaxArchMm);
                    wiresOut.Add(new DupontWireSpec
                    {
                        wireId = "link_" + link.linkId + "_gnd",
                        sourceTerminalUid = srcGndUid,
                        targetTerminalUid = dstGndUid,
                        sourceGender = OppositeGender(srcGnd.gender),
                        targetGender = OppositeGender(dstGnd.gender),
                        colorHex = "#1C1C1E",
                        radiusMm = DefaultRadiusMm,
                        archHeightMm = archMm,
                        linkedZonioLinkId = link.linkId ?? ""
                    });
                }
            }
        }

        GameObject RenderWire(DupontWireSpec spec, Vector3 p0, Vector3 p2, Transform parent)
        {
            var wireGo = new GameObject("DupontWire_" + spec.wireId);
            wireGo.transform.SetParent(parent, false);

            float archMeters = Mathf.Max(0.005f, spec.archHeightMm * ZonioBoardMeshBuilder.MmToMeters);
            Vector3 p1 = (p0 + p2) * 0.5f + new Vector3(0f, archMeters, 0f);
            float diameter = Mathf.Max(0.0005f, spec.radiusMm * 2f * ZonioBoardMeshBuilder.MmToMeters);
            Material wireMat = MaterialForColorHex(spec.colorHex);

            Vector3 prev = p0;
            for (int i = 1; i <= DefaultSegments; i++)
            {
                float t = (float)i / DefaultSegments;
                Vector3 next = EvalQuadBezier(p0, p1, p2, t);
                Vector3 delta = next - prev;
                float len = delta.magnitude;
                if (len > 1e-5f)
                {
                    var segGo = new GameObject("Seg_" + i);
                    segGo.transform.SetParent(wireGo.transform, false);
                    segGo.transform.position = (prev + next) * 0.5f;
                    segGo.transform.rotation = Quaternion.FromToRotation(Vector3.up, delta / len);
                    segGo.transform.localScale = new Vector3(diameter, len, diameter);
                    AttachMesh(segGo, _unitCylinderMesh, wireMat);
                }
                prev = next;
            }

            Vector3 startDir = (EvalQuadBezier(p0, p1, p2, 0.1f) - p0).normalized;
            if (startDir.sqrMagnitude < 1e-5f) startDir = Vector3.up;
            BuildConnector(wireGo.transform, "Conn_Src", p0, startDir, spec.sourceGender);

            Vector3 endDir = (EvalQuadBezier(p0, p1, p2, 0.9f) - p2).normalized;
            if (endDir.sqrMagnitude < 1e-5f) endDir = Vector3.up;
            BuildConnector(wireGo.transform, "Conn_Dst", p2, endDir, spec.targetGender);

            return wireGo;
        }

        void BuildConnector(Transform parent, string name, Vector3 tipWorld, Vector3 dirAway, string gender)
        {
            float w = HousingWidthMm * ZonioBoardMeshBuilder.MmToMeters;
            float l = HousingLengthMm * ZonioBoardMeshBuilder.MmToMeters;
            Quaternion rot = Quaternion.FromToRotation(Vector3.up, dirAway);

            var housingGo = new GameObject(name);
            housingGo.transform.SetParent(parent, false);
            housingGo.transform.position = tipWorld + dirAway * (l * 0.5f);
            housingGo.transform.rotation = rot;
            housingGo.transform.localScale = new Vector3(w, l, w);
            AttachMesh(housingGo, _unitCubeMesh, _matHousing);

            if (string.Equals(gender, "M", StringComparison.OrdinalIgnoreCase))
            {
                float pinD = MalePinRadiusMm * 2f * ZonioBoardMeshBuilder.MmToMeters;
                float pinL = MalePinLengthMm * ZonioBoardMeshBuilder.MmToMeters;
                var pinGo = new GameObject(name + "_Pin");
                pinGo.transform.SetParent(parent, false);
                pinGo.transform.position = tipWorld - dirAway * (pinL * 0.25f);
                pinGo.transform.rotation = rot;
                pinGo.transform.localScale = new Vector3(pinD, pinL, pinD);
                AttachMesh(pinGo, _unitCylinderMesh, _matGoldPin);
            }
        }

        static void AttachMesh(GameObject go, Mesh mesh, Material mat)
        {
            var mf = go.AddComponent<MeshFilter>();
            mf.sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = ShadowCastingMode.Off;
        }

        static Vector3 EvalQuadBezier(Vector3 p0, Vector3 p1, Vector3 p2, float t)
        {
            float u = 1f - t;
            return (u * u) * p0 + (2f * u * t) * p1 + (t * t) * p2;
        }

        static TerminalPinSpec MatchBoardPinForModulePin(TerminalPinSpec[] boardPins, TerminalPinSpec mp)
        {
            string id = (mp.pinId ?? "").ToLowerInvariant();
            if (string.Equals(mp.poleRole, "GND", StringComparison.OrdinalIgnoreCase) || id == "gnd")
            {
                return FindGndPin(boardPins);
            }
            if (string.Equals(mp.poleRole, "V+", StringComparison.OrdinalIgnoreCase) || id == "vcc")
            {
                return FindPowerPin(boardPins, mp.nominalVoltageV);
            }
            if (id == "sda" || id == "scl")
            {
                var i2c = FindPinByKeyword(boardPins, id);
                if (i2c != null) return i2c;
            }
            if (id == "tx") return FindPinByKeyword(boardPins, "rx") ?? FindFirstSignalPin(boardPins);
            if (id == "rx") return FindPinByKeyword(boardPins, "tx") ?? FindFirstSignalPin(boardPins);
            if (id == "de") return FindPinByKeyword(boardPins, "de") ?? FindFirstSignalPin(boardPins);
            if (id == "pwm_in" || id.StartsWith("pwm"))
            {
                var pwm = FindPinByRole(boardPins, "PWM") ?? FindPinByKeyword(boardPins, "pwm") ?? FindPinByKeyword(boardPins, "slot0");
                if (pwm != null) return pwm;
            }
            if (id == "tacho") return FindPinByKeyword(boardPins, "tacho") ?? FindFirstSignalPin(boardPins);
            if (id == "sig") return FindPinByKeyword(boardPins, "reed") ?? FindFirstSignalPin(boardPins);
            if (id == "in1") return FindPinByKeyword(boardPins, "rly") ?? FindPinByKeyword(boardPins, "relay") ?? FindPinByKeyword(boardPins, "bypass") ?? FindPinByKeyword(boardPins, "dn") ?? FindFirstSignalPin(boardPins);
            if (id == "in2") return FindPinByKeyword(boardPins, "heat") ?? FindPinByKeyword(boardPins, "up") ?? FindFirstSignalPin(boardPins, 1);
            if (id == "in3") return FindPinByKeyword(boardPins, "cool") ?? FindFirstSignalPin(boardPins, 2);

            return FindPinByKeyword(boardPins, id) ?? FindFirstSignalPin(boardPins);
        }

        static TerminalPinSpec FindInterUnitSignalPin(TerminalPinSpec[] pins, bool preferOutput)
        {
            var slot0 = FindPinByKeyword(pins, "slot0");
            if (slot0 != null) return slot0;
            var pwm = FindPinByRole(pins, "PWM");
            if (pwm != null) return pwm;
            var adc = FindPinByRole(pins, "ADC");
            if (!preferOutput && adc != null) return adc;
            return FindFirstSignalPin(pins);
        }

        static TerminalPinSpec FindGndPin(TerminalPinSpec[] pins)
        {
            for (int i = 0; i < pins.Length; i++)
            {
                var p = pins[i];
                if (p != null && (string.Equals(p.poleRole, "GND", StringComparison.OrdinalIgnoreCase) || string.Equals(p.pinId, "gnd", StringComparison.OrdinalIgnoreCase)))
                    return p;
            }
            return null;
        }

        static TerminalPinSpec FindPowerPin(TerminalPinSpec[] pins, double nominalV)
        {
            bool want5v = nominalV >= 4.5;
            TerminalPinSpec fallback = null;
            for (int i = 0; i < pins.Length; i++)
            {
                var p = pins[i];
                if (p == null || !string.Equals(p.poleRole, "V+", StringComparison.OrdinalIgnoreCase)) continue;
                if (fallback == null) fallback = p;
                if (want5v && p.nominalVoltageV >= 4.5) return p;
                if (!want5v && p.nominalVoltageV < 4.5) return p;
            }
            return fallback;
        }

        static TerminalPinSpec FindPinByRole(TerminalPinSpec[] pins, string role)
        {
            for (int i = 0; i < pins.Length; i++)
            {
                var p = pins[i];
                if (p != null && string.Equals(p.poleRole, role, StringComparison.OrdinalIgnoreCase)) return p;
            }
            return null;
        }

        static TerminalPinSpec FindPinByKeyword(TerminalPinSpec[] pins, string kw)
        {
            if (string.IsNullOrEmpty(kw)) return null;
            for (int i = 0; i < pins.Length; i++)
            {
                var p = pins[i];
                if (p == null) continue;
                if ((!string.IsNullOrEmpty(p.pinId) && p.pinId.IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0) ||
                    (!string.IsNullOrEmpty(p.label) && p.label.IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0))
                {
                    return p;
                }
            }
            return null;
        }

        static TerminalPinSpec FindFirstSignalPin(TerminalPinSpec[] pins, int skip = 0)
        {
            int seen = 0;
            for (int i = 0; i < pins.Length; i++)
            {
                var p = pins[i];
                if (p == null) continue;
                if (string.Equals(p.poleRole, "V+", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(p.poleRole, "GND", StringComparison.OrdinalIgnoreCase)) continue;
                if (seen == skip) return p;
                seen++;
            }
            return null;
        }

        static string OppositeGender(string pinGender)
        {
            return string.Equals(pinGender, "F", StringComparison.OrdinalIgnoreCase) ? "M" : "F";
        }

        static string ColorHexForSignal(string poleRole, string pinId)
        {
            string id = (pinId ?? "").ToLowerInvariant();
            if (string.Equals(poleRole, "V+", StringComparison.OrdinalIgnoreCase) || id == "vcc" || id == "3v3" || id == "5v" || id == "vin" || id == "vbus" || id.Contains("pos"))
                return "#E53935";
            if (string.Equals(poleRole, "GND", StringComparison.OrdinalIgnoreCase) || id == "gnd" || id.Contains("neg"))
                return "#1C1C1E";
            if (id.Contains("sda")) return "#FDD835";
            if (id.Contains("scl")) return "#43A047";
            if (string.Equals(poleRole, "PWM", StringComparison.OrdinalIgnoreCase) || id.Contains("pwm"))
                return "#FB8C00";
            if (string.Equals(poleRole, "SIG_D", StringComparison.OrdinalIgnoreCase) || string.Equals(poleRole, "ADC", StringComparison.OrdinalIgnoreCase) || string.Equals(poleRole, "SIG_A", StringComparison.OrdinalIgnoreCase))
                return "#1E88E5";
            return "#F5F5F5";
        }

        Material MaterialForColorHex(string hex)
        {
            if (string.Equals(hex, "#E53935", StringComparison.OrdinalIgnoreCase)) return _matPowerRed;
            if (string.Equals(hex, "#1C1C1E", StringComparison.OrdinalIgnoreCase)) return _matGndBlack;
            if (string.Equals(hex, "#FDD835", StringComparison.OrdinalIgnoreCase)) return _matI2cYellow;
            if (string.Equals(hex, "#43A047", StringComparison.OrdinalIgnoreCase)) return _matI2cGreen;
            if (string.Equals(hex, "#FB8C00", StringComparison.OrdinalIgnoreCase)) return _matPwmOrange;
            if (string.Equals(hex, "#1E88E5", StringComparison.OrdinalIgnoreCase)) return _matGpioBlue;
            return _matFallbackWhite;
        }

        static ZonioBoardFamilyBinding FindBinding(ZonioBoardCatalogResponse catalog, string familyId)
        {
            if (catalog == null || catalog.familyBindings == null || string.IsNullOrEmpty(familyId)) return null;
            for (int i = 0; i < catalog.familyBindings.Length; i++)
            {
                var b = catalog.familyBindings[i];
                if (b != null && string.Equals(b.familyId, familyId, StringComparison.OrdinalIgnoreCase)) return b;
            }
            return null;
        }

        static BoardModelSpec FindBoard(ZonioBoardCatalogResponse catalog, string boardId)
        {
            if (catalog == null || catalog.boards == null || string.IsNullOrEmpty(boardId)) return null;
            for (int i = 0; i < catalog.boards.Length; i++)
            {
                var b = catalog.boards[i];
                if (b != null && string.Equals(b.boardId, boardId, StringComparison.OrdinalIgnoreCase)) return b;
            }
            return null;
        }

        static PeripheralModuleSpec FindModule(ZonioBoardCatalogResponse catalog, string moduleId)
        {
            if (catalog == null || catalog.modules == null || string.IsNullOrEmpty(moduleId)) return null;
            for (int i = 0; i < catalog.modules.Length; i++)
            {
                var m = catalog.modules[i];
                if (m != null && string.Equals(m.moduleId, moduleId, StringComparison.OrdinalIgnoreCase)) return m;
            }
            return null;
        }

        static ProtoBoardSpec FindProtoBoard(ZonioBoardCatalogResponse catalog, string protoId)
        {
            if (catalog == null || catalog.protoBoards == null || string.IsNullOrEmpty(protoId)) return null;
            for (int i = 0; i < catalog.protoBoards.Length; i++)
            {
                var p = catalog.protoBoards[i];
                if (p != null && string.Equals(p.protoId, protoId, StringComparison.OrdinalIgnoreCase)) return p;
            }
            return null;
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

        static void DestroyObj(UnityEngine.Object obj)
        {
            if (obj != null) UnityEngine.Object.Destroy(obj);
        }

        static Mesh CreateUnitCubeMesh()
        {
            var mesh = new Mesh { name = "ZonioWireUnitCube" };
            Vector3[] v =
            {
                new Vector3(-0.5f, -0.5f,  0.5f), new Vector3( 0.5f, -0.5f,  0.5f), new Vector3( 0.5f,  0.5f,  0.5f), new Vector3(-0.5f,  0.5f,  0.5f),
                new Vector3( 0.5f, -0.5f, -0.5f), new Vector3(-0.5f, -0.5f, -0.5f), new Vector3(-0.5f,  0.5f, -0.5f), new Vector3( 0.5f,  0.5f, -0.5f),
                new Vector3(-0.5f,  0.5f,  0.5f), new Vector3( 0.5f,  0.5f,  0.5f), new Vector3( 0.5f,  0.5f, -0.5f), new Vector3(-0.5f,  0.5f, -0.5f),
                new Vector3(-0.5f, -0.5f, -0.5f), new Vector3( 0.5f, -0.5f, -0.5f), new Vector3( 0.5f, -0.5f,  0.5f), new Vector3(-0.5f, -0.5f,  0.5f),
                new Vector3( 0.5f, -0.5f,  0.5f), new Vector3( 0.5f, -0.5f, -0.5f), new Vector3( 0.5f,  0.5f, -0.5f), new Vector3( 0.5f,  0.5f,  0.5f),
                new Vector3(-0.5f, -0.5f, -0.5f), new Vector3(-0.5f, -0.5f,  0.5f), new Vector3(-0.5f,  0.5f,  0.5f), new Vector3(-0.5f,  0.5f, -0.5f)
            };
            int[] tris =
            {
                0, 1, 2, 0, 2, 3,
                4, 5, 6, 4, 6, 7,
                8, 9, 10, 8, 10, 11,
                12, 13, 14, 12, 14, 15,
                16, 17, 18, 16, 18, 19,
                20, 21, 22, 20, 22, 23
            };
            mesh.vertices = v;
            mesh.triangles = tris;
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        static Mesh CreateUnitCylinderMesh(int sides)
        {
            var mesh = new Mesh { name = "ZonioWireUnitCylinder" };
            int vertCount = sides * 4 + 2;
            var verts = new Vector3[vertCount];
            var tris = new List<int>(sides * 12);

            float step = Mathf.PI * 2f / sides;
            for (int i = 0; i < sides; i++)
            {
                float a0 = i * step;
                float a1 = (i + 1) * step;
                float x0 = Mathf.Cos(a0) * 0.5f, z0 = Mathf.Sin(a0) * 0.5f;
                float x1 = Mathf.Cos(a1) * 0.5f, z1 = Mathf.Sin(a1) * 0.5f;

                int b = i * 4;
                verts[b + 0] = new Vector3(x0, -0.5f, z0);
                verts[b + 1] = new Vector3(x1, -0.5f, z1);
                verts[b + 2] = new Vector3(x1,  0.5f, z1);
                verts[b + 3] = new Vector3(x0,  0.5f, z0);
                tris.Add(b + 0); tris.Add(b + 2); tris.Add(b + 1);
                tris.Add(b + 0); tris.Add(b + 3); tris.Add(b + 2);
            }

            int topCenter = sides * 4;
            int botCenter = sides * 4 + 1;
            verts[topCenter] = new Vector3(0f, 0.5f, 0f);
            verts[botCenter] = new Vector3(0f, -0.5f, 0f);
            for (int i = 0; i < sides; i++)
            {
                int b = i * 4;
                tris.Add(topCenter); tris.Add(b + 2); tris.Add(b + 3);
                tris.Add(botCenter); tris.Add(b + 0); tris.Add(b + 1);
            }

            mesh.vertices = verts;
            mesh.triangles = tris.ToArray();
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
