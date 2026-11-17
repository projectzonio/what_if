// RG-187: instanced grass tufts near the camera (PlanetGrass.cs). Per-instance variation from the instance origin, wind sway, shrink to the ground at the fade distance, two-sided.
Shader "NightRacer/PlanetGrass"
{
    Properties { _Fade0 ("Fade start (m)", Float) = 26 _Fade1 ("Fade end (m)", Float) = 40 _Base ("Base colour", Color) = (0.17, 0.27, 0.07, 1) _Tip ("Tip colour", Color) = (0.50, 0.62, 0.22, 1) }
    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }
        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            Cull Off
            ZWrite On
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "PlanetLight.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float _Fade0, _Fade1; half4 _Base, _Tip;
            CBUFFER_END

            struct Attributes { float3 pos : POSITION; float4 uv : TEXCOORD0; };   // pos = world position, uv = (height 0..1, tuft origin xyz)
            struct Varyings { float4 cs : SV_POSITION; half3 col : TEXCOORD0; float3 posWS : TEXCOORD1; };

            float Hash(float2 p) { return frac(sin(dot(p, float2(12.9898, 78.233))) * 43758.5453); }

            Varyings Vert(Attributes i)
            {
                Varyings o;
                float3 org = i.uv.yzw; float hgt = i.uv.x;
                float h = Hash(org.xz * 0.37 + org.y);
                float dist = distance(_WorldSpaceCameraPos, org);
                float shrink = 1.0 - smoothstep(_Fade0, _Fade1, dist);
                float3 wp = i.pos; wp.y = org.y + (wp.y - org.y) * shrink * (0.75 + 0.5 * h);
                float sway = sin(_Time.y * 1.7 + org.x * 0.6 + org.z * 0.4 + h * 6.28) * 0.07 * hgt * hgt;
                wp.x += sway; wp.z += sway * 0.6;
                o.cs = TransformWorldToHClip(wp);
                half3 baseC = _Base.rgb * (0.8 + 0.4 * h), tipC = _Tip.rgb * (0.85 + 0.3 * frac(h * 7.0));
                o.col = lerp(baseC, tipC, (half)hgt);
                o.posWS = wp;
                return o;
            }

            half4 Frag(Varyings i) : SV_Target
            {
                Light l = GetMainLight();
                half3 lit = l.color * 0.55h + PlanetAmbient(half3(0, 1, 0)) * 1.0h;   // RG-192: ambient from the trilight (up), fog as the ground
                half3 c = PlanetFog(i.col * lit, i.posWS);
                return half4(c, 1);
            }
            ENDHLSL
        }
    }
}
