// RG-190: Additive Fresnel plasma sheath shader for hypersonic atmospheric reentry.
Shader "NightRacer/PlasmaSheath"
{
    Properties
    {
        _ColorCool ("Cool Plasma (Orange)", Color) = (1.0, 0.32, 0.04, 1)
        _ColorHot ("Hot Plasma (White-Violet)", Color) = (0.95, 0.84, 1.0, 1)
        _Intensity ("Intensity", Range(0, 3)) = 0.0
        _HeatLerp ("Heat Lerp", Range(0, 1)) = 0.0
        _FresnelPow ("Fresnel Power", Range(0.5, 6.0)) = 2.0
        _ScrollSpeed ("Flow Speed", Float) = 7.0
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent+10" "IgnoreProjector" = "True" }
        Pass
        {
            Name "PlasmaForward"
            Tags { "LightMode" = "UniversalForward" }
            Blend One One
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _ColorCool;
                half4 _ColorHot;
                float _Intensity;
                float _HeatLerp;
                float _FresnelPow;
                float _ScrollSpeed;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                half3 normalWS : TEXCOORD1;
                float3 positionOS : TEXCOORD2;
                float3 normalOS : TEXCOORD3;
            };

            Varyings vert(Attributes i)
            {
                Varyings o;
                float3 pWS = TransformObjectToWorld(i.positionOS.xyz);
                o.positionWS = pWS;
                o.positionCS = TransformWorldToHClip(pWS);
                o.normalWS = (half3)TransformObjectToWorldNormal(i.normalOS);
                o.positionOS = i.positionOS.xyz;
                o.normalOS = i.normalOS;
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                if (_Intensity <= 0.001) discard;

                half3 n = normalize(i.normalWS);
                half3 v = normalize((half3)(_WorldSpaceCameraPos - i.positionWS));
                half fresnel = pow(saturate(1.0 - abs(dot(n, v))), (half)_FresnelPow);

                // Windward bias: stronger on nose (+Z) and belly (-Y), still visible on leading edges
                float3 nObj = normalize(i.normalOS);
                half windward = saturate(dot(nObj, float3(0.0, -0.35, 0.94)) * 0.65 + 0.55);

                // Flowing plasma streaks from nose (+Z) toward tail (-Z)
                float t = _Time.y * _ScrollSpeed;
                float streak1 = sin(i.positionOS.z * 3.5 + t + i.positionOS.x * 2.2) * 0.5 + 0.5;
                float streak2 = sin(i.positionOS.z * 7.0 + t * 1.4 - i.positionOS.y * 3.1) * 0.5 + 0.5;
                half flow = (half)(0.70 + 0.30 * (streak1 * 0.6 + streak2 * 0.4));

                half3 col = lerp(_ColorCool.rgb, _ColorHot.rgb, (half)_HeatLerp);
                half alpha = saturate((fresnel * 0.95 + 0.35) * windward * flow) * (half)_Intensity;
                return half4(col * alpha, alpha);
            }
            ENDHLSL
        }
    }
}
