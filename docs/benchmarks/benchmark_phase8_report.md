# TexZero NDMF Phase 8 Procedural Benchmark Report (1024x1024 1:1 Native Basis — Continuous & Vector 3 Methods x No-Bake / Baked)

- Unity Version: `2022.3.22f1` | Color Space: `Linear` | GPU: `NVIDIA GeForce RTX 3090 Ti`
- Native Evaluation Basis: **`1024x1024` (1:1 GPU Render & 1:1 PSNR/SSIM/Blockiness)** | Reference VRAM: **`1365 KB` (1.33 MB, BC7 w/ MipMaps)**
- Comparison Sheet (4 Patterns + Real 4x GPU Zoom on `3. ANIME` & `4. LOGO`): `docs/benchmarks/comparison_sheet_phase8_gpu.png`

## 1. Fixed lilCustomShader Compilation Status
| Shader | Errors | Warnings |
| :--- | ---: | ---: |
| `TexZero/lilToon` | 0 | 0 |
| `TexZero/lilToonOutline` | 0 | 0 |
| `TexZero/lilToonCutout` | 0 | 0 |
| `TexZero/lilToonCutoutOutline` | 0 | 0 |
| `TexZero/lilToonTransparent` | 0 | 0 |
| `TexZero/lilToonTransparentOutline` | 0 | 0 |

