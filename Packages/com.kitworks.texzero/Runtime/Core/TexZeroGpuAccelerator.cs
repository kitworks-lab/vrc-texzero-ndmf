using System;

namespace KitWorks.TexZero.Core
{
    /// <summary>
    /// Per-block spatial neighbor and checkerboard parity metadata for 100% deterministic,
    /// race-free 2-pass GPU boundary continuity refinement.
    /// Blittable 16-byte struct matching HLSL StructuredBuffer&lt;GpuBlockBoundaryMeta&gt;.
    /// </summary>
    public struct GpuBlockBoundaryMeta
    {
        /// <summary>Same-resolution top neighbor block index in [0..N-1], or -1 if none.</summary>
        public int TopNeighborIdx;
        /// <summary>Same-resolution left neighbor block index in [0..N-1], or -1 if none.</summary>
        public int LeftNeighborIdx;
        /// <summary>Bit 0 = checkerboard parity ((bx + by) &amp; 1). Every valid Top/Left neighbor has strictly opposite parity.</summary>
        public uint ParityAndFlags;
        /// <summary>Reserved padding for 16-byte HLSL struct alignment.</summary>
        public uint Reserved;
    }

    /// <summary>
    /// Phase 19: Blittable 32-byte UV island descriptor matching HLSL StructuredBuffer&lt;GpuUvRepackIsland&gt;.
    /// </summary>
    public struct GpuUvRepackIsland
    {
        public float OrigMinU;
        public float OrigMinV;
        public float OrigWidth;
        public float OrigHeight;
        public int DstX;
        public int DstY;
        public int DstW;
        public int DstH;
    }

    /// <summary>
    /// Phase 19: Blittable 32-byte repacked UV triangle in pixel coordinates [0, targetResolution]
    /// matching HLSL StructuredBuffer&lt;GpuUvRepackTriangle&gt;.
    /// </summary>
    public struct GpuUvRepackTriangle
    {
        public float X0;
        public float Y0;
        public float X1;
        public float Y1;
        public float X2;
        public float Y2;
        public int IslandIndex;
        public int Reserved;
    }

    /// <summary>
    /// Phase 19: Blittable 24-byte triangle-to-tile raster work item (&lt;= 32x32 px per item)
    /// matching HLSL StructuredBuffer&lt;GpuUvRepackTriTile&gt;.
    /// Prevents GPU warp divergence on large UV triangles while guaranteeing 100% bit-deterministic
    /// InterlockedMin coverage rasterization.
    /// </summary>
    public struct GpuUvRepackTriTile
    {
        public int TriIndex;
        public int MinX;
        public int MinY;
        public int MaxX;
        public int MaxY;
        public int Reserved;
    }

    /// <summary>
    /// Phase 19: GPU-resident reusable UV repack coverage context for a single material layout.
    /// Built ONCE from islands + triangles and reused across MainTex and all secondary slots
    /// (zero duplicate triangle rasterization). Always dispose via using / try-finally.
    /// </summary>
    public interface ITexZeroGpuUvRepackContext : IDisposable
    {
        int TargetResolution { get; }
        int ResampleCallCount { get; }

        /// <summary>
        /// Resamples packed RGBA8 (4 B/px) source pixels into the repacked atlas on GPU, executes
        /// deterministic 8-neighbor ping-pong gutter dilation + neutral-mean empty fill, and reads back
        /// packed RGBA8 (4 B/px) at <paramref name="outputResolution"/>.
        /// </summary>
        bool TryResampleAndDilateSlot(
            uint[] srcRgba8,
            int srcWidth,
            int srcHeight,
            int dilatePasses,
            int outputResolution,
            uint[] outRgba8);
    }

    /// <summary>
    /// Engine-independent abstraction for GPU ComputeShader encoding acceleration (Phase 18/19).
    /// Implementations MUST be 100% bit-deterministic (identical inputs produce byte-identical outputs),
    /// use zero C# multithreading, and safely return false on any unavailability so callers transparently
    /// fall back to the deterministic single-threaded CPU encoder.
    /// </summary>
    public interface ITexZeroGpuAccelerator
    {
        /// <summary>True when GPU ComputeShaders and all required TexZero kernels are ready.</summary>
        bool IsAvailable { get; }

        /// <summary>Human-readable backend description, e.g. "GPU Compute (NVIDIA GeForce RTX 3090 Ti)".</summary>
        string BackendDisplayName { get; }

        /// <summary>Diagnostic reason when IsAvailable is false (empty when available).</summary>
        string UnavailableReason { get; }

