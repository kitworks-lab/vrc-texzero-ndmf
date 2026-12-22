using System;
using System.Collections.Generic;
using KitWorks.TexZero.Core;
using Xunit;
using Xunit.Abstractions;

namespace KitWorks.TexZero.Core.Tests
{
    public sealed class TexZeroCoreTests
    {
        private readonly ITestOutputHelper _output;

        public TexZeroCoreTests(ITestOutputHelper output)
        {
            _output = output;
        }

        [Fact]
        public void SolidColor_EncodesNearConstantTexture_WithHighPsnrAndWithinTolerance()
        {
            RgbaImage img = ProceduralTextureFactory.CreateSolidColor(128);
            SolidColorResult enc = SolidColorEncoder.Encode(img, maxAllowedError: 0.02f);
            RgbaImage dec = SolidColorEncoder.Decode(enc, 128, 128);
            QualityMetrics m = ImageMetrics.Compute(img, dec);

            Assert.True(enc.WithinTolerance);
            Assert.True(m.PsnrRgbDb > 50.0, $"Expected PSNR > 50 dB, got {m.PsnrRgbDb:F2}");
            Assert.True(m.Ssim > 0.995, $"Expected SSIM > 0.995, got {m.Ssim:F4}");
        }

        [Fact]
        public void SolidColor_RejectsNonSolidTexture()
        {
            RgbaImage img = ProceduralTextureFactory.CreateSmoothGradient(128);
            SolidColorResult enc = SolidColorEncoder.Encode(img, maxAllowedError: 0.03f);
            Assert.False(enc.WithinTolerance);
        }

        [Fact]
        public void AutoMode_ClassifiesRepresentativePatternsSensibly()
        {
            AutoModeDecision dSolid = ImageAnalyzer.DecideAutoMode(ProceduralTextureFactory.CreateSolidColor(128), 2048, 2048);
            AutoModeDecision dGrad = ImageAnalyzer.DecideAutoMode(ProceduralTextureFactory.CreateSmoothGradient(128), 2048, 2048);
            AutoModeDecision dLogo = ImageAnalyzer.DecideAutoMode(ProceduralTextureFactory.CreateSharpLogoAndStripes(128), 2048, 2048);

            // Multi-tone detailed plaid/fabric avatar texture (>28 quantized colors, structured detail -> VqBc1Shader)
            var detailedCloth = new RgbaImage(128, 128);
            for (int y = 0; y < 128; y++)
            {
                for (int x = 0; x < 128; x++)
                {
                    float u = x / 127f, v = y / 127f;
                    float plaid = ((x % 12) < 2 || (y % 12) < 2) ? 0.25f : 0f;
                    float shade = 0.35f + 0.45f * (float)Math.Sin(u * 9.0) * (float)Math.Cos(v * 7.0);
                    detailedCloth.SetPixel(x, y, new Float4(
                        Math.Min(1f, Math.Max(0f, 0.55f + shade * 0.3f + plaid)),
                        Math.Min(1f, Math.Max(0f, 0.45f + u * 0.25f + plaid)),
                        Math.Min(1f, Math.Max(0f, 0.38f + v * 0.30f - plaid * 0.5f)),
                        1f));
                }
            }
            AutoModeDecision dDetailed = ImageAnalyzer.DecideAutoMode(detailedCloth, 2048, 2048);

            // Legacy / no-block-shader priority: VertexColorBake first, then PackedPaletteShader (never auto-selects TinyNeuralMLP)
            var vcolFallbackThresholds = new AutoThresholds { AllowBlockShadersInAuto = false, AllowVertexColorInAuto = true };
            AutoModeDecision dLogoVcol = ImageAnalyzer.DecideAutoMode(
                ProceduralTextureFactory.CreateSharpLogoAndStripes(128), 2048, 2048, true, vcolFallbackThresholds);
            var palFallbackThresholds = new AutoThresholds { AllowBlockShadersInAuto = false, AllowVertexColorInAuto = false };
            AutoModeDecision dLogoPal = ImageAnalyzer.DecideAutoMode(
                ProceduralTextureFactory.CreateSharpLogoAndStripes(128), 2048, 2048, true, palFallbackThresholds);

            // High-frequency random noise simulating complex uncompressible noise
            var noise = new RgbaImage(128, 128);
            var rng = new Random(42);
            for (int y = 0; y < 128; y++)
                for (int x = 0; x < 128; x++)
                    noise.SetPixel(x, y, new Float4((float)rng.NextDouble(), (float)rng.NextDouble(), (float)rng.NextDouble(), 1f));
            AutoModeDecision dNoise = ImageAnalyzer.DecideAutoMode(noise, 2048, 2048);

            Assert.Equal(TexZeroMode.SolidColor, dSolid.RecommendedMode);
            Assert.Equal(TexZeroMode.Parametric2DGS, dGrad.RecommendedMode);
            Assert.Equal(TexZeroMode.BlockBC1Shader, dLogo.RecommendedMode);
            Assert.Equal(TexZeroMode.VqBc1Shader, dDetailed.RecommendedMode);
            Assert.Equal(TexZeroMode.VertexColorBake, dLogoVcol.RecommendedMode);
            Assert.Equal(TexZeroMode.PackedPaletteShader, dLogoPal.RecommendedMode);
            Assert.Equal(TexZeroMode.KeepTexture, dNoise.RecommendedMode);
            Assert.NotEqual(TexZeroMode.TinyNeuralMLP, dDetailed.RecommendedMode);

            Assert.Equal(0, dNoise.EstimatedSavingsBytes);
            Assert.True(dSolid.EstimatedSavingsBytes > 5 * 1024 * 1024);
        }

        [Fact]
        public void Parametric2DGS_FitsSmoothGradient_WithHighQualityAndValidBankSize()
        {
            RgbaImage img = ProceduralTextureFactory.CreateSmoothGradient(128);
            Gaussian2DResult enc = Gaussian2DEncoder.Encode(img, gaussianCount: 20, refineSteps: 35);
            RgbaImage dec = Gaussian2DEncoder.Decode(enc, 128, 128);
            QualityMetrics m = ImageMetrics.Compute(img, dec);

            Assert.Equal(Gaussian2DEncoder.ParameterBankSize, enc.PackedVectors.Length);
            Assert.InRange(enc.Count, 1, Gaussian2DEncoder.MaxGaussians);
            Assert.False(enc.AlphaVaries);
            Assert.True(m.PsnrRgbDb >= 32.0, $"Expected 2DGS gradient PSNR >= 32 dB, got {m.PsnrRgbDb:F2}");
            Assert.True(m.Ssim >= 0.96, $"Expected 2DGS gradient SSIM >= 0.96, got {m.Ssim:F4}");
            _output.WriteLine($"2DGS Gradient: PSNR={m.PsnrRgbDb:F2} dB, SSIM={m.Ssim:F4}, time={enc.EncodeTimeMs:F1} ms");
        }

