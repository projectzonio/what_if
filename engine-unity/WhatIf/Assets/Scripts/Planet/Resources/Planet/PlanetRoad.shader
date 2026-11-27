// RG-192 rework 1: planet road ribbon (the WorldGen road mesh of PlanetRoad). uv.x across the ribbon: 0..1 = asphalt, outside = the 1.5 m verge (WorldGenSectorSource quads), uv.y = metres along.
// PBR like the Gunsai KN5 road: dark grainy asphalt (ambientcg-asphalt033: albedo + normal + ao + roughness, two scales), white edge lines 0.12 m wide inset 0.25 m, dashed centre line (3 m / 9 m)
// on ribbons >= 6 m, wear noise; verge = polyhaven-gravel_floor_04 (PBR) blending into the ground's mean colour at its outer edge. The ribbon width in metres comes from the screen-space
// derivatives of position and uv (no extra vertex data). Texture set layout, lighting and fog: PlanetLight.hlsl / PlanetGround.LoadSet.
Shader "NightRacer/PlanetRoad"
{
    Properties
    {
        _AspA ("Asphalt A", 2D) = "gray" {} _AspB ("Asphalt B", 2D) = "gray" {}
        _VergeA ("Verge A", 2D) = "gray" {} _VergeB ("Verge B", 2D) = "gray" {}
        _AspGain ("Asphalt albedo gain", Float) = 1.3
        _AvgAsphalt ("avg", Color) = (0.1, 0.1, 0.1, 1)
        _AvgGround ("ground mean (linear)", Color) = (0.2, 0.2, 0.12, 1)
        _AsphaltTile ("Asphalt tile (m)", Float) = 2.5
        _VergeTile ("Verge tile (m)", Float) = 2.4
        _LineWhite ("Line colour", Color) = (0.62, 0.62, 0.6, 1)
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
            #pragma multi_compile _ _ADDITIONAL_LIGHTS
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "PlanetLight.hlsl"

            TEXTURE2D(_AspA); SAMPLER(sampler_AspA); TEXTURE2D(_AspB);
            TEXTURE2D(_VergeA); SAMPLER(sampler_VergeA); TEXTURE2D(_VergeB);
            CBUFFER_START(UnityPerMaterial)
                half4 _AvgAsphalt, _AvgGround, _Tint, _LineWhite; float _AsphaltTile, _VergeTile; half _AspGain;
            CBUFFER_END

            struct Attributes { float3 pos : POSITION; float3 nrm : NORMAL; float2 uv : TEXCOORD0; };
            struct Varyings { float4 cs : SV_POSITION; half3 nrm : TEXCOORD0; float2 uv : TEXCOORD1; float3 posWS : TEXCOORD2; float3 posOS : TEXCOORD3; };

            float _PlanetFlatPatch;

            Varyings Vert(Attributes i)
            {
                Varyings o;
                o.cs = TransformObjectToHClip(i.pos);
                o.nrm = (half3)TransformObjectToWorldNormal(i.nrm);
                o.uv = i.uv; o.posWS = TransformObjectToWorld(i.pos); o.posOS = i.pos;
                return o;
            }

            float Hash(float2 p) { return frac(sin(dot(p, float2(12.9898, 78.233))) * 43758.5453); }
            float VNoise(float2 p) { float2 i = floor(p), f = frac(p); f = f * f * (3.0 - 2.0 * f); return lerp(lerp(Hash(i), Hash(i + float2(1, 0)), f.x), lerp(Hash(i + float2(0, 1)), Hash(i + float2(1, 1)), f.x), f.y); }

            half4 Frag(Varyings i) : SV_Target
            {
                float u = i.uv.x, v = i.uv.y;
                // ribbon frame from the derivatives: dP/du (across, width in metres) and dP/dv (along); StarPatch has uv = (0,0) (det == 0) and uses sector-local metres posOS.xz
                float3 dpx = ddx(i.posWS), dpy = ddy(i.posWS); float2 dux = ddx(i.uv), duy = ddy(i.uv);
                float det = dux.x * duy.y - duy.x * dux.y;
                float3 dPdu = (dpx * duy.y - dpy * dux.y), dPdv = (dpy * dux.x - dpx * duy.x);
                half3 N = normalize(i.nrm);
                half3 T, B; float W = 7.0;
                bool isRibbon = abs(det) > 1e-14;
                if (isRibbon) { dPdu /= det; dPdv /= det; W = clamp(length(dPdu), 2.0, 30.0); T = (half3)normalize(dPdu); B = (half3)normalize(dPdv); }
                else { T = (half3)TransformObjectToWorldDir(float3(1, 0, 0)); B = (half3)TransformObjectToWorldDir(float3(0, 0, 1)); }
                T = normalize(T - N * dot(T, N)); B = normalize(B - N * dot(B, N));

                float xm = u * W;                                   // metres from the left edge (asphalt: 0..W)
                float eu = min(u, 1.0 - u) * W;                     // metres inside the asphalt edge (negative on the verge)
                if (!isRibbon && _PlanetFlatPatch < 0.5) { xm = i.posOS.x; v = i.posOS.z; eu = 1.0; }
                half inRoad = (half)smoothstep(-0.10, 0.04, eu);    // soft gravel-asphalt border
                float outM = max(-eu, 0.0);                         // metres outside the asphalt edge (0 on the asphalt)

                // ---- asphalt: two scales blended by wear noise
                float2 a1 = float2(xm, v) / _AsphaltTile; float2 a2 = float2(xm, v) / (_AsphaltTile * 4.3) + float2(0.31, 0.17);
                float wear = VNoise(float2(xm, v) / 7.0);
                half t = (half)smoothstep(0.3, 0.7, wear);
                half4 pa = lerp(SAMPLE_TEXTURE2D(_AspA, sampler_AspA, a1), SAMPLE_TEXTURE2D(_AspA, sampler_AspA, a2), t * 0.7h);
                half4 pb = SAMPLE_TEXTURE2D(_AspB, sampler_AspA, a1);
                half3 asp = pa.rgb * _AspGain * (0.85h + 0.3h * (half)VNoise(float2(xm, v) / 2.0));
                half aspRough = clamp(pb.b, 0.4h, 1.0h); half2 aspN = half2(pb.a, pb.g) * 2.0h - 1.0h; half aspAo = lerp(1.0h, pb.r, 0.8h);

                // ---- verge: gravel, fading into the ground mean colour on the outer part
                float2 g1 = float2(xm, v) / _VergeTile;
                half4 va = SAMPLE_TEXTURE2D(_VergeA, sampler_VergeA, g1); half4 vb = SAMPLE_TEXTURE2D(_VergeB, sampler_VergeA, g1);
                half3 vergeCol = lerp(va.rgb, dot(va.rgb, 0.3333h).xxx, 0.35h) * 0.8h;   // Gunsai verge is grey gravel, the photo is reddish tan
                half3 vergeAlb = lerp(vergeCol, _AvgGround.rgb * (0.7h + 0.5h * va.a), (half)smoothstep(0.7, 1.5, outM));
                half vergeRough = clamp(vb.b, 0.5h, 1.0h); half2 vergeN = (half2(vb.a, vb.g) * 2.0h - 1.0h) * (1.0h - (half)smoothstep(0.7, 1.5, outM)); half vergeAo = vb.r;

                // ---- markings (asphalt only): white edge lines 0.12 m wide inset 0.25 m, dashed centre line 3 m / 9 m when the ribbon is >= 6 m wide
                float aa = max(fwidth(eu), 0.004);
                float edgeLine = smoothstep(0.25 - aa, 0.25 + aa, eu) * (1.0 - smoothstep(0.37 - aa, 0.37 + aa, eu)) * step(4.5, W);
                float cd = abs(u - 0.5) * W, aac = max(fwidth(cd), 0.004);
                float dash = step(frac(v / 12.0), 0.25);
                float centre = (1.0 - smoothstep(0.06 - aac, 0.06 + aac, cd)) * dash * step(6.0, W);
                half paint = isRibbon ? (half)saturate(edgeLine + centre) * (0.55h + 0.45h * (half)smoothstep(0.25, 0.75, VNoise(float2(xm, v) * 6.0))) : 0.0h;   // worn paint (ribbon only)
                paint *= (half)smoothstep(0.0, 0.1, eu);

                half3 alb = lerp(vergeAlb, asp, inRoad);
                alb = lerp(alb, _LineWhite.rgb, paint * inRoad) * _Tint.rgb;
                half rough = lerp(vergeRough, aspRough, inRoad); rough = lerp(rough, 0.55h, paint * inRoad);
                half ao = lerp(vergeAo, aspAo, inRoad);
                half2 nxy = lerp(vergeN, aspN, inRoad) * (1.0h - paint * inRoad * 0.7h);
                half3 n = normalize(T * nxy.x + B * nxy.y + N * sqrt(saturate(1.0h - dot(nxy, nxy))));
                half3 vdir = normalize((half3)(_WorldSpaceCameraPos - i.posWS));
                Light l = PlanetMainLight(i.posWS);
                half3 c = PlanetShade(alb, n, vdir, l, ao, rough) + PlanetAdditionalLights(i.posWS, n, alb);
                c = PlanetFog(c, i.posWS);
                return half4(c, 1);
            }
            ENDHLSL
        }
    }
}
