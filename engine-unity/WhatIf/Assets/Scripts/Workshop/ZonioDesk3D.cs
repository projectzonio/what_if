using System;
using UnityEngine;

namespace WhatIf.Workshop.Client
{
    /// <summary>
    /// 3D workbench for Reality 1 on floor 0 near the elevator spawn (WI-032):
    /// SpotLight + zone light bar reflecting pwmPct, measuredLux, canopyTempC, safetyMode, and connectionState.
    /// </summary>
    public sealed class ZonioDesk3D : MonoBehaviour
    {
        public WorkshopBootstrap Boot;
        public ZonioWorkshopClient Zonio;
        public Shader LitShader;

        GameObject _root;
        Light _spot;
        Material _frameMat;
        Material _topMat;
        Material _lampMat;
        Material _zoneMat;
        Material _assemblyPadMat;
        Material _dockAccentMat;
        int _lastStateVersion = -1;

        public static readonly Vector3 DeskPosition = new Vector3(67.8f, 0f, 48.8f);
        // návrh, nezměřeno: top surface Y of Tabletop (0.78 + 0.08/2) for Reality 1 assembly mat.
        public const float DeskSurfaceY = 0.82f;

        void Start()
        {
            BuildDesk();
            if (_root != null) _root.SetActive(false);
        }

        void OnDestroy()
        {
            if (_frameMat != null) Destroy(_frameMat);
            if (_topMat != null) Destroy(_topMat);
            if (_lampMat != null) Destroy(_lampMat);
            if (_zoneMat != null) Destroy(_zoneMat);
            if (_assemblyPadMat != null) Destroy(_assemblyPadMat);
            if (_dockAccentMat != null) Destroy(_dockAccentMat);
        }

        void Update()
        {
            bool show = Zonio != null && Zonio.Reality1Enabled && Boot != null && Boot.CurrentIndex == 0;
            if (_root != null && _root.activeSelf != show) _root.SetActive(show);
            if (!show) return;

            if (Zonio.StateVersion != _lastStateVersion && Zonio.LatestState != null)
            {
                _lastStateVersion = Zonio.StateVersion;
                ApplyState(Zonio.LatestState);
            }
        }

        void BuildDesk()
        {
            Shader s = LitShader != null ? LitShader : Shader.Find("Universal Render Pipeline/Lit");
            _frameMat = MakeMat(s, new Color(0.24f, 0.26f, 0.30f));
            _topMat = MakeMat(s, new Color(0.42f, 0.44f, 0.48f));
            _lampMat = MakeMat(s, new Color(0.3f, 0.8f, 1.0f));
            _zoneMat = MakeMat(s, new Color(0.3f, 0.8f, 1.0f));
            _assemblyPadMat = MakeMat(s, new Color(0.14f, 0.22f, 0.28f));
            _dockAccentMat = MakeMat(s, new Color(0.22f, 0.52f, 0.68f));

            _root = new GameObject("ZonioDesk3D");
            _root.transform.SetParent(transform, false);
            _root.transform.position = DeskPosition;

            Box("Tabletop", new Vector3(0f, 0.78f, 0f), new Vector3(1.6f, 0.08f, 0.9f), _topMat);
            // Reality 1 assembly pad & docking zone on Tabletop (návrh, nezměřeno).
            Box("AssemblyPad", new Vector3(0f, DeskSurfaceY + 0.002f, 0.02f), new Vector3(1.12f, 0.004f, 0.62f), _assemblyPadMat);
            Box("DockZoneFront", new Vector3(0f, DeskSurfaceY + 0.0045f, -0.28f), new Vector3(1.12f, 0.002f, 0.015f), _dockAccentMat);
            Box("DockZoneBack", new Vector3(0f, DeskSurfaceY + 0.0045f, 0.32f), new Vector3(1.12f, 0.002f, 0.015f), _dockAccentMat);

            Box("LegFL", new Vector3(-0.72f, 0.37f, -0.37f), new Vector3(0.08f, 0.74f, 0.08f), _frameMat);
            Box("LegFR", new Vector3(0.72f, 0.37f, -0.37f), new Vector3(0.08f, 0.74f, 0.08f), _frameMat);
            Box("LegBL", new Vector3(-0.72f, 0.37f, 0.37f), new Vector3(0.08f, 0.74f, 0.08f), _frameMat);
            Box("LegBR", new Vector3(0.72f, 0.37f, 0.37f), new Vector3(0.08f, 0.74f, 0.08f), _frameMat);

            Box("MastL", new Vector3(-0.65f, 1.40f, 0.35f), new Vector3(0.07f, 1.24f, 0.07f), _frameMat);
            Box("MastR", new Vector3(0.65f, 1.40f, 0.35f), new Vector3(0.07f, 1.24f, 0.07f), _frameMat);
            Box("Arm", new Vector3(0f, 1.98f, 0.15f), new Vector3(1.36f, 0.06f, 0.46f), _frameMat);

            Box("LampBar", new Vector3(0f, 1.93f, 0f), new Vector3(1.20f, 0.05f, 0.14f), _lampMat);
            Box("ZoneStrip", new Vector3(0f, 0.78f, -0.46f), new Vector3(1.40f, 0.07f, 0.04f), _zoneMat);

            var lightGo = new GameObject("DeskSpotLight");
            lightGo.transform.SetParent(_root.transform, false);
            lightGo.transform.localPosition = new Vector3(0f, 1.90f, 0f);
            lightGo.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            _spot = lightGo.AddComponent<Light>();
            _spot.type = LightType.Spot;
            _spot.range = 6f;
            _spot.spotAngle = 70f;
            _spot.intensity = 2.0f;
            _spot.shadows = LightShadows.None;
        }

