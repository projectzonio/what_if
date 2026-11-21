// RG-202: Poly Haven opaque tree bark/branch shader with GPU instancing, PBR PlanetShade (PlanetLight.hlsl),
// winter snow dusting (_VegParams.z), dithered LOD cross-fade and ShadowCaster. Never clips branches away in winter.
Shader "NightRacer/PlanetFoliageSeasonalBark"
{
    Properties
    {
        _MainTex ("Bark Albedo", 2D) = "gray" {}
        _Tint ("Tint", Color) = (1, 1, 1, 1)
        _Roughness ("Roughness", Range(0.2, 1.0)) = 0.88
        _WindAmp ("Wind Sway (m)", Float) = 0.08
        _WindFreq ("Wind Freq", Float) = 1.6
        _Fade ("Fade in start/end, out start/end (m)", Vector) = (-1, -0.5, 1000000, 1000001)
        _Flip ("Invert dither noise", Float) = 0
        _VegParams ("Default VegParams (growth, season, snow, dither)", Vector) = (1, 3, 0, 1)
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
            #include "PlanetSeasonalVeg.hlsl"

            TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex);
            CBUFFER_START(UnityPerMaterial)
                half4 _Tint;
                float _Roughness;
                float _WindAmp;
                float _WindFreq;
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
                half ao : TEXCOORD4;
                half lodFade : TEXCOORD5;
                half snowClump : TEXCOORD6;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            float Hash21(float2 p) { p = frac(p * float2(123.34, 456.21)); p += dot(p, p + 45.32); return frac(p.x * p.y); }

            Varyings vert(Attributes i)
            {
                UNITY_SETUP_INSTANCE_ID(i);
                Varyings o = (Varyings)0;
                UNITY_TRANSFER_INSTANCE_ID(i, o);
                float4x4 m = GetObjectToWorldMatrix();
                float3 origin = float3(m[0][3], m[1][3], m[2][3]);
                float dist = distance(origin, _WorldSpaceCameraPos);
                half lodFade = saturate((half)((dist - _Fade.x) / max(_Fade.y - _Fade.x, 0.001))) * (1.0h - saturate((half)((dist - _Fade.z) / max(_Fade.w - _Fade.z, 0.001))));
                if (lodFade <= 0.001h)
                {
                    o.positionCS = float4(0, 0, 0, 1);
                    return o;
                }
                float3 pWS = mul(m, float4(i.positionOS.xyz, 1)).xyz;
                float wgt = i.color.a;
                float ph = _Time.y * _WindFreq + origin.x * 0.31 + origin.z * 0.27;
                float3 sway = float3(sin(ph + pWS.y * 0.6), 0.0, cos(ph * 0.83 + pWS.x * 0.5)) * (_WindAmp * wgt);
                pWS += sway;
                o.positionWS = pWS;
                o.lodFade = lodFade;
                o.positionCS = TransformWorldToHClip(pWS);
                o.normalWS = (half3)normalize(mul((float3x3)m, i.normalOS));
                o.uv = i.uv;
                float v = Hash21(origin.xz) * 2.0 - 1.0;
                o.tint = _Tint.rgb * (half3)i.color.rgb * (1.0 + v * 0.12);
                o.ao = lerp(0.55h, 0.95h, saturate((half)(wgt * 2.8)));
                float4 vp = UNITY_ACCESS_INSTANCED_PROP(Props, _VegParams);
                o.snowClump = vp.z > 0.001 ? (half)VegValueNoise(i.positionOS.xz * 0.85 + i.positionOS.y * 0.45 + origin.xz * 0.17) : 0.5h;
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(i);
                half lodFade = i.lodFade;
                if (lodFade < 0.999h)
                {
                    float nz = frac(52.9829189 * frac(dot(i.positionCS.xy, float2(0.06711056, 0.00583715))));
                    nz = _Flip > 0.5 ? 1.0 - nz : nz;
                    clip(lodFade - (half)nz - 0.0001h);
                }

                float4 vp = UNITY_ACCESS_INSTANCED_PROP(Props, _VegParams);
                half3 alb = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, i.uv).rgb * i.tint;
                half3 n = normalize(i.normalWS);
                if (vp.z > 0.001)
                {
                    alb = ApplyPatchyUpwardSnow(alb, n, vp.z, i.snowClump);
                }
                half3 v = normalize((half3)(_WorldSpaceCameraPos - i.positionWS));
                #if defined(_PLANET_RECV)
                Light l = PlanetMainLight(i.positionWS);
                #else
                Light l = GetMainLight();
                #endif
                half3 col = PlanetShade(alb, n, v, l, i.ao, (half)_Roughness) + PlanetAdditionalLights(i.positionWS, n, alb);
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
                float _Roughness;
                float _WindAmp;
                float _WindFreq;
                float4 _Fade;
                float _Flip;
            CBUFFER_END

            UNITY_INSTANCING_BUFFER_START(Props)
                UNITY_DEFINE_INSTANCED_PROP(float4, _VegParams)
            UNITY_INSTANCING_BUFFER_END(Props)

            struct AttrS { float4 positionOS : POSITION; float3 normalOS : NORMAL; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct VarS { float4 positionCS : SV_POSITION; float dist : TEXCOORD0; };

            VarS vertS(AttrS i)
            {
                UNITY_SETUP_INSTANCE_ID(i);
                VarS o = (VarS)0;
                float4x4 m = GetObjectToWorldMatrix();
                float3 origin = float3(m[0][3], m[1][3], m[2][3]);
                float dist = distance(origin, _WorldSpaceCameraPos);
                half lodFade = saturate((half)((dist - _Fade.x) / max(_Fade.y - _Fade.x, 0.001))) * (1.0h - saturate((half)((dist - _Fade.z) / max(_Fade.w - _Fade.z, 0.001))));
                if (lodFade <= 0.001h)
                {
                    o.positionCS = float4(0, 0, 0, 1);
                    return o;
                }
                float3 pWS = mul(m, float4(i.positionOS.xyz, 1)).xyz;
                float3 nWS = normalize(mul((float3x3)m, i.normalOS));
                o.dist = dist;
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
