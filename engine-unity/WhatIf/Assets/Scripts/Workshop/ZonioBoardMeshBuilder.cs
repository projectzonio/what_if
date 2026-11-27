using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace WhatIf.Workshop.Client
{
    /// <summary>
    /// Procedural 3D generator for Reality 1 dev boards, breakout modules, and protoboards (WI-052).
    /// Uses pre-allocated shared materials and shared unit Cube/Cylinder meshes with zero per-frame allocations.
    /// All physical dimensions and VisualScale are provisional ("návrh, nezměřeno") until measured.
    /// </summary>
    public sealed class ZonioBoardMeshBuilder : IDisposable
    {
        // návrh, nezměřeno: provisional scale factor for legibility from WorkshopWalker first-person view.
        public const float VisualScale = 8.0f;
        public const float MmToMeters = 0.001f * VisualScale;

        // návrh, nezměřeno: provisional layout spacing and baseplate thickness in mm.
        const float BasePlateThicknessMm = 2.0f;
        const float ComponentGapMm = 10.0f;
        const float PinRadiusMm = 0.32f;
        const float PinHeightMm = 6.0f;

        readonly Shader _shader;
        readonly Mesh _unitCubeMesh;
        readonly Mesh _unitCylinderMesh;

        readonly Material _matBase;
        readonly Material _matDefaultPcb;
        readonly Material _matMetal;
        readonly Material _matGold;
        readonly Material _matBlackPlastic;
        readonly Material _matBreadboard;
        readonly Material _matPerfboard;
        readonly Material _matRelayBlue;
        readonly Material _matTerminalGreen;
        readonly Material _matDisplayScreen;
        readonly Material _matRailRed;
        readonly Material _matRailBlue;
        readonly Material _matProvisioning;
        readonly Material _matOnline;
        readonly Material _matFault;
        readonly Material _matRemoved;

        readonly Dictionary<string, Material> _pcbMaterials = new Dictionary<string, Material>(StringComparer.OrdinalIgnoreCase);

        public ZonioBoardMeshBuilder(Shader litShader)
        {
            _shader = litShader != null ? litShader : Shader.Find("Universal Render Pipeline/Lit");
            _unitCubeMesh = CreateUnitCubeMesh();
            _unitCylinderMesh = CreateUnitCylinderMesh(12);

            _matBase = MakeMat(_shader, new Color(0.18f, 0.20f, 0.24f), 0.2f, 0.0f);
            _matDefaultPcb = MakeMat(_shader, new Color(0.11f, 0.37f, 0.13f), 0.35f, 0.0f);
            _matMetal = MakeMat(_shader, new Color(0.75f, 0.77f, 0.80f), 0.75f, 0.85f);
            _matGold = MakeMat(_shader, new Color(0.88f, 0.72f, 0.24f), 0.80f, 0.90f);
            _matBlackPlastic = MakeMat(_shader, new Color(0.08f, 0.08f, 0.10f), 0.25f, 0.0f);
            _matBreadboard = MakeMat(_shader, new Color(0.92f, 0.90f, 0.84f), 0.20f, 0.0f);
            _matPerfboard = MakeMat(_shader, new Color(0.62f, 0.48f, 0.26f), 0.20f, 0.0f);
            _matRelayBlue = MakeMat(_shader, new Color(0.10f, 0.42f, 0.82f), 0.35f, 0.0f);
            _matTerminalGreen = MakeMat(_shader, new Color(0.12f, 0.56f, 0.24f), 0.30f, 0.0f);
            _matDisplayScreen = MakeMat(_shader, new Color(0.04f, 0.06f, 0.10f), 0.85f, 0.10f);
            _matRailRed = MakeMat(_shader, new Color(0.85f, 0.18f, 0.18f), 0.25f, 0.0f);
            _matRailBlue = MakeMat(_shader, new Color(0.16f, 0.42f, 0.85f), 0.25f, 0.0f);
            _matProvisioning = MakeMat(_shader, new Color(0.95f, 0.78f, 0.20f), 0.40f, 0.0f);
            _matOnline = MakeMat(_shader, new Color(0.20f, 0.85f, 0.45f), 0.40f, 0.0f);
            _matFault = MakeMat(_shader, new Color(0.95f, 0.22f, 0.18f), 0.40f, 0.0f);
            _matRemoved = MakeMat(_shader, new Color(0.38f, 0.40f, 0.44f), 0.20f, 0.0f);
        }

        public void Dispose()
        {
            DestroyObj(_unitCubeMesh);
            DestroyObj(_unitCylinderMesh);
            DestroyObj(_matBase);
            DestroyObj(_matDefaultPcb);
            DestroyObj(_matMetal);
            DestroyObj(_matGold);
            DestroyObj(_matBlackPlastic);
            DestroyObj(_matBreadboard);
            DestroyObj(_matPerfboard);
            DestroyObj(_matRelayBlue);
            DestroyObj(_matTerminalGreen);
            DestroyObj(_matDisplayScreen);
            DestroyObj(_matRailRed);
            DestroyObj(_matRailBlue);
            DestroyObj(_matProvisioning);
            DestroyObj(_matOnline);
            DestroyObj(_matFault);
            DestroyObj(_matRemoved);

            foreach (var kv in _pcbMaterials)
            {
                DestroyObj(kv.Value);
            }
            _pcbMaterials.Clear();
        }

        /// <summary>
        /// Builds the procedural 3D hardware assembly for an active unit under <paramref name="unitRoot"/>
        /// and populates <paramref name="terminalWorldPositions"/> with world-space terminal coordinates.
        /// Falls back to a compact generic block if the catalog or family binding is unavailable.
        /// </summary>
        public void BuildUnit(
            ZonioUnitDescriptor unit,
            ZonioBoardCatalogResponse catalog,
            Transform unitRoot,
            Dictionary<string, Vector3> terminalWorldPositions)
        {
            if (unit == null || unitRoot == null) return;

            Material stateMat = StateMaterial(unit.lifecycleState);
            ZonioBoardFamilyBinding binding = FindBinding(catalog, unit.family);
            if (binding == null)
            {
                BuildFallbackUnit(unitRoot, stateMat);
                return;
            }

            BoardModelSpec board = FindBoard(catalog, binding.boardId);
            ProtoBoardSpec proto = FindProtoBoard(catalog, binding.protoId);

            // Place dev board at center-left, protoboard behind (+Z) if present, modules along +X.
            float boardWidthMm = board != null && board.widthMm > 0f ? board.widthMm : 28.0f;
            float boardLengthMm = board != null && board.lengthMm > 0f ? board.lengthMm : 55.0f;

            float totalModulesWidthMm = 0f;
            int moduleCount = binding.moduleIds != null ? binding.moduleIds.Length : 0;
            for (int i = 0; i < moduleCount; i++)
            {
                var mod = FindModule(catalog, binding.moduleIds[i]);
                if (mod != null) totalModulesWidthMm += Math.Max(10f, mod.widthMm) + ComponentGapMm;
            }

            float baseWidthMm = Math.Max(boardWidthMm + totalModulesWidthMm + 16f, 60f);
            float baseLengthMm = boardLengthMm + (proto != null ? Math.Max(40f, proto.rows * proto.pinPitchMm) + ComponentGapMm : 0f) + 16f;
            MakeCube(unitRoot, "AssemblyBase",
                new Vector3(0f, BasePlateThicknessMm * 0.5f * MmToMeters, 0f),
                new Vector3(baseWidthMm * MmToMeters, BasePlateThicknessMm * MmToMeters, baseLengthMm * MmToMeters),
                _matBase);

            float boardOriginXMm = totalModulesWidthMm > 0f ? -totalModulesWidthMm * 0.35f : 0f;
            float boardOriginZMm = proto != null ? -boardLengthMm * 0.45f : 0f;

            if (board != null)
            {
                BuildDevBoard(unit.unitId, board, new Vector3(boardOriginXMm, BasePlateThicknessMm, boardOriginZMm), unitRoot, stateMat, terminalWorldPositions);
            }
            else
            {
                BuildFallbackUnit(unitRoot, stateMat);
            }

            // Breakout modules arranged neatly to the right (+X) of the dev board.
            float cursorXMm = boardOriginXMm + boardWidthMm * 0.5f + ComponentGapMm;
            for (int i = 0; i < moduleCount; i++)
            {
                var mod = FindModule(catalog, binding.moduleIds[i]);
                if (mod == null) continue;
                float modW = Math.Max(10f, mod.widthMm);
                float modXMm = cursorXMm + modW * 0.5f;
                BuildPeripheralModule(unit.unitId, mod, new Vector3(modXMm, BasePlateThicknessMm, boardOriginZMm), unitRoot, terminalWorldPositions);
                cursorXMm += modW + ComponentGapMm;
            }

            // Optional protoboard placed behind (+Z) the dev board.
            if (proto != null)
            {
                float protoZMm = boardOriginZMm + boardLengthMm * 0.5f + ComponentGapMm + Math.Max(20f, proto.rows * proto.pinPitchMm * 0.5f);
                BuildProtoBoard(unit.unitId, proto, new Vector3(0f, BasePlateThicknessMm, protoZMm), unitRoot, terminalWorldPositions);
            }
        }

        void BuildFallbackUnit(Transform unitRoot, Material stateMat)
        {
            // Compact fallback shape when /v0/zonio/board-catalog is 404 or family is unknown.
            MakeCube(unitRoot, "FallbackBase", new Vector3(0f, 0.04f, 0f), new Vector3(0.40f, 0.08f, 0.50f), _matBase);
            MakeCube(unitRoot, "FallbackBoard", new Vector3(0f, 0.10f, 0f), new Vector3(0.24f, 0.03f, 0.36f), _matDefaultPcb);
            MakeCylinder(unitRoot, "FallbackLed", new Vector3(0f, 0.14f, 0.10f), new Vector3(0.06f, 0.04f, 0.06f), stateMat);
        }

        void BuildDevBoard(
            string unitId,
            BoardModelSpec board,
            Vector3 originMm,
            Transform unitRoot,
            Material stateMat,
            Dictionary<string, Vector3> terminalWorldPositions)
        {
            float w = Math.Max(12f, board.widthMm);
            float l = Math.Max(16f, board.lengthMm);
            float t = Math.Max(1.0f, board.thicknessMm);
            Material pcbMat = GetPcbMaterial(board.pcbColorHex);

            var boardGo = new GameObject("Board_" + board.boardId);
            boardGo.transform.SetParent(unitRoot, false);
            boardGo.transform.localPosition = originMm * MmToMeters;

            // 1. PCB slab
            MakeCube(boardGo.transform, "PCB",
                new Vector3(0f, t * 0.5f * MmToMeters, 0f),
                new Vector3(w * MmToMeters, t * MmToMeters, l * MmToMeters),
                pcbMat);

            // 2. USB connector on -Z edge
            if (!string.Equals(board.usbKind, "none", StringComparison.OrdinalIgnoreCase))
            {
                bool isUsbC = string.Equals(board.usbKind, "usb-c", StringComparison.OrdinalIgnoreCase);
                float usbW = isUsbC ? 9.0f : 7.5f;  // návrh, nezměřeno
                float usbH = isUsbC ? 3.2f : 2.6f;  // návrh, nezměřeno
                float usbL = 7.0f;                  // návrh, nezměřeno
                MakeCube(boardGo.transform, "USB_" + board.usbKind,
                    new Vector3(0f, (t + usbH * 0.5f) * MmToMeters, (-l * 0.5f + usbL * 0.35f) * MmToMeters),
                    new Vector3(usbW * MmToMeters, usbH * MmToMeters, usbL * MmToMeters),
                    _matMetal);
            }

            // 3. RF / Wi-Fi shield module on +Z end
            float rfW = Math.Min(w - 4f, 16.0f); // návrh, nezměřeno
            float rfL = Math.Min(l * 0.32f, 18.0f); // návrh, nezměřeno
            float rfH = 3.0f; // návrh, nezměřeno
            MakeCube(boardGo.transform, "RF_Shield",
                new Vector3(0f, (t + rfH * 0.5f) * MmToMeters, (l * 0.5f - rfL * 0.5f - 2.0f) * MmToMeters),
                new Vector3(rfW * MmToMeters, rfH * MmToMeters, rfL * MmToMeters),
                _matMetal);

            // 4. Status LED (lifecycleState) + BOOT button
            MakeCube(boardGo.transform, "StatusLED",
                new Vector3((-w * 0.25f) * MmToMeters, (t + 0.8f) * MmToMeters, (-l * 0.25f) * MmToMeters),
                new Vector3(2.2f * MmToMeters, 1.6f * MmToMeters, 2.2f * MmToMeters),
                stateMat);

            MakeCube(boardGo.transform, "BootButton",
                new Vector3((w * 0.25f) * MmToMeters, (t + 1.0f) * MmToMeters, (-l * 0.25f) * MmToMeters),
                new Vector3(3.2f * MmToMeters, 2.0f * MmToMeters, 3.2f * MmToMeters),
                _matBlackPlastic);

            // 5. Pin headers (2.54 mm) & terminal world positions
            BuildPins(unitId, null, board.pins, boardGo.transform, terminalWorldPositions);
        }

        void BuildPeripheralModule(
            string unitId,
            PeripheralModuleSpec mod,
            Vector3 originMm,
            Transform unitRoot,
            Dictionary<string, Vector3> terminalWorldPositions)
        {
            float w = Math.Max(8f, mod.widthMm);
            float l = Math.Max(8f, mod.lengthMm);
            float h = Math.Max(2.5f, mod.heightMm);
            float pcbT = 1.6f; // návrh, nezměřeno

            var modGo = new GameObject("Module_" + mod.moduleId);
            modGo.transform.SetParent(unitRoot, false);
            modGo.transform.localPosition = originMm * MmToMeters;

            MakeCube(modGo.transform, "PCB",
                new Vector3(0f, pcbT * 0.5f * MmToMeters, 0f),
                new Vector3(w * MmToMeters, pcbT * MmToMeters, l * MmToMeters),
                _matDefaultPcb);

            string cat = mod.category ?? "";
            float bodyH = Math.Max(1.2f, h - pcbT);

            if (string.Equals(cat, "display", StringComparison.OrdinalIgnoreCase))
            {
                MakeCube(modGo.transform, "DisplayPanel",
                    new Vector3(0f, (pcbT + bodyH * 0.5f) * MmToMeters, 1.5f * MmToMeters),
                    new Vector3((w * 0.88f) * MmToMeters, bodyH * MmToMeters, (l * 0.72f) * MmToMeters),
                    _matDisplayScreen);
            }
            else if (string.Equals(cat, "relay", StringComparison.OrdinalIgnoreCase))
            {
                int channels = mod.moduleId != null && mod.moduleId.IndexOf("3ch", StringComparison.OrdinalIgnoreCase) >= 0 ? 3
                    : (mod.moduleId != null && mod.moduleId.IndexOf("2ch", StringComparison.OrdinalIgnoreCase) >= 0 ? 2 : 1);
                float cubeW = Math.Min(15.0f, (w - 6.0f) / channels);
                float startX = -((channels - 1) * (cubeW + 1.5f)) * 0.5f;
                for (int c = 0; c < channels; c++)
                {
                    MakeCube(modGo.transform, "RelayCube_" + c,
                        new Vector3((startX + c * (cubeW + 1.5f)) * MmToMeters, (pcbT + bodyH * 0.5f) * MmToMeters, 2.0f * MmToMeters),
                        new Vector3(cubeW * MmToMeters, bodyH * MmToMeters, (l * 0.42f) * MmToMeters),
                        _matRelayBlue);
                }
                MakeCube(modGo.transform, "ScrewTerminal",
                    new Vector3(0f, (pcbT + 4.5f) * MmToMeters, (l * 0.36f) * MmToMeters),
                    new Vector3((w * 0.80f) * MmToMeters, 9.0f * MmToMeters, 7.5f * MmToMeters),
                    _matTerminalGreen);
            }
            else if (string.Equals(cat, "sensor-radar", StringComparison.OrdinalIgnoreCase))
            {
                MakeCube(modGo.transform, "RadarPatch",
                    new Vector3(0f, (pcbT + bodyH * 0.5f) * MmToMeters, 1.5f * MmToMeters),
                    new Vector3((w * 0.70f) * MmToMeters, bodyH * MmToMeters, (l * 0.55f) * MmToMeters),
                    _matMetal);
            }
            else if (string.Equals(cat, "sensor-reed", StringComparison.OrdinalIgnoreCase))
            {
                MakeCylinder(modGo.transform, "ReedCapsule",
                    new Vector3(0f, (pcbT + 2.0f) * MmToMeters, 2.0f * MmToMeters),
                    new Vector3(3.2f * MmToMeters, 12.0f * MmToMeters, 3.2f * MmToMeters),
                    _matMetal);
            }
            else if (string.Equals(cat, "pwm-driver", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(cat, "rs485", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(cat, "probe-tacho-input", StringComparison.OrdinalIgnoreCase))
            {
                MakeCube(modGo.transform, "DriverIC",
                    new Vector3(0f, (pcbT + bodyH * 0.45f) * MmToMeters, 0f),
                    new Vector3((w * 0.50f) * MmToMeters, (bodyH * 0.9f) * MmToMeters, (l * 0.40f) * MmToMeters),
                    _matBlackPlastic);
                MakeCube(modGo.transform, "OutputTerminal",
                    new Vector3(0f, (pcbT + 3.5f) * MmToMeters, (l * 0.34f) * MmToMeters),
                    new Vector3((w * 0.72f) * MmToMeters, 7.0f * MmToMeters, 6.5f * MmToMeters),
                    _matTerminalGreen);
            }
            else
            {
                // sensor-i2c and generic breakout
                MakeCube(modGo.transform, "SensorIC",
                    new Vector3(0f, (pcbT + bodyH * 0.5f) * MmToMeters, 1.5f * MmToMeters),
                    new Vector3(3.5f * MmToMeters, bodyH * MmToMeters, 3.5f * MmToMeters),
                    _matMetal);
            }

            BuildPins(unitId, mod.moduleId, mod.pins, modGo.transform, terminalWorldPositions);
        }

        void BuildProtoBoard(
            string unitId,
            ProtoBoardSpec proto,
            Vector3 originMm,
            Transform unitRoot,
            Dictionary<string, Vector3> terminalWorldPositions)
        {
            bool isBreadboard = string.Equals(proto.kind, "breadboard", StringComparison.OrdinalIgnoreCase);
            float pitch = proto.pinPitchMm > 0f ? proto.pinPitchMm : 2.54f;
            int cols = Math.Max(6, proto.cols);
            int rows = Math.Max(8, proto.rows);

            float widthMm = (cols + (proto.hasPowerRails ? 8 : 2)) * pitch;
            float lengthMm = (rows + 2) * pitch;
            float heightMm = isBreadboard ? 8.5f : 1.6f; // návrh, nezměřeno

            var protoGo = new GameObject("Proto_" + proto.protoId);
            protoGo.transform.SetParent(unitRoot, false);
            protoGo.transform.localPosition = originMm * MmToMeters;

            MakeCube(protoGo.transform, "ProtoBody",
                new Vector3(0f, heightMm * 0.5f * MmToMeters, 0f),
                new Vector3(widthMm * MmToMeters, heightMm * MmToMeters, lengthMm * MmToMeters),
                isBreadboard ? _matBreadboard : _matPerfboard);

            if (isBreadboard)
            {
                // Center IC trench
                MakeCube(protoGo.transform, "CenterTrench",
                    new Vector3(0f, (heightMm + 0.15f) * MmToMeters, 0f),
                    new Vector3((pitch * 1.4f) * MmToMeters, 0.3f * MmToMeters, (lengthMm - 4f) * MmToMeters),
                    _matBase);

                if (proto.hasPowerRails)
                {
                    float railOffsetMm = widthMm * 0.5f - pitch * 1.6f;
                    MakeCube(protoGo.transform, "RailLeftPos",
                        new Vector3(-railOffsetMm * MmToMeters, (heightMm + 0.1f) * MmToMeters, 0f),
                        new Vector3(1.0f * MmToMeters, 0.2f * MmToMeters, (lengthMm - 6f) * MmToMeters),
                        _matRailRed);
                    MakeCube(protoGo.transform, "RailLeftNeg",
                        new Vector3((-railOffsetMm + pitch) * MmToMeters, (heightMm + 0.1f) * MmToMeters, 0f),
                        new Vector3(1.0f * MmToMeters, 0.2f * MmToMeters, (lengthMm - 6f) * MmToMeters),
                        _matRailBlue);
                    MakeCube(protoGo.transform, "RailRightPos",
                        new Vector3((railOffsetMm - pitch) * MmToMeters, (heightMm + 0.1f) * MmToMeters, 0f),
                        new Vector3(1.0f * MmToMeters, 0.2f * MmToMeters, (lengthMm - 6f) * MmToMeters),
                        _matRailRed);
                    MakeCube(protoGo.transform, "RailRightNeg",
                        new Vector3(railOffsetMm * MmToMeters, (heightMm + 0.1f) * MmToMeters, 0f),
                        new Vector3(1.0f * MmToMeters, 0.2f * MmToMeters, (lengthMm - 6f) * MmToMeters),
                        _matRailBlue);
                }
            }

            BuildPins(unitId, proto.protoId, proto.holes, protoGo.transform, terminalWorldPositions);
        }

        void BuildPins(
            string unitId,
            string subComponentId,
            TerminalPinSpec[] pins,
            Transform parent,
            Dictionary<string, Vector3> terminalWorldPositions)
        {
            if (pins == null || pins.Length == 0) return;
            for (int i = 0; i < pins.Length; i++)
            {
                var p = pins[i];
                if (p == null || string.IsNullOrEmpty(p.pinId)) continue;

                bool isFemale = string.Equals(p.gender, "F", StringComparison.OrdinalIgnoreCase);
                Vector3 baseLocal = new Vector3(p.localXMm * MmToMeters, p.localYMm * MmToMeters, p.localZMm * MmToMeters);
                if (isFemale)
                {
                    MakeCube(parent, "Socket_" + p.pinId,
                        baseLocal + new Vector3(0f, 0.8f * MmToMeters, 0f),
                        new Vector3(1.6f * MmToMeters, 1.6f * MmToMeters, 1.6f * MmToMeters),
                        _matBlackPlastic);
                }
                else
                {
                    MakeCube(parent, "PinCollar_" + p.pinId,
                        baseLocal + new Vector3(0f, 1.0f * MmToMeters, 0f),
                        new Vector3(2.2f * MmToMeters, 2.0f * MmToMeters, 2.2f * MmToMeters),
                        _matBlackPlastic);
                    MakeCylinder(parent, "Pin_" + p.pinId,
                        baseLocal + new Vector3(0f, (PinHeightMm * 0.5f) * MmToMeters, 0f),
                        new Vector3((PinRadiusMm * 2f) * MmToMeters, PinHeightMm * MmToMeters, (PinRadiusMm * 2f) * MmToMeters),
                        _matGold);
                }

                if (terminalWorldPositions != null && !string.IsNullOrEmpty(unitId))
                {
                    string uid = !string.IsNullOrEmpty(p.terminalUid)
                        ? p.terminalUid
                        : (string.IsNullOrEmpty(subComponentId)
                            ? unitId + ":pin:" + p.pinId
                            : unitId + ":" + subComponentId + ":pin:" + p.pinId);
                    Vector3 tipLocal = baseLocal + new Vector3(0f, (isFemale ? 1.6f : PinHeightMm) * MmToMeters, 0f);
                    terminalWorldPositions[uid] = parent.TransformPoint(tipLocal);
                }
            }
        }

        Material StateMaterial(string lifecycleState)
        {
            if (string.Equals(lifecycleState, "online", StringComparison.OrdinalIgnoreCase)) return _matOnline;
            if (string.Equals(lifecycleState, "fault", StringComparison.OrdinalIgnoreCase)) return _matFault;
            if (string.Equals(lifecycleState, "removed", StringComparison.OrdinalIgnoreCase)) return _matRemoved;
            return _matProvisioning;
        }

        Material GetPcbMaterial(string hex)
        {
            if (string.IsNullOrEmpty(hex)) return _matDefaultPcb;
            if (_pcbMaterials.TryGetValue(hex, out var existing)) return existing;
            if (ColorUtility.TryParseHtmlString(hex, out var col))
            {
                var mat = MakeMat(_shader, col, 0.35f, 0.0f);
                _pcbMaterials[hex] = mat;
                return mat;
            }
            return _matDefaultPcb;
        }

        void MakeCube(Transform parent, string name, Vector3 localPos, Vector3 localScale, Material mat)
        {
            MakeMeshGo(_unitCubeMesh, parent, name, localPos, localScale, mat);
        }

        void MakeCylinder(Transform parent, string name, Vector3 localPos, Vector3 localScale, Material mat)
        {
            MakeMeshGo(_unitCylinderMesh, parent, name, localPos, localScale, mat);
        }

        static void MakeMeshGo(Mesh mesh, Transform parent, string name, Vector3 localPos, Vector3 localScale, Material mat)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localScale = localScale;
            var mf = go.AddComponent<MeshFilter>();
            mf.sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = ShadowCastingMode.Off;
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
            var mesh = new Mesh { name = "ZonioUnitCube" };
            Vector3[] v =
            {
                // Front (+Z)
                new Vector3(-0.5f, -0.5f,  0.5f), new Vector3( 0.5f, -0.5f,  0.5f), new Vector3( 0.5f,  0.5f,  0.5f), new Vector3(-0.5f,  0.5f,  0.5f),
                // Back (-Z)
                new Vector3( 0.5f, -0.5f, -0.5f), new Vector3(-0.5f, -0.5f, -0.5f), new Vector3(-0.5f,  0.5f, -0.5f), new Vector3( 0.5f,  0.5f, -0.5f),
                // Top (+Y)
                new Vector3(-0.5f,  0.5f,  0.5f), new Vector3( 0.5f,  0.5f,  0.5f), new Vector3( 0.5f,  0.5f, -0.5f), new Vector3(-0.5f,  0.5f, -0.5f),
                // Bottom (-Y)
                new Vector3(-0.5f, -0.5f, -0.5f), new Vector3( 0.5f, -0.5f, -0.5f), new Vector3( 0.5f, -0.5f,  0.5f), new Vector3(-0.5f, -0.5f,  0.5f),
                // Right (+X)
                new Vector3( 0.5f, -0.5f,  0.5f), new Vector3( 0.5f, -0.5f, -0.5f), new Vector3( 0.5f,  0.5f, -0.5f), new Vector3( 0.5f,  0.5f,  0.5f),
                // Left (-X)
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
            var mesh = new Mesh { name = "ZonioUnitCylinder" };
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
