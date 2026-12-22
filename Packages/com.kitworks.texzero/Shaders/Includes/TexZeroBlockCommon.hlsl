#ifndef TEXZERO_BLOCK_COMMON_INCLUDED
#define TEXZERO_BLOCK_COMMON_INCLUDED

// Expects static const uint4 _TZ_Blob[TZ_BLOB_UINT4S] declared in top-level HLSLINCLUDE.
// All indexing is strictly unsigned (uint) to guarantee 0 errors / 0 warnings on FXC D3D11 SM 5.0.
// Compile-time filter modes (TZ_BLOCK_FILTER):
//   0 = Point1Sample (1 fetch, minimal ALU)
//   1 = Bilinear4Sample (2x2 linear interpolation)
//   2 = Rgss4x (MSAA 4x-equivalent ddx/ddy rotated-grid supersampling + smooth closeup transition)
//   3 = EdgeAdaptiveAA (directional edge-tangent AA + automatic distant Rgss4x fusion)

#ifndef TZ_BLOCK_FILTER
    #if defined(TZ_STATIC_1SAMPLE)
        #define TZ_BLOCK_FILTER 0
    #else
        #define TZ_BLOCK_FILTER 1
    #endif
#endif

uint TexZeroBlobReadUint(uint wordIdx)
{
    uint4 v = _TZ_Blob[wordIdx >> 2u];
    uint lane = wordIdx & 3u;
    if (lane == 0u) return v.x;
    if (lane == 1u) return v.y;
    if (lane == 2u) return v.z;
    return v.w;
}

uint2 TexZeroBlobReadBc1Block(uint baseUint4Offset, uint blockIdx)
{
    uint4 v = _TZ_Blob[baseUint4Offset + (blockIdx >> 1u)];
    return ((blockIdx & 1u) == 0u) ? v.xy : v.zw;
}

uint TexZeroBlobReadBitStream(uint baseWordOffset, uint itemIdx, uint bitsPerItem, uint bitMask)
{
    uint bitPos = itemIdx * bitsPerItem;
    uint wIdx = baseWordOffset + (bitPos >> 5u);
    uint bOff = bitPos & 31u;
    uint val = TexZeroBlobReadUint(wIdx) >> bOff;
    if (bOff + bitsPerItem > 32u)
    {
        val |= TexZeroBlobReadUint(wIdx + 1u) << (32u - bOff);
    }
    return val & bitMask;
}

