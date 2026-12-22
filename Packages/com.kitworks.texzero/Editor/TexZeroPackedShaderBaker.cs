using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using KitWorks.TexZero.Core;
using UnityEditor;
using UnityEngine;

namespace KitWorks.TexZero.Editor
{
    /// <summary>
    /// Explicit Editor-only pre-baker for PackedPaletteShader assets.
    /// Generates static const uint[] .shader files into the cache folder and registers them in TexZeroBakedShaderCache.
    /// NEVER called during NDMF build.
    /// </summary>
    public static class TexZeroPackedShaderBaker
    {
        public static TexZeroBakedShaderEntry PreBakeMaterial(
            Material material,
            TexZeroAvatarOptimizer optimizer,
            bool bilinearFilter = false)
        {
            if (material == null) throw new ArgumentNullException(nameof(material));
            if (optimizer == null) throw new ArgumentNullException(nameof(optimizer));

            Texture2D mainTex = material.HasProperty("_MainTex") ? material.GetTexture("_MainTex") as Texture2D : null;
            if (mainTex == null) return null;

            RgbaImage img = TexZeroTextureReader.ReadRgbaImage(mainTex, 256);
            if (img == null) return null;

            LilToonRenderVariant variant = TexZeroShaderResolver.ClassifyVariant(material);
            TexZeroPresetSettings preset = TexZeroPresetSettings.ForPreset(optimizer.QualityPreset);

            return PreBakeImage(img, variant, preset, optimizer, bilinearFilter);
        }

        public static TexZeroBakedShaderEntry PreBakeImage(
            RgbaImage image,
            LilToonRenderVariant variant,
            TexZeroPresetSettings preset,
            TexZeroAvatarOptimizer optimizer,
            bool bilinearFilter = false)
        {
            PackedPaletteResult packed = PackedPaletteEncoder.Encode(
                image,
                preset.PaletteResolution,
                preset.PaletteColors,
                preset.PaletteMaxConstantBytes);

            string outputFolder = string.IsNullOrEmpty(optimizer.PreBakeOutputFolder)
                ? "Assets/TexZeroCache"
                : optimizer.PreBakeOutputFolder.TrimEnd('/', '\\');
            string shaderDir = outputFolder + "/Shaders";
            EnsureAssetDirectory(shaderDir);

            string shaderAssetPath = $"{shaderDir}/TexZero_Packed_{packed.ContentHash}_{variant}.shader";
            string shaderSource = PackedPaletteEncoder.GenerateShaderSource(packed, variant, bilinearFilter);
            File.WriteAllText(shaderAssetPath, shaderSource, new UTF8Encoding(false));

            AssetDatabase.ImportAsset(shaderAssetPath, ImportAssetOptions.ForceUpdate);
            Shader loadedShader = AssetDatabase.LoadAssetAtPath<Shader>(shaderAssetPath);
            if (loadedShader == null)
            {
                AssetDatabase.Refresh();
                loadedShader = AssetDatabase.LoadAssetAtPath<Shader>(shaderAssetPath);
            }

            TexZeroBakedShaderCache cache = EnsureCacheAsset(optimizer, outputFolder);
            var entry = new TexZeroBakedShaderEntry
            {
                ContentHash = packed.ContentHash,
                Variant = variant,
                GridWidth = packed.GridWidth,
                GridHeight = packed.GridHeight,
                PaletteSize = packed.PaletteSize,
                TotalConstantBytes = packed.TotalConstantBytes,
                BilinearFilter = bilinearFilter,
                BakedShader = loadedShader
            };
            cache.Upsert(entry);
            EditorUtility.SetDirty(cache);
            EditorUtility.SetDirty(optimizer);
            AssetDatabase.SaveAssets();
            return entry;
        }

        public static int PreBakeAllEligibleMaterials(TexZeroAvatarOptimizer optimizer)
        {
            if (optimizer == null) return 0;
            Renderer[] renderers = optimizer.GetComponentsInChildren<Renderer>(true);
            var visited = new HashSet<Material>();
            AutoThresholds thresholds = optimizer.BuildAutoThresholds();
            int bakedCount = 0;

            for (int r = 0; r < renderers.Length; r++)
            {
                Material[] mats = renderers[r].sharedMaterials;
                if (mats == null) continue;
                for (int i = 0; i < mats.Length; i++)
                {
                    Material m = mats[i];
                    if (m == null || !visited.Add(m) || !TexZeroShaderResolver.IsLilToonCompatible(m.shader)) continue;

                    TexZeroMaterialRule rule = optimizer.FindRuleForMaterial(m);
                    TexZeroMode mode = rule != null ? rule.MainTexMode : optimizer.DefaultMainTexMode;
                    bool shouldBake = mode == TexZeroMode.PackedPaletteShader;

                    if (!shouldBake && mode == TexZeroMode.Auto)
                    {
                        Texture2D mainTex = m.HasProperty("_MainTex") ? m.GetTexture("_MainTex") as Texture2D : null;
                        if (mainTex != null && !optimizer.IsDelicateProtectedMaterial(m, mainTex))
                        {
                            RgbaImage img = TexZeroTextureReader.ReadRgbaImage(mainTex, 256);
                            if (img != null)
                            {
                                AutoModeDecision dec = ImageAnalyzer.DecideAutoMode(img, mainTex.width, mainTex.height, true, thresholds);
                                shouldBake = dec.RecommendedMode == TexZeroMode.PackedPaletteShader;
                            }
                        }
                    }

                    if (shouldBake)
                    {
                        Texture2D mt = m.HasProperty("_MainTex") ? m.GetTexture("_MainTex") as Texture2D : null;
                        ImageAnalysisMetrics am = mt != null ? ImageAnalyzer.Analyze(TexZeroTextureReader.ReadRgbaImage(mt, 128), mt.width, mt.height) : null;
                        TexZeroPaletteFilterMode fp = rule != null ? rule.PaletteFilter : optimizer.DefaultPaletteFilter;
                        bool bilinear = TexZeroMaterialConverter.ResolvePaletteBilinear(fp, am);
                        TexZeroBakedShaderEntry e = PreBakeMaterial(m, optimizer, bilinear);
                        if (e != null && e.BakedShader != null) bakedCount++;
                    }
                }
            }
            return bakedCount;
        }

        private static TexZeroBakedShaderCache EnsureCacheAsset(TexZeroAvatarOptimizer optimizer, string outputFolder)
        {
            if (optimizer.BakedShaderCache != null) return optimizer.BakedShaderCache;
            EnsureAssetDirectory(outputFolder);
            string cachePath = outputFolder + "/TexZeroBakedShaderCache.asset";
            TexZeroBakedShaderCache existing = AssetDatabase.LoadAssetAtPath<TexZeroBakedShaderCache>(cachePath);
            if (existing != null)
            {
                optimizer.BakedShaderCache = existing;
                return existing;
            }
            var created = ScriptableObject.CreateInstance<TexZeroBakedShaderCache>();
            AssetDatabase.CreateAsset(created, cachePath);
            optimizer.BakedShaderCache = created;
            return created;
        }

        private static void EnsureAssetDirectory(string assetFolderPath)
        {
            string normalized = assetFolderPath.Replace('\\', '/').TrimEnd('/');
            if (AssetDatabase.IsValidFolder(normalized)) return;
            string[] parts = normalized.Split('/');
            string current = parts[0];
            for (int i = 1; i < parts.Length; i++)
            {
                string next = current + "/" + parts[i];
                if (!AssetDatabase.IsValidFolder(next))
                {
                    AssetDatabase.CreateFolder(current, parts[i]);
                }
                current = next;
            }
        }
    }
}
