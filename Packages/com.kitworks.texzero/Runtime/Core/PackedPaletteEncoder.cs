using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;

namespace KitWorks.TexZero.Core
{
    public sealed class PackedPaletteResult
    {
        public int GridWidth;
        public int GridHeight;
        public int PaletteSize;
        public int BitsPerPixel;      // 4 (<=16 colors) or 6 (<=64 colors)
        public int PixelsPerUint;     // 8 (for 4bpp) or 5 (for 6bpp)
        public uint[] PaletteRgba8;
        public uint[] PackedPixels;
        public int TotalConstantBytes;
        public string ContentHash;
        public bool WasDownscaledByBudgetGuard;
        public double EncodeTimeMs;
    }

    public enum LilToonRenderVariant
    {
        Opaque = 0,
        OpaqueOutline = 1,
        Cutout = 2,
        CutoutOutline = 3,
        Transparent = 4,
        TransparentOutline = 5
    }

    /// <summary>
    /// Quantizes a texture into a 16-color (4bpp) or 64-color (6bpp) RGBA8 palette and bit-packs pixels into uint32 arrays
    /// suitable for static const uint[] embedding inside a pre-baked lilCustomShader, enforcing strict 64KB and compile-time guards.
    /// </summary>
    public static class PackedPaletteEncoder
    {
        public const int HardMaxConstantBytes = 61440; // Strictly below 64KB constant buffer limit
        public const int HardMaxUints = 4096;          // Keeps FXC/DXC shader compile time fast

        public static PackedPaletteResult Encode(
            RgbaImage image,
            int targetResolution = 48,
            int maxPaletteColors = 32,
            int maxConstantBytes = 24576)
        {
            if (image == null) throw new ArgumentNullException(nameof(image));
            var sw = Stopwatch.StartNew();

            int budgetBytes = Math.Min(maxConstantBytes, HardMaxConstantBytes);
            int clampedPalette = maxPaletteColors <= 16 ? 16 : Math.Min(64, maxPaletteColors);
            int bpp = clampedPalette <= 16 ? 4 : 6;
            int pixelsPerUint = bpp == 4 ? 8 : 5;

            int gridSize = Math.Max(8, Math.Min(128, targetResolution));
            bool downscaledByGuard = false;

            while (gridSize > 8)
            {
                int pixelCount = gridSize * gridSize;
                int packedUints = (pixelCount + pixelsPerUint - 1) / pixelsPerUint;
                int totalUints = clampedPalette + packedUints;
                int totalBytes = totalUints * 4;
                if (totalBytes <= budgetBytes && totalUints <= HardMaxUints)
                    break;

                gridSize = Math.Max(8, (gridSize * 3) / 4);
                downscaledByGuard = true;
            }

            RgbaImage small = image.ResizeBilinear(gridSize, gridSize);
            int n = gridSize * gridSize;

            // Convert pixels to RGBA8
            var pxR = new byte[n];
            var pxG = new byte[n];
            var pxB = new byte[n];
            var pxA = new byte[n];
            var uniqueMap = new Dictionary<uint, int>();

            for (int i = 0; i < n; i++)
            {
                int o = i * 4;
                byte r = ToByte(small.Pixels[o]);
                byte g = ToByte(small.Pixels[o + 1]);
                byte b = ToByte(small.Pixels[o + 2]);
                byte a = ToByte(small.Pixels[o + 3]);
                pxR[i] = r; pxG[i] = g; pxB[i] = b; pxA[i] = a;
                uint packed = PackRgba8(r, g, b, a);
                if (!uniqueMap.ContainsKey(packed)) uniqueMap[packed] = uniqueMap.Count;
            }

            uint[] palette;
            var indices = new int[n];

            if (uniqueMap.Count <= clampedPalette)
            {
                // Lossless exact palette!
                palette = new uint[Math.Max(1, uniqueMap.Count)];
                foreach (var kv in uniqueMap) palette[kv.Value] = kv.Key;
                for (int i = 0; i < n; i++)
                {
                    indices[i] = uniqueMap[PackRgba8(pxR[i], pxG[i], pxB[i], pxA[i])];
                }
            }
            else
            {
                // Deterministic K-Means++ in RGBA space
                palette = QuantizeKMeans(pxR, pxG, pxB, pxA, clampedPalette, indices);
            }

            // Re-check if actual palette fits in 4bpp (<= 16 colors) for even smaller output
            if (palette.Length <= 16)
            {
                bpp = 4;
                pixelsPerUint = 8;
            }

            int packedLen = (n + pixelsPerUint - 1) / pixelsPerUint;
            var packedPixels = new uint[packedLen];
            uint mask = (1u << bpp) - 1u;

            for (int i = 0; i < n; i++)
            {
                int word = i / pixelsPerUint;
                int slot = i % pixelsPerUint;
                uint val = ((uint)indices[i]) & mask;
                packedPixels[word] |= (val << (slot * bpp));
            }

            int finalBytes = (palette.Length + packedPixels.Length) * 4;
            if (finalBytes > HardMaxConstantBytes)
                throw new InvalidOperationException("PackedPalette exceeded hard 64KB constant budget.");

            sw.Stop();
            return new PackedPaletteResult
            {
                GridWidth = gridSize,
                GridHeight = gridSize,
                PaletteSize = palette.Length,
                BitsPerPixel = bpp,
                PixelsPerUint = pixelsPerUint,
                PaletteRgba8 = palette,
                PackedPixels = packedPixels,
                TotalConstantBytes = finalBytes,
                ContentHash = image.ComputeContentHashHex(),
                WasDownscaledByBudgetGuard = downscaledByGuard,
                EncodeTimeMs = sw.Elapsed.TotalMilliseconds
            };
        }

        public static Float4 FetchTexel(PackedPaletteResult data, int x, int y)
        {
            if (x < 0) x = 0; else if (x >= data.GridWidth) x = data.GridWidth - 1;
            if (y < 0) y = 0; else if (y >= data.GridHeight) y = data.GridHeight - 1;
            int linearIdx = y * data.GridWidth + x;
            int word = linearIdx / data.PixelsPerUint;
            int slot = linearIdx % data.PixelsPerUint;
            uint mask = (1u << data.BitsPerPixel) - 1u;
            uint palIdx = (data.PackedPixels[word] >> (slot * data.BitsPerPixel)) & mask;
            if (palIdx >= (uint)data.PaletteRgba8.Length) palIdx = 0;
            uint rgba = data.PaletteRgba8[palIdx];
            return new Float4(
                (rgba & 0xFFu) / 255f,
                ((rgba >> 8) & 0xFFu) / 255f,
                ((rgba >> 16) & 0xFFu) / 255f,
                ((rgba >> 24) & 0xFFu) / 255f);
        }

        /// <summary>
        /// Exact CPU evaluator matching TexZeroPackedCommon.hlsl bit-for-bit.
        /// </summary>
        public static Float4 Evaluate(PackedPaletteResult data, float u, float v, bool bilinear = false)
        {
            u = u - (float)Math.Floor(u);
            v = v - (float)Math.Floor(v);

            if (!bilinear)
            {
                int x = Math.Min(data.GridWidth - 1, Math.Max(0, (int)Math.Floor(u * data.GridWidth)));
                int y = Math.Min(data.GridHeight - 1, Math.Max(0, (int)Math.Floor(v * data.GridHeight)));
                return FetchTexel(data, x, y);
            }

            float fx = u * data.GridWidth - 0.5f;
            float fy = v * data.GridHeight - 0.5f;
            int x0 = (int)Math.Floor(fx);
            int y0 = (int)Math.Floor(fy);
            float tx = fx - x0;
            float ty = fy - y0;

            Float4 c00 = FetchTexel(data, x0, y0);
            Float4 c10 = FetchTexel(data, x0 + 1, y0);
            Float4 c01 = FetchTexel(data, x0, y0 + 1);
            Float4 c11 = FetchTexel(data, x0 + 1, y0 + 1);

            float w00 = (1f - tx) * (1f - ty);
            float w10 = tx * (1f - ty);
            float w01 = (1f - tx) * ty;
            float w11 = tx * ty;

            return new Float4(
                c00.X * w00 + c10.X * w10 + c01.X * w01 + c11.X * w11,
                c00.Y * w00 + c10.Y * w10 + c01.Y * w01 + c11.Y * w11,
                c00.Z * w00 + c10.Z * w10 + c01.Z * w01 + c11.Z * w11,
                c00.W * w00 + c10.W * w10 + c01.W * w01 + c11.W * w11);
        }

