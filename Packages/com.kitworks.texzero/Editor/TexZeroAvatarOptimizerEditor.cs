using System;
using System.Collections.Generic;
using KitWorks.TexZero.Core;
using UnityEditor;
using UnityEngine;

namespace KitWorks.TexZero.Editor
{
    [CustomEditor(typeof(TexZeroAvatarOptimizer))]
    public sealed class TexZeroAvatarOptimizerEditor : UnityEditor.Editor
    {
        private static readonly TexZeroMode[] AllModeValues =
        {
            TexZeroMode.Auto,
            TexZeroMode.KeepTexture,
            TexZeroMode.SolidColor,
            TexZeroMode.Parametric2DGS,
            TexZeroMode.TinyNeuralMLP,
            TexZeroMode.VertexColorBake,
            TexZeroMode.PackedPaletteShader,
            TexZeroMode.BlockBC1Shader,
            TexZeroMode.VqBc1Shader,
            TexZeroMode.BlockDctShader,
            TexZeroMode.AdaptiveVqBc1_1024,
            TexZeroMode.YCoCgResidual1024,
            TexZeroMode.AdaptiveDct_1024
        };

        private static readonly string[] AllModeLabels =
        {
            "Auto (自動最適)",
            "KeepTexture (元テクスチャ維持)",
            "SolidColor (単色・0 KB)",
            "Parametric2DGS (2Dガウス超軽量)",
            "TinyNeuralMLP (小型ニューラル)",
            "VertexColorBake (頂点カラー焼込)",
            "PackedPaletteShader (パレット圧縮)",
            "BlockBC1Shader (256px BC1)",
            "VqBc1Shader (512px VQ-BC1)",
            "BlockDctShader (GPU-JPEG 8x8 DCT)",
            "AdaptiveVqBc1_1024 (適応1024px D4 VQ-BC1)",
            "YCoCgResidual1024 (2階層 輝度残差 1024px)",
            "AdaptiveDct_1024 (適応1024px GPU-JPEG)"
        };

        private sealed class MaterialScanRow
        {
            public Material Material;
            public Texture2D MainTex;
            public long OriginalBytes;
            public TexZeroMaterialBakePlan Plan;
            public TexZeroMaterialGuardInfo Guard;
            public List<(Renderer renderer, int submeshIndex)> Users;
        }

        private readonly List<MaterialScanRow> _rows = new List<MaterialScanRow>();
        private TexZeroAvatarGuardScanResult _lastGuardScan;
        private bool _scanned;
        private Material _previewMaterial;
        private Texture2D _previewOrigTex;
        private Texture2D _previewDecodedTex;
        private string _previewStats;

        private void OnDisable()
        {
            ClearPreviewTextures();
        }

        private void ClearPreviewTextures()
        {
            if (_previewOrigTex != null) { DestroyImmediate(_previewOrigTex); _previewOrigTex = null; }
            if (_previewDecodedTex != null) { DestroyImmediate(_previewDecodedTex); _previewDecodedTex = null; }
        }

