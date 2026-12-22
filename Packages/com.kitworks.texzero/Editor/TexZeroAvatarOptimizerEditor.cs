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

            EditorGUILayout.LabelField("TexZero NDMF Phase 3 — High-Fidelity Texture-to-Shader Optimizer", EditorStyles.boldLabel);

            DrawQuickPresetBar(optimizer);
            EditorGUILayout.Space(4);
            DrawSummaryBox(optimizer);
            EditorGUILayout.Space(4);

            // Global & Secondary Policy Settings
            EditorGUILayout.BeginVertical("box");
            EditorGUILayout.LabelField("Optimization Profile & Protection", EditorStyles.boldLabel);
            EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(TexZeroAvatarOptimizer.OptimizationProfile)));
            EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(TexZeroAvatarOptimizer.QualityPreset)));
            EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(TexZeroAvatarOptimizer.DefaultMainTexMode)));
            EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(TexZeroAvatarOptimizer.DefaultPaletteFilter)));
            EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(TexZeroAvatarOptimizer.RespectAnimatorGuards)));
            EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(TexZeroAvatarOptimizer.ProtectDelicatePartsInAuto)));
            EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(TexZeroAvatarOptimizer.EnableActiveUvCrop)));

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
            if (GUILayout.Button("Scan / Refresh", GUILayout.Height(26)))
            {
                ScanAvatar(optimizer);
            }
            if (GUILayout.Button("Pre-Bake Shaders (BC1/VQ-BC1/Masks)", GUILayout.Height(26)))
            {
                int count = TexZeroPackedShaderBaker.PreBakeAllEligibleMaterials(optimizer);
                Debug.Log($"[TexZero] Pre-baked {count} SM 5.0 shader asset(s).");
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
                ScanAvatar(optimizer);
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
            }
            if (DrawPresetButton("High Compression", optimizer.OptimizationProfile == TexZeroOptimizationProfile.HighCompression))
            {
                Undo.RecordObject(optimizer, "Apply High Compression Preset");
                optimizer.ApplyProfileDefaultsToCustomFields(TexZeroOptimizationProfile.HighCompression);
                EditorUtility.SetDirty(optimizer);
                ScanAvatar(optimizer);
            }
            if (DrawPresetButton("Extreme ZeroTex", optimizer.OptimizationProfile == TexZeroOptimizationProfile.ExtremeZeroTex))
            {
                Undo.RecordObject(optimizer, "Apply Extreme ZeroTex Preset");
                optimizer.ApplyProfileDefaultsToCustomFields(TexZeroOptimizationProfile.ExtremeZeroTex);
                EditorUtility.SetDirty(optimizer);
                ScanAvatar(optimizer);
            }
            EditorGUILayout.EndHorizontal();
        }

        private static bool DrawPresetButton(string label, bool active)
        {
            Color prev = GUI.backgroundColor;
            if (active) GUI.backgroundColor = new Color(0.45f, 0.80f, 1.0f);
            bool clicked = GUILayout.Button(label, GUILayout.Height(24));
            GUI.backgroundColor = prev;
            return clicked;
        }

        private void DrawSummaryBox(TexZeroAvatarOptimizer optimizer)
        {
            long totalOrig = TexZeroMaterialConverter.MeasureAvatarUniqueTextureBytes(optimizer.gameObject, out int uniqueTexCount);
            int missingPreBakes = 0;
            int guardedCount = 0;

            for (int i = 0; i < _rows.Count; i++)
            {
                MaterialScanRow row = _rows[i];
                if (row.Guard != null && row.Guard.HasAnyGuard) guardedCount++;
                if (row.Plan != null && row.Plan.NeedsBakedBlobShader)
                {
                    Shader cached = optimizer.BakedShaderCache != null
                        ? optimizer.BakedShaderCache.FindBakedShader(row.Plan.CompositeBakeHash, row.Plan.RenderVariant)
                        : null;
                    if (cached == null) missingPreBakes++;
                }
            }

            bool previewOn = TexZeroPreviewFilter.PreviewToggleNode.IsEnabled.Value;
            int scannedClips = _lastGuardScan != null ? _lastGuardScan.ScannedClips : 0;

            EditorGUILayout.BeginVertical("helpbox");
            EditorGUILayout.LabelField(
                $"Materials: {_rows.Count}  |  Current Unique Textures: {uniqueTexCount} ({VramEstimator.BytesToMegabytes(totalOrig):F2} MB)",
                EditorStyles.boldLabel);
            EditorGUILayout.LabelField(
                $"NDMF Live Preview: {(previewOn ? "ACTIVE (Scene/Game)" : "DISABLED")}  |  Animator Guard: {(optimizer.RespectAnimatorGuards ? "ON" : "OFF")} ({guardedCount} guarded / {scannedClips} clips)",
                EditorStyles.miniLabel);
            if (missingPreBakes > 0)
            {
                EditorGUILayout.HelpBox(
                    $"{missingPreBakes} material(s) require Pre-Baked SM 5.0 shaders (BlockBC1/VQ-BC1/Secondary). Click 'Pre-Bake Shaders' before build/preview, otherwise TexZero safely falls back to {optimizer.PackedPaletteMissingFallback}.",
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
                TexZeroMaterialBakePlan plan = row.Plan;

                EditorGUILayout.BeginVertical("box");
                EditorGUILayout.BeginHorizontal();
                using (new EditorGUI.DisabledScope(true))
                {
                    EditorGUILayout.ObjectField(row.Material, typeof(Material), false, GUILayout.MinWidth(120));
                }

                EditorGUI.BeginChangeCheck();
                var nextMode = (TexZeroMode)EditorGUILayout.EnumPopup(currentMode, GUILayout.Width(138));
                if (EditorGUI.EndChangeCheck())
                {
                    Undo.RecordObject(optimizer, "Change TexZero Material Mode");
                    TexZeroMaterialRule mutable = optimizer.GetOrCreateRule(row.Material);
                    mutable.MainTexMode = nextMode;
                    EditorUtility.SetDirty(optimizer);
                    ScanAvatar(optimizer);
                    EditorGUILayout.EndHorizontal();
                    EditorGUILayout.EndVertical();
                    return;
                }

                if (GUILayout.Button("2D Preview", GUILayout.Width(76)))
                {
                    GeneratePreview(optimizer, row, plan != null ? plan.EffectiveMainMode : currentMode);
                }
                EditorGUILayout.EndHorizontal();

                string texDesc = row.MainTex != null
                    ? $"{row.MainTex.width}x{row.MainTex.height} ({VramEstimator.BytesToMegabytes(row.OriginalBytes):F2} MB)"
                    : "No _MainTex";
                string effDesc = plan != null
                    ? $"Effective: {plan.EffectiveMainMode} | Sec: M={plan.MaskPolicy}, E={plan.EmissionPolicy}, N={plan.NormalPolicy}"
                    : "";
                EditorGUILayout.LabelField($"  {texDesc}  |  {effDesc}", EditorStyles.miniLabel);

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
                    }
                    EditorGUILayout.EndHorizontal();
                }

                if (plan != null && plan.NeedsBakedBlobShader)
                {
                    Shader cached = optimizer.BakedShaderCache != null
                        ? optimizer.BakedShaderCache.FindBakedShader(plan.CompositeBakeHash, plan.RenderVariant)
                        : null;
                    string status = cached != null ? "Pre-Baked: READY" : "Pre-Baked: MISSING";
                    string cropTag = plan.MainUvCrop.IsCropped ? $" | ActiveUV {plan.MainUvCrop.AreaFraction * 100f:F0}%" : "";
                    EditorGUILayout.LabelField(
                        $"  SM5.0 Cache ({plan.CompositeBakeHash}): {status}{cropTag} | BakedSec: {plan.BakedSecondarySlots.Count}",
                        EditorStyles.miniLabel);
                }

                // Per-material secondary override fold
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
                    }
                }
                EditorGUILayout.EndVertical();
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

        private void GeneratePreview(TexZeroAvatarOptimizer optimizer, MaterialScanRow row, TexZeroMode mode)
        {
            if (row.MainTex == null) return;
            int readSize = (mode == TexZeroMode.VqBc1Shader || mode == TexZeroMode.BlockBC1Shader) ? 256 : 128;
            RgbaImage img = TexZeroTextureReader.ReadRgbaImage(row.MainTex, readSize);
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
                    decoded = PackedPaletteEncoder.Decode(p, img.Width, img.Height, true);
                    encodeMs = p.EncodeTimeMs;
                    break;
                }
                case TexZeroMode.BlockBC1Shader:
                {
                    BlockBC1Result b = BlockBC1Encoder.Encode(img, preset.BlockBc1Resolution, preset.ShaderMaxConstantBytes);
                    decoded = BlockBC1Encoder.Decode(b, img.Width, img.Height, true);
                    encodeMs = b.EncodeTimeMs;
                    break;
                }
                case TexZeroMode.VqBc1Shader:
                {
                    VqBc1Result v = VqBc1Encoder.Encode(img, Math.Min(256, preset.VqBc1Resolution), Math.Min(1024, preset.VqBc1DictSize), preset.ShaderMaxConstantBytes);
                    decoded = VqBc1Encoder.Decode(v, img.Width, img.Height, true);
                    encodeMs = v.EncodeTimeMs;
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
