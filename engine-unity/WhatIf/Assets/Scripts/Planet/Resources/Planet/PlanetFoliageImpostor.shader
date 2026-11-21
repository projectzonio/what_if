// RG-193: cylindrical billboard tree impostor (8 azimuth views in a 4x2 atlas) with GPU instancing, dithered LOD cross-fade, URP lighting and PlanetLight fog.
Shader "NightRacer/PlanetFoliageImpostor"
{
    Properties
    {
        _MainTex ("Impostor Atlas (4x2 RGBA)", 2D) = "white" {}
        _Cutoff ("Alpha Cutoff", Range(0, 1)) = 0.42
        _Tint ("Tint", Color) = (1, 1, 1, 1)
        _Fade ("Fade in start/end, out start/end (m)", Vector) = (-1, -0.5, 1000000, 1000001)
        _Flip ("Invert dither noise", Float) = 1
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
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "PlanetLight.hlsl"

            TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex);
            CBUFFER_START(UnityPerMaterial)
                float _Cutoff;
                half4 _Tint;
                float4 _Fade;
                float _Flip;
            CBUFFER_END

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
                float4 uvCell : TEXCOORD1;
                half3 bbRight : TEXCOORD2;
                half3 upN : TEXCOORD3;
                half3 viewDir : TEXCOORD4;
                half3 tint : TEXCOORD5;
                half lodFade : TEXCOORD6;
            };

            float Hash21(float2 p) { p = frac(p * float2(123.34, 456.21)); p += dot(p, p + 45.32); return frac(p.x * p.y); }

            Varyings vert(Attributes i)
            {
                UNITY_SETUP_INSTANCE_ID(i);
                Varyings o = (Varyings)0;
                float4x4 m = GetObjectToWorldMatrix();
                float3 origin = float3(m[0][3], m[1][3], m[2][3]);
                float3 toCam = _WorldSpaceCameraPos - origin;
                float dist = length(toCam);
                half lodFade = saturate((half)((dist - _Fade.x) / max(_Fade.y - _Fade.x, 0.001))) * (1.0h - saturate((half)((dist - _Fade.z) / max(_Fade.w - _Fade.z, 0.001))));
                if (lodFade <= 0.001h)
                {
                    o.positionCS = float4(0, 0, 0, 1);
                    return o;
                }

                float3 rightO = float3(m[0][0], m[1][0], m[2][0]);
                float3 upO = float3(m[0][1], m[1][1], m[2][1]);
                float3 fwdO = float3(m[0][2], m[1][2], m[2][2]);
                float scale = length(upO);
                float3 upN = upO / max(scale, 1e-5);
                float3 rightN = normalize(rightO);
                float3 fwdN = normalize(fwdO);

                float3 horiz = toCam - upN * dot(toCam, upN);
                float h2 = dot(horiz, horiz);
                float3 viewDir = h2 > 1e-6 ? horiz * rsqrt(h2) : fwdN;
                float3 bbRight = normalize(cross(viewDir, upN));

                // view k in 4x2 atlas: camera sits at (-sin(a), 0, cos(a)) in Unity object space for a = k * 45 deg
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
                o.lodFade = lodFade;
                o.positionCS = TransformWorldToHClip(pWS);
                o.uvCell = float4(uvs, i.uv);
                o.bbRight = (half3)bbRight;
                o.upN = (half3)upN;
                o.viewDir = (half3)viewDir;
                float v = Hash21(origin.xz) * 2.0 - 1.0;
                float v2 = Hash21(origin.zx + 17.3) * 2.0 - 1.0;
                half3 instTint = half3(1.0 + v2 * 0.06, 1.0 + v * 0.04, 1.0 - v2 * 0.06) * (1.0 + v * 0.14);
                o.tint = instTint * _Tint.rgb;
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                half lodFade = i.lodFade;
                if (lodFade < 0.999h)
                {
                    float nz = frac(52.9829189 * frac(dot(i.positionCS.xy, float2(0.06711056, 0.00583715))));
                    nz = _Flip > 0.5 ? 1.0 - nz : nz;
                    clip(lodFade - (half)nz - 0.0001h);
                }

                half4 tex = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, i.uvCell.xy);
                clip(tex.a - (half)_Cutoff);

                float2 cellUv = i.uvCell.zw;
                float2 c = float2(cellUv.x * 2.0 - 1.0, cellUv.y * 1.5 - 0.45);
                half3 crownN = normalize(i.bbRight * (half)c.x + i.upN * (half)max(c.y, 0.15) + i.viewDir * 0.45h);
                half wgt = (half)saturate(length(float2(cellUv.x - 0.5, max(0.0, cellUv.y - 0.22))) * 1.7);
                half ao = lerp(0.50h, 1.0h, wgt);

                Light l = GetMainLight();
                half ndl = saturate((dot(crownN, l.direction) + 0.35h) / 1.35h);
                half back = 0.22h * saturate(dot(-crownN, l.direction));
                half3 lit = l.color * ((ndl + back) * 0.90h) + PlanetAmbient(crownN);
                half3 alb = tex.rgb * (i.tint * ao);
                half3 col = alb * lit;
                col = PlanetFog(col, i.positionWS);
                return half4(col, 1);
            }
            ENDHLSL
        }
    }
}