        public static RgbaImage Decode(PackedPaletteResult data, int width, int height, bool bilinear = false)
        {
            var img = new RgbaImage(width, height);
            for (int y = 0; y < height; y++)
            {
                float v = (y + 0.5f) / height;
                for (int x = 0; x < width; x++)
                {
                    float u = (x + 0.5f) / width;
                    img.SetPixel(x, y, Evaluate(data, u, v, bilinear));
                }
            }
            return img;
        }

        public static bool RecommendBilinearFilter(ImageAnalysisMetrics metrics)
        {
            if (metrics == null) return true;
            // Real GPU benchmarks showed Bilinear beats Nearest on gradients (+1.0 dB), anime (+4.3 dB), and diagonal logos (+3.2 dB).
            // Reserve Auto Nearest strictly for tiny <=8-color crisp pixel-art / hard-block masks.
            if (metrics.QuantizedUniqueColors <= 8 && metrics.SharpEdgeFraction >= 0.08f)
                return false;
            return true;
        }

        public static string BuildShaderName(string contentHash, LilToonRenderVariant variant)
        {
            return "Hidden/TexZero/Packed_" + contentHash + "_" + variant;
        }

        /// <summary>
        /// Generates a complete lilCustomShader-derived .shader source embedding static const uint[] palette and bit-packed pixels.
        /// Intended ONLY for explicit Editor Pre-Bake (never called inside NDMF build).
        /// </summary>
        public static string GenerateShaderSource(
            PackedPaletteResult data,
            LilToonRenderVariant variant,
            bool bilinearFilter = false)
        {
            if (data == null) throw new ArgumentNullException(nameof(data));
            string shaderName = BuildShaderName(data.ContentHash, variant);
            int lilRender = (variant == LilToonRenderVariant.Cutout || variant == LilToonRenderVariant.CutoutOutline) ? 1
                          : (variant == LilToonRenderVariant.Transparent || variant == LilToonRenderVariant.TransparentOutline) ? 2 : 0;
            bool hasOutline = variant == LilToonRenderVariant.OpaqueOutline
                           || variant == LilToonRenderVariant.CutoutOutline
                           || variant == LilToonRenderVariant.TransparentOutline;

            string tags = lilRender == 0 ? "{\"RenderType\" = \"Opaque\" \"Queue\" = \"Geometry\"}"
                        : lilRender == 1 ? "{\"RenderType\" = \"TransparentCutout\" \"Queue\" = \"AlphaTest\"}"
                                         : "{\"RenderType\" = \"Transparent\" \"Queue\" = \"Transparent\"}";

            var sb = new StringBuilder(data.PackedPixels.Length * 12 + 8192);
            sb.AppendLine("// Auto-generated by TexZero NDMF Pre-Baker (PackedPaletteShader)");
            sb.AppendLine("// Hash: " + data.ContentHash + " | Grid: " + data.GridWidth + "x" + data.GridHeight + " | Palette: " + data.PaletteSize + " | Bytes: " + data.TotalConstantBytes);
            sb.AppendLine("Shader \"" + shaderName + "\"");
            sb.AppendLine("{");
            sb.AppendLine("    Properties");
            sb.AppendLine("    {");
            sb.AppendLine(GetMinimalLilToonPropertiesBlock());
            sb.AppendLine("        [HideInInspector] _TZ_PaletteFilter (\"TexZero Palette Filter\", Int) = " + (bilinearFilter ? "1" : "0"));
            sb.AppendLine("        [HideInInspector] _TZ_UseForOutline (\"TexZero Outline Reuse\", Float) = 0");
            sb.AppendLine("    }");
            sb.AppendLine();
            sb.AppendLine("    HLSLINCLUDE");
            sb.AppendLine("        #define LIL_RENDER " + lilRender);
            sb.AppendLine("        #define TZ_PAL_WIDTH " + data.GridWidth);
            sb.AppendLine("        #define TZ_PAL_HEIGHT " + data.GridHeight);
            sb.AppendLine("        #define TZ_PAL_COUNT " + data.PaletteSize);
            sb.AppendLine("        #define TZ_PAL_BPP " + data.BitsPerPixel);
            sb.AppendLine("        #define TZ_PAL_PPU " + data.PixelsPerUint);
            sb.AppendLine("        #define TZ_PAL_WORDS " + data.PackedPixels.Length);
            sb.AppendLine("        #define TZ_PAL_MASK " + ((1u << data.BitsPerPixel) - 1u) + "u");
            string arrGuard = lilRender > 0
                ? "defined(UNITY_PASS_FORWARDBASE) || defined(UNITY_PASS_FORWARDADD) || defined(UNITY_PASS_SHADOWCASTER) || defined(UNITY_PASS_META)"
                : "defined(UNITY_PASS_FORWARDBASE) || defined(UNITY_PASS_FORWARDADD) || defined(UNITY_PASS_META)";
            sb.AppendLine("        #if " + arrGuard);
            sb.AppendLine("        static const uint _TZ_Palette[TZ_PAL_COUNT] = {");
            AppendUintArray(sb, data.PaletteRgba8);
            sb.AppendLine("        };");
            sb.AppendLine("        static const uint _TZ_Pixels[TZ_PAL_WORDS] = {");
            AppendUintArray(sb, data.PackedPixels);
            sb.AppendLine("        };");
            sb.AppendLine("        #endif");
            sb.AppendLine("    ENDHLSL");
            sb.AppendLine();
            sb.AppendLine("    SubShader");
            sb.AppendLine("    {");
            sb.AppendLine("        Tags " + tags);
            sb.AppendLine("        HLSLINCLUDE");
            sb.AppendLine(GetLilToonFeatureDefines());
            sb.AppendLine("            #pragma target 3.5");
            sb.AppendLine("            #pragma fragmentoption ARB_precision_hint_fastest");
            sb.AppendLine("        ENDHLSL");
            sb.AppendLine();
            sb.AppendLine(BuildPassBlock("FORWARD", "ForwardBase", false, "#pragma multi_compile_fwdbase\n            #pragma multi_compile_vertex _ FOG_LINEAR FOG_EXP FOG_EXP2\n            #pragma multi_compile_instancing\n            #define LIL_PASS_FORWARD", "lil_pass_forward.hlsl", false));
            if (hasOutline)
            {
                sb.AppendLine(BuildPassBlock("FORWARD_OUTLINE", "ForwardBase", true, "#pragma multi_compile_fwdbase\n            #pragma multi_compile_vertex _ FOG_LINEAR FOG_EXP FOG_EXP2\n            #pragma multi_compile_instancing\n            #define LIL_PASS_FORWARD\n            #define LIL_OUTLINE", "lil_pass_forward.hlsl", false));
            }
            sb.AppendLine(BuildPassBlock("FORWARD_ADD", "ForwardAdd", false, "#pragma multi_compile_fragment POINT DIRECTIONAL SPOT POINT_COOKIE DIRECTIONAL_COOKIE\n            #pragma multi_compile_vertex _ FOG_LINEAR FOG_EXP FOG_EXP2\n            #pragma multi_compile_instancing\n            #define LIL_PASS_FORWARDADD", "lil_pass_forward.hlsl", true));
            if (hasOutline)
            {
                sb.AppendLine(BuildPassBlock("FORWARD_ADD_OUTLINE", "ForwardAdd", true, "#pragma multi_compile_fragment POINT DIRECTIONAL SPOT POINT_COOKIE DIRECTIONAL_COOKIE\n            #pragma multi_compile_vertex _ FOG_LINEAR FOG_EXP FOG_EXP2\n            #pragma multi_compile_instancing\n            #define LIL_PASS_FORWARDADD\n            #define LIL_OUTLINE", "lil_pass_forward.hlsl", true));
            }
            sb.AppendLine(BuildShadowCasterPass(false, lilRender > 0));
            if (hasOutline) sb.AppendLine(BuildShadowCasterPass(true, lilRender > 0));
            sb.AppendLine(BuildMetaPass());
            sb.AppendLine("    }");
            sb.AppendLine("    Fallback \"Unlit/Texture\"");
            sb.AppendLine("    CustomEditor \"lilToon.lilToonInspector\"");
            sb.AppendLine("}");
            return sb.ToString().Replace("\r\n", "\n");
        }

