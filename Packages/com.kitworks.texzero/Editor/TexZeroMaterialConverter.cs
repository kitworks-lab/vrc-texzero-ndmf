using System;
using System.Collections.Generic;
using KitWorks.TexZero.Core;
using UnityEditor;
using UnityEngine;

namespace KitWorks.TexZero.Editor
{
    public sealed class TexZeroMaterialReportEntry
    {
        public string MaterialName;
        public string OriginalShaderName;
        public string ResultShaderName;
        public TexZeroMode RequestedMode;
        public TexZeroMode AppliedMode;
        public LilToonRenderVariant RenderVariant;
        public long OriginalTextureBytes;
        public long FinalTextureBytes;
        public int FoldedSecondarySlots;
        public double MeasuredPsnrDb;
        public double MeasuredSsim;
        public double EncodeTimeMs;
        public int AddedTriangles;
        public bool UsedFallback;
        public string Note;
    }

    public sealed class TexZeroBuildReport
    {
        public readonly List<TexZeroMaterialReportEntry> Entries = new List<TexZeroMaterialReportEntry>();
        public long TotalOriginalBytes;
        public long TotalFinalBytes;
        public long UniqueAvatarOriginalBytes;
        public long UniqueAvatarFinalBytes;
        public int ConvertedMaterials;
        public int TotalAddedTriangles;

        public long SavedBytes => Math.Max(0L, TotalOriginalBytes - TotalFinalBytes);
        public long UniqueAvatarSavedBytes => Math.Max(0L, UniqueAvatarOriginalBytes - UniqueAvatarFinalBytes);
    }

    public static class TexZeroMaterialConverter
    {
        private struct SecondarySlotSpec
        {
            public readonly string TexProp;
            public readonly string ColorOrFloatProp;
            public readonly bool IsColor;
            public readonly bool IsShadowColorTex;

            public SecondarySlotSpec(string texProp, string pairedProp, bool isColor, bool isShadowColorTex = false)
            {
                TexProp = texProp;
                ColorOrFloatProp = pairedProp;
                IsColor = isColor;
                IsShadowColorTex = isShadowColorTex;
            }
        }

        private static readonly SecondarySlotSpec[] SecondarySlots =
        {
            new SecondarySlotSpec("_EmissionMap", "_EmissionColor", isColor: true),
            new SecondarySlotSpec("_EmissionBlendMask", "_EmissionBlend", isColor: false),
            new SecondarySlotSpec("_MatCapBlendMask", "_MatCapBlend", isColor: false),
            new SecondarySlotSpec("_MatCap2ndBlendMask", "_MatCap2ndBlend", isColor: false),
            new SecondarySlotSpec("_ShadowStrengthMask", "_ShadowStrength", isColor: false),
            new SecondarySlotSpec("_RimColorTex", "_RimColor", isColor: true),
            new SecondarySlotSpec("_BacklightColorTex", "_BacklightColor", isColor: true),
            new SecondarySlotSpec("_OutlineTex", "_OutlineColor", isColor: true),
            new SecondarySlotSpec("_OutlineWidthMask", "_OutlineWidth", isColor: false),
            new SecondarySlotSpec("_SmoothnessTex", "_Smoothness", isColor: false),
            new SecondarySlotSpec("_MetallicGlossMap", "_Metallic", isColor: false),
            new SecondarySlotSpec("_ShadowColorTex", "_ShadowColor", isColor: true, isShadowColorTex: true)
        };

