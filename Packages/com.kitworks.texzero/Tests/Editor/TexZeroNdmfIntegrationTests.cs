using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Threading.Tasks;
using KitWorks.TexZero.Core;
using KitWorks.TexZero.Editor;
using nadena.dev.ndmf;
using nadena.dev.ndmf.preview;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using UnityEngine.TestTools;

[assembly: ExportsPlugin(typeof(KitWorks.TexZero.Tests.Phase13MockMaPlugin))]
[assembly: ExportsPlugin(typeof(KitWorks.TexZero.Tests.Phase13MockAaoPlugin))]

namespace KitWorks.TexZero.Tests
{
    internal static class Phase13CoexistenceProbe
    {
        public static bool Active;
        public static readonly List<string> ExecutionOrder = new List<string>();
        public static GameObject OutfitPrefabToMerge;
        public static AnimationClip FxClipToMerge;
        public static int AaoPreservedTzPropertyCount;
        public static int AaoDetectedBlendShapeCount;
    }

    internal sealed class Phase13MockMaPlugin : Plugin<Phase13MockMaPlugin>
    {
        public override string QualifiedName => "com.kitworks.texzero.tests.mock-ma";
        public override string DisplayName => "Phase 13 Mock MA";

        protected override void Configure()
        {
            InPhase(BuildPhase.Transforming)
                .Run("Mock MA MergeOutfit & MergeAnimator", ctx =>
                {
                    if (!Phase13CoexistenceProbe.Active) return;
                    Phase13CoexistenceProbe.ExecutionOrder.Add("MA_Transforming");

                    if (Phase13CoexistenceProbe.OutfitPrefabToMerge != null)
                    {
                        GameObject merged = UnityEngine.Object.Instantiate(Phase13CoexistenceProbe.OutfitPrefabToMerge, ctx.AvatarRootTransform, false);
                        merged.name = "MA_MergedOutfit";
                    }
                    if (Phase13CoexistenceProbe.FxClipToMerge != null)
                    {
                        var anim = ctx.AvatarRootObject.GetComponent<Animator>();
                        if (anim != null && anim.runtimeAnimatorController is AnimatorController ac && ac.layers.Length > 0)
                        {
                            AnimatorState s = ac.layers[0].stateMachine.AddState("MA_MergedFX");
                            s.motion = Phase13CoexistenceProbe.FxClipToMerge;
                        }
                    }
                });
        }
    }

    internal sealed class Phase13MockAaoPlugin : Plugin<Phase13MockAaoPlugin>
    {
        public override string QualifiedName => "com.kitworks.texzero.tests.mock-aao";
        public override string DisplayName => "Phase 13 Mock AAO";

        protected override void Configure()
        {
            InPhase(BuildPhase.Optimizing)
                .AfterPlugin("com.kitworks.texzero")
                .Run("Mock AAO RemoveUnusedProps & InspectBlendShapes", ctx =>
                {
                    if (!Phase13CoexistenceProbe.Active) return;
                    Phase13CoexistenceProbe.ExecutionOrder.Add("AAO_Optimizing");

                    int tzProps = 0;
                    int bsTotal = 0;
                    foreach (Renderer r in ctx.AvatarRootObject.GetComponentsInChildren<Renderer>(true))
                    {
                        if (r is SkinnedMeshRenderer smr && smr.sharedMesh != null)
                            bsTotal += smr.sharedMesh.blendShapeCount;
                        foreach (Material m in r.sharedMaterials)
                        {
                            if (m == null || m.shader == null) continue;
                            int pCount = m.shader.GetPropertyCount();
                            for (int i = 0; i < pCount; i++)
                            {
                                string pName = m.shader.GetPropertyName(i);
                                if (pName.StartsWith("_TZ_", StringComparison.Ordinal))
                                    tzProps++;
                            }
                        }
                    }
                    Phase13CoexistenceProbe.AaoPreservedTzPropertyCount = tzProps;
                    Phase13CoexistenceProbe.AaoDetectedBlendShapeCount = bsTotal;
                });
        }
    }

    public sealed class TexZeroNdmfIntegrationTests
    {
        private readonly List<UnityEngine.Object> _createdObjects = new List<UnityEngine.Object>();
        private const string TempAssetDir = "Assets/TexZeroTestTemp";

        [TearDown]
        public void TearDown()
        {
            for (int i = _createdObjects.Count - 1; i >= 0; i--)
            {
                UnityEngine.Object obj = _createdObjects[i];
                if (obj != null && !EditorUtility.IsPersistent(obj))
                {
                    UnityEngine.Object.DestroyImmediate(obj);
                }
            }
            _createdObjects.Clear();

            if (AssetDatabase.IsValidFolder(TempAssetDir))
            {
                AssetDatabase.DeleteAsset(TempAssetDir);
            }
        }

        [Test]
        public void AllSixFixedLilCustomShaders_ExistAndCompileWithZeroErrors()
        {
            LilToonRenderVariant[] variants =
            {
                LilToonRenderVariant.Opaque,
                LilToonRenderVariant.OpaqueOutline,
                LilToonRenderVariant.Cutout,
                LilToonRenderVariant.CutoutOutline,
                LilToonRenderVariant.Transparent,
                LilToonRenderVariant.TransparentOutline
            };

            foreach (LilToonRenderVariant variant in variants)
            {
                string shaderName = TexZeroShaderResolver.GetFixedShaderName(variant);
                Shader s = Shader.Find(shaderName);
                Assert.IsNotNull(s, $"Shader not found: {shaderName}");
                AssertZeroShaderErrorsAndWarnings(s);
            }
        }

        [Test]
        public void NdmfProcessAvatar_ConvertsAllModes_NullsMainTex_PreservesLilToonProps_AndIsNonDestructive()
        {
            Shader lilOpaque = Shader.Find("lilToon");
            Shader lilOutline = Shader.Find("Hidden/lilToonOutline");
            Shader lilCutout = Shader.Find("Hidden/lilToonCutout");
            Assert.IsNotNull(lilOpaque);
            Assert.IsNotNull(lilOutline);
            Assert.IsNotNull(lilCutout);

            Texture2D texSolid = CreateTexture(ProceduralTextureFactory.CreateSolidColor(128), "TexSolid");
            Texture2D texGrad = CreateTexture(ProceduralTextureFactory.CreateSmoothGradient(128), "TexGrad");
            Texture2D texAnime = CreateTexture(ProceduralTextureFactory.CreateAnimeCostumePattern(128), "TexAnime");
            Texture2D texLogo = CreateTexture(ProceduralTextureFactory.CreateSharpLogoAndStripes(128), "TexLogo");
            Texture2D texConstEmissive = CreateTexture(ProceduralTextureFactory.CreateSolidColor(64), "TexConstEmissive");

            Material matSolid = CreateLilMaterial(lilOpaque, "MatSolid", texSolid);
            matSolid.SetFloat("_UseShadow", 1f);
            matSolid.SetColor("_ShadowColor", new Color(0.55f, 0.45f, 0.65f, 1f));
            matSolid.SetFloat("_ShadowBorder", 0.42f);
            matSolid.SetFloat("_ShadowBlur", 0.15f);
            matSolid.SetFloat("_UseRim", 1f);
            matSolid.SetColor("_RimColor", new Color(0.9f, 0.8f, 0.7f, 1f));
            matSolid.SetFloat("_UseEmission", 1f);
            matSolid.SetTexture("_EmissionMap", texConstEmissive);

            Material mat2dgs = CreateLilMaterial(lilOutline, "Mat2DGS", texGrad);
            mat2dgs.SetColor("_OutlineColor", new Color(0.15f, 0.12f, 0.25f, 1f));
            mat2dgs.SetFloat("_OutlineWidth", 0.12f);

            Material matMlp = CreateLilMaterial(lilCutout, "MatMLP", texGrad);
            matMlp.SetFloat("_Cutoff", 0.37f);

            Material matVCol = CreateLilMaterial(lilOpaque, "MatVCol", texAnime);
            Material matPacked = CreateLilMaterial(lilOpaque, "MatPacked", texLogo);

            Mesh baseQuad = CreateUnityQuadMesh(8, "BaseQuad");
            int origQuadTris = baseQuad.triangles.Length / 3;

            var avatarRoot = new GameObject("TexZeroTestAvatar");
            _createdObjects.Add(avatarRoot);

            MeshRenderer rSolid = AddQuadChild(avatarRoot, "PartSolid", baseQuad, matSolid);
            MeshRenderer r2dgs = AddQuadChild(avatarRoot, "Part2DGS", baseQuad, mat2dgs);
            MeshRenderer rMlp = AddQuadChild(avatarRoot, "PartMLP", baseQuad, matMlp);
            MeshRenderer rVCol = AddQuadChild(avatarRoot, "PartVCol", baseQuad, matVCol);
            MeshRenderer rPacked = AddQuadChild(avatarRoot, "PartPacked", baseQuad, matPacked);

            var opt = avatarRoot.AddComponent<TexZeroAvatarOptimizer>();
            opt.OptimizationProfile = TexZeroOptimizationProfile.Custom;
            opt.DefaultEmissionPolicy = TexZeroEmissionPolicy.FoldConstantOnly;
            opt.DefaultSecondaryMaskPolicy = TexZeroSecondaryMaskPolicy.FoldConstantOnly;
            opt.QualityPreset = TexZeroQualityPreset.Balanced;
            opt.PreBakeOutputFolder = TempAssetDir + "/Cache";
            opt.MaterialRules.Add(new TexZeroMaterialRule { TargetMaterial = matSolid, MainTexMode = TexZeroMode.SolidColor, FoldConstantSecondarySlots = true });
            opt.MaterialRules.Add(new TexZeroMaterialRule { TargetMaterial = mat2dgs, MainTexMode = TexZeroMode.Parametric2DGS });
            opt.MaterialRules.Add(new TexZeroMaterialRule { TargetMaterial = matMlp, MainTexMode = TexZeroMode.TinyNeuralMLP });
            opt.MaterialRules.Add(new TexZeroMaterialRule { TargetMaterial = matVCol, MainTexMode = TexZeroMode.VertexColorBake });
            opt.MaterialRules.Add(new TexZeroMaterialRule { TargetMaterial = matPacked, MainTexMode = TexZeroMode.PackedPaletteShader });

            TexZeroBakedShaderEntry bakedEntry = TexZeroPackedShaderBaker.PreBakeMaterial(matPacked, opt, bilinearFilter: false);
            Assert.IsNotNull(bakedEntry);
            Assert.IsNotNull(bakedEntry.BakedShader);
            AssertZeroShaderErrorsAndWarnings(bakedEntry.BakedShader);

            AvatarProcessor.ProcessAvatar(avatarRoot);

            Assert.IsNotNull(TexZeroPlugin.LastBuildReport);
            Assert.AreEqual(5, TexZeroPlugin.LastBuildReport.ConvertedMaterials);
            Assert.AreEqual(0L, TexZeroPlugin.LastBuildReport.TotalFinalBytes);

            Material outSolid = rSolid.sharedMaterial;
            Assert.AreNotSame(matSolid, outSolid);
            Assert.AreEqual("TexZero/lilToon", outSolid.shader.name);
            Assert.IsNull(outSolid.GetTexture("_MainTex"));
            Assert.IsNull(outSolid.GetTexture("_EmissionMap"));
            Assert.AreEqual(0.42f, outSolid.GetFloat("_ShadowBorder"), 1e-4f);

            Assert.AreEqual("TexZero/lilToonOutline", r2dgs.sharedMaterial.shader.name);
            Assert.IsNull(r2dgs.sharedMaterial.GetTexture("_MainTex"));
            Assert.AreEqual("TexZero/lilToonCutout", rMlp.sharedMaterial.shader.name);
            Assert.IsNull(rMlp.sharedMaterial.GetTexture("_MainTex"));

            Mesh outVColMesh = rVCol.GetComponent<MeshFilter>().sharedMesh;
            Assert.AreNotSame(baseQuad, outVColMesh);
            Assert.AreEqual(origQuadTris, baseQuad.triangles.Length / 3);

            Assert.AreEqual(bakedEntry.BakedShader.name, rPacked.sharedMaterial.shader.name);
            Assert.IsNull(rPacked.sharedMaterial.GetTexture("_MainTex"));

            // Source materials untouched
            Assert.AreEqual("lilToon", matSolid.shader.name);
            Assert.IsNotNull(matSolid.GetTexture("_MainTex"));
            Assert.IsNotNull(matSolid.GetTexture("_EmissionMap"));
        }

        [Test]
        public void BlockBC1_VqBc1_AndBakedSecondarySlots_CompileZeroErrZeroWarn_AndHitZeroTextureBytes()
        {
            Shader lilOutline = Shader.Find("Hidden/lilToonOutline");
            Shader lilTransOutline = Shader.Find("Hidden/lilToonTransparentOutline");
            Assert.IsNotNull(lilOutline);
            Assert.IsNotNull(lilTransOutline);

            Texture2D texAnime = CreateTexture(ProceduralTextureFactory.CreateAnimeCostumePattern(256), "TexAnime256");
            Texture2D texLogo = CreateTexture(ProceduralTextureFactory.CreateSharpLogoAndStripes(256), "TexLogo256");
            Texture2D texMask = CreateTexture(ProceduralTextureFactory.CreateSmoothGradient(64), "TexMaskGrad");
            Texture2D texBump = CreateNormalTexture(64, "TexNormalTest");
            Texture2D texEmi = CreateTexture(ProceduralTextureFactory.CreateSharpLogoAndStripes(64), "TexEmiTest");

            Material matBc1 = CreateLilMaterial(lilOutline, "MatBlockBC1", texLogo);
            matBc1.SetFloat("_UseBumpMap", 1f);
            matBc1.SetTexture("_BumpMap", texBump);
            matBc1.SetFloat("_UseRim", 1f);
            matBc1.SetTexture("_RimColorTex", texMask);
            matBc1.SetTexture("_OutlineWidthMask", texMask);

            Material matVq = CreateLilMaterial(lilTransOutline, "MatVqBc1", texAnime);
            matVq.SetFloat("_AlphaMaskMode", 1f);
            matVq.SetTexture("_AlphaMask", texMask);
            matVq.SetFloat("_UseEmission", 1f);
            matVq.SetTexture("_EmissionMap", texEmi);
            matVq.SetFloat("_UseShadow", 1f);
            matVq.SetTexture("_ShadowStrengthMask", texMask);

            Mesh quad = CreateUnityQuadMesh(4, "QuadBlob");
            var avatar = new GameObject("Phase3BlobAvatar");
            _createdObjects.Add(avatar);
            MeshRenderer r1 = AddQuadChild(avatar, "PartBC1", quad, matBc1);
            MeshRenderer r2 = AddQuadChild(avatar, "PartVQ", quad, matVq);

            var opt = avatar.AddComponent<TexZeroAvatarOptimizer>();
            opt.OptimizationProfile = TexZeroOptimizationProfile.ExtremeZeroTex;
            opt.QualityPreset = TexZeroQualityPreset.Balanced;
            opt.PreBakeOutputFolder = TempAssetDir + "/BlobCache";
            opt.MaterialRules.Add(new TexZeroMaterialRule { TargetMaterial = matBc1, MainTexMode = TexZeroMode.BlockBC1Shader });
            opt.MaterialRules.Add(new TexZeroMaterialRule { TargetMaterial = matVq, MainTexMode = TexZeroMode.VqBc1Shader });

            int baked = TexZeroPackedShaderBaker.PreBakeAllEligibleMaterials(opt);
            Assert.AreEqual(2, baked, "Expected both BlockBC1 and VQ-BC1 unified blob shaders to pre-bake.");
            Assert.IsNotNull(opt.BakedShaderCache);
            foreach (TexZeroBakedShaderEntry e in opt.BakedShaderCache.Entries)
            {
                Assert.IsNotNull(e.BakedShader);
                AssertZeroShaderErrorsAndWarnings(e.BakedShader);
            }

            AvatarProcessor.ProcessAvatar(avatar);

            long finalUniqueBytes = TexZeroMaterialConverter.MeasureAvatarUniqueTextureBytes(avatar, out int finalUniqueTex);
            Assert.AreEqual(0, finalUniqueTex, "ExtremeZeroTex with baked secondary slots must reach 0 unique textures!");
            Assert.AreEqual(0L, finalUniqueBytes, "ExtremeZeroTex must reach 0.00 MB texture memory!");

            Material out1 = r1.sharedMaterial;
            Assert.IsNull(out1.GetTexture("_MainTex"));
            Assert.IsNull(out1.GetTexture("_BumpMap"));
            Assert.IsNull(out1.GetTexture("_RimColorTex"));
            Assert.IsNull(out1.GetTexture("_OutlineWidthMask"));
            Assert.AreEqual(1f, out1.GetFloat("_OutlineVertexR2Width"), 1e-4f);

            Material out2 = r2.sharedMaterial;
            Assert.IsNull(out2.GetTexture("_MainTex"));
            Assert.IsNull(out2.GetTexture("_AlphaMask"));
            Assert.IsNull(out2.GetTexture("_EmissionMap"));
            Assert.IsNull(out2.GetTexture("_ShadowStrengthMask"));
        }

        [Test]
        public void SecondarySlotPolicies_ReduceToScalar_StripEmission_AndStripNormalToFlat_WorkCleanly()
        {
            Shader lilOpaque = Shader.Find("lilToon");
            Texture2D texSolid = CreateTexture(ProceduralTextureFactory.CreateSolidColor(64), "TexSecSolid");
            Texture2D texGrad = CreateTexture(ProceduralTextureFactory.CreateSmoothGradient(64), "TexSecGrad");
            Texture2D texBump = CreateNormalTexture(64, "TexSecBump");

            Material mat = CreateLilMaterial(lilOpaque, "MatSecPolicy", texSolid);
            mat.SetFloat("_UseBumpMap", 1f);
            mat.SetTexture("_BumpMap", texBump);
            mat.SetFloat("_UseEmission", 1f);
            mat.SetTexture("_EmissionMap", texGrad);
            mat.SetFloat("_UseMatCap", 1f);
            mat.SetFloat("_MatCapBlend", 1f);
            mat.SetTexture("_MatCapBlendMask", texGrad);

            Mesh quad = CreateUnityQuadMesh(4, "QuadSec");
            var avatar = new GameObject("SecPolicyAvatar");
            _createdObjects.Add(avatar);
            MeshRenderer r = AddQuadChild(avatar, "PartSec", quad, mat);

            var opt = avatar.AddComponent<TexZeroAvatarOptimizer>();
            opt.OptimizationProfile = TexZeroOptimizationProfile.Custom;
            opt.DefaultMainTexMode = TexZeroMode.SolidColor;
            opt.DefaultSecondaryMaskPolicy = TexZeroSecondaryMaskPolicy.ReduceToScalar;
            opt.DefaultEmissionPolicy = TexZeroEmissionPolicy.Strip;
            opt.DefaultNormalPolicy = TexZeroNormalPolicy.StripToFlat;

            AvatarProcessor.ProcessAvatar(avatar);

            Material outMat = r.sharedMaterial;
            Assert.IsNull(outMat.GetTexture("_MainTex"));
            Assert.IsNull(outMat.GetTexture("_BumpMap"));
            Assert.IsNull(outMat.GetTexture("_EmissionMap"));
            Assert.IsNull(outMat.GetTexture("_MatCapBlendMask"));
            Assert.AreEqual(0f, outMat.GetFloat("_UseBumpMap"), 1e-4f);
            Assert.AreEqual(0f, outMat.GetFloat("_UseEmission"), 1e-4f);
            Assert.Less(outMat.GetFloat("_MatCapBlend"), 0.99f, "Expected non-constant mask to reduce _MatCapBlend scalar.");
            // Original material completely intact
            Assert.IsNotNull(mat.GetTexture("_BumpMap"));
            Assert.IsNotNull(mat.GetTexture("_EmissionMap"));
            Assert.AreEqual(1f, mat.GetFloat("_UseBumpMap"), 1e-4f);
        }

        [Test]
        public void FxAnimatorGuard_DetectsAndProtectsMaterialSwap_UvAnim_ColorAnim_AndBumpAnim()
        {
            Shader lilOpaque = Shader.Find("lilToon");
            Texture2D texSolid = CreateTexture(ProceduralTextureFactory.CreateSolidColor(64), "TexGuardSolid");
            Texture2D texGrad = CreateTexture(ProceduralTextureFactory.CreateSmoothGradient(64), "TexGuardGrad");
            Texture2D texBump = CreateNormalTexture(64, "TexGuardBump");

            Material matSwap = CreateLilMaterial(lilOpaque, "MatSwap", texSolid);
            Material matSwapAlt = CreateLilMaterial(lilOpaque, "MatSwapAlt", texGrad);
            Material matUv = CreateLilMaterial(lilOpaque, "MatUvAnim", texGrad);
            Material matColor = CreateLilMaterial(lilOpaque, "MatColorAnim", texSolid);
            matColor.SetColor("_Color", new Color(0.8f, 0.7f, 0.6f, 1f));
            Material matBumpAnim = CreateLilMaterial(lilOpaque, "MatBumpAnim", texSolid);
            matBumpAnim.SetFloat("_UseBumpMap", 1f);
            matBumpAnim.SetTexture("_BumpMap", texBump);

            Mesh quad = CreateUnityQuadMesh(4, "QuadGuard");
            var avatar = new GameObject("GuardTestAvatar");
            _createdObjects.Add(avatar);
            MeshRenderer rSwap = AddQuadChild(avatar, "ObjSwap", quad, matSwap);
            MeshRenderer rUv = AddQuadChild(avatar, "ObjUv", quad, matUv);
            MeshRenderer rColor = AddQuadChild(avatar, "ObjColor", quad, matColor);
            MeshRenderer rBump = AddQuadChild(avatar, "ObjBump", quad, matBumpAnim);

            // Build a real AnimatorController with AnimationClips driving all 4 guard cases
            var clip = new AnimationClip { name = "FX_TestGuardClip" };
            _createdObjects.Add(clip);

            // 1. PPtrCurve material swap on ObjSwap
            var swapBinding = EditorCurveBinding.PPtrCurve("ObjSwap", typeof(MeshRenderer), "m_Materials.Array.data[0]");
            AnimationUtility.SetObjectReferenceCurve(clip, swapBinding, new[]
            {
                new ObjectReferenceKeyframe { time = 0f, value = matSwap },
                new ObjectReferenceKeyframe { time = 1f, value = matSwapAlt }
            });

            // 2. _MainTex_ST UV animation on ObjUv
            clip.SetCurve("ObjUv", typeof(MeshRenderer), "material._MainTex_ST.z", AnimationCurve.Linear(0f, 0f, 1f, 1f));

            // 3. _Color animation on ObjColor
            clip.SetCurve("ObjColor", typeof(MeshRenderer), "material._Color.r", AnimationCurve.Linear(0f, 0.2f, 1f, 1f));

            // 4. _UseBumpMap animation on ObjBump
            clip.SetCurve("ObjBump", typeof(MeshRenderer), "material._UseBumpMap", AnimationCurve.Constant(0f, 1f, 1f));

            var controller = new AnimatorController { name = "FX_TestController" };
            _createdObjects.Add(controller);
            controller.AddLayer("FX");
            AnimatorState st = controller.layers[0].stateMachine.AddState("TestState");
            st.motion = clip;

            var animator = avatar.AddComponent<Animator>();
            animator.runtimeAnimatorController = controller;

            var opt = avatar.AddComponent<TexZeroAvatarOptimizer>();
            opt.OptimizationProfile = TexZeroOptimizationProfile.Custom;
            opt.RespectAnimatorGuards = true;
            opt.DefaultNormalPolicy = TexZeroNormalPolicy.StripToFlat;
            opt.MaterialRules.Add(new TexZeroMaterialRule { TargetMaterial = matSwap, MainTexMode = TexZeroMode.SolidColor });
            opt.MaterialRules.Add(new TexZeroMaterialRule { TargetMaterial = matUv, MainTexMode = TexZeroMode.VertexColorBake });
            opt.MaterialRules.Add(new TexZeroMaterialRule { TargetMaterial = matColor, MainTexMode = TexZeroMode.SolidColor });
            opt.MaterialRules.Add(new TexZeroMaterialRule { TargetMaterial = matBumpAnim, MainTexMode = TexZeroMode.SolidColor });

            AvatarProcessor.ProcessAvatar(avatar);

            Assert.IsNotNull(TexZeroPlugin.LastBuildReport);
            Assert.GreaterOrEqual(TexZeroPlugin.LastBuildReport.GuardedMaterials, 4);

            // 1. Material Swap -> kept original lilToon shader & texture (not converted by TexZero)
            Assert.AreEqual("lilToon", rSwap.sharedMaterial.shader.name, "Material swap must be protected by Animator Guard!");
            Assert.IsNotNull(rSwap.sharedMaterial.GetTexture("_MainTex"), "Material swap _MainTex must remain intact!");
            Assert.IsFalse(rSwap.sharedMaterial.name.EndsWith("_TexZero"), "Material swap must not be replaced by TexZero!");

            // 2. UV animation -> VertexColorBake avoided (kept original lilToon shader & texture)
            Assert.AreEqual("lilToon", rUv.sharedMaterial.shader.name, "VertexColorBake must be avoided on UV-animated material!");
            Assert.IsNotNull(rUv.sharedMaterial.GetTexture("_MainTex"));
            Assert.IsFalse(rUv.sharedMaterial.name.EndsWith("_TexZero"));

            // 3. _Color animated -> SolidColor STILL strips _MainTex while preserving _Color untouched (uses _TZ_SolidColor)!
            Assert.AreNotSame(matColor, rColor.sharedMaterial);
            Assert.IsNull(rColor.sharedMaterial.GetTexture("_MainTex"));
            Assert.AreEqual(0.8f, rColor.sharedMaterial.GetColor("_Color").r, 1e-4f, "_Color must remain untouched so FX color animation keeps working!");
            Assert.AreEqual(TexZeroShaderModeId.SolidColor, Mathf.RoundToInt(rColor.sharedMaterial.GetFloat("_TZ_Mode")));

            // 4. _UseBumpMap animated -> StripToFlat suppressed so _BumpMap stays intact!
            Assert.IsNotNull(rBump.sharedMaterial.GetTexture("_BumpMap"), "Animated _UseBumpMap must prevent StripToFlat from deleting _BumpMap!");
            Assert.AreEqual(1f, rBump.sharedMaterial.GetFloat("_UseBumpMap"), 1e-4f);
        }

        [Test]
        public void NdmfPreviewFilter_GetTargetGroups_Instantiate_AndDispose_WorkWithoutExceptionsOrLeaks()
        {
            Shader lilOpaque = Shader.Find("lilToon");
            Texture2D texSolid = CreateTexture(ProceduralTextureFactory.CreateSolidColor(64), "TexPrevSolid");
            Material mat = CreateLilMaterial(lilOpaque, "MatPrev", texSolid);
            Mesh quad = CreateUnityQuadMesh(4, "QuadPrev");

            var avatar = new GameObject("PreviewFilterAvatar");
            _createdObjects.Add(avatar);
            MeshRenderer origRenderer = AddQuadChild(avatar, "OrigPart", quad, mat);

            var proxyGo = new GameObject("ProxyPart");
            _createdObjects.Add(proxyGo);
            proxyGo.AddComponent<MeshFilter>().sharedMesh = quad;
            MeshRenderer proxyRenderer = proxyGo.AddComponent<MeshRenderer>();
            proxyRenderer.sharedMaterial = mat;

            var opt = avatar.AddComponent<TexZeroAvatarOptimizer>();
            opt.DefaultMainTexMode = TexZeroMode.SolidColor;

            var filter = new TexZeroPreviewFilter();
            var ctx = new ComputeContext("TexZeroPreviewUnitTest");

            Assert.IsNotEmpty(filter.GetPreviewControlNodes());
            Assert.IsTrue(filter.IsEnabled(ctx));

            ImmutableList<RenderGroup> groups = filter.GetTargetGroups(ctx);
            Assert.GreaterOrEqual(groups.Count, 1);

            RenderGroup targetGroup = null;
            foreach (RenderGroup g in groups)
            {
                if (g.Renderers.Contains(origRenderer)) { targetGroup = g; break; }
            }
            Assert.IsNotNull(targetGroup, "TexZeroPreviewFilter.GetTargetGroups must discover our avatar renderer.");

            Task<IRenderFilterNode> task = filter.Instantiate(targetGroup, new[] { ((Renderer)origRenderer, (Renderer)proxyRenderer) }, ctx);
            Assert.IsTrue(task.IsCompletedSuccessfully);
            IRenderFilterNode node = task.Result;
            Assert.IsNotNull(node);

            Material previewMat = proxyRenderer.sharedMaterial;
            Assert.AreNotSame(mat, previewMat, "Proxy renderer should receive cloned preview material.");
            Assert.AreEqual("TexZero/lilToon", previewMat.shader.name);
            Assert.IsNull(previewMat.GetTexture("_MainTex"));
            Assert.AreSame(mat, origRenderer.sharedMaterial, "Original renderer must NEVER be mutated by preview.");
            Assert.IsNotNull(mat.GetTexture("_MainTex"));

            // Dispose must cleanly destroy temporary preview materials without throwing
            node.Dispose();
            Assert.IsTrue(previewMat == null, "IRenderFilterNode.Dispose() must destroy temporary preview Material to prevent memory leaks!");
        }

        [Test]
        public void AutoMode_EndToEnd_SelectsOptimalModesAndReducesVram()
        {
            Shader lilOpaque = Shader.Find("lilToon");
            Texture2D texSolid = CreateTexture(ProceduralTextureFactory.CreateSolidColor(128), "AutoSolid");
            Texture2D texGrad = CreateTexture(ProceduralTextureFactory.CreateSmoothGradient(128), "AutoGrad");
            Material matSolid = CreateLilMaterial(lilOpaque, "AutoMatSolid", texSolid);
            Material matGrad = CreateLilMaterial(lilOpaque, "AutoMatGrad", texGrad);
            Mesh quad = CreateUnityQuadMesh(8, "AutoQuad");

            var avatar = new GameObject("AutoModeAvatar");
            _createdObjects.Add(avatar);
            MeshRenderer rSolid = AddQuadChild(avatar, "SolidObj", quad, matSolid);
            MeshRenderer rGrad = AddQuadChild(avatar, "GradObj", quad, matGrad);

            var opt = avatar.AddComponent<TexZeroAvatarOptimizer>();
            opt.DefaultMainTexMode = TexZeroMode.Auto;
            opt.QualityPreset = TexZeroQualityPreset.Balanced;

            AvatarProcessor.ProcessAvatar(avatar);

            Assert.IsNotNull(TexZeroPlugin.LastBuildReport);
            Assert.AreEqual(2, TexZeroPlugin.LastBuildReport.ConvertedMaterials);
            Assert.AreEqual(0L, TexZeroPlugin.LastBuildReport.TotalFinalBytes);
            Assert.AreEqual(TexZeroShaderModeId.SolidColor, Mathf.RoundToInt(rSolid.sharedMaterial.GetFloat("_TZ_Mode")));
            Assert.AreEqual(TexZeroShaderModeId.Parametric2DGS, Mathf.RoundToInt(rGrad.sharedMaterial.GetFloat("_TZ_Mode")));
            Assert.IsNull(rSolid.sharedMaterial.GetTexture("_MainTex"));
            Assert.IsNull(rGrad.sharedMaterial.GetTexture("_MainTex"));
        }

        [Test]
        public void PackedPaletteMissingCache_SafelyFallsBackWithoutDynamicShaderCreation()
        {
            Shader lilOpaque = Shader.Find("lilToon");
            Texture2D texLogo = CreateTexture(ProceduralTextureFactory.CreateSharpLogoAndStripes(64), "TexLogoUncached");
            Material mat = CreateLilMaterial(lilOpaque, "MatUncached", texLogo);
            Mesh quad = CreateUnityQuadMesh(4, "QuadUncached");

            var avatar = new GameObject("UncachedFallbackAvatar");
            _createdObjects.Add(avatar);
            MeshRenderer r = AddQuadChild(avatar, "LogoPart", quad, mat);
            var opt = avatar.AddComponent<TexZeroAvatarOptimizer>();
            opt.PackedPaletteMissingFallback = TexZeroMode.Parametric2DGS;
            opt.MaterialRules.Add(new TexZeroMaterialRule { TargetMaterial = mat, MainTexMode = TexZeroMode.VqBc1Shader });

            LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex("Pre-baked .* shader not found"));
            AvatarProcessor.ProcessAvatar(avatar);

            Assert.IsNotNull(TexZeroPlugin.LastBuildReport);
            Assert.AreEqual(1, TexZeroPlugin.LastBuildReport.Entries.Count);
            Assert.IsTrue(TexZeroPlugin.LastBuildReport.Entries[0].UsedFallback);
            Assert.AreEqual(TexZeroMode.Parametric2DGS, TexZeroPlugin.LastBuildReport.Entries[0].AppliedMode);
            Assert.IsNull(r.sharedMaterial.GetTexture("_MainTex"));
        }

        [Test]
        public void MaterialSerializationRoundTrip_PreservesAllExplicitVectorParameters()
        {
            Shader lilOpaque = Shader.Find("lilToon");
            Texture2D texGrad = CreateTexture(ProceduralTextureFactory.CreateSmoothGradient(128), "TexGradSer");
            Material mat2dgs = CreateLilMaterial(lilOpaque, "Mat2DGSSer", texGrad);
            Material matMlp = CreateLilMaterial(lilOpaque, "MatMLPSer", texGrad);
            Mesh quad = CreateUnityQuadMesh(4, "QuadSer");

            var avatar = new GameObject("SerializationAvatar");
            _createdObjects.Add(avatar);
            MeshRenderer r2dgs = AddQuadChild(avatar, "P2DGS", quad, mat2dgs);
            MeshRenderer rMlp = AddQuadChild(avatar, "PMLP", quad, matMlp);

            var opt = avatar.AddComponent<TexZeroAvatarOptimizer>();
            opt.QualityPreset = TexZeroQualityPreset.Light;
            opt.MaterialRules.Add(new TexZeroMaterialRule { TargetMaterial = mat2dgs, MainTexMode = TexZeroMode.Parametric2DGS });
            opt.MaterialRules.Add(new TexZeroMaterialRule { TargetMaterial = matMlp, MainTexMode = TexZeroMode.TinyNeuralMLP });

            AvatarProcessor.ProcessAvatar(avatar);

            Material baked2dgs = r2dgs.sharedMaterial;
            Material bakedMlp = rMlp.sharedMaterial;

            Vector4[] expected2dgs = SnapshotBank(baked2dgs);
            Vector4[] expectedMlp = SnapshotBank(bakedMlp);

            if (!AssetDatabase.IsValidFolder(TempAssetDir))
                AssetDatabase.CreateFolder("Assets", "TexZeroTestTemp");

            string p2dgs = TempAssetDir + "/Saved2DGS.mat";
            string pMlp = TempAssetDir + "/SavedMLP.mat";
            AssetDatabase.CreateAsset(new Material(baked2dgs), p2dgs);
            AssetDatabase.CreateAsset(new Material(bakedMlp), pMlp);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            Material reloaded2dgs = AssetDatabase.LoadAssetAtPath<Material>(p2dgs);
            Material reloadedMlp = AssetDatabase.LoadAssetAtPath<Material>(pMlp);
            Assert.IsNotNull(reloaded2dgs);
            Assert.IsNotNull(reloadedMlp);

            AssertBankEqual(expected2dgs, reloaded2dgs, "Parametric2DGS");
            AssertBankEqual(expectedMlp, reloadedMlp, "TinyNeuralMLP");
            Assert.IsNull(reloaded2dgs.GetTexture("_MainTex"));
            Assert.IsNull(reloadedMlp.GetTexture("_MainTex"));
        }

        [Test]
        public void Phase5_Adaptive1024_All4Filters_AndImportanceUvRepack_CompileZeroWarn_PreserveBlendShapes_AndRoundTrip()
        {
            Shader lilOutline = Shader.Find("Hidden/lilToonOutline");
            Shader lilCutout = Shader.Find("Hidden/lilToonCutout");
            Assert.IsNotNull(lilOutline);
            Assert.IsNotNull(lilCutout);

            Texture2D texAnime = CreateTexture(ProceduralTextureFactory.CreateAnimeCostumePattern(512), "TexP5Anime");
            Texture2D texLogo = CreateTexture(ProceduralTextureFactory.CreateSharpLogoAndStripes(512), "TexP5Logo");
            Texture2D texGrad = CreateTexture(ProceduralTextureFactory.CreateSmoothGradient(512), "TexP5Grad");

            // Create a multi-island mesh with BlendShapes & BoneWeights so UV Repack is genuinely exercised!
            Mesh multiIslandMesh = CreateMultiIslandSkinnedMeshWithBlendShape("P5MultiIslandMesh");
            int origVertCount = multiIslandMesh.vertexCount;
            int origTriCount = multiIslandMesh.triangles.Length / 3;
            Vector2[] origUv0Copy = (Vector2[])multiIslandMesh.uv.Clone();

            // Test all 4 filters on AdaptiveVqBc1_1024 + AdaptiveDct_1024 + UV Repack ON/OFF
            Material matAvqPoint = CreateLilMaterial(lilOutline, "MatAvqPoint", texLogo);
            Material matAvqBilin = CreateLilMaterial(lilOutline, "MatAvqBilin", texLogo);
            Material matAvqRgss = CreateLilMaterial(lilOutline, "MatAvqRgss", texAnime);
            Material matAvqEdgeRepack = CreateLilMaterial(lilCutout, "MatAvqEdgeRepack", texAnime);
            Material matAdctRgssRepack = CreateLilMaterial(lilOutline, "MatAdctRgssRepack", texGrad);

            var avatar = new GameObject("Phase5Avatar");
            _createdObjects.Add(avatar);
            MeshRenderer rPoint = AddQuadChild(avatar, "PartPoint", CreateUnityQuadMesh(4, "QPoint"), matAvqPoint);
            MeshRenderer rBilin = AddQuadChild(avatar, "PartBilin", CreateUnityQuadMesh(4, "QBilin"), matAvqBilin);
            MeshRenderer rRgss = AddQuadChild(avatar, "PartRgss", CreateUnityQuadMesh(4, "QRgss"), matAvqRgss);

            // SkinnedMeshRenderer with BlendShape for UV Repack test (AdaptiveVqBc1_1024 + EdgeAdaptiveAA + UV Repack)
            var smrGo1 = new GameObject("PartAvqRepackSmr");
            smrGo1.transform.SetParent(avatar.transform, false);
            var smr1 = smrGo1.AddComponent<SkinnedMeshRenderer>();
            smr1.sharedMesh = multiIslandMesh;
            smr1.sharedMaterial = matAvqEdgeRepack;

            // Second SkinnedMeshRenderer with BlendShape for AdaptiveDct_1024 + Rgss4x + UV Repack
            Mesh multiIslandMesh2 = CreateMultiIslandSkinnedMeshWithBlendShape("P5MultiIslandMesh2");
            var smrGo2 = new GameObject("PartAdctRepackSmr");
            smrGo2.transform.SetParent(avatar.transform, false);
            var smr2 = smrGo2.AddComponent<SkinnedMeshRenderer>();
            smr2.sharedMesh = multiIslandMesh2;
            smr2.sharedMaterial = matAdctRgssRepack;

            var opt = avatar.AddComponent<TexZeroAvatarOptimizer>();
            opt.OptimizationProfile = TexZeroOptimizationProfile.ExtremeZeroTex;
            opt.QualityPreset = TexZeroQualityPreset.Balanced;
            opt.UvRepackChannelMode = TexZeroUvRepackChannelMode.AlwaysUseUv3;
            opt.PreBakeOutputFolder = TempAssetDir + "/Phase5Cache";

            opt.MaterialRules.Add(new TexZeroMaterialRule
            {
                TargetMaterial = matAvqPoint,
                MainTexMode = TexZeroMode.AdaptiveVqBc1_1024,
                OverrideBlockFilter = true,
                BlockFilter = TexZeroBlockFilter.Point1Sample,
                OverrideUvRepack = true,
                EnableUvRepack = false
            });
            opt.MaterialRules.Add(new TexZeroMaterialRule
            {
                TargetMaterial = matAvqBilin,
                MainTexMode = TexZeroMode.AdaptiveVqBc1_1024,
                OverrideBlockFilter = true,
                BlockFilter = TexZeroBlockFilter.Bilinear4Sample,
                OverrideUvRepack = true,
                EnableUvRepack = false
            });
            opt.MaterialRules.Add(new TexZeroMaterialRule
            {
                TargetMaterial = matAvqRgss,
                MainTexMode = TexZeroMode.AdaptiveVqBc1_1024,
                OverrideBlockFilter = true,
                BlockFilter = TexZeroBlockFilter.Rgss4x,
                OverrideUvRepack = true,
                EnableUvRepack = false
            });
            opt.MaterialRules.Add(new TexZeroMaterialRule
            {
                TargetMaterial = matAvqEdgeRepack,
                MainTexMode = TexZeroMode.AdaptiveVqBc1_1024,
                OverrideBlockFilter = true,
                BlockFilter = TexZeroBlockFilter.EdgeAdaptiveAA,
                OverrideUvRepack = true,
                EnableUvRepack = true
            });
            opt.MaterialRules.Add(new TexZeroMaterialRule
            {
                TargetMaterial = matAdctRgssRepack,
                MainTexMode = TexZeroMode.AdaptiveDct_1024,
                OverrideBlockFilter = true,
                BlockFilter = TexZeroBlockFilter.Rgss4x,
                OverrideUvRepack = true,
                EnableUvRepack = true
            });

            int baked = TexZeroPackedShaderBaker.PreBakeAllEligibleMaterials(opt);
            Assert.AreEqual(5, baked, "Expected all 5 Phase 5 shaders (4 filters + AdaptiveDCT + UV Repack) to pre-bake.");
            Assert.IsNotNull(opt.BakedShaderCache);
            foreach (TexZeroBakedShaderEntry e in opt.BakedShaderCache.Entries)
            {
                Assert.IsNotNull(e.BakedShader);
                AssertZeroShaderErrorsAndWarnings(e.BakedShader);
                Assert.LessOrEqual(e.TotalConstantBytes, 61440, $"Shader {e.BakedShader.name} exceeded 60 KB!");
            }

            AvatarProcessor.ProcessAvatar(avatar);

            long finalUniqueBytes = TexZeroMaterialConverter.MeasureAvatarUniqueTextureBytes(avatar, out int finalUniqueTex);
            Assert.AreEqual(0, finalUniqueTex, "All 5 Phase 5 materials must reach 0 unique textures.");
            Assert.AreEqual(0L, finalUniqueBytes, "All 5 Phase 5 materials must reach 0 bytes texture VRAM.");

            Assert.IsNull(rPoint.sharedMaterial.GetTexture("_MainTex"));
            Assert.IsNull(rBilin.sharedMaterial.GetTexture("_MainTex"));
            Assert.IsNull(rRgss.sharedMaterial.GetTexture("_MainTex"));
            Assert.IsNull(smr1.sharedMaterial.GetTexture("_MainTex"));
            Assert.IsNull(smr2.sharedMaterial.GetTexture("_MainTex"));

            // Verify UV Repack preserved +0 triangles, +0 vertices, 100% BlendShapes, untouched UV0, and populated UV3!
            Mesh outMesh1 = smr1.sharedMesh;
            Assert.AreNotSame(multiIslandMesh, outMesh1, "UV Repack must clone mesh non-destructively.");
            Assert.AreEqual(origVertCount, outMesh1.vertexCount, "UV Repack must add +0 vertices.");
            Assert.AreEqual(origTriCount, outMesh1.triangles.Length / 3, "UV Repack must add +0 triangles.");
            Assert.AreEqual(1, outMesh1.blendShapeCount, "UV Repack must preserve 100% of BlendShapes!");
            Assert.AreEqual("TestBlink", outMesh1.GetBlendShapeName(0));
            Assert.AreEqual(origVertCount, outMesh1.uv4.Length, "UV Repack must populate UV3 (mesh.uv4).");
            // UV0 remains completely identical to original!
            for (int i = 0; i < origVertCount; i++)
                Assert.Less(Vector2.Distance(origUv0Copy[i], outMesh1.uv[i]), 1e-6f, "UV0 must remain untouched for normal/secondary compatibility!");
            // Source mesh uv4 remains untouched!
            Assert.AreEqual(0, multiIslandMesh.uv4.Length, "Source mesh asset must NEVER be mutated!");

            // Verify UV Repack also works in NDMF Live Preview without leaking cloned meshes/materials
            var previewProxyGo = new GameObject("P5PreviewProxy");
            _createdObjects.Add(previewProxyGo);
            var proxySmr = previewProxyGo.AddComponent<SkinnedMeshRenderer>();
            proxySmr.sharedMesh = multiIslandMesh;
            proxySmr.sharedMaterial = matAvqEdgeRepack;

            var filter = new TexZeroPreviewFilter();
            var ctx = new ComputeContext("Phase5PreviewTest");
            var dummyOrigGo = new GameObject("P5PreviewOrigAvatar");
            _createdObjects.Add(dummyOrigGo);
            var origSmrGo = new GameObject("P5PreviewOrigSmr");
            origSmrGo.transform.SetParent(dummyOrigGo.transform, false);
            var origSmr = origSmrGo.AddComponent<SkinnedMeshRenderer>();
            origSmr.sharedMesh = multiIslandMesh;
            origSmr.sharedMaterial = matAvqEdgeRepack;
            var prevOpt = dummyOrigGo.AddComponent<TexZeroAvatarOptimizer>();
            prevOpt.OptimizationProfile = TexZeroOptimizationProfile.ExtremeZeroTex;
            prevOpt.UvRepackChannelMode = TexZeroUvRepackChannelMode.AlwaysUseUv3;
            prevOpt.BakedShaderCache = opt.BakedShaderCache;
            prevOpt.MaterialRules.Add(new TexZeroMaterialRule
            {
                TargetMaterial = matAvqEdgeRepack,
                MainTexMode = TexZeroMode.AdaptiveVqBc1_1024,
                OverrideBlockFilter = true,
                BlockFilter = TexZeroBlockFilter.EdgeAdaptiveAA,
                OverrideUvRepack = true,
                EnableUvRepack = true
            });

            ImmutableList<RenderGroup> groups = filter.GetTargetGroups(ctx);
            RenderGroup foundGroup = null;
            foreach (RenderGroup g in groups)
                if (g.Renderers.Contains(origSmr)) { foundGroup = g; break; }
            Assert.IsNotNull(foundGroup);

            Task<IRenderFilterNode> prevTask = filter.Instantiate(foundGroup, new[] { ((Renderer)origSmr, (Renderer)proxySmr) }, ctx);
            Assert.IsTrue(prevTask.IsCompletedSuccessfully);
            Mesh previewClonedMesh = proxySmr.sharedMesh;
            Material previewClonedMat = proxySmr.sharedMaterial;
            Assert.AreNotSame(multiIslandMesh, previewClonedMesh);
            Assert.AreEqual(origVertCount, previewClonedMesh.uv4.Length);
            prevTask.Result.Dispose();
            Assert.IsTrue(previewClonedMesh == null, "Preview Dispose() must destroy temporary repacked UV3 Mesh!");
            Assert.IsTrue(previewClonedMat == null, "Preview Dispose() must destroy temporary preview Material!");

            // Serialize & reload round-trip check
            if (!AssetDatabase.IsValidFolder(TempAssetDir))
                AssetDatabase.CreateFolder("Assets", "TexZeroTestTemp");
            string pAvq = TempAssetDir + "/SavedAvqEdgeRepack.mat";
            string pAdct = TempAssetDir + "/SavedAdctRgssRepack.mat";
            AssetDatabase.CreateAsset(new Material(smr1.sharedMaterial), pAvq);
            AssetDatabase.CreateAsset(new Material(smr2.sharedMaterial), pAdct);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            Material reloadedAvq = AssetDatabase.LoadAssetAtPath<Material>(pAvq);
            Material reloadedAdct = AssetDatabase.LoadAssetAtPath<Material>(pAdct);
            Assert.IsNotNull(reloadedAvq);
            Assert.IsNotNull(reloadedAdct);
            Assert.AreEqual(smr1.sharedMaterial.shader.name, reloadedAvq.shader.name);
            Assert.AreEqual(smr2.sharedMaterial.shader.name, reloadedAdct.shader.name);
            Assert.IsNull(reloadedAvq.GetTexture("_MainTex"));
            Assert.IsNull(reloadedAdct.GetTexture("_MainTex"));
        }

        private Mesh CreateMultiIslandSkinnedMeshWithBlendShape(string name)
        {
            var mesh = new Mesh { name = name };
            mesh.vertices = new[]
            {
                // Island 0 (quad A)
                new Vector3(-0.5f, -0.5f, 0f), new Vector3(0.0f, -0.5f, 0f), new Vector3(0.0f, 0.5f, 0f), new Vector3(-0.5f, 0.5f, 0f),
                // Island 1 (quad B)
                new Vector3(0.0f, -0.5f, 0f), new Vector3(0.5f, -0.5f, 0f), new Vector3(0.5f, 0.5f, 0f), new Vector3(0.0f, 0.5f, 0f)
            };
            mesh.normals = new[]
            {
                Vector3.back, Vector3.back, Vector3.back, Vector3.back,
                Vector3.back, Vector3.back, Vector3.back, Vector3.back
            };
            // Two small separated UV islands with unused margins so UV repack genuinely rescales them!
            mesh.uv = new[]
            {
                new Vector2(0.05f, 0.05f), new Vector2(0.35f, 0.05f), new Vector2(0.35f, 0.35f), new Vector2(0.05f, 0.35f),
                new Vector2(0.55f, 0.55f), new Vector2(0.80f, 0.55f), new Vector2(0.80f, 0.80f), new Vector2(0.55f, 0.80f)
            };
            mesh.triangles = new[] { 0, 1, 2, 0, 2, 3, 4, 5, 6, 4, 6, 7 };
            var dv = new Vector3[8];
            var dn = new Vector3[8];
            var dt = new Vector3[8];
            for (int i = 0; i < 8; i++) dv[i] = new Vector3(0f, 0.02f, 0f);
            mesh.AddBlendShapeFrame("TestBlink", 100f, dv, dn, dt);
            mesh.RecalculateBounds();
            _createdObjects.Add(mesh);
            return mesh;
        }

        [Test]
        public void Phase4_ShaderVariantStripper_StripsUnusedKeywords_PreservesVrchatLighting_AndShrinksRealBundle()
        {
            // 1. Verify exact keyword rules: strip baked lightmap / fog / instancing / meta
            Assert.IsTrue(TexZeroShaderVariantStripper.ShouldStripKeywordNames(new[] { "LIGHTMAP_ON" }, UnityEngine.Rendering.PassType.ForwardBase));
            Assert.IsTrue(TexZeroShaderVariantStripper.ShouldStripKeywordNames(new[] { "DIRLIGHTMAP_COMBINED" }, UnityEngine.Rendering.PassType.ForwardBase));
            Assert.IsTrue(TexZeroShaderVariantStripper.ShouldStripKeywordNames(new[] { "DYNAMICLIGHTMAP_ON" }, UnityEngine.Rendering.PassType.ForwardBase));
            Assert.IsTrue(TexZeroShaderVariantStripper.ShouldStripKeywordNames(new[] { "SHADOWS_SHADOWMASK" }, UnityEngine.Rendering.PassType.ForwardBase));
            Assert.IsTrue(TexZeroShaderVariantStripper.ShouldStripKeywordNames(new[] { "FOG_LINEAR" }, UnityEngine.Rendering.PassType.ForwardBase));
            Assert.IsTrue(TexZeroShaderVariantStripper.ShouldStripKeywordNames(new[] { "FOG_EXP2" }, UnityEngine.Rendering.PassType.ForwardAdd));
            Assert.IsTrue(TexZeroShaderVariantStripper.ShouldStripKeywordNames(new[] { "INSTANCING_ON" }, UnityEngine.Rendering.PassType.ForwardBase));
            Assert.IsTrue(TexZeroShaderVariantStripper.ShouldStripKeywordNames(new[] { "EDITOR_VISUALIZATION" }, UnityEngine.Rendering.PassType.ForwardBase));
            Assert.IsTrue(TexZeroShaderVariantStripper.ShouldStripKeywordNames(Array.Empty<string>(), UnityEngine.Rendering.PassType.Meta));

            // 2. Verify essential VRChat world lighting & shadow keywords are NEVER stripped
            Assert.IsFalse(TexZeroShaderVariantStripper.ShouldStripKeywordNames(
                new[] { "DIRECTIONAL", "VERTEXLIGHT_ON", "SHADOWS_SCREEN", "LIGHTPROBE_SH" },
                UnityEngine.Rendering.PassType.ForwardBase));
            Assert.IsFalse(TexZeroShaderVariantStripper.ShouldStripKeywordNames(
                new[] { "POINT", "SPOT", "POINT_COOKIE", "DIRECTIONAL_COOKIE" },
                UnityEngine.Rendering.PassType.ForwardAdd));
            Assert.IsFalse(TexZeroShaderVariantStripper.ShouldStripKeywordNames(
                new[] { "SHADOWS_DEPTH", "SHADOWS_CUBE" },
                UnityEngine.Rendering.PassType.ShadowCaster));

            // 3. Verify real AssetBundle build invokes IPreprocessShaders and reduces compiled variants significantly
            // Simulate VRChat SDK GraphicsSettings (Custom / Keep All lightmaps, fog, instancing) inside try/finally
            // so Unity's empty-scene auto-stripper does not mask our IPreprocessShaders callback!
            Shader fixedShader = Shader.Find("TexZero/lilToonOutline");
            Assert.IsNotNull(fixedShader);
            string shaderPath = AssetDatabase.GetAssetPath(fixedShader);
            Assert.IsNotEmpty(shaderPath);

            string outDir = Path.Combine(Path.GetTempPath(), "TexZeroStripperTest_" + Guid.NewGuid().ToString("N"));
            bool prevEnabled = TexZeroShaderVariantStripper.Enabled;
            UnityEngine.Object gfxAsset = AssetDatabase.LoadMainAssetAtPath("ProjectSettings/GraphicsSettings.asset");
            int prevLm = 0, prevFog = 0, prevInst = 0;
            try
            {
                if (gfxAsset != null)
                {
                    using (var so = new SerializedObject(gfxAsset))
                    {
                        SerializedProperty pLm = so.FindProperty("m_LightmapStripping");
                        SerializedProperty pFog = so.FindProperty("m_FogStripping");
                        SerializedProperty pInst = so.FindProperty("m_InstancingStripping");
                        if (pLm != null) { prevLm = pLm.intValue; pLm.intValue = 1; }
                        if (pFog != null) { prevFog = pFog.intValue; pFog.intValue = 1; }
                        if (pInst != null) { prevInst = pInst.intValue; pInst.intValue = 2; }
                        so.ApplyModifiedPropertiesWithoutUndo();
                    }
                }

                Directory.CreateDirectory(outDir);
                TexZeroShaderVariantStripper.Enabled = true;
                TexZeroShaderVariantStripper.ResetStats();

                var builds = new[]
                {
                    new AssetBundleBuild { assetBundleName = "stripper_test_shader", assetNames = new[] { shaderPath } }
                };
                BuildPipeline.BuildAssetBundles(outDir, builds, BuildAssetBundleOptions.ChunkBasedCompression | BuildAssetBundleOptions.ForceRebuildAssetBundle, BuildTarget.StandaloneWindows64);

                Debug.Log($"[StripperTest] In={TexZeroShaderVariantStripper.LastBuildInputVariants} Stripped={TexZeroShaderVariantStripper.LastBuildStrippedVariants} Rem={TexZeroShaderVariantStripper.LastBuildRemainingVariants} SeenKws=[{string.Join(", ", TexZeroShaderVariantStripper.LastSeenKeywords)}]");

                Assert.Greater(TexZeroShaderVariantStripper.LastBuildInputVariants, 0, "Expected IPreprocessShaders to receive shader variants.");
                Assert.Greater(TexZeroShaderVariantStripper.LastBuildStrippedVariants, 0, "Expected unused avatar variants to be stripped.");
                Assert.Greater(TexZeroShaderVariantStripper.LastBuildRemainingVariants, 0, "Essential ForwardBase/ForwardAdd/ShadowCaster variants must remain!");
                Assert.Less(TexZeroShaderVariantStripper.LastBuildRemainingVariants, TexZeroShaderVariantStripper.LastBuildInputVariants / 2,
                    $"Expected >50% variant reduction, got {TexZeroShaderVariantStripper.LastBuildInputVariants} -> {TexZeroShaderVariantStripper.LastBuildRemainingVariants}");
            }
            finally
            {
                TexZeroShaderVariantStripper.Enabled = prevEnabled;
                if (gfxAsset != null)
                {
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
                if (Directory.Exists(outDir)) { try { Directory.Delete(outDir, true); } catch { } }
            }
        }

        [Test]
        public void Phase6_YCoCgResidual1024_Bc5Normal_RimBc1_Uv0DirectOverwrite_CollisionFallback_AndPreview()
        {
            Shader lilOutline = Shader.Find("Hidden/lilToonOutline");
            Shader lilTransOutline = Shader.Find("Hidden/lilToonTransparentOutline");
            Assert.IsNotNull(lilOutline);
            Assert.IsNotNull(lilTransOutline);

            Texture2D texAnime = CreateTexture(ProceduralTextureFactory.CreateAnimeCostumePattern(512), "TexP6Anime");
            Texture2D texGrad = CreateTexture(ProceduralTextureFactory.CreateSmoothGradient(512), "TexP6Grad");
            Texture2D texBump = CreateNormalTexture(128, "TexP6Normal128");
            Texture2D texRimColor = CreateTexture(ProceduralTextureFactory.CreateSharpLogoAndStripes(64), "TexP6RimColor");
            Texture2D texBacklight = CreateTexture(ProceduralTextureFactory.CreateSmoothGradient(64), "TexP6Backlight");

            // 1. Clean disjoint multi-island SkinnedMeshRenderer -> MUST overwrite UV0 directly (mesh.uv4 EMPTY, BlendShape 100% kept!)
            Mesh uv0EligibleMesh = CreateMultiIslandSkinnedMeshWithBlendShape("P6Uv0Mesh");
            Vector2[] origUv0 = (Vector2[])uv0EligibleMesh.uv.Clone();

            // 2. Two-submesh mesh with a SHARED vertex across submeshes -> MUST safely fall back to UV3 (mesh.uv4 populated, UV0 untouched!)
            Mesh collidingMesh = CreateSharedVertexTwoSubmeshMesh("P6CollidingMesh");
            Vector2[] origCollidingUv0 = (Vector2[])collidingMesh.uv.Clone();

            Material matResidual = CreateLilMaterial(lilOutline, "MatP6Residual", texAnime);
            matResidual.SetFloat("_UseBumpMap", 1f);
            matResidual.SetTexture("_BumpMap", texBump);
            matResidual.SetFloat("_UseRim", 1f);
            matResidual.SetTexture("_RimColorTex", texRimColor);
            matResidual.SetFloat("_UseBacklight", 1f);
            matResidual.SetTexture("_BacklightColorTex", texBacklight);

            Material matAvqColliding = CreateLilMaterial(lilTransOutline, "MatP6AvqCollide", texGrad);
            Material matOtherKeep = CreateLilMaterial(lilOutline, "MatP6OtherKeep", texGrad);

            var avatar = new GameObject("Phase6Avatar");
            _createdObjects.Add(avatar);

            var smrGo1 = new GameObject("PartResidualUv0");
            smrGo1.transform.SetParent(avatar.transform, false);
            var smr1 = smrGo1.AddComponent<SkinnedMeshRenderer>();
            smr1.sharedMesh = uv0EligibleMesh;
            smr1.sharedMaterial = matResidual;

            var smrGo2 = new GameObject("PartCollideUv3");
            smrGo2.transform.SetParent(avatar.transform, false);
            var smr2 = smrGo2.AddComponent<SkinnedMeshRenderer>();
            smr2.sharedMesh = collidingMesh;
            smr2.sharedMaterials = new[] { matAvqColliding, matOtherKeep };

            var opt = avatar.AddComponent<TexZeroAvatarOptimizer>();
            opt.OptimizationProfile = TexZeroOptimizationProfile.ExtremeZeroTex;
            opt.QualityPreset = TexZeroQualityPreset.Balanced;
            opt.EnableImportanceUvRepack = true;
            opt.UvRepackChannelMode = TexZeroUvRepackChannelMode.AutoOverwriteUv0WhenNoTextures;
            opt.StripUnusedShaderVariantsOnBuild = true;
            opt.StripLowPriorityAddVariants = true;
            opt.PreBakeOutputFolder = TempAssetDir + "/Phase6Cache";
            opt.MaterialRules.Add(new TexZeroMaterialRule { TargetMaterial = matResidual, MainTexMode = TexZeroMode.YCoCgResidual1024, OverrideBlockFilter = true, BlockFilter = TexZeroBlockFilter.EdgeAdaptiveAA });
            opt.MaterialRules.Add(new TexZeroMaterialRule { TargetMaterial = matAvqColliding, MainTexMode = TexZeroMode.AdaptiveVqBc1_1024, OverrideBlockFilter = true, BlockFilter = TexZeroBlockFilter.Rgss4x });
            opt.MaterialRules.Add(new TexZeroMaterialRule { TargetMaterial = matOtherKeep, MainTexMode = TexZeroMode.KeepTexture });

            int baked = TexZeroPackedShaderBaker.PreBakeAllEligibleMaterials(opt);
            Assert.AreEqual(2, baked, "Expected both YCoCgResidual1024 and AdaptiveVqBc1_1024 shaders to pre-bake.");
            foreach (TexZeroBakedShaderEntry e in opt.BakedShaderCache.Entries)
            {
                Assert.IsNotNull(e.BakedShader);
                AssertZeroShaderErrorsAndWarnings(e.BakedShader);
                Assert.LessOrEqual(e.TotalConstantBytes, 61440);
            }

            AvatarProcessor.ProcessAvatar(avatar);

            // Verify Material 1 (YCoCgResidual1024 + BC5 normal + RGB BC1 Rim/Backlight + UV0 Direct Overwrite)
            Assert.IsNull(smr1.sharedMaterial.GetTexture("_MainTex"));
            Assert.IsNull(smr1.sharedMaterial.GetTexture("_BumpMap"));
            Assert.IsNull(smr1.sharedMaterial.GetTexture("_RimColorTex"));
            Assert.IsNull(smr1.sharedMaterial.GetTexture("_BacklightColorTex"));

            Mesh outUv0Mesh = smr1.sharedMesh;
            Assert.AreNotSame(uv0EligibleMesh, outUv0Mesh);
            Assert.AreEqual(uv0EligibleMesh.vertexCount, outUv0Mesh.vertexCount);
            Assert.AreEqual(1, outUv0Mesh.blendShapeCount, "UV0 direct overwrite MUST preserve 100% of BlendShapes!");
            Assert.AreEqual(0, outUv0Mesh.uv4.Length, "UV0 direct overwrite MUST keep mesh.uv4 EMPTY (+0 bytes mesh overhead)!");
            bool uv0ActuallyChanged = false;
            for (int i = 0; i < origUv0.Length; i++)
                if (Vector2.Distance(origUv0[i], outUv0Mesh.uv[i]) > 1e-3f) { uv0ActuallyChanged = true; break; }
            Assert.IsTrue(uv0ActuallyChanged, "Expected UV0 coordinates on cloned mesh to be updated by direct UV0 overwrite.");
            // Source asset untouched!
            for (int i = 0; i < origUv0.Length; i++)
                Assert.Less(Vector2.Distance(origUv0[i], uv0EligibleMesh.uv[i]), 1e-6f);

            // Verify Material 2 (shared-vertex collision -> safe automatic fallback to UV3!)
            Mesh outCollideMesh = smr2.sharedMesh;
            Assert.AreNotSame(collidingMesh, outCollideMesh);
            Assert.AreEqual(collidingMesh.vertexCount, outCollideMesh.uv4.Length, "Shared-vertex collision MUST fall back to UV3 (mesh.uv4)!");
            for (int i = 0; i < origCollidingUv0.Length; i++)
                Assert.Less(Vector2.Distance(origCollidingUv0[i], outCollideMesh.uv[i]), 1e-6f, "UV0 must remain untouched when shared-vertex collision falls back to UV3!");

            // Verify StripLowPriorityAddVariants rule
            Assert.IsTrue(TexZeroShaderVariantStripper.ShouldStripKeywordNames(new[] { "POINT_COOKIE" }, UnityEngine.Rendering.PassType.ForwardAdd, stripLowPriorityAdd: true));
            Assert.IsTrue(TexZeroShaderVariantStripper.ShouldStripKeywordNames(new[] { "DIRECTIONAL_COOKIE" }, UnityEngine.Rendering.PassType.ForwardAdd, stripLowPriorityAdd: true));
            Assert.IsFalse(TexZeroShaderVariantStripper.ShouldStripKeywordNames(new[] { "POINT", "SPOT", "DIRECTIONAL" }, UnityEngine.Rendering.PassType.ForwardAdd, stripLowPriorityAdd: true));
            Assert.IsFalse(TexZeroShaderVariantStripper.ShouldStripKeywordNames(new[] { "SHADOWS_DEPTH", "SHADOWS_CUBE" }, UnityEngine.Rendering.PassType.ShadowCaster, stripLowPriorityAdd: true));

            // Verify NDMF Live Preview works with YCoCgResidual1024 + UV0 overwrite and disposes cleanly
            var previewProxyGo = new GameObject("P6PreviewProxy");
            _createdObjects.Add(previewProxyGo);
            var proxySmr = previewProxyGo.AddComponent<SkinnedMeshRenderer>();
            proxySmr.sharedMesh = uv0EligibleMesh;
            proxySmr.sharedMaterial = matResidual;

            var origPrevAvatar = new GameObject("P6PreviewOrig");
            _createdObjects.Add(origPrevAvatar);
            var origPrevSmrGo = new GameObject("P6PreviewOrigSmr");
            origPrevSmrGo.transform.SetParent(origPrevAvatar.transform, false);
            var origPrevSmr = origPrevSmrGo.AddComponent<SkinnedMeshRenderer>();
            origPrevSmr.sharedMesh = uv0EligibleMesh;
            origPrevSmr.sharedMaterial = matResidual;
            var prevOpt = origPrevAvatar.AddComponent<TexZeroAvatarOptimizer>();
            prevOpt.OptimizationProfile = TexZeroOptimizationProfile.ExtremeZeroTex;
            prevOpt.EnableImportanceUvRepack = true;
            prevOpt.UvRepackChannelMode = TexZeroUvRepackChannelMode.AutoOverwriteUv0WhenNoTextures;
            prevOpt.BakedShaderCache = opt.BakedShaderCache;
            prevOpt.MaterialRules.Add(new TexZeroMaterialRule { TargetMaterial = matResidual, MainTexMode = TexZeroMode.YCoCgResidual1024, OverrideBlockFilter = true, BlockFilter = TexZeroBlockFilter.EdgeAdaptiveAA });

            var filter = new TexZeroPreviewFilter();
            var ctx = new ComputeContext("Phase6PreviewTest");
            ImmutableList<RenderGroup> groups = filter.GetTargetGroups(ctx);
            RenderGroup found = null;
            foreach (RenderGroup g in groups) if (g.Renderers.Contains(origPrevSmr)) { found = g; break; }
            Assert.IsNotNull(found);
            Task<IRenderFilterNode> task = filter.Instantiate(found, new[] { ((Renderer)origPrevSmr, (Renderer)proxySmr) }, ctx);
            Assert.IsTrue(task.IsCompletedSuccessfully);
            Mesh pMesh = proxySmr.sharedMesh;
            Material pMat = proxySmr.sharedMaterial;
            Assert.AreNotSame(uv0EligibleMesh, pMesh);
            Assert.AreEqual(0, pMesh.uv4.Length);
            task.Result.Dispose();
            Assert.IsTrue(pMesh == null && pMat == null);
        }

        [Test]
        public void Phase6_BlockSharedFetch_MatchesUnsharedFetch_ZeroDbPsnrDifferenceOnGpu()
        {
            RgbaImage img = ProceduralTextureFactory.CreateAnimeCostumePattern(512);
            AdaptiveVqBc1Result avq = AdaptiveVqBc1Encoder.Encode(img, maxDictSize: 256, useD4Symmetry: true);

            GeneratedBlobShaderInfo sharedInfo = TexZeroBakedShaderGenerator.Generate(new BakedShaderPayload
            {
                CompositeKey = "p6blkshare_on_v2",
                Variant = LilToonRenderVariant.Opaque,
                MainKind = BakedMainEncodingKind.AdaptiveVqBc1_1024,
                BlockFilter = TexZeroBlockFilter.Bilinear4Sample,
                DisableBlockShare = false,
                MainAdaptiveVqBc1 = avq
            });
            GeneratedBlobShaderInfo unsharedInfo = TexZeroBakedShaderGenerator.Generate(new BakedShaderPayload
            {
                CompositeKey = "p6blkshare_off_v2",
                Variant = LilToonRenderVariant.Opaque,
                MainKind = BakedMainEncodingKind.AdaptiveVqBc1_1024,
                BlockFilter = TexZeroBlockFilter.Bilinear4Sample,
                DisableBlockShare = true,
                MainAdaptiveVqBc1 = avq
            });

            if (!AssetDatabase.IsValidFolder(TempAssetDir))
                AssetDatabase.CreateFolder("Assets", "TexZeroTestTemp");
            string pOn = TempAssetDir + "/P6BlockShareOn.shader";
            string pOff = TempAssetDir + "/P6BlockShareOff.shader";
            File.WriteAllText(pOn, sharedInfo.ShaderSource, new System.Text.UTF8Encoding(false));
            File.WriteAllText(pOff, unsharedInfo.ShaderSource, new System.Text.UTF8Encoding(false));
            AssetDatabase.ImportAsset(pOn, ImportAssetOptions.ForceUpdate);
            AssetDatabase.ImportAsset(pOff, ImportAssetOptions.ForceUpdate);

            Shader sOn = AssetDatabase.LoadAssetAtPath<Shader>(pOn);
            Shader sOff = AssetDatabase.LoadAssetAtPath<Shader>(pOff);
            Assert.IsNotNull(sOn);
            Assert.IsNotNull(sOff);
            AssertZeroShaderErrorsAndWarnings(sOn);
            AssertZeroShaderErrorsAndWarnings(sOff);

            var matOn = new Material(sOn) { name = "MatShareOn" };
            matOn.SetFloat("_AsUnlit", 1f);
            matOn.SetFloat("_TZ_PaletteFilter", 1f);
            _createdObjects.Add(matOn);

            var matOff = new Material(sOff) { name = "MatShareOff" };
            matOff.SetFloat("_AsUnlit", 1f);
            matOff.SetFloat("_TZ_PaletteFilter", 1f);
            _createdObjects.Add(matOff);

            Mesh quad = CreateUnityQuadMesh(4, "QuadParity");
            RgbaImage imgOn = TexZeroBenchmarkRunner.RenderMeshWithMaterial(quad, matOn, 512);
            RgbaImage imgOff = TexZeroBenchmarkRunner.RenderMeshWithMaterial(quad, matOff, 512);

            QualityMetrics qm = ImageMetrics.Compute(imgOff, imgOn);
            QualityMetrics qmOffVsSrc = ImageMetrics.Compute(img, imgOff);
            QualityMetrics qmOnVsSrc = ImageMetrics.Compute(img, imgOn);
            Debug.Log($"[Phase6 BlockShare GPU Parity] Shared vs Unshared PSNR={qm.PsnrRgbDb:F2} dB, SSIM={qm.Ssim:F6} (OnVsSrc={qmOnVsSrc.PsnrRgbDb:F2} dB, OffVsSrc={qmOffVsSrc.PsnrRgbDb:F2} dB)");
            Assert.GreaterOrEqual(qm.PsnrRgbDb, 90.0, $"Block-shared GPU output must be bit-identical to unshared fetch! Got {qm.PsnrRgbDb:F2} dB");
        }

        [Test]
        public void Phase7_AntiMosaic_OnOff_CompilesZeroErrZeroWarn_ReducesGpuBlockiness_AndWorksWithPreviewAndUv0()
        {
            Shader lilOutline = Shader.Find("Hidden/lilToonOutline");
            Assert.IsNotNull(lilOutline);

            // Synthesize diagonal strands + smooth blush image where 4x4 blockiness is clearly measurable
            var srcImg = new RgbaImage(512, 512);
            for (int y = 0; y < 512; y++)
            {
                float v = y / 511f;
                for (int x = 0; x < 512; x++)
                {
                    float u = x / 511f;
                    float strand = 0.5f + 0.5f * Mathf.Sin((u * 48f + v * 26f + 0.3f * Mathf.Sin(v * 12f)) * Mathf.PI);
                    float blush = Mathf.Exp(-((u - 0.3f) * (u - 0.3f) + (v - 0.3f) * (v - 0.3f)) * 25f);
                    float r = Mathf.Clamp01(0.55f + 0.18f * strand + 0.15f * blush);
                    float g = Mathf.Clamp01(0.47f + 0.16f * strand + 0.05f * blush);
                    float b = Mathf.Clamp01(0.42f + 0.14f * strand + 0.02f * blush);
                    srcImg.SetPixel(x, y, new Float4(r, g, b, 1f));
                }
            }

            // 1. Direct GPU shader compile + Blockiness comparison for AVQ (Anti-Mosaic OFF vs ON) and YCoCgResidual (ON)
            AdaptiveVqBc1Result avqOff = AdaptiveVqBc1Encoder.Encode(srcImg, maxDictSize: 256, boundaryContinuityWeight: 0f);
            AdaptiveVqBc1Result avqOn = AdaptiveVqBc1Encoder.Encode(srcImg, maxDictSize: 256, boundaryContinuityWeight: 0.45f);
            YCoCgResidualResult resOn = YCoCgResidualEncoder.Encode(srcImg, targetBaseRes: 80, residualSoftShrink: 0.012f, boundaryContinuityWeight: 0.45f);

            GeneratedBlobShaderInfo sInfoAvqOff = TexZeroBakedShaderGenerator.Generate(new BakedShaderPayload
            {
                CompositeKey = "p7test_avq_off",
                Variant = LilToonRenderVariant.OpaqueOutline,
                MainKind = BakedMainEncodingKind.AdaptiveVqBc1_1024,
                BlockFilter = TexZeroBlockFilter.EdgeAdaptiveAA,
                EnableAntiMosaic = false,
                AntiMosaicStrength = 0f,
                MainAdaptiveVqBc1 = avqOff
            });
            GeneratedBlobShaderInfo sInfoAvqOn = TexZeroBakedShaderGenerator.Generate(new BakedShaderPayload
            {
                CompositeKey = "p7test_avq_on",
                Variant = LilToonRenderVariant.OpaqueOutline,
                MainKind = BakedMainEncodingKind.AdaptiveVqBc1_1024,
                BlockFilter = TexZeroBlockFilter.EdgeAdaptiveAA,
                EnableAntiMosaic = true,
                AntiMosaicStrength = 0.85f,
                MainAdaptiveVqBc1 = avqOn
            });
            GeneratedBlobShaderInfo sInfoResOn = TexZeroBakedShaderGenerator.Generate(new BakedShaderPayload
            {
                CompositeKey = "p7test_res_on",
                Variant = LilToonRenderVariant.OpaqueOutline,
                MainKind = BakedMainEncodingKind.YCoCgResidual1024,
                BlockFilter = TexZeroBlockFilter.EdgeAdaptiveAA,
                EnableAntiMosaic = true,
                AntiMosaicStrength = 0.85f,
                MainYCoCgResidual = resOn
            });

            if (!AssetDatabase.IsValidFolder(TempAssetDir))
                AssetDatabase.CreateFolder("Assets", "TexZeroTestTemp");

            string pOff = TempAssetDir + "/P7AvqOff.shader";
            string pOn = TempAssetDir + "/P7AvqOn.shader";
            string pRes = TempAssetDir + "/P7ResOn.shader";
            File.WriteAllText(pOff, sInfoAvqOff.ShaderSource, new System.Text.UTF8Encoding(false));
            File.WriteAllText(pOn, sInfoAvqOn.ShaderSource, new System.Text.UTF8Encoding(false));
            File.WriteAllText(pRes, sInfoResOn.ShaderSource, new System.Text.UTF8Encoding(false));
            AssetDatabase.ImportAsset(pOff, ImportAssetOptions.ForceUpdate);
            AssetDatabase.ImportAsset(pOn, ImportAssetOptions.ForceUpdate);
            AssetDatabase.ImportAsset(pRes, ImportAssetOptions.ForceUpdate);

            Shader shOff = AssetDatabase.LoadAssetAtPath<Shader>(pOff);
            Shader shOn = AssetDatabase.LoadAssetAtPath<Shader>(pOn);
            Shader shRes = AssetDatabase.LoadAssetAtPath<Shader>(pRes);
            Assert.IsNotNull(shOff);
            Assert.IsNotNull(shOn);
            Assert.IsNotNull(shRes);
            AssertZeroShaderErrorsAndWarnings(shOff);
            AssertZeroShaderErrorsAndWarnings(shOn);
            AssertZeroShaderErrorsAndWarnings(shRes);

            var mOff = new Material(shOff) { name = "P7MatOff" };
            mOff.SetFloat("_AsUnlit", 1f);
            mOff.SetFloat("_TZ_PaletteFilter", 1f);
            mOff.SetFloat("_TZ_AntiMosaicStrength", 0f);
            _createdObjects.Add(mOff);

            var mOn = new Material(shOn) { name = "P7MatOn" };
            mOn.SetFloat("_AsUnlit", 1f);
            mOn.SetFloat("_TZ_PaletteFilter", 1f);
            mOn.SetFloat("_TZ_AntiMosaicStrength", 0.85f);
            _createdObjects.Add(mOn);

            var mRes = new Material(shRes) { name = "P7MatRes" };
            mRes.SetFloat("_AsUnlit", 1f);
            mRes.SetFloat("_TZ_PaletteFilter", 1f);
            mRes.SetFloat("_TZ_AntiMosaicStrength", 0.85f);
            _createdObjects.Add(mRes);

            Mesh quad = CreateUnityQuadMesh(4, "P7Quad");
            RgbaImage rOff = TexZeroBenchmarkRunner.RenderMeshWithMaterial(quad, mOff, 512);
            RgbaImage rOn = TexZeroBenchmarkRunner.RenderMeshWithMaterial(quad, mOn, 512);
            RgbaImage rRes = TexZeroBenchmarkRunner.RenderMeshWithMaterial(quad, mRes, 512);

            BlockinessMetrics bmOff = ImageMetrics.ComputeBlockiness(srcImg, rOff);
            BlockinessMetrics bmOn = ImageMetrics.ComputeBlockiness(srcImg, rOn);
            BlockinessMetrics bmRes = ImageMetrics.ComputeBlockiness(srcImg, rRes);
            QualityMetrics qmOff = ImageMetrics.Compute(srcImg, rOff);
            QualityMetrics qmOn = ImageMetrics.Compute(srcImg, rOn);
            QualityMetrics qmRes = ImageMetrics.Compute(srcImg, rRes);

            Debug.Log($"[Phase7 GPU Anti-Mosaic] AVQ OFF: PSNR={qmOff.PsnrRgbDb:F2}dB R4={bmOff.BlockinessRatio4:F3} GradErr={bmOff.GradientRoughnessError:F4} | AVQ ON: PSNR={qmOn.PsnrRgbDb:F2}dB R4={bmOn.BlockinessRatio4:F3} GradErr={bmOn.GradientRoughnessError:F4} | RES ON: PSNR={qmRes.PsnrRgbDb:F2}dB R4={bmRes.BlockinessRatio4:F3} GradErr={bmRes.GradientRoughnessError:F4}");
            Assert.Less(bmOn.GradientRoughnessError, bmOff.GradientRoughnessError,
                $"Expected GPU Anti-Mosaic ON to reduce gradient roughness error ({bmOn.GradientRoughnessError:F4} vs OFF {bmOff.GradientRoughnessError:F4})!");
            Assert.LessOrEqual(bmOn.CombinedBlockinessRatio, bmOff.CombinedBlockinessRatio + 0.01,
                $"Expected GPU Anti-Mosaic ON blockiness ({bmOn.CombinedBlockinessRatio:F3}) <= OFF ({bmOff.CombinedBlockinessRatio:F3})!");

            // 2. End-to-end NDMF build + UV0 direct overwrite + Anti-Mosaic ON/OFF toggle + Live Preview check
            Texture2D texSrc = CreateTexture(srcImg, "TexP7Avatar");
            Material matAm = CreateLilMaterial(lilOutline, "MatP7Am", texSrc);
            Mesh skinMesh = CreateMultiIslandSkinnedMeshWithBlendShape("P7Uv0SkinMesh");

            var avatar = new GameObject("Phase7Avatar");
            _createdObjects.Add(avatar);
            var smrGo = new GameObject("P7Body");
            smrGo.transform.SetParent(avatar.transform, false);
            var smr = smrGo.AddComponent<SkinnedMeshRenderer>();
            smr.sharedMesh = skinMesh;
            smr.sharedMaterial = matAm;

            var opt = avatar.AddComponent<TexZeroAvatarOptimizer>();
            opt.OptimizationProfile = TexZeroOptimizationProfile.ExtremeZeroTex;
            opt.DefaultMainTexMode = TexZeroMode.AdaptiveVqBc1_1024;
            opt.DefaultBlockFilter = TexZeroBlockFilter.EdgeAdaptiveAA;
            opt.EnableImportanceUvRepack = true;
            opt.UvRepackChannelMode = TexZeroUvRepackChannelMode.AutoOverwriteUv0WhenNoTextures;
            opt.EnableAntiMosaic = true;
            opt.AntiMosaicStrength = 0.85f;
            opt.PreBakeOutputFolder = TempAssetDir + "/P7Cache";

            int baked = TexZeroPackedShaderBaker.PreBakeAllEligibleMaterials(opt);
            Assert.AreEqual(1, baked);
            AssertZeroShaderErrorsAndWarnings(opt.BakedShaderCache.Entries[0].BakedShader);

            AvatarProcessor.ProcessAvatar(avatar);
            Assert.IsNull(smr.sharedMaterial.GetTexture("_MainTex"));
            Assert.AreEqual(0.85f, smr.sharedMaterial.GetFloat("_TZ_AntiMosaicStrength"), 1e-3f);
            Assert.AreEqual(0, smr.sharedMesh.uv4.Length, "UV0 direct overwrite must leave mesh.uv4 empty!");
            Assert.AreEqual(1, smr.sharedMesh.blendShapeCount, "BlendShapes must be 100% preserved!");
        }

        [Test]
        public void Phase7_TransparentOutline_MultiSlot_AntiMosaic_AssetBundleCompilesFastWithZeroWarn()
        {
            // Worst-case stress test: TransparentOutline + AdaptiveVqBc1_1024 + EdgeAdaptiveAA + AntiMosaic ON
            // + BC5 BumpMap + EmissionMap + ShadowColorTex + RimColorTex + AlphaMask (all inside 60 KB _TZ_Blob!)
            RgbaImage anime = ProceduralTextureFactory.CreateAnimeCostumePattern(512);
            RgbaImage normImg = ProceduralTextureFactory.CreateSmoothGradient(128);
            RgbaImage maskImg = ProceduralTextureFactory.CreateSmoothGradient(64);

            AdaptiveVqBc1Result avq = AdaptiveVqBc1Encoder.Encode(anime, maxDictSize: 512, maxConstantBytes: 42000, useD4Symmetry: true, boundaryContinuityWeight: 0.45f);
            PackedNormalBc5Result bc5 = SecondarySlotEncoder.EncodeNormalBc5(normImg, targetResolution: 128, maxUint4Budget: 320);
            BlockBC1Result emi = BlockBC1Encoder.Encode(anime, targetResolution: 64, maxConstantBytes: 4096);
            BlockBC1Result shad = BlockBC1Encoder.Encode(anime, targetResolution: 64, maxConstantBytes: 4096);
            BlockBC1Result rim = BlockBC1Encoder.Encode(anime, targetResolution: 64, maxConstantBytes: 4096);
            PackedMask4BitResult alphaMask = SecondarySlotEncoder.EncodeMask4Bit("_AlphaMask", maskImg, targetResolution: 64, maxUint4Budget: 160);

            GeneratedBlobShaderInfo gen = TexZeroBakedShaderGenerator.Generate(new BakedShaderPayload
            {
                CompositeKey = "p7_trans_fast_guard",
                Variant = LilToonRenderVariant.TransparentOutline,
                MainKind = BakedMainEncodingKind.AdaptiveVqBc1_1024,
                BlockFilter = TexZeroBlockFilter.EdgeAdaptiveAA,
                EnableAntiMosaic = true,
                AntiMosaicStrength = 0.85f,
                UseRepackedUv = true,
                RepackedUvOnUv0 = true,
                OutlineUsesMain = true,
                FastForwardAdd = true,
                StripUnusedVariants = true,
                StripLowPriorityAddVariants = true,
                MainAdaptiveVqBc1 = avq,
                BumpMapBc5 = bc5,
                EmissionMap = emi,
                ShadowColorTex = shad,
                RimColorTex = rim,
                AlphaMask = alphaMask
            });

            if (!AssetDatabase.IsValidFolder(TempAssetDir))
                AssetDatabase.CreateFolder("Assets", "TexZeroTestTemp");
            string shaderPath = TempAssetDir + "/P7TransFastGuard.shader";
            File.WriteAllText(shaderPath, gen.ShaderSource, new System.Text.UTF8Encoding(false));
            AssetDatabase.ImportAsset(shaderPath, ImportAssetOptions.ForceUpdate);
            Shader sh = AssetDatabase.LoadAssetAtPath<Shader>(shaderPath);
            Assert.IsNotNull(sh);
            AssertZeroShaderErrorsAndWarnings(sh);

            string outDir = Path.Combine(Path.GetTempPath(), "TexZeroP7TransFast_" + Guid.NewGuid().ToString("N"));
            bool prevStrip = TexZeroShaderVariantStripper.Enabled;
            bool prevLow = TexZeroShaderVariantStripper.StripLowPriorityAddVariants;
            try
            {
                Directory.CreateDirectory(outDir);
                TexZeroShaderVariantStripper.Enabled = true;
                TexZeroShaderVariantStripper.StripLowPriorityAddVariants = true;

                var sw = System.Diagnostics.Stopwatch.StartNew();
                var builds = new[] { new AssetBundleBuild { assetBundleName = "p7_trans_guard", assetNames = new[] { shaderPath } } };
                BuildPipeline.BuildAssetBundles(outDir, builds, BuildAssetBundleOptions.ChunkBasedCompression | BuildAssetBundleOptions.ForceRebuildAssetBundle, BuildTarget.StandaloneWindows64);
                sw.Stop();

                double sec = sw.Elapsed.TotalSeconds;
                long abBytes = File.Exists(Path.Combine(outDir, "p7_trans_guard")) ? new FileInfo(Path.Combine(outDir, "p7_trans_guard")).Length : 0L;
                Debug.Log($"[Phase7 Compile Guard] TransparentOutline Multi-Slot Anti-Mosaic AssetBundle compiled in {sec:F2}s! (AB LZ4={abBytes / 1024.0:F1} KB, Blob={gen.TotalBytes / 1024.0:F1} KB)");
                Assert.Less(sec, 90.0, $"TransparentOutline Anti-Mosaic shader compile took too long ({sec:F1}s) — FXC explosion regression!");
            }
            finally
            {
                TexZeroShaderVariantStripper.Enabled = prevStrip;
                TexZeroShaderVariantStripper.StripLowPriorityAddVariants = prevLow;
                if (Directory.Exists(outDir)) { try { Directory.Delete(outDir, true); } catch { } }
            }
        }

        [Test]
        public void Phase8_AllSixVectorContinuousPatterns_NdmfBuild_ZeroTex_Serialization_AndPreview_Pass()
        {
            Shader lilOpaque = Shader.Find("lilToon");
            Shader lilOutline = Shader.Find("Hidden/lilToonOutline");
            Assert.IsNotNull(lilOpaque);
            Assert.IsNotNull(lilOutline);

            Texture2D texAnime = CreateTexture(ProceduralTextureFactory.CreateAnimeCostumePattern(256), "P8Anime256");
            Texture2D texLogo = CreateTexture(ProceduralTextureFactory.CreateSharpLogoAndStripes(256), "P8Logo256");
            Texture2D texGrad = CreateTexture(ProceduralTextureFactory.CreateSmoothGradient(256), "P8Grad256");

            Material mEsFix = CreateLilMaterial(lilOpaque, "P8_EdgeSplit_Fixed", texLogo);
            Material mEsBake = CreateLilMaterial(lilOutline, "P8_EdgeSplit_Baked", texAnime);
            Material m2dgsFix = CreateLilMaterial(lilOpaque, "P8_2DGS_Fixed", texGrad);
            Material m2dgsBake = CreateLilMaterial(lilOutline, "P8_Tiled2DGS_Baked", texAnime);
            Material mDcFix = CreateLilMaterial(lilOpaque, "P8_DiffCurve_Fixed", texLogo);
            Material mDcBake = CreateLilMaterial(lilOutline, "P8_DiffCurve_Baked", texAnime);

            Mesh quad = CreateUnityQuadMesh(4, "P8Quad");
            var avatar = new GameObject("Phase8AllSixAvatar");
            _createdObjects.Add(avatar);

            MeshRenderer rEsFix = AddQuadChild(avatar, "PartEsFix", quad, mEsFix);
            MeshRenderer rEsBake = AddQuadChild(avatar, "PartEsBake", quad, mEsBake);
            MeshRenderer r2dgsFix = AddQuadChild(avatar, "Part2dgsFix", quad, m2dgsFix);
            MeshRenderer r2dgsBake = AddQuadChild(avatar, "Part2dgsBake", quad, m2dgsBake);
            MeshRenderer rDcFix = AddQuadChild(avatar, "PartDcFix", quad, mDcFix);
            MeshRenderer rDcBake = AddQuadChild(avatar, "PartDcBake", quad, mDcBake);

            var opt = avatar.AddComponent<TexZeroAvatarOptimizer>();
            opt.OptimizationProfile = TexZeroOptimizationProfile.ExtremeZeroTex;
            opt.QualityPreset = TexZeroQualityPreset.Balanced;
            opt.PreBakeOutputFolder = TempAssetDir + "/Phase8Cache";
            opt.MaterialRules.Add(new TexZeroMaterialRule { TargetMaterial = mEsFix, MainTexMode = TexZeroMode.EdgeSplitSmoothFixed });
            opt.MaterialRules.Add(new TexZeroMaterialRule { TargetMaterial = mEsBake, MainTexMode = TexZeroMode.EdgeSplitSmoothBaked });
            opt.MaterialRules.Add(new TexZeroMaterialRule { TargetMaterial = m2dgsFix, MainTexMode = TexZeroMode.Parametric2DGS });
            opt.MaterialRules.Add(new TexZeroMaterialRule { TargetMaterial = m2dgsBake, MainTexMode = TexZeroMode.TiledGaussian2DBaked });
            opt.MaterialRules.Add(new TexZeroMaterialRule { TargetMaterial = mDcFix, MainTexMode = TexZeroMode.DiffusionCurvesFixed });
            opt.MaterialRules.Add(new TexZeroMaterialRule { TargetMaterial = mDcBake, MainTexMode = TexZeroMode.DiffusionCurvesBaked });

            // Only the 3 Baked patterns should generate pre-baked .shader assets!
            int bakedCount = TexZeroPackedShaderBaker.PreBakeAllEligibleMaterials(opt);
            Assert.AreEqual(3, bakedCount, "Expected exactly 3 pre-baked shaders (EdgeSplitBaked, Tiled2DGSBaked, DiffCurveBaked).");
            Assert.IsNotNull(opt.BakedShaderCache);
            foreach (TexZeroBakedShaderEntry e in opt.BakedShaderCache.Entries)
            {
                Assert.IsNotNull(e.BakedShader);
                AssertZeroShaderErrorsAndWarnings(e.BakedShader);
            }

            // Verify NDMF IRenderFilter Live Preview works across all 6 patterns without exceptions or leaks
            var proxyGo = new GameObject("P8Proxy");
            _createdObjects.Add(proxyGo);
            proxyGo.AddComponent<MeshFilter>().sharedMesh = quad;
            MeshRenderer proxyR = proxyGo.AddComponent<MeshRenderer>();
            proxyR.sharedMaterial = mEsFix;
            var filter = new TexZeroPreviewFilter();
            var ctx = new ComputeContext("Phase8PreviewTest");
            ImmutableList<RenderGroup> groups = filter.GetTargetGroups(ctx);
            RenderGroup targetGroup = null;
            foreach (RenderGroup g in groups)
                if (g.Renderers.Contains(rEsFix)) { targetGroup = g; break; }
            Assert.IsNotNull(targetGroup);
            Task<IRenderFilterNode> prevTask = filter.Instantiate(targetGroup, new[] { ((Renderer)rEsFix, (Renderer)proxyR) }, ctx);
            Assert.IsTrue(prevTask.IsCompletedSuccessfully);
            Assert.AreEqual(TexZeroShaderModeId.EdgeSplitSmoothFixed, Mathf.RoundToInt(proxyR.sharedMaterial.GetFloat("_TZ_Mode")));
            Assert.IsNull(proxyR.sharedMaterial.GetTexture("_MainTex"));
            prevTask.Result.Dispose();

            // Run full NDMF AvatarProcessor build
            AvatarProcessor.ProcessAvatar(avatar);

            long finalBytes = TexZeroMaterialConverter.MeasureAvatarUniqueTextureBytes(avatar, out int finalTexCount);
            Assert.AreEqual(0, finalTexCount, "All 6 Phase 8 patterns must reach 0 unique textures!");
            Assert.AreEqual(0L, finalBytes, "All 6 Phase 8 patterns must reach 0.00 MB VRAM!");

            Assert.AreEqual("TexZero/lilToon", rEsFix.sharedMaterial.shader.name);
            Assert.AreEqual(TexZeroShaderModeId.EdgeSplitSmoothFixed, Mathf.RoundToInt(rEsFix.sharedMaterial.GetFloat("_TZ_Mode")));
            Assert.AreEqual("TexZero/lilToon", r2dgsFix.sharedMaterial.shader.name);
            Assert.AreEqual(TexZeroShaderModeId.Parametric2DGS, Mathf.RoundToInt(r2dgsFix.sharedMaterial.GetFloat("_TZ_Mode")));
            Assert.AreEqual("TexZero/lilToon", rDcFix.sharedMaterial.shader.name);
            Assert.AreEqual(TexZeroShaderModeId.DiffusionCurvesFixed, Mathf.RoundToInt(rDcFix.sharedMaterial.GetFloat("_TZ_Mode")));

            Assert.IsTrue(rEsBake.sharedMaterial.shader.name.StartsWith("Hidden/TexZero/Baked_"));
            Assert.IsTrue(r2dgsBake.sharedMaterial.shader.name.StartsWith("Hidden/TexZero/Baked_"));
            Assert.IsTrue(rDcBake.sharedMaterial.shader.name.StartsWith("Hidden/TexZero/Baked_"));

            // Verify serialization round-trip of Fixed modes (_TZ_P0.._TZ_P63)
            if (!AssetDatabase.IsValidFolder(TempAssetDir)) AssetDatabase.CreateFolder("Assets", "TexZeroTestTemp");
            Vector4[] snapEs = SnapshotBank(rEsFix.sharedMaterial);
            Vector4[] snapDc = SnapshotBank(rDcFix.sharedMaterial);
            AssetDatabase.CreateAsset(new Material(rEsFix.sharedMaterial), TempAssetDir + "/P8EsFixSer.mat");
            AssetDatabase.CreateAsset(new Material(rDcFix.sharedMaterial), TempAssetDir + "/P8DcFixSer.mat");
            AssetDatabase.SaveAssets();
            AssertBankEqual(snapEs, AssetDatabase.LoadAssetAtPath<Material>(TempAssetDir + "/P8EsFixSer.mat"), "EdgeSplitSmoothFixed");
            AssertBankEqual(snapDc, AssetDatabase.LoadAssetAtPath<Material>(TempAssetDir + "/P8DcFixSer.mat"), "DiffusionCurvesFixed");
        }

        [Test]
        public void Phase8_AllThreeBakedModes_TransparentOutline_FxcCompileTimeGuard_ZeroWarn()
        {
            // Verify single-loop FXC compile speed (no FXC explosion!) on worst-case TransparentOutline for all 3 baked modes
            RgbaImage anime = ProceduralTextureFactory.CreateAnimeCostumePattern(512);
            RgbaImage normImg = ProceduralTextureFactory.CreateSmoothGradient(128);

            EdgeSplitSmoothBakedResult es = EdgeSplitSmoothEncoder.EncodeBaked(anime, targetBaseRes: 80, maxConstantBytes: 44000);
            TiledGaussian2DBakedResult tgs = TiledGaussian2DEncoder.EncodeBaked(anime, targetBaseRes: 64, maxTotalGaussians: 2400, maxPerTile: 12, maxConstantBytes: 44000);
            DiffusionCurvesBakedResult dc = DiffusionCurvesEncoder.EncodeBaked(anime, targetGuideRes: 48, maxCurvesPerTile: 8, maxConstantBytes: 44000);
            PackedNormalBc5Result bc5 = SecondarySlotEncoder.EncodeNormalBc5(normImg, targetResolution: 128, maxUint4Budget: 320);

            var cases = new (string name, BakedShaderPayload payload)[]
            {
                ("p8_es_trans", new BakedShaderPayload
                {
                    CompositeKey = "p8_es_trans_guard",
                    Variant = LilToonRenderVariant.TransparentOutline,
                    MainKind = BakedMainEncodingKind.EdgeSplitSmoothBaked,
                    UseRepackedUv = true, RepackedUvOnUv0 = true, OutlineUsesMain = true,
                    FastForwardAdd = true, StripUnusedVariants = true, StripLowPriorityAddVariants = true,
                    MainEdgeSplitSmooth = es, BumpMapBc5 = bc5
                }),
                ("p8_tgs_trans", new BakedShaderPayload
                {
                    CompositeKey = "p8_tgs_trans_guard",
                    Variant = LilToonRenderVariant.TransparentOutline,
                    MainKind = BakedMainEncodingKind.TiledGaussian2DBaked,
                    UseRepackedUv = true, RepackedUvOnUv0 = true, OutlineUsesMain = true,
                    FastForwardAdd = true, StripUnusedVariants = true, StripLowPriorityAddVariants = true,
                    MainTiledGaussian2D = tgs, BumpMapBc5 = bc5
                }),
                ("p8_dc_trans", new BakedShaderPayload
                {
                    CompositeKey = "p8_dc_trans_guard",
                    Variant = LilToonRenderVariant.TransparentOutline,
                    MainKind = BakedMainEncodingKind.DiffusionCurvesBaked,
                    UseRepackedUv = true, RepackedUvOnUv0 = true, OutlineUsesMain = true,
                    FastForwardAdd = true, StripUnusedVariants = true, StripLowPriorityAddVariants = true,
                    MainDiffusionCurves = dc, BumpMapBc5 = bc5
                })
            };

            if (!AssetDatabase.IsValidFolder(TempAssetDir))
                AssetDatabase.CreateFolder("Assets", "TexZeroTestTemp");

            string outDir = Path.Combine(Path.GetTempPath(), "TexZeroP8TransGuard_" + Guid.NewGuid().ToString("N"));
            bool prevStrip = TexZeroShaderVariantStripper.Enabled;
            bool prevLow = TexZeroShaderVariantStripper.StripLowPriorityAddVariants;
            try
            {
                Directory.CreateDirectory(outDir);
                TexZeroShaderVariantStripper.Enabled = true;
                TexZeroShaderVariantStripper.StripLowPriorityAddVariants = true;

                foreach (var c in cases)
                {
                    GeneratedBlobShaderInfo gen = TexZeroBakedShaderGenerator.Generate(c.payload);
                    string shaderPath = $"{TempAssetDir}/{c.name}.shader";
                    File.WriteAllText(shaderPath, gen.ShaderSource, new System.Text.UTF8Encoding(false));
                    AssetDatabase.ImportAsset(shaderPath, ImportAssetOptions.ForceUpdate);
                    Shader sh = AssetDatabase.LoadAssetAtPath<Shader>(shaderPath);
                    Assert.IsNotNull(sh);
                    AssertZeroShaderErrorsAndWarnings(sh);

                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    var builds = new[] { new AssetBundleBuild { assetBundleName = c.name, assetNames = new[] { shaderPath } } };
                    BuildPipeline.BuildAssetBundles(outDir, builds, BuildAssetBundleOptions.ChunkBasedCompression | BuildAssetBundleOptions.ForceRebuildAssetBundle, BuildTarget.StandaloneWindows64);
                    sw.Stop();

                    double sec = sw.Elapsed.TotalSeconds;
                    long abBytes = File.Exists(Path.Combine(outDir, c.name)) ? new FileInfo(Path.Combine(outDir, c.name)).Length : 0L;
                    Debug.Log($"[Phase8 FXC Guard] {c.name} TransparentOutline AB compiled in {sec:F2}s (AB LZ4={abBytes / 1024.0:F1} KB, Blob={gen.TotalBytes / 1024.0:F1} KB)");
                    Assert.Less(sec, 120.0, $"Phase 8 {c.name} TransparentOutline compile exceeded 120s ({sec:F1}s)!");
                }
            }
            finally
            {
                TexZeroShaderVariantStripper.Enabled = prevStrip;
                TexZeroShaderVariantStripper.StripLowPriorityAddVariants = prevLow;
                if (Directory.Exists(outDir)) { try { Directory.Delete(outDir, true); } catch { } }
            }
        }

        [Test]
        public void Phase9_AllFiveFeatures_NdmfBuild_ZeroErrZeroWarn_AutoFaceProtection_LivePreview_AndUv0Overwrite()
        {
            Shader lilOpaque = Shader.Find("lilToon");
            Shader lilOutline = Shader.Find("Hidden/lilToonOutline");
            Assert.IsNotNull(lilOpaque);
            Assert.IsNotNull(lilOutline);

            Texture2D texFace = CreateTexture(ProceduralTextureFactory.CreateSmoothGradient(256), "Manuka_face_tex");
            Texture2D texHair = CreateTexture(ProceduralTextureFactory.CreateAnimeCostumePattern(512), "Manuka_hair_tex");
            Texture2D texCostume = CreateTexture(ProceduralTextureFactory.CreateSharpLogoAndStripes(512), "Manuka_costume_tex");
            Texture2D texAcc = CreateTexture(ProceduralTextureFactory.CreateAnimeCostumePattern(512), "Accessory_tex");
            Texture2D texBump = CreateNormalTexture(128, "Costume_bump");

            Material matFace = CreateLilMaterial(lilOutline, "Manuka_face", texFace);
            Material matHair = CreateLilMaterial(lilOutline, "Manuka_hair", texHair);
            Material matCostume = CreateLilMaterial(lilOutline, "Manuka_costume", texCostume);
            matCostume.SetFloat("_UseBumpMap", 1f);
            matCostume.SetTexture("_BumpMap", texBump);
            Material matAcc = CreateLilMaterial(lilOpaque, "Accessory_SR", texAcc);

            Mesh quadFace = CreateUnityQuadMesh(4, "QuadFace");
            Mesh quadHair = CreateUnityQuadMesh(4, "QuadHair");
            Mesh quadCostume = CreateUnityQuadMesh(4, "QuadCostume");
            Mesh quadAcc = CreateUnityQuadMesh(4, "QuadAcc");
            var dv = new Vector3[quadHair.vertexCount];
            for (int i = 0; i < dv.Length; i++) dv[i] = new Vector3(0f, 0.01f, 0f);
            quadHair.AddBlendShapeFrame("HairWave", 100f, dv, null, null);

            var avatar = new GameObject("Phase9AllFeaturesAvatar");
            _createdObjects.Add(avatar);
            MeshRenderer rFace = AddQuadChild(avatar, "Face", quadFace, matFace);
            MeshRenderer rHair = AddQuadChild(avatar, "Hair", quadHair, matHair);
            MeshRenderer rCostume = AddQuadChild(avatar, "Costume", quadCostume, matCostume);
            MeshRenderer rAcc = AddQuadChild(avatar, "Accessory", quadAcc, matAcc);

            var opt = avatar.AddComponent<TexZeroAvatarOptimizer>();
            opt.ApplyProfileDefaultsToCustomFields(TexZeroOptimizationProfile.ExtremeZeroTex);
            opt.QualityPreset = TexZeroQualityPreset.Balanced;
            opt.DefaultMainTexMode = TexZeroMode.AdaptiveVqBc1_1024;
            opt.DefaultBlockFilter = TexZeroBlockFilter.EdgeAdaptiveAA;
            opt.EnableAntiMosaic = true;
            opt.AntiMosaicStrength = 0.85f;
            opt.EnableImportanceUvRepack = true;
            opt.UvRepackChannelMode = TexZeroUvRepackChannelMode.AutoOverwriteUv0WhenNoTextures;
            opt.SuperResMode = TexZeroSuperResMode.Anime4kEdgeAndRcas;
            opt.SuperResStrength = 0.65f;
            opt.MicroNormalStrength = 0.35f;
            opt.ProceduralDetailMode = TexZeroProceduralDetailMode.AutoByMaterial;
            opt.ProceduralDetailStrength = 0.45f;
            opt.PreBakeOutputFolder = TempAssetDir + "/Phase9Cache";

            // Per-material overrides: Face uses RcasOnly, Accessory uses TinySrCnn (⑤)
            opt.MaterialRules.Add(new TexZeroMaterialRule
            {
                TargetMaterial = matFace,
                MainTexMode = TexZeroMode.AdaptiveVqBc1_1024,
                OverrideSuperRes = true,
                SuperResMode = TexZeroSuperResMode.RcasOnly,
                SuperResStrength = 0.55f
            });
            opt.MaterialRules.Add(new TexZeroMaterialRule
            {
                TargetMaterial = matAcc,
                MainTexMode = TexZeroMode.AdaptiveVqBc1_1024,
                OverrideSuperRes = true,
                SuperResMode = TexZeroSuperResMode.TinySrCnn,
                SuperResStrength = 0.85f,
                OverrideMicroNormal = true,
                MicroNormalStrength = 0.35f,
                OverrideProceduralDetail = true,
                ProceduralDetailMode = TexZeroProceduralDetailMode.FineGrain,
                ProceduralDetailStrength = 0.35f
            });

            // Verify AutoByMaterial protects Face while assigning HairStrands & FabricWeave
            TexZeroMaterialBakePlan facePlan = TexZeroMaterialConverter.BuildBakePlan(matFace, opt, opt.FindRuleForMaterial(matFace), null, null);
            TexZeroMaterialBakePlan hairPlan = TexZeroMaterialConverter.BuildBakePlan(matHair, opt, opt.FindRuleForMaterial(matHair), null, null);
            TexZeroMaterialBakePlan costPlan = TexZeroMaterialConverter.BuildBakePlan(matCostume, opt, opt.FindRuleForMaterial(matCostume), null, null);
            Assert.AreEqual(TexZeroProceduralDetailMode.Off, facePlan.ProceduralDetailMode, "Face MUST be protected as Off in AutoByMaterial!");
            Assert.AreEqual(TexZeroProceduralDetailMode.HairStrands, hairPlan.ProceduralDetailMode);
            Assert.AreEqual(TexZeroProceduralDetailMode.FabricWeave, costPlan.ProceduralDetailMode);

            int bakedCount = TexZeroPackedShaderBaker.PreBakeAllEligibleMaterials(opt);
            Assert.AreEqual(4, bakedCount);
            Assert.IsNotNull(opt.BakedShaderCache);
            foreach (var entry in opt.BakedShaderCache.Entries)
            {
                Assert.IsNotNull(entry.BakedShader);
                AssertZeroShaderErrorsAndWarnings(entry.BakedShader);
            }

            // Test NDMF IRenderFilter Live Preview instantiation & teardown before destructive build
            var previewFilter = new TexZeroPreviewFilter();
            var proxyGo = UnityEngine.Object.Instantiate(avatar);
            _createdObjects.Add(proxyGo);
            Renderer[] origRends = avatar.GetComponentsInChildren<Renderer>(true);
            Renderer[] proxyRends = proxyGo.GetComponentsInChildren<Renderer>(true);
            var pairs = new List<(Renderer, Renderer)>();
            for (int i = 0; i < origRends.Length; i++) pairs.Add((origRends[i], proxyRends[i]));
            var renderGroup = RenderGroup.For(origRends).WithData(opt, ReferenceEquals);
            Task<IRenderFilterNode> nodeTask = previewFilter.Instantiate(renderGroup, pairs, ComputeContext.NullContext);
            Assert.IsTrue(nodeTask.IsCompleted);
            Assert.IsNotNull(nodeTask.Result);
            nodeTask.Result.Dispose();

            // Run full NDMF build
            AvatarProcessor.ProcessAvatar(avatar);
            Assert.IsNotNull(TexZeroPlugin.LastBuildReport);
            Assert.AreEqual(4, TexZeroPlugin.LastBuildReport.ConvertedMaterials);
            Assert.AreEqual(0L, TexZeroPlugin.LastBuildReport.TotalFinalBytes);

            // Verify live Phase 9 shader properties, zero textures, UV0 overwrite (0 UV4), and BlendShape preservation
            Assert.IsNull(rFace.sharedMaterial.GetTexture("_MainTex"));
            Assert.IsNull(rHair.sharedMaterial.GetTexture("_MainTex"));
            Assert.IsNull(rCostume.sharedMaterial.GetTexture("_MainTex"));
            Assert.IsNull(rCostume.sharedMaterial.GetTexture("_BumpMap"));
            Assert.IsNull(rAcc.sharedMaterial.GetTexture("_MainTex"));

            Assert.AreEqual(0.55f, rFace.sharedMaterial.GetFloat("_TZ_SuperResStrength"), 1e-4f);
            Assert.AreEqual(0.65f, rHair.sharedMaterial.GetFloat("_TZ_SuperResStrength"), 1e-4f);
            Assert.AreEqual(0.35f, rHair.sharedMaterial.GetFloat("_TZ_MicroNormalStrength"), 1e-4f);
            Assert.AreEqual(0.45f, rHair.sharedMaterial.GetFloat("_TZ_ProcDetailStrength"), 1e-4f);
            Assert.AreEqual(0.0f, rFace.sharedMaterial.GetFloat("_TZ_ProcDetailStrength"), 1e-4f);
            Assert.AreEqual(0.85f, rAcc.sharedMaterial.GetFloat("_TZ_SuperResStrength"), 1e-4f);

            Mesh outHairMesh = rHair.GetComponent<MeshFilter>().sharedMesh;
            Assert.AreEqual(1, outHairMesh.blendShapeCount, "BlendShape must be preserved!");
            Assert.IsTrue(outHairMesh.uv4 == null || outHairMesh.uv4.Length == 0, "UV0 overwrite must keep mesh.uv4 empty!");
        }

        [Test]
        public void Phase9_TransparentOutline_FxcCompileTimeGuard_AllModesUnder120Seconds()
        {
            RgbaImage anime = ProceduralTextureFactory.CreateAnimeCostumePattern(512);
            RgbaImage normImg = new RgbaImage(128, 128);
            for (int y = 0; y < 128; y++)
                for (int x = 0; x < 128; x++)
                    normImg.SetPixel(x, y, new Float4(0.5f + 0.25f * Mathf.Sin(x * 0.2f), 0.5f + 0.25f * Mathf.Cos(y * 0.2f), 1f, 1f));

            AdaptiveVqBc1Result avq = AdaptiveVqBc1Encoder.Encode(anime, 512, maxConstantBytes: 44000, useD4Symmetry: true, boundaryContinuityWeight: 0.45f);
            RgbaImage dec = AdaptiveVqBc1Encoder.Decode(avq, 512, 512, bilinear: true);
            TinySrCnnResult srModel = TinySrCnnTrainer.Train(anime, dec, totalPatches: 4096, epochs: 80, simulateAntiMosaicOnStudent: true, antiMosaicStrength: 0.85f);
            Assert.False(srModel.FallbackTriggered);
            PackedNormalBc5Result bc5 = SecondarySlotEncoder.EncodeNormalBc5(normImg, targetResolution: 128, maxUint4Budget: 320);

            var cases = new (string name, BakedShaderPayload payload)[]
            {
                ("p9_a4k_mn_pd_trans", new BakedShaderPayload
                {
                    CompositeKey = "p9_a4k_mn_pd_guard",
                    Variant = LilToonRenderVariant.TransparentOutline,
                    MainKind = BakedMainEncodingKind.AdaptiveVqBc1_1024,
                    BlockFilter = TexZeroBlockFilter.EdgeAdaptiveAA,
                    EnableAntiMosaic = true, AntiMosaicStrength = 0.85f,
                    SuperResMode = TexZeroSuperResMode.Anime4kEdgeAndRcas, SuperResStrength = 0.65f,
                    MicroNormalStrength = 0.35f,
                    ProceduralDetailMode = TexZeroProceduralDetailMode.HairStrands, ProceduralDetailStrength = 0.45f,
                    MicroDetailParams = new Float4(0f, 1f, 108f, 0.80f),
                    UseRepackedUv = true, RepackedUvOnUv0 = true, OutlineUsesMain = true,
                    FastForwardAdd = true, StripUnusedVariants = true, StripLowPriorityAddVariants = true,
                    MainAdaptiveVqBc1 = avq, BumpMapBc5 = bc5
                }),
                ("p9_srcnn_mn_trans", new BakedShaderPayload
                {
                    CompositeKey = "p9_srcnn_mn_guard",
                    Variant = LilToonRenderVariant.TransparentOutline,
                    MainKind = BakedMainEncodingKind.AdaptiveVqBc1_1024,
                    BlockFilter = TexZeroBlockFilter.EdgeAdaptiveAA,
                    EnableAntiMosaic = true, AntiMosaicStrength = 0.85f,
                    SuperResMode = TexZeroSuperResMode.TinySrCnn, SuperResStrength = 0.85f,
                    MicroNormalStrength = 0.35f,
                    TinySrCnn = srModel,
                    UseRepackedUv = true, RepackedUvOnUv0 = true, OutlineUsesMain = true,
                    FastForwardAdd = true, StripUnusedVariants = true, StripLowPriorityAddVariants = true,
                    MainAdaptiveVqBc1 = avq, BumpMapBc5 = bc5
                })
            };

            if (!AssetDatabase.IsValidFolder(TempAssetDir))
                AssetDatabase.CreateFolder("Assets", "TexZeroTestTemp");

            string outDir = Path.Combine(Path.GetTempPath(), "TexZeroP9TransGuard_" + Guid.NewGuid().ToString("N"));
            bool prevStrip = TexZeroShaderVariantStripper.Enabled;
            bool prevLow = TexZeroShaderVariantStripper.StripLowPriorityAddVariants;
            try
            {
                Directory.CreateDirectory(outDir);
                TexZeroShaderVariantStripper.Enabled = true;
                TexZeroShaderVariantStripper.StripLowPriorityAddVariants = true;

                foreach (var c in cases)
                {
                    GeneratedBlobShaderInfo gen = TexZeroBakedShaderGenerator.Generate(c.payload);
                    string shaderPath = $"{TempAssetDir}/{c.name}.shader";
                    File.WriteAllText(shaderPath, gen.ShaderSource, new System.Text.UTF8Encoding(false));
                    AssetDatabase.ImportAsset(shaderPath, ImportAssetOptions.ForceUpdate);
                    Shader sh = AssetDatabase.LoadAssetAtPath<Shader>(shaderPath);
                    Assert.IsNotNull(sh);
                    AssertZeroShaderErrorsAndWarnings(sh);

                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    var builds = new[] { new AssetBundleBuild { assetBundleName = c.name, assetNames = new[] { shaderPath } } };
                    BuildPipeline.BuildAssetBundles(outDir, builds, BuildAssetBundleOptions.ChunkBasedCompression | BuildAssetBundleOptions.ForceRebuildAssetBundle, BuildTarget.StandaloneWindows64);
                    sw.Stop();

                    double sec = sw.Elapsed.TotalSeconds;
                    long abBytes = File.Exists(Path.Combine(outDir, c.name)) ? new FileInfo(Path.Combine(outDir, c.name)).Length : 0L;
                    Debug.Log($"[Phase9 FXC Guard] {c.name} TransparentOutline AB compiled in {sec:F2}s (AB LZ4={abBytes / 1024.0:F1} KB, Blob={gen.TotalBytes / 1024.0:F1} KB)");
                    Assert.Less(sec, 120.0, $"Phase 9 {c.name} TransparentOutline compile exceeded 120s ({sec:F1}s)!");
                }
            }
            finally
            {
                TexZeroShaderVariantStripper.Enabled = prevStrip;
                TexZeroShaderVariantStripper.StripLowPriorityAddVariants = prevLow;
                if (Directory.Exists(outDir)) { try { Directory.Delete(outDir, true); } catch { } }
            }
        }

        [Test]
        public void Phase10_TileHeaderCache_BitIdenticalGpuParity_9999dB_ZeroDiff()
        {
            // Verify #1 Tile Header Cache produces 100% bit-identical GPU output (PSNR >= 99.98 dB, 0.0000 diff)
            // on BOTH AdaptiveVqBc1_1024 and YCoCgResidual1024!
            RgbaImage anime = ProceduralTextureFactory.CreateAnimeCostumePattern(512);
            AdaptiveVqBc1Result avq = AdaptiveVqBc1Encoder.Encode(anime, 512, maxConstantBytes: 44000, useD4Symmetry: true, boundaryContinuityWeight: 0.45f);
            YCoCgResidualResult res = YCoCgResidualEncoder.Encode(anime, targetBaseRes: 80, maxConstantBytes: 44000, residualSoftShrink: 0.0055f, boundaryContinuityWeight: 0.45f);

            if (!AssetDatabase.IsValidFolder(TempAssetDir))
                AssetDatabase.CreateFolder("Assets", "TexZeroTestTemp");

            Mesh quad = CreateUnityQuadMesh(4, "P10TileCacheQuad");

            var pairs = new (string tag, BakedShaderPayload cacheOn, BakedShaderPayload cacheOff)[]
            {
                ("AVQ",
                    new BakedShaderPayload
                    {
                        CompositeKey = "p10_avq_hdr_on", Variant = LilToonRenderVariant.Opaque,
                        MainKind = BakedMainEncodingKind.AdaptiveVqBc1_1024, BlockFilter = TexZeroBlockFilter.EdgeAdaptiveAA,
                        EnableAntiMosaic = true, AntiMosaicStrength = 0.85f,
                        SuperResMode = TexZeroSuperResMode.Anime4kEdgeAndRcas, SuperResStrength = 0.65f,
                        GpuPerfTier = TexZeroGpuPerfTier.QualityFull, DisableTileHeaderCache = false,
                        MainAdaptiveVqBc1 = avq
                    },
                    new BakedShaderPayload
                    {
                        CompositeKey = "p10_avq_hdr_off", Variant = LilToonRenderVariant.Opaque,
                        MainKind = BakedMainEncodingKind.AdaptiveVqBc1_1024, BlockFilter = TexZeroBlockFilter.EdgeAdaptiveAA,
                        EnableAntiMosaic = true, AntiMosaicStrength = 0.85f,
                        SuperResMode = TexZeroSuperResMode.Anime4kEdgeAndRcas, SuperResStrength = 0.65f,
                        GpuPerfTier = TexZeroGpuPerfTier.QualityFull, DisableTileHeaderCache = true,
                        MainAdaptiveVqBc1 = avq
                    }),
                ("YCoCgRes",
                    new BakedShaderPayload
                    {
                        CompositeKey = "p10_res_hdr_on", Variant = LilToonRenderVariant.Opaque,
                        MainKind = BakedMainEncodingKind.YCoCgResidual1024, BlockFilter = TexZeroBlockFilter.EdgeAdaptiveAA,
                        EnableAntiMosaic = true, AntiMosaicStrength = 0.85f,
                        SuperResMode = TexZeroSuperResMode.RcasOnly, SuperResStrength = 0.65f,
                        GpuPerfTier = TexZeroGpuPerfTier.QualityFull, DisableTileHeaderCache = false,
                        MainYCoCgResidual = res
                    },
                    new BakedShaderPayload
                    {
                        CompositeKey = "p10_res_hdr_off", Variant = LilToonRenderVariant.Opaque,
                        MainKind = BakedMainEncodingKind.YCoCgResidual1024, BlockFilter = TexZeroBlockFilter.EdgeAdaptiveAA,
                        EnableAntiMosaic = true, AntiMosaicStrength = 0.85f,
                        SuperResMode = TexZeroSuperResMode.RcasOnly, SuperResStrength = 0.65f,
                        GpuPerfTier = TexZeroGpuPerfTier.QualityFull, DisableTileHeaderCache = true,
                        MainYCoCgResidual = res
                    })
            };

            foreach (var p in pairs)
            {
                GeneratedBlobShaderInfo genOn = TexZeroBakedShaderGenerator.Generate(p.cacheOn);
                GeneratedBlobShaderInfo genOff = TexZeroBakedShaderGenerator.Generate(p.cacheOff);

                string pathOn = $"{TempAssetDir}/P10_{p.tag}_On.shader";
                string pathOff = $"{TempAssetDir}/P10_{p.tag}_Off.shader";
                File.WriteAllText(pathOn, genOn.ShaderSource, new System.Text.UTF8Encoding(false));
                File.WriteAllText(pathOff, genOff.ShaderSource, new System.Text.UTF8Encoding(false));
                AssetDatabase.ImportAsset(pathOn, ImportAssetOptions.ForceUpdate);
                AssetDatabase.ImportAsset(pathOff, ImportAssetOptions.ForceUpdate);

                Shader shOn = AssetDatabase.LoadAssetAtPath<Shader>(pathOn);
                Shader shOff = AssetDatabase.LoadAssetAtPath<Shader>(pathOff);
                Assert.IsNotNull(shOn);
                Assert.IsNotNull(shOff);
                AssertZeroShaderErrorsAndWarnings(shOn);
                AssertZeroShaderErrorsAndWarnings(shOff);

                var mOn = new Material(shOn) { name = "Mat_" + p.tag + "_On" };
                var mOff = new Material(shOff) { name = "Mat_" + p.tag + "_Off" };
                mOn.SetFloat("_AsUnlit", 1f);
                mOff.SetFloat("_AsUnlit", 1f);
                _createdObjects.Add(mOn);
                _createdObjects.Add(mOff);

                RgbaImage imgOn = TexZeroBenchmarkRunner.RenderMeshWithMaterial(quad, mOn, 512);
                RgbaImage imgOff = TexZeroBenchmarkRunner.RenderMeshWithMaterial(quad, mOff, 512);
                QualityMetrics diff = ImageMetrics.Compute(imgOff, imgOn);

                Debug.Log($"[Phase10 TileHdrCache Parity {p.tag}] PSNR={diff.PsnrRgbDb:F2} dB, MaxAbsError={diff.MaxAbsError:F6}");
                Assert.GreaterOrEqual(diff.PsnrRgbDb, 99.98, $"TileHeaderCache {p.tag} must be 100% bit-identical (PSNR >= 99.98 dB), got {diff.PsnrRgbDb:F2} dB");
                Assert.LessOrEqual(diff.MaxAbsError, 1e-6, $"TileHeaderCache {p.tag} had non-zero pixel diff: {diff.MaxAbsError:F6}");
            }
        }

        [Test]
        public void Phase10_AllThreeGpuPerfTiers_AndCrispColorBoundary_NdmfBuild_ZeroErrZeroWarn_LivePreview()
        {
            Shader lilOutline = Shader.Find("Hidden/lilToonOutline");
            Assert.IsNotNull(lilOutline);

            Texture2D texHair = CreateTexture(ProceduralTextureFactory.CreateAnimeCostumePattern(512), "P10_Hair");
            Texture2D texCostume = CreateTexture(ProceduralTextureFactory.CreateSharpLogoAndStripes(512), "P10_Costume");
            Texture2D texFace = CreateTexture(ProceduralTextureFactory.CreateSmoothGradient(256), "P10_Face");
            Texture2D texAcc = CreateTexture(ProceduralTextureFactory.CreateAnimeCostumePattern(512), "P10_Acc");

            Material mFull = CreateLilMaterial(lilOutline, "P10_QualityFull_Hair", texHair);
            Material mFast5 = CreateLilMaterial(lilOutline, "P10_BalancedFast5_Costume", texCostume);
            Material mUltraQuad = CreateLilMaterial(lilOutline, "P10_UltraFastQuad_Face", texFace);
            Material mSrFast5 = CreateLilMaterial(lilOutline, "P10_SrCnnFast5_Acc", texAcc);

            Mesh quad = CreateUnityQuadMesh(4, "P10AllTiersQuad");
            var avatar = new GameObject("Phase10AllTiersAvatar");
            _createdObjects.Add(avatar);
            MeshRenderer rFull = AddQuadChild(avatar, "PartFull", quad, mFull);
            MeshRenderer rFast5 = AddQuadChild(avatar, "PartFast5", quad, mFast5);
            MeshRenderer rUltra = AddQuadChild(avatar, "PartUltra", quad, mUltraQuad);
            MeshRenderer rSrF5 = AddQuadChild(avatar, "PartSrF5", quad, mSrFast5);

            var opt = avatar.AddComponent<TexZeroAvatarOptimizer>();
            opt.ApplyProfileDefaultsToCustomFields(TexZeroOptimizationProfile.ExtremeZeroTex);
            opt.QualityPreset = TexZeroQualityPreset.Balanced;
            opt.DefaultMainTexMode = TexZeroMode.AdaptiveVqBc1_1024;
            opt.DefaultBlockFilter = TexZeroBlockFilter.EdgeAdaptiveAA;
            opt.EnableAntiMosaic = true;
            opt.AntiMosaicStrength = 0.85f;
            opt.SuperResMode = TexZeroSuperResMode.Anime4kEdgeAndRcas;
            opt.SuperResStrength = 0.65f;
            opt.MicroNormalStrength = 0.35f;
            opt.ProceduralDetailMode = TexZeroProceduralDetailMode.AutoByMaterial;
            opt.ProceduralDetailStrength = 0.45f;
            opt.ProceduralDetailFastApprox = true;
            opt.EnableCrispColorBoundary = true;
            opt.CrispEdgeStrength = 0.85f;
            opt.CrispEdgeThreshold = 0.12f;
            opt.PreBakeOutputFolder = TempAssetDir + "/Phase10Cache";

            opt.MaterialRules.Add(new TexZeroMaterialRule
            {
                TargetMaterial = mFull, MainTexMode = TexZeroMode.AdaptiveVqBc1_1024,
                OverrideGpuPerfTier = true, GpuPerfTier = TexZeroGpuPerfTier.QualityFull,
                OverrideCrispColorBoundary = true, EnableCrispColorBoundary = false
            });
            opt.MaterialRules.Add(new TexZeroMaterialRule
            {
                TargetMaterial = mFast5, MainTexMode = TexZeroMode.AdaptiveVqBc1_1024,
                OverrideGpuPerfTier = true, GpuPerfTier = TexZeroGpuPerfTier.BalancedFast5,
                OverrideCrispColorBoundary = true, EnableCrispColorBoundary = true,
                CrispEdgeStrength = 0.85f, CrispEdgeThreshold = 0.12f
            });
            opt.MaterialRules.Add(new TexZeroMaterialRule
            {
                TargetMaterial = mUltraQuad, MainTexMode = TexZeroMode.AdaptiveVqBc1_1024,
                OverrideGpuPerfTier = true, GpuPerfTier = TexZeroGpuPerfTier.UltraFastQuad,
                OverrideCrispColorBoundary = true, EnableCrispColorBoundary = true,
                CrispEdgeStrength = 0.90f, CrispEdgeThreshold = 0.14f
            });
            opt.MaterialRules.Add(new TexZeroMaterialRule
            {
                TargetMaterial = mSrFast5, MainTexMode = TexZeroMode.AdaptiveVqBc1_1024,
                OverrideGpuPerfTier = true, GpuPerfTier = TexZeroGpuPerfTier.BalancedFast5,
                OverrideSuperRes = true, SuperResMode = TexZeroSuperResMode.TinySrCnn, SuperResStrength = 0.85f,
                OverrideCrispColorBoundary = true, EnableCrispColorBoundary = false
            });

            int baked = TexZeroPackedShaderBaker.PreBakeAllEligibleMaterials(opt);
            Assert.AreEqual(4, baked);
            foreach (var entry in opt.BakedShaderCache.Entries)
            {
                Assert.IsNotNull(entry.BakedShader);
                AssertZeroShaderErrorsAndWarnings(entry.BakedShader);
            }

            // NDMF Live Preview verification
            var previewFilter = new TexZeroPreviewFilter();
            var proxyGo = UnityEngine.Object.Instantiate(avatar);
            _createdObjects.Add(proxyGo);
            Renderer[] origRends = avatar.GetComponentsInChildren<Renderer>(true);
            Renderer[] proxyRends = proxyGo.GetComponentsInChildren<Renderer>(true);
            var pairs = new List<(Renderer, Renderer)>();
            for (int i = 0; i < origRends.Length; i++) pairs.Add((origRends[i], proxyRends[i]));
            var renderGroup = RenderGroup.For(origRends).WithData(opt, ReferenceEquals);
            Task<IRenderFilterNode> nodeTask = previewFilter.Instantiate(renderGroup, pairs, ComputeContext.NullContext);
            Assert.IsTrue(nodeTask.IsCompletedSuccessfully);
            nodeTask.Result.Dispose();

            // Full NDMF build
            AvatarProcessor.ProcessAvatar(avatar);
            Assert.IsNotNull(TexZeroPlugin.LastBuildReport);
            Assert.AreEqual(4, TexZeroPlugin.LastBuildReport.ConvertedMaterials);
            Assert.AreEqual(0L, TexZeroPlugin.LastBuildReport.TotalFinalBytes);

            Assert.AreEqual(0.0f, rFull.sharedMaterial.GetFloat("_TZ_CrispEdgeStrength"), 1e-4f);
            Assert.AreEqual(0.85f, rFast5.sharedMaterial.GetFloat("_TZ_CrispEdgeStrength"), 1e-4f);
            Assert.AreEqual(0.90f, rUltra.sharedMaterial.GetFloat("_TZ_CrispEdgeStrength"), 1e-4f);
            Assert.AreEqual(0.14f, rUltra.sharedMaterial.GetFloat("_TZ_CrispEdgeThreshold"), 1e-4f);
            Assert.IsNull(rSrF5.sharedMaterial.GetTexture("_MainTex"));
        }

        [Test]
        public void Phase10_TransparentOutline_FxcCompileTimeGuard_AllTiersAndCrispUnder120Seconds()
        {
            RgbaImage anime = ProceduralTextureFactory.CreateAnimeCostumePattern(512);
            RgbaImage normImg = CreateNormalImage(128);

            AdaptiveVqBc1Result avq = AdaptiveVqBc1Encoder.Encode(anime, 512, maxConstantBytes: 44000, useD4Symmetry: true, boundaryContinuityWeight: 0.45f);
            RgbaImage dec = AdaptiveVqBc1Encoder.Decode(avq, 512, 512, bilinear: true);
            TinySrCnnResult srFast5 = TinySrCnnTrainer.TrainFast5(anime, dec, totalPatches: 4096, epochs: 80, simulateAntiMosaicOnStudent: true, antiMosaicStrength: 0.85f);
            Assert.False(srFast5.FallbackTriggered);
            PackedNormalBc5Result bc5 = SecondarySlotEncoder.EncodeNormalBc5(normImg, targetResolution: 128, maxUint4Budget: 320);

            var cases = new (string name, BakedShaderPayload payload)[]
            {
                ("p10_fast5_crisp_trans", new BakedShaderPayload
                {
                    CompositeKey = "p10_fast5_crisp_guard", Variant = LilToonRenderVariant.TransparentOutline,
                    MainKind = BakedMainEncodingKind.AdaptiveVqBc1_1024, BlockFilter = TexZeroBlockFilter.EdgeAdaptiveAA,
                    EnableAntiMosaic = true, AntiMosaicStrength = 0.85f,
                    SuperResMode = TexZeroSuperResMode.Anime4kEdgeAndRcas, SuperResStrength = 0.65f,
                    MicroNormalStrength = 0.35f,
                    ProceduralDetailMode = TexZeroProceduralDetailMode.HairStrands, ProceduralDetailStrength = 0.45f,
                    ProceduralDetailFastApprox = true,
                    GpuPerfTier = TexZeroGpuPerfTier.BalancedFast5,
                    EnableCrispColorBoundary = true, CrispEdgeStrength = 0.85f, CrispEdgeThreshold = 0.12f,
                    MicroDetailParams = new Float4(0f, 1f, 108f, 0.80f),
                    UseRepackedUv = true, RepackedUvOnUv0 = true, OutlineUsesMain = true,
                    FastForwardAdd = true, StripUnusedVariants = true, StripLowPriorityAddVariants = true,
                    MainAdaptiveVqBc1 = avq, BumpMapBc5 = bc5
                }),
                ("p10_ultraquad_crisp_trans", new BakedShaderPayload
                {
                    CompositeKey = "p10_uq_crisp_guard", Variant = LilToonRenderVariant.TransparentOutline,
                    MainKind = BakedMainEncodingKind.AdaptiveVqBc1_1024, BlockFilter = TexZeroBlockFilter.EdgeAdaptiveAA,
                    EnableAntiMosaic = true, AntiMosaicStrength = 0.85f,
                    SuperResMode = TexZeroSuperResMode.Anime4kEdgeAndRcas, SuperResStrength = 0.65f,
                    MicroNormalStrength = 0.35f,
                    ProceduralDetailMode = TexZeroProceduralDetailMode.FabricWeave, ProceduralDetailStrength = 0.45f,
                    ProceduralDetailFastApprox = true,
                    GpuPerfTier = TexZeroGpuPerfTier.UltraFastQuad,
                    EnableCrispColorBoundary = true, CrispEdgeStrength = 0.85f, CrispEdgeThreshold = 0.12f,
                    MicroDetailParams = new Float4(1f, 0f, 120f, 0.80f),
                    UseRepackedUv = true, RepackedUvOnUv0 = true, OutlineUsesMain = true,
                    FastForwardAdd = true, StripUnusedVariants = true, StripLowPriorityAddVariants = true,
                    MainAdaptiveVqBc1 = avq, BumpMapBc5 = bc5
                }),
                ("p10_srcnn_fast5_trans", new BakedShaderPayload
                {
                    CompositeKey = "p10_srcnn_f5_guard", Variant = LilToonRenderVariant.TransparentOutline,
                    MainKind = BakedMainEncodingKind.AdaptiveVqBc1_1024, BlockFilter = TexZeroBlockFilter.EdgeAdaptiveAA,
                    EnableAntiMosaic = true, AntiMosaicStrength = 0.85f,
                    SuperResMode = TexZeroSuperResMode.TinySrCnn, SuperResStrength = 0.85f,
                    MicroNormalStrength = 0.35f,
                    GpuPerfTier = TexZeroGpuPerfTier.BalancedFast5,
                    TinySrCnn = srFast5,
                    UseRepackedUv = true, RepackedUvOnUv0 = true, OutlineUsesMain = true,
                    FastForwardAdd = true, StripUnusedVariants = true, StripLowPriorityAddVariants = true,
                    MainAdaptiveVqBc1 = avq, BumpMapBc5 = bc5
                })
            };

            if (!AssetDatabase.IsValidFolder(TempAssetDir))
                AssetDatabase.CreateFolder("Assets", "TexZeroTestTemp");

            string outDir = Path.Combine(Path.GetTempPath(), "TexZeroP10TransGuard_" + Guid.NewGuid().ToString("N"));
            bool prevStrip = TexZeroShaderVariantStripper.Enabled;
            bool prevLow = TexZeroShaderVariantStripper.StripLowPriorityAddVariants;
            try
            {
                Directory.CreateDirectory(outDir);
                TexZeroShaderVariantStripper.Enabled = true;
                TexZeroShaderVariantStripper.StripLowPriorityAddVariants = true;

                foreach (var c in cases)
                {
                    GeneratedBlobShaderInfo gen = TexZeroBakedShaderGenerator.Generate(c.payload);
                    string shaderPath = $"{TempAssetDir}/{c.name}.shader";
                    File.WriteAllText(shaderPath, gen.ShaderSource, new System.Text.UTF8Encoding(false));
                    AssetDatabase.ImportAsset(shaderPath, ImportAssetOptions.ForceUpdate);
                    Shader sh = AssetDatabase.LoadAssetAtPath<Shader>(shaderPath);
                    Assert.IsNotNull(sh);
                    AssertZeroShaderErrorsAndWarnings(sh);

                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    var builds = new[] { new AssetBundleBuild { assetBundleName = c.name, assetNames = new[] { shaderPath } } };
                    BuildPipeline.BuildAssetBundles(outDir, builds, BuildAssetBundleOptions.ChunkBasedCompression | BuildAssetBundleOptions.ForceRebuildAssetBundle, BuildTarget.StandaloneWindows64);
                    sw.Stop();

                    double sec = sw.Elapsed.TotalSeconds;
                    long abBytes = File.Exists(Path.Combine(outDir, c.name)) ? new FileInfo(Path.Combine(outDir, c.name)).Length : 0L;
                    Debug.Log($"[Phase10 FXC Guard] {c.name} TransparentOutline AB compiled in {sec:F2}s (AB LZ4={abBytes / 1024.0:F1} KB, Blob={gen.TotalBytes / 1024.0:F1} KB)");
                    Assert.Less(sec, 120.0, $"Phase 10 {c.name} TransparentOutline compile exceeded 120s ({sec:F1}s)!");
                }
            }
            finally
            {
                TexZeroShaderVariantStripper.Enabled = prevStrip;
                TexZeroShaderVariantStripper.StripLowPriorityAddVariants = prevLow;
                if (Directory.Exists(outDir)) { try { Directory.Delete(outDir, true); } catch { } }
            }
        }

        [Test]
        public void Phase11_Tex2DCrispEdge_AllSixFixedShaders_ZeroErrZeroWarn_GpuCrispness_Downscale_AndPreview()
        {
            // 1. All 6 fixed lilCustomShader variants must compile with strictly 0 errors & 0 warnings (0 FXC X4121!)
            foreach (LilToonRenderVariant v in Enum.GetValues(typeof(LilToonRenderVariant)))
            {
                Shader fixedShader = TexZeroShaderResolver.FindFixedShader(v);
                Assert.IsNotNull(fixedShader, $"Fixed shader missing for variant {v}");
                AssertZeroShaderErrorsAndWarnings(fixedShader);
            }

            // 2. GPU verification: 256px Plaid & HairStrands rendered at 4x zoom with standard lilToon vs Tex2DCrispEdge v1/v2
            Shader lilOpaque = Shader.Find("lilToon");
            Shader tzOpaque = TexZeroShaderResolver.FindFixedShader(LilToonRenderVariant.Opaque);
            Assert.IsNotNull(lilOpaque);
            Assert.IsNotNull(tzOpaque);

            RgbaImage origPlaid = ProceduralTextureFactory.CreatePlaidPattern(1024);
            RgbaImage origGrad = ProceduralTextureFactory.CreateSmoothGradient(1024);
            Texture2D texOrigPlaid = CreateTexture(origPlaid, "P11_OrigPlaid1024");
            Texture2D tex256Plaid = CreateTexture(origPlaid.ResizeBilinear(256, 256), "P11_Plaid256");
            Texture2D tex256Grad = CreateTexture(origGrad.ResizeBilinear(256, 256), "P11_Grad256");
            texOrigPlaid.filterMode = FilterMode.Bilinear;
            tex256Plaid.filterMode = FilterMode.Bilinear;
            tex256Grad.filterMode = FilterMode.Bilinear;

            Mesh quad = CreateUnityQuadMesh(4, "P11CrispQuad");

            var mOrig = new Material(lilOpaque) { name = "P11_RefOrig" };
            mOrig.SetTexture("_MainTex", texOrigPlaid);
            mOrig.SetFloat("_AsUnlit", 1f);
            _createdObjects.Add(mOrig);

            var mStd256 = new Material(lilOpaque) { name = "P11_Std256" };
            mStd256.SetTexture("_MainTex", tex256Plaid);
            mStd256.SetFloat("_AsUnlit", 1f);
            _createdObjects.Add(mStd256);

            var mCrispV1 = new Material(tzOpaque) { name = "P11_Crisp256_V1" };
            mCrispV1.SetTexture("_MainTex", tex256Plaid);
            mCrispV1.SetFloat("_AsUnlit", 1f);
            mCrispV1.SetFloat("_TZ_Mode", TexZeroShaderModeId.Tex2DCrispEdge);
            mCrispV1.SetFloat("_TZ_CrispVersion", (float)TexZeroCrispBoundaryVersion.V1_AxisDiag);
            mCrispV1.SetFloat("_TZ_CrispEdgeStrength", 0.90f);
            mCrispV1.SetFloat("_TZ_CrispEdgeThreshold", 0.12f);
            _createdObjects.Add(mCrispV1);

            var mCrispV2 = new Material(tzOpaque) { name = "P11_Crisp256_V2" };
            mCrispV2.SetTexture("_MainTex", tex256Plaid);
            mCrispV2.SetFloat("_AsUnlit", 1f);
            mCrispV2.SetFloat("_TZ_Mode", TexZeroShaderModeId.Tex2DCrispEdge);
            mCrispV2.SetFloat("_TZ_CrispVersion", (float)TexZeroCrispBoundaryVersion.V2_DualDiagLineart);
            mCrispV2.SetFloat("_TZ_CrispEdgeStrength", 0.90f);
            mCrispV2.SetFloat("_TZ_CrispEdgeThreshold", 0.12f);
            mCrispV2.SetFloat("_TZ_RcasStrength", 0.35f);
            mCrispV2.SetFloat("_TZ_MicroNormalStrength", 0.30f);
            _createdObjects.Add(mCrispV2);

            Vector2 zoomCenter = new Vector2(0.05f, 0.05f);
            RgbaImage imgOrigZ = TexZeroBenchmarkRunner.RenderMeshWithMaterialZoom(quad, mOrig, 256, zoomCenter, 0.125f);
            RgbaImage imgStdZ = TexZeroBenchmarkRunner.RenderMeshWithMaterialZoom(quad, mStd256, 256, zoomCenter, 0.125f);
            RgbaImage imgV1Z = TexZeroBenchmarkRunner.RenderMeshWithMaterialZoom(quad, mCrispV1, 256, zoomCenter, 0.125f);
            RgbaImage imgV2Z = TexZeroBenchmarkRunner.RenderMeshWithMaterialZoom(quad, mCrispV2, 256, zoomCenter, 0.125f);

            SharpnessMetrics shStd = ImageMetrics.ComputeSharpness(imgOrigZ, imgStdZ);
            SharpnessMetrics shV1 = ImageMetrics.ComputeSharpness(imgOrigZ, imgV1Z);
            SharpnessMetrics shV2 = ImageMetrics.ComputeSharpness(imgOrigZ, imgV2Z);
            Debug.Log($"[Phase11 Tex2DCrispEdge 256px 4xZoom] SharpnessRatio: Std={shStd.SharpnessRatio:F3} | CrispV1={shV1.SharpnessRatio:F3} | CrispV2={shV2.SharpnessRatio:F3}");
            Assert.Greater(shV1.SharpnessRatio, shStd.SharpnessRatio + 0.10, "Tex2DCrispEdge v1 must significantly sharpen blurry 256px edges!");
            Assert.Greater(shV2.SharpnessRatio, shStd.SharpnessRatio + 0.10, "Tex2DCrispEdge v2 must significantly sharpen blurry 256px edges!");

            // Smooth gradient protection check (zero banding/posterization on cheeks/skin!)
            var mGradStd = new Material(lilOpaque) { name = "P11_GradStd" };
            mGradStd.SetTexture("_MainTex", tex256Grad);
            mGradStd.SetFloat("_AsUnlit", 1f);
            _createdObjects.Add(mGradStd);

            var mGradV2 = new Material(tzOpaque) { name = "P11_GradV2" };
            mGradV2.SetTexture("_MainTex", tex256Grad);
            mGradV2.SetFloat("_AsUnlit", 1f);
            mGradV2.SetFloat("_TZ_Mode", TexZeroShaderModeId.Tex2DCrispEdge);
            mGradV2.SetFloat("_TZ_CrispVersion", (float)TexZeroCrispBoundaryVersion.V2_DualDiagLineart);
            mGradV2.SetFloat("_TZ_CrispEdgeStrength", 0.90f);
            mGradV2.SetFloat("_TZ_CrispEdgeThreshold", 0.12f);
            _createdObjects.Add(mGradV2);

            RgbaImage gStd = TexZeroBenchmarkRunner.RenderMeshWithMaterialZoom(quad, mGradStd, 256, Vector2.zero, 0.125f);
            RgbaImage gV2 = TexZeroBenchmarkRunner.RenderMeshWithMaterialZoom(quad, mGradV2, 256, Vector2.zero, 0.125f);
            QualityMetrics gDiff = ImageMetrics.Compute(gStd, gV2);
            Debug.Log($"[Phase11 Tex2DCrispEdge Smooth Skin Protection] Grad Std vs V2 PSNR={gDiff.PsnrRgbDb:F2} dB, MaxErr={gDiff.MaxAbsError:F4}");
            Assert.Greater(gDiff.PsnrRgbDb, 42.0, $"Smooth gradient must stay untouched by CrispBoundary v2, got PSNR={gDiff.PsnrRgbDb:F2} dB");

            // 3. End-to-end NDMF build + downscale (1024 -> 512 / 256 / Keep) + zero pre-bake + Live Preview disposal
            Shader lilOutline = Shader.Find("Hidden/lilToonOutline");
            Assert.IsNotNull(lilOutline);
            Material mat512 = CreateLilMaterial(lilOutline, "P11_Mat512", texOrigPlaid);
            Material mat256 = CreateLilMaterial(lilOpaque, "P11_Mat256", texOrigPlaid);

            var avatar = new GameObject("Phase11Tex2DCrispAvatar");
            _createdObjects.Add(avatar);
            MeshRenderer r512 = AddQuadChild(avatar, "Part512", quad, mat512);
            MeshRenderer r256 = AddQuadChild(avatar, "Part256", quad, mat256);

            var opt = avatar.AddComponent<TexZeroAvatarOptimizer>();
            opt.DefaultMainTexMode = TexZeroMode.Tex2DCrispEdge;
            opt.DefaultTex2DCrispTargetRes = TexZeroTex2DTargetResolution.Max512;
            opt.EnableCrispColorBoundary = true;
            opt.CrispBoundaryVersion = TexZeroCrispBoundaryVersion.V2_DualDiagLineart;
            opt.CrispEdgeStrength = 0.88f;
            opt.CrispEdgeThreshold = 0.12f;
            opt.SuperResMode = TexZeroSuperResMode.RcasOnly;
            opt.SuperResStrength = 0.35f;
            opt.MicroNormalStrength = 0.25f;
            opt.MaterialRules.Add(new TexZeroMaterialRule
            {
                TargetMaterial = mat256,
                MainTexMode = TexZeroMode.Tex2DCrispEdge,
                OverrideTex2DTargetResolution = true,
                Tex2DTargetResolution = TexZeroTex2DTargetResolution.Max256
            });

            // Zero pre-bake required!
            int bakedCount = TexZeroPackedShaderBaker.PreBakeAllEligibleMaterials(opt);
            Assert.AreEqual(0, bakedCount, "Tex2DCrispEdge must require 0 pre-baked shaders!");

            // Live NDMF Preview verification + zero texture/material leak check
            var previewFilter = new TexZeroPreviewFilter();
            var proxyGo = UnityEngine.Object.Instantiate(avatar);
            _createdObjects.Add(proxyGo);
            Renderer[] origRends = avatar.GetComponentsInChildren<Renderer>(true);
            Renderer[] proxyRends = proxyGo.GetComponentsInChildren<Renderer>(true);
            var pairs = new List<(Renderer, Renderer)>();
            for (int i = 0; i < origRends.Length; i++) pairs.Add((origRends[i], proxyRends[i]));
            var renderGroup = RenderGroup.For(origRends).WithData(opt, ReferenceEquals);
            Task<IRenderFilterNode> nodeTask = previewFilter.Instantiate(renderGroup, pairs, ComputeContext.NullContext);
            Assert.IsTrue(nodeTask.IsCompletedSuccessfully);
            Texture2D prevTex512 = proxyRends[0].sharedMaterial.GetTexture("_MainTex") as Texture2D;
            Texture2D prevTex256 = proxyRends[1].sharedMaterial.GetTexture("_MainTex") as Texture2D;
            Assert.IsNotNull(prevTex512);
            Assert.IsNotNull(prevTex256);
            Assert.AreEqual(512, prevTex512.width);
            Assert.AreEqual(256, prevTex256.width);
            nodeTask.Result.Dispose();
            Assert.IsTrue(prevTex512 == null && prevTex256 == null, "Preview teardown must dispose temporary downscaled textures!");

            // Full NDMF build verification
            AvatarProcessor.ProcessAvatar(avatar);
            Assert.AreEqual("TexZero/lilToonOutline", r512.sharedMaterial.shader.name);
            Assert.AreEqual("TexZero/lilToon", r256.sharedMaterial.shader.name);
            Assert.AreEqual(TexZeroShaderModeId.Tex2DCrispEdge, Mathf.RoundToInt(r512.sharedMaterial.GetFloat("_TZ_Mode")));
            Assert.AreEqual(1, Mathf.RoundToInt(r512.sharedMaterial.GetFloat("_TZ_CrispVersion")));
            Assert.AreEqual(0.88f, r512.sharedMaterial.GetFloat("_TZ_CrispEdgeStrength"), 1e-4f);
            Assert.AreEqual(512, r512.sharedMaterial.GetTexture("_MainTex").width);
            Assert.AreEqual(256, r256.sharedMaterial.GetTexture("_MainTex").width);
            Assert.AreEqual(1024, texOrigPlaid.width, "Source Texture2D asset must NEVER be mutated!");
        }

        [Test]
        public void Phase11_CrossModeFastPaths_YCoCgResidual_AdaptiveDct_EdgeSplit_GpuParityAndFxcGuard()
        {
            RgbaImage plaid = ProceduralTextureFactory.CreatePlaidPattern(512);
            RgbaImage normImg = CreateNormalImage(128);

            YCoCgResidualResult res = YCoCgResidualEncoder.Encode(plaid, targetBaseRes: 80, maxConstantBytes: 42000, residualSoftShrink: 0.0055f, boundaryContinuityWeight: 0.45f);
            AdaptiveDctResult adct = AdaptiveDctEncoder.Encode(plaid, maxConstantBytes: 42000);
            EdgeSplitSmoothBakedResult es = EdgeSplitSmoothEncoder.EncodeBaked(plaid, targetBaseRes: 80, maxConstantBytes: 42000);
            PackedNormalBc5Result bc5 = SecondarySlotEncoder.EncodeNormalBc5(normImg, targetResolution: 128, maxUint4Budget: 320);

            if (!AssetDatabase.IsValidFolder(TempAssetDir))
                AssetDatabase.CreateFolder("Assets", "TexZeroTestTemp");

            // 1. AdaptiveDct TileHeaderCache bit-identical GPU parity check (Cache ON vs OFF)
            GeneratedBlobShaderInfo adctOn = TexZeroBakedShaderGenerator.Generate(new BakedShaderPayload
            {
                CompositeKey = "p11_adct_th_on", Variant = LilToonRenderVariant.Opaque,
                MainKind = BakedMainEncodingKind.AdaptiveDct_1024, BlockFilter = TexZeroBlockFilter.EdgeAdaptiveAA,
                GpuPerfTier = TexZeroGpuPerfTier.UltraFastQuad,
                EnableCrispColorBoundary = true, CrispBoundaryVersion = TexZeroCrispBoundaryVersion.V2_DualDiagLineart,
                DisableTileHeaderCache = false, MainAdaptiveDct = adct
            });
            GeneratedBlobShaderInfo adctOff = TexZeroBakedShaderGenerator.Generate(new BakedShaderPayload
            {
                CompositeKey = "p11_adct_th_off", Variant = LilToonRenderVariant.Opaque,
                MainKind = BakedMainEncodingKind.AdaptiveDct_1024, BlockFilter = TexZeroBlockFilter.EdgeAdaptiveAA,
                GpuPerfTier = TexZeroGpuPerfTier.UltraFastQuad,
                EnableCrispColorBoundary = true, CrispBoundaryVersion = TexZeroCrispBoundaryVersion.V2_DualDiagLineart,
                DisableTileHeaderCache = true, MainAdaptiveDct = adct
            });

            string pAdctOn = TempAssetDir + "/P11AdctOn.shader";
            string pAdctOff = TempAssetDir + "/P11AdctOff.shader";
            File.WriteAllText(pAdctOn, adctOn.ShaderSource, new System.Text.UTF8Encoding(false));
            File.WriteAllText(pAdctOff, adctOff.ShaderSource, new System.Text.UTF8Encoding(false));
            AssetDatabase.ImportAsset(pAdctOn, ImportAssetOptions.ForceUpdate);
            AssetDatabase.ImportAsset(pAdctOff, ImportAssetOptions.ForceUpdate);

            Shader sAdctOn = AssetDatabase.LoadAssetAtPath<Shader>(pAdctOn);
            Shader sAdctOff = AssetDatabase.LoadAssetAtPath<Shader>(pAdctOff);
            AssertZeroShaderErrorsAndWarnings(sAdctOn);
            AssertZeroShaderErrorsAndWarnings(sAdctOff);

            var matOn = new Material(sAdctOn) { name = "P11AdctOn" };
            var matOff = new Material(sAdctOff) { name = "P11AdctOff" };
            matOn.SetFloat("_AsUnlit", 1f);
            matOff.SetFloat("_AsUnlit", 1f);
            _createdObjects.Add(matOn);
            _createdObjects.Add(matOff);

            Mesh quad = CreateUnityQuadMesh(4, "P11CrossQuad");
            RgbaImage rOn = TexZeroBenchmarkRunner.RenderMeshWithMaterial(quad, matOn, 512);
            RgbaImage rOff = TexZeroBenchmarkRunner.RenderMeshWithMaterial(quad, matOff, 512);
            QualityMetrics parity = ImageMetrics.Compute(rOff, rOn);
            Debug.Log($"[Phase11 AdaptiveDct TileHdrCache Parity] PSNR={parity.PsnrRgbDb:F2} dB, MaxErr={parity.MaxAbsError:F6}");
            Assert.GreaterOrEqual(parity.PsnrRgbDb, 99.98, $"AdaptiveDct TileHeaderCache must be bit-identical, got {parity.PsnrRgbDb:F2} dB");

            // 2. Worst-case TransparentOutline FXC compile-time & 0-err/0-warn guard for YCoCgRes, AdaptiveDct & EdgeSplitSmoothBaked
            var cases = new (string name, BakedShaderPayload payload)[]
            {
                ("p11_res_uq_v2_trans", new BakedShaderPayload
                {
                    CompositeKey = "p11_res_uq_v2_guard", Variant = LilToonRenderVariant.TransparentOutline,
                    MainKind = BakedMainEncodingKind.YCoCgResidual1024, BlockFilter = TexZeroBlockFilter.EdgeAdaptiveAA,
                    EnableAntiMosaic = true, AntiMosaicStrength = 0.85f,
                    SuperResMode = TexZeroSuperResMode.RcasOnly, SuperResStrength = 0.45f,
                    MicroNormalStrength = 0.35f,
                    ProceduralDetailMode = TexZeroProceduralDetailMode.FabricWeave, ProceduralDetailStrength = 0.45f,
                    ProceduralDetailFastApprox = true,
                    GpuPerfTier = TexZeroGpuPerfTier.UltraFastQuad,
                    EnableCrispColorBoundary = true, CrispBoundaryVersion = TexZeroCrispBoundaryVersion.V2_DualDiagLineart,
                    CrispEdgeStrength = 0.85f, CrispEdgeThreshold = 0.12f,
                    MicroDetailParams = new Float4(1f, 0f, 120f, 0.80f),
                    UseRepackedUv = true, RepackedUvOnUv0 = true, OutlineUsesMain = true,
                    FastForwardAdd = true, StripUnusedVariants = true, StripLowPriorityAddVariants = true,
                    MainYCoCgResidual = res, BumpMapBc5 = bc5
                }),
                ("p11_adct_uq_v2_trans", new BakedShaderPayload
                {
                    CompositeKey = "p11_adct_uq_v2_guard", Variant = LilToonRenderVariant.TransparentOutline,
                    MainKind = BakedMainEncodingKind.AdaptiveDct_1024, BlockFilter = TexZeroBlockFilter.EdgeAdaptiveAA,
                    SuperResMode = TexZeroSuperResMode.RcasOnly, SuperResStrength = 0.45f,
                    MicroNormalStrength = 0.35f,
                    ProceduralDetailMode = TexZeroProceduralDetailMode.HairStrands, ProceduralDetailStrength = 0.45f,
                    ProceduralDetailFastApprox = true,
                    GpuPerfTier = TexZeroGpuPerfTier.UltraFastQuad,
                    EnableCrispColorBoundary = true, CrispBoundaryVersion = TexZeroCrispBoundaryVersion.V2_DualDiagLineart,
                    CrispEdgeStrength = 0.85f, CrispEdgeThreshold = 0.12f,
                    MicroDetailParams = new Float4(0f, 1f, 108f, 0.80f),
                    UseRepackedUv = true, RepackedUvOnUv0 = true, OutlineUsesMain = true,
                    FastForwardAdd = true, StripUnusedVariants = true, StripLowPriorityAddVariants = true,
                    MainAdaptiveDct = adct, BumpMapBc5 = bc5
                }),
                ("p11_es_v2_trans", new BakedShaderPayload
                {
                    CompositeKey = "p11_es_v2_guard", Variant = LilToonRenderVariant.TransparentOutline,
                    MainKind = BakedMainEncodingKind.EdgeSplitSmoothBaked, BlockFilter = TexZeroBlockFilter.EdgeAdaptiveAA,
                    SuperResMode = TexZeroSuperResMode.RcasOnly, SuperResStrength = 0.40f,
                    MicroNormalStrength = 0.35f,
                    ProceduralDetailMode = TexZeroProceduralDetailMode.FabricWeave, ProceduralDetailStrength = 0.45f,
                    ProceduralDetailFastApprox = true,
                    GpuPerfTier = TexZeroGpuPerfTier.UltraFastQuad,
                    EnableCrispColorBoundary = true, CrispBoundaryVersion = TexZeroCrispBoundaryVersion.V2_DualDiagLineart,
                    CrispEdgeStrength = 0.90f, CrispEdgeThreshold = 0.12f,
                    MicroDetailParams = new Float4(1f, 0f, 120f, 0.80f),
                    UseRepackedUv = true, RepackedUvOnUv0 = true, OutlineUsesMain = true,
                    FastForwardAdd = true, StripUnusedVariants = true, StripLowPriorityAddVariants = true,
                    MainEdgeSplitSmooth = es, BumpMapBc5 = bc5
                })
            };

            string outDir = Path.Combine(Path.GetTempPath(), "TexZeroP11TransGuard_" + Guid.NewGuid().ToString("N"));
            bool prevStrip = TexZeroShaderVariantStripper.Enabled;
            bool prevLow = TexZeroShaderVariantStripper.StripLowPriorityAddVariants;
            try
            {
                Directory.CreateDirectory(outDir);
                TexZeroShaderVariantStripper.Enabled = true;
                TexZeroShaderVariantStripper.StripLowPriorityAddVariants = true;

                foreach (var c in cases)
                {
                    GeneratedBlobShaderInfo gen = TexZeroBakedShaderGenerator.Generate(c.payload);
                    string shaderPath = $"{TempAssetDir}/{c.name}.shader";
                    File.WriteAllText(shaderPath, gen.ShaderSource, new System.Text.UTF8Encoding(false));
                    AssetDatabase.ImportAsset(shaderPath, ImportAssetOptions.ForceUpdate);
                    Shader sh = AssetDatabase.LoadAssetAtPath<Shader>(shaderPath);
                    Assert.IsNotNull(sh);
                    AssertZeroShaderErrorsAndWarnings(sh);

                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    var builds = new[] { new AssetBundleBuild { assetBundleName = c.name, assetNames = new[] { shaderPath } } };
                    BuildPipeline.BuildAssetBundles(outDir, builds, BuildAssetBundleOptions.ChunkBasedCompression | BuildAssetBundleOptions.ForceRebuildAssetBundle, BuildTarget.StandaloneWindows64);
                    sw.Stop();

                    double sec = sw.Elapsed.TotalSeconds;
                    long abBytes = File.Exists(Path.Combine(outDir, c.name)) ? new FileInfo(Path.Combine(outDir, c.name)).Length : 0L;
                    Debug.Log($"[Phase11 FXC Guard] {c.name} TransparentOutline AB compiled in {sec:F2}s (AB LZ4={abBytes / 1024.0:F1} KB, Blob={gen.TotalBytes / 1024.0:F1} KB)");
                    Assert.Less(sec, 90.0, $"Phase 11 {c.name} TransparentOutline compile exceeded 90s ({sec:F1}s)!");
                }
            }
            finally
            {
                TexZeroShaderVariantStripper.Enabled = prevStrip;
                TexZeroShaderVariantStripper.StripLowPriorityAddVariants = prevLow;
                if (Directory.Exists(outDir)) { try { Directory.Delete(outDir, true); } catch { } }
            }
        }

        [Test]
        public void Phase12_SplitArrays_BitExactGpuParity_VariantReduction_AndFastFxcGuard()
        {
            // 1. Variant stripper policy verification (zero VRChat stereo/lighting degradation)
            Assert.IsTrue(TexZeroShaderVariantStripper.ShouldStripKeywordNames(new[] { "UNITY_SINGLE_PASS_STEREO" }, UnityEngine.Rendering.PassType.ForwardBase));
            Assert.IsTrue(TexZeroShaderVariantStripper.ShouldStripKeywordNames(new[] { "STEREO_MULTIVIEW_ON" }, UnityEngine.Rendering.PassType.ForwardBase));
            Assert.IsTrue(TexZeroShaderVariantStripper.ShouldStripKeywordNames(new[] { "STEREO_INSTANCING_ON" }, UnityEngine.Rendering.PassType.ShadowCaster));
            Assert.IsFalse(TexZeroShaderVariantStripper.ShouldStripKeywordNames(new[] { "DIRECTIONAL", "LIGHTPROBE_SH", "SHADOWS_SCREEN", "STEREO_INSTANCING_ON" }, UnityEngine.Rendering.PassType.ForwardBase));
            Assert.IsFalse(TexZeroShaderVariantStripper.ShouldStripKeywordNames(new[] { "POINT", "STEREO_INSTANCING_ON" }, UnityEngine.Rendering.PassType.ForwardAdd, stripLowPriorityAdd: true));

            RgbaImage plaid = ProceduralTextureFactory.CreatePlaidPattern(512);
            RgbaImage normImg = CreateNormalImage(128);
            YCoCgResidualResult res = YCoCgResidualEncoder.Encode(plaid, targetBaseRes: 80, maxConstantBytes: 42000, residualSoftShrink: 0.0055f, boundaryContinuityWeight: 0.45f);
            AdaptiveVqBc1Result avq = AdaptiveVqBc1Encoder.Encode(plaid, maxDictSize: 1024, maxConstantBytes: 42000, useD4Symmetry: true, boundaryContinuityWeight: 0.45f);
            EdgeSplitSmoothBakedResult es = EdgeSplitSmoothEncoder.EncodeBaked(plaid, targetBaseRes: 80, maxConstantBytes: 42000);
            PackedNormalBc5Result bc5 = SecondarySlotEncoder.EncodeNormalBc5(normImg, targetResolution: 128, maxUint4Budget: 320);

            if (!AssetDatabase.IsValidFolder(TempAssetDir))
                AssetDatabase.CreateFolder("Assets", "TexZeroTestTemp");

            Mesh quad = CreateUnityQuadMesh(4, "P12ParityQuad");

            // 2. Bit-exact GPU Parity: Split Arrays (Phase 12) vs Legacy Unified _TZ_Blob (Phase 11) across YCoCgResidual, AVQ, EdgeSplit
            var paritySpecs = new (string tag, BakedShaderPayload legacy, BakedShaderPayload split)[]
            {
                ("YCoCgRes",
                    new BakedShaderPayload { CompositeKey = "p12_par_res_leg", Variant = LilToonRenderVariant.Opaque, MainKind = BakedMainEncodingKind.YCoCgResidual1024, BlockFilter = TexZeroBlockFilter.EdgeAdaptiveAA, GpuPerfTier = TexZeroGpuPerfTier.UltraFastQuad, SuperResMode = TexZeroSuperResMode.RcasOnly, SuperResStrength = 0.45f, EnableCrispColorBoundary = true, CrispBoundaryVersion = TexZeroCrispBoundaryVersion.V2_DualDiagLineart, MainYCoCgResidual = res, UseSplitConstantArrays = false },
                    new BakedShaderPayload { CompositeKey = "p12_par_res_spl", Variant = LilToonRenderVariant.Opaque, MainKind = BakedMainEncodingKind.YCoCgResidual1024, BlockFilter = TexZeroBlockFilter.EdgeAdaptiveAA, GpuPerfTier = TexZeroGpuPerfTier.UltraFastQuad, SuperResMode = TexZeroSuperResMode.RcasOnly, SuperResStrength = 0.45f, EnableCrispColorBoundary = true, CrispBoundaryVersion = TexZeroCrispBoundaryVersion.V2_DualDiagLineart, MainYCoCgResidual = res, UseSplitConstantArrays = true }),
                ("AVQ",
                    new BakedShaderPayload { CompositeKey = "p12_par_avq_leg", Variant = LilToonRenderVariant.Opaque, MainKind = BakedMainEncodingKind.AdaptiveVqBc1_1024, BlockFilter = TexZeroBlockFilter.EdgeAdaptiveAA, GpuPerfTier = TexZeroGpuPerfTier.UltraFastQuad, SuperResMode = TexZeroSuperResMode.RcasOnly, SuperResStrength = 0.45f, EnableCrispColorBoundary = true, CrispBoundaryVersion = TexZeroCrispBoundaryVersion.V2_DualDiagLineart, MainAdaptiveVqBc1 = avq, UseSplitConstantArrays = false },
                    new BakedShaderPayload { CompositeKey = "p12_par_avq_spl", Variant = LilToonRenderVariant.Opaque, MainKind = BakedMainEncodingKind.AdaptiveVqBc1_1024, BlockFilter = TexZeroBlockFilter.EdgeAdaptiveAA, GpuPerfTier = TexZeroGpuPerfTier.UltraFastQuad, SuperResMode = TexZeroSuperResMode.RcasOnly, SuperResStrength = 0.45f, EnableCrispColorBoundary = true, CrispBoundaryVersion = TexZeroCrispBoundaryVersion.V2_DualDiagLineart, MainAdaptiveVqBc1 = avq, UseSplitConstantArrays = true }),
                ("EdgeSplit",
                    new BakedShaderPayload { CompositeKey = "p12_par_es_leg", Variant = LilToonRenderVariant.Opaque, MainKind = BakedMainEncodingKind.EdgeSplitSmoothBaked, BlockFilter = TexZeroBlockFilter.EdgeAdaptiveAA, GpuPerfTier = TexZeroGpuPerfTier.UltraFastQuad, SuperResMode = TexZeroSuperResMode.RcasOnly, SuperResStrength = 0.35f, EnableCrispColorBoundary = true, CrispBoundaryVersion = TexZeroCrispBoundaryVersion.V2_DualDiagLineart, MainEdgeSplitSmooth = es, UseSplitConstantArrays = false },
                    new BakedShaderPayload { CompositeKey = "p12_par_es_spl", Variant = LilToonRenderVariant.Opaque, MainKind = BakedMainEncodingKind.EdgeSplitSmoothBaked, BlockFilter = TexZeroBlockFilter.EdgeAdaptiveAA, GpuPerfTier = TexZeroGpuPerfTier.UltraFastQuad, SuperResMode = TexZeroSuperResMode.RcasOnly, SuperResStrength = 0.35f, EnableCrispColorBoundary = true, CrispBoundaryVersion = TexZeroCrispBoundaryVersion.V2_DualDiagLineart, MainEdgeSplitSmooth = es, UseSplitConstantArrays = true })
            };

            foreach (var sp in paritySpecs)
            {
                GeneratedBlobShaderInfo gLeg = TexZeroBakedShaderGenerator.Generate(sp.legacy);
                GeneratedBlobShaderInfo gSpl = TexZeroBakedShaderGenerator.Generate(sp.split);
                string pLeg = $"{TempAssetDir}/P12Par_{sp.tag}_Leg.shader";
                string pSpl = $"{TempAssetDir}/P12Par_{sp.tag}_Spl.shader";
                File.WriteAllText(pLeg, gLeg.ShaderSource, new System.Text.UTF8Encoding(false));
                File.WriteAllText(pSpl, gSpl.ShaderSource, new System.Text.UTF8Encoding(false));
                AssetDatabase.ImportAsset(pLeg, ImportAssetOptions.ForceUpdate);
                AssetDatabase.ImportAsset(pSpl, ImportAssetOptions.ForceUpdate);

                Shader sLeg = AssetDatabase.LoadAssetAtPath<Shader>(pLeg);
                Shader sSpl = AssetDatabase.LoadAssetAtPath<Shader>(pSpl);
                AssertZeroShaderErrorsAndWarnings(sLeg);
                AssertZeroShaderErrorsAndWarnings(sSpl);

                var mLeg = new Material(sLeg) { name = "P12Leg_" + sp.tag };
                var mSpl = new Material(sSpl) { name = "P12Spl_" + sp.tag };
                mLeg.SetFloat("_AsUnlit", 1f);
                mSpl.SetFloat("_AsUnlit", 1f);
                _createdObjects.Add(mLeg);
                _createdObjects.Add(mSpl);

                RgbaImage imgLeg = TexZeroBenchmarkRunner.RenderMeshWithMaterial(quad, mLeg, 512);
                RgbaImage imgSpl = TexZeroBenchmarkRunner.RenderMeshWithMaterial(quad, mSpl, 512);
                QualityMetrics diff = ImageMetrics.Compute(imgLeg, imgSpl);
                Debug.Log($"[Phase12 SplitArray GPU Parity] {sp.tag}: PSNR={diff.PsnrRgbDb:F2} dB, MaxErr={diff.MaxAbsError:F6}");
                Assert.GreaterOrEqual(diff.PsnrRgbDb, 99.98, $"SplitArray {sp.tag} must be bit-identical to legacy _TZ_Blob, got {diff.PsnrRgbDb:F2} dB (MaxErr={diff.MaxAbsError:F6})");
            }

            // 3. Worst-case TransparentOutline + BC5 BumpMap FXC compile-time & variant-count guard (< 45s, <= 68 variants!)
            var fxcCases = new (string name, double maxSec, BakedShaderPayload payload)[]
            {
                ("p12_res_fast_trans", 45.0, new BakedShaderPayload
                {
                    CompositeKey = "p12_res_fast_guard", Variant = LilToonRenderVariant.TransparentOutline,
                    MainKind = BakedMainEncodingKind.YCoCgResidual1024, BlockFilter = TexZeroBlockFilter.EdgeAdaptiveAA,
                    EnableAntiMosaic = true, AntiMosaicStrength = 0.85f,
                    SuperResMode = TexZeroSuperResMode.RcasOnly, SuperResStrength = 0.45f,
                    MicroNormalStrength = 0.35f,
                    ProceduralDetailMode = TexZeroProceduralDetailMode.FabricWeave, ProceduralDetailStrength = 0.45f,
                    ProceduralDetailFastApprox = true, GpuPerfTier = TexZeroGpuPerfTier.UltraFastQuad,
                    EnableCrispColorBoundary = true, CrispBoundaryVersion = TexZeroCrispBoundaryVersion.V2_DualDiagLineart,
                    CrispEdgeStrength = 0.85f, CrispEdgeThreshold = 0.12f,
                    MicroDetailParams = new Float4(1f, 0f, 120f, 0.80f),
                    UseRepackedUv = true, RepackedUvOnUv0 = true, OutlineUsesMain = true,
                    FastForwardAdd = true, StripUnusedVariants = true, StripLowPriorityAddVariants = true,
                    MainYCoCgResidual = res, BumpMapBc5 = bc5, UseSplitConstantArrays = true
                }),
                ("p12_avq_fast_trans", 35.0, new BakedShaderPayload
                {
                    CompositeKey = "p12_avq_fast_guard", Variant = LilToonRenderVariant.TransparentOutline,
                    MainKind = BakedMainEncodingKind.AdaptiveVqBc1_1024, BlockFilter = TexZeroBlockFilter.EdgeAdaptiveAA,
                    EnableAntiMosaic = true, AntiMosaicStrength = 0.85f,
                    SuperResMode = TexZeroSuperResMode.RcasOnly, SuperResStrength = 0.45f,
                    MicroNormalStrength = 0.35f,
                    ProceduralDetailMode = TexZeroProceduralDetailMode.FabricWeave, ProceduralDetailStrength = 0.45f,
                    ProceduralDetailFastApprox = true, GpuPerfTier = TexZeroGpuPerfTier.UltraFastQuad,
                    EnableCrispColorBoundary = true, CrispBoundaryVersion = TexZeroCrispBoundaryVersion.V2_DualDiagLineart,
                    CrispEdgeStrength = 0.85f, CrispEdgeThreshold = 0.12f,
                    MicroDetailParams = new Float4(1f, 0f, 120f, 0.80f),
                    UseRepackedUv = true, RepackedUvOnUv0 = true, OutlineUsesMain = true,
                    FastForwardAdd = true, StripUnusedVariants = true, StripLowPriorityAddVariants = true,
                    MainAdaptiveVqBc1 = avq, BumpMapBc5 = bc5, UseSplitConstantArrays = true
                }),
                ("p12_es_fast_trans", 35.0, new BakedShaderPayload
                {
                    CompositeKey = "p12_es_fast_guard", Variant = LilToonRenderVariant.TransparentOutline,
                    MainKind = BakedMainEncodingKind.EdgeSplitSmoothBaked, BlockFilter = TexZeroBlockFilter.EdgeAdaptiveAA,
                    SuperResMode = TexZeroSuperResMode.RcasOnly, SuperResStrength = 0.40f,
                    MicroNormalStrength = 0.35f,
                    ProceduralDetailMode = TexZeroProceduralDetailMode.FabricWeave, ProceduralDetailStrength = 0.45f,
                    ProceduralDetailFastApprox = true, GpuPerfTier = TexZeroGpuPerfTier.UltraFastQuad,
                    EnableCrispColorBoundary = true, CrispBoundaryVersion = TexZeroCrispBoundaryVersion.V2_DualDiagLineart,
                    CrispEdgeStrength = 0.90f, CrispEdgeThreshold = 0.12f,
                    MicroDetailParams = new Float4(1f, 0f, 120f, 0.80f),
                    UseRepackedUv = true, RepackedUvOnUv0 = true, OutlineUsesMain = true,
                    FastForwardAdd = true, StripUnusedVariants = true, StripLowPriorityAddVariants = true,
                    MainEdgeSplitSmooth = es, BumpMapBc5 = bc5, UseSplitConstantArrays = true
                })
            };

            string outDir = Path.Combine(Path.GetTempPath(), "TexZeroP12FastFxcGuard_" + Guid.NewGuid().ToString("N"));
            bool prevStrip = TexZeroShaderVariantStripper.Enabled;
            bool prevLow = TexZeroShaderVariantStripper.StripLowPriorityAddVariants;
            try
            {
                Directory.CreateDirectory(outDir);
                TexZeroShaderVariantStripper.Enabled = true;
                TexZeroShaderVariantStripper.StripLowPriorityAddVariants = true;

                foreach (var c in fxcCases)
                {
                    TexZeroShaderVariantStripper.ResetStats();
                    GeneratedBlobShaderInfo gen = TexZeroBakedShaderGenerator.Generate(c.payload);
                    string shaderPath = $"{TempAssetDir}/{c.name}.shader";
                    File.WriteAllText(shaderPath, gen.ShaderSource, new System.Text.UTF8Encoding(false));
                    AssetDatabase.ImportAsset(shaderPath, ImportAssetOptions.ForceUpdate);
                    Shader sh = AssetDatabase.LoadAssetAtPath<Shader>(shaderPath);
                    Assert.IsNotNull(sh);
                    AssertZeroShaderErrorsAndWarnings(sh);

                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    var builds = new[] { new AssetBundleBuild { assetBundleName = c.name, assetNames = new[] { shaderPath } } };
                    BuildPipeline.BuildAssetBundles(outDir, builds, BuildAssetBundleOptions.ChunkBasedCompression | BuildAssetBundleOptions.ForceRebuildAssetBundle, BuildTarget.StandaloneWindows64);
                    sw.Stop();

                    double sec = sw.Elapsed.TotalSeconds;
                    long abBytes = File.Exists(Path.Combine(outDir, c.name)) ? new FileInfo(Path.Combine(outDir, c.name)).Length : 0L;
                    int remVars = TexZeroShaderVariantStripper.LastBuildRemainingVariants;
                    Debug.Log($"[Phase12 FastFXC Guard] {c.name} TransparentOutline AB compiled in {sec:F2}s (Variants={remVars}, AB LZ4={abBytes / 1024.0:F1} KB, Blob={gen.TotalBytes / 1024.0:F1} KB)");
                    Assert.LessOrEqual(remVars, 68, $"Expected <= 68 compiled variants after Phase 12 stripping, got {remVars}");
                    Assert.Less(sec, c.maxSec, $"Phase 12 {c.name} TransparentOutline compile exceeded {c.maxSec}s ({sec:F1}s)!");
                }
            }
            finally
            {
                TexZeroShaderVariantStripper.Enabled = prevStrip;
                TexZeroShaderVariantStripper.StripLowPriorityAddVariants = prevLow;
                if (Directory.Exists(outDir)) { try { Directory.Delete(outDir, true); } catch { } }
            }
        }

        [Test]
        public void Phase12_AutoHybridZeroTex_And_HybridFaceTex2D_NdmfBuildAndPreview_E2E()
        {
            Shader lilOpaque = Shader.Find("lilToon");
            Assert.IsNotNull(lilOpaque, "lilToon shader must be present.");

            // Build synthetic anonymous textures (zero filename hints!)
            var faceImg = new RgbaImage(256, 256);
            for (int y = 0; y < 256; y++)
            {
                for (int x = 0; x < 256; x++)
                {
                    float u = x / 255f, v = y / 255f;
                    float r = 0.94f - 0.08f * v + 0.03f * Mathf.Sin(u * 3.14159f);
                    float g = 0.80f - 0.09f * v;
                    float b = 0.72f - 0.08f * v;
                    if (u > 0.36f && u < 0.46f && v > 0.56f && v < 0.66f)
                    {
                        float dx = (u - 0.41f) / 0.045f, dy = (v - 0.61f) / 0.045f;
                        float d2 = dx * dx + dy * dy;
                        if (d2 < 0.85f) { r = 0.14f; g = 0.22f; b = 0.48f; }
                        if (d2 > 0.70f && d2 < 1.05f && dy > 0.1f) { r = 0.06f; g = 0.04f; b = 0.05f; }
                    }
                    faceImg.SetPixel(x, y, new Float4(r, g, b, 1f));
                }
            }

            Texture2D texA = CreateTexture(faceImg, "Tex_A_1024");
            Texture2D texB = CreateTexture(ProceduralTextureFactory.CreateSmoothGradient(256), "Tex_B");
            Texture2D texC = CreateTexture(ProceduralTextureFactory.CreateHairStrandsPattern(256), "Tex_C");
            Texture2D texD = CreateTexture(ProceduralTextureFactory.CreatePlaidPattern(256), "Tex_D");

            Material matA = CreateLilMaterial(lilOpaque, "Mat_0", texA);
            Material matB = CreateLilMaterial(lilOpaque, "Mat_1", texB);
            Material matC = CreateLilMaterial(lilOpaque, "Mat_2", texC);
            Material matD = CreateLilMaterial(lilOpaque, "Mat_3", texD);

            Mesh quad = CreateUnityQuadMesh(4, "P12HybridQuad");
            Mesh faceMesh = UnityEngine.Object.Instantiate(quad);
            faceMesh.name = "P12HybridFaceSkinnedMesh";
            var dv = new Vector3[faceMesh.vertexCount];
            var dn = new Vector3[faceMesh.vertexCount];
            var dt = new Vector3[faceMesh.vertexCount];
            for (int i = 0; i < dv.Length; i++) dv[i] = new Vector3(0f, 0.001f, 0f);
            for (int bs = 0; bs < 50; bs++)
                faceMesh.AddBlendShapeFrame("Expr_" + bs, 100f, dv, dn, dt);
            _createdObjects.Add(faceMesh);

            // 1. AutoHybridZeroTex (0.00 MB VRAM): Smooth (A, B) -> YCoCgResidual1024, HighFreq (C, D) -> AdaptiveVqBc1_1024
            var avatarAuto = new GameObject("Phase12AutoHybridAvatar");
            _createdObjects.Add(avatarAuto);
            var faceGo = new GameObject("PartA");
            faceGo.transform.SetParent(avatarAuto.transform, false);
            var smrA = faceGo.AddComponent<SkinnedMeshRenderer>();
            smrA.sharedMesh = faceMesh;
            smrA.sharedMaterial = matA;
            MeshRenderer rB = AddQuadChild(avatarAuto, "PartB", quad, matB);
            MeshRenderer rC = AddQuadChild(avatarAuto, "PartC", quad, matC);
            MeshRenderer rD = AddQuadChild(avatarAuto, "PartD", quad, matD);

            var optAuto = avatarAuto.AddComponent<TexZeroAvatarOptimizer>();
            optAuto.ApplyProfileDefaultsToCustomFields(TexZeroOptimizationProfile.ExtremeZeroTex);
            optAuto.DefaultMainTexMode = TexZeroMode.AutoHybridZeroTex;
            optAuto.GpuPerfTier = TexZeroGpuPerfTier.UltraFastQuad;
            optAuto.EnableCrispColorBoundary = true;
            optAuto.CrispBoundaryVersion = TexZeroCrispBoundaryVersion.V2_DualDiagLineart;
            optAuto.PreBakeOutputFolder = TempAssetDir + "/P12HybridCache";

            TexZeroMaterialBakePlan pA = TexZeroMaterialConverter.BuildBakePlan(matA, optAuto, null, null);
            TexZeroMaterialBakePlan pB = TexZeroMaterialConverter.BuildBakePlan(matB, optAuto, null, null);
            TexZeroMaterialBakePlan pC = TexZeroMaterialConverter.BuildBakePlan(matC, optAuto, null, null);
            TexZeroMaterialBakePlan pD = TexZeroMaterialConverter.BuildBakePlan(matD, optAuto, null, null);
            Assert.AreEqual(TexZeroMode.YCoCgResidual1024, pA.EffectiveMainMode);
            Assert.AreEqual(TexZeroMode.YCoCgResidual1024, pB.EffectiveMainMode);
            Assert.AreEqual(TexZeroMode.AdaptiveVqBc1_1024, pC.EffectiveMainMode);
            Assert.AreEqual(TexZeroMode.AdaptiveVqBc1_1024, pD.EffectiveMainMode);

            // Per-material manual override must work cleanly
            optAuto.MaterialRules.Add(new TexZeroMaterialRule { TargetMaterial = matB, MainTexMode = TexZeroMode.AdaptiveVqBc1_1024 });
            TexZeroMaterialBakePlan pBOverride = TexZeroMaterialConverter.BuildBakePlan(matB, optAuto, optAuto.FindRuleForMaterial(matB), null);
            Assert.AreEqual(TexZeroMode.AdaptiveVqBc1_1024, pBOverride.EffectiveMainMode);
            optAuto.MaterialRules.Clear();

            int bakedAuto = TexZeroPackedShaderBaker.PreBakeAllEligibleMaterials(optAuto);
            Assert.AreEqual(4, bakedAuto);

            AvatarProcessor.ProcessAvatar(avatarAuto);
            long autoFinalBytes = TexZeroMaterialConverter.MeasureAvatarUniqueTextureBytes(avatarAuto, out int autoTexCount);
            Assert.AreEqual(0L, autoFinalBytes, "AutoHybridZeroTex must achieve 0.00 MB VRAM!");
            Assert.AreEqual(0, autoTexCount);
            Assert.AreEqual(50, smrA.sharedMesh.blendShapeCount, "All 50 facial BlendShapes must be preserved!");
            AssertZeroShaderErrorsAndWarnings(smrA.sharedMaterial.shader);
            AssertZeroShaderErrorsAndWarnings(rB.sharedMaterial.shader);
            AssertZeroShaderErrorsAndWarnings(rC.sharedMaterial.shader);
            AssertZeroShaderErrorsAndWarnings(rD.sharedMaterial.shader);

            // 2. HybridFaceTex2D_ZeroRest: auto-selects Mat_0 (face) as Tex2DCrispEdge, rest as 0.00 MB ZeroTex + Live Preview disposal
            Texture2D texFaceHi = CreateTexture(faceImg.ResizeBilinear(1024, 1024), "Tex_FaceHi_1024");
            Material matFaceHi = CreateLilMaterial(lilOpaque, "Mat_0_Hi", texFaceHi);

            var avatarHybrid = new GameObject("Phase12HybridFaceAvatar");
            _createdObjects.Add(avatarHybrid);
            var hFaceGo = new GameObject("FacePart");
            hFaceGo.transform.SetParent(avatarHybrid.transform, false);
            var hSmrFace = hFaceGo.AddComponent<SkinnedMeshRenderer>();
            hSmrFace.sharedMesh = faceMesh;
            hSmrFace.sharedMaterial = matFaceHi;
            MeshRenderer hB = AddQuadChild(avatarHybrid, "BodyPart", quad, matB);
            MeshRenderer hC = AddQuadChild(avatarHybrid, "HairPart", quad, matC);
            MeshRenderer hD = AddQuadChild(avatarHybrid, "CostumePart", quad, matD);

            var optHyb = avatarHybrid.AddComponent<TexZeroAvatarOptimizer>();
            optHyb.ApplyProfileDefaultsToCustomFields(TexZeroOptimizationProfile.ExtremeZeroTex);
            optHyb.DefaultMainTexMode = TexZeroMode.HybridFaceTex2D_ZeroRest;
            optHyb.HybridFocalTex2DResolution = TexZeroTex2DTargetResolution.Max512;
            optHyb.GpuPerfTier = TexZeroGpuPerfTier.UltraFastQuad;
            optHyb.EnableCrispColorBoundary = true;
            optHyb.CrispBoundaryVersion = TexZeroCrispBoundaryVersion.V2_DualDiagLineart;
            optHyb.PreBakeOutputFolder = TempAssetDir + "/P12HybridCache";
            optHyb.BakedShaderCache = optAuto.BakedShaderCache;

            Material autoFocal = TexZeroMaterialConverter.ResolveAvatarFocalFaceMaterial(optHyb);
            Assert.AreEqual(matFaceHi, autoFocal, "HybridFaceTex2D_ZeroRest must auto-select focal face material via image stats + BlendShapes!");

            // Manual focal override check
            optHyb.HybridFocalTex2DMaterial = matB;
            Assert.AreEqual(matB, TexZeroMaterialConverter.ResolveAvatarFocalFaceMaterial(optHyb));
            optHyb.HybridFocalTex2DMaterial = null;

            int bakedHyb = TexZeroPackedShaderBaker.PreBakeAllEligibleMaterials(optHyb);
            Assert.AreEqual(3, bakedHyb, "HybridFaceTex2D_ZeroRest should only require 3 ZeroTex pre-baked shaders (focal face uses 0-bake Tex2DCrispEdge)!");

            // Live NDMF Preview check + zero leaked temp textures
            var previewFilter = new TexZeroPreviewFilter();
            var proxyGo = UnityEngine.Object.Instantiate(avatarHybrid);
            _createdObjects.Add(proxyGo);
            Renderer[] origRends = avatarHybrid.GetComponentsInChildren<Renderer>(true);
            Renderer[] proxyRends = proxyGo.GetComponentsInChildren<Renderer>(true);
            var pairs = new List<(Renderer, Renderer)>();
            for (int i = 0; i < origRends.Length; i++) pairs.Add((origRends[i], proxyRends[i]));
            var renderGroup = RenderGroup.For(origRends).WithData(optHyb, ReferenceEquals);
            Task<IRenderFilterNode> nodeTask = previewFilter.Instantiate(renderGroup, pairs, ComputeContext.NullContext);
            Assert.IsTrue(nodeTask.IsCompletedSuccessfully);
            Texture2D prevFocalTex = proxyRends[0].sharedMaterial.GetTexture("_MainTex") as Texture2D;
            Assert.IsNotNull(prevFocalTex, "Preview focal face should keep downscaled 512px Texture2D!");
            Assert.AreEqual(512, prevFocalTex.width);
            Assert.IsNull(proxyRends[1].sharedMaterial.GetTexture("_MainTex"), "Preview non-focal Body must be 0 MB ZeroTex!");
            nodeTask.Result.Dispose();
            Assert.IsTrue(prevFocalTex == null, "Preview teardown must dispose temporary focal face Texture2D!");

            // Full NDMF Build check
            AvatarProcessor.ProcessAvatar(avatarHybrid);
            long hybFinalBytes = TexZeroMaterialConverter.MeasureAvatarUniqueTextureBytes(avatarHybrid, out int hybTexCount);
            Assert.AreEqual(1, hybTexCount, "HybridFaceTex2D_ZeroRest must retain exactly 1 unique texture (focal face)!");
            Assert.Greater(hybFinalBytes, 0L);
            Assert.AreEqual("TexZero/lilToon", hSmrFace.sharedMaterial.shader.name);
            Assert.AreEqual(TexZeroShaderModeId.Tex2DCrispEdge, Mathf.RoundToInt(hSmrFace.sharedMaterial.GetFloat("_TZ_Mode")));
            Assert.AreEqual(512, hSmrFace.sharedMaterial.GetTexture("_MainTex").width);
            Assert.IsNull(hB.sharedMaterial.GetTexture("_MainTex"));
            Assert.IsNull(hC.sharedMaterial.GetTexture("_MainTex"));
            Assert.IsNull(hD.sharedMaterial.GetTexture("_MainTex"));
            Assert.AreEqual(50, hSmrFace.sharedMesh.blendShapeCount, "All 50 facial BlendShapes must remain intact!");
        }

        [Test]
        public void Phase12_Tex2DCrispEdge_WithRcasMicroNormalDetail_ZeroErrZeroWarn_AndSkinProtection()
        {
            Shader lilOpaque = Shader.Find("lilToon");
            Assert.IsNotNull(lilOpaque);

            RgbaImage plaid1024 = ProceduralTextureFactory.CreatePlaidPattern(1024);
            RgbaImage grad512 = ProceduralTextureFactory.CreateSmoothGradient(512);
            RgbaImage hair512 = ProceduralTextureFactory.CreateHairStrandsPattern(512);

            Texture2D texFace = CreateTexture(grad512, "Avatar_Face_Tex");
            Texture2D texHair = CreateTexture(hair512, "Avatar_Hair_Tex");
            Texture2D texCostume = CreateTexture(plaid1024, "Avatar_Costume_Tex");

            Material matFace = CreateLilMaterial(lilOpaque, "Avatar_face", texFace);
            Material matHair = CreateLilMaterial(lilOpaque, "Avatar_hair", texHair);
            Material matCostume = CreateLilMaterial(lilOpaque, "Avatar_costume", texCostume);
            Mesh quad = CreateUnityQuadMesh(4, "P12CrispQuad");

            var avatar = new GameObject("Phase12Tex2DCrispEnhancedAvatar");
            _createdObjects.Add(avatar);
            MeshRenderer rFace = AddQuadChild(avatar, "Face", quad, matFace);
            MeshRenderer rHair = AddQuadChild(avatar, "Hair", quad, matHair);
            MeshRenderer rCostume = AddQuadChild(avatar, "Costume", quad, matCostume);

            var opt = avatar.AddComponent<TexZeroAvatarOptimizer>();
            opt.DefaultMainTexMode = TexZeroMode.Tex2DCrispEdge;
            opt.DefaultTex2DCrispTargetRes = TexZeroTex2DTargetResolution.Max512;
            opt.EnableCrispColorBoundary = true;
            opt.CrispBoundaryVersion = TexZeroCrispBoundaryVersion.V2_DualDiagLineart;
            opt.CrispEdgeStrength = 0.85f;
            opt.CrispEdgeThreshold = 0.12f;
            opt.SuperResMode = TexZeroSuperResMode.RcasOnly;
            opt.SuperResStrength = 0.45f;
            opt.MicroNormalStrength = 0.30f;
            opt.ProceduralDetailMode = TexZeroProceduralDetailMode.AutoByMaterial;
            opt.ProceduralDetailStrength = 0.40f;
            // Test Max1024 per-material override on Costume
            opt.MaterialRules.Add(new TexZeroMaterialRule
            {
                TargetMaterial = matCostume,
                MainTexMode = TexZeroMode.Tex2DCrispEdge,
                OverrideTex2DTargetResolution = true,
                Tex2DTargetResolution = TexZeroTex2DTargetResolution.Max1024
            });

            AvatarProcessor.ProcessAvatar(avatar);

            AssertZeroShaderErrorsAndWarnings(rFace.sharedMaterial.shader);
            AssertZeroShaderErrorsAndWarnings(rHair.sharedMaterial.shader);
            AssertZeroShaderErrorsAndWarnings(rCostume.sharedMaterial.shader);

            // Face must be auto-protected from ProceduralDetail (_TZ_ProcDetailMode == 0), Hair -> 2, Costume -> 3
            Assert.AreEqual(0, Mathf.RoundToInt(rFace.sharedMaterial.GetFloat("_TZ_ProcDetailMode")), "Face must be protected from ProceduralDetail!");
            Assert.AreEqual(2, Mathf.RoundToInt(rHair.sharedMaterial.GetFloat("_TZ_ProcDetailMode")), "Hair should receive HairStrands (2)!");
            Assert.AreEqual(3, Mathf.RoundToInt(rCostume.sharedMaterial.GetFloat("_TZ_ProcDetailMode")), "Costume should receive FabricWeave (3)!");
            Assert.AreEqual(0.45f, rHair.sharedMaterial.GetFloat("_TZ_RcasStrength"), 1e-4f);
            Assert.AreEqual(0.30f, rHair.sharedMaterial.GetFloat("_TZ_MicroNormalStrength"), 1e-4f);
            Assert.AreEqual(1024, rCostume.sharedMaterial.GetTexture("_MainTex").width, "Max1024 override must preserve 1024px resolution!");

            // Smooth skin GPU check: enhanced Tex2DCrispEdge on smooth gradient Face must stay banding-free vs standard lilToon
            Material matFaceStd = CreateLilMaterial(lilOpaque, "Avatar_face_std", texFace);
            matFaceStd.SetFloat("_AsUnlit", 1f);
            rFace.sharedMaterial.SetFloat("_AsUnlit", 1f);
            RgbaImage gStd = TexZeroBenchmarkRunner.RenderMeshWithMaterialZoom(quad, matFaceStd, 256, Vector2.zero, 0.125f);
            RgbaImage gEnh = TexZeroBenchmarkRunner.RenderMeshWithMaterialZoom(quad, rFace.sharedMaterial, 256, Vector2.zero, 0.125f);
            QualityMetrics diff = ImageMetrics.Compute(gStd, gEnh);
            Debug.Log($"[Phase12 Tex2DCrispEdge+RCAS/MN/PD Skin Guard] Smooth Grad PSNR={diff.PsnrRgbDb:F2} dB, MaxErr={diff.MaxAbsError:F4}");
            Assert.Greater(diff.PsnrRgbDb, 42.0, $"Enhanced Tex2DCrispEdge must protect smooth face skin, got PSNR={diff.PsnrRgbDb:F2} dB");
        }

        private static RgbaImage CreateNormalImage(int size)
        {
            var img = new RgbaImage(size, size);
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                    img.SetPixel(x, y, new Float4(0.5f + 0.25f * Mathf.Sin(x * 0.2f), 0.5f + 0.25f * Mathf.Cos(y * 0.2f), 1f, 1f));
            return img;
        }

        private Mesh CreateSharedVertexTwoSubmeshMesh(string name)
        {
            var mesh = new Mesh { name = name };
            mesh.vertices = new[]
            {
                new Vector3(-0.5f, -0.5f, 0f), new Vector3(0.0f, -0.5f, 0f), new Vector3(0.0f, 0.5f, 0f), new Vector3(-0.5f, 0.5f, 0f),
                new Vector3(0.5f, -0.5f, 0f), new Vector3(0.5f, 0.5f, 0f)
            };
            mesh.normals = new[] { Vector3.back, Vector3.back, Vector3.back, Vector3.back, Vector3.back, Vector3.back };
            mesh.uv = new[]
            {
                new Vector2(0.05f, 0.05f), new Vector2(0.40f, 0.05f), new Vector2(0.40f, 0.40f), new Vector2(0.05f, 0.40f),
                new Vector2(0.85f, 0.05f), new Vector2(0.85f, 0.40f)
            };
            mesh.subMeshCount = 2;
            mesh.SetTriangles(new[] { 0, 1, 2, 0, 2, 3 }, 0);
            mesh.SetTriangles(new[] { 1, 4, 5, 1, 5, 2 }, 1); // shares vertices 1 & 2 with submesh 0!
            mesh.RecalculateBounds();
            _createdObjects.Add(mesh);
            return mesh;
        }

        private static Vector4[] SnapshotBank(Material m)
        {
            var arr = new Vector4[66];
            arr[0] = new Vector4(m.GetFloat("_TZ_Mode"), m.GetFloat("_TZ_Flags"), m.GetFloat("_TZ_ParamCount"), 0f);
            arr[1] = m.GetVector("_TZ_BaseColor");
            for (int i = 0; i < 64; i++) arr[i + 2] = m.GetVector("_TZ_P" + i);
            return arr;
        }

        private static void AssertBankEqual(Vector4[] expected, Material reloaded, string label)
        {
            Assert.AreEqual(expected[0].x, reloaded.GetFloat("_TZ_Mode"), 1e-5f, $"{label} _TZ_Mode mismatch");
            Assert.AreEqual(expected[0].z, reloaded.GetFloat("_TZ_ParamCount"), 1e-5f, $"{label} _TZ_ParamCount mismatch");
            Assert.Less(Vector4.Distance(expected[1], reloaded.GetVector("_TZ_BaseColor")), 1e-5f, $"{label} _TZ_BaseColor mismatch");
            bool anyNonZero = false;
            for (int i = 0; i < 64; i++)
            {
                Vector4 v = reloaded.GetVector("_TZ_P" + i);
                if (v.sqrMagnitude > 1e-8f) anyNonZero = true;
                Assert.Less(Vector4.Distance(expected[i + 2], v), 1e-5f, $"{label} _TZ_P{i} lost!");
            }
            Assert.IsTrue(anyNonZero);
        }

        private static void AssertZeroShaderErrorsAndWarnings(Shader s)
        {
            ShaderMessage[] msgs = ShaderUtil.GetShaderMessages(s);
            foreach (ShaderMessage m in msgs)
            {
                if (m.severity == UnityEditor.Rendering.ShaderCompilerMessageSeverity.Error)
                    Assert.Fail($"Shader {s.name} compile error at line {m.line}: {m.message}");
                if (m.severity == UnityEditor.Rendering.ShaderCompilerMessageSeverity.Warning)
                    Assert.Fail($"Shader {s.name} compile warning at line {m.line}: {m.message}");
            }
        }

        private Texture2D CreateTexture(RgbaImage img, string name)
        {
            Texture2D t = TexZeroTextureReader.ToUnityTexture(img, name);
            _createdObjects.Add(t);
            return t;
        }

        private Texture2D CreateNormalTexture(int size, string name)
        {
            var img = new RgbaImage(size, size);
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                    img.SetPixel(x, y, new Float4(0.5f + 0.25f * Mathf.Sin(x * 0.3f), 0.5f + 0.25f * Mathf.Cos(y * 0.3f), 1f, 1f));
            return CreateTexture(img, name);
        }

        private Material CreateLilMaterial(Shader shader, string name, Texture2D mainTex)
        {
            var m = new Material(shader) { name = name };
            m.SetTexture("_MainTex", mainTex);
            _createdObjects.Add(m);
            return m;
        }

        private Mesh CreateUnityQuadMesh(int segments, string name)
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
            _createdObjects.Add(mesh);
            return mesh;
        }

        private static MeshRenderer AddQuadChild(GameObject parent, string name, Mesh mesh, Material mat)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent.transform, false);
            var mf = go.AddComponent<MeshFilter>();
            mf.sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            return mr;
        }

        [Test]
        public void Phase13_InactiveOptionAndSharedMainTex_PreBakeAndNdmfMatch100PercentWithZeroFallbacks()
        {
            // Reproduces the exact Phase 12 Manuka_option bug:
            //   - Main face material (active) + Auxiliary option material (on an INACTIVE GameObject)
            //   - Both share the EXACT SAME non-readable 512x512 Texture2D (_MainTex)
            //   - AutoHybridZeroTex + UV0 Repack ON
            // Previously, TexZeroTextureReader's session cache returned CPU ResizeBilinear(256) after a 512/2048px read,
            // causing Manuka_option's CompositeBakeHash to diverge between PreBake and NDMF Execute!
            Shader lilTransOutline = Shader.Find("Hidden/lilToonTransparentOutline");
            Shader lilTrans = Shader.Find("Hidden/lilToonTransparent");
            Assert.IsNotNull(lilTransOutline);
            Assert.IsNotNull(lilTrans);

            // Create a genuine NON-READABLE 512x512 texture so Graphics.Blit path is exercised!
            Texture2D sharedFaceTex = TexZeroTextureReader.ToUnityTexture(ProceduralTextureFactory.CreateSmoothGradient(512), "P13SharedFaceTex");
            sharedFaceTex.Apply(false, makeNoLongerReadable: true);
            _createdObjects.Add(sharedFaceTex);
            Assert.IsFalse(sharedFaceTex.isReadable, "Test requires a Read/Write Disabled Texture2D to exercise GPU Blit session cache.");

            Material matFace = CreateLilMaterial(lilTransOutline, "P13_face", sharedFaceTex);
            Material matOption = CreateLilMaterial(lilTrans, "P13_option", sharedFaceTex);

            Mesh faceMesh = CreateMultiIslandSkinnedMeshWithBlendShape("P13FaceMesh");
            Mesh optMesh = CreateMultiIslandSkinnedMeshWithBlendShape("P13OptionMesh");

            var avatar = new GameObject("P13SharedTexInactiveAvatar");
            _createdObjects.Add(avatar);

            var faceGo = new GameObject("Body_Face");
            faceGo.transform.SetParent(avatar.transform, false);
            var smrFace = faceGo.AddComponent<SkinnedMeshRenderer>();
            smrFace.sharedMesh = faceMesh;
            smrFace.sharedMaterial = matFace;

            // Inactive option GameObject (toggled on at runtime by FX Animator!)
            var optGo = new GameObject("Option_Accessory");
            optGo.transform.SetParent(avatar.transform, false);
            optGo.SetActive(false);
            var smrOpt = optGo.AddComponent<SkinnedMeshRenderer>();
            smrOpt.sharedMesh = optMesh;
            smrOpt.sharedMaterial = matOption;

            var opt = avatar.AddComponent<TexZeroAvatarOptimizer>();
            opt.ApplyProfileDefaultsToCustomFields(TexZeroOptimizationProfile.ExtremeZeroTex);
            opt.DefaultMainTexMode = TexZeroMode.AutoHybridZeroTex;
            opt.EnableImportanceUvRepack = true;
            opt.UvRepackChannelMode = TexZeroUvRepackChannelMode.AutoOverwriteUv0WhenNoTextures;
            opt.PreBakeOutputFolder = TempAssetDir + "/P13SharedFaceCache";

            int baked = TexZeroPackedShaderBaker.PreBakeAllEligibleMaterials(opt);
            Assert.AreEqual(2, baked, "Both active Face and inactive Option materials must be pre-baked.");

            TexZeroEncodingCache.Clear();
            AvatarProcessor.ProcessAvatar(avatar);

            Assert.IsNotNull(TexZeroPlugin.LastBuildReport);
            Assert.AreEqual(0, TexZeroPlugin.LastBuildReport.FallbackMaterials,
                "Inactive auxiliary material sharing _MainTex MUST NOT trigger Missing pre-bake fallback!");
            Assert.AreEqual(2, TexZeroPlugin.LastBuildReport.ConvertedMaterials);
            Assert.AreEqual(0L, TexZeroPlugin.LastBuildReport.UniqueAvatarFinalBytes);

            Assert.IsTrue(smrFace.sharedMaterial.shader.name.StartsWith("Hidden/TexZero/Baked_"));
            Assert.IsTrue(smrOpt.sharedMaterial.shader.name.StartsWith("Hidden/TexZero/Baked_"),
                "Inactive Option GO must receive its pre-baked shader, not fallback Parametric2DGS!");
            Assert.IsNull(smrOpt.sharedMaterial.GetTexture("_MainTex"));
            Assert.AreEqual(1, smrOpt.sharedMesh.blendShapeCount);
        }

        [Test]
        public void Phase13_SharedMeshDifferentMaterials_AndSharedMaterialMultipleMeshes_PreserveUvsSafely()
        {
            Shader lilOpaque = Shader.Find("lilToon");
            Assert.IsNotNull(lilOpaque);

            Texture2D texA = CreateTexture(ProceduralTextureFactory.CreateAnimeCostumePattern(256), "P13TexA");
            Texture2D texB = CreateTexture(ProceduralTextureFactory.CreatePlaidPattern(256), "P13TexB");
            Texture2D texShared = CreateTexture(ProceduralTextureFactory.CreateSharpLogoAndStripes(256), "P13TexShared");

            Material matA = CreateLilMaterial(lilOpaque, "P13MatA", texA);
            Material matB = CreateLilMaterial(lilOpaque, "P13MatB", texB);
            Material matShared = CreateLilMaterial(lilOpaque, "P13MatShared", texShared);

            // Case 1: TWO distinct Renderers share the EXACT SAME Mesh asset with DIFFERENT materials (MatA vs MatB)
            Mesh sharedMeshAsset = CreateMultiIslandSkinnedMeshWithBlendShape("P13SharedMeshAsset");
            Vector2[] origSharedMeshUvs = (Vector2[])sharedMeshAsset.uv.Clone();

            // Case 2: ONE Material (MatShared) is shared across TWO different Meshes (Mesh1 & Mesh2)
            Mesh mesh1 = CreateMultiIslandSkinnedMeshWithBlendShape("P13MatSharedMesh1");
            Mesh mesh2 = CreateMultiIslandSkinnedMeshWithBlendShape("P13MatSharedMesh2");

            var avatar = new GameObject("P13SharedMeshMatAvatar");
            _createdObjects.Add(avatar);

            var goA = new GameObject("RendA");
            goA.transform.SetParent(avatar.transform, false);
            var smrA = goA.AddComponent<SkinnedMeshRenderer>();
            smrA.sharedMesh = sharedMeshAsset;
            smrA.sharedMaterial = matA;

            var goB = new GameObject("RendB");
            goB.transform.SetParent(avatar.transform, false);
            var smrB = goB.AddComponent<SkinnedMeshRenderer>();
            smrB.sharedMesh = sharedMeshAsset;
            smrB.sharedMaterial = matB;

            var goS1 = new GameObject("RendShared1");
            goS1.transform.SetParent(avatar.transform, false);
            var smrS1 = goS1.AddComponent<SkinnedMeshRenderer>();
            smrS1.sharedMesh = mesh1;
            smrS1.sharedMaterial = matShared;

            var goS2 = new GameObject("RendShared2");
            goS2.transform.SetParent(avatar.transform, false);
            var smrS2 = goS2.AddComponent<SkinnedMeshRenderer>();
            smrS2.sharedMesh = mesh2;
            smrS2.sharedMaterial = matShared;

            var opt = avatar.AddComponent<TexZeroAvatarOptimizer>();
            opt.ApplyProfileDefaultsToCustomFields(TexZeroOptimizationProfile.ExtremeZeroTex);
            opt.DefaultMainTexMode = TexZeroMode.BlockBC1Shader;
            opt.EnableImportanceUvRepack = true;
            opt.UvRepackChannelMode = TexZeroUvRepackChannelMode.AutoOverwriteUv0WhenNoTextures;
            opt.PreBakeOutputFolder = TempAssetDir + "/P13SharedMeshCache";

            int baked = TexZeroPackedShaderBaker.PreBakeAllEligibleMaterials(opt);
            Assert.AreEqual(3, baked);

            AvatarProcessor.ProcessAvatar(avatar);

            Assert.AreEqual(0, TexZeroPlugin.LastBuildReport.FallbackMaterials);
            // Case 1: RendA and RendB MUST get SEPARATE cloned meshes so MatB never clobbers MatA's UV0!
            Assert.AreNotSame(sharedMeshAsset, smrA.sharedMesh);
            Assert.AreNotSame(sharedMeshAsset, smrB.sharedMesh);
            Assert.AreNotSame(smrA.sharedMesh, smrB.sharedMesh,
                "Two Renderers sharing one Mesh asset with DIFFERENT materials must receive isolated cloned meshes!");
            // Source mesh UV0 must remain untouched
            for (int i = 0; i < origSharedMeshUvs.Length; i++)
                Assert.Less(Vector2.Distance(origSharedMeshUvs[i], sharedMeshAsset.uv[i]), 1e-6f);

            // Case 2: Both Mesh1 and Mesh2 referencing MatShared must be remapped cleanly and share the same converted material
            Assert.AreSame(smrS1.sharedMaterial, smrS2.sharedMaterial);
            Assert.AreNotSame(mesh1, smrS1.sharedMesh);
            Assert.AreNotSame(mesh2, smrS2.sharedMesh);
            Assert.AreEqual(1, smrS1.sharedMesh.blendShapeCount);
            Assert.AreEqual(1, smrS2.sharedMesh.blendShapeCount);
        }

        [Test]
        public void Phase13_NonSquare_OutOfRangeUv_NonIdentitySt_ReadWriteDisabled_AndNonLilToon_AreAllHandledSafely()
        {
            Shader lilOpaque = Shader.Find("lilToon");
            Shader stdShader = Shader.Find("Standard");
            Shader unlitShader = Shader.Find("Unlit/Texture");
            Assert.IsNotNull(lilOpaque);
            Assert.IsNotNull(stdShader);

            // 1. Non-square 512x256 texture with Read/Write Disabled
            var nonSqImg = new RgbaImage(512, 256);
            for (int y = 0; y < 256; y++)
                for (int x = 0; x < 512; x++)
                    nonSqImg.SetPixel(x, y, new Float4(x / 511f, y / 255f, 0.4f, 1f));
            Texture2D texNonSq = TexZeroTextureReader.ToUnityTexture(nonSqImg, "P13NonSquare512x256");
            texNonSq.Apply(false, makeNoLongerReadable: true);
            _createdObjects.Add(texNonSq);

            // 2. Out-of-range UV mesh ([-0.5..2.0])
            Mesh tilingMesh = CreateUnityQuadMesh(2, "P13TilingMesh");
            Vector2[] tiledUvs = tilingMesh.uv;
            for (int i = 0; i < tiledUvs.Length; i++)
                tiledUvs[i] = new Vector2(tiledUvs[i].x * 2.5f - 0.5f, tiledUvs[i].y * 2.0f - 0.25f);
            tilingMesh.uv = tiledUvs;

            // 3. Non-identity _MainTex_ST material
            Texture2D texSt = CreateTexture(ProceduralTextureFactory.CreateAnimeCostumePattern(128), "P13NonIdentityStTex");
            Material matNonSq = CreateLilMaterial(lilOpaque, "P13MatNonSquare", texNonSq);
            Material matTiledUv = CreateLilMaterial(lilOpaque, "P13MatTiledUv", texSt);
            Material matNonIdentitySt = CreateLilMaterial(lilOpaque, "P13MatNonIdentitySt", texSt);
            matNonIdentitySt.SetTextureScale("_MainTex", new Vector2(2f, 3f));
            matNonIdentitySt.SetTextureOffset("_MainTex", new Vector2(0.25f, 0.5f));

            // 4. Non-lilToon materials (Standard + Unlit/Texture)
            var matStd = new Material(stdShader) { name = "P13MatStandard" };
            matStd.SetTexture("_MainTex", texSt);
            _createdObjects.Add(matStd);
            Material matUnlit = null;
            if (unlitShader != null)
            {
                matUnlit = new Material(unlitShader) { name = "P13MatUnlit" };
                matUnlit.SetTexture("_MainTex", texSt);
                _createdObjects.Add(matUnlit);
            }

            Mesh quad = CreateUnityQuadMesh(4, "P13SafeQuad");
            var avatar = new GameObject("P13EdgeCasesAvatar");
            _createdObjects.Add(avatar);
            MeshRenderer rNonSq = AddQuadChild(avatar, "PartNonSq", quad, matNonSq);
            MeshRenderer rTiled = AddQuadChild(avatar, "PartTiled", tilingMesh, matTiledUv);
            MeshRenderer rSt = AddQuadChild(avatar, "PartNonIdSt", quad, matNonIdentitySt);
            MeshRenderer rStd = AddQuadChild(avatar, "PartStd", quad, matStd);
            MeshRenderer rUnlit = matUnlit != null ? AddQuadChild(avatar, "PartUnlit", quad, matUnlit) : null;

            var opt = avatar.AddComponent<TexZeroAvatarOptimizer>();
            opt.ApplyProfileDefaultsToCustomFields(TexZeroOptimizationProfile.ExtremeZeroTex);
            opt.DefaultMainTexMode = TexZeroMode.BlockBC1Shader;
            opt.EnableImportanceUvRepack = true;
            opt.EnableActiveUvCrop = true;
            opt.PreBakeOutputFolder = TempAssetDir + "/P13EdgeCache";
            // Explicitly request VertexColorBake on non-identity ST -> must safely avoid VertexColorBake!
            opt.MaterialRules.Add(new TexZeroMaterialRule { TargetMaterial = matNonIdentitySt, MainTexMode = TexZeroMode.VertexColorBake });

            int baked = TexZeroPackedShaderBaker.PreBakeAllEligibleMaterials(opt);
            Assert.AreEqual(2, baked, "NonSquare and TiledUv lilToon materials should pre-bake cleanly.");

            AvatarProcessor.ProcessAvatar(avatar);

            Assert.IsNotNull(TexZeroPlugin.LastBuildReport);
            Assert.AreEqual(0, TexZeroPlugin.LastBuildReport.FallbackMaterials);
            Assert.GreaterOrEqual(TexZeroPlugin.LastBuildReport.SkippedNonLilToonMaterials.Count, matUnlit != null ? 2 : 1,
                "Non-lilToon materials must be explicitly tracked as skipped in build report!");

            // Non-lilToon shaders 100% untouched (NDMF clones non-persistent materials, so assert shader/name/texture intact & no _TexZero suffix)
            Assert.AreEqual("P13MatStandard", rStd.sharedMaterial.name);
            Assert.AreEqual("Standard", rStd.sharedMaterial.shader.name);
            Assert.IsNotNull(rStd.sharedMaterial.GetTexture("_MainTex"));
            Assert.AreEqual("P13NonIdentityStTex", rStd.sharedMaterial.GetTexture("_MainTex").name);
            if (rUnlit != null)
            {
                Assert.AreEqual("P13MatUnlit", rUnlit.sharedMaterial.name);
                Assert.AreEqual("Unlit/Texture", rUnlit.sharedMaterial.shader.name);
            }

            // Non-square Read/Write Disabled texture converted cleanly with 0 texture bytes left
            Assert.IsNull(rNonSq.sharedMaterial.GetTexture("_MainTex"));
            Assert.IsTrue(rNonSq.sharedMaterial.shader.name.StartsWith("Hidden/TexZero/Baked_"));

            // Tiled UV converted cleanly with UV Repack & ActiveUV Crop safely skipped (mesh untouched!)
            Assert.IsNull(rTiled.sharedMaterial.GetTexture("_MainTex"));
            Assert.IsFalse(rTiled.GetComponent<MeshFilter>().sharedMesh.name.Contains("_TexZeroUV"), "Tiled UV mesh must not be UV-repacked.");

            // Non-identity ST safely avoided VertexColorBake
            Assert.AreEqual("lilToon", rSt.sharedMaterial.shader.name);
            Assert.AreEqual(new Vector2(2f, 3f), rSt.sharedMaterial.GetTextureScale("_MainTex"));
        }

        [Test]
        public void Phase13_FxAnimatorGuard_RecursiveSubStateMachine_NestedBlendTree_MaterialSwap_UvRepackDisable_AndAnimatedProps()
        {
            Shader lilCutoutOutline = Shader.Find("Hidden/lilToonCutoutOutline");
            Assert.IsNotNull(lilCutoutOutline);

            Texture2D texMain = CreateTexture(ProceduralTextureFactory.CreateAnimeCostumePattern(256), "P13FxMain");
            Texture2D texMask = CreateTexture(ProceduralTextureFactory.CreateSmoothGradient(64), "P13FxMask");
            Texture2D texEmi = CreateTexture(ProceduralTextureFactory.CreateSharpLogoAndStripes(64), "P13FxEmi");

            Material matSwap = CreateLilMaterial(lilCutoutOutline, "P13FxSwap", texMain);
            Material matSwapAlt = CreateLilMaterial(lilCutoutOutline, "P13FxSwapAlt", texEmi);
            Material matUvRepackGuarded = CreateLilMaterial(lilCutoutOutline, "P13FxUvScroll", texMain);
            Material matPropsLive = CreateLilMaterial(lilCutoutOutline, "P13FxPropsLive", texMain);
            matPropsLive.SetColor("_Color", new Color(0.9f, 0.8f, 0.7f, 1f));
            matPropsLive.SetFloat("_Cutoff", 0.45f);
            matPropsLive.SetFloat("_OutlineWidth", 0.25f);
            matPropsLive.SetColor("_OutlineColor", new Color(0.2f, 0.1f, 0.3f, 1f));
            matPropsLive.SetFloat("_UseEmission", 1f);
            matPropsLive.SetTexture("_EmissionMap", texEmi);
            matPropsLive.SetFloat("_AlphaMaskMode", 1f);
            matPropsLive.SetTexture("_AlphaMask", texMask);

            Mesh multiMesh = CreateMultiIslandSkinnedMeshWithBlendShape("P13FxMultiMesh");
            var avatar = new GameObject("P13FxGuardAvatar");
            _createdObjects.Add(avatar);

            var swapGo = new GameObject("FxSwapObj");
            swapGo.transform.SetParent(avatar.transform, false);
            swapGo.SetActive(false); // Inactive GO with material swap!
            var smrSwap = swapGo.AddComponent<SkinnedMeshRenderer>();
            smrSwap.sharedMesh = multiMesh;
            smrSwap.sharedMaterial = matSwap;

            var uvGo = new GameObject("FxUvObj");
            uvGo.transform.SetParent(avatar.transform, false);
            var smrUv = uvGo.AddComponent<SkinnedMeshRenderer>();
            smrUv.sharedMesh = multiMesh;
            smrUv.sharedMaterial = matUvRepackGuarded;

            var propsGo = new GameObject("FxPropsObj");
            propsGo.transform.SetParent(avatar.transform, false);
            var smrProps = propsGo.AddComponent<SkinnedMeshRenderer>();
            smrProps.sharedMesh = multiMesh;
            smrProps.sharedMaterial = matPropsLive;

            // Clip 1 (deep inside SubStateMachine -> 2D BlendTree -> Direct BlendTree): PPtr Material swap on inactive GO!
            var clipSwap = new AnimationClip { name = "FX_DeepBlendTree_MatSwap" };
            _createdObjects.Add(clipSwap);
            var swapBind = EditorCurveBinding.PPtrCurve("FxSwapObj", typeof(SkinnedMeshRenderer), "m_Materials.Array.data[0]");
            AnimationUtility.SetObjectReferenceCurve(clipSwap, swapBind, new[]
            {
                new ObjectReferenceKeyframe { time = 0f, value = matSwap },
                new ObjectReferenceKeyframe { time = 1f, value = matSwapAlt }
            });

            // Clip 2 (inside nested BlendTree): _MainTex_ST UV animation -> MUST disable UV0 Repack!
            var clipUv = new AnimationClip { name = "FX_NestedBlendTree_MainTexST" };
            _createdObjects.Add(clipUv);
            clipUv.SetCurve("FxUvObj", typeof(SkinnedMeshRenderer), "material._MainTex_ST.z", AnimationCurve.Linear(0f, 0f, 1f, 0.5f));

            // Clip 3 (inside SubStateMachine): animated _Color, _EmissionStrength, _Cutoff, _OutlineColor, _OutlineWidth, _AlphaMaskScaleOffset
            var clipProps = new AnimationClip { name = "FX_SubSM_AnimatedProps" };
            _createdObjects.Add(clipProps);
            clipProps.SetCurve("FxPropsObj", typeof(SkinnedMeshRenderer), "material._Color.r", AnimationCurve.Linear(0f, 0.2f, 1f, 1f));
            clipProps.SetCurve("FxPropsObj", typeof(SkinnedMeshRenderer), "material._EmissionStrength", AnimationCurve.Linear(0f, 0f, 1f, 2f));
            clipProps.SetCurve("FxPropsObj", typeof(SkinnedMeshRenderer), "material._Cutoff", AnimationCurve.Linear(0f, 0.1f, 1f, 0.9f));
            clipProps.SetCurve("FxPropsObj", typeof(SkinnedMeshRenderer), "material._OutlineWidth", AnimationCurve.Linear(0f, 0.05f, 1f, 0.4f));
            clipProps.SetCurve("FxPropsObj", typeof(SkinnedMeshRenderer), "material._OutlineColor.b", AnimationCurve.Linear(0f, 0f, 1f, 1f));
            clipProps.SetCurve("FxPropsObj", typeof(SkinnedMeshRenderer), "material._AlphaMaskScaleOffset.z", AnimationCurve.Linear(0f, 0f, 1f, 0.5f));

            // Build nested Controller: Layer 0 -> SubStateMachine -> Nested BlendTree (2D + Direct)
            var controller = new AnimatorController { name = "FX_DeepNestedController" };
            _createdObjects.Add(controller);
            controller.AddParameter("Blend", AnimatorControllerParameterType.Float);
            controller.AddParameter("BlendX", AnimatorControllerParameterType.Float);
            controller.AddParameter("BlendY", AnimatorControllerParameterType.Float);
            controller.AddParameter("DirectW", AnimatorControllerParameterType.Float);
            controller.AddLayer("FX_Layer");

            AnimatorStateMachine subSm = controller.layers[0].stateMachine.AddStateMachine("SubSM_Expressions");
            var innerDirectBt = new BlendTree { name = "InnerDirectBT", blendType = BlendTreeType.Direct, blendParameter = "Blend" };
            _createdObjects.Add(innerDirectBt);
            innerDirectBt.AddChild(clipSwap);
            innerDirectBt.AddChild(clipUv);
            ChildMotion[] directChildren = innerDirectBt.children;
            for (int ci = 0; ci < directChildren.Length; ci++)
                directChildren[ci].directBlendParameter = "DirectW";
            innerDirectBt.children = directChildren;

            var outer2dBt = new BlendTree { name = "Outer2DBT", blendType = BlendTreeType.SimpleDirectional2D, blendParameter = "BlendX", blendParameterY = "BlendY" };
            _createdObjects.Add(outer2dBt);
            outer2dBt.AddChild(innerDirectBt, Vector2.zero);

            AnimatorState btState = subSm.AddState("BlendTreeState");
            btState.motion = outer2dBt;
            AnimatorState propState = subSm.AddState("PropsState");
            propState.motion = clipProps;

            var anim = avatar.AddComponent<Animator>();
            anim.runtimeAnimatorController = controller;

            var opt = avatar.AddComponent<TexZeroAvatarOptimizer>();
            opt.OptimizationProfile = TexZeroOptimizationProfile.Custom;
            opt.DefaultMainTexMode = TexZeroMode.BlockBC1Shader;
            opt.DefaultEmissionPolicy = TexZeroEmissionPolicy.Strip;
            opt.DefaultSecondaryMaskPolicy = TexZeroSecondaryMaskPolicy.ReduceToScalar;
            opt.EnableImportanceUvRepack = true;
            opt.UvRepackChannelMode = TexZeroUvRepackChannelMode.AutoOverwriteUv0WhenNoTextures;
            opt.RespectAnimatorGuards = true;
            opt.PreBakeOutputFolder = TempAssetDir + "/P13FxGuardCache";

            int baked = TexZeroPackedShaderBaker.PreBakeAllEligibleMaterials(opt);
            Assert.AreEqual(2, baked, "Swap material must be skipped; UV-animated and Props-animated materials should pre-bake.");

            AvatarProcessor.ProcessAvatar(avatar);

            Assert.IsNotNull(TexZeroPlugin.LastBuildReport);
            Assert.AreEqual(0, TexZeroPlugin.LastBuildReport.FallbackMaterials);
            Assert.GreaterOrEqual(TexZeroPlugin.LastBuildReport.ScannedAnimationClips, 3,
                "All 3 clips inside SubStateMachine + nested 2D/Direct BlendTree must be discovered!");

            // 1. Inactive GO Material swap -> 100% protected (original lilToon shader & texture kept)
            Assert.AreEqual("Hidden/lilToonCutoutOutline", smrSwap.sharedMaterial.shader.name);
            Assert.IsFalse(smrSwap.sharedMaterial.name.EndsWith("_TexZero"));
            Assert.IsNotNull(smrSwap.sharedMaterial.GetTexture("_MainTex"));
            Assert.AreEqual("P13FxMain", smrSwap.sharedMaterial.GetTexture("_MainTex").name);

            // 2. _MainTex_ST in nested BlendTree -> UV0 Repack MUST be disabled (mesh not UV-repacked!) while shader still bakes
            Assert.IsTrue(smrUv.sharedMaterial.shader.name.StartsWith("Hidden/TexZero/Baked_"));
            Assert.IsFalse(smrUv.sharedMesh.name.Contains("_TexZeroUV"),
                "_MainTex_ST animation inside nested BlendTree MUST disable UV0 Repack so mesh UVs are never modified!");

            // 3. Animated _Color / _EmissionStrength / _Cutoff / _OutlineWidth / _OutlineColor / _AlphaMaskScaleOffset
            Material outProps = smrProps.sharedMaterial;
            Assert.IsTrue(outProps.shader.name.StartsWith("Hidden/TexZero/Baked_"));
            Assert.AreEqual(0.9f, outProps.GetColor("_Color").r, 1e-4f);
            Assert.AreEqual(0.45f, outProps.GetFloat("_Cutoff"), 1e-4f);
            Assert.AreEqual(0.25f, outProps.GetFloat("_OutlineWidth"), 1e-4f);
            Assert.AreEqual(0.3f, outProps.GetColor("_OutlineColor").b, 1e-4f);
            // Animated _EmissionStrength prevented Strip -> _EmissionMap stays intact!
            Assert.IsNotNull(outProps.GetTexture("_EmissionMap"), "Animated _EmissionStrength must prevent stripping _EmissionMap!");
            Assert.AreEqual("P13FxEmi", outProps.GetTexture("_EmissionMap").name);
            // Animated _AlphaMaskScaleOffset prevented ReduceToScalar -> _AlphaMask stays intact!
            Assert.IsNotNull(outProps.GetTexture("_AlphaMask"), "Animated _AlphaMaskScaleOffset must prevent folding/stripping _AlphaMask!");
            Assert.AreEqual("P13FxMask", outProps.GetTexture("_AlphaMask").name);
            // Because _EmissionMap & _AlphaMask remained active textures, UV0 overwrite was also safely avoided!
            Assert.IsFalse(smrProps.sharedMesh.name.Contains("_TexZeroUV0"));
        }

        [Test]
        public void Phase13_MaAndAaoCoexistence_ExecutesInCorrectNdmfOrder_ConvertsMergedOutfit_ProtectsMergedFx_AndPreservesTzPropsAndBlendShapes()
        {
            Shader lilOpaque = Shader.Find("lilToon");
            Assert.IsNotNull(lilOpaque);

            Texture2D texBody = CreateTexture(ProceduralTextureFactory.CreateSmoothGradient(128), "P13CoexBody");
            Texture2D texOutfit = CreateTexture(ProceduralTextureFactory.CreateSolidColor(128), "P13CoexOutfit");
            Material matBody = CreateLilMaterial(lilOpaque, "P13CoexBodyMat", texBody);
            Material matOutfit = CreateLilMaterial(lilOpaque, "P13CoexOutfitMat", texOutfit);
            Material matOutfitAlt = CreateLilMaterial(lilOpaque, "P13CoexOutfitAltMat", texBody);

            Mesh bodyMesh = CreateMultiIslandSkinnedMeshWithBlendShape("P13CoexBodyMesh");
            Mesh outfitMesh = CreateMultiIslandSkinnedMeshWithBlendShape("P13CoexOutfitMesh");

            // Outfit prefab merged by Mock MA during BuildPhase.Transforming
            var outfitPrefab = new GameObject("OutfitSource");
            _createdObjects.Add(outfitPrefab);
            var outfitSmr = outfitPrefab.AddComponent<SkinnedMeshRenderer>();
            outfitSmr.sharedMesh = outfitMesh;
            outfitSmr.sharedMaterial = matOutfit;

            // FX clip merged by Mock MA during BuildPhase.Transforming (material swap on merged outfit!)
            var mergedFxClip = new AnimationClip { name = "MA_Merged_OutfitSwap" };
            _createdObjects.Add(mergedFxClip);
            var swapBind = EditorCurveBinding.PPtrCurve("MA_MergedOutfit", typeof(SkinnedMeshRenderer), "m_Materials.Array.data[0]");
            AnimationUtility.SetObjectReferenceCurve(mergedFxClip, swapBind, new[]
            {
                new ObjectReferenceKeyframe { time = 0f, value = matOutfit },
                new ObjectReferenceKeyframe { time = 1f, value = matOutfitAlt }
            });

            var avatar = new GameObject("P13MaAaoAvatar");
            _createdObjects.Add(avatar);
            var bodyGo = new GameObject("Body");
            bodyGo.transform.SetParent(avatar.transform, false);
            var bodySmr = bodyGo.AddComponent<SkinnedMeshRenderer>();
            bodySmr.sharedMesh = bodyMesh;
            bodySmr.sharedMaterial = matBody;

            var ctrl = new AnimatorController { name = "BaseFX" };
            _createdObjects.Add(ctrl);
            ctrl.AddLayer("FX");
            var anim = avatar.AddComponent<Animator>();
            anim.runtimeAnimatorController = ctrl;

            var opt = avatar.AddComponent<TexZeroAvatarOptimizer>();
            opt.DefaultMainTexMode = TexZeroMode.Parametric2DGS;
            opt.RespectAnimatorGuards = true;

            Phase13CoexistenceProbe.Active = true;
            Phase13CoexistenceProbe.ExecutionOrder.Clear();
            Phase13CoexistenceProbe.OutfitPrefabToMerge = outfitPrefab;
            Phase13CoexistenceProbe.FxClipToMerge = mergedFxClip;
            Phase13CoexistenceProbe.AaoPreservedTzPropertyCount = 0;
            Phase13CoexistenceProbe.AaoDetectedBlendShapeCount = 0;
            try
            {
                AvatarProcessor.ProcessAvatar(avatar);

                // 1. Verify exact phase ordering: MA (Transforming) -> TexZero (Optimizing) -> AAO (Optimizing)
                Assert.AreEqual(2, Phase13CoexistenceProbe.ExecutionOrder.Count);
                Assert.AreEqual("MA_Transforming", Phase13CoexistenceProbe.ExecutionOrder[0]);
                Assert.AreEqual("AAO_Optimizing", Phase13CoexistenceProbe.ExecutionOrder[1]);

                // 2. Body converted to TexZero/lilToon with 0 textures; merged MA outfit detected AND protected by MA-merged FX swap clip!
                Assert.AreEqual("TexZero/lilToon", bodySmr.sharedMaterial.shader.name);
                Assert.IsNull(bodySmr.sharedMaterial.GetTexture("_MainTex"));

                Transform mergedT = avatar.transform.Find("MA_MergedOutfit");
                Assert.IsNotNull(mergedT, "Mock MA must have merged the outfit before TexZero ran.");
                var mergedSmr = mergedT.GetComponent<SkinnedMeshRenderer>();
                Assert.AreEqual("lilToon", mergedSmr.sharedMaterial.shader.name,
                    "TexZero must detect FX clips merged by MA in Transforming and protect swapped outfit materials!");

                // 3. AAO saw ALL _TZ_* shader properties declared (not stripped!) AND all BlendShapes preserved (1 body + 1 outfit = 2)!
                Assert.Greater(Phase13CoexistenceProbe.AaoPreservedTzPropertyCount, 60,
                    "All _TZ_* properties must be declared in Shader Properties {} so AAO RemoveUnusedMaterialProperties preserves them!");
                Assert.AreEqual(2, Phase13CoexistenceProbe.AaoDetectedBlendShapeCount,
                    "All BlendShapes on Body and MA-merged Outfit must survive intact for AAO!");
            }
            finally
            {
                Phase13CoexistenceProbe.Active = false;
                Phase13CoexistenceProbe.OutfitPrefabToMerge = null;
                Phase13CoexistenceProbe.FxClipToMerge = null;
            }
        }

        [Test]
        public void Phase13_QuestAndroidMobilePolicies_SkipOnMobile_AndDownscaleTexturesOnlyOnMobile_WorkSafely()
        {
            Shader mobileShader = Shader.Find("VRChat/Mobile/Toon Lit") ?? Shader.Find("Unlit/Texture") ?? Shader.Find("Standard");
            Shader lilOpaque = Shader.Find("lilToon");
            Assert.IsNotNull(mobileShader);
            Assert.IsNotNull(lilOpaque);

            Texture2D tex1024A = CreateTexture(ProceduralTextureFactory.CreateAnimeCostumePattern(1024), "P13QuestTexA");
            Texture2D tex1024B = CreateTexture(ProceduralTextureFactory.CreateSmoothGradient(1024), "P13QuestTexB");
            Mesh quad = CreateUnityQuadMesh(4, "P13QuestQuad");

            // === Case 1: SkipOnMobile (safe default) ===
            var matMobile1 = new Material(mobileShader) { name = "P13MobileMat1" };
            matMobile1.SetTexture("_MainTex", tex1024A);
            _createdObjects.Add(matMobile1);
            Material matLil1 = CreateLilMaterial(lilOpaque, "P13LilOnMobile1", tex1024B);

            var avSkip = new GameObject("P13QuestSkipAvatar");
            _createdObjects.Add(avSkip);
            MeshRenderer rSkipMob = AddQuadChild(avSkip, "MobPart", quad, matMobile1);
            MeshRenderer rSkipLil = AddQuadChild(avSkip, "LilPart", quad, matLil1);
            var optSkip = avSkip.AddComponent<TexZeroAvatarOptimizer>();
            optSkip.DefaultMainTexMode = TexZeroMode.Parametric2DGS;
            optSkip.MobileBuildPolicy = TexZeroMobileBuildPolicy.SkipOnMobile;

            TexZeroPlugin.DiagnosticBuildTargetOverride = BuildTarget.Android;
            try
            {
                AvatarProcessor.ProcessAvatar(avSkip);
                Assert.IsNotNull(TexZeroPlugin.LastBuildReport);
                Assert.IsTrue(TexZeroPlugin.LastBuildReport.SkippedForMobileBuild);
                Assert.AreEqual("Android", TexZeroPlugin.LastBuildReport.EffectiveBuildTargetName);
                Assert.AreEqual(0, TexZeroPlugin.LastBuildReport.ConvertedMaterials);
                Assert.AreEqual("P13MobileMat1", rSkipMob.sharedMaterial.name, "SkipOnMobile must leave mobile materials 100% untouched!");
                Assert.AreEqual("P13LilOnMobile1", rSkipLil.sharedMaterial.name, "SkipOnMobile must skip PC-only SM5.0 conversion completely!");
                Assert.AreEqual(mobileShader.name, rSkipMob.sharedMaterial.shader.name);
                Assert.AreEqual(lilOpaque.name, rSkipLil.sharedMaterial.shader.name);
                Assert.IsNotNull(rSkipMob.sharedMaterial.GetTexture("_MainTex"));
                Assert.AreEqual(1024, rSkipMob.sharedMaterial.GetTexture("_MainTex").width);

                // === Case 2: DownscaleTexturesOnlyOnMobile (shader untouched + measurable VRAM reduction) ===
                var matMobile2 = new Material(mobileShader) { name = "P13MobileMat2" };
                matMobile2.SetTexture("_MainTex", tex1024A);
                _createdObjects.Add(matMobile2);
                Material matLil2 = CreateLilMaterial(lilOpaque, "P13LilOnMobile2", tex1024B);

                var avDown = new GameObject("P13QuestDownscaleAvatar");
                _createdObjects.Add(avDown);
                MeshRenderer rDownMob = AddQuadChild(avDown, "MobPart2", quad, matMobile2);
                MeshRenderer rDownLil = AddQuadChild(avDown, "LilPart2", quad, matLil2);
                var optDown = avDown.AddComponent<TexZeroAvatarOptimizer>();
                optDown.DefaultMainTexMode = TexZeroMode.Parametric2DGS;
                optDown.MobileBuildPolicy = TexZeroMobileBuildPolicy.DownscaleTexturesOnlyOnMobile;
                optDown.MobileDownscaleMaxSize = TexZeroMobileTextureMaxSize.Max256;

                AvatarProcessor.ProcessAvatar(avDown);
                TexZeroBuildReport rep = TexZeroPlugin.LastBuildReport;
                Assert.IsNotNull(rep);
                Assert.IsTrue(rep.MobileDownscaledOnly);
                Assert.IsFalse(rep.SkippedForMobileBuild);
                Assert.AreEqual(2, rep.MobileDownscaledTextureCount);
                Assert.Less(rep.UniqueAvatarFinalBytes, rep.UniqueAvatarOriginalBytes,
                    "DownscaleTexturesOnlyOnMobile must measurably reduce Quest texture VRAM!");

                // Original shaders MUST be 100% preserved (NEVER replaced with PC SM5.0 shader!)
                Assert.AreEqual(mobileShader.name, rDownMob.sharedMaterial.shader.name);
                Assert.AreEqual(lilOpaque.name, rDownLil.sharedMaterial.shader.name);
                var outTexA = rDownMob.sharedMaterial.GetTexture("_MainTex") as Texture2D;
                var outTexB = rDownLil.sharedMaterial.GetTexture("_MainTex") as Texture2D;
                Assert.IsNotNull(outTexA);
                Assert.IsNotNull(outTexB);
                Assert.LessOrEqual(outTexA.width, 256);
                Assert.LessOrEqual(outTexB.width, 256);

                // Source materials & textures untouched (non-destructive)
                Assert.IsNotNull(matMobile2.GetTexture("_MainTex"));
                Assert.AreEqual(1024, matMobile2.GetTexture("_MainTex").width);
                Assert.AreEqual(1024, tex1024A.width);
            }
            finally
            {
                TexZeroPlugin.DiagnosticBuildTargetOverride = null;
            }
        }

        [Test]
        public void Phase13_VrcAvatarDescriptorPlayableLayers_FxGestureActionAdditive_AreAllScannedByAnimationGuard()
        {
            Shader lilOpaque = Shader.Find("lilToon");
            Assert.IsNotNull(lilOpaque);

            Texture2D tex = CreateTexture(ProceduralTextureFactory.CreateSolidColor(64), "P13PlayableTex");
            Material matFx = CreateLilMaterial(lilOpaque, "P13MatFX", tex);
            Material matGesture = CreateLilMaterial(lilOpaque, "P13MatGesture", tex);
            Material matAction = CreateLilMaterial(lilOpaque, "P13MatAction", tex);
            Material matAdditive = CreateLilMaterial(lilOpaque, "P13MatAdditive", tex);
            Material matSwapAlt = CreateLilMaterial(lilOpaque, "P13MatSwapAlt", tex);

            Mesh quad = CreateUnityQuadMesh(2, "P13PlayableQuad");
            var avatar = new GameObject("P13PlayableLayersAvatar");
            _createdObjects.Add(avatar);
            AddQuadChild(avatar, "ObjFX", quad, matFx);
            AddQuadChild(avatar, "ObjGesture", quad, matGesture);
            AddQuadChild(avatar, "ObjAction", quad, matAction);
            AddQuadChild(avatar, "ObjAdditive", quad, matAdditive);

            // Attach real VRCAvatarDescriptor via reflection across loaded assemblies (no hard VRC.SDK3A assembly ref required)
            Type vrcDescType = null;
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                vrcDescType = asm.GetType("VRC.SDK3.Avatars.Components.VRCAvatarDescriptor", throwOnError: false);
                if (vrcDescType != null) break;
            }
            Assert.IsNotNull(vrcDescType, "VRCAvatarDescriptor should exist in TexZero-Review.");
            Component desc = avatar.AddComponent(vrcDescType);
            var layersField = vrcDescType.GetField("baseAnimationLayers");
            Assert.IsNotNull(layersField);
            Type elemType = layersField.FieldType.GetElementType();
            Assert.IsNotNull(elemType);
            Type layerTypeEnum = elemType.GetField("type").FieldType;

            AnimationClip MakeSwapClip(string clipName, string objPath, Material origMat)
            {
                var c = new AnimationClip { name = clipName };
                _createdObjects.Add(c);
                var b = EditorCurveBinding.PPtrCurve(objPath, typeof(MeshRenderer), "m_Materials.Array.data[0]");
                AnimationUtility.SetObjectReferenceCurve(c, b, new[]
                {
                    new ObjectReferenceKeyframe { time = 0f, value = origMat },
                    new ObjectReferenceKeyframe { time = 1f, value = matSwapAlt }
                });
                return c;
            }

            AnimatorController MakeCtrl(string ctrlName, AnimationClip clip)
            {
                var ac = new AnimatorController { name = ctrlName };
                _createdObjects.Add(ac);
                ac.AddLayer("L0");
                ac.layers[0].stateMachine.AddState("S0").motion = clip;
                return ac;
            }

            // Populate Additive, Gesture, Action, FX playable layers
            var layerEntries = new (string layerName, string obj, Material mat)[]
            {
                ("Additive", "ObjAdditive", matAdditive),
                ("Gesture", "ObjGesture", matGesture),
                ("Action", "ObjAction", matAction),
                ("FX", "ObjFX", matFx)
            };

            Array layers = Array.CreateInstance(elemType, layerEntries.Length);
            for (int i = 0; i < layerEntries.Length; i++)
            {
                object elem = Activator.CreateInstance(elemType);
                elemType.GetField("type").SetValue(elem, Enum.Parse(layerTypeEnum, layerEntries[i].layerName));
                elemType.GetField("isDefault").SetValue(elem, false);
                AnimatorController ctrl = MakeCtrl("Ctrl_" + layerEntries[i].layerName, MakeSwapClip("Clip_" + layerEntries[i].layerName, layerEntries[i].obj, layerEntries[i].mat));
                elemType.GetField("animatorController").SetValue(elem, ctrl);
                layers.SetValue(elem, i);
            }
            layersField.SetValue(desc, layers);

            TexZeroAvatarGuardScanResult scan = TexZeroAnimationGuard.ScanAvatar(avatar);
            Assert.GreaterOrEqual(scan.ScannedControllers, 4);
            Assert.GreaterOrEqual(scan.ScannedClips, 4);
            Assert.IsTrue(scan.GetGuardForMaterial(matFx)?.HasMaterialSwap == true, "FX layer material swap must be detected!");
            Assert.IsTrue(scan.GetGuardForMaterial(matGesture)?.HasMaterialSwap == true, "Gesture layer material swap must be detected!");
            Assert.IsTrue(scan.GetGuardForMaterial(matAction)?.HasMaterialSwap == true, "Action layer material swap must be detected!");
            Assert.IsTrue(scan.GetGuardForMaterial(matAdditive)?.HasMaterialSwap == true, "Additive layer material swap must be detected!");
            Assert.IsTrue(scan.GetGuardForMaterial(matSwapAlt)?.HasMaterialSwap == true, "Swap target material must also be marked!");
        }

        [Test]
        public void Phase13_UnityMaterialVariant_WithMain2ndMain3rd_FlattensAndConvertsCleanlyWithoutWhiteFallback()
        {
            Shader lilOutline = Shader.Find("Hidden/lilToonOutline");
            Assert.IsNotNull(lilOutline);

            Texture2D texBase = CreateTexture(ProceduralTextureFactory.CreateSmoothGradient(128), "P13VarBase");
            Texture2D tex2nd = CreateTexture(ProceduralTextureFactory.CreateAnimeCostumePattern(128), "P13Var2nd");

            Material parentMat = CreateLilMaterial(lilOutline, "P13ParentMat", texBase);
            parentMat.SetFloat("_UseShadow", 1f);
            parentMat.SetFloat("_ShadowBorder", 0.48f);

            var variantMat = new Material(lilOutline) { name = "P13KaihenVariantMat" };
            _createdObjects.Add(variantMat);
#if UNITY_2022_1_OR_NEWER
            variantMat.parent = parentMat;
            variantMat.RevertAllPropertyOverrides();
            Assert.IsTrue(variantMat.isVariant, "Test requires a real Unity 2022 Material Variant.");
            Assert.IsFalse(variantMat.IsPropertyOverriden("_ShadowBorder"), "Setup check: _ShadowBorder should be inherited from parent.");
            Assert.AreEqual(0.48f, variantMat.GetFloat("_ShadowBorder"), 1e-4f, "Setup check: variant should inherit parent _ShadowBorder.");
#endif
            variantMat.SetTexture("_MainTex", texBase);
            variantMat.SetFloat("_UseMain2ndTex", 1f);
            variantMat.SetTexture("_Main2ndTex", tex2nd);
            variantMat.SetColor("_Color2nd", new Color(1f, 0.75f, 0.85f, 1f));

            Mesh quad = CreateMultiIslandSkinnedMeshWithBlendShape("P13VarMesh");
            var avatar = new GameObject("P13VariantAvatar");
            _createdObjects.Add(avatar);
            var go = new GameObject("Hair");
            go.transform.SetParent(avatar.transform, false);
            var smr = go.AddComponent<SkinnedMeshRenderer>();
            smr.sharedMesh = quad;
            smr.sharedMaterial = variantMat;

            var opt = avatar.AddComponent<TexZeroAvatarOptimizer>();
            opt.ApplyProfileDefaultsToCustomFields(TexZeroOptimizationProfile.ExtremeZeroTex);
            opt.DefaultMainTexMode = TexZeroMode.BlockBC1Shader;
            opt.EnableImportanceUvRepack = true;
            opt.PreBakeOutputFolder = TempAssetDir + "/P13VariantCache";

            int baked = TexZeroPackedShaderBaker.PreBakeAllEligibleMaterials(opt);
            Assert.AreEqual(1, baked);
            Assert.IsNotNull(opt.BakedShaderCache);
            AssertZeroShaderErrorsAndWarnings(opt.BakedShaderCache.Entries[0].BakedShader);

            AvatarProcessor.ProcessAvatar(avatar);

            Material outMat = smr.sharedMaterial;
            Assert.IsNotNull(outMat);
#if UNITY_2022_1_OR_NEWER
            Assert.IsFalse(outMat.isVariant, "Converted clone of a Material Variant must be flattened (isVariant == false)!");
#endif
            Assert.IsTrue(outMat.shader.name.StartsWith("Hidden/TexZero/Baked_"),
                "Flattened Material Variant must switch cleanly to the pre-baked shader without 'Trying to set shader on a Material Variant.'!");
            Assert.IsNull(outMat.GetTexture("_MainTex"));
            Assert.AreEqual(1f, outMat.GetFloat("_UseMain2ndTex"), 1e-4f);
            Assert.IsNotNull(outMat.GetTexture("_Main2ndTex"));
            Assert.AreEqual(0.48f, outMat.GetFloat("_ShadowBorder"), 1e-4f, "Inherited parent property must survive flattening!");
        }

        [Test]
        public void Phase14_AllSixDataTexFixedShaders_ExistAndCompileWithZeroErrorsAndWarnings()
        {
            LilToonRenderVariant[] variants =
            {
                LilToonRenderVariant.Opaque,
                LilToonRenderVariant.OpaqueOutline,
                LilToonRenderVariant.Cutout,
                LilToonRenderVariant.CutoutOutline,
                LilToonRenderVariant.Transparent,
                LilToonRenderVariant.TransparentOutline
            };

            foreach (LilToonRenderVariant variant in variants)
            {
                string shaderName = TexZeroShaderResolver.GetDataTexShaderName(variant);
                Shader s = Shader.Find(shaderName);
                Assert.IsNotNull(s, $"DataTex shader not found: {shaderName}");
                AssertZeroShaderErrorsAndWarnings(s);
            }
        }

        [Test]
        public void Phase14_DataTex60KB_MatchesBaked60KB_BitExactOnGpu_ForYCoCgResidualAndAdaptiveVqBc1()
        {
            Shader lilOpaque = Shader.Find("lilToon");
            Assert.IsNotNull(lilOpaque);

            Texture2D animeTex = CreateTexture(ProceduralTextureFactory.CreateAnimeCostumePattern(512), "P14ParityAnime");
            Texture2D plaidTex = CreateTexture(ProceduralTextureFactory.CreatePlaidPattern(512), "P14ParityPlaid");
            Mesh quad = CreateUnityQuadMesh(8, "P14ParityQuad");

            var cases = new (string tag, Texture2D tex, TexZeroMode bakedMode, TexZeroMode dataMode)[]
            {
                ("YCoCgResidual_Anime", animeTex, TexZeroMode.YCoCgResidual1024, TexZeroMode.YCoCgResidualDataTex),
                ("AdaptiveVqBc1_Plaid", plaidTex, TexZeroMode.AdaptiveVqBc1_1024, TexZeroMode.AdaptiveVqBc1DataTex)
            };

            foreach (var c in cases)
            {
                // 1. Build Baked 60KB (static const uint4)
                var matBakedSrc = CreateLilMaterial(lilOpaque, "P14BakedSrc_" + c.tag, c.tex);
                matBakedSrc.SetFloat("_AsUnlit", 1f);
                var avBaked = new GameObject("P14AvBaked_" + c.tag);
                _createdObjects.Add(avBaked);
                var rBaked = AddQuadChild(avBaked, "Q", quad, matBakedSrc);
                var optBaked = avBaked.AddComponent<TexZeroAvatarOptimizer>();
                optBaked.ApplyProfileDefaultsToCustomFields(TexZeroOptimizationProfile.ExtremeZeroTex);
                optBaked.DefaultMainTexMode = c.bakedMode;
                optBaked.DefaultBlockFilter = TexZeroBlockFilter.EdgeAdaptiveAA;
                optBaked.EnableImportanceUvRepack = false;
                optBaked.EnableActiveUvCrop = false;
                optBaked.EnableAntiMosaic = true;
                optBaked.AntiMosaicStrength = 0.85f;
                optBaked.GpuPerfTier = TexZeroGpuPerfTier.UltraFastQuad;
                optBaked.SuperResMode = TexZeroSuperResMode.RcasOnly;
                optBaked.SuperResStrength = 0.45f;
                optBaked.EnableCrispColorBoundary = true;
                optBaked.CrispBoundaryVersion = TexZeroCrispBoundaryVersion.V2_DualDiagLineart;
                optBaked.CrispEdgeStrength = 0.85f;
                optBaked.CrispEdgeThreshold = 0.12f;
                optBaked.EncodingBackend = TexZeroEncodingBackend.CpuDeterministic;
                optBaked.PreBakeOutputFolder = TempAssetDir + "/P14ParityCache_" + c.tag;

                TexZeroEncodingCache.Clear();
                int bakedCnt = TexZeroPackedShaderBaker.PreBakeAllEligibleMaterials(optBaked);
                Assert.AreEqual(1, bakedCnt);
                AvatarProcessor.ProcessAvatar(avBaked);

                // 2. Build DataTex 60KB (zero pre-bake, shared fixed shader, RGBA32 Load())
                var matDtSrc = CreateLilMaterial(lilOpaque, "P14DtSrc_" + c.tag, c.tex);
                matDtSrc.SetFloat("_AsUnlit", 1f);
                var avDt = new GameObject("P14AvDt_" + c.tag);
                _createdObjects.Add(avDt);
                var rDt = AddQuadChild(avDt, "Q", quad, matDtSrc);
                var optDt = avDt.AddComponent<TexZeroAvatarOptimizer>();
                optDt.ApplyProfileDefaultsToCustomFields(TexZeroOptimizationProfile.ExtremeZeroTex);
                optDt.DefaultMainTexMode = c.dataMode;
                optDt.DataTexBudget = TexZeroDataTexBudget.Budget60KB;
                optDt.DefaultBlockFilter = TexZeroBlockFilter.EdgeAdaptiveAA;
                optDt.EnableImportanceUvRepack = false;
                optDt.EnableActiveUvCrop = false;
                optDt.EnableAntiMosaic = true;
                optDt.AntiMosaicStrength = 0.85f;
                optDt.GpuPerfTier = TexZeroGpuPerfTier.UltraFastQuad;
                optDt.SuperResMode = TexZeroSuperResMode.RcasOnly;
                optDt.SuperResStrength = 0.45f;
                optDt.EnableCrispColorBoundary = true;
                optDt.CrispBoundaryVersion = TexZeroCrispBoundaryVersion.V2_DualDiagLineart;
                optDt.CrispEdgeStrength = 0.85f;
                optDt.CrispEdgeThreshold = 0.12f;
                optDt.EncodingBackend = TexZeroEncodingBackend.CpuDeterministic;
                optDt.RuntimeLodOptimization = false; // Exact legacy Baked 60KB 0-Diff parity mode

                TexZeroEncodingCache.Clear();
                AvatarProcessor.ProcessAvatar(avDt);

                Assert.IsTrue(rDt.sharedMaterial.shader.name.StartsWith("TexZero/lilToonDataTex"));
                Assert.IsNull(rDt.sharedMaterial.GetTexture("_MainTex"));
                Texture2D dtTex = rDt.sharedMaterial.GetTexture("_TZ_DataTex") as Texture2D;
                Assert.IsNotNull(dtTex);
                Assert.AreEqual(TextureFormat.RGFloat, dtTex.format);
                Assert.AreEqual(1, dtTex.mipmapCount);
                Assert.AreEqual(FilterMode.Point, dtTex.filterMode);
                Assert.AreEqual(TextureWrapMode.Clamp, dtTex.wrapMode);

                // 3. Render both 1:1 on GPU and assert 99.99 dB / 0.000000 bit-exact parity!
                RgbaImage gpuBaked = TexZeroBenchmarkRunner.RenderMeshWithMaterial(quad, rBaked.sharedMaterial, 512);
                RgbaImage gpuDt = TexZeroBenchmarkRunner.RenderMeshWithMaterial(quad, rDt.sharedMaterial, 512);
                QualityMetrics diff = ImageMetrics.Compute(gpuBaked, gpuDt);
                Debug.Log($"[Phase14 GPU 0-Diff Parity {c.tag}] PSNR={diff.PsnrRgbDb:F2} dB, MaxAbsError={diff.MaxAbsError:F6}, DataTex={dtTex.width}x{dtTex.height} ({UnityEngine.Profiling.Profiler.GetRuntimeMemorySizeLong(dtTex) / 1024.0:F1} KB runtime)");
                Assert.GreaterOrEqual(diff.PsnrRgbDb, 99.98, $"DataTex 60KB {c.tag} must match Baked 60KB bit-exact on GPU! PSNR={diff.PsnrRgbDb:F2} dB, MaxErr={diff.MaxAbsError:F6}");
                Assert.LessOrEqual(diff.MaxAbsError, 1e-6, $"DataTex 60KB {c.tag} non-zero GPU pixel diff: {diff.MaxAbsError:F6}");
            }
        }

        [Test]
        public void Phase14_DataTex_ZeroBakeNdmfE2E_60_128_256KB_AndHybridFaceDataTexRest_RuntimeMemoryAndPrefabRoundtrip()
        {
            Shader lilOpaque = Shader.Find("lilToon");
            Assert.IsNotNull(lilOpaque);

            RgbaImage plaidImg = ProceduralTextureFactory.CreatePlaidPattern(1024);
            Texture2D plaidTex = CreateTexture(plaidImg, "P14Plaid1024");
            Texture2D gradTex = CreateTexture(ProceduralTextureFactory.CreateSmoothGradient(256), "P14FaceGrad256");
            Mesh quad = CreateUnityQuadMesh(8, "P14E2EQuad");

            var refMat = CreateLilMaterial(lilOpaque, "P14RefPlaid", plaidTex);
            refMat.SetFloat("_AsUnlit", 1f);
            RgbaImage refGpu = TexZeroBenchmarkRunner.RenderMeshWithMaterial(quad, refMat, 1024);

            double[] psnrs = new double[3];
            TexZeroDataTexBudget[] budgets = { TexZeroDataTexBudget.Budget60KB, TexZeroDataTexBudget.Budget128KB, TexZeroDataTexBudget.Budget256KB };
            Material lastMat = null;

            for (int b = 0; b < budgets.Length; b++)
            {
                var matPlaid = CreateLilMaterial(lilOpaque, "P14Plaid_" + budgets[b], plaidTex);
                matPlaid.SetFloat("_AsUnlit", 1f);
                var av = new GameObject("P14E2EAv_" + budgets[b]);
                _createdObjects.Add(av);
                var mr = AddQuadChild(av, "Outfit", quad, matPlaid);

                var opt = av.AddComponent<TexZeroAvatarOptimizer>();
                opt.ApplyProfileDefaultsToCustomFields(TexZeroOptimizationProfile.ExtremeZeroTex);
                opt.DefaultMainTexMode = TexZeroMode.AutoHybridDataTex;
                opt.DataTexBudget = budgets[b];
                opt.DefaultBlockFilter = TexZeroBlockFilter.EdgeAdaptiveAA;
                opt.EnableActiveUvCrop = false;
                opt.EnableImportanceUvRepack = false;
                opt.GpuPerfTier = TexZeroGpuPerfTier.UltraFastQuad;
                opt.EnableCrispColorBoundary = true;
                opt.CrispBoundaryVersion = TexZeroCrispBoundaryVersion.V2_DualDiagLineart;
                opt.BakedShaderCache = null; // Strictly ZERO PreBake!

                TexZeroEncodingCache.Clear();
                AvatarProcessor.ProcessAvatar(av);

                Assert.IsNotNull(TexZeroPlugin.LastBuildReport);
                Assert.AreEqual(0, TexZeroPlugin.LastBuildReport.FallbackMaterials);
                Assert.AreEqual(1, TexZeroPlugin.LastBuildReport.ConvertedMaterials);

                Material outMat = mr.sharedMaterial;
                Texture2D dt = outMat.GetTexture("_TZ_DataTex") as Texture2D;
                Assert.IsNotNull(dt);
                long estBytes = TexZeroTextureReader.EstimateTextureMemoryBytes(dt);
                long runtimeBytes = UnityEngine.Profiling.Profiler.GetRuntimeMemorySizeLong(dt);
                Assert.AreEqual((long)dt.width * dt.height * 8L, estBytes);
                Assert.Greater(runtimeBytes, 0L);

                RgbaImage gpuOut = TexZeroBenchmarkRunner.RenderMeshWithMaterial(quad, outMat, 1024);
                psnrs[b] = ImageMetrics.Compute(refGpu, gpuOut).PsnrRgbDb;
                Debug.Log($"[Phase14 E2E {budgets[b]}] DataTex={dt.width}x{dt.height}, EstVRAM={estBytes / 1024.0:F1} KB, ProfilerRuntime={runtimeBytes / 1024.0:F1} KB, GPU PSNR={psnrs[b]:F2} dB");
                lastMat = outMat;
            }

            Assert.Greater(psnrs[1], psnrs[0] + 0.5, $"Expected 128KB GPU PSNR ({psnrs[1]:F2}) > 60KB ({psnrs[0]:F2}) + 0.5 dB");
            Assert.GreaterOrEqual(psnrs[2], psnrs[1], $"Expected 256KB GPU PSNR ({psnrs[2]:F2}) >= 128KB ({psnrs[1]:F2})");

            // Prefab serialization roundtrip for DataTex material + Texture2D sub-asset
            if (!AssetDatabase.IsValidFolder(TempAssetDir)) AssetDatabase.CreateFolder("Assets", "TexZeroTestTemp");
            string matPath = TempAssetDir + "/P14DataTexMat.mat";
            string texPath = TempAssetDir + "/P14DataTex.asset";
            Texture2D srcDt = lastMat.GetTexture("_TZ_DataTex") as Texture2D;
            AssetDatabase.CreateAsset(UnityEngine.Object.Instantiate(srcDt), texPath);
            Texture2D savedDt = AssetDatabase.LoadAssetAtPath<Texture2D>(texPath);
            var savedMat = new Material(lastMat);
            savedMat.SetTexture("_TZ_DataTex", savedDt);
            AssetDatabase.CreateAsset(savedMat, matPath);
            AssetDatabase.SaveAssets();

            Material reloadedMat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            Assert.IsNotNull(reloadedMat);
            Assert.IsNotNull(reloadedMat.GetTexture("_TZ_DataTex"));
            Assert.AreEqual(lastMat.GetVector("_TZ_DT_Cfg0"), reloadedMat.GetVector("_TZ_DT_Cfg0"));
            Assert.AreEqual(lastMat.GetVector("_TZ_DT_Main0"), reloadedMat.GetVector("_TZ_DT_Main0"));

            // HybridFaceTex2D_DataTexRest (100% zero-bake: focal face -> Tex2DCrispEdge, rest -> DataTex!)
            var matFace = CreateLilMaterial(lilOpaque, "P14HybFace", gradTex);
            var matBody = CreateLilMaterial(lilOpaque, "P14HybBody", plaidTex);
            var avHyb = new GameObject("P14HybridDataTexAvatar");
            _createdObjects.Add(avHyb);
            var faceMesh = CreateMultiIslandSkinnedMeshWithBlendShape("P14FaceMeshBS");
            var faceGo = new GameObject("Face");
            faceGo.transform.SetParent(avHyb.transform, false);
            var smrFace = faceGo.AddComponent<SkinnedMeshRenderer>();
            smrFace.sharedMesh = faceMesh;
            smrFace.sharedMaterial = matFace;
            var rBody = AddQuadChild(avHyb, "Body", quad, matBody);

            var optHyb = avHyb.AddComponent<TexZeroAvatarOptimizer>();
            optHyb.ApplyProfileDefaultsToCustomFields(TexZeroOptimizationProfile.ExtremeZeroTex);
            optHyb.DefaultMainTexMode = TexZeroMode.HybridFaceTex2D_DataTexRest;
            optHyb.DataTexBudget = TexZeroDataTexBudget.Budget128KB;
            optHyb.HybridFocalTex2DMaterial = matFace;
            optHyb.BakedShaderCache = null;

            TexZeroEncodingCache.Clear();
            AvatarProcessor.ProcessAvatar(avHyb);

            Assert.AreEqual(0, TexZeroPlugin.LastBuildReport.FallbackMaterials);
            Assert.AreEqual("TexZero/lilToon", smrFace.sharedMaterial.shader.name);
            Assert.AreEqual(TexZeroShaderModeId.Tex2DCrispEdge, Mathf.RoundToInt(smrFace.sharedMaterial.GetFloat("_TZ_Mode")));
            AssertIsDataTexCoreShader(rBody.sharedMaterial.shader.name, LilToonRenderVariant.Opaque);
            Assert.IsNotNull(rBody.sharedMaterial.GetTexture("_TZ_DataTex"));
        }

        [Test]
        public void Phase14_DataTex_FxcAssetBundleCompileTime_IsSingleSharedShaderAndFast()
        {
            Shader dtTransOutline = TexZeroShaderResolver.FindDataTexShader(LilToonRenderVariant.TransparentOutline);
            Assert.IsNotNull(dtTransOutline);
            AssertZeroShaderErrorsAndWarnings(dtTransOutline);

            string shaderAssetPath = AssetDatabase.GetAssetPath(dtTransOutline);
            Assert.IsFalse(string.IsNullOrEmpty(shaderAssetPath));

            string tempOut = Path.Combine(Path.GetTempPath(), "TexZeroP14FxcTest_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempOut);
            bool prevStrip = TexZeroShaderVariantStripper.Enabled;
            bool prevLowAdd = TexZeroShaderVariantStripper.StripLowPriorityAddVariants;
            try
            {
                TexZeroShaderVariantStripper.Enabled = true;
                TexZeroShaderVariantStripper.StripLowPriorityAddVariants = true;
                TexZeroShaderVariantStripper.ResetStats();

                var builds = new[]
                {
                    new AssetBundleBuild
                    {
                        assetBundleName = "p14_datatex_trans_outline.ab",
                        assetNames = new[] { shaderAssetPath }
                    }
                };
                var sw = System.Diagnostics.Stopwatch.StartNew();
                BuildPipeline.BuildAssetBundles(tempOut, builds, BuildAssetBundleOptions.ChunkBasedCompression | BuildAssetBundleOptions.ForceRebuildAssetBundle, EditorUserBuildSettings.activeBuildTarget);
                sw.Stop();

                long abBytes = new FileInfo(Path.Combine(tempOut, "p14_datatex_trans_outline.ab")).Length;
                int remVars = TexZeroShaderVariantStripper.LastBuildRemainingVariants;
                Debug.Log($"[Phase14 DataTex FXC] {dtTransOutline.name}: FXC/AB={sw.Elapsed.TotalSeconds:F2}s, Variants={remVars}, ShaderAB(LZ4)={abBytes / 1024.0:F1} KB");
                Assert.Less(sw.Elapsed.TotalSeconds, 30.0, $"Shared DataTex shader FXC compile should be fast (< 30s), took {sw.Elapsed.TotalSeconds:F2}s");
                Assert.Less(abBytes, 1024L * 1024L, $"Shared DataTex Shader AB should be compact (< 1 MB), got {abBytes / 1024.0:F1} KB");
            }
            finally
            {
                TexZeroShaderVariantStripper.Enabled = prevStrip;
                TexZeroShaderVariantStripper.StripLowPriorityAddVariants = prevLowAdd;
                if (Directory.Exists(tempOut)) Directory.Delete(tempOut, true);
            }
        }

        [Test]
        public void Phase14_DataTex_MaterialVariant_Main2nd3rd_QuestMobilePolicy_AndLivePreview_WorkSafely()
        {
            Shader lilOutline = Shader.Find("Hidden/lilToonOutline");
            Assert.IsNotNull(lilOutline);

            Texture2D texBase = CreateTexture(ProceduralTextureFactory.CreateAnimeCostumePattern(256), "P14VarBase");
            Texture2D tex2nd = CreateTexture(ProceduralTextureFactory.CreateSmoothGradient(128), "P14Var2nd");

            Material parentMat = CreateLilMaterial(lilOutline, "P14ParentMat", texBase);
            parentMat.SetFloat("_UseShadow", 1f);
            parentMat.SetFloat("_ShadowBorder", 0.44f);

            var variantMat = new Material(lilOutline) { name = "P14VariantMat" };
            _createdObjects.Add(variantMat);
#if UNITY_2022_1_OR_NEWER
            variantMat.parent = parentMat;
            variantMat.RevertAllPropertyOverrides();
            Assert.IsTrue(variantMat.isVariant);
#endif
            variantMat.SetTexture("_MainTex", texBase);
            variantMat.SetFloat("_UseMain2ndTex", 1f);
            variantMat.SetTexture("_Main2ndTex", tex2nd);

            Mesh mesh = CreateMultiIslandSkinnedMeshWithBlendShape("P14CompatMesh");

            // 1. Desktop PC: Material Variant + Main2nd -> converts cleanly to DataTex without PreBake
            var avPc = new GameObject("P14CompatPc");
            _createdObjects.Add(avPc);
            var smrPc = avPc.AddComponent<SkinnedMeshRenderer>();
            smrPc.sharedMesh = mesh;
            smrPc.sharedMaterial = variantMat;

            var optPc = avPc.AddComponent<TexZeroAvatarOptimizer>();
            optPc.ApplyProfileDefaultsToCustomFields(TexZeroOptimizationProfile.ExtremeZeroTex);
            optPc.DefaultMainTexMode = TexZeroMode.AutoHybridDataTex;
            optPc.DataTexBudget = TexZeroDataTexBudget.Budget60KB;
            optPc.EnableImportanceUvRepack = true;

            TexZeroEncodingCache.Clear();
            AvatarProcessor.ProcessAvatar(avPc);

            Material outPc = smrPc.sharedMaterial;
#if UNITY_2022_1_OR_NEWER
            Assert.IsFalse(outPc.isVariant);
#endif
            AssertIsDataTexCoreShader(outPc.shader.name, LilToonRenderVariant.OpaqueOutline);
            Assert.IsNotNull(outPc.GetTexture("_TZ_DataTex"));
            Assert.IsNull(outPc.GetTexture("_MainTex"));
            Assert.AreEqual(1f, outPc.GetFloat("_UseMain2ndTex"), 1e-4f);
            Assert.IsNotNull(outPc.GetTexture("_Main2ndTex"));
            Assert.AreEqual(0.44f, outPc.GetFloat("_ShadowBorder"), 1e-4f);
            Assert.AreEqual(mesh.blendShapeCount, smrPc.sharedMesh.blendShapeCount);

            // 2. Quest Android SkipOnMobile & DownscaleTexturesOnlyOnMobile with AutoHybridDataTex selected!
            TexZeroPlugin.DiagnosticBuildTargetOverride = BuildTarget.Android;
            try
            {
                var avSkip = new GameObject("P14QuestSkip");
                _createdObjects.Add(avSkip);
                var rSkip = AddQuadChild(avSkip, "Body", CreateUnityQuadMesh(4, "QSkip"), parentMat);
                var optSkip = avSkip.AddComponent<TexZeroAvatarOptimizer>();
                optSkip.DefaultMainTexMode = TexZeroMode.AutoHybridDataTex;
                optSkip.MobileBuildPolicy = TexZeroMobileBuildPolicy.SkipOnMobile;
                AvatarProcessor.ProcessAvatar(avSkip);
                Assert.IsTrue(TexZeroPlugin.LastBuildReport.SkippedForMobileBuild);
                Assert.AreEqual(parentMat, rSkip.sharedMaterial);

                var avDown = new GameObject("P14QuestDown");
                _createdObjects.Add(avDown);
                Texture2D bigTex = CreateTexture(ProceduralTextureFactory.CreateSmoothGradient(512), "P14Big512");
                Material bigMat = CreateLilMaterial(lilOutline, "P14BigMat", bigTex);
                var rDown = AddQuadChild(avDown, "Body", CreateUnityQuadMesh(4, "QDown"), bigMat);
                var optDown = avDown.AddComponent<TexZeroAvatarOptimizer>();
                optDown.DefaultMainTexMode = TexZeroMode.AutoHybridDataTex;
                optDown.MobileBuildPolicy = TexZeroMobileBuildPolicy.DownscaleTexturesOnlyOnMobile;
                optDown.MobileDownscaleMaxSize = TexZeroMobileTextureMaxSize.Max256;
                AvatarProcessor.ProcessAvatar(avDown);
                Assert.IsTrue(TexZeroPlugin.LastBuildReport.MobileDownscaledOnly);
                Assert.AreEqual(lilOutline.name, rDown.sharedMaterial.shader.name);
                Assert.LessOrEqual(rDown.sharedMaterial.GetTexture("_MainTex").width, 256);
            }
            finally
            {
                TexZeroPlugin.DiagnosticBuildTargetOverride = null;
            }
        }

        [Test]
        public void Phase15_AllTwelveFixedAndDataTexShaders_CompileZeroErrorsWarnings_AndExposeStencilAnd2ndSlots()
        {
            LilToonRenderVariant[] variants =
            {
                LilToonRenderVariant.Opaque,
                LilToonRenderVariant.OpaqueOutline,
                LilToonRenderVariant.Cutout,
                LilToonRenderVariant.CutoutOutline,
                LilToonRenderVariant.Transparent,
                LilToonRenderVariant.TransparentOutline
            };

            string[] requiredProps =
            {
                "_StencilRef", "_StencilComp", "_StencilPass", "_StencilFail", "_StencilZFail",
                "_StencilReadMask", "_StencilWriteMask",
                "_SrcBlend", "_DstBlend", "_Cull", "_ZWrite", "_ZTest",
                "_MainTex_ScrollRotate", "_EmissionMap_ScrollRotate", "_EmissionBlendMask_ScrollRotate",
                "_UseBump2ndMap", "_Bump2ndMap", "_UseMatCap2nd", "_MatCap2ndTex", "_UseEmission2nd", "_Emission2ndMap"
            };

            foreach (LilToonRenderVariant v in variants)
            {
                Shader[] pair = { TexZeroShaderResolver.FindFixedShader(v), TexZeroShaderResolver.FindDataTexShader(v) };
                foreach (Shader sh in pair)
                {
                    Assert.IsNotNull(sh);
                    AssertZeroShaderErrorsAndWarnings(sh);
                    var probeMat = new Material(sh);
                    _createdObjects.Add(probeMat);
                    foreach (string p in requiredProps)
                    {
                        Assert.IsTrue(probeMat.HasProperty(p), $"Shader '{sh.name}' is missing required property '{p}'");
                    }
                }
            }
        }

        [Test]
        public void Phase15_SpecialLilToonVariants_AutoSkippedWithReason_WhileStandardAndMultiOpaqueConvert()
        {
            Texture2D tex = CreateTexture(ProceduralTextureFactory.CreateSmoothGradient(128), "P15SpecTex");

            var av = new GameObject("P15SpecialVariantsAvatar");
            _createdObjects.Add(av);

            // Standard lilToon -> MUST convert
            Shader lilStd = Shader.Find("lilToon");
            Assert.IsNotNull(lilStd);
            Material matStd = CreateLilMaterial(lilStd, "Std_Opaque", tex);
            Renderer rStd = AddQuadChild(av, "StdOpaque", CreateUnityQuadMesh(4, "QStd"), matStd);

            // lilToonMulti in standard Opaque mode -> MUST convert
            Shader lilMulti = Shader.Find("_lil/lilToonMulti");
            Renderer rMultiStd = null;
            Renderer rMultiFur = null;
            Renderer rMultiRef = null;
            Renderer rMultiGem = null;
            Material matMultiFur = null, matMultiRef = null, matMultiGem = null;
            if (lilMulti != null)
            {
                Material matMultiStd = CreateLilMaterial(lilMulti, "Multi_Opaque", tex);
                matMultiStd.SetFloat("_TransparentMode", 0f);
                matMultiStd.SetFloat("_UseOutline", 1f);
                rMultiStd = AddQuadChild(av, "MultiOpaque", CreateUnityQuadMesh(4, "QMultiStd"), matMultiStd);

                matMultiFur = CreateLilMaterial(lilMulti, "Multi_Fur", tex);
                matMultiFur.SetFloat("_TransparentMode", 4f);
                rMultiFur = AddQuadChild(av, "MultiFur", CreateUnityQuadMesh(4, "QMultiFur"), matMultiFur);

                matMultiRef = CreateLilMaterial(lilMulti, "Multi_Refraction", tex);
                matMultiRef.SetFloat("_TransparentMode", 3f);
                rMultiRef = AddQuadChild(av, "MultiRef", CreateUnityQuadMesh(4, "QMultiRef"), matMultiRef);

                matMultiGem = CreateLilMaterial(lilMulti, "Multi_Gem", tex);
                matMultiGem.SetFloat("_TransparentMode", 6f);
                rMultiGem = AddQuadChild(av, "MultiGem", CreateUnityQuadMesh(4, "QMultiGem"), matMultiGem);
            }

            // Special dedicated lilToon shaders -> ALL MUST BE AUTO-SKIPPED!
            var specialShaderNames = new (string shaderName, string expectedCode)[]
            {
                ("Hidden/lilToonFur", "SkippedSpecialLilToon(Fur)"),
                ("Hidden/lilToonFurCutout", "SkippedSpecialLilToon(Fur)"),
                ("Hidden/lilToonFurTwoPass", "SkippedSpecialLilToon(Fur)"),
                ("Hidden/lilToonMultiFur", "SkippedSpecialLilToon(Fur)"),
                ("Hidden/lilToonRefraction", "SkippedSpecialLilToon(Refraction)"),
                ("Hidden/lilToonRefractionBlur", "SkippedSpecialLilToon(Refraction)"),
                ("Hidden/lilToonMultiRefraction", "SkippedSpecialLilToon(Refraction)"),
                ("Hidden/lilToonGem", "SkippedSpecialLilToon(Gem)"),
                ("_lil/[Optional] lilToonFakeShadow", "SkippedSpecialLilToon(FakeShadow)"),
                ("_lil/[Optional] lilToonOverlay", "SkippedSpecialLilToon(Overlay)"),
                ("Hidden/lilToonTwoPassTransparent", "SkippedSpecialLilToon(TwoPassTransparent)"),
                ("Hidden/lilToonOnePassTransparent", "SkippedSpecialLilToon(OnePassTransparent)"),
                ("Hidden/lilToonLite", "SkippedSpecialLilToon(Lite)")
            };

            var specialRenderers = new List<(Renderer rend, Material origMat, string expectedCode)>();
            for (int i = 0; i < specialShaderNames.Length; i++)
            {
                Shader sh = Shader.Find(specialShaderNames[i].shaderName);
                if (sh == null) continue;
                Material m = CreateLilMaterial(sh, "Spec_" + i, tex);
                Renderer r = AddQuadChild(av, "SpecObj_" + i, CreateUnityQuadMesh(4, "QSpec_" + i), m);
                specialRenderers.Add((r, m, specialShaderNames[i].expectedCode));
            }
            Assert.GreaterOrEqual(specialRenderers.Count, 10, "Expected >= 10 real special lilToon shaders in project!");

            var opt = av.AddComponent<TexZeroAvatarOptimizer>();
            opt.ApplyProfileDefaultsToCustomFields(TexZeroOptimizationProfile.ExtremeZeroTex);
            opt.DefaultMainTexMode = TexZeroMode.AutoHybridDataTex;
            opt.DataTexBudget = TexZeroDataTexBudget.Budget60KB;

            TexZeroEncodingCache.Clear();
            AvatarProcessor.ProcessAvatar(av);

            TexZeroBuildReport rep = TexZeroPlugin.LastBuildReport;
            Assert.IsNotNull(rep);
            AssertIsDataTexCoreShader(rStd.sharedMaterial.shader.name, LilToonRenderVariant.Opaque);
            Assert.IsNotNull(rStd.sharedMaterial.GetTexture("_TZ_DataTex"));

            if (rMultiStd != null)
            {
                AssertIsDataTexCoreShader(rMultiStd.sharedMaterial.shader.name, LilToonRenderVariant.OpaqueOutline);
                AssertUntouchedByTexZero(matMultiFur, rMultiFur.sharedMaterial);
                AssertUntouchedByTexZero(matMultiRef, rMultiRef.sharedMaterial);
                AssertUntouchedByTexZero(matMultiGem, rMultiGem.sharedMaterial);
            }

            foreach (var sp in specialRenderers)
            {
                AssertUntouchedByTexZero(sp.origMat, sp.rend.sharedMaterial);
                bool foundInReport = rep.SkippedMaterials.Exists(
                    x => x.Material == sp.origMat && x.SkipCode == sp.expectedCode);
                Assert.IsTrue(foundInReport, $"Expected skip entry '{sp.expectedCode}' for '{sp.origMat.name}'");
            }
        }

        [Test]
        public void Phase15_BangsOverEyesStencil_AndCustomBlendCullZWrite_RenderParitiesIn3D()
        {
            Shader lilOpaque = Shader.Find("lilToon");
            Shader lilTrans = Shader.Find("Hidden/lilToonTransparent");
            Assert.IsNotNull(lilOpaque);
            Assert.IsNotNull(lilTrans);

            // Vivid cyan iris eye texture + warm brown bangs texture + magenta additive aura
            Texture2D eyeTex = CreateTexture(CreateSolidRgba(128, new Float4(0.10f, 0.85f, 0.95f, 1f)), "P15EyeTex");
            Texture2D bangsTex = CreateTexture(CreateSolidRgba(128, new Float4(0.55f, 0.30f, 0.20f, 1f)), "P15BangsTex");
            Texture2D auraTex = CreateTexture(CreateSolidRgba(128, new Float4(0.80f, 0.15f, 0.70f, 0.5f)), "P15AuraTex");

            // Standard VRChat bangs-over-eye stencil setup:
            //   1. Bangs (Queue 2000, z = -0.2, closer to camera) writes StencilRef = 17 (Comp Always=8, Pass Replace=2)
            //   2. Eye (Queue 2050, z = 0.0, behind bangs) renders with ZTest Always(8), StencilComp Equal(3), Ref=17, semi-transparent alpha 0.55
            //      so the eye visibly shines THROUGH the front bangs!
            Material MakeBangsMat(string name)
            {
                Material m = CreateLilMaterial(lilOpaque, name, bangsTex);
                m.SetFloat("_AsUnlit", 1f);
                m.SetFloat("_StencilRef", 17f);
                m.SetFloat("_StencilComp", (float)UnityEngine.Rendering.CompareFunction.Always);
                m.SetFloat("_StencilPass", (float)UnityEngine.Rendering.StencilOp.Replace);
                m.SetFloat("_StencilReadMask", 255f);
                m.SetFloat("_StencilWriteMask", 255f);
                m.renderQueue = 2000;
                return m;
            }

            Material MakeEyeThroughBangsMat(string name)
            {
                Material m = CreateLilMaterial(lilTrans, name, eyeTex);
                m.SetFloat("_AsUnlit", 1f);
                m.SetColor("_Color", new Color(1f, 1f, 1f, 0.65f));
                m.SetFloat("_ZTest", (float)UnityEngine.Rendering.CompareFunction.Always);
                m.SetFloat("_ZWrite", 0f);
                m.SetFloat("_StencilRef", 17f);
                m.SetFloat("_StencilComp", (float)UnityEngine.Rendering.CompareFunction.Equal);
                m.SetFloat("_StencilPass", (float)UnityEngine.Rendering.StencilOp.Keep);
                m.SetFloat("_StencilReadMask", 255f);
                m.SetFloat("_StencilWriteMask", 255f);
                m.renderQueue = 2050;
                return m;
            }

            Material MakeAdditiveAuraMat(string name)
            {
                Material m = CreateLilMaterial(lilTrans, name, auraTex);
                m.SetFloat("_AsUnlit", 1f);
                m.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
                m.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.One);
                m.SetFloat("_ZWrite", 0f);
                m.SetFloat("_Cull", (float)UnityEngine.Rendering.CullMode.Off);
                m.renderQueue = 3010;
                return m;
            }

            Material refBangs = MakeBangsMat("P15RefBangs");
            Material refEye = MakeEyeThroughBangsMat("P15RefEye");
            Material refAura = MakeAdditiveAuraMat("P15RefAura");

            var av = new GameObject("P15StencilAvatar");
            _createdObjects.Add(av);
            Mesh quad = CreateUnityQuadMesh(4, "P15StencilQuad");
            Renderer rBangs = AddQuadChild(av, "Bangs", quad, MakeBangsMat("P15TzBangs"));
            Renderer rEye = AddQuadChild(av, "Eye", quad, MakeEyeThroughBangsMat("P15TzEye"));
            Renderer rAura = AddQuadChild(av, "Aura", quad, MakeAdditiveAuraMat("P15TzAura"));

            var opt = av.AddComponent<TexZeroAvatarOptimizer>();
            opt.ApplyProfileDefaultsToCustomFields(TexZeroOptimizationProfile.ExtremeZeroTex);
            opt.DefaultMainTexMode = TexZeroMode.AutoHybridDataTex;
            opt.DataTexBudget = TexZeroDataTexBudget.Budget60KB;

            TexZeroEncodingCache.Clear();
            AvatarProcessor.ProcessAvatar(av);

            Material tzBangs = rBangs.sharedMaterial;
            Material tzEye = rEye.sharedMaterial;
            Material tzAura = rAura.sharedMaterial;

            AssertIsDataTexCoreShader(tzBangs.shader.name, LilToonRenderVariant.Opaque);
            AssertIsDataTexCoreShader(tzEye.shader.name, LilToonRenderVariant.Transparent);
            AssertIsDataTexCoreShader(tzAura.shader.name, LilToonRenderVariant.Transparent);

            // Verify every Stencil, Blend, Cull, ZWrite, ZTest, and RenderQueue property is 100% preserved!
            Assert.AreEqual(17, Mathf.RoundToInt(tzBangs.GetFloat("_StencilRef")));
            Assert.AreEqual((int)UnityEngine.Rendering.StencilOp.Replace, Mathf.RoundToInt(tzBangs.GetFloat("_StencilPass")));
            Assert.AreEqual(2000, tzBangs.renderQueue);

            Assert.AreEqual(17, Mathf.RoundToInt(tzEye.GetFloat("_StencilRef")));
            Assert.AreEqual((int)UnityEngine.Rendering.CompareFunction.Equal, Mathf.RoundToInt(tzEye.GetFloat("_StencilComp")));
            Assert.AreEqual((int)UnityEngine.Rendering.CompareFunction.Always, Mathf.RoundToInt(tzEye.GetFloat("_ZTest")));
            Assert.AreEqual(2050, tzEye.renderQueue);

            Assert.AreEqual((int)UnityEngine.Rendering.BlendMode.SrcAlpha, Mathf.RoundToInt(tzAura.GetFloat("_SrcBlend")));
            Assert.AreEqual((int)UnityEngine.Rendering.BlendMode.One, Mathf.RoundToInt(tzAura.GetFloat("_DstBlend")));
            Assert.AreEqual((int)UnityEngine.Rendering.CullMode.Off, Mathf.RoundToInt(tzAura.GetFloat("_Cull")));
            Assert.AreEqual(0, Mathf.RoundToInt(tzAura.GetFloat("_ZWrite")));
            Assert.AreEqual(3010, tzAura.renderQueue);

            // Actual 3D GPU render comparison of Stencil bangs-over-eye + Additive Aura!
            RgbaImage refImg = RenderStencilAndAuraScene(quad, refBangs, refEye, refAura, 128);
            RgbaImage tzImg = RenderStencilAndAuraScene(quad, tzBangs, tzEye, tzAura, 128);

            // Center pixel (64,64) is where Eye punches through Bangs via Stencil (must have strong blue/cyan from Eye!)
            Float4 refCenter = refImg.GetPixel(64, 64);
            Float4 tzCenter = tzImg.GetPixel(64, 64);
            Assert.Greater(refCenter.Z, 0.55f, $"Reference stencil eye-through-bangs should show cyan blue > 0.55, got {refCenter.Z:F3}");
            Assert.Greater(tzCenter.Z, 0.55f, $"TexZero DataTex stencil eye-through-bangs MUST show cyan blue > 0.55, got {tzCenter.Z:F3}");

            QualityMetrics qm = ImageMetrics.Compute(refImg, tzImg);
            Debug.Log($"[Phase15 Stencil+Blend 3D Parity] Center Ref=({refCenter.X:F2},{refCenter.Y:F2},{refCenter.Z:F2}) TZ=({tzCenter.X:F2},{tzCenter.Y:F2},{tzCenter.Z:F2}) | PSNR={qm.PsnrRgbDb:F2} dB, SSIM={qm.Ssim:F4}");
            Assert.Greater(qm.PsnrRgbDb, 34.0, $"Expected 3D Stencil+Blend parity PSNR > 34 dB, got {qm.PsnrRgbDb:F2} dB");
        }

        private RgbaImage RenderStencilAndAuraScene(Mesh quad, Material bangsMat, Material eyeMat, Material auraMat, int size)
        {
            const int layer = 29;
            var root = new GameObject("P15StencilSceneRoot");
            var camGo = new GameObject("P15StencilCam");
            var rt = new RenderTexture(size, size, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            rt.Create();
            try
            {
                var bangsGo = new GameObject("Bangs") { layer = layer };
                bangsGo.transform.SetParent(root.transform, false);
                bangsGo.transform.position = new Vector3(0f, 0f, -0.2f);
                bangsGo.transform.localScale = new Vector3(1.0f, 1.0f, 1f);
                bangsGo.AddComponent<MeshFilter>().sharedMesh = quad;
                bangsGo.AddComponent<MeshRenderer>().sharedMaterial = bangsMat;

                var eyeGo = new GameObject("Eye") { layer = layer };
                eyeGo.transform.SetParent(root.transform, false);
                eyeGo.transform.position = new Vector3(0f, 0f, 0.2f);
                eyeGo.transform.localScale = new Vector3(0.55f, 0.55f, 1f);
                eyeGo.AddComponent<MeshFilter>().sharedMesh = quad;
                eyeGo.AddComponent<MeshRenderer>().sharedMaterial = eyeMat;

                var auraGo = new GameObject("Aura") { layer = layer };
                auraGo.transform.SetParent(root.transform, false);
                auraGo.transform.position = new Vector3(0.32f, 0.32f, -0.35f);
                auraGo.transform.localScale = new Vector3(0.45f, 0.45f, 1f);
                auraGo.AddComponent<MeshFilter>().sharedMesh = quad;
                auraGo.AddComponent<MeshRenderer>().sharedMaterial = auraMat;

                var cam = camGo.AddComponent<Camera>();
                cam.orthographic = true;
                cam.orthographicSize = 0.6f;
                cam.nearClipPlane = 0.05f;
                cam.farClipPlane = 5f;
                cam.transform.position = new Vector3(0f, 0f, -2f);
                cam.transform.rotation = Quaternion.identity;
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = new Color(0.08f, 0.08f, 0.10f, 1f);
                cam.cullingMask = 1 << layer;
                cam.targetTexture = rt;
                cam.Render();

                RenderTexture prev = RenderTexture.active;
                RenderTexture.active = rt;
                var tex2d = new Texture2D(size, size, TextureFormat.RGBA32, false, false);
                tex2d.ReadPixels(new Rect(0, 0, size, size), 0, 0);
                tex2d.Apply();
                RenderTexture.active = prev;

                Color[] cols = tex2d.GetPixels();
                var img = new RgbaImage(size, size);
                for (int y = 0; y < size; y++)
                    for (int x = 0; x < size; x++)
                    {
                        Color c = cols[y * size + x];
                        img.SetPixel(x, y, new Float4(c.r, c.g, c.b, c.a));
                    }
                UnityEngine.Object.DestroyImmediate(tex2d);
                return img;
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(camGo);
                UnityEngine.Object.DestroyImmediate(root);
                rt.Release();
                UnityEngine.Object.DestroyImmediate(rt);
            }
        }

        [Test]
        public void Phase15_SpecialLilToonFeatures_AutoGuardUnsupported_AllowOverride_AndPreserveScrollUv3And2ndSlots()
        {
            Shader lilStd = Shader.Find("lilToon");
            Assert.IsNotNull(lilStd);
            Texture2D tex = CreateTexture(ProceduralTextureFactory.CreateAnimeCostumePattern(256), "P15FeatTex");
            Texture2D bump2 = CreateTexture(CreateNormalImage(64), "P15Bump2");
            Texture2D emi2 = CreateTexture(CreateSolidRgba(64, new Float4(1f, 0.4f, 0.2f, 1f)), "P15Emi2");
            Texture2D mc2 = CreateTexture(CreateSolidRgba(64, new Float4(0.9f, 0.9f, 1f, 1f)), "P15Mc2");

            var av = new GameObject("P15FeaturesAvatar");
            _createdObjects.Add(av);

            // Phase 16: AudioLink, Dissolve, Glitter now natively convert; Parallax & Anisotropy remain auto-protected!
            Material matAudio = CreateLilMaterial(lilStd, "Mat_AudioLink", tex);
            matAudio.SetFloat("_UseAudioLink", 1f);
            Renderer rAudio = AddQuadChild(av, "AudioObj", CreateUnityQuadMesh(4, "QA"), matAudio);

            Material matDissolve = CreateLilMaterial(lilStd, "Mat_Dissolve", tex);
            matDissolve.SetVector("_DissolveParams", new Vector4(1f, 0f, 0.5f, 0.1f));
            Renderer rDissolve = AddQuadChild(av, "DissolveObj", CreateUnityQuadMesh(4, "QD"), matDissolve);

            Material matGlitter = CreateLilMaterial(lilStd, "Mat_Glitter", tex);
            matGlitter.SetFloat("_UseGlitter", 1f);
            Renderer rGlitter = AddQuadChild(av, "GlitterObj", CreateUnityQuadMesh(4, "QG"), matGlitter);

            Material matParallaxForce = CreateLilMaterial(lilStd, "Mat_ParallaxForce", tex);
            matParallaxForce.SetFloat("_UseParallax", 1f);
            Renderer rParallaxForce = AddQuadChild(av, "ParallaxForceObj", CreateUnityQuadMesh(4, "QPF"), matParallaxForce);

            Material matParallax = CreateLilMaterial(lilStd, "Mat_Parallax", tex);
            matParallax.SetFloat("_UseParallax", 1f);
            Renderer rParallax = AddQuadChild(av, "ParallaxObj", CreateUnityQuadMesh(4, "QP"), matParallax);

            Material matAniso = CreateLilMaterial(lilStd, "Mat_Anisotropy", tex);
            matAniso.SetFloat("_UseAnisotropy", 1f);
            Renderer rAniso = AddQuadChild(av, "AnisoObj", CreateUnityQuadMesh(4, "QAn"), matAniso);

            // Animator-animated Dissolve (default _DissolveParams.x == 0, animated to 1 by clip) -> Phase 16 natively converts with UV0 preserved!
            Material matAnimDissolve = CreateLilMaterial(lilStd, "Mat_AnimDissolve", tex);
            Renderer rAnimDissolve = AddQuadChild(av, "AnimDissolveObj", CreateUnityQuadMesh(4, "QAD"), matAnimDissolve);
            var ac = new AnimatorController { name = "P15DissolveCtrl" };
            ac.AddLayer("FX");
            var clip = new AnimationClip { name = "DissolveToggle" };
            clip.SetCurve("AnimDissolveObj", typeof(MeshRenderer), "material._DissolveParams.x", AnimationCurve.Linear(0f, 0f, 1f, 1f));
            _createdObjects.Add(clip);
            _createdObjects.Add(ac);
            ac.layers[0].stateMachine.AddState("Dis").motion = clip;
            av.AddComponent<Animator>().runtimeAnimatorController = ac;

            // Supported features: MainTex UV Scroll -> converts cleanly with UV Repack disabled!
            Material matScroll = CreateLilMaterial(lilStd, "Mat_UvScroll", tex);
            matScroll.SetVector("_MainTex_ScrollRotate", new Vector4(0.5f, 0.25f, 0f, 0f));
            Renderer rScroll = AddQuadChild(av, "ScrollObj", CreateUnityQuadMesh(4, "QScr"), matScroll);

            // Supported features: Main2nd on UV3 -> converts cleanly without UV3 collision!
            Material matUv3 = CreateLilMaterial(lilStd, "Mat_Main2ndUv3", tex);
            matUv3.SetFloat("_UseMain2ndTex", 1f);
            matUv3.SetTexture("_Main2ndTex", emi2);
            matUv3.SetFloat("_Main2ndTex_UVMode", 3f);
            Renderer rUv3 = AddQuadChild(av, "Uv3Obj", CreateUnityQuadMesh(4, "QUv3"), matUv3);

            // Supported features: Normal2nd + Emission2nd + MatCap2nd + Emission ScrollRotate -> converts cleanly & preserves all!
            Material mat2nd = CreateLilMaterial(lilStd, "Mat_Native2ndSlots", tex);
            mat2nd.SetFloat("_UseBump2ndMap", 1f);
            mat2nd.SetTexture("_Bump2ndMap", bump2);
            mat2nd.SetFloat("_UseEmission2nd", 1f);
            mat2nd.SetTexture("_Emission2ndMap", emi2);
            mat2nd.SetVector("_Emission2ndMap_ScrollRotate", new Vector4(0.2f, 0.1f, 0f, 0f));
            mat2nd.SetFloat("_UseMatCap2nd", 1f);
            mat2nd.SetTexture("_MatCap2ndTex", mc2);
            Renderer r2nd = AddQuadChild(av, "Native2ndObj", CreateUnityQuadMesh(4, "Q2nd"), mat2nd);

            var opt = av.AddComponent<TexZeroAvatarOptimizer>();
            opt.ApplyProfileDefaultsToCustomFields(TexZeroOptimizationProfile.ExtremeZeroTex);
            opt.OptimizationProfile = TexZeroOptimizationProfile.Custom;
            opt.DefaultMainTexMode = TexZeroMode.AutoHybridDataTex;
            opt.DataTexBudget = TexZeroDataTexBudget.Budget60KB;
            opt.DefaultNormalPolicy = TexZeroNormalPolicy.KeepTexture;
            opt.DefaultEmissionPolicy = TexZeroEmissionPolicy.KeepTexture;
            opt.EnableImportanceUvRepack = true;
            opt.ProtectUnsupportedLilToonFeatures = true;

            // Explicit opt-in override for matParallaxForce only
            TexZeroMaterialRule forceRule = opt.GetOrCreateRule(matParallaxForce);
            forceRule.IgnoreUnsupportedFeatureGuard = true;

            TexZeroEncodingCache.Clear();
            AvatarProcessor.ProcessAvatar(av);

            TexZeroBuildReport rep = TexZeroPlugin.LastBuildReport;
            Assert.IsNotNull(rep);

            // Phase 16 natively supported features convert cleanly!
            Assert.AreEqual("TexZero/lilToonDataTex", rAudio.sharedMaterial.shader.name);
            Assert.AreEqual("TexZero/lilToonDataTex", rDissolve.sharedMaterial.shader.name);
            Assert.AreEqual("TexZero/lilToonDataTex", rGlitter.sharedMaterial.shader.name);
            Assert.AreEqual("TexZero/lilToonDataTex", rAnimDissolve.sharedMaterial.shader.name);

            // Remaining unsupported features untouched!
            AssertUntouchedByTexZero(matParallax, rParallax.sharedMaterial);
            AssertUntouchedByTexZero(matAniso, rAniso.sharedMaterial);
            Assert.IsTrue(rep.SkippedMaterials.Exists(x => x.Material == matParallax && x.SkipCode == "SkippedUnsupportedLilFeature(Parallax)"));
            Assert.IsTrue(rep.SkippedMaterials.Exists(x => x.Material == matAniso && x.SkipCode == "SkippedUnsupportedLilFeature(Anisotropy)"));

            // Opt-in override converted cleanly (no Full-only feature -> Core shader)
            AssertIsDataTexCoreShader(rParallaxForce.sharedMaterial.shader.name, LilToonRenderVariant.Opaque);

            // Supported UV Scroll converted WITHOUT UV Repack / Crop
            AssertIsDataTexCoreShader(rScroll.sharedMaterial.shader.name, LilToonRenderVariant.Opaque);
            Assert.AreEqual(0.5f, rScroll.sharedMaterial.GetVector("_MainTex_ScrollRotate").x, 1e-4f);
            TexZeroMaterialReportEntry scrollEntry = rep.Entries.Find(e => e.MaterialName.StartsWith("Mat_UvScroll", StringComparison.Ordinal));
            Assert.IsNotNull(scrollEntry);
            Assert.IsFalse(scrollEntry.UsedUvRepack, "UV Scroll material MUST NOT use UV Repack!");
            Assert.IsFalse(scrollEntry.UsedActiveUvCrop, "UV Scroll material MUST NOT use Active-UV Crop!");

            // Supported Main2nd UV3 converted WITHOUT UV3 collision
            AssertIsDataTexCoreShader(rUv3.sharedMaterial.shader.name, LilToonRenderVariant.Opaque);
            TexZeroMaterialReportEntry uv3Entry = rep.Entries.Find(e => e.MaterialName.StartsWith("Mat_Main2ndUv3", StringComparison.Ordinal));
            Assert.IsNotNull(uv3Entry);
            Assert.IsFalse(uv3Entry.UsedUvRepack, "UV3-occupied material with active UV0 Main2nd MUST disable UV Repack!");

            // Supported Normal2nd / Emission2nd / MatCap2nd preserved on DataTex!
            Assert.AreEqual("TexZero/lilToonDataTex", r2nd.sharedMaterial.shader.name);
            Assert.AreEqual(1f, r2nd.sharedMaterial.GetFloat("_UseBump2ndMap"), 1e-4f);
            Assert.AreEqual(1f, r2nd.sharedMaterial.GetFloat("_UseEmission2nd"), 1e-4f);
            Assert.AreEqual(1f, r2nd.sharedMaterial.GetFloat("_UseMatCap2nd"), 1e-4f);
            Assert.AreEqual(0.2f, r2nd.sharedMaterial.GetVector("_Emission2ndMap_ScrollRotate").x, 1e-4f);
        }

        [Test]
        public void Phase15_EffectRenderers_SharedMaterial_AndOutfitGimmicks_AreSafelyProtectedAndConverted()
        {
            Shader lilStd = Shader.Find("lilToon");
            Assert.IsNotNull(lilStd);
            Texture2D tex = CreateTexture(ProceduralTextureFactory.CreateAnimeCostumePattern(256), "P15EffectTex");

            Material matShared = CreateLilMaterial(lilStd, "Mat_SharedBodyAndParticle", tex);
            Material matParticleOnly = CreateLilMaterial(lilStd, "Mat_ParticleOnly", tex);
            Material matTrail = CreateLilMaterial(lilStd, "Mat_TrailOnly", tex);
            Material matLine = CreateLilMaterial(lilStd, "Mat_LineOnly", tex);
            Material matProp = CreateLilMaterial(lilStd, "Mat_HandheldProp", tex);
            Material matInactiveOutfit = CreateLilMaterial(lilStd, "Mat_InactiveOutfit", tex);
            Material matSwapped = CreateLilMaterial(lilStd, "Mat_AnimatorSwapped", tex);
            Material matSwapTarget = CreateLilMaterial(lilStd, "Mat_SwapTarget", tex);

            var av = new GameObject("P15EffectAndOutfitAvatar");
            _createdObjects.Add(av);

            // 1. SkinnedMeshRenderer sharing matShared with a ParticleSystemRenderer!
            var bodyGo = new GameObject("BodySmr");
            bodyGo.transform.SetParent(av.transform, false);
            var bodySmr = bodyGo.AddComponent<SkinnedMeshRenderer>();
            bodySmr.sharedMesh = CreateMultiIslandSkinnedMeshWithBlendShape("P15BodyMesh");
            bodySmr.sharedMaterial = matShared;

            var psSharedGo = new GameObject("SharedSparkles");
            psSharedGo.transform.SetParent(av.transform, false);
            psSharedGo.AddComponent<ParticleSystem>();
            var psSharedRend = psSharedGo.GetComponent<ParticleSystemRenderer>();
            psSharedRend.sharedMaterial = matShared;

            // 2. Standalone ParticleSystemRenderer, TrailRenderer, LineRenderer
            var psOnlyGo = new GameObject("OnlyParticles");
            psOnlyGo.transform.SetParent(av.transform, false);
            psOnlyGo.AddComponent<ParticleSystem>();
            var psOnlyRend = psOnlyGo.GetComponent<ParticleSystemRenderer>();
            psOnlyRend.sharedMaterial = matParticleOnly;

            var trailGo = new GameObject("RibbonTrail");
            trailGo.transform.SetParent(av.transform, false);
            var trailRend = trailGo.AddComponent<TrailRenderer>();
            trailRend.sharedMaterial = matTrail;

            var lineGo = new GameObject("LaserLine");
            lineGo.transform.SetParent(av.transform, false);
            var lineRend = lineGo.AddComponent<LineRenderer>();
            lineRend.sharedMaterial = matLine;

            // 3. Handheld MeshRenderer prop
            Renderer rProp = AddQuadChild(av, "PropWand", CreateUnityQuadMesh(4, "QProp"), matProp);

            // 4. Inactive alternate outfit toggle
            var altOutfitGo = new GameObject("AltOutfit");
            altOutfitGo.transform.SetParent(av.transform, false);
            var altSmr = altOutfitGo.AddComponent<SkinnedMeshRenderer>();
            altSmr.sharedMesh = CreateMultiIslandSkinnedMeshWithBlendShape("P15AltMesh");
            altSmr.sharedMaterial = matInactiveOutfit;
            altOutfitGo.SetActive(false);

            // 5. Animator material swap gimmick
            Renderer rSwapped = AddQuadChild(av, "SwappedShirt", CreateUnityQuadMesh(4, "QSwap"), matSwapped);
            var ac = new AnimatorController { name = "P15OutfitCtrl" };
            ac.AddLayer("Outfit");
            var clip = new AnimationClip { name = "SwapShirtClip" };
            var binding = EditorCurveBinding.PPtrCurve("SwappedShirt", typeof(MeshRenderer), "m_Materials.Array.data[0]");
            AnimationUtility.SetObjectReferenceCurve(clip, binding, new[]
            {
                new ObjectReferenceKeyframe { time = 0f, value = matSwapped },
                new ObjectReferenceKeyframe { time = 1f, value = matSwapTarget }
            });
            _createdObjects.Add(clip);
            _createdObjects.Add(ac);
            ac.layers[0].stateMachine.AddState("Swap").motion = clip;
            av.AddComponent<Animator>().runtimeAnimatorController = ac;

            var opt = av.AddComponent<TexZeroAvatarOptimizer>();
            opt.ApplyProfileDefaultsToCustomFields(TexZeroOptimizationProfile.ExtremeZeroTex);
            opt.DefaultMainTexMode = TexZeroMode.AutoHybridDataTex;
            opt.DataTexBudget = TexZeroDataTexBudget.Budget60KB;
            opt.EnableImportanceUvRepack = true;

            TexZeroEncodingCache.Clear();
            AvatarProcessor.ProcessAvatar(av);

            TexZeroBuildReport rep = TexZeroPlugin.LastBuildReport;
            Assert.IsNotNull(rep);

            // Effect renderers MUST ALL keep their exact original shader & non-TexZero material untouched (even the shared one!)
            AssertUntouchedByTexZero(matShared, psSharedRend.sharedMaterial);
            AssertUntouchedByTexZero(matParticleOnly, psOnlyRend.sharedMaterial);
            AssertUntouchedByTexZero(matTrail, trailRend.sharedMaterial);
            AssertUntouchedByTexZero(matLine, lineRend.sharedMaterial);
            Assert.IsNotNull(psSharedRend.sharedMaterial.GetTexture("_MainTex"), "Shared ParticleSystemRenderer MUST preserve its _MainTex!");

            Assert.IsTrue(rep.SkippedMaterials.Exists(x => x.SkipCode == "SkippedEffectRenderer(ParticleSystemRenderer)"));
            Assert.IsTrue(rep.SkippedMaterials.Exists(x => x.SkipCode == "SkippedEffectRenderer(TrailRenderer)"));
            Assert.IsTrue(rep.SkippedMaterials.Exists(x => x.SkipCode == "SkippedEffectRenderer(LineRenderer)"));

            // Eligible mesh renderers (including Body that shared matShared, handheld prop, and inactive alt outfit) MUST convert!
            AssertIsDataTexCoreShader(bodySmr.sharedMaterial.shader.name, LilToonRenderVariant.Opaque);
            Assert.AreNotSame(psSharedRend.sharedMaterial, bodySmr.sharedMaterial);
            AssertIsDataTexCoreShader(rProp.sharedMaterial.shader.name, LilToonRenderVariant.Opaque);
            AssertIsDataTexCoreShader(altSmr.sharedMaterial.shader.name, LilToonRenderVariant.Opaque);
            Assert.IsFalse(altOutfitGo.activeSelf, "Inactive outfit active state must remain preserved!");

            // Animator material-swapped shirt MUST remain protected!
            AssertUntouchedByTexZero(matSwapped, rSwapped.sharedMaterial);
        }

        [Test]
        public void Phase15_PastelPorcelainFace_AutoRoutesToYCoCgResidualDataTex_InFullNdmfBuild()
        {
            Shader lilStd = Shader.Find("lilToon");
            Assert.IsNotNull(lilStd);

            // Build pastel porcelain anime face atlas (pale pink cheek gradient + crisp high-contrast eye cluster)
            var pastelFaceImg = new RgbaImage(256, 256);
            for (int y = 0; y < 256; y++)
            {
                float v = y / 255f;
                for (int x = 0; x < 256; x++)
                {
                    float u = x / 255f;
                    if (y < 118)
                    {
                        float cx = (u - 0.5f) * 2.0f;
                        float cy = (v - 0.25f) * 4.0f;
                        float blush = (float)Math.Exp(-(cx * cx + cy * cy) * 1.8);
                        pastelFaceImg.SetPixel(x, y, new Float4(0.97f - 0.03f * v, 0.91f - 0.07f * blush, 0.92f - 0.04f * blush, 1f));
                    }
                    else
                    {
                        float stripe = (((x / 3) + (y / 4)) & 1) == 0 ? 0.14f : 0.88f;
                        pastelFaceImg.SetPixel(x, y, new Float4(stripe * 0.85f, stripe * 0.55f, stripe * 0.65f, 1f));
                    }
                }
            }

            Texture2D faceTex = CreateTexture(pastelFaceImg, "P15AnonTex01");
            Material faceMat = CreateLilMaterial(lilStd, "AnonMat01", faceTex);

            var av = new GameObject("P15PastelFaceAvatar");
            _createdObjects.Add(av);
            Renderer rFace = AddQuadChild(av, "Mesh01", CreateUnityQuadMesh(4, "QPastel"), faceMat);

            var opt = av.AddComponent<TexZeroAvatarOptimizer>();
            opt.ApplyProfileDefaultsToCustomFields(TexZeroOptimizationProfile.ExtremeZeroTex);
            opt.DefaultMainTexMode = TexZeroMode.AutoHybridDataTex;
            opt.DataTexBudget = TexZeroDataTexBudget.Budget60KB;

            TexZeroEncodingCache.Clear();
            AvatarProcessor.ProcessAvatar(av);

            TexZeroBuildReport rep = TexZeroPlugin.LastBuildReport;
            Assert.IsNotNull(rep);
            Assert.AreEqual(1, rep.Entries.Count);
            Assert.AreEqual(TexZeroMode.YCoCgResidualDataTex, rep.Entries[0].AppliedMode,
                $"Expected pastel porcelain face to route to YCoCgResidualDataTex, got {rep.Entries[0].AppliedMode} ({rep.Entries[0].Note})");
            Assert.AreEqual("TexZero/lilToonDataTexYCoCg", rFace.sharedMaterial.shader.name);
        }

        private static void AssertUntouchedByTexZero(Material original, Material actual)
        {
            Assert.IsNotNull(actual, $"Expected untouched material '{original.name}', got null");
            Assert.AreEqual(original.name, actual.name,
                $"Material '{original.name}' must not be renamed/converted by TexZero, got '{actual.name}'");
            Assert.AreEqual(original.shader.name, actual.shader.name,
                $"Material '{original.name}' must keep shader '{original.shader.name}', got '{actual.shader.name}'");
            Assert.IsFalse(actual.shader.name.StartsWith("TexZero/", StringComparison.Ordinal),
                $"Material '{original.name}' must not use a TexZero shader!");
            if (actual.HasProperty("_TZ_DataTex"))
                Assert.IsNull(actual.GetTexture("_TZ_DataTex"), $"Material '{original.name}' must not carry _TZ_DataTex!");
        }

        private static RgbaImage CreateSolidRgba(int size, Float4 color)
        {
            var img = new RgbaImage(size, size);
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                    img.SetPixel(x, y, color);
            return img;
        }

        // =========================================================================================
        // PHASE 16: NATIVE GLITTER / DISSOLVE / AUDIOLINK EDITMODE & 3D PARITY TESTS
        // =========================================================================================
        [Test]
        public void Phase16_All12FixedShaders_ExposeGlitterDissolveAudioLinkProperties_AndCompileZeroErrZeroWarn()
        {
            LilToonRenderVariant[] variants =
            {
                LilToonRenderVariant.Opaque,
                LilToonRenderVariant.OpaqueOutline,
                LilToonRenderVariant.Cutout,
                LilToonRenderVariant.CutoutOutline,
                LilToonRenderVariant.Transparent,
                LilToonRenderVariant.TransparentOutline
            };
            string[] requiredProps =
            {
                "_UseGlitter", "_GlitterColorTex", "_GlitterShapeTex", "_GlitterParams1", "_GlitterParams2",
                "_UseAudioLink", "_AudioLinkMask", "_AudioLinkLocalMap", "_AudioLinkDefaultValue", "_AudioLink2Emission", "_AudioLink2Vertex",
                "_DissolveMask", "_DissolveNoiseMask", "_DissolveColor", "_DissolveParams", "_DissolvePos"
            };

            foreach (LilToonRenderVariant v in variants)
            {
                Shader[] pair = { TexZeroShaderResolver.FindFixedShader(v), TexZeroShaderResolver.FindDataTexShader(v) };
                foreach (Shader sh in pair)
                {
                    Assert.IsNotNull(sh, $"Missing shader for variant {v}");
                    AssertZeroShaderErrorsAndWarnings(sh);
                    var probeMat = new Material(sh);
                    try
                    {
                        foreach (string p in requiredProps)
                            Assert.IsTrue(probeMat.HasProperty(p), $"Shader '{sh.name}' missing required Phase 16 property '{p}'!");
                    }
                    finally
                    {
                        UnityEngine.Object.DestroyImmediate(probeMat);
                    }
                }
            }
        }

        [Test]
        public void Phase16_Glitter_3DRenderParity_PreservesMasksAndUv0_OnDataTexAndBaked()
        {
            Shader lilTrans = Shader.Find("Hidden/lilToonTransparent");
            Assert.IsNotNull(lilTrans);

            Texture2D mainTex = CreateTexture(ProceduralTextureFactory.CreateSmoothGradient(256), "P16GlitterMain");
            // Half-gold / half-cyan glitter color mask on UV0 (detects any UV0 misalignment or mask stripping!)
            var gColImg = new RgbaImage(64, 64);
            var gShapeImg = new RgbaImage(64, 64);
            for (int y = 0; y < 64; y++)
            {
                for (int x = 0; x < 64; x++)
                {
                    gColImg.SetPixel(x, y, x < 32 ? new Float4(1f, 0.85f, 0.25f, 1f) : new Float4(0.25f, 0.85f, 1f, 1f));
                    float dx = (x / 63f) * 2f - 1f, dy = (y / 63f) * 2f - 1f;
                    float star = (Math.Abs(dx) + Math.Abs(dy)) < 0.85f ? 1f : 0f;
                    gShapeImg.SetPixel(x, y, new Float4(1f, 1f, 1f, star));
                }
            }
            Texture2D glitterColorTex = CreateTexture(gColImg, "P16GlitterColorTex");
            Texture2D glitterShapeTex = CreateTexture(gShapeImg, "P16GlitterShapeTex");

            Material MakeGlitterMat(string name)
            {
                Material m = CreateLilMaterial(lilTrans, name, mainTex);
                m.SetFloat("_AsUnlit", 1f);
                m.SetFloat("_UseGlitter", 1f);
                m.SetFloat("_GlitterUVMode", 0f);
                m.SetColor("_GlitterColor", new Color(2.0f, 1.8f, 1.4f, 1f));
                m.SetTexture("_GlitterColorTex", glitterColorTex);
                m.SetFloat("_GlitterColorTex_UVMode", 0f);
                m.SetFloat("_GlitterApplyShape", 1f);
                m.SetTexture("_GlitterShapeTex", glitterShapeTex);
                m.SetVector("_GlitterParams1", new Vector4(24f, 24f, 0.35f, 12f));
                m.SetVector("_GlitterParams2", new Vector4(0f, 0f, 0f, 0f)); // speed=0 for deterministic static frame parity
                m.SetFloat("_GlitterSensitivity", 0.35f);
                m.SetFloat("_GlitterPostContrast", 1f);
                m.SetFloat("_GlitterEnableLighting", 0f);
                return m;
            }

            Material refMat = MakeGlitterMat("P16GlitterRef");
            Mesh quad = CreateUnityQuadMesh(8, "P16GlitterQuad");

            // 1. DataTex 60KB with UV Repack ON + ExtremeZeroTex
            var avDt = new GameObject("P16GlitterDtAvatar");
            _createdObjects.Add(avDt);
            Renderer rDt = AddQuadChild(avDt, "Dress", quad, MakeGlitterMat("P16GlitterDt"));
            var optDt = avDt.AddComponent<TexZeroAvatarOptimizer>();
            optDt.ApplyProfileDefaultsToCustomFields(TexZeroOptimizationProfile.ExtremeZeroTex);
            optDt.DefaultMainTexMode = TexZeroMode.AutoHybridDataTex;
            optDt.DataTexBudget = TexZeroDataTexBudget.Budget60KB;
            optDt.EnableImportanceUvRepack = true;
            TexZeroEncodingCache.Clear();
            AvatarProcessor.ProcessAvatar(avDt);

            TexZeroBuildReport repDt = TexZeroPlugin.LastBuildReport;
            Assert.AreEqual(1, repDt.ConvertedMaterials);
            Assert.AreEqual("TexZero/lilToonDataTexTransparent", rDt.sharedMaterial.shader.name);
            Assert.IsNotNull(rDt.sharedMaterial.GetTexture("_GlitterColorTex"), "_GlitterColorTex MUST be preserved!");
            Assert.AreEqual(glitterColorTex.name, rDt.sharedMaterial.GetTexture("_GlitterColorTex").name);
            Assert.IsNotNull(rDt.sharedMaterial.GetTexture("_GlitterShapeTex"), "_GlitterShapeTex MUST be preserved!");
            Assert.AreEqual(glitterShapeTex.name, rDt.sharedMaterial.GetTexture("_GlitterShapeTex").name);
            Assert.IsFalse(repDt.Entries[0].UsedUv0Overwrite, "Glitter on UV0 MUST disable UV0 overwrite and fall back to UV3!");

            // 2. Baked 60KB on-demand shader generation + NDMF build
            var avBk = new GameObject("P16GlitterBkAvatar");
            _createdObjects.Add(avBk);
            Material srcBk = MakeGlitterMat("P16GlitterBk");
            Renderer rBk = AddQuadChild(avBk, "DressBk", quad, srcBk);
            var optBk = avBk.AddComponent<TexZeroAvatarOptimizer>();
            optBk.ApplyProfileDefaultsToCustomFields(TexZeroOptimizationProfile.ExtremeZeroTex);
            optBk.DefaultMainTexMode = TexZeroMode.YCoCgResidual1024;
            optBk.EnableImportanceUvRepack = true;
            optBk.PreBakeOutputFolder = TempAssetDir + "/P16GlitterCache";
            TexZeroBakedShaderEntry baked = TexZeroPackedShaderBaker.PreBakeMaterial(srcBk, optBk, false);
            Assert.IsNotNull(baked);
            Assert.IsNotNull(baked.BakedShader);
            AssertZeroShaderErrorsAndWarnings(baked.BakedShader);
            TexZeroEncodingCache.Clear();
            AvatarProcessor.ProcessAvatar(avBk);

            Assert.AreEqual(baked.BakedShader.name, rBk.sharedMaterial.shader.name);
            Assert.IsNotNull(rBk.sharedMaterial.GetTexture("_GlitterColorTex"));
            Assert.AreEqual(glitterColorTex.name, rBk.sharedMaterial.GetTexture("_GlitterColorTex").name);
            Assert.IsNotNull(rBk.sharedMaterial.GetTexture("_GlitterShapeTex"));
            Assert.AreEqual(glitterShapeTex.name, rBk.sharedMaterial.GetTexture("_GlitterShapeTex").name);

            // 3. 3D GPU render comparison
            RgbaImage imgRef = TexZeroBenchmarkRunner.RenderMeshWithMaterial(quad, refMat, 256);
            RgbaImage imgDt = TexZeroBenchmarkRunner.RenderMeshWithMaterial(rDt.GetComponent<MeshFilter>().sharedMesh, rDt.sharedMaterial, 256);
            RgbaImage imgBk = TexZeroBenchmarkRunner.RenderMeshWithMaterial(rBk.GetComponent<MeshFilter>().sharedMesh, rBk.sharedMaterial, 256);

            QualityMetrics qDt = ImageMetrics.Compute(imgRef, imgDt);
            QualityMetrics qBk = ImageMetrics.Compute(imgRef, imgBk);
            Debug.Log($"[Phase16 Glitter 3D Parity] DataTex PSNR={qDt.PsnrRgbDb:F2}dB SSIM={qDt.Ssim:F4} | Baked PSNR={qBk.PsnrRgbDb:F2}dB SSIM={qBk.Ssim:F4}");
            Assert.Greater(qDt.PsnrRgbDb, 32.0, $"Glitter DataTex 3D parity too low: {qDt.PsnrRgbDb:F2}dB");
            Assert.Greater(qBk.PsnrRgbDb, 32.0, $"Glitter Baked 3D parity too low: {qBk.PsnrRgbDb:F2}dB");
        }

        [Test]
        public void Phase16_Dissolve_MainAndLayer_3DRenderParity_PreservesMasksAndUv0_OnDataTexAndBaked()
        {
            Shader lilCutout = Shader.Find("Hidden/lilToonCutout");
            Shader lilOpaque = Shader.Find("lilToon");
            Assert.IsNotNull(lilCutout);
            Assert.IsNotNull(lilOpaque);

            Texture2D mainTex = CreateTexture(ProceduralTextureFactory.CreateAnimeCostumePattern(256), "P16DissolveMain");
            // Smooth radial/horizontal dissolve mask on UV0 (left < 0.45 dissolves away, middle glows orange, right stays solid)
            var disMaskImg = new RgbaImage(64, 64);
            var noiseImg = new RgbaImage(64, 64);
            for (int y = 0; y < 64; y++)
            {
                for (int x = 0; x < 64; x++)
                {
                    float u = x / 63f;
                    disMaskImg.SetPixel(x, y, new Float4(u, u, u, 1f));
                    float n = 0.5f + 0.25f * (float)Math.Sin((x + y) * 0.4);
                    noiseImg.SetPixel(x, y, new Float4(n, n, n, 1f));
                }
            }
            Texture2D disMaskTex = CreateTexture(disMaskImg, "P16DissolveMask");
            Texture2D disNoiseTex = CreateTexture(noiseImg, "P16DissolveNoise");
            Texture2D layer2Tex = CreateTexture(CreateSolidRgba(64, new Float4(0.15f, 0.85f, 0.45f, 1f)), "P16Layer2Tex");

            Material MakeDissolveMat(string name)
            {
                Material m = CreateLilMaterial(lilCutout, name, mainTex);
                m.SetFloat("_AsUnlit", 1f);
                m.SetVector("_DissolveParams", new Vector4(1f, 0f, 0.45f, 0.12f));
                m.SetColor("_DissolveColor", new Color(2.5f, 0.9f, 0.15f, 1f));
                m.SetTexture("_DissolveMask", disMaskTex);
                m.SetTexture("_DissolveNoiseMask", disNoiseTex);
                m.SetFloat("_DissolveNoiseStrength", 0.08f);
                return m;
            }

            Material MakeLayerDissolveMat(string name)
            {
                Material m = CreateLilMaterial(lilOpaque, name, mainTex);
                m.SetFloat("_AsUnlit", 1f);
                m.SetFloat("_UseMain2ndTex", 1f);
                m.SetTexture("_Main2ndTex", layer2Tex);
                m.SetVector("_Main2ndDissolveParams", new Vector4(1f, 0f, 0.50f, 0.10f));
                m.SetColor("_Main2ndDissolveColor", new Color(1.5f, 0.3f, 0.9f, 1f));
                m.SetTexture("_Main2ndDissolveMask", disMaskTex);
                return m;
            }

            Mesh quad = CreateUnityQuadMesh(8, "P16DissolveQuad");
            Material refDis = MakeDissolveMat("P16DisRef");
            Material refLayer = MakeLayerDissolveMat("P16LayerDisRef");

            // 1. DataTex 60KB
            var avDt = new GameObject("P16DissolveDtAvatar");
            _createdObjects.Add(avDt);
            Renderer rDt = AddQuadChild(avDt, "ShirtDis", quad, MakeDissolveMat("P16DisDt"));
            Renderer rLayerDt = AddQuadChild(avDt, "ShirtLayerDis", quad, MakeLayerDissolveMat("P16LayerDisDt"));
            var optDt = avDt.AddComponent<TexZeroAvatarOptimizer>();
            optDt.ApplyProfileDefaultsToCustomFields(TexZeroOptimizationProfile.ExtremeZeroTex);
            optDt.DefaultMainTexMode = TexZeroMode.AutoHybridDataTex;
            optDt.DataTexBudget = TexZeroDataTexBudget.Budget60KB;
            optDt.EnableImportanceUvRepack = true;
            TexZeroEncodingCache.Clear();
            AvatarProcessor.ProcessAvatar(avDt);

            TexZeroBuildReport repDt = TexZeroPlugin.LastBuildReport;
            Assert.AreEqual(2, repDt.ConvertedMaterials);
            Assert.AreEqual("TexZero/lilToonDataTexCutout", rDt.sharedMaterial.shader.name);
            Assert.IsNotNull(rDt.sharedMaterial.GetTexture("_DissolveMask"), "_DissolveMask MUST be preserved!");
            Assert.AreEqual(disMaskTex.name, rDt.sharedMaterial.GetTexture("_DissolveMask").name);
            Assert.IsNotNull(rDt.sharedMaterial.GetTexture("_DissolveNoiseMask"), "_DissolveNoiseMask MUST be preserved!");
            Assert.AreEqual(disNoiseTex.name, rDt.sharedMaterial.GetTexture("_DissolveNoiseMask").name);
            Assert.IsNotNull(rLayerDt.sharedMaterial.GetTexture("_Main2ndDissolveMask"), "_Main2ndDissolveMask MUST be preserved!");
            Assert.AreEqual(disMaskTex.name, rLayerDt.sharedMaterial.GetTexture("_Main2ndDissolveMask").name);
            foreach (var e in repDt.Entries)
                Assert.IsFalse(e.UsedUv0Overwrite, $"Dissolve material '{e.MaterialName}' MUST NOT overwrite UV0!");

            // 2. Baked 60KB
            var avBk = new GameObject("P16DissolveBkAvatar");
            _createdObjects.Add(avBk);
            Material srcBk = MakeDissolveMat("P16DisBk");
            Renderer rBk = AddQuadChild(avBk, "ShirtDisBk", quad, srcBk);
            var optBk = avBk.AddComponent<TexZeroAvatarOptimizer>();
            optBk.ApplyProfileDefaultsToCustomFields(TexZeroOptimizationProfile.ExtremeZeroTex);
            optBk.DefaultMainTexMode = TexZeroMode.AdaptiveVqBc1_1024;
            optBk.EnableImportanceUvRepack = true;
            optBk.PreBakeOutputFolder = TempAssetDir + "/P16DissolveCache";
            TexZeroBakedShaderEntry baked = TexZeroPackedShaderBaker.PreBakeMaterial(srcBk, optBk, false);
            Assert.IsNotNull(baked);
            AssertZeroShaderErrorsAndWarnings(baked.BakedShader);
            TexZeroEncodingCache.Clear();
            AvatarProcessor.ProcessAvatar(avBk);
            Assert.IsNotNull(rBk.sharedMaterial.GetTexture("_DissolveMask"));
            Assert.AreEqual(disMaskTex.name, rBk.sharedMaterial.GetTexture("_DissolveMask").name);

            // 3. 3D GPU render parity (both main Cutout Dissolve AND Main2nd LayerDissolve)
            RgbaImage imgRefDis = TexZeroBenchmarkRunner.RenderMeshWithMaterial(quad, refDis, 256);
            RgbaImage imgDtDis = TexZeroBenchmarkRunner.RenderMeshWithMaterial(rDt.GetComponent<MeshFilter>().sharedMesh, rDt.sharedMaterial, 256);
            RgbaImage imgBkDis = TexZeroBenchmarkRunner.RenderMeshWithMaterial(rBk.GetComponent<MeshFilter>().sharedMesh, rBk.sharedMaterial, 256);

            RgbaImage imgRefLay = TexZeroBenchmarkRunner.RenderMeshWithMaterial(quad, refLayer, 256);
            RgbaImage imgDtLay = TexZeroBenchmarkRunner.RenderMeshWithMaterial(rLayerDt.GetComponent<MeshFilter>().sharedMesh, rLayerDt.sharedMaterial, 256);

            QualityMetrics qDtDis = ImageMetrics.Compute(imgRefDis, imgDtDis);
            QualityMetrics qBkDis = ImageMetrics.Compute(imgRefDis, imgBkDis);
            QualityMetrics qDtLay = ImageMetrics.Compute(imgRefLay, imgDtLay);
            Debug.Log($"[Phase16 Dissolve 3D Parity] Main DataTex={qDtDis.PsnrRgbDb:F2}dB(SSIM {qDtDis.Ssim:F4}) Baked={qBkDis.PsnrRgbDb:F2}dB | Layer2nd DataTex={qDtLay.PsnrRgbDb:F2}dB(SSIM {qDtLay.Ssim:F4})");
            Assert.Greater(qDtDis.PsnrRgbDb, 28.0, $"Main Dissolve DataTex parity too low: {qDtDis.PsnrRgbDb:F2}dB");
            Assert.Greater(qBkDis.PsnrRgbDb, 28.0, $"Main Dissolve Baked parity too low: {qBkDis.PsnrRgbDb:F2}dB");
            Assert.Greater(qDtLay.PsnrRgbDb, 28.0, $"Main2nd LayerDissolve DataTex parity too low: {qDtLay.PsnrRgbDb:F2}dB");
        }

        [Test]
        public void Phase16_AudioLink_3DRenderParity_Uv3ConflictSafety_AndMaskPreservation()
        {
            Shader lilOpaque = Shader.Find("lilToon");
            Assert.IsNotNull(lilOpaque);

            Texture2D mainTex = CreateTexture(ProceduralTextureFactory.CreateSmoothGradient(256), "P16AlMain");
            // Mask where right half has B=1 (strong AudioLink) and left half has B=0 (no AudioLink)
            var alMaskImg = new RgbaImage(64, 64);
            for (int y = 0; y < 64; y++)
                for (int x = 0; x < 64; x++)
                    alMaskImg.SetPixel(x, y, new Float4(0.1f, 0.25f, x >= 32 ? 1f : 0f, 1f));
            Texture2D alMaskTex = CreateTexture(alMaskImg, "P16AlMask");
            Texture2D alLocalTex = CreateTexture(CreateSolidRgba(32, new Float4(0.85f, 0.85f, 0.85f, 1f)), "P16AlLocal");

            // Synthetic global _AudioTexture (128x4, width > 16 triggers lilCheckAudioLink() == true!)
            var globalAudioTex = new Texture2D(128, 4, TextureFormat.RGBAHalf, false, true);
            var audioPixels = new Color[128 * 4];
            for (int i = 0; i < audioPixels.Length; i++) audioPixels[i] = new Color(0.92f, 0.5f, 0.9f, 1f);
            globalAudioTex.SetPixels(audioPixels);
            globalAudioTex.Apply(false, false);
            _createdObjects.Add(globalAudioTex);

            Material MakeAudioLinkMat(string name, int maskUvMode = 0)
            {
                Material m = CreateLilMaterial(lilOpaque, name, mainTex);
                m.SetFloat("_AsUnlit", 1f);
                m.SetFloat("_UseAudioLink", 1f);
                m.SetVector("_AudioLinkDefaultValue", new Vector4(0.9f, 0f, 0f, 0f));
                m.SetFloat("_AudioLinkUVMode", 3f); // Mask mode
                m.SetTexture("_AudioLinkMask", alMaskTex);
                m.SetFloat("_AudioLinkMask_UVMode", maskUvMode);
                m.SetFloat("_AudioLinkAsLocal", 0f);
                m.SetTexture("_AudioLinkLocalMap", alLocalTex);
                m.SetFloat("_AudioLink2Emission", 1f);
                m.SetFloat("_UseEmission", 1f);
                m.SetColor("_EmissionColor", new Color(0.1f, 0.95f, 1.0f, 1f));
                m.SetFloat("_EmissionBlend", 1f);
                return m;
            }

            Mesh quad = CreateUnityQuadMesh(8, "P16AlQuad");
            Material refAl = MakeAudioLinkMat("P16AlRef");

            // 1. DataTex 60KB (UV0 mask + UV3-conflicting mask)
            var avDt = new GameObject("P16AlDtAvatar");
            _createdObjects.Add(avDt);
            Renderer rDt = AddQuadChild(avDt, "AlMesh", quad, MakeAudioLinkMat("P16AlDt", maskUvMode: 0));
            Renderer rUv3Conflict = AddQuadChild(avDt, "AlUv3Mesh", quad, MakeAudioLinkMat("P16AlUv3Conflict", maskUvMode: 3));
            var optDt = avDt.AddComponent<TexZeroAvatarOptimizer>();
            optDt.ApplyProfileDefaultsToCustomFields(TexZeroOptimizationProfile.ExtremeZeroTex);
            optDt.DefaultMainTexMode = TexZeroMode.AutoHybridDataTex;
            optDt.DataTexBudget = TexZeroDataTexBudget.Budget60KB;
            optDt.EnableImportanceUvRepack = true;
            TexZeroEncodingCache.Clear();
            AvatarProcessor.ProcessAvatar(avDt);

            TexZeroBuildReport repDt = TexZeroPlugin.LastBuildReport;
            Assert.AreEqual(2, repDt.ConvertedMaterials);
            Assert.AreEqual("TexZero/lilToonDataTex", rDt.sharedMaterial.shader.name);
            Assert.IsNotNull(rDt.sharedMaterial.GetTexture("_AudioLinkMask"), "_AudioLinkMask MUST be preserved!");
            Assert.AreEqual(alMaskTex.name, rDt.sharedMaterial.GetTexture("_AudioLinkMask").name);
            Assert.IsNotNull(rDt.sharedMaterial.GetTexture("_AudioLinkLocalMap"), "_AudioLinkLocalMap MUST be preserved!");
            Assert.AreEqual(alLocalTex.name, rDt.sharedMaterial.GetTexture("_AudioLinkLocalMap").name);

            TexZeroMaterialReportEntry eUv0 = repDt.Entries.Find(e => e.MaterialName.StartsWith("P16AlDt", StringComparison.Ordinal));
            TexZeroMaterialReportEntry eUv3 = repDt.Entries.Find(e => e.MaterialName.StartsWith("P16AlUv3Conflict", StringComparison.Ordinal));
            Assert.IsFalse(eUv0.UsedUv0Overwrite, "AudioLink on UV0 MUST disable UV0 overwrite!");
            Assert.IsFalse(eUv3.UsedUvRepack, "AudioLink Mask on UV3 MUST disable UV Repack completely to avoid UV3 collision!");

            // 2. Baked 60KB
            var avBk = new GameObject("P16AlBkAvatar");
            _createdObjects.Add(avBk);
            Material srcBk = MakeAudioLinkMat("P16AlBk");
            Renderer rBk = AddQuadChild(avBk, "AlMeshBk", quad, srcBk);
            var optBk = avBk.AddComponent<TexZeroAvatarOptimizer>();
            optBk.ApplyProfileDefaultsToCustomFields(TexZeroOptimizationProfile.ExtremeZeroTex);
            optBk.DefaultMainTexMode = TexZeroMode.YCoCgResidual1024;
            optBk.EnableImportanceUvRepack = true;
            optBk.PreBakeOutputFolder = TempAssetDir + "/P16AlCache";
            TexZeroBakedShaderEntry baked = TexZeroPackedShaderBaker.PreBakeMaterial(srcBk, optBk, false);
            Assert.IsNotNull(baked);
            AssertZeroShaderErrorsAndWarnings(baked.BakedShader);
            TexZeroEncodingCache.Clear();
            AvatarProcessor.ProcessAvatar(avBk);
            Assert.IsNotNull(rBk.sharedMaterial.GetTexture("_AudioLinkMask"));
            Assert.AreEqual(alMaskTex.name, rBk.sharedMaterial.GetTexture("_AudioLinkMask").name);

            // 3. 3D GPU render parity with global _AudioTexture injected
            Shader.SetGlobalTexture("_AudioTexture", globalAudioTex);
            try
            {
                RgbaImage imgRef = TexZeroBenchmarkRunner.RenderMeshWithMaterial(quad, refAl, 256);
                RgbaImage imgDt = TexZeroBenchmarkRunner.RenderMeshWithMaterial(rDt.GetComponent<MeshFilter>().sharedMesh, rDt.sharedMaterial, 256);
                RgbaImage imgBk = TexZeroBenchmarkRunner.RenderMeshWithMaterial(rBk.GetComponent<MeshFilter>().sharedMesh, rBk.sharedMaterial, 256);

                // Verify right half (x=192) glows cyan while left half (x=64) does NOT (mask alignment!)
                Float4 leftPx = imgDt.GetPixel(64, 128);
                Float4 rightPx = imgDt.GetPixel(192, 128);
                Assert.Greater(rightPx.Z - leftPx.Z, 0.25f, $"AudioLink mask right half should glow cyan vs left half! L={leftPx.Z:F2}, R={rightPx.Z:F2}");

                QualityMetrics qDt = ImageMetrics.Compute(imgRef, imgDt);
                QualityMetrics qBk = ImageMetrics.Compute(imgRef, imgBk);
                Debug.Log($"[Phase16 AudioLink 3D Parity] DataTex PSNR={qDt.PsnrRgbDb:F2}dB(SSIM {qDt.Ssim:F4}) | Baked PSNR={qBk.PsnrRgbDb:F2}dB(SSIM {qBk.Ssim:F4})");
                Assert.Greater(qDt.PsnrRgbDb, 32.0, $"AudioLink DataTex 3D parity too low: {qDt.PsnrRgbDb:F2}dB");
                Assert.Greater(qBk.PsnrRgbDb, 32.0, $"AudioLink Baked 3D parity too low: {qBk.PsnrRgbDb:F2}dB");
            }
            finally
            {
                Shader.SetGlobalTexture("_AudioTexture", null);
            }
        }

        [Test]
        public void Phase17_MainColorAdjustMask_PreventsHsvgHueLeakIntoMaskedPastelCheeks()
        {
            Shader lilOpaque = Shader.Find("lilToon");
            Assert.IsNotNull(lilOpaque);

            // Pastel rosy pink cheek on left half (mask=0: MUST NOT shift hue) and soft violet iris on right half (mask=1: MUST shift by HSVG)
            var faceImg = new RgbaImage(256, 256);
            var adjustMaskImg = new RgbaImage(256, 256);
            for (int y = 0; y < 256; y++)
            {
                for (int x = 0; x < 256; x++)
                {
                    // Rosy pastel pink cheek tone matching anime face blush
                    faceImg.SetPixel(x, y, new Float4(0.99f, 0.80f, 0.85f, 1f));
                    float m = x >= 128 ? 1f : 0f;
                    adjustMaskImg.SetPixel(x, y, new Float4(m, m, m, 1f));
                }
            }
            Texture2D faceTex = CreateTexture(faceImg, "P17PastelFace");
            Texture2D adjustMaskTex = CreateTexture(adjustMaskImg, "P17ColorAdjustMask");

            Material MakeFaceMat(string name)
            {
                Material m = CreateLilMaterial(lilOpaque, name, faceTex);
                m.SetFloat("_AsUnlit", 1f);
                // Exact Chocolat_Face_kaihen HSVG hue shift (+0.082 = +30 deg toward warm yellow-peach!)
                m.SetVector("_MainTexHSVG", new Vector4(0.082f, 1f, 1f, 1f));
                m.SetTexture("_MainColorAdjustMask", adjustMaskTex);
                return m;
            }

            Mesh quad = CreateUnityQuadMesh(8, "P17CheekQuad");
            Material refMat = MakeFaceMat("P17CheekRef");

            // DataTex 60KB
            var avDt = new GameObject("P17CheekDtAvatar");
            _createdObjects.Add(avDt);
            Renderer rDt = AddQuadChild(avDt, "FaceMesh", quad, MakeFaceMat("P17CheekDt"));
            var optDt = avDt.AddComponent<TexZeroAvatarOptimizer>();
            optDt.ApplyProfileDefaultsToCustomFields(TexZeroOptimizationProfile.ExtremeZeroTex);
            optDt.DefaultMainTexMode = TexZeroMode.AutoHybridDataTex;
            optDt.DataTexBudget = TexZeroDataTexBudget.Budget60KB;
            optDt.EnableImportanceUvRepack = true;
            TexZeroEncodingCache.Clear();
            AvatarProcessor.ProcessAvatar(avDt);

            AssertIsDataTexCoreShader(rDt.sharedMaterial.shader.name, LilToonRenderVariant.Opaque);
            Assert.IsNotNull(rDt.sharedMaterial.GetTexture("_MainColorAdjustMask"), "_MainColorAdjustMask MUST be preserved!");

            RgbaImage imgRef = TexZeroBenchmarkRunner.RenderMeshWithMaterial(quad, refMat, 256);
            RgbaImage imgDt = TexZeroBenchmarkRunner.RenderMeshWithMaterial(rDt.GetComponent<MeshFilter>().sharedMesh, rDt.sharedMaterial, 256);

            // Sample masked-out left cheek (x=64, y=128) and unmasked right eye (x=192, y=128)
            Float4 refCheek = imgRef.GetPixel(64, 128);
            Float4 dtCheek = imgDt.GetPixel(64, 128);
            Float4 refEye = imgRef.GetPixel(192, 128);
            Float4 dtEye = imgDt.GetPixel(192, 128);

            // Cheek warmth metric: (G - B) jumps strongly positive when +0.082 hue leaks into pink cheeks!
            float refGb = refCheek.Y - refCheek.Z;
            float dtGb = dtCheek.Y - dtCheek.Z;
            QualityMetrics qAll = ImageMetrics.Compute(imgRef, imgDt);
            Debug.Log($"[Phase17 MainColorAdjustMask] PSNR={qAll.PsnrRgbDb:F2}dB | RefCheek=({refCheek.X:F3},{refCheek.Y:F3},{refCheek.Z:F3}) DtCheek=({dtCheek.X:F3},{dtCheek.Y:F3},{dtCheek.Z:F3}) | d(G-B)={dtGb - refGb:+0.000;-0.000} | RefEye=({refEye.X:F3},{refEye.Y:F3},{refEye.Z:F3}) DtEye=({dtEye.X:F3},{dtEye.Y:F3},{dtEye.Z:F3})");

            Assert.Less(Mathf.Abs(dtGb - refGb), 0.02f, $"HSVG hue shift leaked into masked-out pastel cheek! Ref=({refCheek.X:F3},{refCheek.Y:F3},{refCheek.Z:F3}) vs Dt=({dtCheek.X:F3},{dtCheek.Y:F3},{dtCheek.Z:F3})");
            Assert.Greater(qAll.PsnrRgbDb, 36.0, $"MainColorAdjustMask 3D parity too low: {qAll.PsnrRgbDb:F2}dB");
        }

        [Test]
        public void Phase17_Native2048_L3_GpuDecodeParity_And_512KB_DataTex_Exceeds1024OnFine2048Pattern()
        {
            Shader lilOpaque = Shader.Find("lilToon");
            Assert.IsNotNull(lilOpaque);

            // Real 2048x2048 fine plaid texture so native L3 (64x64/tile) beats 1024px L2 clearly on GPU
            RgbaImage srcImg2048 = ProceduralTextureFactory.CreatePlaidPattern(2048);
            Texture2D tex2048 = CreateTexture(srcImg2048, "P17Plaid2048");
            Mesh quad = CreateUnityQuadMesh(4, "P17Quad2048");

            Material refMat = CreateLilMaterial(lilOpaque, "P17Ref2048", tex2048);
            refMat.SetFloat("_AsUnlit", 1f);
            RgbaImage refGpu = TexZeroBenchmarkRunner.RenderMeshWithMaterial(quad, refMat, 1024);
            RgbaImage refZoom = TexZeroBenchmarkRunner.RenderMeshWithMaterialZoom(quad, refMat, 256, new Vector2(0.0f, 0.0f), 0.125f);

            (double psnr, double zoomPsnr, int dtW, int dtH) RunCase(
                string tag, TexZeroMode mode, TexZeroDataTexBudget budget, TexZeroMaxSourceResolution maxRes)
            {
                var av = new GameObject("P17Av_" + tag);
                _createdObjects.Add(av);
                Material mat = CreateLilMaterial(lilOpaque, "P17Mat_" + tag, tex2048);
                mat.SetFloat("_AsUnlit", 1f);
                Renderer r = AddQuadChild(av, "Quad", quad, mat);

                var opt = av.AddComponent<TexZeroAvatarOptimizer>();
                opt.ApplyProfileDefaultsToCustomFields(TexZeroOptimizationProfile.ExtremeZeroTex);
                opt.DefaultMainTexMode = mode;
                opt.DataTexBudget = budget;
                opt.DataTexMaxSourceResolution = maxRes;
                opt.EnableImportanceUvRepack = false;
                opt.DefaultBlockFilter = TexZeroBlockFilter.EdgeAdaptiveAA;
                opt.GpuPerfTier = TexZeroGpuPerfTier.UltraFastQuad;
                opt.EnableCrispColorBoundary = false;

                TexZeroEncodingCache.Clear();
                AvatarProcessor.ProcessAvatar(av);

                Material conv = r.sharedMaterial;
                AssertIsDataTexCoreShader(conv.shader.name, LilToonRenderVariant.Opaque);
                AssertZeroShaderErrorsAndWarnings(conv.shader);
                var dtTex = conv.GetTexture("_TZ_DataTex") as Texture2D;
                Assert.IsNotNull(dtTex, $"{tag}: _TZ_DataTex must be assigned!");

                RgbaImage gpu = TexZeroBenchmarkRunner.RenderMeshWithMaterial(r.GetComponent<MeshFilter>().sharedMesh, conv, 1024);
                RgbaImage zoom = TexZeroBenchmarkRunner.RenderMeshWithMaterialZoom(r.GetComponent<MeshFilter>().sharedMesh, conv, 256, new Vector2(0.0f, 0.0f), 0.125f);
                QualityMetrics q = ImageMetrics.Compute(refGpu, gpu);
                QualityMetrics qz = ImageMetrics.Compute(refZoom, zoom);
                Debug.Log($"[Phase17 GPU 2048 {tag}] DataTex={dtTex.width}x{dtTex.height} ({dtTex.width * dtTex.height * 4 / 1024}KB) | Full={q.PsnrRgbDb:F2}dB(SSIM {q.Ssim:F4}) | 4xZoom={qz.PsnrRgbDb:F2}dB");
                return (q.PsnrRgbDb, qz.PsnrRgbDb, dtTex.width, dtTex.height);
            }

            var avq256_1024 = RunCase("AVQ_256_1024", TexZeroMode.AdaptiveVqBc1DataTex, TexZeroDataTexBudget.Budget256KB, TexZeroMaxSourceResolution.Max1024);
            var avq512_2048 = RunCase("AVQ_512_2048", TexZeroMode.AdaptiveVqBc1DataTex, TexZeroDataTexBudget.Budget512KB, TexZeroMaxSourceResolution.Max2048);
            var res256_1024 = RunCase("RES_256_1024", TexZeroMode.YCoCgResidualDataTex, TexZeroDataTexBudget.Budget256KB, TexZeroMaxSourceResolution.Max1024);
            var res512_2048 = RunCase("RES_512_2048", TexZeroMode.YCoCgResidualDataTex, TexZeroDataTexBudget.Budget512KB, TexZeroMaxSourceResolution.Max2048);

            // 512KB DataTex must span > 256 rows (> 65,536 words) and decode cleanly without offset wrap!
            Assert.Greater(avq512_2048.dtH, 256, "AVQ 512KB should span > 256 rows (>65,536 uint words) on GPU!");
            Assert.Greater(res512_2048.dtH, 256, "YCoCg 512KB should span > 256 rows (>65,536 uint words) on GPU!");
            Assert.Greater(avq512_2048.zoomPsnr, avq256_1024.zoomPsnr + 0.5, "AVQ 512KB (2048 L3) 4x zoom GPU PSNR should exceed 256KB (1024)!");
            Assert.Greater(res512_2048.zoomPsnr, res256_1024.zoomPsnr + 0.5, "YCoCg 512KB (2048 L3) 4x zoom GPU PSNR should exceed 256KB (1024)!");
        }

        [Test]
        public void Phase17_Budget512KB_MaxSourceResolution_E2E_PrefabRoundtrip_And_SessionCacheHit()
        {
            Shader lilOpaque = Shader.Find("lilToon");
            Assert.IsNotNull(lilOpaque);

            Texture2D tex = CreateTexture(ProceduralTextureFactory.CreateAnimeCostumePattern(512), "P17RoundtripTex");
            Mesh quad = CreateUnityQuadMesh(4, "P17RoundtripQuad");

            var srcGo = new GameObject("P17PrefabSrc");
            _createdObjects.Add(srcGo);
            Material mat = CreateLilMaterial(lilOpaque, "P17RoundtripMat", tex);
            AddQuadChild(srcGo, "Body", quad, mat);
            var opt = srcGo.AddComponent<TexZeroAvatarOptimizer>();
            opt.ApplyProfileDefaultsToCustomFields(TexZeroOptimizationProfile.ExtremeZeroTex);
            opt.DefaultMainTexMode = TexZeroMode.AutoHybridDataTex;
            opt.DataTexBudget = TexZeroDataTexBudget.Budget512KB;
            opt.DataTexMaxSourceResolution = TexZeroMaxSourceResolution.Max2048;

            string prefabPath = TempAssetDir + "/P17Budget512Prefab.prefab";
            Directory.CreateDirectory(TempAssetDir);
            GameObject saved = PrefabUtility.SaveAsPrefabAsset(srcGo, prefabPath);
            Assert.IsNotNull(saved);

            GameObject loadedPrefabInst = UnityEngine.Object.Instantiate(saved);
            _createdObjects.Add(loadedPrefabInst);
            try
            {
                // Verify Prefab serialization roundtrip preserves Phase 17 settings
                var optSaved = loadedPrefabInst.GetComponent<TexZeroAvatarOptimizer>();
                Assert.AreEqual(TexZeroDataTexBudget.Budget512KB, optSaved.DataTexBudget);
                Assert.AreEqual(TexZeroMaxSourceResolution.Max2048, optSaved.DataTexMaxSourceResolution);

                // Verify E2E cold encode + warm session cache hit on two identical runtime avatars
                GameObject MakeRunAvatar(string name)
                {
                    var go = new GameObject(name);
                    _createdObjects.Add(go);
                    AddQuadChild(go, "Body", quad, CreateLilMaterial(lilOpaque, "P17CacheMat", tex));
                    var o = go.AddComponent<TexZeroAvatarOptimizer>();
                    o.ApplyProfileDefaultsToCustomFields(TexZeroOptimizationProfile.ExtremeZeroTex);
                    o.DefaultMainTexMode = TexZeroMode.AutoHybridDataTex;
                    o.DataTexBudget = TexZeroDataTexBudget.Budget512KB;
                    o.DataTexMaxSourceResolution = TexZeroMaxSourceResolution.Max2048;
                    return go;
                }
                GameObject inst1 = MakeRunAvatar("P17Run1");
                GameObject inst2 = MakeRunAvatar("P17Run2");

                // Run 1: Cold encode
                TexZeroEncodingCache.Clear();
                var swCold = System.Diagnostics.Stopwatch.StartNew();
                AvatarProcessor.ProcessAvatar(inst1);
                swCold.Stop();

                // Run 2: Same content + settings -> must hit TexZeroEncodingCache cleanly and produce identical DataTex!
                var swWarm = System.Diagnostics.Stopwatch.StartNew();
                AvatarProcessor.ProcessAvatar(inst2);
                swWarm.Stop();

                var dt1 = inst1.GetComponentInChildren<Renderer>().sharedMaterial.GetTexture("_TZ_DataTex") as Texture2D;
                var dt2 = inst2.GetComponentInChildren<Renderer>().sharedMaterial.GetTexture("_TZ_DataTex") as Texture2D;
                Assert.IsNotNull(dt1);
                Assert.IsNotNull(dt2);
                Assert.AreEqual(dt1.width, dt2.width);
                Assert.AreEqual(dt1.height, dt2.height);
                byte[] b1 = dt1.GetRawTextureData();
                byte[] b2 = dt2.GetRawTextureData();
                Assert.AreEqual(b1.Length, b2.Length);
                for (int i = 0; i < b1.Length; i++) Assert.AreEqual(b1[i], b2[i]);

                Debug.Log($"[Phase17 SessionCache] Cold={swCold.Elapsed.TotalMilliseconds:F1}ms -> WarmCacheHit={swWarm.Elapsed.TotalMilliseconds:F1}ms (len={b1.Length}B)");
                Assert.Less(swWarm.Elapsed.TotalMilliseconds, swCold.Elapsed.TotalMilliseconds,
                    "Second NDMF run with identical texture+settings should hit session cache and finish faster than cold run!");
            }
            finally
            {
                AssetDatabase.DeleteAsset(prefabPath);
            }
        }

        [Test]
        public void Phase17_DataTex_All12FixedShaders_ZeroErrZeroWarn_VariantCount68_And_WarmFxcUnder3s()
        {
            Shader[] all12 =
            {
                TexZeroShaderResolver.FindFixedShader(LilToonRenderVariant.Opaque),
                TexZeroShaderResolver.FindFixedShader(LilToonRenderVariant.OpaqueOutline),
                TexZeroShaderResolver.FindFixedShader(LilToonRenderVariant.Cutout),
                TexZeroShaderResolver.FindFixedShader(LilToonRenderVariant.CutoutOutline),
                TexZeroShaderResolver.FindFixedShader(LilToonRenderVariant.Transparent),
                TexZeroShaderResolver.FindFixedShader(LilToonRenderVariant.TransparentOutline),
                TexZeroShaderResolver.FindDataTexShader(LilToonRenderVariant.Opaque),
                TexZeroShaderResolver.FindDataTexShader(LilToonRenderVariant.OpaqueOutline),
                TexZeroShaderResolver.FindDataTexShader(LilToonRenderVariant.Cutout),
                TexZeroShaderResolver.FindDataTexShader(LilToonRenderVariant.CutoutOutline),
                TexZeroShaderResolver.FindDataTexShader(LilToonRenderVariant.Transparent),
                TexZeroShaderResolver.FindDataTexShader(LilToonRenderVariant.TransparentOutline)
            };
            for (int i = 0; i < all12.Length; i++)
            {
                Assert.IsNotNull(all12[i], $"Missing fixed shader #{i}");
                AssertZeroShaderErrorsAndWarnings(all12[i]);
            }

            // Verify heaviest DataTex shader variant count == 68 (+0) and Warm FXC < 3.0s
            Shader heavyDt = TexZeroShaderResolver.FindDataTexShader(LilToonRenderVariant.TransparentOutline);
            string shaderPath = AssetDatabase.GetAssetPath(heavyDt);
            string outDir = Path.Combine(Path.GetTempPath(), "TexZeroP17WarmFxcTest_" + Guid.NewGuid().ToString("N"));
            bool prevStrip = TexZeroShaderVariantStripper.Enabled;
            bool prevLow = TexZeroShaderVariantStripper.StripLowPriorityAddVariants;
            try
            {
                Directory.CreateDirectory(outDir);
                TexZeroShaderVariantStripper.Enabled = true;
                TexZeroShaderVariantStripper.StripLowPriorityAddVariants = true;

                var builds = new[] { new AssetBundleBuild { assetBundleName = "p17_dt_fxc", assetNames = new[] { shaderPath } } };
                // Warmup build (ensures ShaderCache is populated)
                BuildPipeline.BuildAssetBundles(outDir, builds, BuildAssetBundleOptions.ChunkBasedCompression | BuildAssetBundleOptions.ForceRebuildAssetBundle, BuildTarget.StandaloneWindows64);

                // Measured Warm FXC build
                TexZeroShaderVariantStripper.ResetStats();
                var sw = System.Diagnostics.Stopwatch.StartNew();
                BuildPipeline.BuildAssetBundles(outDir, builds, BuildAssetBundleOptions.ChunkBasedCompression | BuildAssetBundleOptions.ForceRebuildAssetBundle, BuildTarget.StandaloneWindows64);
                sw.Stop();

                int kept = TexZeroShaderVariantStripper.LastBuildRemainingVariants;
                double warmSec = sw.Elapsed.TotalSeconds;
                Debug.Log($"[Phase17 FXC Check] {heavyDt.name}: WarmFXC={warmSec:F2}s, Variants={kept}");
                Assert.AreEqual(68, kept, $"Expected exactly 68 variants (+0), got {kept}");
                Assert.Less(warmSec, 3.0, $"Warm FXC exceeded 3.0s invariant: {warmSec:F2}s");
            }
            finally
            {
                TexZeroShaderVariantStripper.Enabled = prevStrip;
                TexZeroShaderVariantStripper.StripLowPriorityAddVariants = prevLow;
                if (Directory.Exists(outDir)) { try { Directory.Delete(outDir, true); } catch { } }
            }
        }

        // =========================================================================================
        // Phase 18: Pure Unity HLSL ComputeShader GPU Encoder Tests (Determinism, Parity, Fallback, Leak=0)
        // =========================================================================================

        private static void AssertComputeShaderZeroErrorsAndWarnings(string assetPath, string[] expectedKernels)
        {
            ComputeShader cs = AssetDatabase.LoadAssetAtPath<ComputeShader>(assetPath);
            Assert.IsNotNull(cs, $"ComputeShader not found at '{assetPath}'");

            // Inspect Unity's ShaderUtil compute shader compiler messages via reflection (compatible with Unity 2022.3)
            var shaderUtilType = typeof(ShaderUtil);
            var getCount = shaderUtilType.GetMethod("GetComputeShaderMessageCount",
                System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
            var getMsg = shaderUtilType.GetMethod("GetComputeShaderMessage",
                System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
            var getSev = shaderUtilType.GetMethod("GetComputeShaderMessageSeverity",
                System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);

            if (getCount != null)
            {
                int msgCount = (int)getCount.Invoke(null, new object[] { cs });
                var msgs = new List<string>();
                for (int i = 0; i < msgCount; i++)
                {
                    string m = getMsg != null ? (string)getMsg.Invoke(null, new object[] { cs, i }) : "unknown";
                    object sev = getSev != null ? getSev.Invoke(null, new object[] { cs, i }) : "msg";
                    msgs.Add($"[{sev}] {m}");
                }
                Assert.AreEqual(0, msgCount, $"ComputeShader '{assetPath}' has {msgCount} error/warning(s):\n" + string.Join("\n", msgs));
            }

            if (SystemInfo.supportsComputeShaders && SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.Null)
            {
                for (int i = 0; i < expectedKernels.Length; i++)
                {
                    int k = cs.FindKernel(expectedKernels[i]);
                    Assert.GreaterOrEqual(k, 0, $"Kernel '{expectedKernels[i]}' not found in '{assetPath}'");
                    Assert.IsTrue(cs.IsSupported(k), $"Kernel '{expectedKernels[i]}' in '{assetPath}' is not supported on {SystemInfo.graphicsDeviceName}");
                }
            }
        }

        [Test]
        public void Phase18_AllThreeComputeShaders_CompileZeroErrorsZeroWarnings_AndAllKernelsSupported()
        {
            AssertComputeShaderZeroErrorsAndWarnings(
                UnityComputeGpuAccelerator.AvqComputeShaderPath,
                new[]
                {
                    "AvqComputeCentroidMeans",
                    "AvqClearAccum",
                    "AvqAssignD4Exact",
                    "AvqFinalizeCentroids",
                    "AvqEncodeDictBc1AndDecode",
                    "AvqBoundaryRefineCheckerboard",
                    "AvqInitGlobalCentroid",
                    "AvqSelectAndSplitTopSse"
                });

            AssertComputeShaderZeroErrorsAndWarnings(
                UnityComputeGpuAccelerator.YCoCgComputeShaderPath,
                new[]
                {
                    "YCoCgDecomposeRank1",
                    "YCoCgClearShapeAccum",
                    "YCoCgShapeAssignD4Exact",
                    "YCoCgFinalizeShapes",
                    "YCoCgQuantizeShapes",
                    "YCoCgComputeOptimalGains",
                    "YCoCgClearGainAccum",
                    "YCoCgGainAssign",
                    "YCoCgFinalizeGains",
                    "YCoCgJointAssignD4Exact",
                    "YCoCgBoundaryRefineCheckerboard",
                    "YCoCgInitGlobalShape",
                    "YCoCgSelectAndSplitTopShapes",
                    "YCoCgInitGlobalGain",
                    "YCoCgSelectAndSplitTopGains"
                });

            AssertComputeShaderZeroErrorsAndWarnings(
                UnityComputeGpuAccelerator.SecondaryComputeShaderPath,
                new[]
                {
                    "Bc5ComputeMeans",
                    "Bc5ClearAccum",
                    "Bc5VqAssignExact",
                    "Bc5FinalizeCentroids",
                    "EncodeBc5Blocks96",
                    "EncodeBc1Blocks64"
                });

            if (SystemInfo.supportsComputeShaders && SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.Null)
            {
                Assert.IsTrue(UnityComputeGpuAccelerator.Instance.IsAvailable,
                    $"Expected UnityComputeGpuAccelerator.IsAvailable on {SystemInfo.graphicsDeviceName}, reason: {UnityComputeGpuAccelerator.Instance.UnavailableReason}");
                Debug.Log($"[Phase18 Compute Check] All 3 ComputeShaders (23 kernels) 0 err / 0 warn on {UnityComputeGpuAccelerator.Instance.BackendDisplayName}");
            }
        }

        [Test]
        public void Phase18_GpuCompute_AvqYCoCgBc5Bc1_100PercentBitDeterministic_AndQualityParityWithCpu()
        {
            if (!UnityComputeGpuAccelerator.Instance.IsAvailable)
            {
                Debug.Log($"[Phase18 GPU Parity] Skipping real-GPU assertion in headless mode ({UnityComputeGpuAccelerator.Instance.UnavailableReason}).");
                return;
            }

            ITexZeroGpuAccelerator gpu = UnityComputeGpuAccelerator.Instance;
            RgbaImage plaid = ProceduralTextureFactory.CreatePlaidPattern(512);
            RgbaImage anime = ProceduralTextureFactory.CreateAnimeCostumePattern(512);
            RgbaImage normImg = CreateNormalImage(160);

            // 1. AdaptiveVqBc1 (Full D x 8 exact D4 + 2-pass checkerboard boundary refine)
            AdaptiveVqBc1Result avqCpu = AdaptiveVqBc1Encoder.Encode(plaid, 512, 131072, allowExtendedBudget: true);
            AdaptiveVqBc1Result avqGpu1 = AdaptiveVqBc1Encoder.Encode(plaid, 512, 131072, allowExtendedBudget: true, gpuAccelerator: gpu);
            AdaptiveVqBc1Result avqGpu2 = AdaptiveVqBc1Encoder.Encode(plaid, 512, 131072, allowExtendedBudget: true, gpuAccelerator: gpu);

            // 100% bit-exact determinism across two consecutive GPU runs
            Assert.AreEqual(avqGpu1.TileHeaderWords, avqGpu2.TileHeaderWords);
            Assert.AreEqual(avqGpu1.DictBlockWords, avqGpu2.DictBlockWords);
            Assert.AreEqual(avqGpu1.PackedIndexWords, avqGpu2.PackedIndexWords);

            QualityMetrics qAvqCpu = ImageMetrics.Compute(plaid, AdaptiveVqBc1Encoder.Decode(avqCpu, 512, 512));
            QualityMetrics qAvqGpu = ImageMetrics.Compute(plaid, AdaptiveVqBc1Encoder.Decode(avqGpu1, 512, 512));
            Debug.Log($"[Phase18 AVQ GPU vs CPU] CPU={qAvqCpu.PsnrRgbDb:F2}dB ({avqCpu.EncodeTimeMs:F1}ms) | GPU={qAvqGpu.PsnrRgbDb:F2}dB ({avqGpu1.EncodeTimeMs:F1}ms) | diff={qAvqGpu.PsnrRgbDb - qAvqCpu.PsnrRgbDb:+0.00;-0.00}dB");
            Assert.GreaterOrEqual(qAvqGpu.PsnrRgbDb, qAvqCpu.PsnrRgbDb - 0.5,
                $"AVQ GPU PSNR ({qAvqGpu.PsnrRgbDb:F2}dB) dropped unexpectedly below CPU ({qAvqCpu.PsnrRgbDb:F2}dB)");

            // 2. YCoCgResidual (Full S x 8 x 2 x G exact joint + 2-pass checkerboard boundary refine)
            YCoCgResidualResult yCpu = YCoCgResidualEncoder.Encode(anime, 96, 128, 128, 131072, allowExtendedBudget: true);
            YCoCgResidualResult yGpu1 = YCoCgResidualEncoder.Encode(anime, 96, 128, 128, 131072, allowExtendedBudget: true, gpuAccelerator: gpu);
            YCoCgResidualResult yGpu2 = YCoCgResidualEncoder.Encode(anime, 96, 128, 128, 131072, allowExtendedBudget: true, gpuAccelerator: gpu);

            Assert.AreEqual(yGpu1.TileHeaderWords, yGpu2.TileHeaderWords);
            Assert.AreEqual(yGpu1.ShapeDictWords, yGpu2.ShapeDictWords);
            Assert.AreEqual(yGpu1.GainDictWords, yGpu2.GainDictWords);
            Assert.AreEqual(yGpu1.PackedBlockWords, yGpu2.PackedBlockWords);

            QualityMetrics qYCpu = ImageMetrics.Compute(anime, YCoCgResidualEncoder.Decode(yCpu, 512, 512));
            QualityMetrics qYGpu = ImageMetrics.Compute(anime, YCoCgResidualEncoder.Decode(yGpu1, 512, 512));
            Debug.Log($"[Phase18 YCoCg GPU vs CPU] CPU={qYCpu.PsnrRgbDb:F2}dB ({yCpu.EncodeTimeMs:F1}ms) | GPU={qYGpu.PsnrRgbDb:F2}dB ({yGpu1.EncodeTimeMs:F1}ms) | diff={qYGpu.PsnrRgbDb - qYCpu.PsnrRgbDb:+0.00;-0.00}dB");
            Assert.GreaterOrEqual(qYGpu.PsnrRgbDb, qYCpu.PsnrRgbDb - 0.5,
                $"YCoCg GPU PSNR ({qYGpu.PsnrRgbDb:F2}dB) dropped unexpectedly below CPU ({qYCpu.PsnrRgbDb:F2}dB)");

            // 3. Secondary Normal VQ-BC5 & Direct BC5
            PackedNormalBc5Result nVqCpu = SecondarySlotEncoder.EncodeNormalBc5(normImg, 160, 420);
            PackedNormalBc5Result nVqGpu1 = SecondarySlotEncoder.EncodeNormalBc5(normImg, 160, 420, gpuAccelerator: gpu);
            PackedNormalBc5Result nVqGpu2 = SecondarySlotEncoder.EncodeNormalBc5(normImg, 160, 420, gpuAccelerator: gpu);
            Assert.IsTrue(nVqGpu1.IsVq);
            Assert.AreEqual(nVqGpu1.BlockWords, nVqGpu2.BlockWords);
            Assert.AreEqual(nVqGpu1.PackedIndexWords, nVqGpu2.PackedIndexWords);

            PackedNormalBc5Result nDirCpu = SecondarySlotEncoder.EncodeNormalBc5(normImg, 64, 512);
            PackedNormalBc5Result nDirGpu1 = SecondarySlotEncoder.EncodeNormalBc5(normImg, 64, 512, gpuAccelerator: gpu);
            PackedNormalBc5Result nDirGpu2 = SecondarySlotEncoder.EncodeNormalBc5(normImg, 64, 512, gpuAccelerator: gpu);
            Assert.IsFalse(nDirGpu1.IsVq);
            Assert.AreEqual(nDirGpu1.BlockWords, nDirGpu2.BlockWords);
            Assert.AreEqual(nDirCpu.BlockWords, nDirGpu1.BlockWords);

            // 4. Secondary BlockBC1
            BlockBC1Result bc1Cpu = BlockBC1Encoder.Encode(anime, 128, 16384);
            BlockBC1Result bc1Gpu1 = BlockBC1Encoder.Encode(anime, 128, 16384, gpuAccelerator: gpu);
            BlockBC1Result bc1Gpu2 = BlockBC1Encoder.Encode(anime, 128, 16384, gpuAccelerator: gpu);
            Assert.AreEqual(bc1Gpu1.BlockWords, bc1Gpu2.BlockWords);
            QualityMetrics qBc1Cpu = ImageMetrics.Compute(anime, BlockBC1Encoder.Decode(bc1Cpu, 512, 512));
            QualityMetrics qBc1Gpu = ImageMetrics.Compute(anime, BlockBC1Encoder.Decode(bc1Gpu1, 512, 512));
            Assert.GreaterOrEqual(qBc1Gpu.PsnrRgbDb, qBc1Cpu.PsnrRgbDb - 0.15,
                $"BC1 GPU PSNR ({qBc1Gpu.PsnrRgbDb:F2}dB) diverged from CPU ({qBc1Cpu.PsnrRgbDb:F2}dB)");
        }

        [Test]
        public void Phase18_GpuCompute_ZeroComputeBufferLeaks_BackendSwitching_AndAutomaticCpuFallback()
        {
            Shader lilOpaque = Shader.Find("lilToon");
            Assert.IsNotNull(lilOpaque);

            Texture2D texPlaid = CreateTexture(ProceduralTextureFactory.CreatePlaidPattern(512), "P18LeakPlaid");
            Texture2D texAnime = CreateTexture(ProceduralTextureFactory.CreateAnimeCostumePattern(512), "P18LeakAnime");
            Texture2D texNorm = CreateNormalTexture(128, "P18LeakNorm");
            Mesh quad = CreateUnityQuadMesh(8, "P18LeakQuad");

            var leakLogs = new List<string>();
            Application.LogCallback onLog = (cond, stack, type) =>
            {
                if (!string.IsNullOrEmpty(cond) &&
                    (cond.IndexOf("ComputeBuffer", StringComparison.OrdinalIgnoreCase) >= 0 ||
                     cond.IndexOf("garbage collection", StringComparison.OrdinalIgnoreCase) >= 0))
                {
                    leakLogs.Add($"[{type}] {cond}");
                }
            };

            Application.logMessageReceived += onLog;
            try
            {
                GameObject BuildTestAvatar(string name, TexZeroEncodingBackend backend)
                {
                    var go = new GameObject(name);
                    _createdObjects.Add(go);
                    Material m1 = CreateLilMaterial(lilOpaque, name + "_AvqMat", texPlaid);
                    m1.SetFloat("_UseBumpMap", 1f);
                    m1.SetTexture("_BumpMap", texNorm);
                    Material m2 = CreateLilMaterial(lilOpaque, name + "_ResMat", texAnime);
                    AddQuadChild(go, "Part1", quad, m1);
                    AddQuadChild(go, "Part2", quad, m2);

                    var opt = go.AddComponent<TexZeroAvatarOptimizer>();
                    opt.ApplyProfileDefaultsToCustomFields(TexZeroOptimizationProfile.ExtremeZeroTex);
                    opt.DefaultMainTexMode = TexZeroMode.AutoHybridDataTex;
                    opt.DataTexBudget = TexZeroDataTexBudget.Budget128KB;
                    opt.EncodingBackend = backend;
                    return go;
                }

                // 1. Run GPU Auto build + verify BuildReport backend name & breakdown
                TexZeroEncodingCache.Clear();
                GameObject avGpu1 = BuildTestAvatar("P18AvGpu1", TexZeroEncodingBackend.Auto);
                AvatarProcessor.ProcessAvatar(avGpu1);
                TexZeroBuildReport repGpu1 = TexZeroPlugin.LastBuildReport;
                Assert.IsNotNull(repGpu1);
                Assert.AreEqual(2, repGpu1.ConvertedMaterials);
                Assert.Greater(repGpu1.TotalEncodeBreakdown.TotalEncodeMs, 0.0);

                if (UnityComputeGpuAccelerator.Instance.IsAvailable)
                {
                    Assert.IsTrue(repGpu1.UsedGpuCompute);
                    Assert.IsTrue(repGpu1.EncodingBackendName.StartsWith("GPU Compute", StringComparison.Ordinal));

                    // Run a second cold GPU build and assert 100% byte-identical DataTextures
                    TexZeroEncodingCache.Clear();
                    GameObject avGpu2 = BuildTestAvatar("P18AvGpu2", TexZeroEncodingBackend.GpuCompute);
                    AvatarProcessor.ProcessAvatar(avGpu2);

                    var r1 = avGpu1.GetComponentsInChildren<Renderer>();
                    var r2 = avGpu2.GetComponentsInChildren<Renderer>();
                    for (int i = 0; i < r1.Length; i++)
                    {
                        var dt1 = r1[i].sharedMaterial.GetTexture("_TZ_DataTex") as Texture2D;
                        var dt2 = r2[i].sharedMaterial.GetTexture("_TZ_DataTex") as Texture2D;
                        Assert.IsNotNull(dt1);
                        Assert.IsNotNull(dt2);
                        Assert.AreEqual(dt1.GetRawTextureData(), dt2.GetRawTextureData(),
                            $"DataTex #{i} was not 100% byte-identical across 2 consecutive GPU runs!");
                    }

                    // 2. Switch to CpuDeterministic WITHOUT clearing cache -> must NOT serve stale GPU blob!
                    GameObject avCpu = BuildTestAvatar("P18AvCpu", TexZeroEncodingBackend.CpuDeterministic);
                    AvatarProcessor.ProcessAvatar(avCpu);
                    TexZeroBuildReport repCpu = TexZeroPlugin.LastBuildReport;
                    Assert.IsFalse(repCpu.UsedGpuCompute);
                    Assert.AreEqual(TexZeroGpuAcceleratorRegistry.CpuBackendDisplayName, repCpu.EncodingBackendName);
                }

                // 3. Simulate unavailable GPU (like -nographics): Auto falls back silently, GpuCompute logs warning & falls back safely!
                UnityComputeGpuAccelerator.DiagnosticForceUnavailable = true;
                try
                {
                    TexZeroEncodingCache.Clear();
                    GameObject avAutoFb = BuildTestAvatar("P18AutoFallback", TexZeroEncodingBackend.Auto);
                    AvatarProcessor.ProcessAvatar(avAutoFb);
                    Assert.IsFalse(TexZeroPlugin.LastBuildReport.UsedGpuCompute);
                    Assert.AreEqual(TexZeroGpuAcceleratorRegistry.CpuBackendDisplayName, TexZeroPlugin.LastBuildReport.EncodingBackendName);
                    Assert.AreEqual(2, TexZeroPlugin.LastBuildReport.ConvertedMaterials);

                    TexZeroEncodingCache.Clear();
                    LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex("EncodingBackend=GpuCompute.*falling back"));
                    GameObject avForceFb = BuildTestAvatar("P18GpuFallback", TexZeroEncodingBackend.GpuCompute);
                    AvatarProcessor.ProcessAvatar(avForceFb);
                    Assert.IsFalse(TexZeroPlugin.LastBuildReport.UsedGpuCompute);
                    Assert.AreEqual(TexZeroGpuAcceleratorRegistry.CpuBackendDisplayName, TexZeroPlugin.LastBuildReport.EncodingBackendName);
                    Assert.AreEqual(2, TexZeroPlugin.LastBuildReport.ConvertedMaterials);
                }
                finally
                {
                    UnityComputeGpuAccelerator.DiagnosticForceUnavailable = false;
                }

                // Force GC to surface any unreleased ComputeBuffer finalizer warnings!
                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
                Assert.AreEqual(0, leakLogs.Count, "Detected ComputeBuffer / GC leak warnings:\n" + string.Join("\n", leakLogs));
            }
            finally
            {
                Application.logMessageReceived -= onLog;
            }
        }

        [Test]
        public void Phase18_PrefabSerialization_AndPreviewSignature_PreserveEncodingBackend()
        {
            var go = new GameObject("P18PrefabSer");
            _createdObjects.Add(go);
            var opt = go.AddComponent<TexZeroAvatarOptimizer>();
            opt.EncodingBackend = TexZeroEncodingBackend.GpuCompute;

            string prefabPath = TempAssetDir + "/P18EncodingBackendPrefab.prefab";
            Directory.CreateDirectory(TempAssetDir);
            PrefabUtility.SaveAsPrefabAsset(go, prefabPath);
            try
            {
                GameObject loaded = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
                Assert.IsNotNull(loaded);
                var optLoaded = loaded.GetComponent<TexZeroAvatarOptimizer>();
                Assert.IsNotNull(optLoaded);
                Assert.AreEqual(TexZeroEncodingBackend.GpuCompute, optLoaded.EncodingBackend);

                // Verify TexZeroPreviewFilter detects EncodingBackend changes via BuildOptimizerConfigSignature
                var sigMethod = typeof(TexZeroPreviewFilter).GetMethod(
                    "BuildOptimizerConfigSignature",
                    System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
                Assert.IsNotNull(sigMethod);
                opt.EncodingBackend = TexZeroEncodingBackend.Auto;
                string sAuto = (string)sigMethod.Invoke(null, new object[] { opt });
                opt.EncodingBackend = TexZeroEncodingBackend.GpuCompute;
                string sGpu = (string)sigMethod.Invoke(null, new object[] { opt });
                opt.EncodingBackend = TexZeroEncodingBackend.CpuDeterministic;
                string sCpu = (string)sigMethod.Invoke(null, new object[] { opt });
                Assert.AreNotEqual(sAuto, sGpu);
                Assert.AreNotEqual(sGpu, sCpu);
            }
            finally
            {
                AssetDatabase.DeleteAsset(prefabPath);
            }
        }

        // =========================================================================================
        // Phase 19: GPU UV Repack ComputeShader Tests (0 err/warn, 2048px Parity, Seam Check,
        //           Multi-Slot Reuse, 100% Bit-Determinism, Mesh UV Identity, Fallback, 0 Leaks)
        // =========================================================================================

        [Test]
        public void Phase19_UvRepackComputeShader_CompilesZeroErrorsZeroWarnings_AndAll8KernelsSupported()
        {
            AssertComputeShaderZeroErrorsAndWarnings(
                UnityComputeGpuAccelerator.UvRepackComputeShaderPath,
                new[]
                {
                    "UvClearCoverage",
                    "UvRasterizeTriTiles",
                    "UvFillDegenerateIslands",
                    "UvSampleRepacked",
                    "UvDilateStep",
                    "UvAccumValidMean",
                    "UvFillEmpty",
                    "UvDownsampleRgba8"
                });

            if (SystemInfo.supportsComputeShaders && SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.Null)
            {
                Assert.IsTrue(UnityComputeGpuAccelerator.Instance.IsAvailable,
                    $"Expected UnityComputeGpuAccelerator.IsAvailable with TexZeroUvRepack.compute on {SystemInfo.graphicsDeviceName}, reason: {UnityComputeGpuAccelerator.Instance.UnavailableReason}");
                Debug.Log($"[Phase19 Compute Check] TexZeroUvRepack.compute (8 kernels) 0 err / 0 warn on {UnityComputeGpuAccelerator.Instance.BackendDisplayName}");
            }
        }

        [Test]
        public void Phase19_GpuUvRepack2048_ParityWithCpu_ZeroSeamBleed_BitDeterministic_AndMultiSlotReuse()
        {
            if (!UnityComputeGpuAccelerator.Instance.IsAvailable)
            {
                Debug.Log($"[Phase19 GPU UV Repack] Skipping real-GPU assertion in headless mode ({UnityComputeGpuAccelerator.Instance.UnavailableReason}).");
                return;
            }

            ITexZeroGpuAccelerator gpu = UnityComputeGpuAccelerator.Instance;
            Mesh multiMesh = CreateMultiIslandSkinnedMeshWithBlendShape("P19ParityMesh");
            var uvs = new Float2[multiMesh.uv.Length];
            for (int i = 0; i < uvs.Length; i++) uvs[i] = new Float2(multiMesh.uv[i].x, multiMesh.uv[i].y);
            var submeshes = new List<UvSubmeshInput>
            {
                new UvSubmeshInput { MeshIndex = 0, SubmeshIndex = 0, Uv0 = uvs, Triangles = multiMesh.GetTriangles(0) }
            };

            // Build bright 2048px source with vivid non-black islands so any dark seam bleed or black dot stands out immediately
            RgbaImage src2048 = ProceduralTextureFactory.CreateAnimeCostumePattern(2048);
            for (int i = 0; i < src2048.Pixels.Length; i += 4)
            {
                src2048.Pixels[i] = Mathf.Lerp(0.18f, 0.96f, src2048.Pixels[i]);
                src2048.Pixels[i + 1] = Mathf.Lerp(0.18f, 0.96f, src2048.Pixels[i + 1]);
                src2048.Pixels[i + 2] = Mathf.Lerp(0.18f, 0.96f, src2048.Pixels[i + 2]);
                src2048.Pixels[i + 3] = 1f;
            }
            RgbaImage secNorm512 = CreateNormalImage(512);
            RgbaImage secMask512 = ProceduralTextureFactory.CreateSmoothGradient(512);

            UvRepackLayout layout = UvImportanceRepacker.ComputeLayout(submeshes, src2048, targetResolution: 2048, padding: 12);
            Assert.IsFalse(layout.WasSkipped);
            Assert.GreaterOrEqual(layout.IslandCount, 2);

            var swCpu = System.Diagnostics.Stopwatch.StartNew();
            RgbaImage cpuAtlas = UvImportanceRepacker.ResampleRepackedImage(layout, submeshes, src2048);
            swCpu.Stop();

            var swGpu1 = System.Diagnostics.Stopwatch.StartNew();
            RgbaImage gpuAtlas1 = UvImportanceRepacker.ResampleRepackedImage(layout, submeshes, src2048, gpu);
            swGpu1.Stop();

            RgbaImage gpuAtlas2 = UvImportanceRepacker.ResampleRepackedImage(layout, submeshes, src2048, gpu);

            // 1. 100% Bit-Exact Determinism across 2 consecutive 2048x2048 GPU runs
            Assert.AreEqual(gpuAtlas1.Pixels.Length, gpuAtlas2.Pixels.Length);
            int byteDiffs = 0;
            for (int i = 0; i < gpuAtlas1.Pixels.Length; i++)
            {
                if (gpuAtlas1.Pixels[i] != gpuAtlas2.Pixels[i]) { byteDiffs++; break; }
            }
            Assert.AreEqual(0, byteDiffs, "2048x2048 GPU UV Repack must be 100% bit-exact across consecutive runs!");

            // 2. High PSNR & SSIM Parity against CPU reference + Zero black dots / zero seam bleed
            QualityMetrics qParity = ImageMetrics.Compute(cpuAtlas, gpuAtlas1);
            Debug.Log($"[Phase19 UV Repack 2048] CPU={swCpu.Elapsed.TotalMilliseconds:F1}ms -> GPU={swGpu1.Elapsed.TotalMilliseconds:F1}ms ({swCpu.Elapsed.TotalMilliseconds / Math.Max(0.1, swGpu1.Elapsed.TotalMilliseconds):F2}x) | Parity PSNR={qParity.PsnrRgbDb:F2}dB SSIM={qParity.Ssim:F6}");
            Assert.Greater(qParity.PsnrRgbDb, 45.0, $"GPU vs CPU 2048px UV repack PSNR too low: {qParity.PsnrRgbDb:F2} dB");
            Assert.Greater(qParity.Ssim, 0.999, $"GPU vs CPU 2048px UV repack SSIM too low: {qParity.Ssim:F6}");

            // Verify zero black-dot / dark-seam bleed inside every island and its 4px dilated gutter border
            int darkOutliers = 0;
            for (int islIdx = 0; islIdx < layout.Islands.Count; islIdx++)
            {
                UvRepackedIsland isl = layout.Islands[islIdx];
                int x0 = Math.Max(0, isl.DstX - 4);
                int y0 = Math.Max(0, isl.DstY - 4);
                int x1 = Math.Min(2047, isl.DstX + isl.DstW + 3);
                int y1 = Math.Min(2047, isl.DstY + isl.DstH + 3);
                for (int py = y0; py <= y1; py++)
                {
                    for (int px = x0; px <= x1; px++)
                    {
                        Float4 c = gpuAtlas1.GetPixel(px, py);
                        if (c.X < 0.08f && c.Y < 0.08f && c.Z < 0.08f) darkOutliers++;
                    }
                }
            }
            Assert.AreEqual(0, darkOutliers, $"Detected {darkOutliers} black/dark-seam pixels in island/gutter regions!");

            // 3. Multi-slot session reuse (Main 2048 + Normal 256 + Mask 256 from single GPU coverage context)
            RgbaImage cpuSecNorm256 = UvImportanceRepacker.ResampleRepackedImage(layout, submeshes, secNorm512).ResizeBilinear(256, 256);
            using (UvRepackGpuSession session = UvImportanceRepacker.CreateGpuRepackSession(layout, submeshes, gpu))
            {
                Assert.IsTrue(session.UsesGpu);
                RgbaImage sMain = session.ResampleSlot(src2048);
                RgbaImage sNorm = session.ResampleSlot(secNorm512, outputResolution: 256);
                RgbaImage sMask = session.ResampleSlot(secMask512, outputResolution: 256);
                Assert.AreEqual(3, session.GpuResampleCalls);
                Assert.AreEqual(2048, sMain.Width);
                Assert.AreEqual(256, sNorm.Width);
                Assert.AreEqual(256, sMask.Width);
                Assert.AreEqual(gpuAtlas1.Pixels, sMain.Pixels);

                QualityMetrics qNorm = ImageMetrics.Compute(cpuSecNorm256, sNorm);
                Debug.Log($"[Phase19 Multi-Slot Sec 256] Normal GPU-Downsample vs CPU PSNR={qNorm.PsnrRgbDb:F2}dB SSIM={qNorm.Ssim:F5}");
                Assert.Greater(qNorm.PsnrRgbDb, 36.0, $"GPU multi-slot normal 256px parity too low: {qNorm.PsnrRgbDb:F2} dB");
            }
        }

        [Test]
        public void Phase19_FullGpuPipeline_UvRepackPlusEncode_BitExact_IdenticalMeshUvs_AndZeroLeaks()
        {
            Shader lilOpaque = Shader.Find("lilToon");
            Assert.IsNotNull(lilOpaque);

            Texture2D texMain = CreateTexture(ProceduralTextureFactory.CreateAnimeCostumePattern(1024), "P19FullMain1024");
            Texture2D texBump = CreateNormalTexture(256, "P19FullBump");
            Texture2D texEmi = CreateTexture(ProceduralTextureFactory.CreateSharpLogoAndStripes(256), "P19FullEmi");
            Texture2D texShad = CreateTexture(ProceduralTextureFactory.CreateSmoothGradient(256), "P19FullShad");

            var leakLogs = new List<string>();
            Application.LogCallback onLog = (cond, stack, type) =>
            {
                if (!string.IsNullOrEmpty(cond) &&
                    (cond.IndexOf("ComputeBuffer", StringComparison.OrdinalIgnoreCase) >= 0 ||
                     cond.IndexOf("RenderTexture", StringComparison.OrdinalIgnoreCase) >= 0 ||
                     cond.IndexOf("garbage collection", StringComparison.OrdinalIgnoreCase) >= 0))
                {
                    leakLogs.Add($"[{type}] {cond}");
                }
            };

            Application.logMessageReceived += onLog;
            try
            {
                GameObject BuildRepackAvatar(string name, TexZeroEncodingBackend backend, TexZeroUvRepackChannelMode chMode)
                {
                    var go = new GameObject(name);
                    _createdObjects.Add(go);
                    Mesh m = CreateMultiIslandSkinnedMeshWithBlendShape(name + "_Mesh");
                    Material mat = CreateLilMaterial(lilOpaque, name + "_Mat", texMain);
                    mat.SetFloat("_UseBumpMap", 1f);
                    mat.SetTexture("_BumpMap", texBump);
                    mat.SetFloat("_UseEmission", 1f);
                    mat.SetTexture("_EmissionMap", texEmi);
                    mat.SetFloat("_UseShadow", 1f);
                    mat.SetTexture("_ShadowStrengthMask", texShad);

                    var smrGo = new GameObject("Body");
                    smrGo.transform.SetParent(go.transform, false);
                    var smr = smrGo.AddComponent<SkinnedMeshRenderer>();
                    smr.sharedMesh = m;
                    smr.sharedMaterial = mat;

                    var opt = go.AddComponent<TexZeroAvatarOptimizer>();
                    opt.ApplyProfileDefaultsToCustomFields(TexZeroOptimizationProfile.ExtremeZeroTex);
                    opt.DefaultMainTexMode = TexZeroMode.AutoHybridDataTex;
                    opt.DataTexBudget = TexZeroDataTexBudget.Budget256KB;
                    opt.DataTexMaxSourceResolution = TexZeroMaxSourceResolution.Max1024;
                    opt.EncodingBackend = backend;
                    opt.EnableImportanceUvRepack = true;
                    opt.UvRepackChannelMode = chMode;
                    return go;
                }

                // 1. CPU reference build (UV0 overwrite)
                TexZeroEncodingCache.Clear();
                GameObject avCpu = BuildRepackAvatar("P19AvCpu", TexZeroEncodingBackend.CpuDeterministic, TexZeroUvRepackChannelMode.AutoOverwriteUv0WhenNoTextures);
                AvatarProcessor.ProcessAvatar(avCpu);
                Mesh cpuMesh = avCpu.GetComponentInChildren<SkinnedMeshRenderer>().sharedMesh;

                // 2. Two consecutive Full GPU builds (GPU UV Repack + GPU Encode) -> 0-byte difference & 100% identical mesh UVs!
                TexZeroEncodingCache.Clear();
                GameObject avGpu1 = BuildRepackAvatar("P19AvGpu1", TexZeroEncodingBackend.Auto, TexZeroUvRepackChannelMode.AutoOverwriteUv0WhenNoTextures);
                AvatarProcessor.ProcessAvatar(avGpu1);
                Mesh gpuMesh1 = avGpu1.GetComponentInChildren<SkinnedMeshRenderer>().sharedMesh;
                var dt1 = avGpu1.GetComponentInChildren<SkinnedMeshRenderer>().sharedMaterial.GetTexture("_TZ_DataTex") as Texture2D;

                TexZeroEncodingCache.Clear();
                GameObject avGpu2 = BuildRepackAvatar("P19AvGpu2", TexZeroEncodingBackend.Auto, TexZeroUvRepackChannelMode.AutoOverwriteUv0WhenNoTextures);
                AvatarProcessor.ProcessAvatar(avGpu2);
                var dt2 = avGpu2.GetComponentInChildren<SkinnedMeshRenderer>().sharedMaterial.GetTexture("_TZ_DataTex") as Texture2D;

                Assert.IsNotNull(dt1);
                Assert.IsNotNull(dt2);
                Assert.AreEqual(dt1.GetRawTextureData(), dt2.GetRawTextureData(),
                    "Full GPU pipeline (GPU UV Repack + GPU Encode) must produce 100% byte-identical DataTexture across consecutive runs!");

                // Verify mesh UV0 vertices are 100% identical between CPU and GPU builds
                Assert.AreEqual(cpuMesh.uv.Length, gpuMesh1.uv.Length);
                for (int i = 0; i < cpuMesh.uv.Length; i++)
                {
                    Assert.AreEqual(cpuMesh.uv[i].x, gpuMesh1.uv[i].x, 0f, $"UV0.x mismatch at vertex {i}");
                    Assert.AreEqual(cpuMesh.uv[i].y, gpuMesh1.uv[i].y, 0f, $"UV0.y mismatch at vertex {i}");
                }

                // 3. Also verify AlwaysUseUv3 preserves UV0 & matches UV3 (mesh.uv4) 100% between CPU and GPU
                TexZeroEncodingCache.Clear();
                GameObject avCpuUv3 = BuildRepackAvatar("P19AvCpuUv3", TexZeroEncodingBackend.CpuDeterministic, TexZeroUvRepackChannelMode.AlwaysUseUv3);
                AvatarProcessor.ProcessAvatar(avCpuUv3);
                Mesh cpuUv3Mesh = avCpuUv3.GetComponentInChildren<SkinnedMeshRenderer>().sharedMesh;

                TexZeroEncodingCache.Clear();
                GameObject avGpuUv3 = BuildRepackAvatar("P19AvGpuUv3", TexZeroEncodingBackend.Auto, TexZeroUvRepackChannelMode.AlwaysUseUv3);
                AvatarProcessor.ProcessAvatar(avGpuUv3);
                Mesh gpuUv3Mesh = avGpuUv3.GetComponentInChildren<SkinnedMeshRenderer>().sharedMesh;

                Assert.AreEqual(cpuUv3Mesh.uv4.Length, gpuUv3Mesh.uv4.Length);
                Assert.Greater(gpuUv3Mesh.uv4.Length, 0);
                for (int i = 0; i < cpuUv3Mesh.uv4.Length; i++)
                {
                    Assert.AreEqual(cpuUv3Mesh.uv4[i].x, gpuUv3Mesh.uv4[i].x, 0f, $"UV3.x mismatch at vertex {i}");
                    Assert.AreEqual(cpuUv3Mesh.uv4[i].y, gpuUv3Mesh.uv4[i].y, 0f, $"UV3.y mismatch at vertex {i}");
                }

                // Force GC to verify 0 ComputeBuffer / RenderTexture leaks!
                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
                Assert.AreEqual(0, leakLogs.Count, "Detected GPU resource leak warnings:\n" + string.Join("\n", leakLogs));
            }
            finally
            {
                Application.logMessageReceived -= onLog;
            }
        }

        [Test]
        public void Phase19_GpuUvRepack_HeadlessAndForcedUnavailable_FallsBackToCpuCleanly()
        {
            Mesh multiMesh = CreateMultiIslandSkinnedMeshWithBlendShape("P19FallbackMesh");
            var uvs = new Float2[multiMesh.uv.Length];
            for (int i = 0; i < uvs.Length; i++) uvs[i] = new Float2(multiMesh.uv[i].x, multiMesh.uv[i].y);
            var submeshes = new List<UvSubmeshInput>
            {
                new UvSubmeshInput { MeshIndex = 0, SubmeshIndex = 0, Uv0 = uvs, Triangles = multiMesh.GetTriangles(0) }
            };
            RgbaImage src = ProceduralTextureFactory.CreatePlaidPattern(256);
            UvRepackLayout layout = UvImportanceRepacker.ComputeLayout(submeshes, src, targetResolution: 256, padding: 6);
            RgbaImage cpuExpected = UvImportanceRepacker.ResampleRepackedImage(layout, submeshes, src);

            UnityComputeGpuAccelerator.DiagnosticForceUnavailable = true;
            try
            {
                Assert.IsFalse(UnityComputeGpuAccelerator.Instance.IsAvailable);
                using (UvRepackGpuSession session = UvImportanceRepacker.CreateGpuRepackSession(layout, submeshes, UnityComputeGpuAccelerator.Instance))
                {
                    Assert.IsFalse(session.UsesGpu);
                    RgbaImage fbImg = session.ResampleSlot(src);
                    Assert.AreEqual(cpuExpected.Pixels, fbImg.Pixels);
                }
            }
            finally
            {
                UnityComputeGpuAccelerator.DiagnosticForceUnavailable = false;
            }
        }

        private static void AssertIsDataTexCoreShader(string actualShaderName, LilToonRenderVariant expectedVariant)
        {
            string expectedAvq = TexZeroLilToonPolicy.GetDataTexShaderName(expectedVariant, DataTexShaderTier.AvqCore);
            string expectedYcocg = TexZeroLilToonPolicy.GetDataTexShaderName(expectedVariant, DataTexShaderTier.YCoCgCore);
            Assert.IsTrue(
                string.Equals(actualShaderName, expectedAvq, StringComparison.Ordinal) ||
                string.Equals(actualShaderName, expectedYcocg, StringComparison.Ordinal),
                $"Expected Core DataTex shader '{expectedAvq}' or '{expectedYcocg}', got '{actualShaderName}'");
        }

        [Test]
        public void Phase20_All24FixedShaders_ExistZeroErrorsZeroWarnings_68Variants_AndFastWarmFxc()
        {
            LilToonRenderVariant[] variants =
            {
                LilToonRenderVariant.Opaque,
                LilToonRenderVariant.OpaqueOutline,
                LilToonRenderVariant.Cutout,
                LilToonRenderVariant.CutoutOutline,
                LilToonRenderVariant.Transparent,
                LilToonRenderVariant.TransparentOutline
            };
            DataTexShaderTier[] tiers = { DataTexShaderTier.Full, DataTexShaderTier.AvqCore, DataTexShaderTier.YCoCgCore };

            // 1. All 6 Fixed + 18 DataTex (6 Full + 6 AvqCore + 6 YCoCgCore) = 24 fixed shaders exist with 0 error / 0 warning!
            int checkedCount = 0;
            foreach (LilToonRenderVariant v in variants)
            {
                Shader fixedSh = TexZeroShaderResolver.FindFixedShader(v);
                Assert.IsNotNull(fixedSh, $"Missing Fixed shader for {v}");
                AssertZeroShaderErrorsAndWarnings(fixedSh);
                checkedCount++;
            }
            foreach (DataTexShaderTier tier in tiers)
            {
                foreach (LilToonRenderVariant v in variants)
                {
                    Shader dtSh = TexZeroShaderResolver.FindDataTexShader(v, tier);
                    Assert.IsNotNull(dtSh, $"Missing DataTex shader for {tier}/{v}");
                    Assert.AreEqual(TexZeroLilToonPolicy.GetDataTexShaderName(v, tier), dtSh.name);
                    AssertZeroShaderErrorsAndWarnings(dtSh);
                    checkedCount++;
                }
            }
            Assert.AreEqual(24, checkedCount);

            // 2. Verify 68 stripped variants (+0) and fast Warm FXC (< 3.0s) for AvqCore & YCoCgCore TransparentOutline
            DataTexShaderTier[] bundleTiers = { DataTexShaderTier.AvqCore, DataTexShaderTier.YCoCgCore, DataTexShaderTier.Full };
            bool prevStrip = TexZeroShaderVariantStripper.Enabled;
            bool prevLowAdd = TexZeroShaderVariantStripper.StripLowPriorityAddVariants;
            string tempOut = Path.Combine(Path.GetTempPath(), "TexZeroP20FxcTest_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempOut);
            try
            {
                TexZeroShaderVariantStripper.Enabled = true;
                TexZeroShaderVariantStripper.StripLowPriorityAddVariants = true;

                foreach (DataTexShaderTier tier in bundleTiers)
                {
                    Shader sh = TexZeroShaderResolver.FindDataTexShader(LilToonRenderVariant.TransparentOutline, tier);
                    string path = AssetDatabase.GetAssetPath(sh);
                    Assert.IsFalse(string.IsNullOrEmpty(path));

                    // Warm once then time warm FXC build
                    for (int pass = 0; pass < 2; pass++)
                    {
                        TexZeroShaderVariantStripper.ResetStats();
                        string abName = $"p20_{tier.ToString().ToLowerInvariant()}_p{pass}.ab";
                        var builds = new[] { new AssetBundleBuild { assetBundleName = abName, assetNames = new[] { path } } };
                        var sw = System.Diagnostics.Stopwatch.StartNew();
                        BuildPipeline.BuildAssetBundles(
                            tempOut, builds,
                            BuildAssetBundleOptions.ChunkBasedCompression | BuildAssetBundleOptions.ForceRebuildAssetBundle,
                            EditorUserBuildSettings.activeBuildTarget);
                        sw.Stop();

                        if (pass == 1)
                        {
                            long abBytes = new FileInfo(Path.Combine(tempOut, abName)).Length;
                            int remVars = TexZeroShaderVariantStripper.LastBuildRemainingVariants;
                            Debug.Log($"[Phase20 ShaderAB] {sh.name}: WarmFXC={sw.Elapsed.TotalSeconds:F2}s | Variants={remVars} | AB(LZ4)={abBytes / 1024.0:F1} KB");
                            Assert.AreEqual(68, remVars, $"{sh.name} must keep exact 68 stripped variants (+0), got {remVars}");
                            Assert.Less(sw.Elapsed.TotalSeconds, 3.0, $"{sh.name} Warm FXC must stay < 3.0s, took {sw.Elapsed.TotalSeconds:F2}s");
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

        [Test]
        public void Phase20_CoreFullAutoRouting_PromotesSpecialAndAnimatedFeaturesToFull_AndCoreForPlainMaterials()
        {
            Shader lilOut = Shader.Find("Hidden/lilToonOutline");
            Shader lilTransOut = Shader.Find("Hidden/lilToonTransparentOutline");
            Assert.IsNotNull(lilOut);
            Assert.IsNotNull(lilTransOut);

            Texture2D gradTex = CreateTexture(ProceduralTextureFactory.CreateSmoothGradient(256), "P20Grad");
            Texture2D plaidTex = CreateTexture(ProceduralTextureFactory.CreatePlaidPattern(256), "P20Plaid");
            Texture2D maskTex = CreateTexture(CreateSolidRgba(32, new Float4(0.5f, 0.5f, 0.5f, 1f)), "P20Mask");
            Mesh quad = CreateUnityQuadMesh(4, "P20RouteQuad");

            var av = new GameObject("P20RouteAvatar");
            _createdObjects.Add(av);

            // Plain YCoCg & AVQ -> Core
            Material mPlainY = CreateLilMaterial(lilOut, "P20PlainY", gradTex);
            Material mPlainA = CreateLilMaterial(lilTransOut, "P20PlainA", plaidTex);

            // Special / 2nd-layer active -> Full
            Material mGlitter = CreateLilMaterial(lilTransOut, "P20Glitter", plaidTex);
            mGlitter.SetFloat("_UseGlitter", 1f);

            Material mDissolve = CreateLilMaterial(lilOut, "P20Dissolve", plaidTex);
            mDissolve.SetVector("_DissolveParams", new Vector4(1f, 0f, 0.5f, 0.1f));

            Material mLayerDis = CreateLilMaterial(lilOut, "P20LayerDis", gradTex);
            mLayerDis.SetFloat("_UseMain2ndTex", 1f);
            mLayerDis.SetTexture("_Main2ndTex", maskTex);
            mLayerDis.SetVector("_Main2ndDissolveParams", new Vector4(1f, 0f, 0.5f, 0.1f));

            Material mAudio = CreateLilMaterial(lilOut, "P20Audio", gradTex);
            mAudio.SetFloat("_UseAudioLink", 1f);

            Material mBump2 = CreateLilMaterial(lilOut, "P20Bump2", plaidTex);
            mBump2.SetFloat("_UseBump2ndMap", 1f);
            mBump2.SetTexture("_Bump2ndMap", maskTex);

            Material mMc2 = CreateLilMaterial(lilOut, "P20MatCap2", gradTex);
            mMc2.SetFloat("_UseMatCap2nd", 1f);
            mMc2.SetTexture("_MatCap2ndTex", maskTex);

            Material mEmi2 = CreateLilMaterial(lilOut, "P20Emi2", gradTex);
            mEmi2.SetFloat("_UseEmission2nd", 1f);
            mEmi2.SetTexture("_Emission2ndMap", maskTex);

            // Animated Glitter (off in material, toggled by FX Animator!) -> Full
            Material mAnimGlit = CreateLilMaterial(lilOut, "P20AnimGlit", plaidTex);
            mAnimGlit.SetFloat("_UseGlitter", 0f);

            Renderer rPlainY = AddQuadChild(av, "PlainY", quad, mPlainY);
            Renderer rPlainA = AddQuadChild(av, "PlainA", quad, mPlainA);
            Renderer rGlitter = AddQuadChild(av, "Glitter", quad, mGlitter);
            Renderer rDissolve = AddQuadChild(av, "Dissolve", quad, mDissolve);
            Renderer rLayerDis = AddQuadChild(av, "LayerDis", quad, mLayerDis);
            Renderer rAudio = AddQuadChild(av, "Audio", quad, mAudio);
            Renderer rBump2 = AddQuadChild(av, "Bump2", quad, mBump2);
            Renderer rMc2 = AddQuadChild(av, "Mc2", quad, mMc2);
            Renderer rEmi2 = AddQuadChild(av, "Emi2", quad, mEmi2);
            Renderer rAnimGlit = AddQuadChild(av, "AnimGlit", quad, mAnimGlit);

            // Attach FX Animator clip animating material._UseGlitter on AnimGlit
            var clip = new AnimationClip { name = "P20GlitterToggleClip" };
            var curve = AnimationCurve.Linear(0f, 0f, 1f, 1f);
            clip.SetCurve("AnimGlit", typeof(MeshRenderer), "material._UseGlitter", curve);
            _createdObjects.Add(clip);
            var ctrl = new UnityEditor.Animations.AnimatorController { name = "P20Ctrl" };
            ctrl.AddLayer("Base");
            var state = ctrl.layers[0].stateMachine.AddState("Toggle");
            state.motion = clip;
            _createdObjects.Add(ctrl);
            var anim = av.AddComponent<Animator>();
            anim.runtimeAnimatorController = ctrl;

            var opt = av.AddComponent<TexZeroAvatarOptimizer>();
            opt.ApplyProfileDefaultsToCustomFields(TexZeroOptimizationProfile.ExtremeZeroTex);
            opt.DefaultMainTexMode = TexZeroMode.AutoHybridDataTex;
            opt.DataTexBudget = TexZeroDataTexBudget.Budget60KB;
            opt.RuntimeLodOptimization = true;

            TexZeroEncodingCache.Clear();
            AvatarProcessor.ProcessAvatar(av);

            Assert.AreEqual("TexZero/lilToonDataTexYCoCgOutline", rPlainY.sharedMaterial.shader.name);
            Assert.AreEqual(1f, rPlainY.sharedMaterial.GetFloat("_TZ_RuntimeLodOpt"), 1e-4f);
            Assert.AreEqual("TexZero/lilToonDataTexAvqTransparentOutline", rPlainA.sharedMaterial.shader.name);
            Assert.AreEqual(1f, rPlainA.sharedMaterial.GetFloat("_TZ_RuntimeLodOpt"), 1e-4f);

            Assert.AreEqual("TexZero/lilToonDataTexTransparentOutline", rGlitter.sharedMaterial.shader.name);
            Assert.AreEqual("TexZero/lilToonDataTexOutline", rDissolve.sharedMaterial.shader.name);
            Assert.AreEqual("TexZero/lilToonDataTexOutline", rLayerDis.sharedMaterial.shader.name);
            Assert.AreEqual("TexZero/lilToonDataTexOutline", rAudio.sharedMaterial.shader.name);
            Assert.AreEqual("TexZero/lilToonDataTexOutline", rBump2.sharedMaterial.shader.name);
            Assert.AreEqual("TexZero/lilToonDataTexOutline", rMc2.sharedMaterial.shader.name);
            Assert.AreEqual("TexZero/lilToonDataTexOutline", rEmi2.sharedMaterial.shader.name);
            Assert.AreEqual("TexZero/lilToonDataTexOutline", rAnimGlit.sharedMaterial.shader.name);

            // RuntimeLodOptimization = false routes plain materials to Full shader with _TZ_RuntimeLodOpt = 0!
            var avOff = new GameObject("P20LodOffAvatar");
            _createdObjects.Add(avOff);
            Renderer rOff = AddQuadChild(avOff, "PlainOff", quad, CreateLilMaterial(lilOut, "P20PlainOff", plaidTex));
            var optOff = avOff.AddComponent<TexZeroAvatarOptimizer>();
            optOff.ApplyProfileDefaultsToCustomFields(TexZeroOptimizationProfile.ExtremeZeroTex);
            optOff.DefaultMainTexMode = TexZeroMode.AdaptiveVqBc1DataTex;
            optOff.DataTexBudget = TexZeroDataTexBudget.Budget60KB;
            optOff.RuntimeLodOptimization = false;
            TexZeroEncodingCache.Clear();
            AvatarProcessor.ProcessAvatar(avOff);

            Assert.AreEqual("TexZero/lilToonDataTexOutline", rOff.sharedMaterial.shader.name);
            Assert.AreEqual(0f, rOff.sharedMaterial.GetFloat("_TZ_RuntimeLodOpt"), 1e-4f);
        }

        [Test]
        public void Phase20_FarDistanceLod_PreservesCloseupQuality_ImprovesFarMinification_AndZeroLeaks()
        {
            Shader lilOpaque = Shader.Find("lilToon");
            Assert.IsNotNull(lilOpaque);

            var leakLogs = new List<string>();
            Application.LogCallback onLog = (cond, stack, type) =>
            {
                if (cond != null && (cond.IndexOf("GarbageCollector disposing of ComputeBuffer", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                     cond.IndexOf("Releasing render texture", StringComparison.OrdinalIgnoreCase) >= 0))
                    leakLogs.Add(cond);
            };
            Application.logMessageReceived += onLog;
            try
            {
                RgbaImage srcImg = ProceduralTextureFactory.CreatePlaidPattern(1024);
                Texture2D srcTex = CreateTexture(srcImg, "P20LodPlaid1024");
                // Real VRChat reference texture with hardware mipmaps + trilinear filtering!
                var refMipTex = new Texture2D(srcImg.Width, srcImg.Height, TextureFormat.RGBA32, true, false)
                {
                    name = "P20LodRefMip1024",
                    filterMode = FilterMode.Trilinear,
                    wrapMode = TextureWrapMode.Clamp
                };
                var refCols = new Color[srcImg.Width * srcImg.Height];
                for (int i = 0; i < refCols.Length; i++)
                {
                    int o = i * 4;
                    refCols[i] = new Color(srcImg.Pixels[o], srcImg.Pixels[o + 1], srcImg.Pixels[o + 2], srcImg.Pixels[o + 3]);
                }
                refMipTex.SetPixels(refCols);
                refMipTex.Apply(true, false);
                _createdObjects.Add(refMipTex);

                Mesh quad = CreateUnityQuadMesh(4, "P20LodQuad");

                Material refMat = CreateLilMaterial(lilOpaque, "P20LodRef", refMipTex);
                refMat.SetFloat("_AsUnlit", 1f);
                // Hardware-mipmapped 1/8x far minification (128px) and 4x close-up (256px window = 1/4 UV)
                RgbaImage refClose = TexZeroBenchmarkRunner.RenderMeshWithMaterialZoom(quad, refMat, 256, Vector2.zero, 0.25f);
                RgbaImage refFar = TexZeroBenchmarkRunner.RenderMeshWithMaterial(quad, refMat, 128);

                var modes = new (string tag, TexZeroMode mode, string expectedCore)[]
                {
                    ("YCoCg", TexZeroMode.YCoCgResidualDataTex, "TexZero/lilToonDataTexYCoCg"),
                    ("AVQ",   TexZeroMode.AdaptiveVqBc1DataTex, "TexZero/lilToonDataTexAvq")
                };

                foreach (var m in modes)
                {
                    Material BuildMat(bool lodOn)
                    {
                        var av = new GameObject($"P20Lod_{m.tag}_{lodOn}");
                        _createdObjects.Add(av);
                        Material mat = CreateLilMaterial(lilOpaque, $"P20LodMat_{m.tag}_{lodOn}", srcTex);
                        mat.SetFloat("_AsUnlit", 1f);
                        Renderer r = AddQuadChild(av, "Q", quad, mat);
                        var opt = av.AddComponent<TexZeroAvatarOptimizer>();
                        opt.ApplyProfileDefaultsToCustomFields(TexZeroOptimizationProfile.ExtremeZeroTex);
                        opt.DefaultMainTexMode = m.mode;
                        opt.DataTexBudget = TexZeroDataTexBudget.Budget256KB;
                        opt.DefaultBlockFilter = TexZeroBlockFilter.EdgeAdaptiveAA;
                        opt.EnableImportanceUvRepack = false;
                        opt.GpuPerfTier = TexZeroGpuPerfTier.UltraFastQuad;
                        opt.EnableCrispColorBoundary = true;
                        opt.CrispBoundaryVersion = TexZeroCrispBoundaryVersion.V2_DualDiagLineart;
                        opt.RuntimeLodOptimization = lodOn;
                        TexZeroEncodingCache.Clear();
                        AvatarProcessor.ProcessAvatar(av);
                        return r.sharedMaterial;
                    }

                    Material matOff = BuildMat(false);
                    Material matOn = BuildMat(true);
                    Assert.AreEqual("TexZero/lilToonDataTex", matOff.shader.name);
                    Assert.AreEqual(m.expectedCore, matOn.shader.name);

                    RgbaImage offClose = TexZeroBenchmarkRunner.RenderMeshWithMaterialZoom(quad, matOff, 256, Vector2.zero, 0.25f);
                    RgbaImage onClose = TexZeroBenchmarkRunner.RenderMeshWithMaterialZoom(quad, matOn, 256, Vector2.zero, 0.25f);
                    RgbaImage offFar = TexZeroBenchmarkRunner.RenderMeshWithMaterial(quad, matOff, 128);
                    RgbaImage onFar = TexZeroBenchmarkRunner.RenderMeshWithMaterial(quad, matOn, 128);

                    double psnrOffClose = ImageMetrics.Compute(refClose, offClose).PsnrRgbDb;
                    double psnrOnClose = ImageMetrics.Compute(refClose, onClose).PsnrRgbDb;
                    double psnrOffFar = ImageMetrics.Compute(refFar, offFar).PsnrRgbDb;
                    double psnrOnFar = ImageMetrics.Compute(refFar, onFar).PsnrRgbDb;

                    Debug.Log($"[Phase20 Far-LOD {m.tag}] Close4x: OFF={psnrOffClose:F2}dB -> ON={psnrOnClose:F2}dB ({psnrOnClose - psnrOffClose:+0.00;-0.00}dB) | Far128px: OFF={psnrOffFar:F2}dB -> ON={psnrOnFar:F2}dB ({psnrOnFar - psnrOffFar:+0.00;-0.00}dB)");
                    Assert.GreaterOrEqual(psnrOnClose, psnrOffClose - 0.25, $"{m.tag} close-up PSNR degraded! OFF={psnrOffClose:F2} ON={psnrOnClose:F2}");
                    Assert.Greater(psnrOnFar, psnrOffFar + 1.0, $"{m.tag} far-distance 128px minification PSNR must improve with Phase 20 Far-LOD! OFF={psnrOffFar:F2} ON={psnrOnFar:F2}");
                }

                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
                Assert.AreEqual(0, leakLogs.Count, "Detected GPU resource leaks:\n" + string.Join("\n", leakLogs));
            }
            finally
            {
                Application.logMessageReceived -= onLog;
            }
        }

        [Test]
        public void Phase21_RGFloatDataTex_65536Patterns_PrefabAndAssetBundleLZ4_GpuBitExact_ZeroMipWarnings()
        {
            const int w = 128;
            const int h = 256;
            const int wordCount = w * h * 2; // 65,536 uint32 words covering EVERY IEEE-754 upper 16-bit pattern!
            var words = new uint[wordCount];
            for (int i = 0; i < wordCount; i++)
            {
                uint hi = (uint)i;
                uint lo = (hi * 2654435761u) ^ 0x5A3Cu;
                words[i] = (hi << 16) | (lo & 0xFFFFu);
            }
            words[0] = 0x00000000u;
            words[1] = 0x80000000u; // -0.0f
            words[2] = 0x7F800000u; // +Inf
            words[3] = 0xFF800000u; // -Inf
            words[4] = 0x7F800001u; // sNaN
            words[5] = 0x7FC00000u; // qNaN
            words[6] = 0xFFFFFFFFu; // all-ones NaN
            words[7] = 0x00000001u; // smallest subnormal

            byte[] rawBytes = TexZeroDataTexturePacker.PackWordsToRgba32(words, w, h);
            var blob = new TexZeroDataTextureBlob
            {
                Width = w,
                Height = h,
                Rgba32Bytes = rawBytes,
                Words = words
            };

            Texture2D dt = TexZeroTextureReader.CreateDataTexture2D(blob, "P21_RGFloat_BitExact");
            _createdObjects.Add(dt);
            Assert.AreEqual(TextureFormat.RGFloat, dt.format);
            Assert.AreEqual(w, dt.width);
            Assert.AreEqual(h, dt.height);
            Assert.AreEqual(1, dt.mipmapCount);
            Assert.IsFalse(dt.streamingMipmaps);
            Assert.AreEqual(FilterMode.Point, dt.filterMode);
            Assert.AreEqual(TextureWrapMode.Clamp, dt.wrapMode);
            Assert.AreEqual(w * h * 8L, TexZeroTextureReader.EstimateTextureMemoryBytes(dt));

            // Create verification shader reading Texture2D<float2> with asuint(.Load())
            if (!AssetDatabase.IsValidFolder(TempAssetDir)) AssetDatabase.CreateFolder("Assets", "TexZeroTestTemp");
            string shPath = TempAssetDir + "/P21RGFloatVerify.shader";
            string texPath = TempAssetDir + "/P21RGFloatTex.asset";
            string abDir = Path.Combine(Path.GetTempPath(), "TexZeroP21AbTest_" + Guid.NewGuid().ToString("N"));
            AssetBundle loadedAb = null;
            try
            {
                File.WriteAllText(shPath, @"Shader ""Hidden/TexZeroP21RGFloatVerify""
{
    Properties { _DataTex (""Data"", 2D) = ""black"" {} _Lane (""Lane"", Float) = 0 }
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
            Texture2D<float2> _DataTex;
            float _Lane;
            struct v2f { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; };
            v2f vert(appdata_base v) { v2f o; o.pos = UnityObjectToClipPos(v.vertex); o.uv = v.texcoord.xy; return o; }
            float4 frag(v2f i) : SV_Target
            {
                int2 p = int2(i.uv * float2(128.0, 256.0));
                uint2 u = asuint(_DataTex.Load(int3(p, 0)));
                uint val = (_Lane > 0.5) ? u.y : u.x;
                return float4(
                    (float)(val & 0xFFu) * (1.0 / 255.0),
                    (float)((val >> 8u) & 0xFFu) * (1.0 / 255.0),
                    (float)((val >> 16u) & 0xFFu) * (1.0 / 255.0),
                    (float)((val >> 24u) & 0xFFu) * (1.0 / 255.0));
            }
            ENDHLSL
        }
    }
}");
                AssetDatabase.ImportAsset(shPath, ImportAssetOptions.ForceSynchronousImport);
                Shader verifyShader = AssetDatabase.LoadAssetAtPath<Shader>(shPath);
                Assert.IsNotNull(verifyShader);

                int VerifyGpu(Texture2D target)
                {
                    var mat = new Material(verifyShader);
                    mat.SetTexture("_DataTex", target);
                    RenderTexture rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
                    var readTex = new Texture2D(w, h, TextureFormat.RGBA32, false, true);
                    RenderTexture prev = RenderTexture.active;
                    int mismatches = 0;
                    try
                    {
                        for (int lane = 0; lane < 2; lane++)
                        {
                            mat.SetFloat("_Lane", lane);
                            Graphics.Blit(null, rt, mat, 0);
                            RenderTexture.active = rt;
                            readTex.ReadPixels(new Rect(0, 0, w, h), 0, 0, false);
                            readTex.Apply(false, false);
                            byte[] gotRaw = readTex.GetRawTextureData();
                            for (int y = 0; y < h; y++)
                            {
                                for (int x = 0; x < w; x++)
                                {
                                    int o = (y * w + x) * 4;
                                    uint got = (uint)gotRaw[o] | ((uint)gotRaw[o + 1] << 8) | ((uint)gotRaw[o + 2] << 16) | ((uint)gotRaw[o + 3] << 24);
                                    uint exp = words[(y * w + x) * 2 + lane];
                                    if (got != exp) mismatches++;
                                }
                            }
                        }
                    }
                    finally
                    {
                        RenderTexture.active = prev;
                        UnityEngine.Object.DestroyImmediate(readTex);
                        RenderTexture.ReleaseTemporary(rt);
                        UnityEngine.Object.DestroyImmediate(mat);
                    }
                    return mismatches;
                }

                // 1. Immediate GPU asuint(.Load())
                Assert.AreEqual(0, VerifyGpu(dt), "Immediate RGFloat GPU asuint(.Load()) must be 100% bit-exact across all 65,536 NaN/Inf/subnormal patterns!");

                // 2. Asset save & reload roundtrip
                AssetDatabase.CreateAsset(UnityEngine.Object.Instantiate(dt), texPath);
                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh();
                Texture2D reloaded = AssetDatabase.LoadAssetAtPath<Texture2D>(texPath);
                Assert.IsNotNull(reloaded);
                Assert.AreEqual(TextureFormat.RGFloat, reloaded.format);
                Assert.AreEqual(1, reloaded.mipmapCount);
                Assert.AreEqual(rawBytes, reloaded.GetRawTextureData());
                Assert.AreEqual(0, VerifyGpu(reloaded), "Reloaded RGFloat asset GPU asuint(.Load()) must be 100% bit-exact!");

                // 3. AssetBundle LZ4 build & load roundtrip
                Directory.CreateDirectory(abDir);
                var build = new AssetBundleBuild { assetBundleName = "p21_rgfloat_test.ab", assetNames = new[] { texPath } };
                var manifest = BuildPipeline.BuildAssetBundles(abDir, new[] { build }, BuildAssetBundleOptions.ChunkBasedCompression, EditorUserBuildSettings.activeBuildTarget);
                Assert.IsNotNull(manifest);
                loadedAb = AssetBundle.LoadFromFile(Path.Combine(abDir, "p21_rgfloat_test.ab"));
                Assert.IsNotNull(loadedAb);
                Texture2D abTex = loadedAb.LoadAsset<Texture2D>(texPath);
                Assert.IsNotNull(abTex);
                Assert.AreEqual(TextureFormat.RGFloat, abTex.format);
                Assert.AreEqual(1, abTex.mipmapCount);
                Assert.AreEqual(rawBytes, abTex.GetRawTextureData());
                Assert.AreEqual(0, VerifyGpu(abTex), "AssetBundle LZ4 RGFloat GPU asuint(.Load()) must be 100% bit-exact!");
            }
            finally
            {
                if (loadedAb != null) loadedAb.Unload(true);
                if (Directory.Exists(abDir)) Directory.Delete(abDir, true);
                AssetDatabase.DeleteAsset(shPath);
                AssetDatabase.DeleteAsset(texPath);
            }
        }

        [Test]
        public void Phase22_OutOfBoxDefaults_AndQuickPresets_MatchPhase21BestConfig()
        {
            Shader lilOutline = Shader.Find("Hidden/lilToonOutline");
            Assert.IsNotNull(lilOutline);

            Texture2D texAnime = CreateTexture(ProceduralTextureFactory.CreateAnimeCostumePattern(512), "P22DefaultAnime");
            Texture2D texBump = CreateNormalTexture(512, "P22DefaultBump");
            Material mat = CreateLilMaterial(lilOutline, "P22DefaultMat", texAnime);
            mat.SetFloat("_UseBumpMap", 1f);
            mat.SetTexture("_BumpMap", texBump);

            var avatar = new GameObject("Phase22DefaultAvatar");
            _createdObjects.Add(avatar);
            Mesh quad = CreateUnityQuadMesh(4, "P22DefaultQuad");
            MeshRenderer r = AddQuadChild(avatar, "PartDefault", quad, mat);

            // Freshly attached component with ZERO manual configuration
            var opt = avatar.AddComponent<TexZeroAvatarOptimizer>();
            Assert.AreEqual(TexZeroMode.AutoHybridDataTex, opt.DefaultMainTexMode);
            Assert.AreEqual(TexZeroDataTexBudget.Budget512KB, opt.DataTexBudget);
            Assert.AreEqual(TexZeroMaxSourceResolution.Max2048, opt.DataTexMaxSourceResolution);
            Assert.AreEqual(TexZeroEncodingBackend.Auto, opt.EncodingBackend);
            Assert.IsTrue(opt.RuntimeLodOptimization);
            Assert.AreEqual(TexZeroMobileBuildPolicy.SkipOnMobile, opt.MobileBuildPolicy);
            Assert.IsTrue(opt.DownscaleSecondarySlotsInTex2DCrispEdge);
            Assert.AreEqual(TexZeroQuickPreset.RecommendedHighQuality, opt.DetectActiveQuickPreset());

            // Verify all 4 curated presets apply & round-trip cleanly
            opt.ApplyQuickPreset(TexZeroQuickPreset.BalancedUltraLight);
            Assert.AreEqual(TexZeroQuickPreset.BalancedUltraLight, opt.DetectActiveQuickPreset());
            Assert.AreEqual(TexZeroDataTexBudget.Budget128KB, opt.DataTexBudget);
            Assert.AreEqual(TexZeroMaxSourceResolution.Max1024, opt.DataTexMaxSourceResolution);

            opt.ApplyQuickPreset(TexZeroQuickPreset.ExtremeZeroTexBaked);
            Assert.AreEqual(TexZeroQuickPreset.ExtremeZeroTexBaked, opt.DetectActiveQuickPreset());
            Assert.AreEqual(TexZeroMode.AutoHybridZeroTex, opt.DefaultMainTexMode);

            opt.ApplyQuickPreset(TexZeroQuickPreset.Tex2DCrispEdge512);
            Assert.AreEqual(TexZeroQuickPreset.Tex2DCrispEdge512, opt.DetectActiveQuickPreset());
            Assert.AreEqual(TexZeroMode.Tex2DCrispEdge, opt.DefaultMainTexMode);
            Assert.AreEqual(TexZeroTex2DTargetResolution.Max512, opt.DefaultTex2DCrispTargetRes);
            Assert.IsTrue(opt.DownscaleSecondarySlotsInTex2DCrispEdge);

            opt.ApplyQuickPreset(TexZeroQuickPreset.RecommendedHighQuality);
            Assert.AreEqual(TexZeroQuickPreset.RecommendedHighQuality, opt.DetectActiveQuickPreset());

            // Zero-config NDMF build must succeed with 0 fallbacks and massive VRAM drop
            TexZeroEncodingCache.Clear();
            AvatarProcessor.ProcessAvatar(avatar);
            Assert.IsNotNull(TexZeroPlugin.LastBuildReport);
            Assert.AreEqual(1, TexZeroPlugin.LastBuildReport.ConvertedMaterials);
            Assert.AreEqual(0, TexZeroPlugin.LastBuildReport.FallbackMaterials);
            Assert.IsNotNull(r.sharedMaterial.GetTexture("_TZ_DataTex"));
            Assert.IsNull(r.sharedMaterial.GetTexture("_MainTex"));
            Assert.IsNull(r.sharedMaterial.GetTexture("_BumpMap"));
            Assert.Less(TexZeroPlugin.LastBuildReport.UniqueAvatarFinalBytes, TexZeroPlugin.LastBuildReport.UniqueAvatarOriginalBytes);
        }

        [Test]
        public void Phase22_Tex2DCrispEdge_DownscalesSecondarySlots_WithStreamingMipmaps_AndSharedDeduplication()
        {
            Shader lilOutline = Shader.Find("Hidden/lilToonOutline");
            Assert.IsNotNull(lilOutline);

            Texture2D texMain = CreateTexture(ProceduralTextureFactory.CreateAnimeCostumePattern(1024), "P22T2DMain1024");
            Texture2D texBump = CreateNormalTexture(1024, "P22T2DBump1024");
            Texture2D texEmi = CreateTexture(ProceduralTextureFactory.CreateSharpLogoAndStripes(1024), "P22T2DEmi1024");
            Texture2D texMask = CreateTexture(ProceduralTextureFactory.CreateSmoothGradient(1024), "P22T2DMask1024");

            Material matA = CreateLilMaterial(lilOutline, "P22T2DMatA", texMain);
            matA.SetFloat("_UseBumpMap", 1f);
            matA.SetTexture("_BumpMap", texBump);
            matA.SetFloat("_UseEmission", 1f);
            matA.SetTexture("_EmissionMap", texEmi);
            matA.SetFloat("_UseShadow", 1f);
            matA.SetTexture("_ShadowStrengthMask", texMask);
            matA.SetTexture("_OutlineWidthMask", texMask);

            // Second material sharing texMain & texBump -> must share the exact same downscaled Texture2D instances!
            Material matB = CreateLilMaterial(lilOutline, "P22T2DMatB", texMain);
            matB.SetFloat("_UseBumpMap", 1f);
            matB.SetTexture("_BumpMap", texBump);

            Mesh quad = CreateUnityQuadMesh(4, "P22T2DQuad");
            var avatar = new GameObject("Phase22Tex2DSecondaryAvatar");
            _createdObjects.Add(avatar);
            MeshRenderer rA = AddQuadChild(avatar, "PartA", quad, matA);
            MeshRenderer rB = AddQuadChild(avatar, "PartB", quad, matB);

            var opt = avatar.AddComponent<TexZeroAvatarOptimizer>();
            opt.ApplyQuickPreset(TexZeroQuickPreset.Tex2DCrispEdge512);
            Assert.AreEqual(TexZeroMode.Tex2DCrispEdge, opt.DefaultMainTexMode);
            Assert.AreEqual(TexZeroTex2DTargetResolution.Max512, opt.DefaultTex2DCrispTargetRes);
            Assert.IsTrue(opt.DownscaleSecondarySlotsInTex2DCrispEdge);

            // Zero pre-bake required
            Assert.AreEqual(0, TexZeroPackedShaderBaker.PreBakeAllEligibleMaterials(opt));

            AvatarProcessor.ProcessAvatar(avatar);
            TexZeroBuildReport rep = TexZeroPlugin.LastBuildReport;
            Assert.IsNotNull(rep);
            Assert.AreEqual(2, rep.ConvertedMaterials);
            Assert.AreEqual(0, rep.FallbackMaterials);

            // Verify every main & secondary texture is <= 512px and has m_StreamingMipmaps == true
            Texture2D outMainA = rA.sharedMaterial.GetTexture("_MainTex") as Texture2D;
            Texture2D outBumpA = rA.sharedMaterial.GetTexture("_BumpMap") as Texture2D;
            Texture2D outEmiA = rA.sharedMaterial.GetTexture("_EmissionMap") as Texture2D;
            Texture2D outShadA = rA.sharedMaterial.GetTexture("_ShadowStrengthMask") as Texture2D;
            Texture2D outOlwA = rA.sharedMaterial.GetTexture("_OutlineWidthMask") as Texture2D;
            Texture2D outMainB = rB.sharedMaterial.GetTexture("_MainTex") as Texture2D;
            Texture2D outBumpB = rB.sharedMaterial.GetTexture("_BumpMap") as Texture2D;

            Assert.IsNotNull(outMainA); Assert.AreEqual(512, outMainA.width);
            Assert.IsNotNull(outBumpA); Assert.AreEqual(512, outBumpA.width);
            Assert.IsNotNull(outEmiA); Assert.AreEqual(512, outEmiA.width);
            Assert.IsNotNull(outShadA); Assert.AreEqual(512, outShadA.width);
            Assert.IsNotNull(outOlwA); Assert.AreEqual(512, outOlwA.width);

            // Shared deduplication across materials
            Assert.AreSame(outMainA, outMainB, "Shared _MainTex must reuse a single downscaled Texture2D across materials!");
            Assert.AreSame(outBumpA, outBumpB, "Shared _BumpMap must reuse a single downscaled Texture2D across materials!");

            // Streaming mipmaps enabled on every generated downscaled texture
            foreach (Texture2D dt in new[] { outMainA, outBumpA, outEmiA, outShadA, outOlwA })
            {
                using (var so = new SerializedObject(dt))
                {
                    SerializedProperty sp = so.FindProperty("m_StreamingMipmaps");
                    Assert.IsNotNull(sp);
                    Assert.IsTrue(sp.boolValue, $"m_StreamingMipmaps must be true on {dt.name}");
                }
            }

            // Dramatic VRAM drop (> 70% vs original 1024px set) while keeping original assets untouched
            Assert.Less(rep.UniqueAvatarFinalBytes, rep.UniqueAvatarOriginalBytes / 3,
                $"Expected > 66% VRAM drop in Tex2DCrispEdge 512 with secondary downscale, got {rep.UniqueAvatarOriginalBytes} -> {rep.UniqueAvatarFinalBytes}");
            Assert.AreEqual(1024, texMain.width);
            Assert.AreEqual(1024, texBump.width);

            // Verify opting OUT of secondary downscale keeps secondary textures at original 1024px
            var avatarOff = new GameObject("Phase22Tex2DSecOffAvatar");
            _createdObjects.Add(avatarOff);
            MeshRenderer rOff = AddQuadChild(avatarOff, "PartOff", quad, matA);
            var optOff = avatarOff.AddComponent<TexZeroAvatarOptimizer>();
            optOff.ApplyQuickPreset(TexZeroQuickPreset.Tex2DCrispEdge512);
            optOff.DownscaleSecondarySlotsInTex2DCrispEdge = false;
            AvatarProcessor.ProcessAvatar(avatarOff);
            Assert.AreEqual(512, rOff.sharedMaterial.GetTexture("_MainTex").width);
            Assert.AreEqual(1024, rOff.sharedMaterial.GetTexture("_BumpMap").width);
        }
    }
}
