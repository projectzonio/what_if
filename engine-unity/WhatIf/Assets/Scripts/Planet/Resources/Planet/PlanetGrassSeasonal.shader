// RG-202 / RG-215: GPU-instanced seasonal meadow grass cards near the camera (PlanetGrassSeasonal / PlanetGrassLayer).
// Samples RG-200 meadow_grass_foliage_albedo + _pheno, applies continuous Growth (0..1) and 5-stage Season (0..5),
// receives main-light shadows (_PLANET_RECV), trilight ambient and Kn5MixFog (PlanetLight.hlsl + PlanetSeasonalVeg.hlsl).
Shader "NightRacer/PlanetGrassSeasonal"
{
    Properties
    {
        _MainTex ("Grass Albedo Atlas (RGBA)", 2D) = "white" {}
        _PhenoMap ("Grass Pheno Atlas (RGBA linear)", 2D) = "white" {}
        _Cutoff ("Alpha Cutoff", Range(0, 1)) = 0.40
        _Tint ("Atlas Tint", Color) = (0.74, 0.78, 0.68, 1)
        _Fade0 ("Fade start (m)", Float) = 42
        _Fade1 ("Fade end (m)", Float) = 64
        _ColVar ("Per-tuft colour variation (RG-225)", Float) = 1
        _VegOverride ("Override (growth, season, snow, on)", Vector) = (1, 3, 0, 0)
        _GrassPheno ("Default Pheno (growth, season, snow, clusterPhase)", Vector) = (1, 3, 0, 0.5)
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
            #pragma multi_compile_instancing
            #pragma multi_compile _ _PLANET_RECV
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "PlanetLight.hlsl"
            #include "PlanetSeasonalVeg.hlsl"

            TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex);
            TEXTURE2D(_PhenoMap); SAMPLER(sampler_PhenoMap);
            CBUFFER_START(UnityPerMaterial)
                float _Cutoff, _Fade0, _Fade1, _ColVar;
                half4 _Tint;
                float4 _VegOverride;
            CBUFFER_END

            UNITY_INSTANCING_BUFFER_START(Props)
                UNITY_DEFINE_INSTANCED_PROP(float4, _GrassPheno)
            UNITY_INSTANCING_BUFFER_END(Props)

            struct Attributes
            {
                float3 pos : POSITION;
                float2 uv0 : TEXCOORD0;
                half4 color : COLOR;   // color.a = windWeight
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 cs : SV_POSITION;
                half3 col : TEXCOORD0;
                float3 posWS : TEXCOORD1;
                float2 uv : TEXCOORD2;
                half4 phenoInfo : TEXCOORD3; // (growth, season, snow, clusterPhase)
                half2 grassInfo : TEXCOORD4; // (rootHeight 0..1, distFade 0..1)
                half3 amb : TEXCOORD5;   // RG-225: complete lighting (main light + shadow + ambient), per vertex: no per-fragment shadow-cascade lookup
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            float Hash(float2 p) { return frac(sin(dot(p, float2(12.9898, 78.233))) * 43758.5453); }

            Varyings Vert(Attributes i)
            {
                UNITY_SETUP_INSTANCE_ID(i);
                Varyings o;
                UNITY_TRANSFER_INSTANCE_ID(i, o);
                float4x4 m = GetObjectToWorldMatrix();
                float3 org = float3(m[0][3], m[1][3], m[2][3]);
                float4 instPh = UNITY_ACCESS_INSTANCED_PROP(Props, _GrassPheno);
                float4 pInfo = _VegOverride.w > 0.5 ? float4(_VegOverride.xyz, instPh.w) : instPh;

                float dist = distance(_WorldSpaceCameraPos, org);
                float shrink = 1.0 - smoothstep(_Fade0, _Fade1, dist);
                if (shrink <= 0.001)
                {
                    o.cs = float4(0.0, 0.0, 0.0, 1.0);
                    o.col = 0;
                    o.posWS = org;
                    o.uv = i.uv0;
                    o.phenoInfo = (half4)pInfo;
                    o.grassInfo = half2(0.0h, 1.0h);
                    o.amb = 0;
                    return o;
                }

                float wgt = i.color.a;
                float h = Hash(org.xz * 0.37 + org.y);
                float gScale = lerp(0.35, 1.08, saturate(pInfo.x));

                float3 wp = mul(m, float4(i.pos, 1.0)).xyz;
                wp.y = org.y + (wp.y - org.y) * shrink * gScale * (0.80 + 0.40 * h);
                float sway = sin(_Time.y * 1.7 + org.x * 0.6 + org.z * 0.4 + h * 6.28) * 0.08 * wgt * gScale;
                wp.x += sway;
                wp.z += sway * 0.6;

                o.cs = TransformWorldToHClip(wp);
                half3 colBase = half3(0.82h + 0.18h * (half)h, 0.84h + 0.18h * (half)frac(h * 7.0), 0.78h + 0.16h * (half)h);
                o.col = _Tint.rgb * lerp(half3(0.91h, 0.93h, 0.89h), colBase, (half)_ColVar);
                o.posWS = wp;
                o.uv = i.uv0;
                o.phenoInfo = (half4)pInfo;
                o.grassInfo = half2(saturate((half)wgt), (half)smoothstep(_Fade0 * 0.65, _Fade1, dist));
                half distFade = (half)smoothstep(_Fade0 * 0.65, _Fade1, dist);
                #if defined(_PLANET_RECV)
                Light l = PlanetMainLight(wp);
                #else
                Light l = GetMainLight();
                #endif
                half baseNdl = saturate(dot(half3(0, 1, 0), l.direction));
                half ndl = lerp(saturate(baseNdl * 0.62h + 0.30h) * 0.85h, baseNdl * 0.95h, distFade);
                o.amb = l.color * (ndl * l.shadowAttenuation) + PlanetAmbient(half3(0, 1, 0));
                return o;
            }

            half4 Frag(Varyings i) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(i);
                half4 pheno = SAMPLE_TEXTURE2D(_PhenoMap, sampler_PhenoMap, i.uv);
                float autumnT, springT, organW;
                EvalSeasonalOrgan(pheno.r, pheno.g, i.phenoInfo.w, i.phenoInfo.y, 0.0, autumnT, springT, organW);
                if (organW < 0.02) clip(-1);
                clip(pheno.a * (half)organW - (half)_Cutoff);

                half3 alb = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, i.uv).rgb * i.col;
                alb = ApplySeasonalTint(alb, pheno.r, pheno.g, i.phenoInfo.w, autumnT, springT, i.phenoInfo.z, half3(0, 1, 0));

                half3 lit = i.amb;
                half3 gAlb = alb * lerp(0.75h, 0.96h, (half)pheno.b);
                if (_PlanetTexOn > 0.5)
                {
                    half3 groundRef = _PlanetAvgGrass.rgb;
                    half greenMatch = (1.0h - (half)autumnT) * (1.0h - (half)i.phenoInfo.z) * step((half)pheno.r, 0.489h);
                    half3 groundScale = clamp(groundRef / half3(0.24h, 0.30h, 0.12h), 0.28h, 1.15h);
                    gAlb = lerp(gAlb, gAlb * groundScale * 1.18h, greenMatch);
                    gAlb = lerp(groundRef * 0.65h, gAlb, smoothstep(0.0h, 0.55h, i.grassInfo.x));
                    gAlb = lerp(gAlb, groundRef, i.grassInfo.y);
                }
                half3 c = PlanetFog(gAlb * lit, i.posWS);
                return half4(c, 1);
            }
            ENDHLSL
        }
    }
}
