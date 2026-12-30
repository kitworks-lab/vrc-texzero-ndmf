#ifndef TEXZERO_DATATEX_COMMON_INCLUDED
#define TEXZERO_DATATEX_COMMON_INCLUDED

#include "Packages/com.kitworks.texzero/Shaders/Includes/TexZeroCrispCommon.hlsl"

// Phase 20: Clean macro-gated decoder & tier specialization (ZERO HLSL duplication across Full / AvqCore / YCoCgCore!)
//   - TEXZERO_DT_DECODER_AVQ   : compiles AdaptiveVqBc1 main decoder only (excludes YCoCgResidual)
//   - TEXZERO_DT_DECODER_YCOCG : compiles YCoCgResidual main decoder only (excludes AdaptiveVqBc1)
//   - neither defined          : compiles both decoders (Full backward-compatible TexZero/lilToonDataTex*)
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

// Phase 14: Linear Uncompressed RGBA32 DataTexture Decoder (SM 5.0, width = 256, 1 texel = 1 uint32 word).
// Zero static const icb arrays, zero per-material .shader generation, 100% bit-exact parity with Baked 60KB
// AND unlocks 128KB / 256KB budgets in the exact same 6 shared shaders!
Texture2D<float4> _TZ_DataTex;

// Bit-exact RGBA8_UNORM (linear: true) -> uint32 word reader using fast power-of-two shift/mask (width = 256).
uint TexZeroDtReadUint(uint wordIdx)
{
    float4 c = _TZ_DataTex.Load(int3((int)(wordIdx & 255u), (int)(wordIdx >> 8u), 0));
    uint4 b = (uint4)round(c * 255.0);
    return b.r | (b.g << 8u) | (b.b << 16u) | (b.a << 24u);
}

uint2 TexZeroDtReadBc1Block(uint baseWordOffset, uint blockIdx)
{
    uint wOff = baseWordOffset + (blockIdx << 1u);
    return uint2(TexZeroDtReadUint(wOff), TexZeroDtReadUint(wOff + 1u));
}

