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
        private sealed class MaterialScanRow
        {
            public Material Material;
            public Texture2D MainTex;
            public long OriginalBytes;
            public AutoModeDecision AutoDecision;
            public string ContentHash;
            public LilToonRenderVariant Variant;
        }

        private readonly List<MaterialScanRow> _rows = new List<MaterialScanRow>();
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

            EditorGUILayout.LabelField("TexZero NDMF — lilToon Texture-to-Shader Optimizer", EditorStyles.boldLabel);

            DrawSummaryBox(optimizer);
            EditorGUILayout.Space(4);

            // Global settings
            EditorGUILayout.BeginVertical("box");
            EditorGUILayout.LabelField("Global Settings", EditorStyles.boldLabel);
            EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(TexZeroAvatarOptimizer.OptimizationProfile)));
            EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(TexZeroAvatarOptimizer.QualityPreset)));
            EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(TexZeroAvatarOptimizer.DefaultMainTexMode)));
            EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(TexZeroAvatarOptimizer.DefaultPaletteFilter)));
            EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(TexZeroAvatarOptimizer.ProtectDelicatePartsInAuto)));
            EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(TexZeroAvatarOptimizer.FoldConstantSecondarySlots)));
            EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(TexZeroAvatarOptimizer.AllowPackedPaletteInAuto)));
            EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(TexZeroAvatarOptimizer.AllowVertexColorInAuto)));
            EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(TexZeroAvatarOptimizer.PackedPaletteMissingFallback)));
            EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(TexZeroAvatarOptimizer.BakedShaderCache)));
            EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(TexZeroAvatarOptimizer.PreBakeOutputFolder)));
            EditorGUILayout.EndVertical();

            EditorGUILayout.Space(4);

            // Action toolbar
            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("Scan / Refresh Materials", GUILayout.Height(26)))
            {
                ScanAvatar(optimizer);
            }
            if (GUILayout.Button("Pre-Bake Packed Palette Shaders", GUILayout.Height(26)))
            {
                int count = TexZeroPackedShaderBaker.PreBakeAllEligibleMaterials(optimizer);
                Debug.Log($"[TexZero] Pre-baked {count} PackedPaletteShader asset(s).");
                ScanAvatar(optimizer);
            }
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
                EditorUtility.SetDirty(optimizer);
            }
        }

        private void DrawSummaryBox(TexZeroAvatarOptimizer optimizer)
        {
            long totalOrig = 0;
            long totalSaved = 0;
            int missingPreBakes = 0;

            for (int i = 0; i < _rows.Count; i++)
            {
                MaterialScanRow row = _rows[i];
                totalOrig += row.OriginalBytes;
                TexZeroMode mode = ResolveEffectiveMode(optimizer, row);
                if (mode != TexZeroMode.KeepTexture && row.MainTex != null)
                {
                    totalSaved += TexZeroTextureReader.EstimateTextureMemoryBytes(row.MainTex);
                }
                if (mode == TexZeroMode.PackedPaletteShader)
                {
                    Shader cached = optimizer.BakedShaderCache != null
                        ? optimizer.BakedShaderCache.FindBakedShader(row.ContentHash, row.Variant)
                        : null;
                    if (cached == null) missingPreBakes++;
                }
            }

            double origMb = VramEstimator.BytesToMegabytes(totalOrig);
            double savedMb = VramEstimator.BytesToMegabytes(totalSaved);
            double pct = totalOrig > 0 ? (100.0 * totalSaved / totalOrig) : 0.0;

            EditorGUILayout.BeginVertical("helpbox");
            EditorGUILayout.LabelField($"Detected lilToon Materials: {_rows.Count}", EditorStyles.boldLabel);
            EditorGUILayout.LabelField($"Estimated Texture Memory: {origMb:F2} MB  ->  {(origMb - savedMb):F2} MB  (Save {savedMb:F2} MB / {pct:F1}%)");
            if (missingPreBakes > 0)
            {
                EditorGUILayout.HelpBox(
                    $"{missingPreBakes} material(s) use PackedPaletteShader without a pre-baked cache entry. Click 'Pre-Bake Packed Palette Shaders' before upload, otherwise NDMF will safely fall back to {optimizer.PackedPaletteMissingFallback}.",
                    MessageType.Warning);
            }
            EditorGUILayout.EndVertical();
        }

        private void DrawMaterialTable(TexZeroAvatarOptimizer optimizer)
        {
            EditorGUILayout.LabelField("Per-Material Optimization Rules", EditorStyles.boldLabel);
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
                TexZeroMode effectiveMode = ResolveEffectiveMode(optimizer, row);

                EditorGUILayout.BeginVertical("box");
                EditorGUILayout.BeginHorizontal();
                using (new EditorGUI.DisabledScope(true))
                {
                    EditorGUILayout.ObjectField(row.Material, typeof(Material), false, GUILayout.MinWidth(130));
                }

                EditorGUI.BeginChangeCheck();
                var nextMode = (TexZeroMode)EditorGUILayout.EnumPopup(currentMode, GUILayout.Width(145));
                if (EditorGUI.EndChangeCheck())
                {
                    Undo.RecordObject(optimizer, "Change TexZero Material Mode");
                    TexZeroMaterialRule mutable = optimizer.GetOrCreateRule(row.Material);
                    mutable.MainTexMode = nextMode;
                    EditorUtility.SetDirty(optimizer);
                }

                if (GUILayout.Button("Preview", GUILayout.Width(64)))
                {
                    GeneratePreview(optimizer, row, effectiveMode);
                }
                EditorGUILayout.EndHorizontal();

                string texDesc = row.MainTex != null
                    ? $"{row.MainTex.width}x{row.MainTex.height} ({VramEstimator.BytesToMegabytes(row.OriginalBytes):F2} MB)"
                    : "No _MainTex";
                string recDesc = row.AutoDecision != null
                    ? $"Recommended: {row.AutoDecision.RecommendedMode} (~{row.AutoDecision.EstimatedPsnrDb:F0} dB)"
                    : "N/A";
                EditorGUILayout.LabelField($"  {texDesc}  |  {recDesc}  |  Variant: {row.Variant}", EditorStyles.miniLabel);

                if (effectiveMode == TexZeroMode.PackedPaletteShader)
                {
                    EditorGUILayout.BeginHorizontal();
                    Shader cached = optimizer.BakedShaderCache != null
                        ? optimizer.BakedShaderCache.FindBakedShader(row.ContentHash, row.Variant)
                        : null;
                    string status = cached != null ? "Pre-Baked: READY" : "Pre-Baked: MISSING (will fallback)";
                    EditorGUILayout.LabelField("  PackedPalette Cache: " + status, EditorStyles.miniLabel);
                    TexZeroPaletteFilterMode curFilter = rule != null ? rule.PaletteFilter : optimizer.DefaultPaletteFilter;
                    EditorGUI.BeginChangeCheck();
                    var nextFilter = (TexZeroPaletteFilterMode)EditorGUILayout.EnumPopup(curFilter, GUILayout.Width(96));
                    if (EditorGUI.EndChangeCheck())
                    {
                        Undo.RecordObject(optimizer, "Change TexZero Palette Filter");
                        TexZeroMaterialRule mutable = optimizer.GetOrCreateRule(row.Material);
                        mutable.PaletteFilter = nextFilter;
                        EditorUtility.SetDirty(optimizer);
                    }
                    EditorGUILayout.EndHorizontal();
                }
                EditorGUILayout.EndVertical();
            }
        }

        private void DrawPreviewPanel()
        {
            EditorGUILayout.BeginVertical("box");
            EditorGUILayout.LabelField($"Preview Comparison: {(_previewMaterial != null ? _previewMaterial.name : "")}", EditorStyles.boldLabel);
            EditorGUILayout.LabelField(_previewStats ?? string.Empty, EditorStyles.miniLabel);
            Rect r = GUILayoutUtility.GetRect(260, 136);
            float size = Mathf.Min(128f, (r.width - 16f) * 0.5f);
            GUI.DrawTexture(new Rect(r.x, r.y, size, size), _previewOrigTex, ScaleMode.ScaleToFit);
            GUI.DrawTexture(new Rect(r.x + size + 12f, r.y, size, size), _previewDecodedTex, ScaleMode.ScaleToFit);
            EditorGUILayout.EndVertical();
        }

        private void GeneratePreview(TexZeroAvatarOptimizer optimizer, MaterialScanRow row, TexZeroMode mode)
        {
            if (row.MainTex == null) return;
            RgbaImage img = TexZeroTextureReader.ReadRgbaImage(row.MainTex, 128);
            if (img == null) return;

            TexZeroPresetSettings preset = TexZeroPresetSettings.ForPreset(optimizer.QualityPreset);
            RgbaImage decoded;
            double encodeMs = 0;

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
                    decoded = PackedPaletteEncoder.Decode(p, img.Width, img.Height, false);
                    encodeMs = p.EncodeTimeMs;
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
            _previewStats = $"Mode: {mode} | PSNR: {qm.PsnrRgbDb:F2} dB | SSIM: {qm.Ssim:F4} | Encode: {encodeMs:F1} ms";
            Repaint();
        }

        private TexZeroMode ResolveEffectiveMode(TexZeroAvatarOptimizer optimizer, MaterialScanRow row)
        {
            TexZeroMaterialRule rule = optimizer.FindRuleForMaterial(row.Material);
            TexZeroMode mode = rule != null ? rule.MainTexMode : optimizer.DefaultMainTexMode;
            if (mode == TexZeroMode.Auto)
            {
                if (optimizer.IsDelicateProtectedMaterial(row.Material, row.MainTex))
                    return TexZeroMode.KeepTexture;
                if (row.AutoDecision != null)
                    return row.AutoDecision.RecommendedMode;
            }
            return mode;
        }

        private void ScanAvatar(TexZeroAvatarOptimizer optimizer)
        {
            _rows.Clear();
            _scanned = true;
            if (optimizer == null) return;

            Renderer[] renderers = optimizer.GetComponentsInChildren<Renderer>(true);
            var seen = new HashSet<Material>();
            AutoThresholds thresholds = optimizer.BuildAutoThresholds();

            for (int r = 0; r < renderers.Length; r++)
            {
                Material[] mats = renderers[r].sharedMaterials;
                if (mats == null) continue;
                for (int i = 0; i < mats.Length; i++)
                {
                    Material m = mats[i];
                    if (m == null || !seen.Add(m) || !TexZeroShaderResolver.IsLilToonCompatible(m.shader)) continue;

                    Texture2D mainTex = m.HasProperty("_MainTex") ? m.GetTexture("_MainTex") as Texture2D : null;
                    AutoModeDecision decision = null;
                    string hash = string.Empty;
                    if (mainTex != null)
                    {
                        RgbaImage img = TexZeroTextureReader.ReadRgbaImage(mainTex, 128);
                        if (img != null)
                        {
                            decision = ImageAnalyzer.DecideAutoMode(
                                img, mainTex.width, mainTex.height, true, thresholds,
                                TexZeroTextureReader.InferMemoryFormat(mainTex), mainTex.mipmapCount > 1);
                            hash = img.ComputeContentHashHex();
                        }
                    }

                    _rows.Add(new MaterialScanRow
                    {
                        Material = m,
                        MainTex = mainTex,
                        OriginalBytes = TexZeroMaterialConverter.MeasureMaterialTextureBytes(m),
                        AutoDecision = decision,
                        ContentHash = hash,
                        Variant = TexZeroShaderResolver.ClassifyVariant(m)
                    });
                }
            }
        }
    }
}
