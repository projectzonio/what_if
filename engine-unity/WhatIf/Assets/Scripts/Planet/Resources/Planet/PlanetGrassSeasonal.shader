// RG-202: seasonal meadow grass cards near the camera (PlanetGrassSeasonal / PlanetGrassLayer).
// Samples RG-200 meadow_grass_foliage_albedo + _pheno, applies continuous Growth (0..1) and 5-stage Season (0..5),
// receives main-light shadows (_PLANET_RECV), trilight ambient and Kn5MixFog (PlanetLight.hlsl + PlanetSeasonalVeg.hlsl).
Shader "NightRacer/PlanetGrassSeasonal"
{
    Properties
    {
        _MainTex ("Grass Albedo Atlas (RGBA)", 2D) = "white" {}
        _PhenoMap ("Grass Pheno Atlas (RGBA linear)", 2D) = "white" {}
        _Cutoff ("Alpha Cutoff", Range(0, 1)) = 0.40
        _Tint ("Atlas Tint", Color) = (0.85, 0.88, 0.80, 1)
        _Fade0 ("Fade start (m)", Float) = 26
        _Fade1 ("Fade end (m)", Float) = 40
        _VegOverride ("Override (growth, season, snow, on)", Vector) = (1, 3, 0, 0)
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
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile _ _PLANET_RECV
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile _ _ADDITIONAL_LIGHTS
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "PlanetLight.hlsl"
            #include "PlanetSeasonalVeg.hlsl"

            TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex);
            TEXTURE2D(_PhenoMap); SAMPLER(sampler_PhenoMap);
            CBUFFER_START(UnityPerMaterial)
                float _Cutoff, _Fade0, _Fade1;
                half4 _Tint;
                float4 _VegOverride;
            CBUFFER_END

            struct Attributes
            {
                float3 pos : POSITION;
                float2 uv0 : TEXCOORD0;
                float4 uv1 : TEXCOORD1;   // (windWeight, tuft origin xyz)
                float4 uv2 : TEXCOORD2;   // (growth, season, snow, clusterPhase)
            };

            struct Varyings
            {
                float4 cs : SV_POSITION;
                half3 col : TEXCOORD0;
                float3 posWS : TEXCOORD1;
                float2 uv : TEXCOORD2;
                float4 phenoInfo : TEXCOORD3; // (growth, season, snow, clusterPhase)
            };

            float Hash(float2 p) { return frac(sin(dot(p, float2(12.9898, 78.233))) * 43758.5453); }

            Varyings Vert(Attributes i)
            {
                Varyings o;
                float3 org = i.uv1.yzw;
                float wgt = i.uv1.x;
                float h = Hash(org.xz * 0.37 + org.y);
                float4 pInfo = _VegOverride.w > 0.5 ? float4(_VegOverride.xyz, i.uv2.w) : i.uv2;
                float gScale = lerp(0.32, 1.05, saturate(pInfo.x));

                float dist = distance(_WorldSpaceCameraPos, org);
                float shrink = 1.0 - smoothstep(_Fade0, _Fade1, dist);
                float3 wp = i.pos;
                wp.y = org.y + (wp.y - org.y) * shrink * gScale * (0.75 + 0.5 * h);
                float sway = sin(_Time.y * 1.7 + org.x * 0.6 + org.z * 0.4 + h * 6.28) * 0.08 * wgt * gScale;
                wp.x += sway;
                wp.z += sway * 0.6;
                o.cs = TransformWorldToHClip(wp);
                o.col = _Tint.rgb * half3(0.88 + 0.24 * h, 0.88 + 0.24 * frac(h * 7.0), 0.84 + 0.20 * h);
                o.posWS = wp;
                o.uv = i.uv0;
                o.phenoInfo = pInfo;
                return o;
            }

            half4 Frag(Varyings i) : SV_Target
            {
                half4 pheno = SAMPLE_TEXTURE2D(_PhenoMap, sampler_PhenoMap, i.uv);
                float autumnT, springT, organW;
                EvalSeasonalOrgan(pheno.r, pheno.g, i.phenoInfo.w, i.phenoInfo.y, 0.0, autumnT, springT, organW);
                if (organW < 0.02) clip(-1);
                clip(pheno.a * (half)organW - (half)_Cutoff);

                half3 alb = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, i.uv).rgb * i.col;
                alb = ApplySeasonalTint(alb, pheno.r, pheno.g, i.phenoInfo.w, autumnT, springT, i.phenoInfo.z, half3(0, 1, 0));

                #if defined(_PLANET_RECV)
                Light l = PlanetMainLight(i.posWS);
                #else
                Light l = GetMainLight();
                #endif
                half ndl = saturate(dot(half3(0, 1, 0), l.direction) * 0.65h + 0.35h);
                half3 lit = l.color * (ndl * l.shadowAttenuation * 0.85h) + PlanetAmbient(half3(0, 1, 0));
                half3 gAlb = alb * lerp(0.75h, 1.05h, (half)pheno.b);
                half3 c = PlanetFog(gAlb * lit + PlanetAdditionalLights(i.posWS, half3(0, 1, 0), gAlb), i.posWS);
                return half4(c, 1);
            }
            ENDHLSL
        }
    }
}