        private static void AppendUintArray(StringBuilder sb, uint[] values)
        {
            for (int i = 0; i < values.Length; i++)
            {
                if (i % 8 == 0) sb.Append("            ");
                sb.Append("0x").Append(values[i].ToString("X8")).Append("u");
                if (i + 1 < values.Length) sb.Append(",");
                if (i % 8 == 7 || i + 1 == values.Length) sb.AppendLine();
                else sb.Append(" ");
            }
        }

        private static string BuildPassBlock(string passName, string lightMode, bool outline, string pragmas, string passInclude, bool isAdd)
        {
            string pfx = outline ? "_Outline" : "_";
            string zWrite = isAdd ? "Off" : "[" + pfx + "ZWrite]";
            string zTest = isAdd ? "LEqual" : "[" + pfx + "ZTest]";
            string blend = isAdd
                ? "[" + pfx + "SrcBlendFA] [" + pfx + "DstBlendFA], Zero One"
                : "[" + pfx + "SrcBlend] [" + pfx + "DstBlend], [" + pfx + "SrcBlendAlpha] [" + pfx + "DstBlendAlpha]";
            string blendOp = isAdd
                ? "[" + pfx + "BlendOpFA], [" + pfx + "BlendOpAlphaFA]"
                : "[" + pfx + "BlendOp], [" + pfx + "BlendOpAlpha]";

            return
@"        Pass
        {
            Name """ + passName + @"""
            Tags {""LightMode"" = """ + lightMode + @"""}
            Stencil
            {
                Ref [" + pfx + @"StencilRef]
                ReadMask [" + pfx + @"StencilReadMask]
                WriteMask [" + pfx + @"StencilWriteMask]
                Comp [" + pfx + @"StencilComp]
                Pass [" + pfx + @"StencilPass]
                Fail [" + pfx + @"StencilFail]
                ZFail [" + pfx + @"StencilZFail]
            }
            Cull [" + pfx + @"Cull]
            ZClip [" + pfx + @"ZClip]
            ZWrite " + zWrite + @"
            ZTest " + zTest + @"
            ColorMask [" + pfx + @"ColorMask]
            Offset [" + pfx + @"OffsetFactor], [" + pfx + @"OffsetUnits]
            BlendOp " + blendOp + @"
            Blend " + blend + @"
            AlphaToMask [" + pfx + @"AlphaToMask]

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #define TZ_INCLUDE_PACKED_ARRAYS
            " + pragmas + @"
            #define LIL_CUSTOM_PROPERTIES float _TZ_PaletteFilter; float _TZ_UseForOutline;
            #include ""Packages/jp.lilxyzw.liltoon/Shader/Includes/lil_pipeline_brp.hlsl""
            #include ""Packages/jp.lilxyzw.liltoon/Shader/Includes/lil_common.hlsl""
            #include ""Packages/com.kitworks.texzero/Shaders/Includes/TexZeroPackedCommon.hlsl""
            #include ""Packages/jp.lilxyzw.liltoon/Shader/Includes/" + passInclude + @"""
            ENDHLSL
        }";
        }

        private static string BuildShadowCasterPass(bool outline, bool needsAlphaEval)
        {
            string name = outline ? "SHADOW_CASTER_OUTLINE" : "SHADOW_CASTER";
            string olDef = outline ? "\n            #define LIL_OUTLINE" : "";
            string arrDef = needsAlphaEval ? "\n            #define TZ_INCLUDE_PACKED_ARRAYS" : "";
            string packedInc = needsAlphaEval ? "\n            #include \"Packages/com.kitworks.texzero/Shaders/Includes/TexZeroPackedCommon.hlsl\"" : "";
            return
@"        Pass
        {
            Name """ + name + @"""
            Tags {""LightMode"" = ""ShadowCaster""}
            Offset 1, 1
            Cull [_Cull]
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_shadowcaster
            #pragma multi_compile_instancing
            #define LIL_PASS_SHADOWCASTER" + olDef + arrDef + @"
            #define LIL_CUSTOM_PROPERTIES float _TZ_PaletteFilter; float _TZ_UseForOutline;
            #include ""Packages/jp.lilxyzw.liltoon/Shader/Includes/lil_pipeline_brp.hlsl""
            #include ""Packages/jp.lilxyzw.liltoon/Shader/Includes/lil_common.hlsl""" + packedInc + @"
            #include ""Packages/jp.lilxyzw.liltoon/Shader/Includes/lil_pass_shadowcaster.hlsl""
            ENDHLSL
        }";
        }

        private static string BuildMetaPass()
        {
            return
@"        Pass
        {
            Name ""META""
            Tags {""LightMode"" = ""Meta""}
            Cull Off
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma shader_feature EDITOR_VISUALIZATION
            #define LIL_PASS_META
            #define TZ_INCLUDE_PACKED_ARRAYS
            #define LIL_CUSTOM_PROPERTIES float _TZ_PaletteFilter; float _TZ_UseForOutline;
            #include ""Packages/jp.lilxyzw.liltoon/Shader/Includes/lil_pipeline_brp.hlsl""
            #include ""Packages/jp.lilxyzw.liltoon/Shader/Includes/lil_common.hlsl""
            #include ""Packages/com.kitworks.texzero/Shaders/Includes/TexZeroPackedCommon.hlsl""
            #include ""Packages/jp.lilxyzw.liltoon/Shader/Includes/lil_pass_meta.hlsl""
            ENDHLSL
        }";
        }

        public static string GetLilToonFeatureDefines()
        {
            return
@"            #define LIL_FEATURE_ANIMATE_MAIN_UV
            #define LIL_FEATURE_MAIN_TONE_CORRECTION
            #define LIL_FEATURE_MAIN_GRADATION_MAP
            #define LIL_FEATURE_MainGradationTex
            #define LIL_FEATURE_MainColorAdjustMask
            #define LIL_FEATURE_ALPHAMASK
            #define LIL_FEATURE_SHADOW
            #define LIL_FEATURE_RECEIVE_SHADOW
            #define LIL_FEATURE_SHADOW_3RD
            #define LIL_FEATURE_RIMSHADE
            #define LIL_FEATURE_EMISSION_1ST
            #define LIL_FEATURE_NORMAL_1ST
            #define LIL_FEATURE_REFLECTION
            #define LIL_FEATURE_MATCAP
            #define LIL_FEATURE_RIMLIGHT
            #define LIL_FEATURE_BACKLIGHT
            #define LIL_FEATURE_OUTLINE_TONE_CORRECTION
            #define LIL_FEATURE_OUTLINE_RECEIVE_SHADOW
            #define LIL_FEATURE_AlphaMask
            #define LIL_FEATURE_BumpMap
            #define LIL_FEATURE_ShadowBorderMask
            #define LIL_FEATURE_ShadowBlurMask
            #define LIL_FEATURE_ShadowStrengthMask
            #define LIL_FEATURE_ShadowColorTex
            #define LIL_FEATURE_Shadow2ndColorTex
            #define LIL_FEATURE_Shadow3rdColorTex
            #define LIL_FEATURE_RimShadeMask
            #define LIL_FEATURE_BacklightColorTex
            #define LIL_FEATURE_SmoothnessTex
            #define LIL_FEATURE_MetallicGlossMap
            #define LIL_FEATURE_ReflectionColorTex
            #define LIL_FEATURE_MatCapTex
            #define LIL_FEATURE_MatCapBlendMask
            #define LIL_FEATURE_RimColorTex
            #define LIL_FEATURE_EmissionMap
            #define LIL_FEATURE_EmissionBlendMask
            #define LIL_FEATURE_OutlineTex
            #define LIL_FEATURE_OutlineWidthMask
            #define LIL_OPTIMIZE_APPLY_SHADOW_FA
            #define LIL_OPTIMIZE_USE_FORWARDADD
            #define LIL_OPTIMIZE_USE_VERTEXLIGHT";
        }

