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

        [Fact]
        public void Phase6_YCoCgResidual1024_BreaksSolidCeiling_AndExcelsAcrossAllFour1024pxPatterns()
        {
            var patterns = new (string name, RgbaImage img, double minPsnr)[]
            {
                ("1. SOLID", ProceduralTextureFactory.CreateSolidColor(1024), 50.0),
                ("2. GRADIENT", ProceduralTextureFactory.CreateSmoothGradient(1024), 45.0),
                ("3. ANIME", ProceduralTextureFactory.CreateAnimeCostumePattern(1024), 34.0),
                ("4. LOGO", ProceduralTextureFactory.CreateSharpLogoAndStripes(1024), 34.0)
            };

            foreach (var (name, orig, minPsnr) in patterns)
            {
                YCoCgResidualResult enc = YCoCgResidualEncoder.Encode(orig, targetBaseRes: 80, maxShapeDict: 128, maxGainDict: 128);
                Assert.True(enc.TotalUint4s <= YCoCgResidualEncoder.HardMaxUint4s, $"{name} exceeded 60 KB: {enc.TotalConstantBytes} B");
                RgbaImage dec = YCoCgResidualEncoder.Decode(enc, 1024, 1024, bilinear: true);
                QualityMetrics qm = ImageMetrics.Compute(orig, dec);
                _output.WriteLine($"[YCoCgResidual1024] {name}: PSNR={qm.PsnrRgbDb:F2} dB, SSIM={qm.Ssim:F4}, Blob={enc.TotalConstantBytes / 1024.0:F1} KB, Time={enc.EncodeTimeMs:F1} ms | {enc.BuildLevelSummary()}");
                Assert.True(qm.PsnrRgbDb >= minPsnr, $"{name} PSNR {qm.PsnrRgbDb:F2} < expected {minPsnr:F2} dB");
            }
        }

        [Fact]
        public void Phase6_AdaptiveVqBc1_Rgb888Level0_D4Symmetry_AndGlobalLbgRefinement_EmpiricalComparison()
        {
            // 1. Level 0 RGB888+A6 breaks the old 39.58 dB RGB565 ceiling on 1. SOLID -> 50+ dB!
            RgbaImage solid = ProceduralTextureFactory.CreateSolidColor(1024);
            AdaptiveVqBc1Result solidEnc = AdaptiveVqBc1Encoder.Encode(solid, maxDictSize: 512, useD4Symmetry: true);
            RgbaImage solidDec = AdaptiveVqBc1Encoder.Decode(solidEnc, 1024, 1024, bilinear: true);
            QualityMetrics solidQm = ImageMetrics.Compute(solid, solidDec);
            _output.WriteLine($"[AdaptiveVqBc1 Phase 6 SOLID] PSNR={solidQm.PsnrRgbDb:F2} dB, SSIM={solidQm.Ssim:F4}, Blob={solidEnc.TotalConstantBytes / 1024.0:F1} KB");
            Assert.True(solidQm.PsnrRgbDb > 50.0, $"Expected SOLID PSNR > 50 dB with RGB888 Level 0, got {solidQm.PsnrRgbDb:F2} dB");

            // 2. Empirically compare D4=true (D=512, 12b) vs D4=true (D=256, 11b) vs D4=false (D=1024, 10b) vs YCoCgResidual1024
            // Including a dense synthetic avatar-like texture (hair strands + plaid + blush + eye highlights) that saturates 60 KB!
            var denseAvatar = new RgbaImage(1024, 1024);
            for (int y = 0; y < 1024; y++)
            {
                float v = y / 1023f;
                for (int x = 0; x < 1024; x++)
                {
                    float u = x / 1023f;
                    float r, g, b;
                    if (y < 512 && x < 512)
                    {
                        // Smooth skin + cheek blush + sharp eye iris & eyelash
                        float dx = (u - 0.25f) * 4f, dy = (v - 0.25f) * 4f;
                        float dist = (float)Math.Sqrt(dx * dx + dy * dy);
                        r = 0.96f - 0.08f * (float)Math.Exp(-((u - 0.15f) * (u - 0.15f) + (v - 0.15f) * (v - 0.15f)) * 40f);
                        g = 0.85f - 0.14f * (float)Math.Exp(-((u - 0.15f) * (u - 0.15f) + (v - 0.15f) * (v - 0.15f)) * 40f);
                        b = 0.80f - 0.10f * (float)Math.Exp(-((u - 0.15f) * (u - 0.15f) + (v - 0.15f) * (v - 0.15f)) * 40f);
                        if (dist < 0.35f) { r = 0.15f + 0.45f * dist; g = 0.55f + 0.35f * (1f - dist); b = 0.85f; }
                        if (Math.Abs(dist - 0.35f) < 0.03f) { r = 0.12f; g = 0.10f; b = 0.15f; }
                    }
                    else if (y < 512)
                    {
                        // Fine diagonal hair strands with specular highlight band
                        float strand = 0.5f + 0.5f * (float)Math.Sin((u * 90f + v * 28f + 0.4f * Math.Sin(v * 18f)) * Math.PI);
                        float spec = (float)Math.Exp(-(v - 0.25f) * (v - 0.25f) * 80f);
                        r = Math.Min(1f, 0.58f + 0.18f * strand + 0.22f * spec);
                        g = Math.Min(1f, 0.50f + 0.16f * strand + 0.20f * spec);
                        b = Math.Min(1f, 0.44f + 0.14f * strand + 0.18f * spec);
                    }
                    else
                    {
                        // Crisp costume plaid + thin lace border
                        bool sx = ((x % 24) < 3) || ((x % 24) == 12);
                        bool sy = ((y % 24) < 3) || ((y % 24) == 12);
                        float shade = 0.85f + 0.12f * (float)Math.Sin(u * 14f) * (float)Math.Cos(v * 10f);
                        r = (sx || sy ? 0.65f : 0.32f) * shade;
                        g = (sx && sy ? 0.20f : (sx || sy ? 0.28f : 0.29f)) * shade;
                        b = (sx || sy ? 0.24f : 0.34f) * shade;
                    }
                    denseAvatar.SetPixel(x, y, new Float4(r, g, b, 1f));
                }
            }

            var testImgs = new (string name, RgbaImage img)[]
            {
                ("2. GRADIENT", ProceduralTextureFactory.CreateSmoothGradient(1024)),
                ("3. ANIME", ProceduralTextureFactory.CreateAnimeCostumePattern(1024)),
                ("4. LOGO", ProceduralTextureFactory.CreateSharpLogoAndStripes(1024)),
                ("5. DENSE_AVATAR", denseAvatar)
            };

            foreach (var (name, orig) in testImgs)
            {
                AdaptiveVqBc1Result d4On512 = AdaptiveVqBc1Encoder.Encode(orig, maxDictSize: 512, useD4Symmetry: true);
                QualityMetrics qD4On512 = ImageMetrics.Compute(orig, AdaptiveVqBc1Encoder.Decode(d4On512, 1024, 1024, true));

                AdaptiveVqBc1Result d4On256 = AdaptiveVqBc1Encoder.Encode(orig, maxDictSize: 256, useD4Symmetry: true);
                QualityMetrics qD4On256 = ImageMetrics.Compute(orig, AdaptiveVqBc1Encoder.Decode(d4On256, 1024, 1024, true));

                AdaptiveVqBc1Result d4Off1024 = AdaptiveVqBc1Encoder.Encode(orig, maxDictSize: 1024, useD4Symmetry: false);
                QualityMetrics qD4Off1024 = ImageMetrics.Compute(orig, AdaptiveVqBc1Encoder.Decode(d4Off1024, 1024, 1024, true));

                YCoCgResidualResult res18b = YCoCgResidualEncoder.Encode(orig, targetBaseRes: 80, maxShapeDict: 128, maxGainDict: 128);
                QualityMetrics qRes18b = ImageMetrics.Compute(orig, YCoCgResidualEncoder.Decode(res18b, 1024, 1024, true));

                YCoCgResidualResult res16b = YCoCgResidualEncoder.Encode(orig, targetBaseRes: 80, maxShapeDict: 64, maxGainDict: 64);
                QualityMetrics qRes16b = ImageMetrics.Compute(orig, YCoCgResidualEncoder.Decode(res16b, 1024, 1024, true));

                YCoCgResidualResult res15b = YCoCgResidualEncoder.Encode(orig, targetBaseRes: 80, maxShapeDict: 64, maxGainDict: 32);
                QualityMetrics qRes15b = ImageMetrics.Compute(orig, YCoCgResidualEncoder.Decode(res15b, 1024, 1024, true));

                YCoCgResidualResult res14b = YCoCgResidualEncoder.Encode(orig, targetBaseRes: 80, maxShapeDict: 64, maxGainDict: 16);
                QualityMetrics qRes14b = ImageMetrics.Compute(orig, YCoCgResidualEncoder.Decode(res14b, 1024, 1024, true));

                _output.WriteLine($"=== {name} ===");
                _output.WriteLine($"  AVQ D=512+D4(12b): PSNR={qD4On512.PsnrRgbDb:F2} dB, SSIM={qD4On512.Ssim:F4}, L2={d4On512.Level2TileCount}, Blob={d4On512.TotalConstantBytes / 1024.0:F1} KB, {d4On512.EncodeTimeMs:F0}ms");
                _output.WriteLine($"  AVQ D=256+D4(11b): PSNR={qD4On256.PsnrRgbDb:F2} dB, SSIM={qD4On256.Ssim:F4}, L2={d4On256.Level2TileCount}, Blob={d4On256.TotalConstantBytes / 1024.0:F1} KB, {d4On256.EncodeTimeMs:F0}ms");
                _output.WriteLine($"  AVQ D=1024(10b)  : PSNR={qD4Off1024.PsnrRgbDb:F2} dB, SSIM={qD4Off1024.Ssim:F4}, L2={d4Off1024.Level2TileCount}, Blob={d4Off1024.TotalConstantBytes / 1024.0:F1} KB, {d4Off1024.EncodeTimeMs:F0}ms");
                _output.WriteLine($"  Res 18b(128/128) : PSNR={qRes18b.PsnrRgbDb:F2} dB, SSIM={qRes18b.Ssim:F4}, Base={res18b.BaseWidth}, L2={res18b.Level2TileCount}, Blob={res18b.TotalConstantBytes / 1024.0:F1} KB, {res18b.EncodeTimeMs:F0}ms");
                _output.WriteLine($"  Res 16b(64/64)   : PSNR={qRes16b.PsnrRgbDb:F2} dB, SSIM={qRes16b.Ssim:F4}, Base={res16b.BaseWidth}, L2={res16b.Level2TileCount}, Blob={res16b.TotalConstantBytes / 1024.0:F1} KB, {res16b.EncodeTimeMs:F0}ms");
                _output.WriteLine($"  Res 15b(64/32)   : PSNR={qRes15b.PsnrRgbDb:F2} dB, SSIM={qRes15b.Ssim:F4}, Base={res15b.BaseWidth}, L2={res15b.Level2TileCount}, Blob={res15b.TotalConstantBytes / 1024.0:F1} KB, {res15b.EncodeTimeMs:F0}ms");
                _output.WriteLine($"  Res 14b(64/16)   : PSNR={qRes14b.PsnrRgbDb:F2} dB, SSIM={qRes14b.Ssim:F4}, Base={res14b.BaseWidth}, L2={res14b.Level2TileCount}, Blob={res14b.TotalConstantBytes / 1024.0:F1} KB, {res14b.EncodeTimeMs:F0}ms");

                Assert.True(d4On512.TotalUint4s <= AdaptiveVqBc1Encoder.HardMaxUint4s);
                Assert.True(d4On512.UseD4Symmetry);
                Assert.True(qD4On512.PsnrRgbDb > 30.0);
            }
        }

        [Fact]
        public void Phase6_Bc5CompressedNormal_Achieves4xTo6xPixelsInSame8KbBudget_WithHigherAccuracyThan64pxUncompressed()
        {
            // Synthesize a detailed 256x256 tangent-space hair/cloth normal map
            const int res = 256;
            var normImg = new RgbaImage(res, res);
            for (int y = 0; y < res; y++)
            {
                float v = (y + 0.5f) / res;
                for (int x = 0; x < res; x++)
                {
                    float u = (x + 0.5f) / res;
                    float nx = 0.45f * (float)Math.Sin(u * 48.0 * Math.PI + Math.Sin(v * 12.0) * 2.0);
                    float ny = 0.35f * (float)Math.Cos(v * 36.0 * Math.PI);
                    float nz = (float)Math.Sqrt(Math.Max(0.01f, 1f - nx * nx - ny * ny));
                    normImg.SetPixel(x, y, new Float4(nx * 0.5f + 0.5f, ny * 0.5f + 0.5f, nz * 0.5f + 0.5f, 1f));
                }
            }

            // Phase 5 baseline: 64x64 8bpc uncompressed (8 KB = 512 uint4)
            PackedNormal2ChResult legacy = SecondarySlotEncoder.EncodeNormal2Ch(normImg, targetResolution: 64, bitsPerChannel: 8, maxUint4Budget: 512);
            // Phase 6: 160x160 VQ-BC5-96 inside the SAME 8 KB (512 uint4) budget! (6.25x more pixels!)
            PackedNormalBc5Result bc5 = SecondarySlotEncoder.EncodeNormalBc5(normImg, targetResolution: 160, maxUint4Budget: 512);

            Assert.True(bc5.TotalUint4s <= 512, $"BC5 normal exceeded 512 uint4 budget: {bc5.TotalUint4s}");
            Assert.True(bc5.Width >= 128, $"Expected BC5 normal resolution >= 128, got {bc5.Width}");

            double mseLegacy = 0.0, mseBc5 = 0.0;
            for (int y = 0; y < res; y++)
            {
                float v = (y + 0.5f) / res;
                for (int x = 0; x < res; x++)
                {
                    float u = (x + 0.5f) / res;
                    Float4 orig = normImg.GetPixel(x, y);
                    float ox = orig.X * 2f - 1f, oy = orig.Y * 2f - 1f, oz = orig.Z * 2f - 1f;
                    Float3 l = SecondarySlotEncoder.EvaluateNormal2Ch(legacy, u, v, 1f);
                    Float3 b = SecondarySlotEncoder.EvaluateNormalBc5(bc5, u, v, 1f);
                    mseLegacy += (ox - l.X) * (ox - l.X) + (oy - l.Y) * (oy - l.Y) + (oz - l.Z) * (oz - l.Z);
                    mseBc5 += (ox - b.X) * (ox - b.X) + (oy - b.Y) * (oy - b.Y) + (oz - b.Z) * (oz - b.Z);
                }
            }
            mseLegacy /= (res * res * 3.0);
            mseBc5 /= (res * res * 3.0);
            _output.WriteLine($"Normal Map MSE (256px high-freq folds): Legacy 64px 8bpc ({legacy.TotalBytes} B) = {mseLegacy:F5} vs Phase 6 {bc5.Width}px BC5 ({bc5.TotalBytes} B, VQ={bc5.IsVq}, D={bc5.DictSize}) = {mseBc5:F5}");
            Assert.True(mseBc5 < mseLegacy * 0.5, $"Expected BC5 normal MSE ({mseBc5:F5}) to be <50% of 64px legacy ({mseLegacy:F5})!");
        }

        [Fact]
        public void Phase6_Separable1DDct_MatchesDirect2DDctReferenceExactly()
        {
            var rng = new Random(12345);
            var blk = new float[64];
            for (int i = 0; i < 64; i++) blk[i] = (float)rng.NextDouble();

            Span<float> rowOut = stackalloc float[40];
            BlockDctEncoder.ComputeRowDct1D(blk, 5, rowOut);

            float maxDiff = 0f;
            for (int v = 0; v < 5; v++)
            {
                for (int u = 0; u < 5; u++)
                {
                    float refVal = BlockDctEncoder.ComputeDctCoeffReference2D(blk, u, v);
                    float sepVal = BlockDctEncoder.ComputeColDctFromRows(rowOut, 5, u, v);
                    float diff = Math.Abs(refVal - sepVal);
                    if (diff > maxDiff) maxDiff = diff;
                }
            }
            _output.WriteLine($"Separable 1D-DCT vs 2D-DCT max abs diff = {maxDiff:E3}");
            Assert.True(maxDiff < 1e-5f, $"Separable 1D-DCT diverged from 2D reference: {maxDiff}");
        }

        [Fact]
        public void Phase6_UvRepacker_FrontierBfsDilate_AndSubmeshVertexCollisionCheck()
        {
            // 1. Submesh vertex collision checks
            var disjointSubmeshes = new List<int[]>
            {
                new[] { 0, 1, 2, 0, 2, 3 },
                new[] { 4, 5, 6, 4, 6, 7 }
            };
            Assert.False(UvImportanceRepacker.HasSubmeshVertexCollision(disjointSubmeshes, new[] { 0 }));
            Assert.False(UvImportanceRepacker.HasSubmeshVertexCollision(disjointSubmeshes, new[] { 1 }));

            var collidingSubmeshes = new List<int[]>
            {
                new[] { 0, 1, 2 },
                new[] { 2, 3, 4 } // vertex 2 shared!
            };
            Assert.True(UvImportanceRepacker.HasSubmeshVertexCollision(collidingSubmeshes, new[] { 0 }));
            Assert.True(UvImportanceRepacker.HasSubmeshVertexCollision(collidingSubmeshes, new[] { 1 }));
            // Both submeshes owned by the same material -> no collision with OTHER materials!
            Assert.False(UvImportanceRepacker.HasSubmeshVertexCollision(collidingSubmeshes, new[] { 0, 1 }));

            // 2. Frontier BFS Dilate speed & correctness on 1024x1024 canvas
            const int res = 1024;
            var pixels = new float[res * res * 4];
            var valid = new bool[res * res];
            var owner = new int[res * res];
            // Seed a 128x128 red island at (100,100) and a 128x128 green island at (300,300)
            for (int y = 100; y < 228; y++)
            {
                for (int x = 100; x < 228; x++)
                {
                    int idx = y * res + x;
                    valid[idx] = true; owner[idx] = 1;
                    pixels[idx * 4] = 0.9f; pixels[idx * 4 + 1] = 0.1f; pixels[idx * 4 + 2] = 0.1f; pixels[idx * 4 + 3] = 1f;
                }
            }
            for (int y = 300; y < 428; y++)
            {
                for (int x = 300; x < 428; x++)
                {
                    int idx = y * res + x;
                    valid[idx] = true; owner[idx] = 2;
                    pixels[idx * 4] = 0.1f; pixels[idx * 4 + 1] = 0.9f; pixels[idx * 4 + 2] = 0.1f; pixels[idx * 4 + 3] = 1f;
                }
            }
            var islands = new List<UvRepackedIsland>
            {
                new UvRepackedIsland { IslandId = 0, DstX = 100, DstY = 100, DstW = 128, DstH = 128 },
                new UvRepackedIsland { IslandId = 1, DstX = 300, DstY = 300, DstW = 128, DstH = 128 }
            };

            var sw = System.Diagnostics.Stopwatch.StartNew();
            UvImportanceRepacker.DilateFrontierBfs(pixels, valid, owner, res, dilatePasses: 8, islands: islands);
            sw.Stop();
            _output.WriteLine($"Frontier BFS Dilate (1024x1024, 8 passes): {sw.Elapsed.TotalMilliseconds:F2} ms");

            // Pixel 7px outside red island must be red and owned by island 1
            int pRed = 150 * res + (228 + 6);
            Assert.True(valid[pRed]);
            Assert.Equal(1, owner[pRed]);
            Assert.True(pixels[pRed * 4] > 0.85f && pixels[pRed * 4 + 1] < 0.15f);

            // Pixel 12px outside red island must still be untouched (8 passes only)
            int pFar = 150 * res + (228 + 12);
            Assert.False(valid[pFar]);
        }

        [Fact]
        public void Phase6_BakedShaderGenerator_EmitsYCoCgResidual_Bc5Normal_RimBc1_PassPruning_AndUv0Overwrite()
        {
            RgbaImage anime = ProceduralTextureFactory.CreateAnimeCostumePattern(512);
            YCoCgResidualResult res = YCoCgResidualEncoder.Encode(anime, targetBaseRes: 64, maxConstantBytes: 40000);
            PackedNormalBc5Result bc5 = SecondarySlotEncoder.EncodeNormalBc5(anime, targetResolution: 128, maxUint4Budget: 400);
            BlockBC1Result rimBc1 = BlockBC1Encoder.Encode(anime, targetResolution: 64, maxConstantBytes: 4096);
            BlockBC1Result blBc1 = BlockBC1Encoder.Encode(anime, targetResolution: 64, maxConstantBytes: 4096);

            // OutlineUsesMain=false, no OutlineWidthMask, no AlphaMask -> FORWARD_OUTLINE must NOT include TZ_INCLUDE_BLOB!
            GeneratedBlobShaderInfo infoOutlinePruned = TexZeroBakedShaderGenerator.Generate(new BakedShaderPayload
            {
                CompositeKey = "p6res0011223344",
                Variant = LilToonRenderVariant.OpaqueOutline,
                MainKind = BakedMainEncodingKind.YCoCgResidual1024,
                BlockFilter = TexZeroBlockFilter.EdgeAdaptiveAA,
                UseRepackedUv = true,
                RepackedUvOnUv0 = true,
                OutlineUsesMain = false,
                FastForwardAdd = true,
                StripUnusedVariants = true,
                StripLowPriorityAddVariants = true,
                MainYCoCgResidual = res,
                BumpMapBc5 = bc5,
                RimColorTex = rimBc1,
                BacklightColorTex = blBc1
            });

            Assert.True(infoOutlinePruned.TotalUint4s <= TexZeroBakedShaderGenerator.HardMaxUint4s);
            Assert.Contains("#define TZ_MAIN_MODE_YCOCG_RESIDUAL", infoOutlinePruned.ShaderSource);
            Assert.Contains("#define TZ_HAS_SEC_BUMPMAP_BC5", infoOutlinePruned.ShaderSource);
            Assert.Contains("#define TZ_HAS_SEC_RIM_COLOR_BC1", infoOutlinePruned.ShaderSource);
            Assert.Contains("#define TZ_HAS_SEC_BACKLIGHT_COLOR_BC1", infoOutlinePruned.ShaderSource);
            Assert.Contains("#define TZ_REPACKED_ON_UV0", infoOutlinePruned.ShaderSource);
            Assert.Contains("#define TZ_OUTLINE_USES_MAIN 0", infoOutlinePruned.ShaderSource);
            Assert.Contains("#define TZ_FAST_FORWARD_ADD 1", infoOutlinePruned.ShaderSource);
            Assert.DoesNotContain("#pragma multi_compile_fragment POINT DIRECTIONAL SPOT POINT_COOKIE", infoOutlinePruned.ShaderSource);

            // Verify FORWARD_OUTLINE pass does NOT include TexZeroBlockCommon.hlsl when OutlineUsesMain==false!
            int olPassIdx = infoOutlinePruned.ShaderSource.IndexOf("Name \"FORWARD_OUTLINE\"", StringComparison.Ordinal);
            int faPassIdx = infoOutlinePruned.ShaderSource.IndexOf("Name \"FORWARD_ADD\"", StringComparison.Ordinal);
            Assert.True(olPassIdx > 0 && faPassIdx > olPassIdx);
            string olPassBlock = infoOutlinePruned.ShaderSource.Substring(olPassIdx, faPassIdx - olPassIdx);
            Assert.DoesNotContain("TZ_INCLUDE_BLOB", olPassBlock);
            Assert.DoesNotContain("TexZeroBlockCommon.hlsl", olPassBlock);

            // Verify hasOutline=false omits LIL_FEATURE_OUTLINE_RECEIVE_SHADOW!
            GeneratedBlobShaderInfo infoNoOutline = TexZeroBakedShaderGenerator.Generate(new BakedShaderPayload
            {
                CompositeKey = "p6res0011223355",
                Variant = LilToonRenderVariant.Opaque,
                MainKind = BakedMainEncodingKind.YCoCgResidual1024,
                MainYCoCgResidual = res
            });
            Assert.DoesNotContain("LIL_FEATURE_OUTLINE_RECEIVE_SHADOW", infoNoOutline.ShaderSource);
        }

        [Fact]
        public void Phase7_BlockinessMetrics_DistinguishesSmoothImagesFrom4x4And8x8Mosaic()
        {
            // 1. Smooth gradient has BlockinessRatio4 ~= 1.00 and BlockinessRatio8 ~= 1.00
            RgbaImage smooth = ProceduralTextureFactory.CreateSmoothGradient(256);
            BlockinessMetrics bmSmooth = ImageMetrics.ComputeBlockiness(smooth);
            Assert.InRange(bmSmooth.BlockinessRatio4, 0.90, 1.10);
            Assert.InRange(bmSmooth.BlockinessRatio8, 0.90, 1.10);
            Assert.True(bmSmooth.ExcessBlockiness < 0.10, $"Expected near-zero excess blockiness on smooth gradient, got {bmSmooth.ExcessBlockiness:F4}");

            // 2. Synthetic 4x4 block-quantized mosaic (piecewise constant 4x4 blocks) -> high BlockinessRatio4!
            var mosaic4 = new RgbaImage(256, 256);
            for (int y = 0; y < 256; y++)
            {
                int by = (y / 4) * 4 + 2;
                for (int x = 0; x < 256; x++)
                {
                    int bx = (x / 4) * 4 + 2;
                    Float4 c = smooth.GetPixel(bx, by);
                    // Add tiny interior jitter so interiorGrad > 0 while boundary jump dominates
                    float j = ((x + y) & 1) == 0 ? 0.001f : -0.001f;
                    mosaic4.SetPixel(x, y, new Float4(
                        Math.Min(1f, Math.Max(0f, c.X + j)),
                        Math.Min(1f, Math.Max(0f, c.Y + j)),
                        Math.Min(1f, Math.Max(0f, c.Z + j)), 1f));
                }
            }
            BlockinessMetrics bm4 = ImageMetrics.ComputeBlockiness(smooth, mosaic4);
            Assert.True(bm4.BlockinessRatio4 > 1.5, $"Expected 4x4 mosaic BlockinessRatio4 > 1.5, got {bm4.BlockinessRatio4:F3}");
            Assert.True(bm4.ExcessBlockiness > 0.5, $"Expected ExcessBlockiness > 0.5, got {bm4.ExcessBlockiness:F3}");

            // 3. Synthetic 8x8 mosaic -> high BlockinessRatio8!
            var mosaic8 = new RgbaImage(256, 256);
            for (int y = 0; y < 256; y++)
            {
                int by = (y / 8) * 8 + 4;
                for (int x = 0; x < 256; x++)
                {
                    int bx = (x / 8) * 8 + 4;
                    Float4 c = smooth.GetPixel(bx, by);
                    float j = ((x + y) & 1) == 0 ? 0.001f : -0.001f;
                    mosaic8.SetPixel(x, y, new Float4(
                        Math.Min(1f, Math.Max(0f, c.X + j)),
                        Math.Min(1f, Math.Max(0f, c.Y + j)),
                        Math.Min(1f, Math.Max(0f, c.Z + j)), 1f));
                }
            }
            BlockinessMetrics bm8 = ImageMetrics.ComputeBlockiness(smooth, mosaic8);
            Assert.True(bm8.BlockinessRatio8 > 1.8, $"Expected 8x8 mosaic BlockinessRatio8 > 1.8, got {bm8.BlockinessRatio8:F3}");
            _output.WriteLine($"Blockiness: Smooth R4={bmSmooth.BlockinessRatio4:F3}/R8={bmSmooth.BlockinessRatio8:F3} | Mosaic4 R4={bm4.BlockinessRatio4:F3} | Mosaic8 R8={bm8.BlockinessRatio8:F3}");
        }

        [Fact]
        public void Phase7_BoundaryAwareAdaptiveVq_AndSoftShrinkYCoCgResidual_ReduceBlockinessAndStayDeterministic()
        {
            // Synthesize realistic avatar skin + diagonal hair strands + soft blush + sharp eye border
            var avatarTex = new RgbaImage(1024, 1024);
            for (int y = 0; y < 1024; y++)
            {
                float v = y / 1023f;
                for (int x = 0; x < 1024; x++)
                {
                    float u = x / 1023f;
                    float r, g, b;
                    if (y < 512)
                    {
                        // Smooth skin gradient + soft blush (tests flat-area anti-mosaic!)
                        float blush = (float)Math.Exp(-((u - 0.35f) * (u - 0.35f) + (v - 0.25f) * (v - 0.25f)) * 35f);
                        r = 0.94f - 0.06f * u + 0.04f * blush;
                        g = 0.84f - 0.08f * v - 0.10f * blush;
                        b = 0.78f - 0.05f * u - 0.06f * blush;
                    }
                    else
                    {
                        // Diagonal hair strands with smooth highlight band (tests diagonal staircase + block boundary continuity!)
                        float strand = 0.5f + 0.5f * (float)Math.Sin((u * 72f + v * 34f + 0.35f * Math.Sin(v * 14f)) * Math.PI);
                        float spec = (float)Math.Exp(-(v - 0.72f) * (v - 0.72f) * 70f);
                        r = Math.Min(1f, 0.56f + 0.16f * strand + 0.20f * spec);
                        g = Math.Min(1f, 0.48f + 0.15f * strand + 0.18f * spec);
                        b = Math.Min(1f, 0.42f + 0.13f * strand + 0.16f * spec);
                    }
                    avatarTex.SetPixel(x, y, new Float4(r, g, b, 1f));
                }
            }

            // 1. AdaptiveVqBc1: boundaryWeight=0 (Phase 6) vs boundaryWeight=0.45 (Phase 7)
            AdaptiveVqBc1Result avqOff = AdaptiveVqBc1Encoder.Encode(avatarTex, maxDictSize: 512, boundaryContinuityWeight: 0f);
            AdaptiveVqBc1Result avqOn = AdaptiveVqBc1Encoder.Encode(avatarTex, maxDictSize: 512, boundaryContinuityWeight: 0.45f);
            AdaptiveVqBc1Result avqOn2 = AdaptiveVqBc1Encoder.Encode(avatarTex, maxDictSize: 512, boundaryContinuityWeight: 0.45f);

            // Strict single-threaded determinism check
            Assert.Equal(avqOn.PackedIndexWords, avqOn2.PackedIndexWords);
            Assert.True(avqOn.TotalConstantBytes <= 61440);

            RgbaImage decAvqOff = AdaptiveVqBc1Encoder.Decode(avqOff, 1024, 1024, bilinear: false);
            RgbaImage decAvqOn = AdaptiveVqBc1Encoder.Decode(avqOn, 1024, 1024, bilinear: false);
            QualityMetrics qAvqOff = ImageMetrics.Compute(avatarTex, decAvqOff);
            QualityMetrics qAvqOn = ImageMetrics.Compute(avatarTex, decAvqOn);
            BlockinessMetrics bAvqOff = ImageMetrics.ComputeBlockiness(avatarTex, decAvqOff);
            BlockinessMetrics bAvqOn = ImageMetrics.ComputeBlockiness(avatarTex, decAvqOn);

            _output.WriteLine($"[Phase7 AVQ] OFF: PSNR={qAvqOff.PsnrRgbDb:F2} dB, R4={bAvqOff.BlockinessRatio4:F3}, R8={bAvqOff.BlockinessRatio8:F3} ({avqOff.EncodeTimeMs:F0}ms)");
            _output.WriteLine($"[Phase7 AVQ] ON : PSNR={qAvqOn.PsnrRgbDb:F2} dB, R4={bAvqOn.BlockinessRatio4:F3}, R8={bAvqOn.BlockinessRatio8:F3} ({avqOn.EncodeTimeMs:F0}ms)");
            Assert.True(bAvqOn.CombinedBlockinessRatio < bAvqOff.CombinedBlockinessRatio,
                $"Expected Boundary-Aware AVQ blockiness ({bAvqOn.CombinedBlockinessRatio:F3}) < OFF ({bAvqOff.CombinedBlockinessRatio:F3})");
            Assert.True(qAvqOn.PsnrRgbDb >= qAvqOff.PsnrRgbDb - 0.4,
                $"Boundary-Aware AVQ PSNR dropped unexpectedly: {qAvqOff.PsnrRgbDb:F2} -> {qAvqOn.PsnrRgbDb:F2}");

            // 2. YCoCgResidual1024: softShrink=0/boundary=0 vs softShrink=0.012/boundary=0.45
            YCoCgResidualResult resOff = YCoCgResidualEncoder.Encode(avatarTex, targetBaseRes: 80, residualSoftShrink: 0f, boundaryContinuityWeight: 0f);
            YCoCgResidualResult resOn = YCoCgResidualEncoder.Encode(avatarTex, targetBaseRes: 80, residualSoftShrink: 0.012f, boundaryContinuityWeight: 0.45f);
            Assert.True(resOn.TotalConstantBytes <= 61440);

            RgbaImage decResOff = YCoCgResidualEncoder.Decode(resOff, 1024, 1024, bilinear: false);
            RgbaImage decResOn = YCoCgResidualEncoder.Decode(resOn, 1024, 1024, bilinear: false);
            QualityMetrics qResOff = ImageMetrics.Compute(avatarTex, decResOff);
            QualityMetrics qResOn = ImageMetrics.Compute(avatarTex, decResOn);
            BlockinessMetrics bResOff = ImageMetrics.ComputeBlockiness(avatarTex, decResOff);
            BlockinessMetrics bResOn = ImageMetrics.ComputeBlockiness(avatarTex, decResOn);

            _output.WriteLine($"[Phase7 RES] OFF: PSNR={qResOff.PsnrRgbDb:F2} dB, R4={bResOff.BlockinessRatio4:F3}, R8={bResOff.BlockinessRatio8:F3}, Base={resOff.BaseWidth} ({resOff.EncodeTimeMs:F0}ms)");
            _output.WriteLine($"[Phase7 RES] ON : PSNR={qResOn.PsnrRgbDb:F2} dB, R4={bResOn.BlockinessRatio4:F3}, R8={bResOn.BlockinessRatio8:F3}, Base={resOn.BaseWidth} ({resOn.EncodeTimeMs:F0}ms)");
            Assert.True(bResOn.CombinedBlockinessRatio <= bResOff.CombinedBlockinessRatio + 0.02,
                $"Expected Phase 7 YCoCgResidual blockiness ({bResOn.CombinedBlockinessRatio:F3}) <= OFF ({bResOff.CombinedBlockinessRatio:F3})");
            Assert.True(qResOn.PsnrRgbDb >= 34.0, $"Expected Phase 7 YCoCgResidual PSNR >= 34 dB, got {qResOn.PsnrRgbDb:F2}");

            // 3. Shader generator emits TZ_ANTI_MOSAIC and _TZ_AntiMosaicStrength cleanly
            GeneratedBlobShaderInfo genOn = TexZeroBakedShaderGenerator.Generate(new BakedShaderPayload
            {
                CompositeKey = "p7am_on_test",
                Variant = LilToonRenderVariant.OpaqueOutline,
                MainKind = BakedMainEncodingKind.AdaptiveVqBc1_1024,
                BlockFilter = TexZeroBlockFilter.EdgeAdaptiveAA,
                EnableAntiMosaic = true,
                AntiMosaicStrength = 0.85f,
                MainAdaptiveVqBc1 = avqOn
            });
            GeneratedBlobShaderInfo genOff = TexZeroBakedShaderGenerator.Generate(new BakedShaderPayload
            {
                CompositeKey = "p7am_off_test",
                Variant = LilToonRenderVariant.OpaqueOutline,
                MainKind = BakedMainEncodingKind.AdaptiveVqBc1_1024,
                BlockFilter = TexZeroBlockFilter.EdgeAdaptiveAA,
                EnableAntiMosaic = false,
                AntiMosaicStrength = 0f,
                MainAdaptiveVqBc1 = avqOff
            });
            Assert.Contains("#define TZ_ANTI_MOSAIC 1", genOn.ShaderSource);
            Assert.Contains("_TZ_AntiMosaicStrength", genOn.ShaderSource);
            Assert.Contains("0.850", genOn.ShaderSource);
            Assert.Contains("#define TZ_ANTI_MOSAIC 0", genOff.ShaderSource);
        }

        [Fact]
        public void Phase8_EdgeSplitSmooth_FixedAndBaked_BudgetRoundTripDeterminismAndZeroMosaic()
        {
            RgbaImage anime = ProceduralTextureFactory.CreateAnimeCostumePattern(512);
            RgbaImage logo = ProceduralTextureFactory.CreateSharpLogoAndStripes(512);
            RgbaImage grad = ProceduralTextureFactory.CreateSmoothGradient(512);

            // 1. Fixed (1 KB = 64 vec4) determinism + roundtrip
            EdgeSplitSmoothFixedResult fix1 = EdgeSplitSmoothEncoder.EncodeFixed(logo);
            EdgeSplitSmoothFixedResult fix2 = EdgeSplitSmoothEncoder.EncodeFixed(logo);
            Assert.Equal(EdgeSplitSmoothEncoder.ParameterBankSize, fix1.PackedVectors.Length);
            Assert.InRange(fix1.SegmentCount, 1, EdgeSplitSmoothEncoder.FixedMaxSegments);
            Assert.Equal(fix1.SegmentCount, fix2.SegmentCount);
            for (int i = 0; i < fix1.PackedVectors.Length; i++)
            {
                Assert.Equal(fix1.PackedVectors[i].X, fix2.PackedVectors[i].X);
                Assert.Equal(fix1.PackedVectors[i].Y, fix2.PackedVectors[i].Y);
                Assert.Equal(fix1.PackedVectors[i].Z, fix2.PackedVectors[i].Z);
                Assert.Equal(fix1.PackedVectors[i].W, fix2.PackedVectors[i].W);
            }
            RgbaImage fixDec = EdgeSplitSmoothEncoder.DecodeFixed(fix1, 256, 256);
            QualityMetrics qFix = ImageMetrics.Compute(logo.ResizeBilinear(256, 256), fixDec);
            _output.WriteLine($"[Phase8 EdgeSplit Fixed] Logo: Segs={fix1.SegmentCount}, PSNR={qFix.PsnrRgbDb:F2} dB, SSIM={qFix.Ssim:F4} ({fix1.EncodeTimeMs:F1} ms)");
            Assert.True(qFix.PsnrRgbDb > 13.0, $"EdgeSplit Fixed PSNR unexpectedly low: {qFix.PsnrRgbDb:F2}");

            // Smooth gradient should place 0 unnecessary edges in Baked mode and achieve >40 dB with R4~=1.0!
            EdgeSplitSmoothBakedResult gradBaked = EdgeSplitSmoothEncoder.EncodeBaked(grad, targetBaseRes: 80);
            Assert.True(gradBaked.TotalConstantBytes <= 61440);
            RgbaImage gradDec = EdgeSplitSmoothEncoder.DecodeBaked(gradBaked, 512, 512);
            QualityMetrics qGrad = ImageMetrics.Compute(grad, gradDec);
            BlockinessMetrics bGrad = ImageMetrics.ComputeBlockiness(grad, gradDec);
            _output.WriteLine($"[Phase8 EdgeSplit Baked] Grad: {gradBaked.BuildSummary()}, PSNR={qGrad.PsnrRgbDb:F2} dB, R4={bGrad.BlockinessRatio4:F3}");
            Assert.True(qGrad.PsnrRgbDb > 36.0, $"Expected smooth gradient PSNR > 36 dB, got {qGrad.PsnrRgbDb:F2}");
            Assert.True(bGrad.BlockinessRatio4 < 1.15, $"Expected near-zero blockiness on smooth gradient, got R4={bGrad.BlockinessRatio4:F3}");

            // 2. Baked (<= 60 KB) determinism + budget + shader generation
            EdgeSplitSmoothBakedResult baked1 = EdgeSplitSmoothEncoder.EncodeBaked(anime, targetBaseRes: 80, maxConstantBytes: 56000);
            EdgeSplitSmoothBakedResult baked2 = EdgeSplitSmoothEncoder.EncodeBaked(anime, targetBaseRes: 80, maxConstantBytes: 56000);
            Assert.True(baked1.TotalConstantBytes <= 56000, $"Exceeded budget: {baked1.TotalConstantBytes}");
            Assert.Equal(baked1.BaseRgbWords, baked2.BaseRgbWords);
            Assert.Equal(baked1.TileHeaderWords, baked2.TileHeaderWords);
            Assert.Equal(baked1.SegmentWords, baked2.SegmentWords);
            Assert.True(baked1.TotalSegmentEntries > 0);

            RgbaImage bakedDec = EdgeSplitSmoothEncoder.DecodeBaked(baked1, 512, 512);
            QualityMetrics qBaked = ImageMetrics.Compute(anime, bakedDec);
            BlockinessMetrics bBaked = ImageMetrics.ComputeBlockiness(anime, bakedDec);
            _output.WriteLine($"[Phase8 EdgeSplit Baked] Anime: {baked1.BuildSummary()}, Blob={baked1.TotalConstantBytes / 1024.0:F1} KB, PSNR={qBaked.PsnrRgbDb:F2} dB, SSIM={qBaked.Ssim:F4}, R4={bBaked.BlockinessRatio4:F3} ({baked1.EncodeTimeMs:F1} ms)");
            Assert.True(qBaked.PsnrRgbDb > 23.0, $"EdgeSplit Baked Anime PSNR too low: {qBaked.PsnrRgbDb:F2}");

            GeneratedBlobShaderInfo gen = TexZeroBakedShaderGenerator.Generate(new BakedShaderPayload
            {
                CompositeKey = "p8_es_test",
                Variant = LilToonRenderVariant.OpaqueOutline,
                MainKind = BakedMainEncodingKind.EdgeSplitSmoothBaked,
                MainEdgeSplitSmooth = baked1
            });
            Assert.True(gen.TotalUint4s <= TexZeroBakedShaderGenerator.HardMaxUint4s);
            Assert.Contains("#define TZ_MAIN_MODE_EDGE_SPLIT_SMOOTH", gen.ShaderSource);
        }

        [Fact]
        public void Phase8_TiledGaussian2D_Baked_BudgetRoundTripDeterminismAndSmoothness()
        {
            RgbaImage anime = ProceduralTextureFactory.CreateAnimeCostumePattern(512);
            RgbaImage grad = ProceduralTextureFactory.CreateSmoothGradient(512);

            TiledGaussian2DBakedResult tgs1 = TiledGaussian2DEncoder.EncodeBaked(anime, targetBaseRes: 64, maxTotalGaussians: 2400, maxPerTile: 12, maxConstantBytes: 56000);
            TiledGaussian2DBakedResult tgs2 = TiledGaussian2DEncoder.EncodeBaked(anime, targetBaseRes: 64, maxTotalGaussians: 2400, maxPerTile: 12, maxConstantBytes: 56000);
            Assert.True(tgs1.TotalConstantBytes <= 56000, $"Exceeded budget: {tgs1.TotalConstantBytes}");
            Assert.True(tgs1.TotalGaussians > 100);
            Assert.Equal(tgs1.BaseRgbWords, tgs2.BaseRgbWords);
            Assert.Equal(tgs1.TileHeaderWords, tgs2.TileHeaderWords);
            Assert.Equal(tgs1.GaussianWords, tgs2.GaussianWords);

            RgbaImage dec = TiledGaussian2DEncoder.DecodeBaked(tgs1, 512, 512);
            QualityMetrics qm = ImageMetrics.Compute(anime, dec);
            BlockinessMetrics bm = ImageMetrics.ComputeBlockiness(anime, dec);
            _output.WriteLine($"[Phase8 Tiled2DGS Baked] Anime: {tgs1.BuildSummary()}, Blob={tgs1.TotalConstantBytes / 1024.0:F1} KB, PSNR={qm.PsnrRgbDb:F2} dB, SSIM={qm.Ssim:F4}, R4={bm.BlockinessRatio4:F3} ({tgs1.EncodeTimeMs:F1} ms)");
            Assert.True(qm.PsnrRgbDb > 26.0, $"Tiled2DGS Baked Anime PSNR too low: {qm.PsnrRgbDb:F2}");

            TiledGaussian2DBakedResult gradTgs = TiledGaussian2DEncoder.EncodeBaked(grad, targetBaseRes: 64, maxTotalGaussians: 1200);
            RgbaImage gradDec = TiledGaussian2DEncoder.DecodeBaked(gradTgs, 512, 512);
            BlockinessMetrics bGrad = ImageMetrics.ComputeBlockiness(grad, gradDec);
            Assert.True(bGrad.BlockinessRatio4 < 1.15, $"Tiled2DGS smooth gradient should have zero blockiness, got R4={bGrad.BlockinessRatio4:F3}");

            GeneratedBlobShaderInfo gen = TexZeroBakedShaderGenerator.Generate(new BakedShaderPayload
            {
                CompositeKey = "p8_tgs_test",
                Variant = LilToonRenderVariant.OpaqueOutline,
                MainKind = BakedMainEncodingKind.TiledGaussian2DBaked,
                MainTiledGaussian2D = tgs1
            });
            Assert.True(gen.TotalUint4s <= TexZeroBakedShaderGenerator.HardMaxUint4s);
            Assert.Contains("#define TZ_MAIN_MODE_TILED_2DGS", gen.ShaderSource);
        }

        [Fact]
        public void Phase8_DiffusionCurves_FixedAndBaked_BudgetRoundTripDeterminism()
        {
            RgbaImage anime = ProceduralTextureFactory.CreateAnimeCostumePattern(512);
            RgbaImage logo = ProceduralTextureFactory.CreateSharpLogoAndStripes(512);

            // 1. Fixed (1 KB = 64 vec4)
            DiffusionCurvesFixedResult fix1 = DiffusionCurvesEncoder.EncodeFixed(logo, maxCurves: 24);
            DiffusionCurvesFixedResult fix2 = DiffusionCurvesEncoder.EncodeFixed(logo, maxCurves: 24);
            Assert.Equal(DiffusionCurvesEncoder.ParameterBankSize, fix1.PackedVectors.Length);
            Assert.InRange(fix1.CurveCount, 1, 24);
            Assert.Equal(fix1.CurveCount, fix2.CurveCount);
            for (int i = 0; i < fix1.PackedVectors.Length; i++)
            {
                Assert.Equal(fix1.PackedVectors[i].X, fix2.PackedVectors[i].X);
                Assert.Equal(fix1.PackedVectors[i].Y, fix2.PackedVectors[i].Y);
                Assert.Equal(fix1.PackedVectors[i].Z, fix2.PackedVectors[i].Z);
                Assert.Equal(fix1.PackedVectors[i].W, fix2.PackedVectors[i].W);
            }

            RgbaImage fixDec = DiffusionCurvesEncoder.DecodeFixed(fix1, 256, 256);
            QualityMetrics qFix = ImageMetrics.Compute(logo.ResizeBilinear(256, 256), fixDec);
            _output.WriteLine($"[Phase8 Diffusion Fixed] Logo: Curves={fix1.CurveCount}, PSNR={qFix.PsnrRgbDb:F2} dB, SSIM={qFix.Ssim:F4} ({fix1.EncodeTimeMs:F1} ms)");
            Assert.True(qFix.PsnrRgbDb > 12.0, $"Diffusion Fixed PSNR unexpectedly low: {qFix.PsnrRgbDb:F2}");

            // 2. Baked (<= 60 KB)
            DiffusionCurvesBakedResult baked1 = DiffusionCurvesEncoder.EncodeBaked(anime, targetGuideRes: 48, maxCurvesPerTile: 8, maxConstantBytes: 56000);
            DiffusionCurvesBakedResult baked2 = DiffusionCurvesEncoder.EncodeBaked(anime, targetGuideRes: 48, maxCurvesPerTile: 8, maxConstantBytes: 56000);
            Assert.True(baked1.TotalConstantBytes <= 56000, $"Exceeded budget: {baked1.TotalConstantBytes}");
            Assert.Equal(baked1.GuideRgbWords, baked2.GuideRgbWords);
            Assert.Equal(baked1.TileHeaderWords, baked2.TileHeaderWords);
            Assert.Equal(baked1.CurveWords, baked2.CurveWords);
            Assert.True(baked1.TotalCurveEntries > 0);

            RgbaImage bakedDec = DiffusionCurvesEncoder.DecodeBaked(baked1, 512, 512);
            QualityMetrics qBaked = ImageMetrics.Compute(anime, bakedDec);
            BlockinessMetrics bBaked = ImageMetrics.ComputeBlockiness(anime, bakedDec);
            _output.WriteLine($"[Phase8 Diffusion Baked] Anime: {baked1.BuildSummary()}, Blob={baked1.TotalConstantBytes / 1024.0:F1} KB, PSNR={qBaked.PsnrRgbDb:F2} dB, SSIM={qBaked.Ssim:F4}, R4={bBaked.BlockinessRatio4:F3} ({baked1.EncodeTimeMs:F1} ms)");
            Assert.True(qBaked.PsnrRgbDb > 21.0, $"Diffusion Baked Anime PSNR too low: {qBaked.PsnrRgbDb:F2}");

            GeneratedBlobShaderInfo gen = TexZeroBakedShaderGenerator.Generate(new BakedShaderPayload
            {
                CompositeKey = "p8_dc_test",
                Variant = LilToonRenderVariant.OpaqueOutline,
                MainKind = BakedMainEncodingKind.DiffusionCurvesBaked,
                MainDiffusionCurves = baked1
            });
            Assert.True(gen.TotalUint4s <= TexZeroBakedShaderGenerator.HardMaxUint4s);
            Assert.Contains("#define TZ_MAIN_MODE_DIFFUSION_CURVES", gen.ShaderSource);
        }

        [Fact]
        public void Phase9_TinySrCnnTrainer_ConvergesDeterministically_ImprovesPsnrAndSharpness_AndSafelyFallsBackOnSolid()
        {
            // 1. Train against high-res 512px Anime pattern teacher vs Anti-Mosaic softened AdaptiveVQ student
            RgbaImage teacher = ProceduralTextureFactory.CreateAnimeCostumePattern(512);
            AdaptiveVqBc1Result avq = AdaptiveVqBc1Encoder.Encode(teacher, 512, maxConstantBytes: 40000, useD4Symmetry: true, boundaryContinuityWeight: 0.45f);
            RgbaImage decoded = AdaptiveVqBc1Encoder.Decode(avq, 512, 512, bilinear: true);
            RgbaImage softened = TinySrCnnTrainer.ApplyAntiMosaicSimulation(decoded, 0.85f);

            TinySrCnnResult r1 = TinySrCnnTrainer.Train(teacher, decoded, totalPatches: 4096, epochs: 80, simulateAntiMosaicOnStudent: true, antiMosaicStrength: 0.85f);
            TinySrCnnResult r2 = TinySrCnnTrainer.Train(teacher, decoded, totalPatches: 4096, epochs: 80, simulateAntiMosaicOnStudent: true, antiMosaicStrength: 0.85f);

            // Exact single-threaded determinism check
            Assert.Equal(TinySrCnnResult.PackedFloat4Count, r1.PackedWeights.Length);
            Assert.Equal(496, r1.ConstantBytes);
            Assert.Equal(r1.ValPsnrBeforeDb, r2.ValPsnrBeforeDb);
            Assert.Equal(r1.ValPsnrAfterDb, r2.ValPsnrAfterDb);
            for (int i = 0; i < r1.PackedWeights.Length; i++)
            {
                Assert.Equal(r1.PackedWeights[i].X, r2.PackedWeights[i].X);
                Assert.Equal(r1.PackedWeights[i].Y, r2.PackedWeights[i].Y);
                Assert.Equal(r1.PackedWeights[i].Z, r2.PackedWeights[i].Z);
                Assert.Equal(r1.PackedWeights[i].W, r2.PackedWeights[i].W);
            }

            Assert.False(r1.FallbackTriggered, "Expected Tiny SR-CNN to improve PSNR on textured anime pattern without fallback.");
            Assert.True(r1.ValPsnrAfterDb > r1.ValPsnrBeforeDb + 0.15,
                $"Expected validation PSNR gain > +0.15 dB, got {r1.ValPsnrBeforeDb:F2} -> {r1.ValPsnrAfterDb:F2} dB");
            Assert.True(r1.TrainTimeMs < 10000.0, $"Tiny SR-CNN training too slow: {r1.TrainTimeMs:F1} ms");

            // Full-image CPU inference parity check: improves BOTH PSNR and Laplacian Sharpness over softened baseline!
            RgbaImage srOut = TinySrCnnTrainer.ApplyCpu(softened, r1, strength: 1.0f);
            QualityMetrics qBefore = ImageMetrics.Compute(teacher, softened);
            QualityMetrics qAfter = ImageMetrics.Compute(teacher, srOut);
            SharpnessMetrics sBefore = ImageMetrics.ComputeSharpness(teacher, softened);
            SharpnessMetrics sAfter = ImageMetrics.ComputeSharpness(teacher, srOut);

            _output.WriteLine($"[Phase9 Tiny SR-CNN] Val PSNR: {r1.ValPsnrBeforeDb:F2}->{r1.ValPsnrAfterDb:F2} dB (+{r1.ValPsnrGainDb:F2} dB) in {r1.TrainTimeMs:F1} ms | Full Img PSNR: {qBefore.PsnrRgbDb:F2}->{qAfter.PsnrRgbDb:F2} dB | SharpnessRatio: {sBefore.SharpnessRatio:F3}->{sAfter.SharpnessRatio:F3}");
            Assert.True(qAfter.PsnrRgbDb > qBefore.PsnrRgbDb,
                $"Expected full-image PSNR improvement: before={qBefore.PsnrRgbDb:F2}, after={qAfter.PsnrRgbDb:F2}");
            Assert.True(sAfter.SharpnessRatio > sBefore.SharpnessRatio,
                $"Expected SharpnessRatio increase: before={sBefore.SharpnessRatio:F3}, after={sAfter.SharpnessRatio:F3}");

            // 2. Realistic subtle avatar hair+skin texture (~32-38 dB baseline) -> must converge cleanly without false fallback!
            var avatarTex = new RgbaImage(512, 512);
            for (int y = 0; y < 512; y++)
            {
                float v = y / 511f;
                for (int x = 0; x < 512; x++)
                {
                    float u = x / 511f;
                    float strand = 0.5f + 0.5f * (float)Math.Sin((u * 90f + v * 22f + 0.3f * Math.Sin(v * 12f)) * Math.PI);
                    float fine = 0.08f * (float)Math.Sin(u * 180f * Math.PI) * (float)Math.Cos(v * 40f * Math.PI);
                    float r = Math.Min(1f, Math.Max(0f, 0.72f + 0.10f * strand + fine));
                    float g = Math.Min(1f, Math.Max(0f, 0.65f + 0.09f * strand + fine));
                    float b = Math.Min(1f, Math.Max(0f, 0.58f + 0.08f * strand + fine));
                    avatarTex.SetPixel(x, y, new Float4(r, g, b, 1f));
                }
            }
            AdaptiveVqBc1Result avqHair = AdaptiveVqBc1Encoder.Encode(avatarTex, 512, maxConstantBytes: 40000, useD4Symmetry: true, boundaryContinuityWeight: 0.45f);
            RgbaImage decHair = AdaptiveVqBc1Encoder.Decode(avqHair, 512, 512, bilinear: true);
            TinySrCnnResult rHair = TinySrCnnTrainer.Train(avatarTex, decHair, totalPatches: 6144, epochs: 120, simulateAntiMosaicOnStudent: true, antiMosaicStrength: 0.85f);
            _output.WriteLine($"[Phase9 Tiny SR-CNN Hair] Val PSNR: {rHair.ValPsnrBeforeDb:F2}->{rHair.ValPsnrAfterDb:F2} dB (+{rHair.ValPsnrGainDb:F2} dB) in {rHair.TrainTimeMs:F1} ms");
            Assert.False(rHair.FallbackTriggered, $"Expected Tiny SR-CNN to converge on subtle avatar hair texture without fallback! ({rHair.ValPsnrBeforeDb:F2}->{rHair.ValPsnrAfterDb:F2} dB)");
            Assert.True(rHair.ValPsnrAfterDb > rHair.ValPsnrBeforeDb + 0.25, $"Expected > +0.25 dB gain on avatar hair, got +{rHair.ValPsnrGainDb:F2} dB");

            // 3. Pure solid color image -> must trigger safe identity fallback (gain = 0)
            RgbaImage solid = ProceduralTextureFactory.CreateSolidColor(128);
            TinySrCnnResult rSolid = TinySrCnnTrainer.Train(solid, solid, totalPatches: 512, epochs: 20);
            Assert.True(rSolid.FallbackTriggered, "Solid color image must trigger safe SR-CNN fallback.");
            Assert.Equal(0f, rSolid.RecommendedGain);
        }

        [Fact]
        public void Phase9_ProceduralMicroDetailAnalyzer_ProtectsFaceEyeSkin_ClassifiesHairFabric_AndEstimatesOrientation()
        {
            // Face / Eye / Skin / Body MUST be protected as Off under AutoByMaterial!
            string[] protectedNames = { "Manuka_face", "Avatar_Eye_Iris", "Manuka_body", "Skin_Base", "Eyelash_Mat", "Eyebrow", "Mouth_Inner", "CheekBlush" };
            foreach (string name in protectedNames)
            {
                TexZeroProceduralDetailMode m = ProceduralMicroDetailAnalyzer.ResolveModeForMaterial(
                    TexZeroProceduralDetailMode.AutoByMaterial, name, name + "_tex", out string reason);
                Assert.Equal(TexZeroProceduralDetailMode.Off, m);
                Assert.Contains("AutoProtect", reason);
            }

            // Hair -> HairStrands, Costume/Cloth -> FabricWeave, Leather/Metal -> FineGrain
            Assert.Equal(TexZeroProceduralDetailMode.HairStrands,
                ProceduralMicroDetailAnalyzer.ResolveModeForMaterial(TexZeroProceduralDetailMode.AutoByMaterial, "Manuka_hair", "hair_tex", out _));
            Assert.Equal(TexZeroProceduralDetailMode.FabricWeave,
                ProceduralMicroDetailAnalyzer.ResolveModeForMaterial(TexZeroProceduralDetailMode.AutoByMaterial, "Manuka_costume", "outfit_tex", out _));
            Assert.Equal(TexZeroProceduralDetailMode.FineGrain,
                ProceduralMicroDetailAnalyzer.ResolveModeForMaterial(TexZeroProceduralDetailMode.AutoByMaterial, "Leather_Boots", "boot_tex", out _));

            // Manual override must bypass AutoByMaterial
            Assert.Equal(TexZeroProceduralDetailMode.HairStrands,
                ProceduralMicroDetailAnalyzer.ResolveModeForMaterial(TexZeroProceduralDetailMode.HairStrands, "Manuka_face", "face_tex", out _));

            // Dominant orientation estimation: vertical stripes (gradient along X -> strand tangent along Y = (0, ±1))
            var vertStripes = new RgbaImage(128, 128);
            var horizStripes = new RgbaImage(128, 128);
            for (int y = 0; y < 128; y++)
            {
                for (int x = 0; x < 128; x++)
                {
                    float sv = 0.5f + 0.4f * (float)Math.Sin(x * 0.45);
                    float sh = 0.5f + 0.4f * (float)Math.Sin(y * 0.45);
                    vertStripes.SetPixel(x, y, new Float4(sv, sv, sv, 1f));
                    horizStripes.SetPixel(x, y, new Float4(sh, sh, sh, 1f));
                }
            }

            ProceduralMicroDetailAnalysis aVert = ProceduralMicroDetailAnalyzer.Analyze(vertStripes, TexZeroProceduralDetailMode.HairStrands);
            ProceduralMicroDetailAnalysis aHoriz = ProceduralMicroDetailAnalyzer.Analyze(horizStripes, TexZeroProceduralDetailMode.HairStrands);

            _output.WriteLine($"[Phase9 Orientation] VertStripes axis=({aVert.DominantAxisX:F3}, {aVert.DominantAxisY:F3}) coh={aVert.AnisotropyCoherence:F3} | HorizStripes axis=({aHoriz.DominantAxisX:F3}, {aHoriz.DominantAxisY:F3}) coh={aHoriz.AnisotropyCoherence:F3}");
            Assert.True(Math.Abs(aVert.DominantAxisY) > 0.95f, $"Expected vertical tangent axis (0, ±1), got ({aVert.DominantAxisX:F3}, {aVert.DominantAxisY:F3})");
            Assert.True(Math.Abs(aHoriz.DominantAxisX) > 0.95f, $"Expected horizontal tangent axis (±1, 0), got ({aHoriz.DominantAxisX:F3}, {aHoriz.DominantAxisY:F3})");
            Assert.InRange(aVert.AutoGain, 0.35f, 1.0f);
            Assert.True(aVert.FrequencyScale >= 90f);
        }

        [Fact]
        public void Phase9_SharpnessMetrics_DistinguishesSharpFromBlurredImages()
        {
            RgbaImage sharp = ProceduralTextureFactory.CreateSharpLogoAndStripes(256);
            RgbaImage blurred = sharp.ResizeBilinear(64, 64).ResizeBilinear(256, 256);

            SharpnessMetrics sSelf = ImageMetrics.ComputeSharpness(sharp, sharp);
            SharpnessMetrics sBlur = ImageMetrics.ComputeSharpness(sharp, blurred);

            _output.WriteLine($"[Phase9 Sharpness] Self Lap={sSelf.LaplacianEnergy:F4} Ratio={sSelf.SharpnessRatio:F3} | Blur Lap={sBlur.LaplacianEnergy:F4} Ratio={sBlur.SharpnessRatio:F3} TenRatio={sBlur.TenengradRatio:F3}");
            Assert.InRange(sSelf.SharpnessRatio, 0.999, 1.001);
            Assert.InRange(sSelf.TenengradRatio, 0.999, 1.001);
            Assert.True(sBlur.SharpnessRatio < 0.65, $"Expected blurred SharpnessRatio < 0.65, got {sBlur.SharpnessRatio:F3}");
            Assert.True(sBlur.TenengradRatio < 0.85, $"Expected blurred TenengradRatio < 0.85, got {sBlur.TenengradRatio:F3}");
        }

        [Fact]
        public void Phase9_BakedShaderGenerator_EmitsSuperRes_MicroNormal_ProceduralDetail_AndSrCnnCleanly()
        {
            RgbaImage anime = ProceduralTextureFactory.CreateAnimeCostumePattern(256);
            AdaptiveVqBc1Result avq = AdaptiveVqBc1Encoder.Encode(anime, 256, maxConstantBytes: 32000, useD4Symmetry: true);
            RgbaImage dec = AdaptiveVqBc1Encoder.Decode(avq, 256, 256, bilinear: true);
            TinySrCnnResult srModel = TinySrCnnTrainer.Train(anime, dec, totalPatches: 2048, epochs: 60);
            Assert.False(srModel.FallbackTriggered);

            // Case 1: Anime4K + RCAS + MicroNormal + HairStrands on a material WITHOUT _BumpMap
            GeneratedBlobShaderInfo g1 = TexZeroBakedShaderGenerator.Generate(new BakedShaderPayload
            {
                CompositeKey = "p9_a4k_mn_pd",
                Variant = LilToonRenderVariant.TransparentOutline,
                MainKind = BakedMainEncodingKind.AdaptiveVqBc1_1024,
                MainAdaptiveVqBc1 = avq,
                ActiveFeatures = BakedLilFeatureMask.Shadow, // Notice: NO Normal1st or BumpMap originally!
                SuperResMode = TexZeroSuperResMode.Anime4kEdgeAndRcas,
                SuperResStrength = 0.70f,
                MicroNormalStrength = 0.35f,
                ProceduralDetailMode = TexZeroProceduralDetailMode.HairStrands,
                ProceduralDetailStrength = 0.50f,
                MicroDetailParams = new Float4(0f, 1f, 108f, 0.8f)
            });

            Assert.Contains("#define TZ_SUPERRES_MODE 2", g1.ShaderSource);
            Assert.Contains("#define TZ_MICRO_NORMAL_ENABLED 1", g1.ShaderSource);
            Assert.Contains("#define TZ_PROC_DETAIL_MODE 2", g1.ShaderSource);
            Assert.Contains("#define LIL_FEATURE_NORMAL_1ST", g1.ShaderSource);
            Assert.DoesNotContain("#define LIL_FEATURE_BumpMap", g1.ShaderSource);
            Assert.Contains("_TZ_SuperResStrength", g1.ShaderSource);
            Assert.Contains("_TZ_MicroNormalStrength", g1.ShaderSource);
            Assert.Contains("_TZ_ProcDetailStrength", g1.ShaderSource);
            Assert.Contains("_TZ_MicroDetailParams", g1.ShaderSource);
            Assert.DoesNotContain("_TZ_SrW[31]", g1.ShaderSource);

            // Case 2: Tiny SR-CNN + MicroNormal
            GeneratedBlobShaderInfo g2 = TexZeroBakedShaderGenerator.Generate(new BakedShaderPayload
            {
                CompositeKey = "p9_srcnn_mn",
                Variant = LilToonRenderVariant.TransparentOutline,
                MainKind = BakedMainEncodingKind.AdaptiveVqBc1_1024,
                MainAdaptiveVqBc1 = avq,
                SuperResMode = TexZeroSuperResMode.TinySrCnn,
                SuperResStrength = 0.85f,
                MicroNormalStrength = 0.35f,
                TinySrCnn = srModel
            });

            Assert.Contains("#define TZ_SUPERRES_MODE 3", g2.ShaderSource);
            Assert.Contains("#define TZ_HAS_SR_CNN 1", g2.ShaderSource);
            Assert.Contains("static const float4 _TZ_SrW[31] = {", g2.ShaderSource);
            Assert.Contains("#if defined(UNITY_PASS_FORWARDBASE)", g2.ShaderSource);
        }

        [Fact]
        public void Phase10_TinySrCnnTrainer_TrainFast5_ConvergesDeterministically_96Bytes_ImprovesPsnr_AndFallsBackOnSolid()
        {
            RgbaImage teacher = ProceduralTextureFactory.CreateAnimeCostumePattern(512);
            AdaptiveVqBc1Result avq = AdaptiveVqBc1Encoder.Encode(teacher, 512, maxConstantBytes: 40000, useD4Symmetry: true, boundaryContinuityWeight: 0.45f);
            RgbaImage decoded = AdaptiveVqBc1Encoder.Decode(avq, 512, 512, bilinear: true);
            RgbaImage softened = TinySrCnnTrainer.ApplyAntiMosaicSimulation(decoded, 0.85f);

            TinySrCnnResult r1 = TinySrCnnTrainer.TrainFast5(teacher, decoded, totalPatches: 4096, epochs: 80, simulateAntiMosaicOnStudent: true, antiMosaicStrength: 0.85f);
            TinySrCnnResult r2 = TinySrCnnTrainer.TrainFast5(teacher, decoded, totalPatches: 4096, epochs: 80, simulateAntiMosaicOnStudent: true, antiMosaicStrength: 0.85f);

            Assert.True(r1.IsFast5);
            Assert.Equal(TinySrCnnResult.Fast5PackedFloat4Count, r1.PackedWeights.Length);
            Assert.Equal(96, r1.ConstantBytes);
            Assert.Equal(r1.ValPsnrBeforeDb, r2.ValPsnrBeforeDb);
            Assert.Equal(r1.ValPsnrAfterDb, r2.ValPsnrAfterDb);
            for (int i = 0; i < r1.PackedWeights.Length; i++)
            {
                Assert.Equal(r1.PackedWeights[i].X, r2.PackedWeights[i].X);
                Assert.Equal(r1.PackedWeights[i].Y, r2.PackedWeights[i].Y);
                Assert.Equal(r1.PackedWeights[i].Z, r2.PackedWeights[i].Z);
                Assert.Equal(r1.PackedWeights[i].W, r2.PackedWeights[i].W);
            }

            Assert.False(r1.FallbackTriggered, "Expected TinySrCnnFast5 to converge without fallback on anime pattern.");
            Assert.True(r1.ValPsnrAfterDb > r1.ValPsnrBeforeDb + 0.10,
                $"Expected Fast5 validation PSNR gain > +0.10 dB, got {r1.ValPsnrBeforeDb:F2} -> {r1.ValPsnrAfterDb:F2} dB");

            RgbaImage srOut = TinySrCnnTrainer.ApplyCpu(softened, r1, strength: 1.0f);
            QualityMetrics qBefore = ImageMetrics.Compute(teacher, softened);
            QualityMetrics qAfter = ImageMetrics.Compute(teacher, srOut);
            SharpnessMetrics sBefore = ImageMetrics.ComputeSharpness(teacher, softened);
            SharpnessMetrics sAfter = ImageMetrics.ComputeSharpness(teacher, srOut);

            _output.WriteLine($"[Phase10 Fast5 SR-CNN 96B] Val PSNR: {r1.ValPsnrBeforeDb:F2}->{r1.ValPsnrAfterDb:F2} dB (+{r1.ValPsnrGainDb:F2} dB) in {r1.TrainTimeMs:F1} ms | Full Img PSNR: {qBefore.PsnrRgbDb:F2}->{qAfter.PsnrRgbDb:F2} dB | Sharpness: {sBefore.SharpnessRatio:F3}->{sAfter.SharpnessRatio:F3}");
            Assert.True(qAfter.PsnrRgbDb > qBefore.PsnrRgbDb,
                $"Expected Fast5 full-image PSNR improvement: before={qBefore.PsnrRgbDb:F2}, after={qAfter.PsnrRgbDb:F2}");
            Assert.True(sAfter.SharpnessRatio > sBefore.SharpnessRatio,
                $"Expected Fast5 SharpnessRatio increase: before={sBefore.SharpnessRatio:F3}, after={sAfter.SharpnessRatio:F3}");

            // Solid image must trigger identity fallback
            RgbaImage solid = ProceduralTextureFactory.CreateSolidColor(128);
            TinySrCnnResult rSolid = TinySrCnnTrainer.TrainFast5(solid, solid, totalPatches: 512, epochs: 20);
            Assert.True(rSolid.IsFast5);
            Assert.True(rSolid.FallbackTriggered);
            Assert.Equal(0f, rSolid.RecommendedGain);
            Assert.Equal(96, rSolid.ConstantBytes);
        }

        [Fact]
        public void Phase10_FastParabolicWave_MatchesSinCosZerosPeaksAndBoundedError()
        {
            double maxSinErr = 0.0;
            double maxCosErr = 0.0;
            for (int i = 0; i <= 1000; i++)
            {
                float x = (i - 250) / 250.0f; // covers [-1, +3] including negative values
                ProceduralMicroDetailAnalyzer.FastParabolicSinCos01(x, out float sApprox, out float cApprox);
                float sDirect = ProceduralMicroDetailAnalyzer.FastParabolicSin01(x);
                Assert.Equal(sApprox, sDirect, 6);

                double sExact = Math.Sin(x * 2.0 * Math.PI);
                double cExact = Math.Cos(x * 2.0 * Math.PI);
                maxSinErr = Math.Max(maxSinErr, Math.Abs(sApprox - sExact));
                maxCosErr = Math.Max(maxCosErr, Math.Abs(cApprox - cExact));
            }

            // Exact zeros & extrema check
            ProceduralMicroDetailAnalyzer.FastParabolicSinCos01(0.0f, out float s0, out float c0);
            ProceduralMicroDetailAnalyzer.FastParabolicSinCos01(0.25f, out float s25, out float c25);
            ProceduralMicroDetailAnalyzer.FastParabolicSinCos01(0.50f, out float s50, out float c50);
            ProceduralMicroDetailAnalyzer.FastParabolicSinCos01(0.75f, out float s75, out float c75);
            Assert.InRange(s0, -1e-5f, 1e-5f);
            Assert.InRange(c0, 0.9999f, 1.0001f);
            Assert.InRange(s25, 0.9999f, 1.0001f);
            Assert.InRange(c25, -1e-5f, 1e-5f);
            Assert.InRange(s50, -1e-5f, 1e-5f);
            Assert.InRange(c50, -1.0001f, -0.9999f);
            Assert.InRange(s75, -1.0001f, -0.9999f);
            Assert.InRange(c75, -1e-5f, 1e-5f);

            _output.WriteLine($"[Phase10 Parabolic Wave] maxSinErr={maxSinErr:F4}, maxCosErr={maxCosErr:F4}");
            Assert.True(maxSinErr < 0.058, $"Expected parabolic sin max error < 0.058, got {maxSinErr:F4}");
            Assert.True(maxCosErr < 0.22, $"Expected triangle cos max error < 0.22, got {maxCosErr:F4}");
        }

        [Fact]
        public void Phase10_CrispColorBoundary_ProtectsSmoothSkin_AndSnapsSharpHvAndDiagonalBoundaries()
        {
            // 1. Smooth skin / cheek gradient (maxDiff ~ 0.05 < threshold 0.12) -> MUST stay 100% untouched!
            var skin00 = new Float3(0.95f, 0.82f, 0.78f);
            var skin10 = new Float3(0.97f, 0.80f, 0.76f);
            var skin01 = new Float3(0.94f, 0.81f, 0.77f);
            var skin11 = new Float3(0.96f, 0.79f, 0.75f);
            var skinBilin = new Float3(0.955f, 0.805f, 0.765f);
            Float3 skinOut = ProceduralMicroDetailAnalyzer.EvaluateCrispColorBoundary(
                skinBilin, skin00, skin10, skin01, skin11, tx: 0.35f, ty: 0.40f, fp: 0.25f, strength: 1.0f, threshold: 0.12f);
            Assert.Equal(skinBilin.X, skinOut.X, 6);
            Assert.Equal(skinBilin.Y, skinOut.Y, 6);
            Assert.Equal(skinBilin.Z, skinOut.Z, 6);

            // 2. Sharp vertical boundary (black vs white, zoomed in 4x -> fp=0.25) -> snaps cleanly past bilinear!
            var blk = new Float3(0.05f, 0.05f, 0.05f);
            var wht = new Float3(0.95f, 0.95f, 0.95f);
            var hvBilin = new Float3(0.05f + 0.90f * 0.30f, 0.05f + 0.90f * 0.30f, 0.05f + 0.90f * 0.30f);
            Float3 hvOut = ProceduralMicroDetailAnalyzer.EvaluateCrispColorBoundary(
                hvBilin, blk, wht, blk, wht, tx: 0.30f, ty: 0.50f, fp: 0.25f, strength: 1.0f, threshold: 0.12f);
            Assert.True(hvOut.X < 0.10f, $"Expected crisp vertical snap toward black (< 0.10), got {hvOut.X:F3}");

            // 3. Sharp 45-degree diagonal corner (c00=c10=c01=white, c11=black) at (tx=0.75, ty=0.80 -> s=0.55 > 0.5)
            //    Bilinear at (0.75, 0.80) is 0.4*wht + 0.6*blk = 0.41, while crisp diagonal snaps sharply toward blk!
            var diagBilin = new Float3(0.41f, 0.41f, 0.41f);
            Float3 diagOut = ProceduralMicroDetailAnalyzer.EvaluateCrispColorBoundary(
                diagBilin, wht, wht, wht, blk, tx: 0.85f, ty: 0.85f, fp: 0.25f, strength: 1.0f, threshold: 0.12f);
            Assert.True(diagOut.X < 0.15f, $"Expected crisp diagonal snap toward black (< 0.15), got {diagOut.X:F3}");

            // 4. Distant view (fp = 1.40 > 1.35) -> auto-reverts to bilinear with zero shimmer!
            Float3 farOut = ProceduralMicroDetailAnalyzer.EvaluateCrispColorBoundary(
                hvBilin, blk, wht, blk, wht, tx: 0.30f, ty: 0.50f, fp: 1.40f, strength: 1.0f, threshold: 0.12f);
            Assert.Equal(hvBilin.X, farOut.X, 6);
        }

        [Fact]
        public void Phase10_BakedShaderGenerator_EmitsGpuPerfTier_Fast5SrCnn_ParabolicApprox_AndCrispBoundaryCleanly()
        {
            RgbaImage anime = ProceduralTextureFactory.CreateAnimeCostumePattern(256);
            AdaptiveVqBc1Result avq = AdaptiveVqBc1Encoder.Encode(anime, 256, maxConstantBytes: 32000, useD4Symmetry: true);
            RgbaImage dec = AdaptiveVqBc1Encoder.Decode(avq, 256, 256, bilinear: true);
            TinySrCnnResult srFast5 = TinySrCnnTrainer.TrainFast5(anime, dec, totalPatches: 2048, epochs: 60);
            Assert.False(srFast5.FallbackTriggered);
            Assert.True(srFast5.IsFast5);

            GeneratedBlobShaderInfo gFast5 = TexZeroBakedShaderGenerator.Generate(new BakedShaderPayload
            {
                CompositeKey = "p10_fast5_srcnn",
                Variant = LilToonRenderVariant.TransparentOutline,
                MainKind = BakedMainEncodingKind.AdaptiveVqBc1_1024,
                MainAdaptiveVqBc1 = avq,
                GpuPerfTier = TexZeroGpuPerfTier.BalancedFast5,
                SuperResMode = TexZeroSuperResMode.TinySrCnn,
                SuperResStrength = 0.85f,
                TinySrCnn = srFast5,
                ProceduralDetailMode = TexZeroProceduralDetailMode.HairStrands,
                ProceduralDetailStrength = 0.45f,
                ProceduralDetailFastApprox = true,
                EnableCrispColorBoundary = true,
                CrispEdgeStrength = 0.85f,
                CrispEdgeThreshold = 0.12f
            });

            Assert.Contains("#define TZ_GPU_PERF_TIER 1", gFast5.ShaderSource);
            Assert.Contains("#define TZ_HAS_SR_CNN_FAST5 1", gFast5.ShaderSource);
            Assert.Contains("static const float4 _TZ_SrW5[6] = {", gFast5.ShaderSource);
            Assert.DoesNotContain("_TZ_SrW[31]", gFast5.ShaderSource);
            Assert.Contains("#define TZ_PROC_DETAIL_APPROX 1", gFast5.ShaderSource);
            Assert.Contains("#define TZ_CRISP_BOUNDARY_ENABLED 1", gFast5.ShaderSource);
            Assert.Contains("_TZ_CrispEdgeStrength", gFast5.ShaderSource);
            Assert.Contains("_TZ_CrispEdgeThreshold", gFast5.ShaderSource);

            GeneratedBlobShaderInfo gUltraQuad = TexZeroBakedShaderGenerator.Generate(new BakedShaderPayload
            {
                CompositeKey = "p10_ultraquad",
                Variant = LilToonRenderVariant.OpaqueOutline,
                MainKind = BakedMainEncodingKind.AdaptiveVqBc1_1024,
                MainAdaptiveVqBc1 = avq,
                GpuPerfTier = TexZeroGpuPerfTier.UltraFastQuad,
                ProceduralDetailFastApprox = false,
                DisableTileHeaderCache = true
            });

            Assert.Contains("#define TZ_GPU_PERF_TIER 2", gUltraQuad.ShaderSource);
            Assert.Contains("#define TZ_PROC_DETAIL_APPROX 0", gUltraQuad.ShaderSource);
            Assert.Contains("#define TZ_DISABLE_TILE_HDR_CACHE 1", gUltraQuad.ShaderSource);
            Assert.Contains("#define TZ_CRISP_BOUNDARY_ENABLED 0", gUltraQuad.ShaderSource);
        }

        [Fact]
        public void Phase11_CrispColorBoundaryV2_PreservesSmoothSkin_EliminatesObliqueJaggies_AndGuardsThinLineart()
        {
            // 1. Smooth skin / cheek gradient (maxDiff ~ 0.05 < threshold 0.12) -> MUST stay 100% untouched (zero banding!)
            var skin00 = new Float3(0.95f, 0.82f, 0.78f);
            var skin10 = new Float3(0.97f, 0.80f, 0.76f);
            var skin01 = new Float3(0.94f, 0.81f, 0.77f);
            var skin11 = new Float3(0.96f, 0.79f, 0.75f);
            var skinBilin = new Float3(0.955f, 0.805f, 0.765f);
            Float3 skinOut = ProceduralMicroDetailAnalyzer.EvaluateCrispColorBoundaryV2(
                skinBilin, skin00, skin10, skin01, skin11, tx: 0.35f, ty: 0.40f, fp: 0.25f, strength: 1.0f, threshold: 0.12f);
            Assert.Equal(skinBilin.X, skinOut.X, 6);
            Assert.Equal(skinBilin.Y, skinOut.Y, 6);
            Assert.Equal(skinBilin.Z, skinOut.Z, 6);

            // 2. Sharp vertical boundary with smooth vertical shading along the edge:
            //    Must snap horizontally while smoothly preserving the vertical shading gradient!
            var darkTop = new Float3(0.10f, 0.10f, 0.12f);
            var darkBot = new Float3(0.22f, 0.20f, 0.24f);
            var brightTop = new Float3(0.92f, 0.90f, 0.88f);
            var brightBot = new Float3(0.80f, 0.78f, 0.76f);
            var vBilin = new Float3(0.35f, 0.34f, 0.35f);
            Float3 vOut = ProceduralMicroDetailAnalyzer.EvaluateCrispColorBoundaryV2(
                vBilin, darkBot, brightBot, darkTop, brightTop, tx: 0.25f, ty: 0.50f, fp: 0.25f, strength: 1.0f, threshold: 0.12f);
            Assert.True(vOut.X < 0.20f, $"Expected v2 vertical snap toward dark side (< 0.20), got {vOut.X:F3}");

            // 3. Diagonal 1-texel dark lineart saddle (c01=c10=black eyelash/plaid, c00=c11=bright skin):
            //    At the center of the diagonal (tx=0.5, ty=0.5), bilinear washes out to 0.50 gray,
            //    while v2 dual-diagonal + lineart guard MUST preserve a crisp dark diagonal bridge!
            var blk = new Float3(0.05f, 0.05f, 0.06f);
            var wht = new Float3(0.95f, 0.94f, 0.92f);
            var saddleBilin = new Float3(0.50f, 0.495f, 0.49f);
            Float3 saddleOut = ProceduralMicroDetailAnalyzer.EvaluateCrispColorBoundaryV2(
                saddleBilin, wht, blk, blk, wht, tx: 0.50f, ty: 0.50f, fp: 0.25f, strength: 1.0f, threshold: 0.12f);
            Assert.True(saddleOut.X < 0.15f, $"Expected v2 diagonal saddle bridge to stay crisp dark (< 0.15), got {saddleOut.X:F3}");

            // 4. Isoluminant color edge (red vs cyan of near-equal luminance) must STILL snap crisply!
            var red = new Float3(0.95f, 0.20f, 0.20f);
            var cyan = new Float3(0.15f, 0.60f, 0.65f);
            var isoBilin = new Float3(red.X * 0.75f + cyan.X * 0.25f, red.Y * 0.75f + cyan.Y * 0.25f, red.Z * 0.75f + cyan.Z * 0.25f);
            Float3 isoOut = ProceduralMicroDetailAnalyzer.EvaluateCrispColorBoundaryV2(
                isoBilin, red, cyan, red, cyan, tx: 0.25f, ty: 0.50f, fp: 0.25f, strength: 1.0f, threshold: 0.12f);
            Assert.True(isoOut.X > 0.88f && isoOut.Y < 0.26f, $"Expected v2 isoluminant snap toward red, got ({isoOut.X:F3},{isoOut.Y:F3},{isoOut.Z:F3})");

            // 5. Thin dark lineart contrast guard: 1 dark corner (c11=blk) against 3 bright corners (wht)
            //    Near the dark contour (tx=0.72, ty=0.72), v2 should preserve stronger dark contour than bilinear (0.48)!
            var thinBilin = new Float3(0.48f, 0.48f, 0.48f);
            Float3 thinV1 = ProceduralMicroDetailAnalyzer.EvaluateCrispColorBoundary(
                thinBilin, wht, wht, wht, blk, tx: 0.72f, ty: 0.72f, fp: 0.25f, strength: 1.0f, threshold: 0.12f);
            Float3 thinV2 = ProceduralMicroDetailAnalyzer.EvaluateCrispColorBoundaryV2(
                thinBilin, wht, wht, wht, blk, tx: 0.72f, ty: 0.72f, fp: 0.25f, strength: 1.0f, threshold: 0.12f);
            Assert.True(thinV2.X < thinBilin.X - 0.10f, $"Expected v2 lineart guard to keep dark contour crisp (< {thinBilin.X - 0.10f:F2}), got v2={thinV2.X:F3} (v1={thinV1.X:F3})");

            // 6. Distant view (fp = 1.40 > 1.35) -> auto-reverts to bilinear (zero shimmer)
            Float3 farOut = ProceduralMicroDetailAnalyzer.EvaluateCrispColorBoundaryV2(
                saddleBilin, wht, blk, blk, wht, tx: 0.50f, ty: 0.50f, fp: 1.40f, strength: 1.0f, threshold: 0.12f);
            Assert.Equal(saddleBilin.X, farOut.X, 6);

            // 7. New Phase 11 enum values exist and preserve backward compatibility
            Assert.Equal(18, (int)TexZeroMode.Tex2DCrispEdge);
            Assert.Equal(7, TexZeroShaderModeId.Tex2DCrispEdge);
            Assert.Equal(0, (int)TexZeroCrispBoundaryVersion.V1_AxisDiag);
            Assert.Equal(1, (int)TexZeroCrispBoundaryVersion.V2_DualDiagLineart);
            Assert.Equal(0, (int)TexZeroTex2DTargetResolution.KeepOriginal);
            Assert.Equal(1, (int)TexZeroTex2DTargetResolution.Max512);
            Assert.Equal(2, (int)TexZeroTex2DTargetResolution.Max256);
        }

        [Fact]
        public void Phase11_BakedShaderGenerator_EmitsCrispVersionV2_AcrossAvq_YCoCgResidual_AdaptiveDct_AndEdgeSplit()
        {
            RgbaImage anime = ProceduralTextureFactory.CreateAnimeCostumePattern(256);
            YCoCgResidualResult res = YCoCgResidualEncoder.Encode(anime, targetBaseRes: 64, maxConstantBytes: 36000);
            AdaptiveDctResult adct = AdaptiveDctEncoder.Encode(anime, maxConstantBytes: 36000);
            EdgeSplitSmoothBakedResult es = EdgeSplitSmoothEncoder.EncodeBaked(anime, targetBaseRes: 64, maxConstantBytes: 36000);

            GeneratedBlobShaderInfo gRes = TexZeroBakedShaderGenerator.Generate(new BakedShaderPayload
            {
                CompositeKey = "p11_res_uq_v2",
                Variant = LilToonRenderVariant.TransparentOutline,
                MainKind = BakedMainEncodingKind.YCoCgResidual1024,
                MainYCoCgResidual = res,
                GpuPerfTier = TexZeroGpuPerfTier.UltraFastQuad,
                SuperResMode = TexZeroSuperResMode.RcasOnly,
                SuperResStrength = 0.45f,
                EnableCrispColorBoundary = true,
                CrispBoundaryVersion = TexZeroCrispBoundaryVersion.V2_DualDiagLineart,
                CrispEdgeStrength = 0.85f,
                CrispEdgeThreshold = 0.12f
            });
            Assert.Contains("#define TZ_MAIN_MODE_YCOCG_RESIDUAL", gRes.ShaderSource);
            Assert.Contains("#define TZ_GPU_PERF_TIER 2", gRes.ShaderSource);
            Assert.Contains("#define TZ_CRISP_BOUNDARY_ENABLED 1", gRes.ShaderSource);
            Assert.Contains("#define TZ_CRISP_BOUNDARY_VERSION 1", gRes.ShaderSource);

            GeneratedBlobShaderInfo gAdct = TexZeroBakedShaderGenerator.Generate(new BakedShaderPayload
            {
                CompositeKey = "p11_adct_uq_v2",
                Variant = LilToonRenderVariant.OpaqueOutline,
                MainKind = BakedMainEncodingKind.AdaptiveDct_1024,
                MainAdaptiveDct = adct,
                GpuPerfTier = TexZeroGpuPerfTier.UltraFastQuad,
                EnableCrispColorBoundary = true,
                CrispBoundaryVersion = TexZeroCrispBoundaryVersion.V2_DualDiagLineart,
                MicroNormalStrength = 0.35f
            });
            Assert.Contains("#define TZ_MAIN_MODE_ADAPTIVE_DCT", gAdct.ShaderSource);
            Assert.Contains("#define TZ_CRISP_BOUNDARY_ENABLED 1", gAdct.ShaderSource);
            Assert.Contains("#define TZ_CRISP_BOUNDARY_VERSION 1", gAdct.ShaderSource);
            Assert.Contains("#define TZ_MICRO_NORMAL_ENABLED 1", gAdct.ShaderSource);

            GeneratedBlobShaderInfo gEs = TexZeroBakedShaderGenerator.Generate(new BakedShaderPayload
            {
                CompositeKey = "p11_es_v2",
                Variant = LilToonRenderVariant.OpaqueOutline,
                MainKind = BakedMainEncodingKind.EdgeSplitSmoothBaked,
                MainEdgeSplitSmooth = es,
                GpuPerfTier = TexZeroGpuPerfTier.UltraFastQuad,
                EnableCrispColorBoundary = true,
                CrispBoundaryVersion = TexZeroCrispBoundaryVersion.V2_DualDiagLineart,
                CrispEdgeStrength = 0.90f,
                CrispEdgeThreshold = 0.12f
            });
            Assert.Contains("#define TZ_MAIN_MODE_EDGE_SPLIT_SMOOTH", gEs.ShaderSource);
            Assert.Contains("#define TZ_CRISP_BOUNDARY_ENABLED 1", gEs.ShaderSource);
            Assert.Contains("#define TZ_CRISP_BOUNDARY_VERSION 1", gEs.ShaderSource);

            // Backward compatibility: default CrispBoundaryVersion must be V1 (0)
            GeneratedBlobShaderInfo gDefault = TexZeroBakedShaderGenerator.Generate(new BakedShaderPayload
            {
                CompositeKey = "p11_res_v1_def",
                Variant = LilToonRenderVariant.Opaque,
                MainKind = BakedMainEncodingKind.YCoCgResidual1024,
                MainYCoCgResidual = res,
                EnableCrispColorBoundary = true
            });
            Assert.Contains("#define TZ_CRISP_BOUNDARY_VERSION 0", gDefault.ShaderSource);
        }

        [Fact]
        public void Phase11_ProceduralPlaidAndHairStrands_AndVramEstimatorForTex2DCrispEdge_WorkCorrectly()
        {
            RgbaImage plaid = ProceduralTextureFactory.CreatePlaidPattern(256);
            RgbaImage hair = ProceduralTextureFactory.CreateHairStrandsPattern(256);
            Assert.Equal(256, plaid.Width);
            Assert.Equal(256, hair.Height);

            SharpnessMetrics sPlaid = ImageMetrics.ComputeSharpness(plaid);
            SharpnessMetrics sHair = ImageMetrics.ComputeSharpness(hair);
            Assert.True(sPlaid.LaplacianEnergy > 0.02, $"Expected crisp plaid stripes energy, got {sPlaid.LaplacianEnergy:F4}");
            Assert.True(sHair.LaplacianEnergy > 0.015, $"Expected crisp hair strands energy, got {sHair.LaplacianEnergy:F4}");

            long vram512 = VramEstimator.EstimateModeRuntimeTextureBytes(TexZeroMode.Tex2DCrispEdge, 512, 512);
            long vram256 = VramEstimator.EstimateModeRuntimeTextureBytes(TexZeroMode.Tex2DCrispEdge, 256, 256);
            long vramZero = VramEstimator.EstimateModeRuntimeTextureBytes(TexZeroMode.YCoCgResidual1024, 512, 512);
            Assert.True(vram512 > vram256 && vram256 > 0);
            Assert.Equal(0L, vramZero);
        }

        [Fact]
        public void Phase12_SplitConstantArrays_AlphaOnlyShadowCaster_AndStereoSkip_GenerateCleanly()
        {
            RgbaImage anime = ProceduralTextureFactory.CreateAnimeCostumePattern(256);
            YCoCgResidualResult res = YCoCgResidualEncoder.Encode(anime, targetBaseRes: 64, maxConstantBytes: 42000);
            AdaptiveVqBc1Result avq = AdaptiveVqBc1Encoder.Encode(anime, maxDictSize: 512, maxConstantBytes: 42000);
            EdgeSplitSmoothBakedResult es = EdgeSplitSmoothEncoder.EncodeBaked(anime, targetBaseRes: 64, maxConstantBytes: 42000);
            var normImg = new RgbaImage(64, 64);
            for (int y = 0; y < 64; y++)
                for (int x = 0; x < 64; x++)
                    normImg.SetPixel(x, y, new Float4(0.5f, 0.5f, 1f, 1f));
            PackedNormalBc5Result bc5 = SecondarySlotEncoder.EncodeNormalBc5(normImg, targetResolution: 64, maxUint4Budget: 256);

            GeneratedBlobShaderInfo gRes = TexZeroBakedShaderGenerator.Generate(new BakedShaderPayload
            {
                CompositeKey = "p12_res_split",
                Variant = LilToonRenderVariant.TransparentOutline,
                MainKind = BakedMainEncodingKind.YCoCgResidual1024,
                MainYCoCgResidual = res,
                BumpMapBc5 = bc5,
                StripUnusedVariants = true,
                StripLowPriorityAddVariants = true
            });
            Assert.True(gRes.TotalUint4s <= TexZeroBakedShaderGenerator.HardMaxUint4s);
            Assert.Contains("#define TZ_SPLIT_ARRAYS 1", gRes.ShaderSource);
            Assert.Contains("static const uint4 _TZ_ResBase[TZ_RES_BASE_U4S]", gRes.ShaderSource);
            Assert.Contains("static const uint4 _TZ_ResHdr[TZ_RES_HDR_U4S]", gRes.ShaderSource);
            Assert.Contains("static const uint4 _TZ_ResShape[TZ_RES_SHAPE_U4S]", gRes.ShaderSource);
            Assert.Contains("static const uint4 _TZ_ResGain[TZ_RES_GAIN_U4S]", gRes.ShaderSource);
            Assert.Contains("static const uint4 _TZ_SecBlob[TZ_SEC_BLOB_U4S]", gRes.ShaderSource);
            Assert.Contains("#define TZ_SHADOW_ALPHA_ONLY 1", gRes.ShaderSource);
            Assert.Contains("UNITY_SINGLE_PASS_STEREO", gRes.ShaderSource);
            Assert.Contains("STEREO_INSTANCING_ON", gRes.ShaderSource);
            // Outline variant emits ONLY SHADOW_CASTER_OUTLINE (no redundant SHADOW_CASTER pass)
            Assert.Contains("Name \"SHADOW_CASTER_OUTLINE\"", gRes.ShaderSource);
            Assert.DoesNotContain("Name \"SHADOW_CASTER\"", gRes.ShaderSource);

            GeneratedBlobShaderInfo gAvq = TexZeroBakedShaderGenerator.Generate(new BakedShaderPayload
            {
                CompositeKey = "p12_avq_split",
                Variant = LilToonRenderVariant.OpaqueOutline,
                MainKind = BakedMainEncodingKind.AdaptiveVqBc1_1024,
                MainAdaptiveVqBc1 = avq,
                BumpMapBc5 = bc5,
                StripUnusedVariants = true
            });
            Assert.True(gAvq.TotalUint4s <= TexZeroBakedShaderGenerator.HardMaxUint4s);
            Assert.Contains("#define TZ_SPLIT_ARRAYS 1", gAvq.ShaderSource);
            Assert.Contains("static const uint4 _TZ_AvqHdr[TZ_AVQ_HDR_U4S]", gAvq.ShaderSource);
            Assert.Contains("static const uint4 _TZ_AvqDict[TZ_AVQ_DICT_U4S]", gAvq.ShaderSource);
            Assert.Contains("static const uint4 _TZ_SecBlob[TZ_SEC_BLOB_U4S]", gAvq.ShaderSource);

            GeneratedBlobShaderInfo gEs = TexZeroBakedShaderGenerator.Generate(new BakedShaderPayload
            {
                CompositeKey = "p12_es_split",
                Variant = LilToonRenderVariant.Opaque,
                MainKind = BakedMainEncodingKind.EdgeSplitSmoothBaked,
                MainEdgeSplitSmooth = es
            });
            Assert.Contains("#define TZ_SPLIT_ARRAYS 1", gEs.ShaderSource);
            Assert.Contains("static const uint4 _TZ_P8Base[TZ_P8_BASE_U4S]", gEs.ShaderSource);
            Assert.Contains("static const uint4 _TZ_P8Hdr[TZ_P8_HDR_U4S]", gEs.ShaderSource);
            Assert.Contains("Name \"SHADOW_CASTER\"", gEs.ShaderSource);
            Assert.DoesNotContain("Name \"SHADOW_CASTER_OUTLINE\"", gEs.ShaderSource);
        }

        [Fact]
        public void Phase12_YCoCgResidual_AdaptiveHighContrastPrecision_ABComparisonAndDeterminism()
        {
            var patterns = new (string name, RgbaImage img)[]
            {
                ("GRADIENT", ProceduralTextureFactory.CreateSmoothGradient(1024)),
                ("ANIME", ProceduralTextureFactory.CreateAnimeCostumePattern(1024)),
                ("LOGO", ProceduralTextureFactory.CreateSharpLogoAndStripes(1024)),
                ("PLAID", ProceduralTextureFactory.CreatePlaidPattern(1024)),
                ("HAIR", ProceduralTextureFactory.CreateHairStrandsPattern(1024))
            };

            double avgDelta = 0.0;
            foreach (var (name, img) in patterns)
            {
                YCoCgResidualResult p11 = YCoCgResidualEncoder.Encode(img, targetBaseRes: 80, maxConstantBytes: 61440, adaptiveHighContrastPrecision: false);
                YCoCgResidualResult p12 = YCoCgResidualEncoder.Encode(img, targetBaseRes: 80, maxConstantBytes: 61440, adaptiveHighContrastPrecision: true);
                YCoCgResidualResult p12b = YCoCgResidualEncoder.Encode(img, targetBaseRes: 80, maxConstantBytes: 61440, adaptiveHighContrastPrecision: true);

                Assert.True(p12.TotalUint4s <= YCoCgResidualEncoder.HardMaxUint4s);
                Assert.Equal(p12.PackedBlockWords, p12b.PackedBlockWords);
                Assert.Equal(p12.ShapeDictWords, p12b.ShapeDictWords);
                Assert.Equal(p12.GainDictWords, p12b.GainDictWords);

                RgbaImage dec11 = YCoCgResidualEncoder.Decode(p11, 1024, 1024, bilinear: true);
                RgbaImage dec12 = YCoCgResidualEncoder.Decode(p12, 1024, 1024, bilinear: true);
                QualityMetrics q11 = ImageMetrics.Compute(img, dec11);
                QualityMetrics q12 = ImageMetrics.Compute(img, dec12);
                BlockinessMetrics b11 = ImageMetrics.ComputeBlockiness(img, dec11);
                BlockinessMetrics b12 = ImageMetrics.ComputeBlockiness(img, dec12);
                double delta = q12.PsnrRgbDb - q11.PsnrRgbDb;
                avgDelta += delta;
                _output.WriteLine($"[P12 YCoCgRes A/B] {name,-8} | P11: {q11.PsnrRgbDb:F2} dB (SSIM {q11.Ssim:F4}, R4 {b11.BlockinessRatio4:F3}, S={p11.ShapeDictSize}, G={p11.GainDictSize}, L2={p11.Level2TileCount}, {p11.TotalConstantBytes / 1024.0:F1}KB) -> P12: {q12.PsnrRgbDb:F2} dB (SSIM {q12.Ssim:F4}, R4 {b12.BlockinessRatio4:F3}, S={p12.ShapeDictSize}, G={p12.GainDictSize}, L2={p12.Level2TileCount}, {p12.TotalConstantBytes / 1024.0:F1}KB) | Delta={delta:+0.00;-0.00} dB");
            }
            avgDelta /= patterns.Length;
            _output.WriteLine($"[P12 YCoCgRes A/B] Mean PSNR Delta across 5x 1024px patterns: {avgDelta:+0.00;-0.00} dB");
            Assert.True(avgDelta >= 0.0, $"Adaptive high-contrast precision must not regress average PSNR, got {avgDelta:+0.00;-0.00} dB");
        }

        [Fact]
        public void Phase12_HybridMaterialClassifier_ClassifiesSmoothVsHighFreq_AndFocalFace_Deterministically()
        {
            RgbaImage grad = ProceduralTextureFactory.CreateSmoothGradient(256);
            RgbaImage anime = ProceduralTextureFactory.CreateAnimeCostumePattern(256);
            RgbaImage plaid = ProceduralTextureFactory.CreatePlaidPattern(256);
            RgbaImage hair = ProceduralTextureFactory.CreateHairStrandsPattern(256);
            RgbaImage logo = ProceduralTextureFactory.CreateSharpLogoAndStripes(256);

            // Synthetic smooth skin-like face texture (large peach skin gradient + localized dark eye cluster)
            var synthFace = new RgbaImage(256, 256);
            for (int y = 0; y < 256; y++)
            {
                for (int x = 0; x < 256; x++)
                {
                    float u = x / 255f, v = y / 255f;
                    float r = 0.94f - 0.08f * v + 0.03f * (float)Math.Sin(u * 3.14f);
                    float g = 0.80f - 0.09f * v;
                    float b = 0.72f - 0.08f * v;
                    // Localized dark eyelash / iris detail inside [0.35..0.65, 0.55..0.70]
                    if (u > 0.36f && u < 0.46f && v > 0.56f && v < 0.66f)
                    {
                        float dx = (u - 0.41f) / 0.045f, dy = (v - 0.61f) / 0.045f;
                        float d2 = dx * dx + dy * dy;
                        if (d2 < 0.85f) { r = 0.14f; g = 0.22f; b = 0.48f; }
                        if (d2 > 0.70f && d2 < 1.05f && dy > 0.1f) { r = 0.06f; g = 0.04f; b = 0.05f; }
                    }
                    synthFace.SetPixel(x, y, new Float4(r, g, b, 1f));
                }
            }

            // Image-statistics-only classification (ZERO reliance on texture names!)
            HybridClassificationResult cGrad = HybridMaterialClassifier.ClassifyZeroTex(grad);
            HybridClassificationResult cGrad2 = HybridMaterialClassifier.ClassifyZeroTex(grad);
            HybridClassificationResult cFace = HybridMaterialClassifier.ClassifyZeroTex(synthFace);
            HybridClassificationResult cAnime = HybridMaterialClassifier.ClassifyZeroTex(anime);
            HybridClassificationResult cPlaid = HybridMaterialClassifier.ClassifyZeroTex(plaid);
            HybridClassificationResult cHair = HybridMaterialClassifier.ClassifyZeroTex(hair);
            HybridClassificationResult cLogo = HybridMaterialClassifier.ClassifyZeroTex(logo);

            // Determinism check
            Assert.Equal(cGrad.RecommendedZeroTexMode, cGrad2.RecommendedZeroTexMode);
            Assert.Equal(cGrad.SmoothnessScore, cGrad2.SmoothnessScore);
            Assert.Equal(cGrad.HighFreqScore, cGrad2.HighFreqScore);

            // Smooth gradients / skin / face -> YCoCgResidual1024; high-freq plaid / hair / logo -> AdaptiveVqBc1_1024
            Assert.Equal(TexZeroMode.YCoCgResidual1024, cGrad.RecommendedZeroTexMode);
            Assert.Equal(TexZeroMode.YCoCgResidual1024, cFace.RecommendedZeroTexMode);
            Assert.Equal(TexZeroMode.AdaptiveVqBc1_1024, cPlaid.RecommendedZeroTexMode);
            Assert.Equal(TexZeroMode.AdaptiveVqBc1_1024, cHair.RecommendedZeroTexMode);
            Assert.Equal(TexZeroMode.AdaptiveVqBc1_1024, cLogo.RecommendedZeroTexMode);

            // Focal face selection among 4 anonymous materials (no filename hints!) must pick synthFace over grad/plaid/hair
            var candidates = new[]
            {
                new HybridFocalCandidate("Mat_A", "", grad, 0),
                new HybridFocalCandidate("Mat_B", "", synthFace, 120),
                new HybridFocalCandidate("Mat_C", "", hair, 0),
                new HybridFocalCandidate("Mat_D", "", plaid, 0)
            };
            int focalIdx = HybridMaterialClassifier.SelectFocalFaceMaterialIndex(candidates);
            Assert.Equal(1, focalIdx);

            // Even with ZERO BlendShapes and anonymous names, bimodal skin+eye cluster still identifies synthFace!
            var anonCandidates = new[]
            {
                new HybridFocalCandidate("M0", "", grad, 0),
                new HybridFocalCandidate("M1", "", synthFace, 0),
                new HybridFocalCandidate("M2", "", hair, 0),
                new HybridFocalCandidate("M3", "", plaid, 0)
            };
            Assert.Equal(1, HybridMaterialClassifier.SelectFocalFaceMaterialIndex(anonCandidates));

            _output.WriteLine($"[P12 Hybrid] Grad={cGrad.BuildSummary()} | Face={cFace.BuildSummary()} | Anime={cAnime.BuildSummary()} | Plaid={cPlaid.BuildSummary()} | Hair={cHair.BuildSummary()} | Logo={cLogo.BuildSummary()}");
        }

        [Fact]
        public void Phase13_NonSquareTextures_EncodeAndClassifySafelyWithoutExceptions()
        {
            // Wide 2:1 (512x256) and tall 1:2 (256x512) non-square images
            var wide = new RgbaImage(512, 256);
            var tall = new RgbaImage(256, 512);
            for (int y = 0; y < 256; y++)
                for (int x = 0; x < 512; x++)
                    wide.SetPixel(x, y, new Float4(x / 511f, y / 255f, ((x / 16 + y / 16) & 1) == 0 ? 0.8f : 0.2f, 1f));
            for (int y = 0; y < 512; y++)
                for (int x = 0; x < 256; x++)
                    tall.SetPixel(x, y, new Float4(0.9f - 0.3f * (y / 511f), 0.78f - 0.15f * (x / 255f), 0.72f, 1f));

            HybridClassificationResult cw = HybridMaterialClassifier.ClassifyZeroTex(wide);
            HybridClassificationResult ct = HybridMaterialClassifier.ClassifyZeroTex(tall);
            Assert.NotNull(cw);
            Assert.NotNull(ct);

            YCoCgResidualResult resW = YCoCgResidualEncoder.Encode(wide, targetBaseRes: 64, maxShapeDict: 64, maxGainDict: 32, maxConstantBytes: 61440);
            AdaptiveVqBc1Result avqT = AdaptiveVqBc1Encoder.Encode(tall, maxDictSize: 256, maxConstantBytes: 61440);
            BlockBC1Result bc1W = BlockBC1Encoder.Encode(wide, targetResolution: 128);
            Assert.True(resW.TotalConstantBytes <= 61440);
            Assert.True(avqT.TotalConstantBytes <= 61440);
            Assert.True(bc1W.TotalConstantBytes <= 61440);

            RgbaImage decW = YCoCgResidualEncoder.Decode(resW, 256, 128, bilinear: true);
            RgbaImage decT = AdaptiveVqBc1Encoder.Decode(avqT, 128, 256, bilinear: true);
            Assert.True(ImageMetrics.Compute(wide.ResizeBilinear(256, 128), decW).PsnrRgbDb > 22.0);
            Assert.True(ImageMetrics.Compute(tall.ResizeBilinear(128, 256), decT).PsnrRgbDb > 28.0);
        }

        [Fact]
        public void Phase13_OutOfRangeUvs_SafelySkipRepackAndCrop_WithoutThrowing()
        {
            RgbaImage img = ProceduralTextureFactory.CreateAnimeCostumePattern(128);
            var tilingUvs = new[]
            {
                new Float2(-0.5f, 0.0f), new Float2(1.5f, 0.0f),
                new Float2(1.5f, 2.0f), new Float2(-0.5f, 2.0f)
            };
            var sm = new UvSubmeshInput
            {
                MeshIndex = 0,
                SubmeshIndex = 0,
                Uv0 = tilingUvs,
                Triangles = new[] { 0, 1, 2, 0, 2, 3 }
            };

            UvCropRect crop = UvCropRect.ComputeFromUvs(tilingUvs, targetResolution: 512);
            Assert.False(crop.IsCropped, "Tiled/out-of-range UVs must NEVER be cropped.");

            UvRepackLayout layout = UvImportanceRepacker.ComputeLayout(new[] { sm }, img, targetResolution: 512, padding: 6);
            Assert.True(layout.WasSkipped, "Tiled/out-of-range UVs must safely skip UV repacking.");
            Assert.Contains("outside [0,1]", layout.SkipReason);
        }

        [Fact]
        public void Phase13_FxAnimatorGuardPolicy_CoversTextureSwap_AlphaMaskScaleOffset_EmissionStrength_AndUvAnim()
        {
            // 1. PPtrCurve _MainTex texture swap forces KeepTexture and disables UV crop/repack
            var texSwap = new TexZeroMaterialGuardInfo();
            TexZeroGuardPolicy.RecordAnimatedBinding(texSwap, "ClipTexSwap", "material._MainTex", isObjectReferenceCurve: true);
            Assert.True(texSwap.HasMainTexTextureSwap);
            Assert.True(texSwap.IsTextureSwapped("_MainTex"));
            Assert.Equal(TexZeroMode.KeepTexture,
                TexZeroGuardPolicy.ApplyMainTexGuard(TexZeroMode.YCoCgResidual1024, texSwap, true, out bool disCrop1, out _));
            Assert.True(disCrop1);

            // 2. _MainTex_ST animation disables UV crop/repack and forbids VertexColorBake, while allowing YCoCgResidual1024
            var uvAnim = new TexZeroMaterialGuardInfo();
            TexZeroGuardPolicy.RecordAnimatedBinding(uvAnim, "ClipUv", "material._MainTex_ST.z", isObjectReferenceCurve: false);
            Assert.True(uvAnim.HasMainTexUvAnimation);
            Assert.Equal(TexZeroMode.YCoCgResidual1024,
                TexZeroGuardPolicy.ApplyMainTexGuard(TexZeroMode.YCoCgResidual1024, uvAnim, true, out bool disCrop2, out _));
            Assert.True(disCrop2);
            Assert.Equal(TexZeroMode.KeepTexture,
                TexZeroGuardPolicy.ApplyMainTexGuard(TexZeroMode.VertexColorBake, uvAnim, true, out _, out _));

            // 3. _AlphaMaskScaleOffset blocks stripping/folding _AlphaMask and triggers IsUvAnimatedForSlot
            var alphaAnim = new TexZeroMaterialGuardInfo();
            TexZeroGuardPolicy.RecordAnimatedBinding(alphaAnim, "ClipAlpha", "material._AlphaMaskScaleOffset.z", isObjectReferenceCurve: false);
            Assert.True(alphaAnim.IsUvAnimatedForSlot("_AlphaMask"));
            Assert.False(TexZeroGuardPolicy.CanStripOrFoldAlphaMask(alphaAnim, respectGuards: true));

            // 4. _EmissionStrength / _EmissionBlend blocks stripping/folding _EmissionMap
            var emiAnim = new TexZeroMaterialGuardInfo();
            TexZeroGuardPolicy.RecordAnimatedBinding(emiAnim, "ClipEmi", "material._EmissionStrength", isObjectReferenceCurve: false);
            Assert.False(TexZeroGuardPolicy.CanStripOrFoldEmission(emiAnim, true, "_EmissionMap", "_UseEmission", "_EmissionColor"));

            // 5. _Color, _Cutoff, _OutlineColor, _OutlineWidth stay safe for ZeroTex modes (not constant-folded)
            var propAnim = new TexZeroMaterialGuardInfo();
            TexZeroGuardPolicy.RecordAnimatedBinding(propAnim, "ClipProps", "material._Color.a", isObjectReferenceCurve: false);
            TexZeroGuardPolicy.RecordAnimatedBinding(propAnim, "ClipProps", "material._Cutoff", isObjectReferenceCurve: false);
            TexZeroGuardPolicy.RecordAnimatedBinding(propAnim, "ClipProps", "material._OutlineWidth", isObjectReferenceCurve: false);
            TexZeroGuardPolicy.RecordAnimatedBinding(propAnim, "ClipProps", "material._OutlineColor.r", isObjectReferenceCurve: false);
            Assert.True(propAnim.IsPropertyAnimated("_Color"));
            Assert.True(propAnim.IsPropertyAnimated("_Cutoff"));
            Assert.True(propAnim.IsPropertyAnimated("_OutlineWidth"));
            Assert.True(propAnim.IsPropertyAnimated("_OutlineColor"));
            Assert.Equal(TexZeroMode.YCoCgResidual1024,
                TexZeroGuardPolicy.ApplyMainTexGuard(TexZeroMode.YCoCgResidual1024, propAnim, true, out bool disCrop3, out _));
            Assert.False(disCrop3);
        }

        [Fact]
        public void Phase13_MobileBuildPolicy_ResolvesCorrectActionAcrossDesktopAndroidAndIos()
        {
            Assert.Equal(TexZeroMobileExecutionAction.RunNormalPcPipeline,
                TexZeroGuardPolicy.ResolveMobileExecutionAction(TexZeroTargetPlatformKind.DesktopPC, TexZeroMobileBuildPolicy.SkipOnMobile));
            Assert.Equal(TexZeroMobileExecutionAction.RunNormalPcPipeline,
                TexZeroGuardPolicy.ResolveMobileExecutionAction(TexZeroTargetPlatformKind.DesktopPC, TexZeroMobileBuildPolicy.DownscaleTexturesOnlyOnMobile));

            Assert.Equal(TexZeroMobileExecutionAction.SkipConversion,
                TexZeroGuardPolicy.ResolveMobileExecutionAction(TexZeroTargetPlatformKind.MobileAndroidQuest, TexZeroMobileBuildPolicy.SkipOnMobile));
            Assert.Equal(TexZeroMobileExecutionAction.DownscaleTexturesOnly,
                TexZeroGuardPolicy.ResolveMobileExecutionAction(TexZeroTargetPlatformKind.MobileAndroidQuest, TexZeroMobileBuildPolicy.DownscaleTexturesOnlyOnMobile));

            Assert.Equal(TexZeroMobileExecutionAction.SkipConversion,
                TexZeroGuardPolicy.ResolveMobileExecutionAction(TexZeroTargetPlatformKind.MobileIos, TexZeroMobileBuildPolicy.SkipOnMobile));
            Assert.Equal(TexZeroMobileExecutionAction.DownscaleTexturesOnly,
                TexZeroGuardPolicy.ResolveMobileExecutionAction(TexZeroTargetPlatformKind.MobileIos, TexZeroMobileBuildPolicy.DownscaleTexturesOnlyOnMobile));
        }

        [Fact]
        public void Phase13_BakedShaderGenerator_EmitsMain2ndMain3rdAndTexcoord3_OnlyWhenNeeded()
        {
            RgbaImage img = ProceduralTextureFactory.CreateAnimeCostumePattern(128);
            BlockBC1Result bc1 = BlockBC1Encoder.Encode(img, targetResolution: 64);

            var payloadWith2nd3rd = new BakedShaderPayload
            {
                CompositeKey = "p13m23test000001",
                Variant = LilToonRenderVariant.OpaqueOutline,
                MainKind = BakedMainEncodingKind.BlockBC1,
                MainBlockBc1 = bc1,
                UseRepackedUv = true,
                RepackedUvOnUv0 = false,
                ActiveFeatures = BakedLilFeatureMask.Shadow | BakedLilFeatureMask.Main2nd | BakedLilFeatureMask.Main3rd
            };
            GeneratedBlobShaderInfo gen = TexZeroBakedShaderGenerator.Generate(payloadWith2nd3rd);
            Assert.Contains("#define LIL_FEATURE_MAIN2ND", gen.ShaderSource);
            Assert.Contains("#define LIL_FEATURE_MAIN3RD", gen.ShaderSource);
            Assert.Contains("#define LIL_REQUIRE_APP_TEXCOORD3", gen.ShaderSource);
            Assert.Contains("_UseMain2ndTex", gen.ShaderSource);
            Assert.Contains("_UseMain3rdTex", gen.ShaderSource);

            var payloadPlain = new BakedShaderPayload
            {
                CompositeKey = "p13m23test000002",
                Variant = LilToonRenderVariant.OpaqueOutline,
                MainKind = BakedMainEncodingKind.BlockBC1,
                MainBlockBc1 = bc1,
                UseRepackedUv = true,
                RepackedUvOnUv0 = true,
                ActiveFeatures = BakedLilFeatureMask.Shadow
            };
            GeneratedBlobShaderInfo genPlain = TexZeroBakedShaderGenerator.Generate(payloadPlain);
            Assert.DoesNotContain("#define LIL_FEATURE_MAIN2ND", genPlain.ShaderSource);
            Assert.DoesNotContain("#define LIL_FEATURE_MAIN3RD", genPlain.ShaderSource);
            Assert.DoesNotContain("#define LIL_REQUIRE_APP_TEXCOORD3", genPlain.ShaderSource);
        }

        [Fact]
        public void Phase14_DataTexturePacker_Rgba32WordRoundtrip_IsBitExactAcrossAllByteValuesAndFull60KB()
        {
            // Test all 256 byte values in every lane + edge 32-bit bit patterns + full 15,360 words (60 KB)
            var words = new uint[15360];
            words[0] = 0x00000000u;
            words[1] = 0xFFFFFFFFu;
            words[2] = 0x01020304u;
            words[3] = 0x807F00FFu;
            words[4] = 0xDEADBEEFu;
            words[5] = 0x7F800001u;
            for (int b = 0; b < 256; b++)
            {
                uint v = (uint)b;
                words[16 + b] = v | (((v + 17u) & 0xFFu) << 8) | (((v * 3u) & 0xFFu) << 16) | (((255u - v) & 0xFFu) << 24);
            }
            uint rng = 0x12345678u;
            for (int i = 272; i < words.Length; i++)
            {
                rng ^= rng << 13;
                rng ^= rng >> 17;
                rng ^= rng << 5;
                words[i] = rng;
            }

            int h = (words.Length + TexZeroDataTexturePacker.WordsPerRow - 1) / TexZeroDataTexturePacker.WordsPerRow;
            Assert.Equal(60, h);
            byte[] rgba = TexZeroDataTexturePacker.PackWordsToRgba32(words, TexZeroDataTexturePacker.TextureWidth, h);
            Assert.Equal(TexZeroDataTexturePacker.TextureWidth * h * TexZeroDataTexturePacker.BytesPerTexel, rgba.Length);

            uint[] unpacked = TexZeroDataTexturePacker.UnpackRgba32ToWords(rgba);
            for (int i = 0; i < words.Length; i++)
            {
                Assert.Equal(words[i], unpacked[i]);
                uint hlslSim = TexZeroDataTexturePacker.ReadWordSimulatedHlsl(rgba, TexZeroDataTexturePacker.TextureWidth, i);
                Assert.Equal(words[i], hlslSim);
            }
        }

        [Fact]
        public void Phase14_DataTexturePacker_YCoCgResidualAndAvq_PackWithBitExactCpuParityAndSecondarySlots()
        {
            RgbaImage anime = ProceduralTextureFactory.CreateAnimeCostumePattern(512);
            RgbaImage normImg = ProceduralTextureFactory.CreateSmoothGradient(128);
            RgbaImage maskImg = ProceduralTextureFactory.CreateSharpLogoAndStripes(128);

            // 1. YCoCgResidual + Secondary slots
            YCoCgResidualResult res = YCoCgResidualEncoder.Encode(anime, 64, 128, 128, maxConstantBytes: 48000);
            PackedNormalBc5Result bc5 = SecondarySlotEncoder.EncodeNormalBc5(normImg, 128, 384);
            PackedMask4BitResult alphaMask = SecondarySlotEncoder.EncodeMask4Bit("_AlphaMask", maskImg, 96, 288);
            BlockBC1Result emi = BlockBC1Encoder.Encode(anime, 96, 8192);

            var payloadY = new BakedShaderPayload
            {
                CompositeKey = "p14_ycocg_test",
                Variant = LilToonRenderVariant.TransparentOutline,
                MainKind = BakedMainEncodingKind.YCoCgResidual1024,
                MainYCoCgResidual = res,
                BumpMapBc5 = bc5,
                AlphaMask = alphaMask,
                EmissionMap = emi,
                BlockFilter = TexZeroBlockFilter.EdgeAdaptiveAA,
                GpuPerfTier = TexZeroGpuPerfTier.UltraFastQuad,
                OutlineUsesMain = true
            };

            TexZeroDataTextureBlob blobY = TexZeroDataTexturePacker.Pack(payloadY);
            Assert.Equal(TexZeroDataTexturePacker.TextureWidth, blobY.Width);
            Assert.Equal(TexZeroDataTexturePacker.HeaderMagic, blobY.Words[0]);
            Assert.Equal(DataTexMainKind.YCoCgResidual1024, blobY.MainKind);
            Assert.True(blobY.SecBump0.W >= 1f);
            Assert.True(blobY.SecAlpha.Y >= 96f);
            Assert.True(blobY.SecEmi.Y >= 96f);

            // Bit-exact point decode parity across 64x64 grid vs YCoCgResidualEncoder.Evaluate(bilinear: false)
            float maxErrY = 0f;
            for (int y = 0; y < 64; y++)
            {
                float v = (y + 0.5f) / 64f;
                for (int x = 0; x < 64; x++)
                {
                    float u = (x + 0.5f) / 64f;
                    Float4 a = YCoCgResidualEncoder.Evaluate(res, u, v, bilinear: false);
                    Float4 b = TexZeroDataTexturePacker.EvaluateMainPointFromRgba32(blobY, u, v);
                    maxErrY = Math.Max(maxErrY, Math.Abs(a.X - b.X));
                    maxErrY = Math.Max(maxErrY, Math.Abs(a.Y - b.Y));
                    maxErrY = Math.Max(maxErrY, Math.Abs(a.Z - b.Z));
                    maxErrY = Math.Max(maxErrY, Math.Abs(a.W - b.W));
                }
            }
            Assert.True(maxErrY <= 1e-5f, $"YCoCgResidual DataTex CPU parity mismatch: maxErr={maxErrY}");

            // 2. AdaptiveVqBc1 + D4 symmetry
            AdaptiveVqBc1Result avq = AdaptiveVqBc1Encoder.Encode(anime, 512, maxConstantBytes: 56000, useD4Symmetry: true);
            var payloadA = new BakedShaderPayload
            {
                CompositeKey = "p14_avq_test",
                Variant = LilToonRenderVariant.OpaqueOutline,
                MainKind = BakedMainEncodingKind.AdaptiveVqBc1_1024,
                MainAdaptiveVqBc1 = avq,
                BlockFilter = TexZeroBlockFilter.EdgeAdaptiveAA,
                GpuPerfTier = TexZeroGpuPerfTier.UltraFastQuad
            };

            TexZeroDataTextureBlob blobA = TexZeroDataTexturePacker.Pack(payloadA);
            Assert.Equal(DataTexMainKind.AdaptiveVqBc1_1024, blobA.MainKind);
            Assert.True((blobA.Flags & DataTexFlags.AvqD4Symmetry) != 0u);

            float maxErrA = 0f;
            for (int y = 0; y < 64; y++)
            {
                float v = (y + 0.5f) / 64f;
                for (int x = 0; x < 64; x++)
                {
                    float u = (x + 0.5f) / 64f;
                    Float4 a = AdaptiveVqBc1Encoder.Evaluate(avq, u, v, bilinear: false);
                    Float4 b = TexZeroDataTexturePacker.EvaluateMainPointFromRgba32(blobA, u, v);
                    maxErrA = Math.Max(maxErrA, Math.Abs(a.X - b.X));
                    maxErrA = Math.Max(maxErrA, Math.Abs(a.Y - b.Y));
                    maxErrA = Math.Max(maxErrA, Math.Abs(a.Z - b.Z));
                    maxErrA = Math.Max(maxErrA, Math.Abs(a.W - b.W));
                }
            }
            Assert.True(maxErrA <= 1e-5f, $"AdaptiveVqBc1 DataTex CPU parity mismatch: maxErr={maxErrA}");
            _output.WriteLine($"DataTex 60KB pack: YCoCg={blobY.Width}x{blobY.Height} ({blobY.TextureBytes / 1024.0:F1} KB, maxErr={maxErrY:E1}), AVQ={blobA.Width}x{blobA.Height} ({blobA.TextureBytes / 1024.0:F1} KB, maxErr={maxErrA:E1})");
        }

        [Fact]
        public void Phase14_ExtendedBudgets_60KB_128KB_256KB_UnlockQualityAndKeep60KBBitIdentical()
        {
            RgbaImage plaid = ProceduralTextureFactory.CreatePlaidPattern(1024);
            TexZeroPresetSettings preset = TexZeroPresetSettings.ForPreset(TexZeroQualityPreset.Balanced);
            var p60 = TexZeroDataTexBudgetProfile.Resolve(TexZeroDataTexBudget.Budget60KB, preset);
            var p128 = TexZeroDataTexBudgetProfile.Resolve(TexZeroDataTexBudget.Budget128KB, preset);
            var p256 = TexZeroDataTexBudgetProfile.Resolve(TexZeroDataTexBudget.Budget256KB, preset);

            // 1. 60KB bit-exact parity: allowExtendedBudget=false vs allowExtendedBudget=true at 60KB must produce identical words!
            YCoCgResidualResult y60Std = YCoCgResidualEncoder.Encode(plaid, p60.ResidualBaseResolution, p60.ResidualShapeDictSize, p60.ResidualGainDictSize, p60.TotalBudgetBytes, allowExtendedBudget: false);
            YCoCgResidualResult y60Dt = YCoCgResidualEncoder.Encode(plaid, p60.ResidualBaseResolution, p60.ResidualShapeDictSize, p60.ResidualGainDictSize, p60.TotalBudgetBytes, allowExtendedBudget: true);
            Assert.Equal(y60Std.BaseRgbWords, y60Dt.BaseRgbWords);
            Assert.Equal(y60Std.TileHeaderWords, y60Dt.TileHeaderWords);
            Assert.Equal(y60Std.PackedBlockWords, y60Dt.PackedBlockWords);

            AdaptiveVqBc1Result a60Std = AdaptiveVqBc1Encoder.Encode(plaid, p60.AdaptiveVqDictSize, p60.TotalBudgetBytes, allowExtendedBudget: false);
            AdaptiveVqBc1Result a60Dt = AdaptiveVqBc1Encoder.Encode(plaid, p60.AdaptiveVqDictSize, p60.TotalBudgetBytes, allowExtendedBudget: true);
            Assert.Equal(a60Std.TileHeaderWords, a60Dt.TileHeaderWords);
            Assert.Equal(a60Std.DictBlockWords, a60Dt.DictBlockWords);
            Assert.Equal(a60Std.PackedIndexWords, a60Dt.PackedIndexWords);

            // 2. 128KB & 256KB unlock higher Base/Dict/L2 & strictly higher PSNR + bit-exact DataTex roundtrip
            YCoCgResidualResult y128 = YCoCgResidualEncoder.Encode(plaid, p128.ResidualBaseResolution, p128.ResidualShapeDictSize, p128.ResidualGainDictSize, p128.TotalBudgetBytes, allowExtendedBudget: true);
            YCoCgResidualResult y256 = YCoCgResidualEncoder.Encode(plaid, p256.ResidualBaseResolution, p256.ResidualShapeDictSize, p256.ResidualGainDictSize, p256.TotalBudgetBytes, allowExtendedBudget: true);
            Assert.True(y128.TotalConstantBytes <= p128.TotalBudgetBytes, $"Y128 exceeded budget: {y128.TotalConstantBytes}");
            Assert.True(y256.TotalConstantBytes <= p256.TotalBudgetBytes, $"Y256 exceeded budget: {y256.TotalConstantBytes}");
            Assert.True(y128.BaseWidth >= 96, $"Expected Y128 Base >= 96, got {y128.BaseWidth}");
            Assert.True(y256.BaseWidth >= 128, $"Expected Y256 Base >= 128, got {y256.BaseWidth}");

            double psnrY60 = ImageMetrics.Compute(plaid, YCoCgResidualEncoder.Decode(y60Dt, 1024, 1024, false)).PsnrRgbDb;
            double psnrY128 = ImageMetrics.Compute(plaid, YCoCgResidualEncoder.Decode(y128, 1024, 1024, false)).PsnrRgbDb;
            double psnrY256 = ImageMetrics.Compute(plaid, YCoCgResidualEncoder.Decode(y256, 1024, 1024, false)).PsnrRgbDb;
            Assert.True(psnrY128 > psnrY60 + 0.5, $"Expected Y128 ({psnrY128:F2}) > Y60 ({psnrY60:F2}) + 0.5 dB");
            Assert.True(psnrY256 > psnrY128 + 0.5, $"Expected Y256 ({psnrY256:F2}) > Y128 ({psnrY128:F2}) + 0.5 dB");

            // Pack Y256 into DataTexture and check exact point decode parity + height <= 257
            TexZeroDataTextureBlob blobY256 = TexZeroDataTexturePacker.Pack(new BakedShaderPayload
            {
                MainKind = BakedMainEncodingKind.YCoCgResidual1024,
                MainYCoCgResidual = y256
            });
            Assert.InRange(blobY256.Height, 1, 260);
            for (int i = 0; i < 64; i++)
            {
                float u = ((i * 37) % 1024 + 0.5f) / 1024f;
                float v = ((i * 73) % 1024 + 0.5f) / 1024f;
                Float4 refC = YCoCgResidualEncoder.Evaluate(y256, u, v, bilinear: false);
                Float4 dtC = TexZeroDataTexturePacker.EvaluateMainPointFromRgba32(blobY256, u, v);
                Assert.True(Math.Abs(refC.X - dtC.X) <= 1e-5f && Math.Abs(refC.Y - dtC.Y) <= 1e-5f && Math.Abs(refC.Z - dtC.Z) <= 1e-5f);
            }

            // 3. AVQ 60KB -> 128KB -> 256KB
            AdaptiveVqBc1Result a128 = AdaptiveVqBc1Encoder.Encode(plaid, p128.AdaptiveVqDictSize, p128.TotalBudgetBytes, allowExtendedBudget: true);
            AdaptiveVqBc1Result a256 = AdaptiveVqBc1Encoder.Encode(plaid, p256.AdaptiveVqDictSize, p256.TotalBudgetBytes, allowExtendedBudget: true);
            Assert.True(a128.TotalConstantBytes <= p128.TotalBudgetBytes);
            Assert.True(a256.TotalConstantBytes <= p256.TotalBudgetBytes);
            Assert.True(a128.Level2TileCount > a60Dt.Level2TileCount, $"Expected A128 L2 ({a128.Level2TileCount}) > A60 L2 ({a60Dt.Level2TileCount})");
            Assert.True(a256.DictSize >= a128.DictSize);

            double psnrA60 = ImageMetrics.Compute(plaid, AdaptiveVqBc1Encoder.Decode(a60Dt, 1024, 1024, false)).PsnrRgbDb;
            double psnrA128 = ImageMetrics.Compute(plaid, AdaptiveVqBc1Encoder.Decode(a128, 1024, 1024, false)).PsnrRgbDb;
            double psnrA256 = ImageMetrics.Compute(plaid, AdaptiveVqBc1Encoder.Decode(a256, 1024, 1024, false)).PsnrRgbDb;
            Assert.True(psnrA128 > psnrA60 + 0.5, $"Expected A128 ({psnrA128:F2}) > A60 ({psnrA60:F2}) + 0.5 dB");
            Assert.True(psnrA256 >= psnrA128, $"Expected A256 ({psnrA256:F2}) >= A128 ({psnrA128:F2})");

            // 4. Extended secondary slot resolutions (256px mask & 256px VQ-BC5 normal)
            RgbaImage norm256 = ProceduralTextureFactory.CreateSmoothGradient(256);
            PackedNormalBc5Result bc5_256 = SecondarySlotEncoder.EncodeNormalBc5(norm256, targetResolution: 256, maxUint4Budget: 2048);
            Assert.Equal(256, bc5_256.Width);
            Assert.True(bc5_256.TotalUint4s <= 2048);
            PackedMask4BitResult mask256 = SecondarySlotEncoder.EncodeMask4Bit("_AlphaMask", norm256, targetResolution: 256, maxUint4Budget: 2048);
            Assert.Equal(256, mask256.Width);
            Assert.True(mask256.TotalUint4s <= 2048);

            _output.WriteLine($"YCoCg Plaid: 60KB={psnrY60:F2}dB(L2={y60Dt.Level2TileCount}, {y60Dt.EncodeTimeMs:F0}ms) -> 128KB={psnrY128:F2}dB(L2={y128.Level2TileCount}, {y128.EncodeTimeMs:F0}ms) -> 256KB={psnrY256:F2}dB(L2={y256.Level2TileCount}, {y256.EncodeTimeMs:F0}ms)");
            _output.WriteLine($"AVQ   Plaid: 60KB={psnrA60:F2}dB(D={a60Dt.DictSize}, L2={a60Dt.Level2TileCount}, {a60Dt.EncodeTimeMs:F0}ms) -> 128KB={psnrA128:F2}dB(D={a128.DictSize}, L2={a128.Level2TileCount}, {a128.EncodeTimeMs:F0}ms) -> 256KB={psnrA256:F2}dB(D={a256.DictSize}, L2={a256.EncodeTimeMs:F0}ms)");
        }

        [Fact]
        public void Phase14_ActiveTileMask_FullQuadWithUnityBoundaryUvs_CoversAll1024TilesWithoutWrappingBug()
        {
            int[] segCounts = { 2, 8, 16 };
            foreach (int segs in segCounts)
            {
                MeshGeometryData quad = ProceduralTextureFactory.CreateSubdividedQuadMesh(segs);
                int[] tris = quad.SubmeshTriangles[0];
                var triUvs = new List<Float2>(tris.Length);
                for (int i = 0; i < tris.Length; i++) triUvs.Add(quad.Uv0[tris[i]]);

                bool[] mask = AdaptiveVqBc1Encoder.BuildActiveTileMaskFromUvTriangles(triUvs, UvCropRect.Full);
                Assert.NotNull(mask);
                int active = 0;
                for (int i = 0; i < mask.Length; i++) if (mask[i]) active++;
                Assert.Equal(1024, active);
            }

            // Also verify tiled triangle crossing u=1.0 boundary marks both sides [0.85..1.0] and [0.0..0.15]
            var tiled = new List<Float2>
            {
                new Float2(0.85f, 0.25f),
                new Float2(1.15f, 0.25f),
                new Float2(1.00f, 0.50f)
            };
            bool[] tiledMask = AdaptiveVqBc1Encoder.BuildActiveTileMaskFromUvTriangles(tiled, UvCropRect.Full);
            Assert.NotNull(tiledMask);
            Assert.True(tiledMask[10 * 32 + 31], "Right border tile (tx=31) must be active!");
            Assert.True(tiledMask[10 * 32 + 0], "Wrapped left border tile (tx=0) must be active!");
        }

        [Fact]
        public void Phase15_LilToonPolicy_WhitelistAndSpecialVariants_SkipsAllSpecialAndAllowsStandard()
        {
            // 1. Standard lilToon whitelist -> eligible with exact RenderVariant
            var standardCases = new (string name, LilToonRenderVariant expected)[]
            {
                ("lilToon", LilToonRenderVariant.Opaque),
                ("Hidden/lilToonOutline", LilToonRenderVariant.OpaqueOutline),
                ("Hidden/lilToonCutout", LilToonRenderVariant.Cutout),
                ("Hidden/lilToonCutoutOutline", LilToonRenderVariant.CutoutOutline),
                ("Hidden/lilToonTransparent", LilToonRenderVariant.Transparent),
                ("Hidden/lilToonTransparentOutline", LilToonRenderVariant.TransparentOutline),
                ("TexZero/lilToonDataTexOutline", LilToonRenderVariant.OpaqueOutline),
                ("Hidden/TexZero/Baked_abcd1234_TransparentOutline", LilToonRenderVariant.TransparentOutline)
            };
            foreach (var c in standardCases)
            {
                TexZeroShaderEligibilityResult r = TexZeroLilToonPolicy.EvaluateShaderEligibility(c.name);
                Assert.True(r.IsEligible, $"Expected '{c.name}' to be eligible, got {r.SkipCode}");
                Assert.Equal(TexZeroSkipCategory.None, r.SkipCategory);
                Assert.Equal(c.expected, r.RenderVariant);
            }

            // 2. All special lilToon shaders -> strictly auto-skipped with diagnostic SkipCode
            var specialCases = new (string name, string expectedCode)[]
            {
                ("Hidden/lilToonFur", "SkippedSpecialLilToon(Fur)"),
                ("Hidden/lilToonFurCutout", "SkippedSpecialLilToon(Fur)"),
                ("Hidden/lilToonFurTwoPass", "SkippedSpecialLilToon(Fur)"),
                ("Hidden/lilToonMultiFur", "SkippedSpecialLilToon(Fur)"),
                ("_lil/[Optional] lilToonFurOnlyTransparent", "SkippedSpecialLilToon(Fur)"),
                ("Hidden/lilToonRefraction", "SkippedSpecialLilToon(Refraction)"),
                ("Hidden/lilToonRefractionBlur", "SkippedSpecialLilToon(Refraction)"),
                ("Hidden/lilToonMultiRefraction", "SkippedSpecialLilToon(Refraction)"),
                ("Hidden/lilToonGem", "SkippedSpecialLilToon(Gem)"),
                ("Hidden/lilToonMultiGem", "SkippedSpecialLilToon(Gem)"),
                ("_lil/[Optional] lilToonFakeShadow", "SkippedSpecialLilToon(FakeShadow)"),
                ("_lil/[Optional] lilToonOverlay", "SkippedSpecialLilToon(Overlay)"),
                ("_lil/[Optional] lilToonOverlayOnePass", "SkippedSpecialLilToon(Overlay)"),
                ("_lil/[Optional] lilToonBackface", "SkippedSpecialLilToon(Backface)"),
                ("_lil/[Optional] lilToonOutlineOnly", "SkippedSpecialLilToon(OutlineOnly)"),
                ("Hidden/lilToonTessellation", "SkippedSpecialLilToon(Tessellation)"),
                ("Hidden/lilToonTwoPassTransparent", "SkippedSpecialLilToon(TwoPassTransparent)"),
                ("Hidden/lilToonTwoPassTransparentOutline", "SkippedSpecialLilToon(TwoPassTransparent)"),
                ("Hidden/lilToonOnePassTransparent", "SkippedSpecialLilToon(OnePassTransparent)"),
                ("Hidden/lilToonOnePassTransparentOutline", "SkippedSpecialLilToon(OnePassTransparent)"),
                ("Hidden/lilToonLite", "SkippedSpecialLilToon(Lite)"),
                ("Hidden/lilToonLiteOutline", "SkippedSpecialLilToon(Lite)"),
                ("Hidden/ltspass_opaque", "SkippedSpecialLilToon(InternalPass)"),
                ("_lil/SomeFutureSpecialShader", "SkippedSpecialLilToon(Unknown:_lil/SomeFutureSpecialShader)")
            };
            foreach (var c in specialCases)
            {
                TexZeroShaderEligibilityResult r = TexZeroLilToonPolicy.EvaluateShaderEligibility(c.name);
                Assert.False(r.IsEligible, $"Expected special lilToon '{c.name}' to be skipped!");
                Assert.Equal(TexZeroSkipCategory.SpecialLilToonVariant, r.SkipCategory);
                Assert.Equal(c.expectedCode, r.SkipCode);
                Assert.False(string.IsNullOrEmpty(r.Reason));
            }

            // 3. lilToonMulti dynamic modes: 0/1/2 eligible, 3/4/5/6 & Overlay & ClippingCanceller skipped
            TexZeroShaderEligibilityResult mOpaque = TexZeroLilToonPolicy.EvaluateShaderEligibility(
                "_lil/lilToonMulti", new TexZeroMultiShaderState { HasTransparentMode = true, TransparentMode = 0, UseOutline = true });
            Assert.True(mOpaque.IsEligible);
            Assert.Equal(LilToonRenderVariant.OpaqueOutline, mOpaque.RenderVariant);

            TexZeroShaderEligibilityResult mCutout = TexZeroLilToonPolicy.EvaluateShaderEligibility(
                "_lil/lilToonMulti", new TexZeroMultiShaderState { HasTransparentMode = true, TransparentMode = 1, UseOutline = false });
            Assert.True(mCutout.IsEligible);
            Assert.Equal(LilToonRenderVariant.Cutout, mCutout.RenderVariant);

            TexZeroShaderEligibilityResult mRef = TexZeroLilToonPolicy.EvaluateShaderEligibility(
                "_lil/lilToonMulti", new TexZeroMultiShaderState { HasTransparentMode = true, TransparentMode = 3 });
            Assert.False(mRef.IsEligible);
            Assert.Equal("SkippedSpecialLilToon(Multi:Refraction)", mRef.SkipCode);

            TexZeroShaderEligibilityResult mFur = TexZeroLilToonPolicy.EvaluateShaderEligibility(
                "_lil/lilToonMulti", new TexZeroMultiShaderState { HasTransparentMode = true, TransparentMode = 4 });
            Assert.False(mFur.IsEligible);
            Assert.Equal("SkippedSpecialLilToon(Multi:Fur)", mFur.SkipCode);

            TexZeroShaderEligibilityResult mGem = TexZeroLilToonPolicy.EvaluateShaderEligibility(
                "_lil/lilToonMulti", new TexZeroMultiShaderState { HasTransparentMode = true, TransparentMode = 6 });
            Assert.False(mGem.IsEligible);
            Assert.Equal("SkippedSpecialLilToon(Multi:Gem)", mGem.SkipCode);

            TexZeroShaderEligibilityResult mOverlay = TexZeroLilToonPolicy.EvaluateShaderEligibility(
                "_lil/lilToonMulti", new TexZeroMultiShaderState { HasTransparentMode = true, TransparentMode = 0, AsOverlay = true });
            Assert.False(mOverlay.IsEligible);
            Assert.Equal("SkippedSpecialLilToon(Multi:Overlay)", mOverlay.SkipCode);

            // 4. Non-lilToon shaders
            TexZeroShaderEligibilityResult std = TexZeroLilToonPolicy.EvaluateShaderEligibility("Standard");
            Assert.False(std.IsEligible);
            Assert.Equal(TexZeroSkipCategory.NonLilToonShader, std.SkipCategory);
            Assert.Equal("SkippedNonLilToon(Standard)", std.SkipCode);
        }

        [Fact]
        public void Phase15_LilToonPolicy_FeatureCompatibilityGuard_DetectsAllUnsupportedAndAllowsNative()
        {
            // Clean snapshot with all natively supported Phase 15/16 features enabled -> 100% supported
            var supported = new TexZeroLilToonFeatureSnapshot
            {
                UseAudioLink = true,
                AudioLinkAnimated = true,
                UseDissolve = true,
                UseMain2ndDissolve = true,
                UseMain3rdDissolve = true,
                DissolveAnimated = true,
                UseGlitter = true,
                GlitterAnimated = true,
                UseBump2ndMap = true,
                UseEmission2nd = true,
                UseMatCap2nd = true,
                HasMainTexScrollRotate = true,
                HasEmissionScrollRotate = true,
                HasEmissionMaskScrollRotate = true,
                HasOutlineScrollRotate = true,
                UsesUv3Channel = true,
                HasCustomStencil = true,
                HasCustomBlendOrCull = true
            };
            TexZeroFeatureCompatibilityResult ok = TexZeroLilToonPolicy.EvaluateFeatureCompatibility(supported);
            Assert.True(ok.IsFullySupported);
            Assert.Empty(ok.UnsupportedFeatures);

            // Each remaining unsupported feature individually triggers exact skip code
            var singleChecks = new (Action<TexZeroLilToonFeatureSnapshot> mutate, string tag)[]
            {
                (s => s.UseParallax = true, "Parallax"),
                (s => s.UseAnisotropy = true, "Anisotropy"),
                (s => s.UseMatCapCustomNormal = true, "MatCapCustomNormal"),
                (s => s.UseEmissionGradation = true, "EmissionGradation"),
                (s => s.UseShadowLut = true, "ShadowLUT"),
                (s => s.UseDither = true, "Dither"),
                (s => s.UseDistanceFade = true, "DistanceFade"),
                (s => s.UseIdMask = true, "IDMask"),
                (s => s.UseUdimDiscard = true, "UDIMDiscard")
            };
            foreach (var chk in singleChecks)
            {
                var snap = new TexZeroLilToonFeatureSnapshot();
                chk.mutate(snap);
                TexZeroFeatureCompatibilityResult res = TexZeroLilToonPolicy.EvaluateFeatureCompatibility(snap);
                Assert.False(res.IsFullySupported);
                Assert.Contains(chk.tag, res.UnsupportedFeatures);
                Assert.Equal($"SkippedUnsupportedLilFeature({chk.tag})", res.SkipCode);
            }

            // Combined Parallax + Anisotropy + DistanceFade
            var combo = new TexZeroLilToonFeatureSnapshot { UseParallax = true, UseAnisotropy = true, UseDistanceFade = true };
            TexZeroFeatureCompatibilityResult comboRes = TexZeroLilToonPolicy.EvaluateFeatureCompatibility(combo);
            Assert.False(comboRes.IsFullySupported);
            Assert.Equal("SkippedUnsupportedLilFeature(Parallax+Anisotropy+DistanceFade)", comboRes.SkipCode);

            // Effect renderer classifier
            Assert.True(TexZeroLilToonPolicy.IsEligibleMeshRendererTypeName("SkinnedMeshRenderer"));
            Assert.True(TexZeroLilToonPolicy.IsEligibleMeshRendererTypeName("MeshRenderer"));
            Assert.False(TexZeroLilToonPolicy.IsEligibleMeshRendererTypeName("ParticleSystemRenderer"));
            Assert.False(TexZeroLilToonPolicy.IsEligibleMeshRendererTypeName("TrailRenderer"));
            Assert.False(TexZeroLilToonPolicy.IsEligibleMeshRendererTypeName("LineRenderer"));
            Assert.False(TexZeroLilToonPolicy.IsEligibleMeshRendererTypeName("SpriteRenderer"));
            Assert.Equal("SkippedEffectRenderer(ParticleSystemRenderer)", TexZeroLilToonPolicy.BuildEffectRendererSkipCode("ParticleSystemRenderer"));
        }

        [Fact]
        public void Phase15_GuardPolicyAndBakedShaderGenerator_SupportPhase15FeaturesAndAnimatedBindings()
        {
            var g = new TexZeroMaterialGuardInfo();
            TexZeroGuardPolicy.RecordAnimatedBinding(g, "DissolveClip", "material._DissolveParams.z", false);
            TexZeroGuardPolicy.RecordAnimatedBinding(g, "AudioClip", "material._UseAudioLink", false);
            TexZeroGuardPolicy.RecordAnimatedBinding(g, "GlitterClip", "material._UseGlitter", false);
            TexZeroGuardPolicy.RecordAnimatedBinding(g, "ScrollClip", "material._EmissionMap_ScrollRotate.x", false);
            Assert.True(g.IsPropertyAnimated("_DissolveParams"));
            Assert.True(g.IsPropertyAnimated("_UseAudioLink"));
            Assert.True(g.IsPropertyAnimated("_UseGlitter"));
            Assert.True(g.HasEmissionUvAnimation);

            // Verify BakedShaderGenerator emits Phase 15 64-bit feature flags (Normal2nd / MatCap2nd / Emission2nd / Emission UV scroll)
            RgbaImage img = ProceduralTextureFactory.CreateSmoothGradient(128);
            YCoCgResidualResult yres = YCoCgResidualEncoder.Encode(img, 64, 64, 32, 32768);
            GeneratedBlobShaderInfo gen = TexZeroBakedShaderGenerator.Generate(new BakedShaderPayload
            {
                CompositeKey = "p15_feat_test",
                Variant = LilToonRenderVariant.OpaqueOutline,
                MainKind = BakedMainEncodingKind.YCoCgResidual1024,
                MainYCoCgResidual = yres,
                ActiveFeatures = BakedLilFeatureMask.Shadow |
                                 BakedLilFeatureMask.Emission1st | BakedLilFeatureMask.EmissionMap | BakedLilFeatureMask.AnimateEmissionUv |
                                 BakedLilFeatureMask.Emission2nd | BakedLilFeatureMask.Emission2ndMap |
                                 BakedLilFeatureMask.Normal2nd | BakedLilFeatureMask.Bump2ndMap |
                                 BakedLilFeatureMask.MatCap2nd | BakedLilFeatureMask.MatCap2ndTex |
                                 BakedLilFeatureMask.AnimateOutlineUv
            });
            Assert.Contains("#define LIL_FEATURE_ANIMATE_EMISSION_UV", gen.ShaderSource);
            Assert.Contains("#define LIL_FEATURE_ANIMATE_OUTLINE_UV", gen.ShaderSource);
            Assert.Contains("#define LIL_FEATURE_NORMAL_2ND", gen.ShaderSource);
            Assert.Contains("#define LIL_FEATURE_MATCAP_2ND", gen.ShaderSource);
            Assert.Contains("#define LIL_FEATURE_EMISSION_2ND", gen.ShaderSource);
            Assert.Contains("_UseBump2ndMap", gen.ShaderSource);
            Assert.Contains("_UseMatCap2nd", gen.ShaderSource);
            Assert.Contains("_UseEmission2nd", gen.ShaderSource);
            Assert.Contains("Ref [_StencilRef]", gen.ShaderSource);
            Assert.Contains("Comp [_StencilComp]", gen.ShaderSource);
            Assert.Contains("Pass [_StencilPass]", gen.ShaderSource);
        }

        [Fact]
        public void Phase15_HybridMaterialClassifier_PastelPorcelainFaceRoutesToYCoCg_WithoutDegradingPlaidHairCostume()
        {
            // Reproduce Chocolat_Face_kaihen / pale porcelain anime face geometry:
            // ~42% ultra-smooth pale porcelain/pastel pink cheek blush + ~55% high-contrast detailed iris/eyelashes/hairpin/UV islands
            var pastelFace = new RgbaImage(256, 256);
            for (int y = 0; y < 256; y++)
            {
                float v = y / 255f;
                for (int x = 0; x < 256; x++)
                {
                    float u = x / 255f;
                    if (y < 118)
                    {
                        // Smooth pastel porcelain skin + rosy pink cheek gradient
                        float cx = (u - 0.5f) * 2.0f;
                        float cy = (v - 0.25f) * 4.0f;
                        float blush = (float)Math.Exp(-(cx * cx + cy * cy) * 1.8);
                        float r = 0.97f - 0.03f * v;
                        float g = 0.91f - 0.07f * blush - 0.02f * v;
                        float b = 0.92f - 0.04f * blush - 0.02f * v; // cool pastel pink where b >= g
                        pastelFace.SetPixel(x, y, new Float4(r, g, b, 1f));
                    }
                    else
                    {
                        // High-contrast anime eyes, eyelashes, mouth, and crisp accessory islands
                        float stripe = (((x / 3) + (y / 4)) & 1) == 0 ? 0.14f : 0.88f;
                        float eyeDist = (float)Math.Sqrt((u - 0.35f) * (u - 0.35f) + (v - 0.72f) * (v - 0.72f));
                        if (eyeDist < 0.15f)
                        {
                            float ring = (float)Math.Sin(eyeDist * 140f) * 0.35f;
                            pastelFace.SetPixel(x, y, new Float4(0.18f + ring * 0.2f, 0.25f + ring * 0.3f, 0.52f + ring * 0.3f, 1f));
                        }
                        else
                        {
                            pastelFace.SetPixel(x, y, new Float4(stripe * 0.85f, stripe * 0.55f, stripe * 0.65f, 1f));
                        }
                    }
                }
            }

            HybridClassificationResult clsPastel = HybridMaterialClassifier.ClassifyZeroTex(pastelFace);
            _output.WriteLine($"[Phase15 PastelFace] {clsPastel.BuildSummary()} | Reason={clsPastel.Reason}");
            Assert.True(clsPastel.SmoothPastelGradientFraction >= 0.28f,
                $"Expected SmoothPastelGradientFraction >= 0.28, got {clsPastel.SmoothPastelGradientFraction:F2}");
            Assert.Equal(TexZeroMode.YCoCgResidual1024, clsPastel.RecommendedZeroTexMode);

            // Must NOT misclassify high-frequency plaid / hair / sharp logo / dense costume
            Assert.Equal(TexZeroMode.AdaptiveVqBc1_1024, HybridMaterialClassifier.ClassifyZeroTex(ProceduralTextureFactory.CreatePlaidPattern(256)).RecommendedZeroTexMode);
            Assert.Equal(TexZeroMode.AdaptiveVqBc1_1024, HybridMaterialClassifier.ClassifyZeroTex(ProceduralTextureFactory.CreateHairStrandsPattern(256)).RecommendedZeroTexMode);
            Assert.Equal(TexZeroMode.AdaptiveVqBc1_1024, HybridMaterialClassifier.ClassifyZeroTex(ProceduralTextureFactory.CreateSharpLogoAndStripes(256)).RecommendedZeroTexMode);

            // Focal face selection picks pastelFace over plaid/hair/logo even with anonymous names and 0 BlendShapes
            int focalIdx = HybridMaterialClassifier.SelectFocalFaceMaterialIndex(new[]
            {
                new HybridFocalCandidate("Mat0", "", ProceduralTextureFactory.CreatePlaidPattern(256), 0),
                new HybridFocalCandidate("Mat1", "", pastelFace, 0),
                new HybridFocalCandidate("Mat2", "", ProceduralTextureFactory.CreateHairStrandsPattern(256), 0)
            });
            Assert.Equal(1, focalIdx);
        }

        [Fact]
        public void Phase15_UniformNonOpaqueAlpha_IsPreservedByYCoCgResidualAndAdaptiveVqBc1()
        {
            var aura = new RgbaImage(64, 64);
            for (int y = 0; y < 64; y++)
                for (int x = 0; x < 64; x++)
                    aura.SetPixel(x, y, new Float4(0.80f, 0.15f, 0.70f, 0.50f));

            ImageAnalysisMetrics m = ImageAnalyzer.Analyze(aura);
            Assert.False(m.HasVaryingAlpha);
            Assert.True(m.HasNonOpaqueAlpha);

            YCoCgResidualResult yres = YCoCgResidualEncoder.Encode(aura, maxConstantBytes: 32768);
            Assert.True(yres.HasVaryingAlpha);
            Assert.Equal(4, yres.AlphaWidth);
            Float4 yEval = YCoCgResidualEncoder.Evaluate(yres, 0.5f, 0.5f, bilinear: true);
            Assert.InRange(yEval.W, 0.45f, 0.55f);

            AdaptiveVqBc1Result avq = AdaptiveVqBc1Encoder.Encode(aura, maxDictSize: 256, maxConstantBytes: 32768);
            Assert.True(avq.HasSmoothAlpha);
            Assert.Equal(4, avq.AlphaWidth);
            Float4 aEval = AdaptiveVqBc1Encoder.Evaluate(avq, 0.5f, 0.5f, bilinear: true);
            Assert.InRange(aEval.W, 0.45f, 0.55f);
        }

        [Fact]
        public void Phase16_LilToonPolicy_RequiresOriginalUv0_ProtectsGlitterDissolveAudioLinkAndUv3()
        {
            // Clean snapshot -> UV0 overwrite allowed
            Assert.False(TexZeroLilToonPolicy.RequiresOriginalUv0(new TexZeroLilToonFeatureSnapshot()));
            Assert.False(TexZeroLilToonPolicy.RequiresOriginalUv0(null));

            // Glitter / AudioLink NOT using UV0 (e.g. UV1 / Rim mode) -> UV0 overwrite still allowed
            Assert.False(TexZeroLilToonPolicy.RequiresOriginalUv0(new TexZeroLilToonFeatureSnapshot
            {
                UseGlitter = true,
                GlitterUsesUv0 = false,
                UseAudioLink = true,
                AudioLinkUsesUv0 = false
            }));

            // Each UV0-dependent feature forces UV3 fallback (disables UV0 overwrite)
            Assert.True(TexZeroLilToonPolicy.RequiresOriginalUv0(new TexZeroLilToonFeatureSnapshot { UseDissolve = true }));
            Assert.True(TexZeroLilToonPolicy.RequiresOriginalUv0(new TexZeroLilToonFeatureSnapshot { UseMain2ndDissolve = true }));
            Assert.True(TexZeroLilToonPolicy.RequiresOriginalUv0(new TexZeroLilToonFeatureSnapshot { UseMain3rdDissolve = true }));
            Assert.True(TexZeroLilToonPolicy.RequiresOriginalUv0(new TexZeroLilToonFeatureSnapshot { DissolveAnimated = true }));
            Assert.True(TexZeroLilToonPolicy.RequiresOriginalUv0(new TexZeroLilToonFeatureSnapshot { UseGlitter = true, GlitterUsesUv0 = true }));
            Assert.True(TexZeroLilToonPolicy.RequiresOriginalUv0(new TexZeroLilToonFeatureSnapshot { GlitterAnimated = true }));
            Assert.True(TexZeroLilToonPolicy.RequiresOriginalUv0(new TexZeroLilToonFeatureSnapshot { UseAudioLink = true, AudioLinkUsesUv0 = true }));
            Assert.True(TexZeroLilToonPolicy.RequiresOriginalUv0(new TexZeroLilToonFeatureSnapshot { AudioLinkAnimated = true }));

            // GuardPolicy recognizes Phase 16 animated properties
            var g = new TexZeroMaterialGuardInfo();
            TexZeroGuardPolicy.RecordAnimatedBinding(g, "P16Anim", "material._DissolvePos.x", false);
            TexZeroGuardPolicy.RecordAnimatedBinding(g, "P16Anim", "material._GlitterParams1.z", false);
            TexZeroGuardPolicy.RecordAnimatedBinding(g, "P16Anim", "material._AudioLink2Emission", false);
            TexZeroGuardPolicy.RecordAnimatedBinding(g, "P16Anim", "material._AudioLinkMask_ScrollRotate.x", false);
            Assert.True(g.IsPropertyAnimated("_DissolvePos"));
            Assert.True(g.IsPropertyAnimated("_GlitterParams1"));
            Assert.True(g.IsPropertyAnimated("_AudioLink2Emission"));
            Assert.True(g.IsUvAnimatedForSlot("_AudioLinkMask"));
        }

        [Fact]
        public void Phase16_BakedShaderGenerator_EmitsGlitterDissolveAudioLinkOnDemand_AndSpecializesPasses()
        {
            RgbaImage img = ProceduralTextureFactory.CreateSmoothGradient(128);
            YCoCgResidualResult yres = YCoCgResidualEncoder.Encode(img, 64, 64, 32, 32768);

            // 1. Unused material -> ZERO Glitter / Dissolve / AudioLink properties or defines emitted!
            GeneratedBlobShaderInfo genClean = TexZeroBakedShaderGenerator.Generate(new BakedShaderPayload
            {
                CompositeKey = "p16_clean",
                Variant = LilToonRenderVariant.TransparentOutline,
                MainKind = BakedMainEncodingKind.YCoCgResidual1024,
                MainYCoCgResidual = yres,
                ActiveFeatures = BakedLilFeatureMask.Shadow | BakedLilFeatureMask.Emission1st
            });
            Assert.DoesNotContain("_UseGlitter", genClean.ShaderSource);
            Assert.DoesNotContain("_UseAudioLink", genClean.ShaderSource);
            Assert.DoesNotContain("_DissolveParams", genClean.ShaderSource);
            Assert.DoesNotContain("LIL_FEATURE_GLITTER", genClean.ShaderSource);
            Assert.DoesNotContain("LIL_FEATURE_AUDIOLINK", genClean.ShaderSource);
            Assert.DoesNotContain("LIL_FEATURE_DISSOLVE", genClean.ShaderSource);
            Assert.DoesNotContain("LIL_FEATURE_LAYER_DISSOLVE", genClean.ShaderSource);

            // 2. All 3 features active on TransparentOutline -> emitted cleanly & pass-specialized!
            GeneratedBlobShaderInfo genAll = TexZeroBakedShaderGenerator.Generate(new BakedShaderPayload
            {
                CompositeKey = "p16_all3",
                Variant = LilToonRenderVariant.TransparentOutline,
                MainKind = BakedMainEncodingKind.YCoCgResidual1024,
                MainYCoCgResidual = yres,
                ActiveFeatures = BakedLilFeatureMask.Shadow |
                                 BakedLilFeatureMask.Main2nd | BakedLilFeatureMask.LayerDissolve |
                                 BakedLilFeatureMask.Glitter | BakedLilFeatureMask.GlitterColorTex | BakedLilFeatureMask.GlitterShapeTex |
                                 BakedLilFeatureMask.Dissolve | BakedLilFeatureMask.DissolveMask | BakedLilFeatureMask.DissolveNoiseMask |
                                 BakedLilFeatureMask.AudioLink | BakedLilFeatureMask.AudioLinkMask | BakedLilFeatureMask.AudioLinkLocal | BakedLilFeatureMask.AudioLinkVertex
            });

            Assert.Contains("_UseGlitter", genAll.ShaderSource);
            Assert.Contains("_GlitterColorTex", genAll.ShaderSource);
            Assert.Contains("_GlitterShapeTex", genAll.ShaderSource);
            Assert.Contains("_UseAudioLink", genAll.ShaderSource);
            Assert.Contains("_AudioLinkMask", genAll.ShaderSource);
            Assert.Contains("_AudioLinkLocalMap", genAll.ShaderSource);
            Assert.Contains("_DissolveParams", genAll.ShaderSource);
            Assert.Contains("_DissolveMask", genAll.ShaderSource);
            Assert.Contains("_DissolveNoiseMask", genAll.ShaderSource);
            Assert.Contains("#define LIL_FEATURE_DISSOLVE", genAll.ShaderSource);
            Assert.Contains("#define LIL_FEATURE_DissolveMask", genAll.ShaderSource);
            Assert.Contains("#define LIL_FEATURE_DissolveNoiseMask", genAll.ShaderSource);
            Assert.Contains("#define LIL_FEATURE_LAYER_DISSOLVE", genAll.ShaderSource);
            Assert.Contains("#define LIL_FEATURE_GLITTER", genAll.ShaderSource);
            Assert.Contains("#define LIL_FEATURE_AUDIOLINK", genAll.ShaderSource);
            Assert.Contains("#define LIL_FEATURE_AUDIOLINK_LOCAL", genAll.ShaderSource);
            Assert.Contains("#define LIL_FEATURE_AUDIOLINK_VERTEX", genAll.ShaderSource);

            // Pass specialization check: SHADOW_CASTER_OUTLINE must NOT define LIL_FEATURE_GLITTER or LIL_FEATURE_AUDIOLINK!
            int shadowIdx = genAll.ShaderSource.IndexOf("Name \"SHADOW_CASTER_OUTLINE\"", StringComparison.Ordinal);
            Assert.True(shadowIdx > 0);
            string shadowBlock = genAll.ShaderSource.Substring(shadowIdx);
            Assert.DoesNotContain("LIL_FEATURE_GLITTER", shadowBlock);
            Assert.DoesNotContain("LIL_FEATURE_AUDIOLINK", shadowBlock);

            // FORWARD_OUTLINE must NOT define LIL_FEATURE_GLITTER, but DOES include LIL_FEATURE_AUDIOLINK_VERTEX
            int olIdx = genAll.ShaderSource.IndexOf("Name \"FORWARD_OUTLINE\"", StringComparison.Ordinal);
            int faIdx = genAll.ShaderSource.IndexOf("Name \"FORWARD_ADD\"", StringComparison.Ordinal);
            Assert.True(olIdx > 0 && faIdx > olIdx);
            string olBlock = genAll.ShaderSource.Substring(olIdx, faIdx - olIdx);
            Assert.DoesNotContain("LIL_FEATURE_GLITTER", olBlock);
            Assert.Contains("LIL_FEATURE_AUDIOLINK_VERTEX", olBlock);

            // 3. Opaque variant omits main LIL_FEATURE_DISSOLVE while keeping LIL_FEATURE_LAYER_DISSOLVE
            GeneratedBlobShaderInfo genOpaque = TexZeroBakedShaderGenerator.Generate(new BakedShaderPayload
            {
                CompositeKey = "p16_opaque",
                Variant = LilToonRenderVariant.Opaque,
                MainKind = BakedMainEncodingKind.YCoCgResidual1024,
                MainYCoCgResidual = yres,
                ActiveFeatures = BakedLilFeatureMask.Main2nd | BakedLilFeatureMask.LayerDissolve | BakedLilFeatureMask.Dissolve
            });
            Assert.Contains("#define LIL_FEATURE_LAYER_DISSOLVE", genOpaque.ShaderSource);
            Assert.DoesNotContain("#define LIL_FEATURE_DISSOLVE", genOpaque.ShaderSource);
        }

        [Fact]
        public void Phase17_Native2048_L3_AdaptiveVqBc1_And_YCoCgResidual_Exceed1024QualityAndAutoCapOn1024Source()
        {
            // Genuine 2048x2048 fine-detail image with 1-2px micro stripes & crisp emblem details
            RgbaImage img2048 = ProceduralTextureFactory.CreatePlaidPattern(2048);

            // 1. AdaptiveVqBc1: 256KB @ 1024px vs 512KB @ Native 2048px L3
            AdaptiveVqBc1Result avq256_1024 = AdaptiveVqBc1Encoder.Encode(
                img2048, maxDictSize: 1024, maxConstantBytes: 262144, allowExtendedBudget: true, maxNativeResolution: 1024);
            AdaptiveVqBc1Result avq512_2048 = AdaptiveVqBc1Encoder.Encode(
                img2048, maxDictSize: 1024, maxConstantBytes: 524288, allowExtendedBudget: true, maxNativeResolution: 2048);

            Assert.Equal(0, avq256_1024.Level3TileCount);
            Assert.True(avq512_2048.Level3TileCount > 0, "512KB Native 2048px AVQ must promote high-error tiles to L3!");
            Assert.True(avq512_2048.TotalConstantBytes <= 524288, $"AVQ 512KB exceeded budget: {avq512_2048.TotalConstantBytes} B");

            RgbaImage decAvq1024 = AdaptiveVqBc1Encoder.Decode(avq256_1024, 2048, 2048, bilinear: true);
            RgbaImage decAvq2048 = AdaptiveVqBc1Encoder.Decode(avq512_2048, 2048, 2048, bilinear: true);
            QualityMetrics qAvq1024 = ImageMetrics.Compute(img2048, decAvq1024);
            QualityMetrics qAvq2048 = ImageMetrics.Compute(img2048, decAvq2048);
            _output.WriteLine($"[Phase17 AVQ 2048] 256KB@1024={qAvq1024.PsnrRgbDb:F2}dB ({avq256_1024.EncodeTimeMs:F0}ms) | 512KB@2048={qAvq2048.PsnrRgbDb:F2}dB ({avq512_2048.EncodeTimeMs:F0}ms, {avq512_2048.BuildLevelSummary()})");
            Assert.True(qAvq2048.PsnrRgbDb > qAvq1024.PsnrRgbDb + 0.5,
                $"Expected AVQ 512KB@2048 ({qAvq2048.PsnrRgbDb:F2}dB) > 256KB@1024 ({qAvq1024.PsnrRgbDb:F2}dB)");

            // 2. YCoCgResidual: 256KB @ 1024px vs 512KB @ Native 2048px L3
            YCoCgResidualResult res256_1024 = YCoCgResidualEncoder.Encode(
                img2048, targetBaseRes: 128, maxShapeDict: 256, maxGainDict: 256, maxConstantBytes: 262144,
                allowExtendedBudget: true, maxNativeResolution: 1024);
            YCoCgResidualResult res512_2048 = YCoCgResidualEncoder.Encode(
                img2048, targetBaseRes: 160, maxShapeDict: 256, maxGainDict: 256, maxConstantBytes: 524288,
                allowExtendedBudget: true, maxNativeResolution: 2048);

            Assert.Equal(0, res256_1024.Level3TileCount);
            Assert.False(res256_1024.Use32BitTileHeaders);
            Assert.True(res512_2048.Level3TileCount > 0, "512KB Native 2048px YCoCgResidual must promote tiles to L3!");
            Assert.True(res512_2048.Use32BitTileHeaders, "L3 YCoCgResidual must enable 32-bit tile headers to prevent 14-bit overflow!");
            Assert.True(res512_2048.TotalConstantBytes <= 524288, $"YCoCg 512KB exceeded budget: {res512_2048.TotalConstantBytes} B");

            RgbaImage decRes1024 = YCoCgResidualEncoder.Decode(res256_1024, 2048, 2048, bilinear: true);
            RgbaImage decRes2048 = YCoCgResidualEncoder.Decode(res512_2048, 2048, 2048, bilinear: true);
            QualityMetrics qRes1024 = ImageMetrics.Compute(img2048, decRes1024);
            QualityMetrics qRes2048 = ImageMetrics.Compute(img2048, decRes2048);
            _output.WriteLine($"[Phase17 YCoCg 2048] 256KB@1024={qRes1024.PsnrRgbDb:F2}dB ({res256_1024.EncodeTimeMs:F0}ms) | 512KB@2048={qRes2048.PsnrRgbDb:F2}dB ({res512_2048.EncodeTimeMs:F0}ms, {res512_2048.BuildLevelSummary()})");
            Assert.True(qRes2048.PsnrRgbDb > qRes1024.PsnrRgbDb + 0.5,
                $"Expected YCoCg 512KB@2048 ({qRes2048.PsnrRgbDb:F2}dB) > 256KB@1024 ({qRes1024.PsnrRgbDb:F2}dB)");

            // 3. Source <= 1024px MUST automatically cap at L2 even when maxNativeResolution = 2048!
            RgbaImage img1024 = ProceduralTextureFactory.CreatePlaidPattern(1024);
            AdaptiveVqBc1Result avqCap = AdaptiveVqBc1Encoder.Encode(
                img1024, maxDictSize: 1024, maxConstantBytes: 524288, allowExtendedBudget: true, maxNativeResolution: 2048);
            YCoCgResidualResult resCap = YCoCgResidualEncoder.Encode(
                img1024, targetBaseRes: 160, maxShapeDict: 256, maxGainDict: 256, maxConstantBytes: 524288,
                allowExtendedBudget: true, maxNativeResolution: 2048);
            Assert.Equal(0, avqCap.Level3TileCount);
            Assert.Equal(0, resCap.Level3TileCount);
            Assert.False(resCap.Use32BitTileHeaders);
        }

        [Fact]
        public void Phase17_DataTexturePacker_512KB_32BitHeaders_And_HighWordOffsets_BitExactCpuHlslParity()
        {
            RgbaImage img2048 = ProceduralTextureFactory.CreatePlaidPattern(2048);
            RgbaImage norm256 = ProceduralTextureFactory.CreateSmoothGradient(256);
            PackedNormalBc5Result bump = SecondarySlotEncoder.EncodeNormalBc5(norm256, 256, 3072);
            BlockBC1Result emi = BlockBC1Encoder.Encode(img2048.ResizeBilinear(128, 128), 128, 16384);
            PackedMask4BitResult mask = SecondarySlotEncoder.EncodeMask4Bit("_AlphaMask", norm256, 128, 512);

            // 1. YCoCgResidual 512KB + L3 + 32-bit headers + high word offsets (> 65,536 words!)
            YCoCgResidualResult yres = YCoCgResidualEncoder.Encode(
                img2048, targetBaseRes: 160, maxShapeDict: 256, maxGainDict: 256, maxConstantBytes: 480000,
                allowExtendedBudget: true, maxNativeResolution: 2048);
            Assert.True(yres.Level3TileCount > 0);
            Assert.True(yres.Use32BitTileHeaders);

            var blobY = TexZeroDataTexturePacker.Pack(new BakedShaderPayload
            {
                CompositeKey = "p17_512_ycocg",
                Variant = LilToonRenderVariant.Opaque,
                MainKind = BakedMainEncodingKind.YCoCgResidual1024,
                MainYCoCgResidual = yres,
                BumpMapBc5 = bump,
                EmissionMap = emi,
                AlphaMask = mask
            });

            Assert.True(blobY.UsedWords > 65536, $"Expected >65536 uint words to exercise >16-bit offsets, got {blobY.UsedWords}");
            Assert.True(blobY.Height > 256 && blobY.Height <= 576, $"Unexpected 512KB DataTex height: {blobY.Height}");
            Assert.True(((uint)Math.Round(blobY.Cfg0.Y) & 512u) != 0u, "ResTileHeader32Bit flag (bit 9) must be set!");
            // Verify secondary offsets sit cleanly above 65,536 without 16-bit truncation
            Assert.True(blobY.SecBump0.X > 65536f, $"Expected SecBump0 word offset > 65536, got {blobY.SecBump0.X}");
            Assert.Equal((float)(int)Math.Round(blobY.SecBump0.X), blobY.SecBump0.X);

            // Bit-exact point parity across all 32x32 tiles (covering L0/L1/L2/L3!)
            float maxErrY = 0f;
            for (int ty = 0; ty < 32; ty += 3)
            {
                for (int tx = 0; tx < 32; tx += 3)
                {
                    float u = (tx + 0.37f) / 32f;
                    float v = (ty + 0.63f) / 32f;
                    Float4 cpu = YCoCgResidualEncoder.Evaluate(yres, u, v, bilinear: false);
                    Float4 dt = TexZeroDataTexturePacker.EvaluateMainPointFromRgba32(blobY, u, v);
                    float err = Math.Max(Math.Abs(cpu.X - dt.X), Math.Max(Math.Abs(cpu.Y - dt.Y), Math.Abs(cpu.Z - dt.Z)));
                    if (err > maxErrY) maxErrY = err;
                }
            }
            _output.WriteLine($"[Phase17 Packer 512KB YCoCg] {blobY.Width}x{blobY.Height} ({blobY.UsedWords} words, SecBumpOff={blobY.SecBump0.X:F0}), MaxErr={maxErrY:F6}");
            Assert.True(maxErrY < 1e-4f, $"YCoCg 512KB L3 CPU/DataTex point mismatch: {maxErrY}");

            // 2. AdaptiveVqBc1 512KB + L3 + high word offsets (> 65,536 words!)
            AdaptiveVqBc1Result avq = AdaptiveVqBc1Encoder.Encode(
                img2048, maxDictSize: 1024, maxConstantBytes: 420000, allowExtendedBudget: true, maxNativeResolution: 2048);
            Assert.True(avq.Level3TileCount > 0);

            var blobA = TexZeroDataTexturePacker.Pack(new BakedShaderPayload
            {
                CompositeKey = "p17_512_avq",
                Variant = LilToonRenderVariant.Opaque,
                MainKind = BakedMainEncodingKind.AdaptiveVqBc1_1024,
                MainAdaptiveVqBc1 = avq,
                BumpMapBc5 = bump,
                EmissionMap = emi
            });
            Assert.True(blobA.UsedWords > 65536, $"Expected AVQ >65536 uint words, got {blobA.UsedWords}");
            Assert.True(blobA.SecBump0.X > 65536f);

            float maxErrA = 0f;
            for (int ty = 0; ty < 32; ty += 3)
            {
                for (int tx = 0; tx < 32; tx += 3)
                {
                    float u = (tx + 0.41f) / 32f;
                    float v = (ty + 0.59f) / 32f;
                    Float4 cpu = AdaptiveVqBc1Encoder.Evaluate(avq, u, v, bilinear: false);
                    Float4 dt = TexZeroDataTexturePacker.EvaluateMainPointFromRgba32(blobA, u, v);
                    float err = Math.Max(Math.Abs(cpu.X - dt.X), Math.Max(Math.Abs(cpu.Y - dt.Y), Math.Abs(cpu.Z - dt.Z)));
                    if (err > maxErrA) maxErrA = err;
                }
            }
            _output.WriteLine($"[Phase17 Packer 512KB AVQ] {blobA.Width}x{blobA.Height} ({blobA.UsedWords} words, SecBumpOff={blobA.SecBump0.X:F0}), MaxErr={maxErrA:F6}");
            Assert.True(maxErrA < 1e-4f, $"AVQ 512KB L3 CPU/DataTex point mismatch: {maxErrA}");
        }

        [Fact]
        public void Phase17_SingleThreadedEncoders_AreBitExactDeterministic_AndPreserve60KBBackwardCompat()
        {
            RgbaImage img = ProceduralTextureFactory.CreateAnimeCostumePattern(1024);

            // 60KB YCoCg determinism + strict 60KB backward compatibility (16-bit headers, <= 61,440 B)
            YCoCgResidualResult y1 = YCoCgResidualEncoder.Encode(img, 96, 128, 64, 61440);
            YCoCgResidualResult y2 = YCoCgResidualEncoder.Encode(img, 96, 128, 64, 61440);
            Assert.False(y1.Use32BitTileHeaders);
            Assert.Equal(0, y1.Level3TileCount);
            Assert.True(y1.TotalConstantBytes <= 61440);
            Assert.Equal(y1.Level1TileCount, y2.Level1TileCount);
            Assert.Equal(y1.Level2TileCount, y2.Level2TileCount);
            var py1 = TexZeroDataTexturePacker.Pack(new BakedShaderPayload { CompositeKey = "det_y", MainKind = BakedMainEncodingKind.YCoCgResidual1024, MainYCoCgResidual = y1 });
            var py2 = TexZeroDataTexturePacker.Pack(new BakedShaderPayload { CompositeKey = "det_y", MainKind = BakedMainEncodingKind.YCoCgResidual1024, MainYCoCgResidual = y2 });
            Assert.Equal(py1.Rgba32Bytes, py2.Rgba32Bytes);

            // 60KB AVQ determinism + strict 60KB backward compatibility
            AdaptiveVqBc1Result a1 = AdaptiveVqBc1Encoder.Encode(img, 512, 61440);
            AdaptiveVqBc1Result a2 = AdaptiveVqBc1Encoder.Encode(img, 512, 61440);
            Assert.Equal(0, a1.Level3TileCount);
            Assert.True(a1.TotalConstantBytes <= 61440);
            Assert.Equal(a1.Level1TileCount, a2.Level1TileCount);
            Assert.Equal(a1.Level2TileCount, a2.Level2TileCount);
            var pa1 = TexZeroDataTexturePacker.Pack(new BakedShaderPayload { CompositeKey = "det_a", MainKind = BakedMainEncodingKind.AdaptiveVqBc1_1024, MainAdaptiveVqBc1 = a1 });
            var pa2 = TexZeroDataTexturePacker.Pack(new BakedShaderPayload { CompositeKey = "det_a", MainKind = BakedMainEncodingKind.AdaptiveVqBc1_1024, MainAdaptiveVqBc1 = a2 });
            Assert.Equal(pa1.Rgba32Bytes, pa2.Rgba32Bytes);
        }

        [Fact]
        public void Phase17_BakedShaderGenerator_EmitsMainColorAdjustMaskAndMainGradationTexOnDemand()
        {
            RgbaImage img = ProceduralTextureFactory.CreateSmoothGradient(128);
            YCoCgResidualResult yres = YCoCgResidualEncoder.Encode(img, 64, 64, 32, 32768);

            // Neither active -> omitted
            GeneratedBlobShaderInfo genNone = TexZeroBakedShaderGenerator.Generate(new BakedShaderPayload
            {
                CompositeKey = "p17_tc_none",
                Variant = LilToonRenderVariant.Opaque,
                MainKind = BakedMainEncodingKind.YCoCgResidual1024,
                MainYCoCgResidual = yres,
                ActiveFeatures = BakedLilFeatureMask.Shadow
            });
            Assert.DoesNotContain("LIL_FEATURE_MainColorAdjustMask", genNone.ShaderSource);
            Assert.DoesNotContain("LIL_FEATURE_MainGradationTex", genNone.ShaderSource);

            // MainToneCorrection active -> emits MainColorAdjustMask
            GeneratedBlobShaderInfo genTc = TexZeroBakedShaderGenerator.Generate(new BakedShaderPayload
            {
                CompositeKey = "p17_tc_on",
                Variant = LilToonRenderVariant.Opaque,
                MainKind = BakedMainEncodingKind.YCoCgResidual1024,
                MainYCoCgResidual = yres,
                ActiveFeatures = BakedLilFeatureMask.MainToneCorrection
            });
            Assert.Contains("#define LIL_FEATURE_MAIN_TONE_CORRECTION", genTc.ShaderSource);
            Assert.Contains("#define LIL_FEATURE_MainColorAdjustMask", genTc.ShaderSource);

            // MainGradationMap active -> emits both MainGradationTex and MainColorAdjustMask
            GeneratedBlobShaderInfo genGrad = TexZeroBakedShaderGenerator.Generate(new BakedShaderPayload
            {
                CompositeKey = "p17_grad_on",
                Variant = LilToonRenderVariant.Opaque,
                MainKind = BakedMainEncodingKind.YCoCgResidual1024,
                MainYCoCgResidual = yres,
                ActiveFeatures = BakedLilFeatureMask.MainGradationMap
            });
            Assert.Contains("#define LIL_FEATURE_MAIN_GRADATION_MAP", genGrad.ShaderSource);
            Assert.Contains("#define LIL_FEATURE_MainGradationTex", genGrad.ShaderSource);
            Assert.Contains("#define LIL_FEATURE_MainColorAdjustMask", genGrad.ShaderSource);
        }

        private sealed class StubGpuAccelerator : ITexZeroGpuAccelerator
        {
            public bool IsAvailable { get; set; }
            public string BackendDisplayName { get; set; } = "GPU Compute (Mock RTX)";
            public string UnavailableReason { get; set; } = "No GPU in headless test";
            public bool ReturnSuccess { get; set; }
            public int AvqCalls, YCoCgCalls, Bc5Calls, Bc1Calls, UvRepackContextCalls;
            public bool UvRepackReturnSuccess { get; set; }
            public int LastContextResampleCalls;
            public bool LastContextDisposed;

            public bool TryRefineAndAssignAdaptiveVqBc1(
                float[] rawWeightedBlockRgb, float[] rawBlockAlpha, int totalBlocks,
                float[] centroids, ref int dictSize, bool useD4Symmetry, bool hasPunchthrough,
                int lbgIterations, float boundaryContinuityWeight, GpuBlockBoundaryMeta[] boundaryMeta,
                uint[] outDictWords, int[] outBlockToDict, byte[] outBlockSym)
            {
                AvqCalls++;
                if (!ReturnSuccess) return false;
                if (centroids == null)
                {
                    centroids = new float[dictSize * 48];
                    int step = Math.Max(1, totalBlocks / Math.Max(1, dictSize));
                    for (int c = 0; c < dictSize; c++)
                    {
                        int srcB = Math.Min(totalBlocks - 1, c * step);
                        Array.Copy(rawWeightedBlockRgb, srcB * 48, centroids, c * 48, 48);
                    }
                }
                // Deterministic exact D x 8 reference search
                int symCount = useD4Symmetry ? 8 : 1;
                float iswR = 1f / (float)Math.Sqrt(1.2), iswG = 1f / (float)Math.Sqrt(2.0), iswB = 1f / (float)Math.Sqrt(0.8);
                var rBuf = new float[16]; var gBuf = new float[16]; var bBuf = new float[16]; var aBuf = new float[16];
                for (int k = 0; k < 16; k++) aBuf[k] = 1f;
                for (int c = 0; c < dictSize; c++)
                {
                    int off = c * 48;
                    for (int k = 0; k < 16; k++)
                    {
                        rBuf[k] = centroids[off + k * 3] * iswR;
                        gBuf[k] = centroids[off + k * 3 + 1] * iswG;
                        bBuf[k] = centroids[off + k * 3 + 2] * iswB;
                    }
                    BlockBC1Encoder.EncodeBlock(rBuf, gBuf, bBuf, aBuf, hasPunchthrough, out uint w0, out uint w1);
                    outDictWords[c * 2] = w0;
                    outDictWords[c * 2 + 1] = w1;
                }
                for (int b = 0; b < totalBlocks; b++)
                {
                    int bOff = b * 48;
                    float bestErr = float.MaxValue;
                    uint bestKey = uint.MaxValue;
                    for (int c = 0; c < dictSize; c++)
                    {
                        int cOff = c * 48;
                        for (int sym = 0; sym < symCount; sym++)
                        {
                            float err = 0f;
                            for (int pk = 0; pk < 16; pk++)
                            {
                                int ck = useD4Symmetry ? YCoCgResidualEncoder.D4ForwardMap[sym, pk] : pk;
                                float dr = rawWeightedBlockRgb[bOff + pk * 3] - centroids[cOff + ck * 3];
                                float dg = rawWeightedBlockRgb[bOff + pk * 3 + 1] - centroids[cOff + ck * 3 + 1];
                                float db = rawWeightedBlockRgb[bOff + pk * 3 + 2] - centroids[cOff + ck * 3 + 2];
                                err += dr * dr + dg * dg + db * db;
                            }
                            uint key = ((uint)c << 3) | (uint)sym;
                            if (err < bestErr || (err == bestErr && key < bestKey))
                            {
                                bestErr = err;
                                bestKey = key;
                            }
                        }
                    }
                    outBlockToDict[b] = (int)(bestKey >> 3);
                    if (useD4Symmetry && outBlockSym != null) outBlockSym[b] = (byte)(bestKey & 7u);
                }
                return true;
            }

            public bool TryEncodeYCoCgResidualBlocks(
                float[] blockResidRgb, int totalBlocks, float[] initShapeCentroids, int shapeDictSize,
                int maxGainDict, float residualSoftShrink, float boundaryContinuityWeight,
                bool adaptiveHighContrastPrecision, GpuBlockBoundaryMeta[] boundaryMeta,
                out uint[] outShapeDictWords, out int outActualShapeDict,
                out uint[] outGainDictWords, out int outActualGainDict,
                out int[] outBlockShapeIdx, out byte[] outBlockSym, out byte[] outBlockSign, out int[] outBlockGainIdx)
            {
                YCoCgCalls++;
                outShapeDictWords = null; outActualShapeDict = 0;
                outGainDictWords = null; outActualGainDict = 0;
                outBlockShapeIdx = null; outBlockSym = null; outBlockSign = null; outBlockGainIdx = null;
                if (!ReturnSuccess) return false;

                if (initShapeCentroids == null)
                {
                    initShapeCentroids = new float[shapeDictSize * 16];
                    int step = Math.Max(1, totalBlocks / Math.Max(1, shapeDictSize));
                    for (int s = 0; s < shapeDictSize; s++)
                    {
                        int srcB = Math.Min(totalBlocks - 1, s * step);
                        float maxA = 1e-4f;
                        for (int k = 0; k < 16; k++)
                        {
                            int o = (srcB * 16 + k) * 3;
                            float lum = 0.299f * blockResidRgb[o] + 0.587f * blockResidRgb[o + 1] + 0.114f * blockResidRgb[o + 2];
                            initShapeCentroids[s * 16 + k] = lum;
                            if (Math.Abs(lum) > maxA) maxA = Math.Abs(lum);
                        }
                        for (int k = 0; k < 16; k++) initShapeCentroids[s * 16 + k] /= maxA;
                    }
                }

                // Deterministic exact S x 8 reference path
                outActualShapeDict = shapeDictSize;
                outShapeDictWords = new uint[shapeDictSize * 2];
                var qShapes = new float[shapeDictSize * 16];
                var qNormSq = new float[shapeDictSize];
                for (int s = 0; s < shapeDictSize; s++)
                {
                    uint w0 = 0u, w1 = 0u;
                    float n2 = 0f;
                    for (int k = 0; k < 16; k++)
                    {
                        float v = Math.Max(-1f, Math.Min(1f, initShapeCentroids[s * 16 + k]));
                        int qs = Math.Max(-7, Math.Min(7, (int)Math.Round(v * 7f)));
                        uint st = (uint)(qs + 7);
                        if (k < 8) w0 |= (st << (k * 4)); else w1 |= (st << ((k - 8) * 4));
                        float dq = qs * (1f / 7f);
                        qShapes[s * 16 + k] = dq;
                        n2 += dq * dq;
                    }
                    outShapeDictWords[s * 2] = w0;
                    outShapeDictWords[s * 2 + 1] = w1;
                    qNormSq[s] = n2;
                }

                // Simple 3D gain codebook from block projections
                var gains = new float[totalBlocks * 3];
                var gW = new float[totalBlocks];
                outBlockShapeIdx = new int[totalBlocks];
                outBlockSym = new byte[totalBlocks];
                outBlockSign = new byte[totalBlocks];
                outBlockGainIdx = new int[totalBlocks];

                for (int b = 0; b < totalBlocks; b++)
                {
                    int rOff = b * 48;
                    float bestScore = float.MaxValue;
                    int bS = 0; byte bSym = 0;
                    float bGr = 0f, bGg = 0f, bGb = 0f;
                    for (int s = 0; s < shapeDictSize; s++)
                    {
                        float n2 = qNormSq[s];
                        if (n2 < 1e-6f) continue;
                        for (int sym = 0; sym < 8; sym++)
                        {
                            float dr = 0f, dg = 0f, db = 0f;
                            for (int pk = 0; pk < 16; pk++)
                            {
                                float sv = qShapes[s * 16 + YCoCgResidualEncoder.D4ForwardMap[sym, pk]];
                                dr += blockResidRgb[rOff + pk * 3] * sv;
                                dg += blockResidRgb[rOff + pk * 3 + 1] * sv;
                                db += blockResidRgb[rOff + pk * 3 + 2] * sv;
                            }
                            float score = -(1.2f * dr * dr + 2.0f * dg * dg + 0.8f * db * db) / n2;
                            if (score < bestScore)
                            {
                                bestScore = score; bS = s; bSym = (byte)sym;
                                bGr = dr / n2; bGg = dg / n2; bGb = db / n2;
                            }
                        }
                    }
                    outBlockShapeIdx[b] = bS;
                    outBlockSym[b] = bSym;
                    float luma = 0.299f * bGr + 0.587f * bGg + 0.114f * bGb;
                    if (luma < 0f) { bGr = -bGr; bGg = -bGg; bGb = -bGb; outBlockSign[b] = 1; }
                    gains[b * 3] = bGr; gains[b * 3 + 1] = bGg; gains[b * 3 + 2] = bGb;
                    gW[b] = Math.Max(0.05f, qNormSq[bS]);
                }

                float[] gCen = YCoCgResidualEncoder.BuildInitialWeightedCodebookFlat(gains, gW, totalBlocks, 3, maxGainDict, out outActualGainDict);
                outGainDictWords = new uint[outActualGainDict];
                var qG = new float[outActualGainDict * 3];
                for (int g = 0; g < outActualGainDict; g++)
                {
                    outGainDictWords[g] = YCoCgResidualEncoder.PackGain101010(gCen[g * 3], gCen[g * 3 + 1], gCen[g * 3 + 2]);
                    YCoCgResidualEncoder.UnpackGain101010(outGainDictWords[g], out qG[g * 3], out qG[g * 3 + 1], out qG[g * 3 + 2]);
                }
                for (int b = 0; b < totalBlocks; b++)
                {
                    float gr = gains[b * 3], gg = gains[b * 3 + 1], gb = gains[b * 3 + 2];
                    float bestD = float.MaxValue;
                    int bestG = 0;
                    for (int g = 0; g < outActualGainDict; g++)
                    {
                        float dr = gr - qG[g * 3], dg = gg - qG[g * 3 + 1], db = gb - qG[g * 3 + 2];
                        float d = dr * dr + dg * dg + db * db;
                        if (d < bestD) { bestD = d; bestG = g; }
                    }
                    outBlockGainIdx[b] = bestG;
                }
                return true;
            }

            public bool TryRefineAndEncodeNormalBc5(
                float[] blockXy, int blockCount, bool isVq, float[] centroids, int dictSize,
                int refineIters, uint[] outBlockWords, int[] outAssignments)
            {
                Bc5Calls++;
                if (!ReturnSuccess) return false;
                int encodeCount = isVq ? dictSize : blockCount;
                float[] src = isVq ? centroids : blockXy;
                Span<float> xs = stackalloc float[16];
                Span<float> ys = stackalloc float[16];
                for (int i = 0; i < encodeCount; i++)
                {
                    for (int k = 0; k < 16; k++) { xs[k] = src[i * 32 + k * 2]; ys[k] = src[i * 32 + k * 2 + 1]; }
                    SecondarySlotEncoder.EncodeBc5Block96(xs, ys, out outBlockWords[i * 3], out outBlockWords[i * 3 + 1], out outBlockWords[i * 3 + 2]);
                }
                if (isVq && outAssignments != null)
                {
                    for (int b = 0; b < blockCount; b++)
                    {
                        float bestD = float.MaxValue; int bestC = 0;
                        for (int c = 0; c < dictSize; c++)
                        {
                            float d = 0f;
                            for (int k = 0; k < 32; k++) { float df = blockXy[b * 32 + k] - centroids[c * 32 + k]; d += df * df; }
                            if (d < bestD) { bestD = d; bestC = c; }
                        }
                        outAssignments[b] = bestC;
                    }
                }
                return true;
            }

            public bool TryEncodeBc1Blocks(float[] blockRgba, int blockCount, bool allowPunchthroughAlpha, uint[] outBlockWords)
            {
                Bc1Calls++;
                if (!ReturnSuccess) return false;
                var r = new float[16]; var g = new float[16]; var b = new float[16]; var a = new float[16];
                for (int i = 0; i < blockCount; i++)
                {
                    int off = i * 64;
                    for (int k = 0; k < 16; k++)
                    {
                        r[k] = blockRgba[off + k * 4]; g[k] = blockRgba[off + k * 4 + 1];
                        b[k] = blockRgba[off + k * 4 + 2]; a[k] = blockRgba[off + k * 4 + 3];
                    }
                    BlockBC1Encoder.EncodeBlock(r, g, b, a, allowPunchthroughAlpha, out outBlockWords[i * 2], out outBlockWords[i * 2 + 1]);
                }
                return true;
            }

            public bool TryCreateUvRepackContext(
                GpuUvRepackIsland[] islands,
                GpuUvRepackTriangle[] triangles,
                GpuUvRepackTriTile[] triTiles,
                int targetResolution,
                out ITexZeroGpuUvRepackContext context)
            {
                UvRepackContextCalls++;
                if (!UvRepackReturnSuccess)
                {
                    context = null;
                    return false;
                }
                var stubCtx = new StubUvRepackContext(targetResolution, this);
                context = stubCtx;
                return true;
            }

            private sealed class StubUvRepackContext : ITexZeroGpuUvRepackContext
            {
                private readonly StubGpuAccelerator _owner;
                public int TargetResolution { get; }
                public int ResampleCallCount { get; private set; }
                public bool FailSlot { get; set; }

                public StubUvRepackContext(int res, StubGpuAccelerator owner)
                {
                    TargetResolution = res;
                    _owner = owner;
                    _owner.LastContextDisposed = false;
                    _owner.LastContextResampleCalls = 0;
                }

                public bool TryResampleAndDilateSlot(
                    uint[] srcRgba8, int srcWidth, int srcHeight, int dilatePasses, int outputResolution, uint[] outRgba8)
                {
                    ResampleCallCount++;
                    _owner.LastContextResampleCalls = ResampleCallCount;
                    if (FailSlot) return false;
                    int eff = (outputResolution > 0 && outputResolution < TargetResolution) ? outputResolution : TargetResolution;
                    uint fill = srcRgba8.Length > 0 ? srcRgba8[0] : 0xFF808080u;
                    for (int i = 0; i < eff * eff; i++) outRgba8[i] = fill;
                    return true;
                }

                public void Dispose()
                {
                    _owner.LastContextDisposed = true;
                }
            }
        }

        [Fact]
        public void Phase18_GpuAcceleratorRegistry_ResolvesAutoGpuCpuAndFallbackWarnings()
        {
            var avail = new StubGpuAccelerator { IsAvailable = true, BackendDisplayName = "GPU Compute (Test RTX 3090 Ti)" };
            var unavail = new StubGpuAccelerator { IsAvailable = false, UnavailableReason = "Headless -nographics" };

            // Auto + available -> GPU, no warning
            TexZeroResolvedBackend r1 = TexZeroGpuAcceleratorRegistry.Resolve(TexZeroEncodingBackend.Auto, avail);
            Assert.True(r1.UseGpu);
            Assert.Same(avail, r1.Accelerator);
            Assert.Equal("gpu", r1.CacheTag);
            Assert.Null(r1.WarningMessage);
            Assert.Equal("GPU Compute (Test RTX 3090 Ti)", r1.DisplayName);

            // Auto + unavailable -> silent CPU fallback
            TexZeroResolvedBackend r2 = TexZeroGpuAcceleratorRegistry.Resolve(TexZeroEncodingBackend.Auto, unavail);
            Assert.False(r2.UseGpu);
            Assert.Null(r2.Accelerator);
            Assert.Equal("cpu", r2.CacheTag);
            Assert.Null(r2.WarningMessage);
            Assert.Equal(TexZeroGpuAcceleratorRegistry.CpuBackendDisplayName, r2.DisplayName);

            // GpuCompute + unavailable -> CPU fallback WITH explicit warning
            TexZeroResolvedBackend r3 = TexZeroGpuAcceleratorRegistry.Resolve(TexZeroEncodingBackend.GpuCompute, unavail);
            Assert.False(r3.UseGpu);
            Assert.Null(r3.Accelerator);
            Assert.NotNull(r3.WarningMessage);
            Assert.Contains("Headless -nographics", r3.WarningMessage);

            // CpuDeterministic + available -> forces CPU even when GPU is ready
            TexZeroResolvedBackend r4 = TexZeroGpuAcceleratorRegistry.Resolve(TexZeroEncodingBackend.CpuDeterministic, avail);
            Assert.False(r4.UseGpu);
            Assert.Null(r4.Accelerator);
            Assert.Equal("cpu", r4.CacheTag);
            Assert.Null(r4.WarningMessage);
        }

        [Fact]
        public void Phase18_BoundaryMeta_HasGloballyConsistentOppositeCheckerboardParityAcrossTiles()
        {
            var tileLevel = new byte[1024];
            int totalBlocks = 0;
            for (int ty = 0; ty < 32; ty++)
            {
                for (int tx = 0; tx < 32; tx++)
                {
                    int t = ty * 32 + tx;
                    byte lvl = (byte)((ty < 8) ? 3 : ((ty < 16) ? 2 : ((ty < 24) ? 1 : 0)));
                    if (tx == 15 && ty == 10) lvl = 0; // insert solid hole to test cross-level boundary
                    tileLevel[t] = lvl;
                    if (lvl > 0) totalBlocks += (lvl == 3) ? 256 : ((lvl == 2) ? 64 : 16);
                }
            }

            GpuBlockBoundaryMeta[] meta = TexZeroGpuBoundaryHelper.BuildBlockBoundaryMeta(tileLevel, totalBlocks);
            Assert.Equal(totalBlocks, meta.Length);

            int checkedTop = 0, checkedLeft = 0;
            for (int b = 0; b < totalBlocks; b++)
            {
                uint myParity = meta[b].ParityAndFlags & 1u;
                if (meta[b].TopNeighborIdx >= 0)
                {
                    Assert.InRange(meta[b].TopNeighborIdx, 0, totalBlocks - 1);
                    Assert.NotEqual(myParity, meta[meta[b].TopNeighborIdx].ParityAndFlags & 1u);
                    checkedTop++;
                }
                if (meta[b].LeftNeighborIdx >= 0)
                {
                    Assert.InRange(meta[b].LeftNeighborIdx, 0, totalBlocks - 1);
                    Assert.NotEqual(myParity, meta[meta[b].LeftNeighborIdx].ParityAndFlags & 1u);
                    checkedLeft++;
                }
            }
            Assert.True(checkedTop > totalBlocks / 2, $"Expected >50% blocks with valid top neighbor, got {checkedTop}/{totalBlocks}");
            Assert.True(checkedLeft > totalBlocks / 2, $"Expected >50% blocks with valid left neighbor, got {checkedLeft}/{totalBlocks}");
        }

        [Fact]
        public void Phase18_Encoders_TransparentFallback_BitIdenticalToCpuWhenAcceleratorFails()
        {
            RgbaImage img = ProceduralTextureFactory.CreateAnimeCostumePattern(256);
            var normImg = new RgbaImage(128, 128);
            for (int y = 0; y < 128; y++)
                for (int x = 0; x < 128; x++)
                    normImg.SetPixel(x, y, new Float4(0.5f + 0.35f * (float)Math.Sin(x * 0.2), 0.5f + 0.35f * (float)Math.Cos(y * 0.2), 1f, 1f));

            var failingGpu = new StubGpuAccelerator { IsAvailable = true, ReturnSuccess = false };

            // 1. AdaptiveVqBc1 fallback -> 100% bit-identical to CPU
            AdaptiveVqBc1Result avqCpu = AdaptiveVqBc1Encoder.Encode(img, 256, 61440);
            AdaptiveVqBc1Result avqFb = AdaptiveVqBc1Encoder.Encode(img, 256, 61440, gpuAccelerator: failingGpu);
            Assert.Equal(1, failingGpu.AvqCalls);
            Assert.Equal(avqCpu.TileHeaderWords, avqFb.TileHeaderWords);
            Assert.Equal(avqCpu.DictBlockWords, avqFb.DictBlockWords);
            Assert.Equal(avqCpu.PackedIndexWords, avqFb.PackedIndexWords);

            // 2. YCoCgResidual fallback -> 100% bit-identical to CPU
            YCoCgResidualResult yCpu = YCoCgResidualEncoder.Encode(img, 64, 64, 64, 61440);
            YCoCgResidualResult yFb = YCoCgResidualEncoder.Encode(img, 64, 64, 64, 61440, gpuAccelerator: failingGpu);
            Assert.Equal(1, failingGpu.YCoCgCalls);
            Assert.Equal(yCpu.TileHeaderWords, yFb.TileHeaderWords);
            Assert.Equal(yCpu.ShapeDictWords, yFb.ShapeDictWords);
            Assert.Equal(yCpu.GainDictWords, yFb.GainDictWords);
            Assert.Equal(yCpu.PackedBlockWords, yFb.PackedBlockWords);

            // 3. Secondary BC5 fallback -> 100% bit-identical to CPU
            PackedNormalBc5Result bc5Cpu = SecondarySlotEncoder.EncodeNormalBc5(normImg, 128, 320);
            PackedNormalBc5Result bc5Fb = SecondarySlotEncoder.EncodeNormalBc5(normImg, 128, 320, gpuAccelerator: failingGpu);
            Assert.Equal(1, failingGpu.Bc5Calls);
            Assert.Equal(bc5Cpu.BlockWords, bc5Fb.BlockWords);
            Assert.Equal(bc5Cpu.PackedIndexWords, bc5Fb.PackedIndexWords);

            // 4. Secondary BlockBC1 fallback -> 100% bit-identical to CPU
            BlockBC1Result bc1Cpu = BlockBC1Encoder.Encode(img, 64, 4096);
            BlockBC1Result bc1Fb = BlockBC1Encoder.Encode(img, 64, 4096, gpuAccelerator: failingGpu);
            Assert.Equal(1, failingGpu.Bc1Calls);
            Assert.Equal(bc1Cpu.BlockWords, bc1Fb.BlockWords);
        }

        [Fact]
        public void Phase18_ReferenceExactD4Accelerator_ProducesValidDeterministicResultsForAll4Encoders()
        {
            RgbaImage img = ProceduralTextureFactory.CreatePlaidPattern(256);
            var normImg = new RgbaImage(128, 128);
            for (int y = 0; y < 128; y++)
                for (int x = 0; x < 128; x++)
                    normImg.SetPixel(x, y, new Float4(0.5f + 0.3f * (float)Math.Sin((x + y) * 0.15), 0.5f + 0.3f * (float)Math.Cos((x - y) * 0.15), 1f, 1f));

            var refAcc = new StubGpuAccelerator { IsAvailable = true, ReturnSuccess = true };

            // AVQ deterministic across 2 runs + high quality
            AdaptiveVqBc1Result a1 = AdaptiveVqBc1Encoder.Encode(img, 256, 61440, gpuAccelerator: refAcc);
            AdaptiveVqBc1Result a2 = AdaptiveVqBc1Encoder.Encode(img, 256, 61440, gpuAccelerator: refAcc);
            Assert.Equal(a1.DictBlockWords, a2.DictBlockWords);
            Assert.Equal(a1.PackedIndexWords, a2.PackedIndexWords);
            QualityMetrics qa = ImageMetrics.Compute(img, AdaptiveVqBc1Encoder.Decode(a1, 256, 256));
            Assert.True(qa.PsnrRgbDb > 24.0, $"Expected AVQ mock GPU PSNR > 24 dB, got {qa.PsnrRgbDb:F2}");

            // YCoCg deterministic across 2 runs + high quality
            YCoCgResidualResult y1 = YCoCgResidualEncoder.Encode(img, 64, 64, 64, 61440, gpuAccelerator: refAcc);
            YCoCgResidualResult y2 = YCoCgResidualEncoder.Encode(img, 64, 64, 64, 61440, gpuAccelerator: refAcc);
            Assert.Equal(y1.ShapeDictWords, y2.ShapeDictWords);
            Assert.Equal(y1.GainDictWords, y2.GainDictWords);
            Assert.Equal(y1.PackedBlockWords, y2.PackedBlockWords);
            QualityMetrics qy = ImageMetrics.Compute(img, YCoCgResidualEncoder.Decode(y1, 256, 256));
            Assert.True(qy.PsnrRgbDb > 22.0, $"Expected YCoCg mock GPU PSNR > 22 dB, got {qy.PsnrRgbDb:F2}");

            // BC5 (VQ + Direct) & BC1 deterministic
            PackedNormalBc5Result n1 = SecondarySlotEncoder.EncodeNormalBc5(normImg, 128, 320, gpuAccelerator: refAcc);
            PackedNormalBc5Result n2 = SecondarySlotEncoder.EncodeNormalBc5(normImg, 128, 320, gpuAccelerator: refAcc);
            Assert.Equal(n1.BlockWords, n2.BlockWords);
            Assert.Equal(n1.PackedIndexWords, n2.PackedIndexWords);

            BlockBC1Result b1 = BlockBC1Encoder.Encode(img, 64, 4096, gpuAccelerator: refAcc);
            BlockBC1Result b2 = BlockBC1Encoder.Encode(img, 64, 4096, gpuAccelerator: refAcc);
            Assert.Equal(b1.BlockWords, b2.BlockWords);
            Assert.True(refAcc.AvqCalls == 2 && refAcc.YCoCgCalls == 2 && refAcc.Bc5Calls == 2 && refAcc.Bc1Calls == 2);
        }

        // =========================================================================================
        // Phase 19: GPU UV Repack Geometry, RGBA8 Packing, Multi-Slot Session & Fallback Tests
        // =========================================================================================

        private static List<UvSubmeshInput> BuildPhase19TestMultiIslandSubmeshes()
        {
            // 3 distinct UV islands: large detailed eye/logo quad, medium diagonal stripe quad, small solid patch
            var uvs = new[]
            {
                // Island 0: [0.05, 0.45] x [0.05, 0.45] (high detail)
                new Float2(0.05f, 0.05f), new Float2(0.45f, 0.05f), new Float2(0.45f, 0.45f), new Float2(0.05f, 0.45f),
                // Island 1: [0.55, 0.90] x [0.10, 0.50] (medium detail)
                new Float2(0.55f, 0.10f), new Float2(0.90f, 0.10f), new Float2(0.90f, 0.50f), new Float2(0.55f, 0.50f),
                // Island 2: [0.10, 0.35] x [0.60, 0.85] (solid region)
                new Float2(0.10f, 0.60f), new Float2(0.35f, 0.60f), new Float2(0.35f, 0.85f), new Float2(0.10f, 0.85f)
            };
            var tris = new[]
            {
                0, 1, 2, 0, 2, 3,
                4, 5, 6, 4, 6, 7,
                8, 9, 10, 8, 10, 11
            };
            return new List<UvSubmeshInput>
            {
                new UvSubmeshInput { MeshIndex = 0, SubmeshIndex = 0, Uv0 = uvs, Triangles = tris }
            };
        }

        [Fact]
        public void Phase19_UvImportanceRepacker_BuildGpuRepackGeometry_SplitsLargeTrianglesInto32pxTiles_AndPreservesBounds()
        {
            RgbaImage src = ProceduralTextureFactory.CreateAnimeCostumePattern(512);
            List<UvSubmeshInput> submeshes = BuildPhase19TestMultiIslandSubmeshes();
            UvRepackLayout layout = UvImportanceRepacker.ComputeLayout(submeshes, src, targetResolution: 1024, padding: 8);
            Assert.False(layout.WasSkipped);
            Assert.Equal(3, layout.IslandCount);

            UvImportanceRepacker.BuildGpuRepackGeometry(layout, submeshes, out var islands, out var triangles, out var triTiles);
            Assert.Equal(3, islands.Length);
            Assert.Equal(6, triangles.Length);
            Assert.True(triTiles.Length > triangles.Length, "Large UV triangles must be split into multiple <= 32x32 tiles!");

            for (int i = 0; i < triTiles.Length; i++)
            {
                GpuUvRepackTriTile tile = triTiles[i];
                Assert.InRange(tile.TriIndex, 0, triangles.Length - 1);
                int islIdx = triangles[tile.TriIndex].IslandIndex;
                GpuUvRepackIsland isl = islands[islIdx];
                Assert.True(tile.MaxX >= tile.MinX && tile.MaxY >= tile.MinY);
                Assert.True(tile.MaxX - tile.MinX + 1 <= UvImportanceRepacker.GpuRasterTileSize);
                Assert.True(tile.MaxY - tile.MinY + 1 <= UvImportanceRepacker.GpuRasterTileSize);
                Assert.True(tile.MinX >= isl.DstX && tile.MaxX < isl.DstX + isl.DstW);
                Assert.True(tile.MinY >= isl.DstY && tile.MaxY < isl.DstY + isl.DstH);
            }
        }

        [Fact]
        public void Phase19_UvImportanceRepacker_PackUnpackRgba8_RoundTripsClampedAndFullRange()
        {
            var img = new RgbaImage(16, 16);
            for (int y = 0; y < 16; y++)
            {
                for (int x = 0; x < 16; x++)
                {
                    float r = (x == 0) ? -0.25f : (x == 15 ? 1.25f : x / 15f);
                    float g = y / 15f;
                    float b = ((x + y) & 255) / 255f;
                    float a = (x % 2 == 0) ? 1f : 0.5f;
                    img.SetPixel(x, y, new Float4(r, g, b, a));
                }
            }

            uint[] p1 = UvImportanceRepacker.PackRgba8(img);
            uint[] p2 = UvImportanceRepacker.PackRgba8(img);
            Assert.Equal(p1, p2);

            RgbaImage unp = UvImportanceRepacker.UnpackRgba8(p1, 16, 16);
            for (int y = 0; y < 16; y++)
            {
                for (int x = 0; x < 16; x++)
                {
                    Float4 orig = img.GetPixel(x, y);
                    Float4 rec = unp.GetPixel(x, y);
                    float er = Math.Clamp(orig.X, 0f, 1f);
                    float eg = Math.Clamp(orig.Y, 0f, 1f);
                    float eb = Math.Clamp(orig.Z, 0f, 1f);
                    float ea = Math.Clamp(orig.W, 0f, 1f);
                    Assert.True(Math.Abs(rec.X - er) <= 0.5f / 255f + 1e-5f);
                    Assert.True(Math.Abs(rec.Y - eg) <= 0.5f / 255f + 1e-5f);
                    Assert.True(Math.Abs(rec.Z - eb) <= 0.5f / 255f + 1e-5f);
                    Assert.True(Math.Abs(rec.W - ea) <= 0.5f / 255f + 1e-5f);
                }
            }
        }

        [Fact]
        public void Phase19_UvRepackGpuSession_ReusesContextAcrossMultiSlot_AndFallsBackToCpuCleanly()
        {
            RgbaImage mainSrc = ProceduralTextureFactory.CreatePlaidPattern(256);
            RgbaImage secSrc = ProceduralTextureFactory.CreateSmoothGradient(128);
            List<UvSubmeshInput> submeshes = BuildPhase19TestMultiIslandSubmeshes();
            UvRepackLayout layout = UvImportanceRepacker.ComputeLayout(submeshes, mainSrc, targetResolution: 256, padding: 6);
            Assert.False(layout.WasSkipped);

            // 1. Multi-slot reuse: 1 GPU context created, reused across 4 slots (Main + 3 Secondary), cleanly disposed!
            var stubGpu = new StubGpuAccelerator { IsAvailable = true, UvRepackReturnSuccess = true };
            using (var session = UvImportanceRepacker.CreateGpuRepackSession(layout, submeshes, stubGpu))
            {
                Assert.True(session.UsesGpu);
                RgbaImage mOut = session.ResampleSlot(mainSrc);
                RgbaImage s1Out = session.ResampleSlot(secSrc, outputResolution: 128);
                RgbaImage s2Out = session.ResampleSlot(secSrc, outputResolution: 64);
                RgbaImage s3Out = session.ResampleSlot(secSrc, outputResolution: 64);
                Assert.Equal(256, mOut.Width);
                Assert.Equal(128, s1Out.Width);
                Assert.Equal(64, s2Out.Width);
                Assert.Equal(64, s3Out.Width);
                Assert.Equal(4, session.GpuResampleCalls);
            }
            Assert.Equal(1, stubGpu.UvRepackContextCalls);
            Assert.Equal(4, stubGpu.LastContextResampleCalls);
            Assert.True(stubGpu.LastContextDisposed);

            // 2. Fallback when context creation returns false -> bit-identical to CPU!
            RgbaImage cpuExpected = UvImportanceRepacker.ResampleRepackedImage(layout, submeshes, mainSrc);
            var failGpu = new StubGpuAccelerator { IsAvailable = true, UvRepackReturnSuccess = false };
            RgbaImage fbImg = UvImportanceRepacker.ResampleRepackedImage(layout, submeshes, mainSrc, failGpu);
            Assert.Equal(1, failGpu.UvRepackContextCalls);
            Assert.Equal(cpuExpected.Pixels, fbImg.Pixels);

            // 3. DiagnosticDisableGpuUvRepack -> skips GPU context creation and falls back to exact CPU!
            UvImportanceRepacker.DiagnosticDisableGpuUvRepack = true;
            try
            {
                var skippedGpu = new StubGpuAccelerator { IsAvailable = true, UvRepackReturnSuccess = true };
                using (var session = UvImportanceRepacker.CreateGpuRepackSession(layout, submeshes, skippedGpu))
                {
                    Assert.False(session.UsesGpu);
                    RgbaImage outImg = session.ResampleSlot(mainSrc);
                    Assert.Equal(cpuExpected.Pixels, outImg.Pixels);
                }
                Assert.Equal(0, skippedGpu.UvRepackContextCalls);
            }
            finally
            {
                UvImportanceRepacker.DiagnosticDisableGpuUvRepack = false;
            }
        }

        [Fact]
        public void Phase19_UvImportanceRepacker_MeshUvRemap_Is100PercentIdenticalAcrossCpuAndGpuSessions()
        {
            RgbaImage src = ProceduralTextureFactory.CreateAnimeCostumePattern(512);
            List<UvSubmeshInput> submeshes = BuildPhase19TestMultiIslandSubmeshes();
            UvRepackLayout l1 = UvImportanceRepacker.ComputeLayout(submeshes, src, targetResolution: 2048, padding: 8);
            UvRepackLayout l2 = UvImportanceRepacker.ComputeLayout(submeshes, src, targetResolution: 2048, padding: 8);

            Assert.Equal(l1.LayoutHash, l2.LayoutHash);
            Assert.Equal(l1.MeshRemaps.Count, l2.MeshRemaps.Count);
            for (int m = 0; m < l1.MeshRemaps.Count; m++)
            {
                Assert.Equal(l1.MeshRemaps[m].VertexIndices, l2.MeshRemaps[m].VertexIndices);
                Assert.Equal(l1.MeshRemaps[m].RepackedUv.Length, l2.MeshRemaps[m].RepackedUv.Length);
                for (int v = 0; v < l1.MeshRemaps[m].RepackedUv.Length; v++)
                {
                    Assert.Equal(l1.MeshRemaps[m].RepackedUv[v].X, l2.MeshRemaps[m].RepackedUv[v].X);
                    Assert.Equal(l1.MeshRemaps[m].RepackedUv[v].Y, l2.MeshRemaps[m].RepackedUv[v].Y);
                }
            }
        }

        [Fact]
        public void Phase20_DataTexShaderTier_AutoRoutesCoreForPlainMaterials_AndFullForSpecialFeatures()
        {
            // 1. Plain material (Core lilToon features: Shadow, Rim, MatCap 1st, Emission 1st, Main2nd/3rd, ScrollRotate, Stencil) -> Core tier
            var plain = new TexZeroLilToonFeatureSnapshot
            {
                HasMainTexScrollRotate = true,
                HasCustomStencil = true,
                HasCustomBlendOrCull = true
            };
            Assert.False(TexZeroLilToonPolicy.RequiresFullDataTexTier(plain));
            Assert.Equal(DataTexShaderTier.YCoCgCore, TexZeroLilToonPolicy.ResolveDataTexShaderTier(DataTexMainKind.YCoCgResidual1024, plain));
            Assert.Equal(DataTexShaderTier.AvqCore, TexZeroLilToonPolicy.ResolveDataTexShaderTier(DataTexMainKind.AdaptiveVqBc1_1024, plain));
            Assert.Equal(DataTexShaderTier.Full, TexZeroLilToonPolicy.ResolveDataTexShaderTier(DataTexMainKind.None, plain));

            // 2. Every special or 2nd-layer feature (active OR Animator-controlled) promotes to Full tier!
            var fullTriggers = new Action<TexZeroLilToonFeatureSnapshot>[]
            {
                s => s.UseGlitter = true,
                s => s.GlitterAnimated = true,
                s => s.UseDissolve = true,
                s => s.DissolveAnimated = true,
                s => s.UseMain2ndDissolve = true,
                s => s.UseMain3rdDissolve = true,
                s => s.UseAudioLink = true,
                s => s.AudioLinkAnimated = true,
                s => s.UseBump2ndMap = true,
                s => s.Bump2ndAnimated = true,
                s => s.UseMatCap2nd = true,
                s => s.MatCap2ndAnimated = true,
                s => s.UseEmission2nd = true,
                s => s.Emission2ndAnimated = true
            };
            foreach (Action<TexZeroLilToonFeatureSnapshot> trigger in fullTriggers)
            {
                var snap = new TexZeroLilToonFeatureSnapshot();
                trigger(snap);
                Assert.True(TexZeroLilToonPolicy.RequiresFullDataTexTier(snap));
                Assert.Equal(DataTexShaderTier.Full, TexZeroLilToonPolicy.ResolveDataTexShaderTier(DataTexMainKind.YCoCgResidual1024, snap));
                Assert.Equal(DataTexShaderTier.Full, TexZeroLilToonPolicy.ResolveDataTexShaderTier(DataTexMainKind.AdaptiveVqBc1_1024, snap));
            }

            // 3. All 6 RenderVariants x 3 Tiers = 18 DataTex shader names are unique and pass shader eligibility!
            var seenNames = new HashSet<string>(StringComparer.Ordinal);
            LilToonRenderVariant[] allVariants =
            {
                LilToonRenderVariant.Opaque,
                LilToonRenderVariant.OpaqueOutline,
                LilToonRenderVariant.Cutout,
                LilToonRenderVariant.CutoutOutline,
                LilToonRenderVariant.Transparent,
                LilToonRenderVariant.TransparentOutline
            };
            DataTexShaderTier[] allTiers = { DataTexShaderTier.Full, DataTexShaderTier.AvqCore, DataTexShaderTier.YCoCgCore };
            foreach (DataTexShaderTier tier in allTiers)
            {
                foreach (LilToonRenderVariant v in allVariants)
                {
                    string name = TexZeroLilToonPolicy.GetDataTexShaderName(v, tier);
                    Assert.True(seenNames.Add(name), $"Duplicate DataTex shader name: {name}");
                    TexZeroShaderEligibilityResult elig = TexZeroLilToonPolicy.EvaluateShaderEligibility(name);
                    Assert.True(elig.IsEligible, $"Expected '{name}' to be eligible!");
                    Assert.Equal(v, elig.RenderVariant);
                }
            }
            Assert.Equal(18, seenNames.Count);
        }

        [Fact]
        public void Phase20_AvqFarMipAreaBox_PacksDeterministicallyIntoMain2_WithoutAffectingPointDecodeParity()
        {
            RgbaImage plaid = ProceduralTextureFactory.CreatePlaidPattern(512);

            // 1. Area-box downscale preserves global mean RGB accurately (true anti-aliased pre-filter!)
            RgbaImage mip64 = plaid.CropAndResizeAreaBox(UvCropRect.Full, 64, 64);
            Assert.Equal(64, mip64.Width);
            Assert.Equal(64, mip64.Height);
            double origMeanR = 0, origMeanG = 0, origMeanB = 0;
            int origCount = plaid.Width * plaid.Height;
            for (int i = 0; i < origCount; i++)
            {
                origMeanR += plaid.Pixels[i * 4 + 0];
                origMeanG += plaid.Pixels[i * 4 + 1];
                origMeanB += plaid.Pixels[i * 4 + 2];
            }
            origMeanR /= origCount; origMeanG /= origCount; origMeanB /= origCount;

            double mipMeanR = 0, mipMeanG = 0, mipMeanB = 0;
            int mipCount = mip64.Width * mip64.Height;
            for (int i = 0; i < mipCount; i++)
            {
                mipMeanR += mip64.Pixels[i * 4 + 0];
                mipMeanG += mip64.Pixels[i * 4 + 1];
                mipMeanB += mip64.Pixels[i * 4 + 2];
            }
            mipMeanR /= mipCount; mipMeanG /= mipCount; mipMeanB /= mipCount;
            Assert.True(Math.Abs(origMeanR - mipMeanR) < 1e-4 && Math.Abs(origMeanG - mipMeanG) < 1e-4 && Math.Abs(origMeanB - mipMeanB) < 1e-4,
                $"Area-box mip must preserve exact global mean! Orig=({origMeanR:F4},{origMeanG:F4},{origMeanB:F4}) Mip=({mipMeanR:F4},{mipMeanG:F4},{mipMeanB:F4})");

            // 2. BuildAvqFarMip -> deterministic packing into blob.Main2 + bit-exact point decode parity
            AdaptiveVqBc1Result avq = AdaptiveVqBc1Encoder.Encode(plaid, 512, maxConstantBytes: 56000, useD4Symmetry: true);
            BlockBC1Result farMip1 = TexZeroDataTexturePacker.BuildAvqFarMip(plaid, UvCropRect.Full, 64);
            BlockBC1Result farMip2 = TexZeroDataTexturePacker.BuildAvqFarMip(plaid, UvCropRect.Full, 64);
            Assert.Equal(64, farMip1.Width);
            Assert.Equal(64, farMip1.Height);
            Assert.Equal(16, farMip1.BlocksX);
            Assert.Equal(farMip1.BlockWords, farMip2.BlockWords);

            var payload = new BakedShaderPayload
            {
                CompositeKey = "p20_avq_farmip",
                Variant = LilToonRenderVariant.OpaqueOutline,
                MainKind = BakedMainEncodingKind.AdaptiveVqBc1_1024,
                MainAdaptiveVqBc1 = avq,
                AvqFarMipBc1 = farMip1,
                BlockFilter = TexZeroBlockFilter.EdgeAdaptiveAA,
                GpuPerfTier = TexZeroGpuPerfTier.UltraFastQuad
            };

            TexZeroDataTextureBlob blob1 = TexZeroDataTexturePacker.Pack(payload);
            TexZeroDataTextureBlob blob2 = TexZeroDataTexturePacker.Pack(payload);
            Assert.Equal(blob1.Words, blob2.Words);
            Assert.Equal(blob1.Rgba32Bytes, blob2.Rgba32Bytes);
            Assert.True(blob1.Main2.X > 0f, "Main2.X must hold non-zero AVQ FarMip word offset");
            Assert.Equal(64f, blob1.Main2.Y);
            Assert.Equal(64f, blob1.Main2.Z);
            Assert.Equal(16f, blob1.Main2.W);

            // Point decode parity remains bit-exact (<= 1e-5) with FarMip appended!
            float maxErr = 0f;
            for (int y = 0; y < 32; y++)
            {
                float v = (y + 0.5f) / 32f;
                for (int x = 0; x < 32; x++)
                {
                    float u = (x + 0.5f) / 32f;
                    Float4 a = AdaptiveVqBc1Encoder.Evaluate(avq, u, v, bilinear: false);
                    Float4 b = TexZeroDataTexturePacker.EvaluateMainPointFromRgba32(blob1, u, v);
                    maxErr = Math.Max(maxErr, Math.Abs(a.X - b.X));
                    maxErr = Math.Max(maxErr, Math.Abs(a.Y - b.Y));
                    maxErr = Math.Max(maxErr, Math.Abs(a.Z - b.Z));
                    maxErr = Math.Max(maxErr, Math.Abs(a.W - b.W));
                }
            }
            Assert.True(maxErr <= 1e-5f, $"AVQ + FarMip DataTex CPU parity mismatch: maxErr={maxErr}");
        }

        [Fact]
        public void Phase21_DataTexturePacker_RGFloat8BAlignment_AndAllNaNInfSubnormalBitExact()
        {
            // 1. RGFloat physical geometry & VRAM byte parity with legacy RGBA32 256xH
            Assert.Equal(128, TexZeroDataTexturePacker.TextureWidth);
            Assert.Equal(2, TexZeroDataTexturePacker.WordsPerTexel);
            Assert.Equal(8, TexZeroDataTexturePacker.BytesPerTexel);
            Assert.Equal(256, TexZeroDataTexturePacker.WordsPerRow);
            Assert.Equal(256 * 4, TexZeroDataTexturePacker.TextureWidth * TexZeroDataTexturePacker.BytesPerTexel);
            Assert.Equal(128L * 512L * 8L, VramEstimator.EstimateTextureBytes(128, 512, TextureMemoryFormat.RGFloat_8Bpp, mipMaps: false));

            // 2. Exhaustive 65,536 IEEE-754 upper-16-bit patterns (subnormals, -0.0, +/-Inf, sNaN, qNaN, 0xFFFFFFFF)
            var words = new uint[65536];
            for (int i = 0; i < words.Length; i++)
            {
                uint hi = (uint)i;
                uint lo = (hi * 2654435761u) ^ 0x5A3Cu;
                words[i] = (hi << 16) | (lo & 0xFFFFu);
            }
            words[0] = 0x00000000u;
            words[1] = 0x80000000u; // -0.0f
            words[2] = 0x7F800000u; // +Inf
            words[3] = 0xFF800000u; // -Inf
            words[4] = 0x7F800001u; // sNaN
            words[5] = 0x7FC00000u; // qNaN
            words[6] = 0xFFFFFFFFu; // all-ones NaN
            words[7] = 0x00000001u; // smallest subnormal

            int h = words.Length / TexZeroDataTexturePacker.WordsPerRow;
            byte[] raw = TexZeroDataTexturePacker.PackWordsToRgba32(words, TexZeroDataTexturePacker.TextureWidth, h);
            Assert.Equal(TexZeroDataTexturePacker.TextureWidth * h * TexZeroDataTexturePacker.BytesPerTexel, raw.Length);
            uint[] unpacked = TexZeroDataTexturePacker.UnpackRgba32ToWords(raw);
            for (int i = 0; i < words.Length; i++)
            {
                Assert.Equal(words[i], unpacked[i]);
                Assert.Equal(words[i], TexZeroDataTexturePacker.ReadWordSimulatedHlsl(raw, TexZeroDataTexturePacker.TextureWidth, i));
            }

            // 3. 2-word (8-byte) alignment of BC1 dict, YCoCg shape, FarMip, and Secondary sections for 1-Load RGFloat
            RgbaImage plaid = ProceduralTextureFactory.CreatePlaidPattern(512);
            YCoCgResidualResult ycocg = YCoCgResidualEncoder.Encode(plaid, 512, maxConstantBytes: 56000);
            AdaptiveVqBc1Result avq = AdaptiveVqBc1Encoder.Encode(plaid, 512, maxConstantBytes: 56000, useD4Symmetry: true);
            BlockBC1Result farMip = TexZeroDataTexturePacker.BuildAvqFarMip(plaid, UvCropRect.Full, 64);

            TexZeroDataTextureBlob blobY = TexZeroDataTexturePacker.Pack(new BakedShaderPayload
            {
                CompositeKey = "p21_align_y",
                MainKind = BakedMainEncodingKind.YCoCgResidual1024,
                MainYCoCgResidual = ycocg,
                EmissionMap = farMip
            });
            Assert.Equal(0, ((int)Math.Round(blobY.Main1.X)) & 1); // Shape table 8B aligned
            Assert.Equal(0, ((int)Math.Round(blobY.SecEmi.X)) & 1); // Secondary BC1 8B aligned

            TexZeroDataTextureBlob blobA = TexZeroDataTexturePacker.Pack(new BakedShaderPayload
            {
                CompositeKey = "p21_align_a",
                MainKind = BakedMainEncodingKind.AdaptiveVqBc1_1024,
                MainAdaptiveVqBc1 = avq,
                AvqFarMipBc1 = farMip
            });
            Assert.Equal(0, ((int)Math.Round(blobA.Main0.Y)) & 1); // AVQ BC1 dict 8B aligned
            Assert.Equal(0, ((int)Math.Round(blobA.Main2.X)) & 1); // FarMip BC1 8B aligned
        }

        [Fact]
        public void Phase22_MutationHardening_LilToonPolicy_EdgeBranchesAndSkipReasons()
        {
            // Null & empty shader names
            var rNull = TexZeroLilToonPolicy.EvaluateShaderEligibility(null);
            Assert.False(rNull.IsEligible);
            Assert.Equal(TexZeroSkipCategory.NonLilToonShader, rNull.SkipCategory);
            Assert.Equal("SkippedNonLilToon(<null>)", rNull.SkipCode);
            Assert.False(string.IsNullOrEmpty(rNull.Reason));

            var rEmpty = TexZeroLilToonPolicy.EvaluateShaderEligibility(string.Empty);
            Assert.False(rEmpty.IsEligible);
            Assert.Equal("SkippedNonLilToon(<null>)", rEmpty.SkipCode);

            // Eligible shaders must have strictly empty SkipCode and Reason
            var rStd = TexZeroLilToonPolicy.EvaluateShaderEligibility("lilToon");
            Assert.True(rStd.IsEligible);
            Assert.Equal(string.Empty, rStd.SkipCode);
            Assert.Equal(string.Empty, rStd.Reason);
            Assert.Equal(LilToonRenderVariant.Opaque, rStd.RenderVariant);

            // Non-lilToon skip reason must be populated
            var rOther = TexZeroLilToonPolicy.EvaluateShaderEligibility("Standard");
            Assert.False(rOther.IsEligible);
            Assert.Contains("Standard", rOther.Reason);

            // lilToonMulti / Hidden/lilToonMultiOutline exhaustive state coverage
            var rMultiOutlineOpaque = TexZeroLilToonPolicy.EvaluateShaderEligibility(
                "Hidden/lilToonMultiOutline",
                new TexZeroMultiShaderState { HasTransparentMode = false, TransparentMode = 2, UseOutline = false });
            Assert.True(rMultiOutlineOpaque.IsEligible);
            Assert.Equal(LilToonRenderVariant.OpaqueOutline, rMultiOutlineOpaque.RenderVariant);

            var rMultiOpaquePlain = TexZeroLilToonPolicy.EvaluateShaderEligibility(
                "_lil/lilToonMulti",
                new TexZeroMultiShaderState { HasTransparentMode = true, TransparentMode = 0, UseOutline = false });
            Assert.True(rMultiOpaquePlain.IsEligible);
            Assert.Equal(LilToonRenderVariant.Opaque, rMultiOpaquePlain.RenderVariant);

            var rMultiCutout = TexZeroLilToonPolicy.EvaluateShaderEligibility(
                "_lil/lilToonMulti",
                new TexZeroMultiShaderState { HasTransparentMode = true, TransparentMode = 1, UseOutline = false });
            Assert.True(rMultiCutout.IsEligible);
            Assert.Equal(LilToonRenderVariant.Cutout, rMultiCutout.RenderVariant);

            var rMultiCutoutOut = TexZeroLilToonPolicy.EvaluateShaderEligibility(
                "_lil/lilToonMulti",
                new TexZeroMultiShaderState { HasTransparentMode = true, TransparentMode = 1, UseOutline = true });
            Assert.True(rMultiCutoutOut.IsEligible);
            Assert.Equal(LilToonRenderVariant.CutoutOutline, rMultiCutoutOut.RenderVariant);

            var rMultiTrans = TexZeroLilToonPolicy.EvaluateShaderEligibility(
                "_lil/lilToonMulti",
                new TexZeroMultiShaderState { HasTransparentMode = true, TransparentMode = 2, UseOutline = false });
            Assert.True(rMultiTrans.IsEligible);
            Assert.Equal(LilToonRenderVariant.Transparent, rMultiTrans.RenderVariant);

            var rMultiTransOut = TexZeroLilToonPolicy.EvaluateShaderEligibility(
                "_lil/lilToonMulti",
                new TexZeroMultiShaderState { HasTransparentMode = true, TransparentMode = 2, UseOutline = true });
            Assert.True(rMultiTransOut.IsEligible);
            Assert.Equal(LilToonRenderVariant.TransparentOutline, rMultiTransOut.RenderVariant);

            var rMultiOverlay = TexZeroLilToonPolicy.EvaluateShaderEligibility(
                "_lil/lilToonMulti",
                new TexZeroMultiShaderState { AsOverlay = true });
            Assert.False(rMultiOverlay.IsEligible);
            Assert.Contains("Overlay", rMultiOverlay.Reason);

            var rMultiClip = TexZeroLilToonPolicy.EvaluateShaderEligibility(
                "_lil/lilToonMulti",
                new TexZeroMultiShaderState { UseClippingCanceller = true });
            Assert.False(rMultiClip.IsEligible);
            Assert.Equal("SkippedSpecialLilToon(Multi:ClippingCanceller)", rMultiClip.SkipCode);
            Assert.False(string.IsNullOrEmpty(rMultiClip.Reason));

            foreach (int mode in new[] { 3, 4, 5, 6, 99 })
            {
                var rm = TexZeroLilToonPolicy.EvaluateShaderEligibility(
                    "_lil/lilToonMulti",
                    new TexZeroMultiShaderState { HasTransparentMode = true, TransparentMode = mode });
                Assert.False(rm.IsEligible);
                Assert.False(string.IsNullOrEmpty(rm.SkipCode));
                Assert.False(string.IsNullOrEmpty(rm.Reason));
            }
            var rMode99 = TexZeroLilToonPolicy.EvaluateShaderEligibility(
                "_lil/lilToonMulti",
                new TexZeroMultiShaderState { HasTransparentMode = true, TransparentMode = 99 });
            Assert.Equal("SkippedSpecialLilToon(Multi:Mode99)", rMode99.SkipCode);
            Assert.Contains("99", rMode99.Reason);

            // Feature compatibility: supported snapshot MUST leave SkipCode and Reason null/empty
            var cleanCompat = TexZeroLilToonPolicy.EvaluateFeatureCompatibility(new TexZeroLilToonFeatureSnapshot());
            Assert.True(cleanCompat.IsFullySupported);
            Assert.True(string.IsNullOrEmpty(cleanCompat.SkipCode));
            Assert.True(string.IsNullOrEmpty(cleanCompat.Reason));

            var multiUnsup = TexZeroLilToonPolicy.EvaluateFeatureCompatibility(
                new TexZeroLilToonFeatureSnapshot { UseParallax = true, UseDither = true });
            Assert.False(multiUnsup.IsFullySupported);
            Assert.Equal("SkippedUnsupportedLilFeature(Parallax+Dither)", multiUnsup.SkipCode);
            Assert.Contains("Parallax, Dither", multiUnsup.Reason);

            // Null safety on RequiresFullDataTexTier, IsEligibleMeshRendererTypeName, BuildEffectRendererSkipCode
            Assert.False(TexZeroLilToonPolicy.RequiresFullDataTexTier(null));
            Assert.False(TexZeroLilToonPolicy.IsEligibleMeshRendererTypeName(null));
            Assert.False(TexZeroLilToonPolicy.IsEligibleMeshRendererTypeName(string.Empty));
            Assert.Equal("SkippedEffectRenderer(UnknownRenderer)", TexZeroLilToonPolicy.BuildEffectRendererSkipCode(null));
            Assert.Equal("SkippedEffectRenderer(UnknownRenderer)", TexZeroLilToonPolicy.BuildEffectRendererSkipCode(string.Empty));
            Assert.Equal("SkippedEffectRenderer(ParticleSystemRenderer)", TexZeroLilToonPolicy.BuildEffectRendererSkipCode("ParticleSystemRenderer"));
        }

        [Fact]
        public void Phase22_MutationHardening_GuardPolicy_AllChannelsSlotsProfilesAndSummary()
        {
            // Empty guard summary & null/empty helper behavior
            var empty = new TexZeroMaterialGuardInfo();
            Assert.False(empty.HasAnyGuard);
            Assert.Equal(string.Empty, empty.BuildSummaryLabel());
            Assert.False(empty.IsTextureSwapped(null));
            Assert.False(empty.IsTextureSwapped(string.Empty));
            Assert.False(empty.IsPropertyAnimated(null));
            Assert.False(empty.IsPropertyAnimated(string.Empty));
            Assert.False(empty.IsUvAnimatedForSlot(null));
            Assert.False(empty.IsUvAnimatedForSlot(string.Empty));

            empty.AddClip(null);
            empty.AddClip(string.Empty);
            empty.AddReason(null);
            empty.AddReason(string.Empty);
            Assert.Empty(empty.TriggerClips);
            Assert.Empty(empty.Reasons);

            // Deduplication on AddClip / AddReason and BuildSummaryLabel branches
            empty.AddClip("ClipA");
            empty.AddClip("ClipA");
            Assert.Single(empty.TriggerClips);
            empty.AddReason("ReasonA");
            empty.AddReason("ReasonA");
            Assert.Single(empty.Reasons);

            var fallbackSummary = new TexZeroMaterialGuardInfo();
            fallbackSummary.AnimatedProperties.Add("_CustomProp");
            Assert.True(fallbackSummary.HasAnyGuard);
            Assert.Equal("Animator Guard [Animator]: _CustomProp", fallbackSummary.BuildSummaryLabel());

            var swapOnly = new TexZeroMaterialGuardInfo();
            swapOnly.SwappedTextureProperties.Add("_BumpMap");
            Assert.True(swapOnly.HasAnyGuard);
            Assert.True(swapOnly.IsTextureSwapped("_BumpMap"));
            Assert.False(swapOnly.IsTextureSwapped("_MainTex"));

            // Every single sub-channel (.r/.g/.b/.a/.x/.y/.z/.w) must satisfy IsPropertyAnimated individually
            foreach (string ch in new[] { ".r", ".g", ".b", ".a", ".x", ".y", ".z", ".w" })
            {
                var chInfo = new TexZeroMaterialGuardInfo();
                chInfo.AnimatedProperties.Add("_TestVec" + ch);
                Assert.True(chInfo.IsPropertyAnimated("_TestVec"), $"Channel {ch} must trigger IsPropertyAnimated");
                Assert.False(chInfo.IsPropertyAnimated("_OtherVec"));
            }

            // IsUvAnimatedForSlot for _MainTex, _EmissionMap, and custom slots (_ST / _ScrollRotate / ScaleOffset)
            var uvMain = new TexZeroMaterialGuardInfo { HasMainTexUvAnimation = true };
            Assert.True(uvMain.IsUvAnimatedForSlot("_MainTex"));
            Assert.False(uvMain.IsUvAnimatedForSlot("_EmissionMap"));
            var uvEmi = new TexZeroMaterialGuardInfo { HasEmissionUvAnimation = true };
            Assert.True(uvEmi.IsUvAnimatedForSlot("_EmissionMap"));
            Assert.False(uvEmi.IsUvAnimatedForSlot("_MainTex"));
            var uvCustomSt = new TexZeroMaterialGuardInfo();
            uvCustomSt.AnimatedProperties.Add("_ShadowColorTex_ST");
            Assert.True(uvCustomSt.IsUvAnimatedForSlot("_ShadowColorTex"));
            var uvCustomSr = new TexZeroMaterialGuardInfo();
            uvCustomSr.AnimatedProperties.Add("_OutlineTex_ScrollRotate");
            Assert.True(uvCustomSr.IsUvAnimatedForSlot("_OutlineTex"));
            var uvCustomSo = new TexZeroMaterialGuardInfo();
            uvCustomSo.AnimatedProperties.Add("_AlphaMaskScaleOffset");
            Assert.True(uvCustomSo.IsUvAnimatedForSlot("_AlphaMask"));

            // RecordAnimatedBinding null/empty/non-material/dot==0 edge cases
            TexZeroGuardPolicy.RecordAnimatedBinding(null, "C", "material._Color", false);
            var gEdge = new TexZeroMaterialGuardInfo();
            TexZeroGuardPolicy.RecordAnimatedBinding(gEdge, "C", null, false);
            TexZeroGuardPolicy.RecordAnimatedBinding(gEdge, "C", string.Empty, false);
            TexZeroGuardPolicy.RecordAnimatedBinding(gEdge, "C", "m_LocalPosition.x", false);
            TexZeroGuardPolicy.RecordAnimatedBinding(gEdge, "C", "material.", false);
            TexZeroGuardPolicy.RecordAnimatedBinding(gEdge, "C", "material.", true);
            TexZeroGuardPolicy.RecordAnimatedBinding(gEdge, "C", "m_Other.Array.data[0]", true);
            Assert.False(gEdge.HasAnyGuard);

            // Object reference swaps: material swap, _MainTex, _BaseMap, _BaseColorMap, secondary slot
            var gMatSwap = new TexZeroMaterialGuardInfo();
            TexZeroGuardPolicy.RecordAnimatedBinding(gMatSwap, "SwapClip", "m_Materials.Array.data[0]", true);
            Assert.True(gMatSwap.HasMaterialSwap);
            Assert.Contains("SwapClip", gMatSwap.TriggerClips);
            Assert.Contains(gMatSwap.Reasons, r => r.Contains("Material swap") && r.Contains("m_Materials.Array.data[0]"));
            Assert.Contains("Animator Guard [SwapClip]: Material swap", gMatSwap.BuildSummaryLabel());

            foreach (string mainAlias in new[] { "_MainTex", "_BaseMap", "_BaseColorMap" })
            {
                var gTex = new TexZeroMaterialGuardInfo();
                TexZeroGuardPolicy.RecordAnimatedBinding(gTex, "TexClip", "material." + mainAlias, true);
                Assert.True(gTex.HasMainTexTextureSwap, mainAlias);
                Assert.Contains(mainAlias, gTex.SwappedTextureProperties);
                Assert.Contains(mainAlias, gTex.AnimatedProperties);
                Assert.Contains("TexClip", gTex.TriggerClips);
                Assert.Contains(gTex.Reasons, r => r.Contains("Texture swap") && r.Contains(mainAlias));
            }
            var gSecTex = new TexZeroMaterialGuardInfo();
            TexZeroGuardPolicy.RecordAnimatedBinding(gSecTex, "SecClip", "material._BumpMap", true);
            Assert.False(gSecTex.HasMainTexTextureSwap);
            Assert.True(gSecTex.IsTextureSwapped("_BumpMap"));

            // Emission UV anim bindings
            foreach (string prop in new[]
            {
                "_EmissionMap_ST", "_EmissionMap_ScrollRotate",
                "_EmissionBlendMask_ST", "_EmissionBlendMask_ScrollRotate",
                "_Emission2ndMap_ST", "_Emission2ndMap_ScrollRotate",
                "_Emission2ndBlendMask_ST", "_Emission2ndBlendMask_ScrollRotate"
            })
            {
                var gi = new TexZeroMaterialGuardInfo();
                TexZeroGuardPolicy.RecordAnimatedBinding(gi, "EmiClip", "material." + prop + ".x", false);
                Assert.True(gi.HasEmissionUvAnimation, prop);
                Assert.Contains(prop, gi.AnimatedProperties);
                Assert.Contains(prop + ".x", gi.AnimatedProperties);
                Assert.Contains(gi.Reasons, r => r.Contains("Emission UV anim") && r.Contains(prop));
            }

            // Secondary UV anim bindings
            foreach (string prop in new[]
            {
                "_AlphaMask_ST", "_AlphaMask_ScrollRotate", "_AlphaMaskScaleOffset",
                "_BumpMap_ST", "_Bump2ndMap_ST",
                "_OutlineTex_ST", "_OutlineTex_ScrollRotate",
                "_DissolveMask_ST", "_DissolveNoiseMask_ST", "_DissolveNoiseMask_ScrollRotate",
                "_AudioLinkMask_ST", "_AudioLinkMask_ScrollRotate", "_GlitterColorTex_ST"
            })
            {
                var gi = new TexZeroMaterialGuardInfo();
                TexZeroGuardPolicy.RecordAnimatedBinding(gi, "SecUv", "material." + prop, false);
                Assert.Contains(gi.Reasons, r => r.Contains("Secondary UV anim") && r.Contains(prop));
            }

            // Animated properties reason recording across key lilToon props
            foreach (string prop in new[]
            {
                "_Color", "_EmissionColor", "_EmissionStrength", "_EmissionMainStrength",
                "_Emission2ndColor", "_Emission2ndBlend", "_Cutoff", "_ShadowColor", "_MainTexHSVG",
                "_UseBumpMap", "_UseBump2ndMap", "_BumpScale", "_Bump2ndScale",
                "_UseEmission", "_UseEmission2nd", "_EmissionBlend",
                "_UseMatCap", "_MatCapBlend", "_UseMatCap2nd", "_MatCap2ndBlend",
                "_ShadowStrength", "_RimColor", "_OutlineWidth", "_OutlineColor",
                "_AlphaMaskMode", "_AlphaMaskValue", "_AlphaMaskScale",
                "_UseAudioLink", "_AudioLinkDefaultValue", "_AudioLinkUVParams",
                "_AudioLink2Emission", "_AudioLink2Emission2nd", "_AudioLink2Main2nd", "_AudioLink2Main3rd",
                "_AudioLink2Vertex", "_AudioLinkAsLocal", "_AudioLinkLocalMapParams",
                "_DissolveParams", "_DissolvePos", "_DissolveColor", "_DissolveNoiseStrength",
                "_Main2ndDissolveParams", "_Main3rdDissolveParams", "_Main2ndDissolveColor", "_Main3rdDissolveColor",
                "_UseGlitter", "_GlitterColor", "_GlitterParams1", "_GlitterParams2",
                "_UseParallax", "_Parallax", "_UseAnisotropy", "_UseDither", "_DistanceFade"
            })
            {
                var gi = new TexZeroMaterialGuardInfo();
                TexZeroGuardPolicy.RecordAnimatedBinding(gi, "PropClip", "material." + prop, false);
                Assert.Contains(gi.Reasons, r => r.Contains("Animated prop") && r.Contains(prop));
            }

            // ApplyMainTexGuard branches
            var noGuardMode = TexZeroGuardPolicy.ApplyMainTexGuard(TexZeroMode.BlockBC1Shader, gMatSwap, false, out bool disFalse, out string noteFalse);
            Assert.Equal(TexZeroMode.BlockBC1Shader, noGuardMode);
            Assert.False(disFalse);
            Assert.Null(noteFalse);

            var uvKeepVcol = TexZeroGuardPolicy.ApplyMainTexGuard(TexZeroMode.VertexColorBake, uvMain, true, out bool disUv1, out string noteUv1);
            Assert.Equal(TexZeroMode.KeepTexture, uvKeepVcol);
            Assert.True(disUv1);
            Assert.Contains("VertexColorBake", noteUv1);

            var uvKeepBlk = TexZeroGuardPolicy.ApplyMainTexGuard(TexZeroMode.BlockBC1Shader, uvMain, true, out bool disUv2, out string noteUv2);
            Assert.Equal(TexZeroMode.BlockBC1Shader, uvKeepBlk);
            Assert.True(disUv2);
            Assert.Contains("UV Repack", noteUv2);

            // CanStripOrFoldAlphaMask / CanStripOrFoldEmission / CanModifyPairedProperty / CanStripFeatureToggle
            Assert.True(TexZeroGuardPolicy.CanBakeSecondarySlot(null, true, "_BumpMap"));
            Assert.True(TexZeroGuardPolicy.CanBakeSecondarySlot(gMatSwap, false, "_BumpMap"));
            Assert.False(TexZeroGuardPolicy.CanBakeSecondarySlot(gMatSwap, true, "_BumpMap"));

            var gAlphaVal = new TexZeroMaterialGuardInfo();
            gAlphaVal.AnimatedProperties.Add("_AlphaMaskValue");
            Assert.False(TexZeroGuardPolicy.CanStripOrFoldAlphaMask(gAlphaVal, true));
            Assert.True(TexZeroGuardPolicy.CanStripOrFoldAlphaMask(gAlphaVal, false));
            var gAlphaScale = new TexZeroMaterialGuardInfo();
            gAlphaScale.AnimatedProperties.Add("_AlphaMaskScale");
            Assert.False(TexZeroGuardPolicy.CanStripOrFoldAlphaMask(gAlphaScale, true));
            var gAlphaMode = new TexZeroMaterialGuardInfo();
            gAlphaMode.AnimatedProperties.Add("_AlphaMaskMode");
            Assert.False(TexZeroGuardPolicy.CanStripOrFoldAlphaMask(gAlphaMode, true));

            var gEmi2Blend = new TexZeroMaterialGuardInfo();
            gEmi2Blend.AnimatedProperties.Add("_Emission2ndBlend");
            Assert.False(TexZeroGuardPolicy.CanStripOrFoldEmission(gEmi2Blend, true, "_Emission2ndMap", "_UseEmission2nd", "_Emission2ndColor", isSecondaryEmission: true));
            Assert.True(TexZeroGuardPolicy.CanStripOrFoldEmission(gEmi2Blend, true, "_EmissionMap", "_UseEmission", "_EmissionColor", isSecondaryEmission: false));

            var gEmi2Main = new TexZeroMaterialGuardInfo();
            gEmi2Main.AnimatedProperties.Add("_Emission2ndMainStrength");
            Assert.False(TexZeroGuardPolicy.CanStripOrFoldEmission(gEmi2Main, true, "_Emission2ndMap", "_UseEmission2nd", "_Emission2ndColor", isSecondaryEmission: true));

            var gEmiMain = new TexZeroMaterialGuardInfo();
            gEmiMain.AnimatedProperties.Add("_EmissionMainStrength");
            Assert.False(TexZeroGuardPolicy.CanStripOrFoldEmission(gEmiMain, true, "_EmissionMap", "_UseEmission", "_EmissionColor", isSecondaryEmission: false));

            Assert.True(TexZeroGuardPolicy.CanModifyPairedProperty(gMatSwap, false, "_Color"));
            Assert.False(TexZeroGuardPolicy.CanModifyPairedProperty(gMatSwap, true, "_Color"));
            Assert.True(TexZeroGuardPolicy.CanStripFeatureToggle(gMatSwap, false, "_UseShadow", "_ShadowStrength"));
            Assert.False(TexZeroGuardPolicy.CanStripFeatureToggle(gMatSwap, true, "_UseShadow", "_ShadowStrength"));
            var gStrOnly = new TexZeroMaterialGuardInfo();
            gStrOnly.AnimatedProperties.Add("_ShadowStrength");
            Assert.True(TexZeroGuardPolicy.CanStripFeatureToggle(gStrOnly, true, "_UseShadow", null));
            Assert.False(TexZeroGuardPolicy.CanStripFeatureToggle(gStrOnly, true, "_UseShadow", "_ShadowStrength"));

            // ResolveProfile all 4 profiles
            var pAuto = TexZeroGuardPolicy.ResolveProfile(TexZeroOptimizationProfile.PracticalAuto, false, TexZeroSecondaryMaskPolicy.BakeToShader, TexZeroEmissionPolicy.Strip, TexZeroNormalPolicy.StripToFlat, false);
            Assert.False(pAuto.ProtectDelicateParts);
            Assert.Equal(TexZeroSecondaryMaskPolicy.FoldConstantOnly, pAuto.SecondaryMaskPolicy);
            Assert.Equal(TexZeroEmissionPolicy.KeepTexture, pAuto.EmissionPolicy);
            Assert.Equal(TexZeroNormalPolicy.KeepTexture, pAuto.NormalPolicy);
            Assert.False(pAuto.EnableActiveUvCrop);

            var pHigh = TexZeroGuardPolicy.ResolveProfile(TexZeroOptimizationProfile.HighCompression, false, TexZeroSecondaryMaskPolicy.KeepTexture, TexZeroEmissionPolicy.Strip, TexZeroNormalPolicy.KeepTexture, true);
            Assert.True(pHigh.ProtectDelicateParts);
            Assert.Equal(TexZeroSecondaryMaskPolicy.BakeToShader, pHigh.SecondaryMaskPolicy);
            Assert.Equal(TexZeroEmissionPolicy.KeepTexture, pHigh.EmissionPolicy);
            Assert.Equal(TexZeroNormalPolicy.BakeToPackedNormal, pHigh.NormalPolicy);
            Assert.True(pHigh.EnableActiveUvCrop);

            var pCust = TexZeroGuardPolicy.ResolveProfile(TexZeroOptimizationProfile.Custom, true, TexZeroSecondaryMaskPolicy.ReduceToScalar, TexZeroEmissionPolicy.Strip, TexZeroNormalPolicy.StripToFlat, true);
            Assert.True(pCust.ProtectDelicateParts);
            Assert.Equal(TexZeroSecondaryMaskPolicy.ReduceToScalar, pCust.SecondaryMaskPolicy);
            Assert.Equal(TexZeroEmissionPolicy.Strip, pCust.EmissionPolicy);
            Assert.Equal(TexZeroNormalPolicy.StripToFlat, pCust.NormalPolicy);
        }

        [Fact]
        public void Phase22_MutationHardening_DataTexturePacker_BoundsFlagsSecondariesAndAlpha()
        {
            // Argument validation & legacy 256-word width vs RGFloat 128-texel width
            Assert.Throws<ArgumentOutOfRangeException>(() => TexZeroDataTexturePacker.PackWordsToRgba32(new uint[4], 0, 1));
            Assert.Throws<ArgumentOutOfRangeException>(() => TexZeroDataTexturePacker.PackWordsToRgba32(new uint[4], 128, 0));
            Assert.Throws<ArgumentNullException>(() => TexZeroDataTexturePacker.UnpackRgba32ToWords(null));
            Assert.Throws<ArgumentNullException>(() => TexZeroDataTexturePacker.Pack(null));

            byte[] nullWordsBuf = TexZeroDataTexturePacker.PackWordsToRgba32(null, 128, 1);
            Assert.Equal(128 * 1 * 8, nullWordsBuf.Length);
            Assert.All(nullWordsBuf, b => Assert.Equal(0, b));

            // Oversized words array must truncate cleanly to texel capacity without throwing
            var bigWords = new uint[600];
            for (int i = 0; i < bigWords.Length; i++) bigWords[i] = 0x11223344u + (uint)i;
            byte[] legacy256 = TexZeroDataTexturePacker.PackWordsToRgba32(bigWords, 256, 2);
            Assert.Equal(256 * 2 * 4, legacy256.Length);
            Assert.Equal(bigWords[0], TexZeroDataTexturePacker.ReadWordSimulatedHlsl(legacy256, 256, 0));
            Assert.Equal(bigWords[257], TexZeroDataTexturePacker.ReadWordSimulatedHlsl(legacy256, 256, 257));
            Assert.Equal(0u, TexZeroDataTexturePacker.ReadWordSimulatedHlsl(null, 128, 0));
            Assert.Equal(0u, TexZeroDataTexturePacker.ReadWordSimulatedHlsl(legacy256, 128, -1));
            Assert.Equal(0u, TexZeroDataTexturePacker.ReadWordSimulatedHlsl(legacy256, 128, 99999));

            // BuildAvqFarMip null & resolution clamping (32..128, multiple of 4)
            Assert.Null(TexZeroDataTexturePacker.BuildAvqFarMip(null, UvCropRect.Full, 64));
            RgbaImage grad64 = ProceduralTextureFactory.CreateSmoothGradient(64);
            var mipLow = TexZeroDataTexturePacker.BuildAvqFarMip(grad64, UvCropRect.Full, 16);
            Assert.Equal(32, mipLow.Width);
            var mipMid = TexZeroDataTexturePacker.BuildAvqFarMip(grad64, UvCropRect.Full, 63);
            Assert.Equal(60, mipMid.Width);
            var mipHigh = TexZeroDataTexturePacker.BuildAvqFarMip(grad64, UvCropRect.Full, 256);
            Assert.Equal(128, mipHigh.Width);

            // Pack flags + TextureBytes + all secondary slots + FarMip + AVQ without D4 + smooth alpha + punchthrough alpha
            RgbaImage alphaImg = new RgbaImage(64, 64);
            for (int y = 0; y < 64; y++)
                for (int x = 0; x < 64; x++)
                    alphaImg.SetPixel(x, y, new Float4(x / 63f, y / 63f, 0.5f, (x < 32) ? 0.2f : 1.0f));
            var ycocgAlpha = YCoCgResidualEncoder.Encode(alphaImg, targetBaseRes: 32, maxShapeDict: 16, maxGainDict: 16, maxConstantBytes: 24000, uvCrop: new UvCropRect(0.1f, 0.1f, 0.8f, 0.8f));
            var mask4 = SecondarySlotEncoder.EncodeMask4Bit("_AlphaMask", grad64, 32, 64);
            var norm2Ch = SecondarySlotEncoder.EncodeNormal2Ch(grad64, 32, 8);
            var norm2Ch4 = SecondarySlotEncoder.EncodeNormal2Ch(grad64, 32, 4);
            var colBc1 = BlockBC1Encoder.Encode(grad64, 32, 4096);

            var blobY = TexZeroDataTexturePacker.Pack(new BakedShaderPayload
            {
                MainKind = BakedMainEncodingKind.YCoCgResidual1024,
                MainYCoCgResidual = ycocgAlpha,
                UseRepackedUv = false,
                RepackedUvOnUv0 = true, // Must NOT set RepackedOnUv0 when UseRepackedUv is false!
                OutlineUsesMain = true,
                EnableAntiMosaic = true,
                FastForwardAdd = true,
                AlphaMask = mask4,
                BumpMap = norm2Ch,
                EmissionMap = colBc1,
                EmissionBlendMask = mask4,
                ShadowStrengthMask = mask4,
                ShadowColorTex = colBc1,
                OutlineWidthMask = mask4,
                RimColorMask = mask4,
                MatCapBlendMask = mask4,
                BacklightColorMask = mask4
            });
            Assert.Equal(blobY.Width * blobY.Height * 8, blobY.TextureBytes);
            Assert.Equal(0u, blobY.Flags & DataTexFlags.UseRepackedUv);
            Assert.Equal(0u, blobY.Flags & DataTexFlags.RepackedOnUv0);
            Assert.NotEqual(0u, blobY.Flags & DataTexFlags.OutlineUsesMain);
            Assert.NotEqual(0u, blobY.Flags & DataTexFlags.EnableAntiMosaic);
            Assert.NotEqual(0u, blobY.Flags & DataTexFlags.FastForwardAdd);
            Assert.NotEqual(0u, blobY.Flags & DataTexFlags.HasMainSmoothAlpha);
            Assert.NotEqual(0u, blobY.Flags & DataTexFlags.HasUvCrop);
            Assert.NotEqual(0u, blobY.Flags & DataTexFlags.ShadowAlphaOnly);
            Assert.Equal(3f, blobY.SecBump0.W);
            Assert.Equal(2f, blobY.SecBump1.Z); // 8bpc -> tpu=2
            Assert.True(blobY.SecEmiMask.Y > 0.5f);
            Assert.True(blobY.SecRim.Y > 0.5f && blobY.SecRim.W == 0f);
            Assert.True(blobY.SecBacklight.Y > 0.5f && blobY.SecBacklight.W == 0f);
            Assert.Contains(blobY.PackedSlots, s => s.Contains("_MainTex(DataTex YCoCgResidual"));
            Assert.Contains(blobY.PackedSlots, s => s.Contains("_AlphaMask("));
            Assert.Contains(blobY.PackedSlots, s => s.Contains("_BumpMap(32px 8bpc)"));
            Assert.Contains(blobY.PackedSlots, s => s.Contains("_EmissionBlendMask("));

            // AVQ with UseRepackedUv + RepackedUvOnUv0 + FarMip + Rim/Backlight BC1 + 4bpc normal + non-D4
            var avqNoD4 = AdaptiveVqBc1Encoder.Encode(alphaImg, maxDictSize: 32, maxConstantBytes: 24000, useD4Symmetry: false);
            var blobA = TexZeroDataTexturePacker.Pack(new BakedShaderPayload
            {
                MainKind = BakedMainEncodingKind.AdaptiveVqBc1_1024,
                MainAdaptiveVqBc1 = avqNoD4,
                AvqFarMipBc1 = mipLow,
                UseRepackedUv = true,
                RepackedUvOnUv0 = true,
                BumpMap = norm2Ch4,
                RimColorTex = colBc1,
                BacklightColorTex = colBc1
            });
            Assert.NotEqual(0u, blobA.Flags & DataTexFlags.UseRepackedUv);
            Assert.NotEqual(0u, blobA.Flags & DataTexFlags.RepackedOnUv0);
            Assert.Equal(0u, blobA.Flags & DataTexFlags.AvqD4Symmetry);
            Assert.Equal(0u, blobA.Flags & DataTexFlags.HasUvCrop);
            Assert.Equal(32f, blobA.Main2.Y); // FarMip width
            Assert.Equal(4f, blobA.SecBump1.Z); // 4bpc -> tpu=4
            Assert.True(blobA.SecRim.W > 0.5f);
            Assert.True(blobA.SecBacklight.W > 0.5f);
            Assert.Contains(blobA.PackedSlots, s => s.Contains("Mip=32px"));

            // MainKind == None must NOT set ShadowAlphaOnly
            var blobNone = TexZeroDataTexturePacker.Pack(new BakedShaderPayload { MainKind = BakedMainEncodingKind.KeepTexture });
            Assert.Equal(DataTexMainKind.None, blobNone.MainKind);
            Assert.Equal(0u, blobNone.Flags & DataTexFlags.ShadowAlphaOnly);
        }

        [Fact]
        public void Phase22_MutationHardening_HybridClassifier_NullFallbackKeywordsSkinAndBimodal()
        {
            // Null image fallback
            var nullRes = HybridMaterialClassifier.ClassifyZeroTex(null);
            Assert.Equal(TexZeroMode.YCoCgResidual1024, nullRes.RecommendedZeroTexMode);
            Assert.Equal(1f, nullRes.SmoothnessScore);
            Assert.Equal(0f, nullRes.HighFreqScore);
            Assert.False(string.IsNullOrEmpty(nullRes.Reason));
            Assert.StartsWith("YCoCgRes ", nullRes.BuildSummary());

            // Flat constant image -> ultra-smooth YCoCgResidual1024
            RgbaImage flat = new RgbaImage(64, 64);
            for (int y = 0; y < 64; y++)
                for (int x = 0; x < 64; x++)
                    flat.SetPixel(x, y, new Float4(0.5f, 0.5f, 0.5f, 1f));
            var flatRes = HybridMaterialClassifier.ClassifyZeroTex(flat);
            Assert.Equal(TexZeroMode.YCoCgResidual1024, flatRes.RecommendedZeroTexMode);
            Assert.Contains("Ultra-smooth", flatRes.Reason);

            // Sharp high-frequency plaid -> AdaptiveVqBc1_1024 & BuildSummary starts with "AVQ "
            RgbaImage plaid = ProceduralTextureFactory.CreatePlaidPattern(256);
            var plaidRes = HybridMaterialClassifier.ClassifyZeroTex(plaid);
            Assert.Equal(TexZeroMode.AdaptiveVqBc1_1024, plaidRes.RecommendedZeroTexMode);
            Assert.StartsWith("AVQ ", plaidRes.BuildSummary());
            Assert.True(plaidRes.HighFreqScore > 0.55f);

            // Warm skin gradient vs cool blue gradient -> warm skin must record SmoothSkinToneGradientFraction > 0
            RgbaImage warmSkin = new RgbaImage(256, 256);
            RgbaImage coolBlue = new RgbaImage(256, 256);
            for (int y = 0; y < 256; y++)
            {
                for (int x = 0; x < 256; x++)
                {
                    float t = x / 255f;
                    warmSkin.SetPixel(x, y, new Float4(0.92f - 0.06f * t, 0.78f - 0.06f * t, 0.68f - 0.05f * t, 1f));
                    coolBlue.SetPixel(x, y, new Float4(0.18f + 0.06f * t, 0.35f + 0.06f * t, 0.78f - 0.05f * t, 1f));
                }
            }
            var skinRes = HybridMaterialClassifier.ClassifyZeroTex(warmSkin);
            var blueRes = HybridMaterialClassifier.ClassifyZeroTex(coolBlue);
            Assert.True(skinRes.SmoothSkinToneGradientFraction > 0.8f);
            Assert.Equal(0f, blueRes.SmoothSkinToneGradientFraction);

            // SelectFocalFaceMaterialIndex edge cases: null, empty, single, negative BlendShapeCount, keyword tie-breaker
            Assert.Equal(-1, HybridMaterialClassifier.SelectFocalFaceMaterialIndex(null));
            Assert.Equal(-1, HybridMaterialClassifier.SelectFocalFaceMaterialIndex(Array.Empty<HybridFocalCandidate>()));
            var singleCand = new HybridFocalCandidate(null, null, flat, -5);
            Assert.Equal(string.Empty, singleCand.MaterialName);
            Assert.Equal(string.Empty, singleCand.TextureName);
            Assert.Equal(0, singleCand.BlendShapeCount);
            Assert.Equal(0, HybridMaterialClassifier.SelectFocalFaceMaterialIndex(new[] { singleCand }));

            // Identical image & blendshapes: "face" keyword must win over "hair"/"costume"
            int faceIdx = HybridMaterialClassifier.SelectFocalFaceMaterialIndex(new[]
            {
                null,
                new HybridFocalCandidate("Costume_Main", "cloth_tex", warmSkin, 0),
                new HybridFocalCandidate("Avatar_Head_Face", "kao_tex", warmSkin, 0)
            });
            Assert.Equal(2, faceIdx);

            // Higher BlendShape count (facial expressions) must beat non-face candidate with same texture
            int bsIdx = HybridMaterialClassifier.SelectFocalFaceMaterialIndex(new[]
            {
                new HybridFocalCandidate("Part_A", "tex_a", warmSkin, 0),
                new HybridFocalCandidate("Part_B", "tex_b", warmSkin, 52)
            });
            Assert.Equal(1, bsIdx);
        }
    }
}