        /// <summary>
        /// Runs GPU-resident AdaptiveVqBc1 codebook construction (when <paramref name="centroids"/> is null,
        /// using 100% deterministic GPU greedy top-SSE LBG-Split over all blocks), full D x 8 exact D4 LBG refinement
        /// (with deterministic fixed-point integer atomic M-step), GPU BC1 dictionary encoding,
        /// and optional 2-pass checkerboard boundary-aware assignment.
        /// On return, <paramref name="dictSize"/> is updated to the actual active dictionary size (&lt;= input max).
        /// </summary>
        bool TryRefineAndAssignAdaptiveVqBc1(
            float[] rawWeightedBlockRgb,
            float[] rawBlockAlpha,
            int totalBlocks,
            float[] centroids,
            ref int dictSize,
            bool useD4Symmetry,
            bool hasPunchthrough,
            int lbgIterations,
            float boundaryContinuityWeight,
            GpuBlockBoundaryMeta[] boundaryMeta,
            uint[] outDictWords,
            int[] outBlockToDict,
            byte[] outBlockSym);

        /// <summary>
        /// Runs GPU-resident YCoCgResidual Rank-1 decomposition, full S x 8 exact D4 shape LBG refinement,
        /// optimal RGB gain fitting + gain LBG refinement, exact joint S x 8 x 2 x G assignment,
        /// and 2-pass checkerboard boundary continuity refinement.
        /// </summary>
        bool TryEncodeYCoCgResidualBlocks(
            float[] blockResidRgb,
            int totalBlocks,
            float[] initShapeCentroids,
            int shapeDictSize,
            int maxGainDict,
            float residualSoftShrink,
            float boundaryContinuityWeight,
            bool adaptiveHighContrastPrecision,
            GpuBlockBoundaryMeta[] boundaryMeta,
            out uint[] outShapeDictWords,
            out int outActualShapeDict,
            out uint[] outGainDictWords,
            out int outActualGainDict,
            out int[] outBlockShapeIdx,
            out byte[] outBlockSym,
            out byte[] outBlockSign,
            out int[] outBlockGainIdx);

        /// <summary>
        /// Runs GPU VQ-BC5 nearest-neighbor LBG refinement and/or 4x4 BC5-96 normal block compression.
        /// </summary>
        bool TryRefineAndEncodeNormalBc5(
            float[] blockXy,
            int blockCount,
            bool isVq,
            float[] centroids,
            int dictSize,
            int refineIters,
            uint[] outBlockWords,
            int[] outAssignments);

        /// <summary>
        /// Runs GPU 4x4 BC1/DXT1 block compression (exact PCA + 2-iter ALS + RGB565 + optimal selectors).
        /// </summary>
        bool TryEncodeBc1Blocks(
            float[] blockRgba,
            int blockCount,
            bool allowPunchthroughAlpha,
            uint[] outBlockWords);

        /// <summary>
        /// Phase 19: Builds a reusable GPU-resident triangle coverage &amp; island ownership map
        /// for a repacked UV layout so MainTex and all secondary slots share a single rasterization pass.
        /// Returns false if GPU UV repack is unavailable (caller transparently falls back to CPU).
        /// </summary>
        bool TryCreateUvRepackContext(
            GpuUvRepackIsland[] islands,
            GpuUvRepackTriangle[] triangles,
            GpuUvRepackTriTile[] triTiles,
            int targetResolution,
            out ITexZeroGpuUvRepackContext context);
    }

    public readonly struct TexZeroResolvedBackend
    {
        public readonly ITexZeroGpuAccelerator Accelerator;
        public readonly bool UseGpu;
        public readonly string DisplayName;
        public readonly string CacheTag;
        public readonly string WarningMessage;

        public TexZeroResolvedBackend(
            ITexZeroGpuAccelerator accelerator,
            bool useGpu,
            string displayName,
            string cacheTag,
            string warningMessage)
        {
            Accelerator = accelerator;
            UseGpu = useGpu;
            DisplayName = displayName;
            CacheTag = cacheTag;
            WarningMessage = warningMessage;
        }
    }

    /// <summary>
    /// Central registry &amp; backend resolution policy for Phase 18 GPU Compute vs CPU Single-Threaded fallback.
    /// Pure C# (no UnityEngine dependency) so tests and headless .NET 8 environments work cleanly.
    /// </summary>
    public static class TexZeroGpuAcceleratorRegistry
    {
        public const string CpuBackendDisplayName = "CPU Single-Threaded";

        private static ITexZeroGpuAccelerator _defaultAccelerator;

        public static ITexZeroGpuAccelerator Default => _defaultAccelerator;

        public static void RegisterDefault(ITexZeroGpuAccelerator accelerator)
        {
            _defaultAccelerator = accelerator;
        }

