using System;
using UnityEngine;

namespace WhatIf.Workshop.Client
{
    /// <summary>
    /// 5-state lab activity beacon next to the 3D workbench on floor 0 (WI-032):
    /// maps labActivityState (idle, ticket_claimed, process_alive, measuring, waiting_user) plus offline.
    /// </summary>
    public sealed class ZonioLabBeacon : MonoBehaviour
    {
        public WorkshopBootstrap Boot;
        public ZonioWorkshopClient Zonio;
        public Shader LitShader;

        GameObject _root;
        Material _beaconMat;
        TextMesh _label;
        int _lastStateVersion = -1;

        public static readonly Vector3 BeaconPosition = new Vector3(69.3f, 0f, 48.8f);

        void Start()
        {
            BuildBeacon();
            if (_root != null) _root.SetActive(false);
        }

        void OnDestroy()
        {
            if (_beaconMat != null) Destroy(_beaconMat);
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

        void BuildBeacon()
        {
            Shader s = LitShader != null ? LitShader : Shader.Find("Universal Render Pipeline/Lit");
            var bodyMat = MakeMat(s, new Color(0.22f, 0.24f, 0.28f));
            _beaconMat = MakeMat(s, new Color(0.35f, 0.55f, 0.85f));

            _root = new GameObject("ZonioLabBeacon");
            _root.transform.SetParent(transform, false);
            _root.transform.position = BeaconPosition;

            var body = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            body.name = "Body";
            body.transform.SetParent(_root.transform, false);
            body.transform.localPosition = new Vector3(0f, 0.68f, 0f);
            body.transform.localScale = new Vector3(0.42f, 0.68f, 0.42f);
            body.GetComponent<MeshRenderer>().sharedMaterial = bodyMat;

            var head = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            head.name = "BeaconHead";
            head.transform.SetParent(_root.transform, false);
            head.transform.localPosition = new Vector3(0f, 1.58f, 0f);
            head.transform.localScale = new Vector3(0.40f, 0.40f, 0.40f);
            head.GetComponent<MeshRenderer>().sharedMaterial = _beaconMat;

            var lblGo = new GameObject("StateLabel");
            lblGo.transform.SetParent(_root.transform, false);
            lblGo.transform.localPosition = new Vector3(0f, 2.05f, 0f);
            lblGo.transform.localRotation = Quaternion.identity; // faces -Z (south toward spawn)
            _label = lblGo.AddComponent<TextMesh>();
            _label.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            _label.fontSize = 36;
            _label.characterSize = 0.045f;
            _label.anchor = TextAnchor.MiddleCenter;
            _label.alignment = TextAlignment.Center;
            _label.color = Color.white;
            _label.text = "IDLE";

            // WI-056 (defect U7): the sphere was read as a weather station. The caption says what it is: the state of the lab, not a measurement.
            var capGo = new GameObject("StateCaption");
            capGo.transform.SetParent(_root.transform, false);
            capGo.transform.localPosition = new Vector3(0f, 2.38f, 0f);
            var cap = capGo.AddComponent<TextMesh>();
            cap.font = _label.font;
            cap.fontSize = 36;
            cap.characterSize = 0.035f;
            cap.anchor = TextAnchor.MiddleCenter;
            cap.alignment = TextAlignment.Center;
            cap.color = new Color(0.85f, 0.88f, 0.95f);
            cap.text = "stav labu";
        }

        void ApplyState(ZonioStateResponse s)
        {
            string state = string.Equals(s.connectionState, "offline", StringComparison.OrdinalIgnoreCase)
                ? "offline"
                : (s.labActivityState ?? "idle");

            Color col;
            string txt;
            switch (state)
            {
                case "ticket_claimed":
                    col = new Color(0.20f, 0.85f, 0.95f);
                    txt = "TICKET_CLAIMED";
                    break;
                case "process_alive":
                    col = new Color(0.95f, 0.80f, 0.20f);
                    txt = "PROCESS_ALIVE";
                    break;
                case "measuring":
                    col = new Color(0.20f, 0.90f, 0.35f);
                    txt = "MEASURING";
                    break;
                case "waiting_user":
                    col = new Color(0.95f, 0.30f, 0.85f);
                    txt = "WAITING_USER";
                    break;
                case "offline":
                    col = new Color(0.90f, 0.18f, 0.18f);
                    txt = "OFFLINE";
                    break;
                default:
                    col = new Color(0.35f, 0.55f, 0.85f);
                    txt = "IDLE";
                    break;
            }

            _beaconMat.SetColor("_BaseColor", col);
            _beaconMat.SetColor("_Color", col);
            if (_label != null)
            {
                _label.text = txt;
                _label.color = col;
            }
        }

        static Material MakeMat(Shader s, Color c)
        {
            var m = new Material(s);
            m.SetColor("_BaseColor", c);
            m.SetColor("_Color", c);
            m.SetFloat("_Smoothness", 0.3f);
            m.SetFloat("_Metallic", 0f);
            return m;
        }
    }
}