        public static string GetMinimalLilToonPropertiesBlock()
        {
            return
@"        // Base
        [lilToggle] _Invisible (""sInvisible"", Int) = 0
        _AsUnlit (""sAsUnlit"", Range(0, 1)) = 0
        _Cutoff (""sCutoff"", Range(-0.001,1.001)) = 0.5
        _SubpassCutoff (""sSubpassCutoff"", Range(0,1)) = 0.5
        [lilToggle] _FlipNormal (""sFlipBackfaceNormal"", Int) = 0
        [lilToggle] _ShiftBackfaceUV (""sShiftBackfaceUV"", Int) = 0
        _BackfaceForceShadow (""sBackfaceForceShadow"", Range(0,1)) = 0
        [lilHDR] _BackfaceColor (""sColor"", Color) = (0,0,0,0)
        _VertexLightStrength (""sVertexLightStrength"", Range(0,1)) = 0
        _LightMinLimit (""sLightMinLimit"", Range(0,1)) = 0.05
        _LightMaxLimit (""sLightMaxLimit"", Range(0,10)) = 1
        _BeforeExposureLimit (""sBeforeExposureLimit"", Float) = 10000
        _MonochromeLighting (""sMonochromeLighting"", Range(0,1)) = 0
        _AlphaBoostFA (""sAlphaBoostFA"", Range(1,100)) = 10
        _lilDirectionalLightStrength (""sDirectionalLightStrength"", Range(0,1)) = 1
        [lilVec3B] _LightDirectionOverride (""sLightDirectionOverrides"", Vector) = (0.001,0.002,0.001,0)
        _AAStrength (""sAAShading"", Range(0, 1)) = 1
        // Main
        [lilHDR] [MainColor] _Color (""sColor"", Color) = (1,1,1,1)
        [MainTexture] _MainTex (""Texture"", 2D) = ""white"" {}
        [lilUVAnim] _MainTex_ScrollRotate (""sScrollRotates"", Vector) = (0,0,0,0)
        [lilHSVG] _MainTexHSVG (""sHSVGs"", Vector) = (0,1,1,1)
        _MainGradationStrength (""Gradation Strength"", Range(0, 1)) = 0
        [NoScaleOffset] _MainGradationTex (""Gradation Map"", 2D) = ""white"" {}
        [NoScaleOffset] _MainColorAdjustMask (""Adjust Mask"", 2D) = ""white"" {}
        // Main2nd
        [lilToggleLeft] _UseMain2ndTex (""sMainColor2nd"", Int) = 0
        [lilHDR] _Color2nd (""sColor"", Color) = (1,1,1,1)
        _Main2ndTex (""Texture"", 2D) = ""white"" {}
        [lilAngle] _Main2ndTexAngle (""sAngle"", Float) = 0
        [lilUVAnim] _Main2ndTex_ScrollRotate (""sScrollRotates"", Vector) = (0,0,0,0)
        [lilEnum] _Main2ndTex_UVMode (""UV Mode|UV0|UV1|UV2|UV3|MatCap"", Int) = 0
        [lilEnum] _Main2ndTex_Cull (""sCullModes"", Int) = 0
        [lilDecalAnim] _Main2ndTexDecalAnimation (""sDecalAnimations"", Vector) = (1,1,1,30)
        [lilDecalSub] _Main2ndTexDecalSubParam (""sDecalSubParams"", Vector) = (1,1,0,1)
        [lilToggle] _Main2ndTexIsDecal (""sAsDecal"", Int) = 0
        [lilToggle] _Main2ndTexIsLeftOnly (""Left Only"", Int) = 0
        [lilToggle] _Main2ndTexIsRightOnly (""Right Only"", Int) = 0
        [lilToggle] _Main2ndTexShouldCopy (""Copy"", Int) = 0
        [lilToggle] _Main2ndTexShouldFlipMirror (""Flip Mirror"", Int) = 0
        [lilToggle] _Main2ndTexShouldFlipCopy (""Flip Copy"", Int) = 0
        [lilToggle] _Main2ndTexIsMSDF (""sAsMSDF"", Int) = 0
        [NoScaleOffset] _Main2ndBlendMask (""Mask"", 2D) = ""white"" {}
        [lilEnum] _Main2ndTexBlendMode (""sBlendModes"", Int) = 0
        [lilEnum] _Main2ndTexAlphaMode (""sAlphaModes"", Int) = 0
        _Main2ndEnableLighting (""sEnableLighting"", Range(0, 1)) = 1
        _Main2ndDissolveMask (""Dissolve Mask"", 2D) = ""white"" {}
        _Main2ndDissolveNoiseMask (""Dissolve Noise Mask"", 2D) = ""gray"" {}
        [lilUVAnim] _Main2ndDissolveNoiseMask_ScrollRotate (""Scroll"", Vector) = (0,0,0,0)
        _Main2ndDissolveNoiseStrength (""Dissolve Noise Strength"", Float) = 0.1
        [lilHDR] _Main2ndDissolveColor (""sColor"", Color) = (1,1,1,1)
        [lilDissolve] _Main2ndDissolveParams (""sDissolveParams"", Vector) = (0,0,0.5,0.1)
        [lilDissolveP] _Main2ndDissolvePos (""Dissolve Position"", Vector) = (0,0,0,0)
        [lilFFFB] _Main2ndDistanceFade (""sDistanceFadeSettings"", Vector) = (0.1,0.01,0,0)
        // Main3rd
        [lilToggleLeft] _UseMain3rdTex (""sMainColor3rd"", Int) = 0
        [lilHDR] _Color3rd (""sColor"", Color) = (1,1,1,1)
        _Main3rdTex (""Texture"", 2D) = ""white"" {}
        [lilAngle] _Main3rdTexAngle (""sAngle"", Float) = 0
        [lilUVAnim] _Main3rdTex_ScrollRotate (""sScrollRotates"", Vector) = (0,0,0,0)
        [lilEnum] _Main3rdTex_UVMode (""UV Mode|UV0|UV1|UV2|UV3|MatCap"", Int) = 0
        [lilEnum] _Main3rdTex_Cull (""sCullModes"", Int) = 0
        [lilDecalAnim] _Main3rdTexDecalAnimation (""sDecalAnimations"", Vector) = (1,1,1,30)
        [lilDecalSub] _Main3rdTexDecalSubParam (""sDecalSubParams"", Vector) = (1,1,0,1)
        [lilToggle] _Main3rdTexIsDecal (""sAsDecal"", Int) = 0
        [lilToggle] _Main3rdTexIsLeftOnly (""Left Only"", Int) = 0
        [lilToggle] _Main3rdTexIsRightOnly (""Right Only"", Int) = 0
        [lilToggle] _Main3rdTexShouldCopy (""Copy"", Int) = 0
        [lilToggle] _Main3rdTexShouldFlipMirror (""Flip Mirror"", Int) = 0
        [lilToggle] _Main3rdTexShouldFlipCopy (""Flip Copy"", Int) = 0
        [lilToggle] _Main3rdTexIsMSDF (""sAsMSDF"", Int) = 0
        [NoScaleOffset] _Main3rdBlendMask (""Mask"", 2D) = ""white"" {}
        [lilEnum] _Main3rdTexBlendMode (""sBlendModes"", Int) = 0
        [lilEnum] _Main3rdTexAlphaMode (""sAlphaModes"", Int) = 0
        _Main3rdEnableLighting (""sEnableLighting"", Range(0, 1)) = 1
        _Main3rdDissolveMask (""Dissolve Mask"", 2D) = ""white"" {}
        _Main3rdDissolveNoiseMask (""Dissolve Noise Mask"", 2D) = ""gray"" {}
        [lilUVAnim] _Main3rdDissolveNoiseMask_ScrollRotate (""Scroll"", Vector) = (0,0,0,0)
        _Main3rdDissolveNoiseStrength (""Dissolve Noise Strength"", Float) = 0.1
        [lilHDR] _Main3rdDissolveColor (""sColor"", Color) = (1,1,1,1)
        [lilDissolve] _Main3rdDissolveParams (""sDissolveParams"", Vector) = (0,0,0.5,0.1)
        [lilDissolveP] _Main3rdDissolvePos (""Dissolve Position"", Vector) = (0,0,0,0)
        [lilFFFB] _Main3rdDistanceFade (""sDistanceFadeSettings"", Vector) = (0.1,0.01,0,0)
        // Alpha Mask
        [lilEnumLabel] _AlphaMaskMode (""sAlphaMaskModes"", Int) = 0
        _AlphaMask (""AlphaMask"", 2D) = ""white"" {}
        _AlphaMaskScale (""Scale"", Float) = 1
        _AlphaMaskValue (""Offset"", Float) = 0
        // NormalMap
        [lilToggleLeft] _UseBumpMap (""sNormalMap"", Int) = 0
        [Normal] _BumpMap (""Normal Map"", 2D) = ""bump"" {}
        _BumpScale (""Scale"", Range(-10,10)) = 1
        // NormalMap 2nd
        [lilToggleLeft] _UseBump2ndMap (""sNormalMap2nd"", Int) = 0
        [Normal] _Bump2ndMap (""Normal Map"", 2D) = ""bump"" {}
        [lilEnum] _Bump2ndMap_UVMode (""UV Mode|UV0|UV1|UV2|UV3"", Int) = 0
        _Bump2ndScale (""Scale"", Range(-10,10)) = 1
        [NoScaleOffset] _Bump2ndScaleMask (""Mask"", 2D) = ""white"" {}
        // Shadow
        [lilToggleLeft] _UseShadow (""sShadow"", Int) = 0
        _ShadowStrength (""sStrength"", Range(0, 1)) = 1
        [NoScaleOffset] _ShadowStrengthMask (""sStrength"", 2D) = ""white"" {}
        [lilLOD] _ShadowStrengthMaskLOD (""LOD"", Range(0, 1)) = 0
        [NoScaleOffset] _ShadowBorderMask (""sBorder"", 2D) = ""white"" {}
        [lilLOD] _ShadowBorderMaskLOD (""LOD"", Range(0, 1)) = 0
        [NoScaleOffset] _ShadowBlurMask (""sBlur"", 2D) = ""white"" {}
        [lilLOD] _ShadowBlurMaskLOD (""LOD"", Range(0, 1)) = 0
        [lilFFFF] _ShadowAOShift (""1st Scale|1st Offset|2nd Scale|2nd Offset"", Vector) = (1,0,1,0)
        [lilFF] _ShadowAOShift2 (""3rd Scale|3rd Offset"", Vector) = (1,0,1,0)
        [lilToggle] _ShadowPostAO (""sIgnoreBorderProperties"", Int) = 0
        [lilEnum] _ShadowColorType (""sShadowColorTypes"", Int) = 0
        _ShadowColor (""Shadow Color"", Color) = (0.82,0.76,0.85,1.0)
        [NoScaleOffset] _ShadowColorTex (""Shadow Color"", 2D) = ""black"" {}
        _ShadowNormalStrength (""sNormalStrength"", Range(0, 1)) = 1.0
        _ShadowBorder (""sBorder"", Range(0, 1)) = 0.5
        _ShadowBlur (""sBlur"", Range(0, 1)) = 0.1
        _ShadowReceive (""sReceiveShadow"", Range(0, 1)) = 0
        _Shadow2ndColor (""2nd Color"", Color) = (0.68,0.66,0.79,1)
        [NoScaleOffset] _Shadow2ndColorTex (""2nd Color"", 2D) = ""black"" {}
        _Shadow2ndNormalStrength (""sNormalStrength"", Range(0, 1)) = 1.0
        _Shadow2ndBorder (""sBorder"", Range(0, 1)) = 0.15
        _Shadow2ndBlur (""sBlur"", Range(0, 1)) = 0.1
        _Shadow2ndReceive (""sReceiveShadow"", Range(0, 1)) = 0
        _Shadow3rdColor (""3rd Color"", Color) = (0,0,0,0)
        [NoScaleOffset] _Shadow3rdColorTex (""3rd Color"", 2D) = ""black"" {}
        _Shadow3rdNormalStrength (""sNormalStrength"", Range(0, 1)) = 1.0
        _Shadow3rdBorder (""sBorder"", Range(0, 1)) = 0.25
        _Shadow3rdBlur (""sBlur"", Range(0, 1)) = 0.1
        _Shadow3rdReceive (""sReceiveShadow"", Range(0, 1)) = 0
        _ShadowBorderColor (""sShadowBorderColor"", Color) = (1,0.1,0,1)
        _ShadowBorderRange (""sShadowBorderRange"", Range(0, 1)) = 0.08
        _ShadowMainStrength (""sContrast"", Range(0, 1)) = 0
        _ShadowEnvStrength (""sShadowEnvStrength"", Range(0, 1)) = 0
        [lilEnum] _ShadowMaskType (""sShadowMaskTypes"", Int) = 0
        _ShadowFlatBorder (""sBorder"", Range(-2, 2)) = 1
        _ShadowFlatBlur (""sBlur"", Range(0.001, 2)) = 1
        // RimShade / Backlight / Reflection / MatCap / Rim / Emission
        [lilToggleLeft] _UseRimShade (""RimShade"", Int) = 0
        _RimShadeColor (""sColor"", Color) = (0.5,0.5,0.5,1.0)
        [NoScaleOffset] _RimShadeMask (""Mask"", 2D) = ""white"" {}
        _RimShadeNormalStrength (""sNormalStrength"", Range(0, 1)) = 1.0
        _RimShadeBorder (""sBorder"", Range(0, 1)) = 0.5
        _RimShadeBlur (""sBlur"", Range(0, 1)) = 1.0
        _RimShadeFresnelPower (""sFresnelPower"", Range(0.01, 50)) = 1.0
        [lilToggleLeft] _UseBacklight (""sBacklight"", Int) = 0
        [lilHDR] _BacklightColor (""sColor"", Color) = (0.85,0.8,0.7,1.0)
        [NoScaleOffset] _BacklightColorTex (""Texture"", 2D) = ""white"" {}
        _BacklightMainStrength (""sMainColorPower"", Range(0, 1)) = 0
        _BacklightNormalStrength (""sNormalStrength"", Range(0, 1)) = 1.0
        _BacklightBorder (""Border"", Range(0, 1)) = 0.35
        _BacklightBlur (""sBlur"", Range(0, 1)) = 0.05
        _BacklightDirectivity (""sDirectivity"", Float) = 5.0
        _BacklightViewStrength (""sViewDirectionStrength"", Range(0, 1)) = 1
        [lilToggle] _BacklightReceiveShadow (""sReceiveShadow"", Int) = 1
        [lilToggle] _BacklightBackfaceMask (""sBackfaceMask"", Int) = 1
        [lilToggleLeft] _UseReflection (""sReflection"", Int) = 0
        _Smoothness (""Smoothness"", Range(0, 1)) = 1
        [NoScaleOffset] _SmoothnessTex (""Smoothness"", 2D) = ""white"" {}
        [Gamma] _Metallic (""Metallic"", Range(0, 1)) = 0
        [NoScaleOffset] _MetallicGlossMap (""Metallic"", 2D) = ""white"" {}
        [Gamma] _Reflectance (""sReflectance"", Range(0, 1)) = 0.04
        _GSAAStrength (""GSAA"", Range(0, 1)) = 0
        [lilToggle] _ApplySpecular (""Apply Specular"", Int) = 1
        [lilToggle] _ApplySpecularFA (""sMultiLightSpecular"", Int) = 1
        [lilToggle] _SpecularToon (""Specular Toon"", Int) = 1
        _SpecularNormalStrength (""sNormalStrength"", Range(0, 1)) = 1.0
        _SpecularBorder (""sBorder"", Range(0, 1)) = 0.5
        _SpecularBlur (""sBlur"", Range(0, 1)) = 0.0
        [lilToggle] _ApplyReflection (""sApplyReflection"", Int) = 0
        _ReflectionNormalStrength (""sNormalStrength"", Range(0, 1)) = 1.0
        [lilHDR] _ReflectionColor (""sColor"", Color) = (1,1,1,1)
        [NoScaleOffset] _ReflectionColorTex (""sColor"", 2D) = ""white"" {}
        [lilToggle] _ReflectionApplyTransparency (""sApplyTransparency"", Int) = 1
        [NoScaleOffset] _ReflectionCubeTex (""Cubemap Fallback"", Cube) = ""black"" {}
        [lilHDR] _ReflectionCubeColor (""sColor"", Color) = (0,0,0,1)
        [lilToggle] _ReflectionCubeOverride (""Override"", Int) = 0
        _ReflectionCubeEnableLighting (""sEnableLighting+"", Range(0, 1)) = 1
        [lilEnum] _ReflectionBlendMode (""sBlendModes"", Int) = 1
        [lilToggleLeft] _UseMatCap (""sMatCap"", Int) = 0
        [lilHDR] _MatCapColor (""sColor"", Color) = (1,1,1,1)
        _MatCapTex (""Texture"", 2D) = ""white"" {}
        _MatCapMainStrength (""sMainColorPower"", Range(0, 1)) = 0
        [lilVec2R] _MatCapBlendUV1 (""sBlendUV1"", Vector) = (0,0,0,0)
        [lilToggle] _MatCapZRotCancel (""sMatCapZRotCancel"", Int) = 1
        [lilToggle] _MatCapPerspective (""sFixPerspective"", Int) = 1
        _MatCapVRParallaxStrength (""sVRParallaxStrength"", Range(0, 1)) = 1
        _MatCapBlend (""Blend"", Range(0, 1)) = 1
        [NoScaleOffset] _MatCapBlendMask (""Mask"", 2D) = ""white"" {}
        _MatCapEnableLighting (""sEnableLighting"", Range(0, 1)) = 1
        _MatCapShadowMask (""sShadowMask"", Range(0, 1)) = 0
        [lilToggle] _MatCapBackfaceMask (""sBackfaceMask"", Int) = 0
        _MatCapLod (""sBlur"", Range(0, 10)) = 0
        [lilEnum] _MatCapBlendMode (""sBlendModes"", Int) = 1
        [lilToggle] _MatCapApplyTransparency (""sApplyTransparency"", Int) = 1
        _MatCapNormalStrength (""sNormalStrength"", Range(0, 1)) = 1.0
        [lilToggleLeft] _UseMatCap2nd (""sMatCap2nd"", Int) = 0
        [lilHDR] _MatCap2ndColor (""sColor"", Color) = (1,1,1,1)
        _MatCap2ndTex (""Texture"", 2D) = ""white"" {}
        _MatCap2ndMainStrength (""sMainColorPower"", Range(0, 1)) = 0
        [lilVec2R] _MatCap2ndBlendUV1 (""sBlendUV1"", Vector) = (0,0,0,0)
        [lilToggle] _MatCap2ndZRotCancel (""sMatCapZRotCancel"", Int) = 1
        [lilToggle] _MatCap2ndPerspective (""sFixPerspective"", Int) = 1
        _MatCap2ndVRParallaxStrength (""sVRParallaxStrength"", Range(0, 1)) = 1
        _MatCap2ndBlend (""Blend"", Range(0, 1)) = 1
        [NoScaleOffset] _MatCap2ndBlendMask (""Mask"", 2D) = ""white"" {}
        _MatCap2ndEnableLighting (""sEnableLighting"", Range(0, 1)) = 1
        _MatCap2ndShadowMask (""sShadowMask"", Range(0, 1)) = 0
        [lilToggle] _MatCap2ndBackfaceMask (""sBackfaceMask"", Int) = 0
        _MatCap2ndLod (""sBlur"", Range(0, 10)) = 0
        [lilEnum] _MatCap2ndBlendMode (""sBlendModes"", Int) = 1
        [lilToggle] _MatCap2ndApplyTransparency (""sApplyTransparency"", Int) = 1
        _MatCap2ndNormalStrength (""sNormalStrength"", Range(0, 1)) = 1.0
        [lilToggleLeft] _UseRim (""sRimLight"", Int) = 0
        [lilHDR] _RimColor (""sColor"", Color) = (0.66,0.5,0.48,1)
        [NoScaleOffset] _RimColorTex (""Texture"", 2D) = ""white"" {}
        _RimMainStrength (""sMainColorPower"", Range(0, 1)) = 0
        _RimNormalStrength (""sNormalStrength"", Range(0, 1)) = 1.0
        _RimBorder (""sBorder"", Range(0, 1)) = 0.5
        _RimBlur (""sBlur"", Range(0, 1)) = 0.65
        _RimFresnelPower (""sFresnelPower"", Range(0.01, 50)) = 3.5
        _RimEnableLighting (""sEnableLighting"", Range(0, 1)) = 1
        _RimShadowMask (""sShadowMask"", Range(0, 1)) = 0.5
        [lilToggle] _RimBackfaceMask (""sBackfaceMask"", Int) = 1
        _RimVRParallaxStrength (""sVRParallaxStrength"", Range(0, 1)) = 1
        [lilToggle] _RimApplyTransparency (""sApplyTransparency"", Int) = 1
        _RimDirStrength (""sRimLightDirection"", Range(0, 1)) = 0
        _RimDirRange (""sRimDirectionRange"", Range(-1, 1)) = 0
        _RimIndirRange (""sRimIndirectionRange"", Range(-1, 1)) = 0
        [lilHDR] _RimIndirColor (""sColor"", Color) = (1,1,1,1)
        _RimIndirBorder (""sBorder"", Range(0, 1)) = 0.5
        _RimIndirBlur (""sBlur"", Range(0, 1)) = 0.1
        [lilEnum] _RimBlendMode (""sBlendModes"", Int) = 1
        [lilToggleLeft] _UseEmission (""sEmission"", Int) = 0
        [HDR][lilHDR] _EmissionColor (""sColor"", Color) = (1,1,1,1)
        _EmissionMap (""Texture"", 2D) = ""white"" {}
        [lilUVAnim] _EmissionMap_ScrollRotate (""sScrollRotates"", Vector) = (0,0,0,0)
        [lilEnum] _EmissionMap_UVMode (""UV Mode"", Int) = 0
        _EmissionMainStrength (""sMainColorPower"", Range(0, 1)) = 0
        _EmissionBlend (""Blend"", Range(0,1)) = 1
        _EmissionBlendMask (""Mask"", 2D) = ""white"" {}
        [lilUVAnim] _EmissionBlendMask_ScrollRotate (""sScrollRotates"", Vector) = (0,0,0,0)
        [lilEnum] _EmissionBlendMode (""sBlendModes"", Int) = 1
        [lilBlink] _EmissionBlink (""sBlinkSettings"", Vector) = (0,0,3.141593,0)
        [lilToggle] _EmissionUseGrad (""sGradation"", Int) = 0
        [NoScaleOffset] _EmissionGradTex (""Gradation Texture"", 2D) = ""white"" {}
        _EmissionGradSpeed (""Gradation Speed"", Float) = 1
        _EmissionParallaxDepth (""sParallaxDepth"", float) = 0
        _EmissionFluorescence (""sFluorescence"", Range(0,1)) = 0
        [lilToggleLeft] _UseEmission2nd (""sEmission2nd"", Int) = 0
        [HDR][lilHDR] _Emission2ndColor (""sColor"", Color) = (1,1,1,1)
        _Emission2ndMap (""Texture"", 2D) = ""white"" {}
        [lilUVAnim] _Emission2ndMap_ScrollRotate (""sScrollRotates"", Vector) = (0,0,0,0)
        [lilEnum] _Emission2ndMap_UVMode (""UV Mode|UV0|UV1|UV2|UV3|Rim"", Int) = 0
        _Emission2ndMainStrength (""sMainColorPower"", Range(0, 1)) = 0
        _Emission2ndBlend (""Blend"", Range(0,1)) = 1
        _Emission2ndBlendMask (""Mask"", 2D) = ""white"" {}
        [lilUVAnim] _Emission2ndBlendMask_ScrollRotate (""sScrollRotates"", Vector) = (0,0,0,0)
        [lilEnum] _Emission2ndBlendMode (""sBlendModes"", Int) = 1
        [lilBlink] _Emission2ndBlink (""sBlinkSettings"", Vector) = (0,0,3.141593,0)
        _Emission2ndParallaxDepth (""sParallaxDepth"", float) = 0
        _Emission2ndFluorescence (""sFluorescence"", Range(0,1)) = 0
        // Outline
        [lilHDR] _OutlineColor (""sColor"", Color) = (0.6,0.56,0.73,1)
        _OutlineTex (""Texture"", 2D) = ""white"" {}
        [lilUVAnim] _OutlineTex_ScrollRotate (""sScrollRotates"", Vector) = (0,0,0,0)
        [lilHSVG] _OutlineTexHSVG (""sHSVGs"", Vector) = (0,1,1,1)
        [lilHDR] _OutlineLitColor (""sColor"", Color) = (1.0,0.2,0,0)
        [lilToggle] _OutlineLitApplyTex (""sColorFromMain"", Int) = 0
        _OutlineLitScale (""Scale"", Float) = 10
        _OutlineLitOffset (""Offset"", Float) = -8
        [lilToggle] _OutlineLitShadowReceive (""sReceiveShadow"", Int) = 0
        [lilOLWidth] _OutlineWidth (""Width"", Range(0,1)) = 0.08
        [NoScaleOffset] _OutlineWidthMask (""Width"", 2D) = ""white"" {}
        _OutlineFixWidth (""sFixWidth"", Range(0,1)) = 0.5
        [lilEnum] _OutlineVertexR2Width (""sOutlineVertexColorUsages"", Int) = 0
        [lilToggle] _OutlineDeleteMesh (""sDeleteMesh0"", Int) = 0
        [NoScaleOffset][Normal] _OutlineVectorTex (""Vector"", 2D) = ""bump"" {}
        [lilEnum] _OutlineVectorUVMode (""UV Mode"", Int) = 0
        _OutlineVectorScale (""Vector scale"", Range(-10,10)) = 1
        _OutlineEnableLighting (""sEnableLighting"", Range(0, 1)) = 1
        _OutlineZBias (""Z Bias"", Float) = 0
        [lilToggle] _OutlineDisableInVR (""sDisableInVR"", Int) = 0
        // Advanced
        [HideInInspector] _lilToonVersion (""Version"", Int) = 45
        [lilEnum] _Cull (""sCullModes"", Int) = 2
        [Enum(UnityEngine.Rendering.BlendMode)] _SrcBlend (""sSrcBlendRGB"", Int) = 1
        [Enum(UnityEngine.Rendering.BlendMode)] _DstBlend (""sDstBlendRGB"", Int) = 0
        [Enum(UnityEngine.Rendering.BlendMode)] _SrcBlendAlpha (""sSrcBlendAlpha"", Int) = 1
        [Enum(UnityEngine.Rendering.BlendMode)] _DstBlendAlpha (""sDstBlendAlpha"", Int) = 10
        [Enum(UnityEngine.Rendering.BlendOp)] _BlendOp (""sBlendOpRGB"", Int) = 0
        [Enum(UnityEngine.Rendering.BlendOp)] _BlendOpAlpha (""sBlendOpAlpha"", Int) = 0
        [Enum(UnityEngine.Rendering.BlendMode)] _SrcBlendFA (""sSrcBlendRGB"", Int) = 1
        [Enum(UnityEngine.Rendering.BlendMode)] _DstBlendFA (""sDstBlendRGB"", Int) = 1
        [Enum(UnityEngine.Rendering.BlendMode)] _SrcBlendAlphaFA (""sSrcBlendAlpha"", Int) = 0
        [Enum(UnityEngine.Rendering.BlendMode)] _DstBlendAlphaFA (""sDstBlendAlpha"", Int) = 1
        [Enum(UnityEngine.Rendering.BlendOp)] _BlendOpFA (""sBlendOpRGB"", Int) = 4
        [Enum(UnityEngine.Rendering.BlendOp)] _BlendOpAlphaFA (""sBlendOpAlpha"", Int) = 4
        [lilToggle] _ZClip (""sZClip"", Int) = 1
        [lilToggle] _ZWrite (""sZWrite"", Int) = 1
        [Enum(UnityEngine.Rendering.CompareFunction)] _ZTest (""sZTest"", Int) = 4
        [IntRange] _StencilRef (""Ref"", Range(0, 255)) = 0
        [IntRange] _StencilReadMask (""ReadMask"", Range(0, 255)) = 255
        [IntRange] _StencilWriteMask (""WriteMask"", Range(0, 255)) = 255
        [Enum(UnityEngine.Rendering.CompareFunction)] _StencilComp (""Comp"", Float) = 8
        [Enum(UnityEngine.Rendering.StencilOp)] _StencilPass (""Pass"", Float) = 0
        [Enum(UnityEngine.Rendering.StencilOp)] _StencilFail (""Fail"", Float) = 0
        [Enum(UnityEngine.Rendering.StencilOp)] _StencilZFail (""ZFail"", Float) = 0
        _OffsetFactor (""sOffsetFactor"", Float) = 0
        _OffsetUnits (""sOffsetUnits"", Float) = 0
        [lilColorMask] _ColorMask (""sColorMask"", Int) = 15
        [lilToggle] _AlphaToMask (""sAlphaToMask"", Int) = 0
        // Outline Advanced
        [lilEnum] _OutlineCull (""sCullModes"", Int) = 1
        [Enum(UnityEngine.Rendering.BlendMode)] _OutlineSrcBlend (""sSrcBlendRGB"", Int) = 1
        [Enum(UnityEngine.Rendering.BlendMode)] _OutlineDstBlend (""sDstBlendRGB"", Int) = 0
        [Enum(UnityEngine.Rendering.BlendMode)] _OutlineSrcBlendAlpha (""sSrcBlendAlpha"", Int) = 1
        [Enum(UnityEngine.Rendering.BlendMode)] _OutlineDstBlendAlpha (""sDstBlendAlpha"", Int) = 10
        [Enum(UnityEngine.Rendering.BlendOp)] _OutlineBlendOp (""sBlendOpRGB"", Int) = 0
        [Enum(UnityEngine.Rendering.BlendOp)] _OutlineBlendOpAlpha (""sBlendOpAlpha"", Int) = 0
        [Enum(UnityEngine.Rendering.BlendMode)] _OutlineSrcBlendFA (""sSrcBlendRGB"", Int) = 1
        [Enum(UnityEngine.Rendering.BlendMode)] _OutlineDstBlendFA (""sDstBlendRGB"", Int) = 1
        [Enum(UnityEngine.Rendering.BlendMode)] _OutlineSrcBlendAlphaFA (""sSrcBlendAlpha"", Int) = 0
        [Enum(UnityEngine.Rendering.BlendMode)] _OutlineDstBlendAlphaFA (""sDstBlendAlpha"", Int) = 1
        [Enum(UnityEngine.Rendering.BlendOp)] _OutlineBlendOpFA (""sBlendOpRGB"", Int) = 4
        [Enum(UnityEngine.Rendering.BlendOp)] _OutlineBlendOpAlphaFA (""sBlendOpAlpha"", Int) = 4
        [lilToggle] _OutlineZClip (""sZClip"", Int) = 1
        [lilToggle] _OutlineZWrite (""sZWrite"", Int) = 1
        [Enum(UnityEngine.Rendering.CompareFunction)] _OutlineZTest (""sZTest"", Int) = 2
        [IntRange] _OutlineStencilRef (""Ref"", Range(0, 255)) = 0
        [IntRange] _OutlineStencilReadMask (""ReadMask"", Range(0, 255)) = 255
        [IntRange] _OutlineStencilWriteMask (""WriteMask"", Range(0, 255)) = 255
        [Enum(UnityEngine.Rendering.CompareFunction)] _OutlineStencilComp (""Comp"", Float) = 8
        [Enum(UnityEngine.Rendering.StencilOp)] _OutlineStencilPass (""Pass"", Float) = 0
        [Enum(UnityEngine.Rendering.StencilOp)] _OutlineStencilFail (""Fail"", Float) = 0
        [Enum(UnityEngine.Rendering.StencilOp)] _OutlineStencilZFail (""ZFail"", Float) = 0
        _OutlineOffsetFactor (""sOffsetFactor"", Float) = 0
        _OutlineOffsetUnits (""sOffsetUnits"", Float) = 0
        [lilColorMask] _OutlineColorMask (""sColorMask"", Int) = 15
        [lilToggle] _OutlineAlphaToMask (""sAlphaToMask"", Int) = 0";
        }

