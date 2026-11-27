// RG-194: dark window glass shader with subtle sky Fresnel reflection and sun GGX highlight.
Shader "NightRacer/PlanetHouseGlass"
{
    Properties
    {
        _GlassCol ("Glass Base Colour", Color) = (0.025, 0.035, 0.045, 1)
        _SkyCol ("Sky Reflection Tint", Color) = (0.36, 0.48, 0.65, 1)
        _Roughness ("Roughness", Range(0.02, 0.5)) = 0.08
        _Fade ("Fade in start/end, out start/end (m)", Vector) = (-1, -0.5, 1000000, 1000001)
        _Flip ("Invert dither noise", Float) = 0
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
            #include "PlanetLight.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _GlassCol;
                half4 _SkyCol;
                float _Roughness;
                float4 _Fade;
                float _Flip;
            CBUFFER_END
            float _PlanetNightGlow;

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                half3 normalWS : TEXCOORD1;
                float dist : TEXCOORD2;
            };

            Varyings vert(Attributes i)
            {
                UNITY_SETUP_INSTANCE_ID(i);
                Varyings o;
                float4x4 m = GetObjectToWorldMatrix();
                float3 origin = float3(m[0][3], m[1][3], m[2][3]);
                float3 pWS = mul(m, float4(i.positionOS.xyz, 1)).xyz;
                o.positionWS = pWS;
                o.dist = distance(origin, _WorldSpaceCameraPos);
                o.positionCS = TransformWorldToHClip(pWS);
                o.normalWS = (half3)normalize(mul((float3x3)m, i.normalOS));
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                half a = saturate((i.dist - _Fade.x) / max(_Fade.y - _Fade.x, 0.001)) * (1.0 - saturate((i.dist - _Fade.z) / max(_Fade.w - _Fade.z, 0.001)));
                float nz = frac(52.9829189 * frac(dot(i.positionCS.xy, float2(0.06711056, 0.00583715))));
                nz = _Flip > 0.5 ? 1.0 - nz : nz;
                clip(a - nz - 0.0001);

                half3 n = normalize(i.normalWS);
                half3 v = normalize((half3)(_WorldSpaceCameraPos - i.positionWS));
                #if defined(_PLANET_RECV)
                Light l = PlanetMainLight(i.positionWS);
                #else
                Light l = GetMainLight();
                #endif

                half3 col = PlanetShade(_GlassCol.rgb, n, v, l, 0.85h, (half)_Roughness);
                half3 r = reflect(-v, n);
                half fres = 0.04h + 0.45h * pow(1.0h - saturate(dot(n, v)), 3.5h);
                half skyGrad = 0.45h + 0.55h * saturate(r.y * 0.5h + 0.5h);
                half3 skyRefl = max(_SkyCol.rgb * skyGrad, PlanetAmbient(r) * 0.8h);
                col += skyRefl * fres;

                float winHash = frac(sin(dot(floor(i.positionWS.xz * 0.45 + i.positionWS.y * 0.35), float2(12.9898, 78.233))) * 43758.5453);
                half winOn = step(0.32, winHash) * saturate((half)_PlanetNightGlow);
                col += half3(1.0h, 0.72h, 0.34h) * (winOn * 1.15h);

                col = PlanetFog(col, i.positionWS);
                return half4(col, 1);
            }
            ENDHLSL
        }
    }
}