        /// <summary>
        /// Applies TexZero optimization to a cloned material (and optionally bakes vertex colors onto target meshes).
        /// Never mutates original textures or invokes AssetDatabase.Refresh().
        /// </summary>
        public static TexZeroMaterialReportEntry ConvertClonedMaterial(
            Material clonedMat,
            TexZeroAvatarOptimizer optimizer,
            TexZeroMaterialRule rule,
            List<(Renderer renderer, int submeshIndex)> users,
            Dictionary<Mesh, Mesh> meshReplacements,
            Action<UnityEngine.Object, UnityEngine.Object> onAssetReplaced)
        {
            var entry = new TexZeroMaterialReportEntry
            {
                MaterialName = clonedMat.name,
                OriginalShaderName = clonedMat.shader != null ? clonedMat.shader.name : "<null>",
                RenderVariant = TexZeroShaderResolver.ClassifyVariant(clonedMat)
            };

            TexZeroPresetSettings preset = TexZeroPresetSettings.ForPreset(optimizer.QualityPreset);
            AutoThresholds thresholds = optimizer.BuildAutoThresholds();
            TexZeroMode requested = rule != null ? rule.MainTexMode : optimizer.DefaultMainTexMode;
            bool foldSecondary = rule != null ? rule.FoldConstantSecondarySlots : optimizer.FoldConstantSecondarySlots;
            TexZeroPaletteFilterMode filterPref = rule != null ? rule.PaletteFilter : optimizer.DefaultPaletteFilter;
            entry.RequestedMode = requested;

            // Measure total unique texture memory referenced by this material before conversion
            long origBytes = MeasureMaterialTextureBytes(clonedMat);
            entry.OriginalTextureBytes = origBytes;

            // Step 1: Fold constant secondary texture slots (purely multiplicative or transparent shadow tex)
            if (foldSecondary)
            {
                entry.FoldedSecondarySlots = FoldConstantSecondaryTextures(clonedMat, thresholds.SolidMaxAbsError);
            }

            // Step 2: Process _MainTex
            Texture2D mainTex = clonedMat.HasProperty("_MainTex") ? clonedMat.GetTexture("_MainTex") as Texture2D : null;
            if (mainTex == null)
            {
                entry.AppliedMode = TexZeroMode.KeepTexture;
                entry.ResultShaderName = clonedMat.shader != null ? clonedMat.shader.name : "<null>";
                entry.FinalTextureBytes = MeasureMaterialTextureBytes(clonedMat);
                entry.Note = "No _MainTex assigned.";
                return entry;
            }

            RgbaImage img = TexZeroTextureReader.ReadRgbaImage(mainTex, 256);
            if (img == null)
            {
                entry.AppliedMode = TexZeroMode.KeepTexture;
                entry.ResultShaderName = clonedMat.shader != null ? clonedMat.shader.name : "<null>";
                entry.FinalTextureBytes = MeasureMaterialTextureBytes(clonedMat);
                entry.Note = "Failed to read _MainTex pixels; kept original.";
                return entry;
            }

            bool hasMeshUsers = users != null && users.Count > 0;
            ImageAnalysisMetrics imgMetrics = ImageAnalyzer.Analyze(img, mainTex.width, mainTex.height);
            bool paletteBilinear = ResolvePaletteBilinear(filterPref, imgMetrics);
            bool outlineSharesMain = clonedMat.HasProperty("_OutlineTex") && clonedMat.GetTexture("_OutlineTex") == mainTex;

            TexZeroMode effectiveMode = requested;
            if (requested == TexZeroMode.Auto)
            {
                if (optimizer.IsDelicateProtectedMaterial(clonedMat, mainTex))
                {
                    effectiveMode = TexZeroMode.KeepTexture;
                    entry.Note = "PracticalAuto protected delicate part (" + mainTex.name + ")";
                }
                else
                {
                    AutoModeDecision decision = ImageAnalyzer.DecideAutoMode(
                        img, mainTex.width, mainTex.height, hasMeshUsers, thresholds,
                        TexZeroTextureReader.InferMemoryFormat(mainTex), mainTex.mipmapCount > 1);
                    effectiveMode = decision.RecommendedMode;
                    entry.Note = "Auto -> " + effectiveMode + " (" + decision.Reason + ")";
                }
            }

            // PackedPaletteShader requires pre-baked shader in cache (NEVER generate .shader during NDMF build!)
            if (effectiveMode == TexZeroMode.PackedPaletteShader)
            {
                string hash = img.ComputeContentHashHex();
                Shader bakedShader = optimizer.BakedShaderCache != null
                    ? optimizer.BakedShaderCache.FindBakedShader(hash, entry.RenderVariant)
                    : null;
                if (bakedShader == null)
                {
                    string expectedName = PackedPaletteEncoder.BuildShaderName(hash, entry.RenderVariant);
                    bakedShader = Shader.Find(expectedName);
                }

                if (bakedShader != null)
                {
                    DetachMainTexAndDuplicates(clonedMat, mainTex, outlineSharesMain);
                    TexZeroShaderResolver.AssignShaderPreservingState(clonedMat, bakedShader);
                    if (clonedMat.HasProperty("_TZ_PaletteFilter"))
                        clonedMat.SetFloat("_TZ_PaletteFilter", paletteBilinear ? 1f : 0f);
                    if (clonedMat.HasProperty("_TZ_UseForOutline"))
                        clonedMat.SetFloat("_TZ_UseForOutline", outlineSharesMain ? 1f : 0f);
                    PurgeSavedTextureReference(clonedMat, mainTex);

                    // Measure quality via matching Core encoder for reporting
                    PackedPaletteResult eval = PackedPaletteEncoder.Encode(
                        img, preset.PaletteResolution, preset.PaletteColors, preset.PaletteMaxConstantBytes);
                    QualityMetrics qm = ImageMetrics.Compute(img, PackedPaletteEncoder.Decode(eval, img.Width, img.Height, paletteBilinear));
                    entry.AppliedMode = TexZeroMode.PackedPaletteShader;
                    entry.ResultShaderName = bakedShader.name;
                    entry.MeasuredPsnrDb = qm.PsnrRgbDb;
                    entry.MeasuredSsim = qm.Ssim;
                    entry.EncodeTimeMs = eval.EncodeTimeMs;
                    entry.FinalTextureBytes = MeasureMaterialTextureBytes(clonedMat);
                    if (string.IsNullOrEmpty(entry.Note)) entry.Note = "Used pre-baked PackedPaletteShader (" + hash + ", " + (paletteBilinear ? "Bilinear" : "Nearest") + ")";
                    return entry;
                }

                // Missing pre-bake cache -> safe fallback with explicit warning!
                TexZeroMode fb = optimizer.PackedPaletteMissingFallback;
                if (fb == TexZeroMode.PackedPaletteShader || fb == TexZeroMode.Auto) fb = TexZeroMode.Parametric2DGS;
                Debug.LogWarning(
                    $"[TexZero] Pre-baked PackedPaletteShader not found for material '{clonedMat.name}' (hash={hash}, variant={entry.RenderVariant}). " +
                    $"Run 'Pre-Bake Packed Palette Shaders' in the TexZeroAvatarOptimizer Inspector. Falling back to {fb}.");
                entry.UsedFallback = true;
                entry.Note = "Missing pre-bake cache -> fallback to " + fb;
                effectiveMode = fb;
            }

            if (effectiveMode == TexZeroMode.KeepTexture)
            {
                entry.AppliedMode = TexZeroMode.KeepTexture;
                entry.ResultShaderName = clonedMat.shader != null ? clonedMat.shader.name : "<null>";
                entry.MeasuredPsnrDb = 99.99;
                entry.MeasuredSsim = 1.0;
                entry.FinalTextureBytes = MeasureMaterialTextureBytes(clonedMat);
                return entry;
            }

            Shader fixedShader = TexZeroShaderResolver.FindFixedShader(entry.RenderVariant);
            if (fixedShader == null)
            {
                Debug.LogError($"[TexZero] Fixed shader '{TexZeroShaderResolver.GetFixedShaderName(entry.RenderVariant)}' not found! Keeping original material.");
                entry.AppliedMode = TexZeroMode.KeepTexture;
                entry.ResultShaderName = clonedMat.shader != null ? clonedMat.shader.name : "<null>";
                entry.FinalTextureBytes = MeasureMaterialTextureBytes(clonedMat);
                entry.Note = "Fixed shader missing.";
                return entry;
            }

            uint baseFlags = outlineSharesMain ? 2u : 0u;

            switch (effectiveMode)
            {
                case TexZeroMode.SolidColor:
                {
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    SolidColorResult solid = SolidColorEncoder.Encode(img, thresholds.SolidMaxAbsError);
                    sw.Stop();
                    QualityMetrics qm = ImageMetrics.Compute(img, SolidColorEncoder.Decode(solid, img.Width, img.Height));

                    DetachMainTexAndDuplicates(clonedMat, mainTex, outlineSharesMain);
                    TexZeroShaderResolver.AssignShaderPreservingState(clonedMat, fixedShader);
                    clonedMat.SetFloat("_TZ_Mode", TexZeroShaderModeId.SolidColor);
                    clonedMat.SetFloat("_TZ_Flags", baseFlags);
                    clonedMat.SetFloat("_TZ_ParamCount", 0f);
                    clonedMat.SetColor("_TZ_SolidColor", new Color(solid.Color.X, solid.Color.Y, solid.Color.Z, solid.Color.W));
                    PurgeSavedTextureReference(clonedMat, mainTex);

                    entry.AppliedMode = TexZeroMode.SolidColor;
                    entry.MeasuredPsnrDb = qm.PsnrRgbDb;
                    entry.MeasuredSsim = qm.Ssim;
                    entry.EncodeTimeMs = sw.Elapsed.TotalMilliseconds;
                    break;
                }

                case TexZeroMode.Parametric2DGS:
                {
                    Gaussian2DResult gs = Gaussian2DEncoder.Encode(img, preset.GaussianCount, preset.GaussianRefineSteps);
                    QualityMetrics qm = ImageMetrics.Compute(img, Gaussian2DEncoder.Decode(gs, img.Width, img.Height));

                    DetachMainTexAndDuplicates(clonedMat, mainTex, outlineSharesMain);
                    TexZeroShaderResolver.AssignShaderPreservingState(clonedMat, fixedShader);
                    clonedMat.SetFloat("_TZ_Mode", TexZeroShaderModeId.Parametric2DGS);
                    clonedMat.SetFloat("_TZ_Flags", baseFlags | (gs.AlphaVaries ? 1u : 0u));
                    clonedMat.SetFloat("_TZ_ParamCount", gs.Count);
                    clonedMat.SetVector("_TZ_BaseColor", ToVec4(gs.BaseColor));
                    WriteParameterBank(clonedMat, gs.PackedVectors);
                    PurgeSavedTextureReference(clonedMat, mainTex);

                    entry.AppliedMode = TexZeroMode.Parametric2DGS;
                    entry.MeasuredPsnrDb = qm.PsnrRgbDb;
                    entry.MeasuredSsim = qm.Ssim;
                    entry.EncodeTimeMs = gs.EncodeTimeMs;
                    break;
                }

                case TexZeroMode.TinyNeuralMLP:
                {
                    TinyNeuralMlpResult mlp = TinyNeuralMlpEncoder.Encode(
                        img, preset.MlpTrainingResolution, preset.MlpEpochs, preset.MlpMaxTimeMs, useCache: true);
                    QualityMetrics qm = ImageMetrics.Compute(img, TinyNeuralMlpEncoder.Decode(mlp, img.Width, img.Height));

                    DetachMainTexAndDuplicates(clonedMat, mainTex, outlineSharesMain);
                    TexZeroShaderResolver.AssignShaderPreservingState(clonedMat, fixedShader);
                    clonedMat.SetFloat("_TZ_Mode", TexZeroShaderModeId.TinyNeuralMLP);
                    clonedMat.SetFloat("_TZ_Flags", baseFlags);
                    clonedMat.SetFloat("_TZ_ParamCount", 62f);
                    clonedMat.SetVector("_TZ_BaseColor", ToVec4(mlp.BaseColor));
                    WriteParameterBank(clonedMat, mlp.PackedVectors);
                    PurgeSavedTextureReference(clonedMat, mainTex);

                    entry.AppliedMode = TexZeroMode.TinyNeuralMLP;
                    entry.MeasuredPsnrDb = qm.PsnrRgbDb;
                    entry.MeasuredSsim = qm.Ssim;
                    entry.EncodeTimeMs = mlp.EncodeTimeMs;
                    break;
                }

                case TexZeroMode.VertexColorBake:
                {
                    if (!hasMeshUsers)
                    {
                        // No mesh renderer attached -> fallback to Parametric2DGS
                        Gaussian2DResult gs = Gaussian2DEncoder.Encode(img, preset.GaussianCount, preset.GaussianRefineSteps);
                        QualityMetrics qm = ImageMetrics.Compute(img, Gaussian2DEncoder.Decode(gs, img.Width, img.Height));
                        DetachMainTexAndDuplicates(clonedMat, mainTex, outlineSharesMain);
                        TexZeroShaderResolver.AssignShaderPreservingState(clonedMat, fixedShader);
                        clonedMat.SetFloat("_TZ_Mode", TexZeroShaderModeId.Parametric2DGS);
                        clonedMat.SetFloat("_TZ_Flags", baseFlags | (gs.AlphaVaries ? 1u : 0u));
                        clonedMat.SetFloat("_TZ_ParamCount", gs.Count);
                        clonedMat.SetVector("_TZ_BaseColor", ToVec4(gs.BaseColor));
                        WriteParameterBank(clonedMat, gs.PackedVectors);
                        PurgeSavedTextureReference(clonedMat, mainTex);
                        entry.AppliedMode = TexZeroMode.Parametric2DGS;
                        entry.UsedFallback = true;
                        entry.Note = "No mesh users for VertexColorBake -> fallback to Parametric2DGS";
                        entry.MeasuredPsnrDb = qm.PsnrRgbDb;
                        entry.MeasuredSsim = qm.Ssim;
                        entry.EncodeTimeMs = gs.EncodeTimeMs;
                        break;
                    }

                    int totalAddedTris = 0;
                    double totalBakeMs = 0.0;
                    double psnrSum = 0.0;
                    double ssimSum = 0.0;
                    int evalCount = 0;

                    for (int u = 0; u < users.Count; u++)
                    {
                        Renderer r = users[u].renderer;
                        int smIdx = users[u].submeshIndex;
                        Mesh srcMesh = GetRendererMesh(r);
                        if (srcMesh == null) continue;

                        Mesh workingMesh = meshReplacements.TryGetValue(srcMesh, out Mesh existingClone) ? existingClone : srcMesh;
                        MeshGeometryData geom = FromUnityMesh(workingMesh);
                        VertexColorBakeResult bake = VertexColorBaker.Bake(
                            geom, img, smIdx, preset.VertexMaxAddedTriangles, preset.VertexColorErrorThreshold);

                        Mesh bakedUnityMesh = ToUnityMesh(bake.BakedMesh, workingMesh);
                        meshReplacements[srcMesh] = bakedUnityMesh;
                        SetRendererMesh(r, bakedUnityMesh);
                        onAssetReplaced?.Invoke(srcMesh, bakedUnityMesh);

                        totalAddedTris += bake.AddedTriangles;
                        totalBakeMs += bake.EncodeTimeMs;

                        RgbaImage raster = VertexColorBaker.RasterizeUvColorMap(bake.BakedMesh, Math.Min(128, img.Width), Math.Min(128, img.Height), smIdx);
                        QualityMetrics qm = ImageMetrics.Compute(img, raster);
                        psnrSum += qm.PsnrRgbDb;
                        ssimSum += qm.Ssim;
                        evalCount++;
                    }

                    DetachMainTexAndDuplicates(clonedMat, mainTex, outlineSharesMain);
                    TexZeroShaderResolver.AssignShaderPreservingState(clonedMat, fixedShader);
                    clonedMat.SetFloat("_TZ_Mode", TexZeroShaderModeId.VertexColorBake);
                    clonedMat.SetFloat("_TZ_Flags", baseFlags);
                    clonedMat.SetFloat("_TZ_ParamCount", 0f);
                    PurgeSavedTextureReference(clonedMat, mainTex);

                    entry.AppliedMode = TexZeroMode.VertexColorBake;
                    entry.AddedTriangles = totalAddedTris;
                    entry.EncodeTimeMs = totalBakeMs;
                    entry.MeasuredPsnrDb = evalCount > 0 ? psnrSum / evalCount : 0.0;
                    entry.MeasuredSsim = evalCount > 0 ? ssimSum / evalCount : 0.0;
                    break;
                }
            }

            entry.ResultShaderName = clonedMat.shader != null ? clonedMat.shader.name : "<null>";
            entry.FinalTextureBytes = MeasureMaterialTextureBytes(clonedMat);
            return entry;
        }

