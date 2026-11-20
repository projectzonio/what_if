// RG-187 / RG-193: grass tuft cards near the camera (PlanetGrass.cs). RG-193: samples RG-191 grass_medium_02 4x2 atlas with alpha cutout (fallback to procedural blades when _UseTex = 0),
// receives main-light shadows (_PLANET_RECV), trilight ambient and Kn5MixFog (PlanetLight.hlsl). No shadow casting.
Shader "NightRacer/PlanetGrass"
{
    Properties
    {
        _MainTex ("Grass Atlas (RGBA)", 2D) = "white" {}
        _UseTex ("Use Atlas Texture", Float) = 0
        _Cutoff ("Alpha Cutoff", Range(0, 1)) = 0.42
        _Tint ("Atlas Tint", Color) = (0.58, 0.66, 0.50, 1)
        _Fade0 ("Fade start (m)", Float) = 26
        _Fade1 ("Fade end (m)", Float) = 40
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
                float4 uv1 : TEXCOORD1;   // (windWeight, tuft origin xyz)
            };

            struct Varyings
            {
                float4 cs : SV_POSITION;
                half3 col : TEXCOORD0;
                float3 posWS : TEXCOORD1;
                float2 uv : TEXCOORD2;
            };

            float Hash(float2 p) { return frac(sin(dot(p, float2(12.9898, 78.233))) * 43758.5453); }

            Varyings Vert(Attributes i)
            {
                Varyings o;
                float3 org = i.uv1.yzw;
                float wgt = i.uv1.x;
                float h = Hash(org.xz * 0.37 + org.y);
                float dist = distance(_WorldSpaceCameraPos, org);
                float shrink = 1.0 - smoothstep(_Fade0, _Fade1, dist);
                float3 wp = i.pos;
                wp.y = org.y + (wp.y - org.y) * shrink * (0.75 + 0.5 * h);
                float sway = sin(_Time.y * 1.7 + org.x * 0.6 + org.z * 0.4 + h * 6.28) * 0.08 * wgt;
                wp.x += sway;
                wp.z += sway * 0.6;
                o.cs = TransformWorldToHClip(wp);
                if (_UseTex > 0.5)
                {
                    o.col = _Tint.rgb * half3(0.85 + 0.30 * h, 0.85 + 0.30 * frac(h * 7.0), 0.80 + 0.25 * h);
                }
                else
                {
                    half3 baseC = _Base.rgb * (0.8 + 0.4 * h);
                    half3 tipC = _Tip.rgb * (0.85 + 0.3 * frac(h * 7.0));
                    o.col = lerp(baseC, tipC, (half)wgt);
                }
                o.posWS = wp;
                o.uv = i.uv0;
                return o;
            }

            half4 Frag(Varyings i) : SV_Target
            {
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
                half ndl = saturate(dot(half3(0, 1, 0), l.direction) * 0.65h + 0.35h);
                half3 lit = l.color * (ndl * l.shadowAttenuation * 0.85h) + PlanetAmbient(half3(0, 1, 0));
                half3 c = PlanetFog(alb * lit + PlanetAdditionalLights(i.posWS, half3(0, 1, 0), alb), i.posWS);
                return half4(c, 1);
            }
            ENDHLSL
        }
    }
}
