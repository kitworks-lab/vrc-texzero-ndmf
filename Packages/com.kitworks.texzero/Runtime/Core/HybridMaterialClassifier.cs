using System;
using System.Collections.Generic;

namespace KitWorks.TexZero.Core
{
    public sealed class HybridClassificationResult
    {
        public TexZeroMode RecommendedZeroTexMode;
        public float SmoothnessScore;
        public float HighFreqScore;
        public float SmoothGradientFraction;
        public float LowContrastTileFraction;
        public float HighFreqDetailTileFraction;
        public float SmoothSkinToneGradientFraction;
        public float SmoothPastelGradientFraction;
        public float SmoothVisibleTileFraction;
        public float HighFreqEdgeDensity;
        public float BimodalFaceScore;
        public float MeanBilinearResidualRmse;
        public int ActiveTileCount;
        public string Reason;

        public string BuildSummary()
        {
            string modeTag = RecommendedZeroTexMode == TexZeroMode.YCoCgResidual1024 ? "YCoCgRes" : "AVQ";
            return $"{modeTag} (Smooth={SmoothnessScore:F2}, HF={HighFreqScore:F2}, BilinErr={MeanBilinearResidualRmse:F3}, Grad={SmoothGradientFraction:P0}, HFtile={HighFreqDetailTileFraction:P0}, Skin={SmoothSkinToneGradientFraction:P0}, Pastel={SmoothPastelGradientFraction:P0}, Face={BimodalFaceScore:F2})";
        }
    }

    public sealed class HybridFocalCandidate
    {
        public string MaterialName { get; }
        public string TextureName { get; }
        public RgbaImage AnalysisImage { get; }
        public int BlendShapeCount { get; }

        public HybridFocalCandidate(string materialName, string textureName, RgbaImage analysisImage, int blendShapeCount)
        {
            MaterialName = materialName ?? string.Empty;
            TextureName = textureName ?? string.Empty;
            AnalysisImage = analysisImage;
            BlendShapeCount = Math.Max(0, blendShapeCount);
        }
    }

    /// <summary>
    /// Phase 12 deterministic single-threaded image-statistics classifier for part-optimal Hybrid ZeroTex:
    /// - Smooth gradient / skin-dominant textures -> YCoCgResidual1024 (continuous RGB888 base eliminates UV blockiness).
    /// - High-frequency / plaid / fine-hair / crisp-edge textures -> AdaptiveVqBc1_1024 (highest micro-pattern fidelity).
    /// - Focal Face selector for HybridFaceTex2D_ZeroRest: uses image statistics (bimodal smooth-skin + compact
    ///   localized high-contrast eye/eyelash cluster) + facial BlendShape count as primary axes, with optional keyword tie-breaker.
    /// </summary>
    public static class HybridMaterialClassifier
    {
        private const int AnalysisResolution = 256;
        private const int TileSize = 8;

        private static readonly string[] FocalFaceKeywords =
        {
            "face", "head", "eye", "kao", "facial"
        };

        private static readonly string[] NonFaceExclusionKeywords =
        {
            "hair", "costume", "cloth", "dress", "skirt", "shirt", "shoes", "boot", "acc", "weapon", "body"
        };