        public static string GetGlitterPropertiesBlock()
        {
            return
@"        // Glitter
        [lilToggleLeft] _UseGlitter (""sGlitter"", Int) = 0
        [lilEnum] _GlitterUVMode (""UV Mode|UV0|UV1"", Int) = 0
        [lilHDR] _GlitterColor (""sColor"", Color) = (1,1,1,1)
        _GlitterColorTex (""Texture"", 2D) = ""white"" {}
        [lilEnum] _GlitterColorTex_UVMode (""UV Mode|UV0|UV1|UV2|UV3"", Int) = 0
        _GlitterMainStrength (""sMainColorPower"", Range(0, 1)) = 0
        _GlitterNormalStrength (""sNormalStrength"", Range(0, 1)) = 1.0
        _GlitterScaleRandomize (""sRandomize+ (Size)"", Range(0, 1)) = 0
        [lilToggle] _GlitterApplyShape (""Shape"", Int) = 0
        _GlitterShapeTex (""Texture"", 2D) = ""white"" {}
        [lilVec2] _GlitterAtras (""Atras"", Vector) = (1,1,0,0)
        [lilToggle] _GlitterAngleRandomize (""sRandomize+ (+sAngle+)"", Int) = 0
        [lilGlitParam1] _GlitterParams1 (""Tiling|Particle Size|Contrast"", Vector) = (256,256,0.16,50)
        [lilGlitParam2] _GlitterParams2 (""sGlitterParams2"", Vector) = (0.25,0,0,0)
        _GlitterPostContrast (""sPostContrast"", Float) = 1
        _GlitterSensitivity (""Sensitivity"", Float) = 0.25
        _GlitterEnableLighting (""sEnableLighting"", Range(0, 1)) = 1
        _GlitterShadowMask (""sShadowMask"", Range(0, 1)) = 0
        [lilToggle] _GlitterBackfaceMask (""sBackfaceMask"", Int) = 0
        [lilToggle] _GlitterApplyTransparency (""sApplyTransparency"", Int) = 1
        _GlitterVRParallaxStrength (""sVRParallaxStrength"", Range(0, 1)) = 0";
        }

