// RG-202: shared seasonal phenology, sub-stage growth scaling, and complementary Bayer 4x4 dither for PlanetFoliageSeasonal*, PlanetGrassSeasonal.
// Include after Core.hlsl + Lighting.hlsl + PlanetLight.hlsl.
#ifndef NR_PLANET_SEASONAL_VEG
#define NR_PLANET_SEASONAL_VEG

// 4x4 ordered Bayer threshold in (0, 1) so alpha + (1 - alpha) partitions pixels cleanly without overlap or holes.
float SeasonalBayer4x4(float2 posCS)
{
    int x = int(posCS.x) & 3;
    int y = int(posCS.y) & 3;
    int idx = (y << 2) + x;
    // Standard 4x4 Bayer matrix / 16.0, offset by 0.5/16
    static const float b[16] = {
        0.5/16.0,  8.5/16.0,  2.5/16.0, 10.5/16.0,
       12.5/16.0,  4.5/16.0, 14.5/16.0,  6.5/16.0,
        3.5/16.0, 11.5/16.0,  1.5/16.0,  9.5/16.0,
       15.5/16.0,  7.5/16.0, 13.5/16.0,  5.5/16.0
    };
    return b[idx];
}

void ClipSeasonalDither(float2 posCS, float ditherAlpha, float flip)
{
    if (ditherAlpha >= 0.999) return;
    if (ditherAlpha <= 0.001) { clip(-1); return; }
    float t = SeasonalBayer4x4(posCS);
    if (flip > 0.5) t = 1.0 - t;
    clip(ditherAlpha - t);
}

// Smooth sub-stage branch/leaf scaling driven by branch_growth_order (vertexColor.r).
// Scales tips (order near 1) more strongly than trunk base (order near 0) between baked stageGrowth and target growth.
float3 ApplySeasonalGrowth(float3 posOS, float branchOrder, float growth, float stageGrowth)
{
    float g = clamp(growth, 0.05, 1.05);
    float sg = max(stageGrowth, 0.12);
    float delta = g - sg;
    float orderW = lerp(0.45, 1.15, saturate(branchOrder));
    float s = clamp(1.0 + delta * orderW * 0.85 / sg, 0.40, 1.45);
    // Keep vertical trunk base anchored while expanding crown radially and upward.
    return float3(posOS.x * s, posOS.y * lerp(1.0, s, 0.65 + 0.35 * branchOrder), posOS.z * s);
}

// Evaluates RG-199/RG-200 5-stage phenology curves for an organ pixel.
// organClass: <0.24 wood, 0.24..0.49 leaf, 0.49..0.61 bud, 0.61..0.75 blossom, >=0.75 fruit.
void EvalSeasonalOrgan(
    float organClass,
    float organPhase,
    float clusterPhase,
    float season,
    float evergreen,
    out float autumnT,
    out float springT,
    out float organWeight)
{
    float s = fmod(max(season, 0.0), 5.0);
    float phase = frac(organPhase * 0.65 + clusterPhase * 0.35);

    // Wood/twig always remains
    if (organClass < 0.24)
    {
        autumnT = 0.0;
        springT = 0.0;
        organWeight = 1.0;
        return;
    }

    // Bud: swells 0.80..1.70, drops 1.90..2.25, dormant return 4.75..5.00
    if (organClass >= 0.49 && organClass < 0.61)
    {
        float swell = smoothstep(0.80, 1.70, s);
        float drop = 1.0 - smoothstep(1.90, 2.25, s);
        float dormant = smoothstep(4.75, 5.00, s) * 0.38;
        organWeight = max(lerp(0.38, 1.0, swell) * drop * smoothstep(0.35, 0.85, s), dormant);
        autumnT = 0.0;
        springT = 0.0;
        return;
    }

    // Blossom: blooms 1.85..2.82 (peak ~2.35)
    if (organClass >= 0.61 && organClass < 0.75)
    {
        float wIn = smoothstep(1.85, 2.22, s);
        float wOut = 1.0 - smoothstep(2.45, 2.85, s);
        organWeight = wIn * wOut;
        autumnT = 0.0;
        springT = 0.0;
        return;
    }

    // Fruit/cone: swells 2.95..4.40 (peak ~3.65)
    if (organClass >= 0.75)
    {
        float wIn = smoothstep(2.95, 3.45, s);
        float wOut = 1.0 - smoothstep(3.95, 4.45, s);
        organWeight = wIn * wOut;
        autumnT = 0.0;
        springT = 0.0;
        return;
    }

    // Leaf (0.24..0.49): spring flush 1.95..2.65, asynchronous autumn abscission across 4.0..5.0
    float flush = smoothstep(1.90, 2.60, s);
    float sLocal = (s - 4.0) * 1.45 - phase * 0.40;
    float abscission = 1.0 - smoothstep(0.20, 0.90, sLocal);
    float decLeaf = flush * abscission;
    bool isEvg = (evergreen > 0.5) && (phase < 0.85);
    organWeight = isEvg ? max(0.85, decLeaf) : decLeaf;
    autumnT = (s >= 3.95 && !isEvg) ? saturate(sLocal / 0.90) : 0.0;
    springT = (s >= 1.80 && s <= 3.10) ? (1.0 - smoothstep(2.20, 3.05, s)) : 0.0;
}

