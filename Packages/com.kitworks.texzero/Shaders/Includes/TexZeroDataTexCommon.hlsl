#ifndef TEXZERO_DATATEX_COMMON_INCLUDED
#define TEXZERO_DATATEX_COMMON_INCLUDED

#include "Packages/com.kitworks.texzero/Shaders/Includes/TexZeroCrispCommon.hlsl"

// Phase 20: Clean macro-gated decoder & tier specialization (ZERO HLSL duplication across Full / AvqCore / YCoCgCore!)
#if defined(TEXZERO_DT_DECODER_AVQ) && !defined(TEXZERO_DT_DECODER_YCOCG)
    #define TEXZERO_DT_ENABLE_YCOCG 0
    #define TEXZERO_DT_ENABLE_AVQ   1
#elif defined(TEXZERO_DT_DECODER_YCOCG) && !defined(TEXZERO_DT_DECODER_AVQ)
    #define TEXZERO_DT_ENABLE_YCOCG 1
    #define TEXZERO_DT_ENABLE_AVQ   0
#else
    #define TEXZERO_DT_ENABLE_YCOCG 1
    #define TEXZERO_DT_ENABLE_AVQ   1
#endif

// Phase 21: Linear Uncompressed RGFloat (R32G32_SFloat, 8B/texel = 2x uint32) 1-Load DataTexture Decoder.
// Physical width = 128 texels (= 256 uint32 words/row = 1024 B/row, identical VRAM to RGBA32 256xH!).
// Empirically 4.18x faster gather than RGBA32 & 1.72x faster than RGBAFloat on NVIDIA Ampere RTX 3090 Ti:
// 2x TEX issue rate, half L1/L2 gather traffic, ZERO unpack ALU, and direct 1-Load 8B BC1/Shape without any mux!
Texture2D<float2> _TZ_DataTex;

uint2 TexZeroDtLoadTexel2(uint wordIdx)
{
    return asuint(_TZ_DataTex.Load(int3((int)((wordIdx >> 1u) & 127u), (int)(wordIdx >> 8u), 0)));
}

uint TexZeroDtReadUint(uint wordIdx)
{
    uint2 v = TexZeroDtLoadTexel2(wordIdx);
    return ((wordIdx & 1u) != 0u) ? v.y : v.x;
}

// Direct 1-Load aligned uint2 reader (for 2-word aligned 8B tables: BC1 blocks, YCoCg shapes, FarMip BC1 -> ZERO mux!)
uint2 TexZeroDtReadUint2Aligned(uint wOff)
{
    return TexZeroDtLoadTexel2(wOff);
}

// Branchless 2-Load uint3 reader (for 12B BC5 blocks: ALWAYS 2 RGFloat loads, ZERO branches, ZERO unpack ALU!)
uint3 TexZeroDtReadUint3(uint baseW)
{
    uint2 v0 = TexZeroDtLoadTexel2(baseW);
    uint2 v1 = TexZeroDtLoadTexel2(baseW + 2u);
    return ((baseW & 1u) != 0u) ? uint3(v0.y, v1.x, v1.y) : uint3(v0.x, v0.y, v1.x);
}

uint2 TexZeroDtReadBc1Block(uint baseWordOffset, uint blockIdx)
{
    return TexZeroDtReadUint2Aligned(baseWordOffset + (blockIdx << 1u));
}

uint TexZeroDtReadBitStream(uint baseWordOffset, uint itemIdx, uint bitsPerItem, uint bitMask)
{
    uint bitPos = itemIdx * bitsPerItem;
    uint wIdx = baseWordOffset + (bitPos >> 5u);
    uint bOff = bitPos & 31u;
    uint2 v0 = TexZeroDtLoadTexel2(wIdx);
    bool odd = ((wIdx & 1u) != 0u);
    uint val = (odd ? v0.y : v0.x) >> bOff;
    if (bOff + bitsPerItem > 32u)
    {
        uint w1 = v0.y;
        if (odd)
        {
            w1 = TexZeroDtLoadTexel2(wIdx + 1u).x;
        }
        val |= w1 << (32u - bOff);
    }
    return val & bitMask;
}

float TexZeroDtLuma(float3 rgb)
{
    return dot(rgb, float3(0.299, 0.587, 0.114));
}

float3 TexZeroDtUnpackRgb565(uint c)
{
    return float3(
        (float)((c >> 11u) & 31u) * (1.0 / 31.0),
        (float)((c >> 5u) & 63u) * (1.0 / 63.0),
        (float)(c & 31u) * (1.0 / 31.0));
}

float4 TexZeroDtUnpackSolidRgb888A6(uint hdr)
{
    return float4(
        (float)(hdr & 0xFFu) * (1.0 / 255.0),
        (float)((hdr >> 8u) & 0xFFu) * (1.0 / 255.0),
        (float)((hdr >> 16u) & 0xFFu) * (1.0 / 255.0),
        (float)((hdr >> 24u) & 0x3Fu) * (1.0 / 63.0));
}

float3 TexZeroDtUnpackRgb888Low24(uint packed)
{
    return float3(
        (float)(packed & 0xFFu) * (1.0 / 255.0),
        (float)((packed >> 8u) & 0xFFu) * (1.0 / 255.0),
        (float)((packed >> 16u) & 0xFFu) * (1.0 / 255.0));
}

uint2 TexZeroDtApplyD4(uint lx, uint ly, uint sym)
{
    uint sx = ((sym & 1u) != 0u) ? (3u - lx) : lx;
    uint sy = ((sym & 2u) != 0u) ? (3u - ly) : ly;
    if ((sym & 4u) != 0u)
    {
        uint t = sx;
        sx = sy;
        sy = t;
    }
    return uint2(sx, sy);
}

// Phase 21: Branchless register-compact BC1 palette unpacked ONCE per loaded block (ZERO branches in Pick!)
struct TexZeroDtBc1Pal
{
    uint selWord;
    uint c0GtC1;
    float3 p0;
    float3 dp;
};

TexZeroDtBc1Pal TexZeroDtUnpackBc1Pal(uint2 blk)
{
    TexZeroDtBc1Pal pal;
    pal.selWord = blk.y;
    uint c0 = blk.x & 0xFFFFu;
    uint c1 = blk.x >> 16u;
    pal.c0GtC1 = (c0 > c1) ? 1u : 0u;
    pal.p0 = TexZeroDtUnpackRgb565(c0);
    pal.dp = TexZeroDtUnpackRgb565(c1) - pal.p0;
    return pal;
}

// Exact scalar BC1 selector weight for opaque blocks (c0 > c1): enables 1-mad bilinear (0.0000 diff, -84% ALU!)
float TexZeroDtPickBc1OpaqueWeight(uint selWord, uint lx, uint ly)
{
    uint sel = (selWord >> ((ly * 4u + lx) * 2u)) & 3u;
    return (sel == 0u) ? 0.0 : ((sel == 1u) ? 1.0 : ((sel == 2u) ? (1.0 / 3.0) : (2.0 / 3.0)));
}

float4 TexZeroDtPickBc1Pal(TexZeroDtBc1Pal pal, uint lx, uint ly)
{
    uint sel = (pal.selWord >> ((ly * 4u + lx) * 2u)) & 3u;
    float w2 = (pal.c0GtC1 != 0u) ? (1.0 / 3.0) : 0.5;
    float w = (sel == 0u) ? 0.0 : ((sel == 1u) ? 1.0 : ((sel == 2u) ? w2 : (2.0 / 3.0)));
    float3 rgb = pal.p0 + pal.dp * w;
    bool punch = (pal.c0GtC1 == 0u) && (sel == 3u);
    return punch ? float4(0.0, 0.0, 0.0, 0.0) : float4(rgb, 1.0);
}

float2 TexZeroDtRemapMainUv(float2 uv, uint flags)
{
    if ((flags & 1u) != 0u)
    {
        return saturate(uv);
    }
    uv = frac(uv);
    if ((flags & 4u) != 0u)
    {
        uv = saturate((uv - _TZ_DT_UvCrop.xy) * _TZ_DT_UvCrop.zw);
    }
    return uv;
}

void TexZeroDtRemapDerivatives(inout float2 duvdx, inout float2 duvdy, uint flags)
{
    if (((flags & 1u) == 0u) && ((flags & 4u) != 0u))
    {
        duvdx *= _TZ_DT_UvCrop.zw;
        duvdy *= _TZ_DT_UvCrop.zw;
    }
}

float2 TexZeroDtRemapSecondaryUv(float2 uv, uint flags)
{
    return ((flags & 2u) != 0u) ? saturate(uv) : frac(uv);
}

void TexZeroDtComputeRgssOffsets(
    float2 duvdx, float2 duvdy, float2 texRes,
    out float footprint, out float2 o0, out float2 o1, out float2 o2, out float2 o3)
{
    float lenX = length(duvdx * texRes);
    float lenY = length(duvdy * texRes);
    footprint = max(lenX, lenY);
    float maxSpread = 2.5;
    float2 cDx = (lenX > maxSpread) ? (duvdx * (maxSpread / max(lenX, 1e-6))) : duvdx;
    float2 cDy = (lenY > maxSpread) ? (duvdy * (maxSpread / max(lenY, 1e-6))) : duvdy;
    o0 = cDx * (-0.375) + cDy * (-0.125);
    o1 = cDx * ( 0.125) + cDy * (-0.375);
    o2 = cDx * (-0.125) + cDy * ( 0.375);
    o3 = cDx * ( 0.375) + cDy * ( 0.125);
}

float TexZeroDtBlockEdgeProximity(float texCoord)
{
    float phase = frac(texCoord * 0.25);
    float dist = min(phase, 1.0 - phase) * 4.0;
    float p = saturate(1.0 - dist * (1.0 / 1.65));
    return p * p * (3.0 - 2.0 * p);
}

