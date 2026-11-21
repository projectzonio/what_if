// RG-214: pre-baked soft radial ground canopy shadow quad (2 tris, multiplicative DstColor Zero, no shadow map cost).
Shader "NightRacer/PlanetTreeShadow"
{
    Properties
    {
        _Strength ("Shadow Strength", Range(0, 1)) = 0.52
        _FadeDist ("Fade Start / End (m)", Vector) = (52, 85, 0, 0)
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent-10" }
        Pass
        {
            Name "GroundBlobShadow"
            Tags { "LightMode" = "UniversalForward" }
            Blend DstColor Zero
            ZWrite Off
            ZTest LEqual
            Offset -2, -2
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float _Strength;
                float4 _FadeDist;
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
                float2 uv : TEXCOORD0;
                half fade : TEXCOORD1;
            };

            Varyings vert(Attributes i)
            {
                UNITY_SETUP_INSTANCE_ID(i);
                Varyings o = (Varyings)0;
                float4x4 m = GetObjectToWorldMatrix();
                float3 origin = float3(m[0][3], m[1][3], m[2][3]);
                float dist = distance(origin, _WorldSpaceCameraPos);
                half fade = (half)(1.0 - saturate((dist - _FadeDist.x) / max(_FadeDist.y - _FadeDist.x, 1.0)));
                if (fade <= 0.001h)
                {
                    o.positionCS = float4(0, 0, 0, 1);
                    return o;
                }
                float3 pWS = mul(m, float4(i.positionOS.xyz, 1)).xyz;
                o.positionCS = TransformWorldToHClip(pWS);
                o.uv = i.uv * 2.0 - 1.0;
                o.fade = fade;
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                half r2 = dot(i.uv, i.uv);
                if (r2 >= 1.0h) return half4(1, 1, 1, 1);
                half falloff = (1.0h - r2);
                falloff = falloff * falloff;
                half mult = 1.0h - (half)_Strength * falloff * i.fade;
                return half4(mult, mult, mult, 1.0h);
            }
            ENDHLSL
        }
    }
}
