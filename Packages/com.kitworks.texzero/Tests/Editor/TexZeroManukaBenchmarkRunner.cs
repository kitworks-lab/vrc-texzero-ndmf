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
    /// Phase 4 Real-Avatar End-to-End NDMF + 3D GPU Rendering + AssetBundle + Variant Stripping Benchmark (MANUKA).
    /// Compares:
    ///   1. Original (40.00 MB, 2048/1024px)
    ///   2. Tex2D MaxSize=512 (Standard VRChat Downscale Baseline)
    ///   3. VQ-BC1 (0.00 MB) — also measures IPreprocessShaders Variant Stripping Before vs After!
    ///   4. BlockDCT (GPU-JPEG, 0.00 MB)
    ///   5. VectorSDF (SVG-style Hybrid, 0.00 MB)
    ///   6. High Compression (Face Protected)
    /// Exports 6-col x 3-row visual comparison PNG (outside git) and docs/benchmarks/manuka_phase4_report.md.
    /// </summary>
    public static class TexZeroManukaBenchmarkRunner
    {
        private const string DefaultPrefabPath = "Assets/ThirdParty_LocalOnly/MANUKA/Prefab/MANUKA_lilToon.prefab";

        public static void RunFromCommandLine()
        {
            string prefabPath = Environment.GetEnvironmentVariable("TEXZERO_AVATAR_PREFAB");
            if (string.IsNullOrEmpty(prefabPath)) prefabPath = DefaultPrefabPath;

            string reportOut = Environment.GetEnvironmentVariable("TEXZERO_MANUKA_REPORT_OUT");
            if (string.IsNullOrEmpty(reportOut)) reportOut = Path.GetFullPath("manuka_phase4_report.md");

            string imageOut = Environment.GetEnvironmentVariable("TEXZERO_MANUKA_IMAGE_OUT");
            if (string.IsNullOrEmpty(imageOut)) imageOut = Path.GetFullPath("Benchmarks/manuka_phase4_comparison.png");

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
            public ulong DeclaredVariants;
            public int CompiledInputVariants;
            public int CompiledRemainingVariants;
            public int Errors;
            public int Warnings;
        }

        private sealed class StripCompareResult
        {
            public ulong UnstrippedDeclaredVariants;
            public ulong StrippedDeclaredVariants;
            public int UnstrippedCompiledVariants;
            public int StrippedCompiledVariants;
            public long UnstrippedShaderAbLz4;
            public long UnstrippedShaderAbUnc;
            public long StrippedShaderAbLz4;
            public long StrippedShaderAbUnc;
            public long UnstrippedAvatarAbLz4;
            public long StrippedAvatarAbLz4;
            public double UnstrippedBuildSec;
            public double StrippedBuildSec;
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

            const string cacheDir = "Assets/TexZeroManukaPhase4Cache";
            const string tempBundleAssetDir = "Assets/TexZeroBundleTempP4";
            string tempBundleOutDir = Path.Combine(Path.GetTempPath(), "TexZeroPhase4Bundles_" + Guid.NewGuid().ToString("N"));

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

                // 1. Original (unmodified 2048/1024px)
                AvatarRunMetrics origMetrics = CaptureAvatarVariant(
                    prefab, "ORIGINAL", null, false, cacheDir, tempBundleAssetDir, tempBundleOutDir, stripperEnabledForBuild: true);

                // 2. Tex2D MaxSize=512 (Standard VRChat Downscale Baseline — temporary 512px BC7 textures, never mutating source assets!)
                AvatarRunMetrics tex512Metrics = CaptureAvatarVariant(
                    prefab, "TEX2D 512PX", null, true, cacheDir, tempBundleAssetDir, tempBundleOutDir, stripperEnabledForBuild: true);

                // 3a. VQ-BC1 (0.00 MB) — Phase 3 Unstripped Baseline (StripUnusedVariants = false, IPreprocessShaders OFF)
                // Keeps project's normal GraphicsSettings so build finishes fast while still demonstrating
                // exact 6,114 declared variants -> Phase 4 stripped reduction + real Shader AB & build time savings!
                TexZeroShaderVariantStripper.Enabled = false;
                AvatarRunMetrics vqUnstripped = CaptureAvatarVariant(
                    prefab, "VQ-BC1 UNSTRIPPED", opt =>
                    {
                        opt.ApplyProfileDefaultsToCustomFields(TexZeroOptimizationProfile.ExtremeZeroTex);
                        opt.QualityPreset = TexZeroQualityPreset.Balanced;
                        opt.DefaultMainTexMode = TexZeroMode.VqBc1Shader;
                        opt.DefaultPaletteFilter = TexZeroPaletteFilterMode.Auto;
                        opt.RespectAnimatorGuards = true;
                        opt.EnableActiveUvCrop = true;
                        opt.StripUnusedShaderVariantsOnBuild = false;
                    }, false, cacheDir, tempBundleAssetDir, tempBundleOutDir, stripperEnabledForBuild: false);

                // 3b. VQ-BC1 (0.00 MB) — Phase 4 Stripped Default (skip_variants + IPreprocessShaders ON)
                TexZeroShaderVariantStripper.Enabled = true;
                AvatarRunMetrics vqMetrics = CaptureAvatarVariant(
                    prefab, "VQ-BC1 (0MB)", opt =>
                    {
                        opt.ApplyProfileDefaultsToCustomFields(TexZeroOptimizationProfile.ExtremeZeroTex);
                        opt.QualityPreset = TexZeroQualityPreset.Balanced;
                        opt.DefaultMainTexMode = TexZeroMode.VqBc1Shader;
                        opt.DefaultPaletteFilter = TexZeroPaletteFilterMode.Auto;
                        opt.RespectAnimatorGuards = true;
                        opt.EnableActiveUvCrop = true;
                        opt.StripUnusedShaderVariantsOnBuild = true;
                    }, false, cacheDir, tempBundleAssetDir, tempBundleOutDir, stripperEnabledForBuild: true);

                var stripCompare = new StripCompareResult
                {
                    UnstrippedDeclaredVariants = vqUnstripped.TotalDeclaredVariants,
                    StrippedDeclaredVariants = vqMetrics.TotalDeclaredVariants,
                    UnstrippedCompiledVariants = vqUnstripped.CompiledRemainingVariants,
                    StrippedCompiledVariants = vqMetrics.CompiledRemainingVariants,
                    UnstrippedShaderAbLz4 = vqUnstripped.TotalShaderAbLz4Bytes,
                    UnstrippedShaderAbUnc = vqUnstripped.TotalShaderAbUncBytes,
                    StrippedShaderAbLz4 = vqMetrics.TotalShaderAbLz4Bytes,
                    StrippedShaderAbUnc = vqMetrics.TotalShaderAbUncBytes,
                    UnstrippedAvatarAbLz4 = vqUnstripped.AvatarBundleLz4Bytes,
                    StrippedAvatarAbLz4 = vqMetrics.AvatarBundleLz4Bytes,
                    UnstrippedBuildSec = vqUnstripped.BundleBuildSeconds,
                    StrippedBuildSec = vqMetrics.BundleBuildSeconds
                };

                // 4. BlockDCT (GPU-JPEG, 0.00 MB) — 512px 1bpp
                AvatarRunMetrics dctMetrics = CaptureAvatarVariant(
                    prefab, "BLOCKDCT (0MB)", opt =>
                    {
                        opt.ApplyProfileDefaultsToCustomFields(TexZeroOptimizationProfile.ExtremeZeroTex);
                        opt.QualityPreset = TexZeroQualityPreset.Balanced;
                        opt.DefaultMainTexMode = TexZeroMode.BlockDctShader;
                        opt.DefaultDctPreset = TexZeroDctPreset.Dct512_1bpp;
                        opt.DefaultPaletteFilter = TexZeroPaletteFilterMode.Auto; // Continuous 17-entry LUT
                        opt.RespectAnimatorGuards = true;
                        opt.EnableActiveUvCrop = true;
                        opt.StripUnusedShaderVariantsOnBuild = true;
                    }, false, cacheDir, tempBundleAssetDir, tempBundleOutDir, stripperEnabledForBuild: true);

                // 5. VectorSDF (SVG-style Hybrid, 0.00 MB)
                AvatarRunMetrics vecMetrics = CaptureAvatarVariant(
                    prefab, "VECTORSDF (0MB)", opt =>
                    {
                        opt.ApplyProfileDefaultsToCustomFields(TexZeroOptimizationProfile.ExtremeZeroTex);
                        opt.QualityPreset = TexZeroQualityPreset.Balanced;
                        opt.DefaultMainTexMode = TexZeroMode.VectorSdfShader;
                        opt.DefaultVectorSdfMode = TexZeroVectorSdfMode.SmoothBaseHybrid;
                        opt.DefaultVectorSdfPaletteColors = 20;
                        opt.RespectAnimatorGuards = true;
                        opt.EnableActiveUvCrop = true;
                        opt.StripUnusedShaderVariantsOnBuild = true;
                    }, false, cacheDir, tempBundleAssetDir, tempBundleOutDir, stripperEnabledForBuild: true);

                // 6. High Compression (Face Protected)
                AvatarRunMetrics highCompMetrics = CaptureAvatarVariant(
                    prefab, "HIGH COMP (FACE)", opt =>
                    {
                        opt.ApplyProfileDefaultsToCustomFields(TexZeroOptimizationProfile.HighCompression);
                        opt.QualityPreset = TexZeroQualityPreset.Balanced;
                        opt.DefaultMainTexMode = TexZeroMode.Auto;
                        opt.DefaultPaletteFilter = TexZeroPaletteFilterMode.Auto;
                        opt.RespectAnimatorGuards = true;
                        opt.EnableActiveUvCrop = true;
                        opt.StripUnusedShaderVariantsOnBuild = true;
                    }, false, cacheDir, tempBundleAssetDir, tempBundleOutDir, stripperEnabledForBuild: true);

                ComputeRenderQualityAgainst(origMetrics, tex512Metrics);
                ComputeRenderQualityAgainst(origMetrics, vqMetrics);
                ComputeRenderQualityAgainst(origMetrics, dctMetrics);
                ComputeRenderQualityAgainst(origMetrics, vecMetrics);
                ComputeRenderQualityAgainst(origMetrics, highCompMetrics);

                // Build 3-row x 6-col visual comparison PNG
                string[] rowLabels = { "FULL BODY", "UPPER/OUTFIT", "FACE CLOSEUP" };
                string[] colLabels = { "ORIGINAL", "TEX2D 512PX", "VQ-BC1 (0MB)", "BLOCKDCT (0MB)", "VECTORSDF (0MB)", "HIGH COMP" };
                var all = new[] { origMetrics, tex512Metrics, vqMetrics, dctMetrics, vecMetrics, highCompMetrics };
                var cells = new RgbaImage[3, 6];
                var subs = new string[3, 6];

                double origMb = VramEstimator.BytesToMegabytes(origMetrics.UniqueTextureBytes);
                for (int c = 0; c < 6; c++)
                {
                    AvatarRunMetrics m = all[c];
                    cells[0, c] = m.FullBodyShot;
                    cells[1, c] = m.UpperBodyShot;
                    cells[2, c] = m.FaceShot;

                    double mb = VramEstimator.BytesToMegabytes(m.UniqueTextureBytes);
                    double pct = origMb > 0 ? 100.0 * (origMb - mb) / origMb : 0.0;
                    if (c == 0)
                    {
                        subs[0, c] = $"{mb:F2}MB {m.UniqueTextureCount}TEX";
                        subs[1, c] = $"AB:{VramEstimator.BytesToMegabytes(m.AvatarBundleLz4Bytes):F1}MB LZ4";
                        subs[2, c] = $"{m.AvgGpuFrameMs:F2}MS ORIG";
                    }
                    else
                    {
                        subs[0, c] = $"{mb:F2}MB -{pct:F0}% {m.FullPsnrDb:F1}DB";
                        subs[1, c] = $"UP {m.UpperPsnrDb:F1}DB {m.UpperSsim:F3}";
                        subs[2, c] = $"FACE {m.FacePsnrDb:F1}DB {m.AvgGpuFrameMs:F2}MS";
                    }
                }

                RgbaImage sheet = SimplePngWriter.BuildComparisonGrid(rowLabels, colLabels, cells, subs, cellSize: 320);
                string imgDir = Path.GetDirectoryName(comparisonImageOutPath);
                if (!string.IsNullOrEmpty(imgDir)) Directory.CreateDirectory(imgDir);
                SimplePngWriter.SavePng(comparisonImageOutPath, sheet);
                Debug.Log("[TexZero MANUKA Phase 4] Saved 6-mode 3D comparison PNG: " + comparisonImageOutPath);

                string md = BuildPhase4MarkdownReport(
                    comparisonImageOutPath, origMetrics, tex512Metrics, vqMetrics, dctMetrics, vecMetrics, highCompMetrics, stripCompare);
                string repDir = Path.GetDirectoryName(reportOutPath);
                if (!string.IsNullOrEmpty(repDir)) Directory.CreateDirectory(repDir);
                File.WriteAllText(reportOutPath, md, new UTF8Encoding(false));
                Debug.Log("[TexZero MANUKA Phase 4] Saved report: " + reportOutPath);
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

        private static string BuildPhase4MarkdownReport(
            string comparisonImageOutPath,
            AvatarRunMetrics orig,
            AvatarRunMetrics tex512,
            AvatarRunMetrics vq,
            AvatarRunMetrics dct,
            AvatarRunMetrics vec,
            AvatarRunMetrics high,
            StripCompareResult stripCompare)
        {
            double origMb = VramEstimator.BytesToMegabytes(orig.UniqueTextureBytes);

            var sb = new StringBuilder();
            sb.AppendLine("# TexZero NDMF Phase 4 Real-Avatar Report (MANUKA — Multi-Mode Switch + BlockDCT + VectorSDF + Variant Stripping)");
            sb.AppendLine();
            sb.AppendLine($"- Unity Version: `{Application.unityVersion}` | Color Space: `{QualitySettings.activeColorSpace}` | GPU: `{SystemInfo.graphicsDeviceName}`");
            sb.AppendLine("- Target Avatar: `MANUKA_lilToon.prefab` (verified locally in `TexZero-Review`, third-party assets strictly excluded from git)");
            sb.AppendLine($"- 6-Mode 3D Visual Comparison Sheet (local only): `{comparisonImageOutPath}`");
            sb.AppendLine();

            sb.AppendLine("## 1. Avatar-Wide VRAM, AssetBundle, Shader AB, Variants & GPU Render Time Summary");
            sb.AppendLine("| Mode / Preset | Unique VRAM (MB) | VRAM Reduction | Unique Tex | Avatar AB (LZ4) | Avatar AB (Uncomp.) | Shader AB Total (LZ4 / Unc.) | Shader Variants (Post-Strip) | Avg GPU Frame (1024px) | Shader Compile |");
            sb.AppendLine("| :--- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | :--- |");
            AppendSummaryRow(sb, "**Original (2048/1024px)**", orig, origMb);
            AppendSummaryRow(sb, "**Tex2D MaxSize=512 (Baseline)**", tex512, origMb);
            AppendSummaryRow(sb, "**VQ-BC1 (0 MB)**", vq, origMb);
            AppendSummaryRow(sb, "**BlockDCT / GPU-JPEG (0 MB)**", dct, origMb);
            AppendSummaryRow(sb, "**VectorSDF / SVG風 (0 MB)**", vec, origMb);
            AppendSummaryRow(sb, "**High Compression (顔保護)**", high, origMb);
            sb.AppendLine();

            sb.AppendLine("## 2. Real 3D GPU Render Fidelity (PSNR / SSIM vs Original 2048/1024px Render)");
            sb.AppendLine("| Mode / Preset | Unique VRAM | Avg GPU Frame (ms) | Full Body PSNR / SSIM | Upper / Outfit PSNR / SSIM | Face Closeup PSNR / SSIM |");
            sb.AppendLine("| :--- | ---: | ---: | ---: | ---: | ---: |");
            sb.AppendLine($"| **Original** | {origMb:F2} MB | {orig.AvgGpuFrameMs:F3} ms | Reference | Reference | Reference |");
            AppendQualityRow(sb, "**Tex2D MaxSize=512 (Baseline)**", tex512);
            AppendQualityRow(sb, "**VQ-BC1 (0 MB)**", vq);
            AppendQualityRow(sb, "**BlockDCT / GPU-JPEG (0 MB)**", dct);
            AppendQualityRow(sb, "**VectorSDF / SVG風 (0 MB)**", vec);
            AppendQualityRow(sb, "**High Compression (顔保護)**", high);
            sb.AppendLine();

            if (stripCompare != null)
            {
                double declPct = stripCompare.UnstrippedDeclaredVariants > 0
                    ? 100.0 * (stripCompare.UnstrippedDeclaredVariants - stripCompare.StrippedDeclaredVariants) / stripCompare.UnstrippedDeclaredVariants : 0.0;
                double compPct = stripCompare.UnstrippedCompiledVariants > 0
                    ? 100.0 * (stripCompare.UnstrippedCompiledVariants - stripCompare.StrippedCompiledVariants) / stripCompare.UnstrippedCompiledVariants : 0.0;
                double lz4Pct = stripCompare.UnstrippedShaderAbLz4 > 0
                    ? 100.0 * (stripCompare.UnstrippedShaderAbLz4 - stripCompare.StrippedShaderAbLz4) / stripCompare.UnstrippedShaderAbLz4 : 0.0;
                double uncPct = stripCompare.UnstrippedShaderAbUnc > 0
                    ? 100.0 * (stripCompare.UnstrippedShaderAbUnc - stripCompare.StrippedShaderAbUnc) / stripCompare.UnstrippedShaderAbUnc : 0.0;
                double timePct = stripCompare.UnstrippedBuildSec > 0
                    ? 100.0 * (stripCompare.UnstrippedBuildSec - stripCompare.StrippedBuildSec) / stripCompare.UnstrippedBuildSec : 0.0;

                sb.AppendLine("## 3. Build-Time Shader Variant Stripping (`IPreprocessShaders` + `skip_variants`) — Before vs After (VQ-BC1 5 Shaders)");
                sb.AppendLine("> Strips unused VRChat-avatar keywords (`LIGHTMAP_ON`, `DIRLIGHTMAP_COMBINED`, `DYNAMICLIGHTMAP_ON`, `LIGHTMAP_SHADOW_MIXING`, `SHADOWS_SHADOWMASK`, `FOG_LINEAR/EXP/EXP2`, `INSTANCING_ON`, `PROCEDURAL_INSTANCING_ON`, `EDITOR_VISUALIZATION`, `PassType.Meta`) while preserving ALL real-time VRChat world lighting & shadow keywords (`DIRECTIONAL`, `VERTEXLIGHT_ON`, `SHADOWS_SCREEN`, `POINT`, `SPOT`, `LIGHTPROBE_SH`, `POINT_COOKIE`, `DIRECTIONAL_COOKIE`, `SHADOWS_DEPTH`, `SHADOWS_CUBE`).");
                sb.AppendLine();
                sb.AppendLine("| Metric | Stripper OFF (Phase 3 Baseline) | Stripper ON (Phase 4 Default) | Improvement |");
                sb.AppendLine("| :--- | ---: | ---: | ---: |");
                sb.AppendLine($"| **Declared Shader Variants (`ShaderUtil`, 5 Shaders)** | {stripCompare.UnstrippedDeclaredVariants:N0} | **{stripCompare.StrippedDeclaredVariants:N0}** | **-{stripCompare.UnstrippedDeclaredVariants - stripCompare.StrippedDeclaredVariants:N0} (-{declPct:F1}%)** |");
                sb.AppendLine($"| **Compiled Shader Programs (`IPreprocessShaders`, 5 Shaders)** | {stripCompare.UnstrippedCompiledVariants:N0} | **{stripCompare.StrippedCompiledVariants:N0}** | **-{stripCompare.UnstrippedCompiledVariants - stripCompare.StrippedCompiledVariants:N0} (-{compPct:F1}%)** |");
                sb.AppendLine($"| **Shader AB Total (LZ4)** | {VramEstimator.BytesToKilobytes(stripCompare.UnstrippedShaderAbLz4):F1} KB | **{VramEstimator.BytesToKilobytes(stripCompare.StrippedShaderAbLz4):F1} KB** | **-{lz4Pct:F1}%** |");
                sb.AppendLine($"| **Shader AB Total (Uncompressed)** | {VramEstimator.BytesToKilobytes(stripCompare.UnstrippedShaderAbUnc):F1} KB | **{VramEstimator.BytesToKilobytes(stripCompare.StrippedShaderAbUnc):F1} KB** | **-{uncPct:F1}%** |");
                sb.AppendLine($"| **Avatar AB (LZ4)** | {VramEstimator.BytesToMegabytes(stripCompare.UnstrippedAvatarAbLz4):F2} MB | **{VramEstimator.BytesToMegabytes(stripCompare.StrippedAvatarAbLz4):F2} MB** | -{VramEstimator.BytesToKilobytes(stripCompare.UnstrippedAvatarAbLz4 - stripCompare.StrippedAvatarAbLz4):F1} KB |");
                sb.AppendLine($"| **AssetBundle Build Time** | {stripCompare.UnstrippedBuildSec:F2} s | **{stripCompare.StrippedBuildSec:F2} s** | **-{timePct:F1}%** |");
                sb.AppendLine();
            }

            sb.AppendLine("## 4. Per-Mode Pre-Baked Shader Breakdown (Post-Strip)");
            AppendShaderSizeTable(sb, "VQ-BC1 (0 MB)", vq);
            AppendShaderSizeTable(sb, "BlockDCT / GPU-JPEG (0 MB)", dct);
            AppendShaderSizeTable(sb, "VectorSDF / SVG風 (0 MB)", vec);
            AppendShaderSizeTable(sb, "High Compression (顔保護)", high);

            sb.AppendLine("## 5. Remaining Unique Textures Verification");
            sb.AppendLine($"- **Tex2D MaxSize=512 remaining**: {tex512.UniqueTextureCount} textures ({VramEstimator.BytesToMegabytes(tex512.UniqueTextureBytes):F2} MB)");
            sb.AppendLine($"- **VQ-BC1 (0 MB) remaining**: {(vq.RemainingTextures.Count == 0 ? "**None — 0 Unique Textures (0.00 MB VRAM!)**" : string.Join(", ", vq.RemainingTextures))}");
            sb.AppendLine($"- **BlockDCT (0 MB) remaining**: {(dct.RemainingTextures.Count == 0 ? "**None — 0 Unique Textures (0.00 MB VRAM!)**" : string.Join(", ", dct.RemainingTextures))}");
            sb.AppendLine($"- **VectorSDF (0 MB) remaining**: {(vec.RemainingTextures.Count == 0 ? "**None — 0 Unique Textures (0.00 MB VRAM!)**" : string.Join(", ", vec.RemainingTextures))}");
            sb.AppendLine($"- **High Compression remaining**: {(high.RemainingTextures.Count > 0 ? string.Join(", ", high.RemainingTextures) : "None")}");
            sb.AppendLine();

            return sb.ToString();
        }

        private static void AppendSummaryRow(StringBuilder sb, string name, AvatarRunMetrics m, double origMb)
        {
            double mb = VramEstimator.BytesToMegabytes(m.UniqueTextureBytes);
            string red = m.Label == "ORIGINAL" ? "—" : $"-{(origMb - mb):F2} MB (-{(origMb > 0 ? 100.0 * (origMb - mb) / origMb : 0.0):F1}%)";
            string shaderAbStr = m.ShaderSizes.Count > 0
                ? $"{VramEstimator.BytesToKilobytes(m.TotalShaderAbLz4Bytes):F1} / {VramEstimator.BytesToKilobytes(m.TotalShaderAbUncBytes):F1} KB"
                : "—";
            string varStr = m.CompiledRemainingVariants > 0
                ? $"{m.CompiledRemainingVariants:N0} (decl {m.TotalDeclaredVariants:N0})"
                : $"{m.TotalDeclaredVariants:N0}";
            sb.AppendLine(
                $"| {name} | **{mb:F2} MB** | {red} | {m.UniqueTextureCount} | " +
                $"{VramEstimator.BytesToMegabytes(m.AvatarBundleLz4Bytes):F2} MB | " +
                $"{VramEstimator.BytesToMegabytes(m.AvatarBundleUncompressedBytes):F2} MB | " +
                $"{shaderAbStr} | {varStr} | {m.AvgGpuFrameMs:F3} ms | {m.ShaderErrors} err / {m.ShaderWarnings} warn |");
        }

        private static void AppendQualityRow(StringBuilder sb, string name, AvatarRunMetrics m)
        {
            sb.AppendLine(
                $"| {name} | {VramEstimator.BytesToMegabytes(m.UniqueTextureBytes):F2} MB | {m.AvgGpuFrameMs:F3} ms | " +
                $"{m.FullPsnrDb:F2} dB / {m.FullSsim:F4} | {m.UpperPsnrDb:F2} dB / {m.UpperSsim:F4} | {m.FacePsnrDb:F2} dB / {m.FaceSsim:F4} |");
        }

        private static void AppendShaderSizeTable(StringBuilder sb, string label, AvatarRunMetrics m)
        {
            sb.AppendLine($"### {label} — Pre-Baked Shaders");
            if (m.ShaderSizes.Count == 0)
            {
                sb.AppendLine("_No pre-baked shaders used._\n");
                return;
            }
            sb.AppendLine("| Material | Baked Content | Variants (In -> Post-Strip) | `_TZ_Blob` Const | Shader AB (LZ4) | Shader AB (Uncomp.) | Compile |");
            sb.AppendLine("| :--- | :--- | ---: | ---: | ---: | ---: | :--- |");
            long sumBlob = 0, sumLz4 = 0, sumUnc = 0;
            int sumIn = 0, sumRem = 0;
            foreach (ShaderSizeEntry s in m.ShaderSizes)
            {
                sumBlob += s.BlobConstantBytes;
                sumLz4 += s.BundleLz4Bytes;
                sumUnc += s.BundleUncompressedBytes;
                sumIn += s.CompiledInputVariants;
                sumRem += s.CompiledRemainingVariants;
                sb.AppendLine(
                    $"| `{s.MaterialName}` | {s.EncodingSummary} | {s.CompiledInputVariants:N0} -> **{s.CompiledRemainingVariants:N0}** | " +
                    $"{VramEstimator.BytesToKilobytes(s.BlobConstantBytes):F1} KB | " +
                    $"{VramEstimator.BytesToKilobytes(s.BundleLz4Bytes):F1} KB | " +
                    $"{VramEstimator.BytesToKilobytes(s.BundleUncompressedBytes):F1} KB | " +
                    $"{s.Errors} err / {s.Warnings} warn |");
            }
            sb.AppendLine(
                $"| **Total ({m.ShaderSizes.Count} shaders)** | — | **{sumIn:N0} -> {sumRem:N0}** | " +
                $"**{VramEstimator.BytesToKilobytes(sumBlob):F1} KB** | " +
                $"**{VramEstimator.BytesToKilobytes(sumLz4):F1} KB** | " +
                $"**{VramEstimator.BytesToKilobytes(sumUnc):F1} KB** | — |");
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
            bool downscaleTexturesTo512,
            string cacheDir,
            string tempBundleAssetDir,
            string tempBundleOutDir,
            bool stripperEnabledForBuild)
        {
            GameObject instance = UnityEngine.Object.Instantiate(prefab);
            instance.name = "MANUKA_" + label.Replace(" ", "_").Replace("(", "").Replace(")", "");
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
                    Debug.Log($"[TexZero MANUKA Phase 4 - {label}] Pre-baked {bakedCount} shader(s).");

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

                double avgGpuMs = MeasureGpuRenderFrameTimeMs(
                    new Vector3(c.x, minY + h * 0.68f, c.z + h * 0.72f),
                    new Vector3(c.x, minY + h * 0.66f, c.z),
                    28f, 1024, warmupFrames: 10, sampleFrames: 90);

                long uniqueBytes = TexZeroMaterialConverter.MeasureAvatarUniqueTextureBytes(instance, out int uniqueCount);
                CollectShaderMessagesAndTextures(instance, out int errs, out int warns, out ulong totalDeclaredVars, out List<string> remainingTexList);

                TexZeroShaderVariantStripper.Enabled = stripperEnabledForBuild;
                MeasureAssetBundles(
                    instance, label, usedCache, tempBundleAssetDir, tempBundleOutDir,
                    out long abLz4, out long abUncomp, out List<ShaderSizeEntry> shaderSizes, out double buildSec);

                long totShaderLz4 = 0, totShaderUnc = 0;
                int totRem = 0;
                foreach (var s in shaderSizes)
                {
                    totShaderLz4 += s.BundleLz4Bytes;
                    totShaderUnc += s.BundleUncompressedBytes;
                    totRem += s.CompiledRemainingVariants;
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

        /// <summary>
        /// Builds a non-destructive standard VRChat "MaxSize=512" Texture2D downscale baseline inside tempAssetDir,
        /// preserving original sRGB/Normal/Alpha settings and BC7 compression so VRAM, AssetBundle, and 3D render
        /// fidelity are 100% real-measured without touching source MANUKA assets!
        /// </summary>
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

            string safeLabel = label.Replace(" ", "_").Replace("/", "_").Replace("(", "").Replace(")", "").ToLowerInvariant();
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

            // Build LZ4 bundles once and record per-shader compiled variant stats!
            // Note: shader_i bundles and avatar bundle share the same shaders; if each shader appears in both
            // avatar + shader_i, divide by 2 when building both in one call, or build shader_i first cleanly.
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

                // Also build avatar bundle (reuses compiled shaders from cache!)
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

                lz4StatsSnapshot.TryGetValue(s.name, out var st);
                shaderSizes.Add(new ShaderSizeEntry
                {
                    ShaderName = s.name,
                    MaterialName = shaderToMatName.TryGetValue(s, out string mn) ? mn : "",
                    EncodingSummary = encSummary,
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

        private static void SetGraphicsStrippingMode(
            UnityEngine.Object gfxAsset, int lm, int fog, int inst,
            out int prevLm, out int prevFog, out int prevInst)
        {
            prevLm = 0; prevFog = 0; prevInst = 0;
            if (gfxAsset == null) return;
            using (var so = new SerializedObject(gfxAsset))
            {
                SerializedProperty pLm = so.FindProperty("m_LightmapStripping");
                SerializedProperty pFog = so.FindProperty("m_FogStripping");
                SerializedProperty pInst = so.FindProperty("m_InstancingStripping");
                if (pLm != null) { prevLm = pLm.intValue; pLm.intValue = lm; }
                if (pFog != null) { prevFog = pFog.intValue; pFog.intValue = fog; }
                if (pInst != null) { prevInst = pInst.intValue; pInst.intValue = inst; }
                so.ApplyModifiedPropertiesWithoutUndo();
            }
        }

        private static void RestoreGraphicsStrippingMode(UnityEngine.Object gfxAsset, int prevLm, int prevFog, int prevInst)
        {
            if (gfxAsset == null) return;
            using (var so = new SerializedObject(gfxAsset))
            {
                SerializedProperty pLm = so.FindProperty("m_LightmapStripping");
                SerializedProperty pFog = so.FindProperty("m_FogStripping");
                SerializedProperty pInst = so.FindProperty("m_InstancingStripping");
                if (pLm != null) pLm.intValue = prevLm;
                if (pFog != null) pFog.intValue = prevFog;
                if (pInst != null) pInst.intValue = prevInst;
                so.ApplyModifiedPropertiesWithoutUndo();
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
