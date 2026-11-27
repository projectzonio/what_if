// RG-187: shared water look of the far layer sea and the near water cap (included by PlanetTerrain.shader). Procedural, no texture.
// Vertex alpha marks water (PlanetWaterAmount): the vertex colour carries the shelf depth tint (Sea -> Ocean), alpha 128 = water, 254 / 255 = land.
#ifndef NR_PLANET_WATER
#define NR_PLANET_WATER

half PlanetWaterAmount(half a) { half a255 = a * 255.0h; half w = saturate((235.0h - a255) / 85.0h); return w * w * (3.0h - 2.0h * w); }

// sum of 4 travelling sine waves: returns the height gradient (x, z) in world metres
float2 PlanetRippleGrad(float2 p, float t, float hf)
{
    float2 g = 0;
    float2 k1 = float2(0.83, 0.55) * 2.4, k2 = float2(-0.42, 0.91) * 3.7, k3 = float2(0.97, -0.25) * 6.1, k4 = float2(-0.7, -0.71) * 9.3;
    g += k1 * (0.5 * cos(dot(p, k1) + t * 1.1)); g += k2 * (0.35 * cos(dot(p, k2) + t * 1.5));
    g += k3 * (0.2 * hf * cos(dot(p, k3) + t * 2.1)); g += k4 * (0.12 * hf * cos(dot(p, k4) + t * 2.9));
    return g;
}

half3 PlanetWaterShade(half3 baseCol, float3 posWS, half3 up, Light l)
{
    float3 toCam = _WorldSpaceCameraPos - posWS; float dist = length(toCam); float3 V = toCam / max(dist, 1e-3);
    float amp = saturate(1.0 - dist / 320.0); amp *= amp;                       // ripples fade out with distance (and from orbit: no aliasing)
    float2 g = PlanetRippleGrad(posWS.xz, _Time.y, saturate(1.0 - dist / 90.0)) * amp * 0.045;
    half3 n = normalize(half3(up) + half3(-g.x, 0, -g.y));
    half ndv = saturate((half)dot(n, V));
    half fres = 0.03h + 0.97h * pow(1.0h - ndv, 5.0h);
    float3 R = reflect(-V, n);
    half3 sky = lerp(half3(0.62h, 0.76h, 0.92h), half3(0.30h, 0.50h, 0.85h), saturate((half)R.y * 1.6h));
    half deep = saturate((half)(dist / 2500.0));
    half3 body = baseCol * lerp(1.12h, 0.78h, deep);                  // distance tint: farther water reads deeper
    half ndl = saturate((half)dot(n, l.direction));
    body *= (0.45h + 0.55h * ndl) * l.color + half3(0.12h, 0.14h, 0.18h);
    half3 c = lerp(body, sky, min(fres, 0.85h));
    half3 H = normalize((half3)l.direction + (half3)V);
    c += l.color * pow(saturate((half)dot(n, H)), 180.0h) * 1.4h * step(0.001h, ndl) * (0.4h + 0.6h * amp);
    return c;
}
#endif
