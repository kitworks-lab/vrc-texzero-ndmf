#ifndef TEXZERO_CUSTOM_INSERT_INCLUDED
#define TEXZERO_CUSTOM_INSERT_INCLUDED

// Converts perceptual sRGB [0,1] output into Unity active color space (Linear or Gamma)
float4 TexZeroSrgbToActiveSpace(float4 srgbCol)
{
    srgbCol = saturate(srgbCol);
    #if !defined(UNITY_COLORSPACE_GAMMA)
        srgbCol.rgb = lilSRGBToLinear(srgbCol.rgb);
    #endif
    return srgbCol;
}

#define TZ_G2D_STEP(idx, pA, pB) \
    if (idx < count) { \
        float2 d = uv - pA.xy; \
        if (alphaVaries) { \
            float q = pA.z * d.x * d.x + pA.w * d.y * d.y; \
            col += pB * exp(-0.5 * q); \
        } else { \
            float q = max(0.0, pA.z * d.x * d.x + 2.0 * pA.w * d.x * d.y + pB.w * d.y * d.y); \
            col.rgb += pB.xyz * exp(-0.5 * q); \
        } \
    }

float4 TexZeroEvalGaussian2D(float2 uv)
{
    uv = frac(uv);
    float4 col = _TZ_BaseColor;
    uint count = min((uint)round(_TZ_ParamCount), 32u);
    bool alphaVaries = (((uint)round(_TZ_Flags)) & 1u) != 0u;

    TZ_G2D_STEP(0u,  _TZ_P0,  _TZ_P1)
    TZ_G2D_STEP(1u,  _TZ_P2,  _TZ_P3)
    TZ_G2D_STEP(2u,  _TZ_P4,  _TZ_P5)
    TZ_G2D_STEP(3u,  _TZ_P6,  _TZ_P7)
    TZ_G2D_STEP(4u,  _TZ_P8,  _TZ_P9)
    TZ_G2D_STEP(5u,  _TZ_P10, _TZ_P11)
    TZ_G2D_STEP(6u,  _TZ_P12, _TZ_P13)
    TZ_G2D_STEP(7u,  _TZ_P14, _TZ_P15)
    TZ_G2D_STEP(8u,  _TZ_P16, _TZ_P17)
    TZ_G2D_STEP(9u,  _TZ_P18, _TZ_P19)
    TZ_G2D_STEP(10u, _TZ_P20, _TZ_P21)
    TZ_G2D_STEP(11u, _TZ_P22, _TZ_P23)
    TZ_G2D_STEP(12u, _TZ_P24, _TZ_P25)
    TZ_G2D_STEP(13u, _TZ_P26, _TZ_P27)
    TZ_G2D_STEP(14u, _TZ_P28, _TZ_P29)
    TZ_G2D_STEP(15u, _TZ_P30, _TZ_P31)
    TZ_G2D_STEP(16u, _TZ_P32, _TZ_P33)
    TZ_G2D_STEP(17u, _TZ_P34, _TZ_P35)
    TZ_G2D_STEP(18u, _TZ_P36, _TZ_P37)
    TZ_G2D_STEP(19u, _TZ_P38, _TZ_P39)
    TZ_G2D_STEP(20u, _TZ_P40, _TZ_P41)
    TZ_G2D_STEP(21u, _TZ_P42, _TZ_P43)
    TZ_G2D_STEP(22u, _TZ_P44, _TZ_P45)
    TZ_G2D_STEP(23u, _TZ_P46, _TZ_P47)
    TZ_G2D_STEP(24u, _TZ_P48, _TZ_P49)
    TZ_G2D_STEP(25u, _TZ_P50, _TZ_P51)
    TZ_G2D_STEP(26u, _TZ_P52, _TZ_P53)
    TZ_G2D_STEP(27u, _TZ_P54, _TZ_P55)
    TZ_G2D_STEP(28u, _TZ_P56, _TZ_P57)
    TZ_G2D_STEP(29u, _TZ_P58, _TZ_P59)
    TZ_G2D_STEP(30u, _TZ_P60, _TZ_P61)
    TZ_G2D_STEP(31u, _TZ_P62, _TZ_P63)

    return TexZeroSrgbToActiveSpace(col);
}

#undef TZ_G2D_STEP

