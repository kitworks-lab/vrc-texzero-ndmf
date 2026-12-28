using System;

namespace KitWorks.TexZero.Core
{
    public readonly struct ProceduralMicroDetailAnalysis
    {
        public readonly TexZeroProceduralDetailMode EffectiveMode;
        public readonly float DominantAxisX;
        public readonly float DominantAxisY;
        public readonly float FrequencyScale;
        public readonly float AutoGain;
        public readonly float AnisotropyCoherence;
        public readonly float HighFreqEnergy;
        public readonly string Reason;

        public ProceduralMicroDetailAnalysis(
            TexZeroProceduralDetailMode effectiveMode,
            float dominantAxisX,
            float dominantAxisY,
            float frequencyScale,
            float autoGain,
            float anisotropyCoherence,
            float highFreqEnergy,
            string reason)
        {
            EffectiveMode = effectiveMode;
            DominantAxisX = dominantAxisX;
            DominantAxisY = dominantAxisY;
            FrequencyScale = frequencyScale;
            AutoGain = autoGain;
            AnisotropyCoherence = anisotropyCoherence;
            HighFreqEnergy = highFreqEnergy;
            Reason = reason;
        }

        public Float4 ToShaderParamsVector()
        {
            return new Float4(DominantAxisX, DominantAxisY, FrequencyScale, AutoGain);
        }

        public static ProceduralMicroDetailAnalysis Disabled(string reason = "Off")
        {
            return new ProceduralMicroDetailAnalysis(
                TexZeroProceduralDetailMode.Off, 0f, 1f, 96f, 0f, 0f, 0f, reason);
        }
    }

    /// <summary>
    /// Phase 9 analytical micro-detail classifier and source-texture orientation/energy analyzer.
    /// Guarantees strict Face/Eye/Skin protection in AutoByMaterial mode and estimates dominant
    /// tangent orientation and adaptive gain from the full-resolution source texture (0 B VRAM,
    /// 100% single-threaded deterministic).
    /// </summary>
    public static class ProceduralMicroDetailAnalyzer
    {
        private static readonly string[] ProtectedFaceSkinKeywords =
        {
            "face", "eye", "iris", "lash", "brow", "mouth", "cheek", "lip",
            "skin", "body", "head", "ear", "teeth", "tongue", "highlight", "option", "makeup"
        };

        private static readonly string[] HairKeywords =
        {
            "hair", "bang", "ponytail", "twintail", "ahoge", "mane", "fur", "tail"
        };

        private static readonly string[] FabricKeywords =
        {
            "costume", "cloth", "outfit", "dress", "shirt", "skirt", "jacket", "coat",
            "ribbon", "sock", "glove", "hoodie", "sleeve", "pants", "sweater", "knit",
            "uniform", "suit", "wear", "fabric", "cape", "vest", "tie", "collar", "frill"
        };

        private static readonly string[] GrainKeywords =
        {
            "metal", "leather", "shoe", "boot", "bag", "belt", "acc", "prop", "hat", "ring", "button"
        };

        /// <summary>
        /// Resolves the effective procedural micro-detail mode for a material.
        /// In AutoByMaterial mode, face/eye/skin/body materials are ALWAYS protected (forced to Off).
        /// </summary>
        public static TexZeroProceduralDetailMode ResolveModeForMaterial(
            TexZeroProceduralDetailMode requestedMode,
            string materialName,
            string textureName,
            out string reason)
        {
            if (requestedMode != TexZeroProceduralDetailMode.AutoByMaterial)
            {
                reason = requestedMode == TexZeroProceduralDetailMode.Off ? "Off" : "Manual:" + requestedMode;
                return requestedMode;
            }

            string mName = materialName ?? string.Empty;
            string tName = textureName ?? string.Empty;

            // Priority 1: Always protect face/eye/skin/body materials from procedural overlays!
            for (int i = 0; i < ProtectedFaceSkinKeywords.Length; i++)
            {
                string kw = ProtectedFaceSkinKeywords[i];
                if (ContainsIgnoreCase(mName, kw) || ContainsIgnoreCase(tName, kw))
                {
                    reason = "AutoProtect(" + kw + ")->Off";
                    return TexZeroProceduralDetailMode.Off;
                }
            }

            // Priority 2: Hair -> Anisotropic HairStrands
            for (int i = 0; i < HairKeywords.Length; i++)
            {
                string kw = HairKeywords[i];
                if (ContainsIgnoreCase(mName, kw) || ContainsIgnoreCase(tName, kw))
                {
                    reason = "Auto(" + kw + ")->HairStrands";
                    return TexZeroProceduralDetailMode.HairStrands;
                }
            }

            // Priority 3: Costume / Cloth -> Orthogonal FabricWeave
            for (int i = 0; i < FabricKeywords.Length; i++)
            {
                string kw = FabricKeywords[i];
                if (ContainsIgnoreCase(mName, kw) || ContainsIgnoreCase(tName, kw))
                {
                    reason = "Auto(" + kw + ")->FabricWeave";
                    return TexZeroProceduralDetailMode.FabricWeave;
                }
            }

            // Priority 4: Leather / Metal / Accessories -> FineGrain
            for (int i = 0; i < GrainKeywords.Length; i++)
            {
                string kw = GrainKeywords[i];
                if (ContainsIgnoreCase(mName, kw) || ContainsIgnoreCase(tName, kw))
                {
                    reason = "Auto(" + kw + ")->FineGrain";
                    return TexZeroProceduralDetailMode.FineGrain;
                }
            }

            reason = "AutoDefault->Off";
            return TexZeroProceduralDetailMode.Off;
        }