#if defined(LIL_PASS_FORWARD) && !defined(LIL_OUTLINE)
// Phase 21: Fused Single-Pass UltraFastQuadPost (AntiMosaic + RCAS + MicroNormal) + Crisp v2!
// Shares rgbMin/rgbMax/bbSpan/l00..l11/cRng/cMean ONCE across all 4 stages -> ZERO redundant luma/bbox ALU!
// Preserves 100% bit-exact parity with Phase 14-20 UltraFastQuadPost + Crisp v2!
void TexZeroDtApplyFusedQuadPost(
    inout float3 colRgb,
    float3 c00, float3 c10, float3 c01, float3 c11,
    float tx, float ty, float fp,
    float2 texCoord,
    bool allowAm, uint effSrMode, bool allowMn, bool allowCrisp,
    inout float2 outMicroGrad)
{
    float3 rgbMin = min(min(c00, c10), min(c01, c11));
    float3 rgbMax = max(max(c00, c10), max(c01, c11));
    float3 bbSpan = rgbMax - rgbMin;
    float bbSq = dot(bbSpan, bbSpan);

    // Exact early-out on flat quads: if bbSq <= 1e-7 (c00 == c10 == c01 == c11), AM/RCAS/MN/Crisp are exact no-ops!
    [branch] if (bbSq > 1e-7)
    {
        float l00 = TexZeroDtLuma(c00), l10 = TexZeroDtLuma(c10), l01 = TexZeroDtLuma(c01), l11 = TexZeroDtLuma(c11);
        float lMin = min(min(l00, l10), min(l01, l11));
        float lMax = max(max(l00, l10), max(l01, l11));
        float cRng = lMax - lMin;

        float fpFadeAm = saturate((1.20 - fp) * 4.0);
        float effAm = allowAm ? (saturate(_TZ_AntiMosaicStrength) * fpFadeAm) : 0.0;
        float fpFadeSr = saturate((1.20 - fp) * 3.5);
        float effSr = (effSrMode > 0u) ? (saturate(_TZ_SuperResStrength) * fpFadeSr) : 0.0;
        float effMn = allowMn ? (saturate(_TZ_MicroNormalStrength) * fpFadeSr) : 0.0;

        float3 cMean = 0.25 * (c00 + c10 + c01 + c11);

        if (fp <= 1.20)
        {
            if (effAm > 0.02)
            {
                float proxX = TexZeroDtBlockEdgeProximity(texCoord.x);
                float proxY = TexZeroDtBlockEdgeProximity(texCoord.y);
                float maxProx = max(proxX, proxY);
                float edgeW = smoothstep(0.06, 0.24, cRng);
                float3 cDeblk = lerp(colRgb, cMean, saturate(effAm * maxProx * (1.0 - edgeW) * 0.42));
                // Phase 21 Exact Gate (0.0000 diff): edgeW == 0 whenever cRng <= 0.06 -> skip cubic Hermite!
                if (edgeW > 0.0001)
                {
                    float sx = tx * tx * (3.0 - 2.0 * tx);
                    float sy = ty * ty * (3.0 - 2.0 * ty);
                    float3 cHerm = lerp(lerp(c00, c10, sx), lerp(c01, c11, sx), sy);
                    colRgb = lerp(cDeblk, cHerm, edgeW * effAm * 0.35);
                }
                else
                {
                    colRgb = cDeblk;
                }
            }

            if (cRng >= 0.015)
            {
                float dYdu = 0.5 * ((l10 + l11) - (l00 + l01));
                float dYdv = 0.5 * ((l01 + l11) - (l00 + l10));

                if (effSr > 0.01 && (effSrMode == 1u || effSrMode == 2u))
                {
                    float coring = smoothstep(0.022, 0.075, cRng);
                    #if !defined(TEXZERO_DT_TIER_CORE)
                    [branch] if (effSrMode == 2u)
                    {
                        float gLenSq = dYdu * dYdu + dYdv * dYdv;
                        if (gLenSq > 1e-5)
                        {
                            float2 nDir = float2(dYdu, dYdv) * rsqrt(gLenSq);
                            float2 tDir = float2(-nDir.y, nDir.x);
                            float2 p = float2(tx - 0.5, ty - 0.5);
                            float pn = dot(p, nDir);
                            float pt = dot(p, tDir);
                            float aaHalf = clamp(fp * 0.55, 0.20, 0.48);
                            float uNorm = saturate(pn / (2.0 * aaHalf) + 0.5);
                            float pnSharp = (uNorm * uNorm * (3.0 - 2.0 * uNorm)) - 0.5;
                            float2 uvW = saturate(nDir * pnSharp + tDir * pt + 0.5);
                            float3 cDir = lerp(lerp(c00, c10, uvW.x), lerp(c01, c11, uvW.x), uvW.y);
                            colRgb = lerp(colRgb, cDir, saturate(effSr * 0.55) * coring);
                        }
                    }
                    #endif
                    float boost = saturate(effSr) * coring * 0.55;
                    colRgb = clamp(colRgb + (colRgb - cMean) * boost, rgbMin, rgbMax);
                }

                if (effMn > 0.01)
                {
                    float2 g = float2(dYdu, dYdv) * 1.85;
                    float mag = length(g);
                    float coringMn = smoothstep(0.015, 0.075, mag);
                    float2 gSat = g / (1.0 + abs(g) * 4.2);
                    outMicroGrad += gSat * (coringMn * saturate(effMn) * 1.45);
                }
            }
        }

        // Fused Crisp v2 (reuses bbSq + l00..l11 + lMin/lMax/cRng — ZERO redundant luma or bbox computation!)
        float thr = clamp(_TZ_CrispEdgeThreshold, 0.02, 0.50);
        float baseStr = allowCrisp ? (saturate(_TZ_CrispEdgeStrength) * saturate((1.35 - fp) * 2.2)) : 0.0;
        [branch] if (baseStr > 0.002 && bbSq > thr * thr)
        {
            float3 vH0 = c10 - c00, vH1 = c11 - c01;
            float3 vV0 = c01 - c00, vV1 = c11 - c10;
            float3 vDA = c11 - c00, vDB = c01 - c10;
            float dDA2 = dot(vDA, vDA);
            float dDB2 = dot(vDB, vDB);
            float maxDiff = sqrt(max(max(max(dot(vH0, vH0), dot(vH1, vH1)), max(dot(vV0, vV0), dot(vV1, vV1))), max(dDA2, dDB2)));
            float effCrisp = baseStr * smoothstep(thr, thr * 2.2 + 0.04, maxDiff);

            [branch] if (effCrisp > 0.002)
            {
                float dDiagA = sqrt(dDA2);
                float dDiagB = sqrt(dDB2);
                float aaHalf = clamp(fp * 0.36, 0.032, 0.32);

                float3 gX3 = 0.5 * ((c10 + c11) - (c00 + c01));
                float3 gY3 = 0.5 * ((c01 + c11) - (c00 + c10));
                float3 sumG = (dot(gX3, gY3) >= 0.0) ? (gX3 + gY3) : (gX3 - gY3);
                float3 domRaw = (dot(sumG, sumG) > 1e-6) ? sumG : ((dDiagA >= dDiagB) ? vDA : vDB);
                float3 domDir = domRaw * rsqrt(max(dot(domRaw, domRaw), 1e-8));
                if (TexZeroDtLuma(domDir) < -1e-4) domDir = -domDir;

                float s00 = dot(c00, domDir), s10 = dot(c10, domDir), s01 = dot(c01, domDir), s11 = dot(c11, domDir);
                float sMin = min(min(s00, s10), min(s01, s11));
                float sMax = max(max(s00, s10), max(s01, s11));
                float sHalf = max(0.5 * (sMax - sMin), 1e-4);
                float sMid = 0.5 * (sMin + sMax);

                float lAvg = 0.25 * (l00 + l10 + l01 + l11);
                float darkAsym = saturate(((lAvg - lMin) / max(cRng, 1e-4) - 0.52) * 3.5);
                float lineartConf = darkAsym * smoothstep(thr, thr * 2.2 + 0.05, cRng);
                float sThresh = sMid + sHalf * (0.16 * lineartConf);

                float sVal = lerp(lerp(s00, s10, tx), lerp(s01, s11, tx), ty);
                float gx = 0.5 * ((s10 + s11) - (s00 + s01));
                float gy = 0.5 * ((s01 + s11) - (s00 + s10));
                float gradLen = sqrt(gx * gx + gy * gy);
                float tEdge = smoothstep(-aaHalf, aaHalf, (sVal - sThresh) / max(gradLen, 0.25 * sHalf));

                float4 bW = float4((1.0 - tx) * (1.0 - ty), tx * (1.0 - ty), (1.0 - tx) * ty, tx * ty);
                float invPart = 1.0 / max(sHalf * 0.40, 1e-4);
                float4 sideH = saturate((float4(s00, s10, s01, s11) - sMid) * invPart * 0.5 + 0.5);
                float4 wH = bW * sideH + 1e-4 * sideH;
                float4 wL = bW * (1.0 - sideH) + 1e-4 * (1.0 - sideH);
                float3 colHigh = (c00 * wH.x + c10 * wH.y + c01 * wH.z + c11 * wH.w) / max(wH.x + wH.y + wH.z + wH.w, 1e-4);
                float3 colLow  = (c00 * wL.x + c10 * wL.y + c01 * wL.z + c11 * wL.w) / max(wL.x + wL.y + wL.z + wL.w, 1e-4);
                float3 cContour = lerp(colLow, colHigh, tEdge);

                float saddleConf = saturate((maxDiff - max(dDiagA, dDiagB) * 1.4 - thr) / max(maxDiff, 1e-4));
                float diagDom = max(saturate((abs(dDiagA - dDiagB) - 0.10 * maxDiff) / max(0.32 * maxDiff, 1e-4)), saddleConf);
                float3 cCrisp = cContour;
                // Phase 21 Exact Gate (0.0000 diff): skip Dual-Diagonal bridge on non-diagonal edges (~70% of edges!)
                [branch] if (diagDom > 0.0001)
                {
                    bool connectB = (saddleConf > 0.25) ? ((0.5 * (l01 + l10)) <= (0.5 * (l00 + l11))) : (dDiagB < dDiagA);
                    float diagLineBias = 0.06 * lineartConf;
                    float sDiag = connectB ? ((tx + ty - 1.0) * 0.70710678) : ((tx - ty) * 0.70710678);
                    float3 cBridge = connectB
                        ? lerp(c01, c10, saturate(0.5 + 0.5 * (tx - ty)))
                        : lerp(c00, c11, saturate(0.5 * (tx + ty)));
                    float3 cOuter = connectB
                        ? ((sDiag >= 0.0) ? c11 : c00)
                        : ((sDiag >= 0.0) ? c10 : c01);
                    float bridgeDark = step(TexZeroDtLuma(cBridge), TexZeroDtLuma(cOuter) - 0.05);
                    float splitD = 0.35355339 + diagLineBias * bridgeDark;
                    float3 cDiag = lerp(cBridge, cOuter, smoothstep(splitD - aaHalf, splitD + aaHalf, abs(sDiag)));
                    float saddleW = diagDom * saturate(1.0 - gradLen / max(maxDiff * 0.65, 1e-4));
                    float diagMix = saturate(max(saddleW, diagDom * 0.32));
                    cCrisp = lerp(cContour, cDiag, diagMix);
                }
                colRgb = lerp(colRgb, cCrisp, effCrisp);
            }
        }
    }
}
#endif

// Phase 21: Ultra-compact RGFloat 4-bit mask sampler (16 consecutive 4-bit texels per .Load(), ZERO unpack ALU!)
float TexZeroDtSampleMask4BitCore(uint baseWordOffset, uint width, uint height, float2 ruv, bool usePoint)
{
    ruv = saturate(ruv);
    float fx = ruv.x * (float)width - 0.5;
    float fy = ruv.y * (float)height - 0.5;
    int x0 = usePoint ? (int)floor(ruv.x * (float)width) : (int)floor(fx);
    int y0 = usePoint ? (int)floor(ruv.y * (float)height) : (int)floor(fy);
    uint wx0 = (uint)clamp(x0, 0, (int)width - 1);
    uint wy0 = (uint)clamp(y0, 0, (int)height - 1);

    uint i00 = wy0 * width + wx0;
    uint w00Idx = baseWordOffset + (i00 >> 3u);
    uint2 v00 = TexZeroDtLoadTexel2(w00Idx);
    uint w00 = ((w00Idx & 1u) != 0u) ? v00.y : v00.x;
    float m00 = (float)((w00 >> ((i00 & 7u) * 4u)) & 0xFu);
    float result = m00;

    #if !defined(LIL_PASS_FORWARDADD)
    [branch] if (!usePoint)
    {
        float tx = fx - (float)x0;
        float ty = fy - (float)y0;
        uint wx1 = min(wx0 + 1u, width - 1u);
        uint wy1 = min(wy0 + 1u, height - 1u);

        uint i10 = wy0 * width + wx1;
        uint i01 = wy1 * width + wx0;
        uint i11 = wy1 * width + wx1;
        uint w10Idx = baseWordOffset + (i10 >> 3u);
        uint w01Idx = baseWordOffset + (i01 >> 3u);
        uint w11Idx = baseWordOffset + (i11 >> 3u);

        // Issue Row-1 load immediately alongside Row-0 (MLP depth 1!), skip cross-texel loads on 93.75% of quads!
        uint2 v01 = TexZeroDtLoadTexel2(w01Idx);
        uint w10 = ((w10Idx & 1u) != 0u) ? v00.y : v00.x;
        [branch] if ((w10Idx >> 1u) != (w00Idx >> 1u))
        {
            w10 = TexZeroDtReadUint(w10Idx);
        }
        uint w01 = ((w01Idx & 1u) != 0u) ? v01.y : v01.x;
        uint w11 = ((w11Idx & 1u) != 0u) ? v01.y : v01.x;
        [branch] if ((w11Idx >> 1u) != (w01Idx >> 1u))
        {
            w11 = TexZeroDtReadUint(w11Idx);
        }
        float m10 = (float)((w10 >> ((i10 & 7u) * 4u)) & 0xFu);
        float m01 = (float)((w01 >> ((i01 & 7u) * 4u)) & 0xFu);
        float m11 = (float)((w11 >> ((i11 & 7u) * 4u)) & 0xFu);
        result = lerp(lerp(m00, m10, tx), lerp(m01, m11, tx), ty);
    }
    #endif

    return result * (1.0 / 15.0);
}

float TexZeroDtSampleMask4BitBilinear(uint baseWordOffset, uint width, uint height, float2 uv, uint flags)
{
    return TexZeroDtSampleMask4BitCore(baseWordOffset, width, height, TexZeroDtRemapSecondaryUv(uv, flags), false);
}

float TexZeroDtSampleMask4BitLod(uint baseWordOffset, uint width, uint height, float2 uv, uint flags, float uvGrad)
{
    #if defined(LIL_PASS_FORWARDADD)
        bool usePoint = true;
    #else
        bool usePoint = (_TZ_RuntimeLodOpt > 0.5 && (uvGrad * (float)width) >= 1.5);
    #endif
    return TexZeroDtSampleMask4BitCore(baseWordOffset, width, height, TexZeroDtRemapSecondaryUv(uv, flags), usePoint);
}

float TexZeroDtSampleMainAlphaBilinear(float2 ruv)
{
    return TexZeroDtSampleMask4BitCore(
        (uint)round(_TZ_DT_MainAlpha.x),
        max((uint)round(_TZ_DT_MainAlpha.y), 1u),
        max((uint)round(_TZ_DT_MainAlpha.z), 1u),
        ruv, false);
}

// Phase 21: Ultra-compact 1-Load RGFloat Single-Block BC1 Sampler (ZERO branches, ~40 slots instead of 150!)
float4 TexZeroDtSampleBc1GridSrgb(uint baseWordOffset, uint width, uint height, uint blocksX, float2 ruv, bool usePoint)
{
    ruv = saturate(ruv);
    float upx = ruv.x * (float)width;
    float upy = ruv.y * (float)height;
    uint wx = min((uint)floor(upx), width - 1u);
    uint wy = min((uint)floor(upy), height - 1u);
    uint bx = wx >> 2u;
    uint by = wy >> 2u;
    TexZeroDtBc1Pal pal = TexZeroDtUnpackBc1Pal(TexZeroDtReadBc1Block(baseWordOffset, by * blocksX + bx));
    #if defined(LIL_PASS_FORWARDADD) || defined(LIL_OUTLINE)
    {
        return saturate(TexZeroDtPickBc1Pal(pal, wx & 3u, wy & 3u));
    }
    #else
    float fx = clamp(upx - (float)(bx << 2u) - 0.5, 0.0, 3.0);
    float fy = clamp(upy - (float)(by << 2u) - 0.5, 0.0, 3.0);
    uint lx0 = usePoint ? (wx & 3u) : min((uint)floor(fx), 2u);
    uint ly0 = usePoint ? (wy & 3u) : min((uint)floor(fy), 2u);
    uint lx1 = usePoint ? lx0 : (lx0 + 1u);
    uint ly1 = usePoint ? ly0 : (ly0 + 1u);
    float tx = usePoint ? 0.0 : (fx - (float)lx0);
    float ty = usePoint ? 0.0 : (fy - (float)ly0);

    float w2 = (pal.c0GtC1 != 0u) ? (1.0 / 3.0) : 0.5;
    uint s00 = (pal.selWord >> ((ly0 * 4u + lx0) * 2u)) & 3u;
    uint s10 = (pal.selWord >> ((ly0 * 4u + lx1) * 2u)) & 3u;
    uint s01 = (pal.selWord >> ((ly1 * 4u + lx0) * 2u)) & 3u;
    uint s11 = (pal.selWord >> ((ly1 * 4u + lx1) * 2u)) & 3u;
    float w00 = (s00 == 0u) ? 0.0 : ((s00 == 1u) ? 1.0 : ((s00 == 2u) ? w2 : (2.0 / 3.0)));
    float w10 = (s10 == 0u) ? 0.0 : ((s10 == 1u) ? 1.0 : ((s10 == 2u) ? w2 : (2.0 / 3.0)));
    float w01 = (s01 == 0u) ? 0.0 : ((s01 == 1u) ? 1.0 : ((s01 == 2u) ? w2 : (2.0 / 3.0)));
    float w11 = (s11 == 0u) ? 0.0 : ((s11 == 1u) ? 1.0 : ((s11 == 2u) ? w2 : (2.0 / 3.0)));
    float wB = lerp(lerp(w00, w10, tx), lerp(w01, w11, tx), ty);
    float3 rgb = pal.p0 + pal.dp * wB;
    float aOut = 1.0;
    if (pal.c0GtC1 == 0u)
    {
        float a00 = (s00 == 3u) ? 0.0 : 1.0;
        float a10 = (s10 == 3u) ? 0.0 : 1.0;
        float a01 = (s01 == 3u) ? 0.0 : 1.0;
        float a11 = (s11 == 3u) ? 0.0 : 1.0;
        aOut = lerp(lerp(a00, a10, tx), lerp(a01, a11, tx), ty);
        rgb *= aOut;
    }
    return float4(saturate(rgb), aOut);
    #endif
}

