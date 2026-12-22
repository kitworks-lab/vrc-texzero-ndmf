# TexZero NDMF Real-Measured Benchmark Report (Phase 2)

- Unity Version: `2022.3.22f1`
- Active Color Space: `Linear`
- Graphics Device: `Direct3D11` (`NVIDIA GeForce RTX 3090 Ti`)
- Quality Preset: `Balanced` (2DGS K=20, TinyMLP 40px/280ep, VCol cap=+1500 tris, PackedPal 64px/32col)
- Reference VRChat Texture Size: `1024x1024` BC7 w/ MipMaps = **1365.3 KB (1.33 MB)** per texture

## 1. Fixed lilCustomShader Compilation Status
| Shader | Errors | Warnings |
| :--- | ---: | ---: |
| `TexZero/lilToon` | 0 | 0 |
| `TexZero/lilToonOutline` | 0 | 0 |
| `TexZero/lilToonCutout` | 0 | 0 |
| `TexZero/lilToonCutoutOutline` | 0 | 0 |
| `TexZero/lilToonTransparent` | 0 | 0 |
| `TexZero/lilToonTransparentOutline` | 0 | 0 |

## 2. Pattern x Mode Real Measurements (Including Nearest vs Bilinear & CPU-GPU Parity)
| Pattern | Auto Pick | Mode | VRAM Before -> After | Core PSNR (dB) | GPU PSNR (dB) | CPU-GPU Parity (dB) | SSIM | Encode (ms) | Bake/Compile (ms) | Tri Delta | Shader Compile |
| :--- | :--- | :--- | :--- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | :--- |
| 1. SOLID | `SolidColor` | `SolidColor` | 1365 KB -> **0 KB** (-100%) | 54.94 | 54.09 | 57.16 | 0.9971 | 9.1 | 0.0 | +0 | PASS (0 err, 0 warn) |
| 1. SOLID | `SolidColor` | `Parametric2DGS` | 1365 KB -> **0 KB** (-100%) | 54.35 | 50.86 | 55.08 | 0.9971 | 156.0 | 0.0 | +0 | PASS (0 err, 0 warn) |
| 1. SOLID | `SolidColor` | `TinyNeuralMLP` | 1365 KB -> **0 KB** (-100%) | 54.70 | 52.51 | 57.48 | 0.9971 | 1103.0 | 0.0 | +0 | PASS (0 err, 0 warn) |
| 1. SOLID | `SolidColor` | `VertexColorBake` | 1365 KB -> **0 KB** (-100%) | 54.15 | 49.41 | 54.17 | 0.9971 | 7.0 | 0.0 | +0 | PASS (0 err, 0 warn) |
| 1. SOLID | `SolidColor` | `PackedPalette (Nearest)` | 1365 KB -> **0 KB** (-100%) | 49.89 | 50.16 | 99.99 | 0.9971 | 1.6 | 601.8 | +0 | PASS (0 err, 0 warn) |
| 1. SOLID | `SolidColor` | `PackedPalette (Bilinear)` | 1365 KB -> **0 KB** (-100%) | 49.89 | 50.16 | 99.99 | 0.9971 | 1.7 | 294.5 | +0 | PASS (0 err, 0 warn) |
| 2. GRADIENT | `Parametric2DGS` | `SolidColor` | 1365 KB -> **0 KB** (-100%) | 15.82 | 15.82 | 61.16 | 0.9511 | 3.1 | 0.0 | +0 | PASS (0 err, 0 warn) |
| 2. GRADIENT | `Parametric2DGS` | `Parametric2DGS` | 1365 KB -> **0 KB** (-100%) | 42.58 | 42.36 | 56.18 | 0.9972 | 119.8 | 0.0 | +0 | PASS (0 err, 0 warn) |
| 2. GRADIENT | `Parametric2DGS` | `TinyNeuralMLP` | 1365 KB -> **0 KB** (-100%) | 42.06 | 41.84 | 56.13 | 0.9979 | 1081.1 | 0.0 | +0 | PASS (0 err, 0 warn) |
| 2. GRADIENT | `Parametric2DGS` | `VertexColorBake` | 1365 KB -> **0 KB** (-100%) | 56.75 | 53.46 | 56.01 | 0.9993 | 1.6 | 0.0 | +0 | PASS (0 err, 0 warn) |
| 2. GRADIENT | `Parametric2DGS` | `PackedPalette (Nearest)` | 1365 KB -> **0 KB** (-100%) | 32.81 | 32.79 | 44.34 | 0.9432 | 26.4 | 489.8 | +0 | PASS (0 err, 0 warn) |
| 2. GRADIENT | `Parametric2DGS` | `PackedPalette (Bilinear)` | 1365 KB -> **0 KB** (-100%) | 33.82 | 33.81 | 60.71 | 0.9606 | 26.0 | 264.0 | +0 | PASS (0 err, 0 warn) |
| 3. ANIME | `PackedPaletteShader` | `SolidColor` | 1365 KB -> **0 KB** (-100%) | 9.33 | 9.43 | 61.28 | 0.6756 | 2.1 | 0.0 | +0 | PASS (0 err, 0 warn) |
| 3. ANIME | `PackedPaletteShader` | `Parametric2DGS` | 1365 KB -> **0 KB** (-100%) | 16.99 | 17.43 | 48.50 | 0.6271 | 98.1 | 0.0 | +0 | PASS (0 err, 0 warn) |
| 3. ANIME | `PackedPaletteShader` | `TinyNeuralMLP` | 1365 KB -> **0 KB** (-100%) | 17.34 | 17.69 | 47.69 | 0.6600 | 1000.8 | 0.0 | +0 | PASS (0 err, 0 warn) |
| 3. ANIME | `PackedPaletteShader` | `VertexColorBake` | 1365 KB -> **0 KB** (-100%) | 24.75 | 27.09 | 41.04 | 0.9724 | 27.7 | 0.0 | +1022 | PASS (0 err, 0 warn) |
| 3. ANIME | `PackedPaletteShader` | `PackedPalette (Nearest)` | 1365 KB -> **0 KB** (-100%) | 24.91 | 22.46 | 26.46 | 0.9526 | 6.3 | 341.5 | +0 | PASS (0 err, 0 warn) |
| 3. ANIME | `PackedPaletteShader` | `PackedPalette (Bilinear)` | 1365 KB -> **0 KB** (-100%) | 24.64 | 26.77 | 47.92 | 0.9400 | 6.5 | 220.5 | +0 | PASS (0 err, 0 warn) |
| 4. LOGO | `PackedPaletteShader` | `SolidColor` | 1365 KB -> **0 KB** (-100%) | 9.05 | 9.18 | 60.02 | 0.4685 | 1.6 | 0.0 | +0 | PASS (0 err, 0 warn) |
| 4. LOGO | `PackedPaletteShader` | `Parametric2DGS` | 1365 KB -> **0 KB** (-100%) | 15.07 | 15.70 | 44.80 | 0.4694 | 101.3 | 0.0 | +0 | PASS (0 err, 0 warn) |
| 4. LOGO | `PackedPaletteShader` | `TinyNeuralMLP` | 1365 KB -> **0 KB** (-100%) | 15.04 | 15.46 | 43.89 | 0.4169 | 1103.1 | 0.0 | +0 | PASS (0 err, 0 warn) |
| 4. LOGO | `PackedPaletteShader` | `VertexColorBake` | 1365 KB -> **0 KB** (-100%) | 21.98 | 24.18 | 39.08 | 0.8268 | 46.6 | 0.0 | +1500 | PASS (0 err, 0 warn) |
| 4. LOGO | `PackedPaletteShader` | `PackedPalette (Nearest)` | 1365 KB -> **0 KB** (-100%) | 19.06 | 21.83 | 29.43 | 0.7713 | 1.9 | 412.3 | +0 | PASS (0 err, 0 warn) |
| 4. LOGO | `PackedPaletteShader` | `PackedPalette (Bilinear)` | 1365 KB -> **0 KB** (-100%) | 21.43 | 25.05 | 43.45 | 0.7681 | 1.2 | 347.6 | +0 | PASS (0 err, 0 warn) |
