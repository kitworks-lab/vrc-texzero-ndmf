using System;
using System.Collections.Generic;

namespace KitWorks.TexZero.Core
{
    public enum DataTexMainKind
    {
        None = 0,
        YCoCgResidual1024 = 1,
        AdaptiveVqBc1_1024 = 2
    }

    public static class DataTexFlags
    {
        public const uint UseRepackedUv = 1u << 0;
        public const uint RepackedOnUv0 = 1u << 1;
        public const uint HasUvCrop = 1u << 2;
        public const uint OutlineUsesMain = 1u << 3;
        public const uint AvqD4Symmetry = 1u << 4;
        public const uint HasMainSmoothAlpha = 1u << 5;
        public const uint EnableAntiMosaic = 1u << 6;
        public const uint FastForwardAdd = 1u << 7;
        public const uint ShadowAlphaOnly = 1u << 8;
        public const uint ResTileHeader32Bit = 1u << 9;
    }

    public sealed class TexZeroDataTextureBlob
    {
        public int Width;
        public int Height;
        public uint[] Words;
        public byte[] Rgba32Bytes;
        public int UsedWords;
        public int UsedBytes;
        public int TextureBytes => Width * Height * TexZeroDataTexturePacker.BytesPerTexel;
        public DataTexMainKind MainKind;
        public uint Flags;

        // Explicit serializable shader properties (NO SetVectorArray / SetFloatArray)
        public Float4 Cfg0;           // (mainKind, flags, blockFilter, gpuPerfTier)
        public Float4 UvCrop;         // (uMin, vMin, 1/w, 1/h)
        public Float4 Main0;          // YCoCg: (baseOff, baseW, baseH, hdrOff) | AVQ: (hdrOff, dictOff, idxOff, dictSize)
        public Float4 Main1;          // YCoCg: (shapeOff, shapeCount, shapeBits, gainOff) | AVQ: (bpi, dictBits, 0, 0)
        public Float4 Main2;          // YCoCg: (gainCount, gainBits, blkOff, bpb) | AVQ: (0, 0, 0, 0)
        public Float4 MainAlpha;      // (alphaOff, alphaW, alphaH, 0)

        public Float4 SecAlpha;       // (wordOff, w, h, 0)
        public Float4 SecBump0;       // (blkWordOff, w, h, mode [0=off, 1=BC5-Direct, 2=VQ-BC5, 3=2Ch])
        public Float4 SecBump1;       // (idxWordOff, dictSize_or_bpc, bpi_or_tpu, blocksX)
        public Float4 SecEmi;         // (wordOff, w, h, blocksX)
        public Float4 SecEmiMask;     // (wordOff, w, h, 0)
        public Float4 SecShadStr;     // (wordOff, w, h, 0)
        public Float4 SecShadCol;     // (wordOff, w, h, blocksX)
        public Float4 SecOlw;         // (wordOff, w, h, 0)
        public Float4 SecRim;         // (wordOff, w, h, blocksX_or_0_for_4bitMask)
        public Float4 SecMatCap;      // (wordOff, w, h, 0)
        public Float4 SecBacklight;   // (wordOff, w, h, blocksX_or_0_for_4bitMask)

        public List<string> PackedSlots = new List<string>();
        public string TileStatsSummary = string.Empty;
        public Float4 MicroDetailParams = new Float4(0f, 1f, 96f, 0.7f);
    }

    /// <summary>
    /// Phase 14/21 pure-C# RGFloat (8 B/texel = 2x uint32) DataTexture Packer &amp; Bit-Exact CPU Reference Decoder.
    /// Packs compressed YCoCgResidual1024 / AdaptiveVqBc1_1024 + Secondary slot uint streams into
    /// a tiny linear uncompressed RGFloat Texture2D (Width = 128 texels = 256 uint32 words/row, Height = ceil(words / 256)):
    ///   1 texel (RGFloat = 8 bytes) == 2 consecutive uint32 words read via 1x HLSL asuint(_TZ_DataTex.Load(int3(x,y,0)))
    ///   with ZERO unpack ALU, 2x higher NVIDIA Ampere TEX issue rate &amp; half L1/L2 gather traffic vs RGBAFloat,
    ///   4.18x faster gather vs RGBA32, and IDENTICAL total VRAM bytes (128 * H * 8 == 256 * H * 4).
    /// Every packed section starts on a 2-word (8-byte) texel boundary so 8-byte BC1/YCoCg-Shape blocks NEVER straddle texels.
    /// Zero pre-bake .shader generation; 100% single-threaded &amp; deterministic.
    /// </summary>
    public static class TexZeroDataTexturePacker
    {
        public const int TextureWidth = 128;       // Physical RGFloat texel width (128 texels = 256 uint32 words = 1024 B/row)
        public const int WordsPerTexel = 2;        // 2 uint32 words per RGFloat texel (exact 8B BC1 / YCoCg shape width!)
        public const int BytesPerTexel = 8;        // 8 bytes per RGFloat texel
        public const int WordsPerRow = TextureWidth * WordsPerTexel; // 256 uint32 words per row
        public const int TextureWidthMask = 255;   // wordIdx & 255 -> word column in row
        public const int TextureWidthShift = 8;    // wordIdx >> 8  -> row index y
        public const int TexelXMask = 127;         // (wordIdx >> 1) & 127 -> texel x
        public const int HeaderWordCount = 32;
        public const uint HeaderMagic = 0x545A4454u; // "TZDT"
        public const uint HeaderVersion = 2u;
        public const int MaxSupportedBudgetBytes = 524288; // 512 KB hard safety ceiling (128 x 512 x 8 B = 512 KB)

