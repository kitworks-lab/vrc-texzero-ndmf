using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using KitWorks.TexZero.Core;
using KitWorks.TexZero.Editor;
using nadena.dev.ndmf;
using UnityEditor;
using UnityEngine;
using UnityEngine.Profiling;
using Debug = UnityEngine.Debug;

namespace KitWorks.TexZero.Tests
{
    /// <summary>
    /// Phase 21 Close-Up GPU Breakthrough (RGFloat 8B 1-Load + 23-Temp Lockstep Core + Fused QuadPost)
    /// Empirical Benchmark Suite (RTX 3090 Ti).
    /// Covers:
    ///   1. RunTexFormatSiliconBenchFromCommandLine: RGBA32 vs RFloat vs RGFloat vs RGBAFloat silicon gather microbenchmark.
    ///   2. RunProceduralPhase21SheetFromCommandLine: Commit-safe 2048px 4x close-up &amp; 1/16x far-LOD visual sheet.
    ///   3. RunManukaPhase21FullFromCommandLine: Same-session Single MANUKA (all 5 budgets + baselines, all 5 GPU cams,
    ///      5-cam PSNR/SSIM + Eye Sharpness + Cheek Smoothness, Shader AB LZ4) + 16-Avatar Crowd (1024p &amp; 1080p).
    ///   4. RunClipGuardCompatPhase21FromCommandLine: Chocolat_kaihen (Real MA 1.18.7 + AAO 1.9.22 + RGFloat AB roundtrip),
    ///      MANUKA + CitrusWhite (Glitter -> Full), and Chocolat + Apatite (Dissolve -> Full).
    /// </summary>
    public static class TexZeroPhase21BenchmarkRunner
    {
        private const string DefaultManukaPrefab = "Assets/ThirdParty_LocalOnly/MANUKA/Prefab/MANUKA_lilToon.prefab";
        private const string DefaultChocolatKaihenPrefab = "Assets/Amatousagi/Chocolat/Kaihen_prefab/Chocolat_kaihen.prefab";

        // =========================================================================================
        // 1. Silicon Microbenchmark: RGBA32 vs RFloat vs RGFloat vs RGBAFloat on RTX 3090 Ti
        // =========================================================================================
        public static void RunTexFormatSiliconBenchFromCommandLine()
        {
            string outPath = Environment.GetEnvironmentVariable("TEXZERO_P21_SILICON_LOG");
            if (string.IsNullOrEmpty(outPath)) outPath = Path.GetFullPath("Benchmarks/p21_silicon_format_bench.txt");

            var sb = new StringBuilder();
            sb.AppendLine($"=== Phase 21 RTX 3090 Ti Silicon Format Microbenchmark ({Application.unityVersion} | {SystemInfo.graphicsDeviceName}) ===");

            const int totalWords = 131072; // 512 KB
            var words = new uint[totalWords];
            for (int i = 0; i < totalWords; i++)
                words[i] = (uint)(i * 2654435761u) ^ 0xA55A5AA5u;
            var rawBytes = new byte[totalWords * 4];
            Buffer.BlockCopy(words, 0, rawBytes, 0, rawBytes.Length);

            string tempRoot = "Assets/_TexZeroSiliconBenchTemp";
            var created = new List<UnityEngine.Object>();
            try
            {
                if (Directory.Exists(tempRoot)) AssetDatabase.DeleteAsset(tempRoot);
                Directory.CreateDirectory(tempRoot);

                var texRgba32 = new Texture2D(256, 512, TextureFormat.RGBA32, false, true) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, anisoLevel = 0 };
                texRgba32.LoadRawTextureData(rawBytes); texRgba32.Apply(false, false); created.Add(texRgba32);

                var texRFloat = new Texture2D(256, 512, TextureFormat.RFloat, false, true) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, anisoLevel = 0 };
                texRFloat.LoadRawTextureData(rawBytes); texRFloat.Apply(false, false); created.Add(texRFloat);

                var texRGFloat = new Texture2D(128, 512, TextureFormat.RGFloat, false, true) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, anisoLevel = 0 };
                texRGFloat.LoadRawTextureData(rawBytes); texRGFloat.Apply(false, false); created.Add(texRGFloat);

