// RG-154 (V2 of worldgen-vegetation-buildings.md): procedural scatter (trees, bushes, houses). Pattern: Kn5Grass.shader (instanced through Graphics.RenderMeshInstanced).
// albedo = vertex colour (trunk/crown, wall/roof) x a tint from a hash of the instance origin, so the colour variants cost no extra draw call. Main light Lambert + SH ambient + Kn5 fog.
// Opaque, no shadow caster pass (the generated world casts no shadows, V3), no shadow receiving (no keyword variants).
Shader "NightRacer/WorldGenScatter"
{
    Properties { _Variation ("Brightness variation per instance", Range(0, 0.6)) = 0.3 }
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
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "Assets/Kn5/Shaders/Kn5Fog.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float _Variation;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; float4 color : COLOR; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Varyings { float4 positionCS : SV_POSITION; float3 positionWS : TEXCOORD0; half3 normalWS : TEXCOORD1; half3 albedo : TEXCOORD2; };

            float Hash21(float2 p) { p = frac(p * float2(123.34, 456.21)); p += dot(p, p + 45.32); return frac(p.x * p.y); }

            Varyings vert(Attributes i)
            {
                UNITY_SETUP_INSTANCE_ID(i);
                Varyings o;
                float4x4 m = GetObjectToWorldMatrix();
                float3 origin = float3(m[0][3], m[1][3], m[2][3]);
                float3 pWS = mul(m, float4(i.positionOS.xyz, 1)).xyz;
                o.positionWS = pWS;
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
                Light l = GetMainLight();
                half3 n = normalize(i.normalWS);
                half ndl = saturate(dot(n, l.direction));
                half3 col = i.albedo * (SampleSH(n) + l.color * ndl);
                col = Kn5MixFog(col, i.positionWS, unity_FogColor.rgb);
                return half4(col, 1);
            }
            ENDHLSL
        }
    }
}
