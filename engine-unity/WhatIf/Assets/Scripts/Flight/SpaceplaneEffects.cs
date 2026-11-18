using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace NightRacer.Flight
{
    /// <summary>
    /// RG-190 reentry &amp; flight visual effects driven by Sutton-Graves heat flux q and air density rho:
    /// - Additive Fresnel plasma sheath shader on nose &amp; leading edges (orange -> white-violet)
    /// - Procedural plasma wake trail quads (no ParticleSystem package dependency)
    /// - Nose/belly glow light
    /// - Camera shake magnitude
    /// - Low-altitude wingtip contrail ribbons
    /// </summary>
    public sealed class SpaceplaneEffects : MonoBehaviour
    {
        public const double PlasmaThresholdWm2 = 15000.0;   // 15 kW/m^2 onset
        public const double BlackoutThresholdWm2 = 80000.0; // 80 kW/m^2 comms blackout

        public MeshRenderer PlasmaRenderer;
        public Material PlasmaMat;
        public float CameraShakeAmplitude { get; private set; }
        public bool CommsBlackout { get; private set; }

        Light glowLight;
        MeshRenderer plasmaTrailRen;
        Mesh plasmaTrailMesh;
        Material plasmaTrailMat;
        readonly List<Vector3> ptVerts = new List<Vector3>(256);
        readonly List<Color> ptCols = new List<Color>(256);
        readonly List<int> ptTris = new List<int>(384);

        MeshRenderer contrailRen;
        Mesh contrailMesh;
        Material contrailMat;
        readonly List<Vector3> ctVerts = new List<Vector3>(256);
        readonly List<Color> ctCols = new List<Color>(256);
        readonly List<int> ctTris = new List<int>(384);

        static readonly int PropIntensity = Shader.PropertyToID("_Intensity");
        static readonly int PropHeatLerp = Shader.PropertyToID("_HeatLerp");

        public void Init(MeshRenderer plasmaRenderer, Material plasmaMat)
        {
            PlasmaRenderer = plasmaRenderer;
            PlasmaMat = plasmaMat;

            // Nose/belly glow light
            var lightGo = new GameObject("PlasmaGlowLight");
            lightGo.transform.SetParent(transform, false);
            lightGo.transform.localPosition = new Vector3(0f, -1.1f, 3.2f);
            glowLight = lightGo.AddComponent<Light>();
            glowLight.type = LightType.Point;
            glowLight.range = 42f;
            glowLight.intensity = 0f;
            glowLight.enabled = false;

            Shader pSh = Shader.Find("Sprites/Default") ?? Shader.Find("Universal Render Pipeline/Unlit");
            Shader ptSh = Resources.Load<Shader>("Planet/PlasmaTrail") ?? pSh;
            plasmaTrailMat = new Material(ptSh) { name = "PlasmaTrailMat" };
            plasmaTrailMesh = new Mesh { name = "PlasmaTrailMesh" };
            plasmaTrailMesh.MarkDynamic();
            var ptGo = new GameObject("PlasmaTrail");
            ptGo.transform.SetParent(transform, false);
            ptGo.AddComponent<MeshFilter>().sharedMesh = plasmaTrailMesh;
            plasmaTrailRen = ptGo.AddComponent<MeshRenderer>();
            plasmaTrailRen.sharedMaterial = plasmaTrailMat;
            plasmaTrailRen.shadowCastingMode = ShadowCastingMode.Off;
            plasmaTrailRen.receiveShadows = false;
            plasmaTrailRen.enabled = false;

            contrailMat = new Material(pSh) { name = "ContrailMat" };
            contrailMesh = new Mesh { name = "ContrailMesh" };
            contrailMesh.MarkDynamic();
            var ctGo = new GameObject("Contrails");
            ctGo.transform.SetParent(transform, false);
            ctGo.AddComponent<MeshFilter>().sharedMesh = contrailMesh;
            contrailRen = ctGo.AddComponent<MeshRenderer>();
            contrailRen.sharedMaterial = contrailMat;
            contrailRen.shadowCastingMode = ShadowCastingMode.Off;
            contrailRen.receiveShadows = false;
            contrailRen.enabled = false;
        }

        public void UpdateEffects(double heatFluxWm2, double rhoKgM3, double altM, double mach, double gLoad)
        {
            bool plasmaActive = heatFluxWm2 >= PlasmaThresholdWm2;
            CommsBlackout = heatFluxWm2 >= BlackoutThresholdWm2;

            float qNorm = plasmaActive
                ? Mathf.Clamp01((float)((heatFluxWm2 - PlasmaThresholdWm2) / 1150000.0))
                : 0f;

            // 1. Plasma sheath material
            if (PlasmaRenderer != null)
            {
                PlasmaRenderer.enabled = plasmaActive;
                if (plasmaActive && PlasmaMat != null)
                {
                    PlasmaMat.SetFloat(PropIntensity, Mathf.Lerp(0.25f, 2.0f, Mathf.Sqrt(qNorm)));
                    PlasmaMat.SetFloat(PropHeatLerp, Mathf.Clamp01(qNorm * 1.15f));
                }
            }

            // 2. Glow light (orange -> white-violet)
            if (glowLight != null)
            {
                glowLight.enabled = plasmaActive;
                if (plasmaActive)
                {
                    glowLight.color = Color.Lerp(new Color(1f, 0.38f, 0.08f), new Color(0.95f, 0.85f, 1f), qNorm);
                    glowLight.intensity = Mathf.Lerp(1.5f, 14.0f, qNorm);
                }
            }

            // 3. Procedural plasma wake streaks behind nose & wingtips
            if (plasmaTrailRen != null)
            {
                plasmaTrailRen.enabled = plasmaActive;
                if (plasmaActive)
                {
                    UpdatePlasmaTrailMesh(qNorm);
                }
            }

            // 4. Camera shake
            CameraShakeAmplitude = plasmaActive ? Mathf.Lerp(0.01f, 0.14f, qNorm) : (gLoad > 2.0 ? Mathf.Clamp01((float)(gLoad - 2.0) * 0.03f) : 0f);

            // 5. Low-altitude contrails (alt < 12 km, Mach > 0.65, rho > 0.25)
            bool contrailOn = !plasmaActive && altM < 12000.0 && mach > 0.65 && rhoKgM3 > 0.25;
            if (contrailRen != null)
            {
                contrailRen.enabled = contrailOn;
                if (contrailOn) UpdateContrailMesh();
            }
        }

        void UpdatePlasmaTrailMesh(float qNorm)
        {
            ptVerts.Clear();
            ptCols.Clear();
            ptTris.Clear();

            float t = Time.unscaledTime * 8.0f;
            float trailLen = Mathf.Lerp(10f, 34f, qNorm);
            Color cHead = Color.Lerp(new Color(1f, 0.32f, 0.02f, 0.85f), new Color(1f, 0.62f, 0.18f, 0.95f), qNorm);
            Color cTail = new Color(0.95f, 0.14f, 0.01f, 0f);

            // 5 wake ribbons: centre belly, 2 mid-wing, 2 wingtip
            float[] xs = { 0f, -1.6f, 1.6f, -5.5f, 5.5f };
            float[] ys = { -0.45f, -0.15f, -0.15f, -0.08f, -0.08f };
            float[] zStarts = { 4.2f, 0.6f, 0.6f, -2.2f, -2.2f };
            float[] widths = { 0.75f, 0.45f, 0.45f, 0.28f, 0.28f };

            const int segs = 6;
            for (int r = 0; r < xs.Length; r++)
            {
                int baseIdx = ptVerts.Count;
                float len = trailLen * (r == 0 ? 1.15f : 0.78f);
                for (int s = 0; s <= segs; s++)
                {
                    float u = (float)s / segs;
                    float z = zStarts[r] - u * len;
                    float w = widths[r] * (1f + u * 1.4f);
                    float jitter = Mathf.Sin(t + u * 6.0f + r * 1.7f) * 0.14f * u;
                    Color c = Color.Lerp(cHead, cTail, u);
                    ptVerts.Add(new Vector3(xs[r] - w + jitter, ys[r] + jitter * 0.5f, z));
                    ptVerts.Add(new Vector3(xs[r] + w + jitter, ys[r] + jitter * 0.5f, z));
                    ptCols.Add(c);
                    ptCols.Add(c);
                }
                for (int s = 0; s < segs; s++)
                {
                    int i0 = baseIdx + s * 2;
                    ptTris.Add(i0); ptTris.Add(i0 + 1); ptTris.Add(i0 + 3);
                    ptTris.Add(i0); ptTris.Add(i0 + 3); ptTris.Add(i0 + 2);
                    // Double-sided
                    ptTris.Add(i0); ptTris.Add(i0 + 3); ptTris.Add(i0 + 1);
                    ptTris.Add(i0); ptTris.Add(i0 + 2); ptTris.Add(i0 + 3);
                }
            }

            plasmaTrailMesh.Clear();
            plasmaTrailMesh.SetVertices(ptVerts);
            plasmaTrailMesh.SetColors(ptCols);
            plasmaTrailMesh.SetTriangles(ptTris, 0);
            plasmaTrailMesh.RecalculateBounds();
        }

        void UpdateContrailMesh()
        {
            ctVerts.Clear();
            ctCols.Clear();
            ctTris.Clear();

            Color cHead = new Color(0.92f, 0.94f, 0.98f, 0.40f);
            Color cTail = new Color(0.92f, 0.94f, 0.98f, 0f);
            float[] xs = { -5.6f, 5.6f };
            const int segs = 4;
            for (int r = 0; r < 2; r++)
            {
                int baseIdx = ctVerts.Count;
                for (int s = 0; s <= segs; s++)
                {
                    float u = (float)s / segs;
                    float z = -4.6f - u * 28f;
                    float w = 0.14f + u * 0.42f;
                    Color c = Color.Lerp(cHead, cTail, u);
                    ctVerts.Add(new Vector3(xs[r] - w, -0.05f, z));
                    ctVerts.Add(new Vector3(xs[r] + w, -0.05f, z));
                    ctCols.Add(c);
                    ctCols.Add(c);
                }
                for (int s = 0; s < segs; s++)
                {
                    int i0 = baseIdx + s * 2;
                    ctTris.Add(i0); ctTris.Add(i0 + 1); ctTris.Add(i0 + 3);
                    ctTris.Add(i0); ctTris.Add(i0 + 3); ctTris.Add(i0 + 2);
                    ctTris.Add(i0); ctTris.Add(i0 + 3); ctTris.Add(i0 + 1);
                    ctTris.Add(i0); ctTris.Add(i0 + 2); ctTris.Add(i0 + 3);
                }
            }

            contrailMesh.Clear();
            contrailMesh.SetVertices(ctVerts);
            contrailMesh.SetColors(ctCols);
            contrailMesh.SetTriangles(ctTris, 0);
            contrailMesh.RecalculateBounds();
        }
    }
}