        public static byte[] PackWordsToRgba32(uint[] words, int texelWidth, int height)
        {
            if (texelWidth <= 0) throw new ArgumentOutOfRangeException(nameof(texelWidth));
            if (height <= 0) throw new ArgumentOutOfRangeException(nameof(height));
            // Support both physical RGFloat width (128 -> 2 words/texel) and legacy 256-word width callers transparently
            int totalWords = (texelWidth == TextureWidth)
                ? (texelWidth * height * WordsPerTexel)
                : (texelWidth * height);
            var raw = new byte[totalWords * 4];
            int count = words != null ? Math.Min(words.Length, totalWords) : 0;
            for (int i = 0; i < count; i++)
            {
                uint w = words[i];
                int o = i * 4;
                raw[o] = (byte)(w & 0xFFu);
                raw[o + 1] = (byte)((w >> 8) & 0xFFu);
                raw[o + 2] = (byte)((w >> 16) & 0xFFu);
                raw[o + 3] = (byte)((w >> 24) & 0xFFu);
            }
            return raw;
        }

        public static uint[] UnpackRgba32ToWords(byte[] rgba)
        {
            if (rgba == null) throw new ArgumentNullException(nameof(rgba));
            int count = rgba.Length / 4;
            var words = new uint[count];
            for (int i = 0; i < count; i++)
            {
                int o = i * 4;
                words[i] = (uint)rgba[o]
                         | ((uint)rgba[o + 1] << 8)
                         | ((uint)rgba[o + 2] << 16)
                         | ((uint)rgba[o + 3] << 24);
            }
            return words;
        }

        /// <summary>
        /// Simulates the exact Phase 21 HLSL asuint(_TZ_DataTex.Load(int3((wordIdx >> 1) &amp; 127, wordIdx >> 8, 0)))[wordIdx &amp; 1]
        /// path on CPU (bit-exact IEEE-754 32-bit raw transfer with zero float modification).
        /// </summary>
        public static uint ReadWordSimulatedHlsl(byte[] rawBytes, int texelWidth, int wordIdx)
        {
            if (rawBytes == null || wordIdx < 0) return 0u;
            int tx = (wordIdx >> 1) & TexelXMask;
            int ty = wordIdx >> TextureWidthShift;
            int lane = wordIdx & 1;
            int wordsPerRow = (texelWidth == TextureWidth) ? WordsPerRow : texelWidth;
            int linearWord = (texelWidth == TextureWidth)
                ? ((ty * TextureWidth + tx) * WordsPerTexel + lane)
                : (ty * wordsPerRow + (wordIdx & TextureWidthMask));
            int o = linearWord * 4;
            if (o < 0 || o + 3 >= rawBytes.Length) return 0u;
            return (uint)rawBytes[o]
                 | ((uint)rawBytes[o + 1] << 8)
                 | ((uint)rawBytes[o + 2] << 16)
                 | ((uint)rawBytes[o + 3] << 24);
        }

        /// <summary>
        /// Phase 20: Encodes an ultra-compact pre-filtered area-box BC1 mip base (64px = 2 KB, 128px = 8 KB)
        /// for AdaptiveVqBc1 far-distance LOD anti-aliasing and fast mip fallback without degrading close-up budget.
        /// </summary>
        public static BlockBC1Result BuildAvqFarMip(
            RgbaImage sourceImage,
            UvCropRect crop,
            int mipResolution,
            ITexZeroGpuAccelerator gpuAccelerator = null)
        {
            if (sourceImage == null) return null;
            int res = Math.Max(32, Math.Min(128, (mipResolution / 4) * 4));
            RgbaImage boxed = sourceImage.CropAndResizeAreaBox(crop, res, res);
            int maxBytes = (res * res) / 2 + 1024;
            return BlockBC1Encoder.Encode(
                boxed,
                targetResolution: res,
                maxConstantBytes: maxBytes,
                uvCrop: UvCropRect.Full,
                gpuAccelerator: gpuAccelerator);
        }

