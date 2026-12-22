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
    /// Explicit Editor-only pre-baker for SM 5.0 BlockBC1, VQ-BC1, AdaptiveVqBc1_1024, AdaptiveDct_1024,
    /// BlockDCT, PackedPalette, and Secondary-Blob shaders (with optional Importance-Based UV Repacking).
    /// Generates static const uint4[] .shader files into the cache folder and registers them in TexZeroBakedShaderCache.
    /// NEVER called during NDMF build or NDMF real-time preview.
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

            TexZeroMaterialRule rule = optimizer.FindRuleForMaterial(material);
            TexZeroMaterialBakePlan plan = TexZeroMaterialConverter.BuildBakePlan(material, optimizer, rule, null, null);
            plan.PaletteBilinear = bilinearFilter;
            if (!plan.NeedsBakedBlobShader && plan.MainTex != null)
            {
                plan.EffectiveMainMode = TexZeroMode.PackedPaletteShader;
                plan.BakedMainKind = BakedMainEncodingKind.PackedPalette;
            }
            return PreBakePlan(plan, optimizer, null);
        }

        public static TexZeroBakedShaderEntry PreBakePlan(
            TexZeroMaterialBakePlan plan,
            TexZeroAvatarOptimizer optimizer,
            List<(Renderer renderer, int submeshIndex)> users = null)
        {
            if (plan == null) throw new ArgumentNullException(nameof(plan));
            if (optimizer == null) throw new ArgumentNullException(nameof(optimizer));
            if (!plan.NeedsBakedBlobShader) return null;

            TexZeroPresetSettings preset = TexZeroPresetSettings.ForPreset(optimizer.QualityPreset);
            int hardMaxU4 = Math.Min(TexZeroBakedShaderGenerator.HardMaxUint4s, preset.ShaderMaxConstantBytes / 16);

            // Estimate conservative secondary budget reservation so Main + Secondary always fit <= 3840 uint4 (60 KB)
            int reservedSecU4 = 0;
            for (int i = 0; i < plan.BakedSecondarySlots.Count; i++)
            {
                TexZeroSecondarySlotPlan sp = plan.BakedSecondarySlots[i];
                if (sp.IsNormalMap) reservedSecU4 += 512;          // up to 8 KB (64x64 8bpc or 96x96 4bpc)
                else if (sp.IsColorBc1) reservedSecU4 += 512;      // up to 8 KB (128x128 BC1)
                else reservedSecU4 += 288;                         // up to 4.5 KB (96x96 4-bit mask)
            }
            if (plan.BakedMainKind != BakedMainEncodingKind.KeepTexture && hardMaxU4 - reservedSecU4 < 2048)
            {
                reservedSecU4 = Math.Max(0, hardMaxU4 - 2048);
            }

            int mainBudgetU4 = Math.Max(512, hardMaxU4 - reservedSecU4);
            var payload = new BakedShaderPayload
            {
                CompositeKey = plan.CompositeBakeHash,
                Variant = plan.RenderVariant,
                MainKind = plan.BakedMainKind,
                BilinearFilter = plan.PaletteBilinear,
                BlockFilter = plan.BlockFilter,
                UseRepackedUv = plan.UseRepackedUv && plan.RepackLayout != null && !plan.RepackLayout.WasSkipped,
                StripUnusedVariants = optimizer.StripUnusedShaderVariantsOnBuild,
                ActiveFeatures = plan.ActiveFeatures,
                MainUvCrop = plan.UseRepackedUv ? UvCropRect.Full : plan.MainUvCrop
            };

            int usedU4 = 0;
            int gridW = 0, gridH = 0, palCount = 0;
            int activeTiles = 0, full1024Tiles = 0, midTiles = 0, solidTiles = 0;
            string tileStatsSummary = string.Empty;
            string encKind = "SecondaryBlob";

            // 1. Encode MainTex at full working resolution
            //    - 2048px when Importance UV Repack is enabled (so upscaled important islands sample real 2048px texels!)
            //    - 1024px for AdaptiveVqBc1_1024 / AdaptiveDct_1024 / Active-UV crop
            //    - 512px for VQ-BC1 / BlockDCT
            if (plan.BakedMainKind != BakedMainEncodingKind.KeepTexture && plan.MainTex != null)
            {
                int readRes = payload.UseRepackedUv
                    ? 2048
                    : ((plan.MainUvCrop.IsCropped ||
                        plan.BakedMainKind == BakedMainEncodingKind.AdaptiveVqBc1_1024 ||
                        plan.BakedMainKind == BakedMainEncodingKind.AdaptiveDct_1024) ? 1024 : 512);

                RgbaImage mainImg = TexZeroTextureReader.ReadRgbaImage(plan.MainTex, readRes);
                if (mainImg == null) return null;

                UvCropRect effectiveCrop = plan.MainUvCrop;
                bool[] activeTileMask = null;

                if (payload.UseRepackedUv && plan.RepackLayout != null && plan.RepackSubmeshInputs != null)
                {
                    mainImg = UvImportanceRepacker.ResampleRepackedImage(plan.RepackLayout, plan.RepackSubmeshInputs, mainImg);
                    effectiveCrop = UvCropRect.Full;
                    activeTileMask = AdaptiveVqBc1Encoder.BuildActiveTileMaskFromUvTriangles(
                        plan.RepackLayout.RepackedTriangleUvs, UvCropRect.Full);
                }
                else if ((plan.BakedMainKind == BakedMainEncodingKind.AdaptiveVqBc1_1024 ||
                          plan.BakedMainKind == BakedMainEncodingKind.AdaptiveDct_1024) &&
                         users != null && users.Count > 0)
                {
                    List<Float2> triUvs = TexZeroTextureReader.ExtractActiveSubmeshTriangleUvs(users);
                    activeTileMask = AdaptiveVqBc1Encoder.BuildActiveTileMaskFromUvTriangles(triUvs, effectiveCrop);
                }

                if (plan.BakedMainKind == BakedMainEncodingKind.AdaptiveVqBc1_1024)
                {
                    AdaptiveVqBc1Result avq = AdaptiveVqBc1Encoder.Encode(
                        mainImg,
                        preset.AdaptiveVqDictSize,
                        mainBudgetU4 * 16,
                        effectiveCrop,
                        activeTileMask);
                    payload.MainAdaptiveVqBc1 = avq;
                    usedU4 += avq.TotalUint4s;
                    gridW = avq.Width;
                    gridH = avq.Height;
                    palCount = avq.DictSize;
                    activeTiles = avq.ActiveTileCount;
                    full1024Tiles = avq.Level2TileCount;
                    midTiles = avq.Level1TileCount;
                    solidTiles = avq.Level0TileCount;
                    tileStatsSummary = avq.BuildLevelSummary();
                    encKind = "AdaptiveVqBc1_1024";
                }
                else if (plan.BakedMainKind == BakedMainEncodingKind.AdaptiveDct_1024)
                {
                    AdaptiveDctResult adct = AdaptiveDctEncoder.Encode(
                        mainImg,
                        mainBudgetU4 * 16,
                        effectiveCrop,
                        activeTileMask);
                    payload.MainAdaptiveDct = adct;
                    usedU4 += adct.TotalUint4s;
                    gridW = adct.Width;
                    gridH = adct.Height;
                    palCount = adct.TotalDctBlocks;
                    activeTiles = adct.ActiveTileCount;
                    full1024Tiles = adct.Level3TileCount;
                    midTiles = adct.Level2TileCount + adct.Level1TileCount;
                    solidTiles = adct.Level0TileCount;
                    tileStatsSummary = adct.BuildLevelSummary();
                    encKind = "AdaptiveDct_1024";
                }
                else if (plan.BakedMainKind == BakedMainEncodingKind.VqBc1)
                {
                    VqBc1Result vq = VqBc1Encoder.Encode(
                        mainImg,
                        preset.VqBc1Resolution,
                        preset.VqBc1DictSize,
                        mainBudgetU4 * 16,
                        effectiveCrop);
                    payload.MainVqBc1 = vq;
                    usedU4 += vq.TotalUint4s;
                    gridW = vq.Width;
                    gridH = vq.Height;
                    palCount = vq.DictSize;
                    encKind = "VqBc1";
                }
                else if (plan.BakedMainKind == BakedMainEncodingKind.BlockBC1)
                {
                    BlockBC1Result bc1 = BlockBC1Encoder.Encode(
                        mainImg,
                        preset.BlockBc1Resolution,
                        mainBudgetU4 * 16,
                        effectiveCrop);
                    payload.MainBlockBc1 = bc1;
                    usedU4 += bc1.TotalUint4s;
                    gridW = bc1.Width;
                    gridH = bc1.Height;
                    palCount = bc1.BlocksX * bc1.BlocksY;
                    encKind = "BlockBC1";
                }
                else if (plan.BakedMainKind == BakedMainEncodingKind.BlockDct)
                {
                    BlockDctResult dct = BlockDctEncoder.Encode(
                        mainImg,
                        plan.DctPreset,
                        mainBudgetU4 * 16,
                        effectiveCrop);
                    payload.MainBlockDct = dct;
                    usedU4 += dct.TotalUint4s;
                    gridW = dct.Width;
                    gridH = dct.Height;
                    palCount = dct.BlocksX * dct.BlocksY;
                    encKind = plan.DctPreset == TexZeroDctPreset.Dct512_1bpp ? "BlockDct512" : "BlockDct256";
                }
                else if (plan.BakedMainKind == BakedMainEncodingKind.PackedPalette)
                {
                    RgbaImage cropped = mainImg.CropAndResizeBilinear(effectiveCrop, Math.Min(256, mainImg.Width), Math.Min(256, mainImg.Height));
                    PackedPaletteResult pal = PackedPaletteEncoder.Encode(
                        cropped,
                        preset.PaletteResolution,
                        preset.PaletteColors,
                        Math.Min(preset.PaletteMaxConstantBytes, mainBudgetU4 * 16));
                    payload.MainPackedPalette = pal;
                    usedU4 += (pal.PaletteRgba8.Length + pal.PackedPixels.Length + 7) / 4;
                    gridW = pal.GridWidth;
                    gridH = pal.GridHeight;
                    palCount = pal.PaletteSize;
                    encKind = "PackedPalette";
                }
            }

            // 2. Encode Secondary Slots into remaining uint4 budget (strictly <= hardMaxU4)
            int remainingSlots = plan.BakedSecondarySlots.Count;
            for (int i = 0; i < plan.BakedSecondarySlots.Count; i++)
            {
                TexZeroSecondarySlotPlan sp = plan.BakedSecondarySlots[i];
                int availU4 = Math.Max(0, hardMaxU4 - usedU4 - 16);
                int slotBudgetU4 = Math.Max(64, availU4 / Math.Max(1, remainingSlots));
                remainingSlots--;
                if (availU4 < 64) break;

                if (sp.IsNormalMap && sp.PropertyName == "_BumpMap")
                {
                    RgbaImage nImg = TexZeroTextureReader.ReadNormalImage(sp.Texture, 256);
                    if (nImg != null)
                    {
                        int bpc = slotBudgetU4 >= 512 ? 8 : 4;
                        PackedNormal2ChResult norm = SecondarySlotEncoder.EncodeNormal2Ch(nImg, sp.TargetResolution, bpc, Math.Min(slotBudgetU4, availU4));
                        payload.BumpMap = norm;
                        usedU4 += norm.TotalUint4s + 1;
                    }
                }
                else if (sp.IsEmission && sp.PropertyName == "_EmissionMap")
                {
                    RgbaImage eImg = TexZeroTextureReader.ReadRgbaImage(sp.Texture, 256);
                    if (eImg != null)
                    {
                        BlockBC1Result emi = BlockBC1Encoder.Encode(eImg, sp.TargetResolution, Math.Min(slotBudgetU4, availU4) * 16);
                        payload.EmissionMap = emi;
                        usedU4 += emi.TotalUint4s + 1;
                    }
                }
                else if (sp.PropertyName == "_ShadowColorTex")
                {
                    RgbaImage sImg = TexZeroTextureReader.ReadRgbaImage(sp.Texture, 256);
                    if (sImg != null)
                    {
                        BlockBC1Result sc = BlockBC1Encoder.Encode(sImg, sp.TargetResolution, Math.Min(slotBudgetU4, availU4) * 16);
                        payload.ShadowColorTex = sc;
                        usedU4 += sc.TotalUint4s + 1;
                    }
                }
                else if (sp.IsMask4Bit)
                {
                    RgbaImage mImg = TexZeroTextureReader.ReadLinearMaskImage(sp.Texture, 256);
                    if (mImg != null)
                    {
                        PackedMask4BitResult mask = SecondarySlotEncoder.EncodeMask4Bit(sp.PropertyName, mImg, sp.TargetResolution, Math.Min(slotBudgetU4, availU4));
                        AssignMaskToPayload(payload, sp.PropertyName, mask);
                        usedU4 += mask.TotalUint4s + 1;
                    }
                }
            }

            GeneratedBlobShaderInfo generated = TexZeroBakedShaderGenerator.Generate(payload);

            string outputFolder = string.IsNullOrEmpty(optimizer.PreBakeOutputFolder)
                ? "Assets/TexZeroCache"
                : optimizer.PreBakeOutputFolder.TrimEnd('/', '\\');
            string shaderDir = outputFolder + "/Shaders";
            EnsureAssetDirectory(shaderDir);

            string shaderAssetPath = $"{shaderDir}/TexZero_Baked_{plan.CompositeBakeHash}_{plan.RenderVariant}.shader";
            File.WriteAllText(shaderAssetPath, generated.ShaderSource, new UTF8Encoding(false));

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
                ContentHash = plan.CompositeBakeHash,
                Variant = plan.RenderVariant,
                EncodingKind = encKind,
                GridWidth = gridW,
                GridHeight = gridH,
                PaletteSize = palCount,
                TotalConstantBytes = generated.TotalBytes,
                BilinearFilter = plan.PaletteBilinear,
                BlockFilter = plan.BlockFilter,
                UsedUvRepack = payload.UseRepackedUv,
                UvRepackAvgDensity = (payload.UseRepackedUv && plan.RepackLayout != null) ? plan.RepackLayout.AverageDensityMultiplier : 1f,
                UvRepackMaxDensity = (payload.UseRepackedUv && plan.RepackLayout != null) ? plan.RepackLayout.MaxImportantIslandDensityMultiplier : 1f,
                ActiveTileCount = activeTiles,
                Full1024TileCount = full1024Tiles,
                MidTileCount = midTiles,
                SolidTileCount = solidTiles,
                TileStatsSummary = tileStatsSummary,
                BakedSlotsSummary = string.Join(", ", generated.BakedSlots),
                BakedShader = loadedShader
            };
            cache.Upsert(entry);

            if (plan.BakedMainKind == BakedMainEncodingKind.PackedPalette &&
                plan.BakedSecondarySlots.Count == 0 && !string.IsNullOrEmpty(plan.MainTexHash) &&
                plan.MainTexHash != plan.CompositeBakeHash)
            {
                cache.Upsert(new TexZeroBakedShaderEntry
                {
                    ContentHash = plan.MainTexHash,
                    Variant = plan.RenderVariant,
                    EncodingKind = encKind,
                    GridWidth = gridW,
                    GridHeight = gridH,
                    PaletteSize = palCount,
                    TotalConstantBytes = generated.TotalBytes,
                    BilinearFilter = plan.PaletteBilinear,
                    BlockFilter = plan.BlockFilter,
                    BakedSlotsSummary = entry.BakedSlotsSummary,
                    BakedShader = loadedShader
                });
            }

            EditorUtility.SetDirty(cache);
            EditorUtility.SetDirty(optimizer);
            AssetDatabase.SaveAssets();
            return entry;
        }

        public static TexZeroBakedShaderEntry PreBakeImage(
            RgbaImage image,
            LilToonRenderVariant variant,
            TexZeroPresetSettings preset,
            TexZeroAvatarOptimizer optimizer,
            bool bilinearFilter = false)
        {
            PackedPaletteResult packed = PackedPaletteEncoder.Encode(
                image, preset.PaletteResolution, preset.PaletteColors, preset.PaletteMaxConstantBytes);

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
                EncodingKind = "PackedPalette",
                GridWidth = packed.GridWidth,
                GridHeight = packed.GridHeight,
                PaletteSize = packed.PaletteSize,
                TotalConstantBytes = packed.TotalConstantBytes,
                BilinearFilter = bilinearFilter,
                BakedSlotsSummary = "_MainTex(PackedPal)",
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

            TexZeroAvatarGuardScanResult guardScan = TexZeroAnimationGuard.ScanAvatar(optimizer.gameObject);
            Renderer[] renderers = optimizer.GetComponentsInChildren<Renderer>(true);
            var materialUsers = new Dictionary<Material, List<(Renderer, int)>>();
            var orderedMaterials = new List<Material>();

            for (int r = 0; r < renderers.Length; r++)
            {
                if (renderers[r] == null) continue;
                Material[] mats = renderers[r].sharedMaterials;
                if (mats == null) continue;
                for (int sm = 0; sm < mats.Length; sm++)
                {
                    Material m = mats[sm];
                    if (m == null || !TexZeroShaderResolver.IsLilToonCompatible(m.shader)) continue;
                    if (!materialUsers.TryGetValue(m, out var list))
                    {
                        list = new List<(Renderer, int)>();
                        materialUsers[m] = list;
                        orderedMaterials.Add(m);
                    }
                    list.Add((renderers[r], sm));
                }
            }

            int bakedCount = 0;
            for (int i = 0; i < orderedMaterials.Count; i++)
            {
                Material m = orderedMaterials[i];
                TexZeroMaterialRule rule = optimizer.FindRuleForMaterial(m);
                TexZeroMaterialGuardInfo guard = guardScan.GetGuardForMaterial(m);
                List<(Renderer, int)> users = materialUsers[m];
                TexZeroMaterialBakePlan plan = TexZeroMaterialConverter.BuildBakePlan(m, optimizer, rule, users, guard);
                if (!plan.NeedsBakedBlobShader) continue;

                if (optimizer.BakedShaderCache != null &&
                    optimizer.BakedShaderCache.FindBakedShader(plan.CompositeBakeHash, plan.RenderVariant) != null)
                {
                    bakedCount++;
                    continue;
                }

                TexZeroBakedShaderEntry e = PreBakePlan(plan, optimizer, users);
                if (e != null && e.BakedShader != null) bakedCount++;
            }
            return bakedCount;
        }

        private static void AssignMaskToPayload(BakedShaderPayload payload, string prop, PackedMask4BitResult mask)
        {
            switch (prop)
            {
                case "_AlphaMask": payload.AlphaMask = mask; break;
                case "_EmissionBlendMask": payload.EmissionBlendMask = mask; break;
                case "_ShadowStrengthMask": payload.ShadowStrengthMask = mask; break;
                case "_OutlineWidthMask": payload.OutlineWidthMask = mask; break;
                case "_RimColorTex": payload.RimColorMask = mask; break;
                case "_MatCapBlendMask": payload.MatCapBlendMask = mask; break;
                case "_BacklightColorTex": payload.BacklightColorMask = mask; break;
            }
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
                    AssetDatabase.CreateFolder(current, parts[i]);
                current = next;
            }
        }
    }
}