        [Fact]
        public void Parametric2DGS_SupportsVaryingAlphaCutout()
        {
            var img = new RgbaImage(64, 64);
            for (int y = 0; y < 64; y++)
            {
                float v = (y + 0.5f) / 64f;
                for (int x = 0; x < 64; x++)
                {
                    float u = (x + 0.5f) / 64f;
                    float dist = (u - 0.5f) * (u - 0.5f) + (v - 0.5f) * (v - 0.5f);
                    float a = dist < 0.12f ? 1f : 0f;
                    img.SetPixel(x, y, new Float4(0.9f, 0.3f, 0.4f, a));
                }
            }

            Gaussian2DResult enc = Gaussian2DEncoder.Encode(img, gaussianCount: 16, refineSteps: 25);
            Assert.True(enc.AlphaVaries);
            Float4 center = Gaussian2DEncoder.Evaluate(enc, 0.5f, 0.5f);
            Float4 corner = Gaussian2DEncoder.Evaluate(enc, 0.05f, 0.05f);
            Assert.True(center.W > 0.7f, $"Expected opaque center alpha > 0.7, got {center.W:F3}");
            Assert.True(corner.W < 0.3f, $"Expected transparent corner alpha < 0.3, got {corner.W:F3}");
        }

        [Fact]
        public void TinyNeuralMLP_FitsGradientAndUsesContentHashCache()
        {
            TinyNeuralMlpEncoder.ClearCache();
            RgbaImage img = ProceduralTextureFactory.CreateSmoothGradient(128);

            TinyNeuralMlpResult first = TinyNeuralMlpEncoder.Encode(img, trainingResolution: 36, maxEpochs: 260, maxTrainingTimeMs: 2500, useCache: true);
            TinyNeuralMlpResult second = TinyNeuralMlpEncoder.Encode(img, trainingResolution: 36, maxEpochs: 260, maxTrainingTimeMs: 2500, useCache: true);

            Assert.False(first.FromCache);
            Assert.True(second.FromCache);
            Assert.Equal(first.ContentHash, second.ContentHash);
            Assert.Equal(TinyNeuralMlpEncoder.ParameterBankSize, first.PackedVectors.Length);

            RgbaImage dec1 = TinyNeuralMlpEncoder.Decode(first, 128, 128);
            RgbaImage dec2 = TinyNeuralMlpEncoder.Decode(second, 128, 128);
            QualityMetrics m = ImageMetrics.Compute(img, dec1);
            QualityMetrics diffCache = ImageMetrics.Compute(dec1, dec2);

            Assert.True(m.PsnrRgbDb >= 30.0, $"Expected MLP gradient PSNR >= 30 dB, got {m.PsnrRgbDb:F2}");
            Assert.True(diffCache.MaxAbsError < 1e-6, "Cached MLP weights must decode identically.");
            _output.WriteLine($"TinyMLP Gradient: PSNR={m.PsnrRgbDb:F2} dB, SSIM={m.Ssim:F4}, epochs={first.EpochsRun}, time={first.EncodeTimeMs:F1} ms");
        }

        [Fact]
        public void VertexColorBaker_RespectsTriangleCap_AndInterpolatesSkinningAndBlendShapes()
        {
            MeshGeometryData quad = ProceduralTextureFactory.CreateSubdividedQuadMesh(segments: 8);
            int origVerts = quad.Positions.Count;
            for (int i = 0; i < origVerts; i++)
                quad.BoneWeights.Add(new BoneWeightData(0, 1, 0, 0, 0.7f, 0.3f, 0f, 0f));
            var bs = new BlendShapeFrameData { ShapeName = "Shrink", FrameWeight = 100f };
            for (int i = 0; i < origVerts; i++)
            {
                bs.DeltaVertices.Add(new Float3(0f, 0.01f, 0f));
                bs.DeltaNormals.Add(new Float3(0f, 0f, 0f));
                bs.DeltaTangents.Add(new Float3(0f, 0f, 0f));
            }
            quad.BlendShapes.Add(bs);

            RgbaImage pattern = ProceduralTextureFactory.CreateAnimeCostumePattern(128);
            VertexColorBakeResult baseRes = VertexColorBaker.Bake(quad, pattern, targetSubmeshIndex: 0, maxAddedTriangles: 0, colorErrorThreshold: 0.04f);
            QualityMetrics baseM = ImageMetrics.Compute(pattern, VertexColorBaker.RasterizeUvColorMap(baseRes.BakedMesh, 128, 128, 0));

            const int cap = 400;
            VertexColorBakeResult res = VertexColorBaker.Bake(quad, pattern, targetSubmeshIndex: 0, maxAddedTriangles: cap, colorErrorThreshold: 0.03f);

            Assert.True(res.AddedTriangles <= cap, $"Added triangles {res.AddedTriangles} exceeded cap {cap}");
            Assert.Equal(res.OriginalTriangleCount + res.AddedTriangles, res.FinalTriangleCount);
            Assert.Equal(res.BakedMesh.Positions.Count, res.BakedMesh.Colors.Count);
            Assert.Equal(res.BakedMesh.Positions.Count, res.BakedMesh.BoneWeights.Count);
            Assert.Equal(res.BakedMesh.Positions.Count, res.BakedMesh.BlendShapes[0].DeltaVertices.Count);

            RgbaImage raster = VertexColorBaker.RasterizeUvColorMap(res.BakedMesh, 128, 128, 0);
            QualityMetrics m = ImageMetrics.Compute(pattern, raster);
            Assert.True(m.PsnrRgbDb > baseM.PsnrRgbDb + 2.0, $"Expected adaptive subdivision to improve PSNR over base ({baseM.PsnrRgbDb:F2} dB -> {m.PsnrRgbDb:F2} dB)");
            Assert.True(m.PsnrRgbDb >= 20.0, $"Expected VertexColorBake PSNR >= 20 dB, got {m.PsnrRgbDb:F2}");
            _output.WriteLine($"VertexColorBake Anime: base={baseM.PsnrRgbDb:F2} dB -> refined={m.PsnrRgbDb:F2} dB, +{res.AddedTriangles} tris");
        }

        [Fact]
        public void PackedPalette_BitPackRoundTrip_BudgetGuard_AndShaderGeneration()
        {
            RgbaImage logo = ProceduralTextureFactory.CreateSharpLogoAndStripes(128);
            PackedPaletteResult enc = PackedPaletteEncoder.Encode(logo, targetResolution: 64, maxPaletteColors: 16, maxConstantBytes: 16384);

            Assert.Equal(4, enc.BitsPerPixel);
            Assert.Equal(8, enc.PixelsPerUint);
            Assert.True(enc.TotalConstantBytes <= 16384);
            Assert.True(enc.TotalConstantBytes <= PackedPaletteEncoder.HardMaxConstantBytes);
            Assert.False(enc.WasDownscaledByBudgetGuard);

            RgbaImage dec = PackedPaletteEncoder.Decode(enc, 128, 128, bilinear: false);
            QualityMetrics m = ImageMetrics.Compute(logo, dec);
            Assert.True(m.PsnrRgbDb >= 22.0, $"Expected PackedPalette Logo PSNR >= 22 dB, got {m.PsnrRgbDb:F2}");

            PackedPaletteResult tight = PackedPaletteEncoder.Encode(logo, targetResolution: 128, maxPaletteColors: 64, maxConstantBytes: 4096);
            Assert.True(tight.WasDownscaledByBudgetGuard);
            Assert.True(tight.TotalConstantBytes <= 4096);

            string shaderSrc = PackedPaletteEncoder.GenerateShaderSource(enc, LilToonRenderVariant.OpaqueOutline, bilinearFilter: false);
            Assert.Contains("static const uint _TZ_Palette[TZ_PAL_COUNT]", shaderSrc);
            Assert.Contains("UNITY_PASS_FORWARDBASE", shaderSrc);
            Assert.Contains("Packages/jp.lilxyzw.liltoon/Shader/Includes/lil_common.hlsl", shaderSrc);
            Assert.Contains("FORWARD_OUTLINE", shaderSrc);
        }