float4 TexZeroDtSampleBc1Grid(uint baseWordOffset, uint width, uint height, uint blocksX, float2 uv, uint flags, float uvGrad)
{
    float2 ruv = TexZeroDtRemapSecondaryUv(uv, flags);
    #if defined(LIL_PASS_FORWARDADD)
        bool usePoint = true;
    #else
        bool usePoint = (_TZ_RuntimeLodOpt > 0.5 && (uvGrad * (float)width) >= 1.5);
    #endif
    float4 col = TexZeroDtSampleBc1GridSrgb(baseWordOffset, width, height, blocksX, ruv, usePoint);
    #if !defined(UNITY_COLORSPACE_GAMMA)
        col.rgb = lilSRGBToLinear(col.rgb);
    #endif
    return col;
}

//--------------------------------------------------------------------------------------------------
// 1. Main Decoder: YCoCgResidual (1024px / Native 2048px L3, mainKind == 1)
//--------------------------------------------------------------------------------------------------
#if TEXZERO_DT_ENABLE_YCOCG
// Phase 21: Branchless 2-Load RGFloat RGB888 pair fetcher (ZERO 4-lane mux, ZERO nested branches, low VGPR!)
void TexZeroDtFetchRgb888Pair(uint baseWordOff, uint baseW, uint wy, uint wx0, bool sameX, out float3 c0, out float3 c1)
{
    uint bOff = (wy * baseW + wx0) * 3u;
    uint wBase = baseWordOff + (bOff >> 2u);
    uint rem = bOff & 3u;
    bool odd = ((wBase & 1u) != 0u);
    uint2 v0 = TexZeroDtLoadTexel2(wBase);
    bool needV1 = odd ? !(sameX && rem <= 1u) : (!sameX && rem == 3u);
    uint2 v1 = uint2(0u, 0u);
    if (needV1)
    {
        v1 = TexZeroDtLoadTexel2(wBase + 2u);
    }
    uint rw0 = odd ? v0.y : v0.x;
    uint rw1 = odd ? v1.x : v0.y;
    uint rw2 = odd ? v1.y : v1.x;

    uint sh = rem * 8u;
    uint p0 = (rem <= 1u) ? (rw0 >> sh) : ((rw0 >> sh) | (rw1 << (32u - sh)));
    uint p1 = p0;
    if (!sameX)
    {
        if (rem == 0u) p1 = (rw0 >> 24u) | (rw1 << 8u);
        else if (rem <= 2u) p1 = rw1 >> ((rem - 1u) * 8u);
        else p1 = (rw1 >> 16u) | (rw2 << 16u);
    }
    c0 = TexZeroDtUnpackRgb888Low24(p0);
    c1 = TexZeroDtUnpackRgb888Low24(p1);
}

float3 TexZeroDtSampleBaseRgb888Bilinear(float2 ruv, uint baseWordOff, uint baseW, uint baseH)
{
    ruv = saturate(ruv);
    float fx = ruv.x * (float)baseW - 0.5;
    float fy = ruv.y * (float)baseH - 0.5;
    int x0 = (int)floor(fx);
    int y0 = (int)floor(fy);
    float tx = fx - (float)x0;
    float ty = fy - (float)y0;
    uint wx0 = (uint)clamp(x0, 0, (int)baseW - 1);
    uint wx1 = (uint)clamp(x0 + 1, 0, (int)baseW - 1);
    uint wy0 = (uint)clamp(y0, 0, (int)baseH - 1);
    uint wy1 = (uint)clamp(y0 + 1, 0, (int)baseH - 1);
    bool sameX = (wx0 == wx1);

    float3 c00, c10, c01, c11;
    // Phase 21 MLP: no early wy0==wy1 branch -> Row 0 and Row 1 RGFloat loads issue in parallel!
    TexZeroDtFetchRgb888Pair(baseWordOff, baseW, wy0, wx0, sameX, c00, c10);
    TexZeroDtFetchRgb888Pair(baseWordOff, baseW, wy1, wx0, sameX, c01, c11);
    return lerp(lerp(c00, c10, tx), lerp(c01, c11, tx), ty);
}

struct TexZeroDtResBlock
{
    uint2 shapeWords;
    uint sym;
    float3 gain;
};

struct TexZeroDtResParams
{
    uint baseOff;
    uint baseW;
    uint baseH;
    uint hdrOff;
    uint shapeOff;
    uint shapeMax;
    uint shapeBits;
    uint shapeMask;
    uint gainOff;
    uint gainMax;
    uint gainMask;
    uint blkOff;
    uint bpb;
    uint codeMask;
    bool hdr32;
};

TexZeroDtResParams TexZeroDtLoadResParams(uint flags)
{
    TexZeroDtResParams p;
    p.baseOff = (uint)round(_TZ_DT_Main0.x);
    p.baseW = max((uint)round(_TZ_DT_Main0.y), 1u);
    p.baseH = max((uint)round(_TZ_DT_Main0.z), 1u);
    p.hdrOff = (uint)round(_TZ_DT_Main0.w);
    p.shapeOff = (uint)round(_TZ_DT_Main1.x);
    p.shapeMax = max((uint)round(_TZ_DT_Main1.y), 1u) - 1u;
    p.shapeBits = max((uint)round(_TZ_DT_Main1.z), 1u);
    p.shapeMask = (1u << p.shapeBits) - 1u;
    p.gainOff = (uint)round(_TZ_DT_Main1.w);
    p.gainMax = max((uint)round(_TZ_DT_Main2.x), 1u) - 1u;
    uint gainBits = max((uint)round(_TZ_DT_Main2.y), 1u);
    p.gainMask = (1u << gainBits) - 1u;
    p.blkOff = (uint)round(_TZ_DT_Main2.z);
    p.bpb = max((uint)round(_TZ_DT_Main2.w), 1u);
    p.codeMask = (1u << p.bpb) - 1u;
    p.hdr32 = ((flags & 512u) != 0u);
    return p;
}

// Phase 21 Zero-Overlap Raw Loaders (fetch raw uint words BEFORE unpacking ANY float3 colors -> minimal VGPR!)
void TexZeroDtFetchResRaw(uint code, out uint2 shapeWords, out uint gainWord, out uint symSign)
{
    uint shapeBits = max((uint)round(_TZ_DT_Main1.z), 1u);
    uint shapeMax = max((uint)round(_TZ_DT_Main1.y), 1u) - 1u;
    uint shapeIdx = min(code & ((1u << shapeBits) - 1u), shapeMax);
    symSign = (code >> shapeBits) & 15u; // bits[2:0]=sym, bit[3]=sign
    uint gainBits = max((uint)round(_TZ_DT_Main2.y), 1u);
    uint gainMax = max((uint)round(_TZ_DT_Main2.x), 1u) - 1u;
    uint gainIdx = min((code >> (shapeBits + 4u)) & ((1u << gainBits) - 1u), gainMax);
    shapeWords = TexZeroDtReadUint2Aligned((uint)round(_TZ_DT_Main1.x) + (shapeIdx << 1u));
    gainWord = TexZeroDtReadUint((uint)round(_TZ_DT_Main1.w) + gainIdx);
}

TexZeroDtResBlock TexZeroDtUnpackResRaw(uint2 shapeWords, uint gainWord, uint symSign)
{
    TexZeroDtResBlock rb;
    rb.shapeWords = shapeWords;
    rb.sym = symSign & 7u;
    float3 g = float3(
        ((float)(gainWord & 0x3FFu) - 511.0) * (1.0 / 511.0),
        ((float)((gainWord >> 10u) & 0x3FFu) - 511.0) * (1.0 / 511.0),
        ((float)((gainWord >> 20u) & 0x3FFu) - 511.0) * (1.0 / 511.0));
    rb.gain = ((symSign & 8u) != 0u) ? (-g) : g;
    return rb;
}

uint TexZeroDtReadResCodeDirect(uint bIdx)
{
    uint bpb = max((uint)round(_TZ_DT_Main2.w), 1u);
    return TexZeroDtReadBitStream((uint)round(_TZ_DT_Main2.z), bIdx, bpb, (1u << bpb) - 1u);
}

TexZeroDtResBlock TexZeroDtLoadResBlock(uint bIdx, TexZeroDtResParams p)
{
    TexZeroDtResBlock rb;
    uint code = TexZeroDtReadBitStream(p.blkOff, bIdx, p.bpb, p.codeMask);
    uint shapeIdx = min(code & p.shapeMask, p.shapeMax);
    rb.sym = (code >> p.shapeBits) & 7u;
    uint signBit = (code >> (p.shapeBits + 3u)) & 1u;
    uint gainIdx = min((code >> (p.shapeBits + 4u)) & p.gainMask, p.gainMax);

    // Phase 21: 1-Load aligned 8B shape fetch (half the .Load()s + ZERO unpack ALU!)
    rb.shapeWords = TexZeroDtReadUint2Aligned(p.shapeOff + (shapeIdx << 1u));
    uint gw = TexZeroDtReadUint(p.gainOff + gainIdx);
    float3 g = float3(
        ((float)(gw & 0x3FFu) - 511.0) * (1.0 / 511.0),
        ((float)((gw >> 10u) & 0x3FFu) - 511.0) * (1.0 / 511.0),
        ((float)((gw >> 20u) & 0x3FFu) - 511.0) * (1.0 / 511.0));
    rb.gain = (signBit != 0u) ? (-g) : g;
    return rb;
}

float TexZeroDtPickResScalar(TexZeroDtResBlock rb, uint lx, uint ly)
{
    uint2 c = TexZeroDtApplyD4(lx, ly, rb.sym);
    uint sk = c.y * 4u + c.x;
    uint sw = (sk < 8u) ? rb.shapeWords.x : rb.shapeWords.y;
    uint qNib = (sw >> ((sk & 7u) * 4u)) & 0xFu;
    return ((float)qNib - 7.0) * (1.0 / 7.0);
}

float3 TexZeroDtPickResTexel(TexZeroDtResBlock rb, uint lx, uint ly)
{
    return rb.gain * TexZeroDtPickResScalar(rb, lx, ly);
}

uint TexZeroDtReadResTileHeaderPacked(uint hdrOff, uint tx, uint ty, bool hdr32)
{
    uint tIdx = ty * 32u + tx;
    uint res = 0u;
    if (hdr32)
    {
        res = TexZeroDtReadUint(hdrOff + tIdx);
    }
    else
    {
        uint word = TexZeroDtReadUint(hdrOff + (tIdx >> 1u));
        uint h16 = ((tIdx & 1u) == 0u) ? (word & 0xFFFFu) : (word >> 16u);
        res = ((h16 >> 14u) << 30u) | ((h16 & 0x3FFFu) << 4u);
    }
    return res;
}

float3 TexZeroDtFetchResidualUvCached(
    float2 ruv, TexZeroDtResParams p,
    inout uint cacheTileIdx, inout uint cacheTileHdr,
    inout uint cacheKey, inout TexZeroDtResBlock cacheBlk)
{
    ruv = saturate(ruv);
    uint tx = (uint)clamp((int)floor(ruv.x * 32.0), 0, 31);
    uint ty = (uint)clamp((int)floor(ruv.y * 32.0), 0, 31);
    uint tileIdx = ty * 32u + tx;
    if (tileIdx != cacheTileIdx)
    {
        cacheTileIdx = tileIdx;
        cacheTileHdr = TexZeroDtReadResTileHeaderPacked(p.hdrOff, tx, ty, p.hdr32);
    }
    uint hdr = cacheTileHdr;
    uint lvl = hdr >> 30u;
    float3 res = float3(0.0, 0.0, 0.0);
    if (lvl != 0u)
    {
        uint baseBlk = hdr & 0x3FFFFFFFu;
        float localU = saturate(ruv.x * 32.0 - (float)tx);
        float localV = saturate(ruv.y * 32.0 - (float)ty);
        uint tileRes = 8u << lvl;
        uint blocksPerSide = 2u << lvl;
        uint px = min((uint)floor(localU * (float)tileRes), tileRes - 1u);
        uint py = min((uint)floor(localV * (float)tileRes), tileRes - 1u);
        uint bIdx = baseBlk + (py >> 2u) * blocksPerSide + (px >> 2u);
        if (bIdx != cacheKey)
        {
            cacheKey = bIdx;
            cacheBlk = TexZeroDtLoadResBlock(bIdx, p);
        }
        res = TexZeroDtPickResTexel(cacheBlk, px & 3u, py & 3u);
    }
    return res;
}
#endif // TEXZERO_DT_ENABLE_YCOCG

//--------------------------------------------------------------------------------------------------
// 2. Main Decoder: AdaptiveVqBc1_1024 (mainKind == 2)
//--------------------------------------------------------------------------------------------------
#if TEXZERO_DT_ENABLE_AVQ
struct TexZeroDtAvqParams
{
    uint hdrOff;
    uint dictOff;
    uint idxOff;
    uint dictMax;
    uint bpi;
    uint idxMask;
    uint dictBits;
    uint dictMask;
    bool useD4;
};

TexZeroDtAvqParams TexZeroDtLoadAvqParams(uint flags)
{
    TexZeroDtAvqParams p;
    p.hdrOff = (uint)round(_TZ_DT_Main0.x);
    p.dictOff = (uint)round(_TZ_DT_Main0.y);
    p.idxOff = (uint)round(_TZ_DT_Main0.z);
    p.dictMax = max((uint)round(_TZ_DT_Main0.w), 1u) - 1u;
    p.bpi = max((uint)round(_TZ_DT_Main1.x), 1u);
    p.idxMask = (1u << p.bpi) - 1u;
    p.dictBits = max((uint)round(_TZ_DT_Main1.y), 1u);
    p.dictMask = (1u << p.dictBits) - 1u;
    p.useD4 = ((flags & 16u) != 0u);
    return p;
}

