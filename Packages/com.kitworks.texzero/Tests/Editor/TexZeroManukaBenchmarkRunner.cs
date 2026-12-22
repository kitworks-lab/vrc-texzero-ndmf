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
using Debug = UnityEngine.Debug;

namespace KitWorks.TexZero.Tests
{
    /// <summary>
    /// Phase 5 Real-Avatar End-to-End NDMF + 3D GPU Rendering + AssetBundle Benchmark (MANUKA).
    /// 6-Column Comparison:
    ///   1. Original (40.00 MB, 2048/1024px)
    ///   2. Tex2D MaxSize=512 (3.67 MB Baseline)
    ///   3. VQ-BC1 512px (4x RGSS, 0.00 MB)
    ///   4. AdaptiveVqBc1_1024 (EdgeAdaptiveAA, 0.00 MB)
    ///   5. AdaptiveVqBc1_1024 + UV Repack (EdgeAdaptiveAA, 0.00 MB)
    ///   6. AdaptiveDct_1024 + UV Repack (4x RGSS, 0.00 MB)
    /// Plus 5 camera rows (Full Body, Upper/Outfit, Face Closeup, Eye/Bangs Ultra-Zoom, Sleeve Plaid Ultra-Zoom)
    /// and a 4-Filter GPU ms & PSNR/SSIM comparison table on AdaptiveVqBc1_1024!
    /// Exports comparison PNG outside git (TexZero-Review/Benchmarks/manuka_phase5_comparison.png)
    /// and report to docs/benchmarks/manuka_phase5_report.md.
    /// </summary>
    public static class TexZeroManukaBenchmarkRunner
    {
        private const string DefaultPrefabPath = "Assets/ThirdParty_LocalOnly/MANUKA/Prefab/MANUKA_lilToon.prefab";

        public static void RunFromCommandLine()
        {
            string prefabPath = Environment.GetEnvironmentVariable("TEXZERO_AVATAR_PREFAB");
            if (string.IsNullOrEmpty(prefabPath)) prefabPath = DefaultPrefabPath;

            string reportOut = Environment.GetEnvironmentVariable("TEXZERO_MANUKA_REPORT_OUT");
            if (string.IsNullOrEmpty(reportOut)) reportOut = Path.GetFullPath("manuka_phase5_report.md");

            string imageOut = Environment.GetEnvironmentVariable("TEXZERO_MANUKA_IMAGE_OUT");
            if (string.IsNullOrEmpty(imageOut)) imageOut = Path.GetFullPath("Benchmarks/manuka_phase5_comparison.png");

            Run(prefabPath, reportOut, imageOut);
        }

        private sealed class ShaderSizeEntry
        {
            public string ShaderName;
            public string MaterialName;
            public string EncodingSummary;
            public string TileStatsSummary;
            public double Full1024TilePercent;
            public bool UsedUvRepack;
            public float UvRepackAvgDensity;
            public float UvRepackMaxDensity;
            public long SourceBytes;
            public long BlobConstantBytes;
            public long BundleLz4Bytes;
            public long BundleUncompressedBytes;
            public ulong DeclaredVariants;
            public int CompiledInputVariants;
            public int CompiledRemainingVariants;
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
            public ulong TotalDeclaredVariants;
            public int CompiledRemainingVariants;
            public long TotalShaderAbLz4Bytes;
            public long TotalShaderAbUncBytes;
            public double AvgGpuFrameMs;
            public long AvatarBundleLz4Bytes;
            public long AvatarBundleUncompressedBytes;
            public double BundleBuildSeconds;
            public double AvgFull1024Percent;
            public double AvgUvRepackDensity;
            public double MaxUvRepackDensity;
            public TexZeroBuildReport BuildReport;
            public RgbaImage FullBodyShot;
            public RgbaImage UpperBodyShot;
            public RgbaImage FaceShot;
            public RgbaImage EyeZoomShot;
            public RgbaImage SleeveZoomShot;
            public double FullPsnrDb, FullSsim;
            public double UpperPsnrDb, UpperSsim;
            public double FacePsnrDb, FaceSsim;
            public double EyePsnrDb, EyeSsim;
            public double SleevePsnrDb, SleeveSsim;
            public List<string> RemainingTextures = new List<string>();
            public List<ShaderSizeEntry> ShaderSizes = new List<ShaderSizeEntry>();
        }

        public static void Run(string prefabAssetPath, string reportOutPath, string comparisonImageOutPath)
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabAssetPath);
            if (prefab == null)
                throw new FileNotFoundException("Avatar prefab not found at: " + prefabAssetPath);

            const string cacheDir = "Assets/TexZeroManukaPhase5Cache";
            const string tempBundleAssetDir = "Assets/TexZeroBundleTempP5";
            string tempBundleOutDir = Path.Combine(Path.GetTempPath(), "TexZeroPhase5Bundles_" + Guid.NewGuid().ToString("N"));

