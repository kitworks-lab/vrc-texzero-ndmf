using System;
using System.Collections.Generic;
using KitWorks.TexZero.Core;
using UnityEngine;
using UnityEngine.Rendering;

namespace KitWorks.TexZero.Editor
{
    public static class TexZeroShaderResolver
    {
        public static bool IsEligibleMeshRenderer(Renderer renderer)
        {
            if (renderer == null) return false;
            return renderer is SkinnedMeshRenderer || renderer is MeshRenderer;
        }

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

        private static readonly string[] UdimDiscardRowProps =
        {
            "_UDIMDiscardRow0_0", "_UDIMDiscardRow0_1", "_UDIMDiscardRow0_2", "_UDIMDiscardRow0_3",
            "_UDIMDiscardRow1_0", "_UDIMDiscardRow1_1", "_UDIMDiscardRow1_2", "_UDIMDiscardRow1_3",
            "_UDIMDiscardRow2_0", "_UDIMDiscardRow2_1", "_UDIMDiscardRow2_2", "_UDIMDiscardRow2_3",
            "_UDIMDiscardRow3_0", "_UDIMDiscardRow3_1", "_UDIMDiscardRow3_2", "_UDIMDiscardRow3_3"
        };

        private static readonly string[] IdMaskProps =
        {
            "_IDMask1", "_IDMask2", "_IDMask3", "_IDMask4",
            "_IDMask5", "_IDMask6", "_IDMask7", "_IDMask8"
        };