uint TexZeroDtReadBitStream(uint baseWordOffset, uint itemIdx, uint bitsPerItem, uint bitMask)
{
    uint bitPos = itemIdx * bitsPerItem;
    uint wIdx = baseWordOffset + (bitPos >> 5u);
    uint bOff = bitPos & 31u;
    uint val = TexZeroDtReadUint(wIdx) >> bOff;
    if (bOff + bitsPerItem > 32u)
    {
        val |= TexZeroDtReadUint(wIdx + 1u) << (32u - bOff);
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

struct TexZeroDtBc1Palette
{
    uint selWord;
    float3 p0;
    float3 p1;
    float3 p2;
    float4 p3;
};

TexZeroDtBc1Palette TexZeroDtUnpackBc1Palette(uint2 blk)
{
    TexZeroDtBc1Palette pal;
    pal.selWord = blk.y;
    uint c0 = blk.x & 0xFFFFu;
    uint c1 = blk.x >> 16u;
    pal.p0 = TexZeroDtUnpackRgb565(c0);
    pal.p1 = TexZeroDtUnpackRgb565(c1);
    if (c0 > c1)
    {
        pal.p2 = (2.0 * pal.p0 + pal.p1) * (1.0 / 3.0);
        pal.p3 = float4((pal.p0 + 2.0 * pal.p1) * (1.0 / 3.0), 1.0);
    }
    else
    {
        pal.p2 = 0.5 * (pal.p0 + pal.p1);
        pal.p3 = float4(0.0, 0.0, 0.0, 0.0);
    }
    return pal;
}

float4 TexZeroDtPickBc1Palette(TexZeroDtBc1Palette pal, uint lx, uint ly)
{
    uint sel = (pal.selWord >> ((ly * 4u + lx) * 2u)) & 3u;
    float4 res = pal.p3;
    if (sel == 0u) res = float4(pal.p0, 1.0);
    else if (sel == 1u) res = float4(pal.p1, 1.0);
    else if (sel == 2u) res = float4(pal.p2, 1.0);
    return res;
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
// Exact bit-compatible UltraFastQuad post-processing (matches TexZeroApplyUltraFastQuadPost in TexZeroBlockCommon.hlsl)
void TexZeroDtApplyUltraFastQuadPost(
    inout float3 colRgb,
    float3 c00, float3 c10, float3 c01, float3 c11,
    float tx, float ty, float fp,
    float2 texCoord,
    bool allowAm, uint effSrMode, bool allowMn,
    inout float2 outMicroGrad)
{
    float fpFadeAm = saturate((1.20 - fp) * 4.0);
    float effAm = allowAm ? (saturate(_TZ_AntiMosaicStrength) * fpFadeAm) : 0.0;
    float fpFadeSr = saturate((1.20 - fp) * 3.5);
    float effSr = (effSrMode > 0u) ? (saturate(_TZ_SuperResStrength) * fpFadeSr) : 0.0;
    float effMn = allowMn ? (saturate(_TZ_MicroNormalStrength) * fpFadeSr) : 0.0;

    [branch] if (fp <= 1.20 && (effAm > 0.02 || effSr > 0.01 || effMn > 0.01))
    {
        float l00 = TexZeroDtLuma(c00), l10 = TexZeroDtLuma(c10), l01 = TexZeroDtLuma(c01), l11 = TexZeroDtLuma(c11);
        float lMin = min(min(l00, l10), min(l01, l11));
        float lMax = max(max(l00, l10), max(l01, l11));
        float cRng = lMax - lMin;

        if (effAm > 0.02)
        {
            float proxX = TexZeroDtBlockEdgeProximity(texCoord.x);
            float proxY = TexZeroDtBlockEdgeProximity(texCoord.y);
            float maxProx = max(proxX, proxY);
            float edgeW = smoothstep(0.06, 0.24, cRng);
            float sx = tx * tx * (3.0 - 2.0 * tx);
            float sy = ty * ty * (3.0 - 2.0 * ty);
            float3 cHerm = lerp(lerp(c00, c10, sx), lerp(c01, c11, sx), sy);
            float3 cAvg = 0.25 * (c00 + c10 + c01 + c11);
            float3 cDeblk = lerp(colRgb, cAvg, saturate(effAm * maxProx * (1.0 - edgeW) * 0.42));
            colRgb = lerp(cDeblk, cHerm, edgeW * effAm * 0.35);
        }

        [branch] if (cRng >= 0.015)
        {
            float dYdu = 0.5 * ((l10 + l11) - (l00 + l01));
            float dYdv = 0.5 * ((l01 + l11) - (l00 + l10));

            if (effSr > 0.01 && (effSrMode == 1u || effSrMode == 2u))
            {
                float coring = smoothstep(0.022, 0.075, cRng);
                float3 rgbMin = min(min(c00, c10), min(c01, c11));
                float3 rgbMax = max(max(c00, c10), max(c01, c11));
                float3 cMean = 0.25 * (c00 + c10 + c01 + c11);

                if (effSrMode == 2u)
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
}
#endif

float TexZeroDtSampleMask4BitBilinear(uint baseWordOffset, uint width, uint height, float2 uv, uint flags)
{
    uv = TexZeroDtRemapSecondaryUv(uv, flags);
    float fx = uv.x * (float)width - 0.5;
    float fy = uv.y * (float)height - 0.5;
    int x0 = (int)floor(fx);
    int y0 = (int)floor(fy);
    float tx = fx - (float)x0;
    float ty = fy - (float)y0;
    uint wx0 = (uint)clamp(x0, 0, (int)width - 1);
    uint wx1 = (uint)clamp(x0 + 1, 0, (int)width - 1);
    uint wy0 = (uint)clamp(y0, 0, (int)height - 1);
    uint wy1 = (uint)clamp(y0 + 1, 0, (int)height - 1);

    // Phase 17: Word-cached 4-bit mask bilinear (8 horizontal texels per uint32 -> cuts .Load() from 4 to ~2.1!)
    uint i00 = wy0 * width + wx0;
    uint i10 = wy0 * width + wx1;
    uint w00Idx = baseWordOffset + (i00 >> 3u);
    uint w10Idx = baseWordOffset + (i10 >> 3u);
    uint w00 = TexZeroDtReadUint(w00Idx);
    uint w10 = (w10Idx == w00Idx) ? w00 : TexZeroDtReadUint(w10Idx);
    float m00 = (float)((w00 >> ((i00 & 7u) * 4u)) & 0xFu) * (1.0 / 15.0);
    float m10 = (float)((w10 >> ((i10 & 7u) * 4u)) & 0xFu) * (1.0 / 15.0);
    float row0 = lerp(m00, m10, tx);
    if (wy0 == wy1) return row0;

    uint i01 = wy1 * width + wx0;
    uint i11 = wy1 * width + wx1;
    uint w01Idx = baseWordOffset + (i01 >> 3u);
    uint w11Idx = baseWordOffset + (i11 >> 3u);
    uint w01 = (w01Idx == w00Idx) ? w00 : ((w01Idx == w10Idx) ? w10 : TexZeroDtReadUint(w01Idx));
    uint w11 = (w11Idx == w01Idx) ? w01 : ((w11Idx == w10Idx) ? w10 : TexZeroDtReadUint(w11Idx));
    float m01 = (float)((w01 >> ((i01 & 7u) * 4u)) & 0xFu) * (1.0 / 15.0);
    float m11 = (float)((w11 >> ((i11 & 7u) * 4u)) & 0xFu) * (1.0 / 15.0);
    return lerp(row0, lerp(m01, m11, tx), ty);
}

float TexZeroDtSampleMainAlphaBilinear(float2 ruv)
{
    uint baseWordOffset = (uint)round(_TZ_DT_MainAlpha.x);
    uint width = max((uint)round(_TZ_DT_MainAlpha.y), 1u);
    uint height = max((uint)round(_TZ_DT_MainAlpha.z), 1u);
    ruv = saturate(ruv);
    float fx = ruv.x * (float)width - 0.5;
    float fy = ruv.y * (float)height - 0.5;
    int x0 = (int)floor(fx);
    int y0 = (int)floor(fy);
    float tx = fx - (float)x0;
    float ty = fy - (float)y0;
    uint wx0 = (uint)clamp(x0, 0, (int)width - 1);
    uint wx1 = (uint)clamp(x0 + 1, 0, (int)width - 1);
    uint wy0 = (uint)clamp(y0, 0, (int)height - 1);
    uint wy1 = (uint)clamp(y0 + 1, 0, (int)height - 1);

    // Phase 17: Word-cached 4-bit smooth alpha bilinear (cuts .Load() from 4 to ~2.1!)
    uint i00 = wy0 * width + wx0;
    uint i10 = wy0 * width + wx1;
    uint w00Idx = baseWordOffset + (i00 >> 3u);
    uint w10Idx = baseWordOffset + (i10 >> 3u);
    uint w00 = TexZeroDtReadUint(w00Idx);
    uint w10 = (w10Idx == w00Idx) ? w00 : TexZeroDtReadUint(w10Idx);
    float m00 = (float)((w00 >> ((i00 & 7u) * 4u)) & 0xFu) * (1.0 / 15.0);
    float m10 = (float)((w10 >> ((i10 & 7u) * 4u)) & 0xFu) * (1.0 / 15.0);
    float row0 = lerp(m00, m10, tx);
    if (wy0 == wy1) return row0;

    uint i01 = wy1 * width + wx0;
    uint i11 = wy1 * width + wx1;
    uint w01Idx = baseWordOffset + (i01 >> 3u);
    uint w11Idx = baseWordOffset + (i11 >> 3u);
    uint w01 = (w01Idx == w00Idx) ? w00 : ((w01Idx == w10Idx) ? w10 : TexZeroDtReadUint(w01Idx));
    uint w11 = (w11Idx == w01Idx) ? w01 : ((w11Idx == w10Idx) ? w10 : TexZeroDtReadUint(w11Idx));
    float m01 = (float)((w01 >> ((i01 & 7u) * 4u)) & 0xFu) * (1.0 / 15.0);
    float m11 = (float)((w11 >> ((i11 & 7u) * 4u)) & 0xFu) * (1.0 / 15.0);
    return lerp(row0, lerp(m01, m11, tx), ty);
}

float4 TexZeroDtSampleBc1Grid(uint baseWordOffset, uint width, uint height, uint blocksX, float2 uv, uint flags)
{
    uv = TexZeroDtRemapSecondaryUv(uv, flags);
    float fx = uv.x * (float)width - 0.5;
    float fy = uv.y * (float)height - 0.5;
    int x0 = (int)floor(fx);
    int y0 = (int)floor(fy);
    float tx = fx - (float)x0;
    float ty = fy - (float)y0;
    uint wx0 = (uint)clamp(x0, 0, (int)width - 1);
    uint wx1 = (uint)clamp(x0 + 1, 0, (int)width - 1);
    uint wy0 = (uint)clamp(y0, 0, (int)height - 1);
    uint wy1 = (uint)clamp(y0 + 1, 0, (int)height - 1);

    float4 c00, c10, c01, c11;
    if ((wx0 >> 2u) == (wx1 >> 2u) && (wy0 >> 2u) == (wy1 >> 2u))
    {
        // Phase 17: Same-4x4-block fast path (56.25% of fragments -> 1 block load, 0 loop!)
        uint bIdx = (wy0 >> 2u) * blocksX + (wx0 >> 2u);
        TexZeroDtBc1Palette pal = TexZeroDtUnpackBc1Palette(TexZeroDtReadBc1Block(baseWordOffset, bIdx));
        uint lx0 = wx0 & 3u, lx1 = wx1 & 3u, ly0 = wy0 & 3u, ly1 = wy1 & 3u;
        c00 = TexZeroDtPickBc1Palette(pal, lx0, ly0);
        c10 = TexZeroDtPickBc1Palette(pal, lx1, ly0);
        c01 = TexZeroDtPickBc1Palette(pal, lx0, ly1);
        c11 = TexZeroDtPickBc1Palette(pal, lx1, ly1);
    }
    else
    {
        bool colFirst = ((wy0 >> 2u) == (wy1 >> 2u));
        float4 s0 = float4(0.0, 0.0, 0.0, 1.0);
        float4 s1 = float4(0.0, 0.0, 0.0, 1.0);
        float4 s2 = float4(0.0, 0.0, 0.0, 1.0);
        float4 s3 = float4(0.0, 0.0, 0.0, 1.0);
        uint cKey = 0xFFFFFFFFu;
        TexZeroDtBc1Palette cPal = (TexZeroDtBc1Palette)0;

        [loop] for (uint i = 0u; i < 4u; i++)
        {
            uint wx = (i == 0u) ? wx0 : ((i == 1u) ? (colFirst ? wx0 : wx1) : ((i == 2u) ? wx1 : (colFirst ? wx1 : wx0)));
            uint wy = (i == 0u) ? wy0 : ((i == 1u) ? (colFirst ? wy1 : wy0) : ((i == 2u) ? wy1 : (colFirst ? wy0 : wy1)));
            uint bIdx = (wy >> 2u) * blocksX + (wx >> 2u);
            if (bIdx != cKey)
            {
                cKey = bIdx;
                cPal = TexZeroDtUnpackBc1Palette(TexZeroDtReadBc1Block(baseWordOffset, bIdx));
            }
            float4 c = TexZeroDtPickBc1Palette(cPal, wx & 3u, wy & 3u);
            if (i == 0u) s0 = c;
            else if (i == 1u) s1 = c;
            else if (i == 2u) s2 = c;
            else s3 = c;
        }
        c00 = s0;
        c10 = colFirst ? s3 : s1;
        c01 = colFirst ? s1 : s3;
        c11 = s2;
    }

    float4 col = saturate(lerp(lerp(c00, c10, tx), lerp(c01, c11, tx), ty));
    #if !defined(UNITY_COLORSPACE_GAMMA)
        col.rgb = lilSRGBToLinear(col.rgb);
    #endif
    return col;
}

//--------------------------------------------------------------------------------------------------
// 1. Main Decoder: YCoCgResidual (1024px / Native 2048px L3, mainKind == 1)
//--------------------------------------------------------------------------------------------------
#if TEXZERO_DT_ENABLE_YCOCG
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

    uint bOff0 = (wy0 * baseW + wx0) * 3u;
    uint wBase0 = baseWordOff + (bOff0 >> 2u);
    uint rem0 = bOff0 & 3u;
    bool sameX = (wx0 == wx1);

    // Phase 17: Unrolled branch-minimal Row 0 & Row 1 loads (zero loop overhead, minimal exact .Load() count!)
    uint r0w0 = TexZeroDtReadUint(wBase0);
    uint r0w1 = (sameX && rem0 <= 1u) ? 0u : TexZeroDtReadUint(wBase0 + 1u);
    uint r0w2 = (!sameX && rem0 == 3u) ? TexZeroDtReadUint(wBase0 + 2u) : 0u;

    uint sh0 = rem0 * 8u;
    uint p00 = (rem0 <= 1u) ? (r0w0 >> sh0) : ((r0w0 >> sh0) | (r0w1 << (32u - sh0)));
    uint p10 = p00;
    if (!sameX)
    {
        if (rem0 == 0u) p10 = (r0w0 >> 24u) | (r0w1 << 8u);
        else if (rem0 <= 2u) p10 = r0w1 >> ((rem0 - 1u) * 8u);
        else p10 = (r0w1 >> 16u) | (r0w2 << 16u);
    }
    float3 c00 = TexZeroDtUnpackRgb888Low24(p00);
    float3 c10 = TexZeroDtUnpackRgb888Low24(p10);
    float3 row0 = lerp(c00, c10, tx);
    if (wy0 == wy1) return row0;

    uint bOff1 = (wy1 * baseW + wx0) * 3u;
    uint wBase1 = baseWordOff + (bOff1 >> 2u);
    uint rem1 = bOff1 & 3u;
    uint r1w0 = TexZeroDtReadUint(wBase1);
    uint r1w1 = (sameX && rem1 <= 1u) ? 0u : TexZeroDtReadUint(wBase1 + 1u);
    uint r1w2 = (!sameX && rem1 == 3u) ? TexZeroDtReadUint(wBase1 + 2u) : 0u;

    uint sh1 = rem1 * 8u;
    uint p01 = (rem1 <= 1u) ? (r1w0 >> sh1) : ((r1w0 >> sh1) | (r1w1 << (32u - sh1)));
    uint p11 = p01;
    if (!sameX)
    {
        if (rem1 == 0u) p11 = (r1w0 >> 24u) | (r1w1 << 8u);
        else if (rem1 <= 2u) p11 = r1w1 >> ((rem1 - 1u) * 8u);
        else p11 = (r1w1 >> 16u) | (r1w2 << 16u);
    }
    float3 c01 = TexZeroDtUnpackRgb888Low24(p01);
    float3 c11 = TexZeroDtUnpackRgb888Low24(p11);
    return lerp(row0, lerp(c01, c11, tx), ty);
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

TexZeroDtResBlock TexZeroDtLoadResBlock(uint bIdx, TexZeroDtResParams p)
{
    TexZeroDtResBlock rb;
    uint code = TexZeroDtReadBitStream(p.blkOff, bIdx, p.bpb, p.codeMask);
    uint shapeIdx = min(code & p.shapeMask, p.shapeMax);
    rb.sym = (code >> p.shapeBits) & 7u;
    uint signBit = (code >> (p.shapeBits + 3u)) & 1u;
    uint gainIdx = min((code >> (p.shapeBits + 4u)) & p.gainMask, p.gainMax);

    uint swOff = p.shapeOff + (shapeIdx << 1u);
    rb.shapeWords = uint2(TexZeroDtReadUint(swOff), TexZeroDtReadUint(swOff + 1u));
    uint gw = TexZeroDtReadUint(p.gainOff + gainIdx);
    float3 g = float3(
        ((float)(gw & 0x3FFu) - 511.0) * (1.0 / 511.0),
        ((float)((gw >> 10u) & 0x3FFu) - 511.0) * (1.0 / 511.0),
        ((float)((gw >> 20u) & 0x3FFu) - 511.0) * (1.0 / 511.0));
    rb.gain = (signBit != 0u) ? (-g) : g;
    return rb;
}

float3 TexZeroDtPickResTexel(TexZeroDtResBlock rb, uint lx, uint ly)
{
    uint2 c = TexZeroDtApplyD4(lx, ly, rb.sym);
    uint sk = c.y * 4u + c.x;
    uint sw = (sk < 8u) ? rb.shapeWords.x : rb.shapeWords.y;
    uint qNib = (sw >> ((sk & 7u) * 4u)) & 0xFu;
    float sVal = ((float)qNib - 7.0) * (1.0 / 7.0);
    return rb.gain * sVal;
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
        // Normalize 16-bit header into 32-bit canonical format: bits[31:30]=lvl, bits[29:0]=baseBlk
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
        uint tileRes = 8u << lvl;       // L1=16, L2=32, L3=64 (2048px!)
        uint blocksPerSide = 2u << lvl; // L1=4,  L2=8,  L3=16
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

//--------------------------------------------------------------------------------------------------
// 2. Main Decoder: AdaptiveVqBc1_1024 (mainKind == 2)
//--------------------------------------------------------------------------------------------------
#endif // TEXZERO_DT_ENABLE_YCOCG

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

void TexZeroDtLoadAvqBlock(uint bIdx, TexZeroDtAvqParams p, out TexZeroDtBc1Palette pal, out uint sym)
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
    pal = TexZeroDtUnpackBc1Palette(TexZeroDtReadBc1Block(p.dictOff, dictIdx));
}

float4 TexZeroDtPickAvqTexel(TexZeroDtBc1Palette pal, uint sym, uint lx, uint ly, bool useD4)
{
    uint2 c = useD4 ? TexZeroDtApplyD4(lx, ly, sym) : uint2(lx, ly);
    return TexZeroDtPickBc1Palette(pal, c.x, c.y);
}

float4 TexZeroDtFetchAvqUvCached(
    float2 ruv, TexZeroDtAvqParams p,
    inout uint cacheTileIdx, inout uint cacheTileHdr,
    inout uint cacheKey, inout TexZeroDtBc1Palette cachePal, inout uint cacheSym)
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
        uint tileRes = 8u << lvl;       // L1=16, L2=32, L3=64 (2048px!)
        uint blocksPerSide = 2u << lvl; // L1=4,  L2=8,  L3=16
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
// 3. Unified Main Evaluator (Pass-Specialized for Ultra-Fast FXC Compile & Bit-Exact Parity!)
//   - LIL_PASS_SHADOWCASTER: Ultra-lightweight alpha-only / punchthrough path (ZERO RGB loops / Crisp!)
//   - LIL_PASS_FORWARD && !LIL_OUTLINE: Full YCoCg/AVQ + UltraFastQuad + Crisp v2 + RCAS + MN + PD
//   - LIL_OUTLINE / LIL_PASS_FORWARDADD: Lightweight 4-tap bilinear / point path (ZERO Crisp/PD/RCAS!)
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
        uint cTileIdx = 0xFFFFFFFFu, cTileHdr = 0u, cKey = 0xFFFFFFFFu, cSym = 0u;
        TexZeroDtBc1Palette cPal = (TexZeroDtBc1Palette)0;
        aOut = TexZeroDtFetchAvqUvCached(ruv, p, cTileIdx, cTileHdr, cKey, cPal, cSym).a;
    }
    #endif
    return float4(1.0, 1.0, 1.0, aOut);
}
#else
float4 TexZeroDtEvaluateMainEx(float2 uv, float2 duvdx, float2 duvdy, out float2 outMicroGrad)
{
    outMicroGrad = float2(0.0, 0.0);
    uint mainKind = (uint)round(_TZ_DT_Cfg0.x);
    uint flags = (uint)round(_TZ_DT_Cfg0.y);
    uint reqFilter = (uint)round(_TZ_DT_Cfg0.z);

    float2 ruv = TexZeroDtRemapMainUv(uv, flags);
    TexZeroDtRemapDerivatives(duvdx, duvdy, flags);

    #if defined(LIL_PASS_FORWARDADD)
        uint effFilter = ((flags & 128u) != 0u) ? min(reqFilter, 1u) : reqFilter;
    #else
        uint effFilter = reqFilter;
    #endif

    #if defined(LIL_PASS_FORWARD) && !defined(LIL_OUTLINE)
        bool allowAm = ((flags & 64u) != 0u) && (effFilter >= 1u);
        uint effSrMode = (uint)round(_TZ_SuperResMode);
        bool allowMn = (_TZ_MicroNormalStrength > 0.001);
        bool allowCrisp = (_TZ_CrispEdgeStrength > 0.001);
        bool allowPd = (_TZ_ProcDetailMode >= 1.5 && _TZ_ProcDetailStrength > 0.001);
    #endif

    float4 col = float4(1.0, 1.0, 1.0, 1.0);

    #if TEXZERO_DT_ENABLE_YCOCG
    #if TEXZERO_DT_ENABLE_AVQ
    [branch] if (mainKind == 1u)
    #endif
    {
        // --- YCoCgResidual (1024px / Native 2048px L3) ---
        TexZeroDtResParams p = TexZeroDtLoadResParams(flags);
        float3 baseRgb = TexZeroDtSampleBaseRgb888Bilinear(ruv, p.baseOff, p.baseW, p.baseH);
        float3 rgb = baseRgb;

        if (effFilter == 0u)
        {
            uint cTileIdx = 0xFFFFFFFFu, cTileHdr = 0u, cKey = 0xFFFFFFFFu;
            TexZeroDtResBlock cBlk = (TexZeroDtResBlock)0;
            rgb = saturate(baseRgb + TexZeroDtFetchResidualUvCached(ruv, p, cTileIdx, cTileHdr, cKey, cBlk));
        }
        else
        {
            uint txC = (uint)clamp((int)floor(ruv.x * 32.0), 0, 31);
            uint tyC = (uint)clamp((int)floor(ruv.y * 32.0), 0, 31);
            uint hdrC = TexZeroDtReadResTileHeaderPacked(p.hdrOff, txC, tyC, p.hdr32);
            uint lvlC = hdrC >> 30u;
            float localU = saturate(ruv.x * 32.0 - (float)txC);
            float localV = saturate(ruv.y * 32.0 - (float)tyC);

            if (lvlC == 0u && localU > 0.04 && localU < 0.96 && localV > 0.04 && localV < 0.96)
            {
                rgb = baseRgb;
            }
            else
            {
                float effRes = (float)(256u << max(lvlC, 1u)); // L0/L1=512, L2=1024, L3=2048
                float invRes = 1.0 / effRes;
                float2 texRes = float2(effRes, effRes);

                float fp = 0.0;
                float2 o0 = 0.0, o1 = 0.0, o2 = 0.0, o3 = 0.0;
                bool isRgss = false;
                if (effFilter == 2u)
                {
                    TexZeroDtComputeRgssOffsets(duvdx, duvdy, texRes, fp, o0, o1, o2, o3);
                    isRgss = (fp > 0.90);
                }
                else if (effFilter == 3u)
                {
                    TexZeroDtComputeRgssOffsets(duvdx, duvdy, texRes, fp, o0, o1, o2, o3);
                    isRgss = (fp > 1.25);
                }
                #if defined(LIL_PASS_FORWARD) && !defined(LIL_OUTLINE)
                else if (allowCrisp)
                {
                    fp = max(length(duvdx * texRes), length(duvdy * texRes));
                }
                #endif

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
                uint tileResC = (lvlC == 3u) ? 64u : ((lvlC == 2u) ? 32u : 16u);
                uint blocksPerSideC = (lvlC == 3u) ? 16u : ((lvlC == 2u) ? 8u : 4u);
                uint tileOriginX = txC * tileResC;
                uint tileOriginY = tyC * tileResC;
                bool sameBlockFast = (!isRgss && lvlC != 0u &&
                    (wx0 >> 2u) == (wx1 >> 2u) && (wy0 >> 2u) == (wy1 >> 2u) &&
                    wx0 >= tileOriginX && wx0 < (tileOriginX + tileResC) &&
                    wy0 >= tileOriginY && wy0 < (tileOriginY + tileResC));

                float3 r00, r10, r01, r11;
                if (sameBlockFast)
                {
                    // Phase 17: Same-4x4-block fast path (56.25% of fragments -> 1 block load, 0 header loads, 0 loop!)
                    uint px0 = wx0 - tileOriginX;
                    uint py0 = wy0 - tileOriginY;
                    uint bIdx = (hdrC & 0x3FFFFFFFu) + (py0 >> 2u) * blocksPerSideC + (px0 >> 2u);
                    TexZeroDtResBlock blk = TexZeroDtLoadResBlock(bIdx, p);
                    uint lx0 = px0 & 3u, lx1 = (wx1 - tileOriginX) & 3u, ly0 = py0 & 3u, ly1 = (wy1 - tileOriginY) & 3u;
                    r00 = TexZeroDtPickResTexel(blk, lx0, ly0);
                    r10 = TexZeroDtPickResTexel(blk, lx1, ly0);
                    r01 = TexZeroDtPickResTexel(blk, lx0, ly1);
                    r11 = TexZeroDtPickResTexel(blk, lx1, ly1);
                }
                else
                {
                    bool colFirst = ((wy0 >> 2u) == (wy1 >> 2u));

                    float2 u00 = float2(((float)wx0 + 0.5) * invRes, ((float)wy0 + 0.5) * invRes);
                    float2 u10 = float2(((float)wx1 + 0.5) * invRes, ((float)wy0 + 0.5) * invRes);
                    float2 u01 = float2(((float)wx0 + 0.5) * invRes, ((float)wy1 + 0.5) * invRes);
                    float2 u11 = float2(((float)wx1 + 0.5) * invRes, ((float)wy1 + 0.5) * invRes);

                    float2 q0 = isRgss ? (ruv + o0) : u00;
                    float2 q1 = isRgss ? (ruv + o1) : (colFirst ? u01 : u10);
                    float2 q2 = isRgss ? (ruv + o2) : u11;
                    float2 q3 = isRgss ? (ruv + o3) : (colFirst ? u10 : u01);

                    float3 s0 = 0.0, s1 = 0.0, s2 = 0.0, s3 = 0.0;
                    uint cTileIdx = tyC * 32u + txC;
                    uint cTileHdr = hdrC;
                    uint cKey = 0xFFFFFFFFu;
                    TexZeroDtResBlock cBlk = (TexZeroDtResBlock)0;

                    [loop] for (uint i = 0u; i < 4u; i++)
                    {
                        float2 sUv = (i == 0u) ? q0 : ((i == 1u) ? q1 : ((i == 2u) ? q2 : q3));
                        float3 sr = TexZeroDtFetchResidualUvCached(sUv, p, cTileIdx, cTileHdr, cKey, cBlk);
                        if (i == 0u) s0 = sr;
                        else if (i == 1u) s1 = sr;
                        else if (i == 2u) s2 = sr;
                        else s3 = sr;
                    }

                    r00 = s0;
                    r10 = isRgss ? s1 : (colFirst ? s3 : s1);
                    r01 = isRgss ? s2 : (colFirst ? s1 : s3);
                    r11 = isRgss ? s3 : s2;
                }

                if (isRgss)
                {
                    rgb = saturate(baseRgb + 0.25 * (r00 + r10 + r01 + r11));
                }
                else
                {
                    float3 c00 = saturate(baseRgb + r00);
                    float3 c10 = saturate(baseRgb + r10);
                    float3 c01 = saturate(baseRgb + r01);
                    float3 c11 = saturate(baseRgb + r11);
                    rgb = lerp(lerp(c00, c10, tx), lerp(c01, c11, tx), ty);

                    #if defined(LIL_PASS_FORWARD) && !defined(LIL_OUTLINE)
                        TexZeroDtApplyUltraFastQuadPost(
                            rgb, c00, c10, c01, c11,
                            tx, ty, fp, ruv * effRes,
                            allowAm, effSrMode, allowMn, outMicroGrad);
                        [branch] if (allowCrisp)
                        {
                            rgb = TexZeroApplyCrispColorBoundaryV2(rgb, c00, c10, c01, c11, tx, ty, fp, _TZ_CrispEdgeStrength, _TZ_CrispEdgeThreshold);
                        }
                    #endif
                }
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
        // --- AdaptiveVqBc1_1024 ---
        TexZeroDtAvqParams p = TexZeroDtLoadAvqParams(flags);
        if (effFilter == 0u)
        {
            uint cTileIdx = 0xFFFFFFFFu, cTileHdr = 0u, cKey = 0xFFFFFFFFu, cSym = 0u;
            TexZeroDtBc1Palette cPal = (TexZeroDtBc1Palette)0;
            col = TexZeroDtFetchAvqUvCached(ruv, p, cTileIdx, cTileHdr, cKey, cPal, cSym);
        }
        else
        {
            uint txC = (uint)clamp((int)floor(ruv.x * 32.0), 0, 31);
            uint tyC = (uint)clamp((int)floor(ruv.y * 32.0), 0, 31);
            uint hdrC = TexZeroDtReadUint(p.hdrOff + tyC * 32u + txC);
            uint lvlC = hdrC >> 30u;
            float localU = saturate(ruv.x * 32.0 - (float)txC);
            float localV = saturate(ruv.y * 32.0 - (float)tyC);

            if (lvlC == 0u && localU > 0.04 && localU < 0.96 && localV > 0.04 && localV < 0.96)
            {
                col = TexZeroDtUnpackSolidRgb888A6(hdrC);
            }
            else
            {
                float effRes = (float)(256u << max(lvlC, 1u)); // L0/L1=512, L2=1024, L3=2048
                float invRes = 1.0 / effRes;
                float2 texRes = float2(effRes, effRes);

                float fp = 0.0;
                float2 o0 = 0.0, o1 = 0.0, o2 = 0.0, o3 = 0.0;
                bool isRgss = false;
                if (effFilter == 2u)
                {
                    TexZeroDtComputeRgssOffsets(duvdx, duvdy, texRes, fp, o0, o1, o2, o3);
                    isRgss = (fp > 0.90);
                }
                else if (effFilter == 3u)
                {
                    TexZeroDtComputeRgssOffsets(duvdx, duvdy, texRes, fp, o0, o1, o2, o3);
                    isRgss = (fp > 1.25);
                }
                #if defined(LIL_PASS_FORWARD) && !defined(LIL_OUTLINE)
                else if (allowCrisp)
                {
                    fp = max(length(duvdx * texRes), length(duvdy * texRes));
                }
                #endif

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
                uint tileResC = (lvlC == 3u) ? 64u : ((lvlC == 2u) ? 32u : 16u);
                uint blocksPerSideC = (lvlC == 3u) ? 16u : ((lvlC == 2u) ? 8u : 4u);
                uint tileOriginX = txC * tileResC;
                uint tileOriginY = tyC * tileResC;
                bool sameBlockFast = (!isRgss && lvlC != 0u &&
                    (wx0 >> 2u) == (wx1 >> 2u) && (wy0 >> 2u) == (wy1 >> 2u) &&
                    wx0 >= tileOriginX && wx0 < (tileOriginX + tileResC) &&
                    wy0 >= tileOriginY && wy0 < (tileOriginY + tileResC));

                float4 c00, c10, c01, c11;
                if (sameBlockFast)
                {
                    // Phase 17: Same-4x4-block fast path (56.25% of fragments -> 1 block load, 0 header loads, 0 loop!)
                    uint px0 = wx0 - tileOriginX;
                    uint py0 = wy0 - tileOriginY;
                    uint bIdx = (hdrC & 0x3FFFFFFFu) + (py0 >> 2u) * blocksPerSideC + (px0 >> 2u);
                    TexZeroDtBc1Palette pal;
                    uint sym;
                    TexZeroDtLoadAvqBlock(bIdx, p, pal, sym);
                    uint lx0 = px0 & 3u, lx1 = (wx1 - tileOriginX) & 3u, ly0 = py0 & 3u, ly1 = (wy1 - tileOriginY) & 3u;
                    c00 = TexZeroDtPickAvqTexel(pal, sym, lx0, ly0, p.useD4);
                    c10 = TexZeroDtPickAvqTexel(pal, sym, lx1, ly0, p.useD4);
                    c01 = TexZeroDtPickAvqTexel(pal, sym, lx0, ly1, p.useD4);
                    c11 = TexZeroDtPickAvqTexel(pal, sym, lx1, ly1, p.useD4);
                }
                else
                {
                    bool colFirst = ((wy0 >> 2u) == (wy1 >> 2u));

                    float2 u00 = float2(((float)wx0 + 0.5) * invRes, ((float)wy0 + 0.5) * invRes);
                    float2 u10 = float2(((float)wx1 + 0.5) * invRes, ((float)wy0 + 0.5) * invRes);
                    float2 u01 = float2(((float)wx0 + 0.5) * invRes, ((float)wy1 + 0.5) * invRes);
                    float2 u11 = float2(((float)wx1 + 0.5) * invRes, ((float)wy1 + 0.5) * invRes);

                    float2 q0 = isRgss ? (ruv + o0) : u00;
                    float2 q1 = isRgss ? (ruv + o1) : (colFirst ? u01 : u10);
                    float2 q2 = isRgss ? (ruv + o2) : u11;
                    float2 q3 = isRgss ? (ruv + o3) : (colFirst ? u10 : u01);

                    float4 s0 = float4(0.0, 0.0, 0.0, 1.0);
                    float4 s1 = float4(0.0, 0.0, 0.0, 1.0);
                    float4 s2 = float4(0.0, 0.0, 0.0, 1.0);
                    float4 s3 = float4(0.0, 0.0, 0.0, 1.0);
                    uint cTileIdx = tyC * 32u + txC;
                    uint cTileHdr = hdrC;
                    uint cKey = 0xFFFFFFFFu;
                    TexZeroDtBc1Palette cPal = (TexZeroDtBc1Palette)0;
                    uint cSym = 0u;

                    [loop] for (uint i = 0u; i < 4u; i++)
                    {
                        float2 sUv = (i == 0u) ? q0 : ((i == 1u) ? q1 : ((i == 2u) ? q2 : q3));
                        float4 sc = TexZeroDtFetchAvqUvCached(sUv, p, cTileIdx, cTileHdr, cKey, cPal, cSym);
                        if (i == 0u) s0 = sc;
                        else if (i == 1u) s1 = sc;
                        else if (i == 2u) s2 = sc;
                        else s3 = sc;
                    }

                    c00 = s0;
                    c10 = isRgss ? s1 : (colFirst ? s3 : s1);
                    c01 = isRgss ? s2 : (colFirst ? s1 : s3);
                    c11 = isRgss ? s3 : s2;
                }

                if (isRgss)
                {
                    col = 0.25 * (c00 + c10 + c01 + c11);
                }
                else
                {
                    col = lerp(lerp(c00, c10, tx), lerp(c01, c11, tx), ty);

                    #if defined(LIL_PASS_FORWARD) && !defined(LIL_OUTLINE)
                        TexZeroDtApplyUltraFastQuadPost(
                            col.rgb, c00.rgb, c10.rgb, c01.rgb, c11.rgb,
                            tx, ty, fp, ruv * effRes,
                            allowAm, effSrMode, allowMn, outMicroGrad);
                        [branch] if (allowCrisp)
                        {
                            col.rgb = TexZeroApplyCrispColorBoundaryV2(col.rgb, c00.rgb, c10.rgb, c01.rgb, c11.rgb, tx, ty, fp, _TZ_CrispEdgeStrength, _TZ_CrispEdgeThreshold);
                        }
                    #endif
                }
            }
        }
    }
    #endif // TEXZERO_DT_ENABLE_AVQ

    #if defined(LIL_PASS_FORWARD) && !defined(LIL_OUTLINE)
    [branch] if (allowPd)
    {
        TexZeroApplyProceduralDetailRuntime(
            ruv, duvdx, duvdy,
            (uint)round(_TZ_ProcDetailMode), _TZ_ProcDetailStrength, _TZ_MicroDetailParams,
            col.rgb, outMicroGrad);
    }
    #endif

    col = saturate(col);
    #if !defined(UNITY_COLORSPACE_GAMMA)
        col.rgb = lilSRGBToLinear(col.rgb);
    #endif
    if ((flags & 32u) != 0u)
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
// 4. Secondary Baked Decoders (Runtime-Dispatched, Shared Across All Materials!)
//--------------------------------------------------------------------------------------------------
#if defined(LIL_PASS_FORWARD) || defined(LIL_PASS_FORWARDADD)
struct TexZeroDtBc5Block
{
    float x0, dx, y0, dy;
    uint selX, selY;
};

TexZeroDtBc5Block TexZeroDtLoadBc5Block(uint bIdx, uint blkWordOff, bool isVq, uint idxWordOff, uint dictMax, uint bpi, uint idxMask)
{
    uint blkRef = bIdx;
    if (isVq)
    {
        blkRef = min(TexZeroDtReadBitStream(idxWordOff, bIdx, bpi, idxMask), dictMax);
    }
    uint baseW = blkWordOff + blkRef * 3u;
    uint w0 = TexZeroDtReadUint(baseW);
    uint w1 = TexZeroDtReadUint(baseW + 1u);
    uint w2 = TexZeroDtReadUint(baseW + 2u);
    TexZeroDtBc5Block blk;
    blk.x0 = (float)(w0 & 0xFFu) * (1.0 / 255.0);
    blk.dx = (float)((w0 >> 8u) & 0xFFu) * (1.0 / 255.0) - blk.x0;
    blk.y0 = (float)((w0 >> 16u) & 0xFFu) * (1.0 / 255.0);
    blk.dy = (float)((w0 >> 24u) & 0xFFu) * (1.0 / 255.0) - blk.y0;
    blk.selX = w1;
    blk.selY = w2;
    return blk;
}

float2 TexZeroDtPickBc5Normal(TexZeroDtBc5Block blk, uint lx, uint ly)
{
    uint sh = (ly * 4u + lx) * 2u;
    float sx = (float)((blk.selX >> sh) & 3u) * (1.0 / 3.0);
    float sy = (float)((blk.selY >> sh) & 3u) * (1.0 / 3.0);
    return float2((blk.x0 + blk.dx * sx) * 2.0 - 1.0, (blk.y0 + blk.dy * sy) * 2.0 - 1.0);
}

float3 TexZeroDtSampleBakedNormal(float2 uv, float bumpScale, uint flags)
{
    uint mode = (uint)round(_TZ_DT_SecBump0.w);
    uint blkOff = (uint)round(_TZ_DT_SecBump0.x);
    uint w = max((uint)round(_TZ_DT_SecBump0.y), 1u);
    uint h = max((uint)round(_TZ_DT_SecBump0.z), 1u);
    uv = TexZeroDtRemapSecondaryUv(uv, flags);

    float fx = uv.x * (float)w - 0.5;
    float fy = uv.y * (float)h - 0.5;
    int x0 = (int)floor(fx);
    int y0 = (int)floor(fy);
    float tx = fx - (float)x0;
    float ty = fy - (float)y0;
    uint wx0 = (uint)clamp(x0, 0, (int)w - 1);
    uint wx1 = (uint)clamp(x0 + 1, 0, (int)w - 1);
    uint wy0 = (uint)clamp(y0, 0, (int)h - 1);
    uint wy1 = (uint)clamp(y0 + 1, 0, (int)h - 1);

    float2 xy = float2(0.0, 0.0);
    if (mode == 1u || mode == 2u)
    {
        bool isVq = (mode == 2u);
        uint idxOff = (uint)round(_TZ_DT_SecBump1.x);
        uint dictMax = max((uint)round(_TZ_DT_SecBump1.y), 1u) - 1u;
        uint bpi = max((uint)round(_TZ_DT_SecBump1.z), 1u);
        uint idxMask = (1u << bpi) - 1u;
        uint blocksX = max((uint)round(_TZ_DT_SecBump1.w), 1u);
        float2 n00, n10, n01, n11;
        if ((wx0 >> 2u) == (wx1 >> 2u) && (wy0 >> 2u) == (wy1 >> 2u))
        {
            // Phase 17: Same-4x4-block BC5 fast path (56.25% of fragments -> 1 block load, 0 loop!)
            uint bIdx = (wy0 >> 2u) * blocksX + (wx0 >> 2u);
            TexZeroDtBc5Block blk = TexZeroDtLoadBc5Block(bIdx, blkOff, isVq, idxOff, dictMax, bpi, idxMask);
            uint lx0 = wx0 & 3u, lx1 = wx1 & 3u, ly0 = wy0 & 3u, ly1 = wy1 & 3u;
            n00 = TexZeroDtPickBc5Normal(blk, lx0, ly0);
            n10 = TexZeroDtPickBc5Normal(blk, lx1, ly0);
            n01 = TexZeroDtPickBc5Normal(blk, lx0, ly1);
            n11 = TexZeroDtPickBc5Normal(blk, lx1, ly1);
        }
        else
        {
            bool colFirst = ((wy0 >> 2u) == (wy1 >> 2u));
            float2 s0 = 0.0, s1 = 0.0, s2 = 0.0, s3 = 0.0;
            uint cKey = 0xFFFFFFFFu;
            TexZeroDtBc5Block cBlk = (TexZeroDtBc5Block)0;
            [loop] for (uint i = 0u; i < 4u; i++)
            {
                uint wx = (i == 0u) ? wx0 : ((i == 1u) ? (colFirst ? wx0 : wx1) : ((i == 2u) ? wx1 : (colFirst ? wx1 : wx0)));
                uint wy = (i == 0u) ? wy0 : ((i == 1u) ? (colFirst ? wy1 : wy0) : ((i == 2u) ? wy1 : (colFirst ? wy0 : wy1)));
                uint bIdx = (wy >> 2u) * blocksX + (wx >> 2u);
                if (bIdx != cKey)
                {
                    cKey = bIdx;
                    cBlk = TexZeroDtLoadBc5Block(bIdx, blkOff, isVq, idxOff, dictMax, bpi, idxMask);
                }
                float2 n = TexZeroDtPickBc5Normal(cBlk, wx & 3u, wy & 3u);
                if (i == 0u) s0 = n;
                else if (i == 1u) s1 = n;
                else if (i == 2u) s2 = n;
                else s3 = n;
            }
            n00 = s0;
            n10 = colFirst ? s3 : s1;
            n01 = colFirst ? s1 : s3;
            n11 = s2;
        }
        xy = lerp(lerp(n00, n10, tx), lerp(n01, n11, tx), ty) * bumpScale;
    }
    else
    {
        uint bpc = max((uint)round(_TZ_DT_SecBump1.y), 4u);
        uint tpu = max((uint)round(_TZ_DT_SecBump1.z), 2u);
        uint mask = (1u << bpc) - 1u;
        float invMax = 1.0 / (float)mask;
        float2 n00 = 0.0, n10 = 0.0, n01 = 0.0, n11 = 0.0;
        [loop] for (uint i = 0u; i < 4u; i++)
        {
            uint wx = ((i & 1u) == 0u) ? wx0 : wx1;
            uint wy = ((i & 2u) == 0u) ? wy0 : wy1;
            uint idx = wy * w + wx;
            uint word = TexZeroDtReadUint(blkOff + (idx / tpu));
            uint raw = word >> ((idx % tpu) * (bpc * 2u));
            float2 n = float2(
                (float)(raw & mask) * invMax * 2.0 - 1.0,
                (float)((raw >> bpc) & mask) * invMax * 2.0 - 1.0);
            if (i == 0u) n00 = n;
            else if (i == 1u) n10 = n;
            else if (i == 2u) n01 = n;
            else n11 = n;
        }
        xy = lerp(lerp(n00, n10, tx), lerp(n01, n11, tx), ty) * bumpScale;
    }

    float nz = sqrt(saturate(1.0 - dot(xy, xy)));
    return normalize(float3(xy, max(nz, 0.001)));
}
#endif

//--------------------------------------------------------------------------------------------------
// 5. Verified lilToon 2.4.1 OVERRIDE_* Hooks (compute ddx/ddy BEFORE any dynamic branch!)
//--------------------------------------------------------------------------------------------------
#if defined(LIL_PASS_FORWARD) && !defined(LIL_OUTLINE)
    #if TEXZERO_DT_ENABLE_YCOCG && TEXZERO_DT_ENABLE_AVQ
        #define TEXZERO_DT_EVAL_MAIN_DISPATCH(tzUv, tzDdx, tzDdy, tzMicroNormalGrad) \
            [branch] if (_TZ_DT_Cfg0.x < 0.5) { LIL_GET_MAIN_TEX } \
            else { fd.col = TexZeroDtEvaluateMainEx(tzUv, tzDdx, tzDdy, tzMicroNormalGrad); }
    #else
        #define TEXZERO_DT_EVAL_MAIN_DISPATCH(tzUv, tzDdx, tzDdy, tzMicroNormalGrad) \
            fd.col = TexZeroDtEvaluateMainEx(tzUv, tzDdx, tzDdy, tzMicroNormalGrad);
    #endif
    #define OVERRIDE_MAIN \
        float2 tzMicroNormalGrad = float2(0.0, 0.0); \
        { \
            uint tzFlags = (uint)round(_TZ_DT_Cfg0.y); \
            float2 tzBaseUv = any(abs(_MainTex_ScrollRotate) > 1e-6) ? fd.uvMain : (fd.uv0 * _MainTex_ST.xy + _MainTex_ST.zw); \
            float2 tzUv = (((tzFlags & 1u) != 0u) && ((tzFlags & 2u) == 0u)) ? fd.uv3 : tzBaseUv; \
            float2 tzDdx = ddx(tzUv); \
            float2 tzDdy = ddy(tzUv); \
            TEXZERO_DT_EVAL_MAIN_DISPATCH(tzUv, tzDdx, tzDdy, tzMicroNormalGrad) \
        } \
        [branch] if (any(abs(_MainTexHSVG - float4(0.0, 1.0, 1.0, 1.0)) > 1e-4) || _MainGradationStrength > 1e-4) \
        { \
            LIL_APPLY_MAIN_TONECORRECTION \
        } \
        fd.col *= _Color;
#elif defined(LIL_PASS_SHADOWCASTER) && (LIL_RENDER == 0)
    // Opaque ShadowCaster never needs albedo/alpha decode
#else
    #if TEXZERO_DT_ENABLE_YCOCG && TEXZERO_DT_ENABLE_AVQ
        #define TEXZERO_DT_EVAL_MAIN_SIMPLE(tzUv, tzDdx, tzDdy) \
            [branch] if (_TZ_DT_Cfg0.x < 0.5) { LIL_GET_MAIN_TEX } \
            else { fd.col = TexZeroDtEvaluateMain(tzUv, tzDdx, tzDdy); }
    #else
        #define TEXZERO_DT_EVAL_MAIN_SIMPLE(tzUv, tzDdx, tzDdy) \
            fd.col = TexZeroDtEvaluateMain(tzUv, tzDdx, tzDdy);
    #endif
    #define OVERRIDE_MAIN \
        { \
            uint tzFlags = (uint)round(_TZ_DT_Cfg0.y); \
            float2 tzUv = (((tzFlags & 1u) != 0u) && ((tzFlags & 2u) == 0u)) ? fd.uv3 : fd.uvMain; \
            float2 tzDdx = ddx(tzUv); \
            float2 tzDdy = ddy(tzUv); \
            TEXZERO_DT_EVAL_MAIN_SIMPLE(tzUv, tzDdx, tzDdy) \
        } \
        LIL_APPLY_MAIN_TONECORRECTION \
        fd.col *= _Color;
#endif

#if defined(LIL_OUTLINE)
    #define OVERRIDE_OUTLINE_COLOR \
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
#define OVERRIDE_ALPHAMASK \
    if (_AlphaMaskMode) \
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

// _BumpMap + MicroNormal RNM
#if defined(LIL_PASS_FORWARD) && !defined(LIL_OUTLINE)
    #define OVERRIDE_NORMAL_1ST \
        if (_UseBumpMap) \
        { \
            [branch] if (_TZ_DT_SecBump0.w > 0.5) \
            { \
                normalmap = TexZeroDtSampleBakedNormal(fd.uvMain * _BumpMap_ST.xy + _BumpMap_ST.zw, _BumpScale, (uint)round(_TZ_DT_Cfg0.y)); \
            } \
            else \
            { \
                float4 normalTex = LIL_SAMPLE_2D_ST(_BumpMap, sampler_MainTex, fd.uvMain); \
                normalmap = lilUnpackNormalScale(normalTex, _BumpScale); \
            } \
        } \
        if (dot(tzMicroNormalGrad, tzMicroNormalGrad) > 1e-7) \
        { \
            float3 nMicro = normalize(float3(-tzMicroNormalGrad.x, -tzMicroNormalGrad.y, 1.0)); \
            normalmap = TexZeroBlendNormalRnm(normalmap, nMicro); \
        }
#elif defined(LIL_PASS_FORWARDADD)
    #define OVERRIDE_NORMAL_1ST \
        if (_UseBumpMap) \
        { \
            [branch] if (_TZ_DT_SecBump0.w > 0.5) \
            { \
                normalmap = TexZeroDtSampleBakedNormal(fd.uvMain * _BumpMap_ST.xy + _BumpMap_ST.zw, _BumpScale, (uint)round(_TZ_DT_Cfg0.y)); \
            } \
            else \
            { \
                float4 normalTex = LIL_SAMPLE_2D_ST(_BumpMap, sampler_MainTex, fd.uvMain); \
                normalmap = lilUnpackNormalScale(normalTex, _BumpScale); \
            } \
        }
#endif

// _EmissionMap & _EmissionBlendMask
#if defined(LIL_PASS_FORWARD) || defined(LIL_PASS_FORWARDADD)
void TexZeroDtLilEmission(inout lilFragData fd)
{
    if (_UseEmission)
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
            emissionColor *= TexZeroDtSampleBc1Grid((uint)round(_TZ_DT_SecEmi.x), (uint)round(_TZ_DT_SecEmi.y), (uint)round(_TZ_DT_SecEmi.z), max((uint)round(_TZ_DT_SecEmi.w), 1u), emiUv, flags);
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
            emissionColor *= TexZeroDtSampleMask4BitBilinear((uint)round(_TZ_DT_SecEmiMask.x), (uint)round(_TZ_DT_SecEmiMask.y), (uint)round(_TZ_DT_SecEmiMask.z), emiMaskUv, flags);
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
    #define OVERRIDE_EMISSION_1ST TexZeroDtLilEmission(fd);

// _ShadowStrengthMask & _ShadowColorTex
void TexZeroDtLilGetShading(inout lilFragData fd)
{
    if (_UseShadow)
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
            float smVal = TexZeroDtSampleMask4BitBilinear((uint)round(_TZ_DT_SecShadStr.x), (uint)round(_TZ_DT_SecShadStr.y), (uint)round(_TZ_DT_SecShadStr.z), fd.uvMain, flags);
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
            shadowColorTex = TexZeroDtSampleBc1Grid((uint)round(_TZ_DT_SecShadCol.x), (uint)round(_TZ_DT_SecShadCol.y), (uint)round(_TZ_DT_SecShadCol.z), max((uint)round(_TZ_DT_SecShadCol.w), 1u), fd.uvMain, flags);
        }
        else
        {
            shadowColorTex = LIL_SAMPLE_2D(_ShadowColorTex, sampler_MainTex, fd.uvMain);
        }

        float3 indirectCol = lerp(fd.albedo, shadowColorTex.rgb, shadowColorTex.a) * _ShadowColor.rgb;
        float4 shadow2ndColorTex = LIL_SAMPLE_2D(_Shadow2ndColorTex, sampler_MainTex, fd.uvMain);
        shadow2ndColorTex.rgb = lerp(fd.albedo, shadow2ndColorTex.rgb, shadow2ndColorTex.a) * _Shadow2ndColor.rgb;
        lns.y = _Shadow2ndColor.a - lns.y * _Shadow2ndColor.a;
        indirectCol = lerp(indirectCol, shadow2ndColorTex.rgb, lns.y);

        #if defined(LIL_FEATURE_SHADOW_3RD)
            float4 shadow3rdColorTex = LIL_SAMPLE_2D(_Shadow3rdColorTex, sampler_MainTex, fd.uvMain);
            shadow3rdColorTex.rgb = lerp(fd.albedo, shadow3rdColorTex.rgb, shadow3rdColorTex.a) * _Shadow3rdColor.rgb;
            lns.z = _Shadow3rdColor.a - lns.z * _Shadow3rdColor.a;
            indirectCol = lerp(indirectCol, shadow3rdColorTex.rgb, lns.z);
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
    #define OVERRIDE_SHADOW TexZeroDtLilGetShading(fd);

// _RimColorTex
void TexZeroDtLilGetRim(inout lilFragData fd)
{
    if (_UseRim)
    {
        uint flags = (uint)round(_TZ_DT_Cfg0.y);
        float4 rimColor = _RimColor;
        float2 rimUv = fd.uvMain * _RimColorTex_ST.xy + _RimColorTex_ST.zw;
        [branch] if (_TZ_DT_SecRim.y > 0.5)
        {
            if (_TZ_DT_SecRim.w > 0.5)
                rimColor *= TexZeroDtSampleBc1Grid((uint)round(_TZ_DT_SecRim.x), (uint)round(_TZ_DT_SecRim.y), (uint)round(_TZ_DT_SecRim.z), max((uint)round(_TZ_DT_SecRim.w), 1u), rimUv, flags);
            else
                rimColor *= TexZeroDtSampleMask4BitBilinear((uint)round(_TZ_DT_SecRim.x), (uint)round(_TZ_DT_SecRim.y), (uint)round(_TZ_DT_SecRim.z), rimUv, flags);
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
    #define OVERRIDE_RIMLIGHT TexZeroDtLilGetRim(fd);

// _MatCapBlendMask
void TexZeroDtLilGetMatCap(inout lilFragData fd)
{
    if (_UseMatCap)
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
            mcMask = TexZeroDtSampleMask4BitBilinear((uint)round(_TZ_DT_SecMatCap.x), (uint)round(_TZ_DT_SecMatCap.y), (uint)round(_TZ_DT_SecMatCap.z), fd.uvMain * _MatCapBlendMask_ST.xy + _MatCapBlendMask_ST.zw, flags);
        else
            mcMask = LIL_SAMPLE_2D_ST(_MatCapBlendMask, sampler_MainTex, fd.uvMain).r;
        matCapColor.rgb = lerp(matCapColor.rgb, matCapColor.rgb * fd.albedo, _MatCapMainStrength);
        fd.col.rgb = lilBlendColor(fd.col.rgb, matCapColor.rgb, _MatCapBlend * matCapColor.a * mcMask, _MatCapBlendMode);
    }
}
    #define OVERRIDE_MATCAP TexZeroDtLilGetMatCap(fd);

// _BacklightColorTex
void TexZeroDtLilBacklight(inout lilFragData fd)
{
    if (_UseBacklight)
    {
        uint flags = (uint)round(_TZ_DT_Cfg0.y);
        float3 N = lerp(fd.origN, fd.N, _BacklightNormalStrength);
        float4 backlightColor = _BacklightColor;
        float2 blUv = fd.uvMain * _BacklightColorTex_ST.xy + _BacklightColorTex_ST.zw;
        [branch] if (_TZ_DT_SecBacklight.y > 0.5)
        {
            if (_TZ_DT_SecBacklight.w > 0.5)
                backlightColor *= TexZeroDtSampleBc1Grid((uint)round(_TZ_DT_SecBacklight.x), (uint)round(_TZ_DT_SecBacklight.y), (uint)round(_TZ_DT_SecBacklight.z), max((uint)round(_TZ_DT_SecBacklight.w), 1u), blUv, flags);
            else
                backlightColor *= TexZeroDtSampleMask4BitBilinear((uint)round(_TZ_DT_SecBacklight.x), (uint)round(_TZ_DT_SecBacklight.y), (uint)round(_TZ_DT_SecBacklight.z), blUv, flags);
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
    #define OVERRIDE_BACKLIGHT TexZeroDtLilBacklight(fd);
#endif

#endif