half3 ApplySeasonalTint(
    half3 albedo,
    float organClass,
    float organPhase,
    float clusterPhase,
    float autumnT,
    float springT,
    float snowFactor,
    half3 normalWS)
{
    half3 col = albedo;
    float phase = frac(organPhase * 0.65 + clusterPhase * 0.35);

    if (organClass >= 0.24 && organClass < 0.49)
    {
        // Fresh spring yellow-green tint
        col = lerp(col, col * half3(1.12h, 1.22h, 0.72h), (half)(springT * 0.45));

        // Asynchronous autumn yellow -> orange-red -> russet brown
        if (autumnT > 0.001)
        {
            half3 gold = half3(0.86h, 0.62h, 0.12h);
            half3 red  = half3(0.76h, 0.24h, 0.07h);
            half3 brown = half3(0.38h, 0.22h, 0.09h);
            half3 warm = lerp(gold, red, (half)smoothstep(0.25, 0.75, phase));
            half3 aut = lerp(warm, brown, (half)smoothstep(0.55, 1.0, autumnT));
            half lum = dot(col, half3(0.299h, 0.587h, 0.114h));
            half3 autShaded = aut * max(lum * 1.85h, 0.35h);
            col = lerp(col, autShaded, (half)smoothstep(0.0, 0.55, autumnT));
        }
    }

    // Subtle winter snow dusting on upward surfaces
    if (snowFactor > 0.001)
    {
        half up = saturate(normalWS.y * 0.8h + 0.2h);
        col = lerp(col, half3(0.88h, 0.92h, 0.97h), (half)(snowFactor * up * 0.55));
    }
    return col;
}

// Fast aperiodic 2D value noise in [0, 1] (no periodic sine checkerboard artifacts on cards/impostors).
float VegHash21(float2 p)
{
    p = frac(p * float2(127.1, 311.7));
    p += dot(p, p + 34.53);
    return frac(p.x * p.y);
}

float VegValueNoise(float2 p)
{
    float2 i = floor(p);
    float2 f = frac(p);
    f = f * f * (3.0 - 2.0 * f);
    float a = VegHash21(i);
    float b = VegHash21(i + float2(1.0, 0.0));
    float c = VegHash21(i + float2(0.0, 1.0));
    float d = VegHash21(i + float2(1.0, 1.0));
    return lerp(lerp(a, b, f.x), lerp(c, d, f.x), f.y);
}

// Evaluates 5-stage Season (0..5) directly on Poly Haven foliage cards and impostors.
// Season 3 (Summer, 2.90..3.95) returns organWeight=1 and zero tint deltas so RG-193 Poly Haven visuals are preserved 100%.
void EvalPolyHavenSeason(
    float season,
    float phase,
    float evergreen,
    out float autumnT,
    out float springT,
    out float blossomWave,
    out float organWeight)
{
    float s = fmod(max(season, 0.0), 5.0);
    if (evergreen > 0.5)
    {
        blossomWave = 0.0;
        springT = (s >= 0.95 && s <= 2.88) ? smoothstep(0.95, 1.55, s) * (1.0 - smoothstep(2.25, 2.88, s)) : 0.0;
        autumnT = (s >= 3.95 && s <= 4.92) ? smoothstep(3.95, 4.35, s) * (1.0 - smoothstep(4.60, 4.92, s)) : 0.0;
        float winterT = (s < 1.05) ? (1.0 - smoothstep(0.70, 1.05, s)) : (s > 4.55 ? smoothstep(4.55, 4.82, s) : 0.0);
        // Subtle (~12%) inner needle thinning in autumn/winter while keeping outer boughs dense
        float innerMask = 1.0 - smoothstep(0.18, 0.58, phase);
        float thinT = max(autumnT, winterT);
        organWeight = lerp(1.0, 0.80, thinT * innerMask);
        return;
    }

    // Deciduous: 0..0.92 bare twigs; 0.92..2.24 progressive leaf emergence; 2.85..3.98 summer; 3.98..4.95 autumn drop
    float flush = smoothstep(0.92 + phase * 0.65, 1.52 + phase * 0.72, s);
    float sLocal = (s - 3.98) * 1.45 - phase * 0.42;
    float abscission = 1.0 - smoothstep(0.22, 0.92, sLocal);
    organWeight = flush * abscission;
    autumnT = s >= 3.95 ? saturate(sLocal / 0.92) : 0.0;
    springT = (s >= 0.90 && s <= 2.95) ? (1.0 - smoothstep(2.15, 2.95, s)) : 0.0;
    blossomWave = smoothstep(1.85, 2.22, s) * (1.0 - smoothstep(2.45, 2.85, s));
}

