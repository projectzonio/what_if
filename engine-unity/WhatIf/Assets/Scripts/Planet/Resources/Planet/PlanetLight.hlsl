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

float _PlanetGradeOn, _PlanetTexOn, _PlanetMacroOn;
half4 _PlanetAvgGrass, _PlanetAvgForest, _PlanetAvgRock, _PlanetAvgBeach;   // globals written by PlanetGround (linear mean colours of the albedo textures)
half4 _PlanetRawAvgGrass, _PlanetRawAvgForest, _PlanetRawAvgRock, _PlanetRawAvgBeach;
half3 PlanetGradeGlobal(half4 vc)
{
    return lerp(vc.rgb, PlanetGradeVC(vc, _PlanetAvgGrass.rgb, _PlanetAvgForest.rgb, _PlanetAvgRock.rgb, _PlanetAvgBeach.rgb), (half)_PlanetGradeOn);
}

float PlanetHash21(float2 c)
{
    float2 p = frac(c * float2(0.1031, 0.1030));
    p += dot(p, p.yx + 33.33);
    return frac((p.x + p.y) * p.x);
}

/// RG-215: shared low-frequency value noise for near/far macro anti-tiling and aerial relief
half PlanetMacroNoise(float2 nq)
{
    float2 ni = floor(nq), nf = frac(nq);
    nf = nf * nf * (3.0 - 2.0 * nf);
    float h00 = PlanetHash21(ni);
    float h10 = PlanetHash21(ni + float2(1, 0));
    float h01 = PlanetHash21(ni + float2(0, 1));
    float h11 = PlanetHash21(ni + float2(1, 1));
    return (half)lerp(lerp(h00, h10, nf.x), lerp(h01, h11, nf.x), nf.y);
}

#ifdef NR_PLANET_AERIAL_MACRO
TEXTURE2D(_PlanetGrassA); SAMPLER(sampler_PlanetGrassA);
TEXTURE2D(_PlanetForestA);
TEXTURE2D(_PlanetRockA); TEXTURE2D(_PlanetRockB);
TEXTURE2D(_PlanetBeachA);

