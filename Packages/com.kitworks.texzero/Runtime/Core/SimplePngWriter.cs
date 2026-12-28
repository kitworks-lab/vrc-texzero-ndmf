using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace KitWorks.TexZero.Core
{
    /// <summary>
    /// Procedural test texture generator (copyright-free) + pure-C# PNG writer + visual comparison sheet builder.
    /// </summary>
    public static class ProceduralTextureFactory
    {
        /// <summary>1. Solid / near-solid pastel cloth swatch.</summary>
        public static RgbaImage CreateSolidColor(int size = 256)
        {
            var img = new RgbaImage(size, size);
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float micro = ((x ^ y) & 3) * 0.001f;
                    img.SetPixel(x, y, new Float4(0.24f + micro, 0.36f + micro, 0.58f + micro, 1f));
                }
            }
            return img;
        }

        /// <summary>2. Smooth anime hair / sky sunset gradient with soft radial highlights.</summary>
        public static RgbaImage CreateSmoothGradient(int size = 256)
        {
            var img = new RgbaImage(size, size);
            for (int y = 0; y < size; y++)
            {
                float v = (y + 0.5f) / size;
                for (int x = 0; x < size; x++)
                {
                    float u = (x + 0.5f) / size;
                    float r = Lerp(0.16f, 0.96f, v) + 0.12f * (float)Math.Exp(-((u - 0.3f) * (u - 0.3f) + (v - 0.72f) * (v - 0.72f)) / 0.045f);
                    float g = Lerp(0.20f, 0.52f, v) + 0.18f * (float)Math.Exp(-((u - 0.7f) * (u - 0.7f) + (v - 0.35f) * (v - 0.35f)) / 0.06f);
                    float b = Lerp(0.55f, 0.32f, v) + 0.25f * (float)Math.Sin(u * Math.PI) * (1f - v * 0.5f);
                    img.SetPixel(x, y, new Float4(Clamp01(r), Clamp01(g), Clamp01(b), 1f));
                }
            }
            return img;
        }

        /// <summary>3. Cel-shaded anime costume pattern (sailor collar, ribbon, soft shading folds).</summary>
        public static RgbaImage CreateAnimeCostumePattern(int size = 256)
        {
            var img = new RgbaImage(size, size);
            for (int y = 0; y < size; y++)
            {
                float v = (y + 0.5f) / size;
                for (int x = 0; x < size; x++)
                {
                    float u = (x + 0.5f) / size;
                    // Base cream blouse with subtle vertical fold shading
                    float fold = 0.04f * (float)Math.Sin(u * Math.PI * 6.0);
                    float r = 0.94f + fold, g = 0.92f + fold, b = 0.88f + fold;

                    // Navy sailor skirt band (lower third)
                    if (v < 0.36f)
                    {
                        float shade = 0.06f * (float)Math.Sin(u * Math.PI * 8.0);
                        r = 0.12f + shade * 0.5f;
                        g = 0.17f + shade * 0.6f;
                        b = 0.34f + shade;
                        // White trim stripe
                        if (v > 0.07f && v < 0.11f) { r = 0.95f; g = 0.96f; b = 0.98f; }
                    }

                    // Crimson ribbon bow in center-upper
                    float dx = (u - 0.5f) / 0.18f;
                    float dy = (v - 0.62f) / 0.10f;
                    if (dx * dx + dy * dy < 1.0f && Math.Abs(dy) < 0.35f + 0.55f * Math.Abs(dx))
                    {
                        r = 0.82f; g = 0.15f; b = 0.22f;
                    }
                    // Gold brooch center
                    float bx = u - 0.5f, by = v - 0.62f;
                    if (bx * bx + by * by < 0.0022f)
                    {
                        r = 0.96f; g = 0.80f; b = 0.22f;
                    }

                    img.SetPixel(x, y, new Float4(Clamp01(r), Clamp01(g), Clamp01(b), 1f));
                }
            }
            return img;
        }

        /// <summary>4. Crisp geometric emblem / badge / stripes pattern.</summary>
        public static RgbaImage CreateSharpLogoAndStripes(int size = 256)
        {
            var img = new RgbaImage(size, size);
            for (int y = 0; y < size; y++)
            {
                float v = (y + 0.5f) / size;
                for (int x = 0; x < size; x++)
                {
                    float u = (x + 0.5f) / size;
                    // Diagonal crisp dual-tone stripes background
                    int band = (int)Math.Floor((u + v) * 8f) & 1;
                    float r = band == 0 ? 0.11f : 0.18f;
                    float g = band == 0 ? 0.13f : 0.21f;
                    float b = band == 0 ? 0.19f : 0.29f;

                    // Crisp white outer border
                    if (u < 0.06f || u > 0.94f || v < 0.06f || v > 0.94f)
                    {
                        r = 0.96f; g = 0.96f; b = 0.98f;
                    }

                    // Cyan diamond badge in center
                    float md = Math.Abs(u - 0.5f) + Math.Abs(v - 0.5f);
                    if (md < 0.32f)
                    {
                        r = 0.06f; g = 0.78f; b = 0.88f;
                    }
                    if (md < 0.24f)
                    {
                        r = 0.09f; g = 0.11f; b = 0.16f;
                    }
                    // Bold "T" emblem inside
                    bool topBar = Math.Abs(u - 0.5f) < 0.12f && v > 0.53f && v < 0.60f;
                    bool stem = Math.Abs(u - 0.5f) < 0.038f && v > 0.37f && v < 0.60f;
                    if (topBar || stem)
                    {
                        r = 1.0f; g = 0.82f; b = 0.16f;
                    }

                    img.SetPixel(x, y, new Float4(r, g, b, 1f));
                }
            }
            return img;
        }

        /// <summary>5. Phase 11: Crisp costume plaid pattern with orthogonal + 45-deg bias tartan stripes and subtle fold shading.</summary>
        public static RgbaImage CreatePlaidPattern(int size = 256)
        {
            var img = new RgbaImage(size, size);
            for (int y = 0; y < size; y++)
            {
                float v = (y + 0.5f) / size;
                for (int x = 0; x < size; x++)
                {
                    float u = (x + 0.5f) / size;
                    float shade = 0.88f + 0.10f * (float)Math.Sin(u * Math.PI * 4.0) * (float)Math.Cos(v * Math.PI * 3.0);

                    // Upper-right & lower-left: 45-degree rotated bias tartan; other quadrants: classic crisp tartan
                    bool bias = (u + v > 1.0f && u > 0.35f && v > 0.35f) || (u < 0.45f && v < 0.45f);
                    float p = bias ? (u + v) * 0.70710678f * 10.0f : u * 10.0f;
                    float q = bias ? (u - v + 1.0f) * 0.70710678f * 10.0f : v * 10.0f;
                    float fp = p - (float)Math.Floor(p);
                    float fq = q - (float)Math.Floor(q);

                    // Base deep crimson-navy cloth
                    float r = 0.24f, g = 0.22f, b = 0.32f;
                    bool bandP = fp < 0.28f;
                    bool bandQ = fq < 0.28f;
                    if (bandP && bandQ) { r = 0.14f; g = 0.12f; b = 0.18f; }
                    else if (bandP || bandQ) { r = 0.62f; g = 0.16f; b = 0.22f; }

                    // Thin crisp cream & gold accent overchecks (2-3px wide at 1024px)
                    bool thinWhiteP = Math.Abs(fp - 0.14f) < 0.028f;
                    bool thinWhiteQ = Math.Abs(fq - 0.14f) < 0.028f;
                    bool thinGoldP = Math.Abs(fp - 0.64f) < 0.024f;
                    bool thinGoldQ = Math.Abs(fq - 0.64f) < 0.024f;
                    if (thinWhiteP || thinWhiteQ) { r = 0.94f; g = 0.93f; b = 0.88f; }
                    else if (thinGoldP || thinGoldQ) { r = 0.92f; g = 0.76f; b = 0.28f; }

                    // Crisp dark outline seam separating bias pocket from main fabric
                    if (Math.Abs((u + v) - 1.0f) < 0.008f && u > 0.35f && v > 0.35f)
                    {
                        r = 0.08f; g = 0.07f; b = 0.10f;
                    }

                    img.SetPixel(x, y, new Float4(Clamp01(r * shade), Clamp01(g * shade), Clamp01(b * shade), 1f));
                }
            }
            return img;
        }

        /// <summary>6. Phase 11: Oblique anime hair strands (20-35 deg curves) + glossy highlight + smooth skin/cheek blush region.</summary>
        public static RgbaImage CreateHairStrandsPattern(int size = 256)
        {
            var img = new RgbaImage(size, size);
            for (int y = 0; y < size; y++)
            {
                float v = (y + 0.5f) / size;
                for (int x = 0; x < size; x++)
                {
                    float u = (x + 0.5f) / size;

                    // Lower-left region: smooth anime skin with soft radial cheek blush (tests zero banding!)
                    float skinMask = (u < 0.42f && v < 0.42f) ? 1f : 0f;
                    float r, g, b;
                    if (skinMask > 0.5f)
                    {
                        float blush = (float)Math.Exp(-((u - 0.22f) * (u - 0.22f) + (v - 0.20f) * (v - 0.20f)) / 0.018f);
                        r = 0.96f - 0.04f * u + 0.03f * blush;
                        g = 0.86f - 0.05f * v - 0.13f * blush;
                        b = 0.80f - 0.04f * u - 0.10f * blush;

                        // Curved dark eyelash arc at top of skin region (tests oblique thin dark lineart!)
                        float arcY = 0.34f - 0.18f * (u - 0.22f) * (u - 0.22f) - 0.14f * (u - 0.22f);
                        if (u > 0.07f && u < 0.37f && Math.Abs(v - arcY) < 0.0085f)
                        {
                            r = 0.08f; g = 0.07f; b = 0.10f;
                        }
                    }
                    else
                    {
                        // Curved oblique hair strands (~24 deg tilt) with crisp dark strand dividers & smooth highlight band
                        float wave = 0.035f * (float)Math.Sin(v * Math.PI * 3.0);
                        float coord = u * 18.0f + v * 8.2f + wave * 18.0f;
                        float f = coord - (float)Math.Floor(coord);
                        float strandShade = 0.5f + 0.5f * (float)Math.Sin(f * Math.PI * 2.0);
                        float specBand = (float)Math.Exp(-(v - 0.62f + 0.06f * (float)Math.Sin(u * Math.PI * 4.0)) *
                                                          (v - 0.62f + 0.06f * (float)Math.Sin(u * Math.PI * 4.0)) / 0.009f);

                        r = 0.56f + 0.14f * strandShade + 0.26f * specBand;
                        g = 0.46f + 0.12f * strandShade + 0.24f * specBand;
                        b = 0.40f + 0.10f * strandShade + 0.22f * specBand;

                        // Crisp thin dark hair-part lines along oblique curve
                        if (f < 0.085f)
                        {
                            r *= 0.24f; g *= 0.22f; b *= 0.26f;
                        }
                        // Crisp curved hairlock silhouette edge over skin boundary
                        if ((Math.Abs(u - 0.42f) < 0.007f && v < 0.42f) || (Math.Abs(v - 0.42f) < 0.007f && u < 0.42f))
                        {
                            r = 0.11f; g = 0.09f; b = 0.12f;
                        }
                    }

                    img.SetPixel(x, y, new Float4(Clamp01(r), Clamp01(g), Clamp01(b), 1f));
                }
            }
            return img;
        }

        public static MeshGeometryData CreateSubdividedQuadMesh(int segments = 16)
        {
            var mesh = new MeshGeometryData();
            int stride = segments + 1;
            for (int y = 0; y <= segments; y++)
            {
                float v = (float)y / segments;
                for (int x = 0; x <= segments; x++)
                {
                    float u = (float)x / segments;
                    mesh.Positions.Add(new Float3(u - 0.5f, v - 0.5f, 0f));
                    mesh.Normals.Add(new Float3(0f, 0f, -1f));
                    mesh.Tangents.Add(new Float4(1f, 0f, 0f, 1f));
                    mesh.Uv0.Add(new Float2(u, v));
                    mesh.Colors.Add(Float4.One);
                }
            }
            var tris = new List<int>(segments * segments * 6);
            for (int y = 0; y < segments; y++)
            {
                for (int x = 0; x < segments; x++)
                {
                    int i00 = y * stride + x;
                    int i10 = i00 + 1;
                    int i01 = i00 + stride;
                    int i11 = i01 + 1;
                    tris.Add(i00); tris.Add(i01); tris.Add(i11);
                    tris.Add(i00); tris.Add(i11); tris.Add(i10);
                }
            }
            mesh.SubmeshTriangles.Add(tris.ToArray());
            return mesh;
        }

        private static float Lerp(float a, float b, float t) => a + (b - a) * t;
        private static float Clamp01(float v) => v < 0f ? 0f : (v > 1f ? 1f : v);
    }

    public static class SimplePngWriter
    {
        public static void SavePng(string path, RgbaImage image)
        {
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
            byte[] pngBytes = EncodePng(image);
            File.WriteAllBytes(path, pngBytes);
        }

        public static byte[] EncodePng(RgbaImage image)
        {
            int w = image.Width;
            int h = image.Height;
            var raw = new byte[h * (1 + w * 4)];

            // PNG stores rows top-to-bottom; RgbaImage stores bottom-to-top
            for (int py = 0; py < h; py++)
            {
                int srcY = h - 1 - py;
                int rowOff = py * (1 + w * 4);
                raw[rowOff] = 0; // filter None
                for (int x = 0; x < w; x++)
                {
                    Float4 c = image.GetPixel(x, srcY);
                    int pOff = rowOff + 1 + x * 4;
                    raw[pOff] = ToByte(c.X);
                    raw[pOff + 1] = ToByte(c.Y);
                    raw[pOff + 2] = ToByte(c.Z);
                    raw[pOff + 3] = ToByte(c.W);
                }
            }

            byte[] zlibData = CompressZlib(raw);

            using (var ms = new MemoryStream())
            {
                // PNG Signature
                ms.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }, 0, 8);

                // IHDR
                var ihdr = new byte[13];
                WriteBigEndianUInt32(ihdr, 0, (uint)w);
                WriteBigEndianUInt32(ihdr, 4, (uint)h);
                ihdr[8] = 8; // bit depth
                ihdr[9] = 6; // RGBA
                ihdr[10] = 0; ihdr[11] = 0; ihdr[12] = 0;
                WriteChunk(ms, "IHDR", ihdr);

                // IDAT
                WriteChunk(ms, "IDAT", zlibData);

                // IEND
                WriteChunk(ms, "IEND", Array.Empty<byte>());
                return ms.ToArray();
            }
        }

        /// <summary>
        /// Builds a clean labeled visual comparison grid (rows = test patterns, columns = Original + modes).
        /// </summary>
        public static RgbaImage BuildComparisonGrid(
            string[] rowLabels,
            string[] colLabels,
            RgbaImage[,] cells,
            string[,] cellSubtitles,
            int cellSize = 160)
        {
            int rows = rowLabels.Length;
            int cols = colLabels.Length;
            int pad = 12;
            int headerH = 34;
            int leftLabelW = 148;
            int subH = 20;

            int totalW = leftLabelW + cols * (cellSize + pad) + pad;
            int totalH = headerH + rows * (cellSize + subH + pad) + pad;
            var canvas = new RgbaImage(totalW, totalH);

            // Dark neutral studio background
            FillRect(canvas, 0, 0, totalW, totalH, new Float4(0.10f, 0.11f, 0.14f, 1f));

            // Column headers (top-down coordinates converted to bottom-up inside DrawTextTopDown)
            for (int c = 0; c < cols; c++)
            {
                int x = leftLabelW + pad + c * (cellSize + pad);
                DrawTextTopDown(canvas, colLabels[c], x + 4, 12, 2, new Float4(0.95f, 0.96f, 0.98f, 1f));
            }

            for (int r = 0; r < rows; r++)
            {
                int topY = headerH + r * (cellSize + subH + pad);
                DrawTextTopDown(canvas, rowLabels[r], 10, topY + cellSize / 2 - 6, 2, new Float4(0.88f, 0.92f, 0.98f, 1f));

                for (int c = 0; c < cols; c++)
                {
                    int x = leftLabelW + pad + c * (cellSize + pad);
                    // Subtle border
                    FillRectTopDown(canvas, x - 1, topY - 1, cellSize + 2, cellSize + 2, new Float4(0.28f, 0.30f, 0.36f, 1f));
                    RgbaImage cellImg = cells[r, c].ResizeBilinear(cellSize, cellSize);
                    BlitTopDown(canvas, cellImg, x, topY);

                    string sub = cellSubtitles != null ? cellSubtitles[r, c] : null;
                    if (!string.IsNullOrEmpty(sub))
                    {
                        DrawTextTopDown(canvas, sub, x + 2, topY + cellSize + 4, 1, new Float4(0.75f, 0.86f, 0.96f, 1f));
                    }
                }
            }

            return canvas;
        }

        private static void FillRect(RgbaImage img, int x0, int y0, int w, int h, Float4 c)
        {
            for (int y = Math.Max(0, y0); y < Math.Min(img.Height, y0 + h); y++)
                for (int x = Math.Max(0, x0); x < Math.Min(img.Width, x0 + w); x++)
                    img.SetPixel(x, y, c);
        }

        private static void FillRectTopDown(RgbaImage img, int x0, int topY, int w, int h, Float4 c)
        {
            int bottomY = img.Height - topY - h;
            FillRect(img, x0, bottomY, w, h, c);
        }

        private static void BlitTopDown(RgbaImage dst, RgbaImage src, int dstX, int dstTopY)
        {
            for (int sy = 0; sy < src.Height; sy++)
            {
                int topRow = src.Height - 1 - sy;
                int dstY = dst.Height - 1 - (dstTopY + topRow);
                if (dstY < 0 || dstY >= dst.Height) continue;
                for (int sx = 0; sx < src.Width; sx++)
                {
                    int dx = dstX + sx;
                    if (dx < 0 || dx >= dst.Width) continue;
                    dst.SetPixel(dx, dstY, src.GetPixel(sx, sy));
                }
            }
        }

        private static void DrawTextTopDown(RgbaImage img, string text, int x, int topY, int scale, Float4 color)
        {
            if (string.IsNullOrEmpty(text)) return;
            int cursorX = x;
            for (int i = 0; i < text.Length; i++)
            {
                byte[] glyph = GetGlyph5x7(char.ToUpperInvariant(text[i]));
                for (int row = 0; row < 7; row++)
                {
                    byte bits = glyph[row];
                    for (int col = 0; col < 5; col++)
                    {
                        if ((bits & (1 << (4 - col))) != 0)
                        {
                            FillRectTopDown(img, cursorX + col * scale, topY + row * scale, scale, scale, color);
                        }
                    }
                }
                cursorX += 6 * scale;
            }
        }

        private static byte[] GetGlyph5x7(char c)
        {
            switch (c)
            {
                case 'A': return new byte[] { 0x0E, 0x11, 0x11, 0x1F, 0x11, 0x11, 0x11 };
                case 'B': return new byte[] { 0x1E, 0x11, 0x11, 0x1E, 0x11, 0x11, 0x1E };
                case 'C': return new byte[] { 0x0E, 0x11, 0x10, 0x10, 0x10, 0x11, 0x0E };
                case 'D': return new byte[] { 0x1C, 0x12, 0x11, 0x11, 0x11, 0x12, 0x1C };
                case 'E': return new byte[] { 0x1F, 0x10, 0x10, 0x1E, 0x10, 0x10, 0x1F };
                case 'F': return new byte[] { 0x1F, 0x10, 0x10, 0x1E, 0x10, 0x10, 0x10 };
                case 'G': return new byte[] { 0x0E, 0x11, 0x10, 0x17, 0x11, 0x11, 0x0F };
                case 'H': return new byte[] { 0x11, 0x11, 0x11, 0x1F, 0x11, 0x11, 0x11 };
                case 'I': return new byte[] { 0x0E, 0x04, 0x04, 0x04, 0x04, 0x04, 0x0E };
                case 'J': return new byte[] { 0x07, 0x02, 0x02, 0x02, 0x12, 0x12, 0x0C };
                case 'K': return new byte[] { 0x11, 0x12, 0x14, 0x18, 0x14, 0x12, 0x11 };
                case 'L': return new byte[] { 0x10, 0x10, 0x10, 0x10, 0x10, 0x10, 0x1F };
                case 'M': return new byte[] { 0x11, 0x1B, 0x15, 0x15, 0x11, 0x11, 0x11 };
                case 'N': return new byte[] { 0x11, 0x19, 0x15, 0x13, 0x11, 0x11, 0x11 };
                case 'O': return new byte[] { 0x0E, 0x11, 0x11, 0x11, 0x11, 0x11, 0x0E };
                case 'P': return new byte[] { 0x1E, 0x11, 0x11, 0x1E, 0x10, 0x10, 0x10 };
                case 'Q': return new byte[] { 0x0E, 0x11, 0x11, 0x11, 0x15, 0x12, 0x0D };
                case 'R': return new byte[] { 0x1E, 0x11, 0x11, 0x1E, 0x14, 0x12, 0x11 };
                case 'S': return new byte[] { 0x0F, 0x10, 0x10, 0x0E, 0x01, 0x01, 0x1E };
                case 'T': return new byte[] { 0x1F, 0x04, 0x04, 0x04, 0x04, 0x04, 0x04 };
                case 'U': return new byte[] { 0x11, 0x11, 0x11, 0x11, 0x11, 0x11, 0x0E };
                case 'V': return new byte[] { 0x11, 0x11, 0x11, 0x11, 0x11, 0x0A, 0x04 };
                case 'W': return new byte[] { 0x11, 0x11, 0x11, 0x15, 0x15, 0x1B, 0x11 };
                case 'X': return new byte[] { 0x11, 0x11, 0x0A, 0x04, 0x0A, 0x11, 0x11 };
                case 'Y': return new byte[] { 0x11, 0x11, 0x0A, 0x04, 0x04, 0x04, 0x04 };
                case 'Z': return new byte[] { 0x1F, 0x01, 0x02, 0x04, 0x08, 0x10, 0x1F };
                case '0': return new byte[] { 0x0E, 0x11, 0x13, 0x15, 0x19, 0x11, 0x0E };
                case '1': return new byte[] { 0x04, 0x0C, 0x04, 0x04, 0x04, 0x04, 0x0E };
                case '2': return new byte[] { 0x0E, 0x11, 0x01, 0x02, 0x04, 0x08, 0x1F };
                case '3': return new byte[] { 0x1E, 0x01, 0x01, 0x0E, 0x01, 0x01, 0x1E };
                case '4': return new byte[] { 0x02, 0x06, 0x0A, 0x12, 0x1F, 0x02, 0x02 };
                case '5': return new byte[] { 0x1F, 0x10, 0x1E, 0x01, 0x01, 0x11, 0x0E };
                case '6': return new byte[] { 0x06, 0x08, 0x10, 0x1E, 0x11, 0x11, 0x0E };
                case '7': return new byte[] { 0x1F, 0x01, 0x02, 0x04, 0x08, 0x08, 0x08 };
                case '8': return new byte[] { 0x0E, 0x11, 0x11, 0x0E, 0x11, 0x11, 0x0E };
                case '9': return new byte[] { 0x0E, 0x11, 0x11, 0x0F, 0x01, 0x02, 0x0C };
                case '.': return new byte[] { 0x00, 0x00, 0x00, 0x00, 0x00, 0x0C, 0x0C };
                case '-': return new byte[] { 0x00, 0x00, 0x00, 0x1F, 0x00, 0x00, 0x00 };
                case '+': return new byte[] { 0x00, 0x04, 0x04, 0x1F, 0x04, 0x04, 0x00 };
                case ':': return new byte[] { 0x00, 0x0C, 0x0C, 0x00, 0x0C, 0x0C, 0x00 };
                case '/': return new byte[] { 0x01, 0x02, 0x02, 0x04, 0x08, 0x08, 0x10 };
                case '%': return new byte[] { 0x19, 0x1A, 0x02, 0x04, 0x08, 0x0B, 0x13 };
                default:  return new byte[] { 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00 };
            }
        }

        private static byte[] CompressZlib(byte[] data)
        {
            using (var ms = new MemoryStream())
            {
                // zlib header (CMF=0x78, FLG=0x9C)
                ms.WriteByte(0x78);
                ms.WriteByte(0x9C);
                using (var ds = new DeflateStream(ms, CompressionLevel.Optimal, true))
                {
                    ds.Write(data, 0, data.Length);
                }
                uint adler = ComputeAdler32(data);
                var tail = new byte[4];
                WriteBigEndianUInt32(tail, 0, adler);
                ms.Write(tail, 0, 4);
                return ms.ToArray();
            }
        }

        private static void WriteChunk(Stream s, string type, byte[] data)
        {
            byte[] typeBytes = Encoding.ASCII.GetBytes(type);
            var lenBytes = new byte[4];
            WriteBigEndianUInt32(lenBytes, 0, (uint)data.Length);
            s.Write(lenBytes, 0, 4);
            s.Write(typeBytes, 0, 4);
            if (data.Length > 0) s.Write(data, 0, data.Length);
            uint crc = ComputeCrc32(typeBytes, data);
            var crcBytes = new byte[4];
            WriteBigEndianUInt32(crcBytes, 0, crc);
            s.Write(crcBytes, 0, 4);
        }

        private static uint ComputeAdler32(byte[] data)
        {
            uint a = 1, b = 0;
            const uint mod = 65521;
            for (int i = 0; i < data.Length; i++)
            {
                a = (a + data[i]) % mod;
                b = (b + a) % mod;
            }
            return (b << 16) | a;
        }

        private static uint ComputeCrc32(byte[] type, byte[] data)
        {
            uint crc = 0xFFFFFFFFu;
            crc = UpdateCrc(crc, type);
            crc = UpdateCrc(crc, data);
            return crc ^ 0xFFFFFFFFu;
        }

        private static uint UpdateCrc(uint crc, byte[] buf)
        {
            for (int i = 0; i < buf.Length; i++)
            {
                crc ^= buf[i];
                for (int k = 0; k < 8; k++)
                {
                    crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320u : (crc >> 1);
                }
            }
            return crc;
        }

        private static void WriteBigEndianUInt32(byte[] buf, int offset, uint val)
        {
            buf[offset] = (byte)(val >> 24);
            buf[offset + 1] = (byte)(val >> 16);
            buf[offset + 2] = (byte)(val >> 8);
            buf[offset + 3] = (byte)val;
        }

        private static byte ToByte(float v)
        {
            if (v < 0f) v = 0f;
            else if (v > 1f) v = 1f;
            return (byte)Math.Round(v * 255f);
        }
    }
}
