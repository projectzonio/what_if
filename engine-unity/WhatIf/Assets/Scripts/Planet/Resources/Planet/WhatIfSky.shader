// Three-colour gradient sky with sun disc and optional procedural clouds for PlanetLabWorld.
Shader "WhatIf/Sky"
{
    Properties
    {
        _Zenith ("Zenith", Color) = (0.20, 0.42, 0.80, 1)
        _Horizon ("Horizon", Color) = (0.70, 0.80, 0.92, 1)
        _Ground ("Ground", Color) = (0.30, 0.31, 0.33, 1)
        _SunDir ("Direction towards the sun", Vector) = (0, 1, 0, 0)
        _SunColor ("Sun colour", Color) = (1, 0.96, 0.88, 1)
        _SunSize ("Sun disc half angle (rad)", Float) = 0.02
        _CloudMode ("Clouds: 0 off, 1 static, 2 drift", Float) = 0
        _CloudCover ("Cloud cover 0..1", Float) = 0.75
        _CloudScale ("Cloud scale (cells per unit of the sky plane)", Float) = 1.2
        _CloudSpeed ("Cloud drift (plane units per second)", Float) = 0.004
    }
    SubShader
    {
        Tags { "Queue" = "Background" "RenderType" = "Background" "PreviewType" = "Skybox" }
        Cull Off ZWrite Off
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            fixed4 _Zenith, _Horizon, _Ground, _SunColor;
            float4 _SunDir;
            float _SunSize, _CloudMode, _CloudCover, _CloudScale, _CloudSpeed;

            float hash21(float2 p) { p = frac(p * float2(123.34, 456.21)); p += dot(p, p + 45.32); return frac(p.x * p.y); }
            float vnoise(float2 p)
            {
                float2 i = floor(p), f = frac(p), u = f * f * (3.0 - 2.0 * f);
                return lerp(lerp(hash21(i), hash21(i + float2(1, 0)), u.x), lerp(hash21(i + float2(0, 1)), hash21(i + float2(1, 1)), u.x), u.y);
            }
            float fbm(float2 p) { float a = 0.5, s = 0; for (int k = 0; k < 4; k++) { s += a * vnoise(p); p = p * 2.03 + 17.1; a *= 0.5; } return s; }

            struct v2f { float4 pos : SV_POSITION; float3 dir : TEXCOORD0; };

            v2f vert(float4 v : POSITION)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v);
                o.dir = v.xyz;
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                float3 d = normalize(i.dir);
                float h = d.y;
                float3 col = h >= 0 ? lerp(_Horizon.rgb, _Zenith.rgb, pow(saturate(h), 0.55)) : lerp(_Horizon.rgb, _Ground.rgb, saturate(-h * 6));
                float c = dot(d, normalize(_SunDir.xyz));
                float disc = smoothstep(cos(_SunSize * 1.6), cos(_SunSize), c);
                float glow = pow(saturate(c), 48) * 0.35 + pow(saturate(c), 6) * 0.08;
                col += _SunColor.rgb * (disc * 4 + glow) * step(0, h + 0.05);
                if (_CloudMode > 0.5 && h > 0.0)
                {
                    float2 p = d.xz / (h + 0.18) * _CloudScale + float2(_Time.y * _CloudSpeed * (_CloudMode > 1.5 ? 1 : 0), 0);
                    float n = fbm(p);
                    float dens = smoothstep(1.0 - _CloudCover * 0.75, 1.0 - _CloudCover * 0.75 + 0.22, n) * smoothstep(0.0, 0.14, h);
                    float2 sd = normalize(_SunDir.xz + 1e-4);
                    float lit = saturate(0.55 + (fbm(p + sd * 0.12) - n) * 4.0);
                    float3 cloud = lerp(_Horizon.rgb * 0.62, float3(1, 1, 1) * 0.98, lit);
                    col = lerp(col, cloud, dens * 0.92);
                }
                return fixed4(col, 1);
            }
            ENDCG
        }
    }
    Fallback Off
}