float3 TexZeroUnpackRgb565(uint c)
{
    return float3(
        (float)((c >> 11u) & 31u) * (1.0 / 31.0),
        (float)((c >> 5u) & 63u) * (1.0 / 63.0),
        (float)(c & 31u) * (1.0 / 31.0));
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
    uv = frac(uv);
    float fx = uv.x * (float)width - 0.5;
    float fy = uv.y * (float)height - 0.5;
    int x0 = (int)floor(fx);
    int y0 = (int)floor(fy);
    float tx = fx - (float)x0;
    float ty = fy - (float)y0;
    float m00 = TexZeroFetchMask4Bit(baseWordOffset, width, height, x0, y0);
    float m10 = TexZeroFetchMask4Bit(baseWordOffset, width, height, x0 + 1, y0);
    float m01 = TexZeroFetchMask4Bit(baseWordOffset, width, height, x0, y0 + 1);
    float m11 = TexZeroFetchMask4Bit(baseWordOffset, width, height, x0 + 1, y0 + 1);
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

float4 TexZeroSampleBc1Grid(uint baseUint4Offset, uint width, uint height, uint blocksX, float2 uv, bool bilinear)
{
    float4 col;
    if (!bilinear)
    {
        int x = clamp((int)floor(uv.x * (float)width), 0, (int)width - 1);
        int y = clamp((int)floor(uv.y * (float)height), 0, (int)height - 1);
        col = TexZeroFetchBc1GridTexel(baseUint4Offset, width, height, blocksX, x, y);
    }
    else
    {
        float fx = uv.x * (float)width - 0.5;
        float fy = uv.y * (float)height - 0.5;
        int x0 = (int)floor(fx);
        int y0 = (int)floor(fy);
        float tx = fx - (float)x0;
        float ty = fy - (float)y0;
        float4 c00 = TexZeroFetchBc1GridTexel(baseUint4Offset, width, height, blocksX, x0, y0);
        float4 c10 = TexZeroFetchBc1GridTexel(baseUint4Offset, width, height, blocksX, x0 + 1, y0);
        float4 c01 = TexZeroFetchBc1GridTexel(baseUint4Offset, width, height, blocksX, x0, y0 + 1);
        float4 c11 = TexZeroFetchBc1GridTexel(baseUint4Offset, width, height, blocksX, x0 + 1, y0 + 1);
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
//   BlockBC1 / VQ-BC1 / AdaptiveVqBc1_1024 / AdaptiveDct_1024 / BlockDCT / PackedPalette
//--------------------------------------------------------------------------------------------------
#if defined(TZ_MAIN_MODE_BC1)
float4 TexZeroFetchMainPointUv(float2 ruv)
{
    int x = clamp((int)floor(ruv.x * (float)TZ_MAIN_WIDTH), 0, TZ_MAIN_WIDTH - 1);
    int y = clamp((int)floor(ruv.y * (float)TZ_MAIN_HEIGHT), 0, TZ_MAIN_HEIGHT - 1);
    return TexZeroFetchBc1GridTexel(TZ_MAIN_BC1_U4_OFF, TZ_MAIN_WIDTH, TZ_MAIN_HEIGHT, TZ_MAIN_BLOCKS_X, x, y);
}

float4 TexZeroEvaluateMainBlob(float2 uv, float2 duvdx, float2 duvdy)
{
    float2 ruv = TexZeroRemapMainUv(uv);
    TexZeroRemapDerivatives(duvdx, duvdy);
    float2 texRes = float2((float)TZ_MAIN_WIDTH, (float)TZ_MAIN_HEIGHT);
    float2 invTex = 1.0 / texRes;
    float4 col;

    #if TZ_BLOCK_FILTER == 0
        col = TexZeroFetchMainPointUv(ruv);
    #elif TZ_BLOCK_FILTER == 1
        float fx = ruv.x * texRes.x - 0.5;
        float fy = ruv.y * texRes.y - 0.5;
        int x0 = (int)floor(fx);
        int y0 = (int)floor(fy);
        float tx = fx - (float)x0;
        float ty = fy - (float)y0;
        float4 c00 = TexZeroFetchBc1GridTexel(TZ_MAIN_BC1_U4_OFF, TZ_MAIN_WIDTH, TZ_MAIN_HEIGHT, TZ_MAIN_BLOCKS_X, x0, y0);
        float4 c10 = TexZeroFetchBc1GridTexel(TZ_MAIN_BC1_U4_OFF, TZ_MAIN_WIDTH, TZ_MAIN_HEIGHT, TZ_MAIN_BLOCKS_X, x0 + 1, y0);
        float4 c01 = TexZeroFetchBc1GridTexel(TZ_MAIN_BC1_U4_OFF, TZ_MAIN_WIDTH, TZ_MAIN_HEIGHT, TZ_MAIN_BLOCKS_X, x0, y0 + 1);
        float4 c11 = TexZeroFetchBc1GridTexel(TZ_MAIN_BC1_U4_OFF, TZ_MAIN_WIDTH, TZ_MAIN_HEIGHT, TZ_MAIN_BLOCKS_X, x0 + 1, y0 + 1);
        col = lerp(lerp(c00, c10, tx), lerp(c01, c11, tx), ty);
    #elif TZ_BLOCK_FILTER == 2
        float fp; float2 o0, o1, o2, o3;
        TexZeroComputeRgssOffsets(duvdx, duvdy, texRes, fp, o0, o1, o2, o3);
        if (fp > 0.90)
        {
            col = 0.25 * (
                TexZeroFetchMainPointUv(saturate(ruv + o0)) +
                TexZeroFetchMainPointUv(saturate(ruv + o1)) +
                TexZeroFetchMainPointUv(saturate(ruv + o2)) +
                TexZeroFetchMainPointUv(saturate(ruv + o3)));
        }
        else
        {
            float fx = ruv.x * texRes.x - 0.5;
            float fy = ruv.y * texRes.y - 0.5;
            int x0 = (int)floor(fx);
            int y0 = (int)floor(fy);
            float tx = fx - (float)x0;
            float ty = fy - (float)y0;
            float4 c00 = TexZeroFetchBc1GridTexel(TZ_MAIN_BC1_U4_OFF, TZ_MAIN_WIDTH, TZ_MAIN_HEIGHT, TZ_MAIN_BLOCKS_X, x0, y0);
            float4 c10 = TexZeroFetchBc1GridTexel(TZ_MAIN_BC1_U4_OFF, TZ_MAIN_WIDTH, TZ_MAIN_HEIGHT, TZ_MAIN_BLOCKS_X, x0 + 1, y0);
            float4 c01 = TexZeroFetchBc1GridTexel(TZ_MAIN_BC1_U4_OFF, TZ_MAIN_WIDTH, TZ_MAIN_HEIGHT, TZ_MAIN_BLOCKS_X, x0, y0 + 1);
            float4 c11 = TexZeroFetchBc1GridTexel(TZ_MAIN_BC1_U4_OFF, TZ_MAIN_WIDTH, TZ_MAIN_HEIGHT, TZ_MAIN_BLOCKS_X, x0 + 1, y0 + 1);
            col = lerp(lerp(c00, c10, tx), lerp(c01, c11, tx), ty);
        }
    #else // TZ_BLOCK_FILTER == 3 (EdgeAdaptiveAA + distant Rgss4x)
        float fp; float2 o0, o1, o2, o3;
        TexZeroComputeRgssOffsets(duvdx, duvdy, texRes, fp, o0, o1, o2, o3);
        if (fp > 1.05)
        {
            col = 0.25 * (
                TexZeroFetchMainPointUv(saturate(ruv + o0)) +
                TexZeroFetchMainPointUv(saturate(ruv + o1)) +
                TexZeroFetchMainPointUv(saturate(ruv + o2)) +
                TexZeroFetchMainPointUv(saturate(ruv + o3)));
        }
        else
        {
            float fx = ruv.x * texRes.x - 0.5;
            float fy = ruv.y * texRes.y - 0.5;
            int x0 = (int)floor(fx);
            int y0 = (int)floor(fy);
            float tx = fx - (float)x0;
            float ty = fy - (float)y0;
            float4 c00 = TexZeroFetchBc1GridTexel(TZ_MAIN_BC1_U4_OFF, TZ_MAIN_WIDTH, TZ_MAIN_HEIGHT, TZ_MAIN_BLOCKS_X, x0, y0);
            float4 c10 = TexZeroFetchBc1GridTexel(TZ_MAIN_BC1_U4_OFF, TZ_MAIN_WIDTH, TZ_MAIN_HEIGHT, TZ_MAIN_BLOCKS_X, x0 + 1, y0);
            float4 c01 = TexZeroFetchBc1GridTexel(TZ_MAIN_BC1_U4_OFF, TZ_MAIN_WIDTH, TZ_MAIN_HEIGHT, TZ_MAIN_BLOCKS_X, x0, y0 + 1);
            float4 c11 = TexZeroFetchBc1GridTexel(TZ_MAIN_BC1_U4_OFF, TZ_MAIN_WIDTH, TZ_MAIN_HEIGHT, TZ_MAIN_BLOCKS_X, x0 + 1, y0 + 1);
            col = lerp(lerp(c00, c10, tx), lerp(c01, c11, tx), ty);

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
                    float4 cT0 = TexZeroFetchMainPointUv(saturate(ruv - tDir * (invTex * 0.55)));
                    float4 cT1 = TexZeroFetchMainPointUv(saturate(ruv + tDir * (invTex * 0.55)));
                    float4 cMin = min(min(c00, c10), min(c01, c11));
                    float4 cMax = max(max(c00, c10), max(c01, c11));
                    float4 cTan = clamp(0.5 * (cT0 + cT1), cMin, cMax);
                    float4 cDirected = lerp(cSharp, 0.55 * cSharp + 0.45 * cTan, diagStrength * 0.75);
                    col = lerp(col, cDirected, saturate((contrast - 0.06) * 4.5));
                }
            }
        }
    #endif

    col = saturate(col);
    #if !defined(UNITY_COLORSPACE_GAMMA)
        col.rgb = lilSRGBToLinear(col.rgb);
    #endif
    #if defined(TZ_MAIN_HAS_SMOOTH_ALPHA)
        col.a = TexZeroSampleMask4BitBilinear(TZ_MAIN_ALPHA_WORD_OFF, TZ_MAIN_ALPHA_W, TZ_MAIN_ALPHA_H, ruv);
    #endif
    return col;
}
#elif defined(TZ_MAIN_MODE_VQBC1)
float4 TexZeroFetchVqBc1Texel(int x, int y)
{
    uint wx = (uint)clamp(x, 0, TZ_MAIN_WIDTH - 1);
    uint wy = (uint)clamp(y, 0, TZ_MAIN_HEIGHT - 1);
    uint bIdx = (wy >> 2u) * (uint)TZ_MAIN_BLOCKS_X + (wx >> 2u);
    uint dictIdx = TexZeroBlobReadBitStream(TZ_MAIN_IDX_WORD_OFF, bIdx, (uint)TZ_MAIN_BPI, (uint)TZ_MAIN_IDX_MASK);
    dictIdx = min(dictIdx, (uint)(TZ_MAIN_DICT_SIZE - 1));
    uint2 blk = TexZeroBlobReadBc1Block(TZ_MAIN_DICT_U4_OFF, dictIdx);
    return TexZeroDecodeBc1Texel(blk, wx & 3u, wy & 3u);
}

float4 TexZeroFetchVqBc1Uv(float2 ruv)
{
    int x = clamp((int)floor(ruv.x * (float)TZ_MAIN_WIDTH), 0, TZ_MAIN_WIDTH - 1);
    int y = clamp((int)floor(ruv.y * (float)TZ_MAIN_HEIGHT), 0, TZ_MAIN_HEIGHT - 1);
    return TexZeroFetchVqBc1Texel(x, y);
}

float4 TexZeroEvaluateMainBlob(float2 uv, float2 duvdx, float2 duvdy)
{
    float2 ruv = TexZeroRemapMainUv(uv);
    TexZeroRemapDerivatives(duvdx, duvdy);
    float2 texRes = float2((float)TZ_MAIN_WIDTH, (float)TZ_MAIN_HEIGHT);
    float2 invTex = 1.0 / texRes;
    float4 col;

    #if TZ_BLOCK_FILTER == 0
        col = TexZeroFetchVqBc1Uv(ruv);
    #elif TZ_BLOCK_FILTER == 1
        float fx = ruv.x * texRes.x - 0.5;
        float fy = ruv.y * texRes.y - 0.5;
        int x0 = (int)floor(fx);
        int y0 = (int)floor(fy);
        float tx = fx - (float)x0;
        float ty = fy - (float)y0;
        float4 c00 = TexZeroFetchVqBc1Texel(x0, y0);
        float4 c10 = TexZeroFetchVqBc1Texel(x0 + 1, y0);
        float4 c01 = TexZeroFetchVqBc1Texel(x0, y0 + 1);
        float4 c11 = TexZeroFetchVqBc1Texel(x0 + 1, y0 + 1);
        col = lerp(lerp(c00, c10, tx), lerp(c01, c11, tx), ty);
    #elif TZ_BLOCK_FILTER == 2
        float fp; float2 o0, o1, o2, o3;
        TexZeroComputeRgssOffsets(duvdx, duvdy, texRes, fp, o0, o1, o2, o3);
        if (fp > 0.90)
        {
            col = 0.25 * (
                TexZeroFetchVqBc1Uv(saturate(ruv + o0)) +
                TexZeroFetchVqBc1Uv(saturate(ruv + o1)) +
                TexZeroFetchVqBc1Uv(saturate(ruv + o2)) +
                TexZeroFetchVqBc1Uv(saturate(ruv + o3)));
        }
        else
        {
            float fx = ruv.x * texRes.x - 0.5;
            float fy = ruv.y * texRes.y - 0.5;
            int x0 = (int)floor(fx);
            int y0 = (int)floor(fy);
            float tx = fx - (float)x0;
            float ty = fy - (float)y0;
            float4 c00 = TexZeroFetchVqBc1Texel(x0, y0);
            float4 c10 = TexZeroFetchVqBc1Texel(x0 + 1, y0);
            float4 c01 = TexZeroFetchVqBc1Texel(x0, y0 + 1);
            float4 c11 = TexZeroFetchVqBc1Texel(x0 + 1, y0 + 1);
            col = lerp(lerp(c00, c10, tx), lerp(c01, c11, tx), ty);
        }
    #else // TZ_BLOCK_FILTER == 3 (EdgeAdaptiveAA + distant Rgss4x)
        float fp; float2 o0, o1, o2, o3;
        TexZeroComputeRgssOffsets(duvdx, duvdy, texRes, fp, o0, o1, o2, o3);
        if (fp > 1.05)
        {
            col = 0.25 * (
                TexZeroFetchVqBc1Uv(saturate(ruv + o0)) +
                TexZeroFetchVqBc1Uv(saturate(ruv + o1)) +
                TexZeroFetchVqBc1Uv(saturate(ruv + o2)) +
                TexZeroFetchVqBc1Uv(saturate(ruv + o3)));
        }
        else
        {
            float fx = ruv.x * texRes.x - 0.5;
            float fy = ruv.y * texRes.y - 0.5;
            int x0 = (int)floor(fx);
            int y0 = (int)floor(fy);
            float tx = fx - (float)x0;
            float ty = fy - (float)y0;
            float4 c00 = TexZeroFetchVqBc1Texel(x0, y0);
            float4 c10 = TexZeroFetchVqBc1Texel(x0 + 1, y0);
            float4 c01 = TexZeroFetchVqBc1Texel(x0, y0 + 1);
            float4 c11 = TexZeroFetchVqBc1Texel(x0 + 1, y0 + 1);
            col = lerp(lerp(c00, c10, tx), lerp(c01, c11, tx), ty);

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
                    float4 cT0 = TexZeroFetchVqBc1Uv(saturate(ruv - tDir * (invTex * 0.55)));
                    float4 cT1 = TexZeroFetchVqBc1Uv(saturate(ruv + tDir * (invTex * 0.55)));
                    float4 cMin = min(min(c00, c10), min(c01, c11));
                    float4 cMax = max(max(c00, c10), max(c01, c11));
                    float4 cTan = clamp(0.5 * (cT0 + cT1), cMin, cMax);
                    float4 cDirected = lerp(cSharp, 0.55 * cSharp + 0.45 * cTan, diagStrength * 0.75);
                    col = lerp(col, cDirected, saturate((contrast - 0.06) * 4.5));
                }
            }
        }
    #endif

    col = saturate(col);
    #if !defined(UNITY_COLORSPACE_GAMMA)
        col.rgb = lilSRGBToLinear(col.rgb);
    #endif
    #if defined(TZ_MAIN_HAS_SMOOTH_ALPHA)
        col.a = TexZeroSampleMask4BitBilinear(TZ_MAIN_ALPHA_WORD_OFF, TZ_MAIN_ALPHA_W, TZ_MAIN_ALPHA_H, ruv);
    #endif
    return col;
}
#elif defined(TZ_MAIN_MODE_ADAPTIVE_VQBC1)
float4 TexZeroFetchAdaptiveVqUv(float2 ruv, out uint outLevel)
{
    ruv = saturate(ruv);
    uint tx = (uint)clamp((int)floor(ruv.x * 32.0), 0, 31);
    uint ty = (uint)clamp((int)floor(ruv.y * 32.0), 0, 31);
    uint hdr = TexZeroBlobReadUint(TZ_MAIN_TILE_HDR_WORD_OFF + ty * 32u + tx);
    uint lvl = hdr >> 30u;
    outLevel = lvl;
    if (lvl == 0u)
    {
        float3 sc = TexZeroUnpackRgb565(hdr & 0xFFFFu);
        float sa = (float)((hdr >> 16u) & 0xFFu) * (1.0 / 255.0);
        return float4(sc, sa);
    }
    uint baseBlk = hdr & 0x3FFFFFFFu;
    float localU = saturate(ruv.x * 32.0 - (float)tx);
    float localV = saturate(ruv.y * 32.0 - (float)ty);
    uint tileRes = (lvl == 2u) ? 32u : 16u;
    uint blocksPerSide = (lvl == 2u) ? 8u : 4u;
    uint px = min((uint)floor(localU * (float)tileRes), tileRes - 1u);
    uint py = min((uint)floor(localV * (float)tileRes), tileRes - 1u);
    uint bIdx = baseBlk + (py >> 2u) * blocksPerSide + (px >> 2u);
    uint dictIdx = TexZeroBlobReadBitStream(TZ_MAIN_IDX_WORD_OFF, bIdx, (uint)TZ_MAIN_BPI, (uint)TZ_MAIN_IDX_MASK);
    dictIdx = min(dictIdx, (uint)(TZ_MAIN_DICT_SIZE - 1));
    uint2 blk = TexZeroBlobReadBc1Block(TZ_MAIN_DICT_U4_OFF, dictIdx);
    return TexZeroDecodeBc1Texel(blk, px & 3u, py & 3u);
}