        public static TexZeroResolvedBackend Resolve(
            TexZeroEncodingBackend requestedBackend,
            ITexZeroGpuAccelerator candidateOverride = null)
        {
            ITexZeroGpuAccelerator candidate = candidateOverride ?? _defaultAccelerator;

            if (requestedBackend == TexZeroEncodingBackend.CpuDeterministic)
            {
                return new TexZeroResolvedBackend(
                    accelerator: null,
                    useGpu: false,
                    displayName: CpuBackendDisplayName,
                    cacheTag: "cpu",
                    warningMessage: null);
            }

            if (candidate != null && candidate.IsAvailable)
            {
                string name = string.IsNullOrEmpty(candidate.BackendDisplayName)
                    ? "GPU Compute"
                    : candidate.BackendDisplayName;
                return new TexZeroResolvedBackend(
                    accelerator: candidate,
                    useGpu: true,
                    displayName: name,
                    cacheTag: "gpu",
                    warningMessage: null);
            }

            string reason = candidate == null
                ? "no GPU compute accelerator registered"
                : (string.IsNullOrEmpty(candidate.UnavailableReason) ? "ComputeShaders unavailable" : candidate.UnavailableReason);

            string warn = requestedBackend == TexZeroEncodingBackend.GpuCompute
                ? $"[TexZero] EncodingBackend=GpuCompute requested, but GPU Compute is unavailable ({reason}). Automatically falling back to {CpuBackendDisplayName}."
                : null;

            return new TexZeroResolvedBackend(
                accelerator: null,
                useGpu: false,
                displayName: CpuBackendDisplayName,
                cacheTag: "cpu",
                warningMessage: warn);
        }
    }

    /// <summary>
    /// Pure-C# helper to build race-free checkerboard neighbor metadata for 32x32 adaptive macro-tile grids
    /// (L1=4x4, L2=8x8, L3=16x16 blocks/tile). Because every tile side length (4, 8, 16) is even,
    /// parity = (bx + by) &amp; 1 is globally consistent across all same-level tile boundaries.
    /// </summary>
    public static class TexZeroGpuBoundaryHelper
    {
        public const int TileGrid = 32;
        public const int TileCount = TileGrid * TileGrid;

        public static GpuBlockBoundaryMeta[] BuildBlockBoundaryMeta(byte[] tileLevel, int totalBlocks)
        {
            var meta = new GpuBlockBoundaryMeta[totalBlocks];
            if (tileLevel == null || tileLevel.Length != TileCount || totalBlocks <= 0)
                return meta;

            var tileStartBlock = new int[TileCount];
            int cursor = 0;
            for (int t = 0; t < TileCount; t++)
            {
                byte lvl = tileLevel[t];
                if (lvl == 0)
                {
                    tileStartBlock[t] = -1;
                }
                else
                {
                    tileStartBlock[t] = cursor;
                    cursor += (lvl == 3) ? 256 : ((lvl == 2) ? 64 : 16);
                }
            }

            int blk = 0;
            for (int ty = 0; ty < TileGrid; ty++)
            {
                for (int tx = 0; tx < TileGrid; tx++)
                {
                    int tIdx = ty * TileGrid + tx;
                    byte lvl = tileLevel[tIdx];
                    if (lvl == 0) continue;

                    int bps = 2 << lvl; // L1=4, L2=8, L3=16
                    int topTileStart = (ty > 0 && tileLevel[(ty - 1) * TileGrid + tx] == lvl)
                        ? tileStartBlock[(ty - 1) * TileGrid + tx]
                        : -1;
                    int leftTileStart = (tx > 0 && tileLevel[ty * TileGrid + (tx - 1)] == lvl)
                        ? tileStartBlock[ty * TileGrid + (tx - 1)]
                        : -1;

                    for (int by = 0; by < bps; by++)
                    {
                        for (int bx = 0; bx < bps; bx++)
                        {
                            int topIdx = by > 0
                                ? (blk - bps)
                                : (topTileStart >= 0 ? (topTileStart + (bps - 1) * bps + bx) : -1);

                            int leftIdx = bx > 0
                                ? (blk - 1)
                                : (leftTileStart >= 0 ? (leftTileStart + by * bps + (bps - 1)) : -1);

                            uint parity = (uint)((bx + by) & 1);
                            meta[blk] = new GpuBlockBoundaryMeta
                            {
                                TopNeighborIdx = topIdx,
                                LeftNeighborIdx = leftIdx,
                                ParityAndFlags = parity,
                                Reserved = 0u
                            };
                            blk++;
                        }
                    }
                }
            }

            return meta;
        }
    }
}
