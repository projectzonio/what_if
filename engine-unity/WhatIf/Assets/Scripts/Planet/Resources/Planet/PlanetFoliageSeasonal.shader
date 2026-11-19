// RG-202: continuous Growth (0..1) + 5-stage Season (0..5) foliage shader with GPU instancing,
// _PhenoMap organ/phase/AO/coverage decoding, complementary Bayer 4x4 stage cross-fade,
// URP main-light shadows (_PLANET_RECV), trilight ambient and Kn5MixFog (PlanetLight.hlsl + PlanetSeasonalVeg.hlsl).
Shader "NightRacer/PlanetFoliageSeasonal"
{
    Properties
    {
        _MainTex ("Foliage Albedo (RGBA)", 2D) = "white" {}
        _BumpMap ("Foliage Normal (RGB)", 2D) = "bump" {}
        _PhenoMap ("Pheno Map (RGBA linear)", 2D) = "white" {}
        _Cutoff ("Alpha Cutoff", Range(0, 1)) = 0.45
        _Tint ("Tint", Color) = (1, 1, 1, 1)
        _CrownAO ("Crown Inner AO", Range(0, 1)) = 0.45
        _WindAmp ("Wind Sway (m)", Float) = 0.08
        _WindFreq ("Wind Freq", Float) = 1.6
        _Evergreen ("Evergreen Retention (0|1)", Float) = 0
        _StageGrowth ("Baked Stage Growth (0..1)", Float) = 1.0
        _Fade ("Fade in start/end, out start/end (m)", Vector) = (-1, -0.5, 1000000, 1000001)
        _Flip ("Invert dither noise", Float) = 0
        _VegParams ("Default VegParams (growth, season, snow, dither)", Vector) = (1, 3, 0, 1)
    }
    SubShader
    {
        Tags { "RenderType" = "TransparentCutout" "RenderPipeline" = "UniversalPipeline" "Queue" = "AlphaTest" }
        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            Cull Off
            ZWrite On
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #pragma multi_compile _ _PLANET_RECV
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "PlanetLight.hlsl"
            #include "PlanetSeasonalVeg.hlsl"

            TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex);
            TEXTURE2D(_BumpMap); SAMPLER(sampler_BumpMap);
            TEXTURE2D(_PhenoMap); SAMPLER(sampler_PhenoMap);
            CBUFFER_START(UnityPerMaterial)
                float _Cutoff;
                half4 _Tint;
                float _CrownAO;
                float _WindAmp;
                float _WindFreq;
                float _Evergreen;
                float _StageGrowth;
                float4 _Fade;
                float _Flip;
            CBUFFER_END

            UNITY_INSTANCING_BUFFER_START(Props)
                UNITY_DEFINE_INSTANCED_PROP(float4, _VegParams)
            UNITY_INSTANCING_BUFFER_END(Props)

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float2 uv : TEXCOORD0;
                float4 color : COLOR; // r=branch_growth_order, g=cluster_random_phase, b=crown_ao, a=wind_weight
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                half3 normalWS : TEXCOORD1;
                float2 uv : TEXCOORD2;
                half4 vcol : TEXCOORD3;
                float dist : TEXCOORD4;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            float Hash21(float2 p) { p = frac(p * float2(123.34, 456.21)); p += dot(p, p + 45.32); return frac(p.x * p.y); }

            Varyings vert(Attributes i)
            {
                UNITY_SETUP_INSTANCE_ID(i);
                Varyings o;
                UNITY_TRANSFER_INSTANCE_ID(i, o);
                float4 vp = UNITY_ACCESS_INSTANCED_PROP(Props, _VegParams);
                float3 posG = ApplySeasonalGrowth(i.positionOS.xyz, i.color.r, vp.x, _StageGrowth);
                float4x4 m = GetObjectToWorldMatrix();
                float3 origin = float3(m[0][3], m[1][3], m[2][3]);
                float3 pWS = mul(m, float4(posG, 1)).xyz;
                float wgt = i.color.a;
                float ph = _Time.y * _WindFreq + origin.x * 0.31 + origin.z * 0.27;
                float3 sway = float3(sin(ph + pWS.y * 0.6), 0.0, cos(ph * 0.83 + pWS.x * 0.5)) * (_WindAmp * wgt);
                pWS += sway;
                o.positionWS = pWS;
                o.dist = distance(origin, _WorldSpaceCameraPos);
                o.positionCS = TransformWorldToHClip(pWS);
                float3 nWS = normalize(mul((float3x3)m, i.normalOS));
                o.normalWS = (half3)normalize(nWS + float3(0, 0.35, 0));
                o.uv = i.uv;

                float v = Hash21(origin.xz) * 2.0 - 1.0;
                float v2 = Hash21(origin.zx + 17.3) * 2.0 - 1.0;
                half3 instTint = half3(1.0 + v2 * 0.05, 1.0 + v * 0.04, 1.0 - v2 * 0.05) * (1.0 + v * 0.12);
                half ao = lerp((half)_CrownAO, 1.0h, (half)i.color.b);
                o.vcol = half4(instTint * _Tint.rgb * ao, (half)i.color.g);
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(i);
                float4 vp = UNITY_ACCESS_INSTANCED_PROP(Props, _VegParams);

                // Complementary growth stage cross-fade + LOD distance fade
                ClipSeasonalDither(i.positionCS.xy, vp.w, _Flip);
                half lodFade = saturate((i.dist - _Fade.x) / max(_Fade.y - _Fade.x, 0.001)) * (1.0 - saturate((i.dist - _Fade.z) / max(_Fade.w - _Fade.z, 0.001)));
                if (lodFade < 0.999)
                {
                    float nz = frac(52.9829189 * frac(dot(i.positionCS.xy, float2(0.06711056, 0.00583715))));
                    nz = _Flip > 0.5 ? 1.0 - nz : nz;
                    clip(lodFade - nz - 0.0001);
                }

                half4 pheno = SAMPLE_TEXTURE2D(_PhenoMap, sampler_PhenoMap, i.uv);
                float autumnT, springT, organW;
                EvalSeasonalOrgan(pheno.r, pheno.g, (float)i.vcol.a, vp.y, _Evergreen, autumnT, springT, organW);
                if (organW < 0.02) clip(-1);
                clip(pheno.a * (half)organW - (half)_Cutoff);

                half4 alb = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, i.uv);
                half3 nTex = SAMPLE_TEXTURE2D(_BumpMap, sampler_BumpMap, i.uv).xyz * 2.0h - 1.0h;
                half3 n = normalize(i.normalWS + half3(nTex.x * 0.35h, nTex.y * 0.25h, 0.0h));

                half3 seasonalAlb = ApplySeasonalTint(alb.rgb, pheno.r, pheno.g, (float)i.vcol.a, autumnT, springT, vp.z, n);

                #if defined(_PLANET_RECV)
                Light l = PlanetMainLight(i.positionWS);
                #else
                Light l = GetMainLight();
                #endif
                half ndl = saturate((dot(n, l.direction) + 0.35h) / 1.35h);
                half back = 0.24h * saturate(dot(-n, l.direction)) * lerp(0.5h, 1.0h, (half)pheno.b);
                half3 lit = l.color * ((ndl + back) * l.shadowAttenuation * 0.90h) + PlanetAmbient(n);
                half3 col = seasonalAlb * i.vcol.rgb * lerp(0.65h, 1.05h, (half)pheno.b) * lit;
                col = PlanetFog(col, i.positionWS);
                return half4(col, 1);
            }
            ENDHLSL
        }
        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }
            ZWrite On ZTest LEqual ColorMask 0 Cull Off
            HLSLPROGRAM
            #pragma vertex vertS
            #pragma fragment fragS
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"
            #include "PlanetLight.hlsl"
            #include "PlanetSeasonalVeg.hlsl"

            float3 _LightDirection;
            TEXTURE2D(_PhenoMap); SAMPLER(sampler_PhenoMap);
            CBUFFER_START(UnityPerMaterial)
                float _Cutoff;
                half4 _Tint;
                float _CrownAO;
                float _WindAmp;
                float _WindFreq;
                float _Evergreen;
                float _StageGrowth;
                float4 _Fade;
                float _Flip;
            CBUFFER_END

            UNITY_INSTANCING_BUFFER_START(Props)
                UNITY_DEFINE_INSTANCED_PROP(float4, _VegParams)
            UNITY_INSTANCING_BUFFER_END(Props)

            struct AttrS { float4 positionOS : POSITION; float3 normalOS : NORMAL; float2 uv : TEXCOORD0; float4 color : COLOR; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct VarS { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; float dist : TEXCOORD1; float cphase : TEXCOORD2; UNITY_VERTEX_INPUT_INSTANCE_ID };

            VarS vertS(AttrS i)
            {
                UNITY_SETUP_INSTANCE_ID(i);
                VarS o;
                UNITY_TRANSFER_INSTANCE_ID(i, o);
                float4 vp = UNITY_ACCESS_INSTANCED_PROP(Props, _VegParams);
                float3 posG = ApplySeasonalGrowth(i.positionOS.xyz, i.color.r, vp.x, _StageGrowth);
                float4x4 m = GetObjectToWorldMatrix();
                float3 origin = float3(m[0][3], m[1][3], m[2][3]);
                float3 pWS = mul(m, float4(posG, 1)).xyz;
                float wgt = i.color.a;
                float ph = _Time.y * _WindFreq + origin.x * 0.31 + origin.z * 0.27;
                pWS += float3(sin(ph + pWS.y * 0.6), 0.0, cos(ph * 0.83 + pWS.x * 0.5)) * (_WindAmp * wgt);
                float3 nWS = normalize(mul((float3x3)m, i.normalOS));
                o.positionCS = TransformWorldToHClip(ApplyShadowBias(pWS, nWS, _LightDirection));
                #if UNITY_REVERSED_Z
                o.positionCS.z = min(o.positionCS.z, o.positionCS.w * UNITY_NEAR_CLIP_VALUE);
                #else
                o.positionCS.z = max(o.positionCS.z, o.positionCS.w * UNITY_NEAR_CLIP_VALUE);
                #endif
                o.uv = i.uv;
                o.dist = distance(origin, _WorldSpaceCameraPos);
                o.cphase = i.color.g;
                return o;
            }

            half4 fragS(VarS i) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(i);
                float4 vp = UNITY_ACCESS_INSTANCED_PROP(Props, _VegParams);
                ClipSeasonalDither(i.positionCS.xy, vp.w, _Flip);
                half4 pheno = SAMPLE_TEXTURE2D(_PhenoMap, sampler_PhenoMap, i.uv);
                float autumnT, springT, organW;
                EvalSeasonalOrgan(pheno.r, pheno.g, i.cphase, vp.y, _Evergreen, autumnT, springT, organW);
                if (organW < 0.02) clip(-1);
                clip(pheno.a * (half)organW - (half)_Cutoff);
                return 0;
            }
            ENDHLSL
        }
    }
}
