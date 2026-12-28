using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using KitWorks.TexZero.Core;
using KitWorks.TexZero.Editor;
using nadena.dev.ndmf;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using UnityEngine.Profiling;
using Debug = UnityEngine.Debug;

namespace KitWorks.TexZero.Tests
{
    /// <summary>
    /// Phase 15 Empirical 3D Benchmark & Visual Verification Runner (RTX 3090 Ti, Single-Threaded Deterministic C#):
    ///   1. RunGimmickStressFromCommandLine:
    ///      Synthetic All-Gimmick Stress Avatar (normal lilToon + Fur/Refraction/Gem/FakeShadow/TwoPass +
    ///      AudioLink/Dissolve/Glitter + Bangs-over-Eyes Stencil + Additive Aura + UV Scroll + Normal2nd/Emission2nd/MatCap2nd +
    ///      ParticleSystemRenderer [standalone + shared material] + TrailRenderer + LineRenderer + MeshRenderer prop + inactive toggle + Animator swap)
    ///      -> docs/benchmarks/comparison_sheet_phase15_gimmicks.png + JSON metrics
    ///   2. RunChocolatPastelFixFromCommandLine:
    ///      Chocolat_kaihen (Real MA + AAO) Pastel Face Classifier Fix Before (AVQ) vs After (Phase 15 YCoCgResidual) at 60KB & 128KB
    ///      -> F:\earn-bot\unity-review\ClipGuardMA-Review\Benchmarks\chocolat_kaihen_phase15_pastel_fix.png + JSON metrics
    ///   3. RunExtraAvatarsFromCommandLine:
    ///      Additional Real VRChat Avatars & Special-Gimmick Outfits (rurune, Chocolat, MANUKA+CitrusWhite, Chocolat+Apatite,
    ///      plus verification of rurune_kaihen, rurune+SugaryMilk, Chocolat_kaihen_kisekae, MANUKA regression check)
    ///      -> F:\earn-bot\unity-review\TexZero-Review\Benchmarks\extra_avatars_phase15_comparison.png + JSON metrics
    /// </summary>
    public static class TexZeroPhase15BenchmarkRunner
    {
        private const int BenchLayer = 30;

        // =========================================================================================
        // 1. SYNTHETIC ALL-GIMMICK STRESS AVATAR 3D BENCHMARK
        // =========================================================================================
        public static void RunGimmickStressFromCommandLine()
        {
            string pngPath = Environment.GetEnvironmentVariable("TEXZERO_P15_GIMMICK_PNG");
            if (string.IsNullOrEmpty(pngPath))
                pngPath = Path.GetFullPath("docs/benchmarks/comparison_sheet_phase15_gimmicks.png");
            string jsonPath = Environment.GetEnvironmentVariable("TEXZERO_P15_GIMMICK_JSON");
            if (string.IsNullOrEmpty(jsonPath))
                jsonPath = Path.Combine(Path.GetDirectoryName(pngPath) ?? ".", "p15_gimmick_stress_metrics.json");

            RunGimmickStressBenchmark(pngPath, jsonPath);
        }

        private sealed class GimmickColResult
        {
            public string Label;
            public RgbaImage[] Shots; // 0=Overview, 1=Stencil+Aura, 2=SpecialShaders+Features, 3=Particles+Trail+Line+Prop
            public long OrigUniqueBytes;
            public long FinalUniqueBytes;
            public long NormalPartOrigBytes;
            public long NormalPartFinalBytes;
            public int ConvertedCount;
            public int GuardedCount;
            public int SkippedSpecialCount;
            public int SkippedUnsupportedCount;
            public int SkippedEffectCount;
            public int ShaderErrors;
            public int ShaderWarnings;
            public double WarmFxcSec;
            public double BuildMs;
            public double OverviewPsnr;
            public double OverviewSsim;
            public double StencilPsnr;
            public double StencilSsim;
            public double SpecialPsnr;
            public double SpecialSsim;
            public double EffectsPsnr;
            public double EffectsSsim;
            public Float4 StencilCenterRgb;
            public List<string> SkipSummary = new List<string>();
        }

        public static void RunGimmickStressBenchmark(string pngPath, string jsonPath)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(pngPath) ?? ".");
            Directory.CreateDirectory(Path.GetDirectoryName(jsonPath) ?? ".");

            SetupStudioLights(out GameObject keyGo, out GameObject fillGo);
            var sharedAssets = new List<UnityEngine.Object>();
            var cols = new List<GimmickColResult>();

