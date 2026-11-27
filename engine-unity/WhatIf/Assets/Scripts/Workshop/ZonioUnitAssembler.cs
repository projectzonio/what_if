using System;
using System.Collections.Generic;
using UnityEngine;

namespace WhatIf.Workshop.Client
{
    /// <summary>
    /// 3D visualizer for Reality 1 Zonio units and links on the current floor (WI-040, Krok 3).
    /// Uses pre-allocated shared materials and rebuilds only when UnitsVersion or CurrentIndex changes.
    /// Hidden in Reality 2 (Zonio.Reality1Enabled == false).
    /// </summary>
    public sealed class ZonioUnitAssembler : MonoBehaviour
    {
        public WorkshopBootstrap Boot;
        public ZonioWorkshopClient Zonio;
        public Shader LitShader;

        public int ActiveUnitVisualCount { get; private set; }
        public int ActiveLinkVisualCount { get; private set; }

        GameObject _root;
        Material _matBase;
        Material _matProvisioning;
        Material _matOnline;
        Material _matFault;
        Material _matRemoved;
        Material _matLinkOk;
        Material _matLinkErr;
        Font _font;

        int _lastUnitsVersion = -1;
        int _lastFloorIndex = int.MinValue;

        readonly List<GameObject> _spawned = new List<GameObject>();
        readonly Dictionary<string, Vector3> _floorUnitPos = new Dictionary<string, Vector3>(StringComparer.Ordinal);

        void Start()
        {
            Shader s = LitShader != null ? LitShader : Shader.Find("Universal Render Pipeline/Lit");
            _matBase = MakeMat(s, new Color(0.22f, 0.25f, 0.30f));
            _matProvisioning = MakeMat(s, new Color(0.95f, 0.78f, 0.20f));
            _matOnline = MakeMat(s, new Color(0.20f, 0.85f, 0.45f));
            _matFault = MakeMat(s, new Color(0.95f, 0.22f, 0.18f));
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
            DestroyMat(_matBase);
            DestroyMat(_matProvisioning);
            DestroyMat(_matOnline);
            DestroyMat(_matFault);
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
            if (Zonio.UnitsVersion != _lastUnitsVersion || floorIdx != _lastFloorIndex)
            {
                _lastUnitsVersion = Zonio.UnitsVersion;
                _lastFloorIndex = floorIdx;
                Rebuild(floorIdx);
            }
        }

        void ClearVisuals()
        {
            for (int i = 0; i < _spawned.Count; i++)
            {
                if (_spawned[i] != null) Destroy(_spawned[i]);
            }
            _spawned.Clear();
            _floorUnitPos.Clear();
            ActiveUnitVisualCount = 0;
            ActiveLinkVisualCount = 0;
        }

