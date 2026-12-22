# TexZero NDMF Real-Measured Benchmark Report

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

## 2. Pattern x Mode Real Measurements
| Pattern | Auto Pick | Mode | VRAM Before -> After | Core PSNR (dB) | GPU PSNR (dB) | SSIM | Encode (ms) | Tri Delta | Shader Compile |
| :--- | :--- | :--- | :--- | ---: | ---: | ---: | ---: | ---: | :--- |
| 1. SOLID | `SolidColor` | `SolidColor` | 1365 KB -> **0 KB** (-100%) | 59.03 | 54.09 | 0.9986 | 1.7 | +0 | PASS (0 err) |
| 1. SOLID | `SolidColor` | `Parametric2DGS` | 1365 KB -> **0 KB** (-100%) | 59.03 | 52.41 | 0.9986 | 91.7 | +0 | PASS (0 err) |
| 1. SOLID | `SolidColor` | `TinyNeuralMLP` | 1365 KB -> **0 KB** (-100%) | 59.03 | 52.51 | 0.9986 | 988.8 | +0 | PASS (0 err) |
| 1. SOLID | `SolidColor` | `VertexColorBake` | 1365 KB -> **0 KB** (-100%) | 59.02 | 49.41 | 0.9986 | 8.5 | +0 | PASS (0 err) |
| 1. SOLID | `SolidColor` | `PackedPaletteShader` | 1365 KB -> **0 KB** (-100%) | 55.65 | 50.16 | 0.9986 | 0.9 | +0 | PASS (2 warn) |
| 2. GRADIENT | `Parametric2DGS` | `SolidColor` | 1365 KB -> **0 KB** (-100%) | 15.82 | 15.82 | 0.9516 | 1.6 | +0 | PASS (0 err) |
| 2. GRADIENT | `Parametric2DGS` | `Parametric2DGS` | 1365 KB -> **0 KB** (-100%) | 41.58 | 42.53 | 0.9975 | 110.3 | +0 | PASS (0 err) |
| 2. GRADIENT | `Parametric2DGS` | `TinyNeuralMLP` | 1365 KB -> **0 KB** (-100%) | 41.94 | 41.84 | 0.9975 | 957.2 | +0 | PASS (0 err) |
| 2. GRADIENT | `Parametric2DGS` | `VertexColorBake` | 1365 KB -> **0 KB** (-100%) | 62.00 | 53.46 | 0.9999 | 1.5 | +0 | PASS (0 err) |
| 2. GRADIENT | `Parametric2DGS` | `PackedPaletteShader` | 1365 KB -> **0 KB** (-100%) | 32.85 | 32.79 | 0.9454 | 23.9 | +0 | PASS (2 warn) |
| 3. ANIME | `PackedPaletteShader` | `SolidColor` | 1365 KB -> **0 KB** (-100%) | 9.33 | 9.43 | 0.6762 | 1.5 | +0 | PASS (0 err) |
| 3. ANIME | `PackedPaletteShader` | `Parametric2DGS` | 1365 KB -> **0 KB** (-100%) | 16.64 | 17.03 | 0.6368 | 84.5 | +0 | PASS (0 err) |
| 3. ANIME | `PackedPaletteShader` | `TinyNeuralMLP` | 1365 KB -> **0 KB** (-100%) | 18.82 | 17.69 | 0.6248 | 832.2 | +0 | PASS (0 err) |
| 3. ANIME | `PackedPaletteShader` | `VertexColorBake` | 1365 KB -> **0 KB** (-100%) | 24.75 | 27.09 | 0.9728 | 20.7 | +1022 | PASS (0 err) |
| 3. ANIME | `PackedPaletteShader` | `PackedPaletteShader` | 1365 KB -> **0 KB** (-100%) | 24.91 | 22.46 | 0.9531 | 5.7 | +0 | PASS (2 warn) |
| 4. LOGO | `PackedPaletteShader` | `SolidColor` | 1365 KB -> **0 KB** (-100%) | 9.06 | 9.18 | 0.4695 | 2.8 | +0 | PASS (0 err) |
| 4. LOGO | `PackedPaletteShader` | `Parametric2DGS` | 1365 KB -> **0 KB** (-100%) | 14.35 | 14.59 | 0.4693 | 82.3 | +0 | PASS (0 err) |
| 4. LOGO | `PackedPaletteShader` | `TinyNeuralMLP` | 1365 KB -> **0 KB** (-100%) | 15.05 | 15.49 | 0.4940 | 1022.3 | +0 | PASS (0 err) |
| 4. LOGO | `PackedPaletteShader` | `VertexColorBake` | 1365 KB -> **0 KB** (-100%) | 22.00 | 24.18 | 0.8290 | 32.3 | +1500 | PASS (0 err) |
| 4. LOGO | `PackedPaletteShader` | `PackedPaletteShader` | 1365 KB -> **0 KB** (-100%) | 19.06 | 21.83 | 0.7720 | 1.5 | +0 | PASS (2 warn) |