## 2. 1024x1024 1:1 Native GPU Evaluation (All 6 Continuous/Vector Patterns vs Original & Tex2D 512px)
| Pattern | Mode | Pre-Bake | VRAM (KB) | Data / Blob (KB) | 1024px GPU PSNR (dB) | 1024px GPU SSIM | Blockiness (R4 / R8) | Avg GPU (ms) | C# Encode (ms) | Structure Summary | Shader Compile |
| :--- | :--- | :---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | :--- | :--- |
| 1. SOLID | **Original (1024px)** | No | 1365 KB | 0.0 KB | Reference | Reference | 1.500 / 1.400 | 0.233 | — | Full 1024x1024 | PASS (0 err, 0 warn) |
| 1. SOLID | `Tex2D 512px (341 KB)` | No | 341 KB | 0.0 KB | 52.90 | 0.9984 | 3.000 / 2.333 | 0.207 | — | Uniform 512px | PASS (0 err, 0 warn) |
| 1. SOLID | `EdgeSplit (No-Bake 1KB)` | No | **0 KB** (-100%) | 1.0 KB | 49.89 | 0.9971 | 1.000 / 1.000 | 0.207 | 92.2 | Fixed 64 vec4 (1 KB) | PASS (0 err, 0 warn) |
| 1. SOLID | `EdgeSplit (Baked 60KB)` | Yes | **0 KB** (-100%) | 2.1 KB | 52.90 | 0.9971 | 1.000 / 1.000 | 0.159 | 1272.6 | Base=4px RGB888, EdgeTiles=0/1024 (0 segs), SmoothOnly=1024 | PASS (0 err, 0 warn) |
| 1. SOLID | `2DGS (No-Bake 1KB)` | No | **0 KB** (-100%) | 1.0 KB | 49.89 | 0.9971 | 1.000 / 1.000 | 0.582 | 21.0 | Fixed 64 vec4 (1 KB) | PASS (0 err, 0 warn) |
| 1. SOLID | `Tiled2DGS (Baked 60KB)` | Yes | **0 KB** (-100%) | 2.3 KB | 52.90 | 0.9971 | 1.000 / 1.000 | 0.155 | 795.0 | Base=4px RGB888, 24x24 Tiles=0/576 (0 2DGS) | PASS (0 err, 0 warn) |
| 1. SOLID | `DiffCurve (No-Bake 1KB)` | No | **0 KB** (-100%) | 1.0 KB | 49.89 | 0.9971 | 1.000 / 1.000 | 0.182 | 21.6 | Fixed 64 vec4 (1 KB) | PASS (0 err, 0 warn) |
| 1. SOLID | `DiffCurve (Baked 60KB)` | Yes | **0 KB** (-100%) | 2.3 KB | 52.90 | 0.9971 | 1.000 / 1.000 | 0.168 | 429.2 | Guide=4px RGB888, 24x24 Tiles=0/576 (0 curves) | PASS (0 err, 0 warn) |
| 2. GRADIENT | **Original (1024px)** | No | 1365 KB | 0.0 KB | Reference | Reference | 0.993 / 0.987 | 0.184 | — | Full 1024x1024 | PASS (0 err, 0 warn) |
| 2. GRADIENT | `Tex2D 512px (341 KB)` | No | 341 KB | 0.0 KB | 42.22 | 0.9912 | 1.415 / 1.328 | 0.203 | — | Uniform 512px | PASS (0 err, 0 warn) |
| 2. GRADIENT | `EdgeSplit (No-Bake 1KB)` | No | **0 KB** (-100%) | 1.0 KB | 44.18 | 0.9988 | 1.010 / 0.989 | 0.242 | 30.0 | Fixed 64 vec4 (1 KB) | PASS (0 err, 0 warn) |
| 2. GRADIENT | `EdgeSplit (Baked 60KB)` | Yes | **0 KB** (-100%) | 20.8 KB | 54.00 | 0.9989 | 1.073 / 1.075 | 0.129 | 979.6 | Base=80px RGB888, EdgeTiles=0/1024 (0 segs), SmoothOnly=1024 | PASS (0 err, 0 warn) |
| 2. GRADIENT | `2DGS (No-Bake 1KB)` | No | **0 KB** (-100%) | 1.0 KB | 42.56 | 0.9986 | 0.998 / 1.006 | 0.167 | 102.1 | Fixed 64 vec4 (1 KB) | PASS (0 err, 0 warn) |
| 2. GRADIENT | `Tiled2DGS (Baked 60KB)` | Yes | **0 KB** (-100%) | 14.3 KB | 53.78 | 0.9988 | 0.879 / 0.728 | 0.113 | 470.3 | Base=64px RGB888, 24x24 Tiles=0/576 (0 2DGS) | PASS (0 err, 0 warn) |
| 2. GRADIENT | `DiffCurve (No-Bake 1KB)` | No | **0 KB** (-100%) | 1.0 KB | 21.08 | 0.9871 | 1.146 / 1.248 | 0.474 | 30.7 | Fixed 64 vec4 (1 KB) | PASS (0 err, 0 warn) |
| 2. GRADIENT | `DiffCurve (Baked 60KB)` | Yes | **0 KB** (-100%) | 9.0 KB | 53.64 | 0.9988 | 0.923 / 0.873 | 0.123 | 981.9 | Guide=48px RGB888, 24x24 Tiles=0/576 (0 curves) | PASS (0 err, 0 warn) |
| 3. ANIME | **Original (1024px)** | No | 1365 KB | 0.0 KB | Reference | Reference | 1.371 / 2.628 | 0.217 | — | Full 1024x1024 | PASS (0 err, 0 warn) |
| 3. ANIME | `Tex2D 512px (341 KB)` | No | 341 KB | 0.0 KB | 31.58 | 0.9597 | 1.114 / 1.987 | 0.183 | — | Uniform 512px | PASS (0 err, 0 warn) |
| 3. ANIME | `EdgeSplit (No-Bake 1KB)` | No | **0 KB** (-100%) | 1.0 KB | 15.45 | 0.8696 | 2.945 / 5.246 | 0.216 | 36.1 | Fixed 64 vec4 (1 KB) | PASS (0 err, 0 warn) |
| 3. ANIME | `EdgeSplit (Baked 60KB)` | Yes | **0 KB** (-100%) | 23.1 KB | 33.23 | 0.9545 | 1.188 / 1.860 | 0.122 | 780.9 | Base=80px RGB888, EdgeTiles=147/1024 (299 segs), SmoothOnly=877 | PASS (0 err, 0 warn) |
| 3. ANIME | `2DGS (No-Bake 1KB)` | No | **0 KB** (-100%) | 1.0 KB | 16.92 | 0.8214 | 1.000 / 1.003 | 0.169 | 90.6 | Fixed 64 vec4 (1 KB) | PASS (0 err, 0 warn) |
| 3. ANIME | `Tiled2DGS (Baked 60KB)` | Yes | **0 KB** (-100%) | 28.5 KB | 30.66 | 0.9421 | 1.013 / 1.430 | 0.644 | 635.6 | Base=64px RGB888, 24x24 Tiles=114/576 (1824 2DGS) | PASS (0 err, 0 warn) |
| 3. ANIME | `DiffCurve (No-Bake 1KB)` | No | **0 KB** (-100%) | 1.0 KB | 14.62 | 0.8549 | 1.390 / 2.330 | 0.328 | 27.8 | Fixed 64 vec4 (1 KB) | PASS (0 err, 0 warn) |
| 3. ANIME | `DiffCurve (Baked 60KB)` | Yes | **0 KB** (-100%) | 14.5 KB | 34.73 | 0.9765 | 1.281 / 2.276 | 0.160 | 512.7 | Guide=48px RGB888, 24x24 Tiles=234/576 (704 curves) | PASS (0 err, 0 warn) |
| 4. LOGO | **Original (1024px)** | No | 1365 KB | 0.0 KB | Reference | Reference | 0.392 / 0.428 | 0.234 | — | Full 1024x1024 | PASS (0 err, 0 warn) |
| 4. LOGO | `Tex2D 512px (341 KB)` | No | 341 KB | 0.0 KB | 29.56 | 0.9834 | 0.922 / 0.488 | 0.240 | — | Uniform 512px | PASS (0 err, 0 warn) |
| 4. LOGO | `EdgeSplit (No-Bake 1KB)` | No | **0 KB** (-100%) | 1.0 KB | 13.23 | 0.7676 | 1.898 / 0.712 | 0.234 | 46.9 | Fixed 64 vec4 (1 KB) | PASS (0 err, 0 warn) |
| 4. LOGO | `EdgeSplit (Baked 60KB)` | Yes | **0 KB** (-100%) | 26.8 KB | 30.68 | 0.9126 | 0.714 / 0.657 | 0.130 | 531.9 | Base=80px RGB888, EdgeTiles=458/1024 (767 segs), SmoothOnly=566 | PASS (0 err, 0 warn) |
| 4. LOGO | `2DGS (No-Bake 1KB)` | No | **0 KB** (-100%) | 1.0 KB | 15.06 | 0.7281 | 1.001 / 1.000 | 0.166 | 80.0 | Fixed 64 vec4 (1 KB) | PASS (0 err, 0 warn) |
| 4. LOGO | `Tiled2DGS (Baked 60KB)` | Yes | **0 KB** (-100%) | 37.7 KB | 27.88 | 0.8928 | 0.886 / 0.749 | 0.808 | 690.1 | Base=64px RGB888, 24x24 Tiles=499/576 (3000 2DGS) | PASS (0 err, 0 warn) |
| 4. LOGO | `DiffCurve (No-Bake 1KB)` | No | **0 KB** (-100%) | 1.0 KB | 16.52 | 0.8371 | 1.224 / 0.671 | 0.485 | 30.4 | Fixed 64 vec4 (1 KB) | PASS (0 err, 0 warn) |
| 4. LOGO | `DiffCurve (Baked 60KB)` | Yes | **0 KB** (-100%) | 18.5 KB | 31.04 | 0.9519 | 0.671 / 0.579 | 0.122 | 505.5 | Guide=48px RGB888, 24x24 Tiles=464/576 (1222 curves) | PASS (0 err, 0 warn) |

