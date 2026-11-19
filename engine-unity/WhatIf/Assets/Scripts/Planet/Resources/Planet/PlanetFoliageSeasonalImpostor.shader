// RG-202: cylindrical billboard seasonal tree impostor (8 azimuth views in 4x2 atlas) with GPU instancing,
// _PhenoMap (_impostor_pheno.png) synchronized 5-stage Season + Growth height scaling, URP lighting and PlanetLight fog.
Shader "NightRacer/PlanetFoliageSeasonalImpostor"
{
    Properties
    {
        _MainTex ("Impostor Albedo (4x2 RGBA)", 2D) = "white" {}
        _PhenoMap ("Impostor Pheno (4x2 RGBA linear)", 2D) = "white" {}
        _Cutoff ("Alpha Cutoff", Range(0, 1)) = 0.42
        _Tint ("Tint", Color) = (1, 1, 1, 1)
        _Evergreen ("Evergreen Retention (0|1)", Float) = 0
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
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "PlanetLight.hlsl"
            #include "PlanetSeasonalVeg.hlsl"

            TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex);
            TEXTURE2D(_PhenoMap); SAMPLER(sampler_PhenoMap);
            CBUFFER_START(UnityPerMaterial)
                float _Cutoff;
                half4 _Tint;
                float _Evergreen;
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
                half4 tint : TEXCOORD3; // rgb=tint, a=clusterPhase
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
                float gScale = lerp(0.28, 1.0, saturate(vp.x));

                float4x4 m = GetObjectToWorldMatrix();
                float3 origin = float3(m[0][3], m[1][3], m[2][3]);
                float3 rightO = float3(m[0][0], m[1][0], m[2][0]);
                float3 upO = float3(m[0][1], m[1][1], m[2][1]);
                float3 fwdO = float3(m[0][2], m[1][2], m[2][2]);
                float scale = length(upO) * gScale;
                float3 upN = upO / max(length(upO), 1e-5);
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

                float v = Hash21(origin.xz) * 2.0 - 1.0;
                float v2 = Hash21(origin.zx + 17.3) * 2.0 - 1.0;
                half3 instTint = half3(1.0 + v2 * 0.05, 1.0 + v * 0.04, 1.0 - v2 * 0.05) * (1.0 + v * 0.12);
                o.tint = half4(instTint * _Tint.rgb, (half)Hash21(origin.xz * 0.73 + 3.1));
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

                half4 pheno = SAMPLE_TEXTURE2D(_PhenoMap, sampler_PhenoMap, i.uv);
                float autumnT, springT, organW;
                EvalSeasonalOrgan(pheno.r, pheno.g, (float)i.tint.a, vp.y, _Evergreen, autumnT, springT, organW);
                if (organW < 0.02) clip(-1);
                clip(pheno.a * (half)organW - (half)_Cutoff);

                half4 alb = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, i.uv);
                half3 n = normalize(i.normalWS);
                half3 seasonalAlb = ApplySeasonalTint(alb.rgb, pheno.r, pheno.g, (float)i.tint.a, autumnT, springT, vp.z, n);

                #if defined(_PLANET_RECV)
                Light l = PlanetMainLight(i.positionWS);
                #else
                Light l = GetMainLight();
                #endif
                half ndl = saturate((dot(n, l.direction) + 0.35h) / 1.35h);
                half3 lit = l.color * (ndl * l.shadowAttenuation * 0.90h) + PlanetAmbient(n);
                half3 col = seasonalAlb * i.tint.rgb * lerp(0.70h, 1.05h, (half)pheno.b) * lit;
                col = PlanetFog(col, i.positionWS);
                return half4(col, 1);
            }
            ENDHLSL
        }
    }
}