        [Fact]
        public void BlockBC1_EncodesHighFidelity256x256_WithPunchthroughAndSmoothAlpha()
        {
            RgbaImage anime = ProceduralTextureFactory.CreateAnimeCostumePattern(256);
            BlockBC1Result bc1 = BlockBC1Encoder.Encode(anime, targetResolution: 256);

            Assert.Equal(256, bc1.Width);
            Assert.Equal(2048, bc1.TotalUint4s);
            Assert.Equal(32768, bc1.TotalConstantBytes);
            Assert.False(bc1.WasDownscaledByBudgetGuard);

            RgbaImage dec = BlockBC1Encoder.Decode(bc1, 256, 256, bilinear: true);
            QualityMetrics qm = ImageMetrics.Compute(anime, dec);
            Assert.True(qm.PsnrRgbDb >= 32.0, $"Expected BlockBC1 256px Anime PSNR >= 32 dB, got {qm.PsnrRgbDb:F2}");
            Assert.True(qm.Ssim >= 0.96, $"Expected BlockBC1 256px Anime SSIM >= 0.96, got {qm.Ssim:F4}");
            _output.WriteLine($"BlockBC1 256px Anime: PSNR={qm.PsnrRgbDb:F2} dB, SSIM={qm.Ssim:F4}, {bc1.TotalConstantBytes / 1024} KB, {bc1.EncodeTimeMs:F1} ms");

            // Test binary punchthrough alpha
            var cutout = new RgbaImage(64, 64);
            for (int y = 0; y < 64; y++)
                for (int x = 0; x < 64; x++)
                    cutout.SetPixel(x, y, new Float4(0.8f, 0.2f, 0.3f, (x >= 16 && x < 48 && y >= 16 && y < 48) ? 1f : 0f));

            BlockBC1Result cutEnc = BlockBC1Encoder.Encode(cutout, targetResolution: 64);
            Assert.True(cutEnc.HasPunchthroughAlpha);
            Assert.True(BlockBC1Encoder.Evaluate(cutEnc, 0.5f, 0.5f, false).W > 0.9f);
            Assert.True(BlockBC1Encoder.Evaluate(cutEnc, 0.05f, 0.05f, false).W < 0.1f);

            // Test smooth varying alpha plane
            var smoothA = new RgbaImage(64, 64);
            for (int y = 0; y < 64; y++)
                for (int x = 0; x < 64; x++)
                    smoothA.SetPixel(x, y, new Float4(0.3f, 0.6f, 0.9f, x / 63f));

            BlockBC1Result smoothEnc = BlockBC1Encoder.Encode(smoothA, targetResolution: 64);
            Assert.True(smoothEnc.HasSmoothAlpha);
            Assert.NotNull(smoothEnc.AlphaWords);
            Float4 left = BlockBC1Encoder.Evaluate(smoothEnc, 0.05f, 0.5f, true);
            Float4 right = BlockBC1Encoder.Evaluate(smoothEnc, 0.95f, 0.5f, true);
            Assert.True(right.W - left.W > 0.7f, $"Smooth alpha gradient not preserved: left={left.W:F2}, right={right.W:F2}");
        }

        [Fact]
        public void VqBc1_Encodes512x512WithinBudget_AndBeats64pxPackedPaletteDramatically()
        {
            RgbaImage anime512 = ProceduralTextureFactory.CreateAnimeCostumePattern(512);
            VqBc1Result vq = VqBc1Encoder.Encode(anime512, targetResolution: 512, maxDictSize: 1024, maxConstantBytes: 61440);

            Assert.Equal(512, vq.Width);
            Assert.True(vq.DictSize <= 1024);
            Assert.True(vq.TotalConstantBytes <= 32768, $"Expected 512px D=1024 VQ-BC1 <= 32 KB, got {vq.TotalConstantBytes} B");

            RgbaImage decVq = VqBc1Encoder.Decode(vq, 512, 512, bilinear: true);
            QualityMetrics qVq = ImageMetrics.Compute(anime512, decVq);

            PackedPaletteResult pal64 = PackedPaletteEncoder.Encode(anime512, targetResolution: 64, maxPaletteColors: 32, maxConstantBytes: 24576);
            QualityMetrics qPal = ImageMetrics.Compute(anime512, PackedPaletteEncoder.Decode(pal64, 512, 512, bilinear: true));

            Assert.True(qVq.PsnrRgbDb > qPal.PsnrRgbDb + 5.0,
                $"Expected 512px VQ-BC1 ({qVq.PsnrRgbDb:F2} dB) to beat 64px PackedPalette ({qPal.PsnrRgbDb:F2} dB) by > 5 dB!");
            Assert.True(qVq.PsnrRgbDb >= 32.0, $"Expected 512px VQ-BC1 PSNR >= 32 dB, got {qVq.PsnrRgbDb:F2} dB");
            _output.WriteLine($"512px VQ-BC1 (D={vq.DictSize}, {vq.TotalConstantBytes / 1024.0:F1} KB, {vq.EncodeTimeMs:F0} ms): PSNR={qVq.PsnrRgbDb:F2} dB vs 64px PackedPal={qPal.PsnrRgbDb:F2} dB");

            // Budget guard test
            VqBc1Result tight = VqBc1Encoder.Encode(anime512, targetResolution: 512, maxDictSize: 2048, maxConstantBytes: 12288);
            Assert.True(tight.WasDownscaledByBudgetGuard);
            Assert.True(tight.TotalConstantBytes <= 12288);
        }

        [Fact]
        public void ActiveUvCrop_DetectsTightBounds_RejectsWrapping_AndImprovesSubRegionPsnr()
        {
            // Tight UVs inside [0.25..0.55, 0.25..0.55]
            var tightUvs = new List<Float2>
            {
                new Float2(0.25f, 0.25f), new Float2(0.55f, 0.25f),
                new Float2(0.55f, 0.55f), new Float2(0.25f, 0.55f)
            };
            UvCropRect crop = UvCropRect.ComputeFromUvs(tightUvs, targetResolution: 128);
            Assert.True(crop.IsCropped);
            Assert.True(crop.AreaFraction < 0.2f);

            // Wrapping UVs outside [0,1] must NOT crop
            var wrapUvs = new List<Float2> { new Float2(-0.5f, 0.1f), new Float2(1.5f, 0.9f) };
            Assert.False(UvCropRect.ComputeFromUvs(wrapUvs, targetResolution: 128).IsCropped);

            // Create image with fine stripe pattern exclusively inside [0.25..0.55]
            var img = new RgbaImage(256, 256);
            for (int y = 0; y < 256; y++)
            {
                float v = (y + 0.5f) / 256f;
                for (int x = 0; x < 256; x++)
                {
                    float u = (x + 0.5f) / 256f;
                    bool inBox = u >= 0.25f && u <= 0.55f && v >= 0.25f && v <= 0.55f;
                    float stripe = inBox ? (((x / 2) % 2 == 0) ? 0.9f : 0.1f) : 0.5f;
                    img.SetPixel(x, y, new Float4(stripe, stripe * 0.8f, 1f - stripe, 1f));
                }
            }

            BlockBC1Result fullEnc = BlockBC1Encoder.Encode(img, targetResolution: 64, uvCrop: UvCropRect.Full);
            BlockBC1Result cropEnc = BlockBC1Encoder.Encode(img, targetResolution: 64, uvCrop: crop);

            double mseFull = 0, mseCrop = 0;
            int cnt = 0;
            for (int y = 68; y < 136; y++)
            {
                float v = (y + 0.5f) / 256f;
                for (int x = 68; x < 136; x++)
                {
                    float u = (x + 0.5f) / 256f;
                    Float4 orig = img.GetPixel(x, y);
                    Float4 f = BlockBC1Encoder.Evaluate(fullEnc, u, v, false);
                    Float4 c = BlockBC1Encoder.Evaluate(cropEnc, u, v, false);
                    mseFull += (orig.X - f.X) * (orig.X - f.X);
                    mseCrop += (orig.X - c.X) * (orig.X - c.X);
                    cnt++;
                }
            }
            Assert.True(mseCrop < mseFull * 0.25, $"Expected Active-UV Crop MSE ({mseCrop / cnt:F5}) << Full MSE ({mseFull / cnt:F5})");
        }