        /// <summary>
        /// Writes each of the 64 Vector parameters individually (_TZ_P0.._TZ_P63).
        /// NEVER uses Material.SetVectorArray so Unity serializes every parameter cleanly into Prefabs & AssetBundles.
        /// </summary>
        private static void WriteParameterBank(Material mat, Float4[] packed)
        {
            for (int i = 0; i < 64; i++)
            {
                Float4 v = (packed != null && i < packed.Length) ? packed[i] : Float4.Zero;
                mat.SetVector("_TZ_P" + i, new Vector4(v.X, v.Y, v.Z, v.W));
            }
        }

        private static int FoldConstantSecondaryTextures(Material mat, float maxError)
        {
            int folded = 0;
            for (int i = 0; i < SecondarySlots.Length; i++)
            {
                SecondarySlotSpec spec = SecondarySlots[i];
                if (!mat.HasProperty(spec.TexProp)) continue;
                Texture2D tex = mat.GetTexture(spec.TexProp) as Texture2D;
                if (tex == null) continue;

                RgbaImage img = TexZeroTextureReader.ReadRgbaImage(tex, 64);
                if (img == null) continue;

                SolidColorResult solid = SolidColorEncoder.Encode(img, maxError);
                if (!solid.WithinTolerance) continue;

                if (spec.IsShadowColorTex)
                {
                    // _ShadowColorTex defaults to "black" (0,0,0,0) in lilToon. Only null directly if alpha is effectively 0.
                    if (solid.Color.W < 0.01f)
                    {
                        mat.SetTexture(spec.TexProp, null);
                        folded++;
                    }
                    continue;
                }

                if (spec.IsColor && mat.HasProperty(spec.ColorOrFloatProp))
                {
                    Color cur = mat.GetColor(spec.ColorOrFloatProp);
                    Color mul = new Color(cur.r * solid.Color.X, cur.g * solid.Color.Y, cur.b * solid.Color.Z, cur.a * solid.Color.W);
                    mat.SetColor(spec.ColorOrFloatProp, mul);
                    mat.SetTexture(spec.TexProp, null);
                    folded++;
                }
                else if (!spec.IsColor && mat.HasProperty(spec.ColorOrFloatProp))
                {
                    // Scalar mask uses R channel (or luminance if near-gray)
                    float v = solid.Color.X;
                    float cur = mat.GetFloat(spec.ColorOrFloatProp);
                    mat.SetFloat(spec.ColorOrFloatProp, cur * v);
                    mat.SetTexture(spec.TexProp, null);
                    folded++;
                }
            }
            return folded;
        }