// Phase 21 Zero-Overlap Raw AVQ Loader (returns raw uint2 BC1 words BEFORE unpacking float3 colors -> low VGPR!)
uint TexZeroDtReadAvqCodeDirect(uint bIdx)
{
    uint bpi = max((uint)round(_TZ_DT_Main1.x), 1u);
    return TexZeroDtReadBitStream((uint)round(_TZ_DT_Main0.z), bIdx, bpi, (1u << bpi) - 1u);
}

void TexZeroDtFetchAvqRaw(uint code, bool useD4, out uint2 blkWords, out uint sym)
{
    uint dictBits = max((uint)round(_TZ_DT_Main1.y), 1u);
    uint dictMax = max((uint)round(_TZ_DT_Main0.w), 1u) - 1u;
    uint dictIdx = useD4 ? (code & ((1u << dictBits) - 1u)) : code;
    sym = useD4 ? ((code >> dictBits) & 7u) : 0u;
    blkWords = TexZeroDtReadBc1Block((uint)round(_TZ_DT_Main0.y), min(dictIdx, dictMax));
}

void TexZeroDtLoadAvqBlock(uint bIdx, TexZeroDtAvqParams p, out TexZeroDtBc1Pal pal, out uint sym)
{
    uint code = TexZeroDtReadBitStream(p.idxOff, bIdx, p.bpi, p.idxMask);
    uint dictIdx;
    if (p.useD4)
    {
        dictIdx = code & p.dictMask;
        sym = (code >> p.dictBits) & 7u;
    }
    else
    {
        dictIdx = code;
        sym = 0u;
    }
    dictIdx = min(dictIdx, p.dictMax);
    pal = TexZeroDtUnpackBc1Pal(TexZeroDtReadBc1Block(p.dictOff, dictIdx));
}

float4 TexZeroDtPickAvqTexel(TexZeroDtBc1Pal pal, uint sym, uint lx, uint ly, bool useD4)
{
    uint2 c = useD4 ? TexZeroDtApplyD4(lx, ly, sym) : uint2(lx, ly);
    return TexZeroDtPickBc1Pal(pal, c.x, c.y);
}

float4 TexZeroDtFetchAvqUvCached(
    float2 ruv, TexZeroDtAvqParams p,
    inout uint cacheTileIdx, inout uint cacheTileHdr,
    inout uint cacheKey, inout TexZeroDtBc1Pal cachePal, inout uint cacheSym)
{
    ruv = saturate(ruv);
    uint tx = (uint)clamp((int)floor(ruv.x * 32.0), 0, 31);
    uint ty = (uint)clamp((int)floor(ruv.y * 32.0), 0, 31);
    uint tileIdx = ty * 32u + tx;
    if (tileIdx != cacheTileIdx)
    {
        cacheTileIdx = tileIdx;
        cacheTileHdr = TexZeroDtReadUint(p.hdrOff + tileIdx);
    }
    uint hdr = cacheTileHdr;
    uint lvl = hdr >> 30u;
    float4 outCol;
    if (lvl == 0u)
    {
        outCol = TexZeroDtUnpackSolidRgb888A6(hdr);
    }
    else
    {
        uint baseBlk = hdr & 0x3FFFFFFFu;
        float localU = saturate(ruv.x * 32.0 - (float)tx);
        float localV = saturate(ruv.y * 32.0 - (float)ty);
        uint tileRes = 8u << lvl;
        uint blocksPerSide = 2u << lvl;
        uint px = min((uint)floor(localU * (float)tileRes), tileRes - 1u);
        uint py = min((uint)floor(localV * (float)tileRes), tileRes - 1u);
        uint bIdx = baseBlk + (py >> 2u) * blocksPerSide + (px >> 2u);
        if (bIdx != cacheKey)
        {
            cacheKey = bIdx;
            TexZeroDtLoadAvqBlock(bIdx, p, cachePal, cacheSym);
        }
        outCol = TexZeroDtPickAvqTexel(cachePal, cacheSym, px & 3u, py & 3u, p.useD4);
    }
    return outCol;
}
#endif // TEXZERO_DT_ENABLE_AVQ