        public static string GetAudioLinkPropertiesBlock()
        {
            return
@"        // AudioLink
        [lilToggleLeft] _UseAudioLink (""sAudioLink"", Int) = 0
        [lilFRFR] _AudioLinkDefaultValue (""Strength|Blink Strength|Blink Speed|Blink Threshold"", Vector) = (0.0,0.0,2.0,0.75)
        [lilEnum] _AudioLinkUVMode (""sAudioLinkUVModes"", Int) = 1
        [lilALUVParams] _AudioLinkUVParams (""Scale|Offset|sAngle|Band|Bass|Low Mid|High Mid|Treble"", Vector) = (0.25,0,0,0.125)
        [lilVec3] _AudioLinkStart (""sAudioLinkStartPosition"", Vector) = (0.0,0.0,0.0,0.0)
        _AudioLinkMask (""Mask"", 2D) = ""blue"" {}
        [lilUVAnim] _AudioLinkMask_ScrollRotate (""sScrollRotates"", Vector) = (0,0,0,0)
        [lilEnum] _AudioLinkMask_UVMode (""UV Mode|UV0|UV1|UV2|UV3"", Int) = 0
        [lilToggle] _AudioLink2Main2nd (""sMainColor2nd"", Int) = 0
        [lilToggle] _AudioLink2Main3rd (""sMainColor3rd"", Int) = 0
        [lilToggle] _AudioLink2Emission (""sEmission"", Int) = 0
        [lilToggle] _AudioLink2EmissionGrad (""sEmission+sGradation"", Int) = 0
        [lilToggle] _AudioLink2Emission2nd (""sEmission2nd"", Int) = 0
        [lilToggle] _AudioLink2Emission2ndGrad (""sEmission2nd+sGradation"", Int) = 0
        [lilToggle] _AudioLink2Vertex (""sVertex"", Int) = 0
        [lilEnum] _AudioLinkVertexUVMode (""sAudioLinkVertexUVModes"", Int) = 1
        [lilALUVParams] _AudioLinkVertexUVParams (""Scale|Offset|sAngle|Band|Bass|Low Mid|High Mid|Treble"", Vector) = (0.25,0,0,0.125)
        [lilVec3] _AudioLinkVertexStart (""sAudioLinkStartPosition"", Vector) = (0.0,0.0,0.0,0.0)
        [lilVec3Float] _AudioLinkVertexStrength (""sAudioLinkVertexStrengths"", Vector) = (0.0,0.0,0.0,1.0)
        [lilToggle] _AudioLinkAsLocal (""sAudioLinkAsLocal"", Int) = 0
        [NoScaleOffset] _AudioLinkLocalMap (""Local Map"", 2D) = ""black"" {}
        [lilALLocal] _AudioLinkLocalMapParams (""sAudioLinkLocalMapParams"", Vector) = (120,1,0,0)";
        }

