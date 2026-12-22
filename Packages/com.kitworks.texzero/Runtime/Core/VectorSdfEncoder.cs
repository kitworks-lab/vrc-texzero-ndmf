using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace KitWorks.TexZero.Core
{
    public sealed class VectorSdfResult
    {
        public TexZeroVectorSdfMode Mode;
        public int PaletteSize;
        public int TileGrid;
        public int MaxEdgesPerTile;
        public int EdgeCount;
        public int TotalTileEdgeRefs;
        public int TraceResolution;

        /// <summary>RGBA8 packed palette colors (1 uint per color, up to 32 colors).</summary>
        public uint[] PaletteWords;

        /// <summary>2 uints per directed edge: e0 = q0x(11)|q0y(11)|left(5)|right(5), e1 = q1x(11)|q1y(11).</summary>
        public uint[] EdgeWords;

        /// <summary>1 uint per tile (TileGrid*TileGrid): start(16) | count(8) | bgColorIdx(8).</summary>
        public uint[] TileHeaderWords;

        /// <summary>16-bit edge indices packed 2 per uint.</summary>
        public uint[] TileEdgeIndexWords;

        /// <summary>Optional RGB565 smooth base grid (2 texels per uint) for SmoothBaseHybrid mode.</summary>
        public bool HasSmoothBase;
        public int SmoothBaseRes;
        public uint[] SmoothBaseWords;

        public bool HasVaryingAlpha;
        public int AlphaWidth;
        public int AlphaHeight;
        public uint[] AlphaWords;

        public UvCropRect UvCrop;
        public int TotalUint4s;
        public int TotalConstantBytes;
        public string ContentHash;
        public bool WasBudgetTrimmed;
        public double EncodeTimeMs;
    }

    /// <summary>
    /// SVG-style Tiled GPU Vector / Infinite-Resolution Directed-Edge SDF Encoder and bit-exact CPU evaluator.
    /// Extracts multi-region directed boundary edges (leftColor, rightColor) with sub-pixel staircase smoothing
    /// and Douglas-Peucker simplification, indexed into a spatial tile grid for O(1) solid-tile exit and
    /// Chlumsky orthogonality corner tie-breaking with analytical fwidth() anti-aliasing.
    /// </summary>
    public static class VectorSdfEncoder
    {
        public const int HardMaxUint4s = BlockBC1Encoder.HardMaxUint4s;
        public const int HardMaxConstantBytes = HardMaxUint4s * 16;

        private struct DirectedEdge
        {
            public float X0, Y0, X1, Y1;
            public int LeftIdx;
            public int RightIdx;
            public float Contrast;
        }

        private struct GridPt
        {
            public float X, Y;
            public GridPt(float x, float y) { X = x; Y = y; }
        }

        private struct RawCrack
        {
            public int V0;
            public int V1;
            public int LeftIdx;
            public int RightIdx;
        }

        public static VectorSdfResult Encode(
            RgbaImage image,
            TexZeroVectorSdfMode mode = TexZeroVectorSdfMode.PureVector,
            int maxColors = 16,
            int tileGrid = 32,
            int maxEdgesPerTile = 6,
            int maxConstantBytes = HardMaxConstantBytes,
            UvCropRect? uvCrop = null,
            int traceResolution = 0,
            int smoothBaseRes = 32)
        {
            if (image == null) throw new ArgumentNullException(nameof(image));
            var sw = Stopwatch.StartNew();

            UvCropRect crop = uvCrop ?? UvCropRect.Full;
            int budgetBytes = Math.Min(Math.Max(4096, maxConstantBytes), HardMaxConstantBytes);
            int budgetUint4s = budgetBytes / 16;

            int kColors = ClampInt(maxColors, 2, 32);
            int tGrid = ClampInt(tileGrid, 8, 32);
            int maxPerTile = ClampInt(maxEdgesPerTile, 2, 10);
            int workRes = traceResolution > 0
                ? ClampInt(traceResolution, 64, 1024)
                : ClampInt(Math.Max(image.Width, image.Height), 64, 1024);

            ImageAnalysisMetrics metrics = ImageAnalyzer.Analyze(image);
            bool hasAlpha = metrics.HasVaryingAlpha;

            // 1. Fit deterministic high-contrast RGBA palette on a fast 128x128 subsample
            RgbaImage palSample = image.CropAndResizeBilinear(crop, Math.Min(128, workRes), Math.Min(128, workRes));
            Float4[] palette = FitPaletteKMeans(palSample, kColors);
            int actualColors = palette.Length;

            // 2. Label high-resolution image (up to 1024x1024 for sub-pixel 1:1 accuracy!)
            RgbaImage workImg = (image.Width == workRes && image.Height == workRes && !crop.IsCropped)
                ? image
                : image.CropAndResizeBilinear(crop, workRes, workRes);
            byte[] labels = AssignLabels(workImg, palette);
            DespeckleIsolated(labels, workRes, workRes);

            // 3. Extract directed boundary chains and simplify with staircase smoothing + Douglas-Peucker
            bool isHybrid = mode == TexZeroVectorSdfMode.SmoothBaseHybrid;
            float contrastMin = isHybrid ? 0.16f : 0.02f;
            // In SmoothBaseHybrid, also verify true local gradient in source workImg across the crack so
            // smooth gradients (zero local jump) emit ZERO false contour ridges while sharp edges stay 100% crisp!
            float sourceEdgeJumpMin = isHybrid ? 0.06f : 0.0f;
            float baseEpsilon = Math.Max(0.72f / workRes, 1.0f / 1400.0f);

            List<List<GridPt>> rawChains;
            List<int> chainLefts;
            List<int> chainRights;
            List<bool> chainClosed;
            ExtractBoundaryChains(labels, workImg, workRes, workRes, palette, contrastMin, sourceEdgeJumpMin,
                out rawChains, out chainLefts, out chainRights, out chainClosed);

            // Optional smooth base + alpha plane sizing
            int sbRes = isHybrid ? ClampInt(smoothBaseRes, 16, 48) : 0;
            int sbUint4s = isHybrid ? ((sbRes * sbRes + 7) / 8) : 0; // RGB565: 2 texels/uint = 8 texels/uint4
            int alphaRes = (isHybrid && hasAlpha) ? 64 : 0;
            int alphaUint4s = (isHybrid && hasAlpha) ? ((alphaRes * alphaRes + 31) / 32) : 0;
            int palUint4s = (actualColors + 3) / 4;
            int tileHdrUint4s = (tGrid * tGrid + 3) / 4;

            // 4. Iteratively simplify, importance-prune & tile-index until MATHEMATICALLY guaranteed <= budgetUint4s
            bool budgetTrimmed = false;
            float eps = baseEpsilon;
            int curMaxPerTile = maxPerTile;
            List<DirectedEdge> edges = null;
            uint[] tileHeaders = null;
            List<ushort> tileEdgeRefs = null;

            for (int attempt = 0; attempt < 12; attempt++)
            {
                if (attempt < 7 || edges == null)
                {
                    edges = SimplifyChainsToEdges(rawChains, chainLefts, chainRights, chainClosed, palette, eps);
                }

                // Compute conservative unique-edge cap from remaining uint4 budget (each edge = 0.5 uint4 + avg ~1.5 tile refs = 0.1875 uint4)
                int overheadU4 = palUint4s + tileHdrUint4s + sbUint4s + alphaUint4s + 8;
                int availU4 = Math.Max(64, budgetUint4s - overheadU4);
                int maxUniqueByBudget = Math.Min(65535, Math.Max(32, (int)(availU4 * 1.45)));
                if (attempt >= 7)
                {
                    // Aggressive pruning on final fallback passes for extreme high-frequency / noise images
                    maxUniqueByBudget = Math.Max(32, (int)(edges.Count * 0.65));
                }

                if (edges.Count > maxUniqueByBudget)
                {
                    edges.Sort((a, b) =>
                    {
                        float lenA = (float)Math.Sqrt((a.X1 - a.X0) * (a.X1 - a.X0) + (a.Y1 - a.Y0) * (a.Y1 - a.Y0));
                        float lenB = (float)Math.Sqrt((b.X1 - b.X0) * (b.X1 - b.X0) + (b.Y1 - b.Y0) * (b.Y1 - b.Y0));
                        float sA = (lenA + 0.002f) * (a.Contrast + 0.05f);
                        float sB = (lenB + 0.002f) * (b.Contrast + 0.05f);
                        return sB.CompareTo(sA);
                    });
                    edges.RemoveRange(maxUniqueByBudget, edges.Count - maxUniqueByBudget);
                    budgetTrimmed = true;
                }

                BuildTileIndex(
                    edges, labels, workRes, workRes, tGrid, curMaxPerTile, isHybrid, sbRes,
                    out tileHeaders, out tileEdgeRefs);

                int edgeU4 = (Math.Max(2, edges.Count * 2) + 3) / 4;
                int refWords = Math.Max(1, (tileEdgeRefs.Count + 1) / 2);
                int refU4 = (refWords + 3) / 4;
                int totalU4Est = palUint4s + edgeU4 + tileHdrUint4s + refU4 + sbUint4s + alphaUint4s + 6;
                if (totalU4Est <= budgetUint4s && edges.Count <= 65535 && tileEdgeRefs.Count <= 65535)
                {
                    break;
                }

                budgetTrimmed = true;
                eps *= 1.65f;
                if (attempt >= 2 && curMaxPerTile > 4) curMaxPerTile--;
                else if (attempt >= 6 && curMaxPerTile > 2) curMaxPerTile--;
                if (attempt >= 4 && tGrid > 16)
                {
                    tGrid = 16;
                    tileHdrUint4s = (tGrid * tGrid + 3) / 4;
                }
            }

            // Absolute hard guarantee: if still over budgetUint4s, clear edges to pure background/smoothBase
            {
                int edgeU4Check = (Math.Max(2, edges.Count * 2) + 3) / 4;
                int refU4Check = (Math.Max(1, (tileEdgeRefs.Count + 1) / 2) + 3) / 4;
                if (palUint4s + edgeU4Check + tileHdrUint4s + refU4Check + sbUint4s + alphaUint4s > budgetUint4s)
                {
                    edges.Clear();
                    BuildTileIndex(edges, labels, workRes, workRes, tGrid, 2, isHybrid, sbRes, out tileHeaders, out tileEdgeRefs);
                    budgetTrimmed = true;
                }
            }

            // 5. Pack all tables into uint[] arrays
            var paletteWords = new uint[actualColors];
            for (int i = 0; i < actualColors; i++)
            {
                paletteWords[i] = PackRgba8(palette[i]);
            }

            var edgeWords = new uint[Math.Max(2, edges.Count * 2)];
            for (int i = 0; i < edges.Count; i++)
            {
                DirectedEdge e = edges[i];
                uint q0x = (uint)ClampInt((int)Math.Round(Clamp01(e.X0) * 2047f), 0, 2047);
                uint q0y = (uint)ClampInt((int)Math.Round(Clamp01(e.Y0) * 2047f), 0, 2047);
                uint q1x = (uint)ClampInt((int)Math.Round(Clamp01(e.X1) * 2047f), 0, 2047);
                uint q1y = (uint)ClampInt((int)Math.Round(Clamp01(e.Y1) * 2047f), 0, 2047);
                uint li = (uint)ClampInt(e.LeftIdx, 0, 31);
                uint ri = (uint)ClampInt(e.RightIdx, 0, 31);

                edgeWords[i * 2] = q0x | (q0y << 11) | (li << 22) | (ri << 27);
                edgeWords[i * 2 + 1] = q1x | (q1y << 11);
            }

            var tileEdgeIndexWords = new uint[Math.Max(1, (tileEdgeRefs.Count + 1) / 2)];
            for (int i = 0; i < tileEdgeRefs.Count; i++)
            {
                uint val = tileEdgeRefs[i];
                if ((i & 1) == 0) tileEdgeIndexWords[i >> 1] |= val;
                else tileEdgeIndexWords[i >> 1] |= (val << 16);
            }

            uint[] smoothBaseWords = null;
            if (isHybrid)
            {
                RgbaImage sbImg = image.CropAndResizeBilinear(crop, sbRes, sbRes);
                int count = sbRes * sbRes;
                smoothBaseWords = new uint[(count + 1) / 2];
                for (int i = 0; i < count; i++)
                {
                    int o = i * 4;
                    uint c565 = BlockBC1Encoder.PackRgb565(sbImg.Pixels[o], sbImg.Pixels[o + 1], sbImg.Pixels[o + 2]);
                    if ((i & 1) == 0) smoothBaseWords[i >> 1] |= c565;
                    else smoothBaseWords[i >> 1] |= (c565 << 16);
                }
            }

            uint[] alphaWords = null;
            int aW = 0, aH = 0;
            if (isHybrid && hasAlpha)
            {
                aW = alphaRes;
                aH = alphaRes;
                RgbaImage aImg = image.CropAndResizeBilinear(crop, aW, aH);
                int count = aW * aH;
                alphaWords = new uint[(count + 7) / 8];
                for (int i = 0; i < count; i++)
                {
                    uint q = (uint)ClampInt((int)Math.Round(Clamp01(aImg.Pixels[i * 4 + 3]) * 15f), 0, 15);
                    alphaWords[i >> 3] |= (q << ((i & 7) * 4));
                }
            }

            int totalU4 =
                ((paletteWords.Length + 3) / 4) +
                ((edgeWords.Length + 3) / 4) +
                ((tileHeaders.Length + 3) / 4) +
                ((tileEdgeIndexWords.Length + 3) / 4) +
                (smoothBaseWords != null ? (smoothBaseWords.Length + 3) / 4 : 0) +
                (alphaWords != null ? (alphaWords.Length + 3) / 4 : 0);

            sw.Stop();
            return new VectorSdfResult
            {
                Mode = mode,
                PaletteSize = actualColors,
                TileGrid = tGrid,
                MaxEdgesPerTile = curMaxPerTile,
                EdgeCount = edges.Count,
                TotalTileEdgeRefs = tileEdgeRefs.Count,
                TraceResolution = workRes,
                PaletteWords = paletteWords,
                EdgeWords = edgeWords,
                TileHeaderWords = tileHeaders,
                TileEdgeIndexWords = tileEdgeIndexWords,
                HasSmoothBase = isHybrid,
                SmoothBaseRes = sbRes,
                SmoothBaseWords = smoothBaseWords,
                HasVaryingAlpha = hasAlpha,
                AlphaWidth = aW,
                AlphaHeight = aH,
                AlphaWords = alphaWords,
                UvCrop = crop,
                TotalUint4s = totalU4,
                TotalConstantBytes = totalU4 * 16,
                ContentHash = image.ComputeContentHashHex(),
                WasBudgetTrimmed = budgetTrimmed,
                EncodeTimeMs = sw.Elapsed.TotalMilliseconds
            };
        }

        /// <summary>
        /// Evaluates the packed VectorSdfResult at UV (u, v) using bit-exact logic matching HLSL TexZeroEvaluateVectorSdf.
        /// <paramref name="aaWidth"/> corresponds to length(fwidth(uv)) * 0.7071 in fragment shader.
        /// </summary>
        public static Float4 Evaluate(VectorSdfResult data, float u, float v, float aaWidth = 0.001f)
        {
            Float2 ruv = data.UvCrop.RemapUv(u, v);
            int tx = ClampInt((int)Math.Floor(ruv.X * data.TileGrid), 0, data.TileGrid - 1);
            int ty = ClampInt((int)Math.Floor(ruv.Y * data.TileGrid), 0, data.TileGrid - 1);
            uint header = data.TileHeaderWords[ty * data.TileGrid + tx];
            int edgeStart = (int)(header & 0xFFFFu);
            int edgeCount = (int)((header >> 16) & 0xFFu);
            int bgIdx = ClampInt((int)((header >> 24) & 0xFFu), 0, data.PaletteSize - 1);

            Float4 smoothBase = Float4.One;
            if (data.HasSmoothBase && data.SmoothBaseWords != null)
            {
                smoothBase = SampleSmoothBaseBilinear(data.SmoothBaseWords, data.SmoothBaseRes, ruv.X, ruv.Y);
            }

            if (edgeCount == 0 || data.EdgeCount == 0)
            {
                Float4 solidCol = data.HasSmoothBase ? smoothBase : UnpackRgba8(data.PaletteWords[bgIdx]);
                if (data.HasSmoothBase && data.HasVaryingAlpha && data.AlphaWords != null)
                {
                    float a = SampleMask4BitBilinear(data.AlphaWords, data.AlphaWidth, data.AlphaHeight, ruv.X, ruv.Y);
                    solidCol = new Float4(solidCol.X, solidCol.Y, solidCol.Z, a);
                }
                return solidCol;
            }

            float bestDist = 1e9f;
            float bestOrth = -1f;
            float bestSigned = 0f;
            int bestLeft = bgIdx;
            int bestRight = bgIdx;

            for (int k = 0; k < edgeCount; k++)
            {
                int refIdx = edgeStart + k;
                uint packedRef = data.TileEdgeIndexWords[refIdx >> 1];
                int eIdx = (int)(((refIdx & 1) == 0) ? (packedRef & 0xFFFFu) : (packedRef >> 16));
                if (eIdx >= data.EdgeCount) continue;

                uint e0 = data.EdgeWords[eIdx * 2];
                uint e1 = data.EdgeWords[eIdx * 2 + 1];

                float x0 = (e0 & 0x7FFu) * (1f / 2047f);
                float y0 = ((e0 >> 11) & 0x7FFu) * (1f / 2047f);
                int leftIdx = (int)((e0 >> 22) & 0x1Fu);
                int rightIdx = (int)((e0 >> 27) & 0x1Fu);
                float x1 = (e1 & 0x7FFu) * (1f / 2047f);
                float y1 = ((e1 >> 11) & 0x7FFu) * (1f / 2047f);

                float abx = x1 - x0;
                float aby = y1 - y0;
                float len2 = abx * abx + aby * aby;
                if (len2 < 1e-10f) continue;

                float apx = ruv.X - x0;
                float apy = ruv.Y - y0;
                float t = (apx * abx + apy * aby) / len2;
                if (t < 0f) t = 0f; else if (t > 1f) t = 1f;

                float dx = ruv.X - (x0 + abx * t);
                float dy = ruv.Y - (y0 + aby * t);
                float dist = (float)Math.Sqrt(dx * dx + dy * dy);

                float invLen = 1f / (float)Math.Sqrt(len2);
                float dirX = abx * invLen;
                float dirY = aby * invLen;
                float crossVal = dirX * dy - dirY * dx;
                float orth = Math.Abs(crossVal) / Math.Max(dist, 1e-6f);

                if (dist < bestDist - 1e-5f || (Math.Abs(dist - bestDist) <= 1e-5f && orth > bestOrth))
                {
                    bestDist = dist;
                    bestOrth = orth;
                    bestSigned = crossVal >= 0f ? dist : -dist;
                    bestLeft = leftIdx;
                    bestRight = rightIdx;
                }
            }

            float aa = Math.Max(aaWidth, 1e-4f);
            float w = SmoothStep(-aa, aa, bestSigned);
            Float4 colL = UnpackRgba8(data.PaletteWords[ClampInt(bestLeft, 0, data.PaletteSize - 1)]);
            Float4 colR = UnpackRgba8(data.PaletteWords[ClampInt(bestRight, 0, data.PaletteSize - 1)]);
            Float4 vecCol = new Float4(
                colR.X + (colL.X - colR.X) * w,
                colR.Y + (colL.Y - colR.Y) * w,
                colR.Z + (colL.Z - colR.Z) * w,
                colR.W + (colL.W - colR.W) * w);

            if (!data.HasSmoothBase)
                return vecCol;

            float band = 1.20f / Math.Max(8, data.SmoothBaseRes);
            float edgeProx = 1f - SmoothStep(band * 0.55f, band, bestDist);
            float r = smoothBase.X + (vecCol.X - smoothBase.X) * edgeProx;
            float g = smoothBase.Y + (vecCol.Y - smoothBase.Y) * edgeProx;
            float b = smoothBase.Z + (vecCol.Z - smoothBase.Z) * edgeProx;
            float alpha = vecCol.W;
            if (data.HasVaryingAlpha && data.AlphaWords != null)
            {
                float sa = SampleMask4BitBilinear(data.AlphaWords, data.AlphaWidth, data.AlphaHeight, ruv.X, ruv.Y);
                alpha = sa + (vecCol.W - sa) * edgeProx;
            }
            return new Float4(r, g, b, alpha);
        }

        public static RgbaImage Decode(VectorSdfResult data, int width, int height)
        {
            var img = new RgbaImage(width, height);
            float aa = 0.70710678f / Math.Max(width, height);
            for (int y = 0; y < height; y++)
            {
                float v = (y + 0.5f) / height;
                for (int x = 0; x < width; x++)
                {
                    float u = (x + 0.5f) / width;
                    img.SetPixel(x, y, Evaluate(data, u, v, aa));
                }
            }
            return img;
        }

        // -----------------------------------------------------------------------------------------
        // Step 1: Deterministic Farthest-Point + K-Means RGBA Palette Quantization
        // -----------------------------------------------------------------------------------------
        private static Float4[] FitPaletteKMeans(RgbaImage img, int maxColors)
        {
            int n = img.Width * img.Height;
            float[] p = img.Pixels;

            // Collect quantized unique histogram buckets so small high-contrast accents are never missed
            var bucketSum = new Dictionary<int, double[]>(512);
            for (int i = 0; i < n; i++)
            {
                int o = i * 4;
                float r = Clamp01(p[o]), g = Clamp01(p[o + 1]), b = Clamp01(p[o + 2]), a = Clamp01(p[o + 3]);
                int key = ((int)(a * 7f) << 15) | ((int)(r * 31f) << 10) | ((int)(g * 31f) << 5) | (int)(b * 31f);
                if (!bucketSum.TryGetValue(key, out double[] acc))
                {
                    acc = new double[5];
                    bucketSum[key] = acc;
                }
                acc[0] += r; acc[1] += g; acc[2] += b; acc[3] += a; acc[4] += 1.0;
            }

            var uniqColors = new List<Float4>(bucketSum.Count);
            var uniqWeights = new List<float>(bucketSum.Count);
            foreach (var kv in bucketSum)
            {
                double[] acc = kv.Value;
                float inv = (float)(1.0 / acc[4]);
                uniqColors.Add(new Float4((float)acc[0] * inv, (float)acc[1] * inv, (float)acc[2] * inv, (float)acc[3] * inv));
                uniqWeights.Add((float)acc[4]);
            }

            if (uniqColors.Count <= maxColors)
            {
                return uniqColors.ToArray();
            }

            // Seed 0: most frequent color bucket
            int bestSeed = 0;
            float bestW = -1f;
            for (int i = 0; i < uniqColors.Count; i++)
            {
                if (uniqWeights[i] > bestW) { bestW = uniqWeights[i]; bestSeed = i; }
            }

            var centroids = new List<Float4>(maxColors) { uniqColors[bestSeed] };
            var minDist2 = new float[uniqColors.Count];
            for (int i = 0; i < uniqColors.Count; i++)
                minDist2[i] = ColorDistSq(uniqColors[i], centroids[0]);

            // Farthest-point seeding with mild weight factor so true accents beat 1px noise
            for (int c = 1; c < maxColors; c++)
            {
                int nextIdx = -1;
                float bestScore = -1f;
                for (int i = 0; i < uniqColors.Count; i++)
                {
                    // Weight exponent 0.25 ensures a 0.1% accent color with high contrast still gets picked!
                    float score = minDist2[i] * (float)Math.Pow(uniqWeights[i], 0.25);
                    if (score > bestScore)
                    {
                        bestScore = score;
                        nextIdx = i;
                    }
                }
                if (nextIdx < 0 || minDist2[nextIdx] < 1e-5f) break;
                Float4 chosen = uniqColors[nextIdx];
                centroids.Add(chosen);
                for (int i = 0; i < uniqColors.Count; i++)
                {
                    float d2 = ColorDistSq(uniqColors[i], chosen);
                    if (d2 < minDist2[i]) minDist2[i] = d2;
                }
            }

            int k = centroids.Count;
            var pal = centroids.ToArray();
            var sumR = new double[k];
            var sumG = new double[k];
            var sumB = new double[k];
            var sumA = new double[k];
            var sumW = new double[k];

            for (int iter = 0; iter < 10; iter++)
            {
                Array.Clear(sumR, 0, k);
                Array.Clear(sumG, 0, k);
                Array.Clear(sumB, 0, k);
                Array.Clear(sumA, 0, k);
                Array.Clear(sumW, 0, k);

                for (int i = 0; i < uniqColors.Count; i++)
                {
                    Float4 col = uniqColors[i];
                    float w = uniqWeights[i];
                    int best = 0;
                    float bd = ColorDistSq(col, pal[0]);
                    for (int c = 1; c < k; c++)
                    {
                        float d = ColorDistSq(col, pal[c]);
                        if (d < bd) { bd = d; best = c; }
                    }
                    sumR[best] += col.X * w;
                    sumG[best] += col.Y * w;
                    sumB[best] += col.Z * w;
                    sumA[best] += col.W * w;
                    sumW[best] += w;
                }

                for (int c = 0; c < k; c++)
                {
                    if (sumW[c] > 0.0)
                    {
                        double inv = 1.0 / sumW[c];
                        pal[c] = new Float4((float)(sumR[c] * inv), (float)(sumG[c] * inv), (float)(sumB[c] * inv), (float)(sumA[c] * inv));
                    }
                }
            }

            return pal;
        }

        private static byte[] AssignLabels(RgbaImage img, Float4[] palette)
        {
            int n = img.Width * img.Height;
            int k = palette.Length;
            float[] p = img.Pixels;
            var labels = new byte[n];

            for (int i = 0; i < n; i++)
            {
                int o = i * 4;
                float r = p[o], g = p[o + 1], b = p[o + 2], a = p[o + 3];
                int best = 0;
                float bd = float.MaxValue;
                for (int c = 0; c < k; c++)
                {
                    float dr = r - palette[c].X;
                    float dg = g - palette[c].Y;
                    float db = b - palette[c].Z;
                    float da = (a - palette[c].W) * 2.0f;
                    float d = dr * dr + dg * dg + db * db + da * da;
                    if (d < bd) { bd = d; best = c; }
                }
                labels[i] = (byte)best;
            }
            return labels;
        }

        private static void DespeckleIsolated(byte[] labels, int w, int h)
        {
            if (w < 3 || h < 3) return;
            var copy = new byte[labels.Length];
            Array.Copy(labels, copy, labels.Length);

            for (int y = 1; y < h - 1; y++)
            {
                int row = y * w;
                for (int x = 1; x < w - 1; x++)
                {
                    byte c = copy[row + x];
                    byte n0 = copy[row - w + x - 1];
                    byte n1 = copy[row - w + x];
                    byte n2 = copy[row - w + x + 1];
                    byte n3 = copy[row + x - 1];
                    byte n4 = copy[row + x + 1];
                    byte n5 = copy[row + w + x - 1];
                    byte n6 = copy[row + w + x];
                    byte n7 = copy[row + w + x + 1];

                    byte cand = n1;
                    int match = 0;
                    if (n0 == cand) match++;
                    if (n1 == cand) match++;
                    if (n2 == cand) match++;
                    if (n3 == cand) match++;
                    if (n4 == cand) match++;
                    if (n5 == cand) match++;
                    if (n6 == cand) match++;
                    if (n7 == cand) match++;

                    if (cand != c && match >= 7)
                    {
                        labels[row + x] = cand;
                    }
                }
            }
        }

        // -----------------------------------------------------------------------------------------
        // Step 2: Directed Crack-Edge Extraction & Maximal Chain Tracing
        // -----------------------------------------------------------------------------------------
        private static void ExtractBoundaryChains(
            byte[] labels,
            RgbaImage workImg,
            int w,
            int h,
            Float4[] palette,
            float contrastMin,
            float sourceEdgeJumpMin,
            out List<List<GridPt>> chains,
            out List<int> chainLefts,
            out List<int> chainRights,
            out List<bool> chainClosed)
        {
            int stride = w + 1;
            var cracks = new List<RawCrack>(w * 8);
            float[] srcPx = workImg.Pixels;
            float jumpMin2 = sourceEdgeJumpMin * sourceEdgeJumpMin;

            // Horizontal cracks between (x, y) below and (x, y+1) above
            for (int y = 0; y < h - 1; y++)
            {
                int row0 = y * w;
                int row1 = (y + 1) * w;
                for (int x = 0; x < w; x++)
                {
                    int below = labels[row0 + x];
                    int above = labels[row1 + x];
                    if (below == above) continue;
                    if (!PassesContrast(palette[above], palette[below], contrastMin)) continue;
                    if (jumpMin2 > 0f && !PassesLocalSourceJump(srcPx, (row0 + x) * 4, (row1 + x) * 4, jumpMin2)) continue;

                    int v0 = (y + 1) * stride + x;
                    int v1 = (y + 1) * stride + (x + 1);
                    // Natural orientation: v0->v1 (RIGHT) has left=above, right=below.
                    // Canonicalize left < right so edges connect head-to-tail seamlessly!
                    if (above < below)
                        cracks.Add(new RawCrack { V0 = v0, V1 = v1, LeftIdx = above, RightIdx = below });
                    else
                        cracks.Add(new RawCrack { V0 = v1, V1 = v0, LeftIdx = below, RightIdx = above });
                }
            }

            // Vertical cracks between (x, y) left and (x+1, y) right
            for (int y = 0; y < h; y++)
            {
                int row = y * w;
                for (int x = 0; x < w - 1; x++)
                {
                    int left = labels[row + x];
                    int right = labels[row + x + 1];
                    if (left == right) continue;
                    if (!PassesContrast(palette[left], palette[right], contrastMin)) continue;
                    if (jumpMin2 > 0f && !PassesLocalSourceJump(srcPx, (row + x) * 4, (row + x + 1) * 4, jumpMin2)) continue;

                    int v0 = y * stride + (x + 1);
                    int v1 = (y + 1) * stride + (x + 1);
                    // Natural orientation: v0->v1 (UP) has left=left, right=right.
                    if (left < right)
                        cracks.Add(new RawCrack { V0 = v0, V1 = v1, LeftIdx = left, RightIdx = right });
                    else
                        cracks.Add(new RawCrack { V0 = v1, V1 = v0, LeftIdx = right, RightIdx = left });
                }
            }

            chains = new List<List<GridPt>>();
            chainLefts = new List<int>();
            chainRights = new List<int>();
            chainClosed = new List<bool>();
            if (cracks.Count == 0) return;

            // Group cracks by canonical pair (left, right) and chain head-to-tail at non-junction vertices
            var outgoing = new Dictionary<long, List<int>>(cracks.Count);
            var incomingCount = new Dictionary<long, int>(cracks.Count);
            var vertexTotalDeg = new Dictionary<int, int>(cracks.Count);

            for (int i = 0; i < cracks.Count; i++)
            {
                RawCrack c = cracks[i];
                long pairTag = ((long)c.LeftIdx << 5) | (long)c.RightIdx;
                long outKey = (pairTag << 32) | (uint)c.V0;
                long inKey = (pairTag << 32) | (uint)c.V1;

                if (!outgoing.TryGetValue(outKey, out List<int> list))
                {
                    list = new List<int>(2);
                    outgoing[outKey] = list;
                }
                list.Add(i);

                incomingCount.TryGetValue(inKey, out int ic);
                incomingCount[inKey] = ic + 1;

                vertexTotalDeg.TryGetValue(c.V0, out int d0);
                vertexTotalDeg[c.V0] = d0 + 1;
                vertexTotalDeg.TryGetValue(c.V1, out int d1);
                vertexTotalDeg[c.V1] = d1 + 1;
            }

            var used = new bool[cracks.Count];
            float invW = 1f / w;
            float invH = 1f / h;

            // Pass A: Start chains from junction/boundary endpoints (degree != 2 or in-degree != 1)
            for (int i = 0; i < cracks.Count; i++)
            {
                if (used[i]) continue;
                RawCrack c = cracks[i];
                long pairTag = ((long)c.LeftIdx << 5) | (long)c.RightIdx;
                long inKey = (pairTag << 32) | (uint)c.V0;
                incomingCount.TryGetValue(inKey, out int inDeg);
                vertexTotalDeg.TryGetValue(c.V0, out int vDeg);
                if (inDeg == 1 && vDeg == 2) continue;

                TraceSingleChain(i, cracks, used, outgoing, vertexTotalDeg, stride, invW, invH,
                    chains, chainLefts, chainRights, chainClosed);
            }

            // Pass B: Remaining unused cracks form pure closed loops
            for (int i = 0; i < cracks.Count; i++)
            {
                if (used[i]) continue;
                TraceSingleChain(i, cracks, used, outgoing, vertexTotalDeg, stride, invW, invH,
                    chains, chainLefts, chainRights, chainClosed);
            }
        }

        private static void TraceSingleChain(
            int startIdx,
            List<RawCrack> cracks,
            bool[] used,
            Dictionary<long, List<int>> outgoing,
            Dictionary<int, int> vertexTotalDeg,
            int stride,
            float invW,
            float invH,
            List<List<GridPt>> chains,
            List<int> chainLefts,
            List<int> chainRights,
            List<bool> chainClosed)
        {
            RawCrack first = cracks[startIdx];
            long pairTag = ((long)first.LeftIdx << 5) | (long)first.RightIdx;
            var pts = new List<GridPt>(32);

            int startV = first.V0;
            pts.Add(new GridPt((startV % stride) * invW, (startV / stride) * invH));

            int curIdx = startIdx;
            int curV = startV;
            bool closed = false;

            while (curIdx >= 0)
            {
                used[curIdx] = true;
                RawCrack c = cracks[curIdx];
                curV = c.V1;
                pts.Add(new GridPt((curV % stride) * invW, (curV / stride) * invH));

                if (curV == startV)
                {
                    closed = true;
                    break;
                }

                // Stop at multi-region T-junctions so junctions remain exact anchor points
                if (vertexTotalDeg.TryGetValue(curV, out int vDeg) && vDeg != 2)
                    break;

                long outKey = (pairTag << 32) | (uint)curV;
                int nextIdx = -1;
                if (outgoing.TryGetValue(outKey, out List<int> cands))
                {
                    for (int k = 0; k < cands.Count; k++)
                    {
                        if (!used[cands[k]]) { nextIdx = cands[k]; break; }
                    }
                }
                curIdx = nextIdx;
            }

            if (pts.Count >= 2)
            {
                chains.Add(pts);
                chainLefts.Add(first.LeftIdx);
                chainRights.Add(first.RightIdx);
                chainClosed.Add(closed);
            }
        }

        // -----------------------------------------------------------------------------------------
        // Step 3: Collinear Merge -> Staircase Subpixel Smoothing -> Douglas-Peucker Simplification
        // -----------------------------------------------------------------------------------------
        private static List<DirectedEdge> SimplifyChainsToEdges(
            List<List<GridPt>> rawChains,
            List<int> chainLefts,
            List<int> chainRights,
            List<bool> chainClosed,
            Float4[] palette,
            float epsilon)
        {
            var result = new List<DirectedEdge>(rawChains.Count * 4);
            float shortRunThreshold = epsilon * 4.5f;

            for (int c = 0; c < rawChains.Count; c++)
            {
                List<GridPt> merged = CollapseCollinear(rawChains[c], chainClosed[c]);
                if (merged.Count < 2) continue;

                List<GridPt> smoothed = SmoothStaircases(merged, chainClosed[c], shortRunThreshold);
                List<GridPt> simp = SimplifyChain(smoothed, chainClosed[c], epsilon);

                int li = chainLefts[c];
                int ri = chainRights[c];
                float contrast = (float)Math.Sqrt(ColorDistSq(palette[li], palette[ri]));

                int segCount = simp.Count - 1;
                for (int i = 0; i < segCount; i++)
                {
                    GridPt a = simp[i];
                    GridPt b = simp[i + 1];
                    float dx = b.X - a.X;
                    float dy = b.Y - a.Y;
                    if (dx * dx + dy * dy < 1e-8f) continue;
                    result.Add(new DirectedEdge
                    {
                        X0 = a.X,
                        Y0 = a.Y,
                        X1 = b.X,
                        Y1 = b.Y,
                        LeftIdx = li,
                        RightIdx = ri,
                        Contrast = contrast
                    });
                }
            }

            return result;
        }

        private static List<GridPt> CollapseCollinear(List<GridPt> pts, bool closed)
        {
            if (pts.Count <= 2) return new List<GridPt>(pts);
            var outPts = new List<GridPt>(pts.Count);
            outPts.Add(pts[0]);

            for (int i = 1; i < pts.Count - 1; i++)
            {
                GridPt prev = outPts[outPts.Count - 1];
                GridPt cur = pts[i];
                GridPt next = pts[i + 1];
                float dx1 = cur.X - prev.X, dy1 = cur.Y - prev.Y;
                float dx2 = next.X - cur.X, dy2 = next.Y - cur.Y;
                float cross = Math.Abs(dx1 * dy2 - dy1 * dx2);
                if (cross > 1e-9f)
                {
                    outPts.Add(cur);
                }
            }
            outPts.Add(pts[pts.Count - 1]);

            // For closed loops, check wrap-around collinearity at index 0
            if (closed && outPts.Count > 3)
            {
                GridPt prev = outPts[outPts.Count - 2];
                GridPt cur = outPts[0];
                GridPt next = outPts[1];
                float cross = Math.Abs((cur.X - prev.X) * (next.Y - cur.Y) - (cur.Y - prev.Y) * (next.X - cur.X));
                if (cross <= 1e-9f)
                {
                    outPts.RemoveAt(0);
                    outPts[outPts.Count - 1] = outPts[0];
                }
            }

            return outPts;
        }

        private static List<GridPt> SmoothStaircases(List<GridPt> pts, bool closed, float shortRunThreshold)
        {
            int n = pts.Count;
            if (n <= 3) return pts;

            // Identify vertices that belong to short staircase/curve runs (preserving long 90-degree corners!)
            var cur = new GridPt[n];
            var next = new GridPt[n];
            for (int i = 0; i < n; i++) cur[i] = pts[i];

            float maxLen2 = shortRunThreshold * shortRunThreshold;
            int loopCount = closed ? n - 1 : n;

            for (int pass = 0; pass < 2; pass++)
            {
                Array.Copy(cur, next, n);
                int start = closed ? 0 : 1;
                int end = closed ? loopCount : n - 1;
                for (int i = start; i < end; i++)
                {
                    int iPrev = (i == 0) ? (loopCount - 1) : (i - 1);
                    int iNext = (i + 1 == loopCount && closed) ? 0 : (i + 1);
                    float d1x = cur[i].X - cur[iPrev].X, d1y = cur[i].Y - cur[iPrev].Y;
                    float d2x = cur[iNext].X - cur[i].X, d2y = cur[iNext].Y - cur[i].Y;
                    float l1 = d1x * d1x + d1y * d1y;
                    float l2 = d2x * d2x + d2y * d2y;

                    // Only smooth if BOTH incident runs are short (staircase or fine curve)
                    if (l1 <= maxLen2 && l2 <= maxLen2)
                    {
                        next[i] = new GridPt(
                            0.25f * cur[iPrev].X + 0.5f * cur[i].X + 0.25f * cur[iNext].X,
                            0.25f * cur[iPrev].Y + 0.5f * cur[i].Y + 0.25f * cur[iNext].Y);
                    }
                }
                if (closed) next[n - 1] = next[0];
                var tmp = cur; cur = next; next = tmp;
            }

            return new List<GridPt>(cur);
        }

        private static List<GridPt> SimplifyChain(List<GridPt> pts, bool closed, float epsilon)
        {
            if (pts.Count <= 2) return pts;

            if (!closed)
            {
                return DouglasPeucker(pts, 0, pts.Count - 1, epsilon);
            }

            // Closed loop: find the two farthest vertices to split cleanly without distorting the shape
            int m = pts.Count - 1; // pts[m] == pts[0]
            if (m <= 3) return pts;

            int idxA = 0;
            float maxD2 = -1f;
            for (int i = 1; i < m; i++)
            {
                float d2 = DistSq(pts[0], pts[i]);
                if (d2 > maxD2) { maxD2 = d2; idxA = i; }
            }
            int idxB = 0;
            maxD2 = -1f;
            for (int i = 0; i < m; i++)
            {
                float d2 = DistSq(pts[idxA], pts[i]);
                if (d2 > maxD2) { maxD2 = d2; idxB = i; }
            }

            if (idxA == idxB) return pts;
            if (idxA > idxB) { int t = idxA; idxA = idxB; idxB = t; }

            var half1 = new List<GridPt>(idxB - idxA + 1);
            for (int i = idxA; i <= idxB; i++) half1.Add(pts[i]);

            var half2 = new List<GridPt>(m - (idxB - idxA) + 1);
            for (int i = idxB; i < m; i++) half2.Add(pts[i]);
            for (int i = 0; i <= idxA; i++) half2.Add(pts[i]);

            List<GridPt> s1 = DouglasPeucker(half1, 0, half1.Count - 1, epsilon);
            List<GridPt> s2 = DouglasPeucker(half2, 0, half2.Count - 1, epsilon);

            var combined = new List<GridPt>(s1.Count + s2.Count);
            combined.AddRange(s1);
            for (int i = 1; i < s2.Count; i++) combined.Add(s2[i]);
            return combined;
        }

        private static List<GridPt> DouglasPeucker(List<GridPt> pts, int first, int last, float epsilon)
        {
            var keep = new bool[pts.Count];
            keep[first] = true;
            keep[last] = true;

            var stack = new Stack<(int a, int b)>();
            stack.Push((first, last));
            float eps2 = epsilon * epsilon;

            while (stack.Count > 0)
            {
                var (a, b) = stack.Pop();
                if (b <= a + 1) continue;

                GridPt pa = pts[a];
                GridPt pb = pts[b];
                int maxIdx = -1;
                float maxDist2 = -1f;

                for (int i = a + 1; i < b; i++)
                {
                    float d2 = PointToSegmentDistSq(pts[i].X, pts[i].Y, pa.X, pa.Y, pb.X, pb.Y);
                    if (d2 > maxDist2)
                    {
                        maxDist2 = d2;
                        maxIdx = i;
                    }
                }

                if (maxIdx > a && maxDist2 > eps2)
                {
                    keep[maxIdx] = true;
                    stack.Push((a, maxIdx));
                    stack.Push((maxIdx, b));
                }
            }

            var outPts = new List<GridPt>();
            for (int i = first; i <= last; i++)
                if (keep[i]) outPts.Add(pts[i]);
            return outPts;
        }

        // -----------------------------------------------------------------------------------------
        // Step 4: Spatial Tile Index Construction
        // -----------------------------------------------------------------------------------------
        private static void BuildTileIndex(
            List<DirectedEdge> edges,
            byte[] labels,
            int w,
            int h,
            int tGrid,
            int maxEdgesPerTile,
            bool isHybrid,
            int smoothBaseRes,
            out uint[] tileHeaders,
            out List<ushort> tileEdgeRefs)
        {
            int tileCount = tGrid * tGrid;
            tileHeaders = new uint[tileCount];
            tileEdgeRefs = new List<ushort>(tileCount * 2);

            float tileSize = 1f / tGrid;
            float pad = isHybrid
                ? Math.Max(tileSize * 0.45f, 1.25f / Math.Max(8, smoothBaseRes))
                : tileSize * 0.35f;

            // Spatial binning of edges into candidate tiles
            var tileBuckets = new List<(int edgeIdx, float score)>[tileCount];
            for (int eIdx = 0; eIdx < edges.Count; eIdx++)
            {
                DirectedEdge e = edges[eIdx];
                float minX = Math.Min(e.X0, e.X1) - pad;
                float maxX = Math.Max(e.X0, e.X1) + pad;
                float minY = Math.Min(e.Y0, e.Y1) - pad;
                float maxY = Math.Max(e.Y0, e.Y1) + pad;

                int tx0 = ClampInt((int)Math.Floor(minX * tGrid), 0, tGrid - 1);
                int tx1 = ClampInt((int)Math.Floor(maxX * tGrid), 0, tGrid - 1);
                int ty0 = ClampInt((int)Math.Floor(minY * tGrid), 0, tGrid - 1);
                int ty1 = ClampInt((int)Math.Floor(maxY * tGrid), 0, tGrid - 1);

                float segLen = (float)Math.Sqrt((e.X1 - e.X0) * (e.X1 - e.X0) + (e.Y1 - e.Y0) * (e.Y1 - e.Y0));

                for (int ty = ty0; ty <= ty1; ty++)
                {
                    float by0 = ty * tileSize;
                    float by1 = by0 + tileSize;
                    for (int tx = tx0; tx <= tx1; tx++)
                    {
                        float bx0 = tx * tileSize;
                        float bx1 = bx0 + tileSize;

                        float distToBox = SegmentToAabbDist(e.X0, e.Y0, e.X1, e.Y1, bx0, by0, bx1, by1);
                        if (distToBox > pad) continue;

                        int tIdx = ty * tGrid + tx;
                        var bucket = tileBuckets[tIdx];
                        if (bucket == null)
                        {
                            bucket = new List<(int, float)>(8);
                            tileBuckets[tIdx] = bucket;
                        }
                        // Prioritize edges that actually pass inside the tile, then higher-contrast & longer edges
                        float insideBoost = distToBox <= 1e-6f ? 10.0f : 1.0f / (1.0f + distToBox * tGrid * 4.0f);
                        float score = insideBoost * (segLen + 0.004f) * (e.Contrast * e.Contrast + 0.02f);
                        bucket.Add((eIdx, score));
                    }
                }
            }

            var hist = new int[32];
            for (int ty = 0; ty < tGrid; ty++)
            {
                int py0 = (ty * h) / tGrid;
                int py1 = Math.Max(py0 + 1, ((ty + 1) * h) / tGrid);
                for (int tx = 0; tx < tGrid; tx++)
                {
                    int px0 = (tx * w) / tGrid;
                    int px1 = Math.Max(px0 + 1, ((tx + 1) * w) / tGrid);

                    // Majority background color in tile
                    Array.Clear(hist, 0, hist.Length);
                    int stepY = Math.Max(1, (py1 - py0) / 8);
                    int stepX = Math.Max(1, (px1 - px0) / 8);
                    for (int py = py0; py < py1; py += stepY)
                    {
                        int row = py * w;
                        for (int px = px0; px < px1; px += stepX)
                        {
                            int lbl = labels[row + px];
                            if (lbl < 32) hist[lbl]++;
                        }
                    }
                    int bgIdx = 0;
                    int bgCount = -1;
                    for (int c = 0; c < 32; c++)
                    {
                        if (hist[c] > bgCount) { bgCount = hist[c]; bgIdx = c; }
                    }

                    int tIdx = ty * tGrid + tx;
                    var bucket = tileBuckets[tIdx];
                    int start = tileEdgeRefs.Count;
                    int count = 0;

                    if (bucket != null && bucket.Count > 0)
                    {
                        if (bucket.Count > maxEdgesPerTile)
                        {
                            bucket.Sort((a, b) => b.score.CompareTo(a.score));
                        }
                        int take = Math.Min(bucket.Count, maxEdgesPerTile);
                        if (start + take <= 65535)
                        {
                            for (int k = 0; k < take; k++)
                                tileEdgeRefs.Add((ushort)bucket[k].edgeIdx);
                            count = take;
                        }
                    }

                    tileHeaders[tIdx] = ((uint)start & 0xFFFFu)
                                      | (((uint)count & 0xFFu) << 16)
                                      | (((uint)bgIdx & 0xFFu) << 24);
                }
            }
        }

        // -----------------------------------------------------------------------------------------
        // Geometry & Packing Helpers
        // -----------------------------------------------------------------------------------------
        private static float SegmentToAabbDist(float x0, float y0, float x1, float y1, float bx0, float by0, float bx1, float by1)
        {
            // Check if either endpoint is inside or segment intersects AABB
            if (x0 >= bx0 && x0 <= bx1 && y0 >= by0 && y0 <= by1) return 0f;
            if (x1 >= bx0 && x1 <= bx1 && y1 >= by0 && y1 <= by1) return 0f;
            if (SegmentIntersectsAabb(x0, y0, x1, y1, bx0, by0, bx1, by1)) return 0f;

            // Otherwise minimum distance from the 4 box corners to segment + endpoints to box
            float d2 = PointToSegmentDistSq(bx0, by0, x0, y0, x1, y1);
            d2 = Math.Min(d2, PointToSegmentDistSq(bx1, by0, x0, y0, x1, y1));
            d2 = Math.Min(d2, PointToSegmentDistSq(bx0, by1, x0, y0, x1, y1));
            d2 = Math.Min(d2, PointToSegmentDistSq(bx1, by1, x0, y0, x1, y1));
            d2 = Math.Min(d2, PointToAabbDistSq(x0, y0, bx0, by0, bx1, by1));
            d2 = Math.Min(d2, PointToAabbDistSq(x1, y1, bx0, by0, bx1, by1));
            return (float)Math.Sqrt(d2);
        }

        private static bool SegmentIntersectsAabb(float x0, float y0, float x1, float y1, float bx0, float by0, float bx1, float by1)
        {
            float dx = x1 - x0;
            float dy = y1 - y0;
            float tMin = 0f, tMax = 1f;
            if (!ClipAxis(dx, bx0 - x0, bx1 - x0, ref tMin, ref tMax)) return false;
            if (!ClipAxis(dy, by0 - y0, by1 - y0, ref tMin, ref tMax)) return false;
            return tMin <= tMax;
        }

        private static bool ClipAxis(float d, float lo, float hi, ref float tMin, ref float tMax)
        {
            if (Math.Abs(d) < 1e-12f) return lo <= 0f && hi >= 0f;
            float inv = 1f / d;
            float t0 = lo * inv;
            float t1 = hi * inv;
            if (t0 > t1) { float tmp = t0; t0 = t1; t1 = tmp; }
            if (t0 > tMin) tMin = t0;
            if (t1 < tMax) tMax = t1;
            return tMin <= tMax;
        }

        private static float PointToAabbDistSq(float px, float py, float bx0, float by0, float bx1, float by1)
        {
            float dx = px < bx0 ? (bx0 - px) : (px > bx1 ? (px - bx1) : 0f);
            float dy = py < by0 ? (by0 - py) : (py > by1 ? (py - by1) : 0f);
            return dx * dx + dy * dy;
        }

        private static float PointToSegmentDistSq(float px, float py, float ax, float ay, float bx, float by)
        {
            float abx = bx - ax, aby = by - ay;
            float len2 = abx * abx + aby * aby;
            if (len2 < 1e-12f) return (px - ax) * (px - ax) + (py - ay) * (py - ay);
            float t = ((px - ax) * abx + (py - ay) * aby) / len2;
            if (t < 0f) t = 0f; else if (t > 1f) t = 1f;
            float dx = px - (ax + abx * t);
            float dy = py - (ay + aby * t);
            return dx * dx + dy * dy;
        }

        private static float DistSq(GridPt a, GridPt b)
        {
            float dx = a.X - b.X, dy = a.Y - b.Y;
            return dx * dx + dy * dy;
        }

        private static bool PassesLocalSourceJump(float[] px, int o0, int o1, float jumpMin2)
        {
            float dr = px[o0] - px[o1];
            float dg = px[o0 + 1] - px[o1 + 1];
            float db = px[o0 + 2] - px[o1 + 2];
            float da = (px[o0 + 3] - px[o1 + 3]) * 2.0f;
            return (dr * dr + dg * dg + db * db + da * da) >= jumpMin2;
        }

        private static bool PassesContrast(Float4 a, Float4 b, float threshold)
        {
            if (Math.Abs(a.W - b.W) >= 0.12f) return true;
            float dr = a.X - b.X, dg = a.Y - b.Y, db = a.Z - b.Z;
            return (dr * dr + dg * dg + db * db) >= threshold * threshold;
        }

        private static float ColorDistSq(Float4 a, Float4 b)
        {
            float dr = a.X - b.X;
            float dg = a.Y - b.Y;
            float db = a.Z - b.Z;
            float da = (a.W - b.W) * 2.0f;
            return dr * dr + dg * dg + db * db + da * da;
        }

        private static Float4 SampleSmoothBaseBilinear(uint[] words, int res, float u, float v)
        {
            float fx = u * res - 0.5f;
            float fy = v * res - 0.5f;
            int x0 = (int)Math.Floor(fx);
            int y0 = (int)Math.Floor(fy);
            float tx = fx - x0;
            float ty = fy - y0;

            Float4 c00 = FetchSmoothBase(words, res, x0, y0);
            Float4 c10 = FetchSmoothBase(words, res, x0 + 1, y0);
            Float4 c01 = FetchSmoothBase(words, res, x0, y0 + 1);
            Float4 c11 = FetchSmoothBase(words, res, x0 + 1, y0 + 1);

            float w00 = (1f - tx) * (1f - ty);
            float w10 = tx * (1f - ty);
            float w01 = (1f - tx) * ty;
            float w11 = tx * ty;

            return new Float4(
                c00.X * w00 + c10.X * w10 + c01.X * w01 + c11.X * w11,
                c00.Y * w00 + c10.Y * w10 + c01.Y * w01 + c11.Y * w11,
                c00.Z * w00 + c10.Z * w10 + c01.Z * w01 + c11.Z * w11,
                1f);
        }

        private static Float4 FetchSmoothBase(uint[] words, int res, int x, int y)
        {
            x = ClampInt(x, 0, res - 1);
            y = ClampInt(y, 0, res - 1);
            int idx = y * res + x;
            uint w = words[idx >> 1];
            uint c565 = ((idx & 1) == 0) ? (w & 0xFFFFu) : (w >> 16);
            BlockBC1Encoder.UnpackRgb565(c565, out float r, out float g, out float b);
            return new Float4(r, g, b, 1f);
        }

        private static float SampleMask4BitBilinear(uint[] words, int width, int height, float u, float v)
        {
            float fx = u * width - 0.5f;
            float fy = v * height - 0.5f;
            int x0 = (int)Math.Floor(fx);
            int y0 = (int)Math.Floor(fy);
            float tx = fx - x0;
            float ty = fy - y0;
            float m00 = FetchMask4Bit(words, width, height, x0, y0);
            float m10 = FetchMask4Bit(words, width, height, x0 + 1, y0);
            float m01 = FetchMask4Bit(words, width, height, x0, y0 + 1);
            float m11 = FetchMask4Bit(words, width, height, x0 + 1, y0 + 1);
            float top = m00 + (m10 - m00) * tx;
            float bot = m01 + (m11 - m01) * tx;
            return top + (bot - top) * ty;
        }

        private static float FetchMask4Bit(uint[] words, int width, int height, int x, int y)
        {
            x = ClampInt(x, 0, width - 1);
            y = ClampInt(y, 0, height - 1);
            int idx = y * width + x;
            uint q = (words[idx >> 3] >> ((idx & 7) * 4)) & 0xFu;
            return q * (1f / 15f);
        }

        public static uint PackRgba8(Float4 c)
        {
            uint r = (uint)ClampInt((int)Math.Round(Clamp01(c.X) * 255f), 0, 255);
            uint g = (uint)ClampInt((int)Math.Round(Clamp01(c.Y) * 255f), 0, 255);
            uint b = (uint)ClampInt((int)Math.Round(Clamp01(c.Z) * 255f), 0, 255);
            uint a = (uint)ClampInt((int)Math.Round(Clamp01(c.W) * 255f), 0, 255);
            return r | (g << 8) | (b << 16) | (a << 24);
        }

        public static Float4 UnpackRgba8(uint rgba)
        {
            return new Float4(
                (rgba & 0xFFu) * (1f / 255f),
                ((rgba >> 8) & 0xFFu) * (1f / 255f),
                ((rgba >> 16) & 0xFFu) * (1f / 255f),
                ((rgba >> 24) & 0xFFu) * (1f / 255f));
        }

        private static float SmoothStep(float e0, float e1, float x)
        {
            float t = (x - e0) / Math.Max(e1 - e0, 1e-8f);
            if (t < 0f) t = 0f; else if (t > 1f) t = 1f;
            return t * t * (3f - 2f * t);
        }

        private static int ClampInt(int v, int min, int max) => v < min ? min : (v > max ? max : v);
        private static float Clamp01(float v) => v < 0f ? 0f : (v > 1f ? 1f : v);
    }
}