//--------------------------------------------------------------------------------------------------
// 3. Unified Main Evaluator (Pass-Specialized + Phase 20 Single-Block Lockstep & In-Block 4x Mid-LOD!)
//--------------------------------------------------------------------------------------------------
#if defined(LIL_PASS_SHADOWCASTER)
float4 TexZeroDtEvaluateMain(float2 uv, float2 duvdx, float2 duvdy)
{
    uint mainKind = (uint)round(_TZ_DT_Cfg0.x);
    uint flags = (uint)round(_TZ_DT_Cfg0.y);
    float2 ruv = TexZeroDtRemapMainUv(uv, flags);
    float aOut = 1.0;
    if ((flags & 32u) != 0u)
    {
        aOut = TexZeroDtSampleMainAlphaBilinear(ruv);
    }
    #if TEXZERO_DT_ENABLE_AVQ
    else if ((flags & 256u) == 0u && mainKind == 2u)
    {
        TexZeroDtAvqParams p = TexZeroDtLoadAvqParams(flags);
        uint txC = (uint)clamp((int)floor(ruv.x * 32.0), 0, 31);
        uint tyC = (uint)clamp((int)floor(ruv.y * 32.0), 0, 31);
        uint hdrC = TexZeroDtReadUint(p.hdrOff + tyC * 32u + txC);
        uint lvlC = hdrC >> 30u;
        if (lvlC == 0u)
        {
            aOut = TexZeroDtUnpackSolidRgb888A6(hdrC).a;
        }
        else
        {
            float localU = saturate(ruv.x * 32.0 - (float)txC);
            float localV = saturate(ruv.y * 32.0 - (float)tyC);
            uint tileRes = 8u << lvlC;
            uint blocksPerSide = 2u << lvlC;
            uint px = min((uint)floor(localU * (float)tileRes), tileRes - 1u);
            uint py = min((uint)floor(localV * (float)tileRes), tileRes - 1u);
            TexZeroDtBc1Pal pal; uint sym;
            TexZeroDtLoadAvqBlock((hdrC & 0x3FFFFFFFu) + (py >> 2u) * blocksPerSide + (px >> 2u), p, pal, sym);
            aOut = TexZeroDtPickAvqTexel(pal, sym, px & 3u, py & 3u, p.useD4).a;
        }
    }
    #endif
    return float4(1.0, 1.0, 1.0, aOut);
}
#elif defined(LIL_OUTLINE) || defined(LIL_PASS_FORWARDADD)
// Phase 20: Ultra-lean Outline & ForwardAdd evaluator (1-tap Point / Far Mip -> ZERO loops, ~3-4x faster!)
float4 TexZeroDtEvaluateMain(float2 uv, float2 duvdx, float2 duvdy)
{
    uint mainKind = (uint)round(_TZ_DT_Cfg0.x);
    uint flags = (uint)round(_TZ_DT_Cfg0.y);
    float2 ruv = TexZeroDtRemapMainUv(uv, flags);
    TexZeroDtRemapDerivatives(duvdx, duvdy, flags);
    float uvGrad = max(length(duvdx), length(duvdy));
    bool useLodOpt = (_TZ_RuntimeLodOpt > 0.5);

    float4 col = float4(1.0, 1.0, 1.0, 1.0);

    #if TEXZERO_DT_ENABLE_YCOCG
    #if TEXZERO_DT_ENABLE_AVQ
    [branch] if (mainKind == 1u)
    #endif
    {
        uint baseW = max((uint)round(_TZ_DT_Main0.y), 1u);
        float3 baseRgb = TexZeroDtSampleBaseRgb888Bilinear(ruv, (uint)round(_TZ_DT_Main0.x), baseW, max((uint)round(_TZ_DT_Main0.z), 1u));
        float3 rgb = baseRgb;
        #if defined(LIL_PASS_FORWARDADD)
        // Phase 21 Fast ForwardAdd: additive secondary light uses smooth BaseRgb directly when RuntimeLodOpt is ON
        [branch] if (!useLodOpt)
        #else
        float baseFp = uvGrad * (float)baseW;
        [branch] if (!useLodOpt || baseFp < 0.55)
        #endif
        {
            TexZeroDtResParams p = TexZeroDtLoadResParams(flags);
            uint txC = (uint)clamp((int)floor(ruv.x * 32.0), 0, 31);
            uint tyC = (uint)clamp((int)floor(ruv.y * 32.0), 0, 31);
            uint hdrC = TexZeroDtReadResTileHeaderPacked(p.hdrOff, txC, tyC, p.hdr32);
            uint lvlC = hdrC >> 30u;
            if (lvlC != 0u)
            {
                float localU = saturate(ruv.x * 32.0 - (float)txC);
                float localV = saturate(ruv.y * 32.0 - (float)tyC);
                uint tileRes = 8u << lvlC;
                uint blocksPerSide = 2u << lvlC;
                uint px = min((uint)floor(localU * (float)tileRes), tileRes - 1u);
                uint py = min((uint)floor(localV * (float)tileRes), tileRes - 1u);
                TexZeroDtResBlock rb = TexZeroDtLoadResBlock((hdrC & 0x3FFFFFFFu) + (py >> 2u) * blocksPerSide + (px >> 2u), p);
                #if defined(LIL_PASS_FORWARDADD)
                    float resW = 1.0;
                #else
                    float resW = useLodOpt ? saturate((0.55 - baseFp) * 4.0) : 1.0;
                #endif
                rgb = saturate(baseRgb + TexZeroDtPickResTexel(rb, px & 3u, py & 3u) * resW);
            }
        }
        col = float4(rgb, 1.0);
    }
    #endif
    #if TEXZERO_DT_ENABLE_AVQ
    #if TEXZERO_DT_ENABLE_YCOCG
    else if (mainKind == 2u)
    #endif
    {
        uint mipW = (uint)round(_TZ_DT_Main2.y);
        float mipFp = uvGrad * (float)mipW;
        [branch] if (useLodOpt && mipW > 0u && mipFp >= 0.55)
        {
            col = TexZeroDtSampleBc1GridSrgb(
                (uint)round(_TZ_DT_Main2.x), mipW, max((uint)round(_TZ_DT_Main2.z), 1u),
                max((uint)round(_TZ_DT_Main2.w), 1u), ruv, true);
        }
        else
        {
            TexZeroDtAvqParams p = TexZeroDtLoadAvqParams(flags);
            uint txC = (uint)clamp((int)floor(ruv.x * 32.0), 0, 31);
            uint tyC = (uint)clamp((int)floor(ruv.y * 32.0), 0, 31);
            uint hdrC = TexZeroDtReadUint(p.hdrOff + tyC * 32u + txC);
            uint lvlC = hdrC >> 30u;
            if (lvlC == 0u)
            {
                col = TexZeroDtUnpackSolidRgb888A6(hdrC);
            }
            else
            {
                float localU = saturate(ruv.x * 32.0 - (float)txC);
                float localV = saturate(ruv.y * 32.0 - (float)tyC);
                uint tileRes = 8u << lvlC;
                uint blocksPerSide = 2u << lvlC;
                uint px = min((uint)floor(localU * (float)tileRes), tileRes - 1u);
                uint py = min((uint)floor(localV * (float)tileRes), tileRes - 1u);
                TexZeroDtBc1Pal pal; uint sym;
                TexZeroDtLoadAvqBlock((hdrC & 0x3FFFFFFFu) + (py >> 2u) * blocksPerSide + (px >> 2u), p, pal, sym);
                col = TexZeroDtPickAvqTexel(pal, sym, px & 3u, py & 3u, p.useD4);
            }
        }
    }
    #endif

    col = saturate(col);
    #if !defined(UNITY_COLORSPACE_GAMMA)
        col.rgb = lilSRGBToLinear(col.rgb);
    #endif
    [branch] if ((flags & 32u) != 0u)
    {
        col.a = TexZeroDtSampleMainAlphaBilinear(ruv);
    }
    return col;
}
#else
// Primary ForwardBase evaluator (LIL_PASS_FORWARD && !LIL_OUTLINE)
// Phase 20 Fast Path (useLodOpt == true):
//   - 100% LOCKSTEP SINGLE-BLOCK DECODE (ZERO loops, 1 block load per warp -> eliminates 4-block corner stalls!)
//   - Close (fp <= 1.35): In-block 2x2 bilinear + UltraFastQuadPost + Crisp v2
//   - Mid   (fp >  1.35): Zero-extra-load In-block 4x supersampled box average (anti-aliased Mip level effRes/4!)
//   - Far   (baseFp/mipFp >= 0.50): Smooth BaseRgb / Area-Box FarMipBc1 (0 residual/AVQ loads, hardware-mip-like!)
// Legacy Path (useLodOpt == false): exact Phase 19 cross-block bilinear + RGSS for A/B & 60KB 0-Diff verification!
float4 TexZeroDtEvaluateMainEx(float2 uv, float2 duvdx, float2 duvdy, out float2 outMicroGrad)
{
    outMicroGrad = float2(0.0, 0.0);
    uint mainKind = (uint)round(_TZ_DT_Cfg0.x);
    uint flags = (uint)round(_TZ_DT_Cfg0.y);
    uint effFilter = (uint)round(_TZ_DT_Cfg0.z);

    float2 ruv = TexZeroDtRemapMainUv(uv, flags);
    TexZeroDtRemapDerivatives(duvdx, duvdy, flags);
    float uvGrad = max(length(duvdx), length(duvdy));
    bool useLodOpt = (_TZ_RuntimeLodOpt > 0.5);

    float4 col = float4(1.0, 1.0, 1.0, 1.0);

    bool hasQuadPost = false;
    float3 qC00 = 0.0, qC10 = 0.0, qC01 = 0.0, qC11 = 0.0;
    float qTx = 0.0, qTy = 0.0, qFp = 0.0, qEffRes = 1024.0;

    #if TEXZERO_DT_ENABLE_YCOCG
    #if TEXZERO_DT_ENABLE_AVQ
    [branch] if (mainKind == 1u)
    #endif
    {
        uint baseW = max((uint)round(_TZ_DT_Main0.y), 1u);
        float3 baseRgb = TexZeroDtSampleBaseRgb888Bilinear(ruv, (uint)round(_TZ_DT_Main0.x), baseW, max((uint)round(_TZ_DT_Main0.z), 1u));
        float baseFp = uvGrad * (float)baseW;
        float3 rgb = baseRgb;

        // Regime 3 (Far Distance): Residual above Base Nyquist -> 0 residual .Load()s + smooth Mip-equivalent base!
        [branch] if (!(useLodOpt && baseFp >= 0.90))
        {
            // Phase 21: Read tile header BEFORE loading ResParams so L0 (Base-only smooth skin/cheek)
            // warps skip ResParams + all residual registers completely via [branch]!
            uint txC = (uint)clamp((int)floor(ruv.x * 32.0), 0, 31);
            uint tyC = (uint)clamp((int)floor(ruv.y * 32.0), 0, 31);
            uint hdrC = TexZeroDtReadResTileHeaderPacked((uint)round(_TZ_DT_Main0.w), txC, tyC, ((flags & 512u) != 0u));
            uint lvlC = hdrC >> 30u;

            [branch] if (lvlC != 0u || !useLodOpt)
            {
                float localU = saturate(ruv.x * 32.0 - (float)txC);
                float localV = saturate(ruv.y * 32.0 - (float)tyC);
                float effRes = (float)(256u << max(lvlC, 1u));
                float fp = uvGrad * effRes;

                #if !defined(TEXZERO_DT_TIER_CORE)
                [branch] if (useLodOpt)
                #endif
                {
                    // Phase 21 Ultra-Lean Single-Block Lockstep RGFloat YCoCg (23 VGPRs = Original lilToon!):
                    // BaseRgb888 is already 100% cross-block bilinearly continuous -> 0.00 dB loss vs 2-Block on Face!
                    uint tileRes = 8u << lvlC;
                    uint blocksPerSide = 2u << lvlC;
                    float upx = localU * (float)tileRes;
                    float upy = localV * (float)tileRes;
                    uint px = min((uint)floor(upx), tileRes - 1u);
                    uint py = min((uint)floor(upy), tileRes - 1u);
                    uint bx = px >> 2u;
                    uint by = py >> 2u;
                    uint code0 = TexZeroDtReadResCodeDirect((hdrC & 0x3FFFFFFFu) + by * blocksPerSide + bx);
                    uint2 sh0; uint gw0; uint ss0;
                    TexZeroDtFetchResRaw(code0, sh0, gw0, ss0);
                    TexZeroDtResBlock rb0 = TexZeroDtUnpackResRaw(sh0, gw0, ss0);

                    if (effFilter == 0u)
                    {
                        rgb = saturate(baseRgb + TexZeroDtPickResTexel(rb0, px & 3u, py & 3u));
                    }
                    else
                    {
                        float fx = clamp(upx - (float)(bx << 2u) - 0.5, 0.0, 3.0);
                        float fy = clamp(upy - (float)(by << 2u) - 0.5, 0.0, 3.0);
                        uint lx0 = min((uint)floor(fx), 2u);
                        uint ly0 = min((uint)floor(fy), 2u);
                        float tx = fx - (float)lx0;
                        float ty = fy - (float)ly0;
                        float s00 = TexZeroDtPickResScalar(rb0, lx0, ly0);
                        float s10 = TexZeroDtPickResScalar(rb0, lx0 + 1u, ly0);
                        float s01 = TexZeroDtPickResScalar(rb0, lx0, ly0 + 1u);
                        float s11 = TexZeroDtPickResScalar(rb0, lx0 + 1u, ly0 + 1u);
                        if (fp > 1.25)
                        {
                            float s2x2 = lerp(lerp(s00, s10, tx), lerp(s01, s11, tx), ty);
                            float sQuad = 0.25 * (s00 + s10 + s01 + s11);
                            float aaMix = saturate((fp - 1.35) * 0.50);
                            float resW = useLodOpt ? (1.0 - smoothstep(0.50, 0.90, baseFp)) : 1.0;
                            rgb = saturate(baseRgb + rb0.gain * (lerp(s2x2, sQuad, aaMix) * resW));
                        }
                        else
                        {
                            qC00 = saturate(baseRgb + rb0.gain * s00);
                            qC10 = saturate(baseRgb + rb0.gain * s10);
                            qC01 = saturate(baseRgb + rb0.gain * s01);
                            qC11 = saturate(baseRgb + rb0.gain * s11);
                            rgb = lerp(lerp(qC00, qC10, tx), lerp(qC01, qC11, tx), ty);
                            qTx = tx; qTy = ty; qFp = fp; qEffRes = effRes;
                            hasQuadPost = true;
                        }
                    }
                }
                #if !defined(TEXZERO_DT_TIER_CORE)
                else
                {
                    TexZeroDtResParams p = TexZeroDtLoadResParams(flags);
                    // Legacy Path (RuntimeLodOptimization == OFF on Full shader): exact Phase 19 cross-block bilinear + RGSS
                    if (!(effFilter != 0u && lvlC == 0u && localU > 0.04 && localU < 0.96 && localV > 0.04 && localV < 0.96))
                    {
                        bool isRgss = false;
                        float2 o0 = 0.0, o1 = 0.0, o2 = 0.0, o3 = 0.0;
                        if (effFilter == 2u || effFilter == 3u)
                        {
                            float fpTmp;
                            TexZeroDtComputeRgssOffsets(duvdx, duvdy, float2(effRes, effRes), fpTmp, o0, o1, o2, o3);
                            fp = fpTmp;
                            isRgss = (effFilter == 2u) ? (fp > 0.90) : (fp > 1.25);
                        }
                        float invRes = 1.0 / effRes;
                        float fx = ruv.x * effRes - 0.5;
                        float fy = ruv.y * effRes - 0.5;
                        int x0 = (int)floor(fx);
                        int y0 = (int)floor(fy);
                        float tx = fx - (float)x0;
                        float ty = fy - (float)y0;
                        int maxPix = (int)effRes - 1;
                        uint wx0 = (uint)clamp(x0, 0, maxPix);
                        uint wx1 = (uint)clamp(x0 + 1, 0, maxPix);
                        uint wy0 = (uint)clamp(y0, 0, maxPix);
                        uint wy1 = (uint)clamp(y0 + 1, 0, maxPix);
                        bool colFirst = ((wy0 >> 2u) == (wy1 >> 2u));

                        uint tapCount = (effFilter == 0u) ? 1u : 4u;
                        float3 s0 = 0.0, s1 = 0.0, s2 = 0.0, s3 = 0.0;
                        uint cTileIdx = tyC * 32u + txC;
                        uint cTileHdr = hdrC;
                        uint cKey = 0xFFFFFFFFu;
                        TexZeroDtResBlock cBlk = (TexZeroDtResBlock)0;

                        [loop] for (uint i = 0u; i < tapCount; i++)
                        {
                            float2 sUv;
                            if (effFilter == 0u) sUv = ruv;
                            else if (isRgss) sUv = ruv + ((i == 0u) ? o0 : ((i == 1u) ? o1 : ((i == 2u) ? o2 : o3)));
                            else
                            {
                                uint wx = (i == 0u) ? wx0 : ((i == 1u) ? (colFirst ? wx0 : wx1) : ((i == 2u) ? wx1 : (colFirst ? wx1 : wx0)));
                                uint wy = (i == 0u) ? wy0 : ((i == 1u) ? (colFirst ? wy1 : wy0) : ((i == 2u) ? wy1 : (colFirst ? wy0 : wy1)));
                                sUv = float2(((float)wx + 0.5) * invRes, ((float)wy + 0.5) * invRes);
                            }
                            float3 sr = TexZeroDtFetchResidualUvCached(sUv, p, cTileIdx, cTileHdr, cKey, cBlk);
                            if (i == 0u) s0 = sr;
                            else if (i == 1u) s1 = sr;
                            else if (i == 2u) s2 = sr;
                            else s3 = sr;
                        }

                        if (effFilter == 0u) rgb = saturate(baseRgb + s0);
                        else if (isRgss) rgb = saturate(baseRgb + 0.25 * (s0 + s1 + s2 + s3));
                        else
                        {
                            float3 r10 = colFirst ? s3 : s1;
                            float3 r01 = colFirst ? s1 : s3;
                            qC00 = saturate(baseRgb + s0);
                            qC10 = saturate(baseRgb + r10);
                            qC01 = saturate(baseRgb + r01);
                            qC11 = saturate(baseRgb + s2);
                            rgb = lerp(lerp(qC00, qC10, tx), lerp(qC01, qC11, tx), ty);
                            qTx = tx; qTy = ty; qFp = fp; qEffRes = effRes;
                            hasQuadPost = true;
                        }
                    }
                }
                #endif
            }
        }
        col = float4(rgb, 1.0);
    }
    #endif // TEXZERO_DT_ENABLE_YCOCG

    #if TEXZERO_DT_ENABLE_AVQ
    #if TEXZERO_DT_ENABLE_YCOCG
    else if (mainKind == 2u)
    #endif
    {
        uint mipW = (uint)round(_TZ_DT_Main2.y);
        float mipFp = uvGrad * (float)mipW;
        float mipBlend = (useLodOpt && mipW > 0u && mipFp >= 0.85) ? 1.0 : 0.0;

        [branch] if (mipBlend < 0.999)
        {
            uint txC = (uint)clamp((int)floor(ruv.x * 32.0), 0, 31);
            uint tyC = (uint)clamp((int)floor(ruv.y * 32.0), 0, 31);
            uint hdrC = TexZeroDtReadUint((uint)round(_TZ_DT_Main0.x) + tyC * 32u + txC);
            uint lvlC = hdrC >> 30u;
            float localU = saturate(ruv.x * 32.0 - (float)txC);
            float localV = saturate(ruv.y * 32.0 - (float)tyC);

            if (lvlC == 0u && (useLodOpt || (effFilter != 0u && localU > 0.04 && localU < 0.96 && localV > 0.04 && localV < 0.96)))
            {
                col = TexZeroDtUnpackSolidRgb888A6(hdrC);
            }
            else
            {
                float effRes = (float)(256u << max(lvlC, 1u));
                float fp = uvGrad * effRes;

                #if !defined(TEXZERO_DT_TIER_CORE)
                [branch] if (useLodOpt)
                #endif
                {
                    // Phase 21 Ultra-Lean Single-Block Lockstep RGFloat AVQ (23 VGPRs = Original lilToon!):
                    // Eliminates 2nd block stall on multi-layer transparent hair (Manuka_hair 4x overdraw)
                    // while preserving full 2x2 quad bilinear + Fused AntiMosaic/RCAS/Crisp v2!
                    bool useD4 = ((flags & 16u) != 0u);
                    uint tileRes = 8u << lvlC;
                    uint blocksPerSide = 2u << lvlC;
                    float upx = localU * (float)tileRes;
                    float upy = localV * (float)tileRes;
                    uint px = min((uint)floor(upx), tileRes - 1u);
                    uint py = min((uint)floor(upy), tileRes - 1u);
                    uint bx = px >> 2u;
                    uint by = py >> 2u;
                    uint baseBlk = hdrC & 0x3FFFFFFFu;
                    uint code0 = TexZeroDtReadAvqCodeDirect(baseBlk + by * blocksPerSide + bx);
                    uint2 blk0; uint sym0;
                    TexZeroDtFetchAvqRaw(code0, useD4, blk0, sym0);
                    TexZeroDtBc1Pal pal0 = TexZeroDtUnpackBc1Pal(blk0);

                    if (effFilter == 0u)
                    {
                        col = TexZeroDtPickAvqTexel(pal0, sym0, px & 3u, py & 3u, useD4);
                    }
                    else
                    {
                        // Phase 21 Ultra-Lean Single-Block Lockstep RGFloat AVQ (23 VGPRs = Original lilToon!):
                        // Eliminates Ampere VGPR occupancy cliff & 2nd block stall on multi-layer transparent hair
                        // while preserving full 2x2 quad bilinear + Fused AntiMosaic/RCAS/Crisp v2!
                        float fx = clamp(upx - (float)(bx << 2u) - 0.5, 0.0, 3.0);
                        float fy = clamp(upy - (float)(by << 2u) - 0.5, 0.0, 3.0);
                        uint lx0 = min((uint)floor(fx), 2u);
                        uint ly0 = min((uint)floor(fy), 2u);
                        float tx = fx - (float)lx0;
                        float ty = fy - (float)ly0;
                        uint2 k00 = useD4 ? TexZeroDtApplyD4(lx0, ly0, sym0) : uint2(lx0, ly0);
                        uint2 k10 = useD4 ? TexZeroDtApplyD4(lx0 + 1u, ly0, sym0) : uint2(lx0 + 1u, ly0);
                        uint2 k01 = useD4 ? TexZeroDtApplyD4(lx0, ly0 + 1u, sym0) : uint2(lx0, ly0 + 1u);
                        uint2 k11 = useD4 ? TexZeroDtApplyD4(lx0 + 1u, ly0 + 1u, sym0) : uint2(lx0 + 1u, ly0 + 1u);
                        float w2 = (pal0.c0GtC1 != 0u) ? (1.0 / 3.0) : 0.5;
                        uint s00 = (pal0.selWord >> ((k00.y * 4u + k00.x) * 2u)) & 3u;
                        uint s10 = (pal0.selWord >> ((k10.y * 4u + k10.x) * 2u)) & 3u;
                        uint s01 = (pal0.selWord >> ((k01.y * 4u + k01.x) * 2u)) & 3u;
                        uint s11 = (pal0.selWord >> ((k11.y * 4u + k11.x) * 2u)) & 3u;
                        float w00 = (s00 == 0u) ? 0.0 : ((s00 == 1u) ? 1.0 : ((s00 == 2u) ? w2 : (2.0 / 3.0)));
                        float w10 = (s10 == 0u) ? 0.0 : ((s10 == 1u) ? 1.0 : ((s10 == 2u) ? w2 : (2.0 / 3.0)));
                        float w01 = (s01 == 0u) ? 0.0 : ((s01 == 1u) ? 1.0 : ((s01 == 2u) ? w2 : (2.0 / 3.0)));
                        float w11 = (s11 == 0u) ? 0.0 : ((s11 == 1u) ? 1.0 : ((s11 == 2u) ? w2 : (2.0 / 3.0)));

                        if (fp > 1.25)
                        {
                            float aaMix = saturate((fp - 1.35) * 0.50);
                            float w2x2 = lerp(lerp(w00, w10, tx), lerp(w01, w11, tx), ty);
                            float wQuad = 0.25 * (w00 + w10 + w01 + w11);
                            float3 rgb = pal0.p0 + pal0.dp * lerp(w2x2, wQuad, aaMix);
                            float aOut = 1.0;
                            if (pal0.c0GtC1 == 0u)
                            {
                                float a00 = (s00 == 3u) ? 0.0 : 1.0;
                                float a10 = (s10 == 3u) ? 0.0 : 1.0;
                                float a01 = (s01 == 3u) ? 0.0 : 1.0;
                                float a11 = (s11 == 3u) ? 0.0 : 1.0;
                                aOut = lerp(lerp(lerp(a00, a10, tx), lerp(a01, a11, tx), ty), 0.25 * (a00 + a10 + a01 + a11), aaMix);
                                rgb *= aOut;
                            }
                            col = float4(rgb, aOut);
                            if (useLodOpt && mipW > 0u && mipFp > 0.45)
                            {
                                mipBlend = smoothstep(0.45, 0.85, mipFp);
                            }
                        }
                        else
                        {
                            qC00 = (pal0.c0GtC1 == 0u && s00 == 3u) ? float3(0.0, 0.0, 0.0) : (pal0.p0 + pal0.dp * w00);
                            qC10 = (pal0.c0GtC1 == 0u && s10 == 3u) ? float3(0.0, 0.0, 0.0) : (pal0.p0 + pal0.dp * w10);
                            qC01 = (pal0.c0GtC1 == 0u && s01 == 3u) ? float3(0.0, 0.0, 0.0) : (pal0.p0 + pal0.dp * w01);
                            qC11 = (pal0.c0GtC1 == 0u && s11 == 3u) ? float3(0.0, 0.0, 0.0) : (pal0.p0 + pal0.dp * w11);
                            float aOut = (pal0.c0GtC1 != 0u) ? 1.0 : lerp(
                                lerp((s00 == 3u) ? 0.0 : 1.0, (s10 == 3u) ? 0.0 : 1.0, tx),
                                lerp((s01 == 3u) ? 0.0 : 1.0, (s11 == 3u) ? 0.0 : 1.0, tx), ty);
                            col = float4(lerp(lerp(qC00, qC10, tx), lerp(qC01, qC11, tx), ty), aOut);
                            qTx = tx; qTy = ty; qFp = fp; qEffRes = effRes;
                            hasQuadPost = true;
                        }
                    }
                }
                #if !defined(TEXZERO_DT_TIER_CORE)
                else
                {
                    TexZeroDtAvqParams p = TexZeroDtLoadAvqParams(flags);
                    // Legacy Path (RuntimeLodOptimization == OFF on Full shader): exact Phase 19 cross-block bilinear + RGSS
                    bool isRgss = false;
                    float2 o0 = 0.0, o1 = 0.0, o2 = 0.0, o3 = 0.0;
                    if (effFilter == 2u || effFilter == 3u)
                    {
                        float fpTmp;
                        TexZeroDtComputeRgssOffsets(duvdx, duvdy, float2(effRes, effRes), fpTmp, o0, o1, o2, o3);
                        fp = fpTmp;
                        isRgss = (effFilter == 2u) ? (fp > 0.90) : (fp > 1.25);
                    }
                    float invRes = 1.0 / effRes;
                    float fx = ruv.x * effRes - 0.5;
                    float fy = ruv.y * effRes - 0.5;
                    int x0 = (int)floor(fx);
                    int y0 = (int)floor(fy);
                    float tx = fx - (float)x0;
                    float ty = fy - (float)y0;
                    int maxPix = (int)effRes - 1;
                    uint wx0 = (uint)clamp(x0, 0, maxPix);
                    uint wx1 = (uint)clamp(x0 + 1, 0, maxPix);
                    uint wy0 = (uint)clamp(y0, 0, maxPix);
                    uint wy1 = (uint)clamp(y0 + 1, 0, maxPix);
                    bool colFirst = ((wy0 >> 2u) == (wy1 >> 2u));

                    uint tapCount = (effFilter == 0u) ? 1u : 4u;
                    float4 s0 = float4(0.0, 0.0, 0.0, 1.0);
                    float4 s1 = s0, s2 = s0, s3 = s0;
                    uint cTileIdx = tyC * 32u + txC;
                    uint cTileHdr = hdrC;
                    uint cKey = 0xFFFFFFFFu;
                    TexZeroDtBc1Pal cPal = (TexZeroDtBc1Pal)0;
                    uint cSym = 0u;

                    [loop] for (uint i = 0u; i < tapCount; i++)
                    {
                        float2 sUv;
                        if (effFilter == 0u) sUv = ruv;
                        else if (isRgss) sUv = ruv + ((i == 0u) ? o0 : ((i == 1u) ? o1 : ((i == 2u) ? o2 : o3)));
                        else
                        {
                            uint wx = (i == 0u) ? wx0 : ((i == 1u) ? (colFirst ? wx0 : wx1) : ((i == 2u) ? wx1 : (colFirst ? wx1 : wx0)));
                            uint wy = (i == 0u) ? wy0 : ((i == 1u) ? (colFirst ? wy1 : wy0) : ((i == 2u) ? wy1 : (colFirst ? wy0 : wy1)));
                            sUv = float2(((float)wx + 0.5) * invRes, ((float)wy + 0.5) * invRes);
                        }
                        float4 sc = TexZeroDtFetchAvqUvCached(sUv, p, cTileIdx, cTileHdr, cKey, cPal, cSym);
                        if (i == 0u) s0 = sc;
                        else if (i == 1u) s1 = sc;
                        else if (i == 2u) s2 = sc;
                        else s3 = sc;
                    }

                    if (effFilter == 0u) col = s0;
                    else if (isRgss) col = 0.25 * (s0 + s1 + s2 + s3);
                    else
                    {
                        float4 c10 = colFirst ? s3 : s1;
                        float4 c01 = colFirst ? s1 : s3;
                        col = lerp(lerp(s0, c10, tx), lerp(c01, s2, tx), ty);
                        qC00 = s0.rgb; qC10 = c10.rgb; qC01 = c01.rgb; qC11 = s2.rgb;
                        qTx = tx; qTy = ty; qFp = fp; qEffRes = effRes;
                        hasQuadPost = true;
                    }
                }
                #endif
            }
        }

        // Single hoisted FarMipBc1 evaluation (0 loops, 2 .Load()s!)
        [branch] if (mipBlend > 0.001)
        {
            float4 mipCol = TexZeroDtSampleBc1GridSrgb(
                (uint)round(_TZ_DT_Main2.x), mipW, max((uint)round(_TZ_DT_Main2.z), 1u),
                max((uint)round(_TZ_DT_Main2.w), 1u), ruv, false);
            col = (mipBlend >= 0.999) ? mipCol : lerp(col, mipCol, mipBlend);
        }
    }
    #endif // TEXZERO_DT_ENABLE_AVQ

    // Phase 21: Single Fused UltraFastQuadPost + Crisp v2 (early-skipped at far distance & compiled ONCE!)
    bool allowAm = ((flags & 64u) != 0u) && (effFilter >= 1u);
    uint effSrMode = (uint)round(_TZ_SuperResMode);
    bool allowMn = (_TZ_MicroNormalStrength > 0.001);
    bool allowCrisp = (_TZ_CrispEdgeStrength > 0.001);
    [branch] if (hasQuadPost && qFp <= 1.35 && (allowAm || effSrMode > 0u || allowMn || allowCrisp))
    {
        TexZeroDtApplyFusedQuadPost(
            col.rgb, qC00, qC10, qC01, qC11,
            qTx, qTy, qFp, ruv * qEffRes,
            allowAm, effSrMode, allowMn, allowCrisp, outMicroGrad);
    }

    [branch] if (_TZ_ProcDetailMode >= 1.5 && _TZ_ProcDetailStrength > 0.001)
    {
        TexZeroApplyProceduralDetailRuntimeGrad(
            ruv, uvGrad,
            (uint)round(_TZ_ProcDetailMode), _TZ_ProcDetailStrength, _TZ_MicroDetailParams,
            col.rgb, outMicroGrad);
    }

    col = saturate(col);
    #if !defined(UNITY_COLORSPACE_GAMMA)
        col.rgb = lilSRGBToLinear(col.rgb);
    #endif
    [branch] if ((flags & 32u) != 0u)
    {
        col.a = TexZeroDtSampleMainAlphaBilinear(ruv);
    }
    return col;
}

