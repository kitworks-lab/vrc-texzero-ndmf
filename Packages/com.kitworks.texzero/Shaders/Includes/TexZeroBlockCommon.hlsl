#ifndef TEXZERO_BLOCK_COMMON_INCLUDED
#define TEXZERO_BLOCK_COMMON_INCLUDED

// Expects static const uint4 _TZ_Blob[TZ_BLOB_UINT4S] declared in top-level HLSLINCLUDE.
// All indexing is strictly unsigned (uint) to guarantee 0 errors / 0 warnings on FXC D3D11 SM 5.0.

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
    uv = frac(uv);
    #if defined(TZ_HAS_UV_CROP)
        uv = saturate((uv - TZ_UV_CROP_RECT.xy) * TZ_UV_CROP_RECT.zw);
    #endif
    return uv;
}

//--------------------------------------------------------------------------------------------------
// Main Texture Evaluator (BlockBC1 / VQ-BC1 / PackedPalette / SolidColor / KeepTexture)
//--------------------------------------------------------------------------------------------------
#if defined(TZ_MAIN_MODE_BC1)
float4 TexZeroEvaluateMainBlob(float2 uv)
{
    float2 ruv = TexZeroRemapMainUv(uv);
    #if defined(TZ_STATIC_1SAMPLE)
        float4 col = TexZeroSampleBc1Grid(TZ_MAIN_BC1_U4_OFF, TZ_MAIN_WIDTH, TZ_MAIN_HEIGHT, TZ_MAIN_BLOCKS_X, ruv, false);
    #else
        float4 col = TexZeroSampleBc1Grid(TZ_MAIN_BC1_U4_OFF, TZ_MAIN_WIDTH, TZ_MAIN_HEIGHT, TZ_MAIN_BLOCKS_X, ruv, _TZ_PaletteFilter >= 0.5);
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

float4 TexZeroEvaluateMainBlob(float2 uv)
{
    float2 ruv = TexZeroRemapMainUv(uv);
    float4 col;
    #if defined(TZ_STATIC_1SAMPLE)
        int x = clamp((int)floor(ruv.x * (float)TZ_MAIN_WIDTH), 0, TZ_MAIN_WIDTH - 1);
        int y = clamp((int)floor(ruv.y * (float)TZ_MAIN_HEIGHT), 0, TZ_MAIN_HEIGHT - 1);
        col = TexZeroFetchVqBc1Texel(x, y);
    #else
        if (_TZ_PaletteFilter < 0.5)
        {
            int x = clamp((int)floor(ruv.x * (float)TZ_MAIN_WIDTH), 0, TZ_MAIN_WIDTH - 1);
            int y = clamp((int)floor(ruv.y * (float)TZ_MAIN_HEIGHT), 0, TZ_MAIN_HEIGHT - 1);
            col = TexZeroFetchVqBc1Texel(x, y);
        }
        else
        {
            float fx = ruv.x * (float)TZ_MAIN_WIDTH - 0.5;
            float fy = ruv.y * (float)TZ_MAIN_HEIGHT - 0.5;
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

float4 TexZeroEvaluateMainBlob(float2 uv)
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
// Precomputed 17-entry half-texel 1D DCT-II basis scaled by sqrt(2) for k = 1..4 (m = 0..16 -> s = m * 0.5 in [0, 8]).
// Zero cos() instructions at runtime; odd entries m = 2*n+1 match 8-point integer DCT texel centers bit-exactly.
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

float4 TexZeroDctEvalBasis4(float blockFrac)
{
    float4 res = 0.0;
    #if defined(TZ_STATIC_1SAMPLE)
        uint idx = (uint)clamp((int)floor(blockFrac * 8.0), 0, 7) * 2u + 1u;
        res = float4(_TZ_DctCos17[0][idx], _TZ_DctCos17[1][idx], _TZ_DctCos17[2][idx], _TZ_DctCos17[3][idx]);
    #else
        if (_TZ_PaletteFilter < 0.5)
        {
            uint idx = (uint)clamp((int)floor(blockFrac * 8.0), 0, 7) * 2u + 1u;
            res = float4(_TZ_DctCos17[0][idx], _TZ_DctCos17[1][idx], _TZ_DctCos17[2][idx], _TZ_DctCos17[3][idx]);
        }
        else
        {
            float p = saturate(blockFrac) * 16.0;
            uint i0 = min((uint)floor(p), 15u);
            uint i1 = i0 + 1u;
            float t = p - (float)i0;
            res = float4(
                lerp(_TZ_DctCos17[0][i0], _TZ_DctCos17[0][i1], t),
                lerp(_TZ_DctCos17[1][i0], _TZ_DctCos17[1][i1], t),
                lerp(_TZ_DctCos17[2][i0], _TZ_DctCos17[2][i1], t),
                lerp(_TZ_DctCos17[3][i0], _TZ_DctCos17[3][i1], t));
        }
    #endif
    return res;
}

float2 TexZeroDctEvalBasis2(float blockFrac)
{
    float2 res = 0.0;
    #if defined(TZ_STATIC_1SAMPLE)
        uint idx = (uint)clamp((int)floor(blockFrac * 8.0), 0, 7) * 2u + 1u;
        res = float2(_TZ_DctCos17[0][idx], _TZ_DctCos17[1][idx]);
    #else
        if (_TZ_PaletteFilter < 0.5)
        {
            uint idx = (uint)clamp((int)floor(blockFrac * 8.0), 0, 7) * 2u + 1u;
            res = float2(_TZ_DctCos17[0][idx], _TZ_DctCos17[1][idx]);
        }
        else
        {
            float p = saturate(blockFrac) * 16.0;
            uint i0 = min((uint)floor(p), 15u);
            uint i1 = i0 + 1u;
            float t = p - (float)i0;
            res = float2(
                lerp(_TZ_DctCos17[0][i0], _TZ_DctCos17[0][i1], t),
                lerp(_TZ_DctCos17[1][i0], _TZ_DctCos17[1][i1], t));
        }
    #endif
    return res;
}

float4 TexZeroEvaluateMainBlob(float2 uv)
{
    float2 ruv = TexZeroRemapMainUv(uv);
    float gx = ruv.x * (float)TZ_MAIN_BLOCKS_X;
    float gy = ruv.y * (float)TZ_MAIN_BLOCKS_Y;
    uint bx = (uint)clamp((int)floor(gx), 0, TZ_MAIN_BLOCKS_X - 1);
    uint by = (uint)clamp((int)floor(gy), 0, TZ_MAIN_BLOCKS_Y - 1);
    float bfx = gx - (float)bx;
    float bfy = gy - (float)by;
    uint bIdx = by * (uint)TZ_MAIN_BLOCKS_X + bx;

    float yVal, cbVal, crVal;
    #if defined(TZ_MAIN_MODE_DCT128)
        uint4 blk = _TZ_Blob[TZ_MAIN_DCT_U4_OFF + bIdx];
        float4 cx = TexZeroDctEvalBasis4(bfx);
        float4 cy = TexZeroDctEvalBasis4(bfy);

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

        yVal = dcY + sY * acY;
        cbVal = dcCb + sC * acCb;
        crVal = dcCr + sC * acCr;
    #else
        uint2 blk = TexZeroBlobReadBc1Block(TZ_MAIN_DCT_U4_OFF, bIdx);
        float2 cx = TexZeroDctEvalBasis2(bfx);
        float2 cy = TexZeroDctEvalBasis2(bfy);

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

        yVal = dcY + sY * acY;
        cbVal = dcCb + sC * acCb;
        crVal = dcCr + sC * acCr;
    #endif

    float3 rgb = saturate(float3(
        yVal + 1.402 * crVal,
        yVal - 0.344136 * cbVal - 0.714136 * crVal,
        yVal + 1.772 * cbVal));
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
#elif defined(TZ_MAIN_MODE_VECTORSDF)
float4 TexZeroReadVectorPalette(uint palIdx)
{
    palIdx = min(palIdx, (uint)(TZ_VSDF_PAL_COUNT - 1));
    uint rgba = TexZeroBlobReadUint(TZ_VSDF_PAL_WORD_OFF + palIdx);
    return float4(
        (float)(rgba & 0xFFu) * (1.0 / 255.0),
        (float)((rgba >> 8u) & 0xFFu) * (1.0 / 255.0),
        (float)((rgba >> 16u) & 0xFFu) * (1.0 / 255.0),
        (float)((rgba >> 24u) & 0xFFu) * (1.0 / 255.0));
}

#if defined(TZ_VSDF_HAS_SMOOTH_BASE)
float3 TexZeroFetchSmoothBaseTexel(int x, int y)
{
    uint wx = (uint)clamp(x, 0, TZ_VSDF_SB_RES - 1);
    uint wy = (uint)clamp(y, 0, TZ_VSDF_SB_RES - 1);
    uint idx = wy * (uint)TZ_VSDF_SB_RES + wx;
    uint word = TexZeroBlobReadUint(TZ_VSDF_SB_WORD_OFF + (idx >> 1u));
    uint c565 = ((idx & 1u) == 0u) ? (word & 0xFFFFu) : (word >> 16u);
    return TexZeroUnpackRgb565(c565);
}

float3 TexZeroSampleSmoothBaseBilinear(float2 uv)
{
    float fx = uv.x * (float)TZ_VSDF_SB_RES - 0.5;
    float fy = uv.y * (float)TZ_VSDF_SB_RES - 0.5;
    int x0 = (int)floor(fx);
    int y0 = (int)floor(fy);
    float tx = fx - (float)x0;
    float ty = fy - (float)y0;
    float3 c00 = TexZeroFetchSmoothBaseTexel(x0, y0);
    float3 c10 = TexZeroFetchSmoothBaseTexel(x0 + 1, y0);
    float3 c01 = TexZeroFetchSmoothBaseTexel(x0, y0 + 1);
    float3 c11 = TexZeroFetchSmoothBaseTexel(x0 + 1, y0 + 1);
    return lerp(lerp(c00, c10, tx), lerp(c01, c11, tx), ty);
}
#endif

float4 TexZeroEvaluateMainBlob(float2 uv)
{
    // Compute fwidth BEFORE any branch so FXC emits 0 gradient-in-branch warnings
    float2 ruv = TexZeroRemapMainUv(uv);
    #if defined(TZ_HAS_UV_CROP)
        float2 fw = fwidth(uv * TZ_UV_CROP_RECT.zw);
    #else
        float2 fw = fwidth(uv);
    #endif
    float aa = max(length(fw) * 0.70710678, 1e-4);

    uint tx = (uint)clamp((int)floor(ruv.x * (float)TZ_VSDF_TILE_GRID), 0, TZ_VSDF_TILE_GRID - 1);
    uint ty = (uint)clamp((int)floor(ruv.y * (float)TZ_VSDF_TILE_GRID), 0, TZ_VSDF_TILE_GRID - 1);
    uint hdr = TexZeroBlobReadUint(TZ_VSDF_TILE_HDR_WORD_OFF + ty * (uint)TZ_VSDF_TILE_GRID + tx);
    uint edgeStart = hdr & 0xFFFFu;
    uint edgeCount = min((hdr >> 16u) & 0xFFu, (uint)TZ_VSDF_MAX_PER_TILE);
    uint bgIdx = (hdr >> 24u) & 0xFFu;

    #if defined(TZ_VSDF_HAS_SMOOTH_BASE)
        float3 smoothBase = TexZeroSampleSmoothBaseBilinear(ruv);
    #endif

    float4 col;
    if (edgeCount == 0u || (uint)TZ_VSDF_EDGE_COUNT == 0u)
    {
        #if defined(TZ_VSDF_HAS_SMOOTH_BASE)
            float sa = 1.0;
            #if defined(TZ_MAIN_HAS_SMOOTH_ALPHA)
                sa = TexZeroSampleMask4BitBilinear(TZ_MAIN_ALPHA_WORD_OFF, TZ_MAIN_ALPHA_W, TZ_MAIN_ALPHA_H, ruv);
            #endif
            col = float4(smoothBase, sa);
        #else
            col = TexZeroReadVectorPalette(bgIdx);
        #endif
    }
    else
    {
        float bestDist = 1e9;
        float bestOrth = -1.0;
        float bestSigned = 0.0;
        uint bestLeft = bgIdx;
        uint bestRight = bgIdx;

        [loop]
        for (uint k = 0u; k < edgeCount; k++)
        {
            uint refIdx = edgeStart + k;
            uint refWord = TexZeroBlobReadUint(TZ_VSDF_TILE_REF_WORD_OFF + (refIdx >> 1u));
            uint eIdx = ((refIdx & 1u) == 0u) ? (refWord & 0xFFFFu) : (refWord >> 16u);
            eIdx = min(eIdx, (uint)max(TZ_VSDF_EDGE_COUNT - 1, 0));

            uint2 ed = TexZeroBlobReadBc1Block(TZ_VSDF_EDGE_U4_OFF, eIdx);
            float2 p0 = float2((float)(ed.x & 0x7FFu), (float)((ed.x >> 11u) & 0x7FFu)) * (1.0 / 2047.0);
            float2 p1 = float2((float)(ed.y & 0x7FFu), (float)((ed.y >> 11u) & 0x7FFu)) * (1.0 / 2047.0);
            uint leftIdx = (ed.x >> 22u) & 0x1Fu;
            uint rightIdx = (ed.x >> 27u) & 0x1Fu;

            float2 ab = p1 - p0;
            float len2 = max(dot(ab, ab), 1e-10);
            float t = saturate(dot(ruv - p0, ab) / len2);
            float2 diff = ruv - (p0 + ab * t);
            float dist = length(diff);
            float2 dir = ab * rsqrt(len2);
            float crossVal = dir.x * diff.y - dir.y * diff.x;
            float orth = abs(crossVal) / max(dist, 1e-6);

            if (dist < bestDist - 1e-5 || (abs(dist - bestDist) <= 1e-5 && orth > bestOrth))
            {
                bestDist = dist;
                bestOrth = orth;
                bestSigned = (crossVal >= 0.0) ? dist : -dist;
                bestLeft = leftIdx;
                bestRight = rightIdx;
            }
        }

        float w = smoothstep(-aa, aa, bestSigned);
        float4 colL = TexZeroReadVectorPalette(bestLeft);
        float4 colR = TexZeroReadVectorPalette(bestRight);
        float4 vecCol = lerp(colR, colL, w);

        #if defined(TZ_VSDF_HAS_SMOOTH_BASE)
            float band = 1.20 / (float)TZ_VSDF_SB_RES;
            float edgeProx = 1.0 - smoothstep(band * 0.55, band, bestDist);
            float outA = vecCol.a;
            #if defined(TZ_MAIN_HAS_SMOOTH_ALPHA)
                float sa = TexZeroSampleMask4BitBilinear(TZ_MAIN_ALPHA_WORD_OFF, TZ_MAIN_ALPHA_W, TZ_MAIN_ALPHA_H, ruv);
                outA = lerp(sa, vecCol.a, edgeProx);
            #endif
            col = float4(lerp(smoothBase, vecCol.rgb, edgeProx), outA);
        #else
            col = vecCol;
        #endif
    }

    col = saturate(col);
    #if !defined(UNITY_COLORSPACE_GAMMA)
        col.rgb = lilSRGBToLinear(col.rgb);
    #endif
    return col;
}
#endif

#if defined(TZ_MAIN_MODE_BC1) || defined(TZ_MAIN_MODE_VQBC1) || defined(TZ_MAIN_MODE_PALETTE) || defined(TZ_MAIN_MODE_DCT128) || defined(TZ_MAIN_MODE_DCT64) || defined(TZ_MAIN_MODE_VECTORSDF)
    // Keep _MainTex live in DX11 reflection so lilToon's sampler_MainTex stays valid for any remaining slots
    #define OVERRIDE_MAIN \
        if (_TZ_PaletteFilter > 10.0) { LIL_GET_MAIN_TEX } \
        else { fd.col = TexZeroEvaluateMainBlob(fd.uvMain); } \
        LIL_APPLY_MAIN_TONECORRECTION \
        fd.col *= _Color;

    #define OVERRIDE_OUTLINE_COLOR \
        if (_TZ_UseForOutline > 0.5) { fd.col = TexZeroEvaluateMainBlob(fd.uvMain); } \
        else { LIL_GET_OUTLINE_TEX } \
        LIL_APPLY_OUTLINE_TONECORRECTION \
        LIL_APPLY_OUTLINE_COLOR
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