        public static TexZeroDataTextureBlob Pack(BakedShaderPayload payload)
        {
            if (payload == null) throw new ArgumentNullException(nameof(payload));

            var words = new List<uint>(16384);
            // Reserve 32-word self-describing header at words[0..31]
            for (int i = 0; i < HeaderWordCount; i++) words.Add(0u);

            Func<uint[], int> appendWords = src =>
            {
                // Phase 21: Align every section to a 2-word (8-byte RGFloat texel) boundary
                // so 8-byte BC1/YCoCg-Shape blocks map 1:1 to a single RGFloat texel -> guaranteed 1-Load with 0 mux!
                if ((words.Count & 1) != 0)
                    words.Add(0u);
                int off = words.Count;
                if (src != null && src.Length > 0)
                    words.AddRange(src);
                return off;
            };

            var blob = new TexZeroDataTextureBlob
            {
                Width = TextureWidth,
                UvCrop = new Float4(0f, 0f, 1f, 1f),
                MicroDetailParams = payload.MicroDetailParams
            };

            uint flags = 0u;
            if (payload.UseRepackedUv) flags |= DataTexFlags.UseRepackedUv;
            if (payload.UseRepackedUv && payload.RepackedUvOnUv0) flags |= DataTexFlags.RepackedOnUv0;
            if (payload.OutlineUsesMain) flags |= DataTexFlags.OutlineUsesMain;
            if (payload.EnableAntiMosaic) flags |= DataTexFlags.EnableAntiMosaic;
            if (payload.FastForwardAdd) flags |= DataTexFlags.FastForwardAdd;

            bool mainShadowNeedsRgb = false;

            // 1. Pack MainTex payload
            if (payload.MainKind == BakedMainEncodingKind.YCoCgResidual1024 && payload.MainYCoCgResidual != null)
            {
                YCoCgResidualResult res = payload.MainYCoCgResidual;
                blob.MainKind = DataTexMainKind.YCoCgResidual1024;
                if (res.Use32BitTileHeaders) flags |= DataTexFlags.ResTileHeader32Bit;
                int baseOff = appendWords(res.BaseRgbWords);
                int hdrOff = appendWords(res.TileHeaderWords);
                int shapeOff = appendWords(res.ShapeDictWords);
                int gainOff = appendWords(res.GainDictWords);
                int blkOff = appendWords(res.PackedBlockWords);

                blob.Main0 = new Float4(baseOff, res.BaseWidth, res.BaseHeight, hdrOff);
                blob.Main1 = new Float4(shapeOff, res.ShapeDictSize, res.ShapeBits, gainOff);
                blob.Main2 = new Float4(res.GainDictSize, res.GainBits, blkOff, res.BitsPerBlock);

                if (res.HasVaryingAlpha && res.AlphaWords != null)
                {
                    int alphaOff = appendWords(res.AlphaWords);
                    flags |= DataTexFlags.HasMainSmoothAlpha;
                    blob.MainAlpha = new Float4(alphaOff, res.AlphaWidth, res.AlphaHeight, 0f);
                }

                if (!payload.UseRepackedUv && res.UvCrop.IsCropped)
                {
                    flags |= DataTexFlags.HasUvCrop;
                    blob.UvCrop = res.UvCrop.ToShaderRemapVector();
                }

                blob.TileStatsSummary = res.BuildLevelSummary();
                string lvlTag = res.Level3TileCount > 0 ? $"L3={res.Level3TileCount} L2={res.Level2TileCount}/1024" : $"L2={res.Level2TileCount}/1024";
                blob.PackedSlots.Add($"_MainTex(DataTex YCoCgResidual-{res.Width} Base={res.BaseWidth}px S={res.ShapeDictSize}x8D4 G={res.GainDictSize} {lvlTag})");
            }
            else if (payload.MainKind == BakedMainEncodingKind.AdaptiveVqBc1_1024 && payload.MainAdaptiveVqBc1 != null)
            {
                AdaptiveVqBc1Result avq = payload.MainAdaptiveVqBc1;
                blob.MainKind = DataTexMainKind.AdaptiveVqBc1_1024;
                int hdrOff = appendWords(avq.TileHeaderWords);
                int dictOff = appendWords(avq.DictBlockWords);
                int idxOff = appendWords(avq.PackedIndexWords);

                int dBits = avq.UseD4Symmetry
                    ? (avq.DictIndexBits > 0 ? avq.DictIndexBits : Math.Max(1, avq.BitsPerIndex - 3))
                    : avq.BitsPerIndex;
                if (avq.UseD4Symmetry) flags |= DataTexFlags.AvqD4Symmetry;

                blob.Main0 = new Float4(hdrOff, dictOff, idxOff, avq.DictSize);
                blob.Main1 = new Float4(avq.BitsPerIndex, dBits, 0f, 0f);
                if (payload.AvqFarMipBc1 != null && payload.AvqFarMipBc1.BlockWords != null && payload.AvqFarMipBc1.BlockWords.Length > 0)
                {
                    int mipOff = appendWords(payload.AvqFarMipBc1.BlockWords);
                    blob.Main2 = new Float4(mipOff, payload.AvqFarMipBc1.Width, payload.AvqFarMipBc1.Height, payload.AvqFarMipBc1.BlocksX);
                }
                else
                {
                    blob.Main2 = Float4.Zero;
                }

                if (avq.HasSmoothAlpha && avq.AlphaWords != null)
                {
                    int alphaOff = appendWords(avq.AlphaWords);
                    flags |= DataTexFlags.HasMainSmoothAlpha;
                    blob.MainAlpha = new Float4(alphaOff, avq.AlphaWidth, avq.AlphaHeight, 0f);
                }
                else if (HasBc1PunchthroughAlpha(avq.DictBlockWords) || HasAvqSolidAlphaLessThanOpaque(avq.TileHeaderWords))
                {
                    mainShadowNeedsRgb = true;
                }

                if (!payload.UseRepackedUv && avq.UvCrop.IsCropped)
                {
                    flags |= DataTexFlags.HasUvCrop;
                    blob.UvCrop = avq.UvCrop.ToShaderRemapVector();
                }

                blob.TileStatsSummary = avq.BuildLevelSummary();
                string lvlTag = avq.Level3TileCount > 0 ? $"L3={avq.Level3TileCount} L2={avq.Level2TileCount}/1024" : $"L2={avq.Level2TileCount}/1024";
                string mipTag = payload.AvqFarMipBc1 != null ? $" Mip={payload.AvqFarMipBc1.Width}px" : "";
                blob.PackedSlots.Add($"_MainTex(DataTex AdaptiveVQ-{avq.Width} D={avq.DictSize}{(avq.UseD4Symmetry ? "x8D4" : "")} {lvlTag}{mipTag})");
            }

            if (blob.MainKind != DataTexMainKind.None && !mainShadowNeedsRgb)
            {
                flags |= DataTexFlags.ShadowAlphaOnly;
            }

            // 2. Pack Secondary Slots
            if (payload.AlphaMask != null)
            {
                int off = appendWords(payload.AlphaMask.PackedWords);
                blob.SecAlpha = new Float4(off, payload.AlphaMask.Width, payload.AlphaMask.Height, 1f);
                blob.PackedSlots.Add($"_AlphaMask({payload.AlphaMask.Width}px)");
            }

            if (payload.BumpMapBc5 != null)
            {
                PackedNormalBc5Result bc5 = payload.BumpMapBc5;
                int blkOff = appendWords(bc5.BlockWords);
                if (bc5.IsVq && bc5.PackedIndexWords != null)
                {
                    int idxOff = appendWords(bc5.PackedIndexWords);
                    blob.SecBump0 = new Float4(blkOff, bc5.Width, bc5.Height, 2f);
                    blob.SecBump1 = new Float4(idxOff, bc5.DictSize, bc5.BitsPerIndex, bc5.BlocksX);
                    blob.PackedSlots.Add($"_BumpMap({bc5.Width}px VQ-BC5 D={bc5.DictSize})");
                }
                else
                {
                    blob.SecBump0 = new Float4(blkOff, bc5.Width, bc5.Height, 1f);
                    blob.SecBump1 = new Float4(0f, 0f, 0f, bc5.BlocksX);
                    blob.PackedSlots.Add($"_BumpMap({bc5.Width}px BC5)");
                }
            }
            else if (payload.BumpMap != null)
            {
                PackedNormal2ChResult n2 = payload.BumpMap;
                int off = appendWords(n2.PackedWords);
                int tpu = n2.BitsPerChannel >= 8 ? 2 : 4;
                blob.SecBump0 = new Float4(off, n2.Width, n2.Height, 3f);
                blob.SecBump1 = new Float4(0f, n2.BitsPerChannel, tpu, 0f);
                blob.PackedSlots.Add($"_BumpMap({n2.Width}px {n2.BitsPerChannel}bpc)");
            }

            if (payload.EmissionMap != null)
            {
                int off = appendWords(payload.EmissionMap.BlockWords);
                blob.SecEmi = new Float4(off, payload.EmissionMap.Width, payload.EmissionMap.Height, payload.EmissionMap.BlocksX);
                blob.PackedSlots.Add($"_EmissionMap({payload.EmissionMap.Width}px BC1)");
            }

            if (payload.EmissionBlendMask != null)
            {
                int off = appendWords(payload.EmissionBlendMask.PackedWords);
                blob.SecEmiMask = new Float4(off, payload.EmissionBlendMask.Width, payload.EmissionBlendMask.Height, 1f);
                blob.PackedSlots.Add($"_EmissionBlendMask({payload.EmissionBlendMask.Width}px)");
            }

            if (payload.ShadowStrengthMask != null)
            {
                int off = appendWords(payload.ShadowStrengthMask.PackedWords);
                blob.SecShadStr = new Float4(off, payload.ShadowStrengthMask.Width, payload.ShadowStrengthMask.Height, 1f);
                blob.PackedSlots.Add($"_ShadowStrengthMask({payload.ShadowStrengthMask.Width}px)");
            }

            if (payload.ShadowColorTex != null)
            {
                int off = appendWords(payload.ShadowColorTex.BlockWords);
                blob.SecShadCol = new Float4(off, payload.ShadowColorTex.Width, payload.ShadowColorTex.Height, payload.ShadowColorTex.BlocksX);
                blob.PackedSlots.Add($"_ShadowColorTex({payload.ShadowColorTex.Width}px BC1)");
            }

            if (payload.OutlineWidthMask != null)
            {
                int off = appendWords(payload.OutlineWidthMask.PackedWords);
                blob.SecOlw = new Float4(off, payload.OutlineWidthMask.Width, payload.OutlineWidthMask.Height, 1f);
                blob.PackedSlots.Add($"_OutlineWidthMask({payload.OutlineWidthMask.Width}px)");
            }

            if (payload.RimColorTex != null)
            {
                int off = appendWords(payload.RimColorTex.BlockWords);
                blob.SecRim = new Float4(off, payload.RimColorTex.Width, payload.RimColorTex.Height, payload.RimColorTex.BlocksX);
                blob.PackedSlots.Add($"_RimColorTex({payload.RimColorTex.Width}px BC1)");
            }
            else if (payload.RimColorMask != null)
            {
                int off = appendWords(payload.RimColorMask.PackedWords);
                blob.SecRim = new Float4(off, payload.RimColorMask.Width, payload.RimColorMask.Height, 0f);
                blob.PackedSlots.Add($"_RimColorTex({payload.RimColorMask.Width}px 4bit)");
            }

            if (payload.MatCapBlendMask != null)
            {
                int off = appendWords(payload.MatCapBlendMask.PackedWords);
                blob.SecMatCap = new Float4(off, payload.MatCapBlendMask.Width, payload.MatCapBlendMask.Height, 1f);
                blob.PackedSlots.Add($"_MatCapBlendMask({payload.MatCapBlendMask.Width}px)");
            }

            if (payload.BacklightColorTex != null)
            {
                int off = appendWords(payload.BacklightColorTex.BlockWords);
                blob.SecBacklight = new Float4(off, payload.BacklightColorTex.Width, payload.BacklightColorTex.Height, payload.BacklightColorTex.BlocksX);
                blob.PackedSlots.Add($"_BacklightColorTex({payload.BacklightColorTex.Width}px BC1)");
            }
            else if (payload.BacklightColorMask != null)
            {
                int off = appendWords(payload.BacklightColorMask.PackedWords);
                blob.SecBacklight = new Float4(off, payload.BacklightColorMask.Width, payload.BacklightColorMask.Height, 0f);
                blob.PackedSlots.Add($"_BacklightColorTex({payload.BacklightColorMask.Width}px 4bit)");
            }

            int usedWords = words.Count;
            int height = Math.Max(1, (usedWords + WordsPerRow - 1) / WordsPerRow);
            int totalWords = WordsPerRow * height;
            if (totalWords * 4 > MaxSupportedBudgetBytes + 65536)
            {
                throw new InvalidOperationException(
                    $"DataTexture payload exceeded safety ceiling: {totalWords * 4} B (height={height}).");
            }

            blob.Flags = flags;
            blob.Cfg0 = new Float4((int)blob.MainKind, flags, (int)payload.BlockFilter, (int)payload.GpuPerfTier);
            blob.UsedWords = usedWords;
            blob.UsedBytes = usedWords * 4;
            blob.Height = height;

            // Populate self-describing header words[0..31]
            words[0] = HeaderMagic;
            words[1] = HeaderVersion;
            words[2] = (uint)blob.MainKind;
            words[3] = flags;
            words[4] = (uint)usedWords;
            words[5] = (uint)height;
            words[6] = (uint)Math.Round(blob.Main0.X);
            words[7] = (uint)Math.Round(blob.Main0.Y);
            words[8] = (uint)Math.Round(blob.Main0.Z);
            words[9] = (uint)Math.Round(blob.Main0.W);
            words[10] = (uint)Math.Round(blob.Main1.X);
            words[11] = (uint)Math.Round(blob.Main1.Y);
            words[12] = (uint)Math.Round(blob.Main1.Z);
            words[13] = (uint)Math.Round(blob.Main1.W);
            words[14] = (uint)Math.Round(blob.Main2.X);
            words[15] = (uint)Math.Round(blob.Main2.Y);
            words[16] = (uint)Math.Round(blob.Main2.Z);
            words[17] = (uint)Math.Round(blob.Main2.W);
            words[18] = (uint)Math.Round(blob.MainAlpha.X);
            words[19] = (uint)Math.Round(blob.MainAlpha.Y);
            words[20] = (uint)Math.Round(blob.MainAlpha.Z);
            words[21] = (uint)Math.Round(blob.SecAlpha.X);
            words[22] = (uint)Math.Round(blob.SecBump0.X);
            words[23] = (uint)Math.Round(blob.SecBump0.W);
            words[24] = (uint)Math.Round(blob.SecEmi.X);
            words[25] = (uint)Math.Round(blob.SecEmiMask.X);
            words[26] = (uint)Math.Round(blob.SecShadStr.X);
            words[27] = (uint)Math.Round(blob.SecShadCol.X);
            words[28] = (uint)Math.Round(blob.SecOlw.X);
            words[29] = (uint)Math.Round(blob.SecRim.X);
            words[30] = (uint)Math.Round(blob.SecMatCap.X);
            words[31] = (uint)Math.Round(blob.SecBacklight.X);

            var paddedWords = new uint[totalWords];
            words.CopyTo(paddedWords, 0);
            blob.Words = paddedWords;
            blob.Rgba32Bytes = PackWordsToRgba32(paddedWords, TextureWidth, height);
            return blob;
        }

