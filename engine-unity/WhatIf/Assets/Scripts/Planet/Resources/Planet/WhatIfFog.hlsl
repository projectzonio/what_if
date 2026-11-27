// Shared fog helper for WhatIf planet and scatter shaders without a built-in fog keyword.
// A global _WiFogMode (0 off, 1 linear, 2 exp, 3 exp2) is written each frame from RenderSettings by WhatIfFogSync.
#ifndef WHATIF_FOG_INCLUDED
#define WHATIF_FOG_INCLUDED

float _WiFogMode;

// Eye depth of a world position (positive in front of the camera).
float WiEyeDepth(float3 positionWS) { return -TransformWorldToView(positionWS).z; }

// Fog visibility factor 1 = no fog .. 0 = full fog (matches URP ComputeFogIntensity formulas).
half WiFogFactor(float eyeDepth)
{
    float f = 1.0;
    if (_WiFogMode > 2.5) { float x = unity_FogParams.x * eyeDepth; f = exp2(-x * x); }
    else if (_WiFogMode > 1.5) { f = exp2(-unity_FogParams.y * eyeDepth); }
    else if (_WiFogMode > 0.5) { f = saturate(eyeDepth * unity_FogParams.z + unity_FogParams.w); }
    return (half)f;
}

half3 WiMixFog(half3 col, float3 positionWS, half3 fogColor)
{
    UNITY_BRANCH if (_WiFogMode < 0.5) return col;
    col = saturate(col);
    return lerp(fogColor, col, WiFogFactor(WiEyeDepth(positionWS)));
}
#endif
