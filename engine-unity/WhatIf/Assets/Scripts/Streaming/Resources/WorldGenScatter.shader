// RG-154 (V2 of worldgen-vegetation-buildings.md): procedural scatter (trees, bushes, houses). Pattern: Kn5Grass.shader (instanced through Graphics.RenderMeshInstanced).
// albedo = vertex colour (trunk/crown, wall/roof) x a tint from a hash of the instance origin, so the colour variants cost no extra draw call. Main light Lambert + SH ambient + WhatIf fog.
// Opaque. RG-192: ShadowCaster pass (only drawn when the caller asks for shadowCastingMode On: the planet viewer; NightRacer keeps Off) and shadow receiving behind the global keyword
// _PLANET_RECV (set by the planet viewer only; without it the forward pass is unchanged).
Shader "NightRacer/WorldGenScatter"
{
    Properties
    {
        _Variation ("Brightness variation per instance", Range(0, 0.6)) = 0.3
        _Fade ("Fade in start/end, out start/end (m)", Vector) = (-1, -0.5, 1000000, 1000001)
        _Flip ("Invert dither noise (LOD2)", Float) = 0
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }
        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            Cull Back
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
            #include "Assets/Scripts/Planet/Resources/Planet/WhatIfFog.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float _Variation;
                float4 _Fade;   // RG-154 rework: dither cross-fade by camera distance (set per bucket from C#)
                float _Flip;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; float4 color : COLOR; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Varyings { float4 positionCS : SV_POSITION; float3 positionWS : TEXCOORD0; half3 normalWS : TEXCOORD1; half3 albedo : TEXCOORD2; float dist : TEXCOORD3; };

            float Hash21(float2 p) { p = frac(p * float2(123.34, 456.21)); p += dot(p, p + 45.32); return frac(p.x * p.y); }

            Varyings vert(Attributes i)
            {
                UNITY_SETUP_INSTANCE_ID(i);
                Varyings o;
                float4x4 m = GetObjectToWorldMatrix();
                float3 origin = float3(m[0][3], m[1][3], m[2][3]);
                float3 pWS = mul(m, float4(i.positionOS.xyz, 1)).xyz;
                o.positionWS = pWS;
                o.dist = length(origin.xz - _WorldSpaceCameraPos.xz);
                o.positionCS = TransformWorldToHClip(pWS);
                o.normalWS = (half3)normalize(mul((float3x3)m, i.normalOS));
                float v = Hash21(origin.xz) * 2.0 - 1.0;
                float v2 = Hash21(origin.zx + 17.3) * 2.0 - 1.0;
                half3 tint = half3(1.0 + v2 * 0.08, 1.0, 1.0 - v2 * 0.08) * (1.0 + v * _Variation);
                o.albedo = i.color.rgb * tint;
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                // screen-space dither fade (interleaved gradient noise), no blending: fade-in over _Fade.xy, fade-out over _Fade.zw
                half a = saturate((i.dist - _Fade.x) / max(_Fade.y - _Fade.x, 0.001)) * (1.0 - saturate((i.dist - _Fade.z) / max(_Fade.w - _Fade.z, 0.001)));
                float nz = frac(52.9829189 * frac(dot(i.positionCS.xy, float2(0.06711056, 0.00583715))));
                nz = _Flip > 0.5 ? 1.0 - nz : nz;
                clip(a - nz - 0.0001);
#if defined(_PLANET_RECV)
                Light l = GetMainLight(TransformWorldToShadowCoord(i.positionWS));
#else
                Light l = GetMainLight();
#endif
                half3 n = normalize(i.normalWS);
                half ndl = saturate(dot(n, l.direction));
                half3 col = i.albedo * (SampleSH(n) + l.color * (ndl * l.shadowAttenuation));
                col = WiMixFog(col, i.positionWS, unity_FogColor.rgb);
                return half4(col, 1);
            }
            ENDHLSL
        }
        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }
            ZWrite On ZTest LEqual ColorMask 0 Cull Back
            HLSLPROGRAM
            #pragma vertex vertS
            #pragma fragment fragS
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

            float3 _LightDirection;
            CBUFFER_START(UnityPerMaterial)
                float _Variation;
                float4 _Fade;
                float _Flip;
            CBUFFER_END

            struct AttrS { float4 positionOS : POSITION; float3 normalOS : NORMAL; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct VarS { float4 positionCS : SV_POSITION; float dist : TEXCOORD0; };

            VarS vertS(AttrS i)
            {
                UNITY_SETUP_INSTANCE_ID(i);
                VarS o;
                float4x4 m = GetObjectToWorldMatrix();
                float3 origin = float3(m[0][3], m[1][3], m[2][3]);
                float3 pWS = mul(m, float4(i.positionOS.xyz, 1)).xyz;
                float3 nWS = normalize(mul((float3x3)m, i.normalOS));
                o.dist = length(origin.xz - _WorldSpaceCameraPos.xz);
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
                clip(1.0 - step(_Fade.w, i.dist) - 0.5);   // no shadow past the fade-out distance (the instance is gone); the dither cross-fade itself casts fully
                return 0;
            }
            ENDHLSL
        }
    }
}