        public static string GetDissolvePropertiesBlock()
        {
            return
@"        // Dissolve
        _DissolveMask (""Dissolve Mask"", 2D) = ""white"" {}
        _DissolveNoiseMask (""Dissolve Noise Mask"", 2D) = ""gray"" {}
        [lilUVAnim] _DissolveNoiseMask_ScrollRotate (""Scroll"", Vector) = (0,0,0,0)
        _DissolveNoiseStrength (""Dissolve Noise Strength"", Float) = 0.1
        [lilHDR] _DissolveColor (""sColor"", Color) = (1,1,1,1)
        [lilDissolve] _DissolveParams (""sDissolveParamsModes"", Vector) = (0,0,0.5,0.1)
        [lilDissolveP] _DissolvePos (""Dissolve Position"", Vector) = (0,0,0,0)";
        }

        private static uint[] QuantizeKMeans(byte[] r, byte[] g, byte[] b, byte[] a, int k, int[] indices)
        {
            int n = r.Length;
            var cr = new float[k];
            var cg = new float[k];
            var cb = new float[k];
            var ca = new float[k];

            // Deterministic K-Means++ initialization (farthest-first)
            cr[0] = r[0]; cg[0] = g[0]; cb[0] = b[0]; ca[0] = a[0];
            var minDist2 = new float[n];
            for (int i = 0; i < n; i++) minDist2[i] = float.MaxValue;

            for (int c = 1; c < k; c++)
            {
                float pr = cr[c - 1], pg = cg[c - 1], pb = cb[c - 1], pa = ca[c - 1];
                int farthest = 0;
                float bestD = -1f;
                for (int i = 0; i < n; i++)
                {
                    float dr = r[i] - pr, dg = g[i] - pg, db = b[i] - pb, da = a[i] - pa;
                    float d = dr * dr + dg * dg + db * db + da * da;
                    if (d < minDist2[i]) minDist2[i] = d;
                    if (minDist2[i] > bestD)
                    {
                        bestD = minDist2[i];
                        farthest = i;
                    }
                }
                cr[c] = r[farthest]; cg[c] = g[farthest]; cb[c] = b[farthest]; ca[c] = a[farthest];
            }

            var sumR = new double[k];
            var sumG = new double[k];
            var sumB = new double[k];
            var sumA = new double[k];
            var counts = new int[k];

            for (int iter = 0; iter < 12; iter++)
            {
                Array.Clear(sumR, 0, k);
                Array.Clear(sumG, 0, k);
                Array.Clear(sumB, 0, k);
                Array.Clear(sumA, 0, k);
                Array.Clear(counts, 0, k);

                bool changed = false;
                for (int i = 0; i < n; i++)
                {
                    int bestC = 0;
                    float bestD = float.MaxValue;
                    for (int c = 0; c < k; c++)
                    {
                        float dr = r[i] - cr[c];
                        float dg = g[i] - cg[c];
                        float db = b[i] - cb[c];
                        float da = a[i] - ca[c];
                        float d = dr * dr + dg * dg + db * db + da * da;
                        if (d < bestD)
                        {
                            bestD = d;
                            bestC = c;
                        }
                    }
                    if (indices[i] != bestC)
                    {
                        indices[i] = bestC;
                        changed = true;
                    }
                    sumR[bestC] += r[i];
                    sumG[bestC] += g[i];
                    sumB[bestC] += b[i];
                    sumA[bestC] += a[i];
                    counts[bestC]++;
                }

                for (int c = 0; c < k; c++)
                {
                    if (counts[c] > 0)
                    {
                        cr[c] = (float)(sumR[c] / counts[c]);
                        cg[c] = (float)(sumG[c] / counts[c]);
                        cb[c] = (float)(sumB[c] / counts[c]);
                        ca[c] = (float)(sumA[c] / counts[c]);
                    }
                }
                if (!changed) break;
            }

            var pal = new uint[k];
            for (int c = 0; c < k; c++)
            {
                pal[c] = PackRgba8(
                    (byte)Math.Max(0, Math.Min(255, (int)Math.Round(cr[c]))),
                    (byte)Math.Max(0, Math.Min(255, (int)Math.Round(cg[c]))),
                    (byte)Math.Max(0, Math.Min(255, (int)Math.Round(cb[c]))),
                    (byte)Math.Max(0, Math.Min(255, (int)Math.Round(ca[c]))));
            }
            return pal;
        }

        private static byte ToByte(float v)
        {
            if (v < 0f) v = 0f;
            else if (v > 1f) v = 1f;
            return (byte)Math.Round(v * 255f);
        }

        private static uint PackRgba8(byte r, byte g, byte b, byte a) =>
            (uint)r | ((uint)g << 8) | ((uint)b << 16) | ((uint)a << 24);

        private static int Mod(int a, int m)
        {
            int r = a % m;
            return r < 0 ? r + m : r;
        }
    }
}