        [Fact]
        public void SecondarySlotEncoders_AndUnifiedBlobShaderGenerator_Enforce60KbAndStripOpaqueShadowBlob()
        {
            // Mask 4-bit roundtrip
            var maskImg = new RgbaImage(64, 64);
            for (int y = 0; y < 64; y++)
                for (int x = 0; x < 64; x++)
                {
                    float val = x / 63f;
                    maskImg.SetPixel(x, y, new Float4(val, val, val, 1f));
                }
            PackedMask4BitResult mask = SecondarySlotEncoder.EncodeMask4Bit("_AlphaMask", maskImg, targetResolution: 64);
            Assert.Equal(2048, mask.TotalBytes);
            Assert.InRange(SecondarySlotEncoder.EvaluateMask4Bit(mask, 0.1f, 0.5f, true), 0.02f, 0.18f);
            Assert.InRange(SecondarySlotEncoder.EvaluateMask4Bit(mask, 0.9f, 0.5f, true), 0.82f, 0.98f);

            // Normal 2-ch XY roundtrip
            var normImg = new RgbaImage(64, 64);
            for (int y = 0; y < 64; y++)
                for (int x = 0; x < 64; x++)
                    normImg.SetPixel(x, y, new Float4(0.75f, 0.25f, 0.85f, 1f)); // nx=+0.5, ny=-0.5
            PackedNormal2ChResult norm = SecondarySlotEncoder.EncodeNormal2Ch(normImg, targetResolution: 64, bitsPerChannel: 8);
            Float3 evalN = SecondarySlotEncoder.EvaluateNormal2Ch(norm, 0.5f, 0.5f, 1f);
            Assert.InRange(evalN.X, 0.45f, 0.55f);
            Assert.InRange(evalN.Y, -0.55f, -0.45f);
            Assert.InRange(evalN.Z, 0.65f, 0.76f);

            // Unified SM 5.0 Blob shader codegen (OpaqueOutline)
            RgbaImage anime = ProceduralTextureFactory.CreateAnimeCostumePattern(256);
            VqBc1Result mainVq = VqBc1Encoder.Encode(anime, targetResolution: 256, maxDictSize: 512);
            BlockBC1Result emi = BlockBC1Encoder.Encode(anime, targetResolution: 64);
            var payload = new BakedShaderPayload
            {
                CompositeKey = "abcdef0123456789",
                Variant = LilToonRenderVariant.OpaqueOutline,
                MainKind = BakedMainEncodingKind.VqBc1,
                MainVqBc1 = mainVq,
                BumpMap = norm,
                EmissionMap = emi,
                OutlineWidthMask = mask
            };

            GeneratedBlobShaderInfo gen = TexZeroBakedShaderGenerator.Generate(payload);
            Assert.True(gen.TotalUint4s <= TexZeroBakedShaderGenerator.HardMaxUint4s);
            Assert.Contains("#pragma target 5.0", gen.ShaderSource);
            Assert.Contains("static const uint4 _TZ_Blob[TZ_BLOB_UINT4S]", gen.ShaderSource);
            Assert.Contains("UNITY_PASS_FORWARDBASE", gen.ShaderSource);
            Assert.Contains("#define TZ_HAS_SEC_BUMPMAP", gen.ShaderSource);
            Assert.Contains("#define TZ_HAS_SEC_EMISSION", gen.ShaderSource);
            Assert.Contains("#define TZ_HAS_SEC_OUTLINE_WIDTH", gen.ShaderSource);

            // Verify Opaque without OutlineWidthMask excludes UNITY_PASS_SHADOWCASTER from _TZ_Blob guard
            var opaquePayload = new BakedShaderPayload
            {
                CompositeKey = "1122334455667788",
                Variant = LilToonRenderVariant.Opaque,
                MainKind = BakedMainEncodingKind.VqBc1,
                MainVqBc1 = mainVq
            };
            GeneratedBlobShaderInfo opaqueGen = TexZeroBakedShaderGenerator.Generate(opaquePayload);
            int blobGuardLine = opaqueGen.ShaderSource.IndexOf("#if defined(UNITY_PASS_FORWARDBASE)", StringComparison.Ordinal);
            Assert.True(blobGuardLine > 0);
            string guardLine = opaqueGen.ShaderSource.Substring(blobGuardLine, 120);
            Assert.DoesNotContain("UNITY_PASS_SHADOWCASTER", guardLine);
        }