        public static HybridClassificationResult ClassifyZeroTex(RgbaImage image)
        {
            if (image == null || image.Width <= 0 || image.Height <= 0)
            {
                return new HybridClassificationResult
                {
                    RecommendedZeroTexMode = TexZeroMode.YCoCgResidual1024,
                    SmoothnessScore = 1f,
                    HighFreqScore = 0f,
                    Reason = "Empty image fallback -> YCoCgResidual1024"
                };
            }

            RgbaImage work = (image.Width == AnalysisResolution && image.Height == AnalysisResolution)
                ? image
                : image.ResizeBilinear(AnalysisResolution, AnalysisResolution);

            int w = work.Width;
            int h = work.Height;
            int tilesX = w / TileSize;
            int tilesY = h / TileSize;
            int totalTiles = tilesX * tilesY;

            int visibleTiles = 0;
            int nonConstantTiles = 0;
            int smoothGradTiles = 0;
            int smoothVisibleTiles = 0;
            int lowContrastTiles = 0;
            int highFreqTiles = 0;
            int smoothSkinTiles = 0;
            int smoothPastelTiles = 0;
            int compactDarkDetailTiles = 0;

            double sumBilinRmseNonConst = 0.0;
            double sumBilinRmseAllVis = 0.0;
            double sumEdgeDensity = 0.0;
            double sumLaplacian = 0.0;

            for (int ty = 0; ty < tilesY; ty++)
            {
                int y0 = ty * TileSize;
                int y1 = y0 + TileSize - 1;
                for (int tx = 0; tx < tilesX; tx++)
                {
                    int x0 = tx * TileSize;
                    int x1 = x0 + TileSize - 1;

                    Float4 c00 = work.GetPixel(x0, y0);
                    Float4 c10 = work.GetPixel(x1, y0);
                    Float4 c01 = work.GetPixel(x0, y1);
                    Float4 c11 = work.GetPixel(x1, y1);

                    float minR = 1f, minG = 1f, minB = 1f;
                    float maxR = 0f, maxG = 0f, maxB = 0f;
                    float sumR = 0f, sumG = 0f, sumB = 0f, sumA = 0f;
                    float minLuma = 1f, maxLuma = 0f;
                    double bilinSqErr = 0.0;
                    double gradSum = 0.0;
                    double lapSum = 0.0;
                    int strongEdgePixels = 0;
                    int lapCount = 0;

                    for (int dy = 0; dy < TileSize; dy++)
                    {
                        float fy = dy / (float)(TileSize - 1);
                        int py = y0 + dy;
                        for (int dx = 0; dx < TileSize; dx++)
                        {
                            float fx = dx / (float)(TileSize - 1);
                            int px = x0 + dx;
                            Float4 p = work.GetPixel(px, py);

                            sumR += p.X; sumG += p.Y; sumB += p.Z; sumA += p.W;
                            if (p.X < minR) minR = p.X; if (p.X > maxR) maxR = p.X;
                            if (p.Y < minG) minG = p.Y; if (p.Y > maxG) maxG = p.Y;
                            if (p.Z < minB) minB = p.Z; if (p.Z > maxB) maxB = p.Z;

                            float luma = 0.299f * p.X + 0.587f * p.Y + 0.114f * p.Z;
                            if (luma < minLuma) minLuma = luma;
                            if (luma > maxLuma) maxLuma = luma;

                            // Bilinear plane fit from tile's 4 corners (mirrors YCoCgResidual smooth base physics)
                            float br = (c00.X * (1f - fx) + c10.X * fx) * (1f - fy) + (c01.X * (1f - fx) + c11.X * fx) * fy;
                            float bg = (c00.Y * (1f - fx) + c10.Y * fx) * (1f - fy) + (c01.Y * (1f - fx) + c11.Y * fx) * fy;
                            float bb = (c00.Z * (1f - fx) + c10.Z * fx) * (1f - fy) + (c01.Z * (1f - fx) + c11.Z * fx) * fy;
                            float er = p.X - br;
                            float eg = p.Y - bg;
                            float eb = p.Z - bb;
                            bilinSqErr += (er * er + eg * eg + eb * eb) * (1.0 / 3.0);

                            if (dx + 1 < TileSize && dy + 1 < TileSize)
                            {
                                Float4 px1 = work.GetPixel(px + 1, py);
                                Float4 py1 = work.GetPixel(px, py + 1);
                                float gx = Math.Abs(px1.X - p.X) + Math.Abs(px1.Y - p.Y) + Math.Abs(px1.Z - p.Z);
                                float gy = Math.Abs(py1.X - p.X) + Math.Abs(py1.Y - p.Y) + Math.Abs(py1.Z - p.Z);
                                float g = (gx + gy) * (1f / 6f);
                                gradSum += g;
                                if (g > 0.045f) strongEdgePixels++;
                            }

                            if (dx > 0 && dx + 1 < TileSize && dy > 0 && dy + 1 < TileSize)
                            {
                                Float4 l = work.GetPixel(px - 1, py);
                                Float4 r = work.GetPixel(px + 1, py);
                                Float4 u = work.GetPixel(px, py - 1);
                                Float4 d = work.GetPixel(px, py + 1);
                                float lr = Math.Abs(4f * p.X - l.X - r.X - u.X - d.X);
                                float lg = Math.Abs(4f * p.Y - l.Y - r.Y - u.Y - d.Y);
                                float lb = Math.Abs(4f * p.Z - l.Z - r.Z - u.Z - d.Z);
                                lapSum += (lr + lg + lb) * (1f / 12f);
                                lapCount++;
                            }
                        }
                    }

                    float invN = 1f / (TileSize * TileSize);
                    float meanA = sumA * invN;
                    if (meanA < 0.05f) continue; // Fully transparent UV gutter
                    visibleTiles++;

                    float meanR = sumR * invN;
                    float meanG = sumG * invN;
                    float meanB = sumB * invN;
                    float rgbRange = Math.Max(maxR - minR, Math.Max(maxG - minG, maxB - minB));
                    float bilinRmse = (float)Math.Sqrt(bilinSqErr * invN);
                    float meanGrad = (float)(gradSum / ((TileSize - 1) * (TileSize - 1)));
                    float meanLap = lapCount > 0 ? (float)(lapSum / lapCount) : 0f;
                    float edgeFrac = strongEdgePixels / (float)((TileSize - 1) * (TileSize - 1));

                    sumBilinRmseAllVis += bilinRmse;

                    bool isFlatConstant = rgbRange < 0.0012f && meanGrad < 0.00015f;
                    bool isSkinLikeColor = IsWarmSkinTone(meanR, meanG, meanB);
                    bool isPastelLikeColor = isSkinLikeColor || IsPastelSmoothTone(meanR, meanG, meanB);

                    if (rgbRange < 0.14f) lowContrastTiles++;

                    // Smooth skin / pastel / smooth gradient tile (includes gentle cheek/skin shading ramps)
                    bool isSmoothTile = bilinRmse < 0.022f && meanLap < 0.012f && edgeFrac < 0.08f;
                    if (isSmoothTile)
                    {
                        smoothVisibleTiles++;
                        if (isSkinLikeColor) smoothSkinTiles++;
                        if (isPastelLikeColor) smoothPastelTiles++;
                    }

                    if (isFlatConstant) continue;
                    nonConstantTiles++;
                    sumBilinRmseNonConst += bilinRmse;
                    sumEdgeDensity += edgeFrac;
                    sumLaplacian += meanLap;

                    // Classify non-constant tile as smooth gradient vs high-frequency detail
                    bool isHighFreqTile = bilinRmse >= 0.028f || meanLap >= 0.014f || edgeFrac >= 0.12f;
                    if (isHighFreqTile)
                    {
                        highFreqTiles++;
                        // Compact dark high-contrast detail (iris, pupil, eyelashes, eyebrows, mouth line)
                        if (minLuma < 0.32f && (maxLuma - minLuma) > 0.28f)
                        {
                            compactDarkDetailTiles++;
                        }
                    }
                    else if (isSmoothTile)
                    {
                        smoothGradTiles++;
                    }
                }
            }

            if (visibleTiles == 0) visibleTiles = 1;
            int denomActive = Math.Max(1, nonConstantTiles);

            float smoothGradFrac = smoothGradTiles / (float)denomActive;
            float smoothVisibleFrac = smoothVisibleTiles / (float)visibleTiles;
            float highFreqTileFrac = highFreqTiles / (float)denomActive;
            float highFreqVisibleFrac = highFreqTiles / (float)visibleTiles;
            float lowContrastFrac = lowContrastTiles / (float)visibleTiles;
            float smoothSkinFrac = smoothSkinTiles / (float)visibleTiles;
            float smoothPastelFrac = smoothPastelTiles / (float)visibleTiles;
            float meanBilinRmse = (float)(sumBilinRmseNonConst / denomActive);
            float meanEdgeDensity = (float)(sumEdgeDensity / denomActive);
            float meanLaplacian = (float)(sumLaplacian / denomActive);
            float darkDetailFrac = compactDarkDetailTiles / (float)visibleTiles;

            // High-frequency score [0..1]: measures how much non-constant content breaks bilinear smoothness
            float hfRmseTerm = Clamp01((meanBilinRmse - 0.015f) / 0.065f);
            float hfLapTerm = Clamp01((meanLaplacian - 0.006f) / 0.032f);
            float hfEdgeTerm = Clamp01(meanEdgeDensity / 0.35f);
            float highFreqScore = Clamp01(0.45f * highFreqTileFrac + 0.30f * hfRmseTerm + 0.15f * hfLapTerm + 0.10f * hfEdgeTerm);

            // Smoothness score [0..1]: measures continuous gradient / low-contrast pastel & skin area where YCoCgResidual shines
            float smoothBaseTerm = Clamp01(1.0f - (meanBilinRmse / 0.055f));
            float effectiveSkinOrPastelFrac = Math.Max(smoothSkinFrac, smoothPastelFrac * 0.92f);
            float smoothnessScore = Clamp01(0.42f * smoothGradFrac + 0.23f * lowContrastFrac + 0.20f * smoothBaseTerm + 0.15f * Clamp01(effectiveSkinOrPastelFrac * 1.6f));

            // Bimodal Face score [0..1]:
            // Faces uniquely combine a large smooth skin/pastel area (>= 25% of visible tiles)
            // with a compact, localized high-contrast dark eye/eyelash cluster (0.5% .. 32% of visible tiles).
            float skinPresence = Clamp01((effectiveSkinOrPastelFrac - 0.18f) / 0.45f);
            float compactEyeCluster = 0f;
            if (darkDetailFrac >= 0.004f && darkDetailFrac <= 0.36f)
            {
                // Peak around 2%..18% compact facial features; tapers off if image is uniformly dark/striped
                float lowSide = Clamp01(darkDetailFrac / 0.025f);
                float highSide = Clamp01((0.40f - darkDetailFrac) / 0.16f);
                compactEyeCluster = lowSide * highSide;
            }
            float bimodalFaceScore = Clamp01(skinPresence * (0.35f + 0.65f * compactEyeCluster) * Clamp01(1.1f - highFreqVisibleFrac * 0.6f));

            // Decision rule (purely image-statistics based, zero filename hardcoding):
            // Empirical separation across synthetic + real anime avatars (including pastel/porcelain anime faces):
            //   1. Smooth / Skin / Face textures: HF <= 0.55, OR dominant smooth pastel/skin gradient region
            //      (Pastel >= 28%, smooth visible tiles >= 34%, HF visible tiles <= 64%, HF < 0.78) -> YCoCgResidual1024
            //      (eliminates BC1 5:6:5 cheek blush quantization while preserving 1024px residual detail on eyes/lashes).
            //   2. High-Freq / Plaid / Hair / Costume / Logo textures: Pastel <= 17%, smooth visible <= 23%, HF >= 0.64 -> AdaptiveVqBc1_1024.
            bool hasDominantSmoothPastelRegion =
                smoothPastelFrac >= 0.28f &&
                smoothVisibleFrac >= 0.34f &&
                highFreqVisibleFrac <= 0.64f &&
                highFreqScore < 0.78f;

            bool chooseYCoCg;
            string reason;
            if (nonConstantTiles < Math.Max(4, totalTiles / 128))
            {
                chooseYCoCg = true;
                reason = "Ultra-smooth / nearly flat texture -> YCoCgResidual1024";
            }
            else if (hasDominantSmoothPastelRegion)
            {
                chooseYCoCg = true;
                reason = $"Pastel/skin smooth gradient region dominant (Pastel={smoothPastelFrac:P0}, SmoothVis={smoothVisibleFrac:P0}, HFvis={highFreqVisibleFrac:P0}, HF={highFreqScore:F2}) -> YCoCgResidual1024";
            }
            else if (highFreqScore >= 0.62f || (highFreqScore >= 0.56f && effectiveSkinOrPastelFrac < 0.25f && meanBilinRmse >= 0.080f))
            {
                chooseYCoCg = false;
                reason = $"High-frequency detail/edges (HF={highFreqScore:F2}, BilinErr={meanBilinRmse:F3}, HFtiles={highFreqTileFrac:P0}) -> AdaptiveVqBc1_1024";
            }
            else
            {
                chooseYCoCg = true;
                reason = $"Smooth gradient/skin dominant (Smooth={smoothnessScore:F2}, HF={highFreqScore:F2}, BilinErr={meanBilinRmse:F3}, Grad={smoothGradFrac:P0}) -> YCoCgResidual1024";
            }

            return new HybridClassificationResult
            {
                RecommendedZeroTexMode = chooseYCoCg ? TexZeroMode.YCoCgResidual1024 : TexZeroMode.AdaptiveVqBc1_1024,
                SmoothnessScore = smoothnessScore,
                HighFreqScore = highFreqScore,
                SmoothGradientFraction = smoothGradFrac,
                LowContrastTileFraction = lowContrastFrac,
                HighFreqDetailTileFraction = highFreqTileFrac,
                SmoothSkinToneGradientFraction = smoothSkinFrac,
                SmoothPastelGradientFraction = smoothPastelFrac,
                SmoothVisibleTileFraction = smoothVisibleFrac,
                HighFreqEdgeDensity = meanEdgeDensity,
                BimodalFaceScore = bimodalFaceScore,
                MeanBilinearResidualRmse = meanBilinRmse,
                ActiveTileCount = nonConstantTiles,
                Reason = reason
            };
        }

