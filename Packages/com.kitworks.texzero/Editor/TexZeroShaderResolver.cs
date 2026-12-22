using System;
using KitWorks.TexZero.Core;
using UnityEngine;

namespace KitWorks.TexZero.Editor
{
    public static class TexZeroShaderResolver
    {
        public static bool IsLilToonCompatible(Shader shader)
        {
            if (shader == null) return false;
            string n = shader.name;
            if (string.IsNullOrEmpty(n)) return false;
            return n.Equals("lilToon", StringComparison.Ordinal)
                || n.StartsWith("Hidden/lilToon", StringComparison.Ordinal)
                || n.StartsWith("_lil/", StringComparison.Ordinal)
                || n.StartsWith("TexZero/lilToon", StringComparison.Ordinal)
                || n.StartsWith("Hidden/TexZero/Packed_", StringComparison.Ordinal)
                || n.StartsWith("Hidden/TexZero/Baked_", StringComparison.Ordinal);
        }

        public static LilToonRenderVariant ClassifyVariant(Material material)
        {
            if (material == null || material.shader == null) return LilToonRenderVariant.Opaque;
            string name = material.shader.name ?? string.Empty;

            bool hasOutline = name.IndexOf("Outline", StringComparison.OrdinalIgnoreCase) >= 0;
            bool isCutout = name.IndexOf("Cutout", StringComparison.OrdinalIgnoreCase) >= 0;
            bool isTransparent = name.IndexOf("Transparent", StringComparison.OrdinalIgnoreCase) >= 0;

            // Handle lilToonMulti dynamic properties
            if (name.IndexOf("Multi", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                if (material.HasProperty("_UseOutline") && material.GetFloat("_UseOutline") > 0.5f)
                    hasOutline = true;
                if (material.HasProperty("_TransparentMode"))
                {
                    int tm = Mathf.RoundToInt(material.GetFloat("_TransparentMode"));
                    isCutout = tm == 1 || tm == 5;
                    isTransparent = tm == 2 || tm == 3 || tm == 4 || tm == 6;
                }
            }

            if (isTransparent)
                return hasOutline ? LilToonRenderVariant.TransparentOutline : LilToonRenderVariant.Transparent;
            if (isCutout)
                return hasOutline ? LilToonRenderVariant.CutoutOutline : LilToonRenderVariant.Cutout;
            return hasOutline ? LilToonRenderVariant.OpaqueOutline : LilToonRenderVariant.Opaque;
        }

        public static string GetFixedShaderName(LilToonRenderVariant variant)
        {
            switch (variant)
            {
                case LilToonRenderVariant.OpaqueOutline: return "TexZero/lilToonOutline";
                case LilToonRenderVariant.Cutout: return "TexZero/lilToonCutout";
                case LilToonRenderVariant.CutoutOutline: return "TexZero/lilToonCutoutOutline";
                case LilToonRenderVariant.Transparent: return "TexZero/lilToonTransparent";
                case LilToonRenderVariant.TransparentOutline: return "TexZero/lilToonTransparentOutline";
                case LilToonRenderVariant.Opaque:
                default: return "TexZero/lilToon";
            }
        }

        public static Shader FindFixedShader(LilToonRenderVariant variant)
        {
            return Shader.Find(GetFixedShaderName(variant));
        }

        /// <summary>
        /// Safely assigns a TexZero lilCustomShader to a cloned material while preserving RenderQueue,
        /// RenderType tag, and Blend/ZWrite settings from the original lilToon material.
        /// </summary>
        public static void AssignShaderPreservingState(Material mat, Shader targetShader)
        {
            if (mat == null || targetShader == null) return;
            int prevQueue = mat.renderQueue;
            string prevRenderType = mat.GetTag("RenderType", false, string.Empty);

            mat.shader = targetShader;

            if (prevQueue >= 0) mat.renderQueue = prevQueue;
            if (!string.IsNullOrEmpty(prevRenderType)) mat.SetOverrideTag("RenderType", prevRenderType);
        }
    }
}