        [Fact]
        public void AnimatorGuardPolicy_AndOptimizationProfiles_WorkDeterministically()
        {
            // 1. Material Swap -> forces KeepTexture
            var swapGuard = new TexZeroMaterialGuardInfo();
            TexZeroGuardPolicy.RecordAnimatedBinding(swapGuard, "OutfitToggle", "m_Materials.Array.data[0]", isObjectReferenceCurve: true);
            Assert.True(swapGuard.HasMaterialSwap);
            Assert.Equal(TexZeroMode.KeepTexture,
                TexZeroGuardPolicy.ApplyMainTexGuard(TexZeroMode.VqBc1Shader, swapGuard, respectGuards: true, out bool noCrop1, out _));
            Assert.True(noCrop1);
            Assert.Equal(TexZeroMode.VqBc1Shader,
                TexZeroGuardPolicy.ApplyMainTexGuard(TexZeroMode.VqBc1Shader, swapGuard, respectGuards: false, out _, out _));

            // 2. MainTex UV Animation -> blocks VertexColorBake and Active-UV Crop, allows BlockBC1
            var uvGuard = new TexZeroMaterialGuardInfo();
            TexZeroGuardPolicy.RecordAnimatedBinding(uvGuard, "ScrollFX", "material._MainTex_ST.z", isObjectReferenceCurve: false);
            Assert.True(uvGuard.HasMainTexUvAnimation);
            Assert.Equal(TexZeroMode.KeepTexture,
                TexZeroGuardPolicy.ApplyMainTexGuard(TexZeroMode.VertexColorBake, uvGuard, respectGuards: true, out bool noCrop2, out _));
            Assert.True(noCrop2);
            Assert.Equal(TexZeroMode.BlockBC1Shader,
                TexZeroGuardPolicy.ApplyMainTexGuard(TexZeroMode.BlockBC1Shader, uvGuard, respectGuards: true, out bool noCrop3, out _));
            Assert.True(noCrop3);

            // 3. _Color & _UseBumpMap animated -> _Color allows SolidColor, _UseBumpMap blocks StripToFlat
            var propGuard = new TexZeroMaterialGuardInfo();
            TexZeroGuardPolicy.RecordAnimatedBinding(propGuard, "HueShift", "material._Color.r", isObjectReferenceCurve: false);
            TexZeroGuardPolicy.RecordAnimatedBinding(propGuard, "WetToggle", "material._UseBumpMap", isObjectReferenceCurve: false);
            Assert.Equal(TexZeroMode.SolidColor,
                TexZeroGuardPolicy.ApplyMainTexGuard(TexZeroMode.SolidColor, propGuard, respectGuards: true, out _, out _));
            Assert.False(TexZeroGuardPolicy.CanModifyPairedProperty(propGuard, respectGuards: true, "_Color"));
            Assert.False(TexZeroGuardPolicy.CanStripFeatureToggle(propGuard, respectGuards: true, "_UseBumpMap", "_BumpScale"));
            Assert.True(TexZeroGuardPolicy.CanStripFeatureToggle(propGuard, respectGuards: true, "_UseEmission", "_EmissionColor"));

            // 4. Profiles
            ResolvedProfilePolicies prac = TexZeroGuardPolicy.ResolveProfile(
                TexZeroOptimizationProfile.PracticalAuto, true, TexZeroSecondaryMaskPolicy.KeepTexture, TexZeroEmissionPolicy.KeepTexture, TexZeroNormalPolicy.KeepTexture, true);
            ResolvedProfilePolicies high = TexZeroGuardPolicy.ResolveProfile(
                TexZeroOptimizationProfile.HighCompression, true, TexZeroSecondaryMaskPolicy.KeepTexture, TexZeroEmissionPolicy.KeepTexture, TexZeroNormalPolicy.KeepTexture, true);
            ResolvedProfilePolicies ext = TexZeroGuardPolicy.ResolveProfile(
                TexZeroOptimizationProfile.ExtremeZeroTex, true, TexZeroSecondaryMaskPolicy.KeepTexture, TexZeroEmissionPolicy.KeepTexture, TexZeroNormalPolicy.KeepTexture, true);

            Assert.True(prac.ProtectDelicateParts);
            Assert.Equal(TexZeroSecondaryMaskPolicy.FoldConstantOnly, prac.SecondaryMaskPolicy);
            Assert.Equal(TexZeroNormalPolicy.KeepTexture, prac.NormalPolicy);

            Assert.True(high.ProtectDelicateParts);
            Assert.Equal(TexZeroSecondaryMaskPolicy.BakeToShader, high.SecondaryMaskPolicy);
            Assert.Equal(TexZeroNormalPolicy.BakeToPackedNormal, high.NormalPolicy);

            Assert.False(ext.ProtectDelicateParts);
            Assert.Equal(TexZeroSecondaryMaskPolicy.BakeToShader, ext.SecondaryMaskPolicy);
            Assert.Equal(TexZeroEmissionPolicy.BakeToShader, ext.EmissionPolicy);
            Assert.Equal(TexZeroNormalPolicy.BakeToPackedNormal, ext.NormalPolicy);
        }

        [Fact]
        public void Parametric2DGS_IsDeterministicAcrossFloatAndRgba8Quantization()
        {
            RgbaImage floatLogo = ProceduralTextureFactory.CreateSharpLogoAndStripes(256);
            var rgba8Logo = new RgbaImage(256, 256);
            for (int i = 0; i < floatLogo.Pixels.Length; i++)
                rgba8Logo.Pixels[i] = (float)Math.Round(floatLogo.Pixels[i] * 255f) / 255f;

            Gaussian2DResult gsA = Gaussian2DEncoder.Encode(floatLogo, gaussianCount: 20, refineSteps: 35);
            Gaussian2DResult gsB = Gaussian2DEncoder.Encode(rgba8Logo, gaussianCount: 20, refineSteps: 35);

            RgbaImage decA = Gaussian2DEncoder.Decode(gsA, 160, 160);
            RgbaImage decB = Gaussian2DEncoder.Decode(gsB, 160, 160);
            QualityMetrics parity = ImageMetrics.Compute(decA, decB);

            Assert.Equal(gsA.Count, gsB.Count);
            Assert.True(parity.PsnrRgbDb >= 50.0, $"Expected float vs RGBA8 2DGS parity >= 50 dB, got {parity.PsnrRgbDb:F2} dB");
        }

        [Fact]
        public void PackedPalette_NearestVsBilinear_ImprovesGradientAndLogo()
        {
            RgbaImage grad = ProceduralTextureFactory.CreateSmoothGradient(128);
            RgbaImage logo = ProceduralTextureFactory.CreateSharpLogoAndStripes(128);

            Assert.True(PackedPaletteEncoder.RecommendBilinearFilter(ImageAnalyzer.Analyze(grad)));
            Assert.True(PackedPaletteEncoder.RecommendBilinearFilter(ImageAnalyzer.Analyze(logo)));

            PackedPaletteResult encGrad = PackedPaletteEncoder.Encode(grad, targetResolution: 64, maxPaletteColors: 32, maxConstantBytes: 24576);
            QualityMetrics qNearest = ImageMetrics.Compute(grad, PackedPaletteEncoder.Decode(encGrad, 128, 128, bilinear: false));
            QualityMetrics qBilinear = ImageMetrics.Compute(grad, PackedPaletteEncoder.Decode(encGrad, 128, 128, bilinear: true));

            Assert.True(qBilinear.PsnrRgbDb > qNearest.PsnrRgbDb);
        }

        [Fact]
        public void VramEstimator_ComputesExpectedVRChatTextureSizes()
        {
            long bc7 = VramEstimator.EstimateTextureBytes(2048, 2048, TextureMemoryFormat.BC7_1Bpp, mipMaps: true);
            long bc1 = VramEstimator.EstimateTextureBytes(2048, 2048, TextureMemoryFormat.BC1_0_5Bpp, mipMaps: true);
            long rgba = VramEstimator.EstimateTextureBytes(2048, 2048, TextureMemoryFormat.RGBA32_4Bpp, mipMaps: false);

            Assert.InRange(VramEstimator.BytesToMegabytes(bc7), 5.33, 5.34);
            Assert.InRange(VramEstimator.BytesToMegabytes(bc1), 2.66, 2.67);
            Assert.InRange(VramEstimator.BytesToMegabytes(rgba), 15.99, 16.01);
            Assert.Equal(0L, VramEstimator.EstimateModeRuntimeTextureBytes(TexZeroMode.VqBc1Shader, 2048, 2048));
            Assert.Equal(bc7, VramEstimator.EstimateModeRuntimeTextureBytes(TexZeroMode.KeepTexture, 2048, 2048));
        }

        [Fact]
        public void SimplePngWriter_ProducesValidPngHeaderAndComparisonSheet()
        {
            RgbaImage img = ProceduralTextureFactory.CreateSmoothGradient(64);
            byte[] png = SimplePngWriter.EncodePng(img);
            Assert.True(png.Length > 64);
            Assert.Equal(0x89, png[0]);
            Assert.Equal(0x50, png[1]);
            Assert.Equal(0x4E, png[2]);
            Assert.Equal(0x47, png[3]);

            var cells = new RgbaImage[1, 2];
            cells[0, 0] = img;
            cells[0, 1] = img;
            var subs = new string[1, 2];
            subs[0, 0] = "ORIG";
            subs[0, 1] = "35.0 DB";
            RgbaImage grid = SimplePngWriter.BuildComparisonGrid(new[] { "GRAD" }, new[] { "ORIGINAL", "2DGS" }, cells, subs, cellSize: 64);
            byte[] gridPng = SimplePngWriter.EncodePng(grid);
            Assert.True(gridPng.Length > 200);
        }

