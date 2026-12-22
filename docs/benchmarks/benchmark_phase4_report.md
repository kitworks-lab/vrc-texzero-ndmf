# TexZero NDMF Phase 4 Procedural Benchmark Report (1024x1024 1:1 Native Basis + Tex2D Downscale Baselines)

- Unity Version: `2022.3.22f1` | Color Space: `Linear` | GPU: `NVIDIA GeForce RTX 3090 Ti`
- Native Evaluation Basis: **`1024x1024` (1:1 GPU Render & 1:1 PSNR/SSIM)** | Reference VRAM: **`1365 KB` (1.33 MB, BC7 w/ MipMaps)**
- Comparison Sheet (Full 4 Patterns + Real 4x GPU Zoom on `3. ANIME` & `4. LOGO`): `docs/benchmarks/comparison_sheet_phase4_gpu.png`

## 1. Fixed lilCustomShader Compilation Status
| Shader | Errors | Warnings |
| :--- | ---: | ---: |
| `TexZero/lilToon` | 0 | 0 |
| `TexZero/lilToonOutline` | 0 | 0 |
| `TexZero/lilToonCutout` | 0 | 0 |
| `TexZero/lilToonCutoutOutline` | 0 | 0 |
| `TexZero/lilToonTransparent` | 0 | 0 |
| `TexZero/lilToonTransparentOutline` | 0 | 0 |

