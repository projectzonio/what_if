// RG-202: cylindrical billboard seasonal Poly Haven tree impostor (8 azimuth views in 4x2 atlas) with GPU instancing,
// linear-space foliage-vs-trunk classification so distant deciduous crowns shed/bloom/turn autumn synchronously
// with foreground trees while keeping brown trunks/branches intact in winter, URP lighting and PlanetLight fog.
Shader "NightRacer/PlanetFoliageSeasonalImpostor"
{
    Properties
    {
        _MainTex ("Impostor Atlas (4x2 RGBA)", 2D) = "white" {}
        _Cutoff ("Alpha Cutoff", Range(0, 1)) = 0.42
        _Tint ("Tint", Color) = (1, 1, 1, 1)
        _Evergreen ("Evergreen Retention (0|1)", Float) = 0
        _BlossomColor ("Spring Blossom Tint", Color) = (0.85, 0.72, 0.92, 1)
        _BlossomStrength ("Spring Blossom Strength", Range(0, 1)) = 0
        _Fade ("Fade in start/end, out start/end (m)", Vector) = (-1, -0.5, 1000000, 1000001)
        _Flip ("Invert dither noise", Float) = 1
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
                float2 uv : TEXCOORD0;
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
                float2 cellUv : TEXCOORD5;
                float2 originXZ : TEXCOORD6;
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
                float3 rightO = float3(m[0][0], m[1][0], m[2][0]);
                float3 upO = float3(m[0][1], m[1][1], m[2][1]);
                float3 fwdO = float3(m[0][2], m[1][2], m[2][2]);
                float scale = length(upO);
                float3 upN = upO / max(scale, 1e-5);
                float3 rightN = normalize(rightO);
                float3 fwdN = normalize(fwdO);

                float3 toCam = _WorldSpaceCameraPos - origin;
                float3 horiz = toCam - upN * dot(toCam, upN);
                float h2 = dot(horiz, horiz);
                float3 viewDir = h2 > 1e-6 ? horiz * rsqrt(h2) : fwdN;
                float3 bbRight = normalize(cross(viewDir, upN));

                float camX = dot(toCam, rightN);
                float camZ = dot(toCam, fwdN);
                float ang = atan2(-camX, camZ);
                if (ang < 0.0) ang += 6.2831853;
                int k = ((int)floor(ang * 1.27323954 + 0.5)) & 7;
                int col = k & 3;
                int row = k >> 2;
                float2 uvs;
                uvs.x = (col + lerp(0.002, 0.998, i.uv.x)) * 0.25;
                uvs.y = (1.0 - (row + 1) * 0.5) + lerp(0.004, 0.996, i.uv.y) * 0.5;

                float3 pWS = origin + bbRight * (i.positionOS.x * scale) + upN * (i.positionOS.y * scale);
                o.positionWS = pWS;
                o.dist = length(toCam);
                o.positionCS = TransformWorldToHClip(pWS);
                o.normalWS = (half3)normalize(viewDir * 0.55 + upN * 0.83);
                o.uv = uvs;
                o.cellUv = i.uv;
                o.originXZ = origin.xz;
                float v = Hash21(origin.xz) * 2.0 - 1.0;
                float v2 = Hash21(origin.zx + 17.3) * 2.0 - 1.0;
                half3 instTint = half3(1.0 + v2 * 0.06, 1.0 + v * 0.04, 1.0 - v2 * 0.06) * (1.0 + v * 0.14);
                o.tint = instTint * _Tint.rgb;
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
                half3 n = normalize(i.normalWS);

                float sMod = fmod(max(vp.y, 0.0), 5.0);
                if (sMod < 2.90 || sMod > 3.95)
                {
                    // Linear-space green-dominance classifier: trunk/branches (R > G > B) stay intact while foliage/needles respond to seasons.
                    half maxRB = max(tex.r, tex.b);
                    half grNorm = (tex.g - maxRB * 0.92h) / max(tex.g + maxRB, 0.005h);
                    half gbNorm = (tex.g - tex.b * 1.25h) / max(tex.g, 0.005h);
                    half isLeaf = saturate((grNorm + 0.01h) * 10.0h) * saturate(gbNorm * 3.0h);
                    half leafMask = smoothstep(0.05h, 0.35h, isLeaf);

                    float phase = 0.65 * VegValueNoise(i.cellUv * 6.5 + i.originXZ * 0.23)
                                + 0.35 * VegValueNoise(i.cellUv * 15.0 + i.originXZ * 0.51);
                    float autumnT, springT, blossomW, organW;
                    EvalPolyHavenSeason(sMod, phase, _Evergreen, autumnT, springT, blossomW, organW);

                    half effAlpha = tex.a * lerp(1.0h, (half)organW, leafMask);
                    clip(effAlpha - (half)_Cutoff);

                    float impOuter = saturate((i.cellUv.y - 0.25) * 1.4 + abs(i.cellUv.x - 0.5) * 0.85);
                    if (_Evergreen < 0.5)
                    {
                        float fleck = 0.0;
                        if (blossomW > 0.001 && _BlossomStrength > 0.001)
                        {
                            fleck = 0.55 * VegValueNoise(i.cellUv * 12.0 + i.originXZ * 0.43)
                                  + 0.45 * VegValueNoise(i.cellUv * 27.0 + i.originXZ * 0.71);
                        }
                        half3 leafCol = ApplyPolyHavenSeasonalTint(
                            tex.rgb, phase, fleck, impOuter,
                            autumnT, springT, blossomW,
                            _BlossomColor.rgb, _BlossomStrength * 0.85, 0.0, half3(0, 1, 0));
                        seasonalAlb = lerp(tex.rgb, leafCol, leafMask);
                    }
                    else
                    {
                        float patchNoise = VegValueNoise(i.cellUv * 11.0 + i.originXZ * 0.37);
                        half3 needleCol = ApplyPolyHavenConiferTint(
                            tex.rgb, sMod, phase, patchNoise, impOuter, autumnT, springT);
                        seasonalAlb = lerp(tex.rgb, needleCol, leafMask);
                    }
                }
                else
                {
                    clip(tex.a - (half)_Cutoff);
                }

                if (vp.z > 0.001)
                {
                    if (_Evergreen > 0.5)
                    {
                        float snowClump = VegValueNoise(i.cellUv * 12.0 + i.originXZ * 0.41);
                        half3 snowNorm = normalize(half3(0.0h, saturate((half)i.cellUv.y * 1.35h) * 0.85h + 0.15h, 0.2h));
                        seasonalAlb = ApplyPatchyUpwardSnow(seasonalAlb, snowNorm, vp.z, snowClump);
                    }
                    else
                    {
                        half up = saturate(n.y * 0.8h + 0.2h);
                        seasonalAlb = lerp(seasonalAlb, half3(0.75h, 0.82h, 0.92h), (half)(vp.z * up * 0.45));
                    }
                }

                #if defined(_PLANET_RECV)
                Light l = PlanetMainLight(i.positionWS);
                #else
                Light l = GetMainLight();
                #endif
                half ndl = saturate((dot(n, l.direction) + 0.35h) / 1.35h);
                half3 lit = l.color * (ndl * l.shadowAttenuation * 0.90h) + PlanetAmbient(n);
                half3 alb = seasonalAlb * i.tint;
                half3 col = alb * lit + PlanetAdditionalLights(i.positionWS, n, alb);
                col = PlanetFog(col, i.positionWS);
                return half4(col, 1);
            }
            ENDHLSL
        }
    }
}
