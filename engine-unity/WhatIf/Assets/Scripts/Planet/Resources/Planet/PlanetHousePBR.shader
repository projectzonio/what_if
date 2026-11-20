// RG-194: PBR instanced shader for procedural planet houses (walls, roofs, trim/plinth).
// Samples PlanetGround.LoadSet textures (_TexA = albedo+height, _TexB = ao/ny/rough/nx) at full facade sharpness
// and modulates tiling with low-frequency (15-30 m) multiplicative macro variation + subtle Fresnel specular.
Shader "NightRacer/PlanetHousePBR"
{
    Properties
    {
        _TexA ("Albedo (RGB) + Height (A)", 2D) = "gray" {}
        _TexB ("AO (R) + NormalY (G) + Rough (B) + NormalX (A)", 2D) = "bump" {}
        _Tint ("Tint", Color) = (1, 1, 1, 1)
        _UvScale ("UV Scale (repeats/m)", Float) = 0.5
        _NormalStr ("Normal Strength", Range(0, 2)) = 1.0
        _Desaturate ("Desaturate", Range(0, 1)) = 0.15
        _RoughBias ("Roughness Bias", Range(-0.4, 0.4)) = 0.0
        _MacroAmp ("Macro Variation Amp", Range(0, 0.3)) = 0.12
        _MirrorU ("Mirror U (0/1)", Float) = 0
        _Fade ("Fade in start/end, out start/end (m)", Vector) = (-1, -0.5, 1000000, 1000001)
        _Flip ("Invert dither noise", Float) = 0
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }
        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            Cull Back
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

            TEXTURE2D(_TexA); SAMPLER(sampler_TexA);
            TEXTURE2D(_TexB); SAMPLER(sampler_TexB);

            CBUFFER_START(UnityPerMaterial)
                half4 _Tint;
                float _UvScale;
                float _NormalStr;
                float _Desaturate;
                float _RoughBias;
                float _MacroAmp;
                float _MirrorU;
                float4 _Fade;
                float _Flip;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float4 tangentOS : TANGENT;
                float2 uv : TEXCOORD0;
                float4 color : COLOR;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                half3 normalWS : TEXCOORD1;
                half3 tangentWS : TEXCOORD2;
                half3 bitangentWS : TEXCOORD3;
                float2 uv : TEXCOORD4;
                half3 col : TEXCOORD5;
                float dist : TEXCOORD6;
                float3 macroP : TEXCOORD7;
            };

            float Hash21(float2 p) { p = frac(p * float2(123.34, 456.21)); p += dot(p, p + 45.32); return frac(p.x * p.y); }
            float VNoise2(float2 p)
            {
                float2 i = floor(p), f = frac(p);
                f = f * f * (3.0 - 2.0 * f);
                float a = Hash21(i), b = Hash21(i + float2(1, 0)), c = Hash21(i + float2(0, 1)), d = Hash21(i + float2(1, 1));
                return lerp(lerp(a, b, f.x), lerp(c, d, f.x), f.y);
            }

            Varyings vert(Attributes i)
            {
                UNITY_SETUP_INSTANCE_ID(i);
                Varyings o;
                float4x4 m = GetObjectToWorldMatrix();
                float3 origin = float3(m[0][3], m[1][3], m[2][3]);
                float3 pWS = mul(m, float4(i.positionOS.xyz, 1)).xyz;
                o.positionWS = pWS;
                o.dist = distance(origin, _WorldSpaceCameraPos);
                o.positionCS = TransformWorldToHClip(pWS);
                half3 nWS = (half3)normalize(mul((float3x3)m, i.normalOS));
                half3 tWS = (half3)normalize(mul((float3x3)m, i.tangentOS.xyz));
                o.normalWS = nWS;
                o.tangentWS = tWS;
                o.bitangentWS = cross(nWS, tWS) * (half)i.tangentOS.w;
                o.uv = i.uv * _UvScale;
                float v = Hash21(origin.xz) * 2.0 - 1.0;
                o.col = _Tint.rgb * (half3)i.color.rgb * (half)(1.0 + v * 0.06);
                o.macroP = i.positionOS.xyz + origin;
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                half a = saturate((i.dist - _Fade.x) / max(_Fade.y - _Fade.x, 0.001)) * (1.0 - saturate((i.dist - _Fade.z) / max(_Fade.w - _Fade.z, 0.001)));
                float nz = frac(52.9829189 * frac(dot(i.positionCS.xy, float2(0.06711056, 0.00583715))));
                nz = _Flip > 0.5 ? 1.0 - nz : nz;
                clip(a - nz - 0.0001);

                float2 uv = i.uv;
                if (_MirrorU > 0.5) uv.x = 1.0 - abs(frac(uv.x * 0.5) * 2.0 - 1.0);
                half4 ta = SAMPLE_TEXTURE2D(_TexA, sampler_TexA, uv);
                half4 tb = SAMPLE_TEXTURE2D(_TexB, sampler_TexB, uv);

                half lum = dot(ta.rgb, half3(0.299h, 0.587h, 0.114h));
                half3 alb = lerp(ta.rgb, lum.xxx, (half)_Desaturate) * i.col;

                // Low-frequency multiplicative macro variation (15-30 m) without blurring micro-detail
                float m1 = VNoise2(i.macroP.xz / 22.0 + i.macroP.y * 0.04);
                float m2 = VNoise2(i.macroP.xz / 11.0 + float2(7.3, 3.1));
                float macro = (m1 * 0.65 + m2 * 0.35) * 2.0 - 1.0;
                alb *= (half)(1.0 + macro * _MacroAmp);

                half3 tsn = PlanetUnpackNormalXY(half2(tb.a, tb.g), (half)_NormalStr);
                half3 T = normalize(i.tangentWS);
                half3 B = normalize(i.bitangentWS);
                half3 N = normalize(i.normalWS);
                half3 n = normalize(T * tsn.x + B * tsn.y + N * tsn.z);

                half ao = lerp(1.0h, tb.r, 0.85h);
                half rough = clamp(tb.b + (half)_RoughBias + (half)(macro * 0.05), 0.18h, 0.98h);

                half3 v = normalize((half3)(_WorldSpaceCameraPos - i.positionWS));
                #if defined(_PLANET_RECV)
                Light l = PlanetMainLight(i.positionWS);
                #else
                Light l = GetMainLight();
                #endif
                half3 col = PlanetShade(alb, n, v, l, ao, rough) + PlanetAdditionalLights(i.positionWS, n, alb);

                // Subtle grazing Fresnel sky sheen
                half fres = pow(1.0h - saturate(dot(n, v)), 4.0h);
                col += PlanetAmbient(reflect(-v, n)) * fres * (1.0h - rough) * 0.25h * ao;

                col = PlanetFog(col, i.positionWS);
                return half4(col, 1);
            }
            ENDHLSL
        }
        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }
            ZWrite On ZTest LEqual ColorMask 0 Cull Back
            HLSLPROGRAM
            #pragma vertex vertS
            #pragma fragment fragS
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

            float3 _LightDirection;
            CBUFFER_START(UnityPerMaterial)
                half4 _Tint;
                float _UvScale;
                float _NormalStr;
                float _Desaturate;
                float _RoughBias;
                float _MacroAmp;
                float _MirrorU;
                float4 _Fade;
                float _Flip;
            CBUFFER_END

            struct AttrS { float4 positionOS : POSITION; float3 normalOS : NORMAL; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct VarS { float4 positionCS : SV_POSITION; float dist : TEXCOORD0; };

            VarS vertS(AttrS i)
            {
                UNITY_SETUP_INSTANCE_ID(i);
                VarS o;
                float4x4 m = GetObjectToWorldMatrix();
                float3 origin = float3(m[0][3], m[1][3], m[2][3]);
                float3 pWS = mul(m, float4(i.positionOS.xyz, 1)).xyz;
                float3 nWS = normalize(mul((float3x3)m, i.normalOS));
                o.dist = distance(origin, _WorldSpaceCameraPos);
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
                return 0;
            }
            ENDHLSL
        }
    }
}