float4 TexZeroEvalTinyMLP(float2 uv)
{
    uv = frac(uv);
    float x = uv.x * 2.0 - 1.0;
    float y = uv.y * 2.0 - 1.0;
    const float pi = 3.14159265;
    float4 f0 = float4(x, y, sin(pi * x), cos(pi * x));
    float4 f1 = float4(sin(pi * y), cos(pi * y), sin(2.0 * pi * x), sin(2.0 * pi * y));

    // Layer 1: 8 -> 12 (sin)
    float4 h1a = sin(float4(
        dot(_TZ_P0,  f0) + dot(_TZ_P1,  f1),
        dot(_TZ_P2,  f0) + dot(_TZ_P3,  f1),
        dot(_TZ_P4,  f0) + dot(_TZ_P5,  f1),
        dot(_TZ_P6,  f0) + dot(_TZ_P7,  f1)) + _TZ_P24);
    float4 h1b = sin(float4(
        dot(_TZ_P8,  f0) + dot(_TZ_P9,  f1),
        dot(_TZ_P10, f0) + dot(_TZ_P11, f1),
        dot(_TZ_P12, f0) + dot(_TZ_P13, f1),
        dot(_TZ_P14, f0) + dot(_TZ_P15, f1)) + _TZ_P25);
    float4 h1c = sin(float4(
        dot(_TZ_P16, f0) + dot(_TZ_P17, f1),
        dot(_TZ_P18, f0) + dot(_TZ_P19, f1),
        dot(_TZ_P20, f0) + dot(_TZ_P21, f1),
        dot(_TZ_P22, f0) + dot(_TZ_P23, f1)) + _TZ_P26);

    // Layer 2: 12 -> 8 (sin)
    float4 h2a = sin(float4(
        dot(_TZ_P27, h1a) + dot(_TZ_P28, h1b) + dot(_TZ_P29, h1c),
        dot(_TZ_P30, h1a) + dot(_TZ_P31, h1b) + dot(_TZ_P32, h1c),
        dot(_TZ_P33, h1a) + dot(_TZ_P34, h1b) + dot(_TZ_P35, h1c),
        dot(_TZ_P36, h1a) + dot(_TZ_P37, h1b) + dot(_TZ_P38, h1c)) + _TZ_P51);
    float4 h2b = sin(float4(
        dot(_TZ_P39, h1a) + dot(_TZ_P40, h1b) + dot(_TZ_P41, h1c),
        dot(_TZ_P42, h1a) + dot(_TZ_P43, h1b) + dot(_TZ_P44, h1c),
        dot(_TZ_P45, h1a) + dot(_TZ_P46, h1b) + dot(_TZ_P47, h1c),
        dot(_TZ_P48, h1a) + dot(_TZ_P49, h1b) + dot(_TZ_P50, h1c)) + _TZ_P52);

    // Layer 3: 8 -> 4 (residual + base color)
    float4 delta = float4(
        dot(_TZ_P53, h2a) + dot(_TZ_P54, h2b),
        dot(_TZ_P55, h2a) + dot(_TZ_P56, h2b),
        dot(_TZ_P57, h2a) + dot(_TZ_P58, h2b),
        dot(_TZ_P59, h2a) + dot(_TZ_P60, h2b)) + _TZ_P61;

    return TexZeroSrgbToActiveSpace(_TZ_BaseColor + delta);
}

float4 TexZeroEvaluateMainNoTex(float2 uv, float4 vcol)
{
    uint mode = (uint)round(_TZ_Mode);
    if (mode == 1u) return _TZ_SolidColor;
    if (mode == 2u) return TexZeroEvalGaussian2D(uv);
    if (mode == 3u) return TexZeroEvalTinyMLP(uv);
    if (mode == 4u) return TexZeroSrgbToActiveSpace(vcol);
    return float4(1.0, 1.0, 1.0, 1.0);
}

// Hook into lilToon's official OVERRIDE_MAIN macro (used across Forward, ForwardAdd, ShadowCaster, and Meta)
#define OVERRIDE_MAIN \
    if (_TZ_Mode < 0.5) { LIL_GET_MAIN_TEX } \
    else { fd.col = TexZeroEvaluateMainNoTex(fd.uvMain, input.tzVertColor); } \
    LIL_APPLY_MAIN_TONECORRECTION \
    fd.col *= _Color;

// When _OutlineTex originally referenced _MainTex (_TZ_Flags bit 1 set), reuse TexZero main evaluation so _OutlineTex can be nulled
#define OVERRIDE_OUTLINE_COLOR \
    if ((((uint)round(_TZ_Flags)) & 2u) != 0u && _TZ_Mode >= 0.5) { fd.col = TexZeroEvaluateMainNoTex(fd.uvMain, input.tzVertColor); } \
    else { LIL_GET_OUTLINE_TEX } \
    LIL_APPLY_OUTLINE_TONECORRECTION \
    LIL_APPLY_OUTLINE_COLOR

#endif