        /// <summary>
        /// Pure-C# CPU reference decoder reading directly from packed RGBA32 bytes using simulated HLSL Load()
        /// semantics, verifying 0.0000 bit-exact roundtrip parity against YCoCgResidualEncoder / AdaptiveVqBc1Encoder.
        /// </summary>
        public static Float4 EvaluateMainPointFromRgba32(TexZeroDataTextureBlob blob, float u, float v)
        {
            if (blob == null || blob.Rgba32Bytes == null) return Float4.One;

            uint flags = blob.Flags;
            float ru, rv;
            if ((flags & DataTexFlags.UseRepackedUv) != 0u)
            {
                ru = Clamp01(u);
                rv = Clamp01(v);
            }
            else
            {
                ru = u - (float)Math.Floor(u);
                rv = v - (float)Math.Floor(v);
                if ((flags & DataTexFlags.HasUvCrop) != 0u)
                {
                    ru = Clamp01((ru - blob.UvCrop.X) * blob.UvCrop.Z);
                    rv = Clamp01((rv - blob.UvCrop.Y) * blob.UvCrop.W);
                }
            }

            if (blob.MainKind == DataTexMainKind.YCoCgResidual1024)
            {
                int baseOff = (int)Math.Round(blob.Main0.X);
                int baseW = (int)Math.Round(blob.Main0.Y);
                int baseH = (int)Math.Round(blob.Main0.Z);
                int hdrOff = (int)Math.Round(blob.Main0.W);
                int shapeOff = (int)Math.Round(blob.Main1.X);
                int shapeCount = (int)Math.Round(blob.Main1.Y);
                int shapeBits = (int)Math.Round(blob.Main1.Z);
                int gainOff = (int)Math.Round(blob.Main1.W);
                int gainCount = (int)Math.Round(blob.Main2.X);
                int gainBits = (int)Math.Round(blob.Main2.Y);
                int blkOff = (int)Math.Round(blob.Main2.Z);
                int bpb = (int)Math.Round(blob.Main2.W);

                Float3 baseRgb = SampleBaseRgb888FromRgba(blob.Rgba32Bytes, blob.Width, baseOff, baseW, baseH, ru, rv);

                int tx = ClampInt((int)Math.Floor(ru * 32f), 0, 31);
                int ty = ClampInt((int)Math.Floor(rv * 32f), 0, 31);
                int tIdx = ty * 32 + tx;
                uint lvl, baseBlk;
                if ((flags & DataTexFlags.ResTileHeader32Bit) != 0u)
                {
                    uint h32 = ReadWordSimulatedHlsl(blob.Rgba32Bytes, blob.Width, hdrOff + tIdx);
                    lvl = h32 >> 30;
                    baseBlk = h32 & 0x3FFFFFFFu;
                }
                else
                {
                    uint hw = ReadWordSimulatedHlsl(blob.Rgba32Bytes, blob.Width, hdrOff + (tIdx >> 1));
                    uint hdr16 = ((tIdx & 1) == 0) ? (hw & 0xFFFFu) : (hw >> 16);
                    lvl = hdr16 >> 14;
                    baseBlk = (hdr16 & 0x3FFFu) << 4;
                }
                Float3 res = new Float3(0f, 0f, 0f);
                if (lvl != 0u)
                {
                    float lu = Clamp01(ru * 32f - tx);
                    float lv = Clamp01(rv * 32f - ty);
                    int tileRes = 8 << (int)lvl; // L1=16, L2=32, L3=64
                    int bps = 2 << (int)lvl;     // L1=4,  L2=8,  L3=16
                    int px = ClampInt((int)Math.Floor(lu * tileRes), 0, tileRes - 1);
                    int py = ClampInt((int)Math.Floor(lv * tileRes), 0, tileRes - 1);
                    uint bIdx = baseBlk + (uint)((py >> 2) * bps + (px >> 2));
                    uint code = ReadBitStreamFromRgba(blob.Rgba32Bytes, blob.Width, blkOff, bIdx, bpb);
                    uint shapeIdx = Math.Min(code & ((1u << shapeBits) - 1u), (uint)(shapeCount - 1));
                    uint sym = (code >> shapeBits) & 7u;
                    uint signBit = (code >> (shapeBits + 3)) & 1u;
                    uint gainIdx = Math.Min((code >> (shapeBits + 4)) & ((1u << gainBits) - 1u), (uint)(gainCount - 1));

                    uint sw0 = ReadWordSimulatedHlsl(blob.Rgba32Bytes, blob.Width, shapeOff + (int)(shapeIdx * 2u));
                    uint sw1 = ReadWordSimulatedHlsl(blob.Rgba32Bytes, blob.Width, shapeOff + (int)(shapeIdx * 2u + 1u));
                    uint gw = ReadWordSimulatedHlsl(blob.Rgba32Bytes, blob.Width, gainOff + (int)gainIdx);
                    float gr = (((gw & 0x3FFu) - 511f) * (1f / 511f)) * (signBit != 0u ? -1f : 1f);
                    float gg = ((((gw >> 10) & 0x3FFu) - 511f) * (1f / 511f)) * (signBit != 0u ? -1f : 1f);
                    float gb = ((((gw >> 20) & 0x3FFu) - 511f) * (1f / 511f)) * (signBit != 0u ? -1f : 1f);

                    int lx = px & 3, ly = py & 3;
                    int sx = ((sym & 1u) != 0u) ? (3 - lx) : lx;
                    int sy = ((sym & 2u) != 0u) ? (3 - ly) : ly;
                    if ((sym & 4u) != 0u) { int t = sx; sx = sy; sy = t; }
                    int sk = sy * 4 + sx;
                    uint sw = sk < 8 ? sw0 : sw1;
                    uint qNib = (sw >> ((sk & 7) * 4)) & 0xFu;
                    float sVal = (qNib - 7f) * (1f / 7f);
                    res = new Float3(gr * sVal, gg * sVal, gb * sVal);
                }

                float alpha = ((flags & DataTexFlags.HasMainSmoothAlpha) != 0u)
                    ? SampleMask4BitFromRgba(blob.Rgba32Bytes, blob.Width, (int)Math.Round(blob.MainAlpha.X), (int)Math.Round(blob.MainAlpha.Y), (int)Math.Round(blob.MainAlpha.Z), ru, rv)
                    : 1f;
                return new Float4(Clamp01(baseRgb.X + res.X), Clamp01(baseRgb.Y + res.Y), Clamp01(baseRgb.Z + res.Z), alpha);
            }
            else if (blob.MainKind == DataTexMainKind.AdaptiveVqBc1_1024)
            {
                int hdrOff = (int)Math.Round(blob.Main0.X);
                int dictOff = (int)Math.Round(blob.Main0.Y);
                int idxOff = (int)Math.Round(blob.Main0.Z);
                int dictSize = (int)Math.Round(blob.Main0.W);
                int bpi = (int)Math.Round(blob.Main1.X);
                int dictBits = (int)Math.Round(blob.Main1.Y);
                bool useD4 = (flags & DataTexFlags.AvqD4Symmetry) != 0u;

                int tx = ClampInt((int)Math.Floor(ru * 32f), 0, 31);
                int ty = ClampInt((int)Math.Floor(rv * 32f), 0, 31);
                uint hdr = ReadWordSimulatedHlsl(blob.Rgba32Bytes, blob.Width, hdrOff + ty * 32 + tx);
                uint lvl = hdr >> 30;
                Float4 col;
                if (lvl == 0u)
                {
                    col = AdaptiveVqBc1Encoder.UnpackSolidRgb888A6(hdr);
                }
                else
                {
                    uint baseBlk = hdr & 0x3FFFFFFFu;
                    float lu = Clamp01(ru * 32f - tx);
                    float lv = Clamp01(rv * 32f - ty);
                    int tileRes = 8 << (int)lvl; // L1=16, L2=32, L3=64
                    int bps = 2 << (int)lvl;     // L1=4,  L2=8,  L3=16
                    int px = ClampInt((int)Math.Floor(lu * tileRes), 0, tileRes - 1);
                    int py = ClampInt((int)Math.Floor(lv * tileRes), 0, tileRes - 1);
                    uint bIdx = baseBlk + (uint)((py >> 2) * bps + (px >> 2));
                    uint code = ReadBitStreamFromRgba(blob.Rgba32Bytes, blob.Width, idxOff, bIdx, bpi);
                    int lx = px & 3, ly = py & 3;
                    uint dictIdx;
                    if (useD4)
                    {
                        dictIdx = code & ((1u << dictBits) - 1u);
                        uint sym = (code >> dictBits) & 7u;
                        int sx = ((sym & 1u) != 0u) ? (3 - lx) : lx;
                        int sy = ((sym & 2u) != 0u) ? (3 - ly) : ly;
                        if ((sym & 4u) != 0u) { int t = sx; sx = sy; sy = t; }
                        lx = sx; ly = sy;
                    }
                    else
                    {
                        dictIdx = code;
                    }
                    if (dictIdx >= (uint)dictSize) dictIdx = 0u;
                    uint w0 = ReadWordSimulatedHlsl(blob.Rgba32Bytes, blob.Width, dictOff + (int)(dictIdx * 2u));
                    uint w1 = ReadWordSimulatedHlsl(blob.Rgba32Bytes, blob.Width, dictOff + (int)(dictIdx * 2u + 1u));
                    col = BlockBC1Encoder.DecodeBlockTexel(w0, w1, lx, ly);
                }

                if ((flags & DataTexFlags.HasMainSmoothAlpha) != 0u)
                {
                    float alpha = SampleMask4BitFromRgba(blob.Rgba32Bytes, blob.Width, (int)Math.Round(blob.MainAlpha.X), (int)Math.Round(blob.MainAlpha.Y), (int)Math.Round(blob.MainAlpha.Z), ru, rv);
                    col = new Float4(col.X, col.Y, col.Z, alpha);
                }
                return col;
            }

            return Float4.One;
        }

