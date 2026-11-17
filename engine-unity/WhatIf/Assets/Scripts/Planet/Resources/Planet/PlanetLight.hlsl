// RG-192: shared lighting of the planet shaders (included after Core.hlsl + Lighting.hlsl).
//  - ambient: the RenderSettings trilight (spherical harmonics built from the lab `ambient: sky`) when _PlanetAmbient = 1, the old flat sky-ish colour otherwise (presets without ambient);
//  - fog: Kn5MixFog (global _Kn5FogMode written by Kn5FogSync from RenderSettings), because Unity strips every FOG_* variant from the player (RG-088), so MixFog did nothing;
//  - shadows: main light shadow map (cascades), receive only; _MAIN_LIGHT_SHADOWS* / _SHADOWS_SOFT are multi_compile'd by each shader.
#ifndef NR_PLANET_LIGHT
#define NR_PLANET_LIGHT
#include "Assets/Kn5/Shaders/Kn5Fog.hlsl"

float _PlanetAmbient;

half3 PlanetAmbient(half3 n)
{
    half3 flatAmb = half3(0.2h, 0.22h, 0.27h) * (0.55h + 0.45h * n.y);
    return lerp(flatAmb, max(SampleSH(n), 0.0h), (half)_PlanetAmbient);
}

half3 PlanetFog(half3 c, float3 posWS) { return Kn5MixFog(c, posWS, unity_FogColor.rgb); }

Light PlanetMainLight(float3 posWS) { return GetMainLight(TransformWorldToShadowCoord(posWS)); }

half3 PlanetLit(Light l, half3 n)
{
    half ndl = saturate(dot(n, l.direction));
    return l.color * (ndl * 0.95h * l.shadowAttenuation);
}
#endif