        public static bool ResolvePaletteBilinear(TexZeroPaletteFilterMode pref, ImageAnalysisMetrics metrics)
        {
            if (pref == TexZeroPaletteFilterMode.Nearest) return false;
            if (pref == TexZeroPaletteFilterMode.Bilinear) return true;
            return PackedPaletteEncoder.RecommendBilinearFilter(metrics);
        }

        private static void DetachMainTexAndDuplicates(Material mat, Texture2D mainTex, bool outlineSharesMain)
        {
            if (mat.HasProperty("_MainTex")) mat.SetTexture("_MainTex", null);
            if (mat.HasProperty("_BaseMap") && mat.GetTexture("_BaseMap") == mainTex) mat.SetTexture("_BaseMap", null);
            if (mat.HasProperty("_BaseColorMap") && mat.GetTexture("_BaseColorMap") == mainTex) mat.SetTexture("_BaseColorMap", null);
            if (outlineSharesMain && mat.HasProperty("_OutlineTex")) mat.SetTexture("_OutlineTex", null);
        }

        /// <summary>
        /// Purges orphaned m_SavedProperties.m_TexEnvs entries (e.g. lilToon's hidden _BaseMap/_BaseColorMap)
        /// that still reference a detached Texture2D so Unity AssetBundles fully drop the texture.
        /// </summary>
        private static void PurgeSavedTextureReference(Material mat, Texture2D detachedTex)
        {
            if (mat == null || detachedTex == null) return;
            using (var so = new SerializedObject(mat))
            {
                SerializedProperty texEnvs = so.FindProperty("m_SavedProperties.m_TexEnvs");
                if (texEnvs == null || !texEnvs.isArray) return;
                bool changed = false;
                for (int i = texEnvs.arraySize - 1; i >= 0; i--)
                {
                    SerializedProperty elem = texEnvs.GetArrayElementAtIndex(i);
                    SerializedProperty texProp = elem.FindPropertyRelative("second.m_Texture");
                    if (texProp != null && texProp.objectReferenceValue == detachedTex)
                    {
                        texProp.objectReferenceValue = null;
                        changed = true;
                    }
                }
                if (changed) so.ApplyModifiedPropertiesWithoutUndo();
            }
        }

