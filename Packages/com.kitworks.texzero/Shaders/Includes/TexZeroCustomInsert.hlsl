#ifndef TEXZERO_CUSTOM_INSERT_INCLUDED
#define TEXZERO_CUSTOM_INSERT_INCLUDED

#include "Packages/com.kitworks.texzero/Shaders/Includes/TexZeroCrispCommon.hlsl"

// Converts perceptual sRGB [0,1] output into Unity active color space (Linear or Gamma)
float4 TexZeroSrgbToActiveSpace(float4 srgbCol)
{
    srgbCol = saturate(srgbCol);
    #if !defined(UNITY_COLORSPACE_GAMMA)
        srgbCol.rgb = lilSRGBToLinear(srgbCol.rgb);
    #endif
    return srgbCol;
}

// Converts Unity active color space (Linear or Gamma) into perceptual sRGB [0,1]
float3 TexZeroActiveSpaceToSrgb(float3 activeRgb)
{
    #if !defined(UNITY_COLORSPACE_GAMMA)
        return lilLinearToSRGB(max(activeRgb, 1e-6));
    #else
        return saturate(activeRgb);
    #endif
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

float3 TexZeroFixedUnpackRgb565(float encoded)
{
    uint c = (uint)round(max(encoded, 0.0));
    return float3(
        (float)((c >> 11u) & 31u) * (1.0 / 31.0),
        (float)((c >> 5u) & 63u) * (1.0 / 63.0),
        (float)(c & 31u) * (1.0 / 31.0));
}

#define TZ_ES_STEP(idx, v0, v1, v2) \
    if (idx < count) { \
        float2 e = v0.zw - v0.xy; \
        float len2 = dot(e, e); \
        if (len2 > 1e-8) { \
            float2 p = uv - v0.xy; \
            float t = saturate(dot(p, e) / len2); \
            float2 diff = p - e * t; \
            float d2 = dot(diff, diff); \
            float rad = v1.w; \
            if (d2 < rad * rad) { \
                float d = sqrt(d2); \
                if (d < bestDist) { \
                    float invLen = rsqrt(len2); \
                    bestDist = d; \
                    bestSd = (p.y * e.x - p.x * e.y) * invLen; \
                    bestUAlong = dot(diff, e) * invLen; \
                    bestRadius = rad; \
                    bestStrength = v2.w; \
                    bestLeft = v1.xyz; \
                    bestRight = v2.xyz; \
                } \
            } \
        } \
    }

float4 TexZeroEvalEdgeSplitFixed(float2 uv, float fw)
{
    uv = frac(uv);
    float tx = saturate(uv.x) * 3.0;
    float ty = saturate(uv.y) * 3.0;
    float4 wx = saturate(1.0 - abs(tx - float4(0.0, 1.0, 2.0, 3.0)));
    float4 wy = saturate(1.0 - abs(ty - float4(0.0, 1.0, 2.0, 3.0)));
    float4 row0 = _TZ_P0  * wx.x + _TZ_P1  * wx.y + _TZ_P2  * wx.z + _TZ_P3  * wx.w;
    float4 row1 = _TZ_P4  * wx.x + _TZ_P5  * wx.y + _TZ_P6  * wx.z + _TZ_P7  * wx.w;
    float4 row2 = _TZ_P8  * wx.x + _TZ_P9  * wx.y + _TZ_P10 * wx.z + _TZ_P11 * wx.w;
    float4 row3 = _TZ_P12 * wx.x + _TZ_P13 * wx.y + _TZ_P14 * wx.z + _TZ_P15 * wx.w;
    float4 baseCol = row0 * wy.x + row1 * wy.y + row2 * wy.z + row3 * wy.w;

    uint count = min((uint)round(_TZ_ParamCount), 16u);
    if (count == 0u) return TexZeroSrgbToActiveSpace(baseCol);

    float bestDist = 1e6;
    float bestSd = 0.0;
    float bestUAlong = 0.0;
    float bestRadius = 0.05;
    float bestStrength = 0.0;
    float3 bestLeft = float3(0.0, 0.0, 0.0);
    float3 bestRight = float3(0.0, 0.0, 0.0);

    TZ_ES_STEP(0u,  _TZ_P16, _TZ_P17, _TZ_P18)
    TZ_ES_STEP(1u,  _TZ_P19, _TZ_P20, _TZ_P21)
    TZ_ES_STEP(2u,  _TZ_P22, _TZ_P23, _TZ_P24)
    TZ_ES_STEP(3u,  _TZ_P25, _TZ_P26, _TZ_P27)
    TZ_ES_STEP(4u,  _TZ_P28, _TZ_P29, _TZ_P30)
    TZ_ES_STEP(5u,  _TZ_P31, _TZ_P32, _TZ_P33)
    TZ_ES_STEP(6u,  _TZ_P34, _TZ_P35, _TZ_P36)
    TZ_ES_STEP(7u,  _TZ_P37, _TZ_P38, _TZ_P39)
    TZ_ES_STEP(8u,  _TZ_P40, _TZ_P41, _TZ_P42)
    TZ_ES_STEP(9u,  _TZ_P43, _TZ_P44, _TZ_P45)
    TZ_ES_STEP(10u, _TZ_P46, _TZ_P47, _TZ_P48)
    TZ_ES_STEP(11u, _TZ_P49, _TZ_P50, _TZ_P51)
    TZ_ES_STEP(12u, _TZ_P52, _TZ_P53, _TZ_P54)
    TZ_ES_STEP(13u, _TZ_P55, _TZ_P56, _TZ_P57)
    TZ_ES_STEP(14u, _TZ_P58, _TZ_P59, _TZ_P60)
    TZ_ES_STEP(15u, _TZ_P61, _TZ_P62, _TZ_P63)

    if (bestDist < bestRadius && bestStrength > 1e-4)
    {
        float aa = max(fw * 0.85, 0.0008) + abs(bestUAlong) * 0.75;
        float sideMix = smoothstep(-aa, aa, bestSd);
        float3 edgeCol = lerp(bestRight, bestLeft, sideMix);
        float f = saturate(1.0 - bestDist / max(bestRadius, 1e-4));
        float falloff = f * f * (3.0 - 2.0 * f) * bestStrength;
        baseCol.rgb = lerp(baseCol.rgb, edgeCol, falloff);
    }

    return TexZeroSrgbToActiveSpace(baseCol);
}

#undef TZ_ES_STEP

#define TZ_DC_STEP(idx, v0, v1) \
    if (idx < count) { \
        float2 e = v0.zw - v0.xy; \
        float len2 = dot(e, e); \
        if (len2 > 1e-8) { \
            float2 p = uv - v0.xy; \
            float t = saturate(dot(p, e) / len2); \
            float2 diff = p - e * t; \
            float d2 = dot(diff, diff); \
            float invLen = rsqrt(len2); \
            float sd = (p.y * e.x - p.x * e.y) * invLen; \
            float uAlong = dot(diff, e) * invLen; \
            float aa = max(fw * 0.85, v1.w) + abs(uAlong) * 0.75; \
            float sideMix = smoothstep(-aa, aa, sd); \
            float3 lCol = TexZeroFixedUnpackRgb565(v1.x); \
            float3 rCol = TexZeroFixedUnpackRgb565(v1.y); \
            float3 sideCol = lerp(rCol, lCol, sideMix); \
            float w = v1.z / (d2 + 0.00004); \
            sumRgb += sideCol * w; \
            sumW += w; \
        } \
    }

float4 TexZeroEvalDiffusionCurvesFixed(float2 uv, float fw)
{
    uv = frac(uv);
    float4 guide = lerp(lerp(_TZ_P0, _TZ_P1, uv.x), lerp(_TZ_P2, _TZ_P3, uv.x), uv.y);
    uint count = min((uint)round(_TZ_ParamCount), 30u);
    if (count == 0u) return TexZeroSrgbToActiveSpace(guide);

    float3 sumRgb = guide.rgb * 2.0;
    float sumW = 2.0;

    TZ_DC_STEP(0u,  _TZ_P4,  _TZ_P5)
    TZ_DC_STEP(1u,  _TZ_P6,  _TZ_P7)
    TZ_DC_STEP(2u,  _TZ_P8,  _TZ_P9)
    TZ_DC_STEP(3u,  _TZ_P10, _TZ_P11)
    TZ_DC_STEP(4u,  _TZ_P12, _TZ_P13)
    TZ_DC_STEP(5u,  _TZ_P14, _TZ_P15)
    TZ_DC_STEP(6u,  _TZ_P16, _TZ_P17)
    TZ_DC_STEP(7u,  _TZ_P18, _TZ_P19)
    TZ_DC_STEP(8u,  _TZ_P20, _TZ_P21)
    TZ_DC_STEP(9u,  _TZ_P22, _TZ_P23)
    TZ_DC_STEP(10u, _TZ_P24, _TZ_P25)
    TZ_DC_STEP(11u, _TZ_P26, _TZ_P27)
    TZ_DC_STEP(12u, _TZ_P28, _TZ_P29)
    TZ_DC_STEP(13u, _TZ_P30, _TZ_P31)
    TZ_DC_STEP(14u, _TZ_P32, _TZ_P33)
    TZ_DC_STEP(15u, _TZ_P34, _TZ_P35)
    TZ_DC_STEP(16u, _TZ_P36, _TZ_P37)
    TZ_DC_STEP(17u, _TZ_P38, _TZ_P39)
    TZ_DC_STEP(18u, _TZ_P40, _TZ_P41)
    TZ_DC_STEP(19u, _TZ_P42, _TZ_P43)
    TZ_DC_STEP(20u, _TZ_P44, _TZ_P45)
    TZ_DC_STEP(21u, _TZ_P46, _TZ_P47)
    TZ_DC_STEP(22u, _TZ_P48, _TZ_P49)
    TZ_DC_STEP(23u, _TZ_P50, _TZ_P51)
    TZ_DC_STEP(24u, _TZ_P52, _TZ_P53)
    TZ_DC_STEP(25u, _TZ_P54, _TZ_P55)
    TZ_DC_STEP(26u, _TZ_P56, _TZ_P57)
    TZ_DC_STEP(27u, _TZ_P58, _TZ_P59)
    TZ_DC_STEP(28u, _TZ_P60, _TZ_P61)
    TZ_DC_STEP(29u, _TZ_P62, _TZ_P63)

    return TexZeroSrgbToActiveSpace(float4(sumRgb / max(sumW, 1e-6), guide.a));
}

#undef TZ_DC_STEP

float4 TexZeroEvaluateMainNoTex(float2 uv, float4 vcol, float fw)
{
    uint mode = (uint)round(_TZ_Mode);
    if (mode == 1u) return _TZ_SolidColor;
    if (mode == 2u) return TexZeroEvalGaussian2D(uv);
    if (mode == 3u) return TexZeroEvalTinyMLP(uv);
    if (mode == 4u) return TexZeroSrgbToActiveSpace(vcol);
    if (mode == 5u) return TexZeroEvalEdgeSplitFixed(uv, fw);
    if (mode == 6u) return TexZeroEvalDiffusionCurvesFixed(uv, fw);
    return float4(1.0, 1.0, 1.0, 1.0);
}

#if defined(LIL_PASS_FORWARD) && !defined(LIL_OUTLINE)
// Phase 11: Standalone Zero-Bake Tex2DCrispEdge Evaluator
// Samples exact mip-0 texel centers (2x2 quad) to prevent double-blur, runs color-diff gated
// CrispColorBoundary v1/v2 + optional 0-fetch RCAS, RNM MicroNormal & Parabolic MicroDetail.
float4 TexZeroEvalTex2DCrispEdge(float2 uv, float2 duvdx, float2 duvdy, inout float2 outMicroGrad)
{
    float2 texRes = max(_MainTex_TexelSize.zw, float2(1.0, 1.0));
    float2 invTex = 1.0 / texRes;
    float fp = max(length(duvdx * texRes), length(duvdy * texRes));

    float4 outCol;
    [branch] if (fp >= 1.35)
    {
        // Distant/minified view: full hardware mipmapped / anisotropic sampling (0 shimmer, 1 fetch)
        outCol = LIL_SAMPLE_2D_GRAD(_MainTex, sampler_MainTex, uv, duvdx, duvdy);
    }
    else
    {
        // Exact mip-0 texel-center 2x2 fetch (ZERO hardware bilinear double-blur!)
        float2 texPos = uv * texRes - 0.5;
        float2 baseTex = floor(texPos);
        float2 f = texPos - baseTex;
        float2 uv00 = (baseTex + 0.5) * invTex;
        float2 uv10 = uv00 + float2(invTex.x, 0.0);
        float2 uv01 = uv00 + float2(0.0, invTex.y);
        float2 uv11 = uv00 + invTex;

        float4 t00 = LIL_SAMPLE_2D_LOD(_MainTex, sampler_MainTex, uv00, 0.0);
        float4 t10 = LIL_SAMPLE_2D_LOD(_MainTex, sampler_MainTex, uv10, 0.0);
        float4 t01 = LIL_SAMPLE_2D_LOD(_MainTex, sampler_MainTex, uv01, 0.0);
        float4 t11 = LIL_SAMPLE_2D_LOD(_MainTex, sampler_MainTex, uv11, 0.0);

        float3 c00 = TexZeroActiveSpaceToSrgb(t00.rgb);
        float3 c10 = TexZeroActiveSpaceToSrgb(t10.rgb);
        float3 c01 = TexZeroActiveSpaceToSrgb(t01.rgb);
        float3 c11 = TexZeroActiveSpaceToSrgb(t11.rgb);
        float3 colSrgb = lerp(lerp(c00, c10, f.x), lerp(c01, c11, f.x), f.y);
        float alpha = lerp(lerp(t00.a, t10.a, f.x), lerp(t01.a, t11.a, f.x), f.y);

        [branch] if (_TZ_RcasStrength > 0.005)
        {
            colSrgb = TexZeroApplyQuadRcas(colSrgb, c00, c10, c01, c11, fp, _TZ_RcasStrength);
        }

        [branch] if (_TZ_CrispEdgeStrength > 0.005)
        {
            if (_TZ_CrispVersion >= 0.5)
                colSrgb = TexZeroApplyCrispColorBoundaryV2(colSrgb, c00, c10, c01, c11, f.x, f.y, fp, _TZ_CrispEdgeStrength, _TZ_CrispEdgeThreshold);
            else
                colSrgb = TexZeroApplyCrispColorBoundaryV1(colSrgb, c00, c10, c01, c11, f.x, f.y, fp, _TZ_CrispEdgeStrength, _TZ_CrispEdgeThreshold);
        }

        [branch] if (_TZ_MicroNormalStrength > 0.005)
        {
            outMicroGrad += TexZeroComputeQuadMicroGrad(c00, c10, c01, c11, fp, _TZ_MicroNormalStrength);
        }

        outCol = TexZeroSrgbToActiveSpace(float4(colSrgb, alpha));
    }

    [branch] if (_TZ_ProcDetailMode >= 1.5 && _TZ_ProcDetailStrength > 0.005)
    {
        float3 srgbCol = TexZeroActiveSpaceToSrgb(outCol.rgb);
        TexZeroApplyProceduralDetailRuntime(
            frac(uv), duvdx, duvdy,
            (uint)round(_TZ_ProcDetailMode), _TZ_ProcDetailStrength, _TZ_MicroDetailParams,
            srgbCol, outMicroGrad);
        outCol = TexZeroSrgbToActiveSpace(float4(srgbCol, outCol.a));
    }

    return outCol;
}

// Hook into lilToon's official OVERRIDE_MAIN macro (Forward main pass: supports Tex2DCrispEdge + MicroNormal RNM)
// Compute ddx/ddy BEFORE any dynamic branch to guarantee 0 FXC X4121 warnings!
#define OVERRIDE_MAIN \
    float2 tzMicroNormalGrad = float2(0.0, 0.0); \
    { \
        float2 tzDdx = ddx(fd.uvMain); \
        float2 tzDdy = ddy(fd.uvMain); \
        float tzFw = max(length(tzDdx), length(tzDdy)); \
        if (_TZ_Mode < 0.5) { LIL_GET_MAIN_TEX } \
        else if (_TZ_Mode > 6.5) { fd.col = TexZeroEvalTex2DCrispEdge(fd.uvMain, tzDdx, tzDdy, tzMicroNormalGrad); } \
        else { fd.col = TexZeroEvaluateMainNoTex(fd.uvMain, input.tzVertColor, tzFw); } \
    } \
    LIL_APPLY_MAIN_TONECORRECTION \
    fd.col *= _Color;

#if defined(LIL_FEATURE_BumpMap)
    #define OVERRIDE_NORMAL_1ST \
        if (_UseBumpMap) \
        { \
            float4 normalTex = LIL_SAMPLE_2D_ST(_BumpMap, sampler_MainTex, fd.uvMain); \
            normalmap = lilUnpackNormalScale(normalTex, _BumpScale); \
        } \
        if (dot(tzMicroNormalGrad, tzMicroNormalGrad) > 1e-7) \
        { \
            float3 nMicro = normalize(float3(-tzMicroNormalGrad.x, -tzMicroNormalGrad.y, 1.0)); \
            normalmap = TexZeroBlendNormalRnm(normalmap, nMicro); \
        }
#else
    #define OVERRIDE_NORMAL_1ST \
        if (dot(tzMicroNormalGrad, tzMicroNormalGrad) > 1e-7) \
        { \
            float3 nMicro = normalize(float3(-tzMicroNormalGrad.x, -tzMicroNormalGrad.y, 1.0)); \
            normalmap = TexZeroBlendNormalRnm(normalmap, nMicro); \
        }
#endif
#else
// Non-main passes (ForwardAdd, Outline, ShadowCaster, Meta): fast hardware sampling for KeepTexture & Tex2DCrispEdge
#define OVERRIDE_MAIN \
    { \
        float tzFw = max(length(ddx(fd.uvMain)), length(ddy(fd.uvMain))); \
        if (_TZ_Mode < 0.5 || _TZ_Mode > 6.5) { LIL_GET_MAIN_TEX } \
        else { fd.col = TexZeroEvaluateMainNoTex(fd.uvMain, input.tzVertColor, tzFw); } \
    } \
    LIL_APPLY_MAIN_TONECORRECTION \
    fd.col *= _Color;
#endif

// When _OutlineTex originally referenced _MainTex (_TZ_Flags bit 1 set), reuse TexZero main evaluation for texture-free modes (1..6)
#define OVERRIDE_OUTLINE_COLOR \
    { \
        float tzFw = max(length(ddx(fd.uvMain)), length(ddy(fd.uvMain))); \
        if ((((uint)round(_TZ_Flags)) & 2u) != 0u && _TZ_Mode >= 0.5 && _TZ_Mode < 6.5) { fd.col = TexZeroEvaluateMainNoTex(fd.uvMain, input.tzVertColor, tzFw); } \
        else { LIL_GET_OUTLINE_TEX } \
    } \
    LIL_APPLY_OUTLINE_TONECORRECTION \
    LIL_APPLY_OUTLINE_COLOR

#endif