        /// <summary>
        /// Inspects a Unity lilToon Material and optional Animator Guard to build a pure-C#
        /// <see cref="TexZeroLilToonFeatureSnapshot"/> for compatibility auditing &amp; auto-protection.
        /// </summary>
        public static TexZeroLilToonFeatureSnapshot BuildFeatureSnapshot(Material mat, TexZeroMaterialGuardInfo guard = null)
        {
            var snap = new TexZeroLilToonFeatureSnapshot();
            if (mat == null) return snap;

            bool flagOn(string p) => mat.HasProperty(p) && mat.GetFloat(p) > 0.5f;
            bool vecNonZero(string p) => mat.HasProperty(p) && mat.GetVector(p).sqrMagnitude > 1e-6f;
            bool anim(string p) => guard != null && guard.IsPropertyAnimated(p);

            snap.UseAudioLink = flagOn("_UseAudioLink");
            snap.AudioLinkAnimated = anim("_UseAudioLink") || anim("_AudioLinkDefaultValue") || anim("_AudioLinkUVParams") ||
                                     anim("_AudioLink2Emission") || anim("_AudioLink2Emission2nd") ||
                                     anim("_AudioLink2Main2nd") || anim("_AudioLink2Main3rd") ||
                                     anim("_AudioLink2Vertex") || anim("_AudioLinkAsLocal") ||
                                     anim("_AudioLinkMask_ST") || anim("_AudioLinkMask_ScrollRotate");
            bool alActive = snap.UseAudioLink || snap.AudioLinkAnimated;
            snap.AudioLinkUsesLocal = alActive && (flagOn("_AudioLinkAsLocal") || anim("_AudioLinkAsLocal"));
            snap.AudioLinkUsesVertex = alActive && (flagOn("_AudioLink2Vertex") || anim("_AudioLink2Vertex"));
            int alUvMode = mat.HasProperty("_AudioLinkUVMode") ? Mathf.RoundToInt(mat.GetFloat("_AudioLinkUVMode")) : 1;
            int alMaskUvMode = mat.HasProperty("_AudioLinkMask_UVMode") ? Mathf.RoundToInt(mat.GetFloat("_AudioLinkMask_UVMode")) : 0;
            int alVertUvMode = mat.HasProperty("_AudioLinkVertexUVMode") ? Mathf.RoundToInt(mat.GetFloat("_AudioLinkVertexUVMode")) : 1;
            bool alFragUsesUv0 = alUvMode == 2 || ((alUvMode == 3 || alUvMode == 4) && alMaskUvMode == 0);
            bool alVertUsesUv0 = snap.AudioLinkUsesVertex && (alVertUvMode == 2 || (alVertUvMode == 3 && alMaskUvMode == 0));
            snap.AudioLinkUsesUv0 = alActive && (alFragUsesUv0 || alVertUsesUv0 || snap.AudioLinkAnimated);

            snap.UseDissolve = mat.HasProperty("_DissolveParams") && mat.GetVector("_DissolveParams").x > 0.5f;
            snap.UseMain2ndDissolve = flagOn("_UseMain2ndTex") && mat.HasProperty("_Main2ndDissolveParams") && mat.GetVector("_Main2ndDissolveParams").x > 0.5f;
            snap.UseMain3rdDissolve = flagOn("_UseMain3rdTex") && mat.HasProperty("_Main3rdDissolveParams") && mat.GetVector("_Main3rdDissolveParams").x > 0.5f;
            snap.DissolveAnimated = anim("_DissolveParams") || anim("_Main2ndDissolveParams") || anim("_Main3rdDissolveParams") ||
                                    anim("_DissolvePos") || anim("_DissolveColor") || anim("_DissolveNoiseStrength") ||
                                    anim("_DissolveMask_ST") || anim("_DissolveNoiseMask_ST") || anim("_DissolveNoiseMask_ScrollRotate");
            snap.DissolveUsesUv0 = snap.UseDissolve || snap.UseMain2ndDissolve || snap.UseMain3rdDissolve || snap.DissolveAnimated;

            snap.UseGlitter = flagOn("_UseGlitter");
            snap.GlitterAnimated = anim("_UseGlitter") || anim("_GlitterColor") || anim("_GlitterParams1") || anim("_GlitterParams2") || anim("_GlitterColorTex_ST");
            int glitterUvMode = mat.HasProperty("_GlitterUVMode") ? Mathf.RoundToInt(mat.GetFloat("_GlitterUVMode")) : 0;
            int glitterColorUvMode = mat.HasProperty("_GlitterColorTex_UVMode") ? Mathf.RoundToInt(mat.GetFloat("_GlitterColorTex_UVMode")) : 0;
            bool hasGlitterColorTex = mat.HasProperty("_GlitterColorTex") && mat.GetTexture("_GlitterColorTex") != null;
            snap.GlitterUsesUv0 = (snap.UseGlitter || snap.GlitterAnimated) &&
                                  (glitterUvMode == 0 || (hasGlitterColorTex && glitterColorUvMode == 0) || snap.GlitterAnimated);

            snap.UseParallax = flagOn("_UseParallax");
            snap.ParallaxAnimated = anim("_UseParallax") || anim("_Parallax");

            snap.UseAnisotropy = flagOn("_UseAnisotropy");
            snap.AnisotropyAnimated = anim("_UseAnisotropy");

            snap.UseMatCapCustomNormal =
                (flagOn("_UseMatCap") && flagOn("_MatCapCustomNormal")) ||
                (flagOn("_UseMatCap2nd") && flagOn("_MatCap2ndCustomNormal"));

            snap.UseEmissionGradation = flagOn("_UseEmission") && flagOn("_EmissionUseGrad");
            snap.UseEmission2ndGradation = flagOn("_UseEmission2nd") && flagOn("_Emission2ndUseGrad");

            snap.UseShadowLut = flagOn("_UseShadow") && mat.HasProperty("_ShadowColorType") && Mathf.RoundToInt(mat.GetFloat("_ShadowColorType")) == 2;

            snap.UseDither = flagOn("_UseDither");
            snap.DitherAnimated = anim("_UseDither");

            snap.UseDistanceFade = mat.HasProperty("_DistanceFade") && mat.GetVector("_DistanceFade").z > 1e-4f;
            snap.DistanceFadeAnimated = anim("_DistanceFade");

            bool idMaskOn = flagOn("_IDMaskCompile");
            if (!idMaskOn)
            {
                for (int i = 0; i < IdMaskProps.Length; i++)
                {
                    if (flagOn(IdMaskProps[i])) { idMaskOn = true; break; }
                }
            }
            snap.UseIdMask = idMaskOn;

            bool udimOn = flagOn("_UDIMDiscardCompile");
            if (!udimOn)
            {
                for (int i = 0; i < UdimDiscardRowProps.Length; i++)
                {
                    if (flagOn(UdimDiscardRowProps[i])) { udimOn = true; break; }
                }
            }
            snap.UseUdimDiscard = udimOn;

            // Natively supported features (diagnostics, UV safety, & Phase 20 Core/Full tier routing)
            snap.UseBump2ndMap = flagOn("_UseBump2ndMap");
            snap.Bump2ndAnimated = anim("_UseBump2ndMap") || anim("_Bump2ndScale") || anim("_Bump2ndMap_ST");
            snap.UseEmission2nd = flagOn("_UseEmission2nd");
            snap.Emission2ndAnimated = anim("_UseEmission2nd") || anim("_Emission2ndColor") || anim("_Emission2ndBlend") ||
                                       anim("_Emission2ndBlink") || anim("_Emission2ndMap_ST") || anim("_Emission2ndMap_ScrollRotate") ||
                                       anim("_Emission2ndBlendMask_ST") || anim("_Emission2ndBlendMask_ScrollRotate");
            snap.UseMatCap2nd = flagOn("_UseMatCap2nd");
            snap.MatCap2ndAnimated = anim("_UseMatCap2nd") || anim("_MatCap2ndColor") || anim("_MatCap2ndBlend") ||
                                     anim("_MatCap2ndLod") || anim("_MatCap2ndTex_ST");
            snap.HasMainTexScrollRotate = vecNonZero("_MainTex_ScrollRotate");
            snap.HasEmissionScrollRotate = (flagOn("_UseEmission") && vecNonZero("_EmissionMap_ScrollRotate")) ||
                                           (flagOn("_UseEmission2nd") && vecNonZero("_Emission2ndMap_ScrollRotate"));
            snap.HasEmissionMaskScrollRotate = (flagOn("_UseEmission") && vecNonZero("_EmissionBlendMask_ScrollRotate")) ||
                                               (flagOn("_UseEmission2nd") && vecNonZero("_Emission2ndBlendMask_ScrollRotate"));
            snap.HasOutlineScrollRotate = vecNonZero("_OutlineTex_ScrollRotate");

            snap.UsesUv3Channel =
                (flagOn("_UseEmission") && mat.HasProperty("_EmissionMap_UVMode") && Mathf.RoundToInt(mat.GetFloat("_EmissionMap_UVMode")) == 3) ||
                (flagOn("_UseEmission2nd") && mat.HasProperty("_Emission2ndMap_UVMode") && Mathf.RoundToInt(mat.GetFloat("_Emission2ndMap_UVMode")) == 3) ||
                (flagOn("_UseMain2ndTex") && mat.HasProperty("_Main2ndTex_UVMode") && Mathf.RoundToInt(mat.GetFloat("_Main2ndTex_UVMode")) == 3) ||
                (flagOn("_UseMain3rdTex") && mat.HasProperty("_Main3rdTex_UVMode") && Mathf.RoundToInt(mat.GetFloat("_Main3rdTex_UVMode")) == 3) ||
                (flagOn("_UseBump2ndMap") && mat.HasProperty("_Bump2ndMap_UVMode") && Mathf.RoundToInt(mat.GetFloat("_Bump2ndMap_UVMode")) == 3) ||
                (mat.HasProperty("_OutlineVectorTex") && mat.GetTexture("_OutlineVectorTex") != null &&
                 mat.HasProperty("_OutlineVectorUVMode") && Mathf.RoundToInt(mat.GetFloat("_OutlineVectorUVMode")) == 3) ||
                (alActive && alMaskUvMode == 3) ||
                ((snap.UseGlitter || snap.GlitterAnimated) && (glitterColorUvMode == 3 || glitterUvMode == 3)) ||
                (snap.UseUdimDiscard && mat.HasProperty("_UDIMDiscardUV") && Mathf.RoundToInt(mat.GetFloat("_UDIMDiscardUV")) == 3) ||
                (snap.UseIdMask && mat.HasProperty("_IDMaskFrom") && Mathf.RoundToInt(mat.GetFloat("_IDMaskFrom")) == 3);

            bool customStencil =
                (mat.HasProperty("_StencilRef") && Mathf.RoundToInt(mat.GetFloat("_StencilRef")) != 0) ||
                (mat.HasProperty("_StencilComp") && Mathf.RoundToInt(mat.GetFloat("_StencilComp")) != 8) ||
                (mat.HasProperty("_StencilPass") && Mathf.RoundToInt(mat.GetFloat("_StencilPass")) != 0);
            snap.HasCustomStencil = customStencil;

            bool customCullOrBlend =
                (mat.HasProperty("_Cull") && Mathf.RoundToInt(mat.GetFloat("_Cull")) != 2) ||
                (mat.HasProperty("_SrcBlend") && Mathf.RoundToInt(mat.GetFloat("_SrcBlend")) != 1) ||
                (mat.HasProperty("_DstBlend") && Mathf.RoundToInt(mat.GetFloat("_DstBlend")) != 0 && Mathf.RoundToInt(mat.GetFloat("_DstBlend")) != 10);
            snap.HasCustomBlendOrCull = customCullOrBlend;

            return snap;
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
            return TexZeroLilToonPolicy.GetDataTexShaderName(variant, DataTexShaderTier.Full);
        }

        public static string GetDataTexShaderName(LilToonRenderVariant variant, DataTexShaderTier tier)
        {
            return TexZeroLilToonPolicy.GetDataTexShaderName(variant, tier);
        }

        public static Shader FindDataTexShader(LilToonRenderVariant variant)
        {
            return Shader.Find(GetDataTexShaderName(variant, DataTexShaderTier.Full));
        }

        public static Shader FindDataTexShader(LilToonRenderVariant variant, DataTexShaderTier tier)
        {
            return Shader.Find(GetDataTexShaderName(variant, tier));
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
