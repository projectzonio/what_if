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
                half lodFade : TEXCOORD4;
                half4 seasonWeights : TEXCOORD5; // (autumnT, springT, blossomW, organW)
                half4 noisePhaseWgt : TEXCOORD6; // (phase, extraNoise, wgt, snowFactor)
                half3 ambient : TEXCOORD7;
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
                float3 nWS = normalize(mul((float3x3)m, i.normalOS));
                o.normalWS = (half3)normalize(nWS + float3(0, 0.45, 0));
                o.uv = i.uv;
                float v = Hash21(origin.xz) * 2.0 - 1.0;
                float v2 = Hash21(origin.zx + 17.3) * 2.0 - 1.0;
                half3 instTint = half3(1.0 + v2 * 0.06, 1.0 + v * 0.04, 1.0 - v2 * 0.06) * (1.0 + v * 0.14);
                half ao = lerp((half)_CrownAO, 1.0h, (half)wgt);
                o.tint = instTint * _Tint.rgb * (half3)i.color.rgb * ao;

                float4 vp = UNITY_ACCESS_INSTANCED_PROP(Props, _VegParams);
                float sMod = fmod(max(vp.y, 0.0), 5.0);
                half4 sWeights = half4(0.0h, 0.0h, 0.0h, 1.0h);
                float vPh = 0.5;
                float extraNoise = 0.5;
                if (sMod < 2.90 || sMod > 3.95)
                {
                    vPh = VegValueNoise(i.positionOS.xz * 1.45 + i.positionOS.y * 0.95 + origin.xz * 0.19);
                    float autumnT, springT, blossomW, organW;
                    EvalPolyHavenSeason(sMod, vPh, _Evergreen, autumnT, springT, blossomW, organW);
                    sWeights = half4((half)autumnT, (half)springT, (half)blossomW, (half)organW);
                    if (_Evergreen > 0.5)
                    {
                        extraNoise = VegValueNoise(i.positionOS.xz * 2.1 + i.positionOS.y * 1.4 + origin.xz * 0.27);
                    }
                    else if (blossomW > 0.001 && _BlossomStrength > 0.001)
                    {
                        extraNoise = VegValueNoise(i.uv * 16.0 + i.positionOS.xz * 2.3 + origin.xz * 0.29);
                    }
                }
                else if (vp.z > 0.001 && _Evergreen > 0.5)
                {
                    extraNoise = VegValueNoise(i.positionOS.xz * 2.7 + i.positionOS.y * 1.9 + origin.xz * 0.41);
                }
                o.seasonWeights = sWeights;
                o.noisePhaseWgt = half4((half)vPh, (half)extraNoise, (half)wgt, (half)vp.z);
                o.ambient = PlanetAmbient(o.normalWS);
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

                half4 tex = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, i.uv);
                half organW = i.seasonWeights.w;
                clip(tex.a * organW - (half)_Cutoff);

                half3 seasonalAlb = tex.rgb;
                half autumnT = i.seasonWeights.x;
                half springT = i.seasonWeights.y;
                half blossomW = i.seasonWeights.z;
                if (autumnT > 0.001h || springT > 0.001h || blossomW > 0.001h)
                {
                    if (_Evergreen < 0.5)
                    {
                        seasonalAlb = ApplyPolyHavenSeasonalTint(
                            tex.rgb, i.noisePhaseWgt.x, i.noisePhaseWgt.y, i.noisePhaseWgt.z,
                            autumnT, springT, blossomW,
                            _BlossomColor.rgb, _BlossomStrength, 0.0, half3(0, 1, 0));
                    }
                    else
                    {
                        float4 vp = UNITY_ACCESS_INSTANCED_PROP(Props, _VegParams);
                        float sMod = fmod(max(vp.y, 0.0), 5.0);
                        seasonalAlb = ApplyPolyHavenConiferTint(
                            tex.rgb, sMod, i.noisePhaseWgt.x, i.noisePhaseWgt.y, i.noisePhaseWgt.z, autumnT, springT);
                    }
                }

                half3 n = normalize(i.normalWS);
                half snowAmt = i.noisePhaseWgt.w;
                if (snowAmt > 0.001h)
                {
                    if (_Evergreen > 0.5)
                    {
                        seasonalAlb = ApplyPatchyUpwardSnow(seasonalAlb, n, snowAmt, i.noisePhaseWgt.y);
                    }
                    else
                    {
                        half up = saturate(n.y * 0.8h + 0.2h);
                        seasonalAlb = lerp(seasonalAlb, half3(0.75h, 0.82h, 0.92h), snowAmt * up * 0.50h);
                    }
                }

                Light l = GetMainLight();
                half ndl = saturate((dot(n, l.direction) + 0.35h) / 1.35h);
                half back = 0.22h * saturate(dot(-n, l.direction));
                half3 lit = l.color * ((ndl + back) * 0.90h) + i.ambient;
                half3 alb = seasonalAlb * i.tint;
                half3 col = alb * lit;
                col = PlanetFog(col, i.positionWS);
                return half4(col, 1);
            }
            ENDHLSL
        }
    }
}
