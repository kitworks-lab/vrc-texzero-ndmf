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
            TexZeroMode.AutoHybridDataTex,
            TexZeroMode.HybridFaceTex2D_DataTexRest,
            TexZeroMode.YCoCgResidualDataTex,
            TexZeroMode.AdaptiveVqBc1DataTex,
            TexZeroMode.AutoHybridZeroTex,
            TexZeroMode.HybridFaceTex2D_ZeroRest,
            TexZeroMode.KeepTexture,
            TexZeroMode.Tex2DCrispEdge,
            TexZeroMode.SolidColor,
            TexZeroMode.EdgeSplitSmoothFixed,
            TexZeroMode.EdgeSplitSmoothBaked,
            TexZeroMode.Parametric2DGS,
            TexZeroMode.TiledGaussian2DBaked,
            TexZeroMode.DiffusionCurvesFixed,
            TexZeroMode.DiffusionCurvesBaked,
            TexZeroMode.YCoCgResidual1024,
            TexZeroMode.AdaptiveVqBc1_1024,
            TexZeroMode.AdaptiveDct_1024,
            TexZeroMode.VqBc1Shader,
            TexZeroMode.BlockBC1Shader,
            TexZeroMode.BlockDctShader,
            TexZeroMode.PackedPaletteShader,
            TexZeroMode.TinyNeuralMLP,
            TexZeroMode.VertexColorBake
        };

        private static readonly string[] AllModeLabels =
        {
            "Auto (自動最適)",
            "AutoHybridDataTex [0-Bake・極小DataTex共有シェーダー・FXC数秒]",
            "HybridFaceTex2D_DataTexRest [0-Bake完結・顔Tex2D + 他DataTex]",
            "YCoCgResidualDataTex [0-Bake・極小DataTex 2階層残差]",
            "AdaptiveVqBc1DataTex [0-Bake・極小DataTex D4 AVQ]",
            "AutoHybridZeroTex [0.00MB・肌=YCoCgRes / 高周波=AVQ 自動選択]",
            "HybridFaceTex2D_ZeroRest [顔のみTex2D CrispEdge + 他0MB ZeroTex]",
            "KeepTexture (元テクスチャ維持)",
            "Tex2D + CrispEdge [事前ベイクなし・通常Tex2Dクッキリ化]",
            "SolidColor [事前ベイクなし・0KB]",
            "①-a EdgeSplitSmooth [事前ベイクなし・1KB即時]",
            "①-b EdgeSplitSmooth [事前ベイクあり・60KB高精細]",
            "②-a Parametric2DGS [事前ベイクなし・1KB即時]",
            "②-b TiledGaussian2D [事前ベイクあり・60KB高精細]",
            "③-a DiffusionCurves [事前ベイクなし・1KB即時]",
            "③-b DiffusionCurves [事前ベイクあり・60KB高精細]",
            "YCoCgResidual1024 [事前ベイクあり・60KB]",
            "AdaptiveVqBc1_1024 [事前ベイクあり・60KB]",
            "AdaptiveDct_1024 [事前ベイクあり・60KB]",
            "VqBc1Shader [事前ベイクあり・512px]",
            "BlockBC1Shader [事前ベイクあり・256px]",
            "BlockDctShader [事前ベイクあり・GPU-JPEG]",
            "PackedPaletteShader [事前ベイクあり・パレット]",
            "TinyNeuralMLP [事前ベイクなし・1KB]",
            "VertexColorBake [事前ベイクなし・頂点カラー]"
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
        private readonly List<TexZeroSkippedMaterialEntry> _skippedRows = new List<TexZeroSkippedMaterialEntry>();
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

            EditorGUILayout.LabelField("TexZero NDMF Phase 20 — ランタイムGPU最適化 (Core/Full自動分離+遠景LOD) + GPU Compute + 極小 DataTexture (0-Bake・2048px L3)", EditorStyles.boldLabel);

            DrawQuickPresetBar(optimizer);
            EditorGUILayout.Space(4);
            DrawPhase14DataTexBar(optimizer);
            EditorGUILayout.Space(4);
            DrawPhase12HybridBar(optimizer);
            EditorGUILayout.Space(4);
            DrawPhase9HighResBar(optimizer);
            EditorGUILayout.Space(4);
            DrawPhase10GpuPerfBar(optimizer);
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

            EditorGUILayout.Space(4);
            EditorGUILayout.LabelField("Phase 9: 高解像度表現パイプライン (+0.00 MB VRAM)", EditorStyles.boldLabel);
            EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(TexZeroAvatarOptimizer.SuperResMode)), new GUIContent("①②⑤ Super-Res Mode"));
            if (optimizer.SuperResMode != TexZeroSuperResMode.Off)
            {
                EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(TexZeroAvatarOptimizer.SuperResStrength)), new GUIContent("  Super-Res Strength (0.0 - 1.0)"));
            }
            EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(TexZeroAvatarOptimizer.MicroNormalStrength)), new GUIContent("③ Micro-Normal Strength (0.0 - 1.0)"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(TexZeroAvatarOptimizer.ProceduralDetailMode)), new GUIContent("④ Procedural Micro-Detail (Auto Protects Face/Skin)"));
            if (optimizer.ProceduralDetailMode != TexZeroProceduralDetailMode.Off)
            {
                EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(TexZeroAvatarOptimizer.ProceduralDetailStrength)), new GUIContent("  Procedural Detail Strength (0.0 - 1.0)"));
            }

            EditorGUILayout.Space(4);
            EditorGUILayout.LabelField("Phase 10/11: GPU 高速化近似 ＆ 明確な色の境界クッキリ化 (v1 / v2) ＆ Tex2D 単体 CrispEdge", EditorStyles.boldLabel);
            EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(TexZeroAvatarOptimizer.GpuPerfTier)), new GUIContent("GPU Perf Tier (QualityFull / Fast5 / UltraQuad)"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(TexZeroAvatarOptimizer.ProceduralDetailFastApprox)), new GUIContent("④ Parabolic Wave Fast Approx (0 sin/cos)"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(TexZeroAvatarOptimizer.EnableCrispColorBoundary)), new GUIContent("⑥ CrispColorBoundary (色境界クッキリ・0追加フェッチ)"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(TexZeroAvatarOptimizer.CrispBoundaryVersion)), new GUIContent("  Crisp Algorithm (v1 AxisDiag / v2 DualDiag+Lineart)"));
            if (optimizer.EnableCrispColorBoundary || optimizer.DefaultMainTexMode == TexZeroMode.Tex2DCrispEdge || optimizer.DefaultMainTexMode == TexZeroMode.HybridFaceTex2D_ZeroRest)
            {
                EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(TexZeroAvatarOptimizer.CrispEdgeStrength)), new GUIContent("  Crisp Boundary Strength (0.0 - 1.0)"));
                EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(TexZeroAvatarOptimizer.CrispEdgeThreshold)), new GUIContent("  Crisp Color-Diff Threshold (肌保護: 0.02 - 0.50)"));
            }
            EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(TexZeroAvatarOptimizer.DefaultTex2DCrispTargetRes)), new GUIContent("Tex2D CrispEdge Target Res (Keep / 1024 / 512 / 256)"));

            EditorGUILayout.Space(4);
            EditorGUILayout.LabelField("Phase 12: 部位別最適ハイブリッド自動選択 (画像統計量ベース + 手動上書き可)", EditorStyles.boldLabel);
            EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(TexZeroAvatarOptimizer.HybridFocalTex2DMaterial)), new GUIContent("Focal Face Material (空=自動判定)"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(TexZeroAvatarOptimizer.HybridFocalTex2DResolution)), new GUIContent("Focal Face Target Res (512 / 1024)"));

            EditorGUILayout.Space(4);
            EditorGUILayout.LabelField("Phase 14/17/20: 極小 DataTexture モード (事前ベイク不要・共有固定シェーダー・Native 2048px L3・ランタイムGPU最適化)", EditorStyles.boldLabel);
            EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(TexZeroAvatarOptimizer.DataTexBudget)), new GUIContent("DataTexture Budget (60 / 128 / 256 / 512KB)"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(TexZeroAvatarOptimizer.DataTexMaxSourceResolution)), new GUIContent("Max Source Resolution (1024px / Native 2048px L3)"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(TexZeroAvatarOptimizer.EncodingBackend)), new GUIContent("Encoding Backend (Auto / GPU Compute / CPU)"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(TexZeroAvatarOptimizer.RuntimeLodOptimization)), new GUIContent("Runtime LOD Optimization (Core Split + Far Mip LOD)"));

            EditorGUILayout.Space(4);
            EditorGUILayout.LabelField("Phase 13: Quest / Android & iOS モバイル安全ポリシー", EditorStyles.boldLabel);
            EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(TexZeroAvatarOptimizer.MobileBuildPolicy)), new GUIContent("Mobile Build Policy (Quest/Android/iOS)"));
            if (optimizer.MobileBuildPolicy == TexZeroMobileBuildPolicy.DownscaleTexturesOnlyOnMobile)
            {
                EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(TexZeroAvatarOptimizer.MobileDownscaleMaxSize)), new GUIContent("  Mobile Texture Max Size (Shader Unchanged)"));
            }
            if (TexZeroPlugin.ClassifyBuildTarget(TexZeroPlugin.ResolveEffectiveBuildTarget()) != TexZeroTargetPlatformKind.DesktopPC)
            {
                EditorGUILayout.HelpBox(
                    optimizer.MobileBuildPolicy == TexZeroMobileBuildPolicy.SkipOnMobile
                        ? "現在の BuildTarget はモバイル (Quest/Android/iOS) です。SkipOnMobile により PC 専用 SM 5.0 変換は自動スキップされ、元のモバイルシェーダーが 100% 維持されます。"
                        : $"現在の BuildTarget はモバイル (Quest/Android/iOS) です。DownscaleTexturesOnlyOnMobile により元シェーダー無変更のままテクスチャのみ <= {(int)optimizer.MobileDownscaleMaxSize}px へ安全縮小します。",
                    MessageType.Info);
            }
            EditorGUILayout.Space(2);
            EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(TexZeroAvatarOptimizer.EnableImportanceUvRepack)), new GUIContent("Importance UV Repack (0 GPU Cost)"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(TexZeroAvatarOptimizer.UvRepackChannelMode)), new GUIContent("UV Repack Channel (Auto UV0 / UV3)"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(TexZeroAvatarOptimizer.FastForwardAdd)), new GUIContent("Fast ForwardAdd Filter (Lightweight Point Lights)"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(TexZeroAvatarOptimizer.DefaultDctPreset)));
            EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(TexZeroAvatarOptimizer.RespectAnimatorGuards)));
            EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(TexZeroAvatarOptimizer.ProtectUnsupportedLilToonFeatures)), new GUIContent("Auto-Protect Unsupported lilToon Features (Parallax/Anisotropy/DistanceFade/etc.)"));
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
            DrawSkippedMaterialsSection();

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

        private void DrawPhase14DataTexBar(TexZeroAvatarOptimizer optimizer)
        {
            EditorGUILayout.BeginVertical("box");
            EditorGUILayout.LabelField("Phase 14/17 極小 DataTexture プリセット (事前ベイク不要・共有固定シェーダー・Native 2048px L3)", EditorStyles.miniBoldLabel);
            EditorGUILayout.BeginHorizontal();
            if (DrawPresetButton("DataTex 60KB", optimizer.DefaultMainTexMode == TexZeroMode.AutoHybridDataTex && optimizer.DataTexBudget == TexZeroDataTexBudget.Budget60KB))
                ApplyPhase14DataTexPreset(optimizer, TexZeroMode.AutoHybridDataTex, TexZeroDataTexBudget.Budget60KB, TexZeroMaxSourceResolution.Max1024);
            if (DrawPresetButton("DataTex 128KB", optimizer.DefaultMainTexMode == TexZeroMode.AutoHybridDataTex && optimizer.DataTexBudget == TexZeroDataTexBudget.Budget128KB))
                ApplyPhase14DataTexPreset(optimizer, TexZeroMode.AutoHybridDataTex, TexZeroDataTexBudget.Budget128KB, TexZeroMaxSourceResolution.Max1024);
            if (DrawPresetButton("DataTex 256KB (1024)", optimizer.DefaultMainTexMode == TexZeroMode.AutoHybridDataTex && optimizer.DataTexBudget == TexZeroDataTexBudget.Budget256KB && optimizer.DataTexMaxSourceResolution == TexZeroMaxSourceResolution.Max1024))
                ApplyPhase14DataTexPreset(optimizer, TexZeroMode.AutoHybridDataTex, TexZeroDataTexBudget.Budget256KB, TexZeroMaxSourceResolution.Max1024);
            EditorGUILayout.EndHorizontal();
            EditorGUILayout.BeginHorizontal();
            if (DrawPresetButton("DataTex 256KB (2048 L3)", optimizer.DefaultMainTexMode == TexZeroMode.AutoHybridDataTex && optimizer.DataTexBudget == TexZeroDataTexBudget.Budget256KB && optimizer.DataTexMaxSourceResolution == TexZeroMaxSourceResolution.Max2048))
                ApplyPhase14DataTexPreset(optimizer, TexZeroMode.AutoHybridDataTex, TexZeroDataTexBudget.Budget256KB, TexZeroMaxSourceResolution.Max2048);
            if (DrawPresetButton("DataTex 512KB (2048 L3)", optimizer.DefaultMainTexMode == TexZeroMode.AutoHybridDataTex && optimizer.DataTexBudget == TexZeroDataTexBudget.Budget512KB && optimizer.DataTexMaxSourceResolution == TexZeroMaxSourceResolution.Max2048))
                ApplyPhase14DataTexPreset(optimizer, TexZeroMode.AutoHybridDataTex, TexZeroDataTexBudget.Budget512KB, TexZeroMaxSourceResolution.Max2048);
            if (DrawPresetButton("Face512 + DataTex128", optimizer.DefaultMainTexMode == TexZeroMode.HybridFaceTex2D_DataTexRest && optimizer.DataTexBudget == TexZeroDataTexBudget.Budget128KB))
                ApplyPhase14DataTexPreset(optimizer, TexZeroMode.HybridFaceTex2D_DataTexRest, TexZeroDataTexBudget.Budget128KB, TexZeroMaxSourceResolution.Max1024);
            EditorGUILayout.EndHorizontal();
            EditorGUILayout.EndVertical();
        }

        private void ApplyPhase14DataTexPreset(
            TexZeroAvatarOptimizer optimizer,
            TexZeroMode mode,
            TexZeroDataTexBudget budget,
            TexZeroMaxSourceResolution maxSourceRes = TexZeroMaxSourceResolution.Max1024)
        {
            Undo.RecordObject(optimizer, "Apply Phase 14/17 DataTexture Preset");
            optimizer.ApplyProfileDefaultsToCustomFields(TexZeroOptimizationProfile.ExtremeZeroTex);
            optimizer.DefaultMainTexMode = mode;
            optimizer.DataTexBudget = budget;
            optimizer.DataTexMaxSourceResolution = maxSourceRes;
            optimizer.RuntimeLodOptimization = true;
            optimizer.HybridFocalTex2DResolution = TexZeroTex2DTargetResolution.Max512;
            optimizer.DefaultBlockFilter = TexZeroBlockFilter.EdgeAdaptiveAA;
            optimizer.EnableImportanceUvRepack = true;
            optimizer.UvRepackChannelMode = TexZeroUvRepackChannelMode.AutoOverwriteUv0WhenNoTextures;
            optimizer.GpuPerfTier = TexZeroGpuPerfTier.UltraFastQuad;
            optimizer.EnableCrispColorBoundary = true;
            optimizer.CrispBoundaryVersion = TexZeroCrispBoundaryVersion.V2_DualDiagLineart;
            optimizer.CrispEdgeStrength = 0.85f;
            optimizer.CrispEdgeThreshold = 0.12f;
            optimizer.ProceduralDetailFastApprox = true;
            for (int i = 0; i < _rows.Count; i++)
            {
                TexZeroMaterialRule rule = optimizer.GetOrCreateRule(_rows[i].Material);
                rule.MainTexMode = mode;
                rule.OverrideDataTexBudget = false;
                rule.DataTexBudget = budget;
                rule.OverrideDataTexMaxSourceResolution = false;
                rule.DataTexMaxSourceResolution = maxSourceRes;
                rule.OverrideGpuPerfTier = false;
                rule.OverrideCrispColorBoundary = false;
                rule.OverrideTex2DTargetResolution = false;
            }
            EditorUtility.SetDirty(optimizer);
            ScanAvatar(optimizer);
            SceneView.RepaintAll();
        }

        private void DrawPhase12HybridBar(TexZeroAvatarOptimizer optimizer)
        {
            EditorGUILayout.BeginVertical("box");
            EditorGUILayout.LabelField("Phase 12 部位別最適ハイブリッド & Tex2D 強化プリセット", EditorStyles.miniBoldLabel);
            EditorGUILayout.BeginHorizontal();
            if (DrawPresetButton("AutoHybrid ZeroTex (0.00 MB)", optimizer.DefaultMainTexMode == TexZeroMode.AutoHybridZeroTex))
                ApplyPhase12HybridPreset(optimizer, TexZeroMode.AutoHybridZeroTex, TexZeroTex2DTargetResolution.Max512);
            if (DrawPresetButton("Hybrid Face 512 + ZeroRest", optimizer.DefaultMainTexMode == TexZeroMode.HybridFaceTex2D_ZeroRest && optimizer.HybridFocalTex2DResolution == TexZeroTex2DTargetResolution.Max512))
                ApplyPhase12HybridPreset(optimizer, TexZeroMode.HybridFaceTex2D_ZeroRest, TexZeroTex2DTargetResolution.Max512);
            if (DrawPresetButton("Hybrid Face 1024 + ZeroRest", optimizer.DefaultMainTexMode == TexZeroMode.HybridFaceTex2D_ZeroRest && optimizer.HybridFocalTex2DResolution == TexZeroTex2DTargetResolution.Max1024))
                ApplyPhase12HybridPreset(optimizer, TexZeroMode.HybridFaceTex2D_ZeroRest, TexZeroTex2DTargetResolution.Max1024);
            EditorGUILayout.EndHorizontal();
            EditorGUILayout.EndVertical();
        }

        private void ApplyPhase12HybridPreset(TexZeroAvatarOptimizer optimizer, TexZeroMode hybridMode, TexZeroTex2DTargetResolution focalRes)
        {
            Undo.RecordObject(optimizer, "Apply Phase 12 Hybrid Preset");
            optimizer.ApplyProfileDefaultsToCustomFields(TexZeroOptimizationProfile.ExtremeZeroTex);
            optimizer.DefaultMainTexMode = hybridMode;
            optimizer.HybridFocalTex2DResolution = focalRes;
            optimizer.GpuPerfTier = TexZeroGpuPerfTier.UltraFastQuad;
            optimizer.EnableCrispColorBoundary = true;
            optimizer.CrispBoundaryVersion = TexZeroCrispBoundaryVersion.V2_DualDiagLineart;
            optimizer.CrispEdgeStrength = 0.85f;
            optimizer.CrispEdgeThreshold = 0.12f;
            optimizer.ProceduralDetailFastApprox = true;
            for (int i = 0; i < _rows.Count; i++)
            {
                TexZeroMaterialRule rule = optimizer.GetOrCreateRule(_rows[i].Material);
                rule.MainTexMode = hybridMode;
                rule.OverrideGpuPerfTier = false;
                rule.OverrideCrispColorBoundary = false;
                rule.OverrideTex2DTargetResolution = false;
            }
            EditorUtility.SetDirty(optimizer);
            ScanAvatar(optimizer);
            SceneView.RepaintAll();
        }

        private void DrawPhase9HighResBar(TexZeroAvatarOptimizer optimizer)
        {
            EditorGUILayout.BeginVertical("box");
            EditorGUILayout.LabelField("Phase 9 高解像度表現プリセット (+0.00 MB VRAM・事前ベイク後に即時反映)", EditorStyles.miniBoldLabel);
            EditorGUILayout.BeginHorizontal();
            bool isOff = optimizer.SuperResMode == TexZeroSuperResMode.Off && optimizer.MicroNormalStrength <= 0.001f && optimizer.ProceduralDetailMode == TexZeroProceduralDetailMode.Off;
            bool isA4kMn = optimizer.SuperResMode == TexZeroSuperResMode.Anime4kEdgeAndRcas && optimizer.MicroNormalStrength > 0.001f && optimizer.ProceduralDetailMode == TexZeroProceduralDetailMode.Off;
            bool isFull = optimizer.SuperResMode == TexZeroSuperResMode.Anime4kEdgeAndRcas && optimizer.MicroNormalStrength > 0.001f && optimizer.ProceduralDetailMode == TexZeroProceduralDetailMode.AutoByMaterial;
            bool isSrCnn = optimizer.SuperResMode == TexZeroSuperResMode.TinySrCnn;

            if (DrawPresetButton("SR OFF", isOff))
            {
                ApplyPhase9Preset(optimizer, TexZeroSuperResMode.Off, 0.65f, 0.0f, TexZeroProceduralDetailMode.Off, 0.45f);
            }
            if (DrawPresetButton("①+②+③ Anime4K+RCAS+法線", isA4kMn))
            {
                ApplyPhase9Preset(optimizer, TexZeroSuperResMode.Anime4kEdgeAndRcas, 0.65f, 0.35f, TexZeroProceduralDetailMode.Off, 0.45f);
            }
            if (DrawPresetButton("①〜④ +微細質感(Auto保護)", isFull))
            {
                ApplyPhase9Preset(optimizer, TexZeroSuperResMode.Anime4kEdgeAndRcas, 0.65f, 0.35f, TexZeroProceduralDetailMode.AutoByMaterial, 0.45f);
            }
            if (DrawPresetButton("⑤+③ Tiny SR-CNN (2048px教師)", isSrCnn))
            {
                ApplyPhase9Preset(optimizer, TexZeroSuperResMode.TinySrCnn, 0.85f, 0.35f, TexZeroProceduralDetailMode.Off, 0.45f);
            }
            EditorGUILayout.EndHorizontal();
            EditorGUILayout.EndVertical();
        }

        private void ApplyPhase9Preset(
            TexZeroAvatarOptimizer optimizer,
            TexZeroSuperResMode srMode,
            float srStr,
            float mnStr,
            TexZeroProceduralDetailMode pdMode,
            float pdStr)
        {
            Undo.RecordObject(optimizer, "Apply Phase 9 High-Res Preset");
            optimizer.SuperResMode = srMode;
            optimizer.SuperResStrength = srStr;
            optimizer.MicroNormalStrength = mnStr;
            optimizer.ProceduralDetailMode = pdMode;
            optimizer.ProceduralDetailStrength = pdStr;
            for (int i = 0; i < _rows.Count; i++)
            {
                TexZeroMaterialRule r = optimizer.FindRuleForMaterial(_rows[i].Material);
                if (r != null)
                {
                    r.OverrideSuperRes = false;
                    r.OverrideMicroNormal = false;
                    r.OverrideProceduralDetail = false;
                }
            }
            EditorUtility.SetDirty(optimizer);
            ScanAvatar(optimizer);
            SceneView.RepaintAll();
        }

        private void DrawPhase10GpuPerfBar(TexZeroAvatarOptimizer optimizer)
        {
            EditorGUILayout.BeginVertical("box");
            EditorGUILayout.LabelField("Phase 10/11 GPU 高速化ティア ＆ CrispBoundary (v1/v2) ＆ Tex2D 単体 CrispEdge ワンクリック切替", EditorStyles.miniBoldLabel);
            EditorGUILayout.BeginHorizontal();
            if (DrawPresetButton("QualityFull", optimizer.GpuPerfTier == TexZeroGpuPerfTier.QualityFull))
                ApplyPhase10GpuTier(optimizer, TexZeroGpuPerfTier.QualityFull, optimizer.EnableCrispColorBoundary, optimizer.CrispBoundaryVersion);
            if (DrawPresetButton("BalancedFast5", optimizer.GpuPerfTier == TexZeroGpuPerfTier.BalancedFast5))
                ApplyPhase10GpuTier(optimizer, TexZeroGpuPerfTier.BalancedFast5, optimizer.EnableCrispColorBoundary, optimizer.CrispBoundaryVersion);
            if (DrawPresetButton("UltraFastQuad", optimizer.GpuPerfTier == TexZeroGpuPerfTier.UltraFastQuad && !optimizer.EnableCrispColorBoundary))
                ApplyPhase10GpuTier(optimizer, TexZeroGpuPerfTier.UltraFastQuad, false, optimizer.CrispBoundaryVersion);
            if (DrawPresetButton(optimizer.EnableCrispColorBoundary ? "Crisp: ON" : "Crisp: OFF", optimizer.EnableCrispColorBoundary))
                ApplyPhase10GpuTier(optimizer, optimizer.GpuPerfTier, !optimizer.EnableCrispColorBoundary, optimizer.CrispBoundaryVersion);
            if (DrawPresetButton("v1 AxisDiag", optimizer.CrispBoundaryVersion == TexZeroCrispBoundaryVersion.V1_AxisDiag))
                ApplyPhase10GpuTier(optimizer, optimizer.GpuPerfTier, true, TexZeroCrispBoundaryVersion.V1_AxisDiag);
            if (DrawPresetButton("v2 DualDiag+Lineart", optimizer.CrispBoundaryVersion == TexZeroCrispBoundaryVersion.V2_DualDiagLineart))
                ApplyPhase10GpuTier(optimizer, optimizer.GpuPerfTier, true, TexZeroCrispBoundaryVersion.V2_DualDiagLineart);
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.BeginHorizontal();
            if (DrawPresetButton("Tex2D 512 + Crisp v2 (0-Bake)", optimizer.DefaultMainTexMode == TexZeroMode.Tex2DCrispEdge && optimizer.DefaultTex2DCrispTargetRes == TexZeroTex2DTargetResolution.Max512 && optimizer.SuperResMode == TexZeroSuperResMode.Off && optimizer.MicroNormalStrength <= 0.001f))
                ApplyTex2DCrispPreset(optimizer, TexZeroTex2DTargetResolution.Max512, TexZeroCrispBoundaryVersion.V2_DualDiagLineart, enableEnhanced: false);
            if (DrawPresetButton("Tex2D 512 + Crisp v2 + RCAS/MN/PD", optimizer.DefaultMainTexMode == TexZeroMode.Tex2DCrispEdge && optimizer.DefaultTex2DCrispTargetRes == TexZeroTex2DTargetResolution.Max512 && optimizer.SuperResMode != TexZeroSuperResMode.Off))
                ApplyTex2DCrispPreset(optimizer, TexZeroTex2DTargetResolution.Max512, TexZeroCrispBoundaryVersion.V2_DualDiagLineart, enableEnhanced: true);
            if (DrawPresetButton("Tex2D 1024 + Crisp v2", optimizer.DefaultMainTexMode == TexZeroMode.Tex2DCrispEdge && optimizer.DefaultTex2DCrispTargetRes == TexZeroTex2DTargetResolution.Max1024))
                ApplyTex2DCrispPreset(optimizer, TexZeroTex2DTargetResolution.Max1024, TexZeroCrispBoundaryVersion.V2_DualDiagLineart, enableEnhanced: false);
            if (DrawPresetButton("Tex2D 256 + Crisp v2", optimizer.DefaultMainTexMode == TexZeroMode.Tex2DCrispEdge && optimizer.DefaultTex2DCrispTargetRes == TexZeroTex2DTargetResolution.Max256))
                ApplyTex2DCrispPreset(optimizer, TexZeroTex2DTargetResolution.Max256, TexZeroCrispBoundaryVersion.V2_DualDiagLineart, enableEnhanced: false);
            if (DrawPresetButton("Tex2D Keep + Crisp v2", optimizer.DefaultMainTexMode == TexZeroMode.Tex2DCrispEdge && optimizer.DefaultTex2DCrispTargetRes == TexZeroTex2DTargetResolution.KeepOriginal))
                ApplyTex2DCrispPreset(optimizer, TexZeroTex2DTargetResolution.KeepOriginal, TexZeroCrispBoundaryVersion.V2_DualDiagLineart, enableEnhanced: false);
            EditorGUILayout.EndHorizontal();
            EditorGUILayout.EndVertical();
        }

        private void ApplyTex2DCrispPreset(
            TexZeroAvatarOptimizer optimizer,
            TexZeroTex2DTargetResolution targetRes,
            TexZeroCrispBoundaryVersion ver,
            bool enableEnhanced = false)
        {
            Undo.RecordObject(optimizer, "Apply Tex2DCrispEdge Preset");
            optimizer.DefaultMainTexMode = TexZeroMode.Tex2DCrispEdge;
            optimizer.DefaultTex2DCrispTargetRes = targetRes;
            optimizer.EnableCrispColorBoundary = true;
            optimizer.CrispBoundaryVersion = ver;
            optimizer.SuperResMode = enableEnhanced ? TexZeroSuperResMode.RcasOnly : TexZeroSuperResMode.Off;
            optimizer.SuperResStrength = enableEnhanced ? 0.45f : 0.65f;
            optimizer.MicroNormalStrength = enableEnhanced ? 0.30f : 0.0f;
            optimizer.ProceduralDetailMode = enableEnhanced ? TexZeroProceduralDetailMode.AutoByMaterial : TexZeroProceduralDetailMode.Off;
            optimizer.ProceduralDetailStrength = enableEnhanced ? 0.40f : 0.45f;
            for (int i = 0; i < _rows.Count; i++)
            {
                TexZeroMaterialRule rule = optimizer.GetOrCreateRule(_rows[i].Material);
                rule.MainTexMode = TexZeroMode.Tex2DCrispEdge;
                rule.OverrideTex2DTargetResolution = false;
                rule.Tex2DTargetResolution = targetRes;
                rule.OverrideCrispColorBoundary = false;
                rule.EnableCrispColorBoundary = true;
                rule.CrispBoundaryVersion = ver;
                rule.OverrideSuperRes = false;
                rule.OverrideMicroNormal = false;
                rule.OverrideProceduralDetail = false;
            }
            EditorUtility.SetDirty(optimizer);
            ScanAvatar(optimizer);
            SceneView.RepaintAll();
        }

        private void ApplyPhase10GpuTier(TexZeroAvatarOptimizer optimizer, TexZeroGpuPerfTier tier, bool enableCrisp, TexZeroCrispBoundaryVersion ver)
        {
            Undo.RecordObject(optimizer, "Apply Phase 10/11 GPU Perf Tier");
            optimizer.GpuPerfTier = tier;
            optimizer.ProceduralDetailFastApprox = true;
            optimizer.EnableCrispColorBoundary = enableCrisp;
            optimizer.CrispBoundaryVersion = ver;
            for (int i = 0; i < _rows.Count; i++)
            {
                TexZeroMaterialRule r = optimizer.FindRuleForMaterial(_rows[i].Material);
                if (r != null)
                {
                    r.OverrideGpuPerfTier = false;
                    r.OverrideCrispColorBoundary = false;
                    r.CrispBoundaryVersion = ver;
                }
            }
            EditorUtility.SetDirty(optimizer);
            ScanAvatar(optimizer);
            SceneView.RepaintAll();
        }

        private void DrawBulkModeSwitchToolbar(TexZeroAvatarOptimizer optimizer)
        {
            EditorGUILayout.BeginVertical("box");
            EditorGUILayout.LabelField("全対象を一括切替 — 連続＆ベクター (上段: 事前ベイクなし 1KB即時 / 下段: 事前ベイクあり 60KB高精細)", EditorStyles.miniBoldLabel);

            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("① EdgeSplit (ベイクなし 1KB)", GUILayout.Height(22))) ApplyBulkMode(optimizer, TexZeroMode.EdgeSplitSmoothFixed);
            if (GUILayout.Button("② 2DGS (ベイクなし 1KB)", GUILayout.Height(22))) ApplyBulkMode(optimizer, TexZeroMode.Parametric2DGS);
            if (GUILayout.Button("③ DiffCurve (ベイクなし 1KB)", GUILayout.Height(22))) ApplyBulkMode(optimizer, TexZeroMode.DiffusionCurvesFixed);
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("① EdgeSplit (ベイクあり 60KB)", GUILayout.Height(22))) ApplyBulkMode(optimizer, TexZeroMode.EdgeSplitSmoothBaked);
            if (GUILayout.Button("② Tiled2DGS (ベイクあり 60KB)", GUILayout.Height(22))) ApplyBulkMode(optimizer, TexZeroMode.TiledGaussian2DBaked);
            if (GUILayout.Button("③ DiffCurve (ベイクあり 60KB)", GUILayout.Height(22))) ApplyBulkMode(optimizer, TexZeroMode.DiffusionCurvesBaked);
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("YCoCgResidual 1024", GUILayout.Height(22))) ApplyBulkMode(optimizer, TexZeroMode.YCoCgResidual1024);
            if (GUILayout.Button("AdaptiveVQ 1024", GUILayout.Height(22))) ApplyBulkMode(optimizer, TexZeroMode.AdaptiveVqBc1_1024);
            if (GUILayout.Button("Auto", GUILayout.Height(22))) ApplyBulkMode(optimizer, TexZeroMode.Auto);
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
            TexZeroResolvedBackend activeBackend = TexZeroMaterialConverter.ResolveEncodingBackend(optimizer, logWarning: false);

            EditorGUILayout.BeginVertical("helpbox");
            EditorGUILayout.LabelField(
                $"Materials: {_rows.Count} eligible, {_skippedRows.Count} auto-skipped  |  Unique Textures: {uniqueTexCount} ({VramEstimator.BytesToMegabytes(totalOrig):F2} MB)  |  Est. Shader Blob: {estTotalBlobKb:F1} KB",
                EditorStyles.boldLabel);
            EditorGUILayout.LabelField(
                $"Backend: {activeBackend.DisplayName}  |  NDMF Live Preview: {(previewOn ? "ACTIVE" : "OFF")}  |  Filter: {optimizer.DefaultBlockFilter}  |  UV Repack: {(optimizer.EnableImportanceUvRepack ? "ON" : "OFF")}  |  Guard: {(optimizer.RespectAnimatorGuards ? "ON" : "OFF")} ({guardedCount}/{scannedClips} clips)",
                EditorStyles.miniLabel);
            TexZeroBuildReport lastRep = TexZeroPlugin.LastBuildReport;
            if (lastRep != null && lastRep.TotalEncodeBreakdown != null && lastRep.TotalEncodeBreakdown.TotalEncodeMs > 0.01)
            {
                EditorGUILayout.LabelField(
                    $"Last Build ({lastRep.EncodingBackendName}): {lastRep.TotalEncodeBreakdown.TotalEncodeMs:F0} ms — {lastRep.TotalEncodeBreakdown.BuildCompactSummary()}",
                    EditorStyles.miniLabel);
            }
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

                // Display Phase 12 Hybrid auto-classification stats & focal face badge right in the material row!
                if (plan != null && plan.HybridClassification != null)
                {
                    string focalBadge = plan.IsHybridFocalFace
                        ? $"[Focal Face -> Tex2D CrispEdge {plan.Tex2DTargetResolution}] "
                        : (currentMode == TexZeroMode.AutoHybridZeroTex || currentMode == TexZeroMode.HybridFaceTex2D_ZeroRest
                            ? $"[Auto -> {effectiveMode}] "
                            : string.Empty);
                    EditorGUILayout.LabelField(
                        $"  Hybrid Stats: {focalBadge}{plan.HybridClassification.BuildSummary()}",
                        EditorStyles.miniBoldLabel);
                }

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

                if (plan != null && plan.FeatureCompatibility != null && !plan.FeatureCompatibility.IsFullySupported)
                {
                    EditorGUILayout.BeginHorizontal();
                    MessageType msgType = plan.UnsupportedFeatureBlocked ? MessageType.Warning : MessageType.Info;
                    string prefix = plan.UnsupportedFeatureBlocked ? "[AUTO-PROTECTED] " : "[OVERRIDE ACTIVE] ";
                    EditorGUILayout.HelpBox($"{prefix}{plan.FeatureCompatibility.SkipCode}: {plan.FeatureCompatibility.Reason}", msgType);
                    bool curIgnoreFeat = rule != null && rule.IgnoreUnsupportedFeatureGuard;
                    EditorGUI.BeginChangeCheck();
                    bool nextIgnoreFeat = GUILayout.Toggle(curIgnoreFeat, "Force Convert", GUILayout.Width(104));
                    if (EditorGUI.EndChangeCheck())
                    {
                        Undo.RecordObject(optimizer, "Toggle Ignore Unsupported Feature Guard");
                        TexZeroMaterialRule mutable = optimizer.GetOrCreateRule(row.Material);
                        mutable.IgnoreUnsupportedFeatureGuard = nextIgnoreFeat;
                        EditorUtility.SetDirty(optimizer);
                        ScanAvatar(optimizer);
                        SceneView.RepaintAll();
                    }
                    EditorGUILayout.EndHorizontal();
                }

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
                    string p9Tag = (plan.SuperResMode != TexZeroSuperResMode.Off || plan.MicroNormalStrength > 0.001f || plan.ProceduralDetailMode != TexZeroProceduralDetailMode.Off || plan.GpuPerfTier != TexZeroGpuPerfTier.QualityFull || plan.EnableCrispColorBoundary)
                        ? $" | P9/10: Tier={plan.GpuPerfTier} SR={plan.SuperResMode} MN={plan.MicroNormalStrength:F2} PD={plan.ProceduralDetailMode}({(plan.ProceduralDetailFastApprox ? "FastWave" : "Trig")}) Crisp={(plan.EnableCrispColorBoundary ? $"ON({plan.CrispEdgeStrength:F2}/{plan.CrispEdgeThreshold:F2})" : "OFF")}"
                        : "";
                    if (cacheEntry != null && cacheEntry.SrCnnValPsnrGainDb > 0.0)
                        p9Tag += $" [SR-CNN +{cacheEntry.SrCnnValPsnrGainDb:F2}dB]";
                    EditorGUILayout.LabelField(
                        $"  SM5.0 Cache ({plan.CompositeBakeHash}): {status} | {plan.BlockFilter}{uvTag} | BakedSec: {plan.BakedSecondarySlots.Count}{p9Tag}",
                        EditorStyles.miniLabel);
                }

                // Phase 9/10 per-material override foldout
                bool curP9Override = rule != null && (rule.OverrideSuperRes || rule.OverrideMicroNormal || rule.OverrideProceduralDetail || rule.OverrideGpuPerfTier || rule.OverrideCrispColorBoundary);
                EditorGUI.BeginChangeCheck();
                bool nextP9Override = EditorGUILayout.ToggleLeft("  Override Phase 9/10 High-Res & GPU Speedup (Tier / SuperRes / CrispBoundary)", curP9Override, EditorStyles.miniLabel);
                if (EditorGUI.EndChangeCheck())
                {
                    Undo.RecordObject(optimizer, "Toggle Phase 9/10 Per-Material Override");
                    TexZeroMaterialRule mutable = optimizer.GetOrCreateRule(row.Material);
                    mutable.OverrideSuperRes = nextP9Override;
                    mutable.OverrideMicroNormal = nextP9Override;
                    mutable.OverrideProceduralDetail = nextP9Override;
                    mutable.OverrideGpuPerfTier = nextP9Override;
                    mutable.OverrideProceduralDetailFastApprox = nextP9Override;
                    mutable.OverrideCrispColorBoundary = nextP9Override;
                    if (nextP9Override)
                    {
                        mutable.SuperResMode = optimizer.SuperResMode;
                        mutable.SuperResStrength = optimizer.SuperResStrength;
                        mutable.MicroNormalStrength = optimizer.MicroNormalStrength > 0.001f ? optimizer.MicroNormalStrength : 0.35f;
                        mutable.ProceduralDetailMode = optimizer.ProceduralDetailMode;
                        mutable.ProceduralDetailStrength = optimizer.ProceduralDetailStrength;
                        mutable.GpuPerfTier = optimizer.GpuPerfTier;
                        mutable.ProceduralDetailFastApprox = optimizer.ProceduralDetailFastApprox;
                        mutable.EnableCrispColorBoundary = optimizer.EnableCrispColorBoundary;
                        mutable.CrispBoundaryVersion = optimizer.CrispBoundaryVersion;
                        mutable.CrispEdgeStrength = optimizer.CrispEdgeStrength;
                        mutable.CrispEdgeThreshold = optimizer.CrispEdgeThreshold;
                    }
                    EditorUtility.SetDirty(optimizer);
                    ScanAvatar(optimizer);
                    SceneView.RepaintAll();
                }
                if (nextP9Override && rule != null)
                {
                    EditorGUI.BeginChangeCheck();
                    var gTier = (TexZeroGpuPerfTier)EditorGUILayout.EnumPopup("    GPU Perf Tier", rule.GpuPerfTier);
                    var srM = (TexZeroSuperResMode)EditorGUILayout.EnumPopup("    Super-Res Mode", rule.SuperResMode);
                    float srS = EditorGUILayout.Slider("    Super-Res Strength", rule.SuperResStrength, 0f, 1f);
                    float mnS = EditorGUILayout.Slider("    Micro-Normal Strength", rule.MicroNormalStrength, 0f, 1f);
                    var pdM = (TexZeroProceduralDetailMode)EditorGUILayout.EnumPopup("    Procedural Detail", rule.ProceduralDetailMode);
                    float pdS = EditorGUILayout.Slider("    Procedural Strength", rule.ProceduralDetailStrength, 0f, 1f);
                    bool pdFast = EditorGUILayout.Toggle("    Parabolic Fast Wave", rule.ProceduralDetailFastApprox);
                    bool cbOn = EditorGUILayout.Toggle("    CrispColorBoundary", rule.EnableCrispColorBoundary);
                    var cbVer = rule.CrispBoundaryVersion;
                    float cbStr = rule.CrispEdgeStrength;
                    float cbThr = rule.CrispEdgeThreshold;
                    if (cbOn || effectiveMode == TexZeroMode.Tex2DCrispEdge)
                    {
                        cbVer = (TexZeroCrispBoundaryVersion)EditorGUILayout.EnumPopup("      Crisp Version", rule.CrispBoundaryVersion);
                        cbStr = EditorGUILayout.Slider("      Crisp Strength", rule.CrispEdgeStrength, 0f, 1f);
                        cbThr = EditorGUILayout.Slider("      Crisp Threshold", rule.CrispEdgeThreshold, 0.02f, 0.50f);
                    }
                    if (EditorGUI.EndChangeCheck())
                    {
                        Undo.RecordObject(optimizer, "Change Per-Material Phase 9/10/11 Options");
                        rule.GpuPerfTier = gTier;
                        rule.SuperResMode = srM;
                        rule.SuperResStrength = srS;
                        rule.MicroNormalStrength = mnS;
                        rule.ProceduralDetailMode = pdM;
                        rule.ProceduralDetailStrength = pdS;
                        rule.ProceduralDetailFastApprox = pdFast;
                        rule.EnableCrispColorBoundary = cbOn;
                        rule.CrispBoundaryVersion = cbVer;
                        rule.CrispEdgeStrength = cbStr;
                        rule.CrispEdgeThreshold = cbThr;
                        EditorUtility.SetDirty(optimizer);
                        ScanAvatar(optimizer);
                        SceneView.RepaintAll();
                    }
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
            if (effectiveMode == TexZeroMode.Tex2DCrispEdge)
            {
                TexZeroTex2DTargetResolution curRes = optimizer.ResolveTex2DTargetResolution(rule);
                TexZeroCrispBoundaryVersion curVer = optimizer.ResolveCrispBoundaryVersion(rule);
                EditorGUILayout.BeginHorizontal();
                GUILayout.Space(14);
                EditorGUI.BeginChangeCheck();
                var nextRes = (TexZeroTex2DTargetResolution)EditorGUILayout.EnumPopup("Target Res", curRes, GUILayout.MinWidth(180));
                var nextVer = (TexZeroCrispBoundaryVersion)EditorGUILayout.EnumPopup("Crisp", curVer, GUILayout.MinWidth(170));
                if (EditorGUI.EndChangeCheck())
                {
                    Undo.RecordObject(optimizer, "Change Per-Material Tex2DCrispEdge Options");
                    TexZeroMaterialRule mutable = optimizer.GetOrCreateRule(row.Material);
                    if (nextRes != curRes) { mutable.OverrideTex2DTargetResolution = true; mutable.Tex2DTargetResolution = nextRes; }
                    if (nextVer != curVer) { mutable.OverrideCrispColorBoundary = true; mutable.EnableCrispColorBoundary = true; mutable.CrispBoundaryVersion = nextVer; }
                    EditorUtility.SetDirty(optimizer);
                    ScanAvatar(optimizer);
                    SceneView.RepaintAll();
                }
                EditorGUILayout.EndHorizontal();
                return;
            }

            bool supportsBlockFilterAndRepack =
                effectiveMode == TexZeroMode.BlockBC1Shader ||
                effectiveMode == TexZeroMode.VqBc1Shader ||
                effectiveMode == TexZeroMode.AdaptiveVqBc1_1024 ||
                effectiveMode == TexZeroMode.YCoCgResidual1024 ||
                effectiveMode == TexZeroMode.AdaptiveDct_1024 ||
                effectiveMode == TexZeroMode.BlockDctShader ||
                effectiveMode == TexZeroMode.EdgeSplitSmoothBaked ||
                effectiveMode == TexZeroMode.TiledGaussian2DBaked ||
                effectiveMode == TexZeroMode.DiffusionCurvesBaked ||
                effectiveMode == TexZeroMode.YCoCgResidualDataTex ||
                effectiveMode == TexZeroMode.AdaptiveVqBc1DataTex ||
                effectiveMode == TexZeroMode.AutoHybridDataTex ||
                effectiveMode == TexZeroMode.HybridFaceTex2D_DataTexRest;

            if (supportsBlockFilterAndRepack)
            {
                TexZeroBlockFilter curFilter = optimizer.ResolveBlockFilter(rule);
                bool curRepack = optimizer.ResolveUvRepack(rule);
                bool isDataTex = VramEstimator.IsDataTextureMode(effectiveMode);
                TexZeroDataTexBudget curDtBudget = optimizer.ResolveDataTexBudget(rule);
                TexZeroMaxSourceResolution curDtMaxRes = optimizer.ResolveDataTexMaxSourceResolution(rule);

                EditorGUILayout.BeginHorizontal();
                GUILayout.Space(14);
                EditorGUI.BeginChangeCheck();
                var nextFilter = (TexZeroBlockFilter)EditorGUILayout.EnumPopup("AA Filter", curFilter, GUILayout.MinWidth(150));
                bool nextRepack = EditorGUILayout.ToggleLeft("UV Repack", curRepack, GUILayout.Width(82));
                TexZeroDataTexBudget nextDtBudget = curDtBudget;
                TexZeroMaxSourceResolution nextDtMaxRes = curDtMaxRes;
                if (isDataTex)
                {
                    nextDtBudget = (TexZeroDataTexBudget)EditorGUILayout.EnumPopup(curDtBudget, GUILayout.Width(100));
                    nextDtMaxRes = (TexZeroMaxSourceResolution)EditorGUILayout.EnumPopup(curDtMaxRes, GUILayout.Width(76));
                }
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
                    if (isDataTex && nextDtBudget != curDtBudget) { mutable.OverrideDataTexBudget = true; mutable.DataTexBudget = nextDtBudget; }
                    if (isDataTex && nextDtMaxRes != curDtMaxRes) { mutable.OverrideDataTexMaxSourceResolution = true; mutable.DataTexMaxSourceResolution = nextDtMaxRes; }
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
            if (plan.UsesDataTexture)
            {
                TexZeroDataTexBudgetProfile prof = TexZeroDataTexBudgetProfile.Resolve(plan.DataTexBudget, preset);
                return prof.TotalBudgetBytes / 1024.0;
            }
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
                case BakedMainEncodingKind.EdgeSplitSmoothBaked:
                case BakedMainEncodingKind.TiledGaussian2DBaked:
                case BakedMainEncodingKind.DiffusionCurvesBaked:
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
                case TexZeroMode.Tex2DCrispEdge:
                    return plan != null
                        ? $"[事前ベイクなし・通常Tex2D({plan.Tex2DTargetResolution}) + CrispEdge({(plan.CrispBoundaryVersion == TexZeroCrispBoundaryVersion.V2_DualDiagLineart ? "v2" : "v1")})]"
                        : "[事前ベイクなし・通常Tex2D + CrispEdge]";
                case TexZeroMode.SolidColor: return "[単色・事前ベイクなし 0KB]";
                case TexZeroMode.EdgeSplitSmoothFixed: return "[①-a 事前ベイクなし 1KB・4x4連続+鋭輪郭16本]";
                case TexZeroMode.EdgeSplitSmoothBaked: return "[①-b 事前ベイクあり 60KB・80px連続+32x32鋭輪郭ベクター]";
                case TexZeroMode.Parametric2DGS: return "[②-a 事前ベイクなし 1KB・2Dガウス最大32個]";
                case TexZeroMode.TiledGaussian2DBaked: return "[②-b 事前ベイクあり 60KB・64px連続+24x24異方性2DGS]";
                case TexZeroMode.DiffusionCurvesFixed: return "[③-a 事前ベイクなし 1KB・拡散曲線最大30本]";
                case TexZeroMode.DiffusionCurvesBaked: return "[③-b 事前ベイクあり 60KB・48px調和ガイド+24x24拡散曲線]";
                case TexZeroMode.TinyNeuralMLP: return "[事前ベイクなし 1KB・小型MLP]";
                case TexZeroMode.VertexColorBake: return "[事前ベイクなし・頂点カラー]";
                case TexZeroMode.PackedPaletteShader: return "[ドット/パレット]";
                case TexZeroMode.BlockBC1Shader: return "[256px標準ブロック]";
                case TexZeroMode.VqBc1Shader: return "[512px高精細・衣装/髪]";
                case TexZeroMode.AdaptiveVqBc1_1024: return "[適応1024px D4 VQ-BC1・60KB高精細]";
                case TexZeroMode.YCoCgResidual1024: return "[2階層RGB888+1024px残差・滑らか美肌+高精細]";
                case TexZeroMode.YCoCgResidualDataTex:
                    return plan != null ? $"[0-Bake DataTex({plan.DataTexBudget})・2階層RGB888+1024px残差]" : "[0-Bake DataTex・2階層残差]";
                case TexZeroMode.AdaptiveVqBc1DataTex:
                    return plan != null ? $"[0-Bake DataTex({plan.DataTexBudget})・適応1024px D4 AVQ]" : "[0-Bake DataTex・D4 AVQ]";
                case TexZeroMode.AutoHybridDataTex:
                    return plan != null ? $"[0-Bake DataTex({plan.DataTexBudget})・部位自動ハイブリッド]" : "[0-Bake DataTex・自動ハイブリッド]";
                case TexZeroMode.HybridFaceTex2D_DataTexRest:
                    return plan != null ? $"[0-Bake完結・顔Tex2D + 他DataTex({plan.DataTexBudget})]" : "[0-Bake完結・顔Tex2D + 他DataTex]";
                case TexZeroMode.AdaptiveDct_1024: return "[適応1024px GPU-JPEG・美肌+細部]";
                case TexZeroMode.BlockDctShader:
                    return plan != null && plan.DctPreset == TexZeroDctPreset.Dct512_1bpp
                        ? "[GPU-JPEG 512px 1bpp・滑らか高精細]"
                        : "[GPU-JPEG 256px 2bpp・肌/グラデ最適]";
                default:
                    return "[Auto]";
            }
        }

        private void DrawSkippedMaterialsSection()
        {
            if (_skippedRows.Count == 0) return;
            EditorGUILayout.Space(6);
            EditorGUILayout.BeginVertical("box");
            EditorGUILayout.LabelField($"Auto-Protected / Skipped Materials ({_skippedRows.Count})", EditorStyles.boldLabel);
            for (int i = 0; i < _skippedRows.Count; i++)
            {
                TexZeroSkippedMaterialEntry s = _skippedRows[i];
                EditorGUILayout.BeginHorizontal();
                using (new EditorGUI.DisabledScope(true))
                {
                    EditorGUILayout.ObjectField(s.Material, typeof(Material), false, GUILayout.Width(160));
                }
                EditorGUILayout.LabelField($"[{s.SkipCode}] {s.Reason}", EditorStyles.miniLabel);
                EditorGUILayout.EndHorizontal();
            }
            EditorGUILayout.EndVertical();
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
            int readSize = (mode == TexZeroMode.AdaptiveVqBc1DataTex || mode == TexZeroMode.YCoCgResidualDataTex)
                         ? ((plan != null && plan.DataTexMaxSourceResolution == TexZeroMaxSourceResolution.Max2048) ? 2048 : 1024)
                         : (mode == TexZeroMode.AdaptiveVqBc1_1024 || mode == TexZeroMode.AdaptiveDct_1024 ||
                            mode == TexZeroMode.YCoCgResidual1024 || mode == TexZeroMode.EdgeSplitSmoothBaked ||
                            mode == TexZeroMode.TiledGaussian2DBaked || mode == TexZeroMode.DiffusionCurvesBaked) ? 512
                         : (mode == TexZeroMode.VqBc1Shader || mode == TexZeroMode.BlockBC1Shader ||
                            mode == TexZeroMode.BlockDctShader || mode == TexZeroMode.EdgeSplitSmoothFixed ||
                            mode == TexZeroMode.DiffusionCurvesFixed) ? 256
                         : 128;
            RgbaImage img = TexZeroTextureReader.ReadRgbaImage(row.MainTex, readSize);
            if (img == null) return;

            TexZeroPresetSettings preset = TexZeroPresetSettings.ForPreset(optimizer.QualityPreset);
            TexZeroResolvedBackend previewBackend = TexZeroMaterialConverter.ResolveEncodingBackend(optimizer, logWarning: false);
            ITexZeroGpuAccelerator gpuAcc = previewBackend.Accelerator;
            RgbaImage decoded;
            double encodeMs = 0;
            string extra = $" | {previewBackend.DisplayName}";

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
                case TexZeroMode.EdgeSplitSmoothFixed:
                {
                    EdgeSplitSmoothFixedResult es = EdgeSplitSmoothEncoder.EncodeFixed(img, EdgeSplitSmoothEncoder.FixedMaxSegments);
                    decoded = EdgeSplitSmoothEncoder.DecodeFixed(es, img.Width, img.Height);
                    encodeMs = es.EncodeTimeMs;
                    extra = $" | Segs={es.SegmentCount}";
                    break;
                }
                case TexZeroMode.EdgeSplitSmoothBaked:
                {
                    EdgeSplitSmoothBakedResult es = EdgeSplitSmoothEncoder.EncodeBaked(
                        img, preset.EdgeSplitBaseResolution, preset.EdgeSplitMaxSegmentsPerTile, preset.ShaderMaxConstantBytes);
                    decoded = EdgeSplitSmoothEncoder.DecodeBaked(es, img.Width, img.Height);
                    encodeMs = es.EncodeTimeMs;
                    extra = " | " + es.BuildSummary();
                    break;
                }
                case TexZeroMode.TiledGaussian2DBaked:
                {
                    TiledGaussian2DBakedResult tgs = TiledGaussian2DEncoder.EncodeBaked(
                        img, preset.TiledGaussianBaseResolution, preset.TiledGaussianMaxCount, preset.TiledGaussianMaxPerTile, preset.ShaderMaxConstantBytes);
                    decoded = TiledGaussian2DEncoder.DecodeBaked(tgs, img.Width, img.Height);
                    encodeMs = tgs.EncodeTimeMs;
                    extra = " | " + tgs.BuildSummary();
                    break;
                }
                case TexZeroMode.DiffusionCurvesFixed:
                {
                    DiffusionCurvesFixedResult dc = DiffusionCurvesEncoder.EncodeFixed(img, preset.DiffusionFixedMaxCurves);
                    decoded = DiffusionCurvesEncoder.DecodeFixed(dc, img.Width, img.Height);
                    encodeMs = dc.EncodeTimeMs;
                    extra = $" | Curves={dc.CurveCount}";
                    break;
                }
                case TexZeroMode.DiffusionCurvesBaked:
                {
                    DiffusionCurvesBakedResult dc = DiffusionCurvesEncoder.EncodeBaked(
                        img, preset.DiffusionGuideResolution, preset.DiffusionMaxCurvesPerTile, preset.ShaderMaxConstantBytes);
                    decoded = DiffusionCurvesEncoder.DecodeBaked(dc, img.Width, img.Height);
                    encodeMs = dc.EncodeTimeMs;
                    extra = " | " + dc.BuildSummary();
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
                    BlockBC1Result b = BlockBC1Encoder.Encode(img, preset.BlockBc1Resolution, preset.ShaderMaxConstantBytes, gpuAccelerator: gpuAcc);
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
                case TexZeroMode.AdaptiveVqBc1DataTex:
                {
                    TexZeroDataTexBudgetProfile prof = plan != null && plan.UsesDataTexture
                        ? TexZeroDataTexBudgetProfile.Resolve(plan.DataTexBudget, preset)
                        : null;
                    int dictSz = prof != null ? prof.AdaptiveVqDictSize : preset.AdaptiveVqDictSize;
                    int budgetB = prof != null ? prof.TotalBudgetBytes : preset.ShaderMaxConstantBytes;
                    int maxNative = (plan != null && plan.UsesDataTexture) ? (int)plan.DataTexMaxSourceResolution : 1024;
                    AdaptiveVqBc1Result avq = AdaptiveVqBc1Encoder.Encode(img, dictSz, budgetB, allowExtendedBudget: prof != null, maxNativeResolution: maxNative, gpuAccelerator: gpuAcc);
                    decoded = AdaptiveVqBc1Encoder.Decode(avq, img.Width, img.Height, plan == null || plan.BlockFilter != TexZeroBlockFilter.Point1Sample);
                    encodeMs = avq.EncodeTimeMs;
                    extra += " | " + avq.BuildLevelSummary();
                    break;
                }
                case TexZeroMode.YCoCgResidual1024:
                case TexZeroMode.YCoCgResidualDataTex:
                {
                    TexZeroDataTexBudgetProfile prof = plan != null && plan.UsesDataTexture
                        ? TexZeroDataTexBudgetProfile.Resolve(plan.DataTexBudget, preset)
                        : null;
                    int bRes = prof != null ? prof.ResidualBaseResolution : preset.ResidualBaseResolution;
                    int sDict = prof != null ? prof.ResidualShapeDictSize : preset.ResidualShapeDictSize;
                    int gDict = prof != null ? prof.ResidualGainDictSize : preset.ResidualGainDictSize;
                    int budgetB = prof != null ? prof.TotalBudgetBytes : preset.ShaderMaxConstantBytes;
                    int maxNative = (plan != null && plan.UsesDataTexture) ? (int)plan.DataTexMaxSourceResolution : 1024;
                    YCoCgResidualResult res = YCoCgResidualEncoder.Encode(img, bRes, sDict, gDict, budgetB, allowExtendedBudget: prof != null, maxNativeResolution: maxNative, gpuAccelerator: gpuAcc);
                    decoded = YCoCgResidualEncoder.Decode(res, img.Width, img.Height, plan == null || plan.BlockFilter != TexZeroBlockFilter.Point1Sample);
                    encodeMs = res.EncodeTimeMs;
                    extra += " | " + res.BuildLevelSummary();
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
            _skippedRows.Clear();
            _scanned = true;
            if (optimizer == null) return;

            TexZeroTextureReader.BeginReadSession();
            try
            {
                _lastGuardScan = TexZeroAnimationGuard.ScanAvatar(optimizer.gameObject);
                TexZeroMaterialConverter.CollectAvatarMaterials(
                    optimizer.gameObject,
                    out Dictionary<Material, List<(Renderer renderer, int submeshIndex)>> materialUsers,
                    out List<Material> ordered,
                    out _,
                    out List<TexZeroSkippedMaterialEntry> skippedEntries);
                _skippedRows.AddRange(skippedEntries);

                Material resolvedFocalFaceMat = TexZeroMaterialConverter.ResolveAvatarFocalFaceMaterial(
                    optimizer, ordered, materialUsers);

                for (int i = 0; i < ordered.Count; i++)
                {
                    Material m = ordered[i];
                    Texture2D mainTex = m.HasProperty("_MainTex") ? m.GetTexture("_MainTex") as Texture2D : null;
                    TexZeroMaterialRule rule = optimizer.FindRuleForMaterial(m);
                    TexZeroMaterialGuardInfo guard = _lastGuardScan.GetGuardForMaterial(m);
                    TexZeroMaterialBakePlan plan = TexZeroMaterialConverter.BuildBakePlan(
                        m, optimizer, rule, materialUsers[m], guard, resolvedFocalFaceMat, m);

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
            finally
            {
                TexZeroTextureReader.EndReadSession();
            }
        }
    }
}
