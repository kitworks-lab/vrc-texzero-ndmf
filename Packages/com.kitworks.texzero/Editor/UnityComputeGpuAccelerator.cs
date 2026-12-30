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
        public const string UvRepackComputeShaderPath = "Packages/com.kitworks.texzero/Shaders/Compute/TexZeroUvRepack.compute";

        public static readonly UnityComputeGpuAccelerator Instance = new UnityComputeGpuAccelerator();

        /// <summary>Test/diagnostic hook to simulate ComputeShader unavailability cleanly.</summary>
        public static bool DiagnosticForceUnavailable = false;

        private ComputeShader _avqShader;
        private ComputeShader _ycocgShader;
        private ComputeShader _secondaryShader;
        private ComputeShader _uvRepackShader;

        private int _kAvqMeans = -1;
        private int _kAvqClear = -1;
        private int _kAvqAssign = -1;
        private int _kAvqFinalize = -1;
        private int _kAvqEncodeBc1 = -1;
        private int _kAvqBoundary = -1;
        private int _kAvqInitGlobal = -1;
        private int _kAvqSplit = -1;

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
        private int _kYCoCgInitShape = -1;
        private int _kYCoCgSplitShapes = -1;
        private int _kYCoCgInitGain = -1;
        private int _kYCoCgSplitGains = -1;

        private int _kBc5Means = -1;
        private int _kBc5Clear = -1;
        private int _kBc5Assign = -1;
        private int _kBc5Finalize = -1;
        private int _kBc5Encode = -1;
        private int _kBc1Encode = -1;

        private int _kUvClear = -1;
        private int _kUvRasterTiles = -1;
        private int _kUvFillDegen = -1;
        private int _kUvSample = -1;
        private int _kUvDilate = -1;
        private int _kUvAccumMean = -1;
        private int _kUvFillEmpty = -1;
        private int _kUvDownsample = -1;

        private bool _initialized;
        private bool _avqReady;
        private bool _ycocgReady;
        private bool _secondaryReady;
        private bool _uvRepackReady;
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
                return _avqReady && _ycocgReady && _secondaryReady && _uvRepackReady;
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
            _uvRepackReady = false;
            _avqShader = null;
            _ycocgShader = null;
            _secondaryShader = null;
            _uvRepackShader = null;
            _unavailableReason = string.Empty;
        }

        private static ComputeShader LoadComputeShaderWithFallback(string packagePath, string fallbackAssetPath, string shaderFileStem)
        {
            ComputeShader cs = AssetDatabase.LoadAssetAtPath<ComputeShader>(packagePath);
            if (cs != null) return cs;
            cs = AssetDatabase.LoadAssetAtPath<ComputeShader>(fallbackAssetPath);
            if (cs != null) return cs;
            string[] guids = AssetDatabase.FindAssets(shaderFileStem + " t:ComputeShader");
            for (int i = 0; i < guids.Length; i++)
            {
                string path = AssetDatabase.GUIDToAssetPath(guids[i]);
                if (!string.IsNullOrEmpty(path) &&
                    path.EndsWith("/" + shaderFileStem + ".compute", StringComparison.OrdinalIgnoreCase))
                {
                    cs = AssetDatabase.LoadAssetAtPath<ComputeShader>(path);
                    if (cs != null) return cs;
                }
            }
            return null;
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

            _avqShader = LoadComputeShaderWithFallback(
                AvqComputeShaderPath,
                "Assets/KitWorks/TexZero/Shaders/Compute/TexZeroVqBc1Encode.compute",
                "TexZeroVqBc1Encode");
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
                _kAvqInitGlobal = _avqShader.FindKernel("AvqInitGlobalCentroid");
                _kAvqSplit = _avqShader.FindKernel("AvqSelectAndSplitTopSse");

                bool allAvqSupported = _avqShader.IsSupported(_kAvqMeans)
                                    && _avqShader.IsSupported(_kAvqClear)
                                    && _avqShader.IsSupported(_kAvqAssign)
                                    && _avqShader.IsSupported(_kAvqFinalize)
                                    && _avqShader.IsSupported(_kAvqEncodeBc1)
                                    && _avqShader.IsSupported(_kAvqBoundary)
                                    && _avqShader.IsSupported(_kAvqInitGlobal)
                                    && _avqShader.IsSupported(_kAvqSplit);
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

            _ycocgShader = LoadComputeShaderWithFallback(
                YCoCgComputeShaderPath,
                "Assets/KitWorks/TexZero/Shaders/Compute/TexZeroYCoCgResidualEncode.compute",
                "TexZeroYCoCgResidualEncode");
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
                _kYCoCgInitShape = _ycocgShader.FindKernel("YCoCgInitGlobalShape");
                _kYCoCgSplitShapes = _ycocgShader.FindKernel("YCoCgSelectAndSplitTopShapes");
                _kYCoCgInitGain = _ycocgShader.FindKernel("YCoCgInitGlobalGain");
                _kYCoCgSplitGains = _ycocgShader.FindKernel("YCoCgSelectAndSplitTopGains");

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
                                      && _ycocgShader.IsSupported(_kYCoCgBoundary)
                                      && _ycocgShader.IsSupported(_kYCoCgInitShape)
                                      && _ycocgShader.IsSupported(_kYCoCgSplitShapes)
                                      && _ycocgShader.IsSupported(_kYCoCgInitGain)
                                      && _ycocgShader.IsSupported(_kYCoCgSplitGains);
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

            _secondaryShader = LoadComputeShaderWithFallback(
                SecondaryComputeShaderPath,
                "Assets/KitWorks/TexZero/Shaders/Compute/TexZeroSecondaryEncode.compute",
                "TexZeroSecondaryEncode");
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
            }
            catch (Exception ex)
            {
                _unavailableReason = $"Failed to initialize Secondary ComputeShader: {ex.Message}";
                _secondaryReady = false;
                return;
            }

            _uvRepackShader = LoadComputeShaderWithFallback(
                UvRepackComputeShaderPath,
                "Assets/KitWorks/TexZero/Shaders/Compute/TexZeroUvRepack.compute",
                "TexZeroUvRepack");
            if (_uvRepackShader == null)
            {
                _unavailableReason = $"ComputeShader not found at '{UvRepackComputeShaderPath}'";
                _uvRepackReady = false;
                return;
            }

            try
            {
                _kUvClear = _uvRepackShader.FindKernel("UvClearCoverage");
                _kUvRasterTiles = _uvRepackShader.FindKernel("UvRasterizeTriTiles");
                _kUvFillDegen = _uvRepackShader.FindKernel("UvFillDegenerateIslands");
                _kUvSample = _uvRepackShader.FindKernel("UvSampleRepacked");
                _kUvDilate = _uvRepackShader.FindKernel("UvDilateStep");
                _kUvAccumMean = _uvRepackShader.FindKernel("UvAccumValidMean");
                _kUvFillEmpty = _uvRepackShader.FindKernel("UvFillEmpty");
                _kUvDownsample = _uvRepackShader.FindKernel("UvDownsampleRgba8");

                bool allUvSupported = _uvRepackShader.IsSupported(_kUvClear)
                                   && _uvRepackShader.IsSupported(_kUvRasterTiles)
                                   && _uvRepackShader.IsSupported(_kUvFillDegen)
                                   && _uvRepackShader.IsSupported(_kUvSample)
                                   && _uvRepackShader.IsSupported(_kUvDilate)
                                   && _uvRepackShader.IsSupported(_kUvAccumMean)
                                   && _uvRepackShader.IsSupported(_kUvFillEmpty)
                                   && _uvRepackShader.IsSupported(_kUvDownsample);
                if (!allUvSupported)
                {
                    _unavailableReason = "One or more UV Repack ComputeShader kernels are not supported on current GPU.";
                    _uvRepackReady = false;
                    return;
                }
                _uvRepackReady = true;
                _unavailableReason = string.Empty;
            }
            catch (Exception ex)
            {
                _unavailableReason = $"Failed to initialize UV Repack ComputeShader: {ex.Message}";
                _uvRepackReady = false;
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
            ref int dictSize,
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
            if (rawWeightedBlockRgb == null || outDictWords == null || outBlockToDict == null) return false;
            int maxDictSize = dictSize;
            if (totalBlocks <= 0 || maxDictSize <= 0) return false;

            ComputeBuffer rawRgbBuf = null;
            ComputeBuffer rawAlphaBuf = null;
            ComputeBuffer centroidsBuf = null;
            ComputeBuffer centroidMeansBuf = null;
            ComputeBuffer blockKeysBufA = null;
            ComputeBuffer blockKeysBufB = null;
            ComputeBuffer accumRgbBuf = null;
            ComputeBuffer accumAlphaBuf = null;
            ComputeBuffer clusterStatsBuf = null;
            ComputeBuffer activeDictBuf = null;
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

                bool gpuBuildCodebook = (centroids == null || centroids.Length < maxDictSize * 48);
                centroidsBuf = new ComputeBuffer(maxDictSize * 48, sizeof(float));
                activeDictBuf = new ComputeBuffer(1, sizeof(uint));
                if (!gpuBuildCodebook)
                {
                    centroidsBuf.SetData(centroids, 0, 0, maxDictSize * 48);
                    activeDictBuf.SetData(new uint[] { (uint)maxDictSize });
                }
                else
                {
                    activeDictBuf.SetData(new uint[] { 1u });
                }

                centroidMeansBuf = new ComputeBuffer(maxDictSize, sizeof(float) * 4);
                blockKeysBufA = new ComputeBuffer(totalBlocks, sizeof(uint));
                blockKeysBufB = new ComputeBuffer(totalBlocks, sizeof(uint));
                accumRgbBuf = new ComputeBuffer(maxDictSize * 48, sizeof(uint));
                accumAlphaBuf = new ComputeBuffer(maxDictSize * 16, sizeof(uint));
                clusterStatsBuf = new ComputeBuffer(maxDictSize * 3, sizeof(uint));
                dictWordsBuf = new ComputeBuffer(maxDictSize * 2, sizeof(uint));
                dictDecodedWBuf = new ComputeBuffer(maxDictSize * 48, sizeof(float));
                dictHasHoleBuf = new ComputeBuffer(maxDictSize, sizeof(uint));

                int groupsBlocks = DivCeil(totalBlocks, 64);
                int groupsDict = DivCeil(maxDictSize, 64);
                int groupsClear = DivCeil(maxDictSize * 48, 64);

                _avqShader.SetInt("_TotalBlocks", totalBlocks);
                _avqShader.SetInt("_DictSize", maxDictSize);
                _avqShader.SetInt("_SearchDictCap", maxDictSize);
                _avqShader.SetInt("_UseD4", useD4Symmetry ? 1 : 0);
                _avqShader.SetInt("_HasPunchthrough", hasPunchthrough ? 1 : 0);
                _avqShader.SetFloat("_BoundaryWeight", boundaryContinuityWeight);

                // Bind buffers to kernels
                _avqShader.SetBuffer(_kAvqMeans, "_Centroids", centroidsBuf);
                _avqShader.SetBuffer(_kAvqMeans, "_CentroidMeans", centroidMeansBuf);
                _avqShader.SetBuffer(_kAvqMeans, "_ActiveDictSize", activeDictBuf);

                _avqShader.SetBuffer(_kAvqClear, "_AccumRgb", accumRgbBuf);
                _avqShader.SetBuffer(_kAvqClear, "_AccumAlpha", accumAlphaBuf);
                _avqShader.SetBuffer(_kAvqClear, "_ClusterStats", clusterStatsBuf);

                _avqShader.SetBuffer(_kAvqAssign, "_RawWeightedBlocks", rawRgbBuf);
                _avqShader.SetBuffer(_kAvqAssign, "_RawBlockAlpha", rawAlphaBuf);
                _avqShader.SetBuffer(_kAvqAssign, "_Centroids", centroidsBuf);
                _avqShader.SetBuffer(_kAvqAssign, "_CentroidMeans", centroidMeansBuf);
                _avqShader.SetBuffer(_kAvqAssign, "_BlockKeys", blockKeysBufA);
                _avqShader.SetBuffer(_kAvqAssign, "_AccumRgb", accumRgbBuf);
                _avqShader.SetBuffer(_kAvqAssign, "_AccumAlpha", accumAlphaBuf);
                _avqShader.SetBuffer(_kAvqAssign, "_ClusterStats", clusterStatsBuf);
                _avqShader.SetBuffer(_kAvqAssign, "_ActiveDictSize", activeDictBuf);

                _avqShader.SetBuffer(_kAvqFinalize, "_AccumRgb", accumRgbBuf);
                _avqShader.SetBuffer(_kAvqFinalize, "_ClusterStats", clusterStatsBuf);
                _avqShader.SetBuffer(_kAvqFinalize, "_Centroids", centroidsBuf);
                _avqShader.SetBuffer(_kAvqFinalize, "_ActiveDictSize", activeDictBuf);

                _avqShader.SetBuffer(_kAvqEncodeBc1, "_Centroids", centroidsBuf);
                _avqShader.SetBuffer(_kAvqEncodeBc1, "_AccumAlpha", accumAlphaBuf);
                _avqShader.SetBuffer(_kAvqEncodeBc1, "_ClusterStats", clusterStatsBuf);
                _avqShader.SetBuffer(_kAvqEncodeBc1, "_DictWords", dictWordsBuf);
                _avqShader.SetBuffer(_kAvqEncodeBc1, "_DictDecodedW", dictDecodedWBuf);
                _avqShader.SetBuffer(_kAvqEncodeBc1, "_CentroidMeans", centroidMeansBuf);
                _avqShader.SetBuffer(_kAvqEncodeBc1, "_DictHasHole", dictHasHoleBuf);
                _avqShader.SetBuffer(_kAvqEncodeBc1, "_ActiveDictSize", activeDictBuf);

                if (gpuBuildCodebook)
                {
                    _avqShader.SetBuffer(_kAvqInitGlobal, "_RawWeightedBlocks", rawRgbBuf);
                    _avqShader.SetBuffer(_kAvqInitGlobal, "_AccumRgb", accumRgbBuf);
                    _avqShader.SetBuffer(_kAvqInitGlobal, "_ClusterStats", clusterStatsBuf);
                    _avqShader.SetBuffer(_kAvqInitGlobal, "_ActiveDictSize", activeDictBuf);

                    _avqShader.SetBuffer(_kAvqSplit, "_RawWeightedBlocks", rawRgbBuf);
                    _avqShader.SetBuffer(_kAvqSplit, "_BlockKeys", blockKeysBufA);
                    _avqShader.SetBuffer(_kAvqSplit, "_ClusterStats", clusterStatsBuf);
                    _avqShader.SetBuffer(_kAvqSplit, "_Centroids", centroidsBuf);
                    _avqShader.SetBuffer(_kAvqSplit, "_ActiveDictSize", activeDictBuf);

                    // Stage 0: Exact global mean centroid (K = 1) + initial SSE/farthest outlier
                    _avqShader.SetInt("_SearchDictCap", 1);
                    _avqShader.Dispatch(_kAvqClear, groupsClear, 1, 1);
                    _avqShader.Dispatch(_kAvqInitGlobal, groupsBlocks, 1, 1);
                    _avqShader.Dispatch(_kAvqFinalize, 1, 1, 1);

                    _avqShader.SetInt("_DoAccumulate", 1);
                    _avqShader.Dispatch(_kAvqMeans, 1, 1, 1);
                    _avqShader.Dispatch(_kAvqClear, groupsClear, 1, 1);
                    _avqShader.Dispatch(_kAvqAssign, groupsBlocks, 1, 1);
                    _avqShader.Dispatch(_kAvqFinalize, 1, 1, 1);

                    // Greedy Top-50%-SSE GPU LBG-Split from 1 -> maxDictSize (100% GPU-resident, 0 readback!)
                    int estK = 1;
                    while (estK < maxDictSize)
                    {
                        int splitBudget = (estK < 16)
                            ? Math.Min(estK, maxDictSize - estK)
                            : Math.Min(Math.Max(1, estK / 2), maxDictSize - estK);
                        _avqShader.SetInt("_SplitBudget", splitBudget);
                        _avqShader.Dispatch(_kAvqSplit, 1, 1, 1);

                        estK += splitBudget;
                        _avqShader.SetInt("_SearchDictCap", estK);
                        int stageGroupsDict = DivCeil(estK, 64);
                        _avqShader.Dispatch(_kAvqMeans, stageGroupsDict, 1, 1);
                        _avqShader.Dispatch(_kAvqClear, groupsClear, 1, 1);
                        _avqShader.Dispatch(_kAvqAssign, groupsBlocks, 1, 1);
                        _avqShader.Dispatch(_kAvqFinalize, stageGroupsDict, 1, 1);
                    }
                    _avqShader.SetInt("_SearchDictCap", maxDictSize);
                }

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
                if (boundaryContinuityWeight > 1e-5f && maxDictSize > 1 && boundaryMeta != null && boundaryMeta.Length == totalBlocks)
                {
                    boundaryMetaBuf = new ComputeBuffer(totalBlocks, Marshal.SizeOf<GpuBlockBoundaryMeta>());
                    boundaryMetaBuf.SetData(boundaryMeta);

                    _avqShader.SetBuffer(_kAvqBoundary, "_RawWeightedBlocks", rawRgbBuf);
                    _avqShader.SetBuffer(_kAvqBoundary, "_DictDecodedW", dictDecodedWBuf);
                    _avqShader.SetBuffer(_kAvqBoundary, "_CentroidMeans", centroidMeansBuf);
                    _avqShader.SetBuffer(_kAvqBoundary, "_DictHasHole", dictHasHoleBuf);
                    _avqShader.SetBuffer(_kAvqBoundary, "_BoundaryMeta", boundaryMetaBuf);
                    _avqShader.SetBuffer(_kAvqBoundary, "_ActiveDictSize", activeDictBuf);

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

                // Single readback of active dict size + dict words + final block keys
                var activeDictArr = new uint[1];
                activeDictBuf.GetData(activeDictArr);
                int actualDict = Math.Max(1, Math.Min(maxDictSize, (int)activeDictArr[0]));
                dictSize = actualDict;

                dictWordsBuf.GetData(outDictWords, 0, 0, actualDict * 2);
                var keys = new uint[totalBlocks];
                finalKeysBuf.GetData(keys, 0, 0, totalBlocks);

                for (int b = 0; b < totalBlocks; b++)
                {
                    uint k = keys[b];
                    int c = (int)(k >> 3);
                    if (c < 0 || c >= actualDict) c = 0;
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
                SafeRelease(ref clusterStatsBuf);
                SafeRelease(ref activeDictBuf);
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
            if (blockResidRgb == null || totalBlocks <= 0 || shapeDictSize <= 0 || maxGainDict <= 0)
                return false;

            ComputeBuffer residRgbBuf = null;
            ComputeBuffer rawShapeBuf = null;
            ComputeBuffer shapeWeightBuf = null;
            ComputeBuffer shapeCentroidsBuf = null;
            ComputeBuffer blockShapeKeyBuf = null;
            ComputeBuffer shapeAccumBuf = null;
            ComputeBuffer shapeStatsBuf = null;
            ComputeBuffer activeShapeDictBuf = null;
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
            ComputeBuffer gainStatsBuf = null;
            ComputeBuffer activeGainDictBuf = null;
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
                activeShapeDictBuf = new ComputeBuffer(1, sizeof(uint));

                bool gpuBuildShapes = (initShapeCentroids == null || initShapeCentroids.Length < shapeDictSize * 16);
                if (!gpuBuildShapes)
                {
                    shapeCentroidsBuf.SetData(initShapeCentroids, 0, 0, shapeDictSize * 16);
                    activeShapeDictBuf.SetData(new uint[] { (uint)shapeDictSize });
                }
                else
                {
                    activeShapeDictBuf.SetData(new uint[] { 1u });
                }

                blockShapeKeyBuf = new ComputeBuffer(totalBlocks, sizeof(uint));
                shapeAccumBuf = new ComputeBuffer(shapeDictSize * 16, sizeof(int));
                shapeStatsBuf = new ComputeBuffer(shapeDictSize * 4, sizeof(uint));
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
                _ycocgShader.SetInt("_SearchShapeCap", shapeDictSize);
                _ycocgShader.SetInt("_AdaptiveHighContrast", adaptiveHighContrastPrecision ? 1 : 0);
                _ycocgShader.SetFloat("_ResidualSoftShrink", residualSoftShrink);
                _ycocgShader.SetFloat("_BoundaryWeight", boundaryContinuityWeight);

                // 1. GPU Rank-1 SVD decomposition
                _ycocgShader.SetBuffer(_kYCoCgDecompose, "_BlockResidRgb", residRgbBuf);
                _ycocgShader.SetBuffer(_kYCoCgDecompose, "_BlockRawShape", rawShapeBuf);
                _ycocgShader.SetBuffer(_kYCoCgDecompose, "_BlockShapeWeight", shapeWeightBuf);
                _ycocgShader.Dispatch(_kYCoCgDecompose, groupsBlocks, 1, 1);

                // 2. Bind shape LBG + GPU LBG-Split buffers (<= 7 UAVs -> 100% D3D11.0 compliant!)
                _ycocgShader.SetBuffer(_kYCoCgClearShape, "_ShapeAccum", shapeAccumBuf);
                _ycocgShader.SetBuffer(_kYCoCgClearShape, "_ShapeStats", shapeStatsBuf);

                _ycocgShader.SetBuffer(_kYCoCgAssignShape, "_BlockRawShape", rawShapeBuf);
                _ycocgShader.SetBuffer(_kYCoCgAssignShape, "_BlockShapeWeight", shapeWeightBuf);
                _ycocgShader.SetBuffer(_kYCoCgAssignShape, "_ShapeCentroids", shapeCentroidsBuf);
                _ycocgShader.SetBuffer(_kYCoCgAssignShape, "_BlockShapeKey", blockShapeKeyBuf);
                _ycocgShader.SetBuffer(_kYCoCgAssignShape, "_ShapeAccum", shapeAccumBuf);
                _ycocgShader.SetBuffer(_kYCoCgAssignShape, "_ShapeStats", shapeStatsBuf);
                _ycocgShader.SetBuffer(_kYCoCgAssignShape, "_ActiveShapeDict", activeShapeDictBuf);

                _ycocgShader.SetBuffer(_kYCoCgFinalizeShape, "_ShapeAccum", shapeAccumBuf);
                _ycocgShader.SetBuffer(_kYCoCgFinalizeShape, "_ShapeStats", shapeStatsBuf);
                _ycocgShader.SetBuffer(_kYCoCgFinalizeShape, "_ShapeCentroids", shapeCentroidsBuf);
                _ycocgShader.SetBuffer(_kYCoCgFinalizeShape, "_ActiveShapeDict", activeShapeDictBuf);

                _ycocgShader.SetInt("_DoAccumulate", 1);
                if (gpuBuildShapes)
                {
                    _ycocgShader.SetBuffer(_kYCoCgInitShape, "_BlockRawShape", rawShapeBuf);
                    _ycocgShader.SetBuffer(_kYCoCgInitShape, "_BlockShapeWeight", shapeWeightBuf);
                    _ycocgShader.SetBuffer(_kYCoCgInitShape, "_ShapeAccum", shapeAccumBuf);
                    _ycocgShader.SetBuffer(_kYCoCgInitShape, "_ShapeStats", shapeStatsBuf);
                    _ycocgShader.SetBuffer(_kYCoCgInitShape, "_ActiveShapeDict", activeShapeDictBuf);

                    _ycocgShader.SetBuffer(_kYCoCgSplitShapes, "_BlockRawShape", rawShapeBuf);
                    _ycocgShader.SetBuffer(_kYCoCgSplitShapes, "_ShapeStats", shapeStatsBuf);
                    _ycocgShader.SetBuffer(_kYCoCgSplitShapes, "_ShapeCentroids", shapeCentroidsBuf);
                    _ycocgShader.SetBuffer(_kYCoCgSplitShapes, "_ActiveShapeDict", activeShapeDictBuf);

                    _ycocgShader.SetInt("_SearchShapeCap", 1);
                    _ycocgShader.Dispatch(_kYCoCgClearShape, groupsClearShape, 1, 1);
                    _ycocgShader.Dispatch(_kYCoCgInitShape, groupsBlocks, 1, 1);
                    _ycocgShader.Dispatch(_kYCoCgFinalizeShape, 1, 1, 1);

                    _ycocgShader.Dispatch(_kYCoCgClearShape, groupsClearShape, 1, 1);
                    _ycocgShader.Dispatch(_kYCoCgAssignShape, groupsBlocks, 1, 1);
                    _ycocgShader.Dispatch(_kYCoCgFinalizeShape, 1, 1, 1);

                    int estS = 1;
                    while (estS < shapeDictSize)
                    {
                        int splitBudget = (estS < 16)
                            ? Math.Min(estS, shapeDictSize - estS)
                            : Math.Min(Math.Max(1, estS / 2), shapeDictSize - estS);
                        _ycocgShader.SetInt("_SplitBudget", splitBudget);
                        _ycocgShader.Dispatch(_kYCoCgSplitShapes, 1, 1, 1);

                        estS += splitBudget;
                        _ycocgShader.SetInt("_SearchShapeCap", estS);
                        int stageGroupsS = DivCeil(estS, 64);
                        _ycocgShader.Dispatch(_kYCoCgClearShape, groupsClearShape, 1, 1);
                        _ycocgShader.Dispatch(_kYCoCgAssignShape, groupsBlocks, 1, 1);
                        _ycocgShader.Dispatch(_kYCoCgFinalizeShape, stageGroupsS, 1, 1);
                    }
                    _ycocgShader.SetInt("_SearchShapeCap", shapeDictSize);
                }

                // Full S x 8 x 2 exact D4 shape LBG refinement (4 GPU-resident iterations)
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
                _ycocgShader.SetBuffer(_kYCoCgQuantShape, "_ActiveShapeDict", activeShapeDictBuf);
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

                // 5. 100% GPU-Resident Greedy Top-SSE Gain LBG-Split + 4 LBG Refinement Iterations (0 mid-pipeline block readback!)
                gainCentroidsBuf = new ComputeBuffer(maxGainDict * 3, sizeof(float));
                gainAccumBuf = new ComputeBuffer(maxGainDict * 3, sizeof(int));
                gainStatsBuf = new ComputeBuffer(maxGainDict * 4, sizeof(uint));
                activeGainDictBuf = new ComputeBuffer(1, sizeof(uint));
                activeGainDictBuf.SetData(new uint[] { 1u });

                int groupsGains = DivCeil(maxGainDict, 64);
                int groupsClearGain = DivCeil(maxGainDict * 4, 64);
                _ycocgShader.SetInt("_GainDictSize", maxGainDict);

                _ycocgShader.SetBuffer(_kYCoCgClearGain, "_GainAccum", gainAccumBuf);
                _ycocgShader.SetBuffer(_kYCoCgClearGain, "_GainStats", gainStatsBuf);

                _ycocgShader.SetBuffer(_kYCoCgInitGain, "_BlockGains", blockGainsBuf);
                _ycocgShader.SetBuffer(_kYCoCgInitGain, "_BlockGainWeights", blockGainWeightsBuf);
                _ycocgShader.SetBuffer(_kYCoCgInitGain, "_GainAccum", gainAccumBuf);
                _ycocgShader.SetBuffer(_kYCoCgInitGain, "_GainStats", gainStatsBuf);
                _ycocgShader.SetBuffer(_kYCoCgInitGain, "_ActiveGainDict", activeGainDictBuf);

                _ycocgShader.SetBuffer(_kYCoCgAssignGain, "_BlockGains", blockGainsBuf);
                _ycocgShader.SetBuffer(_kYCoCgAssignGain, "_BlockGainWeights", blockGainWeightsBuf);
                _ycocgShader.SetBuffer(_kYCoCgAssignGain, "_GainCentroids", gainCentroidsBuf);
                _ycocgShader.SetBuffer(_kYCoCgAssignGain, "_GainAccum", gainAccumBuf);
                _ycocgShader.SetBuffer(_kYCoCgAssignGain, "_GainStats", gainStatsBuf);
                _ycocgShader.SetBuffer(_kYCoCgAssignGain, "_ActiveGainDict", activeGainDictBuf);

                _ycocgShader.SetBuffer(_kYCoCgFinalizeGain, "_GainAccum", gainAccumBuf);
                _ycocgShader.SetBuffer(_kYCoCgFinalizeGain, "_GainStats", gainStatsBuf);
                _ycocgShader.SetBuffer(_kYCoCgFinalizeGain, "_GainCentroids", gainCentroidsBuf);
                _ycocgShader.SetBuffer(_kYCoCgFinalizeGain, "_ActiveGainDict", activeGainDictBuf);

                _ycocgShader.SetBuffer(_kYCoCgSplitGains, "_BlockGains", blockGainsBuf);
                _ycocgShader.SetBuffer(_kYCoCgSplitGains, "_GainStats", gainStatsBuf);
                _ycocgShader.SetBuffer(_kYCoCgSplitGains, "_GainCentroids", gainCentroidsBuf);
                _ycocgShader.SetBuffer(_kYCoCgSplitGains, "_ActiveGainDict", activeGainDictBuf);

                _ycocgShader.SetInt("_SearchGainCap", 1);
                _ycocgShader.Dispatch(_kYCoCgClearGain, groupsClearGain, 1, 1);
                _ycocgShader.Dispatch(_kYCoCgInitGain, groupsBlocks, 1, 1);
                _ycocgShader.Dispatch(_kYCoCgFinalizeGain, 1, 1, 1);

                _ycocgShader.Dispatch(_kYCoCgClearGain, groupsClearGain, 1, 1);
                _ycocgShader.Dispatch(_kYCoCgAssignGain, groupsBlocks, 1, 1);
                _ycocgShader.Dispatch(_kYCoCgFinalizeGain, 1, 1, 1);

                int estG = 1;
                while (estG < maxGainDict)
                {
                    int splitBudget = (estG < 16)
                        ? Math.Min(estG, maxGainDict - estG)
                        : Math.Min(Math.Max(1, estG / 2), maxGainDict - estG);
                    _ycocgShader.SetInt("_SplitBudget", splitBudget);
                    _ycocgShader.Dispatch(_kYCoCgSplitGains, 1, 1, 1);

                    estG += splitBudget;
                    _ycocgShader.SetInt("_SearchGainCap", estG);
                    int stageGroupsG = DivCeil(estG, 64);
                    _ycocgShader.Dispatch(_kYCoCgClearGain, groupsClearGain, 1, 1);
                    _ycocgShader.Dispatch(_kYCoCgAssignGain, groupsBlocks, 1, 1);
                    _ycocgShader.Dispatch(_kYCoCgFinalizeGain, stageGroupsG, 1, 1);
                }
                _ycocgShader.SetInt("_SearchGainCap", maxGainDict);

                for (int it = 0; it < 4; it++)
                {
                    _ycocgShader.Dispatch(_kYCoCgClearGain, groupsClearGain, 1, 1);
                    _ycocgShader.Dispatch(_kYCoCgAssignGain, groupsBlocks, 1, 1);
                    _ycocgShader.Dispatch(_kYCoCgFinalizeGain, groupsGains, 1, 1);
                }

                // Read back only tiny scalars (12 bytes) + small GainDict (<= 3 KB) for exact RGB101010 quantization
                var activeShapeArr = new uint[1];
                var activeGainArr = new uint[1];
                var anyShrunkArr = new uint[1];
                activeShapeDictBuf.GetData(activeShapeArr);
                activeGainDictBuf.GetData(activeGainArr);
                anySoftShrunkBuf.GetData(anyShrunkArr);
                int actualShapeDict = Math.Max(1, Math.Min(shapeDictSize, (int)activeShapeArr[0]));
                int actualGainDict = Math.Max(1, Math.Min(maxGainDict, (int)activeGainArr[0]));
                bool anySoftShrunk = anyShrunkArr[0] != 0u;

                var refinedGains = new float[actualGainDict * 3];
                gainCentroidsBuf.GetData(refinedGains, 0, 0, actualGainDict * 3);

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
                _ycocgShader.SetInt("_SearchShapeCap", actualShapeDict);
                _ycocgShader.SetInt("_GainDictSize", actualGainDict);
                _ycocgShader.SetInt("_ZeroGainIdx", zeroGainIdx);
                _ycocgShader.SetBuffer(_kYCoCgJointAssign, "_BlockResidRgb", residRgbBuf);
                _ycocgShader.SetBuffer(_kYCoCgJointAssign, "_BlockSoftShrunk", blockSoftShrunkBuf);
                _ycocgShader.SetBuffer(_kYCoCgJointAssign, "_QShapes", qShapesBuf);
                _ycocgShader.SetBuffer(_kYCoCgJointAssign, "_QShapeNormSq", qShapeNormSqBuf);
                _ycocgShader.SetBuffer(_kYCoCgJointAssign, "_QGainsW2", qGainsW2Buf);
                _ycocgShader.SetBuffer(_kYCoCgJointAssign, "_OutBlockCodes", codesBufA);
                _ycocgShader.SetBuffer(_kYCoCgJointAssign, "_ActiveShapeDict", activeShapeDictBuf);
                _ycocgShader.Dispatch(_kYCoCgJointAssign, groupsBlocks, 1, 1);

                ComputeBuffer finalCodesBuf = codesBufA;

                // 7. Race-Free 2-Pass Checkerboard Algebraic Boundary Continuity Refinement
                if (boundaryContinuityWeight > 1e-5f && actualShapeDict > 1 && boundaryMeta != null && boundaryMeta.Length == totalBlocks)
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
                    _ycocgShader.SetBuffer(_kYCoCgBoundary, "_ActiveShapeDict", activeShapeDictBuf);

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
                var shapeWords = new uint[actualShapeDict * 2];
                shapeDictWordsBuf.GetData(shapeWords, 0, 0, actualShapeDict * 2);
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
                    if (s >= actualShapeDict) s = 0;
                    int g = (int)((code >> 14) & 0x3FFu);
                    if (g >= actualGainDict) g = 0;
                    sIdxArr[b] = s;
                    symArr[b] = (byte)((code >> 10) & 7u);
                    signArr[b] = (byte)((code >> 13) & 1u);
                    gIdxArr[b] = g;
                }

                outShapeDictWords = shapeWords;
                outActualShapeDict = actualShapeDict;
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
                SafeRelease(ref shapeStatsBuf);
                SafeRelease(ref activeShapeDictBuf);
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
                SafeRelease(ref gainStatsBuf);
                SafeRelease(ref activeGainDictBuf);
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

        public bool TryCreateUvRepackContext(
            GpuUvRepackIsland[] islands,
            GpuUvRepackTriangle[] triangles,
            GpuUvRepackTriTile[] triTiles,
            int targetResolution,
            out ITexZeroGpuUvRepackContext context)
        {
            context = null;
            if (!IsAvailable || !_uvRepackReady || _uvRepackShader == null) return false;
            if (islands == null || islands.Length == 0 || targetResolution <= 0) return false;

            int islandCount = islands.Length;
            int totalPix = targetResolution * targetResolution;

            ComputeBuffer islandsBuf = null;
            ComputeBuffer ownerInitBuf = null;
            ComputeBuffer colorA = null;
            ComputeBuffer ownerA = null;
            ComputeBuffer colorB = null;
            ComputeBuffer ownerB = null;
            ComputeBuffer meanAccumBuf = null;

            ComputeBuffer trisBuf = null;
            ComputeBuffer tilesBuf = null;
            ComputeBuffer islandHasValidBuf = null;

            try
            {
                islandsBuf = new ComputeBuffer(islandCount, Marshal.SizeOf<GpuUvRepackIsland>());
                islandsBuf.SetData(islands);

                ownerInitBuf = new ComputeBuffer(totalPix, sizeof(uint));
                colorA = new ComputeBuffer(totalPix, sizeof(uint));
                ownerA = new ComputeBuffer(totalPix, sizeof(uint));
                colorB = new ComputeBuffer(totalPix, sizeof(uint));
                ownerB = new ComputeBuffer(totalPix, sizeof(uint));
                meanAccumBuf = new ComputeBuffer(4, sizeof(uint));
                islandHasValidBuf = new ComputeBuffer(islandCount, sizeof(uint));

                _uvRepackShader.SetInt("_Res", targetResolution);
                _uvRepackShader.SetInt("_IslandCount", islandCount);

                // 1. Clear coverage map to 0xFFFFFFFF sentinel & reset island valid flags (2D 8x8 dispatch <= 256 groups/axis!)
                int groups2D = DivCeil(targetResolution, 8);
                _uvRepackShader.SetBuffer(_kUvClear, "_OwnerInit", ownerInitBuf);
                _uvRepackShader.SetBuffer(_kUvClear, "_IslandHasValid", islandHasValidBuf);
                _uvRepackShader.Dispatch(_kUvClear, groups2D, groups2D, 1);

                // 2. Rasterize all <= 32x32 triangle tiles with deterministic InterlockedMin ownership
                if (triangles != null && triangles.Length > 0 && triTiles != null && triTiles.Length > 0)
                {
                    trisBuf = new ComputeBuffer(triangles.Length, Marshal.SizeOf<GpuUvRepackTriangle>());
                    trisBuf.SetData(triangles);
                    tilesBuf = new ComputeBuffer(triTiles.Length, Marshal.SizeOf<GpuUvRepackTriTile>());
                    tilesBuf.SetData(triTiles);

                    _uvRepackShader.SetInt("_TileCount", triTiles.Length);
                    _uvRepackShader.SetBuffer(_kUvRasterTiles, "_Triangles", trisBuf);
                    _uvRepackShader.SetBuffer(_kUvRasterTiles, "_TriTiles", tilesBuf);
                    _uvRepackShader.SetBuffer(_kUvRasterTiles, "_OwnerInit", ownerInitBuf);
                    _uvRepackShader.SetBuffer(_kUvRasterTiles, "_IslandHasValid", islandHasValidBuf);
                    _uvRepackShader.Dispatch(_kUvRasterTiles, DivCeil(triTiles.Length, 256), 1, 1);
                }

                // 3. Fallback rect fill for degenerate/sub-pixel islands with 0 rasterized centers
                _uvRepackShader.SetBuffer(_kUvFillDegen, "_Islands", islandsBuf);
                _uvRepackShader.SetBuffer(_kUvFillDegen, "_OwnerInit", ownerInitBuf);
                _uvRepackShader.SetBuffer(_kUvFillDegen, "_IslandHasValid", islandHasValidBuf);
                _uvRepackShader.Dispatch(_kUvFillDegen, DivCeil(islandCount, 64), 1, 1);

                context = new UnityGpuUvRepackContext(
                    _uvRepackShader,
                    _kUvSample,
                    _kUvDilate,
                    _kUvAccumMean,
                    _kUvFillEmpty,
                    _kUvDownsample,
                    targetResolution,
                    islandCount,
                    islandsBuf,
                    ownerInitBuf,
                    colorA,
                    ownerA,
                    colorB,
                    ownerB,
                    meanAccumBuf);
                // Ownership transferred to context
                islandsBuf = null;
                ownerInitBuf = null;
                colorA = null;
                ownerA = null;
                colorB = null;
                ownerB = null;
                meanAccumBuf = null;
                return true;
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[TexZero GPU] UV Repack context creation failed ({ex.Message}); falling back to CPU Single-Threaded.");
                SafeRelease(ref islandsBuf);
                SafeRelease(ref ownerInitBuf);
                SafeRelease(ref colorA);
                SafeRelease(ref ownerA);
                SafeRelease(ref colorB);
                SafeRelease(ref ownerB);
                SafeRelease(ref meanAccumBuf);
                return false;
            }
            finally
            {
                SafeRelease(ref trisBuf);
                SafeRelease(ref tilesBuf);
                SafeRelease(ref islandHasValidBuf);
            }
        }

        private sealed class UnityGpuUvRepackContext : ITexZeroGpuUvRepackContext
        {
            private static readonly uint[] Zero4 = { 0u, 0u, 0u, 0u };

            private readonly ComputeShader _shader;
            private readonly int _kSample;
            private readonly int _kDilate;
            private readonly int _kAccumMean;
            private readonly int _kFillEmpty;
            private readonly int _kDownsample;
            private readonly int _res;
            private readonly int _islandCount;

            private ComputeBuffer _islandsBuf;
            private ComputeBuffer _ownerInitBuf;
            private ComputeBuffer _colorA;
            private ComputeBuffer _ownerA;
            private ComputeBuffer _colorB;
            private ComputeBuffer _ownerB;
            private ComputeBuffer _meanAccumBuf;
            private bool _disposed;

            public int TargetResolution => _res;
            public int ResampleCallCount { get; private set; }

            public UnityGpuUvRepackContext(
                ComputeShader shader,
                int kSample,
                int kDilate,
                int kAccumMean,
                int kFillEmpty,
                int kDownsample,
                int res,
                int islandCount,
                ComputeBuffer islandsBuf,
                ComputeBuffer ownerInitBuf,
                ComputeBuffer colorA,
                ComputeBuffer ownerA,
                ComputeBuffer colorB,
                ComputeBuffer ownerB,
                ComputeBuffer meanAccumBuf)
            {
                _shader = shader;
                _kSample = kSample;
                _kDilate = kDilate;
                _kAccumMean = kAccumMean;
                _kFillEmpty = kFillEmpty;
                _kDownsample = kDownsample;
                _res = res;
                _islandCount = islandCount;
                _islandsBuf = islandsBuf;
                _ownerInitBuf = ownerInitBuf;
                _colorA = colorA;
                _ownerA = ownerA;
                _colorB = colorB;
                _ownerB = ownerB;
                _meanAccumBuf = meanAccumBuf;
            }

            public bool TryResampleAndDilateSlot(
                uint[] srcRgba8,
                int srcWidth,
                int srcHeight,
                int dilatePasses,
                int outputResolution,
                uint[] outRgba8)
            {
                if (_disposed || _shader == null || _ownerInitBuf == null) return false;
                if (srcRgba8 == null || outRgba8 == null || srcWidth <= 0 || srcHeight <= 0) return false;
                int effOutRes = (outputResolution > 0 && outputResolution < _res) ? outputResolution : _res;
                if (outRgba8.Length < effOutRes * effOutRes) return false;

                ComputeBuffer srcPixelsBuf = null;
                ComputeBuffer downsampledBuf = null;
                try
                {
                    int srcCount = srcWidth * srcHeight;
                    srcPixelsBuf = new ComputeBuffer(srcCount, sizeof(uint));
                    srcPixelsBuf.SetData(srcRgba8, 0, 0, srcCount);

                    int groups2D = DivCeil(_res, 8);
                    _shader.SetInt("_Res", _res);
                    _shader.SetInt("_SrcW", srcWidth);
                    _shader.SetInt("_SrcH", srcHeight);
                    _shader.SetInt("_IslandCount", _islandCount);

                    // 1. Sample full-res source texture for every triangle-covered pixel into (A)
                    _shader.SetBuffer(_kSample, "_SrcPixels", srcPixelsBuf);
                    _shader.SetBuffer(_kSample, "_Islands", _islandsBuf);
                    _shader.SetBuffer(_kSample, "_OwnerInitRead", _ownerInitBuf);
                    _shader.SetBuffer(_kSample, "_OutColor", _colorA);
                    _shader.SetBuffer(_kSample, "_OutOwner", _ownerA);
                    _shader.Dispatch(_kSample, groups2D, groups2D, 1);

                    // 2. Deterministic ping-pong 8-neighbor gutter dilation
                    ComputeBuffer curColor = _colorA;
                    ComputeBuffer curOwner = _ownerA;
                    ComputeBuffer nxtColor = _colorB;
                    ComputeBuffer nxtOwner = _ownerB;

                    int passes = Math.Max(0, dilatePasses);
                    for (int p = 0; p < passes; p++)
                    {
                        _shader.SetBuffer(_kDilate, "_InColor", curColor);
                        _shader.SetBuffer(_kDilate, "_InOwner", curOwner);
                        _shader.SetBuffer(_kDilate, "_OutColor", nxtColor);
                        _shader.SetBuffer(_kDilate, "_OutOwner", nxtOwner);
                        _shader.Dispatch(_kDilate, groups2D, groups2D, 1);

                        ComputeBuffer tc = curColor; curColor = nxtColor; nxtColor = tc;
                        ComputeBuffer to = curOwner; curOwner = nxtOwner; nxtOwner = to;
                    }

                    // 3. Deterministic integer neutral-mean accumulation + empty gutter fill
                    _meanAccumBuf.SetData(Zero4);
                    _shader.SetBuffer(_kAccumMean, "_InColor", curColor);
                    _shader.SetBuffer(_kAccumMean, "_InOwner", curOwner);
                    _shader.SetBuffer(_kAccumMean, "_MeanAccum", _meanAccumBuf);
                    _shader.Dispatch(_kAccumMean, groups2D, groups2D, 1);

                    _shader.SetBuffer(_kFillEmpty, "_InOwner", curOwner);
                    _shader.SetBuffer(_kFillEmpty, "_MeanAccumRead", _meanAccumBuf);
                    _shader.SetBuffer(_kFillEmpty, "_OutColor", curColor);
                    _shader.Dispatch(_kFillEmpty, groups2D, groups2D, 1);

                    // 4. Optional GPU downsample (e.g. 2048 -> 256 for secondary slots) + packed uint RGBA8 readback (4 B/px)
                    if (effOutRes < _res)
                    {
                        downsampledBuf = new ComputeBuffer(effOutRes * effOutRes, sizeof(uint));
                        int outGroups = DivCeil(effOutRes, 8);
                        _shader.SetInt("_OutRes", effOutRes);
                        _shader.SetBuffer(_kDownsample, "_InColor", curColor);
                        _shader.SetBuffer(_kDownsample, "_OutDownsampled", downsampledBuf);
                        _shader.Dispatch(_kDownsample, outGroups, outGroups, 1);
                        downsampledBuf.GetData(outRgba8, 0, 0, effOutRes * effOutRes);
                    }
                    else
                    {
                        curColor.GetData(outRgba8, 0, 0, _res * _res);
                    }

                    ResampleCallCount++;
                    return true;
                }
                catch (Exception ex)
                {
                    Debug.LogWarning($"[TexZero GPU] UV Repack slot dispatch failed ({ex.Message}); falling back to CPU Single-Threaded.");
                    return false;
                }
                finally
                {
                    SafeRelease(ref srcPixelsBuf);
                    SafeRelease(ref downsampledBuf);
                }
            }

            public void Dispose()
            {
                if (_disposed) return;
                _disposed = true;
                SafeRelease(ref _islandsBuf);
                SafeRelease(ref _ownerInitBuf);
                SafeRelease(ref _colorA);
                SafeRelease(ref _ownerA);
                SafeRelease(ref _colorB);
                SafeRelease(ref _ownerB);
                SafeRelease(ref _meanAccumBuf);
            }
        }
    }
}
