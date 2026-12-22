using System;
using System.Collections.Generic;
using System.IO;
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

            // High-frequency random noise simulating complex eye/face texture
            var noise = new RgbaImage(128, 128);
            var rng = new Random(42);
            for (int y = 0; y < 128; y++)
                for (int x = 0; x < 128; x++)
                    noise.SetPixel(x, y, new Float4((float)rng.NextDouble(), (float)rng.NextDouble(), (float)rng.NextDouble(), 1f));
            AutoModeDecision dNoise = ImageAnalyzer.DecideAutoMode(noise, 2048, 2048);

            Assert.Equal(TexZeroMode.SolidColor, dSolid.RecommendedMode);
            Assert.Equal(TexZeroMode.Parametric2DGS, dGrad.RecommendedMode);
            Assert.Equal(TexZeroMode.PackedPaletteShader, dLogo.RecommendedMode);
            Assert.Equal(TexZeroMode.KeepTexture, dNoise.RecommendedMode);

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
            // Attach dummy bone weights & blendshape frame to verify attribute preservation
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
            _output.WriteLine($"VertexColorBake Anime: base={baseM.PsnrRgbDb:F2} dB -> refined={m.PsnrRgbDb:F2} dB, +{res.AddedTriangles} tris (hitGuard={res.HitTriangleGuard})");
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

            // Verify tight budget guard forces downscaling instead of overflowing 64KB
            PackedPaletteResult tight = PackedPaletteEncoder.Encode(logo, targetResolution: 128, maxPaletteColors: 64, maxConstantBytes: 4096);
            Assert.True(tight.WasDownscaledByBudgetGuard);
            Assert.True(tight.TotalConstantBytes <= 4096);

            // Verify shader codegen contains expected lilToon includes & static const arrays
            string shaderSrc = PackedPaletteEncoder.GenerateShaderSource(enc, LilToonRenderVariant.OpaqueOutline, bilinearFilter: false);
            Assert.Contains("static const uint _TZ_Palette[TZ_PAL_COUNT]", shaderSrc);
            Assert.Contains("static const uint _TZ_Pixels[TZ_PAL_WORDS]", shaderSrc);
            Assert.Contains("Packages/jp.lilxyzw.liltoon/Shader/Includes/lil_common.hlsl", shaderSrc);
            Assert.Contains("FORWARD_OUTLINE", shaderSrc);
            Assert.Contains("_TZ_UseForOutline", shaderSrc);
            _output.WriteLine($"PackedPalette Logo: PSNR={m.PsnrRgbDb:F2} dB, SSIM={m.Ssim:F4}, bytes={enc.TotalConstantBytes}");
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
            _output.WriteLine($"2DGS Float vs RGBA8 parity: PSNR={parity.PsnrRgbDb:F2} dB, MaxAbs={parity.MaxAbsError:F6}");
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

            Assert.True(qBilinear.PsnrRgbDb > qNearest.PsnrRgbDb,
                $"Expected Bilinear ({qBilinear.PsnrRgbDb:F2} dB) to outperform Nearest ({qNearest.PsnrRgbDb:F2} dB) on smooth gradient");
            _output.WriteLine($"PackedPalette Gradient: Nearest={qNearest.PsnrRgbDb:F2} dB vs Bilinear={qBilinear.PsnrRgbDb:F2} dB");
        }

        [Fact]
        public void VramEstimator_ComputesExpectedVRChatTextureSizes()
        {
            // 2048x2048 BC7 with mipmaps = 4 MB * 4/3 = 5.333 MB
            long bc7 = VramEstimator.EstimateTextureBytes(2048, 2048, TextureMemoryFormat.BC7_1Bpp, mipMaps: true);
            long bc1 = VramEstimator.EstimateTextureBytes(2048, 2048, TextureMemoryFormat.BC1_0_5Bpp, mipMaps: true);
            long rgba = VramEstimator.EstimateTextureBytes(2048, 2048, TextureMemoryFormat.RGBA32_4Bpp, mipMaps: false);

            Assert.InRange(VramEstimator.BytesToMegabytes(bc7), 5.33, 5.34);
            Assert.InRange(VramEstimator.BytesToMegabytes(bc1), 2.66, 2.67);
            Assert.InRange(VramEstimator.BytesToMegabytes(rgba), 15.99, 16.01);
            Assert.Equal(0L, VramEstimator.EstimateModeRuntimeTextureBytes(TexZeroMode.Parametric2DGS, 2048, 2048));
            Assert.Equal(bc7, VramEstimator.EstimateModeRuntimeTextureBytes(TexZeroMode.KeepTexture, 2048, 2048));
        }

        [Fact]
        public void SimplePngWriter_ProducesValidPngHeaderAndComparisonSheet()
        {
            RgbaImage img = ProceduralTextureFactory.CreateSmoothGradient(64);
            byte[] png = SimplePngWriter.EncodePng(img);
            Assert.True(png.Length > 64);
            // PNG magic bytes: 89 50 4E 47 0D 0A 1A 0A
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
    }
}