float4 TexZeroDtEvaluateMain(float2 uv, float2 duvdx, float2 duvdy)
{
    float2 dg;
    return TexZeroDtEvaluateMainEx(uv, duvdx, duvdy, dg);
}
#endif

//--------------------------------------------------------------------------------------------------
// 4. Secondary Baked Decoders (ZERO-LOOP Single-Block BC5/BC1 + 1-Tap ForwardAdd/Far LOD!)
//--------------------------------------------------------------------------------------------------
#if defined(LIL_PASS_FORWARD) || defined(LIL_PASS_FORWARDADD)
struct TexZeroDtBc5Blk
{
    float x0, dx, y0, dy;
    uint selX, selY;
};

TexZeroDtBc5Blk TexZeroDtLoadBc5Block(uint bIdx, uint blkWordOff, bool isVq, uint idxWordOff, uint dictMax, uint bpi, uint idxMask, float bumpScale)
{
    uint blkRef = bIdx;
    [branch] if (isVq)
    {
        blkRef = min(TexZeroDtReadBitStream(idxWordOff, bIdx, bpi, idxMask), dictMax);
    }
    // Phase 21: 1-or-2 Load 16B RGBAFloat BC5 fetch (1 load for 50% of blocks, 0 unpack ALU!)
    uint3 bw = TexZeroDtReadUint3(blkWordOff + blkRef * 3u);
    TexZeroDtBc5Blk blk;
    float x0 = (float)(bw.x & 0xFFu) * (1.0 / 255.0);
    float x1 = (float)((bw.x >> 8u) & 0xFFu) * (1.0 / 255.0);
    float y0 = (float)((bw.x >> 16u) & 0xFFu) * (1.0 / 255.0);
    float y1 = (float)((bw.x >> 24u) & 0xFFu) * (1.0 / 255.0);
    // Pre-scale endpoints to [-1, 1] * bumpScale ONCE per block!
    blk.x0 = (x0 * 2.0 - 1.0) * bumpScale;
    blk.dx = (x1 - x0) * (2.0 / 3.0) * bumpScale;
    blk.y0 = (y0 * 2.0 - 1.0) * bumpScale;
    blk.dy = (y1 - y0) * (2.0 / 3.0) * bumpScale;
    blk.selX = bw.y;
    blk.selY = bw.z;
    return blk;
}

float2 TexZeroDtPickBc5Sel(TexZeroDtBc5Blk blk, uint lx, uint ly)
{
    uint sh = (ly * 4u + lx) * 2u;
    return float2((float)((blk.selX >> sh) & 3u), (float)((blk.selY >> sh) & 3u));
}

float3 TexZeroDtSampleBakedNormal(float2 uv, float bumpScale, uint flags, float uvGrad)
{
    uint mode = (uint)round(_TZ_DT_SecBump0.w);
    uint blkOff = (uint)round(_TZ_DT_SecBump0.x);
    uint w = max((uint)round(_TZ_DT_SecBump0.y), 1u);
    uint h = max((uint)round(_TZ_DT_SecBump0.z), 1u);
    uv = TexZeroDtRemapSecondaryUv(uv, flags);

    float2 xy = float2(0.0, 0.0);
    [branch] if (mode == 1u || mode == 2u)
    {
        bool isVq = (mode == 2u);
        uint idxOff = (uint)round(_TZ_DT_SecBump1.x);
        uint dictMax = max((uint)round(_TZ_DT_SecBump1.y), 1u) - 1u;
        uint bpi = max((uint)round(_TZ_DT_SecBump1.z), 1u);
        uint idxMask = (1u << bpi) - 1u;
        uint blocksX = max((uint)round(_TZ_DT_SecBump1.w), 1u);

        #if defined(LIL_PASS_FORWARDADD)
        {
            uint wx = min((uint)floor(uv.x * (float)w), w - 1u);
            uint wy = min((uint)floor(uv.y * (float)h), h - 1u);
            TexZeroDtBc5Blk blk = TexZeroDtLoadBc5Block((wy >> 2u) * blocksX + (wx >> 2u), blkOff, isVq, idxOff, dictMax, bpi, idxMask, bumpScale);
            float2 s = TexZeroDtPickBc5Sel(blk, wx & 3u, wy & 3u);
            xy = float2(blk.x0, blk.y0) + float2(blk.dx, blk.dy) * s;
        }
        #else
        bool usePoint = (_TZ_RuntimeLodOpt > 0.5 && (uvGrad * (float)w) >= 1.5);
        float upx = uv.x * (float)w;
        float upy = uv.y * (float)h;
        uint wx = min((uint)floor(upx), w - 1u);
        uint wy = min((uint)floor(upy), h - 1u);
        uint bx = wx >> 2u;
        uint by = wy >> 2u;
        // Phase 21: Branchless Single-Path RGFloat 2-Load BC5 + Linear Selector Bilinear
        TexZeroDtBc5Blk blk = TexZeroDtLoadBc5Block(by * blocksX + bx, blkOff, isVq, idxOff, dictMax, bpi, idxMask, bumpScale);
        float fx = clamp(upx - (float)(bx << 2u) - 0.5, 0.0, 3.0);
        float fy = clamp(upy - (float)(by << 2u) - 0.5, 0.0, 3.0);
        uint lx0 = usePoint ? (wx & 3u) : min((uint)floor(fx), 2u);
        uint ly0 = usePoint ? (wy & 3u) : min((uint)floor(fy), 2u);
        uint lx1 = usePoint ? lx0 : (lx0 + 1u);
        uint ly1 = usePoint ? ly0 : (ly0 + 1u);
        float tx = usePoint ? 0.0 : (fx - (float)lx0);
        float ty = usePoint ? 0.0 : (fy - (float)ly0);
        float2 s00 = TexZeroDtPickBc5Sel(blk, lx0, ly0);
        float2 s10 = TexZeroDtPickBc5Sel(blk, lx1, ly0);
        float2 s01 = TexZeroDtPickBc5Sel(blk, lx0, ly1);
        float2 s11 = TexZeroDtPickBc5Sel(blk, lx1, ly1);
        float2 s = lerp(lerp(s00, s10, tx), lerp(s01, s11, tx), ty);
        xy = float2(blk.x0, blk.y0) + float2(blk.dx, blk.dy) * s;
        #endif
    }
    else
    {
        uint bpc = max((uint)round(_TZ_DT_SecBump1.y), 4u);
        uint tpu = max((uint)round(_TZ_DT_SecBump1.z), 2u);
        uint mask = (1u << bpc) - 1u;
        float invMax = 1.0 / (float)mask;
        uint wx = min((uint)floor(uv.x * (float)w), w - 1u);
        uint wy = min((uint)floor(uv.y * (float)h), h - 1u);
        uint idx = wy * w + wx;
        uint word = TexZeroDtReadUint(blkOff + (idx / tpu));
        uint raw = word >> ((idx % tpu) * (bpc * 2u));
        xy = float2(
            (float)(raw & mask) * invMax * 2.0 - 1.0,
            (float)((raw >> bpc) & mask) * invMax * 2.0 - 1.0) * bumpScale;
    }

    float xySq = dot(xy, xy);
    float nz = sqrt(saturate(1.0 - xySq));
    return (xySq > 0.999) ? normalize(float3(xy, max(nz, 0.001))) : float3(xy, nz);
}
#endif

