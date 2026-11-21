// RG-179/183: What If planet viewer terrain shader: vertex colour x (main light lambert x shadow + ambient), fog, two-sided (RG-192: receives main-light shadows). Used by the far layer and the near water cap.
// RG-187: vertex alpha ~128 marks water (far sea, near water cap): depth / distance tint, fresnel to the sky colour, scrolling ripples, sun glint (PlanetWater.hlsl). Land is unchanged.
Shader "NightRacer/PlanetTerrain"
{
    Properties { _Tint ("Tint", Color) = (1, 1, 1, 1) }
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
            #include "PlanetWater.hlsl"

            TEXTURE2D(_PlanetGrassA); SAMPLER(sampler_PlanetGrassA);
            TEXTURE2D(_PlanetForestA);
            TEXTURE2D(_PlanetRockA); TEXTURE2D(_PlanetRockB);
            TEXTURE2D(_PlanetBeachA);

            CBUFFER_START(UnityPerMaterial)
                half4 _Tint;
            CBUFFER_END

            struct Attributes { float3 pos : POSITION; float3 nrm : NORMAL; half4 col : COLOR; };
            struct Varyings { float4 cs : SV_POSITION; half3 nrm : TEXCOORD0; half4 col : TEXCOORD1; float3 posWS : TEXCOORD3; };

            Varyings Vert(Attributes i)
            {
                Varyings o;
                o.cs = TransformObjectToHClip(i.pos);
                o.nrm = (half3)TransformObjectToWorldNormal(i.nrm);
                o.col = i.col * _Tint;
                o.posWS = TransformObjectToWorld(i.pos);
                return o;
            }

            half4 Frag(Varyings i) : SV_Target
            {
                Light l = PlanetMainLight(i.posWS);
                half3 n = normalize(i.nrm);
                half3 v = normalize((half3)(_WorldSpaceCameraPos - i.posWS));
                half4 vc = i.col;
                half3 graded = PlanetGradeGlobal(vc);
                half3 alb = graded;
                half ao = 1.0h, rough = 0.9h;
                half w = PlanetWaterAmount(vc.a);

                // RG-215: aerial macro relief & seamless near/far transition using shared PlanetGround PBR textures (0 extra VRAM)
                if (w < 0.999h && _PlanetTexOn > 0.5)
                {
                    float dist = distance(_WorldSpaceCameraPos, i.posWS);
                    half texFade = 1.0h - (half)smoothstep(18000.0, 45000.0, dist);
                    half beachLike = step(0.7h, vc.r) * step(0.65h, vc.g) * step(vc.b, 0.6h) * step(0.4h, vc.b);
                    half natural = max(step(0.998h, vc.a), beachLike);
                    half snow = smoothstep(0.70h, 0.90h, vc.b) * step(0.998h, vc.a);
                    half mask = texFade * natural * (1.0h - snow * 0.75h);
                    if (mask > 0.001h)
                    {
                        half desert = step(0.998h, vc.a) * step(0.08h, vc.r - vc.g) * step(0.08h, vc.g - vc.b);
                        half green = saturate((vc.g - max(vc.r, vc.b)) * 8.0h);
                        half wf = 0.5h * (1.0h - saturate((vc.g - 0.306h) / 0.212h));
                        half slopeRock = (half)smoothstep(0.90, 0.60, abs(n.y));
                        half wb = smoothstep(0.55h, 0.75h, vc.r) * (1.0h - green);
                        half wr = max((1.0h - green) * (1.0h - wb), slopeRock);
                        half rest = (1.0h - wr) * (1.0h - wb);
                        half4 wDay = half4(rest * (1.0h - wf), rest * wf, wr, (1.0h - wr) * wb);
                        half4 wDes = half4(0.0h, 0.0h, wr, 1.0h - wr);
                        half4 mw = lerp(wDay, wDes, desert);

                        // Multi-scale macro UVs (26 m + 160 m macro + cliff strata)
                        float2 uv1 = i.posWS.xz * (1.0 / 26.0);
                        float2 uv2 = float2(uv1.y, uv1.x) * 0.16 + 0.37;
                        float2 uvStrata = float2(i.posWS.x + i.posWS.z, i.posWS.y * 1.4) * (1.0 / 24.0);
                        float2 uvRock = lerp(uv1, uvStrata, slopeRock);

                        half macro = PlanetMacroNoise(uv1 * 0.65);
                        half macroBig = PlanetMacroNoise(i.posWS.xz * (1.0 / 320.0));
                        half t = (half)smoothstep(0.25, 0.75, macro);

                        half4 aG = 0, aF = 0, aR = 0, aB = 0;
                        if (mw.x > 0.01h) aG = lerp(SAMPLE_TEXTURE2D(_PlanetGrassA, sampler_PlanetGrassA, uv1), SAMPLE_TEXTURE2D(_PlanetGrassA, sampler_PlanetGrassA, uv2), t);
                        if (mw.y > 0.01h) aF = lerp(SAMPLE_TEXTURE2D(_PlanetForestA, sampler_PlanetGrassA, uv1), SAMPLE_TEXTURE2D(_PlanetForestA, sampler_PlanetGrassA, uv2), t);
                        if (mw.z > 0.01h) aR = lerp(SAMPLE_TEXTURE2D(_PlanetRockA, sampler_PlanetGrassA, uvRock), SAMPLE_TEXTURE2D(_PlanetRockA, sampler_PlanetGrassA, uv2), t * (1.0h - slopeRock * 0.6h));
                        if (mw.w > 0.01h) aB = lerp(SAMPLE_TEXTURE2D(_PlanetBeachA, sampler_PlanetGrassA, uv1), SAMPLE_TEXTURE2D(_PlanetBeachA, sampler_PlanetGrassA, uv2), t);

                        half4 hh = half4(aG.a, aF.a, aR.a, aB.a);
                        half4 s = (mw + hh) * step(0.01h, mw);
                        half4 bw = max(s - (max(max(s.x, s.y), max(s.z, s.w)) - 0.22h), 0.0h) * step(0.01h, mw);
                        bw /= max(bw.x + bw.y + bw.z + bw.w, 0.0001h);

                        half3 photo = aG.rgb * bw.x + aF.rgb * bw.y + aR.rgb * bw.z + aB.rgb * bw.w;
                        half3 avgMix = _PlanetRawAvgGrass.rgb * bw.x + _PlanetRawAvgForest.rgb * bw.y + _PlanetRawAvgRock.rgb * bw.z + _PlanetRawAvgBeach.rgb * bw.w;
                        half3 tint = clamp(graded / max(avgMix, 0.02h), 0.80h, 1.22h);
                        half bright = (0.85h + 0.30h * macro) * (0.90h + 0.20h * macroBig);
                        half3 albPhoto = photo * tint * bright;
                        half3 albDesert = graded * clamp(dot(photo, 0.3333h) / max(dot(avgMix, 0.3333h), 0.05h), 0.72h, 1.35h) * bright;
                        albPhoto = lerp(albPhoto, albDesert, desert);
                        alb = lerp(graded, albPhoto, mask);

                        if (bw.z > 0.05h)
                        {
                            half4 bR = SAMPLE_TEXTURE2D(_PlanetRockB, sampler_PlanetGrassA, uvRock);
                            ao = lerp(1.0h, clamp(bR.r, 0.45h, 1.0h), bw.z * mask);
                            rough = lerp(0.9h, clamp(bR.b, 0.35h, 1.0h), bw.z * mask);
                            half2 rxy = (half2(bR.a, bR.g) * 2.0h - 1.0h) * (bw.z * mask * 0.45h);
                            n = normalize(n + half3(rxy.x, 0.0h, rxy.y));
                        }
                    }
                }

                half3 c = PlanetShade(alb, n, v, l, ao, rough) + PlanetAdditionalLights(i.posWS, n, alb);
                if (w > 0.001h) c = lerp(c, PlanetWaterShade(vc.rgb, i.posWS, n, l), w);
                c = PlanetFog(c, i.posWS);
                return half4(c, 1);
            }
            ENDHLSL
        }
    }
}
