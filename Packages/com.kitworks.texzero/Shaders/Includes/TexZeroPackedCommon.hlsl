#ifndef TEXZERO_PACKED_COMMON_INCLUDED
#define TEXZERO_PACKED_COMMON_INCLUDED

float4 TexZeroFetchPackedTexel(int x, int y)
{
    // Clamp within [0, W-1] x [0, H-1] (UV tiling is already handled by frac(uv)):
    // eliminates border wrap-bleed in Bilinear AND avoids any signed integer modulo warning (0 err / 0 warn).
    uint wx = (uint)clamp(x, 0, TZ_PAL_WIDTH - 1);
    uint wy = (uint)clamp(y, 0, TZ_PAL_HEIGHT - 1);
    uint linearIdx = wy * (uint)TZ_PAL_WIDTH + wx;
    uint word = linearIdx / (uint)TZ_PAL_PPU;
    uint slot = linearIdx % (uint)TZ_PAL_PPU;
    uint palIdx = (_TZ_Pixels[word] >> (slot * (uint)TZ_PAL_BPP)) & TZ_PAL_MASK;
    palIdx = min(palIdx, (uint)(TZ_PAL_COUNT - 1));
    uint rgba = _TZ_Palette[palIdx];
    return float4(
        (float)(rgba & 0xFFu) / 255.0,
        (float)((rgba >> 8u) & 0xFFu) / 255.0,
        (float)((rgba >> 16u) & 0xFFu) / 255.0,
        (float)((rgba >> 24u) & 0xFFu) / 255.0);
}

float4 TexZeroEvaluatePackedPalette(float2 uv)
{
    uv = frac(uv);
    float4 col;
    if (_TZ_PaletteFilter < 0.5)
    {
        int x = clamp((int)floor(uv.x * (float)TZ_PAL_WIDTH), 0, TZ_PAL_WIDTH - 1);
        int y = clamp((int)floor(uv.y * (float)TZ_PAL_HEIGHT), 0, TZ_PAL_HEIGHT - 1);
        col = TexZeroFetchPackedTexel(x, y);
    }
    else
    {
        float fx = uv.x * (float)TZ_PAL_WIDTH - 0.5;
        float fy = uv.y * (float)TZ_PAL_HEIGHT - 0.5;
        int x0 = (int)floor(fx);
        int y0 = (int)floor(fy);
        float tx = fx - (float)x0;
        float ty = fy - (float)y0;

        float4 c00 = TexZeroFetchPackedTexel(x0, y0);
        float4 c10 = TexZeroFetchPackedTexel(x0 + 1, y0);
        float4 c01 = TexZeroFetchPackedTexel(x0, y0 + 1);
        float4 c11 = TexZeroFetchPackedTexel(x0 + 1, y0 + 1);
        col = lerp(lerp(c00, c10, tx), lerp(c01, c11, tx), ty);
    }

    col = saturate(col);
    #if !defined(UNITY_COLORSPACE_GAMMA)
        col.rgb = lilSRGBToLinear(col.rgb);
    #endif
    return col;
}

// Keep _MainTex live in DX11 reflection (lilToon secondary slots reuse sampler_MainTex) without sampling at runtime.
#define OVERRIDE_MAIN \
    if (_TZ_PaletteFilter > 10.0) { LIL_GET_MAIN_TEX } \
    else { fd.col = TexZeroEvaluatePackedPalette(fd.uvMain); } \
    LIL_APPLY_MAIN_TONECORRECTION \
    fd.col *= _Color;

#define OVERRIDE_OUTLINE_COLOR \
    if (_TZ_UseForOutline > 0.5) { fd.col = TexZeroEvaluatePackedPalette(fd.uvMain); } \
    else { LIL_GET_OUTLINE_TEX } \
    LIL_APPLY_OUTLINE_TONECORRECTION \
    LIL_APPLY_OUTLINE_COLOR

#endif
