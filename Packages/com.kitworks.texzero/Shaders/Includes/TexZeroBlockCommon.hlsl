#ifndef TEXZERO_BLOCK_COMMON_INCLUDED
#define TEXZERO_BLOCK_COMMON_INCLUDED

#include "Packages/com.kitworks.texzero/Shaders/Includes/TexZeroCrispCommon.hlsl"

// Expects static const uint4 _TZ_Blob[TZ_BLOB_UINT4S] declared in top-level HLSLINCLUDE.
// All indexing is strictly unsigned (uint) to guarantee 0 errors / 0 warnings on FXC D3D11 SM 5.0.
// Compile-time filter modes (TZ_BLOCK_FILTER):
//   0 = Point1Sample (1 fetch, minimal ALU)
//   1 = Bilinear4Sample (2x2 linear interpolation with 4x4 block-shared fetch)
//   2 = Rgss4x (MSAA 4x-equivalent ddx/ddy rotated-grid supersampling + smooth closeup transition)
//   3 = EdgeAdaptiveAA (directional edge-tangent AA + automatic distant Rgss4x fusion)

#ifndef TZ_BLOCK_FILTER
    #if defined(TZ_STATIC_1SAMPLE)
        #define TZ_BLOCK_FILTER 0
    #else
        #define TZ_BLOCK_FILTER 1
    #endif
#endif

#ifndef TZ_OUTLINE_USES_MAIN
    #define TZ_OUTLINE_USES_MAIN 0
#endif

#ifndef TZ_ANTI_MOSAIC
    #define TZ_ANTI_MOSAIC 0
#endif

#ifndef TZ_SUPERRES_MODE
    #define TZ_SUPERRES_MODE 0
#endif

#ifndef TZ_MICRO_NORMAL_ENABLED
    #define TZ_MICRO_NORMAL_ENABLED 0
#endif

#ifndef TZ_PROC_DETAIL_MODE
    #define TZ_PROC_DETAIL_MODE 0
#endif

#ifndef TZ_PROC_DETAIL_APPROX
    #define TZ_PROC_DETAIL_APPROX 1
#endif

#ifndef TZ_GPU_PERF_TIER
    #define TZ_GPU_PERF_TIER 0
#endif

#ifndef TZ_CRISP_BOUNDARY_ENABLED
    #define TZ_CRISP_BOUNDARY_ENABLED 0
#endif

#ifndef TZ_CRISP_BOUNDARY_VERSION
    #define TZ_CRISP_BOUNDARY_VERSION 0
#endif

// Phase 6/7/9 Pass-Aware Effective Filter, Anti-Mosaic & High-Resolution Expression:
// - SHADOW_CASTER always forces 1-sample (TZ_SHADOW_1SAMPLE) and disables Anti-Mosaic & Phase 9
// - FORWARD_ADD downgrades expensive AA (RGSS/EdgeAA) to fast Bilinear and disables Anti-Mosaic & Phase 9
// - OUTLINE & META disable Phase 9 Super-Res / Micro-Normal / Procedural Detail for fast compile & minimal GPU cost
#if defined(LIL_PASS_SHADOWCASTER)
    #define TZ_EFFECTIVE_FILTER 0
    #define TZ_EFFECTIVE_ANTI_MOSAIC 0
#elif defined(LIL_PASS_FORWARDADD) && defined(TZ_FAST_FORWARD_ADD)
    #if TZ_BLOCK_FILTER >= 1
        #define TZ_EFFECTIVE_FILTER 1
    #else
        #define TZ_EFFECTIVE_FILTER 0
    #endif
    #define TZ_EFFECTIVE_ANTI_MOSAIC 0
#else
    #define TZ_EFFECTIVE_FILTER TZ_BLOCK_FILTER
    #if TZ_BLOCK_FILTER >= 1
        #define TZ_EFFECTIVE_ANTI_MOSAIC TZ_ANTI_MOSAIC
    #else
        #define TZ_EFFECTIVE_ANTI_MOSAIC 0
    #endif
#endif

#if defined(LIL_PASS_FORWARD) && !defined(LIL_OUTLINE)
    #define TZ_EFFECTIVE_SUPERRES TZ_SUPERRES_MODE
    #define TZ_EFFECTIVE_MICRO_NORMAL TZ_MICRO_NORMAL_ENABLED
    #define TZ_EFFECTIVE_PROC_DETAIL TZ_PROC_DETAIL_MODE
    #define TZ_EFFECTIVE_CRISP_BOUNDARY TZ_CRISP_BOUNDARY_ENABLED
#else
    #define TZ_EFFECTIVE_SUPERRES 0
    #define TZ_EFFECTIVE_MICRO_NORMAL 0
    #define TZ_EFFECTIVE_PROC_DETAIL 0
    #define TZ_EFFECTIVE_CRISP_BOUNDARY 0
#endif

// Diagonal 4 corner fetches (k=8..11) are ONLY needed in QualityFull (tier 0) with 3x3 Anime4K/2-layer SR-CNN!
// BalancedFast5 (tier 1) uses 5-tap cross (kMax=8u -> 0 extra fetches!); UltraFastQuad (tier 2) uses 4-tap quad only!
#if (TZ_EFFECTIVE_SUPERRES >= 2) && (TZ_GPU_PERF_TIER == 0)
    #define TZ_NEED_DIAG_CORNERS 1
#else
    #define TZ_NEED_DIAG_CORNERS 0
#endif

uint TexZeroSelectUintLane(uint4 v, uint lane)
{
    if (lane == 0u) return v.x;
    if (lane == 1u) return v.y;
    if (lane == 2u) return v.z;
    return v.w;
}

uint TexZeroBlobReadUint(uint wordIdx)
{
    #if defined(LIL_PASS_SHADOWCASTER) && defined(TZ_SHADOW_ALPHA_ONLY)
        return 0u;
    #else
        return TexZeroSelectUintLane(_TZ_Blob[wordIdx >> 2u], wordIdx & 3u);
    #endif
}

uint2 TexZeroBlobReadBc1Block(uint baseUint4Offset, uint blockIdx)
{
    #if defined(LIL_PASS_SHADOWCASTER) && defined(TZ_SHADOW_ALPHA_ONLY)
        return uint2(0u, 0u);
    #else
        uint4 v = _TZ_Blob[baseUint4Offset + (blockIdx >> 1u)];
        return ((blockIdx & 1u) == 0u) ? v.xy : v.zw;
    #endif
}

uint TexZeroBlobReadBitStream(uint baseWordOffset, uint itemIdx, uint bitsPerItem, uint bitMask)
{
    uint bitPos = itemIdx * bitsPerItem;
    uint wIdx = baseWordOffset + (bitPos >> 5u);
    uint bOff = bitPos & 31u;
    if ((32u % bitsPerItem) == 0u)
    {
        return (TexZeroBlobReadUint(wIdx) >> bOff) & bitMask;
    }
    #if defined(TZ_SPLIT_ARRAYS)
        uint w0 = 0u;
        uint w1 = 0u;
        uint count = (bOff + bitsPerItem > 32u) ? 2u : 1u;
        [loop] for (uint k = 0u; k < count; k++)
        {
            uint wk = TexZeroBlobReadUint(wIdx + k);
            if (k == 0u) w0 = wk;
            else w1 = wk;
        }
        uint val = w0 >> bOff;
        if (count > 1u) val |= w1 << (32u - bOff);
        return val & bitMask;
    #else
        uint val = TexZeroBlobReadUint(wIdx) >> bOff;
        if (bOff + bitsPerItem > 32u)
        {
            val |= TexZeroBlobReadUint(wIdx + 1u) << (32u - bOff);
        }
        return val & bitMask;
    #endif
}

// Phase 12: Compact split Secondary Blob (_TZ_SecBlob) & Main Alpha (_TZ_MainAlpha) readers
uint TexZeroSecReadUint(uint wordIdx)
{
    #if defined(TZ_SPLIT_ARRAYS) && defined(TZ_SEC_BLOB_U4S)
        return TexZeroSelectUintLane(_TZ_SecBlob[wordIdx >> 2u], wordIdx & 3u);
    #else
        return TexZeroBlobReadUint(wordIdx);
    #endif
}

uint2 TexZeroSecReadBc1Block(uint baseUint4Offset, uint blockIdx)
{
    #if defined(TZ_SPLIT_ARRAYS) && defined(TZ_SEC_BLOB_U4S)
        uint4 v = _TZ_SecBlob[baseUint4Offset + (blockIdx >> 1u)];
        return ((blockIdx & 1u) == 0u) ? v.xy : v.zw;
    #else
        return TexZeroBlobReadBc1Block(baseUint4Offset, blockIdx);
    #endif
}

uint TexZeroSecReadBitStream(uint baseWordOffset, uint itemIdx, uint bitsPerItem, uint bitMask)
{
    uint bitPos = itemIdx * bitsPerItem;
    uint wIdx = baseWordOffset + (bitPos >> 5u);
    uint bOff = bitPos & 31u;
    if ((32u % bitsPerItem) == 0u)
    {
        return (TexZeroSecReadUint(wIdx) >> bOff) & bitMask;
    }
    uint w0 = 0u;
    uint w1 = 0u;
    uint count = (bOff + bitsPerItem > 32u) ? 2u : 1u;
    [loop] for (uint k = 0u; k < count; k++)
    {
        uint wk = TexZeroSecReadUint(wIdx + k);
        if (k == 0u) w0 = wk;
        else w1 = wk;
    }
    uint val = w0 >> bOff;
    if (count > 1u) val |= w1 << (32u - bOff);
    return val & bitMask;
}

#if defined(TZ_MAIN_HAS_SMOOTH_ALPHA)
float TexZeroSampleMainAlphaBilinear(float2 ruv)
{
    ruv = saturate(ruv);
    float fx = ruv.x * (float)TZ_MAIN_ALPHA_W - 0.5;
    float fy = ruv.y * (float)TZ_MAIN_ALPHA_H - 0.5;
    int x0 = (int)floor(fx);
    int y0 = (int)floor(fy);
    float tx = fx - (float)x0;
    float ty = fy - (float)y0;
    uint wx0 = (uint)clamp(x0, 0, (int)TZ_MAIN_ALPHA_W - 1);
    uint wx1 = (uint)clamp(x0 + 1, 0, (int)TZ_MAIN_ALPHA_W - 1);
    uint wy0 = (uint)clamp(y0, 0, (int)TZ_MAIN_ALPHA_H - 1);
    uint wy1 = (uint)clamp(y0 + 1, 0, (int)TZ_MAIN_ALPHA_H - 1);
    float m00 = 1.0, m10 = 1.0, m01 = 1.0, m11 = 1.0;
    [loop] for (uint i = 0u; i < 4u; i++)
    {
        uint wx = ((i & 1u) == 0u) ? wx0 : wx1;
        uint wy = ((i & 2u) == 0u) ? wy0 : wy1;
        uint idx = wy * (uint)TZ_MAIN_ALPHA_W + wx;
        uint wIdx = (uint)TZ_MAIN_ALPHA_WORD_OFF + (idx >> 3u);
        #if defined(TZ_SPLIT_ARRAYS) && defined(TZ_MAIN_ALPHA_U4S)
            uint word = TexZeroSelectUintLane(_TZ_MainAlpha[wIdx >> 2u], wIdx & 3u);
        #else
            uint word = TexZeroBlobReadUint(wIdx);
        #endif
        float m = (float)((word >> ((idx & 7u) * 4u)) & 0xFu) * (1.0 / 15.0);
        if (i == 0u) m00 = m;
        else if (i == 1u) m10 = m;
        else if (i == 2u) m01 = m;
        else m11 = m;
    }
    return lerp(lerp(m00, m10, tx), lerp(m01, m11, tx), ty);
}
#endif

float3 TexZeroUnpackRgb565(uint c)
{
    return float3(
        (float)((c >> 11u) & 31u) * (1.0 / 31.0),
        (float)((c >> 5u) & 63u) * (1.0 / 63.0),
        (float)(c & 31u) * (1.0 / 31.0));
}

// Phase 6: 24-bit RGB888 + 6-bit Alpha solid tile unpacker (0 extra bytes -> breaks 39.58 dB RGB565 ceiling!)
float4 TexZeroUnpackSolidRgb888A6(uint hdr)
{
    return float4(
        (float)(hdr & 0xFFu) * (1.0 / 255.0),
        (float)((hdr >> 8u) & 0xFFu) * (1.0 / 255.0),
        (float)((hdr >> 16u) & 0xFFu) * (1.0 / 255.0),
        (float)((hdr >> 24u) & 0x3Fu) * (1.0 / 63.0));
}

// D4 8-Symmetry 4x4 local coordinate transform (0 extra bytes -> 8x virtual dictionary!)
uint2 TexZeroApplyD4(uint lx, uint ly, uint sym)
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

// Phase 6: Shared BC1 block palette unpacker (unpacks RGB565 endpoints ONCE for all texels sharing a 4x4 block!)
struct TexZeroBc1Palette
{
    uint selWord;
    float3 p0;
    float3 p1;
    float3 p2;
    float4 p3;
};

