using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Rendering;
using UnityEngine;
using UnityEngine.Rendering;

namespace KitWorks.TexZero.Editor
{
    /// <summary>
    /// Build-time shader variant stripper for TexZero shaders (Hidden/TexZero/* and TexZero/*).
    /// Safely removes Unity built-in keywords never used by dynamic VRChat avatars (baked lightmaps,
    /// shadowmasks, fog, GPU instancing, Meta/Editor visualization) while strictly preserving ALL
    /// VRChat world lighting &amp; real-time shadow keywords (DIRECTIONAL, VERTEXLIGHT_ON, SHADOWS_SCREEN,
    /// POINT, SPOT, LIGHTPROBE_SH, POINT_COOKIE, DIRECTIONAL_COOKIE, SHADOWS_DEPTH, SHADOWS_CUBE).
    /// </summary>
    public sealed class TexZeroShaderVariantStripper : IPreprocessShaders
    {
        public const string EditorPrefKey = "KitWorks.TexZero.StripUnusedShaderVariants";
        public const string LowPriorityAddPrefKey = "KitWorks.TexZero.StripLowPriorityAddVariants";

        private static readonly HashSet<string> StripKeywordSet = new HashSet<string>(StringComparer.Ordinal)
        {
            "LIGHTMAP_ON",
            "DIRLIGHTMAP_COMBINED",
            "DYNAMICLIGHTMAP_ON",
            "LIGHTMAP_SHADOW_MIXING",
            "SHADOWS_SHADOWMASK",
            "FOG_LINEAR",
            "FOG_EXP",
            "FOG_EXP2",
            "INSTANCING_ON",
            "PROCEDURAL_INSTANCING_ON",
            "EDITOR_VISUALIZATION",
            "UNITY_SINGLE_PASS_STEREO",
            "STEREO_MULTIVIEW_ON",
            "LOD_FADE_CROSSFADE"
        };

        // Low-priority ForwardAdd cookie variants (optional strip, default ON in Phase 6)
        private static readonly HashSet<string> LowPriorityAddKeywordSet = new HashSet<string>(StringComparer.Ordinal)
        {
            "POINT_COOKIE",
            "DIRECTIONAL_COOKIE"
        };

        // Strictly preserved VRChat world lighting & shadow keywords (never stripped)
        private static readonly HashSet<string> ProtectedKeywordSet = new HashSet<string>(StringComparer.Ordinal)
        {
            "DIRECTIONAL",
            "VERTEXLIGHT_ON",
            "SHADOWS_SCREEN",
            "POINT",
            "SPOT",
            "LIGHTPROBE_SH",
            "SHADOWS_DEPTH",
            "SHADOWS_CUBE",
            "UNITY_HDR_ON",
            "STEREO_INSTANCING_ON"
        };

        /// <summary>Global ON/OFF toggle (default ON), persisted via EditorPrefs.</summary>
        public static bool Enabled
        {
            get => EditorPrefs.GetBool(EditorPrefKey, true);
            set => EditorPrefs.SetBool(EditorPrefKey, value);
        }

        /// <summary>Phase 6: Also strip low-priority ForwardAdd cookie variants (POINT_COOKIE, DIRECTIONAL_COOKIE) while keeping all core VRChat lights/shadows.</summary>
        public static bool StripLowPriorityAddVariants
        {
            get => EditorPrefs.GetBool(LowPriorityAddPrefKey, true);
            set => EditorPrefs.SetBool(LowPriorityAddPrefKey, value);
        }

        /// <summary>Diagnostics/benchmarking only: reproduces Phase 11 variant stripper behavior (before Phase 12 stereo/ShadowCaster stripping).</summary>
        public static bool DiagnosticLegacyPhase11Stripper = false;

        // Empirical build statistics for reporting & tests
        public static int LastBuildInputVariants { get; private set; }
        public static int LastBuildStrippedVariants { get; private set; }
        public static int LastBuildRemainingVariants { get; private set; }
        public static readonly Dictionary<string, (int input, int stripped, int remaining)> LastPerShaderStats =
            new Dictionary<string, (int, int, int)>(StringComparer.Ordinal);
        public static readonly Dictionary<string, (int input, int stripped, int remaining)> LastPerPassStats =
            new Dictionary<string, (int, int, int)>(StringComparer.Ordinal);
        public static readonly List<string> LastRemainingVariantSignatures = new List<string>();
        public static readonly HashSet<string> LastSeenKeywords = new HashSet<string>(StringComparer.Ordinal);

        public static void ResetStats()
        {
            LastBuildInputVariants = 0;
            LastBuildStrippedVariants = 0;
            LastBuildRemainingVariants = 0;
            LastPerShaderStats.Clear();
            LastPerPassStats.Clear();
            LastRemainingVariantSignatures.Clear();
            LastSeenKeywords.Clear();
        }

        // Run BEFORE third-party strippers (e.g., callbackOrder 0..100) so we accurately strip & measure TexZero shaders
        public int callbackOrder => -100;

        public static bool IsTexZeroShader(Shader shader)
        {
            if (shader == null || string.IsNullOrEmpty(shader.name)) return false;
            return shader.name.StartsWith("Hidden/TexZero/", StringComparison.Ordinal) ||
                   shader.name.StartsWith("TexZero/", StringComparison.Ordinal);
        }

