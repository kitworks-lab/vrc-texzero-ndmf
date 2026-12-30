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

        private int _kYCoCgDecompose = -1;
        private int _kYCoCgClearShape = -1;
        private int _kYCoCgAssignShape = -1;
        private int _kYCoCgFinalizeShape = -1;
        private int _kYCoCgQuantShape = -1;
        private int _kYCoCgOptGains = -1;
        private int _kYCoCgClearGain = -1;
        private int _kYCoCgAssignGain = -1;
        private int _kYCoCgFinalizeGain = -1;
        private int _kYCoCgJointAssign = -1;
        private int _kYCoCgBoundary = -1;

        private int _kBc5Means = -1;
        private int _kBc5Clear = -1;
        private int _kBc5Assign = -1;
        private int _kBc5Finalize = -1;
        private int _kBc5Encode = -1;
        private int _kBc1Encode = -1;

        private bool _initialized;
        private bool _avqReady;
        private bool _ycocgReady;
        private bool _secondaryReady;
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
                return _avqReady && _ycocgReady && _secondaryReady;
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
            _ycocgReady = false;
            _secondaryReady = false;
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
                _ycocgReady = false;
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

                bool allAvqSupported = _avqShader.IsSupported(_kAvqMeans)
                                    && _avqShader.IsSupported(_kAvqClear)
                                    && _avqShader.IsSupported(_kAvqAssign)
                                    && _avqShader.IsSupported(_kAvqFinalize)
                                    && _avqShader.IsSupported(_kAvqEncodeBc1)
                                    && _avqShader.IsSupported(_kAvqBoundary);
                if (!allAvqSupported)
                {
                    _unavailableReason = "One or more AVQ ComputeShader kernels are not supported on current GPU.";
                    _avqReady = false;
                    return;
                }
                _avqReady = true;
            }
            catch (Exception ex)
            {
                _unavailableReason = $"Failed to initialize AVQ ComputeShader: {ex.Message}";
                _avqReady = false;
                return;
            }

            _ycocgShader = AssetDatabase.LoadAssetAtPath<ComputeShader>(YCoCgComputeShaderPath);
            if (_ycocgShader == null)
            {
                _unavailableReason = $"ComputeShader not found at '{YCoCgComputeShaderPath}'";
                _ycocgReady = false;
                return;
            }

            try
            {
                _kYCoCgDecompose = _ycocgShader.FindKernel("YCoCgDecomposeRank1");
                _kYCoCgClearShape = _ycocgShader.FindKernel("YCoCgClearShapeAccum");
                _kYCoCgAssignShape = _ycocgShader.FindKernel("YCoCgShapeAssignD4Exact");
                _kYCoCgFinalizeShape = _ycocgShader.FindKernel("YCoCgFinalizeShapes");
                _kYCoCgQuantShape = _ycocgShader.FindKernel("YCoCgQuantizeShapes");
                _kYCoCgOptGains = _ycocgShader.FindKernel("YCoCgComputeOptimalGains");
                _kYCoCgClearGain = _ycocgShader.FindKernel("YCoCgClearGainAccum");
                _kYCoCgAssignGain = _ycocgShader.FindKernel("YCoCgGainAssign");
                _kYCoCgFinalizeGain = _ycocgShader.FindKernel("YCoCgFinalizeGains");
                _kYCoCgJointAssign = _ycocgShader.FindKernel("YCoCgJointAssignD4Exact");
                _kYCoCgBoundary = _ycocgShader.FindKernel("YCoCgBoundaryRefineCheckerboard");

                bool allYCoCgSupported = _ycocgShader.IsSupported(_kYCoCgDecompose)
                                      && _ycocgShader.IsSupported(_kYCoCgClearShape)
                                      && _ycocgShader.IsSupported(_kYCoCgAssignShape)
                                      && _ycocgShader.IsSupported(_kYCoCgFinalizeShape)
                                      && _ycocgShader.IsSupported(_kYCoCgQuantShape)
                                      && _ycocgShader.IsSupported(_kYCoCgOptGains)
                                      && _ycocgShader.IsSupported(_kYCoCgClearGain)
                                      && _ycocgShader.IsSupported(_kYCoCgAssignGain)
                                      && _ycocgShader.IsSupported(_kYCoCgFinalizeGain)
                                      && _ycocgShader.IsSupported(_kYCoCgJointAssign)
                                      && _ycocgShader.IsSupported(_kYCoCgBoundary);
                if (!allYCoCgSupported)
                {
                    _unavailableReason = "One or more YCoCgResidual ComputeShader kernels are not supported on current GPU.";
                    _ycocgReady = false;
                    return;
                }
                _ycocgReady = true;
            }
            catch (Exception ex)
            {
                _unavailableReason = $"Failed to initialize YCoCgResidual ComputeShader: {ex.Message}";
                _ycocgReady = false;
                return;
            }

            _secondaryShader = AssetDatabase.LoadAssetAtPath<ComputeShader>(SecondaryComputeShaderPath);
            if (_secondaryShader == null)
            {
                _unavailableReason = $"ComputeShader not found at '{SecondaryComputeShaderPath}'";
                _secondaryReady = false;
                return;
            }

            try
            {
                _kBc5Means = _secondaryShader.FindKernel("Bc5ComputeMeans");
                _kBc5Clear = _secondaryShader.FindKernel("Bc5ClearAccum");
                _kBc5Assign = _secondaryShader.FindKernel("Bc5VqAssignExact");
                _kBc5Finalize = _secondaryShader.FindKernel("Bc5FinalizeCentroids");
                _kBc5Encode = _secondaryShader.FindKernel("EncodeBc5Blocks96");
                _kBc1Encode = _secondaryShader.FindKernel("EncodeBc1Blocks64");

                bool allSecSupported = _secondaryShader.IsSupported(_kBc5Means)
                                    && _secondaryShader.IsSupported(_kBc5Clear)
                                    && _secondaryShader.IsSupported(_kBc5Assign)
                                    && _secondaryShader.IsSupported(_kBc5Finalize)
                                    && _secondaryShader.IsSupported(_kBc5Encode)
                                    && _secondaryShader.IsSupported(_kBc1Encode);
                if (!allSecSupported)
                {
                    _unavailableReason = "One or more Secondary BC5/BC1 ComputeShader kernels are not supported on current GPU.";
                    _secondaryReady = false;
                    return;
                }
                _secondaryReady = true;
                _unavailableReason = string.Empty;
            }
            catch (Exception ex)
            {
                _unavailableReason = $"Failed to initialize Secondary ComputeShader: {ex.Message}";
                _secondaryReady = false;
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

            if (!IsAvailable || !_ycocgReady || _ycocgShader == null) return false;
            if (blockResidRgb == null || initShapeCentroids == null || totalBlocks <= 0 || shapeDictSize <= 0 || maxGainDict <= 0)
                return false;

            ComputeBuffer residRgbBuf = null;
            ComputeBuffer rawShapeBuf = null;
            ComputeBuffer shapeWeightBuf = null;
            ComputeBuffer shapeCentroidsBuf = null;
            ComputeBuffer blockShapeKeyBuf = null;
            ComputeBuffer shapeAccumBuf = null;
            ComputeBuffer shapeAccumWBuf = null;
            ComputeBuffer shapeDictWordsBuf = null;
            ComputeBuffer qShapesBuf = null;
            ComputeBuffer qShapeNormSqBuf = null;
            ComputeBuffer qShapeTopSqBuf = null;
            ComputeBuffer qShapeLeftSqBuf = null;
            ComputeBuffer blockGainsBuf = null;
            ComputeBuffer blockGainWeightsBuf = null;
            ComputeBuffer blockSoftShrunkBuf = null;
            ComputeBuffer anySoftShrunkBuf = null;
            ComputeBuffer gainCentroidsBuf = null;
            ComputeBuffer gainAccumBuf = null;
            ComputeBuffer gainAccumWBuf = null;
            ComputeBuffer qGainsW2Buf = null;
            ComputeBuffer codesBufA = null;
            ComputeBuffer codesBufB = null;
            ComputeBuffer boundaryMetaBuf = null;

            try
            {
                int groupsBlocks = DivCeil(totalBlocks, 64);
                int groupsShapes = DivCeil(shapeDictSize, 64);
                int groupsClearShape = DivCeil(shapeDictSize * 16, 64);

                residRgbBuf = new ComputeBuffer(totalBlocks * 48, sizeof(float));
                residRgbBuf.SetData(blockResidRgb, 0, 0, totalBlocks * 48);

                rawShapeBuf = new ComputeBuffer(totalBlocks * 16, sizeof(float));
                shapeWeightBuf = new ComputeBuffer(totalBlocks, sizeof(float));
                shapeCentroidsBuf = new ComputeBuffer(shapeDictSize * 16, sizeof(float));
                shapeCentroidsBuf.SetData(initShapeCentroids, 0, 0, shapeDictSize * 16);

                blockShapeKeyBuf = new ComputeBuffer(totalBlocks, sizeof(uint));
                shapeAccumBuf = new ComputeBuffer(shapeDictSize * 16, sizeof(int));
                shapeAccumWBuf = new ComputeBuffer(shapeDictSize, sizeof(uint));
                shapeDictWordsBuf = new ComputeBuffer(shapeDictSize * 2, sizeof(uint));
                qShapesBuf = new ComputeBuffer(shapeDictSize * 16, sizeof(float));
                qShapeNormSqBuf = new ComputeBuffer(shapeDictSize, sizeof(float));
                qShapeTopSqBuf = new ComputeBuffer(shapeDictSize * 8, sizeof(float));
                qShapeLeftSqBuf = new ComputeBuffer(shapeDictSize * 8, sizeof(float));

                blockGainsBuf = new ComputeBuffer(totalBlocks * 3, sizeof(float));
                blockGainWeightsBuf = new ComputeBuffer(totalBlocks, sizeof(float));
                blockSoftShrunkBuf = new ComputeBuffer(totalBlocks, sizeof(uint));
                anySoftShrunkBuf = new ComputeBuffer(1, sizeof(uint));
                anySoftShrunkBuf.SetData(new uint[] { 0u });

                _ycocgShader.SetInt("_TotalBlocks", totalBlocks);
                _ycocgShader.SetInt("_ShapeDictSize", shapeDictSize);
                _ycocgShader.SetInt("_AdaptiveHighContrast", adaptiveHighContrastPrecision ? 1 : 0);
                _ycocgShader.SetFloat("_ResidualSoftShrink", residualSoftShrink);
                _ycocgShader.SetFloat("_BoundaryWeight", boundaryContinuityWeight);

                // 1. GPU Rank-1 SVD decomposition
                _ycocgShader.SetBuffer(_kYCoCgDecompose, "_BlockResidRgb", residRgbBuf);
                _ycocgShader.SetBuffer(_kYCoCgDecompose, "_BlockRawShape", rawShapeBuf);
                _ycocgShader.SetBuffer(_kYCoCgDecompose, "_BlockShapeWeight", shapeWeightBuf);
                _ycocgShader.Dispatch(_kYCoCgDecompose, groupsBlocks, 1, 1);

                // 2. Full S x 8 x 2 exact D4 shape LBG refinement (4 GPU-resident iterations)
                _ycocgShader.SetBuffer(_kYCoCgClearShape, "_ShapeAccum", shapeAccumBuf);
                _ycocgShader.SetBuffer(_kYCoCgClearShape, "_ShapeAccumW", shapeAccumWBuf);

                _ycocgShader.SetBuffer(_kYCoCgAssignShape, "_BlockRawShape", rawShapeBuf);
                _ycocgShader.SetBuffer(_kYCoCgAssignShape, "_BlockShapeWeight", shapeWeightBuf);
                _ycocgShader.SetBuffer(_kYCoCgAssignShape, "_ShapeCentroids", shapeCentroidsBuf);
                _ycocgShader.SetBuffer(_kYCoCgAssignShape, "_BlockShapeKey", blockShapeKeyBuf);
                _ycocgShader.SetBuffer(_kYCoCgAssignShape, "_ShapeAccum", shapeAccumBuf);
                _ycocgShader.SetBuffer(_kYCoCgAssignShape, "_ShapeAccumW", shapeAccumWBuf);

                _ycocgShader.SetBuffer(_kYCoCgFinalizeShape, "_ShapeAccum", shapeAccumBuf);
                _ycocgShader.SetBuffer(_kYCoCgFinalizeShape, "_ShapeAccumW", shapeAccumWBuf);
                _ycocgShader.SetBuffer(_kYCoCgFinalizeShape, "_ShapeCentroids", shapeCentroidsBuf);

                _ycocgShader.SetInt("_DoAccumulate", 1);
                for (int it = 0; it < 4; it++)
                {
                    _ycocgShader.Dispatch(_kYCoCgClearShape, groupsClearShape, 1, 1);
                    _ycocgShader.Dispatch(_kYCoCgAssignShape, groupsBlocks, 1, 1);
                    _ycocgShader.Dispatch(_kYCoCgFinalizeShape, groupsShapes, 1, 1);
                }
                _ycocgShader.SetInt("_DoAccumulate", 0);
                _ycocgShader.Dispatch(_kYCoCgAssignShape, groupsBlocks, 1, 1);

                // 3. Quantize ShapeDict to 4-bit [-7..+7] & precompute norms + top/left edge norms
                _ycocgShader.SetBuffer(_kYCoCgQuantShape, "_ShapeCentroids", shapeCentroidsBuf);
                _ycocgShader.SetBuffer(_kYCoCgQuantShape, "_ShapeDictWords", shapeDictWordsBuf);
                _ycocgShader.SetBuffer(_kYCoCgQuantShape, "_QShapes", qShapesBuf);
                _ycocgShader.SetBuffer(_kYCoCgQuantShape, "_QShapeNormSq", qShapeNormSqBuf);
                _ycocgShader.SetBuffer(_kYCoCgQuantShape, "_QShapeTopSq", qShapeTopSqBuf);
                _ycocgShader.SetBuffer(_kYCoCgQuantShape, "_QShapeLeftSq", qShapeLeftSqBuf);
                _ycocgShader.Dispatch(_kYCoCgQuantShape, groupsShapes, 1, 1);

                // 4. Compute L2-optimal 3D RGB gains + Phase 7 C1 soft-shrinkage
                _ycocgShader.SetBuffer(_kYCoCgOptGains, "_BlockResidRgb", residRgbBuf);
                _ycocgShader.SetBuffer(_kYCoCgOptGains, "_BlockShapeKey", blockShapeKeyBuf);
                _ycocgShader.SetBuffer(_kYCoCgOptGains, "_QShapes", qShapesBuf);
                _ycocgShader.SetBuffer(_kYCoCgOptGains, "_QShapeNormSq", qShapeNormSqBuf);
                _ycocgShader.SetBuffer(_kYCoCgOptGains, "_BlockGains", blockGainsBuf);
                _ycocgShader.SetBuffer(_kYCoCgOptGains, "_BlockGainWeights", blockGainWeightsBuf);
                _ycocgShader.SetBuffer(_kYCoCgOptGains, "_BlockSoftShrunk", blockSoftShrunkBuf);
                _ycocgShader.SetBuffer(_kYCoCgOptGains, "_AnySoftShrunk", anySoftShrunkBuf);
                _ycocgShader.Dispatch(_kYCoCgOptGains, groupsBlocks, 1, 1);

                // 5. Fast deterministic strided TSVQ seeding for 3D RGB GainDict (< 1 ms on <= 8192 3D vectors)
                var allGains = new float[totalBlocks * 3];
                var allGainW = new float[totalBlocks];
                var anyShrunkArr = new uint[1];
                blockGainsBuf.GetData(allGains);
                blockGainWeightsBuf.GetData(allGainW);
                anySoftShrunkBuf.GetData(anyShrunkArr);
                bool anySoftShrunk = anyShrunkArr[0] != 0u;

                int maxSeedG = Math.Max(maxGainDict * 12, 3072);
                int gStep = totalBlocks > maxSeedG ? Math.Max(1, totalBlocks / maxSeedG) : 1;
                int gSeedCount = (totalBlocks + gStep - 1) / gStep;
                var seedGains = new float[gSeedCount * 3];
                var seedGainW = new float[gSeedCount];
                for (int si = 0; si < gSeedCount; si++)
                {
                    int srcB = si * gStep;
                    seedGains[si * 3] = allGains[srcB * 3];
                    seedGains[si * 3 + 1] = allGains[srcB * 3 + 1];
                    seedGains[si * 3 + 2] = allGains[srcB * 3 + 2];
                    seedGainW[si] = allGainW[srcB];
                }

                float[] initGainCentroids = YCoCgResidualEncoder.BuildInitialWeightedCodebookFlat(
                    seedGains, seedGainW, gSeedCount, 3, maxGainDict, out int actualGainDict);

                gainCentroidsBuf = new ComputeBuffer(actualGainDict * 3, sizeof(float));
                gainCentroidsBuf.SetData(initGainCentroids, 0, 0, actualGainDict * 3);
                gainAccumBuf = new ComputeBuffer(actualGainDict * 3, sizeof(int));
                gainAccumWBuf = new ComputeBuffer(actualGainDict, sizeof(uint));

                int groupsGains = DivCeil(actualGainDict, 64);
                int groupsClearGain = DivCeil(actualGainDict * 3, 64);
                _ycocgShader.SetInt("_GainDictSize", actualGainDict);

                _ycocgShader.SetBuffer(_kYCoCgClearGain, "_GainAccum", gainAccumBuf);
                _ycocgShader.SetBuffer(_kYCoCgClearGain, "_GainAccumW", gainAccumWBuf);

                _ycocgShader.SetBuffer(_kYCoCgAssignGain, "_BlockGains", blockGainsBuf);
                _ycocgShader.SetBuffer(_kYCoCgAssignGain, "_BlockGainWeights", blockGainWeightsBuf);
                _ycocgShader.SetBuffer(_kYCoCgAssignGain, "_GainCentroids", gainCentroidsBuf);
                _ycocgShader.SetBuffer(_kYCoCgAssignGain, "_GainAccum", gainAccumBuf);
                _ycocgShader.SetBuffer(_kYCoCgAssignGain, "_GainAccumW", gainAccumWBuf);

                _ycocgShader.SetBuffer(_kYCoCgFinalizeGain, "_GainAccum", gainAccumBuf);
                _ycocgShader.SetBuffer(_kYCoCgFinalizeGain, "_GainAccumW", gainAccumWBuf);
                _ycocgShader.SetBuffer(_kYCoCgFinalizeGain, "_GainCentroids", gainCentroidsBuf);

                // 6 GPU-resident Gain LBG iterations
                for (int it = 0; it < 6; it++)
                {
                    _ycocgShader.Dispatch(_kYCoCgClearGain, groupsClearGain, 1, 1);
                    _ycocgShader.Dispatch(_kYCoCgAssignGain, groupsBlocks, 1, 1);
                    _ycocgShader.Dispatch(_kYCoCgFinalizeGain, groupsGains, 1, 1);
                }

                // Read back small GainDict (<= 3 KB), enforce exact zero-gain entry, quantize to 10-10-10
                var refinedGains = new float[actualGainDict * 3];
                gainCentroidsBuf.GetData(refinedGains);

                int zeroGainIdx = 0;
                if (anySoftShrunk && actualGainDict >= 2)
                {
                    float minNorm = float.MaxValue;
                    for (int g = 0; g < actualGainDict; g++)
                    {
                        float r = refinedGains[g * 3], gr = refinedGains[g * 3 + 1], b = refinedGains[g * 3 + 2];
                        float n2 = r * r + gr * gr + b * b;
                        if (n2 < minNorm) { minNorm = n2; zeroGainIdx = g; }
                    }
                    refinedGains[zeroGainIdx * 3] = 0f;
                    refinedGains[zeroGainIdx * 3 + 1] = 0f;
                    refinedGains[zeroGainIdx * 3 + 2] = 0f;
                }

                var gainDictWords = new uint[actualGainDict];
                var qGainsW2 = new Vector4[actualGainDict];
                for (int g = 0; g < actualGainDict; g++)
                {
                    uint word = YCoCgResidualEncoder.PackGain101010(refinedGains[g * 3], refinedGains[g * 3 + 1], refinedGains[g * 3 + 2]);
                    gainDictWords[g] = word;
                    YCoCgResidualEncoder.UnpackGain101010(word, out float qr, out float qg, out float qb);
                    float w2 = 1.2f * qr * qr + 2.0f * qg * qg + 0.8f * qb * qb;
                    qGainsW2[g] = new Vector4(qr, qg, qb, w2);
                }

                qGainsW2Buf = new ComputeBuffer(actualGainDict, sizeof(float) * 4);
                qGainsW2Buf.SetData(qGainsW2);
                codesBufA = new ComputeBuffer(totalBlocks, sizeof(uint));
                codesBufB = new ComputeBuffer(totalBlocks, sizeof(uint));

                // 6. Full S x 8 x 2 x G Exact Joint Assignment
                _ycocgShader.SetInt("_ZeroGainIdx", zeroGainIdx);
                _ycocgShader.SetBuffer(_kYCoCgJointAssign, "_BlockResidRgb", residRgbBuf);
                _ycocgShader.SetBuffer(_kYCoCgJointAssign, "_BlockSoftShrunk", blockSoftShrunkBuf);
                _ycocgShader.SetBuffer(_kYCoCgJointAssign, "_QShapes", qShapesBuf);
                _ycocgShader.SetBuffer(_kYCoCgJointAssign, "_QShapeNormSq", qShapeNormSqBuf);
                _ycocgShader.SetBuffer(_kYCoCgJointAssign, "_QGainsW2", qGainsW2Buf);
                _ycocgShader.SetBuffer(_kYCoCgJointAssign, "_OutBlockCodes", codesBufA);
                _ycocgShader.Dispatch(_kYCoCgJointAssign, groupsBlocks, 1, 1);

                ComputeBuffer finalCodesBuf = codesBufA;

                // 7. Race-Free 2-Pass Checkerboard Algebraic Boundary Continuity Refinement
                if (boundaryContinuityWeight > 1e-5f && shapeDictSize > 1 && boundaryMeta != null && boundaryMeta.Length == totalBlocks)
                {
                    boundaryMetaBuf = new ComputeBuffer(totalBlocks, Marshal.SizeOf<GpuBlockBoundaryMeta>());
                    boundaryMetaBuf.SetData(boundaryMeta);

                    _ycocgShader.SetBuffer(_kYCoCgBoundary, "_BlockResidRgb", residRgbBuf);
                    _ycocgShader.SetBuffer(_kYCoCgBoundary, "_QShapes", qShapesBuf);
                    _ycocgShader.SetBuffer(_kYCoCgBoundary, "_QShapeNormSq", qShapeNormSqBuf);
                    _ycocgShader.SetBuffer(_kYCoCgBoundary, "_QShapeTopSq", qShapeTopSqBuf);
                    _ycocgShader.SetBuffer(_kYCoCgBoundary, "_QShapeLeftSq", qShapeLeftSqBuf);
                    _ycocgShader.SetBuffer(_kYCoCgBoundary, "_QGainsW2", qGainsW2Buf);
                    _ycocgShader.SetBuffer(_kYCoCgBoundary, "_BoundaryMeta", boundaryMetaBuf);

                    // Pass 0: even parity (A -> B)
                    _ycocgShader.SetInt("_PassParity", 0);
                    _ycocgShader.SetBuffer(_kYCoCgBoundary, "_InBlockCodes", codesBufA);
                    _ycocgShader.SetBuffer(_kYCoCgBoundary, "_OutBlockCodes", codesBufB);
                    _ycocgShader.Dispatch(_kYCoCgBoundary, groupsBlocks, 1, 1);

                    // Pass 1: odd parity (B -> A)
                    _ycocgShader.SetInt("_PassParity", 1);
                    _ycocgShader.SetBuffer(_kYCoCgBoundary, "_InBlockCodes", codesBufB);
                    _ycocgShader.SetBuffer(_kYCoCgBoundary, "_OutBlockCodes", codesBufA);
                    _ycocgShader.Dispatch(_kYCoCgBoundary, groupsBlocks, 1, 1);

                    finalCodesBuf = codesBufA;
                }

                // 8. Final readback
                var shapeWords = new uint[shapeDictSize * 2];
                shapeDictWordsBuf.GetData(shapeWords);
                var packedCodes = new uint[totalBlocks];
                finalCodesBuf.GetData(packedCodes);

                var sIdxArr = new int[totalBlocks];
                var symArr = new byte[totalBlocks];
                var signArr = new byte[totalBlocks];
                var gIdxArr = new int[totalBlocks];

                for (int b = 0; b < totalBlocks; b++)
                {
                    uint code = packedCodes[b];
                    int s = (int)(code & 0x3FFu);
                    if (s >= shapeDictSize) s = 0;
                    int g = (int)((code >> 14) & 0x3FFu);
                    if (g >= actualGainDict) g = 0;
                    sIdxArr[b] = s;
                    symArr[b] = (byte)((code >> 10) & 7u);
                    signArr[b] = (byte)((code >> 13) & 1u);
                    gIdxArr[b] = g;
                }

                outShapeDictWords = shapeWords;
                outActualShapeDict = shapeDictSize;
                outGainDictWords = gainDictWords;
                outActualGainDict = actualGainDict;
                outBlockShapeIdx = sIdxArr;
                outBlockSym = symArr;
                outBlockSign = signArr;
                outBlockGainIdx = gIdxArr;
                return true;
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[TexZero GPU] YCoCgResidual ComputeShader failed ({ex.Message}); falling back to CPU Single-Threaded.");
                return false;
            }
            finally
            {
                SafeRelease(ref residRgbBuf);
                SafeRelease(ref rawShapeBuf);
                SafeRelease(ref shapeWeightBuf);
                SafeRelease(ref shapeCentroidsBuf);
                SafeRelease(ref blockShapeKeyBuf);
                SafeRelease(ref shapeAccumBuf);
                SafeRelease(ref shapeAccumWBuf);
                SafeRelease(ref shapeDictWordsBuf);
                SafeRelease(ref qShapesBuf);
                SafeRelease(ref qShapeNormSqBuf);
                SafeRelease(ref qShapeTopSqBuf);
                SafeRelease(ref qShapeLeftSqBuf);
                SafeRelease(ref blockGainsBuf);
                SafeRelease(ref blockGainWeightsBuf);
                SafeRelease(ref blockSoftShrunkBuf);
                SafeRelease(ref anySoftShrunkBuf);
                SafeRelease(ref gainCentroidsBuf);
                SafeRelease(ref gainAccumBuf);
                SafeRelease(ref gainAccumWBuf);
                SafeRelease(ref qGainsW2Buf);
                SafeRelease(ref codesBufA);
                SafeRelease(ref codesBufB);
                SafeRelease(ref boundaryMetaBuf);
            }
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
            if (!IsAvailable || !_secondaryReady || _secondaryShader == null) return false;
            if (blockXy == null || outBlockWords == null || blockCount <= 0) return false;

            ComputeBuffer srcXyBuf = null;
            ComputeBuffer centroidsBuf = null;
            ComputeBuffer meansBuf = null;
            ComputeBuffer assignBuf = null;
            ComputeBuffer accumXyBuf = null;
            ComputeBuffer countsBuf = null;
            ComputeBuffer outBc5Buf = null;

            try
            {
                if (!isVq)
                {
                    srcXyBuf = new ComputeBuffer(blockCount * 32, sizeof(float));
                    srcXyBuf.SetData(blockXy, 0, 0, blockCount * 32);
                    outBc5Buf = new ComputeBuffer(blockCount * 3, sizeof(uint));

                    _secondaryShader.SetInt("_BlockCount", blockCount);
                    _secondaryShader.SetBuffer(_kBc5Encode, "_SourceXy", srcXyBuf);
                    _secondaryShader.SetBuffer(_kBc5Encode, "_OutBc5Words", outBc5Buf);
                    _secondaryShader.Dispatch(_kBc5Encode, DivCeil(blockCount, 64), 1, 1);

                    outBc5Buf.GetData(outBlockWords, 0, 0, blockCount * 3);
                    return true;
                }

                if (centroids == null || outAssignments == null || dictSize <= 0) return false;

                srcXyBuf = new ComputeBuffer(blockCount * 32, sizeof(float));
                srcXyBuf.SetData(blockXy, 0, 0, blockCount * 32);
                centroidsBuf = new ComputeBuffer(dictSize * 32, sizeof(float));
                centroidsBuf.SetData(centroids, 0, 0, dictSize * 32);
                meansBuf = new ComputeBuffer(dictSize, sizeof(float) * 2);
                assignBuf = new ComputeBuffer(blockCount, sizeof(uint));
                accumXyBuf = new ComputeBuffer(dictSize * 32, sizeof(uint));
                countsBuf = new ComputeBuffer(dictSize, sizeof(uint));
                outBc5Buf = new ComputeBuffer(dictSize * 3, sizeof(uint));

                int groupsBlocks = DivCeil(blockCount, 64);
                int groupsDict = DivCeil(dictSize, 64);
                int groupsClear = DivCeil(dictSize * 32, 64);

                _secondaryShader.SetInt("_BlockCount", blockCount);
                _secondaryShader.SetInt("_DictSize", dictSize);
                _secondaryShader.SetInt("_UseD4", 0);

                _secondaryShader.SetBuffer(_kBc5Means, "_Centroids", centroidsBuf);
                _secondaryShader.SetBuffer(_kBc5Means, "_CentroidMeans", meansBuf);

                _secondaryShader.SetBuffer(_kBc5Clear, "_AccumXy", accumXyBuf);
                _secondaryShader.SetBuffer(_kBc5Clear, "_ClusterCounts", countsBuf);

                _secondaryShader.SetBuffer(_kBc5Assign, "_SourceXy", srcXyBuf);
                _secondaryShader.SetBuffer(_kBc5Assign, "_Centroids", centroidsBuf);
                _secondaryShader.SetBuffer(_kBc5Assign, "_CentroidMeans", meansBuf);
                _secondaryShader.SetBuffer(_kBc5Assign, "_Assignments", assignBuf);
                _secondaryShader.SetBuffer(_kBc5Assign, "_AccumXy", accumXyBuf);
                _secondaryShader.SetBuffer(_kBc5Assign, "_ClusterCounts", countsBuf);

                _secondaryShader.SetBuffer(_kBc5Finalize, "_AccumXy", accumXyBuf);
                _secondaryShader.SetBuffer(_kBc5Finalize, "_ClusterCounts", countsBuf);
                _secondaryShader.SetBuffer(_kBc5Finalize, "_Centroids", centroidsBuf);

                int iters = Math.Max(1, refineIters);
                _secondaryShader.SetInt("_DoAccumulate", 1);
                for (int it = 0; it < iters; it++)
                {
                    _secondaryShader.Dispatch(_kBc5Means, groupsDict, 1, 1);
                    _secondaryShader.Dispatch(_kBc5Clear, groupsClear, 1, 1);
                    _secondaryShader.Dispatch(_kBc5Assign, groupsBlocks, 1, 1);
                    _secondaryShader.Dispatch(_kBc5Finalize, groupsDict, 1, 1);
                }

                // Final assignment against converged centroids
                _secondaryShader.Dispatch(_kBc5Means, groupsDict, 1, 1);
                _secondaryShader.SetInt("_DoAccumulate", 0);
                _secondaryShader.Dispatch(_kBc5Assign, groupsBlocks, 1, 1);

                // Encode converged dictionary centroids to BC5-96 on GPU
                _secondaryShader.SetInt("_BlockCount", dictSize);
                _secondaryShader.SetBuffer(_kBc5Encode, "_SourceXy", centroidsBuf);
                _secondaryShader.SetBuffer(_kBc5Encode, "_OutBc5Words", outBc5Buf);
                _secondaryShader.Dispatch(_kBc5Encode, groupsDict, 1, 1);

                outBc5Buf.GetData(outBlockWords, 0, 0, dictSize * 3);
                var rawAssign = new uint[blockCount];
                assignBuf.GetData(rawAssign, 0, 0, blockCount);
                for (int b = 0; b < blockCount; b++)
                {
                    int idx = (int)rawAssign[b];
                    outAssignments[b] = (idx >= 0 && idx < dictSize) ? idx : 0;
                }
                return true;
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[TexZero GPU] BC5 ComputeShader failed ({ex.Message}); falling back to CPU Single-Threaded.");
                return false;
            }
            finally
            {
                SafeRelease(ref srcXyBuf);
                SafeRelease(ref centroidsBuf);
                SafeRelease(ref meansBuf);
                SafeRelease(ref assignBuf);
                SafeRelease(ref accumXyBuf);
                SafeRelease(ref countsBuf);
                SafeRelease(ref outBc5Buf);
            }
        }

        public bool TryEncodeBc1Blocks(
            float[] blockRgba,
            int blockCount,
            bool allowPunchthroughAlpha,
            uint[] outBlockWords)
        {
            if (!IsAvailable || !_secondaryReady || _secondaryShader == null) return false;
            if (blockRgba == null || outBlockWords == null || blockCount <= 0) return false;

            ComputeBuffer srcRgbaBuf = null;
            ComputeBuffer outBc1Buf = null;
            try
            {
                srcRgbaBuf = new ComputeBuffer(blockCount * 64, sizeof(float));
                srcRgbaBuf.SetData(blockRgba, 0, 0, blockCount * 64);
                outBc1Buf = new ComputeBuffer(blockCount * 2, sizeof(uint));

                _secondaryShader.SetInt("_BlockCount", blockCount);
                _secondaryShader.SetInt("_HasPunchthrough", allowPunchthroughAlpha ? 1 : 0);
                _secondaryShader.SetBuffer(_kBc1Encode, "_SourceRgba", srcRgbaBuf);
                _secondaryShader.SetBuffer(_kBc1Encode, "_OutBc1Words", outBc1Buf);
                _secondaryShader.Dispatch(_kBc1Encode, DivCeil(blockCount, 64), 1, 1);

                outBc1Buf.GetData(outBlockWords, 0, 0, blockCount * 2);
                return true;
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[TexZero GPU] BC1 ComputeShader failed ({ex.Message}); falling back to CPU Single-Threaded.");
                return false;
            }
            finally
            {
                SafeRelease(ref srcRgbaBuf);
                SafeRelease(ref outBc1Buf);
            }
        }
    }
}
