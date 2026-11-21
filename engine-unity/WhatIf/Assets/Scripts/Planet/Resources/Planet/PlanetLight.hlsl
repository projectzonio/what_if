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

// ---- RG-192 rework 1: PBR inputs shared by the planet shaders (ground, road; RG-193 / RG-194 reuse them).
//  texture set = A (albedo rgb sRGB + height a) and B (ao r, normal y g, roughness b, normal x a; DXT5nm-like), loaded by PlanetGround.LoadSet.
half3 PlanetUnpackNormalXY(half2 xy, half strength)   // xy in 0..1 (x = a, y = g of B); returns the tangent-space normal
{
    half2 d = (xy * 2.0h - 1.0h) * strength;
    return half3(d, sqrt(saturate(1.0h - dot(d, d))));
}

half3 PlanetSpecGGX(half3 n, half3 v, half3 ldir, half rough)
{
    half3 h = normalize(ldir + v);
    half nh = saturate(dot(n, h)), nl = saturate(dot(n, ldir)), nv = saturate(dot(n, v)), lh = saturate(dot(ldir, h));
    half a = max(rough * rough, 0.045h), a2 = a * a;
    half d = nh * nh * (a2 - 1.0h) + 1.0h;
    half D = a2 / (3.14159h * d * d);
    half k = (rough + 1.0h) * (rough + 1.0h) * 0.125h;
    half G = (nl / (nl * (1.0h - k) + k)) * (nv / (nv * (1.0h - k) + k));
    half F = 0.04h + 0.96h * pow(1.0h - lh, 5.0h);
    return (D * G * F / max(4.0h * nl * nv, 0.01h)) * nl;
}

/// diffuse x (main light x shadow + ambient x ao) + GGX highlight of the main light; roughness 0..1, ao 0..1
half3 PlanetShade(half3 alb, half3 n, half3 v, Light l, half ao, half rough)
{
    half ndl = saturate(dot(n, l.direction));
    half3 sun = l.color * (l.shadowAttenuation);
    half3 diff = alb * (sun * (ndl * 0.95h) + PlanetAmbient(n) * ao);
    half3 spec = sun * PlanetSpecGGX(n, v, l.direction, rough) * ao * 0.9h;
    return diff + spec;
}

/// RG-208: URP additional lights (headlights / landing spots) with Forward+ cluster loop support
half3 PlanetAdditionalLights(float3 posWS, half3 n, half3 alb)
{
    half3 acc = 0;
#if defined(_ADDITIONAL_LIGHTS)
    InputData inputData = (InputData)0;
    inputData.positionWS = posWS;
    float4 sp = ComputeScreenPos(TransformWorldToHClip(posWS));
    inputData.normalizedScreenSpaceUV = sp.xy / max(sp.w, 1e-5);
    uint pixelLightCount = GetAdditionalLightsCount();
#if USE_CLUSTER_LIGHT_LOOP
    [loop] for (uint dli = 0; dli < min(URP_FP_DIRECTIONAL_LIGHTS_COUNT, MAX_VISIBLE_LIGHTS); dli++)
    {
        Light l = GetAdditionalLight(dli, posWS, half4(1, 1, 1, 1));
        half ndl = saturate(dot(n, l.direction));
        acc += alb * l.color * (ndl * l.distanceAttenuation * l.shadowAttenuation);
    }
#endif
    LIGHT_LOOP_BEGIN(pixelLightCount)
        Light l = GetAdditionalLight(lightIndex, posWS, half4(1, 1, 1, 1));
        half ndl = saturate(dot(n, l.direction));
        acc += alb * l.color * (ndl * l.distanceAttenuation * l.shadowAttenuation);
    LIGHT_LOOP_END
#endif
    return acc;
}

/// colour of the (non-textured) vertex palette of PlanetColors, remapped to the mean colour of the photo materials (linear): grass / forest / rock / beach. Snow and fixed colours (alpha < 1) stay as they were.
half3 PlanetGradeVC(half4 vc, half3 avgGrass, half3 avgForest, half3 avgRock, half3 avgBeach)
{
    half green = saturate((vc.g - max(vc.r, vc.b)) * 8.0h);
    half3 tg = lerp(avgForest, avgGrass, saturate((vc.g - 0.306h) / 0.212h));
    half3 tn = lerp(avgRock, avgBeach, smoothstep(0.55h, 0.75h, vc.r));
    half3 g = lerp(tn, tg, green);
    half snow = smoothstep(0.70h, 0.90h, vc.b);
    half beachLike = step(0.7h, vc.r) * step(0.65h, vc.g) * step(vc.b, 0.6h) * step(0.4h, vc.b);   // PlanetColors.Beach is a fixed colour (alpha 254) but part of the photo palette
    half natural = max(step(0.998h, vc.a), beachLike);
    half desert = step(0.998h, vc.a) * step(0.08h, vc.r - vc.g) * step(0.08h, vc.g - vc.b);
    half3 gradedNat = lerp(g, vc.rgb, snow);
    gradedNat = lerp(gradedNat, vc.rgb * vc.rgb, desert);
    return lerp(vc.rgb * vc.rgb, gradedNat, natural);   // fixed colours (Built / street / shoulder) are sRGB-looking bytes: squared = linear albedo (flat junction slabs were as bright as lawn)
}

float _PlanetGradeOn, _PlanetTexOn;
half4 _PlanetAvgGrass, _PlanetAvgForest, _PlanetAvgRock, _PlanetAvgBeach;   // globals written by PlanetGround (linear mean colours of the albedo textures)
half4 _PlanetRawAvgGrass, _PlanetRawAvgForest, _PlanetRawAvgRock, _PlanetRawAvgBeach;
half3 PlanetGradeGlobal(half4 vc)
{
    return lerp(vc.rgb, PlanetGradeVC(vc, _PlanetAvgGrass.rgb, _PlanetAvgForest.rgb, _PlanetAvgRock.rgb, _PlanetAvgBeach.rgb), (half)_PlanetGradeOn);
}

/// RG-215: shared low-frequency value noise for near/far macro anti-tiling and aerial relief
half PlanetMacroNoise(float2 nq)
{
    float2 ni = floor(nq), nf = frac(nq);
    nf = nf * nf * (3.0 - 2.0 * nf);
    float h00 = frac(sin(dot(ni, float2(12.9898, 78.233))) * 43758.5453);
    float h10 = frac(sin(dot(ni + float2(1, 0), float2(12.9898, 78.233))) * 43758.5453);
    float h01 = frac(sin(dot(ni + float2(0, 1), float2(12.9898, 78.233))) * 43758.5453);
    float h11 = frac(sin(dot(ni + float2(1, 1), float2(12.9898, 78.233))) * 43758.5453);
    return (half)lerp(lerp(h00, h10, nf.x), lerp(h01, h11, nf.x), nf.y);
}
#endif