                var texRGBAFloat = new Texture2D(64, 512, TextureFormat.RGBAFloat, false, true) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, anisoLevel = 0 };
                texRGBAFloat.LoadRawTextureData(rawBytes); texRGBAFloat.Apply(false, false); created.Add(texRGBAFloat);

                string shaderPath = tempRoot + "/SiliconFormatBench.shader";
                File.WriteAllText(shaderPath, @"Shader ""Hidden/TexZeroSiliconFormatBench""
{
    Properties { _DataTex (""Data"", 2D) = ""black"" {} }
    SubShader
    {
        Pass
        {
            Cull Off ZWrite Off ZTest Always
            HLSLPROGRAM
            #pragma target 5.0
            #pragma vertex vert
            #pragma fragment frag
            #include ""UnityCG.cginc""
            Texture2D<float4> _DataTex;
            uint ReadU(uint idx) { float4 c = _DataTex.Load(int3((int)(idx & 255u), (int)(idx >> 8u), 0)); uint4 b = (uint4)(c * 255.0 + 0.5); return b.r | (b.g << 8u) | (b.b << 16u) | (b.a << 24u); }
            struct v2f { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; };
            v2f vert(appdata_base v) { v2f o; o.pos = UnityObjectToClipPos(v.vertex); o.uv = v.texcoord.xy; return o; }
            float4 frag(v2f i) : SV_Target
            {
                uint px = (uint)(i.uv.x * 1024.0); uint py = (uint)(i.uv.y * 1024.0);
                uint acc = 0u;
                [unroll] for (uint k = 0u; k < 4u; k++)
                {
                    uint tIdx = ((py >> 5u) * 32u + (px >> 5u) + k * 7u) & 1023u;
                    uint hdr = ReadU(32u + tIdx);
                    uint bIdx = (hdr ^ ((py >> 2u) * 256u + (px >> 2u) + k * 13u)) & 32767u;
                    uint code = ReadU(1056u + (bIdx & 16383u));
                    uint dOff = 32768u + (((code ^ k) & 16383u) << 1u);
                    acc ^= ReadU(dOff) ^ ReadU(dOff + 1u);
                }
                return float4((acc & 255u) / 255.0, ((acc >> 8u) & 255u) / 255.0, ((acc >> 16u) & 255u) / 255.0, 1.0);
            }
            ENDHLSL
        }
        Pass
        {
            Cull Off ZWrite Off ZTest Always
            HLSLPROGRAM
            #pragma target 5.0
            #pragma vertex vert
            #pragma fragment frag
            #include ""UnityCG.cginc""
            Texture2D<float> _DataTex;
            uint ReadU(uint idx) { return asuint(_DataTex.Load(int3((int)(idx & 255u), (int)(idx >> 8u), 0))); }
            struct v2f { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; };
            v2f vert(appdata_base v) { v2f o; o.pos = UnityObjectToClipPos(v.vertex); o.uv = v.texcoord.xy; return o; }
            float4 frag(v2f i) : SV_Target
            {
                uint px = (uint)(i.uv.x * 1024.0); uint py = (uint)(i.uv.y * 1024.0);
                uint acc = 0u;
                [unroll] for (uint k = 0u; k < 4u; k++)
                {
                    uint tIdx = ((py >> 5u) * 32u + (px >> 5u) + k * 7u) & 1023u;
                    uint hdr = ReadU(32u + tIdx);
                    uint bIdx = (hdr ^ ((py >> 2u) * 256u + (px >> 2u) + k * 13u)) & 32767u;
                    uint code = ReadU(1056u + (bIdx & 16383u));
                    uint dOff = 32768u + (((code ^ k) & 16383u) << 1u);
                    acc ^= ReadU(dOff) ^ ReadU(dOff + 1u);
                }
                return float4((acc & 255u) / 255.0, ((acc >> 8u) & 255u) / 255.0, ((acc >> 16u) & 255u) / 255.0, 1.0);
            }
            ENDHLSL
        }
        Pass
        {
            Cull Off ZWrite Off ZTest Always
            HLSLPROGRAM
            #pragma target 5.0
            #pragma vertex vert
            #pragma fragment frag
            #include ""UnityCG.cginc""
            Texture2D<float2> _DataTex;
            uint2 ReadU2(uint idx) { return asuint(_DataTex.Load(int3((int)((idx >> 1u) & 127u), (int)(idx >> 8u), 0))); }
            uint ReadU(uint idx) { uint2 v = ReadU2(idx); return ((idx & 1u) != 0u) ? v.y : v.x; }
            struct v2f { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; };
            v2f vert(appdata_base v) { v2f o; o.pos = UnityObjectToClipPos(v.vertex); o.uv = v.texcoord.xy; return o; }
            float4 frag(v2f i) : SV_Target
            {
                uint px = (uint)(i.uv.x * 1024.0); uint py = (uint)(i.uv.y * 1024.0);
                uint acc = 0u;
                [unroll] for (uint k = 0u; k < 4u; k++)
                {
                    uint tIdx = ((py >> 5u) * 32u + (px >> 5u) + k * 7u) & 1023u;
                    uint hdr = ReadU(32u + tIdx);
                    uint bIdx = (hdr ^ ((py >> 2u) * 256u + (px >> 2u) + k * 13u)) & 32767u;
                    uint code = ReadU(1056u + (bIdx & 16383u));
                    uint dOff = 32768u + (((code ^ k) & 16383u) << 1u);
                    uint2 blk = ReadU2(dOff);
                    acc ^= blk.x ^ blk.y;
                }
                return float4((acc & 255u) / 255.0, ((acc >> 8u) & 255u) / 255.0, ((acc >> 16u) & 255u) / 255.0, 1.0);
            }
            ENDHLSL
        }
        Pass
        {
            Cull Off ZWrite Off ZTest Always
            HLSLPROGRAM
            #pragma target 5.0
            #pragma vertex vert
            #pragma fragment frag
            #include ""UnityCG.cginc""
            Texture2D<float4> _DataTex;
            uint4 ReadU4(uint idx) { return asuint(_DataTex.Load(int3((int)((idx >> 2u) & 63u), (int)(idx >> 8u), 0))); }
            uint ReadU(uint idx) { uint4 v = ReadU4(idx); uint l = idx & 3u; return (l < 2u) ? ((l == 0u) ? v.x : v.y) : ((l == 2u) ? v.z : v.w); }
            struct v2f { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; };
            v2f vert(appdata_base v) { v2f o; o.pos = UnityObjectToClipPos(v.vertex); o.uv = v.texcoord.xy; return o; }
            float4 frag(v2f i) : SV_Target
            {
                uint px = (uint)(i.uv.x * 1024.0); uint py = (uint)(i.uv.y * 1024.0);
                uint acc = 0u;
                [unroll] for (uint k = 0u; k < 4u; k++)
                {
                    uint tIdx = ((py >> 5u) * 32u + (px >> 5u) + k * 7u) & 1023u;
                    uint hdr = ReadU(32u + tIdx);
                    uint bIdx = (hdr ^ ((py >> 2u) * 256u + (px >> 2u) + k * 13u)) & 32767u;
                    uint code = ReadU(1056u + (bIdx & 16383u));
                    uint dOff = 32768u + (((code ^ k) & 16383u) << 1u);
                    uint4 v = ReadU4(dOff);
                    uint2 blk = ((dOff & 2u) != 0u) ? v.zw : v.xy;
                    acc ^= blk.x ^ blk.y;
                }
                return float4((acc & 255u) / 255.0, ((acc >> 8u) & 255u) / 255.0, ((acc >> 16u) & 255u) / 255.0, 1.0);
            }
            ENDHLSL
        }
    }
}");
                AssetDatabase.ImportAsset(shaderPath, ImportAssetOptions.ForceSynchronousImport);
                Shader sh = AssetDatabase.LoadAssetAtPath<Shader>(shaderPath);
                var mat = new Material(sh); created.Add(mat);

                RenderTexture rt = RenderTexture.GetTemporary(1024, 1024, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
                var sync = new Texture2D(1, 1, TextureFormat.RGBA32, false, false); created.Add(sync);
                RenderTexture prev = RenderTexture.active;
                var cases = new (string name, Texture2D tex, int pass)[]
                {
                    ("RGBA32 (256x512, 4B/tex, unpack)",    texRgba32,    0),
                    ("RFloat (256x512, 4B/tex, asuint)",    texRFloat,    1),
                    ("RGFloat (128x512, 8B/tex, asuint)",   texRGFloat,   2),
                    ("RGBAFloat (64x512, 16B/tex, asuint)", texRGBAFloat, 3)
                };

                try
                {
                    mat.SetTexture("_DataTex", texRgba32);
                    for (int i = 0; i < 400; i++) Graphics.Blit(null, rt, mat, 0);
                    RenderTexture.active = rt;
                    sync.ReadPixels(new Rect(0, 0, 1, 1), 0, 0, false);

                    byte[] refHash = null;
                    double baseMs = 0;
                    foreach (var c in cases)
                    {
                        mat.SetTexture("_DataTex", c.tex);
                        for (int i = 0; i < 100; i++) Graphics.Blit(null, rt, mat, c.pass);
                        RenderTexture.active = rt;
                        sync.ReadPixels(new Rect(0, 0, 1, 1), 0, 0, false);

                        var setMs = new double[3];
                        for (int s = 0; s < 3; s++)
                        {
                            var sw = Stopwatch.StartNew();
                            for (int i = 0; i < 600; i++) Graphics.Blit(null, rt, mat, c.pass);
                            RenderTexture.active = rt;
                            sync.ReadPixels(new Rect(0, 0, 1, 1), 0, 0, false);
                            sw.Stop();
                            setMs[s] = sw.Elapsed.TotalMilliseconds / 600.0;
                        }
                        Array.Sort(setMs);
                        if (baseMs == 0) baseMs = setMs[1];

                        var checkTex = new Texture2D(1024, 1024, TextureFormat.RGBA32, false, true); created.Add(checkTex);
                        RenderTexture.active = rt;
                        checkTex.ReadPixels(new Rect(0, 0, 1024, 1024), 0, 0, false);
                        byte[] raw = checkTex.GetRawTextureData();
                        int diffs = 0;
                        if (refHash == null) refHash = raw;
                        else for (int k = 0; k < raw.Length; k++) if (raw[k] != refHash[k]) diffs++;
                        sb.AppendLine($"  [{c.name,-38}] {setMs[1]:F4} ms/frame ({baseMs / setMs[1]:F2}x vs RGBA32) | diffVsRgba32={diffs}");
                    }
                }
                finally
                {
                    RenderTexture.active = prev;
                    RenderTexture.ReleaseTemporary(rt);
                }
            }
            finally
            {
                foreach (var o in created) if (o != null) UnityEngine.Object.DestroyImmediate(o);
                if (Directory.Exists(tempRoot)) AssetDatabase.DeleteAsset(tempRoot);
            }

            WriteTextFile(outPath, sb.ToString());
            Debug.Log(sb.ToString());
        }

        // =========================================================================================
        // 2. Commit-Safe Self-Generated 2048px 4x Close-Up & Far-LOD Comparison Sheet
        // =========================================================================================
        public static void RunProceduralPhase21SheetFromCommandLine()
        {
            string pngOut = Environment.GetEnvironmentVariable("TEXZERO_P21_PROC_PNG");
            if (string.IsNullOrEmpty(pngOut)) pngOut = Path.GetFullPath("docs/benchmarks/comparison_sheet_phase21_closeup_gpu.png");
            string logOut = Environment.GetEnvironmentVariable("TEXZERO_P21_PROC_LOG");
            if (string.IsNullOrEmpty(logOut)) logOut = Path.GetFullPath("Benchmarks/p21_proc_closeup.txt");

            Shader lilOpaque = Shader.Find("lilToon");
            if (lilOpaque == null) throw new InvalidOperationException("lilToon shader not found.");

            var created = new List<UnityEngine.Object>();
            var sb = new StringBuilder();
            sb.AppendLine($"=== Phase 21 Procedural 2048px 4x Close-Up vs Far-LOD Sheet ({Application.unityVersion} | {SystemInfo.graphicsDeviceName}) ===");

            try
            {
                Mesh quad = CreateSimpleQuadMesh();
                created.Add(quad);

                var patterns = new (string label, RgbaImage img)[]
                {
                    ("PLAID 2048", ProceduralTextureFactory.CreatePlaidPattern(2048)),
                    ("ANIME 2048", ProceduralTextureFactory.CreateAnimeCostumePattern(2048))
                };

                string[] rowLabels = { "PLAID CLOSE 4X", "PLAID FAR 1/16X", "ANIME CLOSE 4X", "ANIME FAR 1/16X" };
                string[] colLabels = { "HW MIP REF", "FULL LEGACY YCOCG", "P21 CORE YCOCG", "FULL LEGACY AVQ", "P21 CORE AVQ" };
                var cells = new RgbaImage[4, 5];
                var subs = new string[4, 5];

                for (int p = 0; p < patterns.Length; p++)
                {
                    RgbaImage srcImg = patterns[p].img;
                    Texture2D srcTex = CreateMipTexture(srcImg, $"P21ProcSrc_{p}", mipChain: false);
                    Texture2D refMipTex = CreateMipTexture(srcImg, $"P21ProcRefMip_{p}", mipChain: true);
                    created.Add(srcTex);
                    created.Add(refMipTex);

                    Material refMat = new Material(lilOpaque) { name = $"P21ProcRefMat_{p}" };
                    refMat.SetTexture("_MainTex", refMipTex);
                    refMat.SetFloat("_AsUnlit", 1f);
                    created.Add(refMat);

                    RgbaImage refClose = TexZeroBenchmarkRunner.RenderMeshWithMaterialZoom(quad, refMat, 256, Vector2.zero, 0.125f);
                    RgbaImage refFar = TexZeroBenchmarkRunner.RenderMeshWithMaterial(quad, refMat, 128);

                    int rClose = p * 2;
                    int rFar = p * 2 + 1;
                    cells[rClose, 0] = refClose;
                    cells[rFar, 0] = UpscaleNearest(refFar, 256);
                    subs[rClose, 0] = "2048PX REF 4X";
                    subs[rFar, 0] = "HW TRILINEAR MIP";

                    var specs = new (int col, string tag, TexZeroMode mode, bool lodOn)[]
                    {
                        (1, "YCoCg LEGACY", TexZeroMode.YCoCgResidualDataTex, false),
                        (2, "YCoCg P21   ", TexZeroMode.YCoCgResidualDataTex, true),
                        (3, "AVQ   LEGACY", TexZeroMode.AdaptiveVqBc1DataTex, false),
                        (4, "AVQ   P21   ", TexZeroMode.AdaptiveVqBc1DataTex, true)
                    };

                    foreach (var sp in specs)
                    {
                        var av = new GameObject($"P21ProcAv_{p}_{sp.col}");
                        try
                        {
                            var mf = av.AddComponent<MeshFilter>();
                            mf.sharedMesh = quad;
                            var mr = av.AddComponent<MeshRenderer>();
                            var mat = new Material(lilOpaque) { name = $"P21ProcMat_{p}_{sp.col}" };
                            mat.SetTexture("_MainTex", srcTex);
                            mat.SetFloat("_AsUnlit", 1f);
                            created.Add(mat);
                            mr.sharedMaterial = mat;

                            var opt = av.AddComponent<TexZeroAvatarOptimizer>();
                            opt.ApplyProfileDefaultsToCustomFields(TexZeroOptimizationProfile.ExtremeZeroTex);
                            opt.DefaultMainTexMode = sp.mode;
                            opt.DataTexBudget = TexZeroDataTexBudget.Budget512KB;
                            opt.DataTexMaxSourceResolution = TexZeroMaxSourceResolution.Max2048;
                            opt.EncodingBackend = TexZeroEncodingBackend.GpuCompute;
                            opt.DefaultBlockFilter = TexZeroBlockFilter.EdgeAdaptiveAA;
                            opt.EnableImportanceUvRepack = false;
                            opt.EnableAntiMosaic = true;
                            opt.AntiMosaicStrength = 0.85f;
                            opt.GpuPerfTier = TexZeroGpuPerfTier.UltraFastQuad;
                            opt.SuperResMode = TexZeroSuperResMode.RcasOnly;
                            opt.SuperResStrength = 0.45f;
                            opt.EnableCrispColorBoundary = true;
                            opt.CrispBoundaryVersion = TexZeroCrispBoundaryVersion.V2_DualDiagLineart;
                            opt.CrispEdgeStrength = 0.85f;
                            opt.CrispEdgeThreshold = 0.12f;
                            opt.RuntimeLodOptimization = sp.lodOn;

                            TexZeroEncodingCache.Clear();
                            AvatarProcessor.ProcessAvatar(av);
                            Material conv = mr.sharedMaterial;

                            RgbaImage shotClose = TexZeroBenchmarkRunner.RenderMeshWithMaterialZoom(quad, conv, 256, Vector2.zero, 0.125f);
                            RgbaImage shotFar = TexZeroBenchmarkRunner.RenderMeshWithMaterial(quad, conv, 128);
                            QualityMetrics qClose = ImageMetrics.Compute(refClose, shotClose);
                            QualityMetrics qFar = ImageMetrics.Compute(refFar, shotFar);

                            cells[rClose, sp.col] = shotClose;
                            cells[rFar, sp.col] = UpscaleNearest(shotFar, 256);
                            subs[rClose, sp.col] = $"{qClose.PsnrRgbDb:F2}DB S:{qClose.Ssim:F3}";
                            subs[rFar, sp.col] = $"{qFar.PsnrRgbDb:F2}DB S:{qFar.Ssim:F3}";
                            sb.AppendLine($"[{patterns[p].label} | {sp.tag}] Shader={conv.shader.name} | Close4x={qClose.PsnrRgbDb:F2}dB(SSIM {qClose.Ssim:F4}) | Far128px={qFar.PsnrRgbDb:F2}dB(SSIM {qFar.Ssim:F4})");
                        }
                        finally { UnityEngine.Object.DestroyImmediate(av); }
                    }
                }

                string dir = Path.GetDirectoryName(pngOut);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                RgbaImage sheet = SimplePngWriter.BuildComparisonGrid(rowLabels, colLabels, cells, subs, cellSize: 256);
                SimplePngWriter.SavePng(pngOut, sheet);
                sb.AppendLine("Saved Procedural Phase 21 Sheet: " + pngOut);
                WriteTextFile(logOut, sb.ToString());
                Debug.Log(sb.ToString());
            }
            finally
            {
                foreach (var obj in created) if (obj != null) UnityEngine.Object.DestroyImmediate(obj);
            }
        }

        // =========================================================================================
        // 3. MANUKA Single Avatar (All 5 Budgets + Baselines, All 5 GPU Cams + Quality/Sharpness)
        //    + 16-Avatar Crowd (1024p & 1080p) + Shader AB LZ4 & Warm FXC
        // =========================================================================================
        public static void RunManukaPhase21FullFromCommandLine()
        {
            string prefabPath = Environment.GetEnvironmentVariable("TEXZERO_MANUKA_PREFAB");
            if (string.IsNullOrEmpty(prefabPath)) prefabPath = DefaultManukaPrefab;
            string pngOut = Environment.GetEnvironmentVariable("TEXZERO_P21_MANUKA_PNG");
            if (string.IsNullOrEmpty(pngOut)) pngOut = Path.GetFullPath("Benchmarks/manuka_phase21_closeup_gpu.png");
            string logOut = Environment.GetEnvironmentVariable("TEXZERO_P21_MANUKA_LOG");
            if (string.IsNullOrEmpty(logOut)) logOut = Path.GetFullPath("Benchmarks/p21_manuka_full.txt");

            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            if (prefab == null) throw new FileNotFoundException("MANUKA prefab not found: " + prefabPath);

            var sb = new StringBuilder();
            sb.AppendLine($"=== Phase 21 Full MANUKA Single + 16-Avatar Crowd Benchmark ({Application.unityVersion} | {SystemInfo.graphicsDeviceName}) ===");

            GameObject keyGo = null, fillGo = null;
            try
            {
                SetupStudioLights(out keyGo, out fillGo);
                MeasureManukaShaderBundleStats(sb);

                var singleSpecs = new (string key, int kind, TexZeroDataTexBudget budget, TexZeroMaxSourceResolution maxRes, bool lodOpt, int sheetCol)[]
                {
                    ("Original",       0, TexZeroDataTexBudget.Budget60KB,  TexZeroMaxSourceResolution.Max1024, false, 0),
                    ("Tex2D_1024",     1, TexZeroDataTexBudget.Budget60KB,  TexZeroMaxSourceResolution.Max1024, false, 1),
                    ("P21_Full_512L3", 3, TexZeroDataTexBudget.Budget512KB, TexZeroMaxSourceResolution.Max2048, false, 2),
                    ("P21_Core_60",    3, TexZeroDataTexBudget.Budget60KB,  TexZeroMaxSourceResolution.Max1024, true,  -1),
                    ("P21_Core_128",   3, TexZeroDataTexBudget.Budget128KB, TexZeroMaxSourceResolution.Max1024, true,  4),
                    ("P21_Core_256",   3, TexZeroDataTexBudget.Budget256KB, TexZeroMaxSourceResolution.Max1024, true,  -1),
                    ("P21_Core_256L3", 3, TexZeroDataTexBudget.Budget256KB, TexZeroMaxSourceResolution.Max2048, true,  -1),
                    ("P21_Core_512L3", 3, TexZeroDataTexBudget.Budget512KB, TexZeroMaxSourceResolution.Max2048, true,  3)
                };

                string[] rowLabels = { "FULL BODY", "UPPER BODY", "FACE CLOSEUP", "EYE ZOOM", "16-AVATAR CROWD" };
                string[] colLabels = { "ORIGINAL 40MB", "TEX2D 1024", "P21 FULL 512L3", "P21 CORE 512L3", "P21 CORE 128K" };
                var cells = new RgbaImage[5, 5];
                var subs = new string[5, 5];

                RgbaImage[] origShots = null;
                Bounds refBounds = default;
                Vector3 fullPos = default, fullLook = default, upperPos = default, upperLook = default;
                Vector3 facePos = default, faceLook = default, eyePos = default, eyeLook = default, slvPos = default, slvLook = default;
                double origFace2L = 0, origFace1L = 0, origUpper2L = 0, origUpper1L = 0, origFull2L = 0;

                sb.AppendLine("--- PART A: SINGLE MANUKA (RTX 3090 Ti, 1024x1024, 30f warmup + 180f x 3 median) ---");

                for (int i = 0; i < singleSpecs.Length; i++)
                {
                    var sp = singleSpecs[i];
                    GameObject inst = UnityEngine.Object.Instantiate(prefab);
                    try
                    {
                        inst.transform.position = Vector3.zero;
                        inst.transform.rotation = Quaternion.identity;

                        double coldEncMs = 0, totalNdmfMs = 0;
                        if (sp.kind > 0)
                        {
                            TexZeroEncodingCache.Clear();
                            if (sp.kind == 1)
                            {
                                var opt = inst.AddComponent<TexZeroAvatarOptimizer>();
                                opt.ApplyProfileDefaultsToCustomFields(TexZeroOptimizationProfile.ExtremeZeroTex);
                                opt.DefaultMainTexMode = TexZeroMode.Tex2DCrispEdge;
                                opt.DefaultTex2DCrispTargetRes = TexZeroTex2DTargetResolution.Max1024;
                                opt.EnableCrispColorBoundary = false;
                                opt.DefaultSecondaryMaskPolicy = TexZeroSecondaryMaskPolicy.KeepTexture;
                                opt.DefaultEmissionPolicy = TexZeroEmissionPolicy.KeepTexture;
                                opt.DefaultNormalPolicy = TexZeroNormalPolicy.KeepTexture;
                            }
                            else
                            {
                                ConfigureDataTexOptimizer(inst, sp.budget, sp.maxRes, sp.lodOpt);
                            }

                            var swTot = Stopwatch.StartNew();
                            AvatarProcessor.ProcessAvatar(inst);
                            swTot.Stop();
                            totalNdmfMs = swTot.Elapsed.TotalMilliseconds;
                            TexZeroBuildReport rep = TexZeroPlugin.LastBuildReport;
                            if (rep != null && rep.TotalEncodeBreakdown != null)
                                coldEncMs = rep.TotalEncodeBreakdown.TotalEncodeMs;
                        }

                        SetLayerRecursively(inst, 30);
                        CountTiersAndShaderHealth(inst, out int coreCount, out int fullCount, out int shaderErrs, out int shaderWarns);

                        if (i == 0)
                        {
                            refBounds = ComputeAvatarBounds(inst);
                            ComputeManukaCameras(refBounds, out fullPos, out fullLook, out upperPos, out upperLook,
                                out facePos, out faceLook, out eyePos, out eyeLook, out slvPos, out slvLook);
                            // Solid P0 boost-clock GPU warmup (240 frames) before measuring Original!
                            MeasureGpuMs(facePos, faceLook, 26f, 1024, 1024, 240, 60);
                        }

                        RgbaImage[] shots =
                        {
                            RenderCam(fullPos, fullLook, 30f, 384),
                            RenderCam(upperPos, upperLook, 28f, 384),
                            RenderCam(facePos, faceLook, 26f, 384),
                            RenderCam(eyePos, eyeLook, 15f, 384),
                            RenderCam(slvPos, slvLook, 18f, 384)
                        };

                        double fc2 = MeasureGpuMs(facePos, faceLook, 26f, 1024, 1024, 30, 180);
                        double u2 = MeasureGpuMs(upperPos, upperLook, 28f, 1024, 1024, 30, 180);
                        double f2 = MeasureGpuMs(fullPos, fullLook, 30f, 1024, 1024, 30, 180);
                        fillGo.SetActive(false);
                        double fc1 = MeasureGpuMs(facePos, faceLook, 26f, 1024, 1024, 30, 180);
                        double u1 = MeasureGpuMs(upperPos, upperLook, 28f, 1024, 1024, 30, 180);
                        fillGo.SetActive(true);

                        long vramBytes = TexZeroMaterialConverter.MeasureAvatarUniqueTextureBytes(inst, out int texCnt);
                        double vramMb = VramEstimator.BytesToMegabytes(vramBytes);
                        double eyeSharp = MeasureSobelSharpness(shots[3]);
                        double cheekSmooth = MeasureCheekSmoothness(shots[2]);

                        if (i == 0)
                        {
                            origShots = shots;
                            origFace2L = fc2; origFace1L = fc1; origUpper2L = u2; origUpper1L = u1; origFull2L = f2;
                            sb.AppendLine(
                                $"[{sp.key,-15}] Face2L={fc2:F3}ms Face1L={fc1:F3}ms(Add={fc2 - fc1:F3}) Upper2L={u2:F3}ms Upper1L={u1:F3}ms Full2L={f2:F3}ms | " +
                                $"VRAM={vramMb:F2}MB({texCnt}t) | EyeSharp={eyeSharp:F4} CheekSmooth={cheekSmooth:F4} | REF");
                        }
                        else
                        {
                            QualityMetrics qFull = ImageMetrics.Compute(origShots[0], shots[0]);
                            QualityMetrics qUp = ImageMetrics.Compute(origShots[1], shots[1]);
                            QualityMetrics qFace = ImageMetrics.Compute(origShots[2], shots[2]);
                            QualityMetrics qEye = ImageMetrics.Compute(origShots[3], shots[3]);
                            QualityMetrics qSlv = ImageMetrics.Compute(origShots[4], shots[4]);

                            sb.AppendLine(
                                $"[{sp.key,-15}] Face2L={fc2:F3}ms({(fc2 / origFace2L - 1) * 100:+0.0;-0.0}%) Face1L={fc1:F3}ms(Add={fc2 - fc1:F3}) " +
                                $"Upper2L={u2:F3}ms({(u2 / origUpper2L - 1) * 100:+0.0;-0.0}%) Upper1L={u1:F3}ms Full2L={f2:F3}ms({(f2 / origFull2L - 1) * 100:+0.0;-0.0}%) | " +
                                $"VRAM={vramMb:F2}MB({texCnt}t) | ColdEnc={coldEncMs / 1000.0:F2}s NDMF={totalNdmfMs / 1000.0:F2}s | " +
                                $"Tier(C={coreCount},F={fullCount}) E={shaderErrs}/W={shaderWarns} | " +
                                $"PSNR Full={qFull.PsnrRgbDb:F2}({qFull.Ssim:F4}) Up={qUp.PsnrRgbDb:F2}({qUp.Ssim:F4}) Face={qFace.PsnrRgbDb:F2}({qFace.Ssim:F4}) Eye={qEye.PsnrRgbDb:F2}({qEye.Ssim:F4}) Slv={qSlv.PsnrRgbDb:F2}({qSlv.Ssim:F4}) | " +
                                $"EyeSharp={eyeSharp:F4} CheekSmooth={cheekSmooth:F4}");
                        }

                        if (sp.sheetCol >= 0)
                        {
                            int c = sp.sheetCol;
                            cells[0, c] = shots[0];
                            cells[1, c] = shots[1];
                            cells[2, c] = shots[2];
                            cells[3, c] = shots[3];
                            if (i == 0)
                            {
                                subs[0, c] = $"{vramMb:F2}MB {f2:F3}MS";
                                subs[1, c] = $"UP:{u2:F3}MS 1L:{u1:F3}MS";
                                subs[2, c] = $"FC:{fc2:F3}MS 1L:{fc1:F3}MS";
                                subs[3, c] = $"EYE REF SH:{eyeSharp:F3}";
                            }
                            else
                            {
                                QualityMetrics qFull = ImageMetrics.Compute(origShots[0], shots[0]);
                                QualityMetrics qUp = ImageMetrics.Compute(origShots[1], shots[1]);
                                QualityMetrics qFace = ImageMetrics.Compute(origShots[2], shots[2]);
                                QualityMetrics qEye = ImageMetrics.Compute(origShots[3], shots[3]);
                                subs[0, c] = $"{vramMb:F2}MB {f2:F3}MS {qFull.PsnrRgbDb:F1}DB";
                                subs[1, c] = $"UP:{u2:F3}MS {qUp.PsnrRgbDb:F1}DB";
                                subs[2, c] = $"FC:{fc2:F3}MS {qFace.PsnrRgbDb:F1}DB";
                                subs[3, c] = $"EYE:{qEye.PsnrRgbDb:F1}DB SH:{eyeSharp:F3}";
                            }
                        }
                    }
                    finally { UnityEngine.Object.DestroyImmediate(inst); }
                }

                // PART B: 16-Avatar (4x4 Crowd) RTX 3090 Ti Benchmark at 1024x1024 & 1920x1080
                sb.AppendLine("--- PART B: 16-AVATAR (4x4 CROWD) VRCHAT WORLD SIMULATION (RTX 3090 Ti, 2 Lights) ---");
                var crowdSpecs = new (string key, int kind, TexZeroDataTexBudget budget, TexZeroMaxSourceResolution maxRes, bool lodOpt, int sheetCol)[]
                {
                    ("Crowd_Original",   0, TexZeroDataTexBudget.Budget60KB,  TexZeroMaxSourceResolution.Max1024, false, 0),
                    ("Crowd_Tex2D1024",  1, TexZeroDataTexBudget.Budget60KB,  TexZeroMaxSourceResolution.Max1024, false, 1),
                    ("Crowd_P21_Full",   3, TexZeroDataTexBudget.Budget512KB, TexZeroMaxSourceResolution.Max2048, false, 2),
                    ("Crowd_P21_512L3",  3, TexZeroDataTexBudget.Budget512KB, TexZeroMaxSourceResolution.Max2048, true,  3),
                    ("Crowd_P21_128K",   3, TexZeroDataTexBudget.Budget128KB, TexZeroMaxSourceResolution.Max1024, true,  4)
                };

                float hAv = Math.Max(0.5f, refBounds.size.y);
                Vector3 crowdCamPos = new Vector3(0f, refBounds.min.y + hAv * 1.10f, 3.65f);
                Vector3 crowdLookAt = new Vector3(0f, refBounds.min.y + hAv * 0.58f, -1.60f);
                double crowdOrig1024 = 0, crowdOrig1080 = 0;

                foreach (var cs in crowdSpecs)
                {
                    var instances = new List<GameObject>(16);
                    GameObject template = UnityEngine.Object.Instantiate(prefab);
                    try
                    {
                        template.transform.position = Vector3.zero;
                        template.transform.rotation = Quaternion.identity;
                        if (cs.kind == 1)
                        {
                            var opt = template.AddComponent<TexZeroAvatarOptimizer>();
                            opt.ApplyProfileDefaultsToCustomFields(TexZeroOptimizationProfile.ExtremeZeroTex);
                            opt.DefaultMainTexMode = TexZeroMode.Tex2DCrispEdge;
                            opt.DefaultTex2DCrispTargetRes = TexZeroTex2DTargetResolution.Max1024;
                            opt.EnableCrispColorBoundary = false;
                            opt.DefaultSecondaryMaskPolicy = TexZeroSecondaryMaskPolicy.KeepTexture;
                            opt.DefaultEmissionPolicy = TexZeroEmissionPolicy.KeepTexture;
                            opt.DefaultNormalPolicy = TexZeroNormalPolicy.KeepTexture;
                            TexZeroEncodingCache.Clear();
                            AvatarProcessor.ProcessAvatar(template);
                        }
                        else if (cs.kind == 3)
                        {
                            ConfigureDataTexOptimizer(template, cs.budget, cs.maxRes, cs.lodOpt);
                            TexZeroEncodingCache.Clear();
                            AvatarProcessor.ProcessAvatar(template);
                        }
                        SetLayerRecursively(template, 30);

                        for (int gz = 0; gz < 4; gz++)
                        {
                            for (int gx = 0; gx < 4; gx++)
                            {
                                GameObject clone = (gx == 0 && gz == 0) ? template : UnityEngine.Object.Instantiate(template);
                                clone.transform.position = new Vector3((gx - 1.5f) * 1.05f, 0f, 1.35f - gz * 1.55f);
                                clone.transform.rotation = Quaternion.Euler(0f, (gx - 1.5f) * -8f, 0f);
                                SetLayerRecursively(clone, 30);
                                instances.Add(clone);
                            }
                        }

                        double ms1024 = MeasureGpuMs(crowdCamPos, crowdLookAt, 38f, 1024, 1024, 30, 180);
                        double ms1080 = MeasureGpuMs(crowdCamPos, crowdLookAt, 38f, 1920, 1080, 30, 180);
                        RgbaImage crowdShot = RenderCam(crowdCamPos, crowdLookAt, 38f, 384);

                        if (cs.kind == 0)
                        {
                            crowdOrig1024 = ms1024;
                            crowdOrig1080 = ms1080;
                            sb.AppendLine($"[{cs.key,-16}] 1024p={ms1024:F3}ms ({1000.0 / ms1024:F0} FPS) | 1080p={ms1080:F3}ms ({1000.0 / ms1080:F0} FPS) | REF");
                        }
                        else
                        {
                            sb.AppendLine($"[{cs.key,-16}] 1024p={ms1024:F3}ms({(ms1024 / crowdOrig1024 - 1) * 100:+0.0;-0.0}%, {1000.0 / ms1024:F0} FPS) | 1080p={ms1080:F3}ms({(ms1080 / crowdOrig1080 - 1) * 100:+0.0;-0.0}%, {1000.0 / ms1080:F0} FPS)");
                        }

                        if (cs.sheetCol >= 0)
                        {
                            cells[4, cs.sheetCol] = crowdShot;
                            subs[4, cs.sheetCol] = $"1080P:{ms1080:F2}MS ({1000.0 / ms1080:F0}FPS)";
                        }
                    }
                    finally
                    {
                        foreach (var go in instances)
                            if (go != null && go != template) UnityEngine.Object.DestroyImmediate(go);
                        if (template != null) UnityEngine.Object.DestroyImmediate(template);
                    }
                }

                string pngDir = Path.GetDirectoryName(pngOut);
                if (!string.IsNullOrEmpty(pngDir)) Directory.CreateDirectory(pngDir);
                RgbaImage sheet = SimplePngWriter.BuildComparisonGrid(rowLabels, colLabels, cells, subs, cellSize: 384);
                SimplePngWriter.SavePng(pngOut, sheet);
                sb.AppendLine("Saved MANUKA Phase 21 PNG: " + pngOut);
            }
            finally
            {
                if (keyGo != null) UnityEngine.Object.DestroyImmediate(keyGo);
                if (fillGo != null) UnityEngine.Object.DestroyImmediate(fillGo);
            }

            WriteTextFile(logOut, sb.ToString());
            Debug.Log(sb.ToString());
        }

        // =========================================================================================
        // 4. ClipGuardMA-Review Compatibility & RGFloat AB Roundtrip: Chocolat_kaihen, CitrusWhite, Apatite
        // =========================================================================================
        public static void RunClipGuardCompatPhase21FromCommandLine()
        {
            string logOut = Environment.GetEnvironmentVariable("TEXZERO_P21_COMPAT_LOG");
            if (string.IsNullOrEmpty(logOut)) logOut = Path.GetFullPath("Benchmarks/clipguard_phase21_compat.txt");

            var sb = new StringBuilder();
            sb.AppendLine($"=== Phase 21 ClipGuardMA-Review Compatibility, Face Close-Up GPU & RGFloat AB ({Application.unityVersion} | {SystemInfo.graphicsDeviceName}) ===");

            GameObject keyGo = null, fillGo = null;
            try
            {
                SetupStudioLights(out keyGo, out fillGo);

                RunChocolatKaihenCheck(sb);

                RunRealSpecialOutfitCheck(
                    sb,
                    "MANUKA+CitrusWhite(Glitter)",
                    "Assets/MANUKA/Prefab/MANUKA_lilToon.prefab",
                    "Assets/あいかわらぼ/CitrusWhite/manuka_CitrusWhite.prefab",
                    targetMatSubstring: "white",
                    testLiveDissolve: false);

                RunRealSpecialOutfitCheck(
                    sb,
                    "Chocolat+Apatite(Dissolve)",
                    "Assets/Amatousagi/Chocolat/Chocolat.prefab",
                    "Assets/Siromori/Apatite/Chocolat/Apatite_A.prefab",
                    targetMatSubstring: "Mat_UV1_Shirts_A",
                    testLiveDissolve: true);
            }
            finally
            {
                if (keyGo != null) UnityEngine.Object.DestroyImmediate(keyGo);
                if (fillGo != null) UnityEngine.Object.DestroyImmediate(fillGo);
            }

            WriteTextFile(logOut, sb.ToString());
            Debug.Log(sb.ToString());
        }

        private static void RunChocolatKaihenCheck(StringBuilder sb)
        {
            sb.AppendLine("--- 4A. Chocolat_kaihen (Real MA 1.18.7 + Real AAO 1.9.22 + RGFloat AssetBundle Roundtrip) ---");
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(DefaultChocolatKaihenPrefab);
            if (prefab == null) { sb.AppendLine("SKIP: Chocolat_kaihen prefab not found."); return; }

            var cases = new (string label, bool isOrig, bool lodOpt)[]
            {
                ("Orig_MA_AAO",    true,  false),
                ("P21_Full_512L3", false, false),
                ("P21_Core_512L3", false, true)
            };

            Bounds b = default;
            RgbaImage origFull = null, origFace = null, origCheek = null, origEye = null;
            double origCheekGb = 0, origFace2L = 0, origUpper2L = 0, origFull2L = 0;

            for (int i = 0; i < cases.Length; i++)
            {
                var cs = cases[i];
                GameObject inst = UnityEngine.Object.Instantiate(prefab);
                int mipW = 0, aaoW = 0;
                Application.LogCallback onLog = (cond, stack, type) =>
                {
                    if (type == LogType.Warning && cond != null)
                    {
                        if (cond.IndexOf("Mip", StringComparison.OrdinalIgnoreCase) >= 0) mipW++;
                        if (cond.IndexOf("AAO", StringComparison.OrdinalIgnoreCase) >= 0 || cond.IndexOf("TraceAndOptimize", StringComparison.OrdinalIgnoreCase) >= 0) aaoW++;
                    }
                };
                Application.logMessageReceived += onLog;
                try
                {
                    inst.transform.position = Vector3.zero;
                    inst.transform.rotation = Quaternion.identity;
                    double coldEncMs = 0, totMs = 0;
                    if (!cs.isOrig)
                    {
                        TexZeroEncodingCache.Clear();
                        ConfigureDataTexOptimizer(inst, TexZeroDataTexBudget.Budget512KB, TexZeroMaxSourceResolution.Max2048, cs.lodOpt);
                    }
                    var sw = Stopwatch.StartNew();
                    AvatarProcessor.ProcessAvatar(inst);
                    sw.Stop();
                    totMs = sw.Elapsed.TotalMilliseconds;
                    if (!cs.isOrig && TexZeroPlugin.LastBuildReport?.TotalEncodeBreakdown != null)
                        coldEncMs = TexZeroPlugin.LastBuildReport.TotalEncodeBreakdown.TotalEncodeMs;

                    SetLayerRecursively(inst, 30);
                    if (i == 0) b = ComputeAvatarBounds(inst);
                    float h = Math.Max(0.5f, b.size.y);
                    Vector3 c = b.center;
                    float maxY = b.max.y, minY = b.min.y;
                    Vector3 fullPos = new Vector3(c.x, c.y, c.z + h * 1.65f);
                    Vector3 upperPos = new Vector3(c.x, minY + h * 0.68f, c.z + h * 0.72f);
                    Vector3 upperLook = new Vector3(c.x, minY + h * 0.66f, c.z);
                    Vector3 facePos = new Vector3(c.x, maxY - h * 0.145f, c.z + h * 0.36f);
                    Vector3 faceLook = new Vector3(c.x, maxY - h * 0.145f, c.z);
                    Vector3 cheekPos = new Vector3(c.x + h * 0.022f, maxY - h * 0.178f, c.z + h * 0.21f);
                    Vector3 cheekLook = new Vector3(c.x + h * 0.018f, maxY - h * 0.178f, c.z + h * 0.02f);
                    Vector3 eyePos = new Vector3(c.x + h * 0.025f, maxY - h * 0.145f, c.z + h * 0.22f);
                    Vector3 eyeLook = new Vector3(c.x + h * 0.020f, maxY - h * 0.145f, c.z + h * 0.03f);

                    if (i == 0) MeasureGpuMs(facePos, faceLook, 26f, 1024, 1024, 180, 60);

                    RgbaImage fShot = RenderCam(fullPos, c, 30f, 384);
                    RgbaImage fcShot = RenderCam(facePos, faceLook, 26f, 384);
                    RgbaImage ckShot = RenderCam(cheekPos, cheekLook, 17f, 384);
                    RgbaImage eyShot = RenderCam(eyePos, eyeLook, 15f, 384);

                    double fc2 = MeasureGpuMs(facePos, faceLook, 26f, 1024, 1024, 30, 180);
                    double u2 = MeasureGpuMs(upperPos, upperLook, 28f, 1024, 1024, 30, 180);
                    double f2 = MeasureGpuMs(fullPos, c, 30f, 1024, 1024, 30, 180);

                    int totalBs = 0;
                    foreach (var smr in inst.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                        if (smr != null && smr.sharedMesh != null) totalBs += smr.sharedMesh.blendShapeCount;

                    long vram = TexZeroMaterialConverter.MeasureAvatarUniqueTextureBytes(inst, out int tCnt);
                    CountTiersAndShaderHealth(inst, out int coreCnt, out int fullCnt, out int sErr, out int sWarn);
                    MeasureCheekColorMean(ckShot, out double mr, out double mg, out double mb);

                    if (i == 0)
                    {
                        origFull = fShot; origFace = fcShot; origCheek = ckShot; origEye = eyShot;
                        origCheekGb = mg - mb;
                        origFace2L = fc2; origUpper2L = u2; origFull2L = f2;
                        sb.AppendLine($"[{cs.label,-15}] Face2L={fc2:F3}ms Upper2L={u2:F3}ms Full2L={f2:F3}ms | VRAM={VramEstimator.BytesToMegabytes(vram):F2}MB({tCnt}t) | BS={totalBs} | CheekRGB=({mr:F3},{mg:F3},{mb:F3}) | MipW={mipW} AaoW={aaoW}");
                    }
                    else
                    {
                        double pFull = ImageMetrics.Compute(origFull, fShot).PsnrRgbDb;
                        double pFace = ImageMetrics.Compute(origFace, fcShot).PsnrRgbDb;
                        double pCheek = ImageMetrics.Compute(origCheek, ckShot).PsnrRgbDb;
                        double pEye = ImageMetrics.Compute(origEye, eyShot).PsnrRgbDb;
                        double dGb = (mg - mb) - origCheekGb;
                        string abResult = "";
                        if (cs.lodOpt)
                        {
                            abResult = " | " + VerifyRGFloatAssetBundleRoundtrip(inst);
                        }
                        sb.AppendLine(
                            $"[{cs.label,-15}] Face2L={fc2:F3}ms({(fc2 / origFace2L - 1) * 100:+0.0;-0.0}%) Upper2L={u2:F3}ms({(u2 / origUpper2L - 1) * 100:+0.0;-0.0}%) Full2L={f2:F3}ms({(f2 / origFull2L - 1) * 100:+0.0;-0.0}%) | " +
                            $"VRAM={VramEstimator.BytesToMegabytes(vram):F2}MB({tCnt}t) | ColdEnc={coldEncMs / 1000.0:F2}s NDMF={totMs / 1000.0:F2}s | " +
                            $"Tier(Core={coreCnt},Full={fullCnt}) E={sErr}/W={sWarn} MipW={mipW} AaoW={aaoW} | BS={totalBs} | " +
                            $"Full={pFull:F2}dB Face={pFace:F2}dB Cheek={pCheek:F2}dB Eye={pEye:F2}dB d(G-B)={dGb:+0.0000;-0.0000}{abResult}");
                        if (cs.lodOpt) LogMaterialInventory(inst, sb, "CHOCOLAT_KAIHEN_P21_CORE");
                    }
                }
                finally
                {
                    Application.logMessageReceived -= onLog;
                    UnityEngine.Object.DestroyImmediate(inst);
                }
            }
        }

        private static string VerifyRGFloatAssetBundleRoundtrip(GameObject root)
        {
            var dataTexList = new List<Texture2D>();
            foreach (Material m in CollectUniqueMaterials(root))
            {
                if (m.HasProperty("_TZ_DataTex") && m.GetTexture("_TZ_DataTex") is Texture2D dt && !dataTexList.Contains(dt))
                    dataTexList.Add(dt);
            }
            if (dataTexList.Count == 0) return "RGFloatAB=NONE";

            string tempRoot = "Assets/_TexZeroP21AbTemp";
            string abDir = Path.Combine(Path.GetTempPath(), "TexZeroP21ChocolatAb_" + Guid.NewGuid().ToString("N"));
            AssetBundle loaded = null;
            int totalByteMismatches = 0;
            int badFormat = 0;
            int badMip = 0;
            long totalAbBytes = 0;
            try
            {
                if (Directory.Exists(tempRoot)) AssetDatabase.DeleteAsset(tempRoot);
                Directory.CreateDirectory(tempRoot);
                Directory.CreateDirectory(abDir);

                var assetPaths = new List<string>();
                var expectedRaw = new Dictionary<string, byte[]>();
                for (int i = 0; i < dataTexList.Count; i++)
                {
                    Texture2D src = dataTexList[i];
                    if (src.format != TextureFormat.RGFloat) badFormat++;
                    if (src.mipmapCount != 1 || src.streamingMipmaps) badMip++;
                    string path = $"{tempRoot}/dt_{i}.asset";
                    expectedRaw[path] = src.GetRawTextureData();
                    AssetDatabase.CreateAsset(UnityEngine.Object.Instantiate(src), path);
                    assetPaths.Add(path);
                }
                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh();

                var build = new AssetBundleBuild { assetBundleName = "p21_chocolat_rgfloat.ab", assetNames = assetPaths.ToArray() };
                BuildPipeline.BuildAssetBundles(abDir, new[] { build }, BuildAssetBundleOptions.ChunkBasedCompression, EditorUserBuildSettings.activeBuildTarget);
                string abFile = Path.Combine(abDir, "p21_chocolat_rgfloat.ab");
                totalAbBytes = new FileInfo(abFile).Length;

                loaded = AssetBundle.LoadFromFile(abFile);
                foreach (string p in assetPaths)
                {
                    Texture2D rt = loaded.LoadAsset<Texture2D>(p);
                    if (rt == null || rt.format != TextureFormat.RGFloat) { badFormat++; continue; }
                    if (rt.mipmapCount != 1 || rt.streamingMipmaps) badMip++;
                    byte[] got = rt.GetRawTextureData();
                    byte[] exp = expectedRaw[p];
                    if (got.Length != exp.Length) totalByteMismatches += exp.Length;
                    else for (int k = 0; k < exp.Length; k++) if (got[k] != exp[k]) totalByteMismatches++;
                }
            }
            finally
            {
                if (loaded != null) loaded.Unload(true);
                if (Directory.Exists(abDir)) Directory.Delete(abDir, true);
                if (Directory.Exists(tempRoot)) AssetDatabase.DeleteAsset(tempRoot);
            }
            return $"RGFloatAB(tex={dataTexList.Count},LZ4={totalAbBytes / 1024.0:F1}KB,byteDiff={totalByteMismatches},badFmt={badFormat},badMip={badMip})";
        }

        private static void RunRealSpecialOutfitCheck(
            StringBuilder sb,
            string title,
            string basePrefabPath,
            string addonPrefabPath,
            string targetMatSubstring,
            bool testLiveDissolve)
        {
            sb.AppendLine($"--- 4B/C. {title} ---");
            GameObject basePref = AssetDatabase.LoadAssetAtPath<GameObject>(basePrefabPath);
            GameObject addonPref = AssetDatabase.LoadAssetAtPath<GameObject>(addonPrefabPath);
            if (basePref == null || addonPref == null) { sb.AppendLine($"SKIP: missing prefab(s) {basePrefabPath} / {addonPrefabPath}"); return; }

            Bounds b = default;
            Vector3 fullPos = default, upperPos = default, upperLook = default, lookC = default;
            RgbaImage origFull = null, origUp = null, origDis = null;
            double origU2 = 0;
            long origVram = 0;

            {
                GameObject origRoot = UnityEngine.Object.Instantiate(basePref);
                var clonedMats = new List<Material>();
                try
                {
                    origRoot.transform.position = Vector3.zero;
                    origRoot.transform.rotation = Quaternion.identity;
                    GameObject addonOrig = UnityEngine.Object.Instantiate(addonPref, origRoot.transform);
                    addonOrig.transform.localPosition = Vector3.zero;
                    addonOrig.transform.localRotation = Quaternion.identity;
                    addonOrig.transform.localScale = Vector3.one;

                    AvatarProcessor.ProcessAvatar(origRoot);
                    SetLayerRecursively(origRoot, 30);
                    origVram = TexZeroMaterialConverter.MeasureAvatarUniqueTextureBytes(origRoot, out _);

                    CloneAllMaterialsInPlace(origRoot, clonedMats);
                    FreezeGlitterSpeed(origRoot);

                    b = ComputeAvatarBounds(origRoot);
                    float h = Math.Max(0.5f, b.size.y);
                    lookC = b.center;
                    fullPos = new Vector3(lookC.x, b.min.y + h * 0.52f, lookC.z + h * 1.48f);
                    upperPos = new Vector3(lookC.x, b.min.y + h * 0.62f, lookC.z + h * 0.68f);
                    upperLook = new Vector3(lookC.x, b.min.y + h * 0.60f, lookC.z);

                    origFull = RenderCam(fullPos, new Vector3(lookC.x, b.min.y + h * 0.50f, lookC.z), 38f, 384);
                    origUp = RenderCam(upperPos, upperLook, 32f, 384);
                    origU2 = MeasureGpuMs(upperPos, upperLook, 32f, 1024, 1024, 30, 180);
                    if (testLiveDissolve)
                    {
                        SetDissolveValueOnMatchingMaterials(origRoot, targetMatSubstring, 0.45f);
                        origDis = RenderCam(upperPos, upperLook, 32f, 384);
                    }
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(origRoot);
                    foreach (var cm in clonedMats) if (cm != null) UnityEngine.Object.DestroyImmediate(cm);
                }
            }

            {
                GameObject p21Root = UnityEngine.Object.Instantiate(basePref);
                try
                {
                    p21Root.transform.position = Vector3.zero;
                    p21Root.transform.rotation = Quaternion.identity;
                    GameObject addonP21 = UnityEngine.Object.Instantiate(addonPref, p21Root.transform);
                    addonP21.transform.localPosition = Vector3.zero;
                    addonP21.transform.localRotation = Quaternion.identity;
                    addonP21.transform.localScale = Vector3.one;

                    TexZeroEncodingCache.Clear();
                    ConfigureDataTexOptimizer(p21Root, TexZeroDataTexBudget.Budget256KB, TexZeroMaxSourceResolution.Max1024, lodOpt: true);
                    var sw = Stopwatch.StartNew();
                    AvatarProcessor.ProcessAvatar(p21Root);
                    sw.Stop();

                    SetLayerRecursively(p21Root, 30);
                    FreezeGlitterSpeed(p21Root);

                    float h = Math.Max(0.5f, b.size.y);
                    RgbaImage p21Full = RenderCam(fullPos, new Vector3(lookC.x, b.min.y + h * 0.50f, lookC.z), 38f, 384);
                    RgbaImage p21Up = RenderCam(upperPos, upperLook, 32f, 384);
                    double p21U2 = MeasureGpuMs(upperPos, upperLook, 32f, 1024, 1024, 30, 180);
                    RgbaImage p21Dis = null;
                    if (testLiveDissolve)
                    {
                        SetDissolveValueOnMatchingMaterials(p21Root, targetMatSubstring, 0.45f);
                        p21Dis = RenderCam(upperPos, upperLook, 32f, 384);
                    }

                    CountTiersAndShaderHealth(p21Root, out int coreCnt, out int fullCnt, out int sErr, out int sWarn);
                    long p21Vram = TexZeroMaterialConverter.MeasureAvatarUniqueTextureBytes(p21Root, out _);

                    string targetShader = "<not-found>";
                    foreach (Material m in CollectUniqueMaterials(p21Root))
                    {
                        if (m.name.IndexOf(targetMatSubstring, StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            targetShader = m.shader != null ? m.shader.name : "<null>";
                            break;
                        }
                    }

                    QualityMetrics qFull = ImageMetrics.Compute(origFull, p21Full);
                    QualityMetrics qUp = ImageMetrics.Compute(origUp, p21Up);
                    string disInfo = testLiveDissolve && origDis != null && p21Dis != null
                        ? $" | Dissolve0.45={ImageMetrics.Compute(origDis, p21Dis).PsnrRgbDb:F2}dB"
                        : "";

                    sb.AppendLine(
                        $"[{title}] OrigUp={origU2:F3}ms -> P21Up={p21U2:F3}ms ({(p21U2 / origU2 - 1.0) * 100.0:+0.0;-0.0}%) | " +
                        $"VRAM={VramEstimator.BytesToMegabytes(origVram):F2}->{VramEstimator.BytesToMegabytes(p21Vram):F2}MB | " +
                        $"Target('{targetMatSubstring}')='{targetShader}' | Tier(Core={coreCnt},Full={fullCnt}) E={sErr}/W={sWarn} | " +
                        $"Full={qFull.PsnrRgbDb:F2}dB(SSIM {qFull.Ssim:F4}) Upper={qUp.PsnrRgbDb:F2}dB{disInfo} | NDMF={sw.Elapsed.TotalSeconds:F2}s");
                    LogMaterialInventory(p21Root, sb, title);
                }
                finally { UnityEngine.Object.DestroyImmediate(p21Root); }
            }
        }

        // =========================================================================================
        // Helpers
        // =========================================================================================
        private static void MeasureManukaShaderBundleStats(StringBuilder sb)
        {
            sb.AppendLine("--- SHADER AB & WARM FXC STATS (68 Variants, LZ4) ---");
            bool prevStrip = TexZeroShaderVariantStripper.Enabled;
            bool prevLowAdd = TexZeroShaderVariantStripper.StripLowPriorityAddVariants;
            string tempOut = Path.Combine(Path.GetTempPath(), "TexZeroP21BenchAB_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempOut);
            try
            {
                TexZeroShaderVariantStripper.Enabled = true;
                TexZeroShaderVariantStripper.StripLowPriorityAddVariants = true;

                var sets = new (string name, (LilToonRenderVariant v, DataTexShaderTier t)[] shaders)[]
                {
                    ("Full_TransOut",      new[] { (LilToonRenderVariant.TransparentOutline, DataTexShaderTier.Full) }),
                    ("AvqCore_TransOut",   new[] { (LilToonRenderVariant.TransparentOutline, DataTexShaderTier.AvqCore) }),
                    ("YCoCgCore_TransOut", new[] { (LilToonRenderVariant.TransparentOutline, DataTexShaderTier.YCoCgCore) }),
                    ("MANUKA_FullSet",     new[] { (LilToonRenderVariant.OpaqueOutline, DataTexShaderTier.Full), (LilToonRenderVariant.Transparent, DataTexShaderTier.Full), (LilToonRenderVariant.TransparentOutline, DataTexShaderTier.Full) }),
                    ("MANUKA_CoreSet",     new[] { (LilToonRenderVariant.OpaqueOutline, DataTexShaderTier.YCoCgCore), (LilToonRenderVariant.Transparent, DataTexShaderTier.YCoCgCore), (LilToonRenderVariant.OpaqueOutline, DataTexShaderTier.AvqCore), (LilToonRenderVariant.TransparentOutline, DataTexShaderTier.AvqCore) })
                };

                foreach (var s in sets)
                {
                    var paths = new List<string>();
                    foreach (var pair in s.shaders)
                    {
                        Shader sh = TexZeroShaderResolver.FindDataTexShader(pair.v, pair.t);
                        string p = AssetDatabase.GetAssetPath(sh);
                        if (!string.IsNullOrEmpty(p) && !paths.Contains(p)) paths.Add(p);
                    }
                    for (int pass = 0; pass < 2; pass++)
                    {
                        TexZeroShaderVariantStripper.ResetStats();
                        string abName = $"p21_{s.name.ToLowerInvariant()}_{pass}.ab";
                        var builds = new[] { new AssetBundleBuild { assetBundleName = abName, assetNames = paths.ToArray() } };
                        var sw = Stopwatch.StartNew();
                        BuildPipeline.BuildAssetBundles(tempOut, builds, BuildAssetBundleOptions.ChunkBasedCompression | BuildAssetBundleOptions.ForceRebuildAssetBundle, EditorUserBuildSettings.activeBuildTarget);
                        sw.Stop();
                        if (pass == 1)
                        {
                            long abBytes = new FileInfo(Path.Combine(tempOut, abName)).Length;
                            sb.AppendLine($"  [{s.name,-20}] Shaders={paths.Count} | WarmFXC={sw.Elapsed.TotalSeconds:F2}s | Variants={TexZeroShaderVariantStripper.LastBuildRemainingVariants} | ShaderAB(LZ4)={abBytes / 1024.0:F1} KB");
                        }
                    }
                }
            }
            finally
            {
                TexZeroShaderVariantStripper.Enabled = prevStrip;
                TexZeroShaderVariantStripper.StripLowPriorityAddVariants = prevLowAdd;
                if (Directory.Exists(tempOut)) Directory.Delete(tempOut, true);
            }
        }

        private static double MeasureSobelSharpness(RgbaImage img)
        {
            double sum = 0;
            int cnt = 0;
            for (int y = 1; y < img.Height - 1; y++)
            {
                for (int x = 1; x < img.Width - 1; x++)
                {
                    float L(int px, int py) { var c = img.GetPixel(px, py); return 0.299f * c.X + 0.587f * c.Y + 0.114f * c.Z; }
                    float gx = -L(x - 1, y - 1) - 2f * L(x - 1, y) - L(x - 1, y + 1) + L(x + 1, y - 1) + 2f * L(x + 1, y) + L(x + 1, y + 1);
                    float gy = -L(x - 1, y - 1) - 2f * L(x, y - 1) - L(x + 1, y - 1) + L(x - 1, y + 1) + 2f * L(x, y + 1) + L(x + 1, y + 1);
                    sum += Math.Sqrt(gx * gx + gy * gy);
                    cnt++;
                }
            }
            return cnt > 0 ? sum / cnt : 0;
        }

        private static double MeasureCheekSmoothness(RgbaImage faceShot)
        {
            int x0 = (int)(faceShot.Width * 0.52f), x1 = (int)(faceShot.Width * 0.64f);
            int y0 = (int)(faceShot.Height * 0.42f), y1 = (int)(faceShot.Height * 0.52f);
            double sumLap = 0;
            int cnt = 0;
            for (int y = Math.Max(1, y0); y < Math.Min(faceShot.Height - 1, y1); y++)
            {
                for (int x = Math.Max(1, x0); x < Math.Min(faceShot.Width - 1, x1); x++)
                {
                    var c = faceShot.GetPixel(x, y);
                    if (c.X > 0.60f && c.Y > 0.50f && c.Z > 0.48f)
                    {
                        float L(int px, int py) { var v = faceShot.GetPixel(px, py); return 0.299f * v.X + 0.587f * v.Y + 0.114f * v.Z; }
                        float lap = Math.Abs(4f * L(x, y) - L(x - 1, y) - L(x + 1, y) - L(x, y - 1) - L(x, y + 1));
                        sumLap += lap;
                        cnt++;
                    }
                }
            }
            double meanLap = cnt > 0 ? sumLap / cnt : 0;
            return 1.0 / (1.0 + meanLap * 100.0);
        }

        private static void ConfigureDataTexOptimizer(GameObject root, TexZeroDataTexBudget budget, TexZeroMaxSourceResolution maxRes, bool lodOpt)
        {
            var opt = root.AddComponent<TexZeroAvatarOptimizer>();
            opt.ApplyProfileDefaultsToCustomFields(TexZeroOptimizationProfile.ExtremeZeroTex);
            opt.DefaultMainTexMode = TexZeroMode.AutoHybridDataTex;
            opt.DataTexBudget = budget;
            opt.DataTexMaxSourceResolution = maxRes;
            opt.EncodingBackend = TexZeroEncodingBackend.GpuCompute;
            opt.DefaultBlockFilter = TexZeroBlockFilter.EdgeAdaptiveAA;
            opt.EnableImportanceUvRepack = true;
            opt.UvRepackChannelMode = TexZeroUvRepackChannelMode.AutoOverwriteUv0WhenNoTextures;
            opt.EnableAntiMosaic = true;
            opt.AntiMosaicStrength = 0.85f;
            opt.GpuPerfTier = TexZeroGpuPerfTier.UltraFastQuad;
            opt.SuperResMode = TexZeroSuperResMode.RcasOnly;
            opt.SuperResStrength = 0.45f;
            opt.MicroNormalStrength = 0.35f;
            opt.ProceduralDetailMode = TexZeroProceduralDetailMode.AutoByMaterial;
            opt.ProceduralDetailStrength = 0.45f;
            opt.ProceduralDetailFastApprox = true;
            opt.EnableCrispColorBoundary = true;
            opt.CrispBoundaryVersion = TexZeroCrispBoundaryVersion.V2_DualDiagLineart;
            opt.CrispEdgeStrength = 0.85f;
            opt.CrispEdgeThreshold = 0.12f;
            opt.RespectAnimatorGuards = true;
            opt.EnableActiveUvCrop = true;
            opt.RuntimeLodOptimization = lodOpt;
        }

        private static void ComputeManukaCameras(
            Bounds b,
            out Vector3 fullPos, out Vector3 fullLook,
            out Vector3 upperPos, out Vector3 upperLook,
            out Vector3 facePos, out Vector3 faceLook,
            out Vector3 eyePos, out Vector3 eyeLook,
            out Vector3 slvPos, out Vector3 slvLook)
        {
            float h = Math.Max(0.5f, b.size.y);
            Vector3 c = b.center;
            float maxY = b.max.y, minY = b.min.y;
            fullPos = new Vector3(c.x, c.y, c.z + h * 1.65f);
            fullLook = c;
            upperPos = new Vector3(c.x, minY + h * 0.68f, c.z + h * 0.72f);
            upperLook = new Vector3(c.x, minY + h * 0.66f, c.z);
            facePos = new Vector3(c.x, maxY - h * 0.145f, c.z + h * 0.36f);
            faceLook = new Vector3(c.x, maxY - h * 0.145f, c.z);
            eyePos = new Vector3(c.x + h * 0.025f, maxY - h * 0.145f, c.z + h * 0.22f);
            eyeLook = new Vector3(c.x + h * 0.020f, maxY - h * 0.145f, c.z + h * 0.03f);
            slvPos = new Vector3(c.x - h * 0.15f, minY + h * 0.54f, c.z + h * 0.42f);
            slvLook = new Vector3(c.x - h * 0.12f, minY + h * 0.54f, c.z);
        }

        private static void CountTiersAndShaderHealth(GameObject root, out int coreCount, out int fullCount, out int errs, out int warns)
        {
            coreCount = fullCount = errs = warns = 0;
            var checkedShaders = new HashSet<Shader>();
            foreach (Material m in CollectUniqueMaterials(root))
            {
                if (m.shader == null) continue;
                string sn = m.shader.name ?? "";
                if (sn.StartsWith("TexZero/lilToonDataTexAvq", StringComparison.Ordinal) ||
                    sn.StartsWith("TexZero/lilToonDataTexYCoCg", StringComparison.Ordinal))
                    coreCount++;
                else if (sn.StartsWith("TexZero/lilToonDataTex", StringComparison.Ordinal))
                    fullCount++;

                if (checkedShaders.Add(m.shader))
                {
                    ShaderMessage[] msgs = ShaderUtil.GetShaderMessages(m.shader);
                    if (msgs != null)
                    {
                        for (int i = 0; i < msgs.Length; i++)
                        {
                            if (msgs[i].severity == UnityEditor.Rendering.ShaderCompilerMessageSeverity.Error) errs++;
                            else if (msgs[i].severity == UnityEditor.Rendering.ShaderCompilerMessageSeverity.Warning) warns++;
                        }
                    }
                }
            }
        }

        private static void MeasureCheekColorMean(RgbaImage cheekShot, out double mr, out double mg, out double mb)
        {
            int x0 = (int)(cheekShot.Width * 0.35f), x1 = (int)(cheekShot.Width * 0.65f);
            int y0 = (int)(cheekShot.Height * 0.35f), y1 = (int)(cheekShot.Height * 0.65f);
            double sr = 0, sg = 0, sbv = 0;
            int cnt = 0;
            for (int y = y0; y < y1; y++)
            {
                for (int x = x0; x < x1; x++)
                {
                    Float4 px = cheekShot.GetPixel(x, y);
                    if (px.X > 0.65f && px.Y > 0.55f && px.Z > 0.55f)
                    {
                        sr += px.X; sg += px.Y; sbv += px.Z; cnt++;
                    }
                }
            }
            if (cnt == 0) { mr = mg = mb = 0; return; }
            mr = sr / cnt; mg = sg / cnt; mb = sbv / cnt;
        }

        private static void CloneAllMaterialsInPlace(GameObject root, List<Material> created)
        {
            var map = new Dictionary<Material, Material>();
            foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
            {
                if (r == null) continue;
                Material[] mats = r.sharedMaterials;
                if (mats == null) continue;
                bool changed = false;
                for (int i = 0; i < mats.Length; i++)
                {
                    if (mats[i] == null) continue;
                    if (!map.TryGetValue(mats[i], out Material clone))
                    {
                        clone = new Material(mats[i]) { name = mats[i].name + "_OrigClone" };
                        map[mats[i]] = clone;
                        created.Add(clone);
                    }
                    mats[i] = clone;
                    changed = true;
                }
                if (changed) r.sharedMaterials = mats;
            }
        }

        private static void FreezeGlitterSpeed(GameObject root)
        {
            foreach (Material m in CollectUniqueMaterials(root))
            {
                if (m != null && m.HasProperty("_GlitterParams2"))
                {
                    Vector4 gp2 = m.GetVector("_GlitterParams2");
                    if (Mathf.Abs(gp2.x) > 1e-5f) { gp2.x = 0f; m.SetVector("_GlitterParams2", gp2); }
                }
            }
        }

        private static void SetDissolveValueOnMatchingMaterials(GameObject root, string matSub, float disVal)
        {
            foreach (Material m in CollectUniqueMaterials(root))
            {
                if (m.name.IndexOf(matSub, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    if (m.HasProperty("_Main2ndDissolveParams"))
                    {
                        Vector4 p2 = m.GetVector("_Main2ndDissolveParams");
                        m.SetVector("_Main2ndDissolveParams", new Vector4(p2.x > 0.5f ? p2.x : 1f, p2.y, disVal, 0.10f));
                    }
                    if (m.HasProperty("_DissolveParams") && m.GetVector("_DissolveParams").x > 0.5f)
                    {
                        Vector4 v = m.GetVector("_DissolveParams");
                        v.z = disVal;
                        m.SetVector("_DissolveParams", v);
                    }
                }
            }
        }

        private static Texture2D CreateMipTexture(RgbaImage img, string name, bool mipChain)
        {
            var tex = new Texture2D(img.Width, img.Height, TextureFormat.RGBA32, mipChain, false)
            {
                name = name,
                filterMode = mipChain ? FilterMode.Trilinear : FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp
            };
            int n = img.Width * img.Height;
            var cols = new Color[n];
            for (int i = 0; i < n; i++)
            {
                int o = i * 4;
                cols[i] = new Color(img.Pixels[o], img.Pixels[o + 1], img.Pixels[o + 2], img.Pixels[o + 3]);
            }
            tex.SetPixels(cols);
            tex.Apply(mipChain, false);
            return tex;
        }

        private static Mesh CreateSimpleQuadMesh()
        {
            var m = new Mesh { name = "P21SimpleQuad" };
            m.vertices = new[] { new Vector3(-0.5f, -0.5f, 0f), new Vector3(0.5f, -0.5f, 0f), new Vector3(0.5f, 0.5f, 0f), new Vector3(-0.5f, 0.5f, 0f) };
            m.uv = new[] { new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(0f, 1f) };
            m.normals = new[] { Vector3.back, Vector3.back, Vector3.back, Vector3.back };
            m.triangles = new[] { 0, 2, 1, 0, 3, 2 };
            return m;
        }

        private static RgbaImage UpscaleNearest(RgbaImage src, int dstSize)
        {
            var dst = new RgbaImage(dstSize, dstSize);
            for (int y = 0; y < dstSize; y++)
            {
                int sy = Math.Min(src.Height - 1, (y * src.Height) / dstSize);
                for (int x = 0; x < dstSize; x++)
                {
                    int sx = Math.Min(src.Width - 1, (x * src.Width) / dstSize);
                    dst.SetPixel(x, y, src.GetPixel(sx, sy));
                }
            }
            return dst;
        }

        private static RgbaImage RenderCam(Vector3 camPos, Vector3 lookAt, float fov, int size)
        {
            var camGo = new GameObject("P21RenderCam");
            RenderTexture rt = RenderTexture.GetTemporary(size, size, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            RenderTexture prev = RenderTexture.active;
            try
            {
                var cam = camGo.AddComponent<Camera>();
                cam.orthographic = false;
                cam.fieldOfView = fov;
                cam.nearClipPlane = 0.03f;
                cam.farClipPlane = 40f;
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = new Color(0.16f, 0.18f, 0.22f, 1f);
                cam.cullingMask = 1 << 30;
                cam.targetTexture = rt;
                cam.transform.position = camPos;
                cam.transform.LookAt(lookAt, Vector3.up);
                cam.Render();
                RenderTexture.active = rt;
                var tex = new Texture2D(size, size, TextureFormat.RGBA32, false, false);
                try
                {
                    tex.ReadPixels(new Rect(0, 0, size, size), 0, 0, false);
                    tex.Apply(false, false);
                    return TexZeroTextureReader.ReadRgbaImage(tex, size);
                }
                finally { UnityEngine.Object.DestroyImmediate(tex); }
            }
            finally
            {
                RenderTexture.active = prev;
                RenderTexture.ReleaseTemporary(rt);
                UnityEngine.Object.DestroyImmediate(camGo);
            }
        }

        private static double MeasureGpuMs(Vector3 camPos, Vector3 lookAt, float fov, int w, int h, int warmup, int samples)
        {
            var camGo = new GameObject("P21PerfCam");
            RenderTexture rt = RenderTexture.GetTemporary(w, h, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var syncTex = new Texture2D(1, 1, TextureFormat.RGBA32, false, false);
            RenderTexture prev = RenderTexture.active;
            try
            {
                var cam = camGo.AddComponent<Camera>();
                cam.orthographic = false;
                cam.fieldOfView = fov;
                cam.nearClipPlane = 0.03f;
                cam.farClipPlane = 40f;
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = new Color(0.16f, 0.18f, 0.22f, 1f);
                cam.cullingMask = 1 << 30;
                cam.targetTexture = rt;
                cam.transform.position = camPos;
                cam.transform.LookAt(lookAt, Vector3.up);

                for (int i = 0; i < warmup; i++) cam.Render();
                RenderTexture.active = rt;
                syncTex.ReadPixels(new Rect(0, 0, 1, 1), 0, 0, false);

                var setMs = new double[3];
                for (int s = 0; s < 3; s++)
                {
                    var sw = Stopwatch.StartNew();
                    for (int i = 0; i < samples; i++) cam.Render();
                    RenderTexture.active = rt;
                    syncTex.ReadPixels(new Rect(0, 0, 1, 1), 0, 0, false);
                    sw.Stop();
                    setMs[s] = sw.Elapsed.TotalMilliseconds / samples;
                }
                Array.Sort(setMs);
                return setMs[1];
            }
            finally
            {
                RenderTexture.active = prev;
                UnityEngine.Object.DestroyImmediate(syncTex);
                RenderTexture.ReleaseTemporary(rt);
                UnityEngine.Object.DestroyImmediate(camGo);
            }
        }

        private static List<Material> CollectUniqueMaterials(GameObject root)
        {
            var list = new List<Material>();
            var seen = new HashSet<Material>();
            foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
            {
                if (r == null) continue;
                foreach (Material m in r.sharedMaterials)
                    if (m != null && seen.Add(m)) list.Add(m);
            }
            return list;
        }

        private static void LogMaterialInventory(GameObject root, StringBuilder sb, string tag)
        {
            sb.AppendLine($"--- Material Inventory ({tag}) ---");
            foreach (Material m in CollectUniqueMaterials(root))
            {
                string sh = m.shader != null ? m.shader.name : "<null>";
                string dtFmt = "";
                if (m.HasProperty("_TZ_DataTex") && m.GetTexture("_TZ_DataTex") is Texture2D dt)
                    dtFmt = $" dt={dt.width}x{dt.height}({dt.format})";
                sb.AppendLine($"  mat='{m.name}' shader='{sh}'{dtFmt}");
            }
        }

        private static void SetupStudioLights(out GameObject keyGo, out GameObject fillGo)
        {
            keyGo = new GameObject("P21KeyLight");
            var key = keyGo.AddComponent<Light>();
            key.type = LightType.Directional;
            key.intensity = 1.15f;
            key.color = new Color(1.0f, 0.98f, 0.96f);
            keyGo.transform.rotation = Quaternion.Euler(28f, 155f, 0f);

            fillGo = new GameObject("P21FillLight");
            var fill = fillGo.AddComponent<Light>();
            fill.type = LightType.Directional;
            fill.intensity = 0.45f;
            fill.color = new Color(0.88f, 0.92f, 1.0f);
            fillGo.transform.rotation = Quaternion.Euler(12f, -145f, 0f);

            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.45f, 0.45f, 0.48f);
        }

        private static Bounds ComputeAvatarBounds(GameObject root)
        {
            bool hasBounds = false;
            var bounds = new Bounds(Vector3.zero, Vector3.one);
            foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
            {
                if (r == null || !r.gameObject.activeInHierarchy || !r.enabled) continue;
                if (r is SkinnedMeshRenderer smr && smr.sharedMesh != null)
                {
                    smr.updateWhenOffscreen = true;
                    var baked = new Mesh();
                    smr.BakeMesh(baked);
                    Bounds b = baked.bounds;
                    b.center = smr.transform.TransformPoint(b.center);
                    UnityEngine.Object.DestroyImmediate(baked);
                    if (!hasBounds) { bounds = b; hasBounds = true; } else bounds.Encapsulate(b);
                }
                else if (r is MeshRenderer mr)
                {
                    if (!hasBounds) { bounds = mr.bounds; hasBounds = true; } else bounds.Encapsulate(mr.bounds);
                }
            }
            return bounds;
        }

        private static void SetLayerRecursively(GameObject go, int layer)
        {
            if (go == null) return;
            go.layer = layer;
            foreach (Transform ch in go.transform) SetLayerRecursively(ch.gameObject, layer);
        }

        private static void WriteTextFile(string outPath, string content)
        {
            string dir = Path.GetDirectoryName(outPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(outPath, content, new UTF8Encoding(false));
        }
    }
}