float4 TexZeroEvaluateMainBlob(float2 uv, float2 duvdx, float2 duvdy)
{
    float2 ruv = TexZeroRemapMainUv(uv);
    TexZeroRemapDerivatives(duvdx, duvdy);
    float4 col;

    #if TZ_BLOCK_FILTER == 0
        uint dummyLvl;
        col = TexZeroFetchAdaptiveVqUv(ruv, dummyLvl);
    #else
        uint txC = (uint)clamp((int)floor(ruv.x * 32.0), 0, 31);
        uint tyC = (uint)clamp((int)floor(ruv.y * 32.0), 0, 31);
        uint hdrC = TexZeroBlobReadUint(TZ_MAIN_TILE_HDR_WORD_OFF + tyC * 32u + txC);
        uint lvlC = hdrC >> 30u;
        float localU = saturate(ruv.x * 32.0 - (float)txC);
        float localV = saturate(ruv.y * 32.0 - (float)tyC);

        // Ultra-fast early out inside solid/unused Level 0 tiles (still blends seamlessly within 1 texel of tile edge)
        if (lvlC == 0u && localU > 0.04 && localU < 0.96 && localV > 0.04 && localV < 0.96)
        {
            col = float4(TexZeroUnpackRgb565(hdrC & 0xFFFFu), (float)((hdrC >> 16u) & 0xFFu) * (1.0 / 255.0));
        }
        else
        {
            float effRes = (lvlC == 2u) ? 1024.0 : 512.0;
            float invRes = 1.0 / effRes;
            float2 texRes = float2(effRes, effRes);

            #if TZ_BLOCK_FILTER == 1
                float fx = ruv.x * effRes - 0.5;
                float fy = ruv.y * effRes - 0.5;
                int x0 = (int)floor(fx);
                int y0 = (int)floor(fy);
                float tx = fx - (float)x0;
                float ty = fy - (float)y0;
                float u0 = ((float)x0 + 0.5) * invRes;
                float v0 = ((float)y0 + 0.5) * invRes;
                float u1 = u0 + invRes;
                float v1 = v0 + invRes;
                uint dl;
                float4 c00 = TexZeroFetchAdaptiveVqUv(float2(u0, v0), dl);
                float4 c10 = TexZeroFetchAdaptiveVqUv(float2(u1, v0), dl);
                float4 c01 = TexZeroFetchAdaptiveVqUv(float2(u0, v1), dl);
                float4 c11 = TexZeroFetchAdaptiveVqUv(float2(u1, v1), dl);
                col = lerp(lerp(c00, c10, tx), lerp(c01, c11, tx), ty);
            #elif TZ_BLOCK_FILTER == 2
                float fp; float2 o0, o1, o2, o3;
                TexZeroComputeRgssOffsets(duvdx, duvdy, texRes, fp, o0, o1, o2, o3);
                uint dl;
                if (fp > 0.90)
                {
                    col = 0.25 * (
                        TexZeroFetchAdaptiveVqUv(ruv + o0, dl) +
                        TexZeroFetchAdaptiveVqUv(ruv + o1, dl) +
                        TexZeroFetchAdaptiveVqUv(ruv + o2, dl) +
                        TexZeroFetchAdaptiveVqUv(ruv + o3, dl));
                }
                else
                {
                    float fx = ruv.x * effRes - 0.5;
                    float fy = ruv.y * effRes - 0.5;
                    int x0 = (int)floor(fx);
                    int y0 = (int)floor(fy);
                    float tx = fx - (float)x0;
                    float ty = fy - (float)y0;
                    float u0 = ((float)x0 + 0.5) * invRes;
                    float v0 = ((float)y0 + 0.5) * invRes;
                    float u1 = u0 + invRes;
                    float v1 = v0 + invRes;
                    float4 c00 = TexZeroFetchAdaptiveVqUv(float2(u0, v0), dl);
                    float4 c10 = TexZeroFetchAdaptiveVqUv(float2(u1, v0), dl);
                    float4 c01 = TexZeroFetchAdaptiveVqUv(float2(u0, v1), dl);
                    float4 c11 = TexZeroFetchAdaptiveVqUv(float2(u1, v1), dl);
                    col = lerp(lerp(c00, c10, tx), lerp(c01, c11, tx), ty);
                }
            #else // TZ_BLOCK_FILTER == 3 (EdgeAdaptiveAA + distant Rgss4x)
                float fp; float2 o0, o1, o2, o3;
                TexZeroComputeRgssOffsets(duvdx, duvdy, texRes, fp, o0, o1, o2, o3);
                uint dl;
                if (fp > 1.05)
                {
                    col = 0.25 * (
                        TexZeroFetchAdaptiveVqUv(ruv + o0, dl) +
                        TexZeroFetchAdaptiveVqUv(ruv + o1, dl) +
                        TexZeroFetchAdaptiveVqUv(ruv + o2, dl) +
                        TexZeroFetchAdaptiveVqUv(ruv + o3, dl));
                }
                else
                {
                    float fx = ruv.x * effRes - 0.5;
                    float fy = ruv.y * effRes - 0.5;
                    int x0 = (int)floor(fx);
                    int y0 = (int)floor(fy);
                    float tx = fx - (float)x0;
                    float ty = fy - (float)y0;
                    float u0 = ((float)x0 + 0.5) * invRes;
                    float v0 = ((float)y0 + 0.5) * invRes;
                    float u1 = u0 + invRes;
                    float v1 = v0 + invRes;
                    float4 c00 = TexZeroFetchAdaptiveVqUv(float2(u0, v0), dl);
                    float4 c10 = TexZeroFetchAdaptiveVqUv(float2(u1, v0), dl);
                    float4 c01 = TexZeroFetchAdaptiveVqUv(float2(u0, v1), dl);
                    float4 c11 = TexZeroFetchAdaptiveVqUv(float2(u1, v1), dl);
                    col = lerp(lerp(c00, c10, tx), lerp(c01, c11, tx), ty);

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
                            float4 cT0 = TexZeroFetchAdaptiveVqUv(ruv - tDir * (invRes * 0.55), dl);
                            float4 cT1 = TexZeroFetchAdaptiveVqUv(ruv + tDir * (invRes * 0.55), dl);
                            float4 cMin = min(min(c00, c10), min(c01, c11));
                            float4 cMax = max(max(c00, c10), max(c01, c11));
                            float4 cTan = clamp(0.5 * (cT0 + cT1), cMin, cMax);
                            float4 cDirected = lerp(cSharp, 0.55 * cSharp + 0.45 * cTan, diagStrength * 0.75);
                            col = lerp(col, cDirected, saturate((contrast - 0.06) * 4.5));
                        }
                    }
                }
            #endif
        }
    #endif

    col = saturate(col);
    #if !defined(UNITY_COLORSPACE_GAMMA)
        col.rgb = lilSRGBToLinear(col.rgb);
    #endif
    #if defined(TZ_MAIN_HAS_SMOOTH_ALPHA)
        col.a = TexZeroSampleMask4BitBilinear(TZ_MAIN_ALPHA_WORD_OFF, TZ_MAIN_ALPHA_W, TZ_MAIN_ALPHA_H, ruv);
    #endif
    return col;
}
#elif defined(TZ_MAIN_MODE_ADAPTIVE_DCT)
float4 TexZeroFetchAdaptiveDctUv(float2 ruv, bool continuous, out uint outLevel)
{
    ruv = saturate(ruv);
    uint tx = (uint)clamp((int)floor(ruv.x * 32.0), 0, 31);
    uint ty = (uint)clamp((int)floor(ruv.y * 32.0), 0, 31);
    uint hdr = TexZeroBlobReadUint(TZ_MAIN_TILE_HDR_WORD_OFF + ty * 32u + tx);
    uint lvl = hdr >> 30u;
    outLevel = lvl;
    if (lvl == 0u)
    {
        float3 sc = TexZeroUnpackRgb565(hdr & 0xFFFFu);
        float sa = (float)((hdr >> 16u) & 0xFFu) * (1.0 / 255.0);
        return float4(sc, sa);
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

float4 TexZeroEvaluateMainBlob(float2 uv, float2 duvdx, float2 duvdy)
{
    float2 ruv = TexZeroRemapMainUv(uv);
    TexZeroRemapDerivatives(duvdx, duvdy);
    float4 col;
    uint lvlC;

    #if TZ_BLOCK_FILTER == 0
        col = TexZeroFetchAdaptiveDctUv(ruv, false, lvlC);
    #elif TZ_BLOCK_FILTER == 1
        col = TexZeroFetchAdaptiveDctUv(ruv, true, lvlC);
    #else // TZ_BLOCK_FILTER == 2 (Rgss4x) or 3 (EdgeAdaptiveAA) -> continuous 17-entry LUT closeup + 4x RGSS at distance
        float4 center = TexZeroFetchAdaptiveDctUv(ruv, true, lvlC);
        float effRes = (lvlC == 3u) ? 1024.0 : ((lvlC == 2u) ? 512.0 : 256.0);
        float fp; float2 o0, o1, o2, o3;
        TexZeroComputeRgssOffsets(duvdx, duvdy, float2(effRes, effRes), fp, o0, o1, o2, o3);
        if (lvlC > 0u && fp > 1.05)
        {
            uint dl;
            col = 0.25 * (
                TexZeroFetchAdaptiveDctUv(ruv + o0, true, dl) +
                TexZeroFetchAdaptiveDctUv(ruv + o1, true, dl) +
                TexZeroFetchAdaptiveDctUv(ruv + o2, true, dl) +
                TexZeroFetchAdaptiveDctUv(ruv + o3, true, dl));
        }
        else
        {
            col = center;
        }
    #endif

    col = saturate(col);
    #if defined(TZ_MAIN_HAS_SMOOTH_ALPHA)
        col.a = TexZeroSampleMask4BitBilinear(TZ_MAIN_ALPHA_WORD_OFF, TZ_MAIN_ALPHA_W, TZ_MAIN_ALPHA_H, ruv);
    #endif
    #if !defined(UNITY_COLORSPACE_GAMMA)
        col.rgb = lilSRGBToLinear(col.rgb);
    #endif
    return col;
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

    #if TZ_BLOCK_FILTER == 0
        rgb = TexZeroFetchBlockDctRgb(ruv, false);
    #elif TZ_BLOCK_FILTER == 1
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
        alpha = TexZeroSampleMask4BitBilinear(TZ_MAIN_ALPHA_WORD_OFF, TZ_MAIN_ALPHA_W, TZ_MAIN_ALPHA_H, ruv);
    #endif
    float4 col = float4(rgb, alpha);
    #if !defined(UNITY_COLORSPACE_GAMMA)
        col.rgb = lilSRGBToLinear(col.rgb);
    #endif
    return col;
}
#endif

#if defined(TZ_MAIN_MODE_BC1) || defined(TZ_MAIN_MODE_VQBC1) || defined(TZ_MAIN_MODE_ADAPTIVE_VQBC1) || defined(TZ_MAIN_MODE_ADAPTIVE_DCT) || defined(TZ_MAIN_MODE_PALETTE) || defined(TZ_MAIN_MODE_DCT128) || defined(TZ_MAIN_MODE_DCT64)
    #if defined(TZ_USE_REPACKED_UV)
        #define TZ_MAIN_UV fd.uv3
    #else
        #define TZ_MAIN_UV fd.uvMain
    #endif

    // Compute ddx/ddy BEFORE any dynamic branch to strictly guarantee 0 FXC X4121 warnings!
    // Keep _MainTex live in DX11 reflection so lilToon's sampler_MainTex stays valid for any remaining slots.
    #define OVERRIDE_MAIN \
        { \
            float2 tzUv = TZ_MAIN_UV; \
            float2 tzDdx = ddx(tzUv); \
            float2 tzDdy = ddy(tzUv); \
            if (_TZ_PaletteFilter > 10.0) { LIL_GET_MAIN_TEX } \
            else { fd.col = TexZeroEvaluateMainBlob(tzUv, tzDdx, tzDdy); } \
        } \
        LIL_APPLY_MAIN_TONECORRECTION \
        fd.col *= _Color;

    #define OVERRIDE_OUTLINE_COLOR \
        { \
            float2 tzUv = TZ_MAIN_UV; \
            float2 tzDdx = ddx(tzUv); \
            float2 tzDdy = ddy(tzUv); \
            if (_TZ_UseForOutline > 0.5) { fd.col = TexZeroEvaluateMainBlob(tzUv, tzDdx, tzDdy); } \
            else { LIL_GET_OUTLINE_TEX } \
        } \
        LIL_APPLY_OUTLINE_TONECORRECTION \
        LIL_APPLY_OUTLINE_COLOR
#endif

//--------------------------------------------------------------------------------------------------
// Secondary Baked Hooks into Verified lilToon 2.4.1 OVERRIDE_* Macros (always sample UV0 / fd.uvMain)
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

// 2. _BumpMap (2-channel XY packed tangent-space normal via OVERRIDE_NORMAL_1ST)
#if defined(TZ_HAS_SEC_BUMPMAP) && (defined(LIL_PASS_FORWARD) || defined(LIL_PASS_FORWARDADD))
float2 TexZeroFetchNormalXy(int x, int y)
{
    uint wx = (uint)clamp(x, 0, TZ_SEC_BUMP_W - 1);
    uint wy = (uint)clamp(y, 0, TZ_SEC_BUMP_H - 1);
    uint idx = wy * (uint)TZ_SEC_BUMP_W + wx;
    uint word = TexZeroBlobReadUint(TZ_SEC_BUMP_WORD_OFF + (idx / (uint)TZ_SEC_BUMP_TPU));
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
    uv = frac(uv);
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
        }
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
        emiUv = emiUv * _EmissionMap_ST.xy + _EmissionMap_ST.zw;

        #if defined(TZ_HAS_SEC_EMISSION)
            emissionColor *= TexZeroSampleBc1Grid(TZ_SEC_EMI_U4_OFF, TZ_SEC_EMI_W, TZ_SEC_EMI_H, TZ_SEC_EMI_BX, frac(emiUv), true);
        #elif defined(LIL_FEATURE_EmissionMap)
            emissionColor *= LIL_SAMPLE_2D(_EmissionMap, sampler_EmissionMap, emiUv);
        #endif

        #if defined(TZ_HAS_SEC_EMISSION_MASK)
            #if defined(LIL_PASS_FORWARD) || defined(LIL_PASS_FORWARDADD)
                float2 emiMaskUv = fd.uvMain * _EmissionBlendMask_ST.xy + _EmissionBlendMask_ST.zw;
            #else
                float2 emiMaskUv = fd.uvMain;
            #endif
            float emiMask = TexZeroSampleMask4BitBilinear(TZ_SEC_EMIMASK_WORD_OFF, TZ_SEC_EMIMASK_W, TZ_SEC_EMIMASK_H, emiMaskUv);
            emissionColor *= emiMask;
        #elif defined(LIL_FEATURE_EmissionBlendMask) && (defined(LIL_PASS_FORWARD) || defined(LIL_PASS_FORWARDADD))
            emissionColor *= LIL_SAMPLE_2D_ST(_EmissionBlendMask, sampler_MainTex, fd.uvMain);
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
            shadowColorTex = TexZeroSampleBc1Grid(TZ_SEC_SHADCOL_U4_OFF, TZ_SEC_SHADCOL_W, TZ_SEC_SHADCOL_H, TZ_SEC_SHADCOL_BX, frac(fd.uvMain), true);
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

// 6. _RimColorTex (Forward rimlight)
#if defined(TZ_HAS_SEC_RIM_COLOR) && (defined(LIL_PASS_FORWARD) || defined(LIL_PASS_FORWARDADD))
void TexZeroLilGetRim(inout lilFragData fd)
{
    if (_UseRim)
    {
        float4 rimColor = _RimColor;
        float rimMask = TexZeroSampleMask4BitBilinear(TZ_SEC_RIM_WORD_OFF, TZ_SEC_RIM_W, TZ_SEC_RIM_H, fd.uvMain * _RimColorTex_ST.xy + _RimColorTex_ST.zw);
        rimColor *= rimMask;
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

// 8. _BacklightColorTex (Forward Backlight)
#if defined(TZ_HAS_SEC_BACKLIGHT_COLOR) && (defined(LIL_PASS_FORWARD) || defined(LIL_PASS_FORWARDADD))
void TexZeroLilBacklight(inout lilFragData fd)
{
    if (_UseBacklight)
    {
        float3 N = fd.N;
        #if defined(LIL_FEATURE_NORMAL_1ST) || defined(LIL_FEATURE_NORMAL_2ND)
            N = lerp(fd.origN, fd.N, _BacklightNormalStrength);
        #endif
        float4 backlightColor = _BacklightColor;
        float blMask = TexZeroSampleMask4BitBilinear(TZ_SEC_BACKLIGHT_WORD_OFF, TZ_SEC_BACKLIGHT_W, TZ_SEC_BACKLIGHT_H, fd.uvMain * _BacklightColorTex_ST.xy + _BacklightColorTex_ST.zw);
        backlightColor *= blMask;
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
