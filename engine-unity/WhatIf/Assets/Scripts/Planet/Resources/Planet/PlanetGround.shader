// RG-187 / RG-192 rework 1: What If planet near-sector ground = photo materials (CC0 PBR: albedo + height + normal + ao + roughness) chosen by forest density, slope and height.
// The textures give the final albedo directly (rework 1: the vertex colour was only a pastel biome green modulated by the photo); the vertex colour is graded to the mean photo colour
// (PlanetGradeGlobal, the same grade the far layer applies) and only tints the near albedo by <= +-15 %, so near and far agree at the seam. Transitions are height-blended, two scales (2.35 m
// and 18.8 m, the second one swapped, both periodic in the 256-cell lattice) are blended by low-frequency noise (no visible tile grid). Roads are not drawn here (PlanetRoad).
// Texture set per material: A = albedo rgb (sRGB) + height a, B = ao r, normal y g, roughness b, normal x a (PlanetGround.LoadSet). Lighting: PlanetLight.hlsl (PlanetShade).
Shader "NightRacer/PlanetGround"
{
    Properties
    {
        _Tint ("Tint", Color) = (1, 1, 1, 1)
        _GrassA ("Grass A", 2D) = "gray" {} _GrassB ("Grass B", 2D) = "gray" {}
        _ForestA ("Forest A", 2D) = "gray" {} _ForestB ("Forest B", 2D) = "gray" {}
        _RockA ("Rock A", 2D) = "gray" {} _RockB ("Rock B", 2D) = "gray" {}
        _BeachA ("Beach A", 2D) = "gray" {} _BeachB ("Beach B", 2D) = "gray" {}
        _AvgGrass ("avg", Color) = (0.2, 0.2, 0.2, 1) _AvgForest ("avg", Color) = (0.2, 0.2, 0.2, 1) _AvgRock ("avg", Color) = (0.2, 0.2, 0.2, 1) _AvgBeach ("avg", Color) = (0.2, 0.2, 0.2, 1)
        _UvScale ("Cells to uv", Float) = 2
        _FadeNear ("Detail fade start (m)", Float) = 180
        _FadeFar ("Detail fade end (m)", Float) = 520
        _NormalStrength ("Normal strength", Float) = 1
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }
        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            Cull Off
            ZWrite On
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile _ _ADDITIONAL_LIGHTS
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "PlanetLight.hlsl"

            TEXTURE2D(_GrassA); SAMPLER(sampler_GrassA); TEXTURE2D(_GrassB);
            TEXTURE2D(_ForestA); SAMPLER(sampler_ForestA); TEXTURE2D(_ForestB);
            TEXTURE2D(_RockA); SAMPLER(sampler_RockA); TEXTURE2D(_RockB);
            TEXTURE2D(_BeachA); SAMPLER(sampler_BeachA); TEXTURE2D(_BeachB);
            CBUFFER_START(UnityPerMaterial)
                half4 _Tint; half4 _AvgGrass, _AvgForest, _AvgRock, _AvgBeach;
                float _UvScale, _FadeNear, _FadeFar; half _NormalStrength;
            CBUFFER_END

            struct Attributes { float3 pos : POSITION; float3 nrm : NORMAL; half4 col : COLOR; float4 aux0 : TEXCOORD0; };
            struct Varyings { float4 cs : SV_POSITION; half3 nrm : TEXCOORD0; half4 col : TEXCOORD1; float4 aux0 : TEXCOORD3; float2 uvr : TEXCOORD4; float3 posWS : TEXCOORD5; };

            Varyings Vert(Attributes i)
            {
                Varyings o;
                o.cs = TransformObjectToHClip(i.pos);
                o.nrm = (half3)i.nrm;   // object space: the sector's y is the local up, the slope is nrm.y; x = east, z = north
                o.col = i.col * _Tint;
                o.aux0 = i.aux0; o.uvr = i.aux0.zw * _UvScale;
                o.posWS = TransformObjectToWorld(i.pos);
                return o;
            }

            // one material at two scales: albedo+height (a) and ao/rough/normal (b, fine scale only), t = blend factor of the large scale
            void SampleSet(TEXTURE2D_PARAM(tA, sA), TEXTURE2D_PARAM(tB, sB), float2 uv1, float2 uv2, float2 g1x, float2 g1y, float2 g2x, float2 g2y, half t, out half4 a, out half4 b)
            {
                half4 a1 = SAMPLE_TEXTURE2D_GRAD(tA, sA, uv1, g1x, g1y);
                half4 a2 = SAMPLE_TEXTURE2D_GRAD(tA, sA, uv2, g2x, g2y);
                a = lerp(a1, a2, t);
                b = SAMPLE_TEXTURE2D_GRAD(tB, sA, uv1, g1x, g1y);
            }

            half4 Frag(Varyings i) : SV_Target
            {
                half3 nOS = normalize(i.nrm);
                float2 uv1 = i.uvr; float2 uv2 = float2(uv1.y, uv1.x) * 0.125 + 0.37;
                float2 g1x = ddx(uv1), g1y = ddy(uv1), g2x = ddx(uv2), g2y = ddy(uv2);
                float dist = distance(_WorldSpaceCameraPos, i.posWS);
                half f = 1.0h - (half)smoothstep(_FadeNear, _FadeFar, dist);
                half4 vc = i.col;
                half3 graded = PlanetGradeGlobal(vc);   // vertex palette remapped to the mean photo colour (linear)

                half hgt = (half)i.aux0.y, forest = (half)i.aux0.x;
                half natural = step(0.998h, vc.a);
                half beachLike = step(0.7h, vc.r) * step(0.65h, vc.g) * step(vc.b, 0.6h) * step(0.4h, vc.b);
                half snow = (half)smoothstep(0.70, 0.90, vc.b) * natural;
                half desert = natural * step(0.08h, vc.r - vc.g) * step(0.08h, vc.g - vc.b);
                half under = step(-0.5h, hgt);
                half built = (1.0h - natural) * (1.0h - beachLike);   // Built / shoulder / sea-floor colours: no material, brightness detail only
                half mask = f * (1.0h - snow) * under;

                half3 alb = graded; half ao = 1.0h, rough = 0.9h; half2 nxy = 0;
                if (mask > 0.001h)
                {
                    // ---- weights from slope, height, forest density
                    half wr = max((half)smoothstep(0.9, 0.62, nOS.y), (half)smoothstep(700.0, 1600.0, hgt));
                    half wb = (1.0h - (half)smoothstep(1.6, 3.2, hgt)) * step(-1.0h, hgt);
                    half rest = (1.0h - wr) * (1.0h - wb);
                    half wf = 0.5h * (half)smoothstep(0.35, 0.85, forest);   // forest floor keeps half meadow grass (conifer litter alone reads as bare soil)
                    half4 wDay = half4(rest * (1.0h - wf), rest * wf, wr, (1.0h - wr) * wb);   // grass, forest, rock, beach
                    half4 wDes = half4(0.0h, 0.0h, wr, 1.0h - wr);   // desert: sand/gravel + canyon rock
                    half4 w = lerp(wDay, wDes, desert);
                    // low-frequency noise: anti-tiling blend factor and the brightness variation
                    float2 nq = uv1 * 0.083; float2 ni = floor(nq), nf = frac(nq); nf = nf * nf * (3.0 - 2.0 * nf);
                    float h00 = frac(sin(dot(ni, float2(12.9898, 78.233))) * 43758.5453), h10 = frac(sin(dot(ni + float2(1, 0), float2(12.9898, 78.233))) * 43758.5453);
                    float h01 = frac(sin(dot(ni + float2(0, 1), float2(12.9898, 78.233))) * 43758.5453), h11 = frac(sin(dot(ni + float2(1, 1), float2(12.9898, 78.233))) * 43758.5453);
                    half macro = (half)lerp(lerp(h00, h10, nf.x), lerp(h01, h11, nf.x), nf.y);
                    half t = (half)smoothstep(0.25, 0.75, macro);

                    half4 aG = 0, bG = 0, aF = 0, bF = 0, aR = 0, bR = 0, aB = 0, bB = 0;
                    if (w.x > 0.01h) SampleSet(TEXTURE2D_ARGS(_GrassA, sampler_GrassA), TEXTURE2D_ARGS(_GrassB, sampler_GrassA), uv1, uv2, g1x, g1y, g2x, g2y, t, aG, bG);
                    if (w.y > 0.01h) SampleSet(TEXTURE2D_ARGS(_ForestA, sampler_ForestA), TEXTURE2D_ARGS(_ForestB, sampler_ForestA), uv1, uv2, g1x, g1y, g2x, g2y, t, aF, bF);
                    if (w.z > 0.01h) SampleSet(TEXTURE2D_ARGS(_RockA, sampler_RockA), TEXTURE2D_ARGS(_RockB, sampler_RockA), uv1, uv2, g1x, g1y, g2x, g2y, t, aR, bR);
                    if (w.w > 0.01h) SampleSet(TEXTURE2D_ARGS(_BeachA, sampler_BeachA), TEXTURE2D_ARGS(_BeachB, sampler_BeachA), uv1, uv2, g1x, g1y, g2x, g2y, t, aB, bB);
                    // ---- height blend: the higher the texel (pebble, root) the longer it keeps its weight over the neighbour
                    half4 hh = half4(aG.a, aF.a, aR.a, aB.a);
                    half4 s = (w + hh) * step(0.01h, w);
                    half4 bw = max(s - (max(max(s.x, s.y), max(s.z, s.w)) - 0.22h), 0.0h) * step(0.01h, w);
                    bw /= max(bw.x + bw.y + bw.z + bw.w, 0.0001h);
                    half3 photo = aG.rgb * bw.x + aF.rgb * bw.y + aR.rgb * bw.z + aB.rgb * bw.w;
                    half4 bb = bG * bw.x + bF * bw.y + bR * bw.z + bB * bw.w;
                    half3 avgMix = _AvgGrass.rgb * bw.x + _AvgForest.rgb * bw.y + _AvgRock.rgb * bw.z + _AvgBeach.rgb * bw.w;
                    half3 tint = clamp(graded / max(avgMix, 0.02h), 0.85h, 1.15h);   // vertex colour = weak macro tint only (<= +-15 %)
                    half bright = 0.9h + 0.2h * macro;
                    half3 albPhoto = photo * tint * bright;
                    half3 albDesert = graded * clamp(dot(photo, 0.3333h) / max(dot(avgMix, 0.3333h), 0.05h), 0.72h, 1.35h) * bright;
                    albPhoto = lerp(albPhoto, albDesert, desert);
                    half3 albBuilt = graded * clamp(dot(photo, 0.3333h) / max(dot(avgMix, 0.3333h), 0.02h), 0.6h, 1.5h);
                    half3 albT = lerp(albPhoto, albBuilt, built);
                    alb = lerp(graded, albT, mask);
                    ao = lerp(1.0h, clamp(bb.r, 0.35h, 1.0h), mask);
                    rough = lerp(0.9h, clamp(bb.b, 0.2h, 1.0h), mask);
                    nxy = (half2(bb.a, bb.g) * 2.0h - 1.0h) * (mask * _NormalStrength);
                }

                // normal: object x = east, z = north; the map perturbs the local up-ish normal
                half3 nOS2 = normalize(half3(nOS.x + nxy.x, nOS.y, nOS.z + nxy.y));
                half3 n = normalize(TransformObjectToWorldNormal(nOS2));
                half3 v = normalize((half3)(_WorldSpaceCameraPos - i.posWS));
                Light l = PlanetMainLight(i.posWS);
                half3 c = PlanetShade(alb, n, v, l, ao, rough) + PlanetAdditionalLights(i.posWS, n, alb);
                c = PlanetFog(c, i.posWS);
                return half4(c, 1);
            }
            ENDHLSL
        }
    }
}