/// RG-215 rework 1: single unified aerial macro evaluation shared identically by PlanetGround (for dist >= 210 m) and PlanetTerrain (far layer).
void PlanetEvalAerialMacro(
    float3 posWS,
    half3 worldNormal,
    half4 vc,
    half3 graded,
    out half3 macroAlb,
    out half3 macroNormal,
    out half macroAo,
    out half macroRough)
{
    macroAlb = graded;
    macroNormal = worldNormal;
    macroAo = 1.0h;
    macroRough = 0.9h;
    if (_PlanetTexOn <= 0.5 || _PlanetMacroOn <= 0.5) return;

    float dist = distance(_WorldSpaceCameraPos, posWS);
    half texFade = 1.0h - (half)smoothstep(18000.0, 45000.0, dist);
    half beachLike = step(0.7h, vc.r) * step(0.65h, vc.g) * step(vc.b, 0.6h) * step(0.4h, vc.b);
    half natural = max(step(0.998h, vc.a), beachLike);
    half snow = (half)smoothstep(0.70, 0.90, vc.b) * step(0.998h, vc.a);
    half mask = texFade * natural * (1.0h - snow * 0.75h);
    if (mask <= 0.001h) return;

    half desert = step(0.998h, vc.a) * step(0.08h, vc.r - vc.g) * step(0.08h, vc.g - vc.b);
    half green = saturate((vc.g - max(vc.r, vc.b)) * 8.0h);
    half forestT = 1.0h - saturate((vc.g - 0.306h) / 0.212h);
    half wf = 0.85h * (half)smoothstep(0.18, 0.85, forestT * green);
    half wb = (half)smoothstep(0.55, 0.72, vc.r) * (1.0h - snow) * (1.0h - desert);
    half slopeRock = (half)smoothstep(0.90, 0.62, abs(worldNormal.y));
    half highRock = (half)smoothstep(-0.01, 0.035, vc.r - vc.g) * (1.0h - wb) * (1.0h - snow) * (1.0h - desert);
    half wr = max(slopeRock, highRock);
    half rest = (1.0h - wr) * (1.0h - wb);
    half4 wDay = half4(rest * (1.0h - wf), rest * wf, wr, (1.0h - wr) * wb);
    half4 wDes = half4(0.0h, 0.0h, wr, 1.0h - wr);
    half4 mw = lerp(wDay, wDes, desert);

    // Large world-space macro scales (55 m & 280 m) + cliff strata + 1400 m regional patchwork
    float2 uvMacro1 = posWS.xz * (1.0 / 55.0);
    float2 uvMacro2 = float2(posWS.z, -posWS.x) * (1.0 / 280.0) + 0.37;
    float2 uvStrata = float2(posWS.x + posWS.z, posWS.y * 1.6) * (1.0 / 48.0);
    float2 uvRock1 = lerp(uvMacro1, uvStrata, slopeRock);
    float2 uvRock2 = lerp(uvMacro2, uvStrata * 0.28 + 0.37, slopeRock * 0.65h);

    half n55 = PlanetMacroNoise(posWS.xz * (1.0 / 85.0));
    half n280 = PlanetMacroNoise(posWS.xz * (1.0 / 320.0) + 17.3);
    half n1400 = PlanetMacroNoise(posWS.xz * (1.0 / 1400.0) + 41.7);
    half tScale = (half)smoothstep(0.25, 0.75, n280);

    half4 aG = 0, aF = 0, aR = 0, aB = 0;
    bool blendScale = dist < 3500.0 && tScale > 0.02h && tScale < 0.98h;
    float2 uvFast = tScale <= 0.5h ? uvMacro1 : uvMacro2;
    if (mw.x > 0.01h) aG = blendScale ? lerp(SAMPLE_TEXTURE2D(_PlanetGrassA, sampler_PlanetGrassA, uvMacro1), SAMPLE_TEXTURE2D(_PlanetGrassA, sampler_PlanetGrassA, uvMacro2), tScale) : SAMPLE_TEXTURE2D(_PlanetGrassA, sampler_PlanetGrassA, uvFast);
    if (mw.y > 0.01h) aF = blendScale ? lerp(SAMPLE_TEXTURE2D(_PlanetForestA, sampler_PlanetGrassA, uvMacro1), SAMPLE_TEXTURE2D(_PlanetForestA, sampler_PlanetGrassA, uvMacro2), tScale) : SAMPLE_TEXTURE2D(_PlanetForestA, sampler_PlanetGrassA, uvFast);
    if (mw.z > 0.01h)
    {
        half tRock = tScale * (1.0h - slopeRock * 0.55h);
        aR = (dist < 3500.0 && tRock > 0.02h && tRock < 0.98h)
            ? lerp(SAMPLE_TEXTURE2D(_PlanetRockA, sampler_PlanetGrassA, uvRock1), SAMPLE_TEXTURE2D(_PlanetRockA, sampler_PlanetGrassA, uvRock2), tRock)
            : SAMPLE_TEXTURE2D(_PlanetRockA, sampler_PlanetGrassA, tRock <= 0.5h ? uvRock1 : uvRock2);
    }
    if (mw.w > 0.01h) aB = blendScale ? lerp(SAMPLE_TEXTURE2D(_PlanetBeachA, sampler_PlanetGrassA, uvMacro1), SAMPLE_TEXTURE2D(_PlanetBeachA, sampler_PlanetGrassA, uvMacro2), tScale) : SAMPLE_TEXTURE2D(_PlanetBeachA, sampler_PlanetGrassA, uvFast);

    half4 hh = half4(aG.a, aF.a, aR.a, aB.a);
    half4 s = (mw + hh) * step(0.01h, mw);
    half4 bw = max(s - (max(max(s.x, s.y), max(s.z, s.w)) - 0.22h), 0.0h) * step(0.01h, mw);
    bw /= max(bw.x + bw.y + bw.z + bw.w, 0.0001h);

    half3 photo = aG.rgb * bw.x + aF.rgb * bw.y + aR.rgb * bw.z + aB.rgb * bw.w;
    half3 avgMix = _PlanetRawAvgGrass.rgb * bw.x + _PlanetRawAvgForest.rgb * bw.y + _PlanetRawAvgRock.rgb * bw.z + _PlanetRawAvgBeach.rgb * bw.w;
    half3 tint = clamp(graded / max(avgMix, 0.02h), 0.55h, 1.45h);
    half patch = (n55 - 0.5h) * 0.24h + (n280 - 0.5h) * 0.30h + (n1400 - 0.5h) * 0.22h;
    half bright = clamp(1.0h + patch, 0.72h, 1.30h);
    half3 meadowShift = lerp(half3(0.92h, 0.99h, 0.86h), half3(1.10h, 1.01h, 0.84h), n280);
    half3 albPhoto = photo * tint * bright * lerp(half3(1, 1, 1), meadowShift, bw.x * (1.0h - desert));
    albPhoto *= (1.0h - 0.16h * bw.y * (1.0h - desert));
    half3 albDesert = graded * clamp(dot(photo, 0.3333h) / max(dot(avgMix, 0.3333h), 0.05h), 0.72h, 1.35h) * bright;
    albPhoto = lerp(albPhoto, albDesert, desert);
    macroAlb = lerp(graded, albPhoto, mask);

    // Forest canopy-floor AO
    macroAo = lerp(1.0h, 0.72h, bw.y * mask * (1.0h - desert));

    // Rock normal, AO and roughness relief on slopes/cliffs
    if (bw.z > 0.02h)
    {
        half4 bR = SAMPLE_TEXTURE2D(_PlanetRockB, sampler_PlanetGrassA, uvRock1);
        half rockW = bw.z * mask;
        macroAo = lerp(macroAo, clamp(bR.r, 0.40h, 1.0h), rockW);
        macroRough = lerp(macroRough, clamp(bR.b, 0.35h, 1.0h), rockW);
        half2 rxy = (half2(bR.a, bR.g) * 2.0h - 1.0h) * (rockW * 0.55h);
        half3 refAxis = abs(worldNormal.y) < 0.99h ? half3(0, 1, 0) : half3(0, 0, 1);
        half3 tX = normalize(cross(refAxis, worldNormal));
        half3 tZ = cross(worldNormal, tX);
        macroNormal = normalize(worldNormal + tX * rxy.x + tZ * rxy.y);
    }
}
#endif
#endif