        /// <summary>
        /// Deterministically picks the single best focal Face/Eye material index for HybridFaceTex2D_ZeroRest.
        /// Primary axes: image-statistics BimodalFaceScore (smooth skin + compact dark eye/lash cluster) and
        /// facial BlendShape count. Material/texture naming is used only as a small tie-breaker.
        /// </summary>
        public static int SelectFocalFaceMaterialIndex(IReadOnlyList<HybridFocalCandidate> candidates)
        {
            if (candidates == null || candidates.Count == 0) return -1;
            if (candidates.Count == 1) return 0;

            int bestIdx = 0;
            float bestScore = float.NegativeInfinity;

            for (int i = 0; i < candidates.Count; i++)
            {
                HybridFocalCandidate c = candidates[i];
                if (c == null) continue;

                HybridClassificationResult cls = ClassifyZeroTex(c.AnalysisImage);

                // Primary axis 1: Image-statistics bimodal skin/pastel + compact localized eye/eyelash cluster [0 .. 1.0]
                float imgScore = cls.BimodalFaceScore * 1.25f + Math.Max(cls.SmoothSkinToneGradientFraction, cls.SmoothPastelGradientFraction * 0.90f) * 0.20f;

                // Primary axis 2: Facial BlendShape count (avatars put 40..150+ expression/viseme blendshapes on the face mesh)
                float bsScore = Clamp01(c.BlendShapeCount / 40f) * 0.85f;

                // Minor tie-breaker only: never overrides strong image+blendshape evidence
                float tieBreaker = 0f;
                if (ContainsAnyKeyword(c.MaterialName, FocalFaceKeywords) || ContainsAnyKeyword(c.TextureName, FocalFaceKeywords))
                    tieBreaker += 0.18f;
                else if (ContainsAnyKeyword(c.MaterialName, NonFaceExclusionKeywords) || ContainsAnyKeyword(c.TextureName, NonFaceExclusionKeywords))
                    tieBreaker -= 0.08f;

                float total = imgScore + bsScore + tieBreaker;
                if (total > bestScore)
                {
                    bestScore = total;
                    bestIdx = i;
                }
            }

            return bestIdx;
        }