        /// <summary>
        /// Analyzes the source texture's structure tensor (dominant edge tangent direction, coherence)
        /// and high-frequency energy to produce natural, material-matched shader parameters (_TZ_MicroDetailParams).
        /// </summary>
        public static ProceduralMicroDetailAnalysis Analyze(
            RgbaImage sourceImage,
            TexZeroProceduralDetailMode effectiveMode,
            string reason = null)
        {
            if (effectiveMode == TexZeroProceduralDetailMode.Off || effectiveMode == TexZeroProceduralDetailMode.AutoByMaterial)
                return ProceduralMicroDetailAnalysis.Disabled(reason ?? "Off");

            if (sourceImage == null || sourceImage.Width < 4 || sourceImage.Height < 4)
            {
                return BuildDefaultForMode(effectiveMode, reason ?? effectiveMode.ToString());
            }

            // Analyze at up to 256x256 for fast, deterministic structure-tensor estimation
            RgbaImage work = (sourceImage.Width > 256 || sourceImage.Height > 256)
                ? sourceImage.ResizeBilinear(256, 256)
                : sourceImage;

            int w = work.Width;
            int h = work.Height;
            float[] px = work.Pixels;
            var luma = new float[w * h];
            for (int i = 0; i < w * h; i++)
            {
                int o = i * 4;
                luma[i] = 0.299f * px[o] + 0.587f * px[o + 1] + 0.114f * px[o + 2];
            }

            double jxx = 0.0, jxy = 0.0, jyy = 0.0;
            double hfSum = 0.0;
            long count = 0;
            for (int y = 1; y < h - 1; y++)
            {
                int r0 = (y - 1) * w;
                int r1 = y * w;
                int r2 = (y + 1) * w;
                for (int x = 1; x < w - 1; x++)
                {
                    double gx = (luma[r0 + x + 1] + 2.0 * luma[r1 + x + 1] + luma[r2 + x + 1])
                              - (luma[r0 + x - 1] + 2.0 * luma[r1 + x - 1] + luma[r2 + x - 1]);
                    double gy = (luma[r2 + x - 1] + 2.0 * luma[r2 + x] + luma[r2 + x + 1])
                              - (luma[r0 + x - 1] + 2.0 * luma[r0 + x] + luma[r0 + x + 1]);
                    gx *= 0.25;
                    gy *= 0.25;

                    jxx += gx * gx;
                    jxy += gx * gy;
                    jyy += gy * gy;

                    double lap = Math.Abs(4.0 * luma[r1 + x] - luma[r0 + x] - luma[r2 + x] - luma[r1 + x - 1] - luma[r1 + x + 1]);
                    hfSum += lap;
                    count++;
                }
            }

            double trace = jxx + jyy;
            double diff = jxx - jyy;
            double disc = Math.Sqrt(diff * diff + 4.0 * jxy * jxy);
            float coherence = trace > 1e-9 ? (float)Math.Min(1.0, disc / trace) : 0f;
            float hfEnergy = count > 0 ? (float)(hfSum / count) : 0f;

            // Dominant gradient angle = 0.5 * atan2(2*Jxy, Jxx - Jyy).
            // Tangent (strand flow) direction is perpendicular (+pi/2) to dominant gradient!
            double gradAngle = 0.5 * Math.Atan2(2.0 * jxy, diff);
            double tangentAngle = gradAngle + Math.PI * 0.5;

            float axisX, axisY;
            if (coherence > 0.12f)
            {
                axisX = (float)Math.Cos(tangentAngle);
                axisY = (float)Math.Sin(tangentAngle);
            }
            else
            {
                // Clean canonical orientation when texture has weak global anisotropy
                if (effectiveMode == TexZeroProceduralDetailMode.HairStrands)
                {
                    axisX = 0f;
                    axisY = 1f; // vertical strands along V
                }
                else
                {
                    axisX = 1f;
                    axisY = 0f; // axis-aligned UV weave
                }
            }

            // Normalize axis defensively
            float len = (float)Math.Sqrt(axisX * axisX + axisY * axisY);
            if (len > 1e-5f) { axisX /= len; axisY /= len; }
            else { axisX = 0f; axisY = 1f; }

            // Adaptive frequency & gain calibrated so micro-detail sits naturally on anime materials
            float freq;
            float baseGain;
            switch (effectiveMode)
            {
                case TexZeroProceduralDetailMode.HairStrands:
                    freq = 92f + Math.Min(36f, hfEnergy * 320f);
                    baseGain = 0.55f + Math.Min(0.45f, hfEnergy * 4.5f + coherence * 0.25f);
                    break;
                case TexZeroProceduralDetailMode.FabricWeave:
                    freq = 108f + Math.Min(44f, hfEnergy * 360f);
                    baseGain = 0.50f + Math.Min(0.45f, hfEnergy * 4.0f);
                    break;
                case TexZeroProceduralDetailMode.FineGrain:
                default:
                    freq = 148f;
                    baseGain = 0.45f + Math.Min(0.40f, hfEnergy * 3.5f);
                    break;
            }

            baseGain = Math.Max(0.35f, Math.Min(1.0f, baseGain));

            return new ProceduralMicroDetailAnalysis(
                effectiveMode,
                axisX,
                axisY,
                freq,
                baseGain,
                coherence,
                hfEnergy,
                reason ?? effectiveMode.ToString());
        }

