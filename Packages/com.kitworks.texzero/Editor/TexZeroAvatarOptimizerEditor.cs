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
        private const string UiLanguagePrefKey = "KitWorks.TexZero.UiLanguage";

        private static readonly string[] LanguageLabels = { "日本語", "English" };

        private static readonly string[] QuickPresetLabelsJa =
        {
            "おすすめ（超高画質・軽量 / DataTex 512KB 2048px）",
            "バランス超軽量（DataTex 128KB 1024px）",
            "極限 0MB テクスチャ（Baked 60KB・要事前ベイク）",
            "通常テクスチャ＋輪郭クッキリ（Tex2D 512 + CrispEdge v2）",
            "カスタム（詳細設定で調整中）"
        };

        private static readonly string[] QuickPresetLabelsEn =
        {
            "Recommended (Ultra Quality & Fast / DataTex 512KB 2048px)",
            "Balanced Ultra-Light (DataTex 128KB 1024px)",
            "Extreme 0 MB Texture (Baked 60KB, Pre-Bake Required)",
            "Standard Tex2D 512 + CrispEdge v2 (Zero-Bake)",
            "Custom (Adjusted in Advanced Settings)"
        };

        private static readonly string[] MobilePolicyLabelsJa =
        {
            "スキップして安全維持（Quest / モバイル既定）",
            "テクスチャのみ安全縮小（元シェーダー維持）"
        };

        private static readonly string[] MobilePolicyLabelsEn =
        {
            "Skip on Mobile (Safe Default — Keep Original Shaders)",
            "Downscale Textures Only (Keep Original Shaders)"
        };

        private static readonly TexZeroMode[] AllModeValues =
        {
            TexZeroMode.AutoHybridDataTex,
            TexZeroMode.HybridFaceTex2D_DataTexRest,
            TexZeroMode.YCoCgResidualDataTex,
            TexZeroMode.AdaptiveVqBc1DataTex,
            TexZeroMode.Tex2DCrispEdge,
            TexZeroMode.AutoHybridZeroTex,
            TexZeroMode.HybridFaceTex2D_ZeroRest,
            TexZeroMode.Auto,
            TexZeroMode.KeepTexture,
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

        private static readonly string[] AllModeLabelsJa =
        {
            "AutoHybridDataTex（おすすめ・ベイク不要・自動最適 DataTex）",
            "HybridFaceTex2D_DataTexRest（ベイク不要・顔 Tex2D + 他 DataTex）",
            "YCoCgResidualDataTex（ベイク不要・滑らか肌向け 2 階層残差）",
            "AdaptiveVqBc1DataTex（ベイク不要・柄/髪向け D4 AVQ）",
            "Tex2DCrispEdge（ベイク不要・通常 Tex2D 縮小 + 輪郭クッキリ）",
            "AutoHybridZeroTex（0.00 MB・要事前ベイク・自動最適）",
            "HybridFaceTex2D_ZeroRest（顔 Tex2D + 他 0 MB・要事前ベイク）",
            "Auto（自動判定）",
            "KeepTexture（元テクスチャのまま）",
            "SolidColor（単色・0 KB）",
            "EdgeSplitSmooth [ベイク不要 1 KB]",
            "EdgeSplitSmooth [要事前ベイク 60 KB]",
            "Parametric2DGS [ベイク不要 1 KB]",
            "TiledGaussian2D [要事前ベイク 60 KB]",
            "DiffusionCurves [ベイク不要 1 KB]",
            "DiffusionCurves [要事前ベイク 60 KB]",
            "YCoCgResidual1024 [要事前ベイク 60 KB]",
            "AdaptiveVqBc1_1024 [要事前ベイク 60 KB]",
            "AdaptiveDct_1024 [要事前ベイク 60 KB]",
            "VqBc1Shader [要事前ベイク 512px]",
            "BlockBC1Shader [要事前ベイク 256px]",
            "BlockDctShader [要事前ベイク GPU-JPEG]",
            "PackedPaletteShader [要事前ベイク パレット]",
            "TinyNeuralMLP [ベイク不要 1 KB]",
            "VertexColorBake [ベイク不要 頂点カラー]"
        };

        private static readonly string[] AllModeLabelsEn =
        {
            "AutoHybridDataTex (Recommended, Zero-Bake Hybrid DataTex)",
            "HybridFaceTex2D_DataTexRest (Zero-Bake, Face Tex2D + DataTex)",
            "YCoCgResidualDataTex (Zero-Bake, Smooth Skin Residual)",
            "AdaptiveVqBc1DataTex (Zero-Bake, High-Freq Pattern AVQ)",
            "Tex2DCrispEdge (Zero-Bake, Downscaled Tex2D + CrispEdge)",
            "AutoHybridZeroTex (0.00 MB, Pre-Bake Required)",
            "HybridFaceTex2D_ZeroRest (Face Tex2D + 0 MB Rest, Pre-Bake)",
            "Auto (Automatic)",
            "KeepTexture (Keep Original)",
            "SolidColor (Flat Color, 0 KB)",
            "EdgeSplitSmooth (Zero-Bake 1 KB)",
            "EdgeSplitSmooth (Pre-Bake 60 KB)",
            "Parametric2DGS (Zero-Bake 1 KB)",
            "TiledGaussian2D (Pre-Bake 60 KB)",
            "DiffusionCurves (Zero-Bake 1 KB)",
            "DiffusionCurves (Pre-Bake 60 KB)",
            "YCoCgResidual1024 (Pre-Bake 60 KB)",
            "AdaptiveVqBc1_1024 (Pre-Bake 60 KB)",
            "AdaptiveDct_1024 (Pre-Bake 60 KB)",
            "VqBc1Shader (Pre-Bake 512px)",
            "BlockBC1Shader (Pre-Bake 256px)",
            "BlockDctShader (Pre-Bake GPU-JPEG)",
            "PackedPaletteShader (Pre-Bake Palette)",
            "TinyNeuralMLP (Zero-Bake 1 KB)",
            "VertexColorBake (Zero-Bake Vertex Color)"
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

        private bool _showAdvanced;
        private bool _showPerMaterial;
        private bool _showProtectedList = true;
        private bool _showSecondaryPolicies;
        private bool _showHighResOptions;
        private bool _showPreBakeCache;

        private Material _previewMaterial;
        private Texture2D _previewOrigTex;
        private Texture2D _previewDecodedTex;
        private string _previewStats;

        /// <summary>
        /// Sets the Inspector UI language (false = Japanese default, true = English).
        /// Stored in EditorPrefs so changing UI language never dirties avatar prefabs or scenes.
        /// </summary>
        public static void SetUiLanguage(bool english)
        {
            EditorPrefs.SetInt(UiLanguagePrefKey, english ? 1 : 0);
        }

        public static bool IsEnglishUi()
        {
            return EditorPrefs.GetInt(UiLanguagePrefKey, 0) == 1;
        }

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
            bool en = IsEnglishUi();

            DrawTopHeaderAndLanguageBar(en);
            EditorGUILayout.Space(4);
            DrawQuickSetupPanel(optimizer, en);
            EditorGUILayout.Space(4);
            DrawStatusAndProtectionSummary(optimizer, en);
            EditorGUILayout.Space(4);
            DrawAdvancedSettingsFoldout(optimizer, en);
            EditorGUILayout.Space(2);
            DrawPerMaterialFoldout(optimizer, en);

            if (_previewOrigTex != null && _previewDecodedTex != null)
            {
                EditorGUILayout.Space(6);
                DrawPreviewPanel(en);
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

        private void DrawTopHeaderAndLanguageBar(bool en)
        {
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.LabelField(
                en ? "TexZero NDMF  v1.0.0" : "TexZero NDMF  v1.0.0（テクスチャ軽量化）",
                EditorStyles.boldLabel);
            GUILayout.FlexibleSpace();
            int curLang = en ? 1 : 0;
            EditorGUI.BeginChangeCheck();
            int nextLang = EditorGUILayout.Popup(curLang, LanguageLabels, GUILayout.Width(84));
            if (EditorGUI.EndChangeCheck())
            {
                SetUiLanguage(nextLang == 1);
                Repaint();
            }
            EditorGUILayout.EndHorizontal();
        }

        private void DrawQuickSetupPanel(TexZeroAvatarOptimizer optimizer, bool en)
        {
            EditorGUILayout.BeginVertical("box");

            TexZeroQuickPreset activePreset = optimizer.DetectActiveQuickPreset();
            int presetIdx = (int)activePreset;
            string[] presetLabels = en ? QuickPresetLabelsEn : QuickPresetLabelsJa;

            EditorGUI.BeginChangeCheck();
            int nextPresetIdx = EditorGUILayout.Popup(
                new GUIContent(
                    en ? "Preset" : "プリセット",
                    en ? "Pick a recommended preset. Default is Zero-Bake Ultra Quality (DataTex 512KB, Native 2048px)."
                       : "用途に合わせたプリセットを選択します。初期設定のままアップロードするだけで最良の結果になります。"),
                presetIdx,
                presetLabels);
            if (EditorGUI.EndChangeCheck() && nextPresetIdx != presetIdx && nextPresetIdx < (int)TexZeroQuickPreset.Custom)
            {
                Undo.RecordObject(optimizer, "Apply TexZero Quick Preset");
                optimizer.ApplyQuickPreset((TexZeroQuickPreset)nextPresetIdx);
                EditorUtility.SetDirty(optimizer);
                ScanAvatar(optimizer);
                SceneView.RepaintAll();
                activePreset = optimizer.DetectActiveQuickPreset();
            }

            EditorGUILayout.LabelField(GetPresetDescription(activePreset, en), EditorStyles.wordWrappedMiniLabel);

            EditorGUILayout.Space(4);

            // Compact Mobile / Quest policy ComboBox right in the main panel
            int mobileIdx = optimizer.MobileBuildPolicy == TexZeroMobileBuildPolicy.DownscaleTexturesOnlyOnMobile ? 1 : 0;
            EditorGUI.BeginChangeCheck();
            int nextMobileIdx = EditorGUILayout.Popup(
                new GUIContent(en ? "Quest / Mobile" : "Quest / モバイル時"),
                mobileIdx,
                en ? MobilePolicyLabelsEn : MobilePolicyLabelsJa);
            if (EditorGUI.EndChangeCheck())
            {
                Undo.RecordObject(optimizer, "Change Mobile Build Policy");
                optimizer.MobileBuildPolicy = nextMobileIdx == 1
                    ? TexZeroMobileBuildPolicy.DownscaleTexturesOnlyOnMobile
                    : TexZeroMobileBuildPolicy.SkipOnMobile;
                EditorUtility.SetDirty(optimizer);
                ScanAvatar(optimizer);
                SceneView.RepaintAll();
            }

            if (optimizer.MobileBuildPolicy == TexZeroMobileBuildPolicy.DownscaleTexturesOnlyOnMobile)
            {
                EditorGUILayout.PropertyField(
                    serializedObject.FindProperty(nameof(TexZeroAvatarOptimizer.MobileDownscaleMaxSize)),
                    new GUIContent(en ? "  Mobile Max Texture Size" : "  モバイル最大解像度"));
            }

            if (TexZeroPlugin.ClassifyBuildTarget(TexZeroPlugin.ResolveEffectiveBuildTarget()) != TexZeroTargetPlatformKind.DesktopPC)
            {
                string mobileMsg = optimizer.MobileBuildPolicy == TexZeroMobileBuildPolicy.SkipOnMobile
                    ? (en ? "Mobile BuildTarget detected. SkipOnMobile keeps all mobile shaders and textures 100% untouched."
                          : "現在の BuildTarget はモバイル（Quest / Android / iOS）です。元のモバイルシェーダーを 100% そのまま維持します。")
                    : (en ? $"Mobile BuildTarget detected. Original shaders stay untouched; textures downscale safely to <= {(int)optimizer.MobileDownscaleMaxSize}px."
                          : $"現在の BuildTarget はモバイルです。元シェーダー無変更のままテクスチャのみ {(int)optimizer.MobileDownscaleMaxSize}px 以下へ安全縮小します。");
                EditorGUILayout.HelpBox(mobileMsg, MessageType.Info);
            }

            EditorGUILayout.Space(4);

            // Compact action bar
            bool needsPreBake = CountMissingPreBakes(optimizer, out int totalPreBakeNeeded) > 0 || totalPreBakeNeeded > 0;
            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button(en ? "Rescan Avatar" : "アバターを再スキャン", GUILayout.Height(24)))
            {
                ScanAvatar(optimizer);
            }
            if (needsPreBake)
            {
                Color prevBg = GUI.backgroundColor;
                GUI.backgroundColor = new Color(0.35f, 0.80f, 0.55f);
                if (GUILayout.Button(en ? "Pre-Bake Shaders (0 MB Mode)" : "事前ベイク一括実行（0MBモード用）", GUILayout.Height(24)))
                {
                    int count = TexZeroPackedShaderBaker.PreBakeAllEligibleMaterials(optimizer);
                    Debug.Log($"[TexZero] Pre-baked {count} SM 5.0 shader asset(s).");
                    ScanAvatar(optimizer);
                    SceneView.RepaintAll();
                }
                GUI.backgroundColor = prevBg;
            }
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.EndVertical();
        }

        private void DrawStatusAndProtectionSummary(TexZeroAvatarOptimizer optimizer, bool en)
        {
            long totalOrigBytes = TexZeroMaterialConverter.MeasureAvatarUniqueTextureBytes(optimizer.gameObject, out int uniqueTexCount);
            double totalOrigMb = VramEstimator.BytesToMegabytes(totalOrigBytes);
            double estFinalMb = EstimateFinalAvatarVramMb(optimizer, totalOrigBytes);
            double savedMb = Math.Max(0.0, totalOrigMb - estFinalMb);
            double savedPct = totalOrigMb > 0.001 ? (savedMb / totalOrigMb) * 100.0 : 0.0;

            int missingPreBakes = CountMissingPreBakes(optimizer, out _);
            int convertedEligible = 0;
            var protectedNotes = new List<string>();
            var fullTierNotes = new List<string>();

            for (int i = 0; i < _rows.Count; i++)
            {
                MaterialScanRow row = _rows[i];
                TexZeroMaterialBakePlan plan = row.Plan;
                if (plan == null) continue;

                if (plan.UnsupportedFeatureBlocked && plan.FeatureCompatibility != null)
                {
                    string feats = string.Join(", ", plan.FeatureCompatibility.UnsupportedFeatures);
                    protectedNotes.Add(en
                        ? $"{row.Material.name}: Auto-protected (active special feature: {feats})"
                        : $"{row.Material.name}：特殊機能（{feats}）が有効なため自動保護");
                    continue;
                }

                if (plan.RespectGuard && plan.Guard != null && (plan.Guard.HasMaterialSwap || plan.Guard.HasMainTexTextureSwap))
                {
                    protectedNotes.Add(en
                        ? $"{row.Material.name}: Auto-protected (Animator material/texture swap)"
                        : $"{row.Material.name}：アニメーションによる切替があるため自動保護");
                    continue;
                }

                if (plan.EffectiveMainMode != TexZeroMode.KeepTexture)
                {
                    convertedEligible++;
                    if (plan.UsesDataTexture && plan.FeatureSnapshot != null &&
                        TexZeroLilToonPolicy.RequiresFullDataTexTier(plan.FeatureSnapshot))
                    {
                        string featDesc = BuildFullTierFeatureList(plan.FeatureSnapshot);
                        fullTierNotes.Add(en
                            ? $"{row.Material.name}: Converted with Full shader ({featDesc} active)"
                            : $"{row.Material.name}：{featDesc} 有効のため高機能シェーダーで変換");
                    }
                }
            }

            for (int i = 0; i < _skippedRows.Count; i++)
            {
                protectedNotes.Add(BuildFriendlySkipExplanation(_skippedRows[i], en));
            }

            bool previewOn = TexZeroPreviewFilter.PreviewToggleNode.IsEnabled.Value;
            TexZeroResolvedBackend activeBackend = TexZeroMaterialConverter.ResolveEncodingBackend(optimizer, logWarning: false);
            string engineLabel = FormatFriendlyBackendName(optimizer.EncodingBackend, activeBackend, en);

            EditorGUILayout.BeginVertical("helpbox");
            EditorGUILayout.LabelField(en ? "Status & Estimated VRAM Reduction" : "ステータス ＆ 推定 VRAM 削減効果", EditorStyles.boldLabel);

            EditorGUILayout.LabelField(
                en ? $"Estimated VRAM: {totalOrigMb:F2} MB ({uniqueTexCount} tex) -> ~{estFinalMb:F2} MB (-{savedPct:F1}%)"
                   : $"推定 VRAM：{totalOrigMb:F2} MB（{uniqueTexCount} 枚） → 約 {estFinalMb:F2} MB（約 -{savedPct:F1}% 削減）",
                EditorStyles.boldLabel);

            EditorGUILayout.LabelField(
                en ? $"Materials: {convertedEligible} to optimize  |  {protectedNotes.Count} auto-protected  |  NDMF Preview: {(previewOn ? "ON" : "OFF")}"
                   : $"対象マテリアル：変換 {convertedEligible} 件 ／ 自動保護 {protectedNotes.Count} 件 ／ リアルタイムプレビュー：{(previewOn ? "ON" : "OFF")}",
                EditorStyles.miniLabel);

            EditorGUILayout.LabelField(
                en ? $"Execution Engine: {engineLabel}"
                   : $"実行エンジン：{engineLabel}",
                EditorStyles.miniLabel);

            TexZeroBuildReport lastRep = TexZeroPlugin.LastBuildReport;
            if (lastRep != null && lastRep.UniqueAvatarOriginalBytes > 0)
            {
                double bOrig = VramEstimator.BytesToMegabytes(lastRep.UniqueAvatarOriginalBytes);
                double bFinal = VramEstimator.BytesToMegabytes(lastRep.UniqueAvatarFinalBytes);
                double bPct = bOrig > 0.001 ? ((bOrig - bFinal) / bOrig) * 100.0 : 0.0;
                double sec = lastRep.TotalEncodeBreakdown != null ? lastRep.TotalEncodeBreakdown.TotalEncodeMs / 1000.0 : 0.0;
                EditorGUILayout.LabelField(
                    en ? $"Last Build Result: {bOrig:F2} MB -> {bFinal:F2} MB (-{bPct:F1}%) in {sec:F2}s ({lastRep.ConvertedMaterials} converted)"
                       : $"直前のビルド結果：{bOrig:F2} MB → {bFinal:F2} MB（-{bPct:F1}%・{sec:F2} 秒・{lastRep.ConvertedMaterials} 件変換）",
                    EditorStyles.miniLabel);
            }

            if (missingPreBakes > 0)
            {
                EditorGUILayout.HelpBox(
                    en ? $"{missingPreBakes} material(s) need Pre-Bake. Click 'Pre-Bake Shaders' above (otherwise safely falls back to {optimizer.PackedPaletteMissingFallback})."
                       : $"{missingPreBakes} 件のマテリアルが事前ベイク未実行です。上の「事前ベイク一括実行」を押してください（未実行時は安全にフォールバックします）。",
                    MessageType.Warning);
            }

            if (protectedNotes.Count > 0 || fullTierNotes.Count > 0)
            {
                EditorGUILayout.Space(2);
                string header = en
                    ? $"Auto-Protected & Special Compatibility ({protectedNotes.Count + fullTierNotes.Count})"
                    : $"自動保護・高機能シェーダー対応一覧（{protectedNotes.Count + fullTierNotes.Count} 件）";
                _showProtectedList = EditorGUILayout.Foldout(_showProtectedList, header, true);
                if (_showProtectedList)
                {
                    EditorGUI.indentLevel++;
                    for (int i = 0; i < protectedNotes.Count; i++)
                        EditorGUILayout.LabelField("• " + protectedNotes[i], EditorStyles.wordWrappedMiniLabel);
                    for (int i = 0; i < fullTierNotes.Count; i++)
                        EditorGUILayout.LabelField("• " + fullTierNotes[i], EditorStyles.wordWrappedMiniLabel);
                    EditorGUI.indentLevel--;
                }
            }

            EditorGUILayout.EndVertical();
        }

        private void DrawAdvancedSettingsFoldout(TexZeroAvatarOptimizer optimizer, bool en)
        {
            _showAdvanced = EditorGUILayout.Foldout(
                _showAdvanced,
                en ? "Advanced Settings (All Modes / Budgets / Quality / LOD / UV / Pre-Bake)"
                   : "詳細設定（上級者向け：全モード・予算・画質・LOD・UV・事前ベイク）",
                true,
                EditorStyles.foldoutHeader);

            if (!_showAdvanced) return;

            EditorGUILayout.BeginVertical("box");

            // 1. Core Mode & DataTexture Settings (ComboBox-first)
            EditorGUILayout.LabelField(en ? "Mode, Profile & DataTexture" : "モード・プロファイル・DataTexture 設定", EditorStyles.boldLabel);
            EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(TexZeroAvatarOptimizer.OptimizationProfile)),
                new GUIContent(en ? "Optimization Profile" : "最適化プロファイル"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(TexZeroAvatarOptimizer.QualityPreset)),
                new GUIContent(en ? "Quality Preset" : "品質プリセット"));

            int curModeIdx = Array.IndexOf(AllModeValues, optimizer.DefaultMainTexMode);
            if (curModeIdx < 0) curModeIdx = 0;
            EditorGUI.BeginChangeCheck();
            int nextModeIdx = EditorGUILayout.Popup(
                new GUIContent(en ? "Default MainTex Mode" : "既定の変換モード"),
                curModeIdx,
                en ? AllModeLabelsEn : AllModeLabelsJa);
            if (EditorGUI.EndChangeCheck())
            {
                Undo.RecordObject(optimizer, "Change Default MainTex Mode");
                optimizer.DefaultMainTexMode = AllModeValues[nextModeIdx];
                EditorUtility.SetDirty(optimizer);
                ScanAvatar(optimizer);
                SceneView.RepaintAll();
            }

            EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(TexZeroAvatarOptimizer.DataTexBudget)),
                new GUIContent(en ? "DataTex Budget (60 / 128 / 256 / 512 KB)" : "DataTex 容量予算（60 / 128 / 256 / 512 KB）"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(TexZeroAvatarOptimizer.DataTexMaxSourceResolution)),
                new GUIContent(en ? "DataTex Max Source Res (1024 / 2048 L3)" : "DataTex 最大元解像度（1024 / 2048 L3）"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(TexZeroAvatarOptimizer.EncodingBackend)),
                new GUIContent(en ? "Encoding Backend (Auto / GPU / CPU)" : "エンコード実行エンジン（自動 / GPU / CPU）"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(TexZeroAvatarOptimizer.RuntimeLodOptimization)),
                new GUIContent(en ? "Runtime GPU LOD Optimization (Core Split + Far Mip)" : "ランタイム GPU 最適化（Core 自動分離＋遠景 LOD）"));

            EditorGUILayout.Space(4);
            EditorGUILayout.LabelField(en ? "Tex2D CrispEdge & Hybrid Focal Face" : "Tex2D CrispEdge ＆ 顔ハイブリッド設定", EditorStyles.boldLabel);
            EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(TexZeroAvatarOptimizer.DefaultTex2DCrispTargetRes)),
                new GUIContent(en ? "Tex2D Target Resolution" : "Tex2D 縮小解像度"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(TexZeroAvatarOptimizer.DownscaleSecondarySlotsInTex2DCrispEdge)),
                new GUIContent(en ? "Downscale Secondary Slots in Tex2DCrispEdge" : "Tex2DCrispEdge 時にセカンダリ（法線/発光/マスク）も縮小"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(TexZeroAvatarOptimizer.HybridFocalTex2DMaterial)),
                new GUIContent(en ? "Hybrid Focal Face Material (Auto if empty)" : "顔優先マテリアル（空欄で自動判定）"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(TexZeroAvatarOptimizer.HybridFocalTex2DResolution)),
                new GUIContent(en ? "Hybrid Focal Face Target Res" : "顔優先マテリアル縮小解像度"));

            EditorGUILayout.Space(4);
            EditorGUILayout.LabelField(en ? "Filtering, UV Repack & Shader Stripping" : "フィルタ・UV リパック・シェーダー最適化", EditorStyles.boldLabel);
            EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(TexZeroAvatarOptimizer.DefaultBlockFilter)),
                new GUIContent(en ? "Block AA Filter" : "ブロック AA フィルタ"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(TexZeroAvatarOptimizer.DefaultPaletteFilter)),
                new GUIContent(en ? "Palette Filter" : "パレットフィルタ"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(TexZeroAvatarOptimizer.DefaultDctPreset)),
                new GUIContent(en ? "BlockDCT Preset" : "BlockDCT プリセット"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(TexZeroAvatarOptimizer.EnableAntiMosaic)),
                new GUIContent(en ? "Anti-Mosaic Deblocking" : "アンチモザイク（ブロック境界滑らか化）"));
            if (optimizer.EnableAntiMosaic)
            {
                EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(TexZeroAvatarOptimizer.AntiMosaicStrength)),
                    new GUIContent(en ? "  Anti-Mosaic Strength" : "  アンチモザイク強度"));
            }
            EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(TexZeroAvatarOptimizer.EnableImportanceUvRepack)),
                new GUIContent(en ? "Importance UV Repack (0 GPU Cost)" : "重要度ベース UV リパック（GPU 負荷増なし）"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(TexZeroAvatarOptimizer.UvRepackChannelMode)),
                new GUIContent(en ? "UV Repack Channel (Auto UV0 / UV3)" : "UV リパック出力先（自動 UV0 / UV3）"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(TexZeroAvatarOptimizer.EnableActiveUvCrop)),
                new GUIContent(en ? "Active-UV Tight Crop" : "未使用 UV 余白の自動クロップ"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(TexZeroAvatarOptimizer.FastForwardAdd)),
                new GUIContent(en ? "Fast ForwardAdd Lighting" : "ポイントライト高速化（Fast ForwardAdd）"));

            EditorGUI.BeginChangeCheck();
            SerializedProperty stripProp = serializedObject.FindProperty(nameof(TexZeroAvatarOptimizer.StripUnusedShaderVariantsOnBuild));
            EditorGUILayout.PropertyField(stripProp, new GUIContent(en ? "Strip Unused Shader Variants" : "未使用シェーダーバリアント削減"));
            SerializedProperty stripLowAddProp = serializedObject.FindProperty(nameof(TexZeroAvatarOptimizer.StripLowPriorityAddVariants));
            EditorGUILayout.PropertyField(stripLowAddProp, new GUIContent(en ? "Strip Low-Priority ForwardAdd Cookie Variants" : "低優先 ForwardAdd Cookie バリアント削減"));
            if (EditorGUI.EndChangeCheck())
            {
                TexZeroShaderVariantStripper.Enabled = stripProp.boolValue;
                TexZeroShaderVariantStripper.StripLowPriorityAddVariants = stripLowAddProp.boolValue;
            }

            EditorGUILayout.Space(4);
            _showHighResOptions = EditorGUILayout.Foldout(
                _showHighResOptions,
                en ? "High-Res Expression & CrispColorBoundary (SuperRes / MicroNormal / ProcDetail / Crisp v2)"
                   : "高解像度表現 ＆ 輪郭クッキリ設定（SuperRes / MicroNormal / 微細質感 / Crisp v2）",
                true);
            if (_showHighResOptions)
            {
                EditorGUI.indentLevel++;
                EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(TexZeroAvatarOptimizer.GpuPerfTier)),
                    new GUIContent(en ? "GPU Perf Tier" : "GPU 高速化ティア"));
                EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(TexZeroAvatarOptimizer.EnableCrispColorBoundary)),
                    new GUIContent(en ? "CrispColorBoundary (Sharp Color Edges)" : "色境界クッキリ化（CrispColorBoundary）"));
                EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(TexZeroAvatarOptimizer.CrispBoundaryVersion)),
                    new GUIContent(en ? "Crisp Algorithm (v1 / v2)" : "輪郭アルゴリズム（v1 / v2）"));
                EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(TexZeroAvatarOptimizer.CrispEdgeStrength)),
                    new GUIContent(en ? "Crisp Edge Strength" : "輪郭クッキリ強度"));
                EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(TexZeroAvatarOptimizer.CrispEdgeThreshold)),
                    new GUIContent(en ? "Crisp Color-Diff Threshold (Skin Protection)" : "肌保護しきい値（色差）"));
                EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(TexZeroAvatarOptimizer.SuperResMode)),
                    new GUIContent(en ? "Super-Res Mode" : "超解像モード"));
                if (optimizer.SuperResMode != TexZeroSuperResMode.Off)
                {
                    EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(TexZeroAvatarOptimizer.SuperResStrength)),
                        new GUIContent(en ? "Super-Res Strength" : "超解像強度"));
                }
                EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(TexZeroAvatarOptimizer.MicroNormalStrength)),
                    new GUIContent(en ? "Micro-Normal Strength" : "マイクロ法線強度"));
                EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(TexZeroAvatarOptimizer.ProceduralDetailMode)),
                    new GUIContent(en ? "Procedural Micro-Detail" : "プロシージャル微細質感"));
                if (optimizer.ProceduralDetailMode != TexZeroProceduralDetailMode.Off)
                {
                    EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(TexZeroAvatarOptimizer.ProceduralDetailStrength)),
                        new GUIContent(en ? "Procedural Detail Strength" : "微細質感強度"));
                }
                EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(TexZeroAvatarOptimizer.ProceduralDetailFastApprox)),
                    new GUIContent(en ? "Parabolic Fast Wave Approx" : "高速放物線近似（sin/cos ゼロ）"));
                EditorGUI.indentLevel--;
            }

            EditorGUILayout.Space(2);
            _showSecondaryPolicies = EditorGUILayout.Foldout(
                _showSecondaryPolicies,
                en ? "Protection Guards & Secondary Texture Policies"
                   : "自動保護ガード ＆ セカンダリテクスチャ方針",
                true);
            if (_showSecondaryPolicies)
            {
                EditorGUI.indentLevel++;
                EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(TexZeroAvatarOptimizer.RespectAnimatorGuards)),
                    new GUIContent(en ? "Respect Animator Guards (FX / Gesture / MA)" : "Animator ガード有効（FX / Gesture / MA 自動保護）"));
                EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(TexZeroAvatarOptimizer.ProtectUnsupportedLilToonFeatures)),
                    new GUIContent(en ? "Auto-Protect Unsupported Special lilToon Features" : "未対応の特殊 lilToon 機能を自動保護"));
                EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(TexZeroAvatarOptimizer.ProtectDelicatePartsInAuto)),
                    new GUIContent(en ? "Protect Delicate Parts in Auto Mode" : "Auto モード時に顔・瞳を保護"));
                EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(TexZeroAvatarOptimizer.FoldConstantSecondarySlots)),
                    new GUIContent(en ? "Fold Constant Secondary Slots" : "単色セカンダリを定数へ畳み込み"));

                if (optimizer.OptimizationProfile != TexZeroOptimizationProfile.Custom)
                {
                    ResolvedProfilePolicies active = optimizer.ResolveProfilePolicies();
                    EditorGUILayout.HelpBox(
                        en ? $"Active Profile '{optimizer.OptimizationProfile}': Masks={active.SecondaryMaskPolicy}, Emission={active.EmissionPolicy}, Normals={active.NormalPolicy}. Switch Profile to 'Custom' to edit."
                           : $"現在のプロファイル「{optimizer.OptimizationProfile}」の既定方針が適用中です（Masks={active.SecondaryMaskPolicy} / Emission={active.EmissionPolicy} / Normals={active.NormalPolicy}）。個別変更する場合はプロファイルを Custom にしてください。",
                        MessageType.None);
                }
                else
                {
                    EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(TexZeroAvatarOptimizer.DefaultSecondaryMaskPolicy)));
                    EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(TexZeroAvatarOptimizer.DefaultEmissionPolicy)));
                    EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(TexZeroAvatarOptimizer.DefaultNormalPolicy)));
                }
                EditorGUI.indentLevel--;
            }

            EditorGUILayout.Space(2);
            _showPreBakeCache = EditorGUILayout.Foldout(
                _showPreBakeCache,
                en ? "Pre-Bake Cache & Auto Thresholds (0 MB Baked Modes)"
                   : "事前ベイクキャッシュ ＆ Auto しきい値（極限 0MB モード用）",
                true);
            if (_showPreBakeCache)
            {
                EditorGUI.indentLevel++;
                EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(TexZeroAvatarOptimizer.AllowBlockShadersInAuto)));
                EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(TexZeroAvatarOptimizer.AllowPackedPaletteInAuto)));
                EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(TexZeroAvatarOptimizer.AllowVertexColorInAuto)));
                EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(TexZeroAvatarOptimizer.PackedPaletteMissingFallback)));
                EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(TexZeroAvatarOptimizer.BakedShaderCache)));
                EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(TexZeroAvatarOptimizer.PreBakeOutputFolder)));
                if (GUILayout.Button(en ? "Run Pre-Bake for All Eligible Materials" : "事前ベイク一括実行（0MB Baked モード）", GUILayout.Height(24)))
                {
                    int count = TexZeroPackedShaderBaker.PreBakeAllEligibleMaterials(optimizer);
                    Debug.Log($"[TexZero] Pre-baked {count} SM 5.0 shader asset(s).");
                    ScanAvatar(optimizer);
                    SceneView.RepaintAll();
                }
                EditorGUI.indentLevel--;
            }

            EditorGUILayout.EndVertical();
        }

        private void DrawPerMaterialFoldout(TexZeroAvatarOptimizer optimizer, bool en)
        {
            _showPerMaterial = EditorGUILayout.Foldout(
                _showPerMaterial,
                en ? $"Per-Material Overrides & 2D Preview ({_rows.Count} materials)"
                   : $"マテリアル個別上書き ＆ 2D プレビュー（{_rows.Count} 件）",
                true,
                EditorStyles.foldoutHeader);

            if (!_showPerMaterial) return;

            if (_rows.Count == 0)
            {
                EditorGUILayout.HelpBox(
                    en ? "No convertible lilToon materials found under this avatar."
                       : "このアバター配下に変換対象の lilToon マテリアルが見つかりませんでした。",
                    MessageType.Info);
                return;
            }

            string[] modeLabels = en ? AllModeLabelsEn : AllModeLabelsJa;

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
                    EditorGUILayout.ObjectField(row.Material, typeof(Material), false, GUILayout.MinWidth(100));
                }

                int curIdx = Array.IndexOf(AllModeValues, currentMode);
                if (curIdx < 0) curIdx = 0;
                EditorGUI.BeginChangeCheck();
                int nextIdx = EditorGUILayout.Popup(curIdx, modeLabels, GUILayout.Width(210));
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

                if (GUILayout.Button(en ? "2D Preview" : "2D 確認", GUILayout.Width(70)))
                {
                    GeneratePreview(optimizer, row, plan);
                }
                EditorGUILayout.EndHorizontal();

                double origMb = VramEstimator.BytesToMegabytes(row.OriginalBytes);
                double estBlobKb = plan != null ? EstimatePlanBlobKb(plan, optimizer.QualityPreset) : 0.0;
                TexZeroBakedShaderEntry cacheEntry = (plan != null && optimizer.BakedShaderCache != null)
                    ? optimizer.BakedShaderCache.FindEntry(plan.CompositeBakeHash, plan.RenderVariant)
                    : null;
                if (cacheEntry != null && cacheEntry.TotalConstantBytes > 0)
                    estBlobKb = cacheEntry.TotalConstantBytes / 1024.0;

                string texDesc = row.MainTex != null
                    ? $"{row.MainTex.width}x{row.MainTex.height} ({origMb:F2} MB)"
                    : (en ? "No _MainTex" : "_MainTex なし");
                EditorGUILayout.LabelField(
                    $"  {texDesc}  |  {GetModeCharacteristicTag(effectiveMode, plan, en)}  |  ~{estBlobKb:F0} KB",
                    EditorStyles.miniLabel);

                DrawInlineModeOptions(optimizer, row, rule, effectiveMode, en);

                if (plan != null && plan.FeatureCompatibility != null && !plan.FeatureCompatibility.IsFullySupported)
                {
                    EditorGUILayout.BeginHorizontal();
                    MessageType msgType = plan.UnsupportedFeatureBlocked ? MessageType.Warning : MessageType.Info;
                    string prefix = plan.UnsupportedFeatureBlocked
                        ? (en ? "[AUTO-PROTECTED] " : "[自動保護] ")
                        : (en ? "[OVERRIDE ACTIVE] " : "[強制変換中] ");
                    EditorGUILayout.HelpBox($"{prefix}{plan.FeatureCompatibility.SkipCode}", msgType);
                    bool curIgnoreFeat = rule != null && rule.IgnoreUnsupportedFeatureGuard;
                    EditorGUI.BeginChangeCheck();
                    bool nextIgnoreFeat = GUILayout.Toggle(curIgnoreFeat, en ? "Force" : "強制変換", GUILayout.Width(76));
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
                    EditorGUILayout.HelpBox("[GUARD] " + row.Guard.BuildSummaryLabel(), MessageType.Info);
                    bool curIgnore = rule != null && rule.IgnoreAnimatorGuard;
                    EditorGUI.BeginChangeCheck();
                    bool nextIgnore = GUILayout.Toggle(curIgnore, en ? "Ignore" : "保護解除", GUILayout.Width(76));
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

                // Per-material High-Res / Crisp override
                bool curP9Override = rule != null && (rule.OverrideSuperRes || rule.OverrideMicroNormal || rule.OverrideProceduralDetail || rule.OverrideGpuPerfTier || rule.OverrideCrispColorBoundary);
                EditorGUI.BeginChangeCheck();
                bool nextP9Override = EditorGUILayout.ToggleLeft(
                    en ? "  Override High-Res / Crisp / GPU Tier" : "  高画質・輪郭・GPU ティアを個別上書き",
                    curP9Override,
                    EditorStyles.miniLabel);
                if (EditorGUI.EndChangeCheck())
                {
                    Undo.RecordObject(optimizer, "Toggle High-Res Per-Material Override");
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
                    var gTier = (TexZeroGpuPerfTier)EditorGUILayout.EnumPopup("    GPU Tier", rule.GpuPerfTier);
                    var srM = (TexZeroSuperResMode)EditorGUILayout.EnumPopup("    SuperRes", rule.SuperResMode);
                    float srS = EditorGUILayout.Slider("    SuperRes Strength", rule.SuperResStrength, 0f, 1f);
                    float mnS = EditorGUILayout.Slider("    MicroNormal", rule.MicroNormalStrength, 0f, 1f);
                    var pdM = (TexZeroProceduralDetailMode)EditorGUILayout.EnumPopup("    ProcDetail", rule.ProceduralDetailMode);
                    float pdS = EditorGUILayout.Slider("    ProcDetail Strength", rule.ProceduralDetailStrength, 0f, 1f);
                    bool pdFast = EditorGUILayout.Toggle("    Fast Wave Approx", rule.ProceduralDetailFastApprox);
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
                        Undo.RecordObject(optimizer, "Change Per-Material High-Res Options");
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

                // Per-material Secondary policy override
                bool curSecOverride = rule != null && rule.OverrideSecondaryPolicies;
                EditorGUI.BeginChangeCheck();
                bool nextSecOverride = EditorGUILayout.ToggleLeft(
                    en ? "  Override Secondary Texture Policies" : "  セカンダリテクスチャ方針を個別上書き",
                    curSecOverride,
                    EditorStyles.miniLabel);
                if (EditorGUI.EndChangeCheck())
                {
                    Undo.RecordObject(optimizer, "Toggle Secondary Policy Override");
                    TexZeroMaterialRule mutable = optimizer.GetOrCreateRule(row.Material);
                    mutable.OverrideSecondaryPolicies = nextSecOverride;
                    EditorUtility.SetDirty(optimizer);
                    ScanAvatar(optimizer);
                    SceneView.RepaintAll();
                }
                if (nextSecOverride && rule != null)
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
            TexZeroMode effectiveMode,
            bool en)
        {
            if (effectiveMode == TexZeroMode.Tex2DCrispEdge)
            {
                TexZeroTex2DTargetResolution curRes = optimizer.ResolveTex2DTargetResolution(rule);
                TexZeroCrispBoundaryVersion curVer = optimizer.ResolveCrispBoundaryVersion(rule);
                bool curDownSec = optimizer.ResolveTex2DCrispDownscaleSecondaries(rule);
                EditorGUILayout.BeginHorizontal();
                GUILayout.Space(12);
                EditorGUI.BeginChangeCheck();
                var nextRes = (TexZeroTex2DTargetResolution)EditorGUILayout.EnumPopup(en ? "Res" : "解像度", curRes, GUILayout.MinWidth(130));
                var nextVer = (TexZeroCrispBoundaryVersion)EditorGUILayout.EnumPopup("Crisp", curVer, GUILayout.MinWidth(120));
                bool nextDownSec = EditorGUILayout.ToggleLeft(en ? "Downscale Sec" : "セカンダリ縮小", curDownSec, GUILayout.Width(104));
                if (EditorGUI.EndChangeCheck())
                {
                    Undo.RecordObject(optimizer, "Change Per-Material Tex2DCrispEdge Options");
                    TexZeroMaterialRule mutable = optimizer.GetOrCreateRule(row.Material);
                    if (nextRes != curRes) { mutable.OverrideTex2DTargetResolution = true; mutable.Tex2DTargetResolution = nextRes; }
                    if (nextVer != curVer) { mutable.OverrideCrispColorBoundary = true; mutable.EnableCrispColorBoundary = true; mutable.CrispBoundaryVersion = nextVer; }
                    if (nextDownSec != curDownSec) { mutable.OverrideTex2DDownscaleSecondaries = true; mutable.DownscaleSecondarySlotsInTex2DCrispEdge = nextDownSec; }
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
                GUILayout.Space(12);
                EditorGUI.BeginChangeCheck();
                var nextFilter = (TexZeroBlockFilter)EditorGUILayout.EnumPopup("AA", curFilter, GUILayout.MinWidth(120));
                bool nextRepack = EditorGUILayout.ToggleLeft("UV Repack", curRepack, GUILayout.Width(80));
                TexZeroDataTexBudget nextDtBudget = curDtBudget;
                TexZeroMaxSourceResolution nextDtMaxRes = curDtMaxRes;
                if (isDataTex)
                {
                    nextDtBudget = (TexZeroDataTexBudget)EditorGUILayout.EnumPopup(curDtBudget, GUILayout.Width(96));
                    nextDtMaxRes = (TexZeroMaxSourceResolution)EditorGUILayout.EnumPopup(curDtMaxRes, GUILayout.Width(72));
                }
                TexZeroDctPreset curDct = rule != null ? rule.DctPreset : optimizer.DefaultDctPreset;
                TexZeroDctPreset nextDct = curDct;
                if (effectiveMode == TexZeroMode.BlockDctShader)
                {
                    nextDct = (TexZeroDctPreset)EditorGUILayout.EnumPopup(curDct, GUILayout.Width(110));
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
                GUILayout.Space(12);
                EditorGUI.BeginChangeCheck();
                var nextFilter = (TexZeroPaletteFilterMode)EditorGUILayout.EnumPopup("Filter", curFilter, GUILayout.MinWidth(200));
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

        private static string GetPresetDescription(TexZeroQuickPreset preset, bool en)
        {
            switch (preset)
            {
                case TexZeroQuickPreset.RecommendedHighQuality:
                    return en
                        ? "Zero pre-bake. Attach and upload as-is: cuts VRAM ~95% with native 2048px close-up fidelity and faster GPU frame time than original."
                        : "事前ベイク不要。アタッチしてそのままアップロードするだけで、近景高画質と描画高速化を両立しつつ VRAM を約 95% 削減します。";
                case TexZeroQuickPreset.BalancedUltraLight:
                    return en
                        ? "Zero pre-bake. Ultra-compact 128KB DataTex (~98.5% VRAM reduction) ideal for heavy avatars or crowded worlds."
                        : "事前ベイク不要。VRAM を約 98.5% 削減する超軽量構成。衣装が多いアバターや大人数ワールドに最適です。";
                case TexZeroQuickPreset.ExtremeZeroTexBaked:
                    return en
                        ? "Targets 0.00 MB texture memory by baking into SM 5.0 shaders. Click 'Pre-Bake Shaders' before upload."
                        : "テクスチャ容量 0.00 MB を目指す極限構成です。アップロード前に「事前ベイク一括実行」を 1 回押してください。";
                case TexZeroQuickPreset.Tex2DCrispEdge512:
                    return en
                        ? "Zero pre-bake. Safely downscales main & secondary textures to <= 512px (~90% VRAM reduction) with CrispEdge v2 edge sharpening."
                        : "事前ベイク不要。メイン＋法線・発光・マスクを 512px 以下へ一括縮小（約 90% 削減）しつつ、CrispEdge v2 で輪郭をクッキリ保ちます。";
                default:
                    return en
                        ? "Custom configuration active. Fine-tune any parameter inside Advanced Settings or Per-Material Overrides."
                        : "詳細設定またはマテリアル個別設定でカスタマイズ中です。いつでも上のプルダウンからプリセットへ戻せます。";
            }
        }

        private static string FormatFriendlyBackendName(TexZeroEncodingBackend requested, TexZeroResolvedBackend active, bool en)
        {
            if (active.UseGpu)
            {
                return en
                    ? $"GPU Compute ({(requested == TexZeroEncodingBackend.Auto ? "Auto" : "Forced")}: {SystemInfo.graphicsDeviceName})"
                    : $"GPU 高速処理（{(requested == TexZeroEncodingBackend.Auto ? "自動" : "強制")}・{SystemInfo.graphicsDeviceName}）";
            }
            return en
                ? $"CPU Deterministic ({(requested == TexZeroEncodingBackend.CpuDeterministic ? "Selected" : "Auto Fallback")})"
                : $"CPU 処理（{(requested == TexZeroEncodingBackend.CpuDeterministic ? "指定" : "自動フォールバック")}）";
        }

        private static string BuildFriendlySkipExplanation(TexZeroSkippedMaterialEntry s, bool en)
        {
            if (s == null) return string.Empty;
            switch (s.Category)
            {
                case TexZeroSkipCategory.EffectRenderer:
                    return en
                        ? $"{s.MaterialName}: Auto-protected (Particle/Trail/Effect renderer)"
                        : $"{s.MaterialName}：パーティクル・エフェクト用レンダラーのため自動保護";
                case TexZeroSkipCategory.SpecialLilToonVariant:
                {
                    string variant = ExtractParenthesized(s.SkipCode);
                    return en
                        ? $"{s.MaterialName}: Auto-protected (special lilToon shader: {variant})"
                        : $"{s.MaterialName}：特殊シェーダー（{variant}）のため自動保護";
                }
                case TexZeroSkipCategory.UnsupportedLilToonFeature:
                {
                    string feat = ExtractParenthesized(s.SkipCode);
                    return en
                        ? $"{s.MaterialName}: Auto-protected (special feature: {feat})"
                        : $"{s.MaterialName}：特殊機能（{feat}）のため自動保護";
                }
                case TexZeroSkipCategory.NonLilToonShader:
                default:
                    return en
                        ? $"{s.MaterialName}: Kept untouched (non-lilToon shader: {s.ShaderName})"
                        : $"{s.MaterialName}：lilToon 以外のシェーダー（{s.ShaderName}）のためそのまま維持";
            }
        }

        private static string BuildFullTierFeatureList(TexZeroLilToonFeatureSnapshot snap)
        {
            if (snap == null) return string.Empty;
            var list = new List<string>(6);
            if (snap.UseGlitter || snap.GlitterAnimated) list.Add("Glitter");
            if (snap.UseDissolve || snap.UseMain2ndDissolve || snap.UseMain3rdDissolve || snap.DissolveAnimated) list.Add("Dissolve");
            if (snap.UseAudioLink || snap.AudioLinkAnimated) list.Add("AudioLink");
            if (snap.UseBump2ndMap || snap.Bump2ndAnimated) list.Add("Normal2nd");
            if (snap.UseMatCap2nd || snap.MatCap2ndAnimated) list.Add("MatCap2nd");
            if (snap.UseEmission2nd || snap.Emission2ndAnimated) list.Add("Emission2nd");
            return list.Count > 0 ? string.Join(" / ", list) : "Full";
        }

        private static string ExtractParenthesized(string code)
        {
            if (string.IsNullOrEmpty(code)) return string.Empty;
            int lp = code.IndexOf('(');
            int rp = code.LastIndexOf(')');
            if (lp >= 0 && rp > lp + 1)
                return code.Substring(lp + 1, rp - lp - 1);
            return code;
        }

        private int CountMissingPreBakes(TexZeroAvatarOptimizer optimizer, out int totalPreBakeNeeded)
        {
            int missing = 0;
            totalPreBakeNeeded = 0;
            for (int i = 0; i < _rows.Count; i++)
            {
                TexZeroMaterialBakePlan plan = _rows[i].Plan;
                if (plan == null || !plan.NeedsBakedBlobShader) continue;
                totalPreBakeNeeded++;
                Shader cached = optimizer.BakedShaderCache != null
                    ? optimizer.BakedShaderCache.FindBakedShader(plan.CompositeBakeHash, plan.RenderVariant)
                    : null;
                if (cached == null) missing++;
            }
            return missing;
        }

        private double EstimateFinalAvatarVramMb(TexZeroAvatarOptimizer optimizer, long totalOrigBytes)
        {
            if (_rows.Count == 0)
                return VramEstimator.BytesToMegabytes(totalOrigBytes);

            double eligibleOrigMb = 0.0;
            double eligibleFinalMb = 0.0;

            for (int i = 0; i < _rows.Count; i++)
            {
                MaterialScanRow row = _rows[i];
                double rowOrigMb = VramEstimator.BytesToMegabytes(row.OriginalBytes);
                eligibleOrigMb += rowOrigMb;
                TexZeroMaterialBakePlan plan = row.Plan;
                if (plan == null || plan.EffectiveMainMode == TexZeroMode.KeepTexture)
                {
                    eligibleFinalMb += rowOrigMb;
                }
                else if (plan.UsesDataTexture)
                {
                    eligibleFinalMb += EstimatePlanBlobKb(plan, optimizer.QualityPreset) / 1024.0;
                }
                else if (plan.EffectiveMainMode == TexZeroMode.Tex2DCrispEdge)
                {
                    int targetDim = plan.Tex2DTargetResolution == TexZeroTex2DTargetResolution.Max256 ? 256
                                  : (plan.Tex2DTargetResolution == TexZeroTex2DTargetResolution.Max512 ? 512
                                  : (plan.Tex2DTargetResolution == TexZeroTex2DTargetResolution.Max1024 ? 1024 : 0));
                    if (targetDim > 0 && row.MainTex != null && row.MainTex.width > targetDim)
                    {
                        double ratio = (double)targetDim / Math.Max(row.MainTex.width, row.MainTex.height);
                        double areaScale = ratio * ratio;
                        eligibleFinalMb += plan.DownscaleSecondarySlotsInTex2DCrispEdge
                            ? rowOrigMb * areaScale
                            : rowOrigMb * 0.55;
                    }
                    else
                    {
                        eligibleFinalMb += rowOrigMb;
                    }
                }
                // Baked 0MB / SolidColor / 2DGS / MLP / VCol -> 0.00 MB texture VRAM
            }

            double untouchedMb = Math.Max(0.0, VramEstimator.BytesToMegabytes(totalOrigBytes) - eligibleOrigMb);
            return untouchedMb + eligibleFinalMb;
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
                if (sp.IsNormalMap || sp.IsColorBc1) kb += 8.0;
                else kb += 4.5;
            }
            return Math.Min(60.0, kb);
        }

        private static string GetModeCharacteristicTag(TexZeroMode mode, TexZeroMaterialBakePlan plan, bool en)
        {
            switch (mode)
            {
                case TexZeroMode.KeepTexture: return en ? "Keep Original" : "元テクスチャ保持";
                case TexZeroMode.Tex2DCrispEdge:
                    return plan != null
                        ? $"Tex2D {plan.Tex2DTargetResolution} + Crisp {(plan.CrispBoundaryVersion == TexZeroCrispBoundaryVersion.V2_DualDiagLineart ? "v2" : "v1")}"
                        : "Tex2D + CrispEdge";
                case TexZeroMode.SolidColor: return en ? "SolidColor (0 KB)" : "単色 (0 KB)";
                case TexZeroMode.YCoCgResidualDataTex:
                    return plan != null ? $"DataTex YCoCg ({plan.DataTexBudget}, {plan.DataTexMaxSourceResolution})" : "DataTex YCoCg";
                case TexZeroMode.AdaptiveVqBc1DataTex:
                    return plan != null ? $"DataTex AVQ ({plan.DataTexBudget}, {plan.DataTexMaxSourceResolution})" : "DataTex AVQ";
                case TexZeroMode.AutoHybridDataTex:
                    return plan != null ? $"AutoHybrid DataTex ({plan.DataTexBudget})" : "AutoHybrid DataTex";
                case TexZeroMode.HybridFaceTex2D_DataTexRest:
                    return plan != null ? $"Face Tex2D + DataTex ({plan.DataTexBudget})" : "Face Tex2D + DataTex";
                default:
                    return mode.ToString();
            }
        }

        private void DrawPreviewPanel(bool en)
        {
            EditorGUILayout.BeginVertical("box");
            EditorGUILayout.LabelField(
                (en ? "2D Texture Comparison: " : "2D テクスチャ比較：") + (_previewMaterial != null ? _previewMaterial.name : ""),
                EditorStyles.boldLabel);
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