        void ApplyState(ZonioStateResponse s)
        {
            bool offline = string.Equals(s.connectionState, "offline", StringComparison.OrdinalIgnoreCase);
            bool fault = string.Equals(s.sampleQuality, "fault", StringComparison.OrdinalIgnoreCase)
                || (!string.IsNullOrEmpty(s.safetyMode) && (
                    s.safetyMode.IndexOf("trip", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    s.safetyMode.IndexOf("fault", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    s.safetyMode.IndexOf("cutoff", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    s.safetyMode.IndexOf("limit", StringComparison.OrdinalIgnoreCase) >= 0));

            Color lampCol;
            Color zoneCol;
            float intensity;

            if (offline)
            {
                lampCol = new Color(0.85f, 0.20f, 0.20f);
                zoneCol = lampCol;
                intensity = 0.6f;
            }
            else if (fault)
            {
                lampCol = new Color(1.0f, 0.28f, 0.10f);
                zoneCol = lampCol;
                intensity = 3.5f;
            }
            else
            {
                float pwm01 = Mathf.Clamp01((float)(s.pwmPct / 100.0));
                float lux01 = Mathf.Clamp01((float)(s.measuredLux / 1000.0));
                float temp01 = Mathf.Clamp01((float)((s.canopyTempC - 20.0) / 20.0));
                lampCol = Color.Lerp(new Color(0.35f, 0.85f, 1.0f), new Color(1.0f, 0.88f, 0.62f), Mathf.Max(pwm01, lux01));
                zoneCol = Color.Lerp(new Color(0.20f, 0.90f, 0.45f), new Color(1.0f, 0.45f, 0.15f), temp01);
                intensity = 0.5f + pwm01 * 5.0f;
            }

            if (_spot != null)
            {
                _spot.color = lampCol;
                _spot.intensity = intensity;
            }
            SetMatColor(_lampMat, lampCol);
            SetMatColor(_zoneMat, zoneCol);
        }

        GameObject Box(string name, Vector3 localPos, Vector3 scale, Material mat)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.transform.SetParent(_root.transform, false);
            go.transform.localPosition = localPos;
            go.transform.localScale = scale;
            var mr = go.GetComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return go;
        }

        static Material MakeMat(Shader s, Color c)
        {
            var m = new Material(s);
            SetMatColor(m, c);
            m.SetFloat("_Smoothness", 0.2f);
            m.SetFloat("_Metallic", 0f);
            return m;
        }

        static void SetMatColor(Material m, Color c)
        {
            if (m == null) return;
            m.SetColor("_BaseColor", c);
            m.SetColor("_Color", c);
        }
    }
}
