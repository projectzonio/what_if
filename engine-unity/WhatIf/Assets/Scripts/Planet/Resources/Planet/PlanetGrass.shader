// RG-187 / RG-193 / RG-215: GPU-instanced grass tuft cards near the camera (PlanetGrass.cs).
// Samples RG-191 grass_medium_02 4x2 atlas with alpha cutout (fallback to procedural blades when _UseTex = 0),
// receives main-light shadows (_PLANET_RECV), trilight ambient and Kn5MixFog (PlanetLight.hlsl). No shadow casting.
Shader "NightRacer/PlanetGrass"
{
    Properties
    {
        _MainTex ("Grass Atlas (RGBA)", 2D) = "white" {}
        _UseTex ("Use Atlas Texture", Float) = 0
        _Cutoff ("Alpha Cutoff", Range(0, 1)) = 0.42
        _Tint ("Atlas Tint", Color) = (0.58, 0.66, 0.50, 1)
        _Fade0 ("Fade start (m)", Float) = 50
        _Fade1 ("Fade end (m)", Float) = 80
        _Base ("Base colour (fallback)", Color) = (0.17, 0.27, 0.07, 1)
        _Tip ("Tip colour (fallback)", Color) = (0.50, 0.62, 0.22, 1)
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
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile _ _ADDITIONAL_LIGHTS
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "PlanetLight.hlsl"

            TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex);
            CBUFFER_START(UnityPerMaterial)
                float _UseTex, _Cutoff, _Fade0, _Fade1;
                half4 _Tint, _Base, _Tip;
            CBUFFER_END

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
                half2 grassInfo : TEXCOORD3; // (rootHeight 0..1, distFade 0..1)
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
                float dist = distance(_WorldSpaceCameraPos, org);
                float shrink = 1.0 - smoothstep(_Fade0, _Fade1, dist);
                if (shrink <= 0.001)
                {
                    o.cs = float4(0.0, 0.0, 0.0, 1.0);
                    o.col = 0;
                    o.posWS = org;
                    o.uv = i.uv0;
                    o.grassInfo = half2(0.0h, 1.0h);
                    return o;
                }

                float wgt = i.color.a;
                float h = Hash(org.xz * 0.37 + org.y);
                float3 wp = mul(m, float4(i.pos, 1.0)).xyz;
                wp.y = org.y + (wp.y - org.y) * shrink * (0.80 + 0.40 * h);
                float sway = sin(_Time.y * 1.7 + org.x * 0.6 + org.z * 0.4 + h * 6.28) * 0.08 * wgt;
                wp.x += sway;
                wp.z += sway * 0.6;
                o.cs = TransformWorldToHClip(wp);
                if (_UseTex > 0.5)
                {
                    o.col = _Tint.rgb * half3(0.82h + 0.20h * (half)h, 0.84h + 0.20h * (half)frac(h * 7.0), 0.78h + 0.18h * (half)h);
                }
                else
                {
                    half3 baseC = _Base.rgb * (0.8h + 0.35h * (half)h);
                    half3 tipC = _Tip.rgb * (0.82h + 0.22h * (half)frac(h * 7.0));
                    o.col = lerp(baseC, tipC, (half)wgt);
                }
                o.posWS = wp;
                o.uv = i.uv0;
                o.grassInfo = half2(saturate((half)wgt), (half)smoothstep(_Fade0 * 0.65, _Fade1, dist));
                return o;
            }

            half4 Frag(Varyings i) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(i);
                half3 alb = i.col;
                if (_UseTex > 0.5)
                {
                    half4 tex = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, i.uv);
                    clip(tex.a - (half)_Cutoff);
                    alb *= tex.rgb;
                }
                #if defined(_PLANET_RECV)
                Light l = PlanetMainLight(i.posWS);
                #else
                Light l = GetMainLight();
                #endif
                if (_PlanetTexOn > 0.5)
                {
                    half3 groundRef = _PlanetAvgGrass.rgb;
                    alb = lerp(groundRef * 0.65h, alb, smoothstep(0.0h, 0.55h, i.grassInfo.x));
                    alb = lerp(alb, groundRef, i.grassInfo.y);
                }
                half baseNdl = saturate(dot(half3(0, 1, 0), l.direction));
                half ndl = lerp(saturate(baseNdl * 0.62h + 0.30h) * 0.85h, baseNdl * 0.95h, i.grassInfo.y);
                half3 lit = l.color * (ndl * l.shadowAttenuation) + PlanetAmbient(half3(0, 1, 0));
                half3 c = PlanetFog(alb * lit + PlanetAdditionalLights(i.posWS, half3(0, 1, 0), alb), i.posWS);
                return half4(c, 1);
            }
            ENDHLSL
        }
    }
}