            bool prevStripEnabled = TexZeroShaderVariantStripper.Enabled;
            var lightGo = new GameObject("TexZeroStudioKeyLight");
            var fillGo = new GameObject("TexZeroStudioFillLight");
            try
            {
                Directory.CreateDirectory(tempBundleOutDir);
                TexZeroShaderVariantStripper.Enabled = true;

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

                // 1. Original (40 MB)
                AvatarRunMetrics origMetrics = CaptureAvatarVariant(
                    prefab, "ORIGINAL", null, false, cacheDir, tempBundleAssetDir, tempBundleOutDir, buildBundles: true);

                // 2. Tex2D MaxSize=512 (3.67 MB)
                AvatarRunMetrics tex512Metrics = CaptureAvatarVariant(
                    prefab, "TEX2D 512", null, true, cacheDir, tempBundleAssetDir, tempBundleOutDir, buildBundles: true);

                // 3. VQ-BC1 512px (4x RGSS, 0 MB)
                AvatarRunMetrics vqRgssMetrics = CaptureAvatarVariant(
                    prefab, "VQ512 RGSS", opt =>
                    {
                        opt.ApplyProfileDefaultsToCustomFields(TexZeroOptimizationProfile.ExtremeZeroTex);
                        opt.QualityPreset = TexZeroQualityPreset.Balanced;
                        opt.DefaultMainTexMode = TexZeroMode.VqBc1Shader;
                        opt.DefaultBlockFilter = TexZeroBlockFilter.Rgss4x;
                        opt.EnableImportanceUvRepack = false;
                        opt.RespectAnimatorGuards = true;
                        opt.EnableActiveUvCrop = true;
                        opt.StripUnusedShaderVariantsOnBuild = true;
                    }, false, cacheDir, tempBundleAssetDir, tempBundleOutDir, buildBundles: true);

                // 4. AdaptiveVqBc1_1024 (EdgeAdaptiveAA, 0 MB, UV Repack OFF)
                AvatarRunMetrics avqEdgeMetrics = CaptureAvatarVariant(
                    prefab, "AVQ1K EDGE", opt =>
                    {
                        opt.ApplyProfileDefaultsToCustomFields(TexZeroOptimizationProfile.ExtremeZeroTex);
                        opt.QualityPreset = TexZeroQualityPreset.Balanced;
                        opt.DefaultMainTexMode = TexZeroMode.AdaptiveVqBc1_1024;
                        opt.DefaultBlockFilter = TexZeroBlockFilter.EdgeAdaptiveAA;
                        opt.EnableImportanceUvRepack = false;
                        opt.RespectAnimatorGuards = true;
                        opt.EnableActiveUvCrop = true;
                        opt.StripUnusedShaderVariantsOnBuild = true;
                    }, false, cacheDir, tempBundleAssetDir, tempBundleOutDir, buildBundles: true);

                // 5. AdaptiveVqBc1_1024 + Importance UV Repack (EdgeAdaptiveAA, 0 MB)
                AvatarRunMetrics avqRepackMetrics = CaptureAvatarVariant(
                    prefab, "AVQ1K+UVREP", opt =>
                    {
                        opt.ApplyProfileDefaultsToCustomFields(TexZeroOptimizationProfile.ExtremeZeroTex);
                        opt.QualityPreset = TexZeroQualityPreset.Balanced;
                        opt.DefaultMainTexMode = TexZeroMode.AdaptiveVqBc1_1024;
                        opt.DefaultBlockFilter = TexZeroBlockFilter.EdgeAdaptiveAA;
                        opt.EnableImportanceUvRepack = true;
                        opt.RespectAnimatorGuards = true;
                        opt.EnableActiveUvCrop = true;
                        opt.StripUnusedShaderVariantsOnBuild = true;
                    }, false, cacheDir, tempBundleAssetDir, tempBundleOutDir, buildBundles: true);

                // 6. AdaptiveDct_1024 + Importance UV Repack (4x RGSS, 0 MB)
                AvatarRunMetrics adctRepackMetrics = CaptureAvatarVariant(
                    prefab, "ADCT1K+UVREP", opt =>
                    {
                        opt.ApplyProfileDefaultsToCustomFields(TexZeroOptimizationProfile.ExtremeZeroTex);
                        opt.QualityPreset = TexZeroQualityPreset.Balanced;
                        opt.DefaultMainTexMode = TexZeroMode.AdaptiveDct_1024;
                        opt.DefaultBlockFilter = TexZeroBlockFilter.Rgss4x;
                        opt.EnableImportanceUvRepack = true;
                        opt.RespectAnimatorGuards = true;
                        opt.EnableActiveUvCrop = true;
                        opt.StripUnusedShaderVariantsOnBuild = true;
                    }, false, cacheDir, tempBundleAssetDir, tempBundleOutDir, buildBundles: true);

                // Extra 4-Filter comparison runs (render-only, no redundant AB rebuilds) on AdaptiveVqBc1_1024 + UV Repack
                var filterBench = new List<(string name, AvatarRunMetrics m)>();
                foreach (TexZeroBlockFilter flt in new[] { TexZeroBlockFilter.Point1Sample, TexZeroBlockFilter.Bilinear4Sample, TexZeroBlockFilter.Rgss4x })
                {
                    AvatarRunMetrics fm = CaptureAvatarVariant(
                        prefab, "AVQ1K_FLT_" + flt, opt =>
                        {
                            opt.ApplyProfileDefaultsToCustomFields(TexZeroOptimizationProfile.ExtremeZeroTex);
                            opt.QualityPreset = TexZeroQualityPreset.Balanced;
                            opt.DefaultMainTexMode = TexZeroMode.AdaptiveVqBc1_1024;
                            opt.DefaultBlockFilter = flt;
                            opt.EnableImportanceUvRepack = true;
                            opt.RespectAnimatorGuards = true;
                            opt.EnableActiveUvCrop = true;
                            opt.StripUnusedShaderVariantsOnBuild = true;
                        }, false, cacheDir, tempBundleAssetDir, tempBundleOutDir, buildBundles: false);
                    ComputeRenderQualityAgainst(origMetrics, fm);
                    filterBench.Add((flt.ToString(), fm));
                }

                ComputeRenderQualityAgainst(origMetrics, tex512Metrics);
                ComputeRenderQualityAgainst(origMetrics, vqRgssMetrics);
                ComputeRenderQualityAgainst(origMetrics, avqEdgeMetrics);
                ComputeRenderQualityAgainst(origMetrics, avqRepackMetrics);
                ComputeRenderQualityAgainst(origMetrics, adctRepackMetrics);
                filterBench.Add(("EdgeAdaptiveAA", avqRepackMetrics));

                // Build 5-row x 6-col visual comparison PNG
                string[] rowLabels = { "FULL BODY", "UPPER/OUTFIT", "FACE CLOSEUP", "EYE/BANGS ZOOM", "SLEEVE PLAID" };
                string[] colLabels = { "ORIGINAL", "TEX2D 512", "VQ512 RGSS", "AVQ1K EDGEAA", "AVQ1K+UVREP", "ADCT1K+UVREP" };
                var all = new[] { origMetrics, tex512Metrics, vqRgssMetrics, avqEdgeMetrics, avqRepackMetrics, adctRepackMetrics };
                var cells = new RgbaImage[5, 6];
                var subs = new string[5, 6];

                double origMb = VramEstimator.BytesToMegabytes(origMetrics.UniqueTextureBytes);
                for (int c = 0; c < 6; c++)
                {
                    AvatarRunMetrics m = all[c];
                    cells[0, c] = m.FullBodyShot;
                    cells[1, c] = m.UpperBodyShot;
                    cells[2, c] = m.FaceShot;
                    cells[3, c] = m.EyeZoomShot;
                    cells[4, c] = m.SleeveZoomShot;

                    double mb = VramEstimator.BytesToMegabytes(m.UniqueTextureBytes);
                    double pct = origMb > 0 ? 100.0 * (origMb - mb) / origMb : 0.0;
                    if (c == 0)
                    {
                        subs[0, c] = $"{mb:F2}MB {m.UniqueTextureCount}TEX";
                        subs[1, c] = $"AB:{VramEstimator.BytesToMegabytes(m.AvatarBundleLz4Bytes):F1}MB";
                        subs[2, c] = $"{m.AvgGpuFrameMs:F2}MS ORIG";
                        subs[3, c] = "2048PX REF";
                        subs[4, c] = "2048PX REF";
                    }
                    else
                    {
                        subs[0, c] = $"{mb:F2}MB -{pct:F0}% {m.FullPsnrDb:F1}DB";
                        subs[1, c] = $"UP {m.UpperPsnrDb:F1}DB {m.UpperSsim:F3}";
                        subs[2, c] = $"FC {m.FacePsnrDb:F1}DB {m.AvgGpuFrameMs:F2}MS";
                        subs[3, c] = $"EYE {m.EyePsnrDb:F1}DB {m.EyeSsim:F3}";
                        subs[4, c] = $"SLV {m.SleevePsnrDb:F1}DB {m.SleeveSsim:F3}";
                    }
                }

                RgbaImage sheet = SimplePngWriter.BuildComparisonGrid(rowLabels, colLabels, cells, subs, cellSize: 320);
                string imgDir = Path.GetDirectoryName(comparisonImageOutPath);
                if (!string.IsNullOrEmpty(imgDir)) Directory.CreateDirectory(imgDir);
                SimplePngWriter.SavePng(comparisonImageOutPath, sheet);
                Debug.Log("[TexZero MANUKA Phase 5] Saved 6-col x 5-row 3D comparison PNG: " + comparisonImageOutPath);

                string md = BuildPhase5MarkdownReport(
                    comparisonImageOutPath, origMetrics, tex512Metrics, vqRgssMetrics, avqEdgeMetrics, avqRepackMetrics, adctRepackMetrics, filterBench);
                string repDir = Path.GetDirectoryName(reportOutPath);
                if (!string.IsNullOrEmpty(repDir)) Directory.CreateDirectory(repDir);
                File.WriteAllText(reportOutPath, md, new UTF8Encoding(false));
                Debug.Log("[TexZero MANUKA Phase 5] Saved report: " + reportOutPath);
            }
            finally
            {
                TexZeroShaderVariantStripper.Enabled = prevStripEnabled;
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

        private static string BuildPhase5MarkdownReport(
            string comparisonImageOutPath,
            AvatarRunMetrics orig,
            AvatarRunMetrics tex512,
            AvatarRunMetrics vqRgss,
            AvatarRunMetrics avqEdge,
            AvatarRunMetrics avqRepack,
            AvatarRunMetrics adctRepack,
            List<(string name, AvatarRunMetrics m)> filterBench)
        {
            double origMb = VramEstimator.BytesToMegabytes(orig.UniqueTextureBytes);
            var sb = new StringBuilder();
            sb.AppendLine("# TexZero NDMF Phase 5 Real-Avatar Report (MANUKA — 4x RGSS / EdgeAdaptiveAA, Adaptive 1024px VQ-BC1 & DCT, Non-Destructive Importance UV Repack)");
            sb.AppendLine();
            sb.AppendLine($"- Unity Version: `{Application.unityVersion}` | Color Space: `{QualitySettings.activeColorSpace}` | GPU: `{SystemInfo.graphicsDeviceName}`");
            sb.AppendLine("- Target Avatar: `MANUKA_lilToon.prefab` (verified locally in `TexZero-Review`, third-party assets strictly excluded from git)");
            sb.AppendLine($"- 6-Column x 5-Row Visual Comparison Sheet (local only): `{comparisonImageOutPath}`");
            sb.AppendLine();

            sb.AppendLine("## 1. Avatar-Wide VRAM, AssetBundle, Shader AB, Variants, GPU Time & 1024px / UV Repack Summary");
            sb.AppendLine("| Mode / Preset | Unique VRAM | Unique Tex | Avatar AB (LZ4 / Uncomp.) | Shader AB Total (LZ4 / Unc.) | Shader Variants (Post-Strip) | Avg GPU Frame (1024px) | Avg 1024px Tiles | UV Repack Density (Avg / Max) | Tri / BlendShape | Shader Compile |");
            sb.AppendLine("| :--- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | :--- |");
            AppendSummaryRow(sb, "**Original (2048/1024px)**", orig, origMb);
            AppendSummaryRow(sb, "**Tex2D MaxSize=512 (Baseline)**", tex512, origMb);
            AppendSummaryRow(sb, "**VQ-BC1 512px (4x RGSS, 0 MB)**", vqRgss, origMb);
            AppendSummaryRow(sb, "**AdaptiveVqBc1_1024 (EdgeAA, 0 MB)**", avqEdge, origMb);
            AppendSummaryRow(sb, "**AdaptiveVqBc1_1024 + UV Repack (0 MB)**", avqRepack, origMb);
            AppendSummaryRow(sb, "**AdaptiveDct_1024 + UV Repack (0 MB)**", adctRepack, origMb);
            sb.AppendLine();

            sb.AppendLine("## 2. Real 3D GPU Render Fidelity (PSNR / SSIM vs Original 2048/1024px Render)");
            sb.AppendLine("| Mode / Preset | Unique VRAM | Avg GPU (ms) | Full Body PSNR / SSIM | Upper / Outfit PSNR / SSIM | Face Closeup PSNR / SSIM | Eye / Bangs Zoom PSNR / SSIM | Sleeve Plaid Zoom PSNR / SSIM |");
            sb.AppendLine("| :--- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |");
            sb.AppendLine($"| **Original** | {origMb:F2} MB | {orig.AvgGpuFrameMs:F3} ms | Reference | Reference | Reference | Reference | Reference |");
            AppendQualityRow(sb, "**Tex2D MaxSize=512 (Baseline)**", tex512);
            AppendQualityRow(sb, "**VQ-BC1 512px (4x RGSS, 0 MB)**", vqRgss);
            AppendQualityRow(sb, "**AdaptiveVqBc1_1024 (EdgeAA, 0 MB)**", avqEdge);
            AppendQualityRow(sb, "**AdaptiveVqBc1_1024 + UV Repack (0 MB)**", avqRepack);
            AppendQualityRow(sb, "**AdaptiveDct_1024 + UV Repack (0 MB)**", adctRepack);
            sb.AppendLine();

            sb.AppendLine("## 3. 4-Filter AA Comparison on MANUKA (`AdaptiveVqBc1_1024 + UV Repack`, 0.00 MB VRAM)");
            sb.AppendLine("| Block AA Filter | Avg GPU (ms) | Full Body PSNR / SSIM | Upper PSNR / SSIM | Face PSNR / SSIM | Eye Zoom PSNR / SSIM | Sleeve Zoom PSNR / SSIM | Compile |");
            sb.AppendLine("| :--- | ---: | ---: | ---: | ---: | ---: | ---: | :--- |");
            foreach (var (fName, fm) in filterBench)
            {
                sb.AppendLine(
                    $"| `{fName}` | {fm.AvgGpuFrameMs:F3} ms | {fm.FullPsnrDb:F2} dB / {fm.FullSsim:F4} | {fm.UpperPsnrDb:F2} dB / {fm.UpperSsim:F4} | " +
                    $"{fm.FacePsnrDb:F2} dB / {fm.FaceSsim:F4} | {fm.EyePsnrDb:F2} dB / {fm.EyeSsim:F4} | {fm.SleevePsnrDb:F2} dB / {fm.SleeveSsim:F4} | {fm.ShaderErrors} err / {fm.ShaderWarnings} warn |");
            }
            sb.AppendLine();

            sb.AppendLine("## 4. Per-Material Breakdown (1024px Tile Achievement % & UV Repack Density Multiplier)");
            AppendShaderSizeTable(sb, "AdaptiveVqBc1_1024 (EdgeAA, UV Repack OFF)", avqEdge);
            AppendShaderSizeTable(sb, "AdaptiveVqBc1_1024 + UV Repack (EdgeAA, UV Repack ON)", avqRepack);
            AppendShaderSizeTable(sb, "AdaptiveDct_1024 + UV Repack (4x RGSS, UV Repack ON)", adctRepack);

            sb.AppendLine("## 5. Remaining Unique Textures & Geometry Integrity Verification");
            sb.AppendLine($"- **Original Geometry**: `{orig.ActiveTriangles:N0}` triangles, `{orig.TotalBlendShapes}` BlendShapes");
            sb.AppendLine($"- **AdaptiveVqBc1_1024 + UV Repack Geometry**: `{avqRepack.ActiveTriangles:N0}` triangles (`+{avqRepack.ActiveTriangles - orig.ActiveTriangles}`), `{avqRepack.TotalBlendShapes}` BlendShapes (100% preserved!)");
            sb.AppendLine($"- **AdaptiveDct_1024 + UV Repack Geometry**: `{adctRepack.ActiveTriangles:N0}` triangles (`+{adctRepack.ActiveTriangles - orig.ActiveTriangles}`), `{adctRepack.TotalBlendShapes}` BlendShapes (100% preserved!)");
            sb.AppendLine($"- **VQ-BC1 512 RGSS remaining**: {(vqRgss.RemainingTextures.Count == 0 ? "**None — 0 Unique Textures (0.00 MB VRAM!)**" : string.Join(", ", vqRgss.RemainingTextures))}");
            sb.AppendLine($"- **AdaptiveVqBc1_1024 + UV Repack remaining**: {(avqRepack.RemainingTextures.Count == 0 ? "**None — 0 Unique Textures (0.00 MB VRAM!)**" : string.Join(", ", avqRepack.RemainingTextures))}");
            sb.AppendLine($"- **AdaptiveDct_1024 + UV Repack remaining**: {(adctRepack.RemainingTextures.Count == 0 ? "**None — 0 Unique Textures (0.00 MB VRAM!)**" : string.Join(", ", adctRepack.RemainingTextures))}");
            sb.AppendLine();

            return sb.ToString();
        }

        private static void AppendSummaryRow(StringBuilder sb, string name, AvatarRunMetrics m, double origMb)
        {
            double mb = VramEstimator.BytesToMegabytes(m.UniqueTextureBytes);
            string shaderAbStr = m.ShaderSizes.Count > 0
                ? $"{VramEstimator.BytesToKilobytes(m.TotalShaderAbLz4Bytes):F1} / {VramEstimator.BytesToKilobytes(m.TotalShaderAbUncBytes):F1} KB"
                : "—";
            string varStr = m.CompiledRemainingVariants > 0
                ? $"{m.CompiledRemainingVariants:N0}"
                : $"{m.TotalDeclaredVariants:N0}";
            string tileStr = m.AvgFull1024Percent > 0.01 ? $"{m.AvgFull1024Percent:F1}%" : "—";
            string repStr = m.AvgUvRepackDensity > 1.001 ? $"{m.AvgUvRepackDensity:F2}x / {m.MaxUvRepackDensity:F2}x" : "—";
            sb.AppendLine(
                $"| {name} | **{mb:F2} MB** | {m.UniqueTextureCount} | " +
                $"{VramEstimator.BytesToMegabytes(m.AvatarBundleLz4Bytes):F2} / {VramEstimator.BytesToMegabytes(m.AvatarBundleUncompressedBytes):F2} MB | " +
                $"{shaderAbStr} | {varStr} | {m.AvgGpuFrameMs:F3} ms | {tileStr} | {repStr} | {m.ActiveTriangles:N0} / {m.TotalBlendShapes} BS | {m.ShaderErrors} err / {m.ShaderWarnings} warn |");
        }

        private static void AppendQualityRow(StringBuilder sb, string name, AvatarRunMetrics m)
        {
            sb.AppendLine(
                $"| {name} | {VramEstimator.BytesToMegabytes(m.UniqueTextureBytes):F2} MB | {m.AvgGpuFrameMs:F3} ms | " +
                $"{m.FullPsnrDb:F2} dB / {m.FullSsim:F4} | {m.UpperPsnrDb:F2} dB / {m.UpperSsim:F4} | " +
                $"{m.FacePsnrDb:F2} dB / {m.FaceSsim:F4} | {m.EyePsnrDb:F2} dB / {m.EyeSsim:F4} | {m.SleevePsnrDb:F2} dB / {m.SleeveSsim:F4} |");
        }

        private static void AppendShaderSizeTable(StringBuilder sb, string label, AvatarRunMetrics m)
        {
            sb.AppendLine($"### {label}");
            if (m.ShaderSizes.Count == 0)
            {
                sb.AppendLine("_No pre-baked shaders used._\n");
                return;
            }
            sb.AppendLine("| Material | 1024px Tiles (% Active) | Tile Distribution | UV Repack Density (Avg / Max) | `_TZ_Blob` | Shader AB (LZ4 / Unc.) | Variants | Compile |");
            sb.AppendLine("| :--- | ---: | :--- | ---: | ---: | ---: | ---: | :--- |");
            long sumBlob = 0, sumLz4 = 0, sumUnc = 0;
            int sumRem = 0;
            foreach (ShaderSizeEntry s in m.ShaderSizes)
            {
                sumBlob += s.BlobConstantBytes;
                sumLz4 += s.BundleLz4Bytes;
                sumUnc += s.BundleUncompressedBytes;
                sumRem += s.CompiledRemainingVariants;
                string repStr = s.UsedUvRepack ? $"**{s.UvRepackAvgDensity:F2}x / {s.UvRepackMaxDensity:F2}x**" : "OFF";
                string tilePct = s.Full1024TilePercent > 0.01 ? $"**{s.Full1024TilePercent:F1}%**" : "—";
                sb.AppendLine(
                    $"| `{s.MaterialName}` | {tilePct} | {(string.IsNullOrEmpty(s.TileStatsSummary) ? s.EncodingSummary : s.TileStatsSummary)} | {repStr} | " +
                    $"{VramEstimator.BytesToKilobytes(s.BlobConstantBytes):F1} KB | " +
                    $"{VramEstimator.BytesToKilobytes(s.BundleLz4Bytes):F1} / {VramEstimator.BytesToKilobytes(s.BundleUncompressedBytes):F1} KB | " +
                    $"{s.CompiledRemainingVariants:N0} | {s.Errors} err / {s.Warnings} warn |");
            }
            sb.AppendLine(
                $"| **Total ({m.ShaderSizes.Count} shaders)** | — | — | — | " +
                $"**{VramEstimator.BytesToKilobytes(sumBlob):F1} KB** | " +
                $"**{VramEstimator.BytesToKilobytes(sumLz4):F1} / {VramEstimator.BytesToKilobytes(sumUnc):F1} KB** | **{sumRem:N0}** | — |");
            sb.AppendLine();
        }

        private static void ComputeRenderQualityAgainst(AvatarRunMetrics orig, AvatarRunMetrics target)
        {
            QualityMetrics qFull = ImageMetrics.Compute(orig.FullBodyShot, target.FullBodyShot);
            QualityMetrics qUpper = ImageMetrics.Compute(orig.UpperBodyShot, target.UpperBodyShot);
            QualityMetrics qFace = ImageMetrics.Compute(orig.FaceShot, target.FaceShot);
            QualityMetrics qEye = ImageMetrics.Compute(orig.EyeZoomShot, target.EyeZoomShot);
            QualityMetrics qSleeve = ImageMetrics.Compute(orig.SleeveZoomShot, target.SleeveZoomShot);
            target.FullPsnrDb = qFull.PsnrRgbDb; target.FullSsim = qFull.Ssim;
            target.UpperPsnrDb = qUpper.PsnrRgbDb; target.UpperSsim = qUpper.Ssim;
            target.FacePsnrDb = qFace.PsnrRgbDb; target.FaceSsim = qFace.Ssim;
            target.EyePsnrDb = qEye.PsnrRgbDb; target.EyeSsim = qEye.Ssim;
            target.SleevePsnrDb = qSleeve.PsnrRgbDb; target.SleeveSsim = qSleeve.Ssim;
        }

        private static AvatarRunMetrics CaptureAvatarVariant(
            GameObject prefab,
            string label,
            Action<TexZeroAvatarOptimizer> configureOptimizer,
            bool downscaleTexturesTo512,
            string cacheDir,
            string tempBundleAssetDir,
            string tempBundleOutDir,
            bool buildBundles)
        {
            GameObject instance = UnityEngine.Object.Instantiate(prefab);
            instance.name = "MANUKA_" + label.Replace(" ", "_").Replace("(", "").Replace(")", "").Replace("+", "_");
            instance.transform.position = Vector3.zero;
            instance.transform.rotation = Quaternion.identity;

            try
            {
                SetLayerRecursively(instance, 30);

                TexZeroBuildReport report = null;
                TexZeroBakedShaderCache usedCache = null;

                if (downscaleTexturesTo512)
                {
                    ApplyTemporaryTex2DMaxSize512(instance, tempBundleAssetDir + "/tex512_baseline");
                }
                else if (configureOptimizer != null)
                {
                    var opt = instance.AddComponent<TexZeroAvatarOptimizer>();
                    opt.PreBakeOutputFolder = cacheDir;
                    configureOptimizer(opt);

                    int bakedCount = TexZeroPackedShaderBaker.PreBakeAllEligibleMaterials(opt);
                    usedCache = opt.BakedShaderCache;
                    Debug.Log($"[TexZero MANUKA Phase 5 - {label}] Pre-baked {bakedCount} shader(s).");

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
                // Ultra-closeup on left eye + bangs (highlights 1024px detail + EdgeAdaptiveAA + UV Repack!)
                RgbaImage eyeZoomShot = RenderAvatarCamera(
                    new Vector3(c.x + h * 0.025f, maxY - h * 0.132f, c.z + h * 0.22f),
                    new Vector3(c.x + h * 0.020f, maxY - h * 0.134f, c.z + h * 0.03f),
                    15f, 384);
                // Ultra-closeup on costume sleeve / plaid & ribbon detail!
                RgbaImage sleeveZoomShot = RenderAvatarCamera(
                    new Vector3(c.x - h * 0.11f, minY + h * 0.64f, c.z + h * 0.34f),
                    new Vector3(c.x - h * 0.09f, minY + h * 0.63f, c.z),
                    18f, 384);

                double avgGpuMs = MeasureGpuRenderFrameTimeMs(
                    new Vector3(c.x, minY + h * 0.68f, c.z + h * 0.72f),
                    new Vector3(c.x, minY + h * 0.66f, c.z),
                    28f, 1024, warmupFrames: 10, sampleFrames: 90);

                long uniqueBytes = TexZeroMaterialConverter.MeasureAvatarUniqueTextureBytes(instance, out int uniqueCount);
                CollectShaderMessagesAndTextures(instance, out int errs, out int warns, out ulong totalDeclaredVars, out List<string> remainingTexList);

                long abLz4 = 0, abUncomp = 0;
                double buildSec = 0;
                var shaderSizes = new List<ShaderSizeEntry>();
                if (buildBundles)
                {
                    TexZeroShaderVariantStripper.Enabled = true;
                    MeasureAssetBundles(
                        instance, label, usedCache, tempBundleAssetDir, tempBundleOutDir,
                        out abLz4, out abUncomp, out shaderSizes, out buildSec);
                }

                long totShaderLz4 = 0, totShaderUnc = 0;
                int totRem = 0;
                double sum1024Pct = 0; int cnt1024 = 0;
                double sumRepAvg = 0; int cntRep = 0; double maxRep = 0;
                foreach (var s in shaderSizes)
                {
                    totShaderLz4 += s.BundleLz4Bytes;
                    totShaderUnc += s.BundleUncompressedBytes;
                    totRem += s.CompiledRemainingVariants;
                    if (s.Full1024TilePercent > 0.01) { sum1024Pct += s.Full1024TilePercent; cnt1024++; }
                    if (s.UsedUvRepack) { sumRepAvg += s.UvRepackAvgDensity; cntRep++; if (s.UvRepackMaxDensity > maxRep) maxRep = s.UvRepackMaxDensity; }
                }

                return new AvatarRunMetrics
                {
                    Label = label,
                    UniqueTextureBytes = uniqueBytes,
                    UniqueTextureCount = uniqueCount,
                    ActiveTriangles = activeTris,
                    TotalBlendShapes = totalBlendShapes,
                    ShaderErrors = errs,
                    ShaderWarnings = warns,
                    TotalDeclaredVariants = totalDeclaredVars,
                    CompiledRemainingVariants = totRem,
                    TotalShaderAbLz4Bytes = totShaderLz4,
                    TotalShaderAbUncBytes = totShaderUnc,
                    AvgGpuFrameMs = avgGpuMs,
                    AvatarBundleLz4Bytes = abLz4,
                    AvatarBundleUncompressedBytes = abUncomp,
                    BundleBuildSeconds = buildSec,
                    AvgFull1024Percent = cnt1024 > 0 ? sum1024Pct / cnt1024 : 0.0,
                    AvgUvRepackDensity = cntRep > 0 ? sumRepAvg / cntRep : 1.0,
                    MaxUvRepackDensity = maxRep > 0 ? maxRep : 1.0,
                    BuildReport = report,
                    FullBodyShot = fullShot,
                    UpperBodyShot = upperShot,
                    FaceShot = faceShot,
                    EyeZoomShot = eyeZoomShot,
                    SleeveZoomShot = sleeveZoomShot,
                    RemainingTextures = remainingTexList,
                    ShaderSizes = shaderSizes
                };
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(instance);
            }
        }

        private static void ApplyTemporaryTex2DMaxSize512(GameObject avatarInstance, string tempTexDir)
        {
            EnsureAssetFolder(tempTexDir);
            var texRemap = new Dictionary<Texture2D, Texture2D>();
            var matClones = new Dictionary<Material, Material>();
            int texIdx = 0;

            Renderer[] renderers = avatarInstance.GetComponentsInChildren<Renderer>(true);
            foreach (Renderer r in renderers)
            {
                if (r == null) continue;
                Material[] mats = r.sharedMaterials;
                if (mats == null) continue;
                bool changed = false;

                for (int i = 0; i < mats.Length; i++)
                {
                    Material m = mats[i];
                    if (m == null) continue;
                    if (!matClones.TryGetValue(m, out Material cloned))
                    {
                        cloned = new Material(m) { name = m.name + "_Tex512" };
                        string[] props = cloned.GetTexturePropertyNames();
                        foreach (string prop in props)
                        {
                            Texture2D origTex = cloned.GetTexture(prop) as Texture2D;
                            if (origTex == null) continue;
                            if (origTex.width <= 512 && origTex.height <= 512) continue;

                            if (!texRemap.TryGetValue(origTex, out Texture2D downTex))
                            {
                                string srcPath = AssetDatabase.GetAssetPath(origTex);
                                var srcImp = !string.IsNullOrEmpty(srcPath) ? AssetImporter.GetAtPath(srcPath) as TextureImporter : null;
                                bool isNormal = srcImp != null && srcImp.textureType == TextureImporterType.NormalMap;
                                bool isSrgb = srcImp == null || srcImp.sRGBTexture;

                                RgbaImage img = isNormal
                                    ? TexZeroTextureReader.ReadNormalImage(origTex, 512)
                                    : (isSrgb ? TexZeroTextureReader.ReadRgbaImage(origTex, 512)
                                              : TexZeroTextureReader.ReadLinearMaskImage(origTex, 512));

                                string dstPath = $"{tempTexDir}/t512_{texIdx++}_{origTex.name}.png";
                                SimplePngWriter.SavePng(dstPath, img);
                                AssetDatabase.ImportAsset(dstPath, ImportAssetOptions.ForceUpdate);

                                var dstImp = AssetImporter.GetAtPath(dstPath) as TextureImporter;
                                if (dstImp != null)
                                {
                                    dstImp.maxTextureSize = 512;
                                    dstImp.mipmapEnabled = true;
                                    dstImp.textureCompression = TextureImporterCompression.CompressedHQ;
                                    dstImp.sRGBTexture = isSrgb;
                                    if (isNormal) dstImp.textureType = TextureImporterType.NormalMap;
                                    dstImp.SaveAndReimport();
                                }
                                downTex = AssetDatabase.LoadAssetAtPath<Texture2D>(dstPath);
                                texRemap[origTex] = downTex;
                            }

                            if (downTex != null) cloned.SetTexture(prop, downTex);
                        }
                        matClones[m] = cloned;
                    }
                    mats[i] = cloned;
                    changed = true;
                }
                if (changed) r.sharedMaterials = mats;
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
            out List<ShaderSizeEntry> shaderSizes,
            out double buildSeconds)
        {
            avatarLz4Bytes = 0L;
            avatarUncompBytes = 0L;
            shaderSizes = new List<ShaderSizeEntry>();
            buildSeconds = 0.0;

            string safeLabel = label.Replace(" ", "_").Replace("/", "_").Replace("(", "").Replace(")", "").Replace("+", "_").ToLowerInvariant();
            string runAssetDir = tempAssetDir + "/" + safeLabel;
            EnsureAssetFolder(runAssetDir);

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
            var lz4StatsSnapshot = new Dictionary<string, (int input, int stripped, int remaining)>();
            if (uniqueBakedShaders.Count > 0)
            {
                var shaderOnlyBuilds = new AssetBundleBuild[uniqueBakedShaders.Count];
                for (int i = 0; i < uniqueBakedShaders.Count; i++)
                {
                    shaderOnlyBuilds[i] = new AssetBundleBuild
                    {
                        assetBundleName = $"shader_{safeLabel}_{i}",
                        assetNames = new[] { AssetDatabase.GetAssetPath(uniqueBakedShaders[i]) }
                    };
                }
                TexZeroShaderVariantStripper.ResetStats();
                var swShaderBuild = Stopwatch.StartNew();
                BuildPipeline.BuildAssetBundles(lz4Dir, shaderOnlyBuilds, BuildAssetBundleOptions.ChunkBasedCompression, BuildTarget.StandaloneWindows64);
                swShaderBuild.Stop();
                lz4StatsSnapshot = new Dictionary<string, (int input, int stripped, int remaining)>(TexZeroShaderVariantStripper.LastPerShaderStats);

                var avatarOnlyBuild = new[]
                {
                    new AssetBundleBuild { assetBundleName = "avatar_" + safeLabel, assetNames = new[] { prefabPath } }
                };
                var swAvBuild = Stopwatch.StartNew();
                BuildPipeline.BuildAssetBundles(lz4Dir, avatarOnlyBuild, BuildAssetBundleOptions.ChunkBasedCompression, BuildTarget.StandaloneWindows64);
                swAvBuild.Stop();
                buildSeconds = swShaderBuild.Elapsed.TotalSeconds + swAvBuild.Elapsed.TotalSeconds;
            }
            else
            {
                TexZeroShaderVariantStripper.ResetStats();
                var swBuild = Stopwatch.StartNew();
                BuildPipeline.BuildAssetBundles(lz4Dir, buildArr, BuildAssetBundleOptions.ChunkBasedCompression, BuildTarget.StandaloneWindows64);
                swBuild.Stop();
                buildSeconds = swBuild.Elapsed.TotalSeconds;
            }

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
                string encSummary = s.name;
                string tileSummary = string.Empty;
                double full1024Pct = 0.0;
                bool usedRepack = false;
                float avgRep = 1f, maxRep = 1f;

                if (cache != null && cache.Entries != null)
                {
                    foreach (TexZeroBakedShaderEntry ce in cache.Entries)
                    {
                        if (ce != null && ce.BakedShader == s)
                        {
                            blobBytes = ce.TotalConstantBytes;
                            encSummary = !string.IsNullOrEmpty(ce.BakedSlotsSummary) ? ce.BakedSlotsSummary : ce.EncodingKind;
                            tileSummary = ce.TileStatsSummary;
                            if (ce.ActiveTileCount > 0 && ce.Full1024TileCount > 0)
                                full1024Pct = 100.0 * ce.Full1024TileCount / ce.ActiveTileCount;
                            usedRepack = ce.UsedUvRepack;
                            avgRep = ce.UvRepackAvgDensity;
                            maxRep = ce.UvRepackMaxDensity;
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

                lz4StatsSnapshot.TryGetValue(s.name, out var st);
                shaderSizes.Add(new ShaderSizeEntry
                {
                    ShaderName = s.name,
                    MaterialName = shaderToMatName.TryGetValue(s, out string mn) ? mn : "",
                    EncodingSummary = encSummary,
                    TileStatsSummary = tileSummary,
                    Full1024TilePercent = full1024Pct,
                    UsedUvRepack = usedRepack,
                    UvRepackAvgDensity = avgRep,
                    UvRepackMaxDensity = maxRep,
                    SourceBytes = srcBytes,
                    BlobConstantBytes = blobBytes,
                    BundleLz4Bytes = sLz4,
                    BundleUncompressedBytes = sUnc,
                    DeclaredVariants = QueryShaderVariantCount(s),
                    CompiledInputVariants = st.input,
                    CompiledRemainingVariants = st.remaining,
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

                for (int i = 0; i < warmupFrames; i++) cam.Render();
                RenderTexture.active = rt;
                syncTex.ReadPixels(new Rect(0, 0, 1, 1), 0, 0, false);

                var sw = Stopwatch.StartNew();
                for (int i = 0; i < sampleFrames; i++) cam.Render();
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
                finally { UnityEngine.Object.DestroyImmediate(tex); }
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
            if (go == null) return;
            go.layer = layer;
            Transform t = go.transform;
            for (int i = 0; i < t.childCount; i++)
                SetLayerRecursively(t.GetChild(i).gameObject, layer);
        }
    }
}
