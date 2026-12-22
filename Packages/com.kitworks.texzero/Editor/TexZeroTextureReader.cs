using System;
using KitWorks.TexZero.Core;
using UnityEngine;

namespace KitWorks.TexZero.Editor
{
    public static class TexZeroTextureReader
    {
        /// <summary>
        /// Reads perceptual sRGB RGBA pixels without modifying texture import settings.
        /// Prefers CPU GetPixels() when readable (works in -batchmode -nographics as well as normal Editor),
        /// falling back to a temporary sRGB RenderTexture blit for non-readable GPU textures.
        /// </summary>
        public static RgbaImage ReadRgbaImage(Texture2D texture, int maxWorkingSize = 256)
        {
            if (texture == null) return null;

            int srcW = texture.width;
            int srcH = texture.height;
            if (srcW <= 0 || srcH <= 0) return null;

            if (texture.isReadable)
            {
                Color[] cols = texture.GetPixels();
                var full = new RgbaImage(srcW, srcH);
                float[] dst = full.Pixels;
                for (int i = 0; i < cols.Length; i++)
                {
                    int o = i * 4;
                    dst[o] = cols[i].r;
                    dst[o + 1] = cols[i].g;
                    dst[o + 2] = cols[i].b;
                    dst[o + 3] = cols[i].a;
                }
                if (srcW > maxWorkingSize || srcH > maxWorkingSize)
                {
                    int targetW = Math.Min(srcW, maxWorkingSize);
                    int targetH = Math.Min(srcH, maxWorkingSize);
                    return full.ResizeBilinear(targetW, targetH);
                }
                return full;
            }

            // GPU readback path for non-readable textures
            int readW = Math.Min(srcW, maxWorkingSize);
            int readH = Math.Min(srcH, maxWorkingSize);

            RenderTexture prev = RenderTexture.active;
            RenderTexture rt = RenderTexture.GetTemporary(readW, readH, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            try
            {
                Graphics.Blit(texture, rt);
                RenderTexture.active = rt;
                var tmp = new Texture2D(readW, readH, TextureFormat.RGBA32, false, false);
                try
                {
                    tmp.ReadPixels(new Rect(0, 0, readW, readH), 0, 0, false);
                    tmp.Apply(false, false);
                    Color[] cols = tmp.GetPixels();
                    var img = new RgbaImage(readW, readH);
                    float[] dst = img.Pixels;
                    for (int i = 0; i < cols.Length; i++)
                    {
                        int o = i * 4;
                        dst[o] = cols[i].r;
                        dst[o + 1] = cols[i].g;
                        dst[o + 2] = cols[i].b;
                        dst[o + 3] = cols[i].a;
                    }
                    return img;
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(tmp);
                }
            }
            finally
            {
                RenderTexture.active = prev;
                RenderTexture.ReleaseTemporary(rt);
            }
        }

        public static Texture2D ToUnityTexture(RgbaImage image, string name = "TexZeroPreview")
        {
            var tex = new Texture2D(image.Width, image.Height, TextureFormat.RGBA32, false, false);
            tex.name = name;
            int n = image.Width * image.Height;
            var cols = new Color[n];
            float[] src = image.Pixels;
            for (int i = 0; i < n; i++)
            {
                int o = i * 4;
                cols[i] = new Color(src[o], src[o + 1], src[o + 2], src[o + 3]);
            }
            tex.SetPixels(cols);
            tex.Apply(false, false);
            return tex;
        }

        public static TextureMemoryFormat InferMemoryFormat(Texture2D texture)
        {
            if (texture == null) return TextureMemoryFormat.BC7_1Bpp;
            switch (texture.format)
            {
                case TextureFormat.DXT1:
                case TextureFormat.DXT1Crunched:
                    return TextureMemoryFormat.BC1_0_5Bpp;
                case TextureFormat.ASTC_6x6:
                    return TextureMemoryFormat.ASTC6x6_0_44Bpp;
                case TextureFormat.RGBA32:
                case TextureFormat.ARGB32:
                case TextureFormat.BGRA32:
                case TextureFormat.RGB24:
                    return TextureMemoryFormat.RGBA32_4Bpp;
                default:
                    return TextureMemoryFormat.BC7_1Bpp;
            }
        }

        public static long EstimateTextureMemoryBytes(Texture2D texture)
        {
            if (texture == null) return 0L;
            bool hasMips = texture.mipmapCount > 1;
            TextureMemoryFormat fmt = InferMemoryFormat(texture);
            return VramEstimator.EstimateTextureBytes(texture.width, texture.height, fmt, hasMips);
        }
    }
}
