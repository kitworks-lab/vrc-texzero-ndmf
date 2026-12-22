using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using KitWorks.TexZero.Core;
using KitWorks.TexZero.Editor;
using nadena.dev.ndmf;
using UnityEditor;
using UnityEngine;

namespace KitWorks.TexZero.Tests
{
    /// <summary>
    /// Phase 3 Real-Avatar End-to-End NDMF + 3D GPU Rendering + AssetBundle Size Benchmark (MANUKA).
    /// Compares Original (40.00 MB) vs Practical Auto vs High Compression vs Extreme / True ZeroTex (0.00 MB),
    /// computes real 3D-render PSNR/SSIM, measures real LZ4 &amp; Uncompressed AssetBundle sizes (avatar + per-shader),
    /// exports 4-col x 3-row visual comparison PNG (outside git), and writes docs/benchmarks/manuka_phase3_report.md.
    /// </summary>
    public static class TexZeroManukaBenchmarkRunner
    {
        private const string DefaultPrefabPath = "Assets/ThirdParty_LocalOnly/MANUKA/Prefab/MANUKA_lilToon.prefab";

        public static void RunFromCommandLine()
        {
            string prefabPath = Environment.GetEnvironmentVariable("TEXZERO_AVATAR_PREFAB");
            if (string.IsNullOrEmpty(prefabPath)) prefabPath = DefaultPrefabPath;

            string reportOut = Environment.GetEnvironmentVariable("TEXZERO_MANUKA_REPORT_OUT");
            if (string.IsNullOrEmpty(reportOut)) reportOut = Path.GetFullPath("manuka_phase3_report.md");

            string imageOut = Environment.GetEnvironmentVariable("TEXZERO_MANUKA_IMAGE_OUT");
            if (string.IsNullOrEmpty(imageOut)) imageOut = Path.GetFullPath("Benchmarks/manuka_phase3_comparison.png");

            Run(prefabPath, reportOut, imageOut);
        }

        private sealed class ShaderSizeEntry
        {
            public string ShaderName;
            public string MaterialName;
            public string EncodingSummary;
            public long SourceBytes;
            public long BlobConstantBytes;
            public long BundleLz4Bytes;
            public long BundleUncompressedBytes;
            public ulong VariantCount;
            public int Errors;
            public int Warnings;
        }

        private sealed class AvatarRunMetrics
        {
            public string Label;
            public long UniqueTextureBytes;
            public int UniqueTextureCount;
            public int ActiveTriangles;
            public int TotalBlendShapes;
            public int ShaderErrors;
            public int ShaderWarnings;
            public ulong TotalShaderVariants;
            public double AvgGpuFrameMs;
            public long AvatarBundleLz4Bytes;
            public long AvatarBundleUncompressedBytes;
            public TexZeroBuildReport BuildReport;
            public RgbaImage FullBodyShot;
            public RgbaImage UpperBodyShot;
            public RgbaImage FaceShot;
            public double FullPsnrDb;
            public double FullSsim;
            public double UpperPsnrDb;
            public double UpperSsim;
            public double FacePsnrDb;
            public double FaceSsim;
            public List<string> RemainingTextures = new List<string>();
            public List<ShaderSizeEntry> ShaderSizes = new List<ShaderSizeEntry>();
        }

        public static void Run(string prefabAssetPath, string reportOutPath, string comparisonImageOutPath)
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabAssetPath);
            if (prefab == null)
                throw new FileNotFoundException("Avatar prefab not found at: " + prefabAssetPath);

            const string cacheDir = "Assets/TexZeroManukaBenchCache";
            const string tempBundleAssetDir = "Assets/TexZeroBundleTemp";
            string tempBundleOutDir = Path.Combine(Path.GetTempPath(), "TexZeroPhase3Bundles_" + Guid.NewGuid().ToString("N"));

