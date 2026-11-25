using UnityEngine;

namespace WhatIf.PlanetViewer
{
    // Two URP pixel spot lights mounted on the car nose for night driving.
    public sealed class PlanetHeadlights : MonoBehaviour
    {
        public float Intensity = 400f, RangeM = 70f, OuterDeg = 75f, InnerDeg = 35f, HalfTrackM = 0.65f, HeightM = 0.65f, ForwardM = 1.8f, PitchDownDeg = 2f, ToeInDeg = 0.5f;
        public Color Hue = new Color(1f, 0.93f, 0.8f);
        public int LightCount { get { return 2; } }

        public void Init(Transform car)
        {
            transform.SetParent(car, false);
            for (int side = -1; side <= 1; side += 2)
            {
                var go = new GameObject(side < 0 ? "headlight_L" : "headlight_R");
                go.transform.SetParent(transform, false);
                go.transform.localPosition = new Vector3(side * HalfTrackM, HeightM, ForwardM);
                go.transform.localRotation = Quaternion.Euler(PitchDownDeg, -side * ToeInDeg, 0f);
                var l = go.AddComponent<Light>();
                l.type = LightType.Spot;
                l.spotAngle = OuterDeg;
                l.innerSpotAngle = InnerDeg;
                l.range = RangeM;
                l.intensity = Intensity;
                l.color = Hue;
                l.shadows = LightShadows.None;
                l.renderMode = LightRenderMode.ForcePixel;
            }
        }
    }
}