        public static bool ShouldStripVariant(Shader shader, ShaderKeywordSet keywordSet, PassType passType)
        {
            // Dynamic VRChat avatars are never baked into scene lightmaps -> Meta pass is never rendered
            if (passType == PassType.Meta)
                return true;

            bool stripLowAdd = StripLowPriorityAddVariants && passType == PassType.ForwardAdd;
            bool isShadowCaster = passType == PassType.ShadowCaster;
            ShaderKeyword[] active = keywordSet.GetShaderKeywords();
            for (int i = 0; i < active.Length; i++)
            {
                string kwName = active[i].name;
                if (!string.IsNullOrEmpty(kwName))
                {
                    LastSeenKeywords.Add(kwName);
                    if (!DiagnosticLegacyPhase11Stripper && isShadowCaster && string.Equals(kwName, "STEREO_INSTANCING_ON", StringComparison.Ordinal))
                        return true;
                    if (ProtectedKeywordSet.Contains(kwName)) continue;
                    if (DiagnosticLegacyPhase11Stripper &&
                        (string.Equals(kwName, "UNITY_SINGLE_PASS_STEREO", StringComparison.Ordinal) ||
                         string.Equals(kwName, "STEREO_MULTIVIEW_ON", StringComparison.Ordinal) ||
                         string.Equals(kwName, "LOD_FADE_CROSSFADE", StringComparison.Ordinal)))
                        continue;
                    if (StripKeywordSet.Contains(kwName)) return true;
                    if (stripLowAdd && LowPriorityAddKeywordSet.Contains(kwName)) return true;
                }
            }
            return false;
        }

        public static bool ShouldStripKeywordNames(IEnumerable<string> activeKeywords, PassType passType, bool stripLowPriorityAdd = false)
        {
            if (passType == PassType.Meta) return true;
            if (activeKeywords == null) return false;
            bool checkLowAdd = stripLowPriorityAdd && passType == PassType.ForwardAdd;
            bool isShadowCaster = passType == PassType.ShadowCaster;
            foreach (string kw in activeKeywords)
            {
                if (string.IsNullOrEmpty(kw)) continue;
                if (isShadowCaster && string.Equals(kw, "STEREO_INSTANCING_ON", StringComparison.Ordinal))
                    return true;
                if (ProtectedKeywordSet.Contains(kw)) continue;
                if (StripKeywordSet.Contains(kw)) return true;
                if (checkLowAdd && LowPriorityAddKeywordSet.Contains(kw)) return true;
            }
            return false;
        }

        public void OnProcessShader(Shader shader, ShaderSnippetData snippet, IList<ShaderCompilerData> data)
        {
            if (data == null || !IsTexZeroShader(shader)) return;

            int inputCount = data.Count;
            int strippedCount = 0;

            if (Enabled)
            {
                for (int i = data.Count - 1; i >= 0; i--)
                {
                    if (ShouldStripVariant(shader, data[i].shaderKeywordSet, snippet.passType))
                    {
                        data.RemoveAt(i);
                        strippedCount++;
                    }
                }
            }

            int remainingCount = data.Count;
            LastBuildInputVariants += inputCount;
            LastBuildStrippedVariants += strippedCount;
            LastBuildRemainingVariants += remainingCount;

            string passKey = $"{snippet.passName}|{snippet.passType}|{snippet.shaderType}";
            if (LastPerPassStats.TryGetValue(passKey, out var prevPass))
            {
                LastPerPassStats[passKey] = (
                    prevPass.input + inputCount,
                    prevPass.stripped + strippedCount,
                    prevPass.remaining + remainingCount);
            }
            else
            {
                LastPerPassStats[passKey] = (inputCount, strippedCount, remainingCount);
            }

            if (LastRemainingVariantSignatures.Count < 512)
            {
                for (int i = 0; i < data.Count && LastRemainingVariantSignatures.Count < 512; i++)
                {
                    ShaderKeyword[] kws = data[i].shaderKeywordSet.GetShaderKeywords();
                    var kwNames = new string[kws.Length];
                    for (int k = 0; k < kws.Length; k++)
                    {
                        kwNames[k] = kws[k].name ?? string.Empty;
                    }
                    Array.Sort(kwNames, StringComparer.Ordinal);
                    LastRemainingVariantSignatures.Add($"{shader.name} | {passKey} | [{string.Join(" ", kwNames)}]");
                }
            }

            if (Environment.GetEnvironmentVariable("TEXZERO_DUMP_VARIANTS") == "1")
            {
                var sb = new System.Text.StringBuilder();
                sb.AppendLine($"[TexZero VariantDump] {shader.name} | {passKey} | in={inputCount} stripped={strippedCount} rem={remainingCount}");
                for (int i = 0; i < data.Count; i++)
                {
                    ShaderKeyword[] kws = data[i].shaderKeywordSet.GetShaderKeywords();
                    var kwNames = new string[kws.Length];
                    for (int k = 0; k < kws.Length; k++)
                    {
                        kwNames[k] = kws[k].name ?? string.Empty;
                    }
                    Array.Sort(kwNames, StringComparer.Ordinal);
                    sb.AppendLine($"    [{i}] {string.Join(" ", kwNames)}");
                }
                Debug.Log(sb.ToString());
            }

            if (LastPerShaderStats.TryGetValue(shader.name, out var prev))
            {
                LastPerShaderStats[shader.name] = (
                    prev.input + inputCount,
                    prev.stripped + strippedCount,
                    prev.remaining + remainingCount);
            }
            else
            {
                LastPerShaderStats[shader.name] = (inputCount, strippedCount, remainingCount);
            }
        }
    }
}
