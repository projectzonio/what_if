// RG-192: planet road ribbon (the WorldGen road mesh of PlanetRoad). uv.x across the ribbon: 0..1 = asphalt, outside = the 1.5 m verge (WorldGenSectorSource quads), uv.y = metres along.
// asphalt: ambientcg-asphalt031 (CC0), verge: polyhaven-grass_path_3 (CC0), both as albedo only. Lighting / shadows / fog as PlanetGround (PlanetLight.hlsl).
Shader "NightRacer/PlanetRoad"
{
    Properties
    {
        _TexAsphalt ("Asphalt", 2D) = "gray" {} _TexVerge ("Verge", 2D) = "gray" {}
        _AvgAsphalt ("avg", Color) = (0.3, 0.3, 0.3, 1)
        _AsphaltTile ("Asphalt tile (m)", Float) = 4
        _RoadWidth ("Assumed ribbon width (m)", Float) = 7
        _Tint ("Tint", Color) = (1, 1, 1, 1)
    }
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
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "PlanetLight.hlsl"

            TEXTURE2D(_TexAsphalt); SAMPLER(sampler_TexAsphalt);
            TEXTURE2D(_TexVerge); SAMPLER(sampler_TexVerge);
            CBUFFER_START(UnityPerMaterial)
                half4 _AvgAsphalt, _Tint; float _AsphaltTile, _RoadWidth;
            CBUFFER_END

            struct Attributes { float3 pos : POSITION; float3 nrm : NORMAL; float2 uv : TEXCOORD0; };
            struct Varyings { float4 cs : SV_POSITION; half3 nrm : TEXCOORD0; float2 uv : TEXCOORD1; float3 posWS : TEXCOORD2; };

            Varyings Vert(Attributes i)
            {
                Varyings o;
                o.cs = TransformObjectToHClip(i.pos);
                o.nrm = (half3)TransformObjectToWorldNormal(i.nrm);
                o.uv = i.uv; o.posWS = TransformObjectToWorld(i.pos);
                return o;
            }

            half4 Frag(Varyings i) : SV_Target
            {
                float u = i.uv.x, v = i.uv.y;
                float2 tuv = float2(u * _RoadWidth, v) / _AsphaltTile;
                half3 asp = SAMPLE_TEXTURE2D(_TexAsphalt, sampler_TexAsphalt, tuv).rgb;
                half3 verge = SAMPLE_TEXTURE2D(_TexVerge, sampler_TexVerge, float2(u * _RoadWidth, v) / 2.4).rgb;
                half3 aspC = asp / max(dot(_AvgAsphalt.rgb, 0.3333h), 0.05h) * 0.2h;   // texture detail around a mean asphalt reflectance of 0.2 (flat colour was 0.18)
                half inRoad = (half)(smoothstep(-0.015, 0.0, u) * (1.0 - smoothstep(1.0, 1.015, u)));
                half edge = (half)smoothstep(0.0, 0.06, min(u, 1.0 - u));   // darker, worn edge into the verge
                half3 alb = lerp(verge * 0.62h, aspC * (0.82h + 0.18h * edge), inRoad) * _Tint.rgb;
                Light l = PlanetMainLight(i.posWS);
                half3 n = normalize(i.nrm);
                half3 c = alb * (PlanetLit(l, n) + PlanetAmbient(n));
                c = PlanetFog(c, i.posWS);
                return half4(c, 1);
            }
            ENDHLSL
        }
    }
}
