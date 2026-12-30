using System;
using System.Runtime.InteropServices;
using KitWorks.TexZero.Core;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace KitWorks.TexZero.Editor
{
    /// <summary>
    /// Phase 18 Pure-Unity HLSL ComputeShader GPU Accelerator.
    /// Zero external DLLs, zero CUDA dependencies, zero C# multithreading, 100% bit-deterministic,
    /// and strict try/finally ComputeBuffer release (0 VRAM / GC leak warnings).
    /// </summary>
    [InitializeOnLoad]
    public sealed class UnityComputeGpuAccelerator : ITexZeroGpuAccelerator
    {
        public const string AvqComputeShaderPath = "Packages/com.kitworks.texzero/Shaders/Compute/TexZeroVqBc1Encode.compute";
        public const string YCoCgComputeShaderPath = "Packages/com.kitworks.texzero/Shaders/Compute/TexZeroYCoCgResidualEncode.compute";
        public const string SecondaryComputeShaderPath = "Packages/com.kitworks.texzero/Shaders/Compute/TexZeroSecondaryEncode.compute";

        public static readonly UnityComputeGpuAccelerator Instance = new UnityComputeGpuAccelerator();

        /// <summary>Test/diagnostic hook to simulate ComputeShader unavailability cleanly.</summary>
        public static bool DiagnosticForceUnavailable = false;

        private ComputeShader _avqShader;
        private ComputeShader _ycocgShader;
        private ComputeShader _secondaryShader;

        private int _kAvqMeans = -1;
        private int _kAvqClear = -1;
        private int _kAvqAssign = -1;
        private int _kAvqFinalize = -1;
        private int _kAvqEncodeBc1 = -1;
        private int _kAvqBoundary = -1;

        private bool _initialized;
        private bool _avqReady;
        private string _unavailableReason = string.Empty;

        static UnityComputeGpuAccelerator()
        {
            TexZeroGpuAcceleratorRegistry.RegisterDefault(Instance);
        }

        private UnityComputeGpuAccelerator()
        {
        }

        public bool IsAvailable
        {
            get
            {
                if (DiagnosticForceUnavailable) return false;
                EnsureInitialized();
                return _avqReady;
            }
        }

        public string BackendDisplayName =>
            IsAvailable
                ? $"GPU Compute ({SystemInfo.graphicsDeviceName})"
                : TexZeroGpuAcceleratorRegistry.CpuBackendDisplayName;

        public string UnavailableReason
        {
            get
            {
                if (DiagnosticForceUnavailable) return "forced unavailable by diagnostic override";
                EnsureInitialized();
                return _unavailableReason;
            }
        }

        public void ResetCacheForReload()
        {
            _initialized = false;
            _avqReady = false;
            _avqShader = null;
            _ycocgShader = null;
            _secondaryShader = null;
            _unavailableReason = string.Empty;
        }

        private void EnsureInitialized()
        {
            if (_initialized) return;
            _initialized = true;

            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null || !SystemInfo.supportsComputeShaders)
            {
                _unavailableReason = $"SystemInfo.supportsComputeShaders={SystemInfo.supportsComputeShaders}, deviceType={SystemInfo.graphicsDeviceType}";
                _avqReady = false;
                return;
            }

            _avqShader = AssetDatabase.LoadAssetAtPath<ComputeShader>(AvqComputeShaderPath);
            if (_avqShader == null)
            {
                _unavailableReason = $"ComputeShader not found at '{AvqComputeShaderPath}'";
                _avqReady = false;
                return;
            }

            try
            {
                _kAvqMeans = _avqShader.FindKernel("AvqComputeCentroidMeans");
                _kAvqClear = _avqShader.FindKernel("AvqClearAccum");
                _kAvqAssign = _avqShader.FindKernel("AvqAssignD4Exact");
                _kAvqFinalize = _avqShader.FindKernel("AvqFinalizeCentroids");
                _kAvqEncodeBc1 = _avqShader.FindKernel("AvqEncodeDictBc1AndDecode");
                _kAvqBoundary = _avqShader.FindKernel("AvqBoundaryRefineCheckerboard");

                bool allSupported = _avqShader.IsSupported(_kAvqMeans)
                                 && _avqShader.IsSupported(_kAvqClear)
                                 && _avqShader.IsSupported(_kAvqAssign)
                                 && _avqShader.IsSupported(_kAvqFinalize)
                                 && _avqShader.IsSupported(_kAvqEncodeBc1)
                                 && _avqShader.IsSupported(_kAvqBoundary);
                if (!allSupported)
                {
                    _unavailableReason = "One or more AVQ ComputeShader kernels are not supported on current GPU.";
                    _avqReady = false;
                    return;
                }
                _avqReady = true;
                _unavailableReason = string.Empty;
            }
            catch (Exception ex)
            {
                _unavailableReason = $"Failed to initialize AVQ ComputeShader: {ex.Message}";
                _avqReady = false;
            }
        }

        private static void SafeRelease(ref ComputeBuffer buf)
        {
            if (buf != null)
            {
                buf.Release();
                buf = null;
            }
        }

        private static int DivCeil(int n, int d) => (n + d - 1) / d;

        public bool TryRefineAndAssignAdaptiveVqBc1(
            float[] rawWeightedBlockRgb,
            float[] rawBlockAlpha,
            int totalBlocks,
            float[] centroids,
            int dictSize,
            bool useD4Symmetry,
            bool hasPunchthrough,
            int lbgIterations,
            float boundaryContinuityWeight,
            GpuBlockBoundaryMeta[] boundaryMeta,
            uint[] outDictWords,
            int[] outBlockToDict,
            byte[] outBlockSym)
        {
            if (!IsAvailable || !_avqReady || _avqShader == null) return false;
            if (rawWeightedBlockRgb == null || centroids == null || outDictWords == null || outBlockToDict == null) return false;
            if (totalBlocks <= 0 || dictSize <= 0) return false;

            ComputeBuffer rawRgbBuf = null;
            ComputeBuffer rawAlphaBuf = null;
            ComputeBuffer centroidsBuf = null;
            ComputeBuffer centroidMeansBuf = null;
            ComputeBuffer blockKeysBufA = null;
            ComputeBuffer blockKeysBufB = null;
            ComputeBuffer accumRgbBuf = null;
            ComputeBuffer accumAlphaBuf = null;
            ComputeBuffer countsBuf = null;
            ComputeBuffer dictWordsBuf = null;
            ComputeBuffer dictDecodedWBuf = null;
            ComputeBuffer dictHasHoleBuf = null;
            ComputeBuffer boundaryMetaBuf = null;

            try
            {
                rawRgbBuf = new ComputeBuffer(totalBlocks * 48, sizeof(float));
                rawRgbBuf.SetData(rawWeightedBlockRgb);

                int alphaLen = (hasPunchthrough && rawBlockAlpha != null && rawBlockAlpha.Length >= totalBlocks * 16)
                    ? totalBlocks * 16
                    : 16;
                rawAlphaBuf = new ComputeBuffer(alphaLen, sizeof(float));
                if (hasPunchthrough && rawBlockAlpha != null)
                    rawAlphaBuf.SetData(rawBlockAlpha);
                else
                    rawAlphaBuf.SetData(new float[16]);

                centroidsBuf = new ComputeBuffer(dictSize * 48, sizeof(float));
                centroidsBuf.SetData(centroids, 0, 0, dictSize * 48);

                centroidMeansBuf = new ComputeBuffer(dictSize, sizeof(float) * 4);
                blockKeysBufA = new ComputeBuffer(totalBlocks, sizeof(uint));
                blockKeysBufB = new ComputeBuffer(totalBlocks, sizeof(uint));
                accumRgbBuf = new ComputeBuffer(dictSize * 48, sizeof(uint));
                accumAlphaBuf = new ComputeBuffer(dictSize * 16, sizeof(uint));
                countsBuf = new ComputeBuffer(dictSize, sizeof(uint));
                dictWordsBuf = new ComputeBuffer(dictSize * 2, sizeof(uint));
                dictDecodedWBuf = new ComputeBuffer(dictSize * 48, sizeof(float));
                dictHasHoleBuf = new ComputeBuffer(dictSize, sizeof(uint));

                int groupsBlocks = DivCeil(totalBlocks, 64);
                int groupsDict = DivCeil(dictSize, 64);
                int groupsClear = DivCeil(dictSize * 48, 64);

                _avqShader.SetInt("_TotalBlocks", totalBlocks);
                _avqShader.SetInt("_DictSize", dictSize);
                _avqShader.SetInt("_UseD4", useD4Symmetry ? 1 : 0);
                _avqShader.SetInt("_HasPunchthrough", hasPunchthrough ? 1 : 0);
                _avqShader.SetFloat("_BoundaryWeight", boundaryContinuityWeight);

                // Bind buffers to kernels
                _avqShader.SetBuffer(_kAvqMeans, "_Centroids", centroidsBuf);
                _avqShader.SetBuffer(_kAvqMeans, "_CentroidMeans", centroidMeansBuf);

                _avqShader.SetBuffer(_kAvqClear, "_AccumRgb", accumRgbBuf);
                _avqShader.SetBuffer(_kAvqClear, "_AccumAlpha", accumAlphaBuf);
                _avqShader.SetBuffer(_kAvqClear, "_ClusterCounts", countsBuf);

                _avqShader.SetBuffer(_kAvqAssign, "_RawWeightedBlocks", rawRgbBuf);
                _avqShader.SetBuffer(_kAvqAssign, "_RawBlockAlpha", rawAlphaBuf);
                _avqShader.SetBuffer(_kAvqAssign, "_Centroids", centroidsBuf);
                _avqShader.SetBuffer(_kAvqAssign, "_CentroidMeans", centroidMeansBuf);
                _avqShader.SetBuffer(_kAvqAssign, "_BlockKeys", blockKeysBufA);
                _avqShader.SetBuffer(_kAvqAssign, "_AccumRgb", accumRgbBuf);
                _avqShader.SetBuffer(_kAvqAssign, "_AccumAlpha", accumAlphaBuf);
                _avqShader.SetBuffer(_kAvqAssign, "_ClusterCounts", countsBuf);

                _avqShader.SetBuffer(_kAvqFinalize, "_AccumRgb", accumRgbBuf);
                _avqShader.SetBuffer(_kAvqFinalize, "_ClusterCounts", countsBuf);
                _avqShader.SetBuffer(_kAvqFinalize, "_Centroids", centroidsBuf);

                _avqShader.SetBuffer(_kAvqEncodeBc1, "_Centroids", centroidsBuf);
                _avqShader.SetBuffer(_kAvqEncodeBc1, "_AccumAlpha", accumAlphaBuf);
                _avqShader.SetBuffer(_kAvqEncodeBc1, "_ClusterCounts", countsBuf);
                _avqShader.SetBuffer(_kAvqEncodeBc1, "_DictWords", dictWordsBuf);
                _avqShader.SetBuffer(_kAvqEncodeBc1, "_DictDecodedW", dictDecodedWBuf);
                _avqShader.SetBuffer(_kAvqEncodeBc1, "_CentroidMeans", centroidMeansBuf);
                _avqShader.SetBuffer(_kAvqEncodeBc1, "_DictHasHole", dictHasHoleBuf);

                // GPU-resident LBG iterations (full D x 8 exact D4 + fixed-point atomic M-step)
                int iters = Math.Max(1, lbgIterations);
                _avqShader.SetInt("_DoAccumulate", 1);
                for (int it = 0; it < iters; it++)
                {
                    _avqShader.Dispatch(_kAvqMeans, groupsDict, 1, 1);
                    _avqShader.Dispatch(_kAvqClear, groupsClear, 1, 1);
                    _avqShader.Dispatch(_kAvqAssign, groupsBlocks, 1, 1);
                    _avqShader.Dispatch(_kAvqFinalize, groupsDict, 1, 1);
                }

                // Final assignment pass against converged centroids (also refreshes alpha accumulators if punchthrough)
                _avqShader.Dispatch(_kAvqMeans, groupsDict, 1, 1);
                _avqShader.Dispatch(_kAvqClear, groupsClear, 1, 1);
                _avqShader.SetInt("_DoAccumulate", hasPunchthrough ? 1 : 0);
                _avqShader.Dispatch(_kAvqAssign, groupsBlocks, 1, 1);

                // GPU BC1 dictionary encoding + exact BC1-decoded table for boundary pass
                _avqShader.Dispatch(_kAvqEncodeBc1, groupsDict, 1, 1);

                ComputeBuffer finalKeysBuf = blockKeysBufA;

                // Race-free 2-pass checkerboard boundary-aware assignment against exact BC1-decoded dictionary
                if (boundaryContinuityWeight > 1e-5f && dictSize > 1 && boundaryMeta != null && boundaryMeta.Length == totalBlocks)
                {
                    boundaryMetaBuf = new ComputeBuffer(totalBlocks, Marshal.SizeOf<GpuBlockBoundaryMeta>());
                    boundaryMetaBuf.SetData(boundaryMeta);

                    _avqShader.SetBuffer(_kAvqBoundary, "_RawWeightedBlocks", rawRgbBuf);
                    _avqShader.SetBuffer(_kAvqBoundary, "_DictDecodedW", dictDecodedWBuf);
                    _avqShader.SetBuffer(_kAvqBoundary, "_CentroidMeans", centroidMeansBuf);
                    _avqShader.SetBuffer(_kAvqBoundary, "_DictHasHole", dictHasHoleBuf);
                    _avqShader.SetBuffer(_kAvqBoundary, "_BoundaryMeta", boundaryMetaBuf);

                    // Pass 0: refine even-parity blocks (read A -> write B)
                    _avqShader.SetInt("_PassParity", 0);
                    _avqShader.SetBuffer(_kAvqBoundary, "_InBlockKeys", blockKeysBufA);
                    _avqShader.SetBuffer(_kAvqBoundary, "_OutBlockKeys", blockKeysBufB);
                    _avqShader.Dispatch(_kAvqBoundary, groupsBlocks, 1, 1);

                    // Pass 1: refine odd-parity blocks (read B -> write A)
                    _avqShader.SetInt("_PassParity", 1);
                    _avqShader.SetBuffer(_kAvqBoundary, "_InBlockKeys", blockKeysBufB);
                    _avqShader.SetBuffer(_kAvqBoundary, "_OutBlockKeys", blockKeysBufA);
                    _avqShader.Dispatch(_kAvqBoundary, groupsBlocks, 1, 1);

                    finalKeysBuf = blockKeysBufA;
                }

                // Single readback of dict words + final block keys
                dictWordsBuf.GetData(outDictWords, 0, 0, dictSize * 2);
                var keys = new uint[totalBlocks];
                finalKeysBuf.GetData(keys, 0, 0, totalBlocks);

                for (int b = 0; b < totalBlocks; b++)
                {
                    uint k = keys[b];
                    int c = (int)(k >> 3);
                    if (c < 0 || c >= dictSize) c = 0;
                    outBlockToDict[b] = c;
                    if (useD4Symmetry && outBlockSym != null)
                        outBlockSym[b] = (byte)(k & 7u);
                }
                return true;
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[TexZero GPU] AdaptiveVqBc1 ComputeShader failed ({ex.Message}); falling back to CPU Single-Threaded.");
                return false;
            }
            finally
            {
                SafeRelease(ref rawRgbBuf);
                SafeRelease(ref rawAlphaBuf);
                SafeRelease(ref centroidsBuf);
                SafeRelease(ref centroidMeansBuf);
                SafeRelease(ref blockKeysBufA);
                SafeRelease(ref blockKeysBufB);
                SafeRelease(ref accumRgbBuf);
                SafeRelease(ref accumAlphaBuf);
                SafeRelease(ref countsBuf);
                SafeRelease(ref dictWordsBuf);
                SafeRelease(ref dictDecodedWBuf);
                SafeRelease(ref dictHasHoleBuf);
                SafeRelease(ref boundaryMetaBuf);
            }
        }

        public bool TryEncodeYCoCgResidualBlocks(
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
            out int[] outBlockGainIdx)
        {
            outShapeDictWords = null;
            outActualShapeDict = 0;
            outGainDictWords = null;
            outActualGainDict = 0;
            outBlockShapeIdx = null;
            outBlockSym = null;
            outBlockSign = null;
            outBlockGainIdx = null;
            return false;
        }

        public bool TryRefineAndEncodeNormalBc5(
            float[] blockXy,
            int blockCount,
            bool isVq,
            float[] centroids,
            int dictSize,
            int refineIters,
            uint[] outBlockWords,
            int[] outAssignments)
        {
            return false;
        }

        public bool TryEncodeBc1Blocks(
            float[] blockRgba,
            int blockCount,
            bool allowPunchthroughAlpha,
            uint[] outBlockWords)
        {
            return false;
        }
    }
}
