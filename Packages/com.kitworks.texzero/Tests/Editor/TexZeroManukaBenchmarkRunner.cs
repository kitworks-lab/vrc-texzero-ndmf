using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using KitWorks.TexZero.Core;
using KitWorks.TexZero.Editor;
using nadena.dev.ndmf;
using UnityEditor;
using UnityEngine;

namespace KitWorks.TexZero.Tests
{
    /// <summary>
    /// Real-avatar End-to-End NDMF + 3D GPU rendering benchmark (e.g., local MANUKA prefab in TexZero-Review).
    /// Produces a Markdown metrics report (docs/benchmarks/manuka_report.md) and a 3-angle 3D comparison PNG
    /// stored outside git (F:\earn-bot\unity-review\TexZero-Review\Benchmarks\manuka_3d_comparison.png).
    /// </summary>
    public static class TexZeroManukaBenchmarkRunner
    {
        private const string DefaultPrefabPath = "Assets/ThirdParty_LocalOnly/MANUKA/Prefab/MANUKA_lilToon.prefab";

        public static void RunFromCommandLine()
        {
            string prefabPath = Environment.GetEnvironmentVariable("TEXZERO_AVATAR_PREFAB");
            if (string.IsNullOrEmpty(prefabPath)) prefabPath = DefaultPrefabPath;

            string reportOut = Environment.GetEnvironmentVariable("TEXZERO_MANUKA_REPORT_OUT");
            if (string.IsNullOrEmpty(reportOut)) reportOut = Path.GetFullPath("manuka_report.md");

            string imageOut = Environment.GetEnvironmentVariable("TEXZERO_MANUKA_IMAGE_OUT");
            if (string.IsNullOrEmpty(imageOut)) imageOut = Path.GetFullPath("Benchmarks/manuka_3d_comparison.png");

            Run(prefabPath, reportOut, imageOut);
        }

        private sealed class AvatarRunMetrics
        {
            public string Label;
            public long UniqueTextureBytes;
            public int UniqueTextureCount;
            public int ActiveTriangles;
            public int TotalBlendShapes;
            public int ShaderErrors;
            public int ShaderWarnings;
            public TexZeroBuildReport BuildReport;
            public RgbaImage FullBodyShot;
            public RgbaImage UpperBodyShot;
            public RgbaImage FaceShot;
            public List<string> RemainingTextures = new List<string>();
        }

        public static void Run(string prefabAssetPath, string reportOutPath, string comparisonImageOutPath)
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabAssetPath);
            if (prefab == null)
            {
                throw new FileNotFoundException("Avatar prefab not found at: " + prefabAssetPath);
            }