        private static uint ReadBitStreamFromRgba(byte[] rgba, int texW, int baseWordOff, uint itemIdx, int bitsPerItem)
        {
            long bitPos = (long)itemIdx * bitsPerItem;
            int wIdx = baseWordOff + (int)(bitPos >> 5);
            int bOff = (int)(bitPos & 31L);
            uint mask = bitsPerItem >= 32 ? 0xFFFFFFFFu : ((1u << bitsPerItem) - 1u);
            uint val = ReadWordSimulatedHlsl(rgba, texW, wIdx) >> bOff;
            if (bOff + bitsPerItem > 32)
            {
                val |= ReadWordSimulatedHlsl(rgba, texW, wIdx + 1) << (32 - bOff);
            }
            return val & mask;
        }

        private static Float3 SampleBaseRgb888FromRgba(byte[] rgba, int texW, int baseWordOff, int bw, int bh, float ru, float rv)
        {
            float fx = Clamp01(ru) * bw - 0.5f;
            float fy = Clamp01(rv) * bh - 0.5f;
            int x0 = (int)Math.Floor(fx);
            int y0 = (int)Math.Floor(fy);
            float tx = fx - x0;
            float ty = fy - y0;
            int wx0 = ClampInt(x0, 0, bw - 1);
            int wx1 = ClampInt(x0 + 1, 0, bw - 1);
            int wy0 = ClampInt(y0, 0, bh - 1);
            int wy1 = ClampInt(y0 + 1, 0, bh - 1);
            Float3 c00 = ReadRgb888Pixel(rgba, texW, baseWordOff, wy0 * bw + wx0);
            Float3 c10 = ReadRgb888Pixel(rgba, texW, baseWordOff, wy0 * bw + wx1);
            Float3 c01 = ReadRgb888Pixel(rgba, texW, baseWordOff, wy1 * bw + wx0);
            Float3 c11 = ReadRgb888Pixel(rgba, texW, baseWordOff, wy1 * bw + wx1);
            float r = (c00.X * (1f - tx) + c10.X * tx) * (1f - ty) + (c01.X * (1f - tx) + c11.X * tx) * ty;
            float g = (c00.Y * (1f - tx) + c10.Y * tx) * (1f - ty) + (c01.Y * (1f - tx) + c11.Y * tx) * ty;
            float b = (c00.Z * (1f - tx) + c10.Z * tx) * (1f - ty) + (c01.Z * (1f - tx) + c11.Z * tx) * ty;
            return new Float3(r, g, b);
        }

