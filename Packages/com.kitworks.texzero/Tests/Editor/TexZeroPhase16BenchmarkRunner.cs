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
    /// Phase 16 Empirical 3D Benchmark &amp; Visual Verification Runner (RTX 3090 Ti, Single-Threaded Deterministic C#):
    ///   1. RunSyntheticFeaturesFromCommandLine:
    ///      4 cols (ORIGINAL lilToon / DataTex 60KB / DataTex 128KB / Baked 60KB) x
    ///      4 rows (Glitter ON / Dissolve 0.45 + Edge Glow + Hole + Shadow / AudioLink ON + Mask + Global _AudioTexture / All 3 ON + UV0 Mask Alignment with UV Repack)
    ///      + Cold/Warm FXC timing &amp; variant count on TexZero/lilToonDataTexTransparentOutline
    ///      -> docs/benchmarks/comparison_sheet_phase16_features.png
    ///   2. RunRealOutfitsFromCommandLine:
    ///      Real BOOTH outfits in ClipGuardMA-Review (MANUKA+CitrusWhite Glitter dress, Chocolat+Apatite Dissolve shirt [normal &amp; Dissolve=0.45], rurune+SugaryMilk Glitter plaid_pink + 118 particles)
    ///      -> F:\earn-bot\unity-review\TexZero-Review\Benchmarks\real_outfits_phase16_comparison.png
    /// </summary>
    public static class TexZeroPhase16BenchmarkRunner
    {
        private const int BenchLayer = 30;

        // =========================================================================================
        // 1. SYNTHETIC 3-FEATURE 3D PARITY BENCHMARK (GLITTER / DISSOLVE / AUDIOLINK / ALL 3 + UV0)
        // =========================================================================================
        public static void RunSyntheticFeaturesFromCommandLine()
        {
            string pngPath = Environment.GetEnvironmentVariable("TEXZERO_P16_SYNTH_PNG");
            if (string.IsNullOrEmpty(pngPath))
                pngPath = Path.GetFullPath("docs/benchmarks/comparison_sheet_phase16_features.png");
            string jsonPath = Environment.GetEnvironmentVariable("TEXZERO_P16_SYNTH_JSON");
            if (string.IsNullOrEmpty(jsonPath))
                jsonPath = Path.Combine(Path.GetDirectoryName(pngPath) ?? ".", "p16_synth_features_metrics.json");

            RunSyntheticFeaturesBenchmark(pngPath, jsonPath);
        }

        private sealed class SynthColResult
        {
            public string Label;
            public RgbaImage[] Shots = new RgbaImage[4];
            public double[] Psnr = new double[4];
            public double[] Ssim = new double[4];
            public long OrigBytes;
            public long FinalBytes;
            public int ConvertedCount;
            public int ShaderErrors;
            public int ShaderWarnings;
            public bool All3UsedUvRepack;
            public bool All3UsedUv0Overwrite;
            public bool MasksIntact;
            public double BuildMs;
        }

        public static void RunSyntheticFeaturesBenchmark(string pngPath, string jsonPath)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(pngPath) ?? ".");
            Directory.CreateDirectory(Path.GetDirectoryName(jsonPath) ?? ".");

            SetupStudioLightsWithShadows(out GameObject keyGo, out GameObject fillGo);
            var ownedGlobal = new List<UnityEngine.Object>();

            try
            {
                // Measure Warm FXC, Variant Count, and Shader AB size for TexZero/lilToonDataTexTransparentOutline
                MeasureDataTexFxcMetrics(out double warmFxcSec, out int variantCount, out double abKb, out int fixed12Errs, out int fixed12Warns);

                // Deterministic procedural source images (re-instantiated as fresh Texture2D per column so NDMF never shares disposed textures)
                RgbaImage imgGlitterMain = ProceduralTextureFactory.CreateAnimeCostumePattern(512);
                RgbaImage imgDissolveMain = ProceduralTextureFactory.CreatePlaidPattern(512);
                RgbaImage imgAudioMain = ProceduralTextureFactory.CreateHairStrandsPattern(512);
                RgbaImage imgComboMain = ProceduralTextureFactory.CreateSharpLogoAndStripes(512);

                RgbaImage imgGlitterColor = CreateDualGlitterColorMask(128);
                RgbaImage imgGlitterShape = CreateStarGlitterShape(64);
                RgbaImage imgDissolveMask = CreateRadialWaveMask(128);
                RgbaImage imgDissolveNoise = CreateNoiseMask(128);
                RgbaImage imgAudioMask = CreateAudioLinkZoneMask(128);
                RgbaImage imgBackdrop = CreateSolid(64, new Float4(0.72f, 0.74f, 0.78f, 1f));

                // Global synthetic _AudioTexture (128x4, width > 16 triggers lilCheckAudioLink() == true)
                var globalAudioTex = new Texture2D(128, 4, TextureFormat.RGBAHalf, false, true);
                var alPix = new Color[128 * 4];
                for (int y = 0; y < 4; y++)
                    for (int x = 0; x < 128; x++)
                    {
                        float beat = 0.70f + 0.30f * Mathf.Sin(x * 0.18f + y * 0.9f);
                        alPix[y * 128 + x] = new Color(beat, 0.65f, beat, 1f);
                    }
                globalAudioTex.SetPixels(alPix);
                globalAudioTex.Apply(false, false);
                ownedGlobal.Add(globalAudioTex);
                Shader.SetGlobalTexture("_AudioTexture", globalAudioTex);

                var colSpecs = new (string label, int kind)[]
                {
                    ("ORIGINAL LILTOON", 0),
                    ("DATATEX 60KB", 1),
                    ("DATATEX 128KB", 2),
                    ("BAKED 60KB", 3)
                };

                var cols = new List<SynthColResult>();
                const string tempBakeDir = "Assets/TexZeroP16BenchBakeTemp";

                try
                {
                    for (int c = 0; c < colSpecs.Length; c++)
                    {
                        var spec = colSpecs[c];
                        var localObjs = new List<UnityEngine.Object>();
                        var cr = new SynthColResult { Label = spec.label };

                        Shader lilTrans = Shader.Find("Hidden/lilToonTransparent");
                        Shader lilCutout = Shader.Find("Hidden/lilToonCutout");
                        Shader lilOpaque = Shader.Find("lilToon");

                        Mesh sphereMesh = CreatePrimitiveMeshCopy(PrimitiveType.Sphere, "P16Sphere_" + c);
                        Mesh quadMesh = CreateQuadMesh(16, "P16Quad_" + c);
                        Mesh multiIslandMesh = CreateMultiIslandCurvedMesh("P16MultiIsland_" + c);
                        localObjs.Add(sphereMesh);
                        localObjs.Add(quadMesh);
                        localObjs.Add(multiIslandMesh);

                        Texture2D tGlitMain = CreateTex(imgGlitterMain, "P16GlitMain", localObjs);
                        Texture2D tDisMain = CreateTex(imgDissolveMain, "P16DisMain", localObjs);
                        Texture2D tAlMain = CreateTex(imgAudioMain, "P16AlMain", localObjs);
                        Texture2D tComboMain = CreateTex(imgComboMain, "P16ComboMain", localObjs);
                        Texture2D tGlitCol = CreateTex(imgGlitterColor, "P16GlitColor", localObjs);
                        Texture2D tGlitShape = CreateTex(imgGlitterShape, "P16GlitShape", localObjs);
                        Texture2D tDisMask = CreateTex(imgDissolveMask, "P16DisMask", localObjs);
                        Texture2D tDisNoise = CreateTex(imgDissolveNoise, "P16DisNoise", localObjs);
                        Texture2D tAlMask = CreateTex(imgAudioMask, "P16AlMask", localObjs);
                        Texture2D tBackdrop = CreateTex(imgBackdrop, "P16Backdrop", localObjs);

                        // Row 1 Material: Glitter ON (sphere)
                        Material mGlit = CreateLilMat(lilTrans, "Mat_Glitter", tGlitMain, localObjs);
                        mGlit.SetFloat("_UseGlitter", 1f);
                        mGlit.SetFloat("_GlitterUVMode", 0f);
                        mGlit.SetColor("_GlitterColor", new Color(2.4f, 2.0f, 1.5f, 1f));
                        mGlit.SetTexture("_GlitterColorTex", tGlitCol);
                        mGlit.SetFloat("_GlitterColorTex_UVMode", 0f);
                        mGlit.SetFloat("_GlitterApplyShape", 1f);
                        mGlit.SetTexture("_GlitterShapeTex", tGlitShape);
                        mGlit.SetVector("_GlitterParams1", new Vector4(36f, 36f, 0.34f, 10f));
                        mGlit.SetVector("_GlitterParams2", new Vector4(0f, 0f, 0f, 0.35f)); // speed=0 for deterministic capture
                        mGlit.SetFloat("_GlitterSensitivity", 0.35f);
                        mGlit.SetFloat("_GlitterPostContrast", 1f);
                        mGlit.SetFloat("_GlitterEnableLighting", 0.3f);

                        // Row 2 Material: Dissolve ON (0.45 + orange glowing rim + cutout hole + shadow cutout!)
                        Material mDis = CreateLilMat(lilCutout, "Mat_Dissolve", tDisMain, localObjs);
                        mDis.SetFloat("_Cull", (float)UnityEngine.Rendering.CullMode.Off);
                        mDis.SetVector("_DissolveParams", new Vector4(1f, 0f, 0.45f, 0.11f));
                        mDis.SetColor("_DissolveColor", new Color(3.2f, 1.1f, 0.15f, 1f));
                        mDis.SetTexture("_DissolveMask", tDisMask);
                        mDis.SetTexture("_DissolveNoiseMask", tDisNoise);
                        mDis.SetFloat("_DissolveNoiseStrength", 0.08f);

                        // Row 3 Material: AudioLink ON (global _AudioTexture + _AudioLinkMask + _AudioLink2Emission)
                        Material mAl = CreateLilMat(lilOpaque, "Mat_AudioLink", tAlMain, localObjs);
                        mAl.SetFloat("_UseAudioLink", 1f);
                        mAl.SetVector("_AudioLinkDefaultValue", new Vector4(0.9f, 0f, 0f, 0f));
                        mAl.SetFloat("_AudioLinkUVMode", 3f);
                        mAl.SetTexture("_AudioLinkMask", tAlMask);
                        mAl.SetFloat("_AudioLinkMask_UVMode", 0f);
                        mAl.SetFloat("_AudioLink2Emission", 1f);
                        mAl.SetFloat("_UseEmission", 1f);
                        mAl.SetColor("_EmissionColor", new Color(0.15f, 1.8f, 2.2f, 1f));
                        mAl.SetFloat("_EmissionBlend", 1f);

                        // Row 4 Material: ALL 3 ON simultaneously + Multi-Island UV Repack (verifies UV0 mask alignment!)
                        Material mCombo = CreateLilMat(lilCutout, "Mat_All3Combo", tComboMain, localObjs);
                        mCombo.SetFloat("_Cull", (float)UnityEngine.Rendering.CullMode.Off);
                        // Glitter
                        mCombo.SetFloat("_UseGlitter", 1f);
                        mCombo.SetFloat("_GlitterUVMode", 0f);
                        mCombo.SetColor("_GlitterColor", new Color(2.2f, 1.9f, 1.2f, 1f));
                        mCombo.SetTexture("_GlitterColorTex", tGlitCol);
                        mCombo.SetFloat("_GlitterApplyShape", 1f);
                        mCombo.SetTexture("_GlitterShapeTex", tGlitShape);
                        mCombo.SetVector("_GlitterParams1", new Vector4(28f, 28f, 0.32f, 12f));
                        mCombo.SetVector("_GlitterParams2", new Vector4(0f, 0f, 0f, 0.25f));
                        mCombo.SetFloat("_GlitterEnableLighting", 0.2f);
                        // Dissolve (0.36 cutout ring + glowing magenta-orange border)
                        mCombo.SetVector("_DissolveParams", new Vector4(1f, 0f, 0.36f, 0.09f));
                        mCombo.SetColor("_DissolveColor", new Color(2.8f, 0.45f, 1.6f, 1f));
                        mCombo.SetTexture("_DissolveMask", tDisMask);
                        mCombo.SetTexture("_DissolveNoiseMask", tDisNoise);
                        mCombo.SetFloat("_DissolveNoiseStrength", 0.05f);
                        // AudioLink -> Emission
                        mCombo.SetFloat("_UseAudioLink", 1f);
                        mCombo.SetVector("_AudioLinkDefaultValue", new Vector4(0.9f, 0f, 0f, 0f));
                        mCombo.SetFloat("_AudioLinkUVMode", 3f);
                        mCombo.SetTexture("_AudioLinkMask", tAlMask);
                        mCombo.SetFloat("_AudioLink2Emission", 1f);
                        mCombo.SetFloat("_UseEmission", 1f);
                        mCombo.SetColor("_EmissionColor", new Color(0.15f, 1.5f, 2.0f, 1f));
                        mCombo.SetFloat("_EmissionBlend", 0.9f);

                        // Shadow-receiving neutral backdrop behind Dissolve quad (not part of avatar optimization)
                        Material mBack = new Material(Shader.Find("Standard")) { color = new Color(0.75f, 0.78f, 0.84f, 1f) };
                        mBack.SetFloat("_Glossiness", 0.1f);
                        localObjs.Add(mBack);

                        var av = new GameObject("P16SynthAvatar_" + c);
                        GameObject backdropGo = new GameObject("P16DissolveBackdrop_" + c) { layer = BenchLayer };
                        backdropGo.transform.position = new Vector3(2.5f, 0f, 0.65f);
                        backdropGo.transform.localScale = new Vector3(2.2f, 2.2f, 1f);
                        backdropGo.AddComponent<MeshFilter>().sharedMesh = quadMesh;
                        var backMr = backdropGo.AddComponent<MeshRenderer>();
                        backMr.sharedMaterial = mBack;
                        backMr.receiveShadows = true;
                        backMr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

                        try
                        {
                            // Place the 4 test objects cleanly separated in space
                            MeshRenderer rGlit = AddPart(av, "Row1_Glitter", sphereMesh, mGlit, new Vector3(0.0f, 0.0f, 0.0f), Vector3.one * 1.05f);
                            MeshRenderer rDis = AddPart(av, "Row2_Dissolve", quadMesh, mDis, new Vector3(2.5f, 0.0f, 0.0f), Vector3.one * 1.15f);
                            rDis.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
                            MeshRenderer rAl = AddPart(av, "Row3_AudioLink", sphereMesh, mAl, new Vector3(5.0f, 0.0f, 0.0f), Vector3.one * 1.05f);
                            MeshRenderer rCombo = AddPart(av, "Row4_All3Combo", multiIslandMesh, mCombo, new Vector3(7.5f, 0.0f, 0.0f), Vector3.one * 1.15f);

                            SetLayerRecursively(av, BenchLayer);
                            cr.OrigBytes = TexZeroMaterialConverter.MeasureAvatarUniqueTextureBytes(av, out _);

                            if (spec.kind > 0)
                            {
                                var opt = av.AddComponent<TexZeroAvatarOptimizer>();
                                opt.ApplyProfileDefaultsToCustomFields(TexZeroOptimizationProfile.ExtremeZeroTex);
                                opt.EnableImportanceUvRepack = true;
                                opt.ProtectUnsupportedLilToonFeatures = true;

                                if (spec.kind == 1)
                                {
                                    opt.DefaultMainTexMode = TexZeroMode.AutoHybridDataTex;
                                    opt.DataTexBudget = TexZeroDataTexBudget.Budget60KB;
                                }
                                else if (spec.kind == 2)
                                {
                                    opt.DefaultMainTexMode = TexZeroMode.AutoHybridDataTex;
                                    opt.DataTexBudget = TexZeroDataTexBudget.Budget128KB;
                                }
                                else
                                {
                                    opt.DefaultMainTexMode = TexZeroMode.AutoHybridZeroTex;
                                    opt.PreBakeOutputFolder = tempBakeDir;
                                    TexZeroPackedShaderBaker.PreBakeAllEligibleMaterials(opt);
                                }

                                TexZeroEncodingCache.Clear();
                                var sw = Stopwatch.StartNew();
                                AvatarProcessor.ProcessAvatar(av);
                                sw.Stop();
                                cr.BuildMs = sw.Elapsed.TotalMilliseconds;

                                TexZeroBuildReport rep = TexZeroPlugin.LastBuildReport;
                                if (rep != null)
                                {
                                    cr.ConvertedCount = rep.ConvertedMaterials;
                                    TexZeroMaterialReportEntry comboEntry = rep.Entries.Find(e => e.MaterialName.StartsWith("Mat_All3Combo", StringComparison.Ordinal));
                                    if (comboEntry != null)
                                    {
                                        cr.All3UsedUvRepack = comboEntry.UsedUvRepack;
                                        cr.All3UsedUv0Overwrite = comboEntry.UsedUv0Overwrite;
                                    }
                                }
                            }

                            cr.FinalBytes = TexZeroMaterialConverter.MeasureAvatarUniqueTextureBytes(av, out _);
                            CheckAvatarShaders(av, out cr.ShaderErrors, out cr.ShaderWarnings);

                            // Verify every feature mask texture remained intact
                            cr.MasksIntact =
                                rGlit.sharedMaterial.GetTexture("_GlitterColorTex") != null &&
                                rGlit.sharedMaterial.GetTexture("_GlitterShapeTex") != null &&
                                rDis.sharedMaterial.GetTexture("_DissolveMask") != null &&
                                rDis.sharedMaterial.GetTexture("_DissolveNoiseMask") != null &&
                                rAl.sharedMaterial.GetTexture("_AudioLinkMask") != null &&
                                rCombo.sharedMaterial.GetTexture("_GlitterColorTex") != null &&
                                rCombo.sharedMaterial.GetTexture("_DissolveMask") != null &&
                                rCombo.sharedMaterial.GetTexture("_AudioLinkMask") != null;

                            // Render all 4 rows cleanly
                            cr.Shots[0] = RenderCam(new Vector3(0.0f, 0.15f, -1.95f), new Vector3(0.0f, 0.0f, 0.0f), 34f, 512);
                            cr.Shots[1] = RenderCam(new Vector3(2.25f, 0.20f, -2.05f), new Vector3(2.55f, 0.0f, 0.15f), 38f, 512);
                            cr.Shots[2] = RenderCam(new Vector3(5.0f, 0.15f, -1.95f), new Vector3(5.0f, 0.0f, 0.0f), 34f, 512);
                            cr.Shots[3] = RenderCam(new Vector3(7.5f, 0.10f, -2.00f), new Vector3(7.5f, 0.0f, 0.0f), 36f, 512);

                            cols.Add(cr);
                        }
                        finally
                        {
                            UnityEngine.Object.DestroyImmediate(av);
                            UnityEngine.Object.DestroyImmediate(backdropGo);
                            foreach (UnityEngine.Object o in localObjs)
                                if (o != null) UnityEngine.Object.DestroyImmediate(o);
                        }
                    }
                }
                finally
                {
                    if (AssetDatabase.IsValidFolder(tempBakeDir))
                        AssetDatabase.DeleteAsset(tempBakeDir);
                }

                // Compute PSNR / SSIM vs Original column
                SynthColResult orig = cols[0];
                for (int c = 1; c < cols.Count; c++)
                {
                    for (int r = 0; r < 4; r++)
                    {
                        QualityMetrics q = ImageMetrics.Compute(orig.Shots[r], cols[c].Shots[r]);
                        cols[c].Psnr[r] = q.PsnrRgbDb;
                        cols[c].Ssim[r] = q.Ssim;
                    }
                }

                string[] rowLabels = { "GLITTER ON", "DISSOLVE 0.45", "AUDIOLINK ON", "ALL 3 + UV0" };
                string[] colLabels = new string[cols.Count];
                var grid = new RgbaImage[4, cols.Count];
                var subs = new string[4, cols.Count];
                for (int c = 0; c < cols.Count; c++)
                {
                    SynthColResult cr = cols[c];
                    colLabels[c] = cr.Label;
                    for (int r = 0; r < 4; r++) grid[r, c] = cr.Shots[r].ResizeBilinear(360, 360);
                    if (c == 0)
                    {
                        subs[0, c] = $"VRAM:{VramEstimator.BytesToMegabytes(cr.OrigBytes):F2}MB GLIT REF";
                        subs[1, c] = "DISSOLVE+EDGE+SHADOW REF";
                        subs[2, c] = "AUDIOLINK+MASK REF";
                        subs[3, c] = "ALL3+UV0 ALIGN REF";
                    }
                    else
                    {
                        subs[0, c] = $"{cr.Psnr[0]:F1}DB SSIM:{cr.Ssim[0]:F4}";
                        subs[1, c] = $"{cr.Psnr[1]:F1}DB SSIM:{cr.Ssim[1]:F4}";
                        subs[2, c] = $"{cr.Psnr[2]:F1}DB SSIM:{cr.Ssim[2]:F4}";
                        subs[3, c] = $"{cr.Psnr[3]:F1}DB UV3:{(cr.All3UsedUvRepack && !cr.All3UsedUv0Overwrite ? "OK" : "NO")}";
                    }
                }

                RgbaImage sheet = SimplePngWriter.BuildComparisonGrid(rowLabels, colLabels, grid, subs, cellSize: 360);
                SimplePngWriter.SavePng(pngPath, sheet);
                WriteSynthJson(jsonPath, cols, warmFxcSec, variantCount, abKb, fixed12Errs, fixed12Warns);

                Debug.Log($"[Phase16 Synth] Saved PNG={pngPath} | Fixed12 Err/Warn={fixed12Errs}/{fixed12Warns} | DataTex WarmFXC={warmFxcSec:F2}s Variants={variantCount} AB={abKb:F1}KB");
                foreach (var cr in cols)
                {
                    Debug.Log($"  {cr.Label} | VRAM={VramEstimator.BytesToMegabytes(cr.OrigBytes):F2}->{VramEstimator.BytesToMegabytes(cr.FinalBytes):F2}MB | " +
                              $"Glit={cr.Psnr[0]:F2}dB({cr.Ssim[0]:F4}) Dis={cr.Psnr[1]:F2}dB({cr.Ssim[1]:F4}) Al={cr.Psnr[2]:F2}dB({cr.Ssim[2]:F4}) Combo={cr.Psnr[3]:F2}dB({cr.Ssim[3]:F4}) | " +
                              $"UVRepack={cr.All3UsedUvRepack} UV0Over={cr.All3UsedUv0Overwrite} MasksOK={cr.MasksIntact} Err/Warn={cr.ShaderErrors}/{cr.ShaderWarnings}");
                }
            }
            finally
            {
                Shader.SetGlobalTexture("_AudioTexture", null);
                foreach (var o in ownedGlobal)
                    if (o != null) UnityEngine.Object.DestroyImmediate(o);
                if (keyGo != null) UnityEngine.Object.DestroyImmediate(keyGo);
                if (fillGo != null) UnityEngine.Object.DestroyImmediate(fillGo);
            }
        }

        // =========================================================================================
        // 2. REAL BOOTH OUTFITS PHASE 16 RE-VERIFICATION (ClipGuardMA-Review, local PNG git-excluded)
        // =========================================================================================
        public static void RunRealOutfitsFromCommandLine()
        {
            string pngPath = Environment.GetEnvironmentVariable("TEXZERO_P16_OUTFITS_PNG");
            if (string.IsNullOrEmpty(pngPath))
                pngPath = @"F:\earn-bot\unity-review\TexZero-Review\Benchmarks\real_outfits_phase16_comparison.png";
            string jsonPath = Environment.GetEnvironmentVariable("TEXZERO_P16_OUTFITS_JSON");
            if (string.IsNullOrEmpty(jsonPath))
                jsonPath = Path.Combine(Path.GetDirectoryName(pngPath) ?? ".", "p16_real_outfits_metrics.json");

            RunRealOutfitsBenchmark(pngPath, jsonPath);
        }

        private sealed class RealOutfitMetrics
        {
            public string OutfitLabel;
            public string ModeLabel;
            public string TargetMatName;
            public bool TargetMatConverted;
            public string TargetMatResultShader;
            public bool TargetUsedUvRepack;
            public bool TargetUsedUv0Overwrite;
            public long OrigVramBytes;
            public long FinalVramBytes;
            public long ProfilerTexBytes;
            public int ConvertedCount;
            public int GuardedCount;
            public int SkippedSpecialCount;
            public int SkippedUnsupportedCount;
            public int SkippedEffectCount;
            public int ParticlesBefore;
            public int ParticlesIntact;
            public int ShaderErrors;
            public int ShaderWarnings;
            public double BuildMs;
            public double FullPsnr;
            public double FullSsim;
            public double DetailPsnr;
            public double DetailSsim;
            public double ExtraPsnr; // e.g., Apatite Dissolve=0.45 live activation parity!
            public double ExtraSsim;
            public List<string> RoutingSummary = new List<string>();
            public List<string> SkipSummary = new List<string>();
            public RgbaImage FullShot;
            public RgbaImage DetailShot;
            public RgbaImage ExtraShot;
        }

        public static void RunRealOutfitsBenchmark(string pngPath, string jsonPath)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(pngPath) ?? ".");
            Directory.CreateDirectory(Path.GetDirectoryName(jsonPath) ?? ".");

            SetupStudioLights(out GameObject keyGo, out GameObject fillGo);
            var allMetrics = new List<RealOutfitMetrics>();

            try
            {
                var targets = new (string label, string basePrefab, string addonPrefab, string targetMat, bool testLiveDissolve)[]
                {
                    ("MANUKA+CIT", "Assets/MANUKA/Prefab/MANUKA_lilToon.prefab", "Assets/あいかわらぼ/CitrusWhite/manuka_CitrusWhite.prefab", "white", false),
                    ("CHOC+APAT", "Assets/Amatousagi/Chocolat/Chocolat.prefab", "Assets/Siromori/Apatite/Chocolat/Apatite_A.prefab", "Mat_UV1_Shirts_A", true),
                    ("RURUNE+SM", "Assets/IKUSIA/rurune/Prefab/rurune.prefab", "Assets/あいかわらぼ/SugaryMilk/_Avatar/Rurune/Rurune_SugaryMilk_plaid_pink Variant.prefab", "plaid_pink", false)
                };

                var modeSpecs = new (string label, bool isOriginal, TexZeroDataTexBudget budget)[]
                {
                    ("ORIGINAL", true, TexZeroDataTexBudget.Budget60KB),
                    ("DTEX 60KB (P16)", false, TexZeroDataTexBudget.Budget60KB),
                    ("DTEX 128KB (P16)", false, TexZeroDataTexBudget.Budget128KB),
                    ("DTEX 256KB (P16)", false, TexZeroDataTexBudget.Budget256KB)
                };

                // Rows: MANUKA+CIT (FULL, GLIT), CHOC+APAT (NORM, DIS 0.45), RURUNE+SM (FULL, GLIT) -> 6 rows x 4 cols!
                const int totalRows = 6;
                int totalCols = modeSpecs.Length;
                var grid = new RgbaImage[totalRows, totalCols];
                var subs = new string[totalRows, totalCols];
                string[] rowLabels = { "MANUKA+CIT FULL", "MANUKA+CIT GLIT", "CHOC+APAT NORM", "CHOC+APAT D0.45", "RURUNE+SM FULL", "RURUNE+SM GLIT" };
                string[] colLabels = new string[totalCols];
                for (int c = 0; c < totalCols; c++) colLabels[c] = modeSpecs[c].label;

                for (int t = 0; t < targets.Length; t++)
                {
                    var tgt = targets[t];
                    GameObject basePref = AssetDatabase.LoadAssetAtPath<GameObject>(tgt.basePrefab);
                    GameObject addonPref = AssetDatabase.LoadAssetAtPath<GameObject>(tgt.addonPrefab);
                    if (basePref == null || addonPref == null)
                    {
                        Debug.LogError($"[Phase16 RealOutfits] Prefab missing: base={tgt.basePrefab} addon={tgt.addonPrefab}");
                        continue;
                    }

                    Bounds refBounds = default;
                    bool hasBounds = false;
                    RealOutfitMetrics origM = null;

                    for (int c = 0; c < modeSpecs.Length; c++)
                    {
                        var ms = modeSpecs[c];
                        RealOutfitMetrics res = RunSingleRealOutfitCase(
                            tgt.label, ms.label, basePref, addonPref, tgt.targetMat, tgt.testLiveDissolve,
                            ms.isOriginal, ms.budget, ref refBounds, ref hasBounds);

                        if (c == 0)
                        {
                            origM = res;
                        }
                        else if (origM != null)
                        {
                            if (origM.FullShot != null && res.FullShot != null)
                            {
                                var qf = ImageMetrics.Compute(origM.FullShot, res.FullShot);
                                res.FullPsnr = qf.PsnrRgbDb; res.FullSsim = qf.Ssim;
                            }
                            if (origM.DetailShot != null && res.DetailShot != null)
                            {
                                var qd = ImageMetrics.Compute(origM.DetailShot, res.DetailShot);
                                res.DetailPsnr = qd.PsnrRgbDb; res.DetailSsim = qd.Ssim;
                            }
                            if (origM.ExtraShot != null && res.ExtraShot != null)
                            {
                                var qe = ImageMetrics.Compute(origM.ExtraShot, res.ExtraShot);
                                res.ExtraPsnr = qe.PsnrRgbDb; res.ExtraSsim = qe.Ssim;
                            }
                        }

                        int r0 = t * 2;
                        int r1 = t * 2 + 1;
                        if (tgt.testLiveDissolve)
                        {
                            // For Apatite: Row 0 = Normal Shirt Close-up/Body, Row 1 = Dissolve=0.45 active Close-up!
                            grid[r0, c] = res.FullShot.ResizeBilinear(320, 320);
                            grid[r1, c] = (res.ExtraShot ?? res.DetailShot).ResizeBilinear(320, 320);
                            if (c == 0)
                            {
                                subs[r0, c] = $"VRAM:{VramEstimator.BytesToMegabytes(res.FinalVramBytes):F2}MB NORM REF";
                                subs[r1, c] = "SHIRT DISSOLVE 0.45 REF";
                            }
                            else
                            {
                                double drop = res.OrigVramBytes > 0 ? 100.0 * (1.0 - (double)res.FinalVramBytes / res.OrigVramBytes) : 0.0;
                                subs[r0, c] = $"{VramEstimator.BytesToMegabytes(res.FinalVramBytes):F2}MB (-{drop:F0}%) {res.FullPsnr:F1}DB";
                                subs[r1, c] = $"D0.45:{res.ExtraPsnr:F1}DB CONV:{(res.TargetMatConverted ? "YES" : "NO")}";
                            }
                        }
                        else
                        {
                            grid[r0, c] = res.FullShot.ResizeBilinear(320, 320);
                            grid[r1, c] = res.DetailShot.ResizeBilinear(320, 320);
                            if (c == 0)
                            {
                                subs[r0, c] = $"VRAM:{VramEstimator.BytesToMegabytes(res.FinalVramBytes):F2}MB REF";
                                subs[r1, c] = $"GLITTER REF PS:{res.ParticlesBefore}";
                            }
                            else
                            {
                                double drop = res.OrigVramBytes > 0 ? 100.0 * (1.0 - (double)res.FinalVramBytes / res.OrigVramBytes) : 0.0;
                                subs[r0, c] = $"{VramEstimator.BytesToMegabytes(res.FinalVramBytes):F2}MB (-{drop:F0}%) {res.FullPsnr:F1}DB";
                                subs[r1, c] = $"GLIT:{res.DetailPsnr:F1}DB PS:{res.ParticlesIntact}/{res.ParticlesBefore}";
                            }
                        }

                        allMetrics.Add(res);
                        Debug.Log($"[Phase16 RealOutfit] {res.OutfitLabel} | {res.ModeLabel} | VRAM={VramEstimator.BytesToMegabytes(res.OrigVramBytes):F2}->{VramEstimator.BytesToMegabytes(res.FinalVramBytes):F2}MB | " +
                                  $"Target({res.TargetMatName}) Conv={res.TargetMatConverted} Shader={res.TargetMatResultShader} UVR={res.TargetUsedUvRepack} UV0Over={res.TargetUsedUv0Overwrite} | " +
                                  $"Conv={res.ConvertedCount} Skip(Spec={res.SkippedSpecialCount},Feat={res.SkippedUnsupportedCount},Fx={res.SkippedEffectCount}) PS={res.ParticlesIntact}/{res.ParticlesBefore} | " +
                                  $"Full={res.FullPsnr:F2}dB Detail={res.DetailPsnr:F2}dB Extra={res.ExtraPsnr:F2}dB | Err/Warn={res.ShaderErrors}/{res.ShaderWarnings}");
                    }
                }

                RgbaImage sheet = SimplePngWriter.BuildComparisonGrid(rowLabels, colLabels, grid, subs, cellSize: 320);
                SimplePngWriter.SavePng(pngPath, sheet);
                WriteRealOutfitsJson(jsonPath, allMetrics);
                Debug.Log($"[Phase16 RealOutfits] Saved PNG={pngPath} JSON={jsonPath}");
            }
            finally
            {
                if (keyGo != null) UnityEngine.Object.DestroyImmediate(keyGo);
                if (fillGo != null) UnityEngine.Object.DestroyImmediate(fillGo);
            }
        }

        private static RealOutfitMetrics RunSingleRealOutfitCase(
            string outfitLabel,
            string modeLabel,
            GameObject basePrefab,
            GameObject addonPrefab,
            string targetMatName,
            bool testLiveDissolve,
            bool isOriginal,
            TexZeroDataTexBudget budget,
            ref Bounds refBounds,
            ref bool hasBounds)
        {
            GameObject inst = UnityEngine.Object.Instantiate(basePrefab);
            inst.name = "P16Real_" + SanitizeName(outfitLabel);
            inst.transform.position = Vector3.zero;
            inst.transform.rotation = Quaternion.identity;

            GameObject addon = UnityEngine.Object.Instantiate(addonPrefab, inst.transform);
            addon.transform.localPosition = Vector3.zero;
            addon.transform.localRotation = Quaternion.identity;
            addon.transform.localScale = Vector3.one;

            try
            {
                int psBefore = inst.GetComponentsInChildren<ParticleSystemRenderer>(true).Length;
                long origBytes = TexZeroMaterialConverter.MeasureAvatarUniqueTextureBytes(inst, out _);

                if (!isOriginal)
                {
                    var opt = inst.AddComponent<TexZeroAvatarOptimizer>();
                    opt.ApplyProfileDefaultsToCustomFields(TexZeroOptimizationProfile.ExtremeZeroTex);
                    opt.DefaultMainTexMode = TexZeroMode.AutoHybridDataTex;
                    opt.DataTexBudget = budget;
                    opt.ProtectUnsupportedLilToonFeatures = true;
                }

                TexZeroEncodingCache.Clear();
                var sw = Stopwatch.StartNew();
                AvatarProcessor.ProcessAvatar(inst);
                sw.Stop();

                // Verify particles intact
                ParticleSystemRenderer[] psAfter = inst.GetComponentsInChildren<ParticleSystemRenderer>(true);
                int psIntact = 0;
                foreach (var psr in psAfter)
                {
                    bool clean = true;
                    if (psr.sharedMaterials != null)
                    {
                        foreach (Material pm in psr.sharedMaterials)
                        {
                            if (pm != null && pm.shader != null &&
                                (pm.shader.name.StartsWith("TexZero/", StringComparison.Ordinal) ||
                                 pm.shader.name.StartsWith("Hidden/TexZero/", StringComparison.Ordinal)))
                                clean = false;
                        }
                    }
                    if (clean) psIntact++;
                }

                var m = new RealOutfitMetrics
                {
                    OutfitLabel = outfitLabel,
                    ModeLabel = modeLabel,
                    TargetMatName = targetMatName,
                    OrigVramBytes = origBytes,
                    FinalVramBytes = TexZeroMaterialConverter.MeasureAvatarUniqueTextureBytes(inst, out _),
                    ProfilerTexBytes = MeasureAvatarProfilerTextureBytes(inst),
                    ParticlesBefore = psBefore,
                    ParticlesIntact = psIntact,
                    BuildMs = sw.Elapsed.TotalMilliseconds
                };

                // Inspect target material state on rendered avatar
                var targetMaterialsOnAvatar = new List<Material>();
                foreach (Renderer r in inst.GetComponentsInChildren<Renderer>(true))
                {
                    if (r == null || !TexZeroShaderResolver.IsEligibleMeshRenderer(r)) continue;
                    foreach (Material mat in r.sharedMaterials)
                    {
                        if (mat == null) continue;
                        if (mat.name.StartsWith(targetMatName, StringComparison.OrdinalIgnoreCase))
                        {
                            if (!targetMaterialsOnAvatar.Contains(mat))
                                targetMaterialsOnAvatar.Add(mat);
                            m.TargetMatResultShader = mat.shader != null ? mat.shader.name : "<null>";
                            if (m.TargetMatResultShader.StartsWith("TexZero/", StringComparison.Ordinal))
                                m.TargetMatConverted = true;
                        }
                    }
                }

                if (!isOriginal && TexZeroPlugin.LastBuildReport != null)
                {
                    TexZeroBuildReport rep = TexZeroPlugin.LastBuildReport;
                    m.ConvertedCount = rep.ConvertedMaterials;
                    m.GuardedCount = rep.GuardedMaterials;
                    foreach (var e in rep.Entries)
                    {
                        m.RoutingSummary.Add($"{e.MaterialName}->{e.AppliedMode} (UVR={e.UsedUvRepack},UV0={e.UsedUv0Overwrite}, {e.Note})");
                        if (e.MaterialName.StartsWith(targetMatName, StringComparison.OrdinalIgnoreCase))
                        {
                            m.TargetUsedUvRepack = e.UsedUvRepack;
                            m.TargetUsedUv0Overwrite = e.UsedUv0Overwrite;
                        }
                    }
                    foreach (var sk in rep.SkippedMaterials)
                    {
                        if (sk.Category == TexZeroSkipCategory.SpecialLilToonVariant) m.SkippedSpecialCount++;
                        else if (sk.Category == TexZeroSkipCategory.UnsupportedLilToonFeature) m.SkippedUnsupportedCount++;
                        else if (sk.Category == TexZeroSkipCategory.EffectRenderer) m.SkippedEffectCount++;
                        m.SkipSummary.Add($"{sk.MaterialName} ({sk.ShaderName}): {sk.SkipCode}");
                    }
                }

                CheckAvatarShaders(inst, out m.ShaderErrors, out m.ShaderWarnings);

                SetLayerRecursively(inst, BenchLayer);
                Bounds b = ComputeAvatarBounds(inst, out _, out _);
                if (!hasBounds) { refBounds = b; hasBounds = true; }

                float h = Mathf.Max(0.5f, refBounds.size.y);
                float cx = refBounds.center.x;
                float cz = refBounds.center.z;
                float baseY = refBounds.min.y;

                // Freeze glitter speed to 0 on ALL materials so original and converted capture identical static sparkle frames
                foreach (Renderer r in inst.GetComponentsInChildren<Renderer>(true))
                {
                    if (r == null) continue;
                    foreach (Material mat in r.sharedMaterials)
                    {
                        if (mat != null && mat.HasProperty("_GlitterParams2"))
                        {
                            Vector4 gp2 = mat.GetVector("_GlitterParams2");
                            if (Mathf.Abs(gp2.x) > 1e-5f)
                            {
                                gp2.x = 0f;
                                mat.SetVector("_GlitterParams2", gp2);
                            }
                        }
                    }
                }

                m.FullShot = RenderCam(new Vector3(cx, baseY + h * 0.52f, cz + h * 1.48f), new Vector3(cx, baseY + h * 0.50f, cz), 38f, 512);
                m.DetailShot = RenderCam(new Vector3(cx, baseY + h * 0.62f, cz + h * 0.68f), new Vector3(cx, baseY + h * 0.60f, cz), 32f, 512);

                if (testLiveDissolve && targetMaterialsOnAvatar.Count > 0)
                {
                    // Activate Dissolve=0.45 live on the shirt (both Main2nd LayerDissolve AND main Dissolve if Cutout/Transparent)
                    foreach (Material sm in targetMaterialsOnAvatar)
                    {
                        if (sm.HasProperty("_Main2ndDissolveParams"))
                        {
                            Vector4 p2 = sm.GetVector("_Main2ndDissolveParams");
                            sm.SetVector("_Main2ndDissolveParams", new Vector4(p2.x > 0.5f ? p2.x : 1f, p2.y, 0.45f, 0.10f));
                        }
                        if (sm.HasProperty("_Main2ndDissolveColor"))
                            sm.SetColor("_Main2ndDissolveColor", new Color(2.4f, 0.85f, 0.25f, 1f));
                        if (sm.HasProperty("_DissolveParams"))
                            sm.SetVector("_DissolveParams", new Vector4(1f, 0f, 0.45f, 0.10f));
                        if (sm.HasProperty("_DissolveColor"))
                            sm.SetColor("_DissolveColor", new Color(2.4f, 0.85f, 0.25f, 1f));
                    }
                    m.ExtraShot = RenderCam(new Vector3(cx, baseY + h * 0.64f, cz + h * 0.62f), new Vector3(cx, baseY + h * 0.63f, cz), 30f, 512);
                }

                return m;
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(inst);
            }
        }

        // =========================================================================================
        // HELPERS
        // =========================================================================================
        private static void MeasureDataTexFxcMetrics(out double warmSec, out int variantCount, out double abKb, out int fixed12Errs, out int fixed12Warns)
        {
            fixed12Errs = 0; fixed12Warns = 0;
            LilToonRenderVariant[] allVars =
            {
                LilToonRenderVariant.Opaque, LilToonRenderVariant.OpaqueOutline,
                LilToonRenderVariant.Cutout, LilToonRenderVariant.CutoutOutline,
                LilToonRenderVariant.Transparent, LilToonRenderVariant.TransparentOutline
            };
            foreach (var v in allVars)
            {
                foreach (Shader sh in new[] { TexZeroShaderResolver.FindFixedShader(v), TexZeroShaderResolver.FindDataTexShader(v) })
                {
                    if (sh == null) { fixed12Errs++; continue; }
                    foreach (ShaderMessage msg in ShaderUtil.GetShaderMessages(sh))
                    {
                        if (msg.severity == UnityEditor.Rendering.ShaderCompilerMessageSeverity.Error) fixed12Errs++;
                        else if (msg.severity == UnityEditor.Rendering.ShaderCompilerMessageSeverity.Warning) fixed12Warns++;
                    }
                }
            }

            warmSec = -1; variantCount = 0; abKb = 0;
            Shader shDt = TexZeroShaderResolver.FindDataTexShader(LilToonRenderVariant.TransparentOutline);
            string shaderPath = shDt != null ? AssetDatabase.GetAssetPath(shDt) : null;
            if (string.IsNullOrEmpty(shaderPath)) return;

            string outDir = Path.Combine(Path.GetTempPath(), "TexZeroP16Fxc_" + Guid.NewGuid().ToString("N"));
            bool prevStrip = TexZeroShaderVariantStripper.Enabled;
            bool prevLow = TexZeroShaderVariantStripper.StripLowPriorityAddVariants;
            try
            {
                Directory.CreateDirectory(outDir);
                TexZeroShaderVariantStripper.Enabled = true;
                TexZeroShaderVariantStripper.StripLowPriorityAddVariants = true;

                var builds = new[] { new AssetBundleBuild { assetBundleName = "p16_dt_trans_outline.ab", assetNames = new[] { shaderPath } } };
                // Warmup pass
                BuildPipeline.BuildAssetBundles(outDir, builds, BuildAssetBundleOptions.ChunkBasedCompression | BuildAssetBundleOptions.ForceRebuildAssetBundle, BuildTarget.StandaloneWindows64);
                // Measured warm pass
                TexZeroShaderVariantStripper.ResetStats();
                var sw = Stopwatch.StartNew();
                BuildPipeline.BuildAssetBundles(outDir, builds, BuildAssetBundleOptions.ChunkBasedCompression | BuildAssetBundleOptions.ForceRebuildAssetBundle, BuildTarget.StandaloneWindows64);
                sw.Stop();
                warmSec = sw.Elapsed.TotalSeconds;
                variantCount = TexZeroShaderVariantStripper.LastBuildRemainingVariants;
                abKb = new FileInfo(Path.Combine(outDir, "p16_dt_trans_outline.ab")).Length / 1024.0;
            }
            finally
            {
                TexZeroShaderVariantStripper.Enabled = prevStrip;
                TexZeroShaderVariantStripper.StripLowPriorityAddVariants = prevLow;
                if (Directory.Exists(outDir)) { try { Directory.Delete(outDir, true); } catch { } }
            }
        }

        private static MeshRenderer AddPart(GameObject parent, string name, Mesh mesh, Material mat, Vector3 pos, Vector3 scale)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent.transform, false);
            go.transform.localPosition = pos;
            go.transform.localScale = scale;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            return mr;
        }

        private static Material CreateLilMat(Shader sh, string name, Texture2D mainTex, List<UnityEngine.Object> owned)
        {
            var m = new Material(sh) { name = name };
            m.SetTexture("_MainTex", mainTex);
            m.SetColor("_Color", Color.white);
            owned.Add(m);
            return m;
        }

        private static Texture2D CreateTex(RgbaImage img, string name, List<UnityEngine.Object> owned)
        {
            Texture2D t = TexZeroTextureReader.ToUnityTexture(img, name);
            t.filterMode = FilterMode.Bilinear;
            owned.Add(t);
            return t;
        }

        private static RgbaImage CreateSolid(int size, Float4 c)
        {
            var img = new RgbaImage(size, size);
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                    img.SetPixel(x, y, c);
            return img;
        }

        private static RgbaImage CreateDualGlitterColorMask(int size)
        {
            var img = new RgbaImage(size, size);
            for (int y = 0; y < size; y++)
            {
                float v = y / (float)(size - 1);
                for (int x = 0; x < size; x++)
                {
                    float u = x / (float)(size - 1);
                    bool goldBand = ((int)(u * 4f) + (int)(v * 4f)) % 2 == 0;
                    img.SetPixel(x, y, goldBand ? new Float4(1f, 0.86f, 0.28f, 1f) : new Float4(0.30f, 0.88f, 1f, 1f));
                }
            }
            return img;
        }

        private static RgbaImage CreateStarGlitterShape(int size)
        {
            var img = new RgbaImage(size, size);
            for (int y = 0; y < size; y++)
            {
                float dy = (y / (float)(size - 1)) * 2f - 1f;
                for (int x = 0; x < size; x++)
                {
                    float dx = (x / (float)(size - 1)) * 2f - 1f;
                    float ax = Math.Abs(dx), ay = Math.Abs(dy);
                    float star = (ax + ay < 0.75f || (ax < 0.16f && ay < 0.95f) || (ay < 0.16f && ax < 0.95f)) ? 1f : 0f;
                    img.SetPixel(x, y, new Float4(1f, 1f, 1f, star));
                }
            }
            return img;
        }

        private static RgbaImage CreateRadialWaveMask(int size)
        {
            var img = new RgbaImage(size, size);
            for (int y = 0; y < size; y++)
            {
                float v = (y / (float)(size - 1)) * 2f - 1f;
                for (int x = 0; x < size; x++)
                {
                    float u = (x / (float)(size - 1)) * 2f - 1f;
                    float r = (float)Math.Sqrt(u * u + v * v);
                    float ang = (float)Math.Atan2(v, u);
                    float val = Mathf.Clamp01(r * 0.78f + 0.08f * (float)Math.Sin(ang * 5.0));
                    img.SetPixel(x, y, new Float4(val, val, val, 1f));
                }
            }
            return img;
        }

        private static RgbaImage CreateNoiseMask(int size)
        {
            var img = new RgbaImage(size, size);
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float n = 0.5f + 0.25f * (float)Math.Sin(x * 0.37 + y * 0.23) + 0.20f * (float)Math.Cos(x * 0.61 - y * 0.47);
                    n = Mathf.Clamp01(n);
                    img.SetPixel(x, y, new Float4(n, n, n, 1f));
                }
            }
            return img;
        }

        private static RgbaImage CreateAudioLinkZoneMask(int size)
        {
            var img = new RgbaImage(size, size);
            for (int y = 0; y < size; y++)
            {
                float v = y / (float)(size - 1);
                for (int x = 0; x < size; x++)
                {
                    float u = x / (float)(size - 1);
                    float dx = u - 0.5f, dy = v - 0.5f;
                    float ring = (float)Math.Sqrt(dx * dx + dy * dy);
                    bool band = (ring > 0.14f && ring < 0.28f) || (ring > 0.36f && ring < 0.46f) || ((int)(u * 8f) % 2 == 0 && Math.Abs(dy) < 0.06f);
                    float delay = Mathf.Clamp01(u);
                    float freq = Mathf.Clamp01(v * 0.5f);
                    img.SetPixel(x, y, new Float4(delay, freq, band ? 1f : 0f, 1f));
                }
            }
            return img;
        }

        private static Mesh CreatePrimitiveMeshCopy(PrimitiveType type, string name)
        {
            var tmp = GameObject.CreatePrimitive(type);
            try
            {
                Mesh copy = UnityEngine.Object.Instantiate(tmp.GetComponent<MeshFilter>().sharedMesh);
                copy.name = name;
                return copy;
            }
            finally { UnityEngine.Object.DestroyImmediate(tmp); }
        }

        private static Mesh CreateQuadMesh(int segments, string name)
        {
            MeshGeometryData data = ProceduralTextureFactory.CreateSubdividedQuadMesh(segments);
            var mesh = new Mesh { name = name };
            var verts = new Vector3[data.Positions.Count];
            var norms = new Vector3[data.Normals.Count];
            var uvs = new Vector2[data.Uv0.Count];
            for (int i = 0; i < verts.Length; i++)
            {
                verts[i] = new Vector3(data.Positions[i].X, data.Positions[i].Y, data.Positions[i].Z);
                norms[i] = new Vector3(data.Normals[i].X, data.Normals[i].Y, data.Normals[i].Z);
                uvs[i] = new Vector2(data.Uv0[i].X, data.Uv0[i].Y);
            }
            mesh.vertices = verts;
            mesh.normals = norms;
            mesh.uv = uvs;
            mesh.triangles = data.SubmeshTriangles[0];
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>
        /// Builds a 2-island curved mesh whose UV0 covers only two asymmetric islands (guaranteeing
        /// UvImportanceRepacker triggers and produces genuinely shifted/rescaled UV3 coordinates!).
        /// </summary>
        private static Mesh CreateMultiIslandCurvedMesh(string name)
        {
            var verts = new List<Vector3>();
            var norms = new List<Vector3>();
            var uvs = new List<Vector2>();
            var tris = new List<int>();

            void AddIsland(float x0, float x1, float u0, float u1, float v0, float v1)
            {
                const int seg = 10;
                int baseV = verts.Count;
                for (int iy = 0; iy <= seg; iy++)
                {
                    float ty = iy / (float)seg;
                    float y = Mathf.Lerp(-0.5f, 0.5f, ty);
                    for (int ix = 0; ix <= seg; ix++)
                    {
                        float tx = ix / (float)seg;
                        float x = Mathf.Lerp(x0, x1, tx);
                        float z = -0.14f * Mathf.Cos(x * Mathf.PI);
                        verts.Add(new Vector3(x, y, z));
                        norms.Add(new Vector3(Mathf.Sin(x * Mathf.PI) * 0.35f, 0f, -1f).normalized);
                        uvs.Add(new Vector2(Mathf.Lerp(u0, u1, tx), Mathf.Lerp(v0, v1, ty)));
                    }
                }
                int row = seg + 1;
                for (int iy = 0; iy < seg; iy++)
                {
                    for (int ix = 0; ix < seg; ix++)
                    {
                        int a = baseV + iy * row + ix;
                        int b = a + 1;
                        int c = a + row;
                        int d = c + 1;
                        tris.Add(a); tris.Add(c); tris.Add(b);
                        tris.Add(b); tris.Add(c); tris.Add(d);
                    }
                }
            }

            // Asymmetric UV0 regions -> forces UV Importance Repack to strongly relocate & rescale islands!
            AddIsland(-0.52f, -0.02f, 0.05f, 0.42f, 0.08f, 0.90f);
            AddIsland( 0.02f,  0.52f, 0.58f, 0.95f, 0.12f, 0.92f);

            var m = new Mesh { name = name };
            m.SetVertices(verts);
            m.SetNormals(norms);
            m.SetUVs(0, uvs);
            m.SetTriangles(tris, 0);
            m.RecalculateBounds();
            return m;
        }

        private static void SetupStudioLightsWithShadows(out GameObject keyGo, out GameObject fillGo)
        {
            keyGo = new GameObject("P16KeyLightShadow");
            var key = keyGo.AddComponent<Light>();
            key.type = LightType.Directional;
            key.intensity = 1.15f;
            key.color = new Color(1.0f, 0.98f, 0.96f);
            key.shadows = LightShadows.Hard;
            key.shadowStrength = 0.85f;
            key.shadowBias = 0.01f;
            keyGo.transform.rotation = Quaternion.Euler(22f, 20f, 0f);

            fillGo = new GameObject("P16FillLight");
            var fill = fillGo.AddComponent<Light>();
            fill.type = LightType.Directional;
            fill.intensity = 0.40f;
            fill.color = new Color(0.88f, 0.92f, 1.0f);
            fillGo.transform.rotation = Quaternion.Euler(14f, -150f, 0f);

            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.42f, 0.43f, 0.46f);
        }

        private static void SetupStudioLights(out GameObject keyGo, out GameObject fillGo)
        {
            keyGo = new GameObject("P16KeyLight");
            var key = keyGo.AddComponent<Light>();
            key.type = LightType.Directional;
            key.intensity = 1.15f;
            key.color = new Color(1.0f, 0.98f, 0.96f);
            keyGo.transform.rotation = Quaternion.Euler(28f, 155f, 0f);

            fillGo = new GameObject("P16FillLight");
            var fill = fillGo.AddComponent<Light>();
            fill.type = LightType.Directional;
            fill.intensity = 0.45f;
            fill.color = new Color(0.88f, 0.92f, 1.0f);
            fillGo.transform.rotation = Quaternion.Euler(12f, -145f, 0f);

            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.45f, 0.45f, 0.48f);
        }

        private static RgbaImage RenderCam(Vector3 camPos, Vector3 lookAt, float fov, int size)
        {
            var camGo = new GameObject("P16RenderCam");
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
                cam.backgroundColor = new Color(0.14f, 0.16f, 0.20f, 1f);
                cam.cullingMask = 1 << BenchLayer;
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

        private static Bounds ComputeAvatarBounds(GameObject root, out int activeTris, out int totalBlendShapes)
        {
            activeTris = 0; totalBlendShapes = 0;
            bool hasBounds = false;
            var bounds = new Bounds(Vector3.zero, Vector3.one);
            foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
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

        private static long MeasureAvatarProfilerTextureBytes(GameObject root)
        {
            long sum = 0L;
            var seen = new HashSet<Texture>();
            foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
            {
                if (r == null) continue;
                foreach (Material m in r.sharedMaterials)
                {
                    if (m == null) continue;
                    foreach (string tp in m.GetTexturePropertyNames())
                    {
                        Texture t = m.GetTexture(tp);
                        if (t != null && seen.Add(t))
                            sum += Profiler.GetRuntimeMemorySizeLong(t);
                    }
                }
            }
            return sum;
        }

        private static void CheckAvatarShaders(GameObject root, out int errs, out int warns)
        {
            errs = 0; warns = 0;
            var seen = new HashSet<Shader>();
            foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
            {
                if (r == null) continue;
                foreach (Material m in r.sharedMaterials)
                {
                    if (m == null || m.shader == null || !seen.Add(m.shader)) continue;
                    if (m.shader.name.StartsWith("TexZero/") || m.shader.name.StartsWith("Hidden/TexZero/"))
                    {
                        foreach (ShaderMessage msg in ShaderUtil.GetShaderMessages(m.shader))
                        {
                            if (msg.severity == UnityEditor.Rendering.ShaderCompilerMessageSeverity.Error) errs++;
                            else if (msg.severity == UnityEditor.Rendering.ShaderCompilerMessageSeverity.Warning) warns++;
                        }
                    }
                }
            }
        }

        private static void SetLayerRecursively(GameObject go, int layer)
        {
            if (go == null) return;
            go.layer = layer;
            foreach (Transform ch in go.transform) SetLayerRecursively(ch.gameObject, layer);
        }

        private static string SanitizeName(string s)
        {
            var sb = new StringBuilder(s.Length);
            foreach (char ch in s) sb.Append(char.IsLetterOrDigit(ch) ? ch : '_');
            return sb.ToString();
        }

        private static string Esc(string s) => s == null ? "" : s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r", " ").Replace("\n", " ");

        private static void WriteSynthJson(string path, List<SynthColResult> cols, double warmFxcSec, int variants, double abKb, int fixed12Errs, int fixed12Warns)
        {
            var sb = new StringBuilder();
            sb.AppendLine("{");
            sb.AppendLine($"  \"unity\": \"{Esc(Application.unityVersion)}\",");
            sb.AppendLine($"  \"gpu\": \"{Esc(SystemInfo.graphicsDeviceName)}\",");
            sb.AppendLine($"  \"fixed12Errors\": {fixed12Errs}, \"fixed12Warnings\": {fixed12Warns},");
            sb.AppendLine($"  \"dataTexWarmFxcSec\": {warmFxcSec:F3}, \"dataTexVariants\": {variants}, \"dataTexAbKb\": {abKb:F1},");
            sb.AppendLine("  \"columns\": [");
            for (int i = 0; i < cols.Count; i++)
            {
                var c = cols[i];
                sb.AppendLine("    {");
                sb.AppendLine($"      \"label\": \"{Esc(c.Label)}\",");
                sb.AppendLine($"      \"origMB\": {VramEstimator.BytesToMegabytes(c.OrigBytes):F3}, \"finalMB\": {VramEstimator.BytesToMegabytes(c.FinalBytes):F3},");
                sb.AppendLine($"      \"converted\": {c.ConvertedCount}, \"shaderErrors\": {c.ShaderErrors}, \"shaderWarnings\": {c.ShaderWarnings},");
                sb.AppendLine($"      \"all3UvRepack\": {(c.All3UsedUvRepack ? "true" : "false")}, \"all3Uv0Overwrite\": {(c.All3UsedUv0Overwrite ? "true" : "false")}, \"masksIntact\": {(c.MasksIntact ? "true" : "false")},");
                sb.AppendLine($"      \"buildMs\": {c.BuildMs:F1},");
                sb.AppendLine($"      \"glitterPsnr\": {c.Psnr[0]:F2}, \"glitterSsim\": {c.Ssim[0]:F4},");
                sb.AppendLine($"      \"dissolvePsnr\": {c.Psnr[1]:F2}, \"dissolveSsim\": {c.Ssim[1]:F4},");
                sb.AppendLine($"      \"audioLinkPsnr\": {c.Psnr[2]:F2}, \"audioLinkSsim\": {c.Ssim[2]:F4},");
                sb.AppendLine($"      \"comboPsnr\": {c.Psnr[3]:F2}, \"comboSsim\": {c.Ssim[3]:F4}");
                sb.AppendLine(i + 1 < cols.Count ? "    }," : "    }");
            }
            sb.AppendLine("  ]");
            sb.AppendLine("}");
            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
        }

        private static void WriteRealOutfitsJson(string path, List<RealOutfitMetrics> items)
        {
            var sb = new StringBuilder();
            sb.AppendLine("{");
            sb.AppendLine($"  \"unity\": \"{Esc(Application.unityVersion)}\",");
            sb.AppendLine($"  \"gpu\": \"{Esc(SystemInfo.graphicsDeviceName)}\",");
            sb.AppendLine("  \"results\": [");
            for (int i = 0; i < items.Count; i++)
            {
                var r = items[i];
                sb.AppendLine("    {");
                sb.AppendLine($"      \"outfit\": \"{Esc(r.OutfitLabel)}\", \"mode\": \"{Esc(r.ModeLabel)}\",");
                sb.AppendLine($"      \"targetMat\": \"{Esc(r.TargetMatName)}\", \"targetConverted\": {(r.TargetMatConverted ? "true" : "false")}, \"targetShader\": \"{Esc(r.TargetMatResultShader)}\",");
                sb.AppendLine($"      \"targetUvRepack\": {(r.TargetUsedUvRepack ? "true" : "false")}, \"targetUv0Overwrite\": {(r.TargetUsedUv0Overwrite ? "true" : "false")},");
                sb.AppendLine($"      \"origVramMB\": {VramEstimator.BytesToMegabytes(r.OrigVramBytes):F3}, \"finalVramMB\": {VramEstimator.BytesToMegabytes(r.FinalVramBytes):F3}, \"profilerTexMB\": {VramEstimator.BytesToMegabytes(r.ProfilerTexBytes):F3},");
                sb.AppendLine($"      \"converted\": {r.ConvertedCount}, \"guarded\": {r.GuardedCount}, \"skippedSpecial\": {r.SkippedSpecialCount}, \"skippedUnsupported\": {r.SkippedUnsupportedCount}, \"skippedEffect\": {r.SkippedEffectCount},");
                sb.AppendLine($"      \"particlesBefore\": {r.ParticlesBefore}, \"particlesIntact\": {r.ParticlesIntact},");
                sb.AppendLine($"      \"shaderErrors\": {r.ShaderErrors}, \"shaderWarnings\": {r.ShaderWarnings}, \"buildMs\": {r.BuildMs:F1},");
                sb.AppendLine($"      \"fullPsnr\": {r.FullPsnr:F2}, \"fullSsim\": {r.FullSsim:F4},");
                sb.AppendLine($"      \"detailPsnr\": {r.DetailPsnr:F2}, \"detailSsim\": {r.DetailSsim:F4},");
                sb.AppendLine($"      \"extraPsnr\": {r.ExtraPsnr:F2}, \"extraSsim\": {r.ExtraSsim:F4},");
                sb.Append("      \"skips\": [");
                for (int k = 0; k < r.SkipSummary.Count; k++)
                {
                    if (k > 0) sb.Append(", ");
                    sb.Append($"\"{Esc(r.SkipSummary[k])}\"");
                }
                sb.AppendLine("]");
                sb.AppendLine(i + 1 < items.Count ? "    }," : "    }");
            }
            sb.AppendLine("  ]");
            sb.AppendLine("}");
            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
        }
    }
}