            const string cacheDir = "Assets/TexZeroManukaBenchCache";
            var lightGo = new GameObject("TexZeroStudioKeyLight");
            var fillGo = new GameObject("TexZeroStudioFillLight");
            try
            {
                // Studio lighting so lilToon shading, shadows, rimlight, and outlines render accurately
                var key = lightGo.AddComponent<Light>();
                key.type = LightType.Directional;
                key.intensity = 1.15f;
                key.color = new Color(1.0f, 0.98f, 0.96f);
                lightGo.transform.rotation = Quaternion.Euler(28f, 155f, 0f);

                var fill = fillGo.AddComponent<Light>();
                fill.type = LightType.Directional;
                fill.intensity = 0.45f;
                fill.color = new Color(0.88f, 0.92f, 1.0f);
                fillGo.transform.rotation = Quaternion.Euler(12f, -145f, 0f);

                RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
                RenderSettings.ambientLight = new Color(0.45f, 0.45f, 0.48f);

                // 1. Original (unmodified)
                AvatarRunMetrics origMetrics = CaptureAvatarVariant(prefab, "ORIGINAL", null, cacheDir);

                // 2. Practical Auto (protects Face / Option delicate parts, auto-optimizes Hair / Body / Costume)
                AvatarRunMetrics practicalMetrics = CaptureAvatarVariant(prefab, "PRACTICAL AUTO", opt =>
                {
                    opt.OptimizationProfile = TexZeroOptimizationProfile.PracticalAuto;
                    opt.QualityPreset = TexZeroQualityPreset.Balanced;
                    opt.DefaultMainTexMode = TexZeroMode.Auto;
                    opt.DefaultPaletteFilter = TexZeroPaletteFilterMode.Auto;
                    opt.ProtectDelicatePartsInAuto = true;
                    opt.FoldConstantSecondarySlots = true;
                    opt.AllowPackedPaletteInAuto = true;
                    opt.AllowVertexColorInAuto = true;
                }, cacheDir);

                // 3. Aggressive / ZeroTex (converts ALL lilToon materials' _MainTex + duplicate slots)
                AvatarRunMetrics aggressiveMetrics = CaptureAvatarVariant(prefab, "AGGRESSIVE", opt =>
                {
                    opt.OptimizationProfile = TexZeroOptimizationProfile.AggressiveZeroTex;
                    opt.QualityPreset = TexZeroQualityPreset.Balanced;
                    opt.DefaultMainTexMode = TexZeroMode.Auto;
                    opt.DefaultPaletteFilter = TexZeroPaletteFilterMode.Auto;
                    opt.ProtectDelicatePartsInAuto = false;
                    opt.FoldConstantSecondarySlots = true;
                    opt.AllowPackedPaletteInAuto = true;
                    opt.AllowVertexColorInAuto = true;
                }, cacheDir);

                // Build 3-row x 3-col visual comparison PNG (Full Body, Upper Body/Outfit, Face Closeup)
                string[] rowLabels = { "FULL BODY", "UPPER/OUTFIT", "FACE CLOSEUP" };
                string[] colLabels = { "ORIGINAL", "PRACTICAL AUTO", "AGGRESSIVE" };
                var cells = new RgbaImage[3, 3]
                {
                    { origMetrics.FullBodyShot,  practicalMetrics.FullBodyShot,  aggressiveMetrics.FullBodyShot },
                    { origMetrics.UpperBodyShot, practicalMetrics.UpperBodyShot, aggressiveMetrics.UpperBodyShot },
                    { origMetrics.FaceShot,      practicalMetrics.FaceShot,      aggressiveMetrics.FaceShot }
                };

                double origMb = VramEstimator.BytesToMegabytes(origMetrics.UniqueTextureBytes);
                double pracMb = VramEstimator.BytesToMegabytes(practicalMetrics.UniqueTextureBytes);
                double aggrMb = VramEstimator.BytesToMegabytes(aggressiveMetrics.UniqueTextureBytes);
                double pracPct = origMb > 0 ? (100.0 * (origMb - pracMb) / origMb) : 0.0;
                double aggrPct = origMb > 0 ? (100.0 * (origMb - aggrMb) / origMb) : 0.0;

                var subs = new string[3, 3]
                {
                    { $"{origMb:F1}MB {origMetrics.ActiveTriangles}T", $"{pracMb:F1}MB -{pracPct:F0}%", $"{aggrMb:F1}MB -{aggrPct:F0}%" },
                    { $"ORIG {origMetrics.UniqueTextureCount} TEX",    $"PRAC {practicalMetrics.UniqueTextureCount} TEX", $"AGGR {aggressiveMetrics.UniqueTextureCount} TEX" },
                    { $"BS:{origMetrics.TotalBlendShapes}",            $"BS:{practicalMetrics.TotalBlendShapes}",         $"BS:{aggressiveMetrics.TotalBlendShapes}" }
                };

                RgbaImage sheet = SimplePngWriter.BuildComparisonGrid(rowLabels, colLabels, cells, subs, cellSize: 320);
                string imgDir = Path.GetDirectoryName(comparisonImageOutPath);
                if (!string.IsNullOrEmpty(imgDir)) Directory.CreateDirectory(imgDir);
                SimplePngWriter.SavePng(comparisonImageOutPath, sheet);
                Debug.Log("[TexZero MANUKA] Saved 3D comparison PNG: " + comparisonImageOutPath);

                // Write Markdown report
                var sb = new StringBuilder();
                sb.AppendLine("# TexZero NDMF Real-Avatar End-to-End Report (MANUKA)");
                sb.AppendLine();
                sb.AppendLine($"- Unity Version: `{Application.unityVersion}` | Color Space: `{QualitySettings.activeColorSpace}` | GPU: `{SystemInfo.graphicsDeviceName}`");
                sb.AppendLine($"- Target Avatar: `MANUKA_lilToon.prefab` (verified locally in `TexZero-Review`, third-party assets strictly excluded from git)");
                sb.AppendLine($"- 3D Visual Comparison Sheet (local only): `{comparisonImageOutPath}`");
                sb.AppendLine();
                sb.AppendLine("## 1. Avatar-Wide Texture Memory & Geometry Summary");
                sb.AppendLine("| Preset | Unique Texture Memory (MB) | Reduction vs Original | Unique Textures | Active Triangles | Tri Delta | BlendShapes Preserved | Shader Errors / Warnings |");
                sb.AppendLine("| :--- | ---: | ---: | ---: | ---: | ---: | ---: | :--- |");
                sb.AppendLine($"| **Original** | **{origMb:F2} MB** | — | {origMetrics.UniqueTextureCount} | {origMetrics.ActiveTriangles:N0} | +0 | {origMetrics.TotalBlendShapes} | {origMetrics.ShaderErrors} err / {origMetrics.ShaderWarnings} warn |");
                sb.AppendLine($"| **Practical Auto** | **{pracMb:F2} MB** | **-{origMb - pracMb:F2} MB (-{pracPct:F1}%)** | {practicalMetrics.UniqueTextureCount} | {practicalMetrics.ActiveTriangles:N0} | +{practicalMetrics.ActiveTriangles - origMetrics.ActiveTriangles:N0} | {practicalMetrics.TotalBlendShapes} | {practicalMetrics.ShaderErrors} err / {practicalMetrics.ShaderWarnings} warn |");
                sb.AppendLine($"| **Aggressive / ZeroTex** | **{aggrMb:F2} MB** | **-{origMb - aggrMb:F2} MB (-{aggrPct:F1}%)** | {aggressiveMetrics.UniqueTextureCount} | {aggressiveMetrics.ActiveTriangles:N0} | +{aggressiveMetrics.ActiveTriangles - origMetrics.ActiveTriangles:N0} | {aggressiveMetrics.TotalBlendShapes} | {aggressiveMetrics.ShaderErrors} err / {aggressiveMetrics.ShaderWarnings} warn |");
                sb.AppendLine();

                AppendMaterialBreakdown(sb, "2. Per-Material Breakdown — Practical Auto", practicalMetrics);
                AppendMaterialBreakdown(sb, "3. Per-Material Breakdown — Aggressive / ZeroTex", aggressiveMetrics);

                sb.AppendLine("## 4. Remaining Unique Textures After Optimization");
                sb.AppendLine("- **Practical Auto remaining**: " + string.Join(", ", practicalMetrics.RemainingTextures));
                sb.AppendLine("- **Aggressive remaining**: " + string.Join(", ", aggressiveMetrics.RemainingTextures));
                sb.AppendLine();

                string repDir = Path.GetDirectoryName(reportOutPath);
                if (!string.IsNullOrEmpty(repDir)) Directory.CreateDirectory(repDir);
                File.WriteAllText(reportOutPath, sb.ToString(), new UTF8Encoding(false));
                Debug.Log("[TexZero MANUKA] Saved report: " + reportOutPath);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(lightGo);
                UnityEngine.Object.DestroyImmediate(fillGo);
                if (AssetDatabase.IsValidFolder(cacheDir))
                    AssetDatabase.DeleteAsset(cacheDir);
            }
        }

        private static void AppendMaterialBreakdown(StringBuilder sb, string heading, AvatarRunMetrics m)
        {
            sb.AppendLine("## " + heading);
            sb.AppendLine("| Material | Original Shader | Result Shader | Applied Mode | Mat VRAM Before -> After | Saved (MB) | Tri Delta | Encode (ms) | Notes |");
            sb.AppendLine("| :--- | :--- | :--- | :--- | :--- | ---: | ---: | ---: | :--- |");
            if (m.BuildReport != null)
            {
                foreach (TexZeroMaterialReportEntry e in m.BuildReport.Entries)
                {
                    double beforeMb = VramEstimator.BytesToMegabytes(e.OriginalTextureBytes);
                    double afterMb = VramEstimator.BytesToMegabytes(e.FinalTextureBytes);
                    sb.AppendLine(
                        $"| `{e.MaterialName}` | `{e.OriginalShaderName}` | `{e.ResultShaderName}` | `{e.AppliedMode}` | " +
                        $"{beforeMb:F2} MB -> {afterMb:F2} MB | {(beforeMb - afterMb):F2} | +{e.AddedTriangles} | {e.EncodeTimeMs:F1} | {e.Note} |");
                }
            }
            sb.AppendLine();
        }

        private static AvatarRunMetrics CaptureAvatarVariant(
            GameObject prefab,
            string label,
            Action<TexZeroAvatarOptimizer> configureOptimizer,
            string cacheDir)
        {
            GameObject instance = UnityEngine.Object.Instantiate(prefab);
            instance.name = "MANUKA_" + label.Replace(" ", "_");
            instance.transform.position = Vector3.zero;
            instance.transform.rotation = Quaternion.identity;

            try
            {
                // Move all child objects onto dedicated capture layer 30 so nothing else leaks into camera
                SetLayerRecursively(instance, 30);

                TexZeroBuildReport report = null;
                if (configureOptimizer != null)
                {
                    var opt = instance.AddComponent<TexZeroAvatarOptimizer>();
                    opt.PreBakeOutputFolder = cacheDir;
                    configureOptimizer(opt);

                    // Pre-bake any Auto-eligible PackedPalette shaders BEFORE NDMF build (zero dynamic .shader during NDMF!)
                    int bakedCount = TexZeroPackedShaderBaker.PreBakeAllEligibleMaterials(opt);
                    Debug.Log($"[TexZero MANUKA - {label}] Pre-baked {bakedCount} PackedPalette shader(s).");

                    AvatarProcessor.ProcessAvatar(instance);
                    report = TexZeroPlugin.LastBuildReport;
                    SetLayerRecursively(instance, 30);
                }

                // Compute avatar bounds from active renderers for accurate 3-angle framing
                Bounds bounds = ComputeAvatarBounds(instance, out int activeTris, out int totalBlendShapes);

                // Render 3 angles on real D3D11 GPU: Full Body, Upper Body/Outfit, Face Closeup
                // Note: VRChat avatars face +Z in Unity, so camera stands at +Z looking back at -Z (front view!)
                float h = Math.Max(0.5f, bounds.size.y);
                Vector3 c = bounds.center;
                float minY = bounds.min.y;
                float maxY = bounds.max.y;

                RgbaImage fullShot = RenderAvatarCamera(new Vector3(c.x, c.y, c.z + h * 1.65f), new Vector3(c.x, c.y, c.z), 30f, 320);
                RgbaImage upperShot = RenderAvatarCamera(new Vector3(c.x, minY + h * 0.68f, c.z + h * 0.72f), new Vector3(c.x, minY + h * 0.66f, c.z), 28f, 320);
                RgbaImage faceShot = RenderAvatarCamera(new Vector3(c.x, maxY - h * 0.14f, c.z + h * 0.36f), new Vector3(c.x, maxY - h * 0.14f, c.z), 26f, 320);

                // Measure deduplicated unique textures & shader compile messages AFTER GPU draw!
                long uniqueBytes = TexZeroMaterialConverter.MeasureAvatarUniqueTextureBytes(instance, out int uniqueCount);
                CollectShaderMessagesAndTextures(instance, out int errs, out int warns, out List<string> remainingTexList);

                return new AvatarRunMetrics
                {
                    Label = label,
                    UniqueTextureBytes = uniqueBytes,
                    UniqueTextureCount = uniqueCount,
                    ActiveTriangles = activeTris,
                    TotalBlendShapes = totalBlendShapes,
                    ShaderErrors = errs,
                    ShaderWarnings = warns,
                    BuildReport = report,
                    FullBodyShot = fullShot,
                    UpperBodyShot = upperShot,
                    FaceShot = faceShot,
                    RemainingTextures = remainingTexList
                };
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(instance);
            }
        }

        private static void CollectShaderMessagesAndTextures(GameObject root, out int errs, out int warns, out List<string> remainingTextures)
        {
            errs = 0;
            warns = 0;
            remainingTextures = new List<string>();
            var checkedShaders = new HashSet<Shader>();
            var seenTextures = new HashSet<Texture2D>();

            Renderer[] renderers = root.GetComponentsInChildren<Renderer>(true);
            foreach (Renderer r in renderers)
            {
                if (r == null) continue;
                foreach (Material m in r.sharedMaterials)
                {
                    if (m == null || m.shader == null) continue;
                    if (checkedShaders.Add(m.shader) &&
                        (m.shader.name.StartsWith("TexZero/") || m.shader.name.StartsWith("Hidden/TexZero/")))
                    {
                        foreach (ShaderMessage msg in ShaderUtil.GetShaderMessages(m.shader))
                        {
                            if (msg.severity == UnityEditor.Rendering.ShaderCompilerMessageSeverity.Error)
                            {
                                errs++;
                                Debug.LogError($"[MANUKA ShaderErr] {m.shader.name} L{msg.line}: {msg.message}");
                            }
                            else if (msg.severity == UnityEditor.Rendering.ShaderCompilerMessageSeverity.Warning)
                            {
                                warns++;
                                Debug.LogWarning($"[MANUKA ShaderWarn] {m.shader.name} L{msg.line}: {msg.message}");
                            }
                        }
                    }

                    foreach (string tp in m.GetTexturePropertyNames())
                    {
                        Texture2D t = m.GetTexture(tp) as Texture2D;
                        if (t != null && seenTextures.Add(t))
                        {
                            long b = TexZeroTextureReader.EstimateTextureMemoryBytes(t);
                            remainingTextures.Add($"`{t.name}` ({t.width}x{t.height}, {VramEstimator.BytesToMegabytes(b):F2} MB)");
                        }
                    }
                }
            }
        }

        private static Bounds ComputeAvatarBounds(GameObject root, out int activeTris, out int totalBlendShapes)
        {
            activeTris = 0;
            totalBlendShapes = 0;
            bool hasBounds = false;
            var bounds = new Bounds(Vector3.zero, Vector3.one);

            Renderer[] renderers = root.GetComponentsInChildren<Renderer>(true);
            foreach (Renderer r in renderers)
            {
                if (r == null || !r.gameObject.activeInHierarchy || !r.enabled) continue;
                if (r is SkinnedMeshRenderer smr && smr.sharedMesh != null)
                {
                    smr.updateWhenOffscreen = true;
                    activeTris += smr.sharedMesh.triangles.Length / 3;
                    totalBlendShapes += smr.sharedMesh.blendShapeCount;
                    var baked = new Mesh();
                    smr.BakeMesh(baked);
                    Bounds b = baked.bounds;
                    b.center = smr.transform.TransformPoint(b.center);
                    UnityEngine.Object.DestroyImmediate(baked);
                    if (!hasBounds) { bounds = b; hasBounds = true; } else bounds.Encapsulate(b);
                }
                else if (r is MeshRenderer mr)
                {
                    var mf = mr.GetComponent<MeshFilter>();
                    if (mf != null && mf.sharedMesh != null)
                    {
                        activeTris += mf.sharedMesh.triangles.Length / 3;
                        if (!hasBounds) { bounds = mr.bounds; hasBounds = true; } else bounds.Encapsulate(mr.bounds);
                    }
                }
            }
            return bounds;
        }

        private static RgbaImage RenderAvatarCamera(Vector3 camPos, Vector3 lookAt, float fov, int size)
        {
            var camGo = new GameObject("TexZeroManukaCam");
            RenderTexture rt = RenderTexture.GetTemporary(size, size, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            RenderTexture prev = RenderTexture.active;
            try
            {
                var cam = camGo.AddComponent<Camera>();
                cam.orthographic = false;
                cam.fieldOfView = fov;
                cam.nearClipPlane = 0.03f;
                cam.farClipPlane = 20f;
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = new Color(0.16f, 0.18f, 0.22f, 1f);
                cam.cullingMask = 1 << 30;
                cam.targetTexture = rt;
                cam.transform.position = camPos;
                cam.transform.LookAt(lookAt, Vector3.up);

                cam.Render();

                RenderTexture.active = rt;
                var tex = new Texture2D(size, size, TextureFormat.RGBA32, false, false);
                try
                {
                    tex.ReadPixels(new Rect(0, 0, size, size), 0, 0, false);
                    tex.Apply(false, false);
                    return TexZeroTextureReader.ReadRgbaImage(tex, size);
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(tex);
                }
            }
            finally
            {
                RenderTexture.active = prev;
                RenderTexture.ReleaseTemporary(rt);
                UnityEngine.Object.DestroyImmediate(camGo);
            }
        }

        private static void SetLayerRecursively(GameObject go, int layer)
        {
            go.layer = layer;
            Transform t = go.transform;
            for (int i = 0; i < t.childCount; i++)
                SetLayerRecursively(t.GetChild(i).gameObject, layer);
        }
    }
}