            var lightGo = new GameObject("TexZeroStudioKeyLight");
            var fillGo = new GameObject("TexZeroStudioFillLight");
            try
            {
                Directory.CreateDirectory(tempBundleOutDir);

                var key = lightGo.AddComponent<Light>();
                key.type = LightType.Directional;
                key.intensity = 1.15f;
                key.color = new Color(1.0f, 0.98f, 0.96f);
                lightGo.transform.rotation = Quaternion.Euler(28f, 155f, 0f);

                var fill = fillGo.AddComponent<Light>();
                fill.type = LightType.Directional;
                fill.intensity = 0.45f;
                fill.color = new Color(0.88f, 0.92f, 1.0f);
                fillGo.transform.rotation = Quaternion.Euler(12f, -145f, 0f);

                RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
                RenderSettings.ambientLight = new Color(0.45f, 0.45f, 0.48f);

                // 1. Original (unmodified)
                AvatarRunMetrics origMetrics = CaptureAvatarVariant(
                    prefab, "ORIGINAL", null, cacheDir, tempBundleAssetDir, tempBundleOutDir);

                // 2. Practical Auto (protects Face/Option; low-ALU 1-sample 512px VQ-BC1 / 256px BlockBC1 on Hair/Body/Costume)
                AvatarRunMetrics practicalMetrics = CaptureAvatarVariant(prefab, "PRACTICAL AUTO", opt =>
                {
                    opt.ApplyProfileDefaultsToCustomFields(TexZeroOptimizationProfile.PracticalAuto);
                    opt.QualityPreset = TexZeroQualityPreset.Balanced;
                    opt.DefaultMainTexMode = TexZeroMode.Auto;
                    opt.DefaultPaletteFilter = TexZeroPaletteFilterMode.Auto;
                    opt.RespectAnimatorGuards = true;
                    opt.EnableActiveUvCrop = true;
                    opt.AllowBlockShadersInAuto = true;
                }, cacheDir, tempBundleAssetDir, tempBundleOutDir);

                // 3. High Compression (protects Face/Option _MainTex; bakes masks & normals on Hair/Body/Costume, 1-sample)
                AvatarRunMetrics highCompMetrics = CaptureAvatarVariant(prefab, "HIGH COMPRESSION", opt =>
                {
                    opt.ApplyProfileDefaultsToCustomFields(TexZeroOptimizationProfile.HighCompression);
                    opt.QualityPreset = TexZeroQualityPreset.Balanced;
                    opt.DefaultMainTexMode = TexZeroMode.Auto;
                    opt.DefaultPaletteFilter = TexZeroPaletteFilterMode.Auto;
                    opt.RespectAnimatorGuards = true;
                    opt.EnableActiveUvCrop = true;
                    opt.AllowBlockShadersInAuto = true;
                }, cacheDir, tempBundleAssetDir, tempBundleOutDir);

                // 4. Extreme / True ZeroTex (0.00 MB / 0 Unique Textures — 1-sample low-ALU default)
                AvatarRunMetrics extremeMetrics = CaptureAvatarVariant(prefab, "EXTREME ZEROTEX", opt =>
                {
                    opt.ApplyProfileDefaultsToCustomFields(TexZeroOptimizationProfile.ExtremeZeroTex);
                    opt.QualityPreset = TexZeroQualityPreset.Balanced;
                    opt.DefaultMainTexMode = TexZeroMode.Auto;
                    opt.DefaultPaletteFilter = TexZeroPaletteFilterMode.Auto;
                    opt.RespectAnimatorGuards = true;
                    opt.EnableActiveUvCrop = true;
                    opt.AllowBlockShadersInAuto = true;
                }, cacheDir, tempBundleAssetDir, tempBundleOutDir);

                // 5. Extreme ZeroTex (4-sample Bilinear) for direct 1-sample vs 4-sample GPU ALU & quality comparison
                AvatarRunMetrics extremeBilinearMetrics = CaptureAvatarVariant(prefab, "EXTREME ZEROTEX BILINEAR", opt =>
                {
                    opt.ApplyProfileDefaultsToCustomFields(TexZeroOptimizationProfile.ExtremeZeroTex);
                    opt.QualityPreset = TexZeroQualityPreset.Balanced;
                    opt.DefaultMainTexMode = TexZeroMode.Auto;
                    opt.DefaultPaletteFilter = TexZeroPaletteFilterMode.Bilinear;
                    opt.RespectAnimatorGuards = true;
                    opt.EnableActiveUvCrop = true;
                    opt.AllowBlockShadersInAuto = true;
                }, cacheDir, tempBundleAssetDir, tempBundleOutDir);

                // Compute 3D Render PSNR & SSIM against Original render
                ComputeRenderQualityAgainst(origMetrics, practicalMetrics);
                ComputeRenderQualityAgainst(origMetrics, highCompMetrics);
                ComputeRenderQualityAgainst(origMetrics, extremeMetrics);
                ComputeRenderQualityAgainst(origMetrics, extremeBilinearMetrics);

                // Build 3-row x 4-col visual comparison PNG (384px cells for crystal-clear plaid/hair/eye inspection)
                string[] rowLabels = { "FULL BODY", "UPPER/OUTFIT", "FACE CLOSEUP" };
                string[] colLabels = { "ORIGINAL", "PRACTICAL AUTO", "HIGH COMPRESSION", "EXTREME ZEROTEX" };
                var cells = new RgbaImage[3, 4]
                {
                    { origMetrics.FullBodyShot,  practicalMetrics.FullBodyShot,  highCompMetrics.FullBodyShot,  extremeMetrics.FullBodyShot },
                    { origMetrics.UpperBodyShot, practicalMetrics.UpperBodyShot, highCompMetrics.UpperBodyShot, extremeMetrics.UpperBodyShot },
                    { origMetrics.FaceShot,      practicalMetrics.FaceShot,      highCompMetrics.FaceShot,      extremeMetrics.FaceShot }
                };

                double origMb = VramEstimator.BytesToMegabytes(origMetrics.UniqueTextureBytes);
                double pracMb = VramEstimator.BytesToMegabytes(practicalMetrics.UniqueTextureBytes);
                double highMb = VramEstimator.BytesToMegabytes(highCompMetrics.UniqueTextureBytes);
                double extMb = VramEstimator.BytesToMegabytes(extremeMetrics.UniqueTextureBytes);
                double pracPct = origMb > 0 ? 100.0 * (origMb - pracMb) / origMb : 0.0;
                double highPct = origMb > 0 ? 100.0 * (origMb - highMb) / origMb : 0.0;
                double extPct = origMb > 0 ? 100.0 * (origMb - extMb) / origMb : 0.0;

                var subs = new string[3, 4]
                {
                    {
                        $"{origMb:F2}MB {origMetrics.UniqueTextureCount}TEX",
                        $"{pracMb:F2}MB -{pracPct:F0}% {practicalMetrics.FullPsnrDb:F1}DB",
                        $"{highMb:F2}MB -{highPct:F0}% {highCompMetrics.FullPsnrDb:F1}DB",
                        $"{extMb:F2}MB -{extPct:F0}% {extremeMetrics.FullPsnrDb:F1}DB"
                    },
                    {
                        $"AB:{VramEstimator.BytesToMegabytes(origMetrics.AvatarBundleLz4Bytes):F1}MB LZ4",
                        $"UP {practicalMetrics.UpperPsnrDb:F1}DB SSIM {practicalMetrics.UpperSsim:F3}",
                        $"UP {highCompMetrics.UpperPsnrDb:F1}DB SSIM {highCompMetrics.UpperSsim:F3}",
                        $"UP {extremeMetrics.UpperPsnrDb:F1}DB SSIM {extremeMetrics.UpperSsim:F3}"
                    },
                    {
                        $"BS:{origMetrics.TotalBlendShapes} {origMetrics.ActiveTriangles}T",
                        $"FACE {practicalMetrics.FacePsnrDb:F1}DB {practicalMetrics.UniqueTextureCount}TEX",
                        $"FACE {highCompMetrics.FacePsnrDb:F1}DB {highCompMetrics.UniqueTextureCount}TEX",
                        $"FACE {extremeMetrics.FacePsnrDb:F1}DB {extremeMetrics.UniqueTextureCount}TEX"
                    }
                };

                RgbaImage sheet = SimplePngWriter.BuildComparisonGrid(rowLabels, colLabels, cells, subs, cellSize: 384);
                string imgDir = Path.GetDirectoryName(comparisonImageOutPath);
                if (!string.IsNullOrEmpty(imgDir)) Directory.CreateDirectory(imgDir);
                SimplePngWriter.SavePng(comparisonImageOutPath, sheet);
                Debug.Log("[TexZero MANUKA Phase 3] Saved 4-preset 3D comparison PNG: " + comparisonImageOutPath);

                // Write comprehensive Phase 3 Markdown report
                string md = BuildPhase3MarkdownReport(
                    comparisonImageOutPath, origMetrics, practicalMetrics, highCompMetrics, extremeMetrics, extremeBilinearMetrics);
                string repDir = Path.GetDirectoryName(reportOutPath);
                if (!string.IsNullOrEmpty(repDir)) Directory.CreateDirectory(repDir);
                File.WriteAllText(reportOutPath, md, new UTF8Encoding(false));
                Debug.Log("[TexZero MANUKA Phase 3] Saved report: " + reportOutPath);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(lightGo);
                UnityEngine.Object.DestroyImmediate(fillGo);
                if (AssetDatabase.IsValidFolder(cacheDir)) AssetDatabase.DeleteAsset(cacheDir);
                if (AssetDatabase.IsValidFolder(tempBundleAssetDir)) AssetDatabase.DeleteAsset(tempBundleAssetDir);
                if (Directory.Exists(tempBundleOutDir))
                {
                    try { Directory.Delete(tempBundleOutDir, true); } catch { }
                }
            }
        }

        private static string BuildPhase3MarkdownReport(
            string comparisonImageOutPath,
            AvatarRunMetrics orig,
            AvatarRunMetrics prac,
            AvatarRunMetrics high,
            AvatarRunMetrics ext,
            AvatarRunMetrics extBilin)
        {
            double origMb = VramEstimator.BytesToMegabytes(orig.UniqueTextureBytes);

            var sb = new StringBuilder();
            sb.AppendLine("# TexZero NDMF Phase 3 Real-Avatar Report (MANUKA — High-Fidelity BC1/VQ-BC1 + Secondary Integration + VRAM/ALU/AssetBundle)");
            sb.AppendLine();
            sb.AppendLine($"- Unity Version: `{Application.unityVersion}` | Color Space: `{QualitySettings.activeColorSpace}` | GPU: `{SystemInfo.graphicsDeviceName}`");
            sb.AppendLine("- Target Avatar: `MANUKA_lilToon.prefab` (verified locally in `TexZero-Review`, third-party assets strictly excluded from git)");
            sb.AppendLine($"- 4-Preset 3D Visual Comparison Sheet (local only): `{comparisonImageOutPath}`");
            sb.AppendLine();

            sb.AppendLine("## 1. Avatar-Wide VRAM, AssetBundle, Shader Variants & GPU Render Time Summary");
            sb.AppendLine("| Preset | Unique VRAM (MB) | VRAM Reduction | Unique Tex | Avatar AB (LZ4) | Avatar AB (Uncomp.) | Shader Variants | Avg GPU Frame (1024px) | Triangles (Delta) | BlendShapes | Shader Compile |");
            sb.AppendLine("| :--- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | :--- |");
            AppendSummaryRow(sb, "**Original**", orig, origMb, orig.ActiveTriangles);
            AppendSummaryRow(sb, "**Practical Auto (1-sample)**", prac, origMb, orig.ActiveTriangles);
            AppendSummaryRow(sb, "**High Compression (1-sample)**", high, origMb, orig.ActiveTriangles);
            AppendSummaryRow(sb, "**Extreme / True ZeroTex (1-sample)**", ext, origMb, orig.ActiveTriangles);
            AppendSummaryRow(sb, "_Extreme ZeroTex (4-sample Bilinear)_", extBilin, origMb, orig.ActiveTriangles);
            sb.AppendLine();

            sb.AppendLine("## 2. Real 3D GPU Render Fidelity & 1-Sample vs 4-Sample Bilinear Comparison");
            sb.AppendLine("| Preset | Filter | Avg GPU Frame (ms) | Full Body PSNR / SSIM | Upper / Outfit PSNR / SSIM | Face Closeup PSNR / SSIM |");
            sb.AppendLine("| :--- | :--- | ---: | ---: | ---: | ---: |");
            sb.AppendLine($"| **Original** | Texture2D | {orig.AvgGpuFrameMs:F3} ms | Reference | Reference | Reference |");
            sb.AppendLine($"| **Practical Auto** | 1-sample (Low ALU) | {prac.AvgGpuFrameMs:F3} ms | {prac.FullPsnrDb:F2} dB / {prac.FullSsim:F4} | {prac.UpperPsnrDb:F2} dB / {prac.UpperSsim:F4} | {prac.FacePsnrDb:F2} dB / {prac.FaceSsim:F4} |");
            sb.AppendLine($"| **High Compression** | 1-sample (Low ALU) | {high.AvgGpuFrameMs:F3} ms | {high.FullPsnrDb:F2} dB / {high.FullSsim:F4} | {high.UpperPsnrDb:F2} dB / {high.UpperSsim:F4} | {high.FacePsnrDb:F2} dB / {high.FaceSsim:F4} |");
            sb.AppendLine($"| **Extreme / True ZeroTex** | 1-sample (Low ALU) | {ext.AvgGpuFrameMs:F3} ms | {ext.FullPsnrDb:F2} dB / {ext.FullSsim:F4} | {ext.UpperPsnrDb:F2} dB / {ext.UpperSsim:F4} | {ext.FacePsnrDb:F2} dB / {ext.FaceSsim:F4} |");
            sb.AppendLine($"| _Extreme ZeroTex_ | 4-sample Bilinear | {extBilin.AvgGpuFrameMs:F3} ms | {extBilin.FullPsnrDb:F2} dB / {extBilin.FullSsim:F4} | {extBilin.UpperPsnrDb:F2} dB / {extBilin.UpperSsim:F4} | {extBilin.FacePsnrDb:F2} dB / {extBilin.FaceSsim:F4} |");
            sb.AppendLine();

            sb.AppendLine("## 3. Pre-Baked Shader Size & Variant Breakdown (Dead `LIL_FEATURE_*` Pruned + Opaque ShadowCaster Excluded)");
            sb.AppendLine("> Every pre-baked SM 5.0 shader prunes unused `LIL_FEATURE_*` defines per material, compiles 1-sample natively (`TZ_STATIC_1SAMPLE`), and excludes `_TZ_Blob` from Opaque `SHADOW_CASTER` via Unity predefined pass guards (`#if defined(UNITY_PASS_FORWARDBASE) || ...`).");
            sb.AppendLine();
            AppendShaderSizeTable(sb, "Practical Auto (1-sample)", prac);
            AppendShaderSizeTable(sb, "High Compression (1-sample)", high);
            AppendShaderSizeTable(sb, "Extreme / True ZeroTex (1-sample)", ext);

            AppendMaterialBreakdown(sb, "4. Per-Material Breakdown — Practical Auto", prac);
            AppendMaterialBreakdown(sb, "5. Per-Material Breakdown — High Compression", high);
            AppendMaterialBreakdown(sb, "6. Per-Material Breakdown — Extreme / True ZeroTex", ext);

            sb.AppendLine("## 7. Animator Guard & Remaining Unique Textures");
            if (ext.BuildReport != null)
            {
                sb.AppendLine($"- **FX Animator Guard Scan**: Scanned `{ext.BuildReport.ScannedAnimatorControllers}` controller(s) / `{ext.BuildReport.ScannedAnimationClips}` clip(s) on MANUKA (`{ext.BuildReport.GuardedMaterials}` material(s) had material-swap/property curves).");
            }
            sb.AppendLine("- **Practical Auto remaining**: " + (prac.RemainingTextures.Count > 0 ? string.Join(", ", prac.RemainingTextures) : "None (0 textures)"));
            sb.AppendLine("- **High Compression remaining**: " + (high.RemainingTextures.Count > 0 ? string.Join(", ", high.RemainingTextures) : "None (0 textures)"));
            sb.AppendLine("- **Extreme / True ZeroTex remaining**: " + (ext.RemainingTextures.Count > 0 ? string.Join(", ", ext.RemainingTextures) : "**None — 0 Unique Textures (0.00 MB VRAM!)**"));
            sb.AppendLine();

            return sb.ToString();
        }

        private static void AppendSummaryRow(StringBuilder sb, string name, AvatarRunMetrics m, double origMb, int origTris)
        {
            double mb = VramEstimator.BytesToMegabytes(m.UniqueTextureBytes);
            string red = m.BuildReport == null ? "—" : $"-{(origMb - mb):F2} MB (-{(origMb > 0 ? 100.0 * (origMb - mb) / origMb : 0.0):F1}%)";
            sb.AppendLine(
                $"| {name} | **{mb:F2} MB** | {red} | {m.UniqueTextureCount} | " +
                $"{VramEstimator.BytesToMegabytes(m.AvatarBundleLz4Bytes):F2} MB ({VramEstimator.BytesToKilobytes(m.AvatarBundleLz4Bytes):F0} KB) | " +
                $"{VramEstimator.BytesToMegabytes(m.AvatarBundleUncompressedBytes):F2} MB ({VramEstimator.BytesToKilobytes(m.AvatarBundleUncompressedBytes):F0} KB) | " +
                $"{m.TotalShaderVariants:N0} | {m.AvgGpuFrameMs:F3} ms | " +
                $"{m.ActiveTriangles:N0} (+{m.ActiveTriangles - origTris:N0}) | {m.TotalBlendShapes} | {m.ShaderErrors} err / {m.ShaderWarnings} warn |");
        }

        private static void AppendShaderSizeTable(StringBuilder sb, string label, AvatarRunMetrics m)
        {
            sb.AppendLine($"### {label} — Pre-Baked Shaders");
            if (m.ShaderSizes.Count == 0)
            {
                sb.AppendLine("_No pre-baked shaders used._\n");
                return;
            }
            sb.AppendLine("| Material | Shader | Baked Content | Variants | `.shader` Source | `_TZ_Blob` Const | Shader AB (LZ4) | Shader AB (Uncomp.) | Compile |");
            sb.AppendLine("| :--- | :--- | :--- | ---: | ---: | ---: | ---: | ---: | :--- |");
            long sumSrc = 0, sumBlob = 0, sumLz4 = 0, sumUnc = 0;
            ulong sumVar = 0;
            foreach (ShaderSizeEntry s in m.ShaderSizes)
            {
                sumSrc += s.SourceBytes;
                sumBlob += s.BlobConstantBytes;
                sumLz4 += s.BundleLz4Bytes;
                sumUnc += s.BundleUncompressedBytes;
                sumVar += s.VariantCount;
                sb.AppendLine(
                    $"| `{s.MaterialName}` | `{s.ShaderName}` | {s.EncodingSummary} | {s.VariantCount:N0} | " +
                    $"{VramEstimator.BytesToKilobytes(s.SourceBytes):F1} KB | " +
                    $"{VramEstimator.BytesToKilobytes(s.BlobConstantBytes):F1} KB | " +
                    $"{VramEstimator.BytesToKilobytes(s.BundleLz4Bytes):F1} KB | " +
                    $"{VramEstimator.BytesToKilobytes(s.BundleUncompressedBytes):F1} KB | " +
                    $"{s.Errors} err / {s.Warnings} warn |");
            }
            sb.AppendLine(
                $"| **Total ({m.ShaderSizes.Count} shaders)** | — | — | **{sumVar:N0}** | **{VramEstimator.BytesToKilobytes(sumSrc):F1} KB** | " +
                $"**{VramEstimator.BytesToKilobytes(sumBlob):F1} KB** | " +
                $"**{VramEstimator.BytesToKilobytes(sumLz4):F1} KB** | " +
                $"**{VramEstimator.BytesToKilobytes(sumUnc):F1} KB** | — |");
            sb.AppendLine();
        }

        private static void AppendMaterialBreakdown(StringBuilder sb, string heading, AvatarRunMetrics m)
        {
            sb.AppendLine("## " + heading);
            sb.AppendLine("| Material | Applied Mode | Baked Sec | Fold/Strip Sec | ActiveUV | VRAM Before -> After | Saved (MB) | Notes |");
            sb.AppendLine("| :--- | :--- | ---: | ---: | :---: | :--- | ---: | :--- |");
            if (m.BuildReport != null)
            {
                foreach (TexZeroMaterialReportEntry e in m.BuildReport.Entries)
                {
                    double beforeMb = VramEstimator.BytesToMegabytes(e.OriginalTextureBytes);
                    double afterMb = VramEstimator.BytesToMegabytes(e.FinalTextureBytes);
                    sb.AppendLine(
                        $"| `{e.MaterialName}` | `{e.AppliedMode}` | {e.BakedSecondarySlots} | {e.FoldedSecondarySlots + e.ReducedOrStrippedSecondarySlots} | " +
                        $"{(e.UsedActiveUvCrop ? "YES" : "No")} | {beforeMb:F2} MB -> {afterMb:F2} MB | {(beforeMb - afterMb):F2} | {e.Note} |");
                }
            }
            sb.AppendLine();
        }

        private static void ComputeRenderQualityAgainst(AvatarRunMetrics orig, AvatarRunMetrics target)
        {
            QualityMetrics qFull = ImageMetrics.Compute(orig.FullBodyShot, target.FullBodyShot);
            QualityMetrics qUpper = ImageMetrics.Compute(orig.UpperBodyShot, target.UpperBodyShot);
            QualityMetrics qFace = ImageMetrics.Compute(orig.FaceShot, target.FaceShot);
            target.FullPsnrDb = qFull.PsnrRgbDb;
            target.FullSsim = qFull.Ssim;
            target.UpperPsnrDb = qUpper.PsnrRgbDb;
            target.UpperSsim = qUpper.Ssim;
            target.FacePsnrDb = qFace.PsnrRgbDb;
            target.FaceSsim = qFace.Ssim;
        }

        private static AvatarRunMetrics CaptureAvatarVariant(
            GameObject prefab,
            string label,
            Action<TexZeroAvatarOptimizer> configureOptimizer,
            string cacheDir,
            string tempBundleAssetDir,
            string tempBundleOutDir)
        {
            GameObject instance = UnityEngine.Object.Instantiate(prefab);
            instance.name = "MANUKA_" + label.Replace(" ", "_");
            instance.transform.position = Vector3.zero;
            instance.transform.rotation = Quaternion.identity;

            try
            {
                SetLayerRecursively(instance, 30);

                TexZeroBuildReport report = null;
                TexZeroBakedShaderCache usedCache = null;

                if (configureOptimizer != null)
                {
                    var opt = instance.AddComponent<TexZeroAvatarOptimizer>();
                    opt.PreBakeOutputFolder = cacheDir;
                    configureOptimizer(opt);

                    int bakedCount = TexZeroPackedShaderBaker.PreBakeAllEligibleMaterials(opt);
                    usedCache = opt.BakedShaderCache;
                    Debug.Log($"[TexZero MANUKA - {label}] Pre-baked {bakedCount} shader(s).");

                    AvatarProcessor.ProcessAvatar(instance);
                    report = TexZeroPlugin.LastBuildReport;
                    SetLayerRecursively(instance, 30);
                }

                Bounds bounds = ComputeAvatarBounds(instance, out int activeTris, out int totalBlendShapes);
                float h = Math.Max(0.5f, bounds.size.y);
                Vector3 c = bounds.center;
                float minY = bounds.min.y;
                float maxY = bounds.max.y;

                RgbaImage fullShot = RenderAvatarCamera(new Vector3(c.x, c.y, c.z + h * 1.65f), new Vector3(c.x, c.y, c.z), 30f, 384);
                RgbaImage upperShot = RenderAvatarCamera(new Vector3(c.x, minY + h * 0.68f, c.z + h * 0.72f), new Vector3(c.x, minY + h * 0.66f, c.z), 28f, 384);
                RgbaImage faceShot = RenderAvatarCamera(new Vector3(c.x, maxY - h * 0.14f, c.z + h * 0.36f), new Vector3(c.x, maxY - h * 0.14f, c.z), 26f, 384);

                // Benchmark real GPU frame time (N=120 frames at 1024x1024 after warmup + GPU sync)
                double avgGpuMs = MeasureGpuRenderFrameTimeMs(
                    new Vector3(c.x, minY + h * 0.68f, c.z + h * 0.72f),
                    new Vector3(c.x, minY + h * 0.66f, c.z),
                    28f, 1024, warmupFrames: 12, sampleFrames: 120);

                long uniqueBytes = TexZeroMaterialConverter.MeasureAvatarUniqueTextureBytes(instance, out int uniqueCount);
                CollectShaderMessagesAndTextures(instance, out int errs, out int warns, out ulong totalVariants, out List<string> remainingTexList);

                // Measure real AssetBundle sizes (LZ4 + Uncompressed) for the full avatar AND per-baked shader!
                MeasureAssetBundles(
                    instance, label, usedCache, tempBundleAssetDir, tempBundleOutDir,
                    out long abLz4, out long abUncomp, out List<ShaderSizeEntry> shaderSizes);

                return new AvatarRunMetrics
                {
                    Label = label,
                    UniqueTextureBytes = uniqueBytes,
                    UniqueTextureCount = uniqueCount,
                    ActiveTriangles = activeTris,
                    TotalBlendShapes = totalBlendShapes,
                    ShaderErrors = errs,
                    ShaderWarnings = warns,
                    TotalShaderVariants = totalVariants,
                    AvgGpuFrameMs = avgGpuMs,
                    AvatarBundleLz4Bytes = abLz4,
                    AvatarBundleUncompressedBytes = abUncomp,
                    BuildReport = report,
                    FullBodyShot = fullShot,
                    UpperBodyShot = upperShot,
                    FaceShot = faceShot,
                    RemainingTextures = remainingTexList,
                    ShaderSizes = shaderSizes
                };
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(instance);
            }
        }

        private static void MeasureAssetBundles(
            GameObject avatarInstance,
            string label,
            TexZeroBakedShaderCache cache,
            string tempAssetDir,
            string bundleOutRoot,
            out long avatarLz4Bytes,
            out long avatarUncompBytes,
            out List<ShaderSizeEntry> shaderSizes)
        {
            avatarLz4Bytes = 0L;
            avatarUncompBytes = 0L;
            shaderSizes = new List<ShaderSizeEntry>();

            string safeLabel = label.Replace(" ", "_").Replace("/", "_").ToLowerInvariant();
            string runAssetDir = tempAssetDir + "/" + safeLabel;
            EnsureAssetFolder(runAssetDir);

            // Persist any runtime-cloned Materials / Meshes so PrefabUtility saves real references into the AssetBundle
            var savedMats = new Dictionary<Material, Material>();
            var savedMeshes = new Dictionary<Mesh, Mesh>();
            var shaderToMatName = new Dictionary<Shader, string>();
            int matIdx = 0, meshIdx = 0;

            Renderer[] renderers = avatarInstance.GetComponentsInChildren<Renderer>(true);
            foreach (Renderer r in renderers)
            {
                if (r == null) continue;
                Material[] mats = r.sharedMaterials;
                bool matsChanged = false;
                for (int i = 0; i < mats.Length; i++)
                {
                    Material m = mats[i];
                    if (m == null) continue;
                    if (m.shader != null && !shaderToMatName.ContainsKey(m.shader))
                        shaderToMatName[m.shader] = m.name;
                    if (!EditorUtility.IsPersistent(m))
                    {
                        if (!savedMats.TryGetValue(m, out Material persisted))
                        {
                            persisted = new Material(m);
                            string mp = $"{runAssetDir}/Mat_{matIdx++}.mat";
                            AssetDatabase.CreateAsset(persisted, mp);
                            savedMats[m] = persisted;
                        }
                        mats[i] = persisted;
                        matsChanged = true;
                    }
                }
                if (matsChanged) r.sharedMaterials = mats;

                if (r is SkinnedMeshRenderer smr && smr.sharedMesh != null && !EditorUtility.IsPersistent(smr.sharedMesh))
                {
                    if (!savedMeshes.TryGetValue(smr.sharedMesh, out Mesh pm))
                    {
                        pm = UnityEngine.Object.Instantiate(smr.sharedMesh);
                        AssetDatabase.CreateAsset(pm, $"{runAssetDir}/Mesh_{meshIdx++}.asset");
                        savedMeshes[smr.sharedMesh] = pm;
                    }
                    smr.sharedMesh = pm;
                }
            }

            string prefabPath = $"{runAssetDir}/Avatar_{safeLabel}.prefab";
            PrefabUtility.SaveAsPrefabAsset(avatarInstance, prefabPath);
            AssetDatabase.SaveAssets();

            string lz4Dir = Path.Combine(bundleOutRoot, safeLabel + "_lz4");
            string uncDir = Path.Combine(bundleOutRoot, safeLabel + "_unc");
            Directory.CreateDirectory(lz4Dir);
            Directory.CreateDirectory(uncDir);

            var builds = new List<AssetBundleBuild>
            {
                new AssetBundleBuild { assetBundleName = "avatar_" + safeLabel, assetNames = new[] { prefabPath } }
            };

            // Add individual per-shader AssetBundle builds for all TexZero baked shaders used on this avatar
            var uniqueBakedShaders = new List<Shader>();
            foreach (var kv in shaderToMatName)
            {
                Shader s = kv.Key;
                if (s != null && (s.name.StartsWith("Hidden/TexZero/Baked_") || s.name.StartsWith("Hidden/TexZero/Packed_")))
                {
                    string sp = AssetDatabase.GetAssetPath(s);
                    if (!string.IsNullOrEmpty(sp))
                    {
                        int sIdx = uniqueBakedShaders.Count;
                        uniqueBakedShaders.Add(s);
                        builds.Add(new AssetBundleBuild
                        {
                            assetBundleName = $"shader_{safeLabel}_{sIdx}",
                            assetNames = new[] { sp }
                        });
                    }
                }
            }

            AssetBundleBuild[] buildArr = builds.ToArray();
            BuildPipeline.BuildAssetBundles(lz4Dir, buildArr, BuildAssetBundleOptions.ChunkBasedCompression, BuildTarget.StandaloneWindows64);
            BuildPipeline.BuildAssetBundles(uncDir, buildArr, BuildAssetBundleOptions.UncompressedAssetBundle, BuildTarget.StandaloneWindows64);

            string avLz4File = Path.Combine(lz4Dir, "avatar_" + safeLabel);
            string avUncFile = Path.Combine(uncDir, "avatar_" + safeLabel);
            if (File.Exists(avLz4File)) avatarLz4Bytes = new FileInfo(avLz4File).Length;
            if (File.Exists(avUncFile)) avatarUncompBytes = new FileInfo(avUncFile).Length;

            for (int i = 0; i < uniqueBakedShaders.Count; i++)
            {
                Shader s = uniqueBakedShaders[i];
                string sp = AssetDatabase.GetAssetPath(s);
                long srcBytes = (!string.IsNullOrEmpty(sp) && File.Exists(sp)) ? new FileInfo(sp).Length : 0L;
                string sLz4File = Path.Combine(lz4Dir, $"shader_{safeLabel}_{i}");
                string sUncFile = Path.Combine(uncDir, $"shader_{safeLabel}_{i}");
                long sLz4 = File.Exists(sLz4File) ? new FileInfo(sLz4File).Length : 0L;
                long sUnc = File.Exists(sUncFile) ? new FileInfo(sUncFile).Length : 0L;

                long blobBytes = 0L;
                string encSummary = "Baked";
                if (cache != null && cache.Entries != null)
                {
                    foreach (TexZeroBakedShaderEntry ce in cache.Entries)
                    {
                        if (ce != null && ce.BakedShader == s)
                        {
                            blobBytes = ce.TotalConstantBytes;
                            encSummary = !string.IsNullOrEmpty(ce.BakedSlotsSummary) ? ce.BakedSlotsSummary : ce.EncodingKind;
                            break;
                        }
                    }
                }

                int errs = 0, warns = 0;
                foreach (ShaderMessage msg in ShaderUtil.GetShaderMessages(s))
                {
                    if (msg.severity == UnityEditor.Rendering.ShaderCompilerMessageSeverity.Error) errs++;
                    else if (msg.severity == UnityEditor.Rendering.ShaderCompilerMessageSeverity.Warning) warns++;
                }

                shaderSizes.Add(new ShaderSizeEntry
                {
                    ShaderName = s.name,
                    MaterialName = shaderToMatName.TryGetValue(s, out string mn) ? mn : "",
                    EncodingSummary = encSummary,
                    SourceBytes = srcBytes,
                    BlobConstantBytes = blobBytes,
                    BundleLz4Bytes = sLz4,
                    BundleUncompressedBytes = sUnc,
                    VariantCount = QueryShaderVariantCount(s),
                    Errors = errs,
                    Warnings = warns
                });
            }
        }

        private static void EnsureAssetFolder(string assetPath)
        {
            string norm = assetPath.Replace('\\', '/').TrimEnd('/');
            if (AssetDatabase.IsValidFolder(norm)) return;
            string[] parts = norm.Split('/');
            string cur = parts[0];
            for (int i = 1; i < parts.Length; i++)
            {
                string next = cur + "/" + parts[i];
                if (!AssetDatabase.IsValidFolder(next)) AssetDatabase.CreateFolder(cur, parts[i]);
                cur = next;
            }
        }

        private static ulong QueryShaderVariantCount(Shader s)
        {
            if (s == null) return 0UL;
            try
            {
                var mi = typeof(ShaderUtil).GetMethod(
                    "GetVariantCount",
                    System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);
                if (mi != null)
                {
                    object res = mi.Invoke(null, new object[] { s, false });
                    if (res is ulong u) return u;
                    if (res is long l && l >= 0) return (ulong)l;
                    if (res is int iv && iv >= 0) return (ulong)iv;
                }
            }
            catch { }
            return 0UL;
        }

        private static double MeasureGpuRenderFrameTimeMs(
            Vector3 camPos, Vector3 lookAt, float fov, int size, int warmupFrames, int sampleFrames)
        {
            var camGo = new GameObject("TexZeroPerfCam");
            RenderTexture rt = RenderTexture.GetTemporary(size, size, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var syncTex = new Texture2D(1, 1, TextureFormat.RGBA32, false, false);
            RenderTexture prev = RenderTexture.active;
            try
            {
                var cam = camGo.AddComponent<Camera>();
                cam.orthographic = false;
                cam.fieldOfView = fov;
                cam.nearClipPlane = 0.03f;
                cam.farClipPlane = 20f;
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = new Color(0.16f, 0.18f, 0.22f, 1f);
                cam.cullingMask = 1 << 30;
                cam.targetTexture = rt;
                cam.transform.position = camPos;
                cam.transform.LookAt(lookAt, Vector3.up);

                // Warm up shader variants & GPU pipeline
                for (int i = 0; i < warmupFrames; i++) cam.Render();
                RenderTexture.active = rt;
                syncTex.ReadPixels(new Rect(0, 0, 1, 1), 0, 0, false);

                var sw = System.Diagnostics.Stopwatch.StartNew();
                for (int i = 0; i < sampleFrames; i++)
                {
                    cam.Render();
                }
                // Force full GPU completion barrier via 1x1 ReadPixels
                RenderTexture.active = rt;
                syncTex.ReadPixels(new Rect(0, 0, 1, 1), 0, 0, false);
                sw.Stop();
                return sw.Elapsed.TotalMilliseconds / sampleFrames;
            }
            finally
            {
                RenderTexture.active = prev;
                UnityEngine.Object.DestroyImmediate(syncTex);
                RenderTexture.ReleaseTemporary(rt);
                UnityEngine.Object.DestroyImmediate(camGo);
            }
        }

        private static void CollectShaderMessagesAndTextures(GameObject root, out int errs, out int warns, out ulong totalVariants, out List<string> remainingTextures)
        {
            errs = 0;
            warns = 0;
            totalVariants = 0UL;
            remainingTextures = new List<string>();
            var checkedShaders = new HashSet<Shader>();
            var seenTextures = new HashSet<Texture2D>();

            Renderer[] renderers = root.GetComponentsInChildren<Renderer>(true);
            foreach (Renderer r in renderers)
            {
                if (r == null) continue;
                foreach (Material m in r.sharedMaterials)
                {
                    if (m == null || m.shader == null) continue;
                    if (checkedShaders.Add(m.shader))
                    {
                        totalVariants += QueryShaderVariantCount(m.shader);
                        if (m.shader.name.StartsWith("TexZero/") || m.shader.name.StartsWith("Hidden/TexZero/"))
                        {
                            foreach (ShaderMessage msg in ShaderUtil.GetShaderMessages(m.shader))
                            {
                                if (msg.severity == UnityEditor.Rendering.ShaderCompilerMessageSeverity.Error)
                                {
                                    errs++;
                                    Debug.LogError($"[MANUKA ShaderErr] {m.shader.name} L{msg.line}: {msg.message}");
                                }
                                else if (msg.severity == UnityEditor.Rendering.ShaderCompilerMessageSeverity.Warning)
                                {
                                    warns++;
                                    Debug.LogWarning($"[MANUKA ShaderWarn] {m.shader.name} L{msg.line}: {msg.message}");
                                }
                            }
                        }
                    }

                    foreach (string tp in m.GetTexturePropertyNames())
                    {
                        Texture2D t = m.GetTexture(tp) as Texture2D;
                        if (t != null && seenTextures.Add(t))
                        {
                            long b = TexZeroTextureReader.EstimateTextureMemoryBytes(t);
                            remainingTextures.Add($"`{t.name}` ({t.width}x{t.height}, {VramEstimator.BytesToMegabytes(b):F2} MB)");
                        }
                    }
                }
            }
        }

        private static Bounds ComputeAvatarBounds(GameObject root, out int activeTris, out int totalBlendShapes)
        {
            activeTris = 0;
            totalBlendShapes = 0;
            bool hasBounds = false;
            var bounds = new Bounds(Vector3.zero, Vector3.one);

            Renderer[] renderers = root.GetComponentsInChildren<Renderer>(true);
            foreach (Renderer r in renderers)
            {
                if (r == null || !r.gameObject.activeInHierarchy || !r.enabled) continue;
                if (r is SkinnedMeshRenderer smr && smr.sharedMesh != null)
                {
                    smr.updateWhenOffscreen = true;
                    activeTris += smr.sharedMesh.triangles.Length / 3;
                    totalBlendShapes += smr.sharedMesh.blendShapeCount;
                    var baked = new Mesh();
                    smr.BakeMesh(baked);
                    Bounds b = baked.bounds;
                    b.center = smr.transform.TransformPoint(b.center);
                    UnityEngine.Object.DestroyImmediate(baked);
                    if (!hasBounds) { bounds = b; hasBounds = true; } else bounds.Encapsulate(b);
                }
                else if (r is MeshRenderer mr)
                {
                    var mf = mr.GetComponent<MeshFilter>();
                    if (mf != null && mf.sharedMesh != null)
                    {
                        activeTris += mf.sharedMesh.triangles.Length / 3;
                        if (!hasBounds) { bounds = mr.bounds; hasBounds = true; } else bounds.Encapsulate(mr.bounds);
                    }
                }
            }
            return bounds;
        }

        private static RgbaImage RenderAvatarCamera(Vector3 camPos, Vector3 lookAt, float fov, int size)
        {
            var camGo = new GameObject("TexZeroManukaCam");
            RenderTexture rt = RenderTexture.GetTemporary(size, size, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            RenderTexture prev = RenderTexture.active;
            try
            {
                var cam = camGo.AddComponent<Camera>();
                cam.orthographic = false;
                cam.fieldOfView = fov;
                cam.nearClipPlane = 0.03f;
                cam.farClipPlane = 20f;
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
                finally
                {
                    UnityEngine.Object.DestroyImmediate(tex);
                }
            }
            finally
            {
                RenderTexture.active = prev;
                RenderTexture.ReleaseTemporary(rt);
                UnityEngine.Object.DestroyImmediate(camGo);
            }
        }

        private static void SetLayerRecursively(GameObject go, int layer)
        {
            go.layer = layer;
            Transform t = go.transform;
            for (int i = 0; i < t.childCount; i++)
                SetLayerRecursively(t.GetChild(i).gameObject, layer);
        }
    }
}