        public override void OnInspectorGUI()
        {
            var optimizer = (TexZeroAvatarOptimizer)target;
            if (!_scanned) ScanAvatar(optimizer);

            serializedObject.Update();

            EditorGUILayout.LabelField("TexZero NDMF Phase 7 — Anti-Mosaic デブロッキング / 境界連続VQ / 滑らか残差 / UV0上書き", EditorStyles.boldLabel);

            DrawQuickPresetBar(optimizer);
            EditorGUILayout.Space(4);
            DrawBulkModeSwitchToolbar(optimizer);
            EditorGUILayout.Space(4);
            DrawSummaryBox(optimizer);
            EditorGUILayout.Space(4);

            // Global & Secondary Policy Settings
            EditorGUILayout.BeginVertical("box");
            EditorGUILayout.LabelField("Optimization Profile & Global Defaults", EditorStyles.boldLabel);
            EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(TexZeroAvatarOptimizer.OptimizationProfile)));
            EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(TexZeroAvatarOptimizer.QualityPreset)));
            EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(TexZeroAvatarOptimizer.DefaultMainTexMode)));
            EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(TexZeroAvatarOptimizer.DefaultBlockFilter)), new GUIContent("Default Block AA Filter"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(TexZeroAvatarOptimizer.EnableAntiMosaic)), new GUIContent("Anti-Mosaic Deblocking (ON Recommended)"));
            if (optimizer.EnableAntiMosaic)
            {
                EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(TexZeroAvatarOptimizer.AntiMosaicStrength)), new GUIContent("  Anti-Mosaic Strength (0.0 - 1.0)"));
            }
            EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(TexZeroAvatarOptimizer.EnableImportanceUvRepack)), new GUIContent("Importance UV Repack (0 GPU Cost)"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(TexZeroAvatarOptimizer.UvRepackChannelMode)), new GUIContent("UV Repack Channel (Auto UV0 / UV3)"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(TexZeroAvatarOptimizer.FastForwardAdd)), new GUIContent("Fast ForwardAdd Filter (Lightweight Point Lights)"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(TexZeroAvatarOptimizer.DefaultDctPreset)));
            EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(TexZeroAvatarOptimizer.RespectAnimatorGuards)));
            EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(TexZeroAvatarOptimizer.ProtectDelicatePartsInAuto)));
            EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(TexZeroAvatarOptimizer.EnableActiveUvCrop)));

            EditorGUI.BeginChangeCheck();
            SerializedProperty stripProp = serializedObject.FindProperty(nameof(TexZeroAvatarOptimizer.StripUnusedShaderVariantsOnBuild));
            EditorGUILayout.PropertyField(stripProp, new GUIContent("Strip Unused Shader Variants (IPreprocessShaders)"));
            SerializedProperty stripLowAddProp = serializedObject.FindProperty(nameof(TexZeroAvatarOptimizer.StripLowPriorityAddVariants));
            EditorGUILayout.PropertyField(stripLowAddProp, new GUIContent("Strip Low-Priority ForwardAdd Cookie Variants"));
            if (EditorGUI.EndChangeCheck())
            {
                TexZeroShaderVariantStripper.Enabled = stripProp.boolValue;
                TexZeroShaderVariantStripper.StripLowPriorityAddVariants = stripLowAddProp.boolValue;
            }

            EditorGUILayout.Space(4);
            EditorGUILayout.LabelField("Secondary Texture Policies", EditorStyles.boldLabel);
            if (optimizer.OptimizationProfile != TexZeroOptimizationProfile.Custom)
            {
                ResolvedProfilePolicies active = optimizer.ResolveProfilePolicies();
                EditorGUILayout.HelpBox(
                    $"Active Profile '{optimizer.OptimizationProfile}': Masks={active.SecondaryMaskPolicy}, Emission={active.EmissionPolicy}, Normals={active.NormalPolicy}, ProtectDelicate={active.ProtectDelicateParts}. Switch to 'Custom' to edit global secondary defaults.",
                    MessageType.None);
            }
            else
            {
                EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(TexZeroAvatarOptimizer.DefaultSecondaryMaskPolicy)));
                EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(TexZeroAvatarOptimizer.DefaultEmissionPolicy)));
                EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(TexZeroAvatarOptimizer.DefaultNormalPolicy)));
            }

            EditorGUILayout.Space(4);
            EditorGUILayout.LabelField("Encoder & Pre-Bake Cache", EditorStyles.boldLabel);
            EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(TexZeroAvatarOptimizer.AllowBlockShadersInAuto)));
            EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(TexZeroAvatarOptimizer.AllowPackedPaletteInAuto)));
            EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(TexZeroAvatarOptimizer.AllowVertexColorInAuto)));
            EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(TexZeroAvatarOptimizer.PackedPaletteMissingFallback)));
            EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(TexZeroAvatarOptimizer.BakedShaderCache)));
            EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(TexZeroAvatarOptimizer.PreBakeOutputFolder)));
            EditorGUILayout.EndVertical();

            EditorGUILayout.Space(4);

            // Action toolbar
            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("Scan / Refresh", GUILayout.Height(28)))
            {
                ScanAvatar(optimizer);
            }
            Color prevBg = GUI.backgroundColor;
            GUI.backgroundColor = new Color(0.35f, 0.82f, 0.55f);
            if (GUILayout.Button("事前ベイク一括実行 (1024px適応 / VQ / DCT / Masks)", GUILayout.Height(28)))
            {
                int count = TexZeroPackedShaderBaker.PreBakeAllEligibleMaterials(optimizer);
                Debug.Log($"[TexZero] Pre-baked {count} SM 5.0 shader asset(s).");
                ScanAvatar(optimizer);
                SceneView.RepaintAll();
            }
            GUI.backgroundColor = prevBg;
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.Space(6);
            DrawMaterialTable(optimizer);

            if (_previewOrigTex != null && _previewDecodedTex != null)
            {
                EditorGUILayout.Space(6);
                DrawPreviewPanel();
            }

            if (serializedObject.ApplyModifiedProperties())
            {
                TexZeroShaderVariantStripper.Enabled = optimizer.StripUnusedShaderVariantsOnBuild;
                TexZeroShaderVariantStripper.StripLowPriorityAddVariants = optimizer.StripLowPriorityAddVariants;
                EditorUtility.SetDirty(optimizer);
                ScanAvatar(optimizer);
                SceneView.RepaintAll();
            }
        }

        private void DrawQuickPresetBar(TexZeroAvatarOptimizer optimizer)
        {
            EditorGUILayout.BeginHorizontal();
            if (DrawPresetButton("Practical Auto", optimizer.OptimizationProfile == TexZeroOptimizationProfile.PracticalAuto))
            {
                Undo.RecordObject(optimizer, "Apply Practical Auto Preset");
                optimizer.ApplyProfileDefaultsToCustomFields(TexZeroOptimizationProfile.PracticalAuto);
                EditorUtility.SetDirty(optimizer);
                ScanAvatar(optimizer);
                SceneView.RepaintAll();
            }
            if (DrawPresetButton("High Compression", optimizer.OptimizationProfile == TexZeroOptimizationProfile.HighCompression))
            {
                Undo.RecordObject(optimizer, "Apply High Compression Preset");
                optimizer.ApplyProfileDefaultsToCustomFields(TexZeroOptimizationProfile.HighCompression);
                EditorUtility.SetDirty(optimizer);
                ScanAvatar(optimizer);
                SceneView.RepaintAll();
            }
            if (DrawPresetButton("Extreme ZeroTex", optimizer.OptimizationProfile == TexZeroOptimizationProfile.ExtremeZeroTex))
            {
                Undo.RecordObject(optimizer, "Apply Extreme ZeroTex Preset");
                optimizer.ApplyProfileDefaultsToCustomFields(TexZeroOptimizationProfile.ExtremeZeroTex);
                EditorUtility.SetDirty(optimizer);
                ScanAvatar(optimizer);
                SceneView.RepaintAll();
            }
            EditorGUILayout.EndHorizontal();
        }

        private void DrawBulkModeSwitchToolbar(TexZeroAvatarOptimizer optimizer)
        {
            EditorGUILayout.BeginVertical("box");
            EditorGUILayout.LabelField("全対象を一括切替 (One-Click Bulk Mode / Filter / UV Repack Switch)", EditorStyles.miniBoldLabel);

            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("YCoCgResidual 1024", GUILayout.Height(22))) ApplyBulkMode(optimizer, TexZeroMode.YCoCgResidual1024);
            if (GUILayout.Button("AdaptiveVQ 1024", GUILayout.Height(22))) ApplyBulkMode(optimizer, TexZeroMode.AdaptiveVqBc1_1024);
            if (GUILayout.Button("AdaptiveDCT 1024", GUILayout.Height(22))) ApplyBulkMode(optimizer, TexZeroMode.AdaptiveDct_1024);
            if (GUILayout.Button("VQ-BC1 512", GUILayout.Height(22))) ApplyBulkMode(optimizer, TexZeroMode.VqBc1Shader);
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("Auto", GUILayout.Height(22))) ApplyBulkMode(optimizer, TexZeroMode.Auto);
            if (GUILayout.Button("BlockBC1", GUILayout.Height(22))) ApplyBulkMode(optimizer, TexZeroMode.BlockBC1Shader);
            if (GUILayout.Button("2DGS", GUILayout.Height(22))) ApplyBulkMode(optimizer, TexZeroMode.Parametric2DGS);
            if (GUILayout.Button("KeepTexture", GUILayout.Height(22))) ApplyBulkMode(optimizer, TexZeroMode.KeepTexture);
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.BeginHorizontal();
            if (DrawPresetButton("Filter: 1-Smp", optimizer.DefaultBlockFilter == TexZeroBlockFilter.Point1Sample))
                ApplyBulkFilter(optimizer, TexZeroBlockFilter.Point1Sample);
            if (DrawPresetButton("Filter: Bilin", optimizer.DefaultBlockFilter == TexZeroBlockFilter.Bilinear4Sample))
                ApplyBulkFilter(optimizer, TexZeroBlockFilter.Bilinear4Sample);
            if (DrawPresetButton("Filter: 4x RGSS", optimizer.DefaultBlockFilter == TexZeroBlockFilter.Rgss4x))
                ApplyBulkFilter(optimizer, TexZeroBlockFilter.Rgss4x);
            if (DrawPresetButton("Filter: EdgeAA", optimizer.DefaultBlockFilter == TexZeroBlockFilter.EdgeAdaptiveAA))
                ApplyBulkFilter(optimizer, TexZeroBlockFilter.EdgeAdaptiveAA);
            if (DrawPresetButton(optimizer.EnableImportanceUvRepack ? "UV Repack: ON" : "UV Repack: OFF", optimizer.EnableImportanceUvRepack))
                ApplyBulkUvRepack(optimizer, !optimizer.EnableImportanceUvRepack);
            if (DrawPresetButton(optimizer.EnableAntiMosaic ? "Anti-Mosaic: ON" : "Anti-Mosaic: OFF", optimizer.EnableAntiMosaic))
            {
                Undo.RecordObject(optimizer, "Toggle Anti-Mosaic");
                optimizer.EnableAntiMosaic = !optimizer.EnableAntiMosaic;
                EditorUtility.SetDirty(optimizer);
                ScanAvatar(optimizer);
                SceneView.RepaintAll();
            }
            EditorGUILayout.EndHorizontal();
            EditorGUILayout.EndVertical();
        }

        private void ApplyBulkMode(TexZeroAvatarOptimizer optimizer, TexZeroMode mode)
        {
            Undo.RecordObject(optimizer, "Bulk Switch TexZero Mode to " + mode);
            optimizer.DefaultMainTexMode = mode;
            for (int i = 0; i < _rows.Count; i++)
            {
                TexZeroMaterialRule rule = optimizer.GetOrCreateRule(_rows[i].Material);
                rule.MainTexMode = mode;
            }
            EditorUtility.SetDirty(optimizer);
            ScanAvatar(optimizer);
            SceneView.RepaintAll();
        }

        private void ApplyBulkFilter(TexZeroAvatarOptimizer optimizer, TexZeroBlockFilter filter)
        {
            Undo.RecordObject(optimizer, "Bulk Switch TexZero Filter to " + filter);
            optimizer.DefaultBlockFilter = filter;
            for (int i = 0; i < _rows.Count; i++)
            {
                TexZeroMaterialRule rule = optimizer.FindRuleForMaterial(_rows[i].Material);
                if (rule != null)
                {
                    rule.OverrideBlockFilter = false;
                    rule.BlockFilter = filter;
                }
            }
            EditorUtility.SetDirty(optimizer);
            ScanAvatar(optimizer);
            SceneView.RepaintAll();
        }

        private void ApplyBulkUvRepack(TexZeroAvatarOptimizer optimizer, bool enable)
        {
            Undo.RecordObject(optimizer, "Bulk Toggle Importance UV Repack");
            optimizer.EnableImportanceUvRepack = enable;
            for (int i = 0; i < _rows.Count; i++)
            {
                TexZeroMaterialRule rule = optimizer.FindRuleForMaterial(_rows[i].Material);
                if (rule != null)
                {
                    rule.OverrideUvRepack = false;
                    rule.EnableUvRepack = enable;
                }
            }
            EditorUtility.SetDirty(optimizer);
            ScanAvatar(optimizer);
            SceneView.RepaintAll();
        }

        private static bool DrawPresetButton(string label, bool active)
        {
            Color prev = GUI.backgroundColor;
            if (active) GUI.backgroundColor = new Color(0.45f, 0.80f, 1.0f);
            bool clicked = GUILayout.Button(label, GUILayout.Height(22));
            GUI.backgroundColor = prev;
            return clicked;
        }

        private void DrawSummaryBox(TexZeroAvatarOptimizer optimizer)
        {
            long totalOrig = TexZeroMaterialConverter.MeasureAvatarUniqueTextureBytes(optimizer.gameObject, out int uniqueTexCount);
            int missingPreBakes = 0;
            int guardedCount = 0;
            double estTotalBlobKb = 0.0;

            for (int i = 0; i < _rows.Count; i++)
            {
                MaterialScanRow row = _rows[i];
                if (row.Guard != null && row.Guard.HasAnyGuard) guardedCount++;
                if (row.Plan != null)
                {
                    estTotalBlobKb += EstimatePlanBlobKb(row.Plan, optimizer.QualityPreset);
                    if (row.Plan.NeedsBakedBlobShader)
                    {
                        Shader cached = optimizer.BakedShaderCache != null
                            ? optimizer.BakedShaderCache.FindBakedShader(row.Plan.CompositeBakeHash, row.Plan.RenderVariant)
                            : null;
                        if (cached == null) missingPreBakes++;
                    }
                }
            }

            bool previewOn = TexZeroPreviewFilter.PreviewToggleNode.IsEnabled.Value;
            int scannedClips = _lastGuardScan != null ? _lastGuardScan.ScannedClips : 0;

            EditorGUILayout.BeginVertical("helpbox");
            EditorGUILayout.LabelField(
                $"Materials: {_rows.Count}  |  Unique Textures: {uniqueTexCount} ({VramEstimator.BytesToMegabytes(totalOrig):F2} MB)  |  Est. Shader Blob: {estTotalBlobKb:F1} KB",
                EditorStyles.boldLabel);
            EditorGUILayout.LabelField(
                $"NDMF Live Preview: {(previewOn ? "ACTIVE" : "OFF")}  |  Filter: {optimizer.DefaultBlockFilter}  |  UV Repack: {(optimizer.EnableImportanceUvRepack ? "ON" : "OFF")}  |  Guard: {(optimizer.RespectAnimatorGuards ? "ON" : "OFF")} ({guardedCount}/{scannedClips} clips)",
                EditorStyles.miniLabel);
            if (missingPreBakes > 0)
            {
                EditorGUILayout.HelpBox(
                    $"{missingPreBakes} マテリアルが事前ベイク未実行です。「事前ベイク一括実行」を押すと Scene View リアルタイムプレビューとビルドへ即座に反映されます（未ベイク時は {optimizer.PackedPaletteMissingFallback} へ安全フォールバック）。",
                    MessageType.Warning);
            }
            EditorGUILayout.EndVertical();
        }

        private void DrawMaterialTable(TexZeroAvatarOptimizer optimizer)
        {
            EditorGUILayout.LabelField("Per-Material Mode Switch, 1024px Tile Density & UV Repack Metrics", EditorStyles.boldLabel);
            if (_rows.Count == 0)
            {
                EditorGUILayout.HelpBox("No lilToon-compatible materials found under this avatar.", MessageType.Info);
                return;
            }

            for (int i = 0; i < _rows.Count; i++)
            {
                MaterialScanRow row = _rows[i];
                TexZeroMaterialRule rule = optimizer.FindRuleForMaterial(row.Material);
                TexZeroMode currentMode = rule != null ? rule.MainTexMode : optimizer.DefaultMainTexMode;
                TexZeroMaterialBakePlan plan = row.Plan;
                TexZeroMode effectiveMode = plan != null ? plan.EffectiveMainMode : currentMode;

                EditorGUILayout.BeginVertical("box");
                EditorGUILayout.BeginHorizontal();
                using (new EditorGUI.DisabledScope(true))
                {
                    EditorGUILayout.ObjectField(row.Material, typeof(Material), false, GUILayout.MinWidth(110));
                }

                int curIdx = Array.IndexOf(AllModeValues, currentMode);
                if (curIdx < 0) curIdx = 0;
                EditorGUI.BeginChangeCheck();
                int nextIdx = EditorGUILayout.Popup(curIdx, AllModeLabels, GUILayout.Width(220));
                if (EditorGUI.EndChangeCheck())
                {
                    Undo.RecordObject(optimizer, "Change TexZero Material Mode");
                    TexZeroMaterialRule mutable = optimizer.GetOrCreateRule(row.Material);
                    mutable.MainTexMode = AllModeValues[nextIdx];
                    EditorUtility.SetDirty(optimizer);
                    ScanAvatar(optimizer);
                    SceneView.RepaintAll();
                    EditorGUILayout.EndHorizontal();
                    EditorGUILayout.EndVertical();
                    return;
                }

                if (GUILayout.Button("2D Preview", GUILayout.Width(76)))
                {
                    GeneratePreview(optimizer, row, plan);
                }
                EditorGUILayout.EndHorizontal();

                double origMb = VramEstimator.BytesToMegabytes(row.OriginalBytes);
                double mainMb = row.MainTex != null
                    ? VramEstimator.BytesToMegabytes(TexZeroTextureReader.EstimateTextureMemoryBytes(row.MainTex))
                    : 0.0;
                double estSavedMb = effectiveMode == TexZeroMode.KeepTexture ? 0.0 : mainMb;
                double estBlobKb = plan != null ? EstimatePlanBlobKb(plan, optimizer.QualityPreset) : 0.0;
                string tag = GetModeCharacteristicTag(effectiveMode, plan);

                TexZeroBakedShaderEntry cacheEntry = (plan != null && optimizer.BakedShaderCache != null)
                    ? optimizer.BakedShaderCache.FindEntry(plan.CompositeBakeHash, plan.RenderVariant)
                    : null;
                if (cacheEntry != null && cacheEntry.TotalConstantBytes > 0)
                    estBlobKb = cacheEntry.TotalConstantBytes / 1024.0;

                string texDesc = row.MainTex != null
                    ? $"{row.MainTex.width}x{row.MainTex.height} ({origMb:F2} MB)"
                    : "No _MainTex";
                EditorGUILayout.LabelField(
                    $"  {texDesc}  |  削減目安: -{estSavedMb:F2} MB  |  Blob: ~{estBlobKb:F1} KB  |  {tag}",
                    EditorStyles.miniLabel);

                // Display Adaptive 1024px tile distribution and UV Repack density multiplier right in the material row!
                if (cacheEntry != null && !string.IsNullOrEmpty(cacheEntry.TileStatsSummary))
                {
                    EditorGUILayout.LabelField($"  1024px Tiles: {cacheEntry.TileStatsSummary}", EditorStyles.miniBoldLabel);
                }
                if (plan != null && plan.UseRepackedUv && plan.RepackLayout != null && !plan.RepackLayout.WasSkipped)
                {
                    EditorGUILayout.LabelField(
                        $"  UV Repack ({(plan.UseUv0Overwrite ? "UV0 +0B" : "UV3")}): avg {plan.RepackLayout.AverageDensityMultiplier:F2}x / max {plan.RepackLayout.MaxImportantIslandDensityMultiplier:F2}x ({plan.RepackLayout.IslandCount} islands, fill {plan.RepackLayout.ActiveAtlasFillFraction * 100f:F0}%)",
                        EditorStyles.miniBoldLabel);
                }

                DrawInlineModeOptions(optimizer, row, rule, effectiveMode);

                if (row.Guard != null && row.Guard.HasAnyGuard)
                {
                    EditorGUILayout.BeginHorizontal();
                    EditorGUILayout.HelpBox("[LOCK] " + row.Guard.BuildSummaryLabel(), MessageType.Info);
                    bool curIgnore = rule != null && rule.IgnoreAnimatorGuard;
                    EditorGUI.BeginChangeCheck();
                    bool nextIgnore = GUILayout.Toggle(curIgnore, "Ignore Guard", GUILayout.Width(96));
                    if (EditorGUI.EndChangeCheck())
                    {
                        Undo.RecordObject(optimizer, "Toggle Ignore Animator Guard");
                        TexZeroMaterialRule mutable = optimizer.GetOrCreateRule(row.Material);
                        mutable.IgnoreAnimatorGuard = nextIgnore;
                        EditorUtility.SetDirty(optimizer);
                        ScanAvatar(optimizer);
                        SceneView.RepaintAll();
                    }
                    EditorGUILayout.EndHorizontal();
                }

                if (plan != null && plan.NeedsBakedBlobShader)
                {
                    string status = (cacheEntry != null && cacheEntry.BakedShader != null) ? "Pre-Baked: READY (Live Preview OK)" : "Pre-Baked: MISSING";
                    string uvTag = plan.UseRepackedUv ? (plan.UseUv0Overwrite ? " | UV0 Repack (+0B)" : " | UV3 Repack") : (plan.MainUvCrop.IsCropped ? $" | ActiveUV {plan.MainUvCrop.AreaFraction * 100f:F0}%" : "");
                    EditorGUILayout.LabelField(
                        $"  SM5.0 Cache ({plan.CompositeBakeHash}): {status} | {plan.BlockFilter}{uvTag} | BakedSec: {plan.BakedSecondarySlots.Count}",
                        EditorStyles.miniLabel);
                }

                bool curOverride = rule != null && rule.OverrideSecondaryPolicies;
                EditorGUI.BeginChangeCheck();
                bool nextOverride = EditorGUILayout.ToggleLeft("  Override Secondary Policies for this Material", curOverride, EditorStyles.miniLabel);
                if (EditorGUI.EndChangeCheck())
                {
                    Undo.RecordObject(optimizer, "Toggle Secondary Policy Override");
                    TexZeroMaterialRule mutable = optimizer.GetOrCreateRule(row.Material);
                    mutable.OverrideSecondaryPolicies = nextOverride;
                    EditorUtility.SetDirty(optimizer);
                    ScanAvatar(optimizer);
                    SceneView.RepaintAll();
                }
                if (nextOverride && rule != null)
                {
                    EditorGUI.BeginChangeCheck();
                    var mPol = (TexZeroSecondaryMaskPolicy)EditorGUILayout.EnumPopup("    Masks", rule.SecondaryMaskPolicy);
                    var ePol = (TexZeroEmissionPolicy)EditorGUILayout.EnumPopup("    Emission", rule.EmissionPolicy);
                    var nPol = (TexZeroNormalPolicy)EditorGUILayout.EnumPopup("    Normals", rule.NormalPolicy);
                    if (EditorGUI.EndChangeCheck())
                    {
                        Undo.RecordObject(optimizer, "Change Per-Material Secondary Policy");
                        rule.SecondaryMaskPolicy = mPol;
                        rule.EmissionPolicy = ePol;
                        rule.NormalPolicy = nPol;
                        EditorUtility.SetDirty(optimizer);
                        ScanAvatar(optimizer);
                        SceneView.RepaintAll();
                    }
                }
                EditorGUILayout.EndVertical();
            }
        }

        private void DrawInlineModeOptions(
            TexZeroAvatarOptimizer optimizer,
            MaterialScanRow row,
            TexZeroMaterialRule rule,
            TexZeroMode effectiveMode)
        {
            bool supportsBlockFilterAndRepack =
                effectiveMode == TexZeroMode.BlockBC1Shader ||
                effectiveMode == TexZeroMode.VqBc1Shader ||
                effectiveMode == TexZeroMode.AdaptiveVqBc1_1024 ||
                effectiveMode == TexZeroMode.YCoCgResidual1024 ||
                effectiveMode == TexZeroMode.AdaptiveDct_1024 ||
                effectiveMode == TexZeroMode.BlockDctShader;

            if (supportsBlockFilterAndRepack)
            {
                TexZeroBlockFilter curFilter = optimizer.ResolveBlockFilter(rule);
                bool curRepack = optimizer.ResolveUvRepack(rule);

                EditorGUILayout.BeginHorizontal();
                GUILayout.Space(14);
                EditorGUI.BeginChangeCheck();
                var nextFilter = (TexZeroBlockFilter)EditorGUILayout.EnumPopup("AA Filter", curFilter, GUILayout.MinWidth(200));
                bool nextRepack = EditorGUILayout.ToggleLeft("UV Repack", curRepack, GUILayout.Width(86));
                TexZeroDctPreset curDct = rule != null ? rule.DctPreset : optimizer.DefaultDctPreset;
                TexZeroDctPreset nextDct = curDct;
                if (effectiveMode == TexZeroMode.BlockDctShader)
                {
                    nextDct = (TexZeroDctPreset)EditorGUILayout.EnumPopup(curDct, GUILayout.Width(118));
                }
                if (EditorGUI.EndChangeCheck())
                {
                    Undo.RecordObject(optimizer, "Change Per-Material Block Options");
                    TexZeroMaterialRule mutable = optimizer.GetOrCreateRule(row.Material);
                    if (nextFilter != curFilter) { mutable.OverrideBlockFilter = true; mutable.BlockFilter = nextFilter; }
                    if (nextRepack != curRepack) { mutable.OverrideUvRepack = true; mutable.EnableUvRepack = nextRepack; }
                    mutable.DctPreset = nextDct;
                    EditorUtility.SetDirty(optimizer);
                    ScanAvatar(optimizer);
                    SceneView.RepaintAll();
                }
                EditorGUILayout.EndHorizontal();
            }
            else if (effectiveMode == TexZeroMode.PackedPaletteShader)
            {
                TexZeroPaletteFilterMode curFilter = rule != null ? rule.PaletteFilter : optimizer.DefaultPaletteFilter;
                EditorGUILayout.BeginHorizontal();
                GUILayout.Space(14);
                EditorGUI.BeginChangeCheck();
                var nextFilter = (TexZeroPaletteFilterMode)EditorGUILayout.EnumPopup("Filter", curFilter, GUILayout.MinWidth(220));
                if (EditorGUI.EndChangeCheck())
                {
                    Undo.RecordObject(optimizer, "Change Palette Filter Mode");
                    TexZeroMaterialRule mutable = optimizer.GetOrCreateRule(row.Material);
                    mutable.PaletteFilter = nextFilter;
                    EditorUtility.SetDirty(optimizer);
                    ScanAvatar(optimizer);
                    SceneView.RepaintAll();
                }
                EditorGUILayout.EndHorizontal();
            }
        }

        private static double EstimatePlanBlobKb(TexZeroMaterialBakePlan plan, TexZeroQualityPreset quality)
        {
            TexZeroPresetSettings preset = TexZeroPresetSettings.ForPreset(quality);
            double kb = 0.0;
            switch (plan.BakedMainKind)
            {
                case BakedMainEncodingKind.BlockBC1:
                    kb += (preset.BlockBc1Resolution * preset.BlockBc1Resolution) / 2048.0;
                    break;
                case BakedMainEncodingKind.VqBc1:
                {
                    int blocks = (preset.VqBc1Resolution / 4) * (preset.VqBc1Resolution / 4);
                    int bpi = preset.VqBc1DictSize <= 512 ? 9 : (preset.VqBc1DictSize <= 1024 ? 10 : 11);
                    kb += (preset.VqBc1DictSize * 8.0 + (blocks * bpi) / 8.0) / 1024.0;
                    break;
                }
                case BakedMainEncodingKind.AdaptiveVqBc1_1024:
                case BakedMainEncodingKind.YCoCgResidual1024:
                case BakedMainEncodingKind.AdaptiveDct_1024:
                    kb += Math.Min(60.0, preset.ShaderMaxConstantBytes / 1024.0);
                    break;
                case BakedMainEncodingKind.PackedPalette:
                    kb += Math.Min(preset.PaletteMaxConstantBytes, 16384) / 1024.0;
                    break;
                case BakedMainEncodingKind.BlockDct:
                    kb += plan.DctPreset == TexZeroDctPreset.Dct512_1bpp ? 32.0 : 16.0;
                    break;
            }
            for (int i = 0; i < plan.BakedSecondarySlots.Count; i++)
            {
                TexZeroSecondarySlotPlan sp = plan.BakedSecondarySlots[i];
                if (sp.IsNormalMap) kb += 8.0;
                else if (sp.IsColorBc1) kb += 8.0;
                else kb += 4.5;
            }
            return Math.Min(60.0, kb);
        }

        private static string GetModeCharacteristicTag(TexZeroMode mode, TexZeroMaterialBakePlan plan)
        {
            switch (mode)
            {
                case TexZeroMode.KeepTexture: return "[元テクスチャ保持]";
                case TexZeroMode.SolidColor: return "[単色・超軽量0KB]";
                case TexZeroMode.Parametric2DGS: return "[滑らかグラデ・超軽量]";
                case TexZeroMode.TinyNeuralMLP: return "[小型MLP・高ALU]";
                case TexZeroMode.VertexColorBake: return "[頂点カラー・軽量]";
                case TexZeroMode.PackedPaletteShader: return "[ドット/パレット]";
                case TexZeroMode.BlockBC1Shader: return "[256px標準ブロック]";
                case TexZeroMode.VqBc1Shader: return "[512px高精細・衣装/髪]";
                case TexZeroMode.AdaptiveVqBc1_1024: return "[適応1024px D4 VQ-BC1・60KB高精細]";
                case TexZeroMode.YCoCgResidual1024: return "[2階層RGB888+1024px残差・滑らか美肌+高精細]";
                case TexZeroMode.AdaptiveDct_1024: return "[適応1024px GPU-JPEG・美肌+細部]";
                case TexZeroMode.BlockDctShader:
                    return plan != null && plan.DctPreset == TexZeroDctPreset.Dct512_1bpp
                        ? "[GPU-JPEG 512px 1bpp・滑らか高精細]"
                        : "[GPU-JPEG 256px 2bpp・肌/グラデ最適]";
                default:
                    return "[Auto]";
            }
        }

        private void DrawPreviewPanel()
        {
            EditorGUILayout.BeginVertical("box");
            EditorGUILayout.LabelField($"2D Texture Comparison: {(_previewMaterial != null ? _previewMaterial.name : "")}", EditorStyles.boldLabel);
            EditorGUILayout.LabelField(_previewStats ?? string.Empty, EditorStyles.miniLabel);
            Rect r = GUILayoutUtility.GetRect(260, 148);
            float size = Mathf.Min(140f, (r.width - 16f) * 0.5f);
            GUI.DrawTexture(new Rect(r.x, r.y, size, size), _previewOrigTex, ScaleMode.ScaleToFit);
            GUI.DrawTexture(new Rect(r.x + size + 12f, r.y, size, size), _previewDecodedTex, ScaleMode.ScaleToFit);
            EditorGUILayout.EndVertical();
        }

        private void GeneratePreview(TexZeroAvatarOptimizer optimizer, MaterialScanRow row, TexZeroMaterialBakePlan plan)
        {
            if (row.MainTex == null) return;
            TexZeroMode mode = plan != null ? plan.EffectiveMainMode : optimizer.DefaultMainTexMode;
            int readSize = (mode == TexZeroMode.AdaptiveVqBc1_1024 || mode == TexZeroMode.AdaptiveDct_1024 || mode == TexZeroMode.YCoCgResidual1024) ? 512
                         : (mode == TexZeroMode.VqBc1Shader || mode == TexZeroMode.BlockBC1Shader || mode == TexZeroMode.BlockDctShader) ? 256
                         : 128;
            RgbaImage img = TexZeroTextureReader.ReadRgbaImage(row.MainTex, readSize);
            if (img == null) return;

            TexZeroPresetSettings preset = TexZeroPresetSettings.ForPreset(optimizer.QualityPreset);
            RgbaImage decoded;
            double encodeMs = 0;
            string extra = "";

            switch (mode)
            {
                case TexZeroMode.SolidColor:
                {
                    SolidColorResult s = SolidColorEncoder.Encode(img);
                    decoded = SolidColorEncoder.Decode(s, img.Width, img.Height);
                    break;
                }
                case TexZeroMode.Parametric2DGS:
                {
                    Gaussian2DResult g = Gaussian2DEncoder.Encode(img, preset.GaussianCount, preset.GaussianRefineSteps);
                    decoded = Gaussian2DEncoder.Decode(g, img.Width, img.Height);
                    encodeMs = g.EncodeTimeMs;
                    break;
                }
                case TexZeroMode.TinyNeuralMLP:
                {
                    TinyNeuralMlpResult m = TinyNeuralMlpEncoder.Encode(img, preset.MlpTrainingResolution, preset.MlpEpochs, preset.MlpMaxTimeMs, true);
                    decoded = TinyNeuralMlpEncoder.Decode(m, img.Width, img.Height);
                    encodeMs = m.EncodeTimeMs;
                    break;
                }
                case TexZeroMode.PackedPaletteShader:
                {
                    PackedPaletteResult p = PackedPaletteEncoder.Encode(img, preset.PaletteResolution, preset.PaletteColors, preset.PaletteMaxConstantBytes);
                    decoded = PackedPaletteEncoder.Decode(p, img.Width, img.Height, true);
                    encodeMs = p.EncodeTimeMs;
                    break;
                }
                case TexZeroMode.BlockBC1Shader:
                {
                    BlockBC1Result b = BlockBC1Encoder.Encode(img, preset.BlockBc1Resolution, preset.ShaderMaxConstantBytes);
                    decoded = BlockBC1Encoder.Decode(b, img.Width, img.Height, plan == null || plan.BlockFilter != TexZeroBlockFilter.Point1Sample);
                    encodeMs = b.EncodeTimeMs;
                    break;
                }
                case TexZeroMode.VqBc1Shader:
                {
                    VqBc1Result v = VqBc1Encoder.Encode(img, Math.Min(256, preset.VqBc1Resolution), Math.Min(1024, preset.VqBc1DictSize), preset.ShaderMaxConstantBytes);
                    decoded = VqBc1Encoder.Decode(v, img.Width, img.Height, plan == null || plan.BlockFilter != TexZeroBlockFilter.Point1Sample);
                    encodeMs = v.EncodeTimeMs;
                    break;
                }
                case TexZeroMode.AdaptiveVqBc1_1024:
                {
                    AdaptiveVqBc1Result avq = AdaptiveVqBc1Encoder.Encode(img, preset.AdaptiveVqDictSize, preset.ShaderMaxConstantBytes);
                    decoded = AdaptiveVqBc1Encoder.Decode(avq, img.Width, img.Height, plan == null || plan.BlockFilter != TexZeroBlockFilter.Point1Sample);
                    encodeMs = avq.EncodeTimeMs;
                    extra = " | " + avq.BuildLevelSummary();
                    break;
                }
                case TexZeroMode.YCoCgResidual1024:
                {
                    YCoCgResidualResult res = YCoCgResidualEncoder.Encode(
                        img, preset.ResidualBaseResolution, preset.ResidualShapeDictSize, preset.ResidualGainDictSize, preset.ShaderMaxConstantBytes);
                    decoded = YCoCgResidualEncoder.Decode(res, img.Width, img.Height, plan == null || plan.BlockFilter != TexZeroBlockFilter.Point1Sample);
                    encodeMs = res.EncodeTimeMs;
                    extra = " | " + res.BuildLevelSummary();
                    break;
                }
                case TexZeroMode.AdaptiveDct_1024:
                {
                    AdaptiveDctResult adct = AdaptiveDctEncoder.Encode(img, preset.ShaderMaxConstantBytes);
                    decoded = AdaptiveDctEncoder.Decode(adct, img.Width, img.Height, plan == null || plan.BlockFilter != TexZeroBlockFilter.Point1Sample);
                    encodeMs = adct.EncodeTimeMs;
                    extra = " | " + adct.BuildLevelSummary();
                    break;
                }
                case TexZeroMode.BlockDctShader:
                {
                    TexZeroDctPreset dctPreset = plan != null ? plan.DctPreset : optimizer.DefaultDctPreset;
                    BlockDctResult d = BlockDctEncoder.Encode(img, dctPreset, preset.ShaderMaxConstantBytes);
                    decoded = BlockDctEncoder.Decode(d, img.Width, img.Height, plan == null || plan.BlockFilter != TexZeroBlockFilter.Point1Sample);
                    encodeMs = d.EncodeTimeMs;
                    break;
                }
                case TexZeroMode.VertexColorBake:
                {
                    MeshGeometryData quad = ProceduralTextureFactory.CreateSubdividedQuadMesh(16);
                    VertexColorBakeResult v = VertexColorBaker.Bake(quad, img, 0, preset.VertexMaxAddedTriangles, preset.VertexColorErrorThreshold);
                    decoded = VertexColorBaker.RasterizeUvColorMap(v.BakedMesh, img.Width, img.Height, 0);
                    encodeMs = v.EncodeTimeMs;
                    break;
                }
                default:
                    decoded = img;
                    break;
            }

            QualityMetrics qm = ImageMetrics.Compute(img, decoded);
            ClearPreviewTextures();
            _previewMaterial = row.Material;
            _previewOrigTex = TexZeroTextureReader.ToUnityTexture(img, "Original");
            _previewDecodedTex = TexZeroTextureReader.ToUnityTexture(decoded, "Decoded");
            _previewStats = $"Mode: {mode} | PSNR: {qm.PsnrRgbDb:F2} dB | SSIM: {qm.Ssim:F4} | Encode: {encodeMs:F1} ms{extra}";
            Repaint();
        }

        private void ScanAvatar(TexZeroAvatarOptimizer optimizer)
        {
            _rows.Clear();
            _scanned = true;
            if (optimizer == null) return;

            _lastGuardScan = TexZeroAnimationGuard.ScanAvatar(optimizer.gameObject);
            Renderer[] renderers = optimizer.GetComponentsInChildren<Renderer>(true);
            var materialUsers = new Dictionary<Material, List<(Renderer, int)>>();
            var ordered = new List<Material>();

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
                        ordered.Add(m);
                    }
                    list.Add((renderers[r], sm));
                }
            }

            for (int i = 0; i < ordered.Count; i++)
            {
                Material m = ordered[i];
                Texture2D mainTex = m.HasProperty("_MainTex") ? m.GetTexture("_MainTex") as Texture2D : null;
                TexZeroMaterialRule rule = optimizer.FindRuleForMaterial(m);
                TexZeroMaterialGuardInfo guard = _lastGuardScan.GetGuardForMaterial(m);
                TexZeroMaterialBakePlan plan = TexZeroMaterialConverter.BuildBakePlan(m, optimizer, rule, materialUsers[m], guard);

                _rows.Add(new MaterialScanRow
                {
                    Material = m,
                    MainTex = mainTex,
                    OriginalBytes = TexZeroMaterialConverter.MeasureMaterialTextureBytes(m),
                    Plan = plan,
                    Guard = guard,
                    Users = materialUsers[m]
                });
            }
        }
    }
}