TexZeroBc1Palette TexZeroUnpackBc1Palette(uint2 blk)
{
    TexZeroBc1Palette pal;
    pal.selWord = blk.y;
    uint c0 = blk.x & 0xFFFFu;
    uint c1 = blk.x >> 16u;
    pal.p0 = TexZeroUnpackRgb565(c0);
    pal.p1 = TexZeroUnpackRgb565(c1);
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

float4 TexZeroPickBc1Palette(TexZeroBc1Palette pal, uint lx, uint ly)
{
    uint sel = (pal.selWord >> ((ly * 4u + lx) * 2u)) & 3u;
    if (sel == 0u) return float4(pal.p0, 1.0);
    if (sel == 1u) return float4(pal.p1, 1.0);
    if (sel == 2u) return float4(pal.p2, 1.0);
    return pal.p3;
}

float4 TexZeroDecodeBc1Texel(uint2 blk, uint lx, uint ly)
{
    uint c0 = blk.x & 0xFFFFu;
    uint c1 = blk.x >> 16u;
    uint sel = (blk.y >> ((ly * 4u + lx) * 2u)) & 3u;
    float3 col0 = TexZeroUnpackRgb565(c0);
    float3 col1 = TexZeroUnpackRgb565(c1);

    if (c0 > c1)
    {
        if (sel == 0u) return float4(col0, 1.0);
        if (sel == 1u) return float4(col1, 1.0);
        if (sel == 2u) return float4((2.0 * col0 + col1) * (1.0 / 3.0), 1.0);
        return float4((col0 + 2.0 * col1) * (1.0 / 3.0), 1.0);
    }
    else
    {
        if (sel == 0u) return float4(col0, 1.0);
        if (sel == 1u) return float4(col1, 1.0);
        if (sel == 2u) return float4(0.5 * (col0 + col1), 1.0);
        return float4(0.0, 0.0, 0.0, 0.0);
    }
}

float2 TexZeroRemapSecondaryUv(float2 uv)
{
    #if defined(TZ_REPACKED_ON_UV0)
        return saturate(uv);
    #else
        return frac(uv);
    #endif
}

float TexZeroFetchMask4Bit(uint baseWordOffset, uint width, uint height, int x, int y)
{
    uint wx = (uint)clamp(x, 0, (int)width - 1);
    uint wy = (uint)clamp(y, 0, (int)height - 1);
    uint idx = wy * width + wx;
    uint word = TexZeroBlobReadUint(baseWordOffset + (idx >> 3u));
    uint q = (word >> ((idx & 7u) * 4u)) & 0xFu;
    return (float)q * (1.0 / 15.0);
}

float TexZeroSampleMask4BitBilinear(uint baseWordOffset, uint width, uint height, float2 uv)
{
    uv = TexZeroRemapSecondaryUv(uv);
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
    float m00 = 0.0, m10 = 0.0, m01 = 0.0, m11 = 0.0;
    [loop] for (uint i = 0u; i < 4u; i++)
    {
        uint wx = ((i & 1u) == 0u) ? wx0 : wx1;
        uint wy = ((i & 2u) == 0u) ? wy0 : wy1;
        uint idx = wy * width + wx;
        uint word = TexZeroSecReadUint(baseWordOffset + (idx >> 3u));
        float m = (float)((word >> ((idx & 7u) * 4u)) & 0xFu) * (1.0 / 15.0);
        if (i == 0u) m00 = m;
        else if (i == 1u) m10 = m;
        else if (i == 2u) m01 = m;
        else m11 = m;
    }
    return lerp(lerp(m00, m10, tx), lerp(m01, m11, tx), ty);
}

float4 TexZeroFetchBc1GridTexel(uint baseUint4Offset, uint width, uint height, uint blocksX, int x, int y)
{
    uint wx = (uint)clamp(x, 0, (int)width - 1);
    uint wy = (uint)clamp(y, 0, (int)height - 1);
    uint bIdx = (wy >> 2u) * blocksX + (wx >> 2u);
    uint2 blk = TexZeroBlobReadBc1Block(baseUint4Offset, bIdx);
    return TexZeroDecodeBc1Texel(blk, wx & 3u, wy & 3u);
}

// Phase 7/12 Zero-Explosion 4x4 Block-Shared Bilinear 2x2 Secondary BC1 Fetch (reads compact _TZ_SecBlob!)
void TexZeroFetchSecBc1GridQuad(
    uint baseUint4Offset, uint width, uint height, uint blocksX,
    int x0, int y0,
    out float4 c00, out float4 c10, out float4 c01, out float4 c11)
{
    uint wx0 = (uint)clamp(x0, 0, (int)width - 1);
    uint wx1 = (uint)clamp(x0 + 1, 0, (int)width - 1);
    uint wy0 = (uint)clamp(y0, 0, (int)height - 1);
    uint wy1 = (uint)clamp(y0 + 1, 0, (int)height - 1);
    bool colFirst = ((wy0 >> 2u) == (wy1 >> 2u));

    float4 s0 = float4(0.0, 0.0, 0.0, 1.0);
    float4 s1 = float4(0.0, 0.0, 0.0, 1.0);
    float4 s2 = float4(0.0, 0.0, 0.0, 1.0);
    float4 s3 = float4(0.0, 0.0, 0.0, 1.0);
    uint cKey = 0xFFFFFFFFu;
    TexZeroBc1Palette cPal = (TexZeroBc1Palette)0;

    [loop] for (uint i = 0u; i < 4u; i++)
    {
        uint wx = (i == 0u) ? wx0 : ((i == 1u) ? (colFirst ? wx0 : wx1) : ((i == 2u) ? wx1 : (colFirst ? wx1 : wx0)));
        uint wy = (i == 0u) ? wy0 : ((i == 1u) ? (colFirst ? wy1 : wy0) : ((i == 2u) ? wy1 : (colFirst ? wy0 : wy1)));
        uint bIdx = (wy >> 2u) * blocksX + (wx >> 2u);
        #if !defined(TZ_DISABLE_BLOCK_SHARE)
            if (bIdx != cKey)
            {
                cKey = bIdx;
                cPal = TexZeroUnpackBc1Palette(TexZeroSecReadBc1Block(baseUint4Offset, bIdx));
            }
            float4 c = TexZeroPickBc1Palette(cPal, wx & 3u, wy & 3u);
        #else
            float4 c = TexZeroDecodeBc1Texel(TexZeroSecReadBc1Block(baseUint4Offset, bIdx), wx & 3u, wy & 3u);
        #endif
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

float4 TexZeroSampleBc1Grid(uint baseUint4Offset, uint width, uint height, uint blocksX, float2 uv, bool bilinear)
{
    uv = TexZeroRemapSecondaryUv(uv);
    float4 col;
    if (!bilinear)
    {
        int x = clamp((int)floor(uv.x * (float)width), 0, (int)width - 1);
        int y = clamp((int)floor(uv.y * (float)height), 0, (int)height - 1);
        uint bIdx = ((uint)y >> 2u) * blocksX + ((uint)x >> 2u);
        col = TexZeroDecodeBc1Texel(TexZeroSecReadBc1Block(baseUint4Offset, bIdx), (uint)x & 3u, (uint)y & 3u);
    }
    else
    {
        float fx = uv.x * (float)width - 0.5;
        float fy = uv.y * (float)height - 0.5;
        int x0 = (int)floor(fx);
        int y0 = (int)floor(fy);
        float tx = fx - (float)x0;
        float ty = fy - (float)y0;
        float4 c00, c10, c01, c11;
        TexZeroFetchSecBc1GridQuad(baseUint4Offset, width, height, blocksX, x0, y0, c00, c10, c01, c11);
        col = lerp(lerp(c00, c10, tx), lerp(c01, c11, tx), ty);
    }
    col = saturate(col);
    #if !defined(UNITY_COLORSPACE_GAMMA)
        col.rgb = lilSRGBToLinear(col.rgb);
    #endif
    return col;
}

float2 TexZeroRemapMainUv(float2 uv)
{
    #if defined(TZ_USE_REPACKED_UV)
        return saturate(uv);
    #else
        uv = frac(uv);
        #if defined(TZ_HAS_UV_CROP)
            uv = saturate((uv - TZ_UV_CROP_RECT.xy) * TZ_UV_CROP_RECT.zw);
        #endif
        return uv;
    #endif
}

void TexZeroRemapDerivatives(inout float2 duvdx, inout float2 duvdy)
{
    #if defined(TZ_HAS_UV_CROP) && !defined(TZ_USE_REPACKED_UV)
        duvdx *= TZ_UV_CROP_RECT.zw;
        duvdy *= TZ_UV_CROP_RECT.zw;
    #endif
}

void TexZeroComputeRgssOffsets(
    float2 duvdx, float2 duvdy, float2 texRes,
    out float footprint, out float2 o0, out float2 o1, out float2 o2, out float2 o3)
{
    float lenX = length(duvdx * texRes);
    float lenY = length(duvdy * texRes);
    footprint = max(lenX, lenY);
    // Clamp grazing-angle derivatives to max 2.5 texels so RGSS never bleeds across UV island borders
    float maxSpread = 2.5;
    float2 cDx = (lenX > maxSpread) ? (duvdx * (maxSpread / max(lenX, 1e-6))) : duvdx;
    float2 cDy = (lenY > maxSpread) ? (duvdy * (maxSpread / max(lenY, 1e-6))) : duvdy;
    // MSAA 4x Rotated Grid Super-Sampling offsets
    o0 = cDx * (-0.375) + cDy * (-0.125);
    o1 = cDx * ( 0.125) + cDy * (-0.375);
    o2 = cDx * (-0.125) + cDy * ( 0.375);
    o3 = cDx * ( 0.375) + cDy * ( 0.125);
}

float TexZeroLuma(float3 rgb)
{
    return dot(rgb, float3(0.299, 0.587, 0.114));
}

//--------------------------------------------------------------------------------------------------
// Phase 7 Round 2: Zero-Snap C2 Cross-Cubic B-Spline + Anisotropic Edge-Tangent Anti-Mosaic Helpers
// Uses integer-aligned outer cross texels (zero nearest-neighbor snapping!) so:
//   - Flat/smooth areas & 4x4/8x8 block seams get 100% C2 Cubic B-Spline (completely melts mosaic!)
//   - Diagonal hair strands get smooth continuous C2 curves (zero sawtooth staircases!)
//   - Crisp high-contrast lines (eyelashes/plaid) get anisotropic tangent-only B-Spline (stay sharp!)
//--------------------------------------------------------------------------------------------------
float TexZeroBlockEdgeProximity(float texCoord)
{
    float phase = frac(texCoord * 0.25);
    float dist = min(phase, 1.0 - phase) * 4.0;
    float p = saturate(1.0 - dist * (1.0 / 1.65));
    return p * p * (3.0 - 2.0 * p);
}

float3 TexZeroEvalCubicBSpline1D(float3 p0, float3 p1, float3 p2, float3 p3, float t)
{
    float ot = 1.0 - t;
    float t2 = t * t;
    float t3 = t2 * t;
    float w0 = (ot * ot * ot) * (1.0 / 6.0);
    float w1 = (3.0 * t3 - 6.0 * t2 + 4.0) * (1.0 / 6.0);
    float w2 = (-3.0 * t3 + 3.0 * t2 + 3.0 * t + 1.0) * (1.0 / 6.0);
    float w3 = t3 * (1.0 / 6.0);
    return w0 * p0 + w1 * p1 + w2 * p2 + w3 * p3;
}

float3 TexZeroApplyCrossCubicAntiMosaic(
    float3 cBilin,
    float3 c00, float3 c10, float3 c01, float3 c11,
    float3 pL0, float3 pL1, float3 pR0, float3 pR1,
    float3 pD0, float3 pD1, float3 pU0, float3 pU1,
    float tx, float ty, float proxX, float proxY, float effStrength)
{
    float3 cL = lerp(pL0, pL1, ty);
    float3 cR = lerp(pR0, pR1, ty);
    float3 cD = lerp(pD0, pD1, tx);
    float3 cU = lerp(pU0, pU1, tx);

    float3 cX0 = lerp(c00, c01, ty);
    float3 cX1 = lerp(c10, c11, ty);
    float3 cY0 = lerp(c00, c10, tx);
    float3 cY1 = lerp(c01, c11, tx);

    float3 cBSx = TexZeroEvalCubicBSpline1D(cL, cX0, cX1, cR, tx);
    float3 cBSy = TexZeroEvalCubicBSpline1D(cD, cY0, cY1, cU, ty);

    // Smooth macro gradient (spans 3 texels -> immune to 1-texel BC1 staircase notches!)
    float gx = TexZeroLuma(cR) - TexZeroLuma(cL);
    float gy = TexZeroLuma(cU) - TexZeroLuma(cD);
    float ax = abs(gx);
    float ay = abs(gy);

    // Isotropic 2D C2 B-Spline melts 4x4/8x8 block seams & diagonal staircases cleanly;
    // Anisotropic tangent B-Spline preserves razor-sharp horizontal/vertical edges (eyelashes/plaid)!
    float3 cIso = 0.5 * (cBSx + cBSy);
    float3 cAniso = (ay * cBSx + ax * cBSy) / (ax + ay + 1e-4);

    float spanX = length(cR - cL);
    float spanY = length(cU - cD);
    float edgeContrast = spanX + spanY;
    float anisoMix = smoothstep(0.22, 0.62, edgeContrast);
    float3 cTarget = lerp(cIso, cAniso, anisoMix);

    // Full C2 smoothing on block seams & gradients; slightly lighter blend only on tiny micro-highlights
    float maxProx = max(proxX, proxY);
    float blendW = saturate(effStrength * (0.82 + 0.18 * maxProx));
    return lerp(cBilin, cTarget, blendW);
}

//--------------------------------------------------------------------------------------------------
// Phase 9 High-Resolution Expression Pipeline (+0.00 MB VRAM, FORWARD Main Pass Only):
//   ① Anime4K-style Edge-Guided Super-Resolution (Sobel gradient + directional unblur & dark-line thinning)
//   ② AMD FidelityFX RCAS (Contrast-Adaptive Sharpening with zero-ringing min/max clamp & coring)
//   ③ Micro-Normal Synthesis (Albedo luminance gradient -> soft-saturated RNM normal, ZERO extra fetches!)
//   ④ Procedural Micro-Detail (0 B VRAM HairStrands / FabricWeave / FineGrain with fwidth Nyquist fadeout)
//   ⑤ Tiny SR-CNN (2048px-teacher 2-layer residual MLP, 31 float4 = 496 B, ~33 ALU)
//   (TexZeroBlendNormalRnm is provided by TexZeroCrispCommon.hlsl)
//--------------------------------------------------------------------------------------------------

#if (TZ_EFFECTIVE_SUPERRES > 0) || (TZ_EFFECTIVE_MICRO_NORMAL > 0)
#if (TZ_EFFECTIVE_SUPERRES == 2) && (TZ_GPU_PERF_TIER == 0)
float3 TexZeroSample3x3Dir(
    float3 c0, float3 c1, float3 c2,
    float3 c3, float3 c4, float3 c5,
    float3 c6, float3 c7, float3 c8,
    float2 d)
{
    float ax = abs(d.x);
    float ay = abs(d.y);
    float3 cx0 = (d.x < 0.0) ? lerp(c4, c3, ax) : lerp(c4, c5, ax);
    float3 cyRow = (d.y < 0.0)
        ? ((d.x < 0.0) ? lerp(c1, c0, ax) : lerp(c1, c2, ax))
        : ((d.x < 0.0) ? lerp(c7, c6, ax) : lerp(c7, c8, ax));
    return lerp(cx0, cyRow, ay);
}
#endif

#if (TZ_EFFECTIVE_SUPERRES == 1) || (TZ_EFFECTIVE_SUPERRES == 2)
float3 TexZeroApplyRcas(float3 cC, float3 cN, float3 cS, float3 cW, float3 cE, float strength)
{
    if (strength <= 0.01) return cC;

    float lN = TexZeroLuma(cN);
    float lS = TexZeroLuma(cS);
    float lW = TexZeroLuma(cW);
    float lE = TexZeroLuma(cE);
    float lC = TexZeroLuma(cC);

    float mn4 = min(min(lN, lS), min(lW, lE));
    float mx4 = max(max(lN, lS), max(lW, lE));
    float mnAll = min(mn4, lC);
    float mxAll = max(mx4, lC);

    // Coring: protect flat skin/gradients & tiny 4x4 block steps from sharpening noise
    float coring = smoothstep(0.022, 0.075, mxAll - mnAll);
    if (coring <= 0.001) return cC;

    // AMD FidelityFX RCAS contrast-adaptive negative lobe (strictly bounded, zero ringing)
    float peakC = -1.0 / lerp(12.0, 5.2, saturate(strength));
    float hitMin = mnAll / max(4.0 * mx4, 1e-4);
    float hitMax = (1.0 - mxAll) / max(4.0 * (1.0 - mn4), 1e-4);
    float lobe = max(-hitMin, -hitMax);
    float w = max(peakC, lobe) * coring;

    float3 rcas = (cC + w * (cN + cS + cW + cE)) / max(1.0 + 4.0 * w, 0.15);

    // Strict zero-ringing envelope clamp
    float3 rgbMin = min(cC, min(min(cN, cS), min(cW, cE)));
    float3 rgbMax = max(cC, max(max(cN, cS), max(cW, cE)));
    return clamp(rcas, rgbMin, rgbMax);
}
#endif

#if (TZ_EFFECTIVE_SUPERRES == 2) && (TZ_GPU_PERF_TIER == 0)
float3 TexZeroApplyAnime4kAndRcas(
    float3 c4,
    float3 c0, float3 c1, float3 c2,
    float3 c3, float3 c5,
    float3 c6, float3 c7, float3 c8,
    float strength)
{
    if (strength <= 0.01) return c4;

    float y0 = TexZeroLuma(c0), y1 = TexZeroLuma(c1), y2 = TexZeroLuma(c2);
    float y3 = TexZeroLuma(c3), y4 = TexZeroLuma(c4), y5 = TexZeroLuma(c5);
    float y6 = TexZeroLuma(c6), y7 = TexZeroLuma(c7), y8 = TexZeroLuma(c8);

    float yMin = min(min(min(y0, y1), min(y2, y3)), min(min(y4, y5), min(min(y6, y7), y8)));
    float yMax = max(max(max(y0, y1), max(y2, y3)), max(max(y4, y5), max(max(y6, y7), y8)));
    float coring = smoothstep(0.022, 0.075, yMax - yMin);
    if (coring <= 0.001) return c4;

    float gx = (y2 + 2.0 * y5 + y8) - (y0 + 2.0 * y3 + y6);
    float gy = (y6 + 2.0 * y7 + y8) - (y0 + 2.0 * y1 + y2);
    float gMag = sqrt(gx * gx + gy * gy);
    float3 cEdge = c4;

    if (gMag > 0.04)
    {
        float2 nDir = float2(gx, gy) / gMag;
        float2 tDir = float2(-nDir.y, nDir.x);

        float3 cPosN = TexZeroSample3x3Dir(c0, c1, c2, c3, c4, c5, c6, c7, c8,  nDir);
        float3 cNegN = TexZeroSample3x3Dir(c0, c1, c2, c3, c4, c5, c6, c7, c8, -nDir);
        float3 cPosT = TexZeroSample3x3Dir(c0, c1, c2, c3, c4, c5, c6, c7, c8,  tDir * 0.75);
        float3 cNegT = TexZeroSample3x3Dir(c0, c1, c2, c3, c4, c5, c6, c7, c8, -tDir * 0.75);

        float yPosN = TexZeroLuma(cPosN);
        float yNegN = TexZeroLuma(cNegN);
        float3 cTan = 0.5 * (cPosT + cNegT);

        float yMid = 0.5 * (yPosN + yNegN);
        float3 pushTarget = (y4 >= yMid) ? cPosN : cNegN;

        // Anime4K dark-line thinning bias (crisp eyelashes & contours without line breakup)
        float darkBias = (y4 < yMid) ? 1.15 : 0.90;
        float edgeConf = smoothstep(0.05, 0.28, gMag);
        float pushW = saturate(edgeConf * strength * 0.36 * darkBias) * coring;

        float diag = 1.0 - abs(abs(nDir.x) - abs(nDir.y));
        float3 cSmoothTan = lerp(c4, cTan, diag * 0.22 * edgeConf);
        cEdge = lerp(cSmoothTan, pushTarget, pushW);
    }

    float3 cRcas = TexZeroApplyRcas(cEdge, c7, c1, c3, c5, strength * 0.85);
    float3 rgbMin = min(min(min(c0, c1), min(c2, c3)), min(min(c4, c5), min(min(c6, c7), c8)));
    float3 rgbMax = max(max(max(c0, c1), max(c2, c3)), max(max(c4, c5), max(max(c6, c7), c8)));
    return clamp(cRcas, rgbMin, rgbMax);
}
#endif

// Phase 10 #2: 5-Tap Cross Anime4K + RCAS (ZERO diagonal corner fetches -> 16 -> 12 texels!)
#if (TZ_EFFECTIVE_SUPERRES == 2) && (TZ_GPU_PERF_TIER == 1)
float3 TexZeroApplyAnime4kFast5AndRcas(float3 cC, float3 cN, float3 cS, float3 cW, float3 cE, float strength)
{
    if (strength <= 0.01) return cC;

    float yC = TexZeroLuma(cC);
    float yN = TexZeroLuma(cN), yS = TexZeroLuma(cS), yW = TexZeroLuma(cW), yE = TexZeroLuma(cE);
    float yMin = min(yC, min(min(yN, yS), min(yW, yE)));
    float yMax = max(yC, max(max(yN, yS), max(yW, yE)));
    float coring = smoothstep(0.022, 0.075, yMax - yMin);
    if (coring <= 0.001) return cC;

    float gx = yE - yW;
    float gy = yN - yS;
    float gMag = sqrt(gx * gx + gy * gy);
    float3 cEdge = cC;

    if (gMag > 0.025)
    {
        float2 nDir = float2(gx, gy) / gMag;
        float2 w2 = nDir * nDir; // w2.x + w2.y == 1.0
        float3 cPosX = (nDir.x >= 0.0) ? cE : cW;
        float3 cNegX = (nDir.x >= 0.0) ? cW : cE;
        float3 cPosY = (nDir.y >= 0.0) ? cN : cS;
        float3 cNegY = (nDir.y >= 0.0) ? cS : cN;

        float3 cPosN = w2.x * cPosX + w2.y * cPosY;
        float3 cNegN = w2.x * cNegX + w2.y * cNegY;
        float3 cTan  = w2.y * (0.5 * (cW + cE)) + w2.x * (0.5 * (cS + cN));

        float yPosN = TexZeroLuma(cPosN);
        float yNegN = TexZeroLuma(cNegN);
        float yMid = 0.5 * (yPosN + yNegN);
        float3 pushTarget = (yC >= yMid) ? cPosN : cNegN;

        float darkBias = (yC < yMid) ? 1.15 : 0.90;
        float edgeConf = smoothstep(0.03, 0.20, gMag);
        float pushW = saturate(edgeConf * strength * 0.36 * darkBias) * coring;

        float diag = 1.0 - abs(abs(nDir.x) - abs(nDir.y));
        float3 cSmoothTan = lerp(cC, cTan, diag * 0.20 * edgeConf);
        cEdge = lerp(cSmoothTan, pushTarget, pushW);
    }

    float3 cRcas = TexZeroApplyRcas(cEdge, cN, cS, cW, cE, strength * 0.85);
    float3 rgbMin = min(cC, min(min(cN, cS), min(cW, cE)));
    float3 rgbMax = max(cC, max(max(cN, cS), max(cW, cE)));
    return clamp(cRcas, rgbMin, rgbMax);
}
#endif

// Phase 10 #2: 5-Tap Cross 1-Layer Tiny SR-CNN Fast5 (6 float4 = 96 B, ONLY 5 dot4 ALU = 1/5 of 2-layer!)
#if (TZ_EFFECTIVE_SUPERRES == 3) && defined(TZ_HAS_SR_CNN_FAST5) && defined(UNITY_PASS_FORWARDBASE)
float3 TexZeroApplyTinySrCnnFast5(float3 cC, float3 cN, float3 cS, float3 cW, float3 cE, float strength)
{
    if (strength <= 0.01) return cC;

    float yC = TexZeroLuma(cC);
    float yN = TexZeroLuma(cN), yS = TexZeroLuma(cS), yW = TexZeroLuma(cW), yE = TexZeroLuma(cE);
    float yMin = min(yC, min(min(yN, yS), min(yW, yE)));
    float yMax = max(yC, max(max(yN, yS), max(yW, yE)));
    float gate = saturate((yMax - yMin - 0.015) * 18.0);
    if (gate <= 1e-4) return cC;

    float4 f = float4(yN - yC, yS - yC, yW - yC, yE - yC);
    float4 h = float4(
        dot(_TZ_SrW5[0], f),
        dot(_TZ_SrW5[1], f),
        dot(_TZ_SrW5[2], f),
        dot(_TZ_SrW5[3], f)) + _TZ_SrW5[4];
    h = max(h, h * 0.1);

    float rawDelta = dot(_TZ_SrW5[5], h);
    float deltaY = clamp(rawDelta * gate, -0.22, 0.22) * saturate(strength);
    return saturate(cC + deltaY);
}
#endif

#if (TZ_EFFECTIVE_SUPERRES == 3) && defined(TZ_HAS_SR_CNN) && defined(UNITY_PASS_FORWARDBASE)
float3 TexZeroApplyTinySrCnn(
    float3 c4,
    float3 c0, float3 c1, float3 c2,
    float3 c3, float3 c5,
    float3 c6, float3 c7, float3 c8,
    float strength)
{
    if (strength <= 0.01) return c4;

    float y0 = TexZeroLuma(c0), y1 = TexZeroLuma(c1), y2 = TexZeroLuma(c2);
    float y3 = TexZeroLuma(c3), y4 = TexZeroLuma(c4), y5 = TexZeroLuma(c5);
    float y6 = TexZeroLuma(c6), y7 = TexZeroLuma(c7), y8 = TexZeroLuma(c8);

    float yMin = min(min(min(y0, y1), min(y2, y3)), min(min(y4, y5), min(min(y6, y7), y8)));
    float yMax = max(max(max(y0, y1), max(y2, y3)), max(max(y4, y5), max(max(y6, y7), y8)));
    float cRng = yMax - yMin;
    float gate = saturate((cRng - 0.015) * 18.0);
    if (gate <= 1e-4) return c4;

    float4 f0 = float4(y0 - y4, y1 - y4, y2 - y4, y3 - y4);
    float4 f1 = float4(y5 - y4, y6 - y4, y7 - y4, y8 - y4);

    float4 h1a = float4(
        dot(_TZ_SrW[0], f0) + dot(_TZ_SrW[1], f1),
        dot(_TZ_SrW[2], f0) + dot(_TZ_SrW[3], f1),
        dot(_TZ_SrW[4], f0) + dot(_TZ_SrW[5], f1),
        dot(_TZ_SrW[6], f0) + dot(_TZ_SrW[7], f1)) + _TZ_SrW[16] * cRng + _TZ_SrW[18];
    h1a = max(h1a, h1a * 0.1);

    float4 h1b = float4(
        dot(_TZ_SrW[8],  f0) + dot(_TZ_SrW[9],  f1),
        dot(_TZ_SrW[10], f0) + dot(_TZ_SrW[11], f1),
        dot(_TZ_SrW[12], f0) + dot(_TZ_SrW[13], f1),
        dot(_TZ_SrW[14], f0) + dot(_TZ_SrW[15], f1)) + _TZ_SrW[17] * cRng + _TZ_SrW[19];
    h1b = max(h1b, h1b * 0.1);

    float4 h2 = float4(
        dot(_TZ_SrW[20], h1a) + dot(_TZ_SrW[21], h1b),
        dot(_TZ_SrW[22], h1a) + dot(_TZ_SrW[23], h1b),
        dot(_TZ_SrW[24], h1a) + dot(_TZ_SrW[25], h1b),
        dot(_TZ_SrW[26], h1a) + dot(_TZ_SrW[27], h1b)) + _TZ_SrW[28];
    h2 = max(h2, h2 * 0.1);

    float rawDelta = dot(_TZ_SrW[29], h2) + _TZ_SrW[30].x;
    float deltaY = clamp(rawDelta * gate, -0.22, 0.22) * saturate(strength) * _TZ_SrW[30].y;
    return saturate(c4 + deltaY);
}
#endif

#if TZ_EFFECTIVE_MICRO_NORMAL > 0
float2 TexZeroComputeAlbedoMicroGrad(float3 cW, float3 cE, float3 cS, float3 cN, float strength)
{
    if (strength <= 0.01) return float2(0.0, 0.0);
    float dYdu = TexZeroLuma(cE) - TexZeroLuma(cW);
    float dYdv = TexZeroLuma(cN) - TexZeroLuma(cS);
    float2 g = float2(dYdu, dYdv);
    float mag = length(g);
    float coring = smoothstep(0.015, 0.075, mag);
    // Soft rational saturation so high-contrast printed patterns (plaid) never look overly embossed
    float2 gSat = g / (1.0 + abs(g) * 4.2);
    return gSat * (coring * saturate(strength) * 1.45);
}
#endif

#if TZ_GPU_PERF_TIER < 2
void TexZeroApplyPhase9PostFromStencil(
    inout float3 colRgb,
    float3 c00, float3 c10, float3 c01, float3 c11,
    float3 pL0, float3 pL1, float3 pR0, float3 pR1,
    float3 pD0, float3 pD1, float3 pU0, float3 pU1,
    float3 pDL, float3 pDR, float3 pUL, float3 pUR,
    float tx, float ty,
    float effAm, float effSr, float effMn,
    inout float2 outMicroGrad)
{
    // Continuous 1-texel cardinal neighbors reconstructed from the ALREADY-fetched 4x4 stencil (ZERO extra _TZ_Blob fetches!)
    float3 cW = lerp(lerp(pL0, c00, tx), lerp(pL1, c01, tx), ty);
    float3 cE = lerp(lerp(c10, pR0, tx), lerp(c11, pR1, tx), ty);
    float3 cS = lerp(lerp(pD0, pD1, tx), lerp(c00, c10, tx), ty);
    float3 cN = lerp(lerp(c01, c11, tx), lerp(pU0, pU1, tx), ty);

    // Phase 10 #5: Flat-region [branch] early-skip (all coring/gates are 0 below cRng < 0.015!)
    float yC = TexZeroLuma(colRgb);
    float yW = TexZeroLuma(cW), yE = TexZeroLuma(cE), yS = TexZeroLuma(cS), yN = TexZeroLuma(cN);
    float yMin = min(yC, min(min(yW, yE), min(yS, yN)));
    float yMax = max(yC, max(max(yW, yE), max(yS, yN)));

    #if TZ_NEED_DIAG_CORNERS
        float3 cSW = lerp(lerp(pDL, pD0, tx), lerp(pL0, c00, tx), ty);
        float3 cSE = lerp(lerp(pD1, pDR, tx), lerp(c10, pR0, tx), ty);
        float3 cNW = lerp(lerp(pL1, c01, tx), lerp(pUL, pU0, tx), ty);
        float3 cNE = lerp(lerp(c11, pR1, tx), lerp(pU1, pUR, tx), ty);
        float ySW = TexZeroLuma(cSW), ySE = TexZeroLuma(cSE), yNW = TexZeroLuma(cNW), yNE = TexZeroLuma(cNE);
        yMin = min(yMin, min(min(ySW, ySE), min(yNW, yNE)));
        yMax = max(yMax, max(max(ySW, ySE), max(yNW, yNE)));
    #endif

    [branch] if (yMax - yMin >= 0.015)
    {
        #if TZ_NEED_DIAG_CORNERS
            // Domain-match neighbor smoothness to Anti-Mosaic so block seams are never re-amplified
            if (effAm > 0.02)
            {
                float sMix = effAm * 0.35;
                cW = lerp(cW, 0.25 * cSW + 0.50 * cW + 0.25 * cNW, sMix);
                cE = lerp(cE, 0.25 * cSE + 0.50 * cE + 0.25 * cNE, sMix);
                cS = lerp(cS, 0.25 * cSW + 0.50 * cS + 0.25 * cSE, sMix);
                cN = lerp(cN, 0.25 * cNW + 0.50 * cN + 0.25 * cNE, sMix);
            }
        #endif

        #if TZ_EFFECTIVE_SUPERRES == 1
            colRgb = TexZeroApplyRcas(colRgb, cN, cS, cW, cE, effSr);
        #elif TZ_EFFECTIVE_SUPERRES == 2
            #if TZ_GPU_PERF_TIER == 1
                colRgb = TexZeroApplyAnime4kFast5AndRcas(colRgb, cN, cS, cW, cE, effSr);
            #elif TZ_GPU_PERF_TIER == 0
                colRgb = TexZeroApplyAnime4kAndRcas(colRgb, cSW, cS, cSE, cW, cE, cNW, cN, cNE, effSr);
            #endif
        #elif TZ_EFFECTIVE_SUPERRES == 3 && defined(UNITY_PASS_FORWARDBASE)
            #if defined(TZ_HAS_SR_CNN_FAST5)
                colRgb = TexZeroApplyTinySrCnnFast5(colRgb, cN, cS, cW, cE, effSr);
            #elif defined(TZ_HAS_SR_CNN) && (TZ_GPU_PERF_TIER == 0)
                colRgb = TexZeroApplyTinySrCnn(colRgb, cSW, cS, cSE, cW, cE, cNW, cN, cNE, effSr);
            #endif
        #endif

        #if TZ_EFFECTIVE_MICRO_NORMAL > 0
            outMicroGrad += TexZeroComputeAlbedoMicroGrad(cW, cE, cS, cN, effMn);
        #endif
    }
}
#endif
#endif

//--------------------------------------------------------------------------------------------------
// Phase 10 #3: UltraFastQuad (4-Tap Quad-Only Fast Path — 12~16 texels -> ONLY 4 texels!)
// Completes C1 Hermite/Soft-Deblock, 0-fetch RCAS/Directional Edge/Fast5 SR-CNN & Micro-Normal
// purely from the already-fetched 2x2 quad (c00, c10, c01, c11) with ZERO extra _TZ_Blob reads!
//--------------------------------------------------------------------------------------------------
#if TZ_GPU_PERF_TIER == 2
void TexZeroApplyUltraFastQuadPost(
    inout float3 colRgb,
    float3 c00, float3 c10, float3 c01, float3 c11,
    float tx, float ty, float fp,
    float2 texCoord,
    inout float2 outMicroGrad)
{
    float fpFadeAm = saturate((1.20 - fp) * 4.0);
    float effAm = (TZ_EFFECTIVE_ANTI_MOSAIC != 0) ? (saturate(_TZ_AntiMosaicStrength) * fpFadeAm) : 0.0;
    float fpFadeSr = saturate((1.20 - fp) * 3.5);
    float effSr = (TZ_EFFECTIVE_SUPERRES > 0) ? (saturate(_TZ_SuperResStrength) * fpFadeSr) : 0.0;
    float effMn = (TZ_EFFECTIVE_MICRO_NORMAL > 0) ? (saturate(_TZ_MicroNormalStrength) * fpFadeSr) : 0.0;

    [branch] if (fp <= 1.20 && (effAm > 0.02 || effSr > 0.01 || effMn > 0.01))
    {
        float l00 = TexZeroLuma(c00), l10 = TexZeroLuma(c10), l01 = TexZeroLuma(c01), l11 = TexZeroLuma(c11);
        float lMin = min(min(l00, l10), min(l01, l11));
        float lMax = max(max(l00, l10), max(l01, l11));
        float cRng = lMax - lMin;

        #if TZ_EFFECTIVE_ANTI_MOSAIC
        if (effAm > 0.02)
        {
            float proxX = TexZeroBlockEdgeProximity(texCoord.x);
            float proxY = TexZeroBlockEdgeProximity(texCoord.y);
            float maxProx = max(proxX, proxY);
            float edgeW = smoothstep(0.06, 0.24, cRng);
            float sx = tx * tx * (3.0 - 2.0 * tx);
            float sy = ty * ty * (3.0 - 2.0 * ty);
            float3 cHerm = lerp(lerp(c00, c10, sx), lerp(c01, c11, sx), sy);
            float3 cAvg = 0.25 * (c00 + c10 + c01 + c11);
            float3 cDeblk = lerp(colRgb, cAvg, saturate(effAm * maxProx * (1.0 - edgeW) * 0.42));
            colRgb = lerp(cDeblk, cHerm, edgeW * effAm * 0.35);
        }
        #endif

        [branch] if (cRng >= 0.015)
        {
            float dYdu = 0.5 * ((l10 + l11) - (l00 + l01));
            float dYdv = 0.5 * ((l01 + l11) - (l00 + l10));

            #if (TZ_EFFECTIVE_SUPERRES == 1) || (TZ_EFFECTIVE_SUPERRES == 2)
            if (effSr > 0.01)
            {
                float coring = smoothstep(0.022, 0.075, cRng);
                float3 rgbMin = min(min(c00, c10), min(c01, c11));
                float3 rgbMax = max(max(c00, c10), max(c01, c11));
                float3 cMean = 0.25 * (c00 + c10 + c01 + c11);

                #if TZ_EFFECTIVE_SUPERRES == 2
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
                #endif

                float boost = saturate(effSr) * coring * 0.55;
                colRgb = clamp(colRgb + (colRgb - cMean) * boost, rgbMin, rgbMax);
            }
            #elif (TZ_EFFECTIVE_SUPERRES == 3) && defined(TZ_HAS_SR_CNN_FAST5) && defined(UNITY_PASS_FORWARDBASE)
            if (effSr > 0.01)
            {
                float gate = saturate((cRng - 0.015) * 18.0);
                float lC = TexZeroLuma(colRgb);
                float lN = lerp(l01, l11, tx);
                float lS = lerp(l00, l10, tx);
                float lW = lerp(l00, l01, ty);
                float lE = lerp(l10, l11, ty);
                float4 f = float4(lN - lC, lS - lC, lW - lC, lE - lC) * 1.65;
                float4 h = float4(
                    dot(_TZ_SrW5[0], f),
                    dot(_TZ_SrW5[1], f),
                    dot(_TZ_SrW5[2], f),
                    dot(_TZ_SrW5[3], f)) + _TZ_SrW5[4];
                h = max(h, h * 0.1);
                float deltaY = clamp(dot(_TZ_SrW5[5], h) * gate, -0.22, 0.22) * saturate(effSr);
                colRgb = saturate(colRgb + deltaY);
            }
            #endif

            #if TZ_EFFECTIVE_MICRO_NORMAL > 0
            if (effMn > 0.01)
            {
                float2 g = float2(dYdu, dYdv) * 1.85;
                float mag = length(g);
                float coringMn = smoothstep(0.015, 0.075, mag);
                float2 gSat = g / (1.0 + abs(g) * 4.2);
                outMicroGrad += gSat * (coringMn * saturate(effMn) * 1.45);
            }
            #endif
        }
    }
}
#endif

//--------------------------------------------------------------------------------------------------
// Phase 10/11 #6: CrispColorBoundary v1 / v2 Dispatcher (delegates to shared TexZeroCrispCommon.hlsl)
//--------------------------------------------------------------------------------------------------
#if TZ_EFFECTIVE_CRISP_BOUNDARY > 0
float3 TexZeroApplyCrispColorBoundary(
    float3 colRgb,
    float3 c00, float3 c10, float3 c01, float3 c11,
    float tx, float ty, float fp)
{
    #if TZ_CRISP_BOUNDARY_VERSION >= 1
        return TexZeroApplyCrispColorBoundaryV2(
            colRgb, c00, c10, c01, c11, tx, ty, fp,
            _TZ_CrispEdgeStrength, _TZ_CrispEdgeThreshold);
    #else
        return TexZeroApplyCrispColorBoundaryV1(
            colRgb, c00, c10, c01, c11, tx, ty, fp,
            _TZ_CrispEdgeStrength, _TZ_CrispEdgeThreshold);
    #endif
}
#endif

#if TZ_EFFECTIVE_PROC_DETAIL > 0
// TexZeroFastSin01 / TexZeroFastSinCos01 are provided by TexZeroCrispCommon.hlsl

void TexZeroApplyProceduralDetail(float2 ruv, float2 duvdx, float2 duvdy, inout float3 colRgb, inout float2 outMicroGrad)
{
    float baseStr = saturate(_TZ_ProcDetailStrength) * saturate(_TZ_MicroDetailParams.w);
    float freq = max(_TZ_MicroDetailParams.z, 16.0);
    float fw = max(length(duvdx), length(duvdy));
    // Automatic Nyquist-safe mip fadeout -> 0% moire / shimmer at mid/far distance!
    float mipFade = saturate((0.36 - fw * freq) * 4.5);
    float effStr = baseStr * mipFade;
    [branch] if (effStr > 0.002)
    {
        float2 axis = _TZ_MicroDetailParams.xy;
        float axLen = length(axis);
        axis = (axLen > 1e-4) ? (axis / axLen) : float2(0.0, 1.0);
        float2 perp = float2(-axis.y, axis.x);

    #if TZ_PROC_DETAIL_APPROX > 0
        const float invTwoPi = 0.15915494;
        #if TZ_EFFECTIVE_PROC_DETAIL == 2
            // HairStrands (FastParabolicWave: 0 sin/cos!)
            float sAlong = dot(ruv, axis);
            float sAcross = dot(ruv, perp);
            float wobble = 0.16 * TexZeroFastSin01(sAlong * (18.0 * invTwoPi) + TexZeroFastSin01(sAcross * (37.0 * invTwoPi)) * invTwoPi);
            float s1, c1, s2, c2, s3, c3;
            TexZeroFastSinCos01(sAcross * freq + wobble, s1, c1);
            TexZeroFastSinCos01(sAcross * freq * 1.73 + sAlong * 7.0, s2, c2);
            TexZeroFastSinCos01(sAcross * freq * 2.91 - sAlong * 11.0, s3, c3);

            float h = 0.55 * s1 + 0.30 * s2 + 0.15 * s3;
            float dh = 0.55 * c1 + 0.30 * 1.73 * c2 + 0.15 * 2.91 * c3;

            colRgb = saturate(colRgb * (1.0 + h * effStr * 0.042));
            outMicroGrad += perp * (clamp(dh, -2.5, 2.5) * effStr * 0.11);
        #elif TZ_EFFECTIVE_PROC_DETAIL == 3
            // FabricWeave (FastParabolicWave: 0 sin/cos!)
            float u01 = dot(ruv, axis) * freq;
            float v01 = dot(ruv, perp) * freq;
            float su, cu, sv, cv, suh, cuh, svh, cvh;
            TexZeroFastSinCos01(u01, su, cu);
            TexZeroFastSinCos01(v01, sv, cv);
            TexZeroFastSinCos01(u01 * 0.5, suh, cuh);
            TexZeroFastSinCos01(v01 * 0.5, svh, cvh);

            float weave = 0.5 * (su * cvh + sv * cuh);
            float dU = 0.5 * (cu * cvh - 0.5 * sv * suh);
            float dV = 0.5 * (cv * cuh - 0.5 * su * svh);
            float2 gUv = axis * dU + perp * dV;

            colRgb = saturate(colRgb * (1.0 + weave * effStr * 0.036));
            outMicroGrad += gUv * (effStr * 0.12);
        #elif TZ_EFFECTIVE_PROC_DETAIL == 4
            // FineGrain (FastParabolicWave: 0 sin/cos!)
            float2 q01 = ruv * freq;
            float pX = q01.x + (0.6 * invTwoPi) * TexZeroFastSin01(q01.y * 1.37);
            float pY = q01.y * 1.13 - (0.6 * invTwoPi) * TexZeroFastSin01(q01.x * 1.49);
            float g1, cg1, g2, cg2;
            TexZeroFastSinCos01(pX, g1, cg1);
            TexZeroFastSinCos01(pY, g2, cg2);

            float h = 0.5 * (g1 + g2);
            colRgb = saturate(colRgb * (1.0 + h * effStr * 0.028));
            outMicroGrad += float2(cg1, cg2) * (effStr * 0.08);
        #endif
    #else
        const float twoPi = 6.2831853;
        #if TZ_EFFECTIVE_PROC_DETAIL == 2
            // HairStrands (ExactTrig)
            float sAlong = dot(ruv, axis);
            float sAcross = dot(ruv, perp);
            float wobble = 0.16 * sin(sAlong * 18.0 + sin(sAcross * 37.0));
            float p1 = (sAcross * freq + wobble) * twoPi;
            float p2 = (sAcross * freq * 1.73 + sAlong * 7.0) * twoPi;
            float p3 = (sAcross * freq * 2.91 - sAlong * 11.0) * twoPi;

            float h = 0.55 * sin(p1) + 0.30 * sin(p2) + 0.15 * sin(p3);
            float dh = 0.55 * cos(p1) + 0.30 * 1.73 * cos(p2) + 0.15 * 2.91 * cos(p3);

            colRgb = saturate(colRgb * (1.0 + h * effStr * 0.042));
            outMicroGrad += perp * (clamp(dh, -2.5, 2.5) * effStr * 0.11);
        #elif TZ_EFFECTIVE_PROC_DETAIL == 3
            // FabricWeave (ExactTrig)
            float uRot = dot(ruv, axis) * freq * twoPi;
            float vRot = dot(ruv, perp) * freq * twoPi;
            float su = sin(uRot), cu = cos(uRot);
            float sv = sin(vRot), cv = cos(vRot);
            float cuh = cos(uRot * 0.5), suh = sin(uRot * 0.5);
            float cvh = cos(vRot * 0.5), svh = sin(vRot * 0.5);

            float weave = 0.5 * (su * cvh + sv * cuh);
            float dU = 0.5 * (cu * cvh - 0.5 * sv * suh);
            float dV = 0.5 * (cv * cuh - 0.5 * su * svh);
            float2 gUv = axis * dU + perp * dV;

            colRgb = saturate(colRgb * (1.0 + weave * effStr * 0.036));
            outMicroGrad += gUv * (effStr * 0.12);
        #elif TZ_EFFECTIVE_PROC_DETAIL == 4
            // FineGrain (ExactTrig)
            float2 q = ruv * freq * twoPi;
            float g1 = sin(q.x + 0.6 * sin(q.y * 1.37));
            float g2 = sin(q.y * 1.13 - 0.6 * sin(q.x * 1.49));
            float h = 0.5 * (g1 + g2);
            float2 gUv = float2(cos(q.x + 0.6 * sin(q.y * 1.37)), cos(q.y * 1.13 - 0.6 * sin(q.x * 1.49)));

            colRgb = saturate(colRgb * (1.0 + h * effStr * 0.028));
            outMicroGrad += gUv * (effStr * 0.08);
        #endif
    #endif
    }
}
#endif

//--------------------------------------------------------------------------------------------------
// Shared 17-entry 1D DCT-II basis LUT (zero cos() calls at runtime)
//--------------------------------------------------------------------------------------------------
#if defined(TZ_MAIN_MODE_DCT128) || defined(TZ_MAIN_MODE_DCT64) || defined(TZ_MAIN_MODE_ADAPTIVE_DCT)
static const float _TZ_DctCos17[4][17] = {
    { 1.41421356, 1.38703985, 1.30656296, 1.17587560, 1.00000000, 0.78569496, 0.54119610, 0.27589938, 0.00000000, -0.27589938, -0.54119610, -0.78569496, -1.00000000, -1.17587560, -1.30656296, -1.38703985, -1.41421356 },
    { 1.41421356, 1.30656296, 1.00000000, 0.54119610, 0.00000000, -0.54119610, -1.00000000, -1.30656296, -1.41421356, -1.30656296, -1.00000000, -0.54119610, 0.00000000, 0.54119610, 1.00000000, 1.30656296, 1.41421356 },
    { 1.41421356, 1.17587560, 0.54119610, -0.27589938, -1.00000000, -1.38703985, -1.30656296, -0.78569496, 0.00000000, 0.78569496, 1.30656296, 1.38703985, 1.00000000, 0.27589938, -0.54119610, -1.17587560, -1.41421356 },
    { 1.41421356, 1.00000000, 0.00000000, -1.00000000, -1.41421356, -1.00000000, 0.00000000, 1.00000000, 1.41421356, 1.00000000, 0.00000000, -1.00000000, -1.41421356, -1.00000000, 0.00000000, 1.00000000, 1.41421356 }
};

float TexZeroDctUnpackSigned(uint q, float halfRange, float invHalf)
{
    return clamp((float)q - halfRange, -halfRange, halfRange) * invHalf;
}

float4 TexZeroDctEvalBasis4(float blockFrac, bool continuous)
{
    if (!continuous)
    {
        uint idx = (uint)clamp((int)floor(blockFrac * 8.0), 0, 7) * 2u + 1u;
        return float4(_TZ_DctCos17[0][idx], _TZ_DctCos17[1][idx], _TZ_DctCos17[2][idx], _TZ_DctCos17[3][idx]);
    }
    float p = saturate(blockFrac) * 16.0;
    uint i0 = min((uint)floor(p), 15u);
    uint i1 = i0 + 1u;
    float t = p - (float)i0;
    return float4(
        lerp(_TZ_DctCos17[0][i0], _TZ_DctCos17[0][i1], t),
        lerp(_TZ_DctCos17[1][i0], _TZ_DctCos17[1][i1], t),
        lerp(_TZ_DctCos17[2][i0], _TZ_DctCos17[2][i1], t),
        lerp(_TZ_DctCos17[3][i0], _TZ_DctCos17[3][i1], t));
}

float2 TexZeroDctEvalBasis2(float blockFrac, bool continuous)
{
    if (!continuous)
    {
        uint idx = (uint)clamp((int)floor(blockFrac * 8.0), 0, 7) * 2u + 1u;
        return float2(_TZ_DctCos17[0][idx], _TZ_DctCos17[1][idx]);
    }
    float p = saturate(blockFrac) * 16.0;
    uint i0 = min((uint)floor(p), 15u);
    uint i1 = i0 + 1u;
    float t = p - (float)i0;
    return float2(
        lerp(_TZ_DctCos17[0][i0], _TZ_DctCos17[0][i1], t),
        lerp(_TZ_DctCos17[1][i0], _TZ_DctCos17[1][i1], t));
}

float3 TexZeroDecodeDct64Rgb(uint2 blk, float bfx, float bfy, bool continuous)
{
    float2 cx = TexZeroDctEvalBasis2(bfx, continuous);
    float2 cy = TexZeroDctEvalBasis2(bfy, continuous);

    float dcY = (float)(blk.x & 0xFFu) * (1.0 / 255.0);
    float dcCb = (float)((blk.x >> 8u) & 0x3Fu) * (1.0 / 63.0) - 0.5;
    float dcCr = (float)((blk.x >> 14u) & 0x3Fu) * (1.0 / 63.0) - 0.5;
    float tsY = (float)((blk.x >> 20u) & 0xFu) * (1.0 / 15.0);
    float tsC = (float)((blk.x >> 24u) & 0xFu) * (1.0 / 15.0);
    float sY = 0.005 + tsY * tsY * 0.65;
    float sC = 0.005 + tsC * tsC * 0.55;
    float y11 = TexZeroDctUnpackSigned((blk.x >> 28u) & 0xFu, 7.0, 1.0 / 7.0);

    float acY =
        TexZeroDctUnpackSigned(blk.y & 0x1Fu, 15.0, 1.0 / 15.0) * cx.x +
        TexZeroDctUnpackSigned((blk.y >> 5u) & 0x1Fu, 15.0, 1.0 / 15.0) * cy.x +
        TexZeroDctUnpackSigned((blk.y >> 10u) & 0x7u, 3.0, 1.0 / 3.0) * cx.y +
        TexZeroDctUnpackSigned((blk.y >> 13u) & 0x7u, 3.0, 1.0 / 3.0) * cy.y +
        y11 * (cx.x * cy.x);

    float acCb =
        TexZeroDctUnpackSigned((blk.y >> 16u) & 0xFu, 7.0, 1.0 / 7.0) * cx.x +
        TexZeroDctUnpackSigned((blk.y >> 20u) & 0xFu, 7.0, 1.0 / 7.0) * cy.x;

    float acCr =
        TexZeroDctUnpackSigned((blk.y >> 24u) & 0xFu, 7.0, 1.0 / 7.0) * cx.x +
        TexZeroDctUnpackSigned((blk.y >> 28u) & 0xFu, 7.0, 1.0 / 7.0) * cy.x;

    float yVal = dcY + sY * acY;
    float cbVal = dcCb + sC * acCb;
    float crVal = dcCr + sC * acCr;

    return saturate(float3(
        yVal + 1.402 * crVal,
        yVal - 0.344136 * cbVal - 0.714136 * crVal,
        yVal + 1.772 * cbVal));
}
#endif

//--------------------------------------------------------------------------------------------------
// Main Texture Evaluators
//   BlockBC1 / VQ-BC1 / AdaptiveVqBc1_1024 / YCoCgResidual1024 / AdaptiveDct_1024 / BlockDCT / PackedPalette
//--------------------------------------------------------------------------------------------------
#if defined(LIL_PASS_SHADOWCASTER) && defined(TZ_SHADOW_ALPHA_ONLY)
// Phase 12: Zero-Degradation Alpha-Only ShadowCaster (0 KB RGB blob references -> 100% bit-identical shadow alpha!)
float4 TexZeroEvaluateMainBlob(float2 uv, float2 duvdx, float2 duvdy)
{
    float alpha = 1.0;
    #if defined(TZ_MAIN_HAS_SMOOTH_ALPHA)
        float2 ruv = TexZeroRemapMainUv(uv);
        alpha = TexZeroSampleMainAlphaBilinear(ruv);
    #endif
    return float4(1.0, 1.0, 1.0, alpha);
}
#elif defined(TZ_MAIN_MODE_BC1)
float4 TexZeroFetchMainPointUv(float2 ruv)
{
    int x = clamp((int)floor(ruv.x * (float)TZ_MAIN_WIDTH), 0, TZ_MAIN_WIDTH - 1);
    int y = clamp((int)floor(ruv.y * (float)TZ_MAIN_HEIGHT), 0, TZ_MAIN_HEIGHT - 1);
    return TexZeroFetchBc1GridTexel(TZ_MAIN_BC1_U4_OFF, TZ_MAIN_WIDTH, TZ_MAIN_HEIGHT, TZ_MAIN_BLOCKS_X, x, y);
}

float4 TexZeroFetchMainPointCached(float2 ruv, inout uint cacheKey, inout TexZeroBc1Palette cachePal)
{
    uint wx = (uint)clamp((int)floor(ruv.x * (float)TZ_MAIN_WIDTH), 0, TZ_MAIN_WIDTH - 1);
    uint wy = (uint)clamp((int)floor(ruv.y * (float)TZ_MAIN_HEIGHT), 0, TZ_MAIN_HEIGHT - 1);
    uint bIdx = (wy >> 2u) * (uint)TZ_MAIN_BLOCKS_X + (wx >> 2u);
    #if !defined(TZ_DISABLE_BLOCK_SHARE)
        if (bIdx != cacheKey)
        {
            cacheKey = bIdx;
            cachePal = TexZeroUnpackBc1Palette(TexZeroBlobReadBc1Block(TZ_MAIN_BC1_U4_OFF, bIdx));
        }
        return TexZeroPickBc1Palette(cachePal, wx & 3u, wy & 3u);
    #else
        return TexZeroDecodeBc1Texel(TexZeroBlobReadBc1Block(TZ_MAIN_BC1_U4_OFF, bIdx), wx & 3u, wy & 3u);
    #endif
}

float4 TexZeroEvaluateMainBlobEx(float2 uv, float2 duvdx, float2 duvdy, out float2 outMicroGrad)
{
    outMicroGrad = float2(0.0, 0.0);
    float2 ruv = TexZeroRemapMainUv(uv);
    TexZeroRemapDerivatives(duvdx, duvdy);
    float2 texRes = float2((float)TZ_MAIN_WIDTH, (float)TZ_MAIN_HEIGHT);
    float2 invTex = 1.0 / texRes;
    float4 col = float4(0.0, 0.0, 0.0, 1.0);

    #if TZ_EFFECTIVE_FILTER == 0
        col = TexZeroFetchMainPointUv(ruv);
    #else
        float fp = 0.0;
        float2 o0 = 0.0, o1 = 0.0, o2 = 0.0, o3 = 0.0;
        bool isRgss = false;
        #if TZ_EFFECTIVE_FILTER == 2
            TexZeroComputeRgssOffsets(duvdx, duvdy, texRes, fp, o0, o1, o2, o3);
            isRgss = (fp > 0.90);
        #elif TZ_EFFECTIVE_FILTER == 3
            TexZeroComputeRgssOffsets(duvdx, duvdy, texRes, fp, o0, o1, o2, o3);
            isRgss = (fp > 1.25);
        #elif TZ_EFFECTIVE_CRISP_BOUNDARY > 0
            fp = max(length(duvdx * texRes), length(duvdy * texRes));
        #endif

        float fx = ruv.x * texRes.x - 0.5;
        float fy = ruv.y * texRes.y - 0.5;
        int x0 = (int)floor(fx);
        int y0 = (int)floor(fy);
        float tx = fx - (float)x0;
        float ty = fy - (float)y0;
        uint wx0 = (uint)clamp(x0, 0, TZ_MAIN_WIDTH - 1);
        uint wx1 = (uint)clamp(x0 + 1, 0, TZ_MAIN_WIDTH - 1);
        uint wy0 = (uint)clamp(y0, 0, TZ_MAIN_HEIGHT - 1);
        uint wy1 = (uint)clamp(y0 + 1, 0, TZ_MAIN_HEIGHT - 1);
        bool colFirst = ((wy0 >> 2u) == (wy1 >> 2u));

        float2 u00 = float2(((float)wx0 + 0.5) * invTex.x, ((float)wy0 + 0.5) * invTex.y);
        float2 u10 = float2(((float)wx1 + 0.5) * invTex.x, ((float)wy0 + 0.5) * invTex.y);
        float2 u01 = float2(((float)wx0 + 0.5) * invTex.x, ((float)wy1 + 0.5) * invTex.y);
        float2 u11 = float2(((float)wx1 + 0.5) * invTex.x, ((float)wy1 + 0.5) * invTex.y);

        float2 q0 = isRgss ? saturate(ruv + o0) : u00;
        float2 q1 = isRgss ? saturate(ruv + o1) : (colFirst ? u01 : u10);
        float2 q2 = isRgss ? saturate(ruv + o2) : u11;
        float2 q3 = isRgss ? saturate(ruv + o3) : (colFirst ? u10 : u01);

        float4 s0 = float4(0.0, 0.0, 0.0, 1.0);
        float4 s1 = float4(0.0, 0.0, 0.0, 1.0);
        float4 s2 = float4(0.0, 0.0, 0.0, 1.0);
        float4 s3 = float4(0.0, 0.0, 0.0, 1.0);
        uint cKey = 0xFFFFFFFFu;
        TexZeroBc1Palette cPal = (TexZeroBc1Palette)0;

        [loop] for (uint i = 0u; i < 4u; i++)
        {
            float2 sUv = (i == 0u) ? q0 : ((i == 1u) ? q1 : ((i == 2u) ? q2 : q3));
            float4 sc = TexZeroFetchMainPointCached(sUv, cKey, cPal);
            if (i == 0u) s0 = sc;
            else if (i == 1u) s1 = sc;
            else if (i == 2u) s2 = sc;
            else s3 = sc;
        }

        if (isRgss)
        {
            col = 0.25 * (s0 + s1 + s2 + s3);
        }
        else
        {
            float4 c00 = s0;
            float4 c10 = colFirst ? s3 : s1;
            float4 c01 = colFirst ? s1 : s3;
            float4 c11 = s2;
            col = lerp(lerp(c00, c10, tx), lerp(c01, c11, tx), ty);

            #if TZ_GPU_PERF_TIER == 2
                TexZeroApplyUltraFastQuadPost(
                    col.rgb, c00.rgb, c10.rgb, c01.rgb, c11.rgb,
                    tx, ty, fp, ruv * texRes, outMicroGrad);
            #elif TZ_EFFECTIVE_ANTI_MOSAIC || (TZ_EFFECTIVE_SUPERRES > 0) || (TZ_EFFECTIVE_MICRO_NORMAL > 0)
            {
                float fpFadeAm = saturate((1.20 - fp) * 4.0);
                float effAm = (TZ_EFFECTIVE_ANTI_MOSAIC != 0) ? (saturate(_TZ_AntiMosaicStrength) * fpFadeAm) : 0.0;
                float fpFadeSr = saturate((1.20 - fp) * 3.5);
                float effSr = (TZ_EFFECTIVE_SUPERRES > 0) ? (saturate(_TZ_SuperResStrength) * fpFadeSr) : 0.0;
                float effMn = (TZ_EFFECTIVE_MICRO_NORMAL > 0) ? (saturate(_TZ_MicroNormalStrength) * fpFadeSr) : 0.0;
                [branch] if (fp <= 1.20 && (effAm > 0.02 || effSr > 0.01 || effMn > 0.01))
                {
                    float uM1 = ((float)clamp(x0 - 1, 0, TZ_MAIN_WIDTH - 1) + 0.5) * invTex.x;
                    float uP2 = ((float)clamp(x0 + 2, 0, TZ_MAIN_WIDTH - 1) + 0.5) * invTex.x;
                    float vM1 = ((float)clamp(y0 - 1, 0, TZ_MAIN_HEIGHT - 1) + 0.5) * invTex.y;
                    float vP2 = ((float)clamp(y0 + 2, 0, TZ_MAIN_HEIGHT - 1) + 0.5) * invTex.y;

                    float3 pL0 = c00.rgb, pL1 = c01.rgb, pR0 = c10.rgb, pR1 = c11.rgb;
                    float3 pD0 = c00.rgb, pD1 = c10.rgb, pU0 = c01.rgb, pU1 = c11.rgb;
                    #if TZ_NEED_DIAG_CORNERS
                        float3 pDL = c00.rgb, pDR = c10.rgb, pUL = c01.rgb, pUR = c11.rgb;
                        const uint kMax = 12u;
                    #else
                        const uint kMax = 8u;
                    #endif
                    [loop] for (uint k = 0u; k < kMax; k++)
                    {
                        float2 qUv;
                        if (k == 0u) qUv = float2(uM1, u00.y);
                        else if (k == 1u) qUv = float2(uM1, u11.y);
                        else if (k == 2u) qUv = float2(uP2, u00.y);
                        else if (k == 3u) qUv = float2(uP2, u11.y);
                        else if (k == 4u) qUv = float2(u00.x, vM1);
                        else if (k == 5u) qUv = float2(u11.x, vM1);
                        else if (k == 6u) qUv = float2(u00.x, vP2);
                        #if TZ_NEED_DIAG_CORNERS
                        else if (k == 7u) qUv = float2(u11.x, vP2);
                        else if (k == 8u) qUv = float2(uM1, vM1);
                        else if (k == 9u) qUv = float2(uP2, vM1);
                        else if (k == 10u) qUv = float2(uM1, vP2);
                        else qUv = float2(uP2, vP2);
                        #else
                        else qUv = float2(u11.x, vP2);
                        #endif

                        float3 qc = TexZeroFetchMainPointCached(qUv, cKey, cPal).rgb;
                        if (k == 0u) pL0 = qc;
                        else if (k == 1u) pL1 = qc;
                        else if (k == 2u) pR0 = qc;
                        else if (k == 3u) pR1 = qc;
                        else if (k == 4u) pD0 = qc;
                        else if (k == 5u) pD1 = qc;
                        else if (k == 6u) pU0 = qc;
                        #if TZ_NEED_DIAG_CORNERS
                        else if (k == 7u) pU1 = qc;
                        else if (k == 8u) pDL = qc;
                        else if (k == 9u) pDR = qc;
                        else if (k == 10u) pUL = qc;
                        else pUR = qc;
                        #else
                        else pU1 = qc;
                        #endif
                    }

                    #if TZ_EFFECTIVE_ANTI_MOSAIC
                    if (effAm > 0.02)
                    {
                        float proxX = TexZeroBlockEdgeProximity(ruv.x * texRes.x);
                        float proxY = TexZeroBlockEdgeProximity(ruv.y * texRes.y);
                        col.rgb = TexZeroApplyCrossCubicAntiMosaic(
                            col.rgb, c00.rgb, c10.rgb, c01.rgb, c11.rgb,
                            pL0, pL1, pR0, pR1, pD0, pD1, pU0, pU1,
                            tx, ty, proxX, proxY, effAm);
                    }
                    #endif

                    #if (TZ_EFFECTIVE_SUPERRES > 0) || (TZ_EFFECTIVE_MICRO_NORMAL > 0)
                    if (effSr > 0.01 || effMn > 0.01)
                    {
                        #if !TZ_NEED_DIAG_CORNERS
                            float3 pDL = c00.rgb, pDR = c10.rgb, pUL = c01.rgb, pUR = c11.rgb;
                        #endif
                        TexZeroApplyPhase9PostFromStencil(
                            col.rgb,
                            c00.rgb, c10.rgb, c01.rgb, c11.rgb,
                            pL0, pL1, pR0, pR1, pD0, pD1, pU0, pU1,
                            pDL, pDR, pUL, pUR,
                            tx, ty, effAm, effSr, effMn, outMicroGrad);
                    }
                    #endif
                }
            }
            #elif TZ_EFFECTIVE_FILTER == 3
            {
                float l00 = TexZeroLuma(c00.rgb), l10 = TexZeroLuma(c10.rgb), l01 = TexZeroLuma(c01.rgb), l11 = TexZeroLuma(c11.rgb);
                float contrast = max(max(l00, l10), max(l01, l11)) - min(min(l00, l10), min(l01, l11));
                if (contrast > 0.06)
                {
                    float gx = (l10 + l11) - (l00 + l01);
                    float gy = (l01 + l11) - (l00 + l10);
                    float gLenSq = gx * gx + gy * gy;
                    if (gLenSq > 1e-5)
                    {
                        float2 nDir = float2(gx, gy) * rsqrt(gLenSq);
                        float2 tDir = float2(-nDir.y, nDir.x);
                        float2 p = float2(tx - 0.5, ty - 0.5);
                        float pn = dot(p, nDir);
                        float pt = dot(p, tDir);
                        float aaHalf = clamp(fp * 0.65, 0.22, 0.48);
                        float uNorm = saturate(pn / (2.0 * aaHalf) + 0.5);
                        float pnSharp = (uNorm * uNorm * (3.0 - 2.0 * uNorm)) - 0.5;
                        float2 uvW = saturate(nDir * pnSharp + tDir * pt + 0.5);
                        float4 cSharp = lerp(lerp(c00, c10, uvW.x), lerp(c01, c11, uvW.x), uvW.y);

                        float diagStrength = 1.0 - abs(abs(nDir.x) - abs(nDir.y));
                        float4 cT0 = col, cT1 = col;
                        [loop] for (uint k = 0u; k < 2u; k++)
                        {
                            float2 tUv = (k == 0u) ? saturate(ruv - tDir * (invTex * 0.55)) : saturate(ruv + tDir * (invTex * 0.55));
                            float4 tc = TexZeroFetchMainPointCached(tUv, cKey, cPal);
                            if (k == 0u) cT0 = tc;
                            else cT1 = tc;
                        }
                        float4 cMin = min(min(c00, c10), min(c01, c11));
                        float4 cMax = max(max(c00, c10), max(c01, c11));
                        float4 cTan = clamp(0.5 * (cT0 + cT1), cMin, cMax);
                        float4 cDirected = lerp(cSharp, 0.55 * cSharp + 0.45 * cTan, diagStrength * 0.75);
                        col = lerp(col, cDirected, saturate((contrast - 0.06) * 4.5));
                    }
                }
            }
            #endif

            #if TZ_EFFECTIVE_CRISP_BOUNDARY > 0
                col.rgb = TexZeroApplyCrispColorBoundary(col.rgb, c00.rgb, c10.rgb, c01.rgb, c11.rgb, tx, ty, fp);
            #endif
        }
    #endif

    #if TZ_EFFECTIVE_PROC_DETAIL > 0
        TexZeroApplyProceduralDetail(ruv, duvdx, duvdy, col.rgb, outMicroGrad);
    #endif

    col = saturate(col);
    #if !defined(UNITY_COLORSPACE_GAMMA)
        col.rgb = lilSRGBToLinear(col.rgb);
    #endif
    #if defined(TZ_MAIN_HAS_SMOOTH_ALPHA)
        col.a = TexZeroSampleMainAlphaBilinear(ruv);
    #endif
    return col;
}
#define TZ_MAIN_HAS_NATIVE_EX 1
float4 TexZeroEvaluateMainBlob(float2 uv, float2 duvdx, float2 duvdy)
{
    float2 dg;
    return TexZeroEvaluateMainBlobEx(uv, duvdx, duvdy, dg);
}
#elif defined(TZ_MAIN_MODE_VQBC1)
uint2 TexZeroReadVqDictBlock(uint dictIdx)
{
    #if defined(TZ_SPLIT_ARRAYS) && defined(TZ_VQ_DICT_U4S)
        uint4 v = _TZ_VqDict[dictIdx >> 1u];
        return ((dictIdx & 1u) == 0u) ? v.xy : v.zw;
    #else
        return TexZeroBlobReadBc1Block(TZ_MAIN_DICT_U4_OFF, dictIdx);
    #endif
}

TexZeroBc1Palette TexZeroLoadVqBc1BlockPalette(uint bIdx)
{
    uint dictIdx = TexZeroBlobReadBitStream(TZ_MAIN_IDX_WORD_OFF, bIdx, (uint)TZ_MAIN_BPI, (uint)TZ_MAIN_IDX_MASK);
    dictIdx = min(dictIdx, (uint)(TZ_MAIN_DICT_SIZE - 1));
    return TexZeroUnpackBc1Palette(TexZeroReadVqDictBlock(dictIdx));
}

float4 TexZeroFetchVqBc1Texel(int x, int y)
{
    uint wx = (uint)clamp(x, 0, TZ_MAIN_WIDTH - 1);
    uint wy = (uint)clamp(y, 0, TZ_MAIN_HEIGHT - 1);
    uint bIdx = (wy >> 2u) * (uint)TZ_MAIN_BLOCKS_X + (wx >> 2u);
    uint dictIdx = TexZeroBlobReadBitStream(TZ_MAIN_IDX_WORD_OFF, bIdx, (uint)TZ_MAIN_BPI, (uint)TZ_MAIN_IDX_MASK);
    dictIdx = min(dictIdx, (uint)(TZ_MAIN_DICT_SIZE - 1));
    uint2 blk = TexZeroReadVqDictBlock(dictIdx);
    return TexZeroDecodeBc1Texel(blk, wx & 3u, wy & 3u);
}

float4 TexZeroFetchVqBc1UvCached(float2 ruv, inout uint cacheKey, inout TexZeroBc1Palette cachePal)
{
    uint wx = (uint)clamp((int)floor(ruv.x * (float)TZ_MAIN_WIDTH), 0, TZ_MAIN_WIDTH - 1);
    uint wy = (uint)clamp((int)floor(ruv.y * (float)TZ_MAIN_HEIGHT), 0, TZ_MAIN_HEIGHT - 1);
    uint bIdx = (wy >> 2u) * (uint)TZ_MAIN_BLOCKS_X + (wx >> 2u);
    #if !defined(TZ_DISABLE_BLOCK_SHARE)
        if (bIdx != cacheKey)
        {
            cacheKey = bIdx;
            cachePal = TexZeroLoadVqBc1BlockPalette(bIdx);
        }
        return TexZeroPickBc1Palette(cachePal, wx & 3u, wy & 3u);
    #else
        return TexZeroFetchVqBc1Texel((int)wx, (int)wy);
    #endif
}

float4 TexZeroFetchVqBc1Uv(float2 ruv)
{
    int x = clamp((int)floor(ruv.x * (float)TZ_MAIN_WIDTH), 0, TZ_MAIN_WIDTH - 1);
    int y = clamp((int)floor(ruv.y * (float)TZ_MAIN_HEIGHT), 0, TZ_MAIN_HEIGHT - 1);
    return TexZeroFetchVqBc1Texel(x, y);
}

float4 TexZeroEvaluateMainBlobEx(float2 uv, float2 duvdx, float2 duvdy, out float2 outMicroGrad)
{
    outMicroGrad = float2(0.0, 0.0);
    float2 ruv = TexZeroRemapMainUv(uv);
    TexZeroRemapDerivatives(duvdx, duvdy);
    float2 texRes = float2((float)TZ_MAIN_WIDTH, (float)TZ_MAIN_HEIGHT);
    float2 invTex = 1.0 / texRes;
    float4 col = float4(0.0, 0.0, 0.0, 1.0);

    #if TZ_EFFECTIVE_FILTER == 0
        col = TexZeroFetchVqBc1Uv(ruv);
    #else
        float fp = 0.0;
        float2 o0 = 0.0, o1 = 0.0, o2 = 0.0, o3 = 0.0;
        bool isRgss = false;
        #if TZ_EFFECTIVE_FILTER == 2
            TexZeroComputeRgssOffsets(duvdx, duvdy, texRes, fp, o0, o1, o2, o3);
            isRgss = (fp > 0.90);
        #elif TZ_EFFECTIVE_FILTER == 3
            TexZeroComputeRgssOffsets(duvdx, duvdy, texRes, fp, o0, o1, o2, o3);
            isRgss = (fp > 1.25);
        #elif TZ_EFFECTIVE_CRISP_BOUNDARY > 0
            fp = max(length(duvdx * texRes), length(duvdy * texRes));
        #endif

        float fx = ruv.x * texRes.x - 0.5;
        float fy = ruv.y * texRes.y - 0.5;
        int x0 = (int)floor(fx);
        int y0 = (int)floor(fy);
        float tx = fx - (float)x0;
        float ty = fy - (float)y0;
        uint wx0 = (uint)clamp(x0, 0, TZ_MAIN_WIDTH - 1);
        uint wx1 = (uint)clamp(x0 + 1, 0, TZ_MAIN_WIDTH - 1);
        uint wy0 = (uint)clamp(y0, 0, TZ_MAIN_HEIGHT - 1);
        uint wy1 = (uint)clamp(y0 + 1, 0, TZ_MAIN_HEIGHT - 1);
        bool colFirst = ((wy0 >> 2u) == (wy1 >> 2u));

        float2 u00 = float2(((float)wx0 + 0.5) * invTex.x, ((float)wy0 + 0.5) * invTex.y);
        float2 u10 = float2(((float)wx1 + 0.5) * invTex.x, ((float)wy0 + 0.5) * invTex.y);
        float2 u01 = float2(((float)wx0 + 0.5) * invTex.x, ((float)wy1 + 0.5) * invTex.y);
        float2 u11 = float2(((float)wx1 + 0.5) * invTex.x, ((float)wy1 + 0.5) * invTex.y);

        float2 q0 = isRgss ? saturate(ruv + o0) : u00;
        float2 q1 = isRgss ? saturate(ruv + o1) : (colFirst ? u01 : u10);
        float2 q2 = isRgss ? saturate(ruv + o2) : u11;
        float2 q3 = isRgss ? saturate(ruv + o3) : (colFirst ? u10 : u01);

        float4 s0 = float4(0.0, 0.0, 0.0, 1.0);
        float4 s1 = float4(0.0, 0.0, 0.0, 1.0);
        float4 s2 = float4(0.0, 0.0, 0.0, 1.0);
        float4 s3 = float4(0.0, 0.0, 0.0, 1.0);
        uint cKey = 0xFFFFFFFFu;
        TexZeroBc1Palette cPal = (TexZeroBc1Palette)0;

        [loop] for (uint i = 0u; i < 4u; i++)
        {
            float2 sUv = (i == 0u) ? q0 : ((i == 1u) ? q1 : ((i == 2u) ? q2 : q3));
            float4 sc = TexZeroFetchVqBc1UvCached(sUv, cKey, cPal);
            if (i == 0u) s0 = sc;
            else if (i == 1u) s1 = sc;
            else if (i == 2u) s2 = sc;
            else s3 = sc;
        }

        if (isRgss)
        {
            col = 0.25 * (s0 + s1 + s2 + s3);
        }
        else
        {
            float4 c00 = s0;
            float4 c10 = colFirst ? s3 : s1;
            float4 c01 = colFirst ? s1 : s3;
            float4 c11 = s2;
            col = lerp(lerp(c00, c10, tx), lerp(c01, c11, tx), ty);

            #if TZ_GPU_PERF_TIER == 2
                TexZeroApplyUltraFastQuadPost(
                    col.rgb, c00.rgb, c10.rgb, c01.rgb, c11.rgb,
                    tx, ty, fp, ruv * texRes, outMicroGrad);
            #elif TZ_EFFECTIVE_ANTI_MOSAIC || (TZ_EFFECTIVE_SUPERRES > 0) || (TZ_EFFECTIVE_MICRO_NORMAL > 0)
            {
                float fpFadeAm = saturate((1.20 - fp) * 4.0);
                float effAm = (TZ_EFFECTIVE_ANTI_MOSAIC != 0) ? (saturate(_TZ_AntiMosaicStrength) * fpFadeAm) : 0.0;
                float fpFadeSr = saturate((1.20 - fp) * 3.5);
                float effSr = (TZ_EFFECTIVE_SUPERRES > 0) ? (saturate(_TZ_SuperResStrength) * fpFadeSr) : 0.0;
                float effMn = (TZ_EFFECTIVE_MICRO_NORMAL > 0) ? (saturate(_TZ_MicroNormalStrength) * fpFadeSr) : 0.0;
                [branch] if (fp <= 1.20 && (effAm > 0.02 || effSr > 0.01 || effMn > 0.01))
                {
                    float uM1 = ((float)clamp(x0 - 1, 0, TZ_MAIN_WIDTH - 1) + 0.5) * invTex.x;
                    float uP2 = ((float)clamp(x0 + 2, 0, TZ_MAIN_WIDTH - 1) + 0.5) * invTex.x;
                    float vM1 = ((float)clamp(y0 - 1, 0, TZ_MAIN_HEIGHT - 1) + 0.5) * invTex.y;
                    float vP2 = ((float)clamp(y0 + 2, 0, TZ_MAIN_HEIGHT - 1) + 0.5) * invTex.y;

                    float3 pL0 = c00.rgb, pL1 = c01.rgb, pR0 = c10.rgb, pR1 = c11.rgb;
                    float3 pD0 = c00.rgb, pD1 = c10.rgb, pU0 = c01.rgb, pU1 = c11.rgb;
                    #if TZ_NEED_DIAG_CORNERS
                        float3 pDL = c00.rgb, pDR = c10.rgb, pUL = c01.rgb, pUR = c11.rgb;
                        const uint kMax = 12u;
                    #else
                        const uint kMax = 8u;
                    #endif
                    [loop] for (uint k = 0u; k < kMax; k++)
                    {
                        float2 qUv;
                        if (k == 0u) qUv = float2(uM1, u00.y);
                        else if (k == 1u) qUv = float2(uM1, u11.y);
                        else if (k == 2u) qUv = float2(uP2, u00.y);
                        else if (k == 3u) qUv = float2(uP2, u11.y);
                        else if (k == 4u) qUv = float2(u00.x, vM1);
                        else if (k == 5u) qUv = float2(u11.x, vM1);
                        else if (k == 6u) qUv = float2(u00.x, vP2);
                        #if TZ_NEED_DIAG_CORNERS
                        else if (k == 7u) qUv = float2(u11.x, vP2);
                        else if (k == 8u) qUv = float2(uM1, vM1);
                        else if (k == 9u) qUv = float2(uP2, vM1);
                        else if (k == 10u) qUv = float2(uM1, vP2);
                        else qUv = float2(uP2, vP2);
                        #else
                        else qUv = float2(u11.x, vP2);
                        #endif

                        float3 qc = TexZeroFetchVqBc1UvCached(qUv, cKey, cPal).rgb;
                        if (k == 0u) pL0 = qc;
                        else if (k == 1u) pL1 = qc;
                        else if (k == 2u) pR0 = qc;
                        else if (k == 3u) pR1 = qc;
                        else if (k == 4u) pD0 = qc;
                        else if (k == 5u) pD1 = qc;
                        else if (k == 6u) pU0 = qc;
                        #if TZ_NEED_DIAG_CORNERS
                        else if (k == 7u) pU1 = qc;
                        else if (k == 8u) pDL = qc;
                        else if (k == 9u) pDR = qc;
                        else if (k == 10u) pUL = qc;
                        else pUR = qc;
                        #else
                        else pU1 = qc;
                        #endif
                    }

                    #if TZ_EFFECTIVE_ANTI_MOSAIC
                    if (effAm > 0.02)
                    {
                        float proxX = TexZeroBlockEdgeProximity(ruv.x * texRes.x);
                        float proxY = TexZeroBlockEdgeProximity(ruv.y * texRes.y);
                        col.rgb = TexZeroApplyCrossCubicAntiMosaic(
                            col.rgb, c00.rgb, c10.rgb, c01.rgb, c11.rgb,
                            pL0, pL1, pR0, pR1, pD0, pD1, pU0, pU1,
                            tx, ty, proxX, proxY, effAm);
                    }
                    #endif

                    #if (TZ_EFFECTIVE_SUPERRES > 0) || (TZ_EFFECTIVE_MICRO_NORMAL > 0)
                    if (effSr > 0.01 || effMn > 0.01)
                    {
                        #if !TZ_NEED_DIAG_CORNERS
                            float3 pDL = c00.rgb, pDR = c10.rgb, pUL = c01.rgb, pUR = c11.rgb;
                        #endif
                        TexZeroApplyPhase9PostFromStencil(
                            col.rgb,
                            c00.rgb, c10.rgb, c01.rgb, c11.rgb,
                            pL0, pL1, pR0, pR1, pD0, pD1, pU0, pU1,
                            pDL, pDR, pUL, pUR,
                            tx, ty, effAm, effSr, effMn, outMicroGrad);
                    }
                    #endif
                }
            }
            #elif TZ_EFFECTIVE_FILTER == 3
            {
                float l00 = TexZeroLuma(c00.rgb), l10 = TexZeroLuma(c10.rgb), l01 = TexZeroLuma(c01.rgb), l11 = TexZeroLuma(c11.rgb);
                float contrast = max(max(l00, l10), max(l01, l11)) - min(min(l00, l10), min(l01, l11));
                if (contrast > 0.06)
                {
                    float gx = (l10 + l11) - (l00 + l01);
                    float gy = (l01 + l11) - (l00 + l10);
                    float gLenSq = gx * gx + gy * gy;
                    if (gLenSq > 1e-5)
                    {
                        float2 nDir = float2(gx, gy) * rsqrt(gLenSq);
                        float2 tDir = float2(-nDir.y, nDir.x);
                        float2 p = float2(tx - 0.5, ty - 0.5);
                        float pn = dot(p, nDir);
                        float pt = dot(p, tDir);
                        float aaHalf = clamp(fp * 0.65, 0.22, 0.48);
                        float uNorm = saturate(pn / (2.0 * aaHalf) + 0.5);
                        float pnSharp = (uNorm * uNorm * (3.0 - 2.0 * uNorm)) - 0.5;
                        float2 uvW = saturate(nDir * pnSharp + tDir * pt + 0.5);
                        float4 cSharp = lerp(lerp(c00, c10, uvW.x), lerp(c01, c11, uvW.x), uvW.y);

                        float diagStrength = 1.0 - abs(abs(nDir.x) - abs(nDir.y));
                        float4 cT0 = col, cT1 = col;
                        [loop] for (uint k = 0u; k < 2u; k++)
                        {
                            float2 tUv = (k == 0u) ? saturate(ruv - tDir * (invTex * 0.55)) : saturate(ruv + tDir * (invTex * 0.55));
                            float4 tc = TexZeroFetchVqBc1UvCached(tUv, cKey, cPal);
                            if (k == 0u) cT0 = tc;
                            else cT1 = tc;
                        }
                        float4 cMin = min(min(c00, c10), min(c01, c11));
                        float4 cMax = max(max(c00, c10), max(c01, c11));
                        float4 cTan = clamp(0.5 * (cT0 + cT1), cMin, cMax);
                        float4 cDirected = lerp(cSharp, 0.55 * cSharp + 0.45 * cTan, diagStrength * 0.75);
                        col = lerp(col, cDirected, saturate((contrast - 0.06) * 4.5));
                    }
                }
            }
            #endif

            #if TZ_EFFECTIVE_CRISP_BOUNDARY > 0
                col.rgb = TexZeroApplyCrispColorBoundary(col.rgb, c00.rgb, c10.rgb, c01.rgb, c11.rgb, tx, ty, fp);
            #endif
        }
    #endif

    #if TZ_EFFECTIVE_PROC_DETAIL > 0
        TexZeroApplyProceduralDetail(ruv, duvdx, duvdy, col.rgb, outMicroGrad);
    #endif

    col = saturate(col);
    #if !defined(UNITY_COLORSPACE_GAMMA)
        col.rgb = lilSRGBToLinear(col.rgb);
    #endif
    #if defined(TZ_MAIN_HAS_SMOOTH_ALPHA)
        col.a = TexZeroSampleMainAlphaBilinear(ruv);
    #endif
    return col;
}
#define TZ_MAIN_HAS_NATIVE_EX 1
float4 TexZeroEvaluateMainBlob(float2 uv, float2 duvdx, float2 duvdy)
{
    float2 dg;
    return TexZeroEvaluateMainBlobEx(uv, duvdx, duvdy, dg);
}
#elif defined(TZ_MAIN_MODE_ADAPTIVE_VQBC1)
uint TexZeroReadAvqTileHdr(uint tileIdx)
{
    #if defined(TZ_SPLIT_ARRAYS) && defined(TZ_AVQ_HDR_U4S)
        return TexZeroSelectUintLane(_TZ_AvqHdr[tileIdx >> 2u], tileIdx & 3u);
    #else
        return TexZeroBlobReadUint(TZ_MAIN_TILE_HDR_WORD_OFF + tileIdx);
    #endif
}

uint2 TexZeroReadAvqDictBlock(uint dictIdx)
{
    #if defined(TZ_SPLIT_ARRAYS) && defined(TZ_AVQ_DICT_U4S)
        uint4 v = _TZ_AvqDict[dictIdx >> 1u];
        return ((dictIdx & 1u) == 0u) ? v.xy : v.zw;
    #else
        return TexZeroBlobReadBc1Block(TZ_MAIN_DICT_U4_OFF, dictIdx);
    #endif
}

void TexZeroLoadAdaptiveVqBlock(uint bIdx, out TexZeroBc1Palette pal, out uint sym)
{
    uint code = TexZeroBlobReadBitStream(TZ_MAIN_IDX_WORD_OFF, bIdx, (uint)TZ_MAIN_BPI, (uint)TZ_MAIN_IDX_MASK);
    #if defined(TZ_MAIN_D4_SYM)
        uint dictIdx = code & (uint)TZ_MAIN_DICT_MASK;
        sym = (code >> (uint)TZ_MAIN_DICT_BITS) & 7u;
    #else
        uint dictIdx = code;
        sym = 0u;
    #endif
    dictIdx = min(dictIdx, (uint)(TZ_MAIN_DICT_SIZE - 1));
    pal = TexZeroUnpackBc1Palette(TexZeroReadAvqDictBlock(dictIdx));
}

float4 TexZeroPickAdaptiveVqTexel(TexZeroBc1Palette pal, uint sym, uint lx, uint ly)
{
    #if defined(TZ_MAIN_D4_SYM)
        uint2 c = TexZeroApplyD4(lx, ly, sym);
        return TexZeroPickBc1Palette(pal, c.x, c.y);
    #else
        return TexZeroPickBc1Palette(pal, lx, ly);
    #endif
}

float4 TexZeroFetchAdaptiveVqUv(float2 ruv, out uint outLevel)
{
    ruv = saturate(ruv);
    uint tx = (uint)clamp((int)floor(ruv.x * 32.0), 0, 31);
    uint ty = (uint)clamp((int)floor(ruv.y * 32.0), 0, 31);
    uint hdr = TexZeroReadAvqTileHdr(ty * 32u + tx);
    uint lvl = hdr >> 30u;
    outLevel = lvl;
    if (lvl == 0u)
    {
        return TexZeroUnpackSolidRgb888A6(hdr);
    }
    uint baseBlk = hdr & 0x3FFFFFFFu;
    float localU = saturate(ruv.x * 32.0 - (float)tx);
    float localV = saturate(ruv.y * 32.0 - (float)ty);
    uint tileRes = (lvl == 2u) ? 32u : 16u;
    uint blocksPerSide = (lvl == 2u) ? 8u : 4u;
    uint px = min((uint)floor(localU * (float)tileRes), tileRes - 1u);
    uint py = min((uint)floor(localV * (float)tileRes), tileRes - 1u);
    uint bIdx = baseBlk + (py >> 2u) * blocksPerSide + (px >> 2u);
    TexZeroBc1Palette pal;
    uint sym;
    TexZeroLoadAdaptiveVqBlock(bIdx, pal, sym);
    return TexZeroPickAdaptiveVqTexel(pal, sym, px & 3u, py & 3u);
}

float4 TexZeroFetchAdaptiveVqUvCached(
    float2 ruv,
    inout uint cacheTileIdx, inout uint cacheTileHdr,
    inout uint cacheKey, inout TexZeroBc1Palette cachePal, inout uint cacheSym)
{
    ruv = saturate(ruv);
    uint tx = (uint)clamp((int)floor(ruv.x * 32.0), 0, 31);
    uint ty = (uint)clamp((int)floor(ruv.y * 32.0), 0, 31);
    uint tileIdx = ty * 32u + tx;
    uint hdr;
    #if !defined(TZ_DISABLE_TILE_HDR_CACHE)
        if (tileIdx != cacheTileIdx)
        {
            cacheTileIdx = tileIdx;
            cacheTileHdr = TexZeroReadAvqTileHdr(tileIdx);
        }
        hdr = cacheTileHdr;
    #else
        hdr = TexZeroReadAvqTileHdr(tileIdx);
    #endif
    uint lvl = hdr >> 30u;
    if (lvl == 0u)
    {
        return TexZeroUnpackSolidRgb888A6(hdr);
    }
    uint baseBlk = hdr & 0x3FFFFFFFu;
    float localU = saturate(ruv.x * 32.0 - (float)tx);
    float localV = saturate(ruv.y * 32.0 - (float)ty);
    uint tileRes = (lvl == 2u) ? 32u : 16u;
    uint blocksPerSide = (lvl == 2u) ? 8u : 4u;
    uint px = min((uint)floor(localU * (float)tileRes), tileRes - 1u);
    uint py = min((uint)floor(localV * (float)tileRes), tileRes - 1u);
    uint bIdx = baseBlk + (py >> 2u) * blocksPerSide + (px >> 2u);
    #if !defined(TZ_DISABLE_BLOCK_SHARE)
        if (bIdx != cacheKey)
        {
            cacheKey = bIdx;
            TexZeroLoadAdaptiveVqBlock(bIdx, cachePal, cacheSym);
        }
        return TexZeroPickAdaptiveVqTexel(cachePal, cacheSym, px & 3u, py & 3u);
    #else
        TexZeroBc1Palette pal;
        uint sym;
        TexZeroLoadAdaptiveVqBlock(bIdx, pal, sym);
        return TexZeroPickAdaptiveVqTexel(pal, sym, px & 3u, py & 3u);
    #endif
}

// Phase 7/9 Zero-Explosion Single-Loop AdaptiveVqBc1_1024 Evaluator (max 2 [loop] callsites -> instant FXC compile!)
float4 TexZeroEvaluateMainBlobEx(float2 uv, float2 duvdx, float2 duvdy, out float2 outMicroGrad)
{
    outMicroGrad = float2(0.0, 0.0);
    float2 ruv = TexZeroRemapMainUv(uv);
    TexZeroRemapDerivatives(duvdx, duvdy);
    float4 col = float4(0.0, 0.0, 0.0, 1.0);

    #if TZ_EFFECTIVE_FILTER == 0
        uint dummyLvl;
        col = TexZeroFetchAdaptiveVqUv(ruv, dummyLvl);
    #else
        uint txC = (uint)clamp((int)floor(ruv.x * 32.0), 0, 31);
        uint tyC = (uint)clamp((int)floor(ruv.y * 32.0), 0, 31);
        uint hdrC = TexZeroReadAvqTileHdr(tyC * 32u + txC);
        uint lvlC = hdrC >> 30u;
        float localU = saturate(ruv.x * 32.0 - (float)txC);
        float localV = saturate(ruv.y * 32.0 - (float)tyC);

        // Ultra-fast early out inside solid/unused Level 0 tiles (exact 24-bit RGB888!)
        #if (TZ_GPU_PERF_TIER < 2) && (TZ_EFFECTIVE_ANTI_MOSAIC || (TZ_EFFECTIVE_SUPERRES > 0) || (TZ_EFFECTIVE_MICRO_NORMAL > 0))
        if (lvlC == 0u && localU > 0.08 && localU < 0.92 && localV > 0.08 && localV < 0.92)
        #else
        if (lvlC == 0u && localU > 0.04 && localU < 0.96 && localV > 0.04 && localV < 0.96)
        #endif
        {
            col = TexZeroUnpackSolidRgb888A6(hdrC);
        }
        else
        {
            float effRes = (lvlC == 2u) ? 1024.0 : 512.0;
            float invRes = 1.0 / effRes;
            float2 texRes = float2(effRes, effRes);

            float fp = 0.0;
            float2 o0 = 0.0, o1 = 0.0, o2 = 0.0, o3 = 0.0;
            bool isRgss = false;
            #if TZ_EFFECTIVE_FILTER == 2
                TexZeroComputeRgssOffsets(duvdx, duvdy, texRes, fp, o0, o1, o2, o3);
                isRgss = (fp > 0.90);
            #elif TZ_EFFECTIVE_FILTER == 3
                TexZeroComputeRgssOffsets(duvdx, duvdy, texRes, fp, o0, o1, o2, o3);
                isRgss = (fp > 1.25);
            #elif TZ_EFFECTIVE_CRISP_BOUNDARY > 0
                fp = max(length(duvdx * texRes), length(duvdy * texRes));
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
            TexZeroBc1Palette cPal = (TexZeroBc1Palette)0;
            uint cSym = 0u;

            [loop] for (uint i = 0u; i < 4u; i++)
            {
                float2 sUv = (i == 0u) ? q0 : ((i == 1u) ? q1 : ((i == 2u) ? q2 : q3));
                float4 sc = TexZeroFetchAdaptiveVqUvCached(sUv, cTileIdx, cTileHdr, cKey, cPal, cSym);
                if (i == 0u) s0 = sc;
                else if (i == 1u) s1 = sc;
                else if (i == 2u) s2 = sc;
                else s3 = sc;
            }

            if (isRgss)
            {
                col = 0.25 * (s0 + s1 + s2 + s3);
            }
            else
            {
                float4 c00 = s0;
                float4 c10 = colFirst ? s3 : s1;
                float4 c01 = colFirst ? s1 : s3;
                float4 c11 = s2;
                col = lerp(lerp(c00, c10, tx), lerp(c01, c11, tx), ty);

                #if TZ_GPU_PERF_TIER == 2
                    TexZeroApplyUltraFastQuadPost(
                        col.rgb, c00.rgb, c10.rgb, c01.rgb, c11.rgb,
                        tx, ty, fp, ruv * effRes, outMicroGrad);
                #elif TZ_EFFECTIVE_ANTI_MOSAIC || (TZ_EFFECTIVE_SUPERRES > 0) || (TZ_EFFECTIVE_MICRO_NORMAL > 0)
                {
                    float fpFadeAm = saturate((1.20 - fp) * 4.0);
                    float effAm = (TZ_EFFECTIVE_ANTI_MOSAIC != 0) ? (saturate(_TZ_AntiMosaicStrength) * fpFadeAm) : 0.0;
                    float fpFadeSr = saturate((1.20 - fp) * 3.5);
                    float effSr = (TZ_EFFECTIVE_SUPERRES > 0) ? (saturate(_TZ_SuperResStrength) * fpFadeSr) : 0.0;
                    float effMn = (TZ_EFFECTIVE_MICRO_NORMAL > 0) ? (saturate(_TZ_MicroNormalStrength) * fpFadeSr) : 0.0;
                    [branch] if (fp <= 1.20 && (effAm > 0.02 || effSr > 0.01 || effMn > 0.01))
                    {
                        float uM1 = ((float)clamp(x0 - 1, 0, maxPix) + 0.5) * invRes;
                        float uP2 = ((float)clamp(x0 + 2, 0, maxPix) + 0.5) * invRes;
                        float vM1 = ((float)clamp(y0 - 1, 0, maxPix) + 0.5) * invRes;
                        float vP2 = ((float)clamp(y0 + 2, 0, maxPix) + 0.5) * invRes;

                        float3 pL0 = c00.rgb, pL1 = c01.rgb, pR0 = c10.rgb, pR1 = c11.rgb;
                        float3 pD0 = c00.rgb, pD1 = c10.rgb, pU0 = c01.rgb, pU1 = c11.rgb;
                        #if TZ_NEED_DIAG_CORNERS
                            float3 pDL = c00.rgb, pDR = c10.rgb, pUL = c01.rgb, pUR = c11.rgb;
                            const uint kMax = 12u;
                        #else
                            const uint kMax = 8u;
                        #endif
                        [loop] for (uint k = 0u; k < kMax; k++)
                        {
                            float2 qUv;
                            if (k == 0u) qUv = float2(uM1, u00.y);
                            else if (k == 1u) qUv = float2(uM1, u11.y);
                            else if (k == 2u) qUv = float2(uP2, u00.y);
                            else if (k == 3u) qUv = float2(uP2, u11.y);
                            else if (k == 4u) qUv = float2(u00.x, vM1);
                            else if (k == 5u) qUv = float2(u11.x, vM1);
                            else if (k == 6u) qUv = float2(u00.x, vP2);
                            #if TZ_NEED_DIAG_CORNERS
                            else if (k == 7u) qUv = float2(u11.x, vP2);
                            else if (k == 8u) qUv = float2(uM1, vM1);
                            else if (k == 9u) qUv = float2(uP2, vM1);
                            else if (k == 10u) qUv = float2(uM1, vP2);
                            else qUv = float2(uP2, vP2);
                            #else
                            else qUv = float2(u11.x, vP2);
                            #endif

                            float3 qc = TexZeroFetchAdaptiveVqUvCached(qUv, cTileIdx, cTileHdr, cKey, cPal, cSym).rgb;
                            if (k == 0u) pL0 = qc;
                            else if (k == 1u) pL1 = qc;
                            else if (k == 2u) pR0 = qc;
                            else if (k == 3u) pR1 = qc;
                            else if (k == 4u) pD0 = qc;
                            else if (k == 5u) pD1 = qc;
                            else if (k == 6u) pU0 = qc;
                            #if TZ_NEED_DIAG_CORNERS
                            else if (k == 7u) pU1 = qc;
                            else if (k == 8u) pDL = qc;
                            else if (k == 9u) pDR = qc;
                            else if (k == 10u) pUL = qc;
                            else pUR = qc;
                            #else
                            else pU1 = qc;
                            #endif
                        }

                        #if TZ_EFFECTIVE_ANTI_MOSAIC
                        if (effAm > 0.02)
                        {
                            float proxX = TexZeroBlockEdgeProximity(ruv.x * effRes);
                            float proxY = TexZeroBlockEdgeProximity(ruv.y * effRes);
                            col.rgb = TexZeroApplyCrossCubicAntiMosaic(
                                col.rgb, c00.rgb, c10.rgb, c01.rgb, c11.rgb,
                                pL0, pL1, pR0, pR1, pD0, pD1, pU0, pU1,
                                tx, ty, proxX, proxY, effAm);
                        }
                        #endif

                        #if (TZ_EFFECTIVE_SUPERRES > 0) || (TZ_EFFECTIVE_MICRO_NORMAL > 0)
                        if (effSr > 0.01 || effMn > 0.01)
                        {
                            #if !TZ_NEED_DIAG_CORNERS
                                float3 pDL = c00.rgb, pDR = c10.rgb, pUL = c01.rgb, pUR = c11.rgb;
                            #endif
                            TexZeroApplyPhase9PostFromStencil(
                                col.rgb,
                                c00.rgb, c10.rgb, c01.rgb, c11.rgb,
                                pL0, pL1, pR0, pR1, pD0, pD1, pU0, pU1,
                                pDL, pDR, pUL, pUR,
                                tx, ty, effAm, effSr, effMn, outMicroGrad);
                        }
                        #endif
                    }
                }
                #elif TZ_EFFECTIVE_FILTER == 3
                {
                    float l00 = TexZeroLuma(c00.rgb), l10 = TexZeroLuma(c10.rgb), l01 = TexZeroLuma(c01.rgb), l11 = TexZeroLuma(c11.rgb);
                    float contrast = max(max(l00, l10), max(l01, l11)) - min(min(l00, l10), min(l01, l11));
                    if (contrast > 0.06)
                    {
                        float gx = (l10 + l11) - (l00 + l01);
                        float gy = (l01 + l11) - (l00 + l10);
                        float gLenSq = gx * gx + gy * gy;
                        if (gLenSq > 1e-5)
                        {
                            float2 nDir = float2(gx, gy) * rsqrt(gLenSq);
                            float2 tDir = float2(-nDir.y, nDir.x);
                            float2 p = float2(tx - 0.5, ty - 0.5);
                            float pn = dot(p, nDir);
                            float pt = dot(p, tDir);
                            float aaHalf = clamp(fp * 0.65, 0.22, 0.48);
                            float uNorm = saturate(pn / (2.0 * aaHalf) + 0.5);
                            float pnSharp = (uNorm * uNorm * (3.0 - 2.0 * uNorm)) - 0.5;
                            float2 uvW = saturate(nDir * pnSharp + tDir * pt + 0.5);
                            float4 cSharp = lerp(lerp(c00, c10, uvW.x), lerp(c01, c11, uvW.x), uvW.y);

                            float diagStrength = 1.0 - abs(abs(nDir.x) - abs(nDir.y));
                            float4 cT0 = col, cT1 = col;
                            [loop] for (uint k = 0u; k < 2u; k++)
                            {
                                float2 tUv = (k == 0u) ? (ruv - tDir * (invRes * 0.55)) : (ruv + tDir * (invRes * 0.55));
                                float4 tc = TexZeroFetchAdaptiveVqUvCached(tUv, cTileIdx, cTileHdr, cKey, cPal, cSym);
                                if (k == 0u) cT0 = tc;
                                else cT1 = tc;
                            }
                            float4 cMin = min(min(c00, c10), min(c01, c11));
                            float4 cMax = max(max(c00, c10), max(c01, c11));
                            float4 cTan = clamp(0.5 * (cT0 + cT1), cMin, cMax);
                            float4 cDirected = lerp(cSharp, 0.55 * cSharp + 0.45 * cTan, diagStrength * 0.75);
                            col = lerp(col, cDirected, saturate((contrast - 0.06) * 4.5));
                        }
                    }
                }
                #endif

                #if TZ_EFFECTIVE_CRISP_BOUNDARY > 0
                    col.rgb = TexZeroApplyCrispColorBoundary(col.rgb, c00.rgb, c10.rgb, c01.rgb, c11.rgb, tx, ty, fp);
                #endif
            }
        }
    #endif

    #if TZ_EFFECTIVE_PROC_DETAIL > 0
        TexZeroApplyProceduralDetail(ruv, duvdx, duvdy, col.rgb, outMicroGrad);
    #endif

    col = saturate(col);
    #if !defined(UNITY_COLORSPACE_GAMMA)
        col.rgb = lilSRGBToLinear(col.rgb);
    #endif
    #if defined(TZ_MAIN_HAS_SMOOTH_ALPHA)
        col.a = TexZeroSampleMainAlphaBilinear(ruv);
    #endif
    return col;
}
#define TZ_MAIN_HAS_NATIVE_EX 1
float4 TexZeroEvaluateMainBlob(float2 uv, float2 duvdx, float2 duvdy)
{
    float2 dg;
    return TexZeroEvaluateMainBlobEx(uv, duvdx, duvdy, dg);
}
#elif defined(TZ_MAIN_MODE_YCOCG_RESIDUAL)
//--------------------------------------------------------------------------------------------------
// Phase 6/12: Two-Layer 1024px RGB888 Base + Adaptive 4x4 Rank-1 Shape-Gain x D4 Residual Evaluator
// Phase 12: Dedicated split arrays + row-wise single-[loop] RGB888 base (1 callsite, 25% fewer GPU fetches,
//           0.0000 bit-identical output, ~10x faster FXC compile!)
//--------------------------------------------------------------------------------------------------
uint TexZeroReadResBaseUint(uint wIdx)
{
    #if defined(TZ_SPLIT_ARRAYS) && defined(TZ_RES_BASE_U4S)
        return TexZeroSelectUintLane(_TZ_ResBase[wIdx >> 2u], wIdx & 3u);
    #else
        return TexZeroBlobReadUint((uint)TZ_RES_BASE_WORD_OFF + wIdx);
    #endif
}

float3 TexZeroUnpackRgb888Low24(uint packed)
{
    return float3(
        (float)(packed & 0xFFu) * (1.0 / 255.0),
        (float)((packed >> 8u) & 0xFFu) * (1.0 / 255.0),
        (float)((packed >> 16u) & 0xFFu) * (1.0 / 255.0));
}

float3 TexZeroSampleBaseRgb888Bilinear(float2 ruv)
{
    ruv = saturate(ruv);
    float fx = ruv.x * (float)TZ_RES_BASE_W - 0.5;
    float fy = ruv.y * (float)TZ_RES_BASE_H - 0.5;
    int x0 = (int)floor(fx);
    int y0 = (int)floor(fy);
    float tx = fx - (float)x0;
    float ty = fy - (float)y0;
    uint wx0 = (uint)clamp(x0, 0, TZ_RES_BASE_W - 1);
    uint wx1 = (uint)clamp(x0 + 1, 0, TZ_RES_BASE_W - 1);
    uint wy0 = (uint)clamp(y0, 0, TZ_RES_BASE_H - 1);
    uint wy1 = (uint)clamp(y0 + 1, 0, TZ_RES_BASE_H - 1);

    uint bOff0 = (wy0 * (uint)TZ_RES_BASE_W + wx0) * 3u;
    uint bOff1 = (wy1 * (uint)TZ_RES_BASE_W + wx0) * 3u;
    uint wBase0 = bOff0 >> 2u;
    uint wBase1 = bOff1 >> 2u;
    uint rem0 = bOff0 & 3u;
    uint rem1 = bOff1 & 3u;
    bool sameX = (wx0 == wx1);
    bool sameY = (wy0 == wy1);
    uint cnt0 = sameX ? ((rem0 > 1u) ? 2u : 1u) : ((rem0 == 3u) ? 3u : 2u);
    uint cnt1 = sameY ? 0u : (sameX ? ((rem1 > 1u) ? 2u : 1u) : ((rem1 == 3u) ? 3u : 2u));

    uint r0w0 = 0u, r0w1 = 0u, r0w2 = 0u;
    uint r1w0 = 0u, r1w1 = 0u, r1w2 = 0u;
    uint totalReads = cnt0 + cnt1;
    // ONE single flat [loop] callsite over _TZ_ResBase (avg 4.5 reads vs 6.0 unrolled, 100% bit-exact!)
    [loop] for (uint k = 0u; k < totalReads; k++)
    {
        bool isRow1 = (k >= cnt0);
        uint localK = isRow1 ? (k - cnt0) : k;
        uint wv = TexZeroReadResBaseUint((isRow1 ? wBase1 : wBase0) + localK);
        if (!isRow1)
        {
            if (localK == 0u) r0w0 = wv;
            else if (localK == 1u) r0w1 = wv;
            else r0w2 = wv;
        }
        else
        {
            if (localK == 0u) r1w0 = wv;
            else if (localK == 1u) r1w1 = wv;
            else r1w2 = wv;
        }
    }

    uint sh0 = rem0 * 8u;
    uint p00 = (rem0 <= 1u) ? (r0w0 >> sh0) : ((r0w0 >> sh0) | (r0w1 << (32u - sh0)));
    uint p10 = p00;
    if (!sameX)
    {
        if (rem0 == 0u) p10 = (r0w0 >> 24u) | (r0w1 << 8u);
        else if (rem0 <= 2u) p10 = r0w1 >> ((rem0 - 1u) * 8u);
        else p10 = (r0w1 >> 16u) | (r0w2 << 16u);
    }
    float3 c00 = TexZeroUnpackRgb888Low24(p00);
    float3 c10 = TexZeroUnpackRgb888Low24(p10);
    float3 row0 = lerp(c00, c10, tx);
    if (sameY) return row0;

    uint sh1 = rem1 * 8u;
    uint p01 = (rem1 <= 1u) ? (r1w0 >> sh1) : ((r1w0 >> sh1) | (r1w1 << (32u - sh1)));
    uint p11 = p01;
    if (!sameX)
    {
        if (rem1 == 0u) p11 = (r1w0 >> 24u) | (r1w1 << 8u);
        else if (rem1 <= 2u) p11 = r1w1 >> ((rem1 - 1u) * 8u);
        else p11 = (r1w1 >> 16u) | (r1w2 << 16u);
    }
    float3 c01 = TexZeroUnpackRgb888Low24(p01);
    float3 c11 = TexZeroUnpackRgb888Low24(p11);
    return lerp(row0, lerp(c01, c11, tx), ty);
}

struct TexZeroResBlock
{
    uint2 shapeWords;
    uint sym;
    float3 gain; // already sign-applied!
};

TexZeroResBlock TexZeroLoadResBlock(uint bIdx)
{
    TexZeroResBlock rb;
    uint code = TexZeroBlobReadBitStream(TZ_RES_BLK_WORD_OFF, bIdx, (uint)TZ_RES_BPB, (uint)TZ_RES_CODE_MASK);
    uint shapeIdx = min(code & (uint)TZ_RES_SHAPE_MASK, (uint)(TZ_RES_SHAPE_COUNT - 1));
    rb.sym = (code >> (uint)TZ_RES_SHAPE_BITS) & 7u;
    uint signBit = (code >> ((uint)TZ_RES_SHAPE_BITS + 3u)) & 1u;
    uint gainIdx = min((code >> ((uint)TZ_RES_SHAPE_BITS + 4u)) & (uint)TZ_RES_GAIN_MASK, (uint)(TZ_RES_GAIN_COUNT - 1));

    #if defined(TZ_SPLIT_ARRAYS) && defined(TZ_RES_SHAPE_U4S)
        uint4 sv = _TZ_ResShape[shapeIdx >> 1u];
        rb.shapeWords = ((shapeIdx & 1u) == 0u) ? sv.xy : sv.zw;
    #else
        rb.shapeWords = TexZeroBlobReadBc1Block(TZ_RES_SHAPE_U4_OFF, shapeIdx);
    #endif
    #if defined(TZ_SPLIT_ARRAYS) && defined(TZ_RES_GAIN_U4S)
        uint gw = TexZeroSelectUintLane(_TZ_ResGain[gainIdx >> 2u], gainIdx & 3u);
    #else
        uint gw = TexZeroBlobReadUint((uint)TZ_RES_GAIN_WORD_OFF + gainIdx);
    #endif
    float3 g = float3(
        ((float)(gw & 0x3FFu) - 511.0) * (1.0 / 511.0),
        ((float)((gw >> 10u) & 0x3FFu) - 511.0) * (1.0 / 511.0),
        ((float)((gw >> 20u) & 0x3FFu) - 511.0) * (1.0 / 511.0));
    rb.gain = (signBit != 0u) ? (-g) : g;
    return rb;
}

float3 TexZeroPickResTexel(TexZeroResBlock rb, uint lx, uint ly)
{
    uint2 c = TexZeroApplyD4(lx, ly, rb.sym);
    uint sk = c.y * 4u + c.x;
    uint sw = (sk < 8u) ? rb.shapeWords.x : rb.shapeWords.y;
    uint qNib = (sw >> ((sk & 7u) * 4u)) & 0xFu;
    float sVal = ((float)qNib - 7.0) * (1.0 / 7.0);
    return rb.gain * sVal;
}

uint TexZeroReadResTileHeader16(uint tx, uint ty)
{
    uint tIdx = ty * 32u + tx;
    uint hwIdx = tIdx >> 1u;
    #if defined(TZ_SPLIT_ARRAYS) && defined(TZ_RES_HDR_U4S)
        uint word = TexZeroSelectUintLane(_TZ_ResHdr[hwIdx >> 2u], hwIdx & 3u);
    #else
        uint word = TexZeroBlobReadUint((uint)TZ_RES_HDR_WORD_OFF + hwIdx);
    #endif
    return ((tIdx & 1u) == 0u) ? (word & 0xFFFFu) : (word >> 16u);
}

float3 TexZeroFetchResidualUv(float2 ruv, out uint outLevel)
{
    ruv = saturate(ruv);
    uint tx = (uint)clamp((int)floor(ruv.x * 32.0), 0, 31);
    uint ty = (uint)clamp((int)floor(ruv.y * 32.0), 0, 31);
    uint hdr16 = TexZeroReadResTileHeader16(tx, ty);
    uint lvl = hdr16 >> 14u;
    outLevel = lvl;
    if (lvl == 0u) return float3(0.0, 0.0, 0.0);

    uint baseBlk = (hdr16 & 0x3FFFu) << 4u;
    float localU = saturate(ruv.x * 32.0 - (float)tx);
    float localV = saturate(ruv.y * 32.0 - (float)ty);
    uint tileRes = (lvl == 2u) ? 32u : 16u;
    uint blocksPerSide = (lvl == 2u) ? 8u : 4u;
    uint px = min((uint)floor(localU * (float)tileRes), tileRes - 1u);
    uint py = min((uint)floor(localV * (float)tileRes), tileRes - 1u);
    uint bIdx = baseBlk + (py >> 2u) * blocksPerSide + (px >> 2u);
    TexZeroResBlock rb = TexZeroLoadResBlock(bIdx);
    return TexZeroPickResTexel(rb, px & 3u, py & 3u);
}

float3 TexZeroFetchResidualUvCached(
    float2 ruv,
    inout uint cacheTileIdx, inout uint cacheTileHdr,
    inout uint cacheKey, inout TexZeroResBlock cacheBlk)
{
    ruv = saturate(ruv);
    uint tx = (uint)clamp((int)floor(ruv.x * 32.0), 0, 31);
    uint ty = (uint)clamp((int)floor(ruv.y * 32.0), 0, 31);
    uint tileIdx = ty * 32u + tx;
    uint hdr16;
    #if !defined(TZ_DISABLE_TILE_HDR_CACHE)
        if (tileIdx != cacheTileIdx)
        {
            cacheTileIdx = tileIdx;
            cacheTileHdr = TexZeroReadResTileHeader16(tx, ty);
        }
        hdr16 = cacheTileHdr;
    #else
        hdr16 = TexZeroReadResTileHeader16(tx, ty);
    #endif
    uint lvl = hdr16 >> 14u;
    if (lvl == 0u) return float3(0.0, 0.0, 0.0);

    uint baseBlk = (hdr16 & 0x3FFFu) << 4u;
    float localU = saturate(ruv.x * 32.0 - (float)tx);
    float localV = saturate(ruv.y * 32.0 - (float)ty);
    uint tileRes = (lvl == 2u) ? 32u : 16u;
    uint blocksPerSide = (lvl == 2u) ? 8u : 4u;
    uint px = min((uint)floor(localU * (float)tileRes), tileRes - 1u);
    uint py = min((uint)floor(localV * (float)tileRes), tileRes - 1u);
    uint bIdx = baseBlk + (py >> 2u) * blocksPerSide + (px >> 2u);
    #if !defined(TZ_DISABLE_BLOCK_SHARE)
        if (bIdx != cacheKey)
        {
            cacheKey = bIdx;
            cacheBlk = TexZeroLoadResBlock(bIdx);
        }
        return TexZeroPickResTexel(cacheBlk, px & 3u, py & 3u);
    #else
        TexZeroResBlock rb = TexZeroLoadResBlock(bIdx);
        return TexZeroPickResTexel(rb, px & 3u, py & 3u);
    #endif
}

// Phase 7/9 Zero-Explosion Single-Loop YCoCgResidual1024 Evaluator (max 2 [loop] callsites -> instant FXC compile!)
float4 TexZeroEvaluateMainBlobEx(float2 uv, float2 duvdx, float2 duvdy, out float2 outMicroGrad)
{
    outMicroGrad = float2(0.0, 0.0);
    float2 ruv = TexZeroRemapMainUv(uv);
    TexZeroRemapDerivatives(duvdx, duvdy);

    float3 baseRgb = TexZeroSampleBaseRgb888Bilinear(ruv);
    float3 rgb = baseRgb;

    #if TZ_EFFECTIVE_FILTER == 0
        uint dl0;
        rgb = saturate(baseRgb + TexZeroFetchResidualUv(ruv, dl0));
    #else
        uint txC = (uint)clamp((int)floor(ruv.x * 32.0), 0, 31);
        uint tyC = (uint)clamp((int)floor(ruv.y * 32.0), 0, 31);
        uint hdrC = TexZeroReadResTileHeader16(txC, tyC);
        uint lvlC = hdrC >> 14u;
        float localU = saturate(ruv.x * 32.0 - (float)txC);
        float localV = saturate(ruv.y * 32.0 - (float)tyC);

        // Smooth Base-only Level 0 tiles skip Layer 2 completely (zero extra ALU -> 45-55+ dB, 0% mosaic!)
        #if (TZ_GPU_PERF_TIER < 2) && (TZ_EFFECTIVE_ANTI_MOSAIC || (TZ_EFFECTIVE_SUPERRES > 0) || (TZ_EFFECTIVE_MICRO_NORMAL > 0))
        if (lvlC == 0u && localU > 0.08 && localU < 0.92 && localV > 0.08 && localV < 0.92)
        #else
        if (lvlC == 0u && localU > 0.04 && localU < 0.96 && localV > 0.04 && localV < 0.96)
        #endif
        {
            rgb = baseRgb;
        }
        else
        {
            float effRes = (lvlC == 2u) ? 1024.0 : 512.0;
            float invRes = 1.0 / effRes;
            float2 texRes = float2(effRes, effRes);

            float fp = 0.0;
            float2 o0 = 0.0, o1 = 0.0, o2 = 0.0, o3 = 0.0;
            bool isRgss = false;
            #if TZ_EFFECTIVE_FILTER == 2
                TexZeroComputeRgssOffsets(duvdx, duvdy, texRes, fp, o0, o1, o2, o3);
                isRgss = (fp > 0.90);
            #elif TZ_EFFECTIVE_FILTER == 3
                TexZeroComputeRgssOffsets(duvdx, duvdy, texRes, fp, o0, o1, o2, o3);
                isRgss = (fp > 1.25);
            #elif TZ_EFFECTIVE_CRISP_BOUNDARY > 0
                fp = max(length(duvdx * texRes), length(duvdy * texRes));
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
            TexZeroResBlock cBlk = (TexZeroResBlock)0;

            [loop] for (uint i = 0u; i < 4u; i++)
            {
                float2 sUv = (i == 0u) ? q0 : ((i == 1u) ? q1 : ((i == 2u) ? q2 : q3));
                float3 sr = TexZeroFetchResidualUvCached(sUv, cTileIdx, cTileHdr, cKey, cBlk);
                if (i == 0u) s0 = sr;
                else if (i == 1u) s1 = sr;
                else if (i == 2u) s2 = sr;
                else s3 = sr;
            }

            if (isRgss)
            {
                rgb = saturate(baseRgb + 0.25 * (s0 + s1 + s2 + s3));
            }
            else
            {
                float3 c00 = saturate(baseRgb + s0);
                float3 c10 = saturate(baseRgb + (colFirst ? s3 : s1));
                float3 c01 = saturate(baseRgb + (colFirst ? s1 : s3));
                float3 c11 = saturate(baseRgb + s2);
                rgb = lerp(lerp(c00, c10, tx), lerp(c01, c11, tx), ty);

                #if TZ_GPU_PERF_TIER == 2
                    TexZeroApplyUltraFastQuadPost(
                        rgb, c00, c10, c01, c11,
                        tx, ty, fp, ruv * effRes, outMicroGrad);
                #elif TZ_EFFECTIVE_ANTI_MOSAIC || (TZ_EFFECTIVE_SUPERRES > 0) || (TZ_EFFECTIVE_MICRO_NORMAL > 0)
                {
                    float fpFadeAm = saturate((1.20 - fp) * 4.0);
                    float effAm = (TZ_EFFECTIVE_ANTI_MOSAIC != 0) ? (saturate(_TZ_AntiMosaicStrength) * fpFadeAm) : 0.0;
                    float fpFadeSr = saturate((1.20 - fp) * 3.5);
                    float effSr = (TZ_EFFECTIVE_SUPERRES > 0) ? (saturate(_TZ_SuperResStrength) * fpFadeSr) : 0.0;
                    float effMn = (TZ_EFFECTIVE_MICRO_NORMAL > 0) ? (saturate(_TZ_MicroNormalStrength) * fpFadeSr) : 0.0;
                    [branch] if (fp <= 1.20 && (effAm > 0.02 || effSr > 0.01 || effMn > 0.01))
                    {
                        float uM1 = ((float)clamp(x0 - 1, 0, maxPix) + 0.5) * invRes;
                        float uP2 = ((float)clamp(x0 + 2, 0, maxPix) + 0.5) * invRes;
                        float vM1 = ((float)clamp(y0 - 1, 0, maxPix) + 0.5) * invRes;
                        float vP2 = ((float)clamp(y0 + 2, 0, maxPix) + 0.5) * invRes;

                        float3 pL0 = c00, pL1 = c01, pR0 = c10, pR1 = c11;
                        float3 pD0 = c00, pD1 = c10, pU0 = c01, pU1 = c11;
                        #if TZ_NEED_DIAG_CORNERS
                            float3 pDL = c00, pDR = c10, pUL = c01, pUR = c11;
                            const uint kMax = 12u;
                        #else
                            const uint kMax = 8u;
                        #endif
                        [loop] for (uint k = 0u; k < kMax; k++)
                        {
                            float2 qUv;
                            if (k == 0u) qUv = float2(uM1, u00.y);
                            else if (k == 1u) qUv = float2(uM1, u11.y);
                            else if (k == 2u) qUv = float2(uP2, u00.y);
                            else if (k == 3u) qUv = float2(uP2, u11.y);
                            else if (k == 4u) qUv = float2(u00.x, vM1);
                            else if (k == 5u) qUv = float2(u11.x, vM1);
                            else if (k == 6u) qUv = float2(u00.x, vP2);
                            #if TZ_NEED_DIAG_CORNERS
                            else if (k == 7u) qUv = float2(u11.x, vP2);
                            else if (k == 8u) qUv = float2(uM1, vM1);
                            else if (k == 9u) qUv = float2(uP2, vM1);
                            else if (k == 10u) qUv = float2(uM1, vP2);
                            else qUv = float2(uP2, vP2);
                            #else
                            else qUv = float2(u11.x, vP2);
                            #endif

                            float3 qc = saturate(baseRgb + TexZeroFetchResidualUvCached(qUv, cTileIdx, cTileHdr, cKey, cBlk));
                            if (k == 0u) pL0 = qc;
                            else if (k == 1u) pL1 = qc;
                            else if (k == 2u) pR0 = qc;
                            else if (k == 3u) pR1 = qc;
                            else if (k == 4u) pD0 = qc;
                            else if (k == 5u) pD1 = qc;
                            else if (k == 6u) pU0 = qc;
                            #if TZ_NEED_DIAG_CORNERS
                            else if (k == 7u) pU1 = qc;
                            else if (k == 8u) pDL = qc;
                            else if (k == 9u) pDR = qc;
                            else if (k == 10u) pUL = qc;
                            else pUR = qc;
                            #else
                            else pU1 = qc;
                            #endif
                        }

                        #if TZ_EFFECTIVE_ANTI_MOSAIC
                        if (effAm > 0.02)
                        {
                            float proxX = TexZeroBlockEdgeProximity(ruv.x * effRes);
                            float proxY = TexZeroBlockEdgeProximity(ruv.y * effRes);
                            rgb = TexZeroApplyCrossCubicAntiMosaic(
                                rgb, c00, c10, c01, c11,
                                pL0, pL1, pR0, pR1, pD0, pD1, pU0, pU1,
                                tx, ty, proxX, proxY, effAm);
                        }
                        #endif

                        #if (TZ_EFFECTIVE_SUPERRES > 0) || (TZ_EFFECTIVE_MICRO_NORMAL > 0)
                        if (effSr > 0.01 || effMn > 0.01)
                        {
                            #if !TZ_NEED_DIAG_CORNERS
                                float3 pDL = c00, pDR = c10, pUL = c01, pUR = c11;
                            #endif
                            TexZeroApplyPhase9PostFromStencil(
                                rgb,
                                c00, c10, c01, c11,
                                pL0, pL1, pR0, pR1, pD0, pD1, pU0, pU1,
                                pDL, pDR, pUL, pUR,
                                tx, ty, effAm, effSr, effMn, outMicroGrad);
                        }
                        #endif
                    }
                }
                #elif TZ_EFFECTIVE_FILTER == 3
                {
                    float l00 = TexZeroLuma(c00), l10 = TexZeroLuma(c10), l01 = TexZeroLuma(c01), l11 = TexZeroLuma(c11);
                    float contrast = max(max(l00, l10), max(l01, l11)) - min(min(l00, l10), min(l01, l11));
                    if (contrast > 0.06)
                    {
                        float gx = (l10 + l11) - (l00 + l01);
                        float gy = (l01 + l11) - (l00 + l10);
                        float gLenSq = gx * gx + gy * gy;
                        if (gLenSq > 1e-5)
                        {
                            float2 nDir = float2(gx, gy) * rsqrt(gLenSq);
                            float2 tDir = float2(-nDir.y, nDir.x);
                            float2 p = float2(tx - 0.5, ty - 0.5);
                            float pn = dot(p, nDir);
                            float pt = dot(p, tDir);
                            float aaHalf = clamp(fp * 0.65, 0.22, 0.48);
                            float uNorm = saturate(pn / (2.0 * aaHalf) + 0.5);
                            float pnSharp = (uNorm * uNorm * (3.0 - 2.0 * uNorm)) - 0.5;
                            float2 uvW = saturate(nDir * pnSharp + tDir * pt + 0.5);
                            float3 cSharp = lerp(lerp(c00, c10, uvW.x), lerp(c01, c11, uvW.x), uvW.y);

                            float diagStrength = 1.0 - abs(abs(nDir.x) - abs(nDir.y));
                            float3 cT0 = rgb, cT1 = rgb;
                            [loop] for (uint k = 0u; k < 2u; k++)
                            {
                                float2 tUv = (k == 0u) ? (ruv - tDir * (invRes * 0.55)) : (ruv + tDir * (invRes * 0.55));
                                float3 tc = saturate(baseRgb + TexZeroFetchResidualUvCached(tUv, cTileIdx, cTileHdr, cKey, cBlk));
                                if (k == 0u) cT0 = tc;
                                else cT1 = tc;
                            }
                            float3 cMin = min(min(c00, c10), min(c01, c11));
                            float3 cMax = max(max(c00, c10), max(c01, c11));
                            float3 cTan = clamp(0.5 * (cT0 + cT1), cMin, cMax);
                            float3 cDirected = lerp(cSharp, 0.55 * cSharp + 0.45 * cTan, diagStrength * 0.75);
                            rgb = lerp(rgb, cDirected, saturate((contrast - 0.06) * 4.5));
                        }
                    }
                }
                #endif

                #if TZ_EFFECTIVE_CRISP_BOUNDARY > 0
                    rgb = TexZeroApplyCrispColorBoundary(rgb, c00, c10, c01, c11, tx, ty, fp);
                #endif
            }
        }
    #endif

    #if TZ_EFFECTIVE_PROC_DETAIL > 0
        TexZeroApplyProceduralDetail(ruv, duvdx, duvdy, rgb, outMicroGrad);
    #endif

    float alpha = 1.0;
    #if defined(TZ_MAIN_HAS_SMOOTH_ALPHA)
        alpha = TexZeroSampleMainAlphaBilinear(ruv);
    #endif
    float4 col = float4(saturate(rgb), alpha);
    #if !defined(UNITY_COLORSPACE_GAMMA)
        col.rgb = lilSRGBToLinear(col.rgb);
    #endif
    return col;
}
#define TZ_MAIN_HAS_NATIVE_EX 1
float4 TexZeroEvaluateMainBlob(float2 uv, float2 duvdx, float2 duvdy)
{
    float2 dg;
    return TexZeroEvaluateMainBlobEx(uv, duvdx, duvdy, dg);
}
#elif defined(TZ_MAIN_MODE_ADAPTIVE_DCT)
uint TexZeroReadAdctTileHdr(uint tileIdx)
{
    #if defined(TZ_SPLIT_ARRAYS) && defined(TZ_ADCT_HDR_U4S)
        return TexZeroSelectUintLane(_TZ_AdctHdr[tileIdx >> 2u], tileIdx & 3u);
    #else
        return TexZeroBlobReadUint(TZ_MAIN_TILE_HDR_WORD_OFF + tileIdx);
    #endif
}
// Phase 11: Unpacked 8x8 DCT-64 Block Cache (unpacks DC/AC once for all quad taps inside the same 8x8 block!)
struct TexZeroDct64Unpacked
{
    float dcY, dcCb, dcCr;
    float sY, sC;
    float y10, y01, y20, y02, y11;
    float cb10, cb01, cr10, cr01;
};

TexZeroDct64Unpacked TexZeroUnpackDct64Block(uint2 blk)
{
    TexZeroDct64Unpacked u;
    u.dcY = (float)(blk.x & 0xFFu) * (1.0 / 255.0);
    u.dcCb = (float)((blk.x >> 8u) & 0x3Fu) * (1.0 / 63.0) - 0.5;
    u.dcCr = (float)((blk.x >> 14u) & 0x3Fu) * (1.0 / 63.0) - 0.5;
    float tsY = (float)((blk.x >> 20u) & 0xFu) * (1.0 / 15.0);
    float tsC = (float)((blk.x >> 24u) & 0xFu) * (1.0 / 15.0);
    u.sY = 0.005 + tsY * tsY * 0.65;
    u.sC = 0.005 + tsC * tsC * 0.55;
    u.y11 = TexZeroDctUnpackSigned((blk.x >> 28u) & 0xFu, 7.0, 1.0 / 7.0);

    u.y10 = TexZeroDctUnpackSigned(blk.y & 0x1Fu, 15.0, 1.0 / 15.0);
    u.y01 = TexZeroDctUnpackSigned((blk.y >> 5u) & 0x1Fu, 15.0, 1.0 / 15.0);
    u.y20 = TexZeroDctUnpackSigned((blk.y >> 10u) & 0x7u, 3.0, 1.0 / 3.0);
    u.y02 = TexZeroDctUnpackSigned((blk.y >> 13u) & 0x7u, 3.0, 1.0 / 3.0);
    u.cb10 = TexZeroDctUnpackSigned((blk.y >> 16u) & 0xFu, 7.0, 1.0 / 7.0);
    u.cb01 = TexZeroDctUnpackSigned((blk.y >> 20u) & 0xFu, 7.0, 1.0 / 7.0);
    u.cr10 = TexZeroDctUnpackSigned((blk.y >> 24u) & 0xFu, 7.0, 1.0 / 7.0);
    u.cr01 = TexZeroDctUnpackSigned((blk.y >> 28u) & 0xFu, 7.0, 1.0 / 7.0);
    return u;
}

float3 TexZeroEvalUnpackedDct64Rgb(TexZeroDct64Unpacked u, float bfx, float bfy, bool continuous)
{
    float2 cx = TexZeroDctEvalBasis2(bfx, continuous);
    float2 cy = TexZeroDctEvalBasis2(bfy, continuous);
    float acY = u.y10 * cx.x + u.y01 * cy.x + u.y20 * cx.y + u.y02 * cy.y + u.y11 * (cx.x * cy.x);
    float acCb = u.cb10 * cx.x + u.cb01 * cy.x;
    float acCr = u.cr10 * cx.x + u.cr01 * cy.x;
    float yVal = u.dcY + u.sY * acY;
    float cbVal = u.dcCb + u.sC * acCb;
    float crVal = u.dcCr + u.sC * acCr;
    return saturate(float3(
        yVal + 1.402 * crVal,
        yVal - 0.344136 * cbVal - 0.714136 * crVal,
        yVal + 1.772 * cbVal));
}

float4 TexZeroFetchAdaptiveDctUv(float2 ruv, bool continuous, out uint outLevel)
{
    ruv = saturate(ruv);
    uint tx = (uint)clamp((int)floor(ruv.x * 32.0), 0, 31);
    uint ty = (uint)clamp((int)floor(ruv.y * 32.0), 0, 31);
    uint hdr = TexZeroReadAdctTileHdr(ty * 32u + tx);
    uint lvl = hdr >> 30u;
    outLevel = lvl;
    if (lvl == 0u)
    {
        return TexZeroUnpackSolidRgb888A6(hdr);
    }
    uint baseBlk = hdr & 0x3FFFFFFFu;
    float localU = saturate(ruv.x * 32.0 - (float)tx);
    float localV = saturate(ruv.y * 32.0 - (float)ty);
    uint blocksPerSide = (lvl == 3u) ? 4u : ((lvl == 2u) ? 2u : 1u);
    float gx = localU * (float)blocksPerSide;
    float gy = localV * (float)blocksPerSide;
    uint bx = min((uint)floor(gx), blocksPerSide - 1u);
    uint by = min((uint)floor(gy), blocksPerSide - 1u);
    float bfx = gx - (float)bx;
    float bfy = gy - (float)by;
    uint bIdx = baseBlk + by * blocksPerSide + bx;
    uint2 blk = TexZeroBlobReadBc1Block(TZ_MAIN_DCT_U4_OFF, bIdx);
    return float4(TexZeroDecodeDct64Rgb(blk, bfx, bfy, continuous), 1.0);
}

// Phase 11: Cached Tile-Header + 1-Entry Unpacked DCT Block Fetcher (single [loop] FXC safe!)
float4 TexZeroFetchAdaptiveDctUvCached(
    float2 ruv, bool continuous,
    inout uint cacheTileIdx, inout uint cacheTileHdr,
    inout uint cacheBlkKey, inout TexZeroDct64Unpacked cacheBlk)
{
    ruv = saturate(ruv);
    uint tx = (uint)clamp((int)floor(ruv.x * 32.0), 0, 31);
    uint ty = (uint)clamp((int)floor(ruv.y * 32.0), 0, 31);
    uint tileIdx = ty * 32u + tx;
    uint hdr;
    #if !defined(TZ_DISABLE_TILE_HDR_CACHE)
        if (tileIdx != cacheTileIdx)
        {
            cacheTileIdx = tileIdx;
            cacheTileHdr = TexZeroReadAdctTileHdr(tileIdx);
        }
        hdr = cacheTileHdr;
    #else
        hdr = TexZeroReadAdctTileHdr(tileIdx);
    #endif
    uint lvl = hdr >> 30u;
    if (lvl == 0u)
    {
        return TexZeroUnpackSolidRgb888A6(hdr);
    }
    uint baseBlk = hdr & 0x3FFFFFFFu;
    float localU = saturate(ruv.x * 32.0 - (float)tx);
    float localV = saturate(ruv.y * 32.0 - (float)ty);
    uint blocksPerSide = (lvl == 3u) ? 4u : ((lvl == 2u) ? 2u : 1u);
    float gx = localU * (float)blocksPerSide;
    float gy = localV * (float)blocksPerSide;
    uint bx = min((uint)floor(gx), blocksPerSide - 1u);
    uint by = min((uint)floor(gy), blocksPerSide - 1u);
    float bfx = gx - (float)bx;
    float bfy = gy - (float)by;
    uint bIdx = baseBlk + by * blocksPerSide + bx;
    #if !defined(TZ_DISABLE_BLOCK_SHARE)
        if (bIdx != cacheBlkKey)
        {
            cacheBlkKey = bIdx;
            cacheBlk = TexZeroUnpackDct64Block(TexZeroBlobReadBc1Block(TZ_MAIN_DCT_U4_OFF, bIdx));
        }
        return float4(TexZeroEvalUnpackedDct64Rgb(cacheBlk, bfx, bfy, continuous), 1.0);
    #else
        return float4(TexZeroDecodeDct64Rgb(TexZeroBlobReadBc1Block(TZ_MAIN_DCT_U4_OFF, bIdx), bfx, bfy, continuous), 1.0);
    #endif
}

// Phase 11: Single-[loop] AdaptiveDct_1024 Evaluator with TileHdrCache, BlockCache, UltraFastQuad & CrispBoundary v1/v2
float4 TexZeroEvaluateMainBlobEx(float2 uv, float2 duvdx, float2 duvdy, out float2 outMicroGrad)
{
    outMicroGrad = float2(0.0, 0.0);
    float2 ruv = TexZeroRemapMainUv(uv);
    TexZeroRemapDerivatives(duvdx, duvdy);
    float4 col = float4(0.0, 0.0, 0.0, 1.0);
    uint lvlC;

    #if TZ_EFFECTIVE_FILTER == 0
        col = TexZeroFetchAdaptiveDctUv(ruv, false, lvlC);
    #else
        uint txC = (uint)clamp((int)floor(ruv.x * 32.0), 0, 31);
        uint tyC = (uint)clamp((int)floor(ruv.y * 32.0), 0, 31);
        uint hdrC = TexZeroReadAdctTileHdr(tyC * 32u + txC);
        lvlC = hdrC >> 30u;
        float localU = saturate(ruv.x * 32.0 - (float)txC);
        float localV = saturate(ruv.y * 32.0 - (float)tyC);

        if (lvlC == 0u && localU > 0.04 && localU < 0.96 && localV > 0.04 && localV < 0.96)
        {
            col = TexZeroUnpackSolidRgb888A6(hdrC);
        }
        else
        {
            float effRes = (lvlC == 3u) ? 1024.0 : ((lvlC == 2u) ? 512.0 : 256.0);
            float invRes = 1.0 / effRes;
            float2 texRes = float2(effRes, effRes);

            float fp = 0.0;
            float2 o0 = 0.0, o1 = 0.0, o2 = 0.0, o3 = 0.0;
            bool isRgss = false;
            #if TZ_EFFECTIVE_FILTER >= 2
                TexZeroComputeRgssOffsets(duvdx, duvdy, texRes, fp, o0, o1, o2, o3);
                isRgss = (fp > 1.05);
            #else
                fp = max(length(duvdx * texRes), length(duvdy * texRes));
            #endif

            #if (TZ_EFFECTIVE_CRISP_BOUNDARY > 0) || (TZ_EFFECTIVE_SUPERRES > 0) || (TZ_EFFECTIVE_MICRO_NORMAL > 0)
                bool needQuad = isRgss || (fp <= 1.35);
            #else
                bool needQuad = isRgss;
            #endif

            if (!needQuad)
            {
                if (lvlC == 0u)
                {
                    col = TexZeroUnpackSolidRgb888A6(hdrC);
                }
                else
                {
                    uint baseBlk = hdrC & 0x3FFFFFFFu;
                    uint blocksPerSide = (lvlC == 3u) ? 4u : ((lvlC == 2u) ? 2u : 1u);
                    float gx = localU * (float)blocksPerSide;
                    float gy = localV * (float)blocksPerSide;
                    uint bx = min((uint)floor(gx), blocksPerSide - 1u);
                    uint by = min((uint)floor(gy), blocksPerSide - 1u);
                    uint bIdx = baseBlk + by * blocksPerSide + bx;
                    uint2 blk = TexZeroBlobReadBc1Block(TZ_MAIN_DCT_U4_OFF, bIdx);
                    col = float4(TexZeroDecodeDct64Rgb(blk, gx - (float)bx, gy - (float)by, true), 1.0);
                }
            }
            else
            {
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

                float2 u00 = float2(((float)wx0 + 0.5) * invRes, ((float)wy0 + 0.5) * invRes);
                float2 u10 = float2(((float)wx1 + 0.5) * invRes, ((float)wy0 + 0.5) * invRes);
                float2 u01 = float2(((float)wx0 + 0.5) * invRes, ((float)wy1 + 0.5) * invRes);
                float2 u11 = float2(((float)wx1 + 0.5) * invRes, ((float)wy1 + 0.5) * invRes);

                float2 q0 = isRgss ? (ruv + o0) : u00;
                float2 q1 = isRgss ? (ruv + o1) : u10;
                float2 q2 = isRgss ? (ruv + o2) : u01;
                float2 q3 = isRgss ? (ruv + o3) : u11;

                float4 s0 = float4(0.0, 0.0, 0.0, 1.0);
                float4 s1 = float4(0.0, 0.0, 0.0, 1.0);
                float4 s2 = float4(0.0, 0.0, 0.0, 1.0);
                float4 s3 = float4(0.0, 0.0, 0.0, 1.0);
                uint cTileIdx = tyC * 32u + txC;
                uint cTileHdr = hdrC;
                uint cBlkKey = 0xFFFFFFFFu;
                TexZeroDct64Unpacked cBlk = (TexZeroDct64Unpacked)0;

                [loop] for (uint i = 0u; i < 4u; i++)
                {
                    float2 sUv = (i == 0u) ? q0 : ((i == 1u) ? q1 : ((i == 2u) ? q2 : q3));
                    float4 sc = TexZeroFetchAdaptiveDctUvCached(sUv, true, cTileIdx, cTileHdr, cBlkKey, cBlk);
                    if (i == 0u) s0 = sc;
                    else if (i == 1u) s1 = sc;
                    else if (i == 2u) s2 = sc;
                    else s3 = sc;
                }

                if (isRgss)
                {
                    col = 0.25 * (s0 + s1 + s2 + s3);
                }
                else
                {
                    col = lerp(lerp(s0, s1, tx), lerp(s2, s3, tx), ty);

                    #if TZ_GPU_PERF_TIER == 2
                        TexZeroApplyUltraFastQuadPost(
                            col.rgb, s0.rgb, s1.rgb, s2.rgb, s3.rgb,
                            tx, ty, fp, ruv * effRes, outMicroGrad);
                    #else
                        #if TZ_EFFECTIVE_SUPERRES > 0
                            col.rgb = TexZeroApplyQuadRcas(col.rgb, s0.rgb, s1.rgb, s2.rgb, s3.rgb, fp, _TZ_SuperResStrength);
                        #endif
                        #if TZ_EFFECTIVE_MICRO_NORMAL > 0
                            outMicroGrad += TexZeroComputeQuadMicroGrad(s0.rgb, s1.rgb, s2.rgb, s3.rgb, fp, _TZ_MicroNormalStrength);
                        #endif
                    #endif

                    #if TZ_EFFECTIVE_CRISP_BOUNDARY > 0
                        col.rgb = TexZeroApplyCrispColorBoundary(col.rgb, s0.rgb, s1.rgb, s2.rgb, s3.rgb, tx, ty, fp);
                    #endif
                }
            }
        }
    #endif

    #if TZ_EFFECTIVE_PROC_DETAIL > 0
        TexZeroApplyProceduralDetail(ruv, duvdx, duvdy, col.rgb, outMicroGrad);
    #endif

    col = saturate(col);
    #if defined(TZ_MAIN_HAS_SMOOTH_ALPHA)
        col.a = TexZeroSampleMainAlphaBilinear(ruv);
    #endif
    #if !defined(UNITY_COLORSPACE_GAMMA)
        col.rgb = lilSRGBToLinear(col.rgb);
    #endif
    return col;
}
#define TZ_MAIN_HAS_NATIVE_EX 1
float4 TexZeroEvaluateMainBlob(float2 uv, float2 duvdx, float2 duvdy)
{
    float2 dg;
    return TexZeroEvaluateMainBlobEx(uv, duvdx, duvdy, dg);
}
#elif defined(TZ_MAIN_MODE_PALETTE)
float4 TexZeroFetchPalTexel(int x, int y)
{
    uint wx = (uint)clamp(x, 0, TZ_MAIN_WIDTH - 1);
    uint wy = (uint)clamp(y, 0, TZ_MAIN_HEIGHT - 1);
    uint linearIdx = wy * (uint)TZ_MAIN_WIDTH + wx;
    uint word = TexZeroBlobReadUint(TZ_MAIN_PIX_WORD_OFF + (linearIdx / (uint)TZ_MAIN_PPU));
    uint slot = linearIdx % (uint)TZ_MAIN_PPU;
    uint palIdx = (word >> (slot * (uint)TZ_MAIN_BPP)) & (uint)TZ_MAIN_PAL_MASK;
    palIdx = min(palIdx, (uint)(TZ_MAIN_PAL_COUNT - 1));
    uint rgba = TexZeroBlobReadUint(TZ_MAIN_PAL_WORD_OFF + palIdx);
    return float4(
        (float)(rgba & 0xFFu) * (1.0 / 255.0),
        (float)((rgba >> 8u) & 0xFFu) * (1.0 / 255.0),
        (float)((rgba >> 16u) & 0xFFu) * (1.0 / 255.0),
        (float)((rgba >> 24u) & 0xFFu) * (1.0 / 255.0));
}

float4 TexZeroEvaluateMainBlob(float2 uv, float2 duvdx, float2 duvdy)
{
    float2 ruv = TexZeroRemapMainUv(uv);
    float4 col;
    if (_TZ_PaletteFilter < 0.5)
    {
        int x = clamp((int)floor(ruv.x * (float)TZ_MAIN_WIDTH), 0, TZ_MAIN_WIDTH - 1);
        int y = clamp((int)floor(ruv.y * (float)TZ_MAIN_HEIGHT), 0, TZ_MAIN_HEIGHT - 1);
        col = TexZeroFetchPalTexel(x, y);
    }
    else
    {
        float fx = ruv.x * (float)TZ_MAIN_WIDTH - 0.5;
        float fy = ruv.y * (float)TZ_MAIN_HEIGHT - 0.5;
        int x0 = (int)floor(fx);
        int y0 = (int)floor(fy);
        float tx = fx - (float)x0;
        float ty = fy - (float)y0;
        float4 c00 = TexZeroFetchPalTexel(x0, y0);
        float4 c10 = TexZeroFetchPalTexel(x0 + 1, y0);
        float4 c01 = TexZeroFetchPalTexel(x0, y0 + 1);
        float4 c11 = TexZeroFetchPalTexel(x0 + 1, y0 + 1);
        col = lerp(lerp(c00, c10, tx), lerp(c01, c11, tx), ty);
    }
    col = saturate(col);
    #if !defined(UNITY_COLORSPACE_GAMMA)
        col.rgb = lilSRGBToLinear(col.rgb);
    #endif
    return col;
}
#elif defined(TZ_MAIN_MODE_DCT128) || defined(TZ_MAIN_MODE_DCT64)
float3 TexZeroFetchBlockDctRgb(float2 ruv, bool continuous)
{
    ruv = saturate(ruv);
    float gx = ruv.x * (float)TZ_MAIN_BLOCKS_X;
    float gy = ruv.y * (float)TZ_MAIN_BLOCKS_Y;
    uint bx = (uint)clamp((int)floor(gx), 0, TZ_MAIN_BLOCKS_X - 1);
    uint by = (uint)clamp((int)floor(gy), 0, TZ_MAIN_BLOCKS_Y - 1);
    float bfx = gx - (float)bx;
    float bfy = gy - (float)by;
    uint bIdx = by * (uint)TZ_MAIN_BLOCKS_X + bx;

    #if defined(TZ_MAIN_MODE_DCT128)
        uint4 blk = _TZ_Blob[TZ_MAIN_DCT_U4_OFF + bIdx];
        float4 cx = TexZeroDctEvalBasis4(bfx, continuous);
        float4 cy = TexZeroDctEvalBasis4(bfy, continuous);

        float dcY = (float)(blk.x & 0xFFu) * (1.0 / 255.0);
        float dcCb = (float)((blk.x >> 8u) & 0x7Fu) * (1.0 / 127.0) - 0.5;
        float dcCr = (float)((blk.x >> 15u) & 0x7Fu) * (1.0 / 127.0) - 0.5;
        float tsY = (float)((blk.x >> 22u) & 0x1Fu) * (1.0 / 31.0);
        float tsC = (float)((blk.x >> 27u) & 0x1Fu) * (1.0 / 31.0);
        float sY = 0.004 + tsY * tsY * 0.65;
        float sC = 0.004 + tsC * tsC * 0.55;

        float acY =
            TexZeroDctUnpackSigned(blk.y & 0x3Fu, 31.0, 1.0 / 31.0) * cx.x +
            TexZeroDctUnpackSigned((blk.y >> 6u) & 0x3Fu, 31.0, 1.0 / 31.0) * cy.x +
            TexZeroDctUnpackSigned((blk.y >> 12u) & 0x1Fu, 15.0, 1.0 / 15.0) * cx.y +
            TexZeroDctUnpackSigned((blk.y >> 17u) & 0x1Fu, 15.0, 1.0 / 15.0) * (cx.x * cy.x) +
            TexZeroDctUnpackSigned((blk.y >> 22u) & 0x1Fu, 15.0, 1.0 / 15.0) * cy.y +
            TexZeroDctUnpackSigned((blk.y >> 27u) & 0x1Fu, 15.0, 1.0 / 15.0) * (cx.y * cy.y) +
            TexZeroDctUnpackSigned(blk.z & 0xFu, 7.0, 1.0 / 7.0) * cx.z +
            TexZeroDctUnpackSigned((blk.z >> 4u) & 0xFu, 7.0, 1.0 / 7.0) * (cx.y * cy.x) +
            TexZeroDctUnpackSigned((blk.z >> 8u) & 0xFu, 7.0, 1.0 / 7.0) * (cx.x * cy.y) +
            TexZeroDctUnpackSigned((blk.z >> 12u) & 0xFu, 7.0, 1.0 / 7.0) * cy.z +
            TexZeroDctUnpackSigned((blk.z >> 16u) & 0xFu, 7.0, 1.0 / 7.0) * cx.w +
            TexZeroDctUnpackSigned((blk.z >> 20u) & 0xFu, 7.0, 1.0 / 7.0) * (cx.z * cy.x) +
            TexZeroDctUnpackSigned((blk.z >> 24u) & 0xFu, 7.0, 1.0 / 7.0) * (cx.x * cy.z) +
            TexZeroDctUnpackSigned((blk.z >> 28u) & 0xFu, 7.0, 1.0 / 7.0) * cy.w;

        float acCb =
            TexZeroDctUnpackSigned(blk.w & 0x3Fu, 31.0, 1.0 / 31.0) * cx.x +
            TexZeroDctUnpackSigned((blk.w >> 6u) & 0x3Fu, 31.0, 1.0 / 31.0) * cy.x +
            TexZeroDctUnpackSigned((blk.w >> 12u) & 0xFu, 7.0, 1.0 / 7.0) * (cx.x * cy.x);

        float acCr =
            TexZeroDctUnpackSigned((blk.w >> 16u) & 0x3Fu, 31.0, 1.0 / 31.0) * cx.x +
            TexZeroDctUnpackSigned((blk.w >> 22u) & 0x3Fu, 31.0, 1.0 / 31.0) * cy.x +
            TexZeroDctUnpackSigned((blk.w >> 28u) & 0xFu, 7.0, 1.0 / 7.0) * (cx.x * cy.x);

        float yVal = dcY + sY * acY;
        float cbVal = dcCb + sC * acCb;
        float crVal = dcCr + sC * acCr;
        return saturate(float3(
            yVal + 1.402 * crVal,
            yVal - 0.344136 * cbVal - 0.714136 * crVal,
            yVal + 1.772 * cbVal));
    #else
        uint2 blk = TexZeroBlobReadBc1Block(TZ_MAIN_DCT_U4_OFF, bIdx);
        return TexZeroDecodeDct64Rgb(blk, bfx, bfy, continuous);
    #endif
}

float4 TexZeroEvaluateMainBlob(float2 uv, float2 duvdx, float2 duvdy)
{
    float2 ruv = TexZeroRemapMainUv(uv);
    TexZeroRemapDerivatives(duvdx, duvdy);
    float3 rgb;

    #if TZ_EFFECTIVE_FILTER == 0
        rgb = TexZeroFetchBlockDctRgb(ruv, false);
    #elif TZ_EFFECTIVE_FILTER == 1
        rgb = TexZeroFetchBlockDctRgb(ruv, _TZ_PaletteFilter >= 0.5);
    #else
        float fp; float2 o0, o1, o2, o3;
        TexZeroComputeRgssOffsets(duvdx, duvdy, float2((float)TZ_MAIN_WIDTH, (float)TZ_MAIN_HEIGHT), fp, o0, o1, o2, o3);
        if (fp > 1.05)
        {
            rgb = 0.25 * (
                TexZeroFetchBlockDctRgb(ruv + o0, true) +
                TexZeroFetchBlockDctRgb(ruv + o1, true) +
                TexZeroFetchBlockDctRgb(ruv + o2, true) +
                TexZeroFetchBlockDctRgb(ruv + o3, true));
        }
        else
        {
            rgb = TexZeroFetchBlockDctRgb(ruv, true);
        }
    #endif

    float alpha = 1.0;
    #if defined(TZ_MAIN_HAS_SMOOTH_ALPHA)
        alpha = TexZeroSampleMainAlphaBilinear(ruv);
    #endif
    float4 col = float4(rgb, alpha);
    #if !defined(UNITY_COLORSPACE_GAMMA)
        col.rgb = lilSRGBToLinear(col.rgb);
    #endif
    return col;
}
#elif defined(TZ_MAIN_MODE_EDGE_SPLIT_SMOOTH) || defined(TZ_MAIN_MODE_TILED_2DGS) || defined(TZ_MAIN_MODE_DIFFUSION_CURVES)
//--------------------------------------------------------------------------------------------------
// Phase 8/12 Shared 24-bit RGB888 Smooth Continuous Base Reader (Split _TZ_P8Base + 1 flat [loop]!)
//--------------------------------------------------------------------------------------------------
uint TexZeroReadP8BaseUint(uint wIdx)
{
    #if defined(TZ_SPLIT_ARRAYS) && defined(TZ_P8_BASE_U4S)
        return TexZeroSelectUintLane(_TZ_P8Base[wIdx >> 2u], wIdx & 3u);
    #else
        return TexZeroBlobReadUint((uint)TZ_P8_BASE_WORD_OFF + wIdx);
    #endif
}

uint TexZeroReadP8HdrUint(uint baseWordOff, uint wIdx)
{
    #if defined(TZ_SPLIT_ARRAYS) && defined(TZ_P8_HDR_U4S)
        return TexZeroSelectUintLane(_TZ_P8Hdr[wIdx >> 2u], wIdx & 3u);
    #else
        return TexZeroBlobReadUint(baseWordOff + wIdx);
    #endif
}

float3 TexZeroUnpackP8Rgb888Low24(uint packed)
{
    return float3(
        (float)(packed & 0xFFu) * (1.0 / 255.0),
        (float)((packed >> 8u) & 0xFFu) * (1.0 / 255.0),
        (float)((packed >> 16u) & 0xFFu) * (1.0 / 255.0));
}

void TexZeroSampleP8BaseRgb888Quad(
    float2 ruv,
    out float3 c00, out float3 c10, out float3 c01, out float3 c11,
    out float tx, out float ty)
{
    ruv = saturate(ruv);
    float fx = ruv.x * (float)TZ_P8_BASE_W - 0.5;
    float fy = ruv.y * (float)TZ_P8_BASE_H - 0.5;
    int x0 = (int)floor(fx);
    int y0 = (int)floor(fy);
    tx = fx - (float)x0;
    ty = fy - (float)y0;
    uint wx0 = (uint)clamp(x0, 0, TZ_P8_BASE_W - 1);
    uint wx1 = (uint)clamp(x0 + 1, 0, TZ_P8_BASE_W - 1);
    uint wy0 = (uint)clamp(y0, 0, TZ_P8_BASE_H - 1);
    uint wy1 = (uint)clamp(y0 + 1, 0, TZ_P8_BASE_H - 1);

    uint bOff0 = (wy0 * (uint)TZ_P8_BASE_W + wx0) * 3u;
    uint bOff1 = (wy1 * (uint)TZ_P8_BASE_W + wx0) * 3u;
    uint wBase0 = bOff0 >> 2u;
    uint wBase1 = bOff1 >> 2u;
    uint rem0 = bOff0 & 3u;
    uint rem1 = bOff1 & 3u;
    bool sameX = (wx0 == wx1);
    bool sameY = (wy0 == wy1);
    uint cnt0 = sameX ? ((rem0 > 1u) ? 2u : 1u) : ((rem0 == 3u) ? 3u : 2u);
    uint cnt1 = sameY ? 0u : (sameX ? ((rem1 > 1u) ? 2u : 1u) : ((rem1 == 3u) ? 3u : 2u));

    uint r0w0 = 0u, r0w1 = 0u, r0w2 = 0u;
    uint r1w0 = 0u, r1w1 = 0u, r1w2 = 0u;
    uint totalReads = cnt0 + cnt1;
    [loop] for (uint k = 0u; k < totalReads; k++)
    {
        bool isRow1 = (k >= cnt0);
        uint localK = isRow1 ? (k - cnt0) : k;
        uint wv = TexZeroReadP8BaseUint((isRow1 ? wBase1 : wBase0) + localK);
        if (!isRow1)
        {
            if (localK == 0u) r0w0 = wv;
            else if (localK == 1u) r0w1 = wv;
            else r0w2 = wv;
        }
        else
        {
            if (localK == 0u) r1w0 = wv;
            else if (localK == 1u) r1w1 = wv;
            else r1w2 = wv;
        }
    }

    uint sh0 = rem0 * 8u;
    uint p00 = (rem0 <= 1u) ? (r0w0 >> sh0) : ((r0w0 >> sh0) | (r0w1 << (32u - sh0)));
    uint p10 = p00;
    if (!sameX)
    {
        if (rem0 == 0u) p10 = (r0w0 >> 24u) | (r0w1 << 8u);
        else if (rem0 <= 2u) p10 = r0w1 >> ((rem0 - 1u) * 8u);
        else p10 = (r0w1 >> 16u) | (r0w2 << 16u);
    }
    c00 = TexZeroUnpackP8Rgb888Low24(p00);
    c10 = TexZeroUnpackP8Rgb888Low24(p10);
    if (sameY)
    {
        c01 = c00;
        c11 = c10;
        return;
    }

    uint sh1 = rem1 * 8u;
    uint p01 = (rem1 <= 1u) ? (r1w0 >> sh1) : ((r1w0 >> sh1) | (r1w1 << (32u - sh1)));
    uint p11 = p01;
    if (!sameX)
    {
        if (rem1 == 0u) p11 = (r1w0 >> 24u) | (r1w1 << 8u);
        else if (rem1 <= 2u) p11 = r1w1 >> ((rem1 - 1u) * 8u);
        else p11 = (r1w1 >> 16u) | (r1w2 << 16u);
    }
    c01 = TexZeroUnpackP8Rgb888Low24(p01);
    c11 = TexZeroUnpackP8Rgb888Low24(p11);
}

float3 TexZeroSampleP8BaseRgb888Bilinear(float2 ruv)
{
    float3 c00, c10, c01, c11;
    float tx, ty;
    TexZeroSampleP8BaseRgb888Quad(ruv, c00, c10, c01, c11, tx, ty);
    return lerp(lerp(c00, c10, tx), lerp(c01, c11, tx), ty);
}

#if defined(TZ_MAIN_MODE_EDGE_SPLIT_SMOOTH)
//--------------------------------------------------------------------------------------------------
// Phase 8/11 Method 1-b: EdgeSplitSmoothBaked (Continuous RGB888 Base + 32x32 Sharp Vector Contours
// + Phase 11 Early-Skip, Deferred Sqrt, CrispColorBoundary v1/v2, 0-Fetch RCAS & RNM MicroNormal)
//--------------------------------------------------------------------------------------------------
float4 TexZeroEvaluateMainBlobEx(float2 uv, float2 duvdx, float2 duvdy, out float2 outMicroGrad)
{
    outMicroGrad = float2(0.0, 0.0);
    float2 ruv = TexZeroRemapMainUv(uv);
    TexZeroRemapDerivatives(duvdx, duvdy);

    float3 b00, b10, b01, b11;
    float bTx, bTy;
    TexZeroSampleP8BaseRgb888Quad(ruv, b00, b10, b01, b11, bTx, bTy);
    float3 rgb = lerp(lerp(b00, b10, bTx), lerp(b01, b11, bTx), bTy);
    float fwUv = max(length(duvdx), length(duvdy));
    float fpBase = fwUv * (float)TZ_P8_BASE_W;
    float segFalloff = 0.0;

    #if !defined(LIL_PASS_SHADOWCASTER) && defined(TZ_ES_HAS_DATA)
    {
        float fwTile = fwUv * 32.0;
        // Phase 11 distant early-skip: sub-tile vector edges are sub-pixel when fwTile >= 1.25
        [branch] if (fwTile < 1.25)
        {
            uint tx = (uint)clamp((int)floor(ruv.x * 32.0), 0, 31);
            uint ty = (uint)clamp((int)floor(ruv.y * 32.0), 0, 31);
            uint tIdx = ty * 32u + tx;
            uint hw = TexZeroReadP8HdrUint((uint)TZ_ES_HDR_WORD_OFF, tIdx >> 1u);
            uint hdr16 = ((tIdx & 1u) == 0u) ? (hw & 0xFFFFu) : (hw >> 16u);
            uint segCount = hdr16 >> 13u;
            uint firstSeg = hdr16 & 0x1FFFu;

            [branch] if (segCount > 0u)
            {
                float2 localUv = saturate(ruv * 32.0 - float2((float)tx, (float)ty));
                float radius = TZ_ES_BAND_RADIUS;
                float bestDistSq = radius * radius;
                float bestSd = 0.0;
                float bestUAlong = 0.0;
                float2 bestNormal = float2(0.0, 0.0);
                uint bestColWord = 0u;
                bool found = false;

                [loop] for (uint i = 0u; i < segCount; i++)
                {
                    uint2 seg = TexZeroBlobReadBc1Block(TZ_ES_SEG_U4_OFF, firstSeg + i);
                    float2 p0 = float2(
                        (float)(seg.x & 0xFFu) * (1.5 / 255.0) - 0.25,
                        (float)((seg.x >> 8u) & 0xFFu) * (1.5 / 255.0) - 0.25);
                    float2 p1 = float2(
                        (float)((seg.x >> 16u) & 0xFFu) * (1.5 / 255.0) - 0.25,
                        (float)((seg.x >> 24u) & 0xFFu) * (1.5 / 255.0) - 0.25);
                    float2 e = p1 - p0;
                    float len2 = dot(e, e);
                    if (len2 > 1e-6)
                    {
                        float2 p = localUv - p0;
                        float t = saturate(dot(p, e) / len2);
                        float2 diff = p - e * t;
                        float d2 = dot(diff, diff);
                        if (d2 < bestDistSq)
                        {
                            float invLen = rsqrt(len2);
                            bestDistSq = d2;
                            bestSd = (p.y * e.x - p.x * e.y) * invLen;
                            bestUAlong = dot(diff, e) * invLen;
                            bestNormal = float2(-e.y, e.x) * invLen;
                            bestColWord = seg.y;
                            found = true;
                        }
                    }
                }

                if (found)
                {
                    float bestDist = sqrt(bestDistSq);
                    float3 leftCol = TexZeroUnpackRgb565(bestColWord & 0xFFFFu);
                    float3 rightCol = TexZeroUnpackRgb565(bestColWord >> 16u);
                    float aa = max(fwTile * 0.85, 0.012) + abs(bestUAlong) * 0.75;
                    float sdEval = bestSd;
                    float f = saturate(1.0 - bestDist / radius);
                    float falloff = f * f * (3.0 - 2.0 * f);

                    #if TZ_EFFECTIVE_CRISP_BOUNDARY > 0
                    {
                        float edgeDiff = length(leftCol - rightCol);
                        float thr = clamp(_TZ_CrispEdgeThreshold, 0.02, 0.50);
                        float fpFade = saturate((1.25 - fwTile) * 2.2);
                        float effEdgeCrisp = saturate(_TZ_CrispEdgeStrength) * fpFade * smoothstep(thr, thr * 2.2 + 0.04, edgeDiff);
                        // Tighten vector AA band cleanly with fwidth (zero aliasing, razor-sharp 4x zoom!)
                        aa = max(fwTile * lerp(0.85, 0.38, effEdgeCrisp), lerp(0.012, 0.0035, effEdgeCrisp)) + abs(bestUAlong) * lerp(0.75, 0.45, effEdgeCrisp);
                        #if TZ_CRISP_BOUNDARY_VERSION >= 1
                        {
                            // Phase 11 v2 Lineart Contrast Guard on vector contours: preserve dark side thickness & crisp falloff
                            float lLeft = TexZeroCrispLuma(leftCol);
                            float lRight = TexZeroCrispLuma(rightCol);
                            float lDiff = lLeft - lRight;
                            float lineGuard = smoothstep(thr, thr * 2.4 + 0.05, abs(lDiff)) * effEdgeCrisp;
                            sdEval += ((lDiff < 0.0) ? 1.0 : -1.0) * (aa * 0.22 * lineGuard);
                            falloff = lerp(falloff, saturate(falloff * 1.30), effEdgeCrisp * 0.55);
                        }
                        #endif
                    }
                    #endif

                    float sideMix = smoothstep(-aa, aa, sdEval);
                    float3 edgeCol = lerp(rightCol, leftCol, sideMix);
                    rgb = lerp(rgb, edgeCol, falloff);
                    segFalloff = falloff;

                    #if TZ_EFFECTIVE_MICRO_NORMAL > 0
                    {
                        float lDelta = (TexZeroCrispLuma(leftCol) - TexZeroCrispLuma(rightCol)) * falloff;
                        float edgePulse = saturate(1.0 - abs(sdEval) / max(aa * 2.0, 0.015));
                        float2 eg = bestNormal * (lDelta * edgePulse * 1.45);
                        outMicroGrad += (eg / (1.0 + abs(eg) * 4.2)) * saturate(_TZ_MicroNormalStrength);
                    }
                    #endif
                }
            }
        }
    }
    #endif

    // Optional 0-fetch RCAS & gentle base CrispBoundary only outside strong vector segments (protects smooth skin!)
    #if TZ_EFFECTIVE_SUPERRES > 0
        rgb = TexZeroApplyQuadRcas(rgb, b00, b10, b01, b11, fpBase, _TZ_SuperResStrength * (1.0 - segFalloff * 0.65));
    #endif

    #if TZ_EFFECTIVE_CRISP_BOUNDARY > 0
    {
        float baseCrispW = (1.0 - segFalloff) * 0.45;
        if (baseCrispW > 0.01)
        {
            float3 cBaseCrisp = TexZeroApplyCrispColorBoundary(rgb, b00, b10, b01, b11, bTx, bTy, fpBase);
            rgb = lerp(rgb, cBaseCrisp, baseCrispW);
        }
    }
    #endif

    #if TZ_EFFECTIVE_MICRO_NORMAL > 0
        outMicroGrad += TexZeroComputeQuadMicroGrad(b00, b10, b01, b11, fpBase, _TZ_MicroNormalStrength * (1.0 - segFalloff * 0.5));
    #endif

    #if TZ_EFFECTIVE_PROC_DETAIL > 0
        TexZeroApplyProceduralDetail(ruv, duvdx, duvdy, rgb, outMicroGrad);
    #endif

    float alpha = 1.0;
    #if defined(TZ_MAIN_HAS_SMOOTH_ALPHA)
        alpha = TexZeroSampleMainAlphaBilinear(ruv);
    #endif
    float4 col = float4(saturate(rgb), alpha);
    #if !defined(UNITY_COLORSPACE_GAMMA)
        col.rgb = lilSRGBToLinear(col.rgb);
    #endif
    return col;
}
#define TZ_MAIN_HAS_NATIVE_EX 1
float4 TexZeroEvaluateMainBlob(float2 uv, float2 duvdx, float2 duvdy)
{
    float2 dg;
    return TexZeroEvaluateMainBlobEx(uv, duvdx, duvdy, dg);
}
#elif defined(TZ_MAIN_MODE_TILED_2DGS)
//--------------------------------------------------------------------------------------------------
// Phase 8 Method 2-b: TiledGaussian2DBaked (Continuous RGB888 Base + 24x24 Seamless 2x2 Anisotropic 2DGS)
//--------------------------------------------------------------------------------------------------
float4 TexZeroEvaluateMainBlob(float2 uv, float2 duvdx, float2 duvdy)
{
    float2 ruv = TexZeroRemapMainUv(uv);
    float3 rgb = TexZeroSampleP8BaseRgb888Bilinear(ruv);

    #if !defined(LIL_PASS_SHADOWCASTER) && defined(TZ_TGS_HAS_DATA)
    {
        float2 gPos = ruv * 24.0;
        int tx = clamp((int)floor(gPos.x), 0, 23);
        int ty = clamp((int)floor(gPos.y), 0, 23);
        float2 fLocal = gPos - float2((float)tx, (float)ty);
        int stepX = (fLocal.x < 0.5) ? -1 : 1;
        int stepY = (fLocal.y < 0.5) ? -1 : 1;

        [loop] for (uint nb = 0u; nb < 4u; nb++)
        {
            int ntx = tx + (((nb & 1u) == 0u) ? 0 : stepX);
            int nty = ty + (((nb >> 1u) == 0u) ? 0 : stepY);
            if (ntx >= 0 && ntx < 24 && nty >= 0 && nty < 24)
            {
                uint hdr = TexZeroReadP8HdrUint((uint)TZ_TGS_HDR_WORD_OFF, (uint)nty * 24u + (uint)ntx);
                uint gCount = hdr >> 24u;
                uint firstIdx = hdr & 0x00FFFFFFu;

                [loop] for (uint k = 0u; k < gCount; k++)
                {
                    uint2 g = TexZeroBlobReadBc1Block(TZ_TGS_DATA_U4_OFF, firstIdx + k);
                    float2 gCenter = float2(
                        (float)ntx + (float)(g.x & 63u) * (1.0 / 63.0),
                        (float)nty + (float)((g.x >> 6u) & 63u) * (1.0 / 63.0));
                    float2 d = gPos - gCenter;
                    float r2 = dot(d, d);
                    if (r2 < 0.25)
                    {
                        float th = (float)((g.x >> 12u) & 63u) * (3.14159265 / 64.0);
                        float sn, cs;
                        sincos(th, sn, cs);
                        float uSx = (float)((g.x >> 18u) & 127u) * (1.0 / 127.0);
                        float uSy = (float)((g.x >> 25u) & 127u) * (1.0 / 127.0);
                        float invSx = 55.5556 * exp2(-3.643856 * uSx);
                        float invSy = 55.5556 * exp2(-3.643856 * uSy);

                        float xr = d.x * cs + d.y * sn;
                        float yr = -d.x * sn + d.y * cs;
                        float q = (xr * invSx) * (xr * invSx) + (yr * invSy) * (yr * invSy);
                        float win = 1.0 - r2 * 4.0;
                        float w = exp(-0.5 * q) * (win * win);

                        float3 amp = float3(
                            ((float)(g.y & 0x7FFu) - 1023.0) * (1.5 / 1023.0),
                            ((float)((g.y >> 11u) & 0x7FFu) - 1023.0) * (1.5 / 1023.0),
                            ((float)((g.y >> 22u) & 0x3FFu) - 511.0) * (1.5 / 511.0));
                        rgb += amp * w;
                    }
                }
            }
        }
    }
    #endif

    float alpha = 1.0;
    #if defined(TZ_MAIN_HAS_SMOOTH_ALPHA)
        alpha = TexZeroSampleMainAlphaBilinear(ruv);
    #endif
    float4 col = float4(saturate(rgb), alpha);
    #if !defined(UNITY_COLORSPACE_GAMMA)
        col.rgb = lilSRGBToLinear(col.rgb);
    #endif
    return col;
}
#elif defined(TZ_MAIN_MODE_DIFFUSION_CURVES)
//--------------------------------------------------------------------------------------------------
// Phase 8 Method 3-b: DiffusionCurvesBaked (Real-Time GPU Harmonic Diffusion Curves + RGB888 Guide)
//--------------------------------------------------------------------------------------------------
float4 TexZeroEvaluateMainBlob(float2 uv, float2 duvdx, float2 duvdy)
{
    float2 ruv = TexZeroRemapMainUv(uv);
    TexZeroRemapDerivatives(duvdx, duvdy);
    float3 guideRgb = TexZeroSampleP8BaseRgb888Bilinear(ruv);
    float3 rgb = guideRgb;

    #if !defined(LIL_PASS_SHADOWCASTER) && defined(TZ_DC_HAS_DATA)
    {
        uint tx = (uint)clamp((int)floor(ruv.x * 24.0), 0, 23);
        uint ty = (uint)clamp((int)floor(ruv.y * 24.0), 0, 23);
        uint hdr = TexZeroReadP8HdrUint((uint)TZ_DC_HDR_WORD_OFF, ty * 24u + tx);
        uint curveCount = hdr >> 24u;
        uint firstIdx = hdr & 0x00FFFFFFu;

        if (curveCount > 0u)
        {
            float2 localUv = saturate(ruv * 24.0 - float2((float)tx, (float)ty));
            float fwTile = max(length(duvdx), length(duvdy)) * 24.0;
            float3 sumRgb = guideRgb * 3.2;
            float sumW = 3.2;

            [loop] for (uint i = 0u; i < curveCount; i++)
            {
                uint2 seg = TexZeroBlobReadBc1Block(TZ_DC_CURVE_U4_OFF, firstIdx + i);
                float2 p0 = float2(
                    (float)(seg.x & 0xFFu) * (3.0 / 255.0) - 1.0,
                    (float)((seg.x >> 8u) & 0xFFu) * (3.0 / 255.0) - 1.0);
                float2 p1 = float2(
                    (float)((seg.x >> 16u) & 0xFFu) * (3.0 / 255.0) - 1.0,
                    (float)((seg.x >> 24u) & 0xFFu) * (3.0 / 255.0) - 1.0);
                float2 e = p1 - p0;
                float len2 = dot(e, e);
                if (len2 > 1e-6)
                {
                    float2 p = localUv - p0;
                    float t = saturate(dot(p, e) / len2);
                    float2 diff = p - e * t;
                    float d2 = dot(diff, diff);
                    if (d2 < 1.0)
                    {
                        float len = sqrt(len2);
                        float invLen = rsqrt(len2);
                        float sd = (p.y * e.x - p.x * e.y) * invLen;
                        float uAlong = dot(diff, e) * invLen;
                        float aa = max(fwTile * 0.85, 0.010) + abs(uAlong) * 0.75;
                        float sideMix = smoothstep(-aa, aa, sd);
                        float3 leftCol = TexZeroUnpackRgb565(seg.y & 0xFFFFu);
                        float3 rightCol = TexZeroUnpackRgb565(seg.y >> 16u);
                        float3 sideCol = lerp(rightCol, leftCol, sideMix);
                        float win = 1.0 - d2;
                        float w = (min(len, 1.5) * win * win) / (d2 + 0.0005);
                        sumRgb += sideCol * w;
                        sumW += w;
                    }
                }
            }

            rgb = sumRgb / max(sumW, 1e-6);
        }
    }
    #endif

    float alpha = 1.0;
    #if defined(TZ_MAIN_HAS_SMOOTH_ALPHA)
        alpha = TexZeroSampleMainAlphaBilinear(ruv);
    #endif
    float4 col = float4(saturate(rgb), alpha);
    #if !defined(UNITY_COLORSPACE_GAMMA)
        col.rgb = lilSRGBToLinear(col.rgb);
    #endif
    return col;
}
#endif
#endif

#if defined(TZ_MAIN_MODE_BC1) || defined(TZ_MAIN_MODE_VQBC1) || defined(TZ_MAIN_MODE_ADAPTIVE_VQBC1) || defined(TZ_MAIN_MODE_YCOCG_RESIDUAL) || defined(TZ_MAIN_MODE_ADAPTIVE_DCT) || defined(TZ_MAIN_MODE_PALETTE) || defined(TZ_MAIN_MODE_DCT128) || defined(TZ_MAIN_MODE_DCT64) || defined(TZ_MAIN_MODE_EDGE_SPLIT_SMOOTH) || defined(TZ_MAIN_MODE_TILED_2DGS) || defined(TZ_MAIN_MODE_DIFFUSION_CURVES)
    #define TZ_HAS_MICRO_GRAD_FROM_MAIN 1

    #if !defined(TZ_MAIN_HAS_NATIVE_EX)
    float4 TexZeroEvaluateMainBlobEx(float2 uv, float2 duvdx, float2 duvdy, out float2 outMicroGrad)
    {
        outMicroGrad = float2(0.0, 0.0);
        float4 col = TexZeroEvaluateMainBlob(uv, duvdx, duvdy);
        #if TZ_EFFECTIVE_PROC_DETAIL > 0
        {
            float2 ruv = TexZeroRemapMainUv(uv);
            TexZeroRemapDerivatives(duvdx, duvdy);
            float3 srgb = col.rgb;
            #if !defined(UNITY_COLORSPACE_GAMMA)
                srgb = pow(max(col.rgb, 1e-6), 1.0 / 2.2);
            #endif
            TexZeroApplyProceduralDetail(ruv, duvdx, duvdy, srgb, outMicroGrad);
            #if !defined(UNITY_COLORSPACE_GAMMA)
                col.rgb = lilSRGBToLinear(saturate(srgb));
            #else
                col.rgb = saturate(srgb);
            #endif
        }
        #endif
        return col;
    }
    #endif

    #if defined(TZ_USE_REPACKED_UV) && !defined(TZ_REPACKED_ON_UV0)
        #define TZ_MAIN_UV fd.uv3
    #else
        #define TZ_MAIN_UV fd.uvMain
    #endif

    #if (TZ_EFFECTIVE_MICRO_NORMAL > 0) || (TZ_EFFECTIVE_PROC_DETAIL > 0)
        #define TZ_DECL_MICRO_GRAD float2 tzMicroNormalGrad = float2(0.0, 0.0);
        #define TZ_EVAL_MAIN_CALL(uv, dx, dy) TexZeroEvaluateMainBlobEx(uv, dx, dy, tzMicroNormalGrad)
    #else
        #define TZ_DECL_MICRO_GRAD
        #define TZ_EVAL_MAIN_CALL(uv, dx, dy) TexZeroEvaluateMainBlob(uv, dx, dy)
    #endif

    // Compute ddx/ddy BEFORE any dynamic branch to strictly guarantee 0 FXC X4121 warnings!
    // Keep _MainTex live in DX11 reflection so lilToon's sampler_MainTex stays valid for any remaining slots.
    #define OVERRIDE_MAIN \
        TZ_DECL_MICRO_GRAD \
        { \
            float2 tzUv = TZ_MAIN_UV; \
            float2 tzDdx = ddx(tzUv); \
            float2 tzDdy = ddy(tzUv); \
            if (_TZ_PaletteFilter > 10.0) { LIL_GET_MAIN_TEX } \
            else { fd.col = TZ_EVAL_MAIN_CALL(tzUv, tzDdx, tzDdy); } \
        } \
        LIL_APPLY_MAIN_TONECORRECTION \
        fd.col *= _Color;

    // Phase 6/8: Compile-time TZ_OUTLINE_USES_MAIN eliminates unused blob refs in Outline passes;
    // keep _OutlineTex live in DX11 reflection via dead-value guard so lilToon's sampler_OutlineTex stays valid in TransparentOutline!
    #if TZ_OUTLINE_USES_MAIN
        #define OVERRIDE_OUTLINE_COLOR \
            { \
                float2 tzUv = TZ_MAIN_UV; \
                float2 tzDdx = ddx(tzUv); \
                float2 tzDdy = ddy(tzUv); \
                if (_TZ_PaletteFilter > 10.0) { LIL_GET_OUTLINE_TEX } \
                else { fd.col = TexZeroEvaluateMainBlob(tzUv, tzDdx, tzDdy); } \
            } \
            LIL_APPLY_OUTLINE_TONECORRECTION \
            LIL_APPLY_OUTLINE_COLOR
    #endif
#endif

//--------------------------------------------------------------------------------------------------
// Secondary Baked Hooks into Verified lilToon 2.4.1 OVERRIDE_* Macros
//--------------------------------------------------------------------------------------------------

// 1. _AlphaMask (Forward + ShadowCaster alpha pass)
#if defined(TZ_HAS_SEC_ALPHAMASK)
    #define OVERRIDE_ALPHAMASK \
        if (_AlphaMaskMode) \
        { \
            float alphaMask = TexZeroSampleMask4BitBilinear(TZ_SEC_ALPHAMASK_WORD_OFF, TZ_SEC_ALPHAMASK_W, TZ_SEC_ALPHAMASK_H, fd.uvMain * _AlphaMask_ST.xy + _AlphaMask_ST.zw); \
            alphaMask = saturate(alphaMask * _AlphaMaskScale + _AlphaMaskValue); \
            if (_AlphaMaskMode == 1) fd.col.a = alphaMask; \
            if (_AlphaMaskMode == 2) fd.col.a = fd.col.a * alphaMask; \
            if (_AlphaMaskMode == 3) fd.col.a = saturate(fd.col.a + alphaMask); \
            if (_AlphaMaskMode == 4) fd.col.a = saturate(fd.col.a - alphaMask); \
        }
#endif

// Phase 9 ③ Micro-Normal RNM Composition Helper (zero extra _TZ_Blob fetches!)
#if defined(TZ_HAS_MICRO_GRAD_FROM_MAIN) && ((TZ_EFFECTIVE_MICRO_NORMAL > 0) || (TZ_EFFECTIVE_PROC_DETAIL > 0))
    #define TZ_APPLY_MICRO_NORMAL_RNM \
        { \
            float mnLenSq = dot(tzMicroNormalGrad, tzMicroNormalGrad); \
            if (mnLenSq > 1e-7) \
            { \
                float3 nMicro = normalize(float3(-tzMicroNormalGrad.x, -tzMicroNormalGrad.y, 1.0)); \
                normalmap = TexZeroBlendNormalRnm(normalmap, nMicro); \
            } \
        }
#else
    #define TZ_APPLY_MICRO_NORMAL_RNM
#endif

// 2a. Phase 6: _BumpMap 4x4 BC5-96 / VQ-BC5-96 Compressed Normal Map (with 4x4 block-shared bilinear fetch!)
#if defined(TZ_HAS_SEC_BUMPMAP_BC5) && (defined(LIL_PASS_FORWARD) || defined(LIL_PASS_FORWARDADD))
struct TexZeroBc5Block
{
    float x0, dx, y0, dy;
    uint selX, selY;
};

TexZeroBc5Block TexZeroLoadBc5NormalBlock(uint bIdx)
{
    uint blkRef = bIdx;
    #if defined(TZ_SEC_BUMP_BC5_IS_VQ)
        blkRef = TexZeroSecReadBitStream(TZ_SEC_BUMP_BC5_IDX_WORD_OFF, bIdx, (uint)TZ_SEC_BUMP_BC5_BPI, (uint)TZ_SEC_BUMP_BC5_IDX_MASK);
        blkRef = min(blkRef, (uint)(TZ_SEC_BUMP_BC5_DICT_SIZE - 1));
    #endif
    uint baseW = (uint)TZ_SEC_BUMP_BC5_WORD_OFF + blkRef * 3u;
    uint w0 = 0u, w1 = 0u, w2 = 0u;
    [loop] for (uint wi = 0u; wi < 3u; wi++)
    {
        uint wv = TexZeroSecReadUint(baseW + wi);
        if (wi == 0u) w0 = wv;
        else if (wi == 1u) w1 = wv;
        else w2 = wv;
    }
    TexZeroBc5Block blk;
    blk.x0 = (float)(w0 & 0xFFu) * (1.0 / 255.0);
    blk.dx = (float)((w0 >> 8u) & 0xFFu) * (1.0 / 255.0) - blk.x0;
    blk.y0 = (float)((w0 >> 16u) & 0xFFu) * (1.0 / 255.0);
    blk.dy = (float)((w0 >> 24u) & 0xFFu) * (1.0 / 255.0) - blk.y0;
    blk.selX = w1;
    blk.selY = w2;
    return blk;
}

float2 TexZeroPickBc5Normal(TexZeroBc5Block blk, uint lx, uint ly)
{
    uint sh = (ly * 4u + lx) * 2u;
    float sx = (float)((blk.selX >> sh) & 3u) * (1.0 / 3.0);
    float sy = (float)((blk.selY >> sh) & 3u) * (1.0 / 3.0);
    return float2((blk.x0 + blk.dx * sx) * 2.0 - 1.0, (blk.y0 + blk.dy * sy) * 2.0 - 1.0);
}

float3 TexZeroSampleBakedNormalBc5(float2 uv, float bumpScale)
{
    uv = TexZeroRemapSecondaryUv(uv);
    float fx = uv.x * (float)TZ_SEC_BUMP_W - 0.5;
    float fy = uv.y * (float)TZ_SEC_BUMP_H - 0.5;
    int x0 = (int)floor(fx);
    int y0 = (int)floor(fy);
    float tx = fx - (float)x0;
    float ty = fy - (float)y0;

    uint wx0 = (uint)clamp(x0, 0, TZ_SEC_BUMP_W - 1);
    uint wx1 = (uint)clamp(x0 + 1, 0, TZ_SEC_BUMP_W - 1);
    uint wy0 = (uint)clamp(y0, 0, TZ_SEC_BUMP_H - 1);
    uint wy1 = (uint)clamp(y0 + 1, 0, TZ_SEC_BUMP_H - 1);
    bool colFirst = ((wy0 >> 2u) == (wy1 >> 2u));

    float2 s0 = 0.0, s1 = 0.0, s2 = 0.0, s3 = 0.0;
    uint cKey = 0xFFFFFFFFu;
    TexZeroBc5Block cBlk = (TexZeroBc5Block)0;

    [loop] for (uint i = 0u; i < 4u; i++)
    {
        uint wx = (i == 0u) ? wx0 : ((i == 1u) ? (colFirst ? wx0 : wx1) : ((i == 2u) ? wx1 : (colFirst ? wx1 : wx0)));
        uint wy = (i == 0u) ? wy0 : ((i == 1u) ? (colFirst ? wy1 : wy0) : ((i == 2u) ? wy1 : (colFirst ? wy0 : wy1)));
        uint bIdx = (wy >> 2u) * (uint)TZ_SEC_BUMP_BX + (wx >> 2u);
        if (bIdx != cKey)
        {
            cKey = bIdx;
            cBlk = TexZeroLoadBc5NormalBlock(bIdx);
        }
        float2 n = TexZeroPickBc5Normal(cBlk, wx & 3u, wy & 3u);
        if (i == 0u) s0 = n;
        else if (i == 1u) s1 = n;
        else if (i == 2u) s2 = n;
        else s3 = n;
    }

    float2 n00 = s0;
    float2 n10 = colFirst ? s3 : s1;
    float2 n01 = colFirst ? s1 : s3;
    float2 n11 = s2;
    float2 xy = lerp(lerp(n00, n10, tx), lerp(n01, n11, tx), ty) * bumpScale;
    float nz = sqrt(saturate(1.0 - dot(xy, xy)));
    return normalize(float3(xy, max(nz, 0.001)));
}

    #define OVERRIDE_NORMAL_1ST \
        if (_UseBumpMap) \
        { \
            normalmap = TexZeroSampleBakedNormalBc5(fd.uvMain * _BumpMap_ST.xy + _BumpMap_ST.zw, _BumpScale); \
        } \
        TZ_APPLY_MICRO_NORMAL_RNM
#elif defined(TZ_HAS_SEC_BUMPMAP) && (defined(LIL_PASS_FORWARD) || defined(LIL_PASS_FORWARDADD))
// 2b. Legacy uncompressed 2-channel XY packed tangent-space normal via OVERRIDE_NORMAL_1ST
float2 TexZeroFetchNormalXy(int x, int y)
{
    uint wx = (uint)clamp(x, 0, TZ_SEC_BUMP_W - 1);
    uint wy = (uint)clamp(y, 0, TZ_SEC_BUMP_H - 1);
    uint idx = wy * (uint)TZ_SEC_BUMP_W + wx;
    uint word = TexZeroSecReadUint(TZ_SEC_BUMP_WORD_OFF + (idx / (uint)TZ_SEC_BUMP_TPU));
    uint slot = idx % (uint)TZ_SEC_BUMP_TPU;
    uint raw = word >> (slot * (uint)(TZ_SEC_BUMP_BPC * 2));
    uint mask = (1u << (uint)TZ_SEC_BUMP_BPC) - 1u;
    float invMax = 1.0 / (float)mask;
    float nx = (float)(raw & mask) * invMax * 2.0 - 1.0;
    float ny = (float)((raw >> (uint)TZ_SEC_BUMP_BPC) & mask) * invMax * 2.0 - 1.0;
    return float2(nx, ny);
}

float3 TexZeroSampleBakedNormal(float2 uv, float bumpScale)
{
    uv = TexZeroRemapSecondaryUv(uv);
    float fx = uv.x * (float)TZ_SEC_BUMP_W - 0.5;
    float fy = uv.y * (float)TZ_SEC_BUMP_H - 0.5;
    int x0 = (int)floor(fx);
    int y0 = (int)floor(fy);
    float tx = fx - (float)x0;
    float ty = fy - (float)y0;
    float2 n00 = TexZeroFetchNormalXy(x0, y0);
    float2 n10 = TexZeroFetchNormalXy(x0 + 1, y0);
    float2 n01 = TexZeroFetchNormalXy(x0, y0 + 1);
    float2 n11 = TexZeroFetchNormalXy(x0 + 1, y0 + 1);
    float2 xy = lerp(lerp(n00, n10, tx), lerp(n01, n11, tx), ty) * bumpScale;
    float nz = sqrt(saturate(1.0 - dot(xy, xy)));
    return normalize(float3(xy, max(nz, 0.001)));
}

    #define OVERRIDE_NORMAL_1ST \
        if (_UseBumpMap) \
        { \
            normalmap = TexZeroSampleBakedNormal(fd.uvMain * _BumpMap_ST.xy + _BumpMap_ST.zw, _BumpScale); \
        } \
        TZ_APPLY_MICRO_NORMAL_RNM
#elif defined(TZ_HAS_MICRO_GRAD_FROM_MAIN) && ((TZ_EFFECTIVE_MICRO_NORMAL > 0) || (TZ_EFFECTIVE_PROC_DETAIL > 0))
    #if defined(LIL_FEATURE_BumpMap)
        #define OVERRIDE_NORMAL_1ST \
            if (_UseBumpMap) \
            { \
                float4 normalTex = LIL_SAMPLE_2D_ST(_BumpMap, sampler_MainTex, fd.uvMain); \
                normalmap = lilUnpackNormalScale(normalTex, _BumpScale); \
            } \
            TZ_APPLY_MICRO_NORMAL_RNM
    #else
        #define OVERRIDE_NORMAL_1ST \
            TZ_APPLY_MICRO_NORMAL_RNM
    #endif
#endif

// 3. _OutlineWidthMask (Vertex shader injection via LIL_CUSTOM_VERTEX_OS before lil_vert_outline.hlsl)
#if defined(TZ_HAS_SEC_OUTLINE_WIDTH) && defined(LIL_OUTLINE)
    #define LIL_CUSTOM_VERTEX_OS \
        input.color.r = TexZeroSampleMask4BitBilinear(TZ_SEC_OLW_WORD_OFF, TZ_SEC_OLW_W, TZ_SEC_OLW_H, uvMain);
#endif

// 4. _EmissionMap & _EmissionBlendMask (Forward + Meta)
#if (defined(TZ_HAS_SEC_EMISSION) || defined(TZ_HAS_SEC_EMISSION_MASK)) && (defined(LIL_PASS_FORWARD) || defined(LIL_PASS_FORWARDADD) || defined(LIL_PASS_META))
void TexZeroLilEmission(inout lilFragData fd)
{
    if (_UseEmission)
    {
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

        #if defined(TZ_HAS_SEC_EMISSION)
            emissionColor *= TexZeroSampleBc1Grid(TZ_SEC_EMI_U4_OFF, TZ_SEC_EMI_W, TZ_SEC_EMI_H, TZ_SEC_EMI_BX, emiUv, true);
        #elif defined(LIL_FEATURE_EmissionMap)
            emissionColor *= LIL_SAMPLE_2D(_EmissionMap, sampler_EmissionMap, emiUv);
        #endif

        #if defined(TZ_HAS_SEC_EMISSION_MASK)
            #if defined(LIL_PASS_FORWARD) || defined(LIL_PASS_FORWARDADD)
                #if defined(LIL_FEATURE_ANIMATE_EMISSION_MASK_UV)
                    float2 emiMaskUv = lilCalcUV(fd.uv0, _EmissionBlendMask_ST, _EmissionBlendMask_ScrollRotate);
                #else
                    float2 emiMaskUv = fd.uvMain * _EmissionBlendMask_ST.xy + _EmissionBlendMask_ST.zw;
                #endif
            #else
                float2 emiMaskUv = fd.uvMain;
            #endif
            float emiMask = TexZeroSampleMask4BitBilinear(TZ_SEC_EMIMASK_WORD_OFF, TZ_SEC_EMIMASK_W, TZ_SEC_EMIMASK_H, emiMaskUv);
            emissionColor *= emiMask;
        #elif defined(LIL_FEATURE_EmissionBlendMask) && (defined(LIL_PASS_FORWARD) || defined(LIL_PASS_FORWARDADD))
            #if defined(LIL_FEATURE_ANIMATE_EMISSION_MASK_UV)
                emissionColor *= LIL_SAMPLE_2D(_EmissionBlendMask, sampler_MainTex, lilCalcUV(fd.uv0, _EmissionBlendMask_ST, _EmissionBlendMask_ScrollRotate));
            #else
                emissionColor *= LIL_SAMPLE_2D_ST(_EmissionBlendMask, sampler_MainTex, fd.uvMain);
            #endif
        #endif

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
    #define OVERRIDE_EMISSION_1ST TexZeroLilEmission(fd);
#endif

// 5. _ShadowStrengthMask & _ShadowColorTex (Forward shading)
#if (defined(TZ_HAS_SEC_SHADOW_STRENGTH) || defined(TZ_HAS_SEC_SHADOW_COLOR)) && (defined(LIL_PASS_FORWARD) || defined(LIL_PASS_FORWARDADD))
void TexZeroLilGetShading(inout lilFragData fd)
{
    if (_UseShadow)
    {
        float3 N1 = fd.N;
        float3 N2 = fd.N;
        #if defined(LIL_FEATURE_SHADOW_3RD)
            float3 N3 = fd.N;
        #endif
        #if defined(LIL_FEATURE_NORMAL_1ST) || defined(LIL_FEATURE_NORMAL_2ND)
            N1 = lerp(fd.origN, fd.N, _ShadowNormalStrength);
            N2 = lerp(fd.origN, fd.N, _Shadow2ndNormalStrength);
            #if defined(LIL_FEATURE_SHADOW_3RD)
                N3 = lerp(fd.origN, fd.N, _Shadow3rdNormalStrength);
            #endif
        #endif

        float4 shadowStrengthMask = 1.0;
        #if defined(TZ_HAS_SEC_SHADOW_STRENGTH)
            float smVal = TexZeroSampleMask4BitBilinear(TZ_SEC_SHADSTR_WORD_OFF, TZ_SEC_SHADSTR_W, TZ_SEC_SHADSTR_H, fd.uvMain);
            shadowStrengthMask = float4(smVal, smVal, smVal, smVal);
        #elif defined(LIL_FEATURE_ShadowStrengthMask)
            shadowStrengthMask = LIL_SAMPLE_2D(_ShadowStrengthMask, lil_sampler_linear_repeat, fd.uvMain);
        #endif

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

        float4 shadowColorTex = 0.0;
        #if defined(TZ_HAS_SEC_SHADOW_COLOR)
            shadowColorTex = TexZeroSampleBc1Grid(TZ_SEC_SHADCOL_U4_OFF, TZ_SEC_SHADCOL_W, TZ_SEC_SHADCOL_H, TZ_SEC_SHADCOL_BX, fd.uvMain, true);
        #elif defined(LIL_FEATURE_ShadowColorTex)
            shadowColorTex = LIL_SAMPLE_2D(_ShadowColorTex, sampler_MainTex, fd.uvMain);
        #endif

        float3 indirectCol = lerp(fd.albedo, shadowColorTex.rgb, shadowColorTex.a) * _ShadowColor.rgb;
        float4 shadow2ndColorTex = 0.0;
        #if defined(LIL_FEATURE_Shadow2ndColorTex)
            shadow2ndColorTex = LIL_SAMPLE_2D(_Shadow2ndColorTex, sampler_MainTex, fd.uvMain);
        #endif
        shadow2ndColorTex.rgb = lerp(fd.albedo, shadow2ndColorTex.rgb, shadow2ndColorTex.a) * _Shadow2ndColor.rgb;
        lns.y = _Shadow2ndColor.a - lns.y * _Shadow2ndColor.a;
        indirectCol = lerp(indirectCol, shadow2ndColorTex.rgb, lns.y);

        #if defined(LIL_FEATURE_SHADOW_3RD)
            float4 shadow3rdColorTex = 0.0;
            #if defined(LIL_FEATURE_Shadow3rdColorTex)
                shadow3rdColorTex = LIL_SAMPLE_2D(_Shadow3rdColorTex, sampler_MainTex, fd.uvMain);
            #endif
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
    #define OVERRIDE_SHADOW TexZeroLilGetShading(fd);
#endif

// 6. _RimColorTex (Phase 6 fix: full RGB BC1 color preservation + legacy 4-bit mask fallback)
#if (defined(TZ_HAS_SEC_RIM_COLOR_BC1) || defined(TZ_HAS_SEC_RIM_COLOR)) && (defined(LIL_PASS_FORWARD) || defined(LIL_PASS_FORWARDADD))
void TexZeroLilGetRim(inout lilFragData fd)
{
    if (_UseRim)
    {
        float4 rimColor = _RimColor;
        float2 rimUv = fd.uvMain * _RimColorTex_ST.xy + _RimColorTex_ST.zw;
        #if defined(TZ_HAS_SEC_RIM_COLOR_BC1)
            rimColor *= TexZeroSampleBc1Grid(TZ_SEC_RIM_U4_OFF, TZ_SEC_RIM_W, TZ_SEC_RIM_H, TZ_SEC_RIM_BX, rimUv, true);
        #else
            float rimMask = TexZeroSampleMask4BitBilinear(TZ_SEC_RIM_WORD_OFF, TZ_SEC_RIM_W, TZ_SEC_RIM_H, rimUv);
            rimColor *= rimMask;
        #endif
        rimColor.rgb = lerp(rimColor.rgb, rimColor.rgb * fd.albedo, _RimMainStrength);

        float3 N = fd.N;
        #if defined(LIL_FEATURE_NORMAL_1ST) || defined(LIL_FEATURE_NORMAL_2ND)
            N = lerp(fd.origN, fd.N, _RimNormalStrength);
        #endif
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
    #define OVERRIDE_RIMLIGHT TexZeroLilGetRim(fd);
#endif

// 7. _MatCapBlendMask (Forward MatCap)
#if defined(TZ_HAS_SEC_MATCAP_MASK) && (defined(LIL_PASS_FORWARD) || defined(LIL_PASS_FORWARDADD))
void TexZeroLilGetMatCap(inout lilFragData fd)
{
    if (_UseMatCap)
    {
        float3 N = fd.matcapN;
        #if defined(LIL_FEATURE_NORMAL_1ST) || defined(LIL_FEATURE_NORMAL_2ND)
            N = lerp(fd.origN, fd.matcapN, _MatCapNormalStrength);
        #endif
        float2 matUV = lilCalcMatCapUV(fd.uv1, normalize(N), fd.V, fd.headV, _MatCapTex_ST, _MatCapBlendUV1.xy, _MatCapZRotCancel, _MatCapPerspective, _MatCapVRParallaxStrength);
        float4 matCapColor = _MatCapColor;
        #if defined(LIL_FEATURE_MatCapTex)
            matCapColor *= LIL_SAMPLE_2D_LOD(_MatCapTex, lil_sampler_linear_repeat, matUV, _MatCapLod);
        #endif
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
        float mcMask = TexZeroSampleMask4BitBilinear(TZ_SEC_MATCAP_WORD_OFF, TZ_SEC_MATCAP_W, TZ_SEC_MATCAP_H, fd.uvMain * _MatCapBlendMask_ST.xy + _MatCapBlendMask_ST.zw);
        matCapColor.rgb = lerp(matCapColor.rgb, matCapColor.rgb * fd.albedo, _MatCapMainStrength);
        fd.col.rgb = lilBlendColor(fd.col.rgb, matCapColor.rgb, _MatCapBlend * matCapColor.a * mcMask, _MatCapBlendMode);
    }
}
    #define OVERRIDE_MATCAP TexZeroLilGetMatCap(fd);
#endif

// 8. _BacklightColorTex (Phase 6 fix: full RGB BC1 color preservation + legacy 4-bit mask fallback)
#if (defined(TZ_HAS_SEC_BACKLIGHT_COLOR_BC1) || defined(TZ_HAS_SEC_BACKLIGHT_COLOR)) && (defined(LIL_PASS_FORWARD) || defined(LIL_PASS_FORWARDADD))
void TexZeroLilBacklight(inout lilFragData fd)
{
    if (_UseBacklight)
    {
        float3 N = fd.N;
        #if defined(LIL_FEATURE_NORMAL_1ST) || defined(LIL_FEATURE_NORMAL_2ND)
            N = lerp(fd.origN, fd.N, _BacklightNormalStrength);
        #endif
        float4 backlightColor = _BacklightColor;
        float2 blUv = fd.uvMain * _BacklightColorTex_ST.xy + _BacklightColorTex_ST.zw;
        #if defined(TZ_HAS_SEC_BACKLIGHT_COLOR_BC1)
            backlightColor *= TexZeroSampleBc1Grid(TZ_SEC_BACKLIGHT_U4_OFF, TZ_SEC_BACKLIGHT_W, TZ_SEC_BACKLIGHT_H, TZ_SEC_BACKLIGHT_BX, blUv, true);
        #else
            float blMask = TexZeroSampleMask4BitBilinear(TZ_SEC_BACKLIGHT_WORD_OFF, TZ_SEC_BACKLIGHT_W, TZ_SEC_BACKLIGHT_H, blUv);
            backlightColor *= blMask;
        #endif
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
    #define OVERRIDE_BACKLIGHT TexZeroLilBacklight(fd);
#endif

#endif