        public static long MeasureAvatarUniqueTextureBytes(GameObject avatarRoot, out int uniqueTextureCount)
        {
            uniqueTextureCount = 0;
            if (avatarRoot == null) return 0L;
            var seen = new HashSet<Texture2D>();
            long total = 0L;
            Renderer[] renderers = avatarRoot.GetComponentsInChildren<Renderer>(true);
            for (int r = 0; r < renderers.Length; r++)
            {
                if (renderers[r] == null) continue;
                Material[] mats = renderers[r].sharedMaterials;
                if (mats == null) continue;
                for (int m = 0; m < mats.Length; m++)
                {
                    Material mat = mats[m];
                    if (mat == null || mat.shader == null) continue;
                    string[] props = mat.GetTexturePropertyNames();
                    for (int p = 0; p < props.Length; p++)
                    {
                        Texture2D t = mat.GetTexture(props[p]) as Texture2D;
                        if (t != null && seen.Add(t))
                        {
                            total += TexZeroTextureReader.EstimateTextureMemoryBytes(t);
                            uniqueTextureCount++;
                        }
                    }
                }
            }
            return total;
        }

        public static long MeasureMaterialTextureBytes(Material mat)
        {
            if (mat == null || mat.shader == null) return 0L;
            var seen = new HashSet<Texture2D>();
            long total = 0L;
            string[] texProps = mat.GetTexturePropertyNames();
            for (int i = 0; i < texProps.Length; i++)
            {
                Texture2D t = mat.GetTexture(texProps[i]) as Texture2D;
                if (t != null && seen.Add(t))
                {
                    total += TexZeroTextureReader.EstimateTextureMemoryBytes(t);
                }
            }
            return total;
        }