        void Rebuild(int floorIndex)
        {
            ClearVisuals();
            if (_root == null || Zonio == null) return;

            var units = Zonio.Units;
            for (int i = 0; i < units.Count; i++)
            {
                var u = units[i];
                if (u == null || u.placement == null || u.placement.floorIndex != floorIndex) continue;

                Vector3 pos = new Vector3((float)u.placement.x, (float)u.placement.y, (float)u.placement.z);
                Quaternion rot = Quaternion.Euler(0f, (float)u.placement.yawDeg, 0f);
                bool isRemoved = string.Equals(u.lifecycleState, "removed", StringComparison.OrdinalIgnoreCase);

                var unitGo = new GameObject("Unit_" + u.unitId);
                unitGo.transform.SetParent(_root.transform, false);
                unitGo.transform.position = pos;
                unitGo.transform.rotation = rot;
                _spawned.Add(unitGo);

                Material stateMat = StateMaterial(u.lifecycleState);
                if (isRemoved)
                {
                    MakeBox(unitGo.transform, "RemovedPad", new Vector3(0f, 0.08f, 0f), new Vector3(0.9f, 0.16f, 0.9f), _matRemoved);
                }
                else
                {
                    MakeBox(unitGo.transform, "Pedestal", new Vector3(0f, 0.25f, 0f), new Vector3(1.2f, 0.5f, 1.2f), _matBase);
                    MakeCylinder(unitGo.transform, "Core", new Vector3(0f, 0.95f, 0f), new Vector3(0.65f, 0.45f, 0.65f), stateMat);
                    MakeSphere(unitGo.transform, "Beacon", new Vector3(0f, 1.62f, 0f), new Vector3(0.42f, 0.42f, 0.42f), stateMat);
                    _floorUnitPos[u.unitId] = pos;
                }

                var lblGo = new GameObject("Label");
                lblGo.transform.SetParent(unitGo.transform, false);
                lblGo.transform.localPosition = new Vector3(0f, isRemoved ? 0.55f : 2.15f, 0f);
                var tm = lblGo.AddComponent<TextMesh>();
                tm.font = _font;
                tm.fontSize = 32;
                tm.characterSize = 0.045f;
                tm.anchor = TextAnchor.MiddleCenter;
                tm.alignment = TextAlignment.Center;
                tm.color = isRemoved ? new Color(0.7f, 0.7f, 0.7f) : Color.white;
                string label = string.IsNullOrEmpty(u.displayLabel) ? u.family : u.displayLabel;
                tm.text = label + "\n[" + (u.lifecycleState ?? "") + "] " + (u.placement.slotId ?? "");

                ActiveUnitVisualCount++;
            }

            var links = Zonio.Links;
            for (int i = 0; i < links.Count; i++)
            {
                var l = links[i];
                if (l == null || string.IsNullOrEmpty(l.sourceUnitId) || string.IsNullOrEmpty(l.targetUnitId)) continue;
                if (!_floorUnitPos.TryGetValue(l.sourceUnitId, out var pA) || !_floorUnitPos.TryGetValue(l.targetUnitId, out var pB)) continue;

                Vector3 a = pA + new Vector3(0f, 0.95f, 0f);
                Vector3 b = pB + new Vector3(0f, 0.95f, 0f);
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
                linkGo.transform.localScale = new Vector3(0.10f, 0.10f, dist);
                var mr = linkGo.GetComponent<MeshRenderer>();
                mr.sharedMaterial = isErr ? _matLinkErr : _matLinkOk;
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                var col = linkGo.GetComponent<Collider>();
                if (col != null) Destroy(col);
                _spawned.Add(linkGo);
                ActiveLinkVisualCount++;
            }
        }

        Material StateMaterial(string lifecycleState)
        {
            if (string.Equals(lifecycleState, "online", StringComparison.OrdinalIgnoreCase)) return _matOnline;
            if (string.Equals(lifecycleState, "fault", StringComparison.OrdinalIgnoreCase)) return _matFault;
            if (string.Equals(lifecycleState, "removed", StringComparison.OrdinalIgnoreCase)) return _matRemoved;
            return _matProvisioning;
        }

        static void MakeBox(Transform parent, string name, Vector3 localPos, Vector3 scale, Material mat)
        {
            MakePrim(PrimitiveType.Cube, parent, name, localPos, scale, mat);
        }

        static void MakeCylinder(Transform parent, string name, Vector3 localPos, Vector3 scale, Material mat)
        {
            MakePrim(PrimitiveType.Cylinder, parent, name, localPos, scale, mat);
        }

        static void MakeSphere(Transform parent, string name, Vector3 localPos, Vector3 scale, Material mat)
        {
            MakePrim(PrimitiveType.Sphere, parent, name, localPos, scale, mat);
        }

        static void MakePrim(PrimitiveType prim, Transform parent, string name, Vector3 localPos, Vector3 scale, Material mat)
        {
            var go = GameObject.CreatePrimitive(prim);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localScale = scale;
            var mr = go.GetComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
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