## 2. 1024x1024 1:1 Native GPU Evaluation (Tex2D Downscale Baselines vs All TexZero Shader Modes)
| Pattern | Mode | VRAM (KB) | Shader Blob (KB) | 1024px GPU PSNR (dB) | 1024px GPU SSIM | Avg GPU (ms) | Bake/Enc (ms) | Tri Delta | Shader Compile |
| :--- | :--- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | :--- |
| 1. SOLID | **Original (1024px)** | 1365 KB | 0.0 KB | Reference | Reference | 0.690 | — | +0 | PASS (0 err, 0 warn) |
| 1. SOLID | `Tex2D 512px (Baseline)` | 341 KB | 0.0 KB | 52.90 | 0.9984 | 0.326 | — | +0 | PASS (0 err, 0 warn) |
| 1. SOLID | `Tex2D 256px (Baseline)` | 85 KB | 0.0 KB | 52.90 | 0.9971 | 0.408 | — | +0 | PASS (0 err, 0 warn) |
| 1. SOLID | `Parametric2DGS` | **0 KB** (-100%) | 0.0 KB | 49.89 | 0.9971 | 0.416 | 18.6 | +0 | PASS (0 err, 0 warn) |
| 1. SOLID | `VertexColorBake` | **0 KB** (-100%) | 0.0 KB | 49.89 | 0.9971 | 0.240 | 14.1 | +0 | PASS (0 err, 0 warn) |
| 1. SOLID | `BlockBC1 (256px 1-smp)` | **0 KB** (-100%) | 32.0 KB | 39.58 | 0.9971 | 0.255 | 821.5 | +0 | PASS (0 err, 0 warn) |
| 1. SOLID | `VQ-BC1 (512px 1-smp)` | **0 KB** (-100%) | 2.0 KB | 49.89 | 0.9987 | 0.334 | 631.6 | +0 | PASS (0 err, 0 warn) |
| 1. SOLID | `BlockDCT (256px 2bpp)` | **0 KB** (-100%) | 16.0 KB | 48.92 | 0.9971 | 0.244 | 682.7 | +0 | PASS (0 err, 0 warn) |
| 1. SOLID | `BlockDCT (512px 1bpp)` | **0 KB** (-100%) | 32.0 KB | 42.49 | 0.9971 | 0.265 | 725.9 | +0 | PASS (0 err, 0 warn) |
| 1. SOLID | `VectorSDF (Pure)` | **0 KB** (-100%) | 4.0 KB | 49.89 | 0.9971 | 0.235 | 840.7 | +0 | PASS (0 err, 0 warn) |
| 1. SOLID | `VectorSDF (Hybrid)` | **0 KB** (-100%) | 6.0 KB | 39.58 | 0.9971 | 0.261 | 828.6 | +0 | PASS (0 err, 0 warn) |
| 2. GRADIENT | **Original (1024px)** | 1365 KB | 0.0 KB | Reference | Reference | 0.376 | — | +0 | PASS (0 err, 0 warn) |
| 2. GRADIENT | `Tex2D 512px (Baseline)` | 341 KB | 0.0 KB | 42.22 | 0.9912 | 0.390 | — | +0 | PASS (0 err, 0 warn) |
| 2. GRADIENT | `Tex2D 256px (Baseline)` | 85 KB | 0.0 KB | 38.96 | 0.9883 | 0.777 | — | +0 | PASS (0 err, 0 warn) |
| 2. GRADIENT | `Parametric2DGS` | **0 KB** (-100%) | 0.0 KB | 42.56 | 0.9986 | 0.341 | 118.1 | +0 | PASS (0 err, 0 warn) |
| 2. GRADIENT | `VertexColorBake` | **0 KB** (-100%) | 0.0 KB | 53.91 | 0.9989 | 0.231 | 1.7 | +0 | PASS (0 err, 0 warn) |
| 2. GRADIENT | `BlockBC1 (256px 1-smp)` | **0 KB** (-100%) | 32.0 KB | 43.52 | 0.9982 | 0.180 | 564.4 | +0 | PASS (0 err, 0 warn) |
| 2. GRADIENT | `VQ-BC1 (512px 1-smp)` | **0 KB** (-100%) | 28.0 KB | 40.96 | 0.9981 | 0.177 | 801.8 | +0 | PASS (0 err, 0 warn) |
| 2. GRADIENT | `BlockDCT (256px 2bpp)` | **0 KB** (-100%) | 16.0 KB | 48.16 | 0.9988 | 0.168 | 451.9 | +0 | PASS (0 err, 0 warn) |
| 2. GRADIENT | `BlockDCT (512px 1bpp)` | **0 KB** (-100%) | 32.0 KB | 43.41 | 0.9988 | 0.350 | 466.4 | +0 | PASS (0 err, 0 warn) |
| 2. GRADIENT | `VectorSDF (Pure)` | **0 KB** (-100%) | 19.2 KB | 30.33 | 0.9811 | 0.232 | 1410.3 | +0 | PASS (0 err, 0 warn) |
| 2. GRADIENT | `VectorSDF (Hybrid)` | **0 KB** (-100%) | 6.1 KB | 44.41 | 0.9987 | 0.199 | 1102.4 | +0 | PASS (0 err, 0 warn) |
| 3. ANIME | **Original (1024px)** | 1365 KB | 0.0 KB | Reference | Reference | 0.337 | — | +0 | PASS (0 err, 0 warn) |
| 3. ANIME | `Tex2D 512px (Baseline)` | 341 KB | 0.0 KB | 31.58 | 0.9597 | 0.364 | — | +0 | PASS (0 err, 0 warn) |
| 3. ANIME | `Tex2D 256px (Baseline)` | 85 KB | 0.0 KB | 28.58 | 0.9455 | 0.318 | — | +0 | PASS (0 err, 0 warn) |
| 3. ANIME | `Parametric2DGS` | **0 KB** (-100%) | 0.0 KB | 16.92 | 0.8214 | 0.402 | 105.6 | +0 | PASS (0 err, 0 warn) |
| 3. ANIME | `VertexColorBake` | **0 KB** (-100%) | 0.0 KB | 24.47 | 0.9259 | 0.271 | 26.0 | +1008 | PASS (0 err, 0 warn) |
| 3. ANIME | `BlockBC1 (256px 1-smp)` | **0 KB** (-100%) | 32.0 KB | 29.75 | 0.9820 | 0.282 | 493.0 | +0 | PASS (0 err, 0 warn) |
| 3. ANIME | `VQ-BC1 (512px 1-smp)` | **0 KB** (-100%) | 21.6 KB | 31.62 | 0.9902 | 0.204 | 859.8 | +0 | PASS (0 err, 0 warn) |
| 3. ANIME | `BlockDCT (256px 2bpp)` | **0 KB** (-100%) | 16.0 KB | 27.62 | 0.9258 | 0.235 | 472.7 | +0 | PASS (0 err, 0 warn) |
| 3. ANIME | `BlockDCT (512px 1bpp)` | **0 KB** (-100%) | 32.0 KB | 28.30 | 0.9555 | 0.224 | 672.9 | +0 | PASS (0 err, 0 warn) |
| 3. ANIME | `VectorSDF (Pure)` | **0 KB** (-100%) | 9.1 KB | 36.21 | 0.9777 | 0.228 | 645.2 | +0 | PASS (0 err, 0 warn) |
| 3. ANIME | `VectorSDF (Hybrid)` | **0 KB** (-100%) | 11.0 KB | 36.83 | 0.9841 | 0.293 | 564.2 | +0 | PASS (0 err, 0 warn) |
| 4. LOGO | **Original (1024px)** | 1365 KB | 0.0 KB | Reference | Reference | 0.610 | — | +0 | PASS (0 err, 0 warn) |
| 4. LOGO | `Tex2D 512px (Baseline)` | 341 KB | 0.0 KB | 29.56 | 0.9834 | 0.381 | — | +0 | PASS (0 err, 0 warn) |
| 4. LOGO | `Tex2D 256px (Baseline)` | 85 KB | 0.0 KB | 28.50 | 0.9669 | 0.263 | — | +0 | PASS (0 err, 0 warn) |
| 4. LOGO | `Parametric2DGS` | **0 KB** (-100%) | 0.0 KB | 15.06 | 0.7281 | 0.442 | 91.4 | +0 | PASS (0 err, 0 warn) |
| 4. LOGO | `VertexColorBake` | **0 KB** (-100%) | 0.0 KB | 21.62 | 0.8742 | 0.308 | 53.4 | +1500 | PASS (0 err, 0 warn) |
| 4. LOGO | `BlockBC1 (256px 1-smp)` | **0 KB** (-100%) | 32.0 KB | 25.75 | 0.9697 | 0.212 | 483.6 | +0 | PASS (0 err, 0 warn) |
| 4. LOGO | `VQ-BC1 (512px 1-smp)` | **0 KB** (-100%) | 12.5 KB | 27.80 | 0.9861 | 0.198 | 794.3 | +0 | PASS (0 err, 0 warn) |
| 4. LOGO | `BlockDCT (256px 2bpp)` | **0 KB** (-100%) | 16.0 KB | 24.52 | 0.8728 | 0.217 | 459.6 | +0 | PASS (0 err, 0 warn) |
| 4. LOGO | `BlockDCT (512px 1bpp)` | **0 KB** (-100%) | 32.0 KB | 25.44 | 0.9140 | 0.272 | 1038.6 | +0 | PASS (0 err, 0 warn) |
| 4. LOGO | `VectorSDF (Pure)` | **0 KB** (-100%) | 7.3 KB | 35.56 | 0.9945 | 0.292 | 661.2 | +0 | PASS (0 err, 0 warn) |
| 4. LOGO | `VectorSDF (Hybrid)` | **0 KB** (-100%) | 10.2 KB | 32.83 | 0.9669 | 0.280 | 595.9 | +0 | PASS (0 err, 0 warn) |

## 3. BlockDCT Continuous (17-Entry 1D LUT Lerp) vs Integer (lx, ly) GPU Evaluation (1024x1024 1:1)
| Pattern | Continuous Fractional LUT (Adopted Default) | Integer (lx, ly) | Delta |
| :--- | ---: | ---: | ---: |
| 1. SOLID | 48.92 dB (0.9971) | 48.92 dB (0.9971) | +0.00 dB |
| 2. GRADIENT | 48.16 dB (0.9988) | 48.04 dB (0.9987) | +0.12 dB |
| 3. ANIME | 27.62 dB (0.9258) | 27.26 dB (0.9201) | +0.36 dB |
| 4. LOGO | 24.52 dB (0.8728) | 24.03 dB (0.8758) | +0.49 dB |

