// RG-179/183: What If planet viewer terrain shader: vertex colour x (main light lambert x shadow + ambient), fog, two-sided (RG-192: receives main-light shadows). Used by the far layer and the near water cap.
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
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile _ _ADDITIONAL_LIGHTS
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #define NR_PLANET_AERIAL_MACRO
            #include "PlanetLight.hlsl"
            #include "PlanetWater.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _Tint;
            CBUFFER_END

            struct Attributes { float3 pos : POSITION; float3 nrm : NORMAL; half4 col : COLOR; };
            struct Varyings { float4 cs : SV_POSITION; half3 nrm : TEXCOORD0; half4 col : TEXCOORD1; float3 posWS : TEXCOORD3; };

            Varyings Vert(Attributes i)
            {
                Varyings o;
                o.cs = TransformObjectToHClip(i.pos);
                o.nrm = (half3)TransformObjectToWorldNormal(i.nrm);
                o.col = i.col * _Tint;
                o.posWS = TransformObjectToWorld(i.pos);
                return o;
            }

            half4 Frag(Varyings i) : SV_Target
            {
                half3 worldNormal = normalize(i.nrm);
                half4 vc = i.col;
                half3 graded = PlanetGradeGlobal(vc);
                half3 alb = graded;
                half3 n = worldNormal;
                half ao = 1.0h, rough = 0.9h;
                half w = PlanetWaterAmount(vc.a);

                // RG-215 rework 1: shared aerial macro relief (identical to PlanetGround beyond 210 m -> zero near/far seam)
                if (w < 0.999h && _PlanetMacroOn > 0.5)
                {
                    PlanetEvalAerialMacro(i.posWS, worldNormal, vc, graded, alb, n, ao, rough);
                }

                half3 v = normalize((half3)(_WorldSpaceCameraPos - i.posWS));
                Light l = PlanetMainLight(i.posWS);
                half3 c = (_PlanetMacroOn > 0.5)
                    ? (PlanetShade(alb, n, v, l, ao, rough) + PlanetAdditionalLights(i.posWS, n, alb))
                    : (alb * (PlanetLit(l, n) + PlanetAmbient(n)) + PlanetAdditionalLights(i.posWS, n, alb));
                if (w > 0.001h) c = lerp(c, PlanetWaterShade(vc.rgb, i.posWS, n, l), w);
                c = PlanetFog(c, i.posWS);
                return half4(c, 1);
            }
            ENDHLSL
        }
    }
}