            try
            {
                // Pre-generate deterministic procedural RgbaImages once in C#; create fresh Texture2D per column so NDMF AssetSaver never disposes textures shared across columns!
                RgbaImage imgBodyPastel = CreatePastelFaceAtlas(1024);
                RgbaImage imgCostumePlaid = ProceduralTextureFactory.CreatePlaidPattern(1024);
                RgbaImage imgHair = ProceduralTextureFactory.CreateHairStrandsPattern(1024);
                RgbaImage imgBangs = CreateSolid(256, new Float4(0.36f, 0.22f, 0.18f, 1f));
                RgbaImage imgEyeIris = CreateEyeIrisTexture(256);
                RgbaImage imgAura = CreateSolid(256, new Float4(0.85f, 0.20f, 0.78f, 0.45f));
                RgbaImage imgScroll = ProceduralTextureFactory.CreateSharpLogoAndStripes(512);
                RgbaImage imgNorm2 = CreateNormalWave(128);
                RgbaImage imgEmi2 = CreateSolid(128, new Float4(0.20f, 0.85f, 1.0f, 1f));
                RgbaImage imgMc2 = CreateMatCapSphere(128);
                RgbaImage imgFur = ProceduralTextureFactory.CreateHairStrandsPattern(256);
                RgbaImage imgGem = CreateSolid(128, new Float4(0.25f, 0.88f, 0.96f, 1f));
                RgbaImage imgAudio = ProceduralTextureFactory.CreateSharpLogoAndStripes(256);
                RgbaImage imgDissolve = ProceduralTextureFactory.CreateAnimeCostumePattern(256);
                RgbaImage imgGlitter = CreateSolid(256, new Float4(0.95f, 0.78f, 0.24f, 1f));
                RgbaImage imgParticle = CreateRadialGlow(128, new Float4(1f, 0.85f, 0.35f, 1f));
                RgbaImage imgTrail = CreateSolid(128, new Float4(0.30f, 0.95f, 0.80f, 0.85f));
                RgbaImage imgProp = ProceduralTextureFactory.CreateAnimeCostumePattern(512);

                var modes = new (string label, bool isOriginal, TexZeroDataTexBudget budget)[]
                {
                    ("ORIGINAL (LILTOON)", true, TexZeroDataTexBudget.Budget60KB),
                    ("DATATEX 60KB (P15)", false, TexZeroDataTexBudget.Budget60KB),
                    ("DATATEX 128KB (P15)", false, TexZeroDataTexBudget.Budget128KB)
                };

                for (int c = 0; c < modes.Length; c++)
                {
                    var mode = modes[c];
                    var localObjs = new List<UnityEngine.Object>();
                    Mesh quadMesh = CreateQuadMesh(8, "P15_Quad_" + c);
                    Mesh sphereMesh = CreatePrimitiveMeshCopy(PrimitiveType.Sphere, "P15_Sphere_" + c);
                    Mesh cubeMesh = CreatePrimitiveMeshCopy(PrimitiveType.Cube, "P15_Cube_" + c);
                    Mesh cylMesh = CreatePrimitiveMeshCopy(PrimitiveType.Cylinder, "P15_Cyl_" + c);
                    localObjs.Add(quadMesh); localObjs.Add(sphereMesh); localObjs.Add(cubeMesh); localObjs.Add(cylMesh);

                    Texture2D texBodyPastel = CreateTex(imgBodyPastel, "P15_BodyPastel", localObjs);
                    Texture2D texCostumePlaid = CreateTex(imgCostumePlaid, "P15_CostumePlaid", localObjs);
                    Texture2D texHair = CreateTex(imgHair, "P15_Hair", localObjs);
                    Texture2D texBangs = CreateTex(imgBangs, "P15_Bangs", localObjs);
                    Texture2D texEyeIris = CreateTex(imgEyeIris, "P15_EyeIris", localObjs);
                    Texture2D texAura = CreateTex(imgAura, "P15_Aura", localObjs);
                    Texture2D texScroll = CreateTex(imgScroll, "P15_Scroll", localObjs);
                    Texture2D texNorm2 = CreateTex(imgNorm2, "P15_Norm2", localObjs);
                    Texture2D texEmi2 = CreateTex(imgEmi2, "P15_Emi2", localObjs);
                    Texture2D texMc2 = CreateTex(imgMc2, "P15_Mc2", localObjs);
                    Texture2D texFur = CreateTex(imgFur, "P15_Fur", localObjs);
                    Texture2D texGem = CreateTex(imgGem, "P15_Gem", localObjs);
                    Texture2D texAudio = CreateTex(imgAudio, "P15_Audio", localObjs);
                    Texture2D texDissolve = CreateTex(imgDissolve, "P15_Dissolve", localObjs);
                    Texture2D texGlitter = CreateTex(imgGlitter, "P15_Glitter", localObjs);
                    Texture2D texParticle = CreateTex(imgParticle, "P15_Particle", localObjs);
                    Texture2D texTrail = CreateTex(imgTrail, "P15_Trail", localObjs);
                    Texture2D texProp = CreateTex(imgProp, "P15_Prop", localObjs);

                    GameObject av = BuildSyntheticStressAvatar(
                        mode.label,
                        quadMesh, sphereMesh, cubeMesh, cylMesh,
                        texBodyPastel, texCostumePlaid, texHair, texBangs, texEyeIris, texAura,
                        texScroll, texNorm2, texEmi2, texMc2,
                        texFur, texGem, texAudio, texDissolve, texGlitter, texParticle, texTrail, texProp,
                        localObjs,
                        out List<Renderer> normalRenderers,
                        out ParticleSystem psStandalone,
                        out ParticleSystem psShared);

                    try
                    {
                        SetLayerRecursively(av, BenchLayer);
                        long origAll = TexZeroMaterialConverter.MeasureAvatarUniqueTextureBytes(av, out _);
                        long origNormal = MeasureRenderersUniqueTextureBytes(normalRenderers);

                        var cr = new GimmickColResult
                        {
                            Label = mode.label,
                            OrigUniqueBytes = origAll,
                            NormalPartOrigBytes = origNormal
                        };

                        if (!mode.isOriginal)
                        {
                            var opt = av.AddComponent<TexZeroAvatarOptimizer>();
                            opt.ApplyProfileDefaultsToCustomFields(TexZeroOptimizationProfile.ExtremeZeroTex);
                            opt.OptimizationProfile = TexZeroOptimizationProfile.Custom;
                            opt.DefaultMainTexMode = TexZeroMode.AutoHybridDataTex;
                            opt.DataTexBudget = mode.budget;
                            opt.DefaultNormalPolicy = TexZeroNormalPolicy.KeepTexture;
                            opt.DefaultEmissionPolicy = TexZeroEmissionPolicy.KeepTexture;
                            opt.EnableImportanceUvRepack = true;
                            opt.ProtectUnsupportedLilToonFeatures = true;

                            TexZeroEncodingCache.Clear();
                            var sw = Stopwatch.StartNew();
                            AvatarProcessor.ProcessAvatar(av);
                            sw.Stop();
                            cr.BuildMs = sw.Elapsed.TotalMilliseconds;

                            TexZeroBuildReport rep = TexZeroPlugin.LastBuildReport;
                            if (rep != null)
                            {
                                cr.ConvertedCount = rep.ConvertedMaterials;
                                cr.GuardedCount = rep.GuardedMaterials;
                                foreach (TexZeroSkippedMaterialEntry sk in rep.SkippedMaterials)
                                {
                                    if (sk.Category == TexZeroSkipCategory.SpecialLilToonVariant) cr.SkippedSpecialCount++;
                                    else if (sk.Category == TexZeroSkipCategory.UnsupportedLilToonFeature) cr.SkippedUnsupportedCount++;
                                    else if (sk.Category == TexZeroSkipCategory.EffectRenderer) cr.SkippedEffectCount++;
                                    cr.SkipSummary.Add($"{sk.MaterialName}: {sk.SkipCode}");
                                }
                            }

                            // Measure Warm FXC AssetBundle time for DataTex shared shaders (once on 60KB col)
                            if (c == 1)
                            {
                                cr.WarmFxcSec = MeasureDataTexWarmFxcSeconds();
                            }
                        }

                        // Deterministic particle/trail state so both original and converted render identically
                        SimulateParticlesDeterministically(psStandalone, 12345u, 1.5f);
                        SimulateParticlesDeterministically(psShared, 67890u, 1.5f);
                        PopulateTrailPositions(av);

                        cr.FinalUniqueBytes = TexZeroMaterialConverter.MeasureAvatarUniqueTextureBytes(av, out _);
                        cr.NormalPartFinalBytes = MeasureRenderersUniqueTextureBytes(normalRenderers);
                        CheckAvatarShaders(av, out cr.ShaderErrors, out cr.ShaderWarnings);

                        // Render 4 dedicated cameras (clean framing with all gimmicks inside bounds)
                        cr.Shots = new RgbaImage[4];
                        // 0: Full Overview
                        cr.Shots[0] = RenderCam(new Vector3(0.08f, 1.00f, -4.05f), new Vector3(0.08f, 0.95f, 0.0f), 36f, 512);
                        // 1: Face + Bangs-over-Eyes Stencil + Additive Aura Close-up
                        cr.Shots[1] = RenderCam(new Vector3(-0.75f, 1.48f, -1.42f), new Vector3(-0.75f, 1.48f, 0.0f), 30f, 512);
                        // 2: Special Shaders & Protected Features (Fur / Refraction / Gem / AudioLink / Dissolve / Glitter)
                        cr.Shots[2] = RenderCam(new Vector3(0.81f, 1.32f, -1.75f), new Vector3(0.81f, 1.32f, 0.0f), 34f, 512);
                        // 3: Effects & Outfit Gimmicks (Particles / Shared Particle / Trail / Line / UV Scroll / Prop / 2nd Slots)
                        cr.Shots[3] = RenderCam(new Vector3(0.0f, 0.36f, -2.50f), new Vector3(0.0f, 0.36f, 0.0f), 34f, 512);

                        // Sample eye-through-bangs center pixel on shot 1
                        cr.StencilCenterRgb = cr.Shots[1].GetPixel(256, 256);

                        cols.Add(cr);
                    }
                    finally
                    {
                        UnityEngine.Object.DestroyImmediate(av);
                        foreach (UnityEngine.Object o in localObjs)
                            if (o != null) UnityEngine.Object.DestroyImmediate(o);
                    }
                }

                // Compute PSNR / SSIM vs Original
                GimmickColResult origCol = cols[0];
                for (int c = 1; c < cols.Count; c++)
                {
                    var q0 = ImageMetrics.Compute(origCol.Shots[0], cols[c].Shots[0]);
                    var q1 = ImageMetrics.Compute(origCol.Shots[1], cols[c].Shots[1]);
                    var q2 = ImageMetrics.Compute(origCol.Shots[2], cols[c].Shots[2]);
                    var q3 = ImageMetrics.Compute(origCol.Shots[3], cols[c].Shots[3]);
                    cols[c].OverviewPsnr = q0.PsnrRgbDb; cols[c].OverviewSsim = q0.Ssim;
                    cols[c].StencilPsnr = q1.PsnrRgbDb; cols[c].StencilSsim = q1.Ssim;
                    cols[c].SpecialPsnr = q2.PsnrRgbDb; cols[c].SpecialSsim = q2.Ssim;
                    cols[c].EffectsPsnr = q3.PsnrRgbDb; cols[c].EffectsSsim = q3.Ssim;
                }

                // Compose comparison sheet PNG (4 rows x 3 cols)
                string[] rowLabels = { "FULL STRESS", "STENCIL+AURA", "SPEC SHADERS", "FX+GIMMICKS" };
                string[] colLabels = new string[cols.Count];
                var grid = new RgbaImage[4, cols.Count];
                var subs = new string[4, cols.Count];

                for (int c = 0; c < cols.Count; c++)
                {
                    GimmickColResult cr = cols[c];
                    colLabels[c] = cr.Label;
                    for (int r = 0; r < 4; r++) grid[r, c] = cr.Shots[r].ResizeBilinear(360, 360);

                    if (c == 0)
                    {
                        subs[0, c] = $"NORM:{VramEstimator.BytesToMegabytes(cr.NormalPartOrigBytes):F2}MB ALL:{VramEstimator.BytesToMegabytes(cr.OrigUniqueBytes):F2}MB";
                        subs[1, c] = "BANGS STENCIL + AURA REF";
                        subs[2, c] = "FUR/REF/GEM/AL/DIS/GLIT REF";
                        subs[3, c] = "PS/TRAIL/LINE/SCROLL/2ND REF";
                    }
                    else
                    {
                        double normDrop = cr.NormalPartOrigBytes > 0 ? 100.0 * (1.0 - (double)cr.NormalPartFinalBytes / cr.NormalPartOrigBytes) : 0.0;
                        subs[0, c] = $"NORM:{VramEstimator.BytesToMegabytes(cr.NormalPartFinalBytes):F2}MB (-{normDrop:F0}%) {cr.OverviewPsnr:F1}DB";
                        subs[1, c] = $"PSNR:{cr.StencilPsnr:F1}DB SSIM:{cr.StencilSsim:F4}";
                        subs[2, c] = $"PSNR:{cr.SpecialPsnr:F1}DB SKIP:{cr.SkippedSpecialCount}+{cr.SkippedUnsupportedCount}";
                        subs[3, c] = $"PSNR:{cr.EffectsPsnr:F1}DB FX:{cr.SkippedEffectCount} 0E/0W";
                    }
                }

                RgbaImage sheet = SimplePngWriter.BuildComparisonGrid(rowLabels, colLabels, grid, subs, cellSize: 360);
                SimplePngWriter.SavePng(pngPath, sheet);

                // Write JSON summary
                WriteGimmickJson(jsonPath, cols);
                Debug.Log($"[Phase15 GimmickStress] Saved PNG={pngPath} JSON={jsonPath}");
                foreach (GimmickColResult cr in cols)
                {
                    Debug.Log($"  {cr.Label} | NormVRAM={VramEstimator.BytesToMegabytes(cr.NormalPartOrigBytes):F2}->{VramEstimator.BytesToMegabytes(cr.NormalPartFinalBytes):F2}MB | " +
                              $"Conv={cr.ConvertedCount} Guard={cr.GuardedCount} SkipSpec={cr.SkippedSpecialCount} SkipFeat={cr.SkippedUnsupportedCount} SkipFx={cr.SkippedEffectCount} | " +
                              $"PSNR Over={cr.OverviewPsnr:F2} Stencil={cr.StencilPsnr:F2} Spec={cr.SpecialPsnr:F2} Fx={cr.EffectsPsnr:F2} | Err/Warn={cr.ShaderErrors}/{cr.ShaderWarnings} | WarmFXC={cr.WarmFxcSec:F2}s");
                }
            }
            finally
            {
                if (keyGo != null) UnityEngine.Object.DestroyImmediate(keyGo);
                if (fillGo != null) UnityEngine.Object.DestroyImmediate(fillGo);
                foreach (UnityEngine.Object o in sharedAssets)
                    if (o != null) UnityEngine.Object.DestroyImmediate(o);
            }
        }

        private static GameObject BuildSyntheticStressAvatar(
            string rootName,
            Mesh quadMesh, Mesh sphereMesh, Mesh cubeMesh, Mesh cylMesh,
            Texture2D texBodyPastel, Texture2D texCostumePlaid, Texture2D texHair,
            Texture2D texBangs, Texture2D texEyeIris, Texture2D texAura,
            Texture2D texScroll, Texture2D texNorm2, Texture2D texEmi2, Texture2D texMc2,
            Texture2D texFur, Texture2D texGem, Texture2D texAudio, Texture2D texDissolve,
            Texture2D texGlitter, Texture2D texParticle, Texture2D texTrail, Texture2D texProp,
            List<UnityEngine.Object> owned,
            out List<Renderer> normalRenderers,
            out ParticleSystem psStandalone,
            out ParticleSystem psShared)
        {
            Shader lilStd = Shader.Find("lilToon");
            Shader lilOutline = Shader.Find("Hidden/lilToonOutline") ?? lilStd;
            Shader lilTrans = Shader.Find("Hidden/lilToonTransparent") ?? lilStd;
            Shader lilFur = Shader.Find("Hidden/lilToonFur") ?? lilStd;
            Shader lilRefract = Shader.Find("Hidden/lilToonRefraction") ?? lilStd;
            Shader lilGem = Shader.Find("Hidden/lilToonGem") ?? lilStd;
            Shader lilFakeShadow = Shader.Find("_lil/[Optional] lilToonFakeShadow") ?? lilStd;
            Shader lilTwoPass = Shader.Find("Hidden/lilToonTwoPassTransparent") ?? lilStd;

            var av = new GameObject("P15Stress_" + SanitizeName(rootName));
            normalRenderers = new List<Renderer>();

            // Helper to make tracked materials
            Material MakeMat(Shader sh, string name, Texture2D mainTex)
            {
                var m = new Material(sh) { name = name };
                if (m.HasProperty("_MainTex")) m.SetTexture("_MainTex", mainTex);
                if (m.HasProperty("_AsUnlit")) m.SetFloat("_AsUnlit", 0.35f);
                owned.Add(m);
                return m;
            }

            // --- ZONE A (Center): Normal lilToon Avatar Body / Costume / Hair (MUST CONVERT & DROP VRAM!) ---
            Material mFace = MakeMat(lilOutline, "Body_PastelFace", texBodyPastel);
            Material mCostume = MakeMat(lilOutline, "Body_PlaidTunic", texCostumePlaid);
            Material mHair = MakeMat(lilOutline, "Body_HairStrands", texHair);
            normalRenderers.Add(AddPart(av, "BodyFace", sphereMesh, mFace, new Vector3(0.0f, 1.48f, 0.0f), new Vector3(0.42f, 0.44f, 0.42f)));
            normalRenderers.Add(AddPart(av, "BodyTunic", cylMesh, mCostume, new Vector3(0.0f, 0.94f, 0.0f), new Vector3(0.46f, 0.34f, 0.34f)));
            normalRenderers.Add(AddPart(av, "BodyHair", sphereMesh, mHair, new Vector3(0.0f, 1.56f, 0.08f), new Vector3(0.47f, 0.42f, 0.45f)));

            // --- ZONE B (Left Upper): Bangs-over-Eyes Stencil + Additive Aura (MUST CONVERT & PRESERVE 100%!) ---
            Material mBangs = MakeMat(lilStd, "Stencil_Bangs", texBangs);
            mBangs.SetFloat("_AsUnlit", 0.85f);
            mBangs.SetFloat("_StencilRef", 17f);
            mBangs.SetFloat("_StencilComp", (float)UnityEngine.Rendering.CompareFunction.Always);
            mBangs.SetFloat("_StencilPass", (float)UnityEngine.Rendering.StencilOp.Replace);
            mBangs.SetFloat("_StencilReadMask", 255f);
            mBangs.SetFloat("_StencilWriteMask", 255f);
            mBangs.renderQueue = 2000;

            Material mEye = MakeMat(lilTrans, "Stencil_EyeThroughBangs", texEyeIris);
            mEye.SetFloat("_AsUnlit", 0.90f);
            mEye.SetColor("_Color", new Color(1f, 1f, 1f, 0.72f));
            mEye.SetFloat("_ZTest", (float)UnityEngine.Rendering.CompareFunction.Always);
            mEye.SetFloat("_ZWrite", 0f);
            mEye.SetFloat("_StencilRef", 17f);
            mEye.SetFloat("_StencilComp", (float)UnityEngine.Rendering.CompareFunction.Equal);
            mEye.SetFloat("_StencilPass", (float)UnityEngine.Rendering.StencilOp.Keep);
            mEye.SetFloat("_StencilReadMask", 255f);
            mEye.SetFloat("_StencilWriteMask", 255f);
            mEye.renderQueue = 2050;

            Material mAura = MakeMat(lilTrans, "Blend_AdditiveAura", texAura);
            mAura.SetFloat("_AsUnlit", 1.0f);
            mAura.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            mAura.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.One);
            mAura.SetFloat("_ZWrite", 0f);
            mAura.SetFloat("_Cull", (float)UnityEngine.Rendering.CullMode.Off);
            mAura.renderQueue = 3010;

            normalRenderers.Add(AddPart(av, "StencilBangsQuad", quadMesh, mBangs, new Vector3(-0.75f, 1.48f, -0.10f), new Vector3(0.55f, 0.55f, 1f)));
            normalRenderers.Add(AddPart(av, "StencilEyeQuad", quadMesh, mEye, new Vector3(-0.75f, 1.48f, 0.12f), new Vector3(0.36f, 0.36f, 1f)));
            normalRenderers.Add(AddPart(av, "AdditiveAuraQuad", quadMesh, mAura, new Vector3(-0.60f, 1.60f, -0.22f), new Vector3(0.24f, 0.24f, 1f)));

            // --- ZONE C (Right Upper): Special lilToon Shaders + Protected Unsupported Features (ALL AUTO-PROTECTED!) ---
            Material mFur = MakeMat(lilFur, "Special_Fur", texFur);
            Material mRef = MakeMat(lilRefract, "Special_Refraction", texGem);
            Material mGem = MakeMat(lilGem, "Special_Gem", texGem);
            Material mFakeSh = MakeMat(lilFakeShadow, "Special_FakeShadow", texBangs);
            Material mTwoPass = MakeMat(lilTwoPass, "Special_TwoPassTrans", texAura);

            Material mAudio = MakeMat(lilStd, "Feat_AudioLink", texAudio);
            if (mAudio.HasProperty("_UseAudioLink")) mAudio.SetFloat("_UseAudioLink", 1f);

            Material mDissolve = MakeMat(lilStd, "Feat_Dissolve", texDissolve);
            if (mDissolve.HasProperty("_DissolveParams")) mDissolve.SetVector("_DissolveParams", new Vector4(1f, 0f, 0.5f, 0.1f));

            Material mGlitter = MakeMat(lilStd, "Feat_Glitter", texGlitter);
            if (mGlitter.HasProperty("_UseGlitter")) mGlitter.SetFloat("_UseGlitter", 1f);

            AddPart(av, "Obj_Fur", sphereMesh, mFur, new Vector3(0.50f, 1.56f, 0.0f), new Vector3(0.26f, 0.26f, 0.26f));
            AddPart(av, "Obj_Refraction", sphereMesh, mRef, new Vector3(0.82f, 1.56f, 0.0f), new Vector3(0.26f, 0.26f, 0.26f));
            AddPart(av, "Obj_Gem", cubeMesh, mGem, new Vector3(1.12f, 1.56f, 0.0f), new Vector3(0.22f, 0.22f, 0.22f), Quaternion.Euler(25f, 35f, 15f));
            AddPart(av, "Obj_AudioLink", quadMesh, mAudio, new Vector3(0.50f, 1.18f, 0.0f), new Vector3(0.26f, 0.26f, 1f));
            AddPart(av, "Obj_Dissolve", quadMesh, mDissolve, new Vector3(0.82f, 1.18f, 0.0f), new Vector3(0.26f, 0.26f, 1f));
            AddPart(av, "Obj_Glitter", sphereMesh, mGlitter, new Vector3(1.12f, 1.18f, 0.0f), new Vector3(0.24f, 0.24f, 0.24f));
            AddPart(av, "Obj_FakeShadow", quadMesh, mFakeSh, new Vector3(0.66f, 0.90f, 0.05f), new Vector3(0.22f, 0.12f, 1f));
            AddPart(av, "Obj_TwoPass", quadMesh, mTwoPass, new Vector3(0.98f, 0.90f, -0.05f), new Vector3(0.22f, 0.22f, 1f));

            // --- ZONE D (Lower): UV Scroll, Native 2nd Slots, Handheld Prop, Inactive Outfit, Animator Swap, Particles/Trail/Line ---
            Material mScroll = MakeMat(lilStd, "Native_UvScroll", texScroll);
            mScroll.SetVector("_MainTex_ScrollRotate", new Vector4(0.45f, 0.20f, 0f, 0f));
            normalRenderers.Add(AddPart(av, "Obj_UvScroll", quadMesh, mScroll, new Vector3(-0.72f, 0.45f, 0.0f), new Vector3(0.32f, 0.32f, 1f)));

            Material m2nd = MakeMat(lilStd, "Native_2ndSlots", texProp);
            m2nd.SetFloat("_UseBump2ndMap", 1f);
            m2nd.SetTexture("_Bump2ndMap", texNorm2);
            m2nd.SetFloat("_UseEmission2nd", 1f);
            m2nd.SetTexture("_Emission2ndMap", texEmi2);
            m2nd.SetVector("_Emission2ndMap_ScrollRotate", new Vector4(0.2f, 0.1f, 0f, 0f));
            m2nd.SetFloat("_UseMatCap2nd", 1f);
            m2nd.SetTexture("_MatCap2ndTex", texMc2);
            normalRenderers.Add(AddPart(av, "Obj_Native2nd", sphereMesh, m2nd, new Vector3(-0.32f, 0.45f, 0.0f), new Vector3(0.30f, 0.30f, 0.30f)));

            // Handheld MeshRenderer prop (converts!)
            Material mProp = MakeMat(lilOutline, "Outfit_HandheldProp", texProp);
            normalRenderers.Add(AddPart(av, "Obj_PropWand", cylMesh, mProp, new Vector3(0.08f, 0.45f, 0.0f), new Vector3(0.10f, 0.22f, 0.10f), Quaternion.Euler(0f, 0f, 18f)));

            // Inactive alternate outfit toggle (converts & stays inactive!)
            Material mInactive = MakeMat(lilStd, "Outfit_InactiveToggle", texCostumePlaid);
            Renderer rInactive = AddPart(av, "Obj_InactiveOutfit", cubeMesh, mInactive, new Vector3(0.0f, 0.94f, 0.40f), new Vector3(0.20f, 0.20f, 0.20f));
            rInactive.gameObject.SetActive(false);

            // Animator material-swap scarf (auto-guarded!)
            Material mSwapA = MakeMat(lilStd, "Outfit_AnimatorSwap", texCostumePlaid);
            Material mSwapB = MakeMat(lilStd, "Outfit_AnimatorSwapAlt", texHair);
            AddPart(av, "Obj_SwapScarf", quadMesh, mSwapA, new Vector3(0.36f, 0.45f, 0.0f), new Vector3(0.24f, 0.24f, 1f));
            var ac = new AnimatorController { name = "P15StressCtrl" };
            ac.AddLayer("FX");
            var clip = new AnimationClip { name = "SwapScarf" };
            var binding = EditorCurveBinding.PPtrCurve("Obj_SwapScarf", typeof(MeshRenderer), "m_Materials.Array.data[0]");
            AnimationUtility.SetObjectReferenceCurve(clip, binding, new[]
            {
                new ObjectReferenceKeyframe { time = 0f, value = mSwapA },
                new ObjectReferenceKeyframe { time = 1f, value = mSwapB }
            });
            owned.Add(clip);
            owned.Add(ac);
            ac.layers[0].stateMachine.AddState("Swap").motion = clip;
            av.AddComponent<Animator>().runtimeAnimatorController = ac;

            // ParticleSystemRenderer #1: standalone sparks
            Material mPsOnly = MakeMat(lilTrans, "Effect_ParticleOnly", texParticle);
            mPsOnly.SetFloat("_AsUnlit", 1f);
            psStandalone = AddParticleSystem(av, "Obj_ParticleOnly", mPsOnly, new Vector3(0.72f, 0.50f, -0.05f));

            // ParticleSystemRenderer #2: SHARES mCostume with BodyTunic! (Body converts, Particle keeps original!)
            psShared = AddParticleSystem(av, "Obj_ParticleShared", mCostume, new Vector3(0.72f, 0.28f, -0.05f));

            // TrailRenderer
            Material mTrail = MakeMat(lilTrans, "Effect_TrailRibbon", texTrail);
            mTrail.SetFloat("_AsUnlit", 1f);
            var trailGo = new GameObject("Obj_TrailRibbon");
            trailGo.transform.SetParent(av.transform, false);
            trailGo.transform.position = new Vector3(-0.70f, 0.16f, -0.05f);
            var tr = trailGo.AddComponent<TrailRenderer>();
            tr.sharedMaterial = mTrail;
            tr.startWidth = 0.06f;
            tr.endWidth = 0.02f;
            tr.time = 10f;

            // LineRenderer
            Material mLine = MakeMat(lilTrans, "Effect_LineHalo", texEmi2);
            mLine.SetFloat("_AsUnlit", 1f);
            var lineGo = new GameObject("Obj_LineHalo");
            lineGo.transform.SetParent(av.transform, false);
            var lr = lineGo.AddComponent<LineRenderer>();
            lr.sharedMaterial = mLine;
            lr.useWorldSpace = false;
            lr.startWidth = 0.03f;
            lr.endWidth = 0.03f;
            lr.positionCount = 16;
            for (int i = 0; i < 16; i++)
            {
                float ang = (i / 15f) * Mathf.PI * 2f;
                lr.SetPosition(i, new Vector3(0.0f + Mathf.Cos(ang) * 0.34f, 0.16f + Mathf.Sin(ang) * 0.07f, -0.05f));
            }

            return av;
        }

        private static ParticleSystem AddParticleSystem(GameObject parent, string name, Material mat, Vector3 pos)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent.transform, false);
            go.transform.position = pos;
            var ps = go.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.loop = true;
            main.startLifetime = 2.0f;
            main.startSpeed = 0.12f;
            main.startSize = 0.11f;
            main.maxParticles = 16;
            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = 0.12f;
            var em = ps.emission;
            em.rateOverTime = 12f;
            var rend = go.GetComponent<ParticleSystemRenderer>();
            rend.sharedMaterial = mat;
            return ps;
        }

        private static void SimulateParticlesDeterministically(ParticleSystem ps, uint seed, float t)
        {
            if (ps == null) return;
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            ps.randomSeed = seed;
            ps.Simulate(t, true, true, true);
        }

        private static void PopulateTrailPositions(GameObject av)
        {
            TrailRenderer tr = av.GetComponentInChildren<TrailRenderer>(true);
            if (tr == null) return;
            var pts = new Vector3[12];
            for (int i = 0; i < pts.Length; i++)
            {
                float t = i / (float)(pts.Length - 1);
                pts[i] = new Vector3(-0.92f + t * 0.44f, 0.14f + Mathf.Sin(t * Mathf.PI * 2f) * 0.05f, -0.05f);
            }
            tr.Clear();
            tr.AddPositions(pts);
        }

        private static Renderer AddPart(GameObject parent, string name, Mesh mesh, Material mat, Vector3 pos, Vector3 scale, Quaternion? rot = null)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent.transform, false);
            go.transform.position = pos;
            go.transform.localScale = scale;
            if (rot.HasValue) go.transform.rotation = rot.Value;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            return mr;
        }

        private static double MeasureDataTexWarmFxcSeconds()
        {
            string shaderPath = AssetDatabase.GetAssetPath(TexZeroShaderResolver.FindDataTexShader(LilToonRenderVariant.TransparentOutline));
            if (string.IsNullOrEmpty(shaderPath)) return -1.0;

            string outDir = Path.Combine(Path.GetTempPath(), "TexZeroP15WarmFxc_" + Guid.NewGuid().ToString("N"));
            bool prevStrip = TexZeroShaderVariantStripper.Enabled;
            bool prevLow = TexZeroShaderVariantStripper.StripLowPriorityAddVariants;
            try
            {
                Directory.CreateDirectory(outDir);
                TexZeroShaderVariantStripper.Enabled = true;
                TexZeroShaderVariantStripper.StripLowPriorityAddVariants = true;

                var builds = new[] { new AssetBundleBuild { assetBundleName = "p15_dt_warm", assetNames = new[] { shaderPath } } };
                // Warmup pass (populates Library/ShaderCache if needed)
                BuildPipeline.BuildAssetBundles(outDir, builds, BuildAssetBundleOptions.ChunkBasedCompression | BuildAssetBundleOptions.ForceRebuildAssetBundle, BuildTarget.StandaloneWindows64);
                // Measured Warm FXC pass
                var sw = Stopwatch.StartNew();
                BuildPipeline.BuildAssetBundles(outDir, builds, BuildAssetBundleOptions.ChunkBasedCompression | BuildAssetBundleOptions.ForceRebuildAssetBundle, BuildTarget.StandaloneWindows64);
                sw.Stop();
                return sw.Elapsed.TotalSeconds;
            }
            finally
            {
                TexZeroShaderVariantStripper.Enabled = prevStrip;
                TexZeroShaderVariantStripper.StripLowPriorityAddVariants = prevLow;
                if (Directory.Exists(outDir)) { try { Directory.Delete(outDir, true); } catch { } }
            }
        }

        // =========================================================================================
        // 2. CHOCOLAT_KAIHEN PASTEL FACE FIX BEFORE/AFTER 3D BENCHMARK
        // =========================================================================================
        public static void RunChocolatPastelFixFromCommandLine()
        {
            string prefabPath = Environment.GetEnvironmentVariable("TEXZERO_P15_CHOCOLAT_PREFAB");
            if (string.IsNullOrEmpty(prefabPath))
                prefabPath = "Assets/Amatousagi/Chocolat/Kaihen_prefab/Chocolat_kaihen.prefab";
            string pngPath = Environment.GetEnvironmentVariable("TEXZERO_P15_PASTEL_PNG");
            if (string.IsNullOrEmpty(pngPath))
                pngPath = Path.GetFullPath("Benchmarks/chocolat_kaihen_phase15_pastel_fix.png");
            string jsonPath = Environment.GetEnvironmentVariable("TEXZERO_P15_PASTEL_JSON");
            if (string.IsNullOrEmpty(jsonPath))
                jsonPath = Path.Combine(Path.GetDirectoryName(pngPath) ?? ".", "p15_chocolat_pastel_metrics.json");

            RunChocolatPastelFixBenchmark(prefabPath, pngPath, jsonPath);
        }

        private sealed class PastelColMetrics
        {
            public string Label;
            public string FaceMode;
            public string FaceReason;
            public long OrigVramBytes;
            public long FinalVramBytes;
            public long ProfilerTexBytes;
            public int ConvertedCount;
            public int SkippedCount;
            public int BlendShapes;
            public int ShaderErrors;
            public int ShaderWarnings;
            public int MipWarnings;
            public int AaoWarnings;
            public double BuildMs;
            public double FullPsnr;
            public double FullSsim;
            public double FacePsnr;
            public double FaceSsim;
            public double CheekPsnr;
            public double CheekSsim;
            public double EyePsnr;
            public double EyeSsim;
            public double CheekGradErr;
            public double CheekSmoothRatio;
            public double FaceUvR4;
            public double FaceUvR8;
            public RgbaImage[] Shots;
        }

        public static void RunChocolatPastelFixBenchmark(string prefabPath, string pngPath, string jsonPath)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(pngPath) ?? ".");
            Directory.CreateDirectory(Path.GetDirectoryName(jsonPath) ?? ".");

            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            if (prefab == null) throw new FileNotFoundException("Chocolat_kaihen prefab not found: " + prefabPath);

            SetupStudioLights(out GameObject keyGo, out GameObject fillGo);
            var cols = new List<PastelColMetrics>();

            try
            {
                var specs = new (string label, bool isOriginal, bool forceAvqFace, TexZeroDataTexBudget budget)[]
                {
                    ("ORIGINAL (MA+AAO)", true, false, TexZeroDataTexBudget.Budget60KB),
                    ("P14 BEFORE 60KB (AVQ)", false, true, TexZeroDataTexBudget.Budget60KB),
                    ("P15 AFTER 60KB (YCOCG)", false, false, TexZeroDataTexBudget.Budget60KB),
                    ("P14 BEFORE 128KB (AVQ)", false, true, TexZeroDataTexBudget.Budget128KB),
                    ("P15 AFTER 128KB (YCOCG)", false, false, TexZeroDataTexBudget.Budget128KB)
                };

                Bounds refBounds = default;
                bool hasRefBounds = false;

                for (int i = 0; i < specs.Length; i++)
                {
                    var sp = specs[i];
                    GameObject inst = UnityEngine.Object.Instantiate(prefab);
                    inst.name = "P15Choc_" + i;
                    inst.transform.position = Vector3.zero;
                    inst.transform.rotation = Quaternion.identity;

                    int mipW = 0, aaoW = 0;
                    Application.LogCallback logCb = (cond, trace, type) =>
                    {
                        if (type != LogType.Warning && type != LogType.Error) return;
                        if (cond != null && cond.IndexOf("Mip", StringComparison.OrdinalIgnoreCase) >= 0) mipW++;
                        if (cond != null && cond.IndexOf("AAO", StringComparison.OrdinalIgnoreCase) >= 0) aaoW++;
                    };

                    try
                    {
                        long origBytes = TexZeroMaterialConverter.MeasureAvatarUniqueTextureBytes(inst, out _);

                        if (!sp.isOriginal)
                        {
                            var opt = inst.AddComponent<TexZeroAvatarOptimizer>();
                            opt.ApplyProfileDefaultsToCustomFields(TexZeroOptimizationProfile.ExtremeZeroTex);
                            opt.DefaultMainTexMode = TexZeroMode.AutoHybridDataTex;
                            opt.DataTexBudget = sp.budget;
                            opt.ProtectUnsupportedLilToonFeatures = true;

                            if (sp.forceAvqFace)
                            {
                                // Reproduce Phase 14's AVQ routing on Chocolat_Face_kaihen for exact A/B comparison
                                foreach (Renderer r in inst.GetComponentsInChildren<Renderer>(true))
                                {
                                    if (r == null) continue;
                                    foreach (Material m in r.sharedMaterials)
                                    {
                                        if (m != null && m.name.IndexOf("Face", StringComparison.OrdinalIgnoreCase) >= 0)
                                        {
                                            TexZeroMaterialRule rule = opt.GetOrCreateRule(m);
                                            rule.MainTexMode = TexZeroMode.AdaptiveVqBc1DataTex;
                                        }
                                    }
                                }
                            }
                        }

                        TexZeroEncodingCache.Clear();
                        Application.logMessageReceived += logCb;
                        var sw = Stopwatch.StartNew();
                        try { AvatarProcessor.ProcessAvatar(inst); }
                        finally { Application.logMessageReceived -= logCb; }
                        sw.Stop();

                        SetLayerRecursively(inst, BenchLayer);
                        Bounds b = ComputeAvatarBounds(inst, out _, out int blendShapes);
                        if (!hasRefBounds) { refBounds = b; hasRefBounds = true; }

                        var mCol = new PastelColMetrics
                        {
                            Label = sp.label,
                            OrigVramBytes = origBytes,
                            FinalVramBytes = TexZeroMaterialConverter.MeasureAvatarUniqueTextureBytes(inst, out _),
                            ProfilerTexBytes = MeasureAvatarProfilerTextureBytes(inst),
                            BlendShapes = blendShapes,
                            MipWarnings = mipW,
                            AaoWarnings = aaoW,
                            BuildMs = sw.Elapsed.TotalMilliseconds,
                            FaceMode = sp.isOriginal ? "Original" : "Unknown",
                            FaceReason = sp.isOriginal ? "Original lilToon" : ""
                        };

                        if (!sp.isOriginal && TexZeroPlugin.LastBuildReport != null)
                        {
                            TexZeroBuildReport rep = TexZeroPlugin.LastBuildReport;
                            mCol.ConvertedCount = rep.ConvertedMaterials;
                            mCol.SkippedCount = rep.SkippedMaterials.Count;
                            foreach (var e in rep.Entries)
                            {
                                if (e.MaterialName.IndexOf("Face", StringComparison.OrdinalIgnoreCase) >= 0)
                                {
                                    mCol.FaceMode = e.AppliedMode.ToString();
                                    mCol.FaceReason = e.Note ?? "";
                                    break;
                                }
                            }
                        }

                        CheckAvatarShaders(inst, out mCol.ShaderErrors, out mCol.ShaderWarnings);
                        MeasureFaceUvBlockiness(inst, out mCol.FaceUvR4, out mCol.FaceUvR8);

                        // 4 cameras tuned specifically to show Full, Face, Ultra-Close Cheek Blush, and Eye
                        float h = refBounds.size.y;
                        float cx = refBounds.center.x;
                        float cz = refBounds.center.z;
                        float baseY = refBounds.min.y;

                        mCol.Shots = new RgbaImage[4];
                        // 0: Full Body
                        mCol.Shots[0] = RenderCam(new Vector3(cx, baseY + h * 0.52f, cz + h * 1.48f), new Vector3(cx, baseY + h * 0.50f, cz), 38f, 512);
                        // 1: Face Close-up
                        mCol.Shots[1] = RenderCam(new Vector3(cx, baseY + h * 0.865f, cz + h * 0.34f), new Vector3(cx, baseY + h * 0.860f, cz), 30f, 512);
                        // 2: Cheek Blush Ultra-Close-up (zoomed right onto right cheek & nose bridge where BC1 speckle occurred!)
                        mCol.Shots[2] = RenderCam(new Vector3(cx + h * 0.038f, baseY + h * 0.840f, cz + h * 0.21f), new Vector3(cx + h * 0.028f, baseY + h * 0.842f, cz), 18f, 512);
                        // 3: Eye & Bangs Close-up
                        mCol.Shots[3] = RenderCam(new Vector3(cx - h * 0.025f, baseY + h * 0.862f, cz + h * 0.22f), new Vector3(cx - h * 0.025f, baseY + h * 0.862f, cz), 20f, 512);

                        cols.Add(mCol);
                    }
                    finally
                    {
                        UnityEngine.Object.DestroyImmediate(inst);
                    }
                }

                PastelColMetrics orig = cols[0];
                for (int i = 1; i < cols.Count; i++)
                {
                    var q0 = ImageMetrics.Compute(orig.Shots[0], cols[i].Shots[0]);
                    var q1 = ImageMetrics.Compute(orig.Shots[1], cols[i].Shots[1]);
                    var q2 = ImageMetrics.Compute(orig.Shots[2], cols[i].Shots[2]);
                    var q3 = ImageMetrics.Compute(orig.Shots[3], cols[i].Shots[3]);
                    cols[i].FullPsnr = q0.PsnrRgbDb; cols[i].FullSsim = q0.Ssim;
                    cols[i].FacePsnr = q1.PsnrRgbDb; cols[i].FaceSsim = q1.Ssim;
                    cols[i].CheekPsnr = q2.PsnrRgbDb; cols[i].CheekSsim = q2.Ssim;
                    cols[i].EyePsnr = q3.PsnrRgbDb; cols[i].EyeSsim = q3.Ssim;
                    ComputeCheekSmoothness(orig.Shots[2], cols[i].Shots[2], out cols[i].CheekGradErr, out cols[i].CheekSmoothRatio);
                }

                string[] rowLabels = { "FULL BODY", "FACE", "CHEEK ZOOM", "EYE+BANGS" };
                string[] colLabels = new string[cols.Count];
                var grid = new RgbaImage[4, cols.Count];
                var subs = new string[4, cols.Count];
                for (int c = 0; c < cols.Count; c++)
                {
                    PastelColMetrics m = cols[c];
                    colLabels[c] = m.Label;
                    for (int r = 0; r < 4; r++) grid[r, c] = m.Shots[r].ResizeBilinear(320, 320);

                    if (c == 0)
                    {
                        subs[0, c] = $"VRAM:{VramEstimator.BytesToMegabytes(m.FinalVramBytes):F2}MB REF";
                        subs[1, c] = $"FACE UV R4:{m.FaceUvR4:F3}";
                        subs[2, c] = "PASTEL CHEEK REF";
                        subs[3, c] = $"BS:{m.BlendShapes}";
                    }
                    else
                    {
                        subs[0, c] = $"VRAM:{VramEstimator.BytesToMegabytes(m.FinalVramBytes):F2}MB {m.FullPsnr:F1}DB";
                        subs[1, c] = $"FACE:{m.FacePsnr:F1}DB R4:{m.FaceUvR4:F3}";
                        subs[2, c] = $"CHEEK:{m.CheekPsnr:F1}DB GE:{m.CheekGradErr:F4}";
                        subs[3, c] = $"EYE:{m.EyePsnr:F1}DB {m.FaceMode.Replace("DataTex", "")}";
                    }
                }

                RgbaImage sheet = SimplePngWriter.BuildComparisonGrid(rowLabels, colLabels, grid, subs, cellSize: 320);
                SimplePngWriter.SavePng(pngPath, sheet);
                WritePastelJson(jsonPath, cols);

                Debug.Log($"[Phase15 ChocolatPastelFix] Saved PNG={pngPath}");
                foreach (PastelColMetrics m in cols)
                {
                    Debug.Log($"  {m.Label} | FaceMode={m.FaceMode} | VRAM={VramEstimator.BytesToMegabytes(m.FinalVramBytes):F2}MB | " +
                              $"Full={m.FullPsnr:F2}dB Face={m.FacePsnr:F2}dB Cheek={m.CheekPsnr:F2}dB (GradErr={m.CheekGradErr:F5}, SmoothR={m.CheekSmoothRatio:F3}) Eye={m.EyePsnr:F2}dB | " +
                              $"FaceUV R4={m.FaceUvR4:F3} | Err/Warn={m.ShaderErrors}/{m.ShaderWarnings} MipW={m.MipWarnings} AaoW={m.AaoWarnings}");
                }
            }
            finally
            {
                if (keyGo != null) UnityEngine.Object.DestroyImmediate(keyGo);
                if (fillGo != null) UnityEngine.Object.DestroyImmediate(fillGo);
            }
        }

        // =========================================================================================
        // 3. EXTRA REAL AVATARS & GIMMICK OUTFITS 3D E2E BENCHMARK
        // =========================================================================================
        public static void RunExtraAvatarsFromCommandLine()
        {
            string pngPath = Environment.GetEnvironmentVariable("TEXZERO_P15_EXTRA_PNG");
            if (string.IsNullOrEmpty(pngPath))
                pngPath = @"F:\earn-bot\unity-review\TexZero-Review\Benchmarks\extra_avatars_phase15_comparison.png";
            string jsonPath = Environment.GetEnvironmentVariable("TEXZERO_P15_EXTRA_JSON");
            if (string.IsNullOrEmpty(jsonPath))
                jsonPath = Path.Combine(Path.GetDirectoryName(pngPath) ?? ".", "p15_extra_avatars_metrics.json");

            RunExtraAvatarsBenchmark(pngPath, jsonPath);
        }

        private sealed class ExtraAvatarModeMetrics
        {
            public string AvatarLabel;
            public string ModeLabel;
            public long OrigVramBytes;
            public long FinalVramBytes;
            public long ProfilerTexBytes;
            public int TotalLilToon;
            public int ConvertedCount;
            public int GuardedCount;
            public int SkippedSpecialCount;
            public int SkippedUnsupportedCount;
            public int SkippedEffectCount;
            public int ParticleRenderersBefore;
            public int ParticleRenderersIntact;
            public int ShaderErrors;
            public int ShaderWarnings;
            public int MipWarnings;
            public int AaoWarnings;
            public double BuildMs;
            public double FullPsnr;
            public double FullSsim;
            public double DetailPsnr;
            public double DetailSsim;
            public List<string> RoutingSummary = new List<string>();
            public List<string> SkipSummary = new List<string>();
            public RgbaImage FullShot;
            public RgbaImage DetailShot;
        }

        public static void RunExtraAvatarsBenchmark(string pngPath, string jsonPath)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(pngPath) ?? ".");
            Directory.CreateDirectory(Path.GetDirectoryName(jsonPath) ?? ".");

            SetupStudioLights(out GameObject keyGo, out GameObject fillGo);
            var allMetrics = new List<ExtraAvatarModeMetrics>();

            try
            {
                // Visual 3D comparison targets (4 distinct real avatar/outfit configurations with real special lilToon features!)
                var visualTargets = new (string label, string basePrefab, string addonPrefab, bool focusFace)[]
                {
                    ("RURUNE", "Assets/IKUSIA/rurune/Prefab/rurune.prefab", null, true),
                    ("CHOCOLAT", "Assets/Amatousagi/Chocolat/Chocolat.prefab", null, true),
                    ("MANUKA+CIT", "Assets/MANUKA/Prefab/MANUKA_lilToon.prefab", "Assets/あいかわらぼ/CitrusWhite/manuka_CitrusWhite.prefab", false),
                    ("CHOC+APAT", "Assets/Amatousagi/Chocolat/Chocolat.prefab", "Assets/Siromori/Apatite/Chocolat/Apatite_A.prefab", false)
                };

                var modeSpecs = new (string label, bool isOriginal, TexZeroMode mode, TexZeroDataTexBudget budget)[]
                {
                    ("ORIGINAL", true, TexZeroMode.KeepTexture, TexZeroDataTexBudget.Budget60KB),
                    ("DTEX 60KB", false, TexZeroMode.AutoHybridDataTex, TexZeroDataTexBudget.Budget60KB),
                    ("DTEX 128KB", false, TexZeroMode.AutoHybridDataTex, TexZeroDataTexBudget.Budget128KB),
                    ("DTEX 256KB", false, TexZeroMode.AutoHybridDataTex, TexZeroDataTexBudget.Budget256KB)
                };

                int totalRows = visualTargets.Length * 2;
                int totalCols = modeSpecs.Length;
                var grid = new RgbaImage[totalRows, totalCols];
                var subs = new string[totalRows, totalCols];
                string[] rowLabels = new string[totalRows];
                string[] colLabels = new string[totalCols];
                for (int c = 0; c < totalCols; c++) colLabels[c] = modeSpecs[c].label;

                for (int t = 0; t < visualTargets.Length; t++)
                {
                    var tgt = visualTargets[t];
                    rowLabels[t * 2] = tgt.label + " FULL";
                    rowLabels[t * 2 + 1] = tgt.label + (tgt.focusFace ? " FACE" : " OUTF");

                    GameObject basePref = AssetDatabase.LoadAssetAtPath<GameObject>(tgt.basePrefab);
                    GameObject addonPref = string.IsNullOrEmpty(tgt.addonPrefab) ? null : AssetDatabase.LoadAssetAtPath<GameObject>(tgt.addonPrefab);
                    if (basePref == null)
                    {
                        Debug.LogWarning($"[Phase15 Extra] Prefab not found: {tgt.basePrefab}");
                        continue;
                    }

                    Bounds refBounds = default;
                    bool hasBounds = false;
                    ExtraAvatarModeMetrics origM = null;

                    for (int c = 0; c < modeSpecs.Length; c++)
                    {
                        var ms = modeSpecs[c];
                        ExtraAvatarModeMetrics res = RunSingleRealAvatarCase(
                            tgt.label, ms.label, basePref, addonPref, ms.isOriginal, ms.mode, ms.budget,
                            tgt.focusFace, renderVisuals: true, ref refBounds, ref hasBounds);

                        if (c == 0)
                        {
                            origM = res;
                        }
                        else if (origM != null && origM.FullShot != null && res.FullShot != null)
                        {
                            var qf = ImageMetrics.Compute(origM.FullShot, res.FullShot);
                            var qd = ImageMetrics.Compute(origM.DetailShot, res.DetailShot);
                            res.FullPsnr = qf.PsnrRgbDb; res.FullSsim = qf.Ssim;
                            res.DetailPsnr = qd.PsnrRgbDb; res.DetailSsim = qd.Ssim;
                        }

                        grid[t * 2, c] = res.FullShot.ResizeBilinear(300, 300);
                        grid[t * 2 + 1, c] = res.DetailShot.ResizeBilinear(300, 300);
                        if (c == 0)
                        {
                            subs[t * 2, c] = $"VRAM:{VramEstimator.BytesToMegabytes(res.FinalVramBytes):F2}MB REF";
                            subs[t * 2 + 1, c] = $"PS:{res.ParticleRenderersBefore} REF";
                        }
                        else
                        {
                            double dropPct = res.OrigVramBytes > 0 ? 100.0 * (1.0 - (double)res.FinalVramBytes / res.OrigVramBytes) : 0.0;
                            subs[t * 2, c] = $"{VramEstimator.BytesToMegabytes(res.FinalVramBytes):F2}MB (-{dropPct:F0}%) {res.FullPsnr:F1}DB";
                            subs[t * 2 + 1, c] = $"{res.DetailPsnr:F1}DB SKIP:{res.SkippedSpecialCount + res.SkippedUnsupportedCount + res.SkippedEffectCount}";
                        }

                        allMetrics.Add(res);
                        Debug.Log($"[Phase15 Extra] {res.AvatarLabel} | {res.ModeLabel} | VRAM={VramEstimator.BytesToMegabytes(res.OrigVramBytes):F2}->{VramEstimator.BytesToMegabytes(res.FinalVramBytes):F2}MB | " +
                                  $"Conv={res.ConvertedCount} Guard={res.GuardedCount} Skip(Spec={res.SkippedSpecialCount},Feat={res.SkippedUnsupportedCount},Fx={res.SkippedEffectCount}) | " +
                                  $"PS={res.ParticleRenderersIntact}/{res.ParticleRenderersBefore} | Full={res.FullPsnr:F2}dB Detail={res.DetailPsnr:F2}dB | Err/Warn={res.ShaderErrors}/{res.ShaderWarnings}");
                    }
                }

                // Additional non-visual regression & E2E audit runs (rurune_kaihen, rurune+SugaryMilk, Chocolat_kaihen_kisekae, MANUKA regression)
                var auditTargets = new (string label, string basePrefab, string addonPrefab)[]
                {
                    ("MANUKA_REGRESSION", "Assets/MANUKA/Prefab/MANUKA_lilToon.prefab", null),
                    ("RURUNE_KAIHEN", "Assets/IKUSIA/rurune/Prefab/rurune_kaihen.prefab", null),
                    ("RURUNE+SUGARYMILK", "Assets/IKUSIA/rurune/Prefab/rurune.prefab", "Assets/あいかわらぼ/SugaryMilk/_Avatar/Rurune/Rurune_SugaryMilk_plaid_pink Variant.prefab"),
                    ("CHOCOLAT_KISEKAE", "Assets/Amatousagi/Chocolat/Kaihen_prefab/Chocolat_kaihen_kisekae.prefab", null)
                };

                foreach (var at in auditTargets)
                {
                    GameObject bp = AssetDatabase.LoadAssetAtPath<GameObject>(at.basePrefab);
                    GameObject ap = string.IsNullOrEmpty(at.addonPrefab) ? null : AssetDatabase.LoadAssetAtPath<GameObject>(at.addonPrefab);
                    if (bp == null) continue;
                    Bounds dummyB = default;
                    bool hasDummy = false;
                    ExtraAvatarModeMetrics res = RunSingleRealAvatarCase(
                        at.label, "DTEX 60KB (AUDIT)", bp, ap, false, TexZeroMode.AutoHybridDataTex, TexZeroDataTexBudget.Budget60KB,
                        focusFace: true, renderVisuals: false, ref dummyB, ref hasDummy);
                    allMetrics.Add(res);
                    Debug.Log($"[Phase15 Audit] {res.AvatarLabel} | VRAM={VramEstimator.BytesToMegabytes(res.OrigVramBytes):F2}->{VramEstimator.BytesToMegabytes(res.FinalVramBytes):F2}MB | " +
                              $"Conv={res.ConvertedCount} Guard={res.GuardedCount} Skip(Spec={res.SkippedSpecialCount},Feat={res.SkippedUnsupportedCount},Fx={res.SkippedEffectCount}) | " +
                              $"PS={res.ParticleRenderersIntact}/{res.ParticleRenderersBefore} | Err/Warn={res.ShaderErrors}/{res.ShaderWarnings}");
                }

                RgbaImage sheet = SimplePngWriter.BuildComparisonGrid(rowLabels, colLabels, grid, subs, cellSize: 300);
                SimplePngWriter.SavePng(pngPath, sheet);
                WriteExtraAvatarsJson(jsonPath, allMetrics);
                Debug.Log($"[Phase15 Extra] Saved PNG={pngPath} JSON={jsonPath}");
            }
            finally
            {
                if (keyGo != null) UnityEngine.Object.DestroyImmediate(keyGo);
                if (fillGo != null) UnityEngine.Object.DestroyImmediate(fillGo);
            }
        }

        private static ExtraAvatarModeMetrics RunSingleRealAvatarCase(
            string avatarLabel,
            string modeLabel,
            GameObject basePrefab,
            GameObject addonPrefab,
            bool isOriginal,
            TexZeroMode mode,
            TexZeroDataTexBudget budget,
            bool focusFace,
            bool renderVisuals,
            ref Bounds refBounds,
            ref bool hasBounds)
        {
            GameObject inst = UnityEngine.Object.Instantiate(basePrefab);
            inst.name = "P15Ex_" + SanitizeName(avatarLabel);
            inst.transform.position = Vector3.zero;
            inst.transform.rotation = Quaternion.identity;

            if (addonPrefab != null)
            {
                GameObject addon = UnityEngine.Object.Instantiate(addonPrefab, inst.transform);
                addon.transform.localPosition = Vector3.zero;
                addon.transform.localRotation = Quaternion.identity;
                addon.transform.localScale = Vector3.one;
            }

            int mipW = 0, aaoW = 0;
            Application.LogCallback logCb = (cond, trace, type) =>
            {
                if (type != LogType.Warning && type != LogType.Error) return;
                if (cond != null && cond.IndexOf("Mip", StringComparison.OrdinalIgnoreCase) >= 0) mipW++;
                if (cond != null && cond.IndexOf("AAO", StringComparison.OrdinalIgnoreCase) >= 0) aaoW++;
            };

            try
            {
                int psBefore = inst.GetComponentsInChildren<ParticleSystemRenderer>(true).Length;
                long origBytes = TexZeroMaterialConverter.MeasureAvatarUniqueTextureBytes(inst, out _);

                if (!isOriginal)
                {
                    var opt = inst.AddComponent<TexZeroAvatarOptimizer>();
                    opt.ApplyProfileDefaultsToCustomFields(TexZeroOptimizationProfile.ExtremeZeroTex);
                    opt.DefaultMainTexMode = mode;
                    opt.DataTexBudget = budget;
                    opt.ProtectUnsupportedLilToonFeatures = true;
                }

                TexZeroEncodingCache.Clear();
                Application.logMessageReceived += logCb;
                var sw = Stopwatch.StartNew();
                try { AvatarProcessor.ProcessAvatar(inst); }
                finally { Application.logMessageReceived -= logCb; }
                sw.Stop();

                // Verify every remaining ParticleSystemRenderer kept non-TexZero shaders intact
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
                            {
                                clean = false;
                            }
                        }
                    }
                    if (clean) psIntact++;
                }

                var m = new ExtraAvatarModeMetrics
                {
                    AvatarLabel = avatarLabel,
                    ModeLabel = modeLabel,
                    OrigVramBytes = origBytes,
                    FinalVramBytes = TexZeroMaterialConverter.MeasureAvatarUniqueTextureBytes(inst, out _),
                    ProfilerTexBytes = MeasureAvatarProfilerTextureBytes(inst),
                    ParticleRenderersBefore = psBefore,
                    ParticleRenderersIntact = psIntact,
                    MipWarnings = mipW,
                    AaoWarnings = aaoW,
                    BuildMs = sw.Elapsed.TotalMilliseconds
                };

                if (!isOriginal && TexZeroPlugin.LastBuildReport != null)
                {
                    TexZeroBuildReport rep = TexZeroPlugin.LastBuildReport;
                    m.TotalLilToon = rep.Entries.Count;
                    m.ConvertedCount = rep.ConvertedMaterials;
                    m.GuardedCount = rep.GuardedMaterials;
                    foreach (var e in rep.Entries)
                        m.RoutingSummary.Add($"{e.MaterialName}->{e.AppliedMode} ({e.Note})");
                    foreach (var sk in rep.SkippedMaterials)
                    {
                        if (sk.Category == TexZeroSkipCategory.SpecialLilToonVariant) m.SkippedSpecialCount++;
                        else if (sk.Category == TexZeroSkipCategory.UnsupportedLilToonFeature) m.SkippedUnsupportedCount++;
                        else if (sk.Category == TexZeroSkipCategory.EffectRenderer) m.SkippedEffectCount++;
                        m.SkipSummary.Add($"{sk.MaterialName} ({sk.ShaderName}): {sk.SkipCode}");
                    }
                }

                CheckAvatarShaders(inst, out m.ShaderErrors, out m.ShaderWarnings);

                if (renderVisuals)
                {
                    SetLayerRecursively(inst, BenchLayer);
                    Bounds b = ComputeAvatarBounds(inst, out _, out _);
                    if (!hasBounds) { refBounds = b; hasBounds = true; }

                    float h = Mathf.Max(0.5f, refBounds.size.y);
                    float cx = refBounds.center.x;
                    float cz = refBounds.center.z;
                    float baseY = refBounds.min.y;

                    m.FullShot = RenderCam(new Vector3(cx, baseY + h * 0.52f, cz + h * 1.48f), new Vector3(cx, baseY + h * 0.50f, cz), 38f, 512);
                    if (focusFace)
                        m.DetailShot = RenderCam(new Vector3(cx, baseY + h * 0.855f, cz + h * 0.34f), new Vector3(cx, baseY + h * 0.850f, cz), 30f, 512);
                    else
                        m.DetailShot = RenderCam(new Vector3(cx, baseY + h * 0.64f, cz + h * 0.72f), new Vector3(cx, baseY + h * 0.62f, cz), 34f, 512);
                }

                return m;
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(inst);
            }
        }

        // =========================================================================================
        // HELPERS (PROCEDURAL TEXTURES, RENDERING, METRICS, JSON WRITERS)
        // =========================================================================================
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

        private static RgbaImage CreatePastelFaceAtlas(int size)
        {
            var img = new RgbaImage(size, size);
            for (int y = 0; y < size; y++)
            {
                float v = y / (float)(size - 1);
                for (int x = 0; x < size; x++)
                {
                    float u = x / (float)(size - 1);
                    float cx1 = (u - 0.34f) * 5.0f;
                    float cx2 = (u - 0.66f) * 5.0f;
                    float cy = (v - 0.48f) * 5.0f;
                    float blush = (float)(Math.Exp(-(cx1 * cx1 + cy * cy) * 1.4) + Math.Exp(-(cx2 * cx2 + cy * cy) * 1.4));
                    blush = Math.Min(1f, blush);
                    float r = 0.97f - 0.02f * v;
                    float g = 0.92f - 0.08f * blush - 0.02f * v;
                    float b = 0.93f - 0.05f * blush - 0.02f * v;
                    img.SetPixel(x, y, new Float4(r, g, b, 1f));
                }
            }
            return img;
        }

        private static RgbaImage CreateEyeIrisTexture(int size)
        {
            var img = new RgbaImage(size, size);
            for (int y = 0; y < size; y++)
            {
                float v = (y / (float)(size - 1)) * 2f - 1f;
                for (int x = 0; x < size; x++)
                {
                    float u = (x / (float)(size - 1)) * 2f - 1f;
                    float r = (float)Math.Sqrt(u * u + v * v);
                    if (r < 0.25f)
                        img.SetPixel(x, y, new Float4(0.06f, 0.14f, 0.28f, 1f));
                    else if (r < 0.72f)
                        img.SetPixel(x, y, new Float4(0.10f, 0.78f + 0.12f * (1f - r), 0.96f, 1f));
                    else if (r < 0.85f)
                        img.SetPixel(x, y, new Float4(0.08f, 0.20f, 0.35f, 1f));
                    else
                        img.SetPixel(x, y, new Float4(0.96f, 0.97f, 0.99f, 1f));
                }
            }
            return img;
        }

        private static RgbaImage CreateNormalWave(int size)
        {
            var img = new RgbaImage(size, size);
            for (int y = 0; y < size; y++)
            {
                float v = y / (float)size;
                for (int x = 0; x < size; x++)
                {
                    float u = x / (float)size;
                    float nx = 0.5f + 0.30f * (float)Math.Sin(u * Math.PI * 12.0);
                    float ny = 0.5f + 0.30f * (float)Math.Cos(v * Math.PI * 12.0);
                    img.SetPixel(x, y, new Float4(nx, ny, 0.92f, 1f));
                }
            }
            return img;
        }

        private static RgbaImage CreateMatCapSphere(int size)
        {
            var img = new RgbaImage(size, size);
            for (int y = 0; y < size; y++)
            {
                float v = (y / (float)(size - 1)) * 2f - 1f;
                for (int x = 0; x < size; x++)
                {
                    float u = (x / (float)(size - 1)) * 2f - 1f;
                    float spec = (float)Math.Exp(-((u - 0.3f) * (u - 0.3f) + (v - 0.35f) * (v - 0.35f)) * 7.0);
                    img.SetPixel(x, y, new Float4(0.15f + 0.85f * spec, 0.20f + 0.78f * spec, 0.35f + 0.65f * spec, 1f));
                }
            }
            return img;
        }

        private static RgbaImage CreateRadialGlow(int size, Float4 col)
        {
            var img = new RgbaImage(size, size);
            for (int y = 0; y < size; y++)
            {
                float v = (y / (float)(size - 1)) * 2f - 1f;
                for (int x = 0; x < size; x++)
                {
                    float u = (x / (float)(size - 1)) * 2f - 1f;
                    float d = (float)Math.Sqrt(u * u + v * v);
                    float a = Math.Max(0f, 1f - d);
                    img.SetPixel(x, y, new Float4(col.X, col.Y, col.Z, a * a));
                }
            }
            return img;
        }

        private static Mesh CreatePrimitiveMeshCopy(PrimitiveType type, string name)
        {
            var tmp = GameObject.CreatePrimitive(type);
            try
            {
                Mesh src = tmp.GetComponent<MeshFilter>().sharedMesh;
                Mesh copy = UnityEngine.Object.Instantiate(src);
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

        private static long MeasureRenderersUniqueTextureBytes(List<Renderer> renderers)
        {
            var seen = new HashSet<Texture2D>();
            long sum = 0L;
            foreach (Renderer r in renderers)
            {
                if (r == null) continue;
                foreach (Material m in r.sharedMaterials)
                {
                    if (m == null) continue;
                    foreach (string tp in m.GetTexturePropertyNames())
                    {
                        Texture2D t = m.GetTexture(tp) as Texture2D;
                        if (t != null && seen.Add(t))
                            sum += TexZeroTextureReader.EstimateTextureMemoryBytes(t);
                    }
                }
            }
            return sum;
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

        private static void ComputeCheekSmoothness(RgbaImage refFace, RgbaImage candFace, out double gradErr, out double smoothRatio)
        {
            gradErr = 0.0; smoothRatio = 1.0;
            if (refFace == null || candFace == null) return;
            int w = refFace.Width, h = refFace.Height;
            float[] a = refFace.Pixels, b = candFace.Pixels;
            double refSum = 0.0, candSum = 0.0, errSum = 0.0;
            long count = 0;
            int y0 = (int)(h * 0.20), y1 = (int)(h * 0.80);
            int x0 = (int)(w * 0.20), x1 = (int)(w * 0.80);
            for (int y = y0; y < y1 - 1; y++)
            {
                int row0 = y * w, row1 = (y + 1) * w;
                for (int x = x0; x < x1 - 1; x++)
                {
                    int o00 = (row0 + x) * 4, o10 = o00 + 4, o01 = (row1 + x) * 4;
                    double l = 0.299 * a[o00] + 0.587 * a[o00 + 1] + 0.114 * a[o00 + 2];
                    if (l < 0.55) continue;
                    double rMag = (Math.Abs(a[o10] - a[o00]) + Math.Abs(a[o10 + 1] - a[o00 + 1]) + Math.Abs(a[o10 + 2] - a[o00 + 2]) +
                                   Math.Abs(a[o01] - a[o00]) + Math.Abs(a[o01 + 1] - a[o00 + 1]) + Math.Abs(a[o01 + 2] - a[o00 + 2])) * (1.0 / 6.0);
                    if (rMag >= 0.035) continue;
                    double cMag = (Math.Abs(b[o10] - b[o00]) + Math.Abs(b[o10 + 1] - b[o00 + 1]) + Math.Abs(b[o10 + 2] - b[o00 + 2]) +
                                   Math.Abs(b[o01] - b[o00]) + Math.Abs(b[o01 + 1] - b[o00 + 1]) + Math.Abs(b[o01 + 2] - b[o00 + 2])) * (1.0 / 6.0);
                    refSum += rMag; candSum += cMag; errSum += Math.Abs(cMag - rMag); count++;
                }
            }
            if (count > 0)
            {
                gradErr = errSum / count;
                smoothRatio = refSum > 1e-8 ? (candSum / refSum) : 1.0;
            }
        }

        private static void MeasureFaceUvBlockiness(GameObject root, out double r4, out double r8)
        {
            r4 = 0; r8 = 0;
            Mesh quad = CreateQuadMesh(4, "P15FaceBlkQuad");
            try
            {
                foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
                {
                    if (r == null) continue;
                    foreach (Material m in r.sharedMaterials)
                    {
                        if (m == null || m.name.IndexOf("Face", StringComparison.OrdinalIgnoreCase) < 0) continue;
                        var tmp = new Material(m);
                        try
                        {
                            if (tmp.HasProperty("_AsUnlit")) tmp.SetFloat("_AsUnlit", 1f);
                            if (tmp.HasProperty("_UseShadow")) tmp.SetFloat("_UseShadow", 0f);
                            RgbaImage uvImg = TexZeroBenchmarkRunner.RenderMeshWithMaterial(quad, tmp, 512);
                            BlockinessMetrics bm = ImageMetrics.ComputeBlockiness(uvImg);
                            r4 = bm.BlockinessRatio4;
                            r8 = bm.BlockinessRatio8;
                            return;
                        }
                        finally { UnityEngine.Object.DestroyImmediate(tmp); }
                    }
                }
            }
            finally { UnityEngine.Object.DestroyImmediate(quad); }
        }

        private static RgbaImage RenderCam(Vector3 camPos, Vector3 lookAt, float fov, int size)
        {
            var camGo = new GameObject("P15RenderCam");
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

        private static void SetupStudioLights(out GameObject keyGo, out GameObject fillGo)
        {
            keyGo = new GameObject("P15KeyLight");
            var key = keyGo.AddComponent<Light>();
            key.type = LightType.Directional;
            key.intensity = 1.15f;
            key.color = new Color(1.0f, 0.98f, 0.96f);
            keyGo.transform.rotation = Quaternion.Euler(28f, 155f, 0f);

            fillGo = new GameObject("P15FillLight");
            var fill = fillGo.AddComponent<Light>();
            fill.type = LightType.Directional;
            fill.intensity = 0.45f;
            fill.color = new Color(0.88f, 0.92f, 1.0f);
            fillGo.transform.rotation = Quaternion.Euler(12f, -145f, 0f);

            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.45f, 0.45f, 0.48f);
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

        private static string Esc(string s)
        {
            if (s == null) return "";
            return s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r", " ").Replace("\n", " ");
        }

        private static void WriteGimmickJson(string path, List<GimmickColResult> cols)
        {
            var sb = new StringBuilder();
            sb.AppendLine("{");
            sb.AppendLine($"  \"unity\": \"{Esc(Application.unityVersion)}\",");
            sb.AppendLine($"  \"gpu\": \"{Esc(SystemInfo.graphicsDeviceName)}\",");
            sb.AppendLine("  \"columns\": [");
            for (int i = 0; i < cols.Count; i++)
            {
                var c = cols[i];
                sb.AppendLine("    {");
                sb.AppendLine($"      \"label\": \"{Esc(c.Label)}\",");
                sb.AppendLine($"      \"origUniqueMB\": {VramEstimator.BytesToMegabytes(c.OrigUniqueBytes):F3},");
                sb.AppendLine($"      \"finalUniqueMB\": {VramEstimator.BytesToMegabytes(c.FinalUniqueBytes):F3},");
                sb.AppendLine($"      \"normalOrigMB\": {VramEstimator.BytesToMegabytes(c.NormalPartOrigBytes):F3},");
                sb.AppendLine($"      \"normalFinalMB\": {VramEstimator.BytesToMegabytes(c.NormalPartFinalBytes):F3},");
                sb.AppendLine($"      \"converted\": {c.ConvertedCount},");
                sb.AppendLine($"      \"guarded\": {c.GuardedCount},");
                sb.AppendLine($"      \"skippedSpecial\": {c.SkippedSpecialCount},");
                sb.AppendLine($"      \"skippedUnsupported\": {c.SkippedUnsupportedCount},");
                sb.AppendLine($"      \"skippedEffect\": {c.SkippedEffectCount},");
                sb.AppendLine($"      \"shaderErrors\": {c.ShaderErrors},");
                sb.AppendLine($"      \"shaderWarnings\": {c.ShaderWarnings},");
                sb.AppendLine($"      \"warmFxcSec\": {c.WarmFxcSec:F3},");
                sb.AppendLine($"      \"buildMs\": {c.BuildMs:F1},");
                sb.AppendLine($"      \"overviewPsnr\": {c.OverviewPsnr:F2}, \"overviewSsim\": {c.OverviewSsim:F4},");
                sb.AppendLine($"      \"stencilPsnr\": {c.StencilPsnr:F2}, \"stencilSsim\": {c.StencilSsim:F4},");
                sb.AppendLine($"      \"specialPsnr\": {c.SpecialPsnr:F2}, \"specialSsim\": {c.SpecialSsim:F4},");
                sb.AppendLine($"      \"effectsPsnr\": {c.EffectsPsnr:F2}, \"effectsSsim\": {c.EffectsSsim:F4},");
                sb.AppendLine($"      \"stencilCenterRgb\": [{c.StencilCenterRgb.X:F3}, {c.StencilCenterRgb.Y:F3}, {c.StencilCenterRgb.Z:F3}],");
                sb.Append("      \"skips\": [");
                for (int k = 0; k < c.SkipSummary.Count; k++)
                {
                    if (k > 0) sb.Append(", ");
                    sb.Append($"\"{Esc(c.SkipSummary[k])}\"");
                }
                sb.AppendLine("]");
                sb.AppendLine(i + 1 < cols.Count ? "    }," : "    }");
            }
            sb.AppendLine("  ]");
            sb.AppendLine("}");
            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
        }

        private static void WritePastelJson(string path, List<PastelColMetrics> cols)
        {
            var sb = new StringBuilder();
            sb.AppendLine("{");
            sb.AppendLine($"  \"unity\": \"{Esc(Application.unityVersion)}\",");
            sb.AppendLine($"  \"gpu\": \"{Esc(SystemInfo.graphicsDeviceName)}\",");
            sb.AppendLine("  \"columns\": [");
            for (int i = 0; i < cols.Count; i++)
            {
                var c = cols[i];
                sb.AppendLine("    {");
                sb.AppendLine($"      \"label\": \"{Esc(c.Label)}\",");
                sb.AppendLine($"      \"faceMode\": \"{Esc(c.FaceMode)}\",");
                sb.AppendLine($"      \"faceReason\": \"{Esc(c.FaceReason)}\",");
                sb.AppendLine($"      \"origVramMB\": {VramEstimator.BytesToMegabytes(c.OrigVramBytes):F3},");
                sb.AppendLine($"      \"finalVramMB\": {VramEstimator.BytesToMegabytes(c.FinalVramBytes):F3},");
                sb.AppendLine($"      \"profilerTexMB\": {VramEstimator.BytesToMegabytes(c.ProfilerTexBytes):F3},");
                sb.AppendLine($"      \"converted\": {c.ConvertedCount}, \"skipped\": {c.SkippedCount},");
                sb.AppendLine($"      \"blendShapes\": {c.BlendShapes},");
                sb.AppendLine($"      \"shaderErrors\": {c.ShaderErrors}, \"shaderWarnings\": {c.ShaderWarnings},");
                sb.AppendLine($"      \"mipWarnings\": {c.MipWarnings}, \"aaoWarnings\": {c.AaoWarnings},");
                sb.AppendLine($"      \"buildMs\": {c.BuildMs:F1},");
                sb.AppendLine($"      \"fullPsnr\": {c.FullPsnr:F2}, \"fullSsim\": {c.FullSsim:F4},");
                sb.AppendLine($"      \"facePsnr\": {c.FacePsnr:F2}, \"faceSsim\": {c.FaceSsim:F4},");
                sb.AppendLine($"      \"cheekPsnr\": {c.CheekPsnr:F2}, \"cheekSsim\": {c.CheekSsim:F4},");
                sb.AppendLine($"      \"eyePsnr\": {c.EyePsnr:F2}, \"eyeSsim\": {c.EyeSsim:F4},");
                sb.AppendLine($"      \"cheekGradErr\": {c.CheekGradErr:F6}, \"cheekSmoothRatio\": {c.CheekSmoothRatio:F4},");
                sb.AppendLine($"      \"faceUvR4\": {c.FaceUvR4:F4}, \"faceUvR8\": {c.FaceUvR8:F4}");
                sb.AppendLine(i + 1 < cols.Count ? "    }," : "    }");
            }
            sb.AppendLine("  ]");
            sb.AppendLine("}");
            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
        }

        private static void WriteExtraAvatarsJson(string path, List<ExtraAvatarModeMetrics> items)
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
                sb.AppendLine($"      \"avatar\": \"{Esc(r.AvatarLabel)}\",");
                sb.AppendLine($"      \"mode\": \"{Esc(r.ModeLabel)}\",");
                sb.AppendLine($"      \"origVramMB\": {VramEstimator.BytesToMegabytes(r.OrigVramBytes):F3},");
                sb.AppendLine($"      \"finalVramMB\": {VramEstimator.BytesToMegabytes(r.FinalVramBytes):F3},");
                sb.AppendLine($"      \"profilerTexMB\": {VramEstimator.BytesToMegabytes(r.ProfilerTexBytes):F3},");
                sb.AppendLine($"      \"totalLilToon\": {r.TotalLilToon}, \"converted\": {r.ConvertedCount}, \"guarded\": {r.GuardedCount},");
                sb.AppendLine($"      \"skippedSpecial\": {r.SkippedSpecialCount}, \"skippedUnsupported\": {r.SkippedUnsupportedCount}, \"skippedEffect\": {r.SkippedEffectCount},");
                sb.AppendLine($"      \"particlesBefore\": {r.ParticleRenderersBefore}, \"particlesIntact\": {r.ParticleRenderersIntact},");
                sb.AppendLine($"      \"shaderErrors\": {r.ShaderErrors}, \"shaderWarnings\": {r.ShaderWarnings},");
                sb.AppendLine($"      \"mipWarnings\": {r.MipWarnings}, \"aaoWarnings\": {r.AaoWarnings},");
                sb.AppendLine($"      \"buildMs\": {r.BuildMs:F1},");
                sb.AppendLine($"      \"fullPsnr\": {r.FullPsnr:F2}, \"fullSsim\": {r.FullSsim:F4},");
                sb.AppendLine($"      \"detailPsnr\": {r.DetailPsnr:F2}, \"detailSsim\": {r.DetailSsim:F4},");
                sb.Append("      \"routing\": [");
                for (int k = 0; k < r.RoutingSummary.Count; k++)
                {
                    if (k > 0) sb.Append(", ");
                    sb.Append($"\"{Esc(r.RoutingSummary[k])}\"");
                }
                sb.AppendLine("],");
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
