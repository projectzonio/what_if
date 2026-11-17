// RG-187: What If planet near-sector ground: CC0 albedo detail (grass / forest floor / rock / beach by forest density, slope and height) modulating the vertex colour
// (texture / its average colour, so the mean colour of the far layer is kept), crisp asphalt + shoulder from the baked signed road distance (aux0.x, half width aux0.y, reliability aux1.z),
// everything fades to the plain vertex colour with camera distance (no seam at the near / far switch). Lighting as PlanetTerrain: lambert + flat ambient, no shadows.
Shader "NightRacer/PlanetGround"
{
    Properties
    {
        _Tint ("Tint", Color) = (1, 1, 1, 1)
        _TexGrass ("Grass", 2D) = "gray" {} _TexForest ("Forest", 2D) = "gray" {} _TexRock ("Rock", 2D) = "gray" {} _TexBeach ("Beach", 2D) = "gray" {} _TexAsphalt ("Asphalt", 2D) = "gray" {} _TexShoulder ("Shoulder", 2D) = "gray" {}
        _AvgGrass ("avg", Color) = (0.5, 0.5, 0.5, 1) _AvgForest ("avg", Color) = (0.5, 0.5, 0.5, 1) _AvgRock ("avg", Color) = (0.5, 0.5, 0.5, 1) _AvgBeach ("avg", Color) = (0.5, 0.5, 0.5, 1) _AvgAsphalt ("avg", Color) = (0.3, 0.3, 0.3, 1) _AvgShoulder ("avg", Color) = (0.4, 0.35, 0.3, 1)
        _UvScale ("Cells to uv", Float) = 2
        _FadeNear ("Detail fade start (m)", Float) = 180
        _FadeFar ("Detail fade end (m)", Float) = 520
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
            #pragma multi_compile_fog
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            TEXTURE2D(_TexGrass); SAMPLER(sampler_TexGrass);
            TEXTURE2D(_TexForest); SAMPLER(sampler_TexForest);
            TEXTURE2D(_TexRock); SAMPLER(sampler_TexRock);
            TEXTURE2D(_TexBeach); SAMPLER(sampler_TexBeach);
            TEXTURE2D(_TexAsphalt); SAMPLER(sampler_TexAsphalt);
            TEXTURE2D(_TexShoulder); SAMPLER(sampler_TexShoulder);
            CBUFFER_START(UnityPerMaterial)
                half4 _Tint; half4 _AvgGrass, _AvgForest, _AvgRock, _AvgBeach, _AvgAsphalt, _AvgShoulder;
                float _UvScale, _FadeNear, _FadeFar;
            CBUFFER_END

            struct Attributes { float3 pos : POSITION; float3 nrm : NORMAL; half4 col : COLOR; float4 aux0 : TEXCOORD0; float4 aux1 : TEXCOORD1; };
            struct Varyings { float4 cs : SV_POSITION; half3 nrm : TEXCOORD0; half4 col : TEXCOORD1; half fog : TEXCOORD2; float4 aux0 : TEXCOORD3; float3 uvr : TEXCOORD4; float3 posWS : TEXCOORD5; };

            Varyings Vert(Attributes i)
            {
                Varyings o;
                o.cs = TransformObjectToHClip(i.pos);
                o.nrm = (half3)i.nrm;   // object space: the sector's y is the local up, the slope is nrm.y
                o.col = i.col * _Tint;
                o.fog = (half)ComputeFogFactor(o.cs.z);
                o.aux0 = i.aux0; o.uvr = float3(i.aux1.xy * _UvScale, i.aux1.z);
                o.posWS = TransformObjectToWorld(i.pos);
                return o;
            }

            half4 Frag(Varyings i) : SV_Target
            {
                half3 nOS = normalize(i.nrm);
                float2 uv = i.uvr.xy; float2 gx = ddx(uv), gy = ddy(uv);
                float dist = distance(_WorldSpaceCameraPos, i.posWS);
                half f = 1.0h - (half)smoothstep(_FadeNear, _FadeFar, dist);
                half3 vc = i.col.rgb;

                // ---- natural ground: weights from slope, height, forest density
                half hgt = (half)i.aux0.w, forest = (half)i.aux0.z;
                half wr = max((half)smoothstep(0.9, 0.62, nOS.y), (half)smoothstep(700.0, 1600.0, hgt));
                half wb = (1.0h - (half)smoothstep(1.6, 3.2, hgt)) * step(-1.0h, hgt);
                half rest = (1.0h - wr) * (1.0h - wb);
                half wf = (half)smoothstep(0.35, 0.85, forest);
                half wForest = rest * wf, wGrass = rest * (1.0h - wf), wRock = wr, wBeach = (1.0h - wr) * wb;
                half3 ratio = 1.0h;
                if (f > 0.001h)
                {
                    half3 acc = 0;
                    if (wGrass > 0.01h) acc += wGrass * SAMPLE_TEXTURE2D_GRAD(_TexGrass, sampler_TexGrass, uv, gx, gy).rgb / _AvgGrass.rgb;
                    if (wForest > 0.01h) acc += wForest * SAMPLE_TEXTURE2D_GRAD(_TexForest, sampler_TexForest, uv, gx, gy).rgb / _AvgForest.rgb;
                    if (wRock > 0.01h) acc += wRock * SAMPLE_TEXTURE2D_GRAD(_TexRock, sampler_TexRock, uv, gx, gy).rgb / _AvgRock.rgb;
                    if (wBeach > 0.01h) acc += wBeach * SAMPLE_TEXTURE2D_GRAD(_TexBeach, sampler_TexBeach, uv, gx, gy).rgb / _AvgBeach.rgb;
                    half wsum = wGrass * step(0.01h, wGrass) + wForest * step(0.01h, wForest) + wRock * step(0.01h, wRock) + wBeach * step(0.01h, wBeach);
                    acc = wsum > 0.001h ? acc / wsum : 1.0h;
                    half snow = (half)smoothstep(0.70, 0.90, vc.b);   // snow colour (232,236,240): no ground detail on it
                    half under = step(-0.5h, hgt);                      // sea floor keeps the plain colour
                    ratio = lerp(1.0h, clamp(acc, 0.35h, 2.2h), f * (1.0h - snow) * under);
                }
                // low-frequency brightness variation breaks the 2.4 m tile repetition
                float2 nq = uv * 0.083; float2 ni = floor(nq), nf = frac(nq); nf = nf * nf * (3.0 - 2.0 * nf);
                float h00 = frac(sin(dot(ni, float2(12.9898, 78.233))) * 43758.5453), h10 = frac(sin(dot(ni + float2(1, 0), float2(12.9898, 78.233))) * 43758.5453);
                float h01 = frac(sin(dot(ni + float2(0, 1), float2(12.9898, 78.233))) * 43758.5453), h11 = frac(sin(dot(ni + float2(1, 1), float2(12.9898, 78.233))) * 43758.5453);
                half macro = (half)lerp(lerp(h00, h10, nf.x), lerp(h01, h11, nf.x), nf.y);
                ratio *= lerp(1.0h, 0.78h + 0.44h * macro, f);
                half3 land = vc * ratio;

                // ---- roads: signed distance to the centreline, half width, reliability (both neighbours near a road); the edge is anti-aliased with the pixel derivative of e
                half3 alb = land;
                float rel = i.uvr.z;
                float e = abs(i.aux0.x) - i.aux0.y;
                float aa = max(fwidth(e) * 0.8, 0.02);
                if (rel > 0.45 && i.aux0.y > 0.01)
                {
                    half rm = (half)(1.0 - smoothstep(-aa, aa, e));
                    half sm = (half)((1.0 - smoothstep(-aa, aa, e - 1.4)) * (1.0 - rm));   // 1.4 m verge
                    half3 asphalt = _AvgAsphalt.rgb * 0.62h, shoulder = _AvgShoulder.rgb;
                    if (f > 0.001h && (rm > 0.01h || sm > 0.01h))
                    {
                        if (rm > 0.01h) asphalt = lerp(asphalt, SAMPLE_TEXTURE2D_GRAD(_TexAsphalt, sampler_TexAsphalt, uv, gx, gy).rgb * 0.62h, f);
                        if (sm > 0.01h) shoulder = lerp(shoulder, SAMPLE_TEXTURE2D_GRAD(_TexShoulder, sampler_TexShoulder, uv, gx, gy).rgb, f);
                    }
                    alb = lerp(alb, shoulder * 0.9h, sm * 0.85h);
                    alb = lerp(alb, asphalt, rm);
                }

                Light l = GetMainLight();
                half3 n = normalize(TransformObjectToWorldNormal(nOS));
                half ndl = saturate(dot(n, l.direction));
                half3 lit = l.color * ndl * 0.95h + half3(0.2h, 0.22h, 0.27h) * (0.55h + 0.45h * n.y);
                half3 c = alb * lit;
                c = MixFog(c, i.fog);
                return half4(c, 1);
            }
            ENDHLSL
        }
    }
}