        private static Mesh GetRendererMesh(Renderer r)
        {
            if (r is SkinnedMeshRenderer smr) return smr.sharedMesh;
            if (r is MeshRenderer mr)
            {
                var mf = mr.GetComponent<MeshFilter>();
                return mf != null ? mf.sharedMesh : null;
            }
            return null;
        }

        private static void SetRendererMesh(Renderer r, Mesh mesh)
        {
            if (r is SkinnedMeshRenderer smr) smr.sharedMesh = mesh;
            else if (r is MeshRenderer mr)
            {
                var mf = mr.GetComponent<MeshFilter>();
                if (mf != null) mf.sharedMesh = mesh;
            }
        }

        private static MeshGeometryData FromUnityMesh(Mesh m)
        {
            var g = new MeshGeometryData();
            Vector3[] verts = m.vertices;
            Vector3[] norms = m.normals;
            Vector4[] tans = m.tangents;
            Vector2[] uv0 = m.uv;
            Vector2[] uv1 = m.uv2;
            Vector2[] uv2 = m.uv3;
            Vector2[] uv3 = m.uv4;
            Color[] cols = m.colors;
            BoneWeight[] bws = m.boneWeights;

            int n = verts.Length;
            for (int i = 0; i < n; i++) g.Positions.Add(new Float3(verts[i].x, verts[i].y, verts[i].z));
            if (norms != null && norms.Length == n)
                for (int i = 0; i < n; i++) g.Normals.Add(new Float3(norms[i].x, norms[i].y, norms[i].z));
            if (tans != null && tans.Length == n)
                for (int i = 0; i < n; i++) g.Tangents.Add(new Float4(tans[i].x, tans[i].y, tans[i].z, tans[i].w));
            if (uv0 != null && uv0.Length == n)
                for (int i = 0; i < n; i++) g.Uv0.Add(new Float2(uv0[i].x, uv0[i].y));
            if (uv1 != null && uv1.Length == n)
                for (int i = 0; i < n; i++) g.Uv1.Add(new Float2(uv1[i].x, uv1[i].y));
            if (uv2 != null && uv2.Length == n)
                for (int i = 0; i < n; i++) g.Uv2.Add(new Float2(uv2[i].x, uv2[i].y));
            if (uv3 != null && uv3.Length == n)
                for (int i = 0; i < n; i++) g.Uv3.Add(new Float2(uv3[i].x, uv3[i].y));
            if (cols != null && cols.Length == n)
                for (int i = 0; i < n; i++) g.Colors.Add(new Float4(cols[i].r, cols[i].g, cols[i].b, cols[i].a));
            if (bws != null && bws.Length == n)
                for (int i = 0; i < n; i++)
                    g.BoneWeights.Add(new BoneWeightData(
                        bws[i].boneIndex0, bws[i].boneIndex1, bws[i].boneIndex2, bws[i].boneIndex3,
                        bws[i].weight0, bws[i].weight1, bws[i].weight2, bws[i].weight3));

            for (int s = 0; s < m.blendShapeCount; s++)
            {
                string sName = m.GetBlendShapeName(s);
                int fCount = m.GetBlendShapeFrameCount(s);
                for (int f = 0; f < fCount; f++)
                {
                    var dv = new Vector3[n];
                    var dn = new Vector3[n];
                    var dt = new Vector3[n];
                    m.GetBlendShapeFrameVertices(s, f, dv, dn, dt);
                    var frame = new BlendShapeFrameData
                    {
                        ShapeName = sName,
                        FrameWeight = m.GetBlendShapeFrameWeight(s, f)
                    };
                    for (int i = 0; i < n; i++)
                    {
                        frame.DeltaVertices.Add(new Float3(dv[i].x, dv[i].y, dv[i].z));
                        frame.DeltaNormals.Add(new Float3(dn[i].x, dn[i].y, dn[i].z));
                        frame.DeltaTangents.Add(new Float3(dt[i].x, dt[i].y, dt[i].z));
                    }
                    g.BlendShapes.Add(frame);
                }
            }

            for (int sm = 0; sm < m.subMeshCount; sm++)
            {
                g.SubmeshTriangles.Add(m.GetTriangles(sm));
            }
            return g;
        }