        [Fact]
        public void BlockDct_128BitAnd64Bit_PackRoundTrip_AndContinuousVsIntegerComparison()
        {
            RgbaImage grad = ProceduralTextureFactory.CreateSmoothGradient(512);
            RgbaImage anime = ProceduralTextureFactory.CreateAnimeCostumePattern(512);

            // 1. Dct256_2bpp (128-bit = 1 uint4/block = 16 KB)
            BlockDctResult dct256Grad = BlockDctEncoder.Encode(grad, TexZeroDctPreset.Dct256_2bpp);
            Assert.Equal(256, dct256Grad.Width);
            Assert.Equal(4, dct256Grad.WordsPerBlock);
            Assert.Equal(1024, dct256Grad.TotalUint4s);
            Assert.Equal(16384, dct256Grad.TotalConstantBytes);

            QualityMetrics qGradCont = ImageMetrics.Compute(grad, BlockDctEncoder.Decode(dct256Grad, 512, 512, continuous: true));
            QualityMetrics qGradInt = ImageMetrics.Compute(grad, BlockDctEncoder.Decode(dct256Grad, 512, 512, continuous: false));
            Assert.True(qGradCont.PsnrRgbDb >= 38.0, $"Expected DCT256 Gradient continuous PSNR >= 38 dB, got {qGradCont.PsnrRgbDb:F2}");
            Assert.True(qGradCont.PsnrRgbDb >= qGradInt.PsnrRgbDb,
                $"Expected continuous DCT ({qGradCont.PsnrRgbDb:F2} dB) >= integer DCT ({qGradInt.PsnrRgbDb:F2} dB) on 512px gradient!");

            BlockDctResult dct256Anime = BlockDctEncoder.Encode(anime, TexZeroDctPreset.Dct256_2bpp);
            QualityMetrics qAnime256Cont = ImageMetrics.Compute(anime, BlockDctEncoder.Decode(dct256Anime, 512, 512, continuous: true));
            QualityMetrics qAnime256Int = ImageMetrics.Compute(anime, BlockDctEncoder.Decode(dct256Anime, 512, 512, continuous: false));
            Assert.True(qAnime256Cont.PsnrRgbDb >= 27.0, $"Expected DCT256 Anime PSNR >= 27 dB, got {qAnime256Cont.PsnrRgbDb:F2}");

            // 2. Dct512_1bpp (64-bit = uint2/block = 32 KB)
            BlockDctResult dct512Grad = BlockDctEncoder.Encode(grad, TexZeroDctPreset.Dct512_1bpp);
            Assert.Equal(512, dct512Grad.Width);
            Assert.Equal(2, dct512Grad.WordsPerBlock);
            Assert.Equal(2048, dct512Grad.TotalUint4s);
            Assert.Equal(32768, dct512Grad.TotalConstantBytes);

            QualityMetrics qGrad512Cont = ImageMetrics.Compute(grad, BlockDctEncoder.Decode(dct512Grad, 512, 512, continuous: true));
            BlockDctResult dct512Anime = BlockDctEncoder.Encode(anime, TexZeroDctPreset.Dct512_1bpp);
            QualityMetrics qAnime512Cont = ImageMetrics.Compute(anime, BlockDctEncoder.Decode(dct512Anime, 512, 512, continuous: true));
            Assert.True(qGrad512Cont.PsnrRgbDb >= 38.0, $"Expected DCT512 Gradient PSNR >= 38 dB, got {qGrad512Cont.PsnrRgbDb:F2}");
            Assert.True(qAnime512Cont.PsnrRgbDb >= 28.0, $"Expected DCT512 Anime PSNR >= 28 dB, got {qAnime512Cont.PsnrRgbDb:F2}");

            // 3. Smooth alpha preservation
            var alphaImg = new RgbaImage(128, 128);
            for (int y = 0; y < 128; y++)
                for (int x = 0; x < 128; x++)
                    alphaImg.SetPixel(x, y, new Float4(0.8f, 0.4f, 0.3f, x / 127f));
            BlockDctResult dctAlpha = BlockDctEncoder.Encode(alphaImg, TexZeroDctPreset.Dct256_2bpp);
            Assert.True(dctAlpha.HasVaryingAlpha);
            Assert.True(BlockDctEncoder.Evaluate(dctAlpha, 0.95f, 0.5f).W - BlockDctEncoder.Evaluate(dctAlpha, 0.05f, 0.5f).W > 0.7f);

            _output.WriteLine($"DCT256 Grad: cont={qGradCont.PsnrRgbDb:F2} dB vs int={qGradInt.PsnrRgbDb:F2} dB ({dct256Grad.EncodeTimeMs:F1} ms)");
            _output.WriteLine($"DCT256 Anime: cont={qAnime256Cont.PsnrRgbDb:F2} dB vs int={qAnime256Int.PsnrRgbDb:F2} dB");
            _output.WriteLine($"DCT512 Grad={qGrad512Cont.PsnrRgbDb:F2} dB, Anime={qAnime512Cont.PsnrRgbDb:F2} dB ({dct512Anime.EncodeTimeMs:F1} ms)");
        }

