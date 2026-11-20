// RG-202: Poly Haven seasonal foliage cards (trees, saplings, shrubs, ferns) with GPU instancing,
// 5-stage Season (0..5: bare branches -> buds -> blossoms -> RG-193 summer -> autumn abscission -> bare),
// evergreen retention (zero extra ALU over RG-193), winter snow dusting, dithered LOD cross-fade, URP shadows (_PLANET_RECV), and Kn5MixFog.
Shader "NightRacer/PlanetFoliageSeasonal"
{
    Properties
    {
        _MainTex ("Foliage Atlas (RGBA)", 2D) = "white" {}
        _Cutoff ("Alpha Cutoff", Range(0, 1)) = 0.45
        _Tint ("Tint", Color) = (1, 1, 1, 1)
        _CrownAO ("Crown Inner AO", Range(0, 1)) = 0.45
        _WindAmp ("Wind Sway (m)", Float) = 0.08
        _WindFreq ("Wind Freq", Float) = 1.6
        _Evergreen ("Evergreen Retention (0|1)", Float) = 0
        _BlossomColor ("Spring Blossom Tint", Color) = (0.85, 0.72, 0.92, 1)
        _BlossomStrength ("Spring Blossom Strength", Range(0, 1)) = 0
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
            #pragma multi_compile _ _ADDITIONAL_LIGHTS
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "PlanetLight.hlsl"
            #include "PlanetSeasonalVeg.hlsl"

            TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex);
            CBUFFER_START(UnityPerMaterial)
                float _Cutoff;
                half4 _Tint;
                float _CrownAO;
                float _WindAmp;
                float _WindFreq;
                float _Evergreen;
                half4 _BlossomColor;
                float _BlossomStrength;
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
                float dist : TEXCOORD4;
                float4 posOS_wgt : TEXCOORD5;
                float3 originXZ_vph : TEXCOORD6;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            float Hash21(float2 p) { p = frac(p * float2(123.34, 456.21)); p += dot(p, p + 45.32); return frac(p.x * p.y); }

            Varyings vert(Attributes i)
            {
                UNITY_SETUP_INSTANCE_ID(i);
                Varyings o;
                UNITY_TRANSFER_INSTANCE_ID(i, o);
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
                o.posOS_wgt = float4(i.positionOS.xyz, wgt);
                float vPh = VegValueNoise(i.positionOS.xz * 1.25 + i.positionOS.y * 0.85 + origin.xz * 0.19);
                o.originXZ_vph = float3(origin.xz, vPh);
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(i);
                float4 vp = UNITY_ACCESS_INSTANCED_PROP(Props, _VegParams);

                half lodFade = saturate((i.dist - _Fade.x) / max(_Fade.y - _Fade.x, 0.001)) * (1.0 - saturate((i.dist - _Fade.z) / max(_Fade.w - _Fade.z, 0.001)));
                if (lodFade < 0.999)
                {
                    float nz = frac(52.9829189 * frac(dot(i.positionCS.xy, float2(0.06711056, 0.00583715))));
                    nz = _Flip > 0.5 ? 1.0 - nz : nz;
                    clip(lodFade - nz - 0.0001);
                }

                half4 tex = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, i.uv);
                half3 seasonalAlb = tex.rgb;
                float sMod = fmod(max(vp.y, 0.0), 5.0);
                if (sMod < 2.90 || sMod > 3.95)
                {
                    float phase = lerp(i.originXZ_vph.z, VegValueNoise(i.uv * 10.0 + i.originXZ_vph.xy * 0.31), 0.35);
                    float autumnT, springT, blossomW, organW;
                    EvalPolyHavenSeason(sMod, phase, _Evergreen, autumnT, springT, blossomW, organW);
                    if (organW < 0.02) clip(-1);
                    clip(tex.a * (half)organW - (half)_Cutoff);
                    if (_Evergreen < 0.5)
                    {
                        float fleck = 0.0;
                        if (blossomW > 0.001 && _BlossomStrength > 0.001)
                        {
                            fleck = 0.65 * VegValueNoise(i.uv * 14.0 + i.posOS_wgt.xz * 2.3 + i.originXZ_vph.xy * 0.29)
                                  + 0.35 * VegValueNoise(i.uv * 31.0 + i.posOS_wgt.xy * 3.7);
                        }
                        seasonalAlb = ApplyPolyHavenSeasonalTint(
                            tex.rgb, phase, fleck, i.posOS_wgt.w,
                            autumnT, springT, blossomW,
                            _BlossomColor.rgb, _BlossomStrength, 0.0, half3(0, 1, 0));
                    }
                    else
                    {
                        float patchNoise = VegValueNoise(i.posOS_wgt.xz * 2.1 + i.posOS_wgt.y * 1.4 + i.originXZ_vph.xy * 0.27);
                        seasonalAlb = ApplyPolyHavenConiferTint(
                            tex.rgb, sMod, phase, patchNoise, i.posOS_wgt.w, autumnT, springT);
                    }
                }
                else
                {
                    clip(tex.a - (half)_Cutoff);
                }

                half3 n = normalize(i.normalWS);
                if (vp.z > 0.001)
                {
                    if (_Evergreen > 0.5)
                    {
                        float snowClump = VegValueNoise(i.posOS_wgt.xz * 2.7 + i.posOS_wgt.y * 1.9 + i.originXZ_vph.xy * 0.41);
                        seasonalAlb = ApplyPatchyUpwardSnow(seasonalAlb, n, vp.z, snowClump);
                    }
                    else
                    {
                        half up = saturate(n.y * 0.8h + 0.2h);
                        seasonalAlb = lerp(seasonalAlb, half3(0.75h, 0.82h, 0.92h), (half)(vp.z * up * 0.50));
                    }
                }

                #if defined(_PLANET_RECV)
                Light l = PlanetMainLight(i.positionWS);
                #else
                Light l = GetMainLight();
                #endif
                half ndl = saturate((dot(n, l.direction) + 0.35h) / 1.35h);
                half back = 0.22h * saturate(dot(-n, l.direction));
                half3 lit = l.color * ((ndl + back) * l.shadowAttenuation * 0.90h) + PlanetAmbient(n);
                half3 alb = seasonalAlb * i.tint;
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
            #include "PlanetLight.hlsl"
            #include "PlanetSeasonalVeg.hlsl"

            float3 _LightDirection;
            TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex);
            CBUFFER_START(UnityPerMaterial)
                float _Cutoff;
                half4 _Tint;
                float _CrownAO;
                float _WindAmp;
                float _WindFreq;
                float _Evergreen;
                half4 _BlossomColor;
                float _BlossomStrength;
                float4 _Fade;
                float _Flip;
            CBUFFER_END

            UNITY_INSTANCING_BUFFER_START(Props)
                UNITY_DEFINE_INSTANCED_PROP(float4, _VegParams)
            UNITY_INSTANCING_BUFFER_END(Props)

            struct AttrS { float4 positionOS : POSITION; float3 normalOS : NORMAL; float2 uv : TEXCOORD0; float4 color : COLOR; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct VarS
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                float dist : TEXCOORD1;
                float3 originXZ_vph : TEXCOORD2;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            VarS vertS(AttrS i)
            {
                UNITY_SETUP_INSTANCE_ID(i);
                VarS o;
                UNITY_TRANSFER_INSTANCE_ID(i, o);
                float4x4 m = GetObjectToWorldMatrix();
                float3 origin = float3(m[0][3], m[1][3], m[2][3]);
                float3 pWS = mul(m, float4(i.positionOS.xyz, 1)).xyz;
                float3 nWS = normalize(mul((float3x3)m, i.normalOS));
                o.dist = distance(origin, _WorldSpaceCameraPos);
                o.uv = i.uv;
                float vPh = VegValueNoise(i.positionOS.xz * 1.25 + i.positionOS.y * 0.85 + origin.xz * 0.19);
                o.originXZ_vph = float3(origin.xz, vPh);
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
                UNITY_SETUP_INSTANCE_ID(i);
                clip(1.0 - step(_Fade.w, i.dist) - 0.5);
                half alpha = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, i.uv).a;
                if (_Evergreen < 0.5)
                {
                    float4 vp = UNITY_ACCESS_INSTANCED_PROP(Props, _VegParams);
                    float sMod = fmod(max(vp.y, 0.0), 5.0);
                    if (sMod < 2.24 || sMod > 4.10)
                    {
                        float phase = lerp(i.originXZ_vph.z, VegValueNoise(i.uv * 10.0 + i.originXZ_vph.xy * 0.31), 0.35);
                        float autumnT, springT, blossomW, organW;
                        EvalPolyHavenSeason(sMod, phase, 0.0, autumnT, springT, blossomW, organW);
                        if (organW < 0.02) clip(-1);
                        clip(alpha * (half)organW - (half)_Cutoff);
                        return 0;
                    }
                }
                clip(alpha - (half)_Cutoff);
                return 0;
            }
            ENDHLSL
        }
    }
}
