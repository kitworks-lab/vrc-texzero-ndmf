using System;
using System.Collections.Generic;

namespace KitWorks.TexZero.Core
{
    public sealed class ImageAnalysisMetrics
    {
        public int SourceWidth;
        public int SourceHeight;
        public Float4 MeanColor;
        public float StdDevRgb;
        public float StdDevAlpha;
        public float MaxAbsColorDeviation;
        public bool HasVaryingAlpha;
        public bool HasNonOpaqueAlpha;
        public bool IsBinaryAlpha;
        public int QuantizedUniqueColors;
        public float HighFrequencyEnergy;
        public float SharpEdgeFraction;
    }

    public sealed class AutoModeDecision
    {
        public TexZeroMode RecommendedMode;
        public string Reason;
        public double EstimatedPsnrDb;
        public long OriginalTextureBytes;
        public long EstimatedSavingsBytes;
        public ImageAnalysisMetrics Metrics;
    }

    public static class ImageAnalyzer
    {
        public static ImageAnalysisMetrics Analyze(RgbaImage image, int originalWidth = 0, int originalHeight = 0)
        {
            if (image == null) throw new ArgumentNullException(nameof(image));
            int srcW = originalWidth > 0 ? originalWidth : image.Width;
            int srcH = originalHeight > 0 ? originalHeight : image.Height;

            RgbaImage sample = (image.Width > 128 || image.Height > 128)
                ? image.ResizeBilinear(Math.Min(128, image.Width), Math.Min(128, image.Height))
                : image;

            int w = sample.Width;
            int h = sample.Height;
            int n = w * h;
            float[] p = sample.Pixels;

            double sumR = 0, sumG = 0, sumB = 0, sumA = 0;
            for (int i = 0; i < n; i++)
            {
                int o = i * 4;
                sumR += p[o];
                sumG += p[o + 1];
                sumB += p[o + 2];
                sumA += p[o + 3];
            }
            float meanR = (float)(sumR / n);
            float meanG = (float)(sumG / n);
            float meanB = (float)(sumB / n);
            float meanA = (float)(sumA / n);

            double varRgb = 0.0;
            double varA = 0.0;
            float maxDev = 0f;
            bool hasMidAlpha = false;
            float minA = 1f, maxA = 0f;
            var uniqueColors = new HashSet<int>();

            for (int i = 0; i < n; i++)
            {
                int o = i * 4;
                float r = p[o], g = p[o + 1], b = p[o + 2], a = p[o + 3];
                float dr = r - meanR;
                float dg = g - meanG;
                float db = b - meanB;
                float da = a - meanA;

                varRgb += (dr * dr + dg * dg + db * db) / 3.0;
                varA += da * da;

                float absR = Math.Abs(dr);
                float absG = Math.Abs(dg);
                float absB = Math.Abs(db);
                float absA = Math.Abs(da);
                if (absR > maxDev) maxDev = absR;
                if (absG > maxDev) maxDev = absG;
                if (absB > maxDev) maxDev = absB;
                if (absA > maxDev) maxDev = absA;

                if (a < minA) minA = a;
                if (a > maxA) maxA = a;
                if (a > 0.05f && a < 0.95f) hasMidAlpha = true;

                int qr = Math.Max(0, Math.Min(15, (int)Math.Round(r * 15f)));
                int qg = Math.Max(0, Math.Min(15, (int)Math.Round(g * 15f)));
                int qb = Math.Max(0, Math.Min(15, (int)Math.Round(b * 15f)));
                int qa = Math.Max(0, Math.Min(3, (int)Math.Round(a * 3f)));
                uniqueColors.Add((qa << 12) | (qr << 8) | (qg << 4) | qb);
            }

            double gradSum = 0.0;
            int sharpEdges = 0;
            int gradCount = 0;
            for (int y = 0; y < h; y++)
            {
                int yn = (y + 1 < h) ? (y + 1) : y;
                for (int x = 0; x < w; x++)
                {
                    int xn = (x + 1 < w) ? (x + 1) : x;
                    int o0 = (y * w + x) * 4;
                    int ox = (y * w + xn) * 4;
                    int oy = (yn * w + x) * 4;

                    float gx = (Math.Abs(p[ox] - p[o0]) + Math.Abs(p[ox + 1] - p[o0 + 1]) + Math.Abs(p[ox + 2] - p[o0 + 2])) / 3f;
                    float gy = (Math.Abs(p[oy] - p[o0]) + Math.Abs(p[oy + 1] - p[o0 + 1]) + Math.Abs(p[oy + 2] - p[o0 + 2])) / 3f;
                    float gMag = (float)Math.Sqrt(gx * gx + gy * gy);
                    gradSum += gMag;
                    if (gMag > 0.14f) sharpEdges++;
                    gradCount++;
                }
            }

            return new ImageAnalysisMetrics
            {
                SourceWidth = srcW,
                SourceHeight = srcH,
                MeanColor = new Float4(meanR, meanG, meanB, meanA),
                StdDevRgb = (float)Math.Sqrt(varRgb / n),
                StdDevAlpha = (float)Math.Sqrt(varA / n),
                MaxAbsColorDeviation = maxDev,
                HasVaryingAlpha = (maxA - minA) > 0.02f,
                HasNonOpaqueAlpha = minA < 0.985f,
                IsBinaryAlpha = (maxA - minA) > 0.02f && !hasMidAlpha,
                QuantizedUniqueColors = uniqueColors.Count,
                HighFrequencyEnergy = gradCount > 0 ? (float)(gradSum / gradCount) : 0f,
                SharpEdgeFraction = gradCount > 0 ? (float)sharpEdges / gradCount : 0f
            };
        }