        [Fact]
        public void AdaptiveVqBc1_1024_StrictlyObeys60KbBudget_AllocatesLevelsByImportance_AndBeats512VqBc1()
        {
            RgbaImage anime1024 = ProceduralTextureFactory.CreateAnimeCostumePattern(1024);
            RgbaImage logo1024 = ProceduralTextureFactory.CreateSharpLogoAndStripes(1024);

            // 1. Full-canvas 1024x1024 Anime
            AdaptiveVqBc1Result avqAnime = AdaptiveVqBc1Encoder.Encode(anime1024, maxDictSize: 1024, maxConstantBytes: 61440);
            Assert.True(avqAnime.TotalUint4s <= AdaptiveVqBc1Encoder.HardMaxUint4s);
            Assert.True(avqAnime.TotalConstantBytes <= 61440, $"Exceeded 60 KB: {avqAnime.TotalConstantBytes} B");
            Assert.Equal(1024, avqAnime.Level0TileCount + avqAnime.Level1TileCount + avqAnime.Level2TileCount);
            Assert.True(avqAnime.Level2TileCount >= 140, $"Expected >=140 Level 2 (1024px) tiles, got {avqAnime.Level2TileCount}");

            RgbaImage decAvqAnime = AdaptiveVqBc1Encoder.Decode(avqAnime, 1024, 1024, bilinear: true);
            QualityMetrics qAvqAnime = ImageMetrics.Compute(anime1024, decAvqAnime);

            VqBc1Result vq512Anime = VqBc1Encoder.Encode(anime1024, targetResolution: 512, maxDictSize: 1024, maxConstantBytes: 61440);
            QualityMetrics qVq512Anime = ImageMetrics.Compute(anime1024, VqBc1Encoder.Decode(vq512Anime, 1024, 1024, bilinear: true));

            Assert.True(qAvqAnime.PsnrRgbDb >= 32.0, $"Expected AdaptiveVqBc1_1024 Anime PSNR >= 32 dB, got {qAvqAnime.PsnrRgbDb:F2}");
            Assert.True(qAvqAnime.PsnrRgbDb > qVq512Anime.PsnrRgbDb,
                $"Expected AdaptiveVqBc1_1024 ({qAvqAnime.PsnrRgbDb:F2} dB) > 512px VQ-BC1 ({qVq512Anime.PsnrRgbDb:F2} dB)!");

            // 2. Full-canvas 1024x1024 Logo (solid background tiles become Level 0 -> huge Level 2 coverage!)
            AdaptiveVqBc1Result avqLogo = AdaptiveVqBc1Encoder.Encode(logo1024, maxDictSize: 1024, maxConstantBytes: 61440);
            Assert.True(avqLogo.TotalConstantBytes <= 61440);
            Assert.True(avqLogo.Level0TileCount > 100, $"Expected solid background tiles at Level 0, got {avqLogo.Level0TileCount}");
            QualityMetrics qAvqLogo = ImageMetrics.Compute(logo1024, AdaptiveVqBc1Encoder.Decode(avqLogo, 1024, 1024, bilinear: false));
            Assert.True(qAvqLogo.PsnrRgbDb >= 32.0, $"Expected AdaptiveVqBc1_1024 Logo PSNR >= 32 dB, got {qAvqLogo.PsnrRgbDb:F2}");

            // 3. Active UV tile mask test (only lower-left quadrant active -> unused tiles must become Level 0!)
            var quadTriUvs = new List<Float2>
            {
                new Float2(0.05f, 0.05f), new Float2(0.45f, 0.05f), new Float2(0.45f, 0.45f),
                new Float2(0.05f, 0.05f), new Float2(0.45f, 0.45f), new Float2(0.05f, 0.45f)
            };
            bool[] mask = AdaptiveVqBc1Encoder.BuildActiveTileMaskFromUvTriangles(quadTriUvs, UvCropRect.Full);
            Assert.NotNull(mask);
            AdaptiveVqBc1Result avqMasked = AdaptiveVqBc1Encoder.Encode(anime1024, maxDictSize: 1024, maxConstantBytes: 61440, activeTileMask: mask);
            Assert.True(avqMasked.ActiveTileCount < 350, $"Expected <350 active tiles for 16% quadrant, got {avqMasked.ActiveTileCount}");
            Assert.True(avqMasked.Level0TileCount >= 1024 - avqMasked.ActiveTileCount);

            // 4. Tight budget guard stress test (16 KB cap on high-frequency random noise!)
            var noise = new RgbaImage(512, 512);
            var rng = new Random(777);
            for (int y = 0; y < 512; y++)
                for (int x = 0; x < 512; x++)
                    noise.SetPixel(x, y, new Float4((float)rng.NextDouble(), (float)rng.NextDouble(), (float)rng.NextDouble(), 1f));
            AdaptiveVqBc1Result avqTight = AdaptiveVqBc1Encoder.Encode(noise, maxDictSize: 1024, maxConstantBytes: 16384);
            Assert.True(avqTight.TotalConstantBytes <= 16384, $"Exceeded 16 KB cap: {avqTight.TotalConstantBytes} B");
            Assert.True(avqTight.WasBudgetConstrained);

            _output.WriteLine($"AdaptiveVqBc1_1024 Anime: PSNR={qAvqAnime.PsnrRgbDb:F2} dB (vs 512px VQ={qVq512Anime.PsnrRgbDb:F2} dB), {avqAnime.TotalConstantBytes / 1024.0:F1} KB, {avqAnime.BuildLevelSummary()}, {avqAnime.EncodeTimeMs:F0} ms");
            _output.WriteLine($"AdaptiveVqBc1_1024 Logo: PSNR={qAvqLogo.PsnrRgbDb:F2} dB, {avqLogo.TotalConstantBytes / 1024.0:F1} KB, {avqLogo.BuildLevelSummary()}");
        }

        [Fact]
        public void AdaptiveDct_1024_StrictlyObeys60KbBudget_SmoothSkinAndDetailAllocation_AndAlphaRoundTrip()
        {
            RgbaImage grad1024 = ProceduralTextureFactory.CreateSmoothGradient(1024);
            RgbaImage anime1024 = ProceduralTextureFactory.CreateAnimeCostumePattern(1024);

            // 1. Smooth 1024px Gradient -> high PSNR, mostly low-cost Level 1/2 tiles
            AdaptiveDctResult adctGrad = AdaptiveDctEncoder.Encode(grad1024, maxConstantBytes: 61440);
            Assert.True(adctGrad.TotalConstantBytes <= 61440);
            Assert.Equal(1024, adctGrad.Level0TileCount + adctGrad.Level1TileCount + adctGrad.Level2TileCount + adctGrad.Level3TileCount);
            QualityMetrics qGrad = ImageMetrics.Compute(grad1024, AdaptiveDctEncoder.Decode(adctGrad, 1024, 1024, continuous: true));
            Assert.True(qGrad.PsnrRgbDb >= 40.0, $"Expected AdaptiveDct_1024 Gradient PSNR >= 40 dB, got {qGrad.PsnrRgbDb:F2}");

            // 2. Detailed 1024px Anime -> allocates Level 3 (1024px 4x4 DCT) to detailed tiles & beats 512px BlockDCT!
            AdaptiveDctResult adctAnime = AdaptiveDctEncoder.Encode(anime1024, maxConstantBytes: 61440);
            Assert.True(adctAnime.TotalConstantBytes <= 61440);
            Assert.True(adctAnime.Level3TileCount > 150, $"Expected >150 Level 3 (1024px) DCT tiles, got {adctAnime.Level3TileCount}");
            QualityMetrics qAnime = ImageMetrics.Compute(anime1024, AdaptiveDctEncoder.Decode(adctAnime, 1024, 1024, continuous: true));
            Assert.True(qAnime.PsnrRgbDb >= 30.0, $"Expected AdaptiveDct_1024 Anime PSNR >= 30 dB, got {qAnime.PsnrRgbDb:F2}");

            // 3. Tight budget guard (20 KB) + smooth alpha preservation
            var alphaImg = new RgbaImage(256, 256);
            for (int y = 0; y < 256; y++)
                for (int x = 0; x < 256; x++)
                    alphaImg.SetPixel(x, y, new Float4(0.85f, 0.55f, 0.45f, x / 255f));
            AdaptiveDctResult adctAlpha = AdaptiveDctEncoder.Encode(alphaImg, maxConstantBytes: 20480);
            Assert.True(adctAlpha.TotalConstantBytes <= 20480);
            Assert.True(adctAlpha.HasVaryingAlpha);
            Assert.True(AdaptiveDctEncoder.Evaluate(adctAlpha, 0.95f, 0.5f).W - AdaptiveDctEncoder.Evaluate(adctAlpha, 0.05f, 0.5f).W > 0.7f);

            _output.WriteLine($"AdaptiveDct_1024 Grad: PSNR={qGrad.PsnrRgbDb:F2} dB, {adctGrad.TotalConstantBytes / 1024.0:F1} KB, {adctGrad.BuildLevelSummary()}");
            _output.WriteLine($"AdaptiveDct_1024 Anime: PSNR={qAnime.PsnrRgbDb:F2} dB, {adctAnime.TotalConstantBytes / 1024.0:F1} KB, {adctAnime.BuildLevelSummary()}, {adctAnime.EncodeTimeMs:F0} ms");
        }