// Linear-space seasonal tinting for Poly Haven conifers (fir_tree_01, fir_sapling).
// Summer (2.90..3.95) has springT=0, autumnT=0, winterT=0 so RG-193 visuals are preserved 100%.
half3 ApplyPolyHavenConiferTint(
    half3 albedo,
    float season,
    float phase,
    float patchNoise,
    float wgt,
    float autumnT,
    float springT)
{
    half3 col = albedo;
    float s = fmod(max(season, 0.0), 5.0);
    float winterT = (s < 1.05) ? (1.0 - smoothstep(0.70, 1.05, s)) : (s > 4.55 ? smoothstep(4.55, 4.82, s) : 0.0);

    // Spring: fresh bright yellow-green new needle shoots on outer tips
    if (springT > 0.001)
    {
        float tipMask = saturate(smoothstep(0.22, 0.72, wgt) * (0.45 + 0.55 * smoothstep(0.20, 0.75, patchNoise)));
        col = lerp(col, col * half3(1.28h, 1.52h, 0.58h), (half)(springT * tipMask * 0.72));
    }

    // Autumn: ~45% warm golden-amber / bronze-russet clusters + deep olive-bronze winter-hardening on the rest
    if (autumnT > 0.001)
    {
        float clusterMix = 0.55 * phase + 0.45 * patchNoise;
        half lum = dot(col, half3(0.299h, 0.587h, 0.114h));
        half3 amber = half3(0.78h, 0.46h, 0.04h);
        half3 russet = half3(0.54h, 0.18h, 0.025h);
        half3 warmConifer = lerp(amber, russet, (half)smoothstep(0.52, 0.85, clusterMix));
        half3 oliveBronze = half3(0.24h, 0.25h, 0.08h);
        half3 autTarget = lerp(oliveBronze, warmConifer, (half)smoothstep(0.46, 0.60, clusterMix));
        half3 autShaded = autTarget * max(lum * 3.6h, 0.10h);
        col = lerp(col, autShaded, (half)(autumnT * 0.88));
    }

    // Winter: cold blue-slate needle tone
    if (winterT > 0.001)
    {
        half3 winterTone = col * half3(0.72h, 0.82h, 0.96h);
        col = lerp(col, winterTone, (half)(winterT * 0.45));
    }

    return col;
}

// Crisp, patchy bright white snow accumulation on upward boughs/branches.
half3 ApplyPatchyUpwardSnow(half3 col, half3 normalWS, float snowAmt, float clumpNoise)
{
    if (snowAmt <= 0.001) return col;
    half up = saturate(normalWS.y * 0.85h + 0.15h);
    half upPatch = smoothstep(0.22h, 0.68h, up * (0.55h + 0.65h * (half)clumpNoise));
    return lerp(col, half3(0.86h, 0.91h, 0.96h), (half)snowAmt * upPatch * 0.85h);
}

// Linear-space seasonal tinting for Poly Haven foliage (Summer=3 returns albedo unmodified).
half3 ApplyPolyHavenSeasonalTint(
    half3 albedo,
    float phase,
    float fleck,
    float wgt,
    float autumnT,
    float springT,
    float blossomWave,
    half3 blossomColor,
    float blossomStrength,
    float snowFactor,
    half3 normalWS)
{
    half3 col = albedo;

    if (springT > 0.001)
    {
        col = lerp(col, col * half3(1.22h, 1.38h, 0.62h), (half)(springT * 0.60));
    }

    if (blossomWave > 0.001 && blossomStrength > 0.001)
    {
        half outer = smoothstep(0.45h, 0.70h, (half)wgt);
        half fMask = smoothstep(0.38h, 0.72h, (half)fleck);
        half lum = dot(col, half3(0.299h, 0.587h, 0.114h));
        half3 bCol = blossomColor * lerp(0.55h, 1.25h, saturate(lum * 5.0h));
        col = lerp(col, bCol, (half)(blossomWave * blossomStrength) * outer * fMask);
    }

    if (autumnT > 0.001)
    {
        // Linear-space autumn palette preserving Poly Haven leaf luminance detail
        half3 gold  = half3(0.79h, 0.48h, 0.02h);
        half3 red   = half3(0.64h, 0.06h, 0.007h);
        half3 brown = half3(0.20h, 0.055h, 0.010h);
        half3 warm = lerp(gold, red, (half)smoothstep(0.25, 0.75, phase));
        half3 aut = lerp(warm, brown, (half)smoothstep(0.55, 1.0, autumnT));
        half lum = dot(col, half3(0.299h, 0.587h, 0.114h));
        half3 autShaded = aut * max(lum * 3.8h, 0.08h);
        col = lerp(col, autShaded, (half)smoothstep(0.0, 0.55, autumnT));
    }

    if (snowFactor > 0.001)
    {
        half up = saturate(normalWS.y * 0.8h + 0.2h);
        col = lerp(col, half3(0.75h, 0.82h, 0.92h), (half)(snowFactor * up * 0.50));
    }
    return col;
}

#endif