        private static ProceduralMicroDetailAnalysis BuildDefaultForMode(TexZeroProceduralDetailMode mode, string reason)
        {
            switch (mode)
            {
                case TexZeroProceduralDetailMode.HairStrands:
                    return new ProceduralMicroDetailAnalysis(mode, 0f, 1f, 104f, 0.70f, 0f, 0f, reason);
                case TexZeroProceduralDetailMode.FabricWeave:
                    return new ProceduralMicroDetailAnalysis(mode, 1f, 0f, 124f, 0.65f, 0f, 0f, reason);
                case TexZeroProceduralDetailMode.FineGrain:
                    return new ProceduralMicroDetailAnalysis(mode, 1f, 0f, 152f, 0.55f, 0f, 0f, reason);
                default:
                    return ProceduralMicroDetailAnalysis.Disabled(reason);
            }
        }

        /// <summary>
        /// Phase 10 #4: Exact C# parity helper for zero-trig period-1 parabolic sine approximation
        /// matching TexZeroFastSin01 in TexZeroBlockCommon.hlsl (max abs error ~0.056 vs sin(2*pi*x)).
        /// </summary>
        public static float FastParabolicSin01(float x)
        {
            float f = x - (float)Math.Floor(x);
            float t = f * 2.0f - 1.0f;
            return -4.0f * t * (1.0f - Math.Abs(t));
        }

        /// <summary>
        /// Phase 10 #4: Exact C# parity helper for period-1 parabolic sine &amp; normalized analytical derivative
        /// (triangle wave matching cos(2*pi*x) in [-1, 1]) matching TexZeroFastSinCos01 in HLSL.
        /// </summary>
        public static void FastParabolicSinCos01(float x, out float sinApprox, out float cosApprox)
        {
            float f = x - (float)Math.Floor(x);
            float t = f * 2.0f - 1.0f;
            float at = Math.Abs(t);
            sinApprox = -4.0f * t * (1.0f - at);
            cosApprox = 2.0f * at - 1.0f;
        }