        private static Mesh ToUnityMesh(MeshGeometryData g, Mesh template)
        {
            var m = new Mesh();
            m.name = template.name + "_TexZeroVCol";
            int n = g.Positions.Count;
            if (n > 65535) m.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;

            var verts = new Vector3[n];
            for (int i = 0; i < n; i++) verts[i] = new Vector3(g.Positions[i].X, g.Positions[i].Y, g.Positions[i].Z);
            m.vertices = verts;

            if (g.Normals.Count == n)
            {
                var norms = new Vector3[n];
                for (int i = 0; i < n; i++) norms[i] = new Vector3(g.Normals[i].X, g.Normals[i].Y, g.Normals[i].Z);
                m.normals = norms;
            }
            if (g.Tangents.Count == n)
            {
                var tans = new Vector4[n];
                for (int i = 0; i < n; i++) tans[i] = new Vector4(g.Tangents[i].X, g.Tangents[i].Y, g.Tangents[i].Z, g.Tangents[i].W);
                m.tangents = tans;
            }
            if (g.Uv0.Count == n) m.uv = ToVec2Array(g.Uv0);
            if (g.Uv1.Count == n) m.uv2 = ToVec2Array(g.Uv1);
            if (g.Uv2.Count == n) m.uv3 = ToVec2Array(g.Uv2);
            if (g.Uv3.Count == n) m.uv4 = ToVec2Array(g.Uv3);

            if (g.Colors.Count == n)
            {
                var cols = new Color[n];
                for (int i = 0; i < n; i++) cols[i] = new Color(g.Colors[i].X, g.Colors[i].Y, g.Colors[i].Z, g.Colors[i].W);
                m.colors = cols;
            }

            if (g.BoneWeights.Count == n)
            {
                var bws = new BoneWeight[n];
                for (int i = 0; i < n; i++)
                {
                    BoneWeightData b = g.BoneWeights[i];
                    bws[i] = new BoneWeight
                    {
                        boneIndex0 = b.Bone0, boneIndex1 = b.Bone1, boneIndex2 = b.Bone2, boneIndex3 = b.Bone3,
                        weight0 = b.Weight0, weight1 = b.Weight1, weight2 = b.Weight2, weight3 = b.Weight3
                    };
                }
                m.boneWeights = bws;
                m.bindposes = template.bindposes;
            }

            m.subMeshCount = g.SubmeshTriangles.Count;
            for (int sm = 0; sm < g.SubmeshTriangles.Count; sm++)
            {
                m.SetTriangles(g.SubmeshTriangles[sm], sm);
            }

            for (int bs = 0; bs < g.BlendShapes.Count; bs++)
            {
                BlendShapeFrameData f = g.BlendShapes[bs];
                if (f.DeltaVertices.Count != n) continue;
                var dv = new Vector3[n];
                var dn = new Vector3[n];
                var dt = new Vector3[n];
                for (int i = 0; i < n; i++)
                {
                    dv[i] = new Vector3(f.DeltaVertices[i].X, f.DeltaVertices[i].Y, f.DeltaVertices[i].Z);
                    dn[i] = new Vector3(f.DeltaNormals[i].X, f.DeltaNormals[i].Y, f.DeltaNormals[i].Z);
                    dt[i] = new Vector3(f.DeltaTangents[i].X, f.DeltaTangents[i].Y, f.DeltaTangents[i].Z);
                }
                m.AddBlendShapeFrame(f.ShapeName, f.FrameWeight, dv, dn, dt);
            }

            m.RecalculateBounds();
            return m;
        }

        private static Vector2[] ToVec2Array(List<Float2> list)
        {
            var arr = new Vector2[list.Count];
            for (int i = 0; i < list.Count; i++) arr[i] = new Vector2(list[i].X, list[i].Y);
            return arr;
        }

        private static Vector4 ToVec4(Float4 v) => new Vector4(v.X, v.Y, v.Z, v.W);
    }
}