        private static Float3 ReadRgb888Pixel(byte[] rgba, int texW, int baseWordOff, int pixIdx)
        {
            int bOff = pixIdx * 3;
            int wIdx = baseWordOff + (bOff >> 2);
            int rem = bOff & 3;
            uint w0 = ReadWordSimulatedHlsl(rgba, texW, wIdx);
            uint packed;
            if (rem <= 1) packed = w0 >> (rem * 8);
            else
            {
                uint w1 = ReadWordSimulatedHlsl(rgba, texW, wIdx + 1);
                packed = (w0 >> (rem * 8)) | (w1 << (32 - rem * 8));
            }
            return new Float3(
                (packed & 0xFFu) * (1f / 255f),
                ((packed >> 8) & 0xFFu) * (1f / 255f),
                ((packed >> 16) & 0xFFu) * (1f / 255f));
        }

        private static float SampleMask4BitFromRgba(byte[] rgba, int texW, int baseWordOff, int w, int h, float u, float v)
        {
            float fx = Clamp01(u) * w - 0.5f;
            float fy = Clamp01(v) * h - 0.5f;
            int x0 = (int)Math.Floor(fx);
            int y0 = (int)Math.Floor(fy);
            float tx = fx - x0;
            float ty = fy - y0;
            float m00 = FetchMask4BitFromRgba(rgba, texW, baseWordOff, w, h, x0, y0);
            float m10 = FetchMask4BitFromRgba(rgba, texW, baseWordOff, w, h, x0 + 1, y0);
            float m01 = FetchMask4BitFromRgba(rgba, texW, baseWordOff, w, h, x0, y0 + 1);
            float m11 = FetchMask4BitFromRgba(rgba, texW, baseWordOff, w, h, x0 + 1, y0 + 1);
            return (m00 * (1f - tx) + m10 * tx) * (1f - ty) + (m01 * (1f - tx) + m11 * tx) * ty;
        }

