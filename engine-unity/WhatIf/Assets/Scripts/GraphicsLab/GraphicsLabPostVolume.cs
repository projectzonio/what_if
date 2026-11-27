using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace NightRacer.GraphicsLab
{
    // RG-192 (ADR-039): `postProcessing: on` switches the game camera's post-processing on and adds one global Volume
    // (Neutral tonemapping, slight contrast/saturation, weak bloom). Without the key the camera stays off (every other preset).
    public static class GraphicsLabPostVolume
    {
        public static GameObject Create(Camera cam)
        {
            var cd = cam.GetComponent<UniversalAdditionalCameraData>() ?? cam.gameObject.AddComponent<UniversalAdditionalCameraData>();
            cd.renderPostProcessing = true;
            var go = new GameObject("GraphicsLab post volume") { hideFlags = HideFlags.DontSave };
            go.layer = 0;
            var vol = go.AddComponent<Volume>();
            vol.isGlobal = true; vol.priority = 10f; vol.weight = 1f;
            var p = ScriptableObject.CreateInstance<VolumeProfile>(); p.hideFlags = HideFlags.DontSave;
            var tm = p.Add<Tonemapping>(true); tm.mode.Override(TonemappingMode.Neutral);
            var ca = p.Add<ColorAdjustments>(true); ca.contrast.Override(10f); ca.saturation.Override(-10f); ca.postExposure.Override(0f);   // rework 1: Gunsai-like (desaturated), was +12
            var wb = p.Add<WhiteBalance>(true); wb.temperature.Override(8f); wb.tint.Override(0f);   // slightly warm
            var bl = p.Add<Bloom>(true); bl.threshold.Override(1.1f); bl.intensity.Override(0.25f); bl.scatter.Override(0.6f);
            vol.sharedProfile = p;
            return go;
        }
    }
}
