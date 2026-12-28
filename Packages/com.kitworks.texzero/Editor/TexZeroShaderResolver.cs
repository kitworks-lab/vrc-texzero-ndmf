using System;
using System.Collections.Generic;
using KitWorks.TexZero.Core;
using UnityEngine;
using UnityEngine.Rendering;

namespace KitWorks.TexZero.Editor
{
    public static class TexZeroShaderResolver
    {
        public static bool IsLilToonCompatible(Shader shader)
        {
            if (shader == null) return false;
            return TexZeroLilToonPolicy.EvaluateShaderEligibility(shader.name).IsEligible;
        }

        public static bool IsLilToonCompatible(Material material)
        {
            return EvaluateMaterialShader(material).IsEligible;
        }

        public static TexZeroShaderEligibilityResult EvaluateMaterialShader(Material material)
        {
            if (material == null || material.shader == null)
            {
                return TexZeroLilToonPolicy.EvaluateShaderEligibility(null);
            }

            string name = material.shader.name ?? string.Empty;
            TexZeroMultiShaderState multiState = default;
            if (name.IndexOf("Multi", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                if (material.HasProperty("_TransparentMode"))
                {
                    multiState.HasTransparentMode = true;
                    multiState.TransparentMode = Mathf.RoundToInt(material.GetFloat("_TransparentMode"));
                }
                if (material.HasProperty("_UseOutline"))
                    multiState.UseOutline = material.GetFloat("_UseOutline") > 0.5f;
                if (material.HasProperty("_AsOverlay"))
                    multiState.AsOverlay = material.GetFloat("_AsOverlay") > 0.5f;
                if (material.HasProperty("_UseClippingCanceller"))
                    multiState.UseClippingCanceller = material.GetFloat("_UseClippingCanceller") > 0.5f;
            }

            return TexZeroLilToonPolicy.EvaluateShaderEligibility(name, multiState);
        }

        public static LilToonRenderVariant ClassifyVariant(Material material)
        {
            if (material == null || material.shader == null) return LilToonRenderVariant.Opaque;
            TexZeroShaderEligibilityResult eval = EvaluateMaterialShader(material);
            if (eval.IsEligible)
                return eval.RenderVariant;

            string name = material.shader.name ?? string.Empty;
            bool hasOutline = name.IndexOf("Outline", StringComparison.OrdinalIgnoreCase) >= 0;
            bool isCutout = name.IndexOf("Cutout", StringComparison.OrdinalIgnoreCase) >= 0;
            bool isTransparent = name.IndexOf("Transparent", StringComparison.OrdinalIgnoreCase) >= 0;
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

        public static string GetDataTexShaderName(LilToonRenderVariant variant)
        {
            switch (variant)
            {
                case LilToonRenderVariant.OpaqueOutline: return "TexZero/lilToonDataTexOutline";
                case LilToonRenderVariant.Cutout: return "TexZero/lilToonDataTexCutout";
                case LilToonRenderVariant.CutoutOutline: return "TexZero/lilToonDataTexCutoutOutline";
                case LilToonRenderVariant.Transparent: return "TexZero/lilToonDataTexTransparent";
                case LilToonRenderVariant.TransparentOutline: return "TexZero/lilToonDataTexTransparentOutline";
                case LilToonRenderVariant.Opaque:
                default: return "TexZero/lilToonDataTex";
            }
        }

        public static Shader FindDataTexShader(LilToonRenderVariant variant)
        {
            return Shader.Find(GetDataTexShaderName(variant));
        }

        /// <summary>
        /// Flattens a Unity 2022+ Material Variant in-place by snapshotting every effective
        /// (inherited + overridden) shader property, keyword, renderQueue, and tag BEFORE detaching
        /// <c>mat.parent = null</c>, then writing the resolved values back onto the standalone material.
        /// Plain <c>mat.parent = null</c> resets un-overridden properties to shader defaults and loses
        /// inherited parent values.
        /// </summary>
        public static void FlattenMaterialVariantInPlace(Material mat)
        {
            if (mat == null) return;
#if UNITY_2022_1_OR_NEWER
            if (!mat.isVariant) return;

            Shader shader = mat.shader;
            int prevQueue = mat.renderQueue;
            string prevRenderType = mat.GetTag("RenderType", false, string.Empty);
            string[] prevKeywords = mat.shaderKeywords;
            bool prevInstancing = mat.enableInstancing;
            bool prevDoubleSidedGI = mat.doubleSidedGI;
            MaterialGlobalIlluminationFlags prevGiFlags = mat.globalIlluminationFlags;

            var floats = new List<(int id, float value)>();
            var ints = new List<(int id, int value)>();
            var colors = new List<(int id, Color value)>();
            var vectors = new List<(int id, Vector4 value)>();
            var textures = new List<(int id, Texture tex, Vector2 scale, Vector2 offset)>();

            if (shader != null)
            {
                int propCount = shader.GetPropertyCount();
                for (int i = 0; i < propCount; i++)
                {
                    int propId = shader.GetPropertyNameId(i);
                    ShaderPropertyType propType = shader.GetPropertyType(i);
                    switch (propType)
                    {
                        case ShaderPropertyType.Float:
                        case ShaderPropertyType.Range:
                            floats.Add((propId, mat.GetFloat(propId)));
                            break;
                        case ShaderPropertyType.Int:
                            ints.Add((propId, mat.GetInteger(propId)));
                            break;
                        case ShaderPropertyType.Color:
                            colors.Add((propId, mat.GetColor(propId)));
                            break;
                        case ShaderPropertyType.Vector:
                            vectors.Add((propId, mat.GetVector(propId)));
                            break;
                        case ShaderPropertyType.Texture:
                            textures.Add((propId, mat.GetTexture(propId), mat.GetTextureScale(propId), mat.GetTextureOffset(propId)));
                            break;
                    }
                }
            }

            // Detach variant parent so shader reassignment is legal.
            mat.parent = null;

            // Restore all effective (inherited + overridden) property values onto the flattened material.
            for (int i = 0; i < floats.Count; i++) mat.SetFloat(floats[i].id, floats[i].value);
            for (int i = 0; i < ints.Count; i++) mat.SetInteger(ints[i].id, ints[i].value);
            for (int i = 0; i < colors.Count; i++) mat.SetColor(colors[i].id, colors[i].value);
            for (int i = 0; i < vectors.Count; i++) mat.SetVector(vectors[i].id, vectors[i].value);
            for (int i = 0; i < textures.Count; i++)
            {
                var t = textures[i];
                mat.SetTexture(t.id, t.tex);
                mat.SetTextureScale(t.id, t.scale);
                mat.SetTextureOffset(t.id, t.offset);
            }

            if (prevKeywords != null) mat.shaderKeywords = prevKeywords;
            mat.enableInstancing = prevInstancing;
            mat.doubleSidedGI = prevDoubleSidedGI;
            mat.globalIlluminationFlags = prevGiFlags;
            if (prevQueue >= 0) mat.renderQueue = prevQueue;
            if (!string.IsNullOrEmpty(prevRenderType)) mat.SetOverrideTag("RenderType", prevRenderType);
#endif
        }

        /// <summary>
        /// Safely clones a source Material non-destructively and flattens Unity 2022+ Material Variants
        /// while preserving all inherited and overridden properties so shader assignment succeeds cleanly.
        /// </summary>
        public static Material CloneMaterialForConversion(Material srcMat, string newName)
        {
            if (srcMat == null) return null;
            var cloned = new Material(srcMat);
            FlattenMaterialVariantInPlace(cloned);
            if (!string.IsNullOrEmpty(newName))
                cloned.name = newName;
            return cloned;
        }

        /// <summary>
        /// Safely assigns a TexZero lilCustomShader to a cloned material while preserving RenderQueue,
        /// RenderType tag, and Blend/ZWrite settings from the original lilToon material.
        /// Automatically flattens Unity 2022+ Material Variants before switching shaders.
        /// </summary>
        public static void AssignShaderPreservingState(Material mat, Shader targetShader)
        {
            if (mat == null || targetShader == null) return;
            FlattenMaterialVariantInPlace(mat);
            int prevQueue = mat.renderQueue;
            string prevRenderType = mat.GetTag("RenderType", false, string.Empty);

            mat.shader = targetShader;

            if (prevQueue >= 0) mat.renderQueue = prevQueue;
            if (!string.IsNullOrEmpty(prevRenderType)) mat.SetOverrideTag("RenderType", prevRenderType);
        }
    }
}