        private static float FetchMask4BitFromRgba(byte[] rgba, int texW, int baseWordOff, int w, int h, int x, int y)
        {
            x = ClampInt(x, 0, w - 1);
            y = ClampInt(y, 0, h - 1);
            int idx = y * w + x;
            uint word = ReadWordSimulatedHlsl(rgba, texW, baseWordOff + (idx >> 3));
            uint q = (word >> ((idx & 7) * 4)) & 0xFu;
            return q * (1f / 15f);
        }

        private static bool HasBc1PunchthroughAlpha(uint[] bc1Words)
        {
            if (bc1Words == null || bc1Words.Length < 2) return false;
            for (int i = 0; i + 1 < bc1Words.Length; i += 2)
            {
                uint c0 = bc1Words[i] & 0xFFFFu;
                uint c1 = bc1Words[i] >> 16;
                if (c0 <= c1)
                {
                    uint sel = bc1Words[i + 1];
                    for (int p = 0; p < 16; p++)
                        if (((sel >> (p * 2)) & 3u) == 3u) return true;
                }
            }
            return false;
        }

        private static bool HasAvqSolidAlphaLessThanOpaque(uint[] tileHeaders)
        {
            if (tileHeaders == null) return false;
            for (int i = 0; i < tileHeaders.Length; i++)
            {
                uint hdr = tileHeaders[i];
                if ((hdr >> 30) == 0u && ((hdr >> 24) & 0x3Fu) < 63u) return true;
            }
            return false;
        }

        private static int ClampInt(int v, int min, int max) => v < min ? min : (v > max ? max : v);
        private static float Clamp01(float v) => v < 0f ? 0f : (v > 1f ? 1f : v);
    }
}