        public static AutoModeDecision DecideAutoMode(
            RgbaImage image,
            int originalWidth = 0,
            int originalHeight = 0,
            bool hasMesh = true,
            AutoThresholds thresholds = null,
            TextureMemoryFormat format = TextureMemoryFormat.BC7_1Bpp,
            bool mipMaps = true)
        {
            thresholds = thresholds ?? new AutoThresholds();
            ImageAnalysisMetrics m = Analyze(image, originalWidth, originalHeight);
            long origBytes = VramEstimator.EstimateTextureBytes(m.SourceWidth, m.SourceHeight, format, mipMaps);

            TexZeroMode chosen;
            string reason;
            double estPsnr;

            if (m.MaxAbsColorDeviation <= thresholds.SolidMaxAbsError && m.StdDevRgb <= thresholds.SolidMaxStdDev && !m.HasVaryingAlpha)
            {
                chosen = TexZeroMode.SolidColor;
                reason = "Near-constant color (std=" + m.StdDevRgb.ToString("F4") + ", maxDev=" + m.MaxAbsColorDeviation.ToString("F4") + ")";
                estPsnr = 50.0;
            }
            else if (m.HighFrequencyEnergy >= thresholds.KeepMinHighFreqEnergy)
            {
                chosen = TexZeroMode.KeepTexture;
                reason = "Extreme high-frequency noise (HF=" + m.HighFrequencyEnergy.ToString("F4") + ") — preserve original texture";
                estPsnr = 99.99;
            }
            else if (m.QuantizedUniqueColors <= thresholds.PaletteMaxUniqueColors && m.SharpEdgeFraction >= thresholds.PaletteMinSharpEdgeFraction)
            {
                if (thresholds.AllowBlockShadersInAuto)
                {
                    chosen = TexZeroMode.BlockBC1Shader;
                    reason = "Crisp graphic/logo (" + m.QuantizedUniqueColors + " colors, edges=" + (m.SharpEdgeFraction * 100f).ToString("F1") + "%) -> low-ALU 1-sample BlockBC1";
                    estPsnr = 38.0;
                }
                else if (hasMesh && thresholds.AllowVertexColorInAuto)
                {
                    chosen = TexZeroMode.VertexColorBake;
                    reason = "Limited palette with crisp edges (using VertexColorBake)";
                    estPsnr = 28.0;
                }
                else if (thresholds.AllowPackedPaletteInAuto)
                {
                    chosen = TexZeroMode.PackedPaletteShader;
                    reason = "Limited palette (" + m.QuantizedUniqueColors + " colors) with crisp edges (" + (m.SharpEdgeFraction * 100f).ToString("F1") + "%)";
                    estPsnr = 34.0;
                }
                else
                {
                    chosen = TexZeroMode.Parametric2DGS;
                    reason = "Limited palette fallback to lightweight Parametric2DGS";
                    estPsnr = 26.0;
                }
            }
            else if (m.HighFrequencyEnergy <= thresholds.SmoothMaxHighFreqEnergy)
            {
                if (thresholds.AllowBlockShadersInAuto && m.SharpEdgeFraction >= 0.008f)
                {
                    chosen = TexZeroMode.BlockBC1Shader;
                    reason = "Smooth texture with subtle detail seams (HF=" + m.HighFrequencyEnergy.ToString("F4") + ") -> BlockBC1";
                    estPsnr = 39.0;
                }
                else
                {
                    chosen = TexZeroMode.Parametric2DGS;
                    reason = "Smooth tonal distribution (HF=" + m.HighFrequencyEnergy.ToString("F4") + ")";
                    estPsnr = 35.0;
                }
            }
            else if (thresholds.AllowBlockShadersInAuto)
            {
                // Medium-to-high detail avatar textures (plaid sleeves, hair strands, costume, face) -> 512x512 1-sample VQ-BC1!
                if (m.HighFrequencyEnergy >= 0.045f || m.SharpEdgeFraction >= 0.025f || m.SourceWidth >= 1024)
                {
                    chosen = TexZeroMode.VqBc1Shader;
                    reason = "Detailed avatar texture (HF=" + m.HighFrequencyEnergy.ToString("F4") + ") -> 512px 1-sample VQ-BC1";
                    estPsnr = 34.0;
                }
                else
                {
                    chosen = TexZeroMode.BlockBC1Shader;
                    reason = "Moderate detail (HF=" + m.HighFrequencyEnergy.ToString("F4") + ") -> 256px 1-sample BlockBC1";
                    estPsnr = 36.0;
                }
            }
            else if (hasMesh && thresholds.AllowVertexColorInAuto && m.QuantizedUniqueColors <= 24)
            {
                chosen = TexZeroMode.VertexColorBake;
                reason = "Flat multi-region cel coloring (" + m.QuantizedUniqueColors + " colors) -> VertexColorBake";
                estPsnr = 30.0;
            }
            else
            {
                // TinyNeuralMLP is intentionally excluded from Auto due to higher ALU cost (available for manual selection).
                chosen = thresholds.AllowPackedPaletteInAuto ? TexZeroMode.PackedPaletteShader : TexZeroMode.Parametric2DGS;
                reason = "Structured mid-high detail (HF=" + m.HighFrequencyEnergy.ToString("F4") + ") -> low-ALU " + chosen;
                estPsnr = 27.0;
            }

            long runtimeBytes = VramEstimator.EstimateModeRuntimeTextureBytes(chosen, m.SourceWidth, m.SourceHeight, format, mipMaps);
            return new AutoModeDecision
            {
                RecommendedMode = chosen,
                Reason = reason,
                EstimatedPsnrDb = estPsnr,
                OriginalTextureBytes = origBytes,
                EstimatedSavingsBytes = origBytes - runtimeBytes,
                Metrics = m
            };
        }
    }
}