        private static bool IsWarmSkinTone(float r, float g, float b)
        {
            // Broad anime/photoreal skin chromaticity range (fair, peach, warm tan, rosy blush)
            float maxC = Math.Max(r, Math.Max(g, b));
            float minC = Math.Min(r, Math.Min(g, b));
            float sat = maxC > 1e-4f ? (maxC - minC) / maxC : 0f;
            float luma = 0.299f * r + 0.587f * g + 0.114f * b;
            return luma >= 0.42f && luma <= 0.985f &&
                   r >= g - 0.015f && g >= b - 0.025f &&
                   r >= b + 0.02f &&
                   sat >= 0.03f && sat <= 0.48f;
        }

        private static bool IsPastelSmoothTone(float r, float g, float b)
        {
            // Phase 15: Fair porcelain anime skin, pale pastel pink/peach cheek blush, and soft cream gradients
            // where BC1 5:6:5 quantization creates visible blotchy stepping but YCoCgResidual's RGB888 base stays silky smooth.
            float maxC = Math.Max(r, Math.Max(g, b));
            float minC = Math.Min(r, Math.Min(g, b));
            float sat = maxC > 1e-4f ? (maxC - minC) / maxC : 0f;
            float luma = 0.299f * r + 0.587f * g + 0.114f * b;
            return luma >= 0.62f && luma <= 0.995f &&
                   sat <= 0.36f &&
                   r >= b - 0.03f && r >= g - 0.04f;
        }

        private static bool ContainsAnyKeyword(string text, string[] keywords)
        {
            if (string.IsNullOrEmpty(text) || keywords == null) return false;
            for (int i = 0; i < keywords.Length; i++)
            {
                if (text.IndexOf(keywords[i], StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
            }
            return false;
        }

        private static float Clamp01(float v)
        {
            if (v < 0f) return 0f;
            if (v > 1f) return 1f;
            return v;
        }
    }
}