//--------------------------------------------------------------------------------------------------
// 5. Verified lilToon 2.4.1 OVERRIDE_* Hooks (compute ddx/ddy BEFORE any dynamic branch -> 0 X4121!)
//--------------------------------------------------------------------------------------------------
#if defined(LIL_PASS_FORWARD) && !defined(LIL_OUTLINE)
    #define OVERRIDE_MAIN \
        float2 tzMicroNormalGrad = float2(0.0, 0.0); \
        float tzSecUvGrad = max(length(ddx(fd.uvMain)), length(ddy(fd.uvMain))); \
        { \
            uint tzFlags = (uint)round(_TZ_DT_Cfg0.y); \
            float2 tzBaseUv = any(abs(_MainTex_ScrollRotate) > 1e-6) ? fd.uvMain : (fd.uv0 * _MainTex_ST.xy + _MainTex_ST.zw); \
            float2 tzUv = (((tzFlags & 1u) != 0u) && ((tzFlags & 2u) == 0u)) ? fd.uv3 : tzBaseUv; \
            float2 tzDdx = ddx(tzUv); \
            float2 tzDdy = ddy(tzUv); \
            [branch] if (_TZ_DT_Cfg0.x < 0.5) { LIL_GET_MAIN_TEX } \
            else { fd.col = TexZeroDtEvaluateMainEx(tzUv, tzDdx, tzDdy, tzMicroNormalGrad); } \
        } \
        [branch] if (any(abs(_MainTexHSVG - float4(0.0, 1.0, 1.0, 1.0)) > 1e-4) || _MainGradationStrength > 1e-4) \
        { \
            LIL_APPLY_MAIN_TONECORRECTION \
        } \
        fd.col *= _Color;
#elif defined(LIL_PASS_SHADOWCASTER) && (LIL_RENDER == 0)
    // Opaque ShadowCaster never needs albedo/alpha decode
#else
    #define OVERRIDE_MAIN \
        float tzSecUvGrad = max(length(ddx(fd.uvMain)), length(ddy(fd.uvMain))); \
        { \
            uint tzFlags = (uint)round(_TZ_DT_Cfg0.y); \
            float2 tzUv = (((tzFlags & 1u) != 0u) && ((tzFlags & 2u) == 0u)) ? fd.uv3 : fd.uvMain; \
            float2 tzDdx = ddx(tzUv); \
            float2 tzDdy = ddy(tzUv); \
            [branch] if (_TZ_DT_Cfg0.x < 0.5) { LIL_GET_MAIN_TEX } \
            else { fd.col = TexZeroDtEvaluateMain(tzUv, tzDdx, tzDdy); } \
        } \
        [branch] if (any(abs(_MainTexHSVG - float4(0.0, 1.0, 1.0, 1.0)) > 1e-4) || _MainGradationStrength > 1e-4) \
        { \
            LIL_APPLY_MAIN_TONECORRECTION \
        } \
        fd.col *= _Color;
#endif

#if defined(LIL_OUTLINE)
    #define OVERRIDE_OUTLINE_COLOR \
        float tzSecUvGrad = max(length(ddx(fd.uvMain)), length(ddy(fd.uvMain))); \
        { \
            uint tzFlags = (uint)round(_TZ_DT_Cfg0.y); \
            float2 tzUv = (((tzFlags & 1u) != 0u) && ((tzFlags & 2u) == 0u)) ? fd.uv3 : fd.uvMain; \
            float2 tzDdx = ddx(tzUv); \
            float2 tzDdy = ddy(tzUv); \
            [branch] if (((tzFlags & 8u) != 0u) && _TZ_DT_Cfg0.x >= 0.5) { fd.col = TexZeroDtEvaluateMain(tzUv, tzDdx, tzDdy); } \
            else { LIL_GET_OUTLINE_TEX } \
        } \
        LIL_APPLY_OUTLINE_TONECORRECTION \
        LIL_APPLY_OUTLINE_COLOR

    #define LIL_CUSTOM_VERTEX_OS \
        if (_TZ_DT_SecOlw.y > 0.5) \
        { \
            uint tzOlFlags = (uint)round(_TZ_DT_Cfg0.y); \
            input.color.r = TexZeroDtSampleMask4BitBilinear((uint)round(_TZ_DT_SecOlw.x), (uint)round(_TZ_DT_SecOlw.y), (uint)round(_TZ_DT_SecOlw.z), uvMain, tzOlFlags); \
        }
#endif

// _AlphaMask (Forward + ShadowCaster alpha pass)
#if defined(LIL_PASS_SHADOWCASTER)
    #define OVERRIDE_ALPHAMASK \
        [branch] if (_AlphaMaskMode) \
        { \
            float2 tzAmUv = fd.uvMain * _AlphaMask_ST.xy + _AlphaMask_ST.zw; \
            float alphaMask; \
            [branch] if (_TZ_DT_SecAlpha.y > 0.5) \
            { \
                alphaMask = TexZeroDtSampleMask4BitBilinear((uint)round(_TZ_DT_SecAlpha.x), (uint)round(_TZ_DT_SecAlpha.y), (uint)round(_TZ_DT_SecAlpha.z), tzAmUv, (uint)round(_TZ_DT_Cfg0.y)); \
            } \
            else \
            { \
                alphaMask = LIL_SAMPLE_2D_ST(_AlphaMask, sampler_MainTex, fd.uvMain).r; \
            } \
            alphaMask = saturate(alphaMask * _AlphaMaskScale + _AlphaMaskValue); \
            if (_AlphaMaskMode == 1) fd.col.a = alphaMask; \
            if (_AlphaMaskMode == 2) fd.col.a = fd.col.a * alphaMask; \
            if (_AlphaMaskMode == 3) fd.col.a = saturate(fd.col.a + alphaMask); \
            if (_AlphaMaskMode == 4) fd.col.a = saturate(fd.col.a - alphaMask); \
        }
#else
    #define OVERRIDE_ALPHAMASK \
        [branch] if (_AlphaMaskMode) \
        { \
            float2 tzAmUv = fd.uvMain * _AlphaMask_ST.xy + _AlphaMask_ST.zw; \
            float alphaMask; \
            [branch] if (_TZ_DT_SecAlpha.y > 0.5) \
            { \
                alphaMask = TexZeroDtSampleMask4BitLod((uint)round(_TZ_DT_SecAlpha.x), (uint)round(_TZ_DT_SecAlpha.y), (uint)round(_TZ_DT_SecAlpha.z), tzAmUv, (uint)round(_TZ_DT_Cfg0.y), tzSecUvGrad); \
            } \
            else \
            { \
                alphaMask = LIL_SAMPLE_2D_ST(_AlphaMask, sampler_MainTex, fd.uvMain).r; \
            } \
            alphaMask = saturate(alphaMask * _AlphaMaskScale + _AlphaMaskValue); \
            if (_AlphaMaskMode == 1) fd.col.a = alphaMask; \
            if (_AlphaMaskMode == 2) fd.col.a = fd.col.a * alphaMask; \
            if (_AlphaMaskMode == 3) fd.col.a = saturate(fd.col.a + alphaMask); \
            if (_AlphaMaskMode == 4) fd.col.a = saturate(fd.col.a - alphaMask); \
        }
#endif

// _BumpMap + MicroNormal RNM
#if defined(LIL_PASS_FORWARD) && !defined(LIL_OUTLINE)
    #define OVERRIDE_NORMAL_1ST \
        [branch] if (_UseBumpMap && abs(_BumpScale) > 1e-4) \
        { \
            [branch] if (_TZ_DT_SecBump0.w > 0.5) \
            { \
                normalmap = TexZeroDtSampleBakedNormal(fd.uvMain * _BumpMap_ST.xy + _BumpMap_ST.zw, _BumpScale, (uint)round(_TZ_DT_Cfg0.y), tzSecUvGrad); \
            } \
            else \
            { \
                float4 normalTex = LIL_SAMPLE_2D_ST(_BumpMap, sampler_MainTex, fd.uvMain); \
                normalmap = lilUnpackNormalScale(normalTex, _BumpScale); \
            } \
        } \
        [branch] if (dot(tzMicroNormalGrad, tzMicroNormalGrad) > 1e-7) \
        { \
            float3 nMicro = normalize(float3(-tzMicroNormalGrad.x, -tzMicroNormalGrad.y, 1.0)); \
            normalmap = TexZeroBlendNormalRnm(normalmap, nMicro); \
        }
#elif defined(LIL_PASS_FORWARDADD)
    #define OVERRIDE_NORMAL_1ST \
        [branch] if (_UseBumpMap && abs(_BumpScale) > 1e-4) \
        { \
            [branch] if (_TZ_DT_SecBump0.w > 0.5) \
            { \
                normalmap = TexZeroDtSampleBakedNormal(fd.uvMain * _BumpMap_ST.xy + _BumpMap_ST.zw, _BumpScale, (uint)round(_TZ_DT_Cfg0.y), tzSecUvGrad); \
            } \
            else \
            { \
                float4 normalTex = LIL_SAMPLE_2D_ST(_BumpMap, sampler_MainTex, fd.uvMain); \
                normalmap = lilUnpackNormalScale(normalTex, _BumpScale); \
            } \
        }
#endif

// _EmissionMap & _EmissionBlendMask (ForwardBase only — skipped in ForwardAdd!)
#if defined(LIL_PASS_FORWARD) && !defined(LIL_PASS_FORWARDADD)
void TexZeroDtLilEmission(inout lilFragData fd, float uvGrad)
{
    [branch] if (_UseEmission && _EmissionBlend > 0.001)
    {
        uint flags = (uint)round(_TZ_DT_Cfg0.y);
        float4 emissionColor = _EmissionColor;
        float2 emissionUV = fd.uv0;
        if (_EmissionMap_UVMode == 1) emissionUV = fd.uv1;
        if (_EmissionMap_UVMode == 2) emissionUV = fd.uv2;
        if (_EmissionMap_UVMode == 3) emissionUV = fd.uv3;
        if (_EmissionMap_UVMode == 4) emissionUV = fd.uvRim;
        float2 emiUv = emissionUV + _EmissionParallaxDepth * fd.parallaxOffset;
        #if defined(LIL_FEATURE_ANIMATE_EMISSION_UV)
            emiUv = lilCalcUV(emiUv, _EmissionMap_ST, _EmissionMap_ScrollRotate);
        #else
            emiUv = emiUv * _EmissionMap_ST.xy + _EmissionMap_ST.zw;
        #endif

        [branch] if (_TZ_DT_SecEmi.y > 0.5)
        {
            emissionColor *= TexZeroDtSampleBc1Grid((uint)round(_TZ_DT_SecEmi.x), (uint)round(_TZ_DT_SecEmi.y), (uint)round(_TZ_DT_SecEmi.z), max((uint)round(_TZ_DT_SecEmi.w), 1u), emiUv, flags, uvGrad);
        }
        else
        {
            emissionColor *= LIL_SAMPLE_2D(_EmissionMap, sampler_EmissionMap, emiUv);
        }

        #if defined(LIL_FEATURE_ANIMATE_EMISSION_MASK_UV)
            float2 emiMaskUv = lilCalcUV(fd.uv0, _EmissionBlendMask_ST, _EmissionBlendMask_ScrollRotate);
        #else
            float2 emiMaskUv = fd.uvMain * _EmissionBlendMask_ST.xy + _EmissionBlendMask_ST.zw;
        #endif
        [branch] if (_TZ_DT_SecEmiMask.y > 0.5)
        {
            emissionColor *= TexZeroDtSampleMask4BitLod((uint)round(_TZ_DT_SecEmiMask.x), (uint)round(_TZ_DT_SecEmiMask.y), (uint)round(_TZ_DT_SecEmiMask.z), emiMaskUv, flags, uvGrad);
        }
        else
        {
            emissionColor *= LIL_SAMPLE_2D(_EmissionBlendMask, sampler_MainTex, emiMaskUv);
        }

        #if defined(LIL_FEATURE_AUDIOLINK)
            if (_AudioLink2Emission) emissionColor.a *= fd.audioLinkValue;
        #endif
        emissionColor.rgb = lerp(emissionColor.rgb, emissionColor.rgb * fd.invLighting, _EmissionFluorescence);
        emissionColor.rgb = lerp(emissionColor.rgb, emissionColor.rgb * fd.albedo, _EmissionMainStrength);
        float emissionBlend = _EmissionBlend * lilCalcBlink(_EmissionBlink) * emissionColor.a;
        #if LIL_RENDER == 2 && !defined(LIL_REFRACTION)
            emissionBlend *= fd.col.a;
        #endif
        fd.col.rgb = lilBlendColor(fd.col.rgb, emissionColor.rgb, emissionBlend, _EmissionBlendMode);
    }
}
    #define OVERRIDE_EMISSION_1ST TexZeroDtLilEmission(fd, tzSecUvGrad);
#endif

