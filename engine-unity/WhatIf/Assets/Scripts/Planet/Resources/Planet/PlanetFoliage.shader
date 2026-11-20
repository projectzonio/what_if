// RG-193: alpha-tested foliage cards (trees, saplings, shrubs, ferns) with GPU instancing, dithered LOD cross-fade, wind sway and crown-depth AO from vertex alpha,
// URP main-light shadows (_PLANET_RECV), trilight ambient and Kn5MixFog (PlanetLight.hlsl).
Shader "NightRacer/PlanetFoliage"
{
    Properties
    {
        _MainTex ("Foliage Atlas (RGBA)", 2D) = "white" {}
        _Cutoff ("Alpha Cutoff", Range(0, 1)) = 0.45
        _Tint ("Tint", Color) = (1, 1, 1, 1)
        _CrownAO ("Crown Inner AO", Range(0, 1)) = 0.45
        _WindAmp ("Wind Sway (m)", Float) = 0.08
        _WindFreq ("Wind Freq", Float) = 1.6
        _Fade ("Fade in start/end, out start/end (m)", Vector) = (-1, -0.5, 1000000, 1000001)
        _Flip ("Invert dither noise", Float) = 0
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
            #pragma multi_compile _ _ADDITIONAL_LIGHTS
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "PlanetLight.hlsl"

            TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex);
            CBUFFER_START(UnityPerMaterial)
                float _Cutoff;
                half4 _Tint;
                float _CrownAO;
                float _WindAmp;
                float _WindFreq;
                float4 _Fade;
                float _Flip;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float2 uv : TEXCOORD0;
                float4 color : COLOR;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                half3 normalWS : TEXCOORD1;
                float2 uv : TEXCOORD2;
                half3 tint : TEXCOORD3;
                float dist : TEXCOORD4;
            };

            float Hash21(float2 p) { p = frac(p * float2(123.34, 456.21)); p += dot(p, p + 45.32); return frac(p.x * p.y); }

            Varyings vert(Attributes i)
            {
                UNITY_SETUP_INSTANCE_ID(i);
                Varyings o;
                float4x4 m = GetObjectToWorldMatrix();
                float3 origin = float3(m[0][3], m[1][3], m[2][3]);
                float3 pWS = mul(m, float4(i.positionOS.xyz, 1)).xyz;
                float wgt = i.color.a;
                float ph = _Time.y * _WindFreq + origin.x * 0.31 + origin.z * 0.27;
                float3 sway = float3(sin(ph + pWS.y * 0.6), 0.0, cos(ph * 0.83 + pWS.x * 0.5)) * (_WindAmp * wgt);
                pWS += sway;
                o.positionWS = pWS;
                o.dist = distance(origin, _WorldSpaceCameraPos);
                o.positionCS = TransformWorldToHClip(pWS);
                float3 nWS = normalize(mul((float3x3)m, i.normalOS));
                o.normalWS = (half3)normalize(nWS + float3(0, 0.45, 0));
                o.uv = i.uv;
                float v = Hash21(origin.xz) * 2.0 - 1.0;
                float v2 = Hash21(origin.zx + 17.3) * 2.0 - 1.0;
                half3 instTint = half3(1.0 + v2 * 0.06, 1.0 + v * 0.04, 1.0 - v2 * 0.06) * (1.0 + v * 0.14);
                half ao = lerp((half)_CrownAO, 1.0h, (half)wgt);
                o.tint = instTint * _Tint.rgb * (half3)i.color.rgb * ao;
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                half4 tex = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, i.uv);
                clip(tex.a - (half)_Cutoff);
                half a = saturate((i.dist - _Fade.x) / max(_Fade.y - _Fade.x, 0.001)) * (1.0 - saturate((i.dist - _Fade.z) / max(_Fade.w - _Fade.z, 0.001)));
                float nz = frac(52.9829189 * frac(dot(i.positionCS.xy, float2(0.06711056, 0.00583715))));
                nz = _Flip > 0.5 ? 1.0 - nz : nz;
                clip(a - nz - 0.0001);

                #if defined(_PLANET_RECV)
                Light l = PlanetMainLight(i.positionWS);
                #else
                Light l = GetMainLight();
                #endif
                half3 n = normalize(i.normalWS);
                half ndl = saturate((dot(n, l.direction) + 0.35h) / 1.35h);
                half back = 0.22h * saturate(dot(-n, l.direction));
                half3 lit = l.color * ((ndl + back) * l.shadowAttenuation * 0.90h) + PlanetAmbient(n);
                half3 alb = tex.rgb * i.tint;
                half3 col = alb * lit + PlanetAdditionalLights(i.positionWS, n, alb);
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

            float3 _LightDirection;
            TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex);
            CBUFFER_START(UnityPerMaterial)
                float _Cutoff;
                half4 _Tint;
                float _CrownAO;
                float _WindAmp;
                float _WindFreq;
                float4 _Fade;
                float _Flip;
            CBUFFER_END

            struct AttrS { float4 positionOS : POSITION; float3 normalOS : NORMAL; float2 uv : TEXCOORD0; float4 color : COLOR; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct VarS { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; float dist : TEXCOORD1; };

            VarS vertS(AttrS i)
            {
                UNITY_SETUP_INSTANCE_ID(i);
                VarS o;
                float4x4 m = GetObjectToWorldMatrix();
                float3 origin = float3(m[0][3], m[1][3], m[2][3]);
                float3 pWS = mul(m, float4(i.positionOS.xyz, 1)).xyz;
                float3 nWS = normalize(mul((float3x3)m, i.normalOS));
                o.dist = distance(origin, _WorldSpaceCameraPos);
                o.uv = i.uv;
                float4 cs = TransformWorldToHClip(ApplyShadowBias(pWS, nWS, _LightDirection));
                #if UNITY_REVERSED_Z
                cs.z = min(cs.z, UNITY_NEAR_CLIP_VALUE * cs.w);
                #else
                cs.z = max(cs.z, UNITY_NEAR_CLIP_VALUE * cs.w);
                #endif
                o.positionCS = cs;
                return o;
            }

            half4 fragS(VarS i) : SV_Target
            {
                clip(1.0 - step(_Fade.w, i.dist) - 0.5);
                half alpha = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, i.uv).a;
                clip(alpha - (half)_Cutoff);
                return 0;
            }
            ENDHLSL
        }
    }
}