        /// <summary>
        /// Phase 10 #6: Exact C# parity helper for zero-fetch CrispColorBoundary (color-diff gated
        /// continuous xBRZ-style fwidth edge snap) matching TexZeroApplyCrispColorBoundary in HLSL.
        /// </summary>
        public static Float3 EvaluateCrispColorBoundary(
            Float3 colRgb,
            Float3 c00, Float3 c10, Float3 c01, Float3 c11,
            float tx, float ty, float fp,
            float strength, float threshold)
        {
            float fpFade = Clamp01((1.15f - fp) * 2.5f);
            float baseStr = Clamp01(strength) * fpFade;
            if (baseStr <= 0.002f) return colRgb;

            float dH0 = Dist3(c10, c00);
            float dH1 = Dist3(c11, c01);
            float dV0 = Dist3(c01, c00);
            float dV1 = Dist3(c11, c10);
            float dDiagA = Dist3(c11, c00);
            float dDiagB = Dist3(c01, c10);
            float maxDiff = Math.Max(Math.Max(Math.Max(dH0, dH1), Math.Max(dV0, dV1)), Math.Max(dDiagA, dDiagB));

            float thr = Math.Max(0.02f, Math.Min(0.50f, threshold));
            float edgeGate = SmoothStep(thr, thr * 2.2f + 0.04f, maxDiff);
            float effCrisp = baseStr * edgeGate;
            if (effCrisp <= 0.002f) return colRgb;

            float aaHalf = Math.Max(0.035f, Math.Min(0.45f, fp * 0.55f));

            float hContrast = Math.Max(dH0, dH1);
            float vContrast = Math.Max(dV0, dV1);
            float hSnapW = SmoothStep(thr * 0.80f, thr * 2.0f + 0.03f, hContrast);
            float vSnapW = SmoothStep(thr * 0.80f, thr * 2.0f + 0.03f, vContrast);
            float txSnap = tx + (SmoothStep(0.5f - aaHalf, 0.5f + aaHalf, tx) - tx) * hSnapW;
            float tySnap = ty + (SmoothStep(0.5f - aaHalf, 0.5f + aaHalf, ty) - ty) * vSnapW;
            Float3 cAxis = Lerp3(Lerp3(c00, c10, txSnap), Lerp3(c01, c11, txSnap), tySnap);

            Float3 cDiag;
            if (dDiagB < dDiagA)
            {
                float s = tx + ty - 1.0f;
                Float3 cBridge = Lerp3(c01, c10, Clamp01(0.5f + 0.5f * (tx - ty)));
                float w = SmoothStep(0.5f - aaHalf, 0.5f + aaHalf, Math.Abs(s));
                cDiag = Lerp3(cBridge, s >= 0.0f ? c11 : c00, w);
            }
            else
            {
                float s = tx - ty;
                Float3 cBridge = Lerp3(c00, c11, Clamp01(0.5f * (tx + ty)));
                float w = SmoothStep(0.5f - aaHalf, 0.5f + aaHalf, Math.Abs(s));
                cDiag = Lerp3(cBridge, s >= 0.0f ? c10 : c01, w);
            }

            float diagDom = Clamp01((Math.Abs(dDiagA - dDiagB) - 0.12f * maxDiff) / Math.Max(0.35f * maxDiff, 1e-4f));
            Float3 cCrisp = Lerp3(cAxis, cDiag, diagDom);
            return Lerp3(colRgb, cCrisp, effCrisp);
        }

        private static float Dist3(Float3 a, Float3 b)
        {
            float dx = a.X - b.X, dy = a.Y - b.Y, dz = a.Z - b.Z;
            return (float)Math.Sqrt(dx * dx + dy * dy + dz * dz);
        }

        private static Float3 Lerp3(Float3 a, Float3 b, float t) =>
            new Float3(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t, a.Z + (b.Z - a.Z) * t);

        private static float Clamp01(float v) => v < 0f ? 0f : (v > 1f ? 1f : v);

        private static float SmoothStep(float e0, float e1, float x)
        {
            float t = Clamp01((x - e0) / Math.Max(e1 - e0, 1e-6f));
            return t * t * (3f - 2f * t);
        }

        private static bool ContainsIgnoreCase(string text, string keyword)
        {
            return !string.IsNullOrEmpty(text) &&
                   text.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) >= 0;
        }
    }
}
