using System;
using System.Collections.Generic;
using System.IO;
using KitWorks.TexZero.Core;
using KitWorks.TexZero.Editor;
using nadena.dev.ndmf;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;

namespace KitWorks.TexZero.Tests
{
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

                ShaderMessage[] msgs = ShaderUtil.GetShaderMessages(s);
                int errors = 0;
                foreach (ShaderMessage msg in msgs)
                {
                    if (msg.severity == UnityEditor.Rendering.ShaderCompilerMessageSeverity.Error)
                    {
                        errors++;
                        Debug.LogError($"[{shaderName}] Shader error line {msg.line}: {msg.message} ({msg.messageDetails})");
                    }
                }
                Assert.AreEqual(0, errors, $"Shader {shaderName} reported {errors} compile error(s).");
            }
        }

        [Test]
        public void NdmfProcessAvatar_ConvertsAllModes_NullsMainTex_PreservesLilToonProps_AndIsNonDestructive()
        {
            Shader lilOpaque = Shader.Find("lilToon");
            Shader lilOutline = Shader.Find("Hidden/lilToonOutline");
            Shader lilCutout = Shader.Find("Hidden/lilToonCutout");
            Assert.IsNotNull(lilOpaque, "Real jp.lilxyzw.liltoon 'lilToon' shader must be installed.");
            Assert.IsNotNull(lilOutline, "Real 'Hidden/lilToonOutline' shader must be installed.");
            Assert.IsNotNull(lilCutout, "Real 'Hidden/lilToonCutout' shader must be installed.");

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
            opt.QualityPreset = TexZeroQualityPreset.Balanced;
            opt.PreBakeOutputFolder = TempAssetDir + "/Cache";
            opt.MaterialRules.Add(new TexZeroMaterialRule { TargetMaterial = matSolid, MainTexMode = TexZeroMode.SolidColor, FoldConstantSecondarySlots = true });
            opt.MaterialRules.Add(new TexZeroMaterialRule { TargetMaterial = mat2dgs, MainTexMode = TexZeroMode.Parametric2DGS });
            opt.MaterialRules.Add(new TexZeroMaterialRule { TargetMaterial = matMlp, MainTexMode = TexZeroMode.TinyNeuralMLP });
            opt.MaterialRules.Add(new TexZeroMaterialRule { TargetMaterial = matVCol, MainTexMode = TexZeroMode.VertexColorBake });
            opt.MaterialRules.Add(new TexZeroMaterialRule { TargetMaterial = matPacked, MainTexMode = TexZeroMode.PackedPaletteShader });

            // Explicitly pre-bake PackedPaletteShader BEFORE NDMF build (never inside NDMF)
            TexZeroBakedShaderEntry bakedEntry = TexZeroPackedShaderBaker.PreBakeMaterial(matPacked, opt, bilinearFilter: false);
            Assert.IsNotNull(bakedEntry);
            Assert.IsNotNull(bakedEntry.BakedShader, "Pre-baked PackedPaletteShader failed to import.");
            AssertZeroShaderErrorsAndWarnings(bakedEntry.BakedShader);

            // Run real NDMF AvatarProcessor
            AvatarProcessor.ProcessAvatar(avatarRoot);

            Assert.IsNotNull(TexZeroPlugin.LastBuildReport);
            Assert.AreEqual(5, TexZeroPlugin.LastBuildReport.ConvertedMaterials);
            Assert.Less(TexZeroPlugin.LastBuildReport.TotalFinalBytes, TexZeroPlugin.LastBuildReport.TotalOriginalBytes);
            Assert.AreEqual(0L, TexZeroPlugin.LastBuildReport.TotalFinalBytes, "All 5 textures + constant emissive should be detached (0 B texture memory).");

            // 1. SolidColor + Secondary slot folding + lilToon property preservation
            Material outSolid = rSolid.sharedMaterial;
            Assert.AreNotSame(matSolid, outSolid);
            Assert.AreEqual("TexZero/lilToon", outSolid.shader.name);
            Assert.IsNull(outSolid.GetTexture("_MainTex"));
            Assert.IsNull(outSolid.GetTexture("_EmissionMap"));
            Assert.AreEqual(TexZeroShaderModeId.SolidColor, Mathf.RoundToInt(outSolid.GetFloat("_TZ_Mode")));
            Assert.AreEqual(0.42f, outSolid.GetFloat("_ShadowBorder"), 1e-4f);
            Assert.AreEqual(0.15f, outSolid.GetFloat("_ShadowBlur"), 1e-4f);
            Assert.AreEqual(0.9f, outSolid.GetColor("_RimColor").r, 1e-4f);

            // 2. Parametric2DGS + Outline variant preservation
            Material out2dgs = r2dgs.sharedMaterial;
            Assert.AreEqual("TexZero/lilToonOutline", out2dgs.shader.name);
            Assert.IsNull(out2dgs.GetTexture("_MainTex"));
            Assert.AreEqual(TexZeroShaderModeId.Parametric2DGS, Mathf.RoundToInt(out2dgs.GetFloat("_TZ_Mode")));
            Assert.Greater(Mathf.RoundToInt(out2dgs.GetFloat("_TZ_ParamCount")), 0);
            Assert.AreEqual(0.12f, out2dgs.GetFloat("_OutlineWidth"), 1e-4f);

            // 3. TinyNeuralMLP + Cutout variant preservation
            Material outMlp = rMlp.sharedMaterial;
            Assert.AreEqual("TexZero/lilToonCutout", outMlp.shader.name);
            Assert.IsNull(outMlp.GetTexture("_MainTex"));
            Assert.AreEqual(TexZeroShaderModeId.TinyNeuralMLP, Mathf.RoundToInt(outMlp.GetFloat("_TZ_Mode")));
            Assert.AreEqual(0.37f, outMlp.GetFloat("_Cutoff"), 1e-4f);

            // 4. VertexColorBake + Mesh clone non-destructiveness
            Material outVCol = rVCol.sharedMaterial;
            Mesh outVColMesh = rVCol.GetComponent<MeshFilter>().sharedMesh;
            Assert.AreEqual("TexZero/lilToon", outVCol.shader.name);
            Assert.IsNull(outVCol.GetTexture("_MainTex"));
            Assert.AreEqual(TexZeroShaderModeId.VertexColorBake, Mathf.RoundToInt(outVCol.GetFloat("_TZ_Mode")));
            Assert.AreNotSame(baseQuad, outVColMesh);
            Assert.AreEqual(outVColMesh.vertexCount, outVColMesh.colors.Length);
            Assert.AreEqual(origQuadTris, baseQuad.triangles.Length / 3, "Original source mesh must NOT be modified.");

            // 5. PackedPaletteShader (pre-baked)
            Material outPacked = rPacked.sharedMaterial;
            Assert.AreEqual(bakedEntry.BakedShader.name, outPacked.shader.name);
            Assert.IsNull(outPacked.GetTexture("_MainTex"));

            // 6. Verify source materials were NEVER mutated
            Assert.AreEqual("lilToon", matSolid.shader.name);
            Assert.IsNotNull(matSolid.GetTexture("_MainTex"));
            Assert.AreEqual("TexSolid", matSolid.GetTexture("_MainTex").name);
            Assert.IsNotNull(matSolid.GetTexture("_EmissionMap"));
            Assert.AreEqual("Hidden/lilToonOutline", mat2dgs.shader.name);
            Assert.IsNotNull(mat2dgs.GetTexture("_MainTex"));
            Assert.AreEqual("TexGrad", mat2dgs.GetTexture("_MainTex").name);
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
            Assert.Greater(TexZeroPlugin.LastBuildReport.SavedBytes, 0L);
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
            opt.MaterialRules.Add(new TexZeroMaterialRule { TargetMaterial = mat, MainTexMode = TexZeroMode.PackedPaletteShader });

            LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex("Pre-baked PackedPaletteShader not found"));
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

            // Snapshot parameters before saving to disk
            var expected2dgs = SnapshotBank(baked2dgs);
            var expectedMlp = SnapshotBank(bakedMlp);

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
            Assert.AreEqual(expected[0].x, reloaded.GetFloat("_TZ_Mode"), 1e-5f, $"{label} _TZ_Mode mismatch after reload");
            Assert.AreEqual(expected[0].z, reloaded.GetFloat("_TZ_ParamCount"), 1e-5f, $"{label} _TZ_ParamCount mismatch after reload");
            Assert.Less(Vector4.Distance(expected[1], reloaded.GetVector("_TZ_BaseColor")), 1e-5f, $"{label} _TZ_BaseColor mismatch");
            bool anyNonZero = false;
            for (int i = 0; i < 64; i++)
            {
                Vector4 v = reloaded.GetVector("_TZ_P" + i);
                if (v.sqrMagnitude > 1e-8f) anyNonZero = true;
                Assert.Less(Vector4.Distance(expected[i + 2], v), 1e-5f, $"{label} _TZ_P{i} lost during Unity asset serialization!");
            }
            Assert.IsTrue(anyNonZero, $"{label} parameter bank is unexpectedly all zero!");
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
    }
}