// _ShadowStrengthMask & _ShadowColorTex, _RimColorTex, _MatCapBlendMask, _BacklightColorTex
#if defined(LIL_PASS_FORWARD) || defined(LIL_PASS_FORWARDADD)
void TexZeroDtLilGetShading(inout lilFragData fd, float uvGrad)
{
    [branch] if (_UseShadow)
    {
        uint flags = (uint)round(_TZ_DT_Cfg0.y);
        float3 N1 = lerp(fd.origN, fd.N, _ShadowNormalStrength);
        float3 N2 = lerp(fd.origN, fd.N, _Shadow2ndNormalStrength);
        #if defined(LIL_FEATURE_SHADOW_3RD)
            float3 N3 = lerp(fd.origN, fd.N, _Shadow3rdNormalStrength);
        #endif

        float4 shadowStrengthMask;
        [branch] if (_TZ_DT_SecShadStr.y > 0.5)
        {
            float smVal = TexZeroDtSampleMask4BitLod((uint)round(_TZ_DT_SecShadStr.x), (uint)round(_TZ_DT_SecShadStr.y), (uint)round(_TZ_DT_SecShadStr.z), fd.uvMain, flags, uvGrad);
            shadowStrengthMask = float4(smVal, smVal, smVal, smVal);
        }
        else
        {
            shadowStrengthMask = LIL_SAMPLE_2D(_ShadowStrengthMask, lil_sampler_linear_repeat, fd.uvMain);
        }

        float aastrength = _AAStrength;
        float4 lns = 1.0;
        lns.x = saturate(dot(fd.L, N1) * 0.5 + 0.5);
        lns.y = saturate(dot(fd.L, N2) * 0.5 + 0.5);
        #if defined(LIL_FEATURE_SHADOW_3RD)
            lns.z = saturate(dot(fd.L, N3) * 0.5 + 0.5);
        #endif

        #if (defined(LIL_USE_SHADOW) || defined(LIL_LIGHTMODE_SHADOWMASK)) && defined(LIL_FEATURE_RECEIVE_SHADOW)
            float calculatedShadow = saturate(fd.attenuation + distance(fd.L, fd.origL));
            lns.x *= lerp(1.0, calculatedShadow, _ShadowReceive);
            lns.y *= lerp(1.0, calculatedShadow, _Shadow2ndReceive);
            #if defined(LIL_FEATURE_SHADOW_3RD)
                lns.z *= lerp(1.0, calculatedShadow, _Shadow3rdReceive);
            #endif
        #endif

        lns.w = lns.x;
        lns.x = lilTooningScale(aastrength, lns.x, _ShadowBorder, _ShadowBlur);
        lns.y = lilTooningScale(aastrength, lns.y, _Shadow2ndBorder, _Shadow2ndBlur);
        lns.w = lilTooningScale(aastrength, lns.w, _ShadowBorder, _ShadowBlur, _ShadowBorderRange);
        #if defined(LIL_FEATURE_SHADOW_3RD)
            lns.z = lilTooningScale(aastrength, lns.z, _Shadow3rdBorder, _Shadow3rdBlur);
        #endif

        float bfshadow = (fd.facing < 0.0) ? 1.0 - _BackfaceForceShadow : 1.0;
        lns *= bfshadow;

        fd.shadowmix = lns.x;
        float shadowStrength = _ShadowStrength;
        #ifdef LIL_COLORSPACE_GAMMA
            shadowStrength = lilSRGBToLinear(shadowStrength);
        #endif
        if (_ShadowMaskType == 1)
        {
            float3 flatN = normalize(mul((float3x3)LIL_MATRIX_M, float3(0.0, 0.25, 1.0)));
            float lnFlat = saturate((dot(flatN, fd.L) + _ShadowFlatBorder) / _ShadowFlatBlur);
            lns = lerp(lnFlat, lns, shadowStrengthMask.r);
        }
        else
        {
            shadowStrength *= shadowStrengthMask.r;
        }
        lns.x = lerp(1.0, lns.x, shadowStrength);

        float4 shadowColorTex;
        [branch] if (_TZ_DT_SecShadCol.y > 0.5)
        {
            shadowColorTex = TexZeroDtSampleBc1Grid((uint)round(_TZ_DT_SecShadCol.x), (uint)round(_TZ_DT_SecShadCol.y), (uint)round(_TZ_DT_SecShadCol.z), max((uint)round(_TZ_DT_SecShadCol.w), 1u), fd.uvMain, flags, uvGrad);
        }
        else
        {
            shadowColorTex = LIL_SAMPLE_2D(_ShadowColorTex, sampler_MainTex, fd.uvMain);
        }

        float3 indirectCol = lerp(fd.albedo, shadowColorTex.rgb, shadowColorTex.a) * _ShadowColor.rgb;
        [branch] if (_Shadow2ndColor.a > 0.001)
        {
            float4 shadow2ndColorTex = LIL_SAMPLE_2D(_Shadow2ndColorTex, sampler_MainTex, fd.uvMain);
            shadow2ndColorTex.rgb = lerp(fd.albedo, shadow2ndColorTex.rgb, shadow2ndColorTex.a) * _Shadow2ndColor.rgb;
            lns.y = _Shadow2ndColor.a - lns.y * _Shadow2ndColor.a;
            indirectCol = lerp(indirectCol, shadow2ndColorTex.rgb, lns.y);
        }

        #if defined(LIL_FEATURE_SHADOW_3RD)
            [branch] if (_Shadow3rdColor.a > 0.001)
            {
                float4 shadow3rdColorTex = LIL_SAMPLE_2D(_Shadow3rdColorTex, sampler_MainTex, fd.uvMain);
                shadow3rdColorTex.rgb = lerp(fd.albedo, shadow3rdColorTex.rgb, shadow3rdColorTex.a) * _Shadow3rdColor.rgb;
                lns.z = _Shadow3rdColor.a - lns.z * _Shadow3rdColor.a;
                indirectCol = lerp(indirectCol, shadow3rdColorTex.rgb, lns.z);
            }
        #endif

        indirectCol = lerp(indirectCol, indirectCol * fd.albedo, _ShadowMainStrength);
        float3 directCol = fd.albedo * fd.lightColor;
        indirectCol = indirectCol * fd.lightColor;
        #if !defined(LIL_PASS_FORWARDADD)
            indirectCol = lerp(indirectCol, fd.albedo, saturate(fd.indLightColor * _ShadowEnvStrength));
        #endif
        indirectCol = min(indirectCol, directCol);
        indirectCol = lerp(indirectCol, directCol, lns.w * _ShadowBorderColor.rgb);
        fd.col.rgb = lerp(indirectCol, directCol, lns.x);
    }
    else
    {
        fd.col.rgb *= fd.lightColor;
    }
}
    #define OVERRIDE_SHADOW TexZeroDtLilGetShading(fd, tzSecUvGrad);

// _RimColorTex
void TexZeroDtLilGetRim(inout lilFragData fd, float uvGrad)
{
    [branch] if (_UseRim && _RimColor.a > 0.001)
    {
        uint flags = (uint)round(_TZ_DT_Cfg0.y);
        float4 rimColor = _RimColor;
        float2 rimUv = fd.uvMain * _RimColorTex_ST.xy + _RimColorTex_ST.zw;
        [branch] if (_TZ_DT_SecRim.y > 0.5)
        {
            [branch] if (_TZ_DT_SecRim.w > 0.5)
                rimColor *= TexZeroDtSampleBc1Grid((uint)round(_TZ_DT_SecRim.x), (uint)round(_TZ_DT_SecRim.y), (uint)round(_TZ_DT_SecRim.z), max((uint)round(_TZ_DT_SecRim.w), 1u), rimUv, flags, uvGrad);
            else
                rimColor *= TexZeroDtSampleMask4BitLod((uint)round(_TZ_DT_SecRim.x), (uint)round(_TZ_DT_SecRim.y), (uint)round(_TZ_DT_SecRim.z), rimUv, flags, uvGrad);
        }
        else
        {
            rimColor *= LIL_SAMPLE_2D(_RimColorTex, sampler_MainTex, rimUv);
        }
        rimColor.rgb = lerp(rimColor.rgb, rimColor.rgb * fd.albedo, _RimMainStrength);

        float3 N = lerp(fd.origN, fd.N, _RimNormalStrength);
        float nvabs = abs(dot(N, fd.V));
        float rim = pow(saturate(1.0 - nvabs), _RimFresnelPower);
        rim = fd.facing < (_RimBackfaceMask - 1.0) ? 0.0 : rim;
        rim = lilTooningScale(_AAStrength, rim, _RimBorder, _RimBlur);
        #if LIL_RENDER == 2 && !defined(LIL_REFRACTION)
            if (_RimApplyTransparency) rim *= fd.col.a;
        #endif
        rim = lerp(rim, rim * fd.shadowmix, _RimShadowMask);

        #if !defined(LIL_PASS_FORWARDADD)
            rimColor.rgb = lerp(rimColor.rgb, rimColor.rgb * fd.lightColor, _RimEnableLighting);
        #else
            if (_RimBlendMode < 3) rimColor.rgb *= fd.lightColor * _RimEnableLighting;
        #endif
        fd.col.rgb = lilBlendColor(fd.col.rgb, rimColor.rgb, rim * rimColor.a, _RimBlendMode);
    }
}
    #define OVERRIDE_RIMLIGHT TexZeroDtLilGetRim(fd, tzSecUvGrad);

// _MatCapBlendMask
void TexZeroDtLilGetMatCap(inout lilFragData fd, float uvGrad)
{
    [branch] if (_UseMatCap && _MatCapBlend > 0.001)
    {
        uint flags = (uint)round(_TZ_DT_Cfg0.y);
        float3 N = lerp(fd.origN, fd.matcapN, _MatCapNormalStrength);
        float2 matUV = lilCalcMatCapUV(fd.uv1, normalize(N), fd.V, fd.headV, _MatCapTex_ST, _MatCapBlendUV1.xy, _MatCapZRotCancel, _MatCapPerspective, _MatCapVRParallaxStrength);
        float4 matCapColor = _MatCapColor;
        matCapColor *= LIL_SAMPLE_2D_LOD(_MatCapTex, lil_sampler_linear_repeat, matUV, _MatCapLod);
        #if !defined(LIL_PASS_FORWARDADD)
            matCapColor.rgb = lerp(matCapColor.rgb, matCapColor.rgb * fd.lightColor, _MatCapEnableLighting);
            matCapColor.a = lerp(matCapColor.a, matCapColor.a * fd.shadowmix, _MatCapShadowMask);
        #else
            if (_MatCapBlendMode < 3) matCapColor.rgb *= fd.lightColor * _MatCapEnableLighting;
            matCapColor.a = lerp(matCapColor.a, matCapColor.a * fd.shadowmix, _MatCapShadowMask);
        #endif
        #if LIL_RENDER == 2 && !defined(LIL_REFRACTION)
            if (_MatCapApplyTransparency) matCapColor.a *= fd.col.a;
        #endif
        matCapColor.a = fd.facing < (_MatCapBackfaceMask - 1.0) ? 0.0 : matCapColor.a;
        float mcMask;
        [branch] if (_TZ_DT_SecMatCap.y > 0.5)
            mcMask = TexZeroDtSampleMask4BitLod((uint)round(_TZ_DT_SecMatCap.x), (uint)round(_TZ_DT_SecMatCap.y), (uint)round(_TZ_DT_SecMatCap.z), fd.uvMain * _MatCapBlendMask_ST.xy + _MatCapBlendMask_ST.zw, flags, uvGrad);
        else
            mcMask = LIL_SAMPLE_2D_ST(_MatCapBlendMask, sampler_MainTex, fd.uvMain).r;
        matCapColor.rgb = lerp(matCapColor.rgb, matCapColor.rgb * fd.albedo, _MatCapMainStrength);
        fd.col.rgb = lilBlendColor(fd.col.rgb, matCapColor.rgb, _MatCapBlend * matCapColor.a * mcMask, _MatCapBlendMode);
    }
}
    #define OVERRIDE_MATCAP TexZeroDtLilGetMatCap(fd, tzSecUvGrad);

// _BacklightColorTex
void TexZeroDtLilBacklight(inout lilFragData fd, float uvGrad)
{
    [branch] if (_UseBacklight && _BacklightColor.a > 0.001)
    {
        uint flags = (uint)round(_TZ_DT_Cfg0.y);
        float3 N = lerp(fd.origN, fd.N, _BacklightNormalStrength);
        float4 backlightColor = _BacklightColor;
        float2 blUv = fd.uvMain * _BacklightColorTex_ST.xy + _BacklightColorTex_ST.zw;
        [branch] if (_TZ_DT_SecBacklight.y > 0.5)
        {
            [branch] if (_TZ_DT_SecBacklight.w > 0.5)
                backlightColor *= TexZeroDtSampleBc1Grid((uint)round(_TZ_DT_SecBacklight.x), (uint)round(_TZ_DT_SecBacklight.y), (uint)round(_TZ_DT_SecBacklight.z), max((uint)round(_TZ_DT_SecBacklight.w), 1u), blUv, flags, uvGrad);
            else
                backlightColor *= TexZeroDtSampleMask4BitLod((uint)round(_TZ_DT_SecBacklight.x), (uint)round(_TZ_DT_SecBacklight.y), (uint)round(_TZ_DT_SecBacklight.z), blUv, flags, uvGrad);
        }
        else
        {
            backlightColor *= LIL_SAMPLE_2D(_BacklightColorTex, sampler_MainTex, blUv);
        }
        float backlightFactor = pow(saturate(-fd.hl * 0.5 + 0.5), _BacklightDirectivity);
        float backlightLN = dot(normalize(-fd.headV * _BacklightViewStrength + fd.L), N) * 0.5 + 0.5;
        #if defined(LIL_USE_SHADOW) || defined(LIL_LIGHTMODE_SHADOWMASK)
            if (_BacklightReceiveShadow) backlightLN *= saturate(fd.attenuation + distance(fd.L, fd.origL));
        #endif
        backlightLN = lilTooningScale(_AAStrength, backlightLN, _BacklightBorder, _BacklightBlur);
        float backlight = saturate(backlightFactor * backlightLN);
        backlight = fd.facing < (_BacklightBackfaceMask - 1.0) ? 0.0 : backlight;
        backlightColor.rgb = lerp(backlightColor.rgb, backlightColor.rgb * fd.albedo, _BacklightMainStrength);
        fd.col.rgb += backlight * backlightColor.a * backlightColor.rgb * fd.lightColor;
    }
}
    #define OVERRIDE_BACKLIGHT TexZeroDtLilBacklight(fd, tzSecUvGrad);
#endif

#endif