        [Fact]
        public void UvImportanceRepacker_ShrinksSolid_EnlargesHighFreq_DilatesEdges_AndSkipsWrappingUvs()
        {
            // Build a 1024x1024 texture with 2 UV islands:
            //   Island A [0.05..0.45, 0.05..0.45]: pure solid blue (16% of canvas, 0 detail!)
            //   Island B [0.55..0.75, 0.55..0.75]: crisp high-frequency checkerboard/stripes (4% of canvas, high detail!)
            //   Remaining 80% of canvas: unused black margin!
            var src = new RgbaImage(1024, 1024);
            for (int y = 0; y < 1024; y++)
            {
                float v = (y + 0.5f) / 1024f;
                for (int x = 0; x < 1024; x++)
                {
                    float u = (x + 0.5f) / 1024f;
                    if (u >= 0.04f && u <= 0.46f && v >= 0.04f && v <= 0.46f)
                    {
                        src.SetPixel(x, y, new Float4(0.2f, 0.4f, 0.85f, 1f));
                    }
                    else if (u >= 0.54f && u <= 0.76f && v >= 0.54f && v <= 0.76f)
                    {
                        float chk = (((x / 3) + (y / 3)) % 2 == 0) ? 0.95f : 0.1f;
                        src.SetPixel(x, y, new Float4(chk, 0.25f + 0.6f * chk, 1f - chk * 0.8f, 1f));
                    }
                    else
                    {
                        src.SetPixel(x, y, new Float4(0f, 0f, 0f, 1f));
                    }
                }
            }

            var uvs = new[]
            {
                // Island A (solid)
                new Float2(0.05f, 0.05f), new Float2(0.45f, 0.05f), new Float2(0.45f, 0.45f), new Float2(0.05f, 0.45f),
                // Island B (high-freq detail)
                new Float2(0.55f, 0.55f), new Float2(0.75f, 0.55f), new Float2(0.75f, 0.75f), new Float2(0.55f, 0.75f)
            };
            var tris = new[] { 0, 1, 2, 0, 2, 3, 4, 5, 6, 4, 6, 7 };
            var inputs = new List<UvSubmeshInput>
            {
                new UvSubmeshInput { MeshIndex = 0, SubmeshIndex = 0, Uv0 = uvs, Triangles = tris }
            };

            UvRepackLayout layout = UvImportanceRepacker.ComputeLayout(inputs, src, targetResolution: 1024, padding: 6);
            Assert.False(layout.WasSkipped, $"Unexpected skip: {layout.SkipReason}");
            Assert.Equal(2, layout.IslandCount);
            Assert.Equal(1, layout.SolidIslandCount);
            Assert.True(layout.MaxImportantIslandDensityMultiplier > 3.0f,
                $"Expected high-freq island B to scale >3.0x linearly, got {layout.MaxImportantIslandDensityMultiplier:F2}x");

            // Check non-overlapping packed rects with >= padding separation
            UvRepackedIsland i0 = layout.Islands[0];
            UvRepackedIsland i1 = layout.Islands[1];
            bool disjoint = (i0.DstX + i0.DstW <= i1.DstX) || (i1.DstX + i1.DstW <= i0.DstX) ||
                            (i0.DstY + i0.DstH <= i1.DstY) || (i1.DstY + i1.DstH <= i0.DstY);
            Assert.True(disjoint, "Packed UV islands must never overlap!");

            // Resample & verify edge dilation prevents black gutter bleed right outside solid island boundary
            RgbaImage repacked = UvImportanceRepacker.ResampleRepackedImage(layout, inputs, src);
            UvRepackedIsland solidIsl = i0.IsSolid ? i0 : i1;
            int probeX = Math.Min(1023, solidIsl.DstX + solidIsl.DstW + 1);
            int probeY = solidIsl.DstY + solidIsl.DstH / 2;
            Float4 dilatedPx = repacked.GetPixel(probeX, probeY);
            Assert.True(dilatedPx.Z > 0.7f, $"Expected dilated edge pixel outside solid blue island to retain blue (B>0.7), got B={dilatedPx.Z:F2}");

            // Wrapping UV safety guard: UV > 1.02 must be skipped safely!
            var wrapUvs = new[]
            {
                new Float2(0f, 0f), new Float2(2.5f, 0f), new Float2(2.5f, 2.5f)
            };
            var wrapInputs = new List<UvSubmeshInput>
            {
                new UvSubmeshInput { MeshIndex = 0, SubmeshIndex = 0, Uv0 = wrapUvs, Triangles = new[] { 0, 1, 2 } }
            };
            UvRepackLayout wrapLayout = UvImportanceRepacker.ComputeLayout(wrapInputs, src);
            Assert.True(wrapLayout.WasSkipped, "Wrapping/tiled UVs outside [0,1] MUST be safely skipped!");

            _output.WriteLine($"UvImportanceRepacker: islands={layout.IslandCount} (solid={layout.SolidIslandCount}), avgDens={layout.AverageDensityMultiplier:F2}x, maxImpDens={layout.MaxImportantIslandDensityMultiplier:F2}x, fill={layout.ActiveAtlasFillFraction * 100f:F1}%");
        }

        [Fact]
        public void BakedShaderGenerator_GeneratesValidBlobShaders_ForAdaptive1024_All4Filters_AndRepackedUv()
        {
            RgbaImage anime = ProceduralTextureFactory.CreateAnimeCostumePattern(512);
            AdaptiveVqBc1Result avq = AdaptiveVqBc1Encoder.Encode(anime, maxDictSize: 512);
            AdaptiveDctResult adct = AdaptiveDctEncoder.Encode(anime);

            foreach (TexZeroBlockFilter filter in Enum.GetValues(typeof(TexZeroBlockFilter)))
            {
                GeneratedBlobShaderInfo gAvq = TexZeroBakedShaderGenerator.Generate(new BakedShaderPayload
                {
                    CompositeKey = "avq500001122334" + (int)filter,
                    Variant = LilToonRenderVariant.OpaqueOutline,
                    MainKind = BakedMainEncodingKind.AdaptiveVqBc1_1024,
                    BlockFilter = filter,
                    UseRepackedUv = (filter == TexZeroBlockFilter.Rgss4x),
                    MainAdaptiveVqBc1 = avq
                });
                Assert.True(gAvq.TotalUint4s <= TexZeroBakedShaderGenerator.HardMaxUint4s);
                Assert.Contains("#define TZ_MAIN_MODE_ADAPTIVE_VQBC1", gAvq.ShaderSource);
                Assert.Contains("#define TZ_BLOCK_FILTER " + (int)filter, gAvq.ShaderSource);
                if (filter == TexZeroBlockFilter.Rgss4x)
                    Assert.Contains("#define TZ_USE_REPACKED_UV", gAvq.ShaderSource);
            }

            GeneratedBlobShaderInfo gAdct = TexZeroBakedShaderGenerator.Generate(new BakedShaderPayload
            {
                CompositeKey = "adct500011223344",
                Variant = LilToonRenderVariant.Cutout,
                MainKind = BakedMainEncodingKind.AdaptiveDct_1024,
                BlockFilter = TexZeroBlockFilter.Rgss4x,
                UseRepackedUv = true,
                MainAdaptiveDct = adct
            });
            Assert.True(gAdct.TotalUint4s <= TexZeroBakedShaderGenerator.HardMaxUint4s);
            Assert.Contains("#define TZ_MAIN_MODE_ADAPTIVE_DCT", gAdct.ShaderSource);
            Assert.Contains("#define TZ_BLOCK_FILTER 2", gAdct.ShaderSource);
            Assert.Contains("#define TZ_USE_REPACKED_UV", gAdct.ShaderSource);
            Assert.Contains("static const uint4 _TZ_Blob[TZ_BLOB_UINT4S]", gAdct.ShaderSource);
        }
    }
}
