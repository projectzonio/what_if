// RG-179/183: What If planet viewer terrain shader: vertex colour x (main light lambert + flat ambient), linear fog, two-sided, no shadows. Used by the far layer and the near water cap.
// RG-187: vertex alpha ~128 marks water (far sea, near water cap): depth / distance tint, fresnel to the sky colour, scrolling ripples, sun glint (PlanetWater.hlsl). Land is unchanged.
Shader "NightRacer/PlanetTerrain"
{
    Properties { _Tint ("Tint", Color) = (1, 1, 1, 1) }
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
            #pragma multi_compile_fog
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "PlanetWater.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _Tint;
            CBUFFER_END

            struct Attributes { float3 pos : POSITION; float3 nrm : NORMAL; half4 col : COLOR; };
            struct Varyings { float4 cs : SV_POSITION; half3 nrm : TEXCOORD0; half4 col : TEXCOORD1; half fog : TEXCOORD2; float3 posWS : TEXCOORD3; };

            Varyings Vert(Attributes i)
            {
                Varyings o;
                o.cs = TransformObjectToHClip(i.pos);
                o.nrm = (half3)TransformObjectToWorldNormal(i.nrm);
                o.col = i.col * _Tint;
                o.fog = (half)ComputeFogFactor(o.cs.z);
                o.posWS = TransformObjectToWorld(i.pos);
                return o;
            }

            half4 Frag(Varyings i) : SV_Target
            {
                Light l = GetMainLight();
                half3 n = normalize(i.nrm);
                half ndl = saturate(dot(n, l.direction));
                half3 lit = l.color * ndl * 0.95h + half3(0.2h, 0.22h, 0.27h) * (0.55h + 0.45h * n.y);   // RG-183: lambert + flat sky-ish ambient, no spherical-harmonics wash
                half3 c = i.col.rgb * lit;
                half w = PlanetWaterAmount(i.col.a);
                if (w > 0.001h) c = lerp(c, PlanetWaterShade(i.col.rgb, i.posWS, n, l), w);
                c = MixFog(c, i.fog);
                return half4(c, 1);
            }
            ENDHLSL
        }
    }
}