## 3. Visual QA & Honest Assessment (Verified via `comparison_sheet_phase8_gpu.png`)
- **All 32 rows compiled with 0 errors / 0 warnings** (including all 6 fixed `TexZero/lilToon*` shaders and empty-tile solid/gradient baked shaders).
- **`2. GRADIENT` (Smooth Shading)**:
  - **No-Bake 1 KB**: `EdgeSplit (No-Bake)` (`44.18 dB`) and `2DGS (No-Bake)` (`42.56 dB`) **both outperform `Tex2D 512px` (`42.22 dB`, 341 KB)** with zero pre-bake and `R4 ≈ 1.00`. `DiffCurve (No-Bake)` (`21.08 dB`) struggles on curve-less gradients because only a 2×2 corner guide is available when no sharp edges exist.
  - **Baked 60 KB**: All 3 methods reach **`53.6–54.0 dB` (SSIM `0.9988–0.9989`)** with **0 unnecessary edges/Gaussians/curves** and zero contour banding (completely eliminating Phase 4 `VectorSDF`'s cutout artifact).
- **`3. ANIME` & `4. LOGO` (Crisp Contours + 4× Zoom)**:
  - **`DiffCurve (Baked)`** achieves **`34.73 dB / SSIM 0.9765`** on `ANIME` in **14.5 KB** (+3.15 dB over `Tex2D 512px`!) and **`31.04 dB`** on `LOGO` in **18.5 KB** (+1.48 dB over `Tex2D 512px`!) at `0.12–0.16 ms` GPU.
  - **`EdgeSplit (Baked)`** achieves **`33.23 dB`** on `ANIME` (23.1 KB) and **`30.68 dB`** on `LOGO` (26.8 KB), and on **`LOGO 4X` Zoom (`29.6 dB`)** beats `Tex2D 512px` (`28.7 dB`) with razor-sharp vector edges and zero mosaic.
  - **`Tiled2DGS (Baked)`** achieves silky-smooth zero-mosaic reconstruction (`ANIME R4 = 1.013`, `30.66 dB`), though sharp geometric straight edges (`LOGO 4X`: `26.1 dB`) appear slightly softer/beaded compared to `EdgeSplit` and `DiffCurve`.
  - **No-Bake 1 KB on `ANIME` / `LOGO`**: `13–17 dB`. Visually confirms that 1 KB (16 edges / 32 Gaussians / 24 curves) is best reserved for simple gradients and smooth parts, while complex patterns require the 60 KB Pre-Baked modes.


