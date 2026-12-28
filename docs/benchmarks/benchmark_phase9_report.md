# TexZero NDMF Phase 9 Procedural Super-Resolution Benchmark Report (1024x1024 1:1 Native Basis)

- Unity Version: `2022.3.22f1` | Color Space: `Linear` | GPU: `NVIDIA GeForce RTX 3090 Ti`
- Native Evaluation Basis: **`1024x1024` (1:1 GPU Render & 1:1 PSNR/SSIM/Sharpness/Blockiness)** | Reference VRAM: **`1365 KB` (1.33 MB, BC7 w/ MipMaps)**
- Comparison Sheet (4 Patterns + Real 4x GPU Zoom on `3. ANIME` & `4. LOGO`): `docs/benchmarks/comparison_sheet_phase9_gpu.png`

## 1. Fixed lilCustomShader Compilation Status
| Shader | Errors | Warnings |
| :--- | ---: | ---: |
| `TexZero/lilToon` | 0 | 0 |
| `TexZero/lilToonOutline` | 0 | 0 |
| `TexZero/lilToonCutout` | 0 | 0 |
| `TexZero/lilToonCutoutOutline` | 0 | 0 |
| `TexZero/lilToonTransparent` | 0 | 0 |
| `TexZero/lilToonTransparentOutline` | 0 | 0 |

## 2. 1024x1024 1:1 Native GPU Evaluation (Original / Tex2D 512px / Base AVQ / RCAS / Anime4K+RCAS / Tiny SR-CNN)
| Pattern | Mode | VRAM (KB) | Blob + SR (KB) | 1024px PSNR (dB) | 1024px SSIM | Sharpness Ratio | 4x Zoom PSNR (dB) | Blockiness (R4 / R8) | Avg GPU (ms) | C# Bake/Train (ms) | SR / Notes | Shader Compile |
| :--- | :--- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | :--- | :--- |
| 1. SOLID | **Original (1024px)** | 1365 KB | 0.0 KB | Reference | Reference | 1.000 | Reference | 1.500 / 1.400 | 0.319 | — | Full 1024x1024 | PASS (0 err, 0 warn) |
| 1. SOLID | `Tex2D 512px (341 KB)` | 341 KB | 0.0 KB | 52.90 | 0.9984 | 0.352 | — | 3.000 / 2.333 | 0.253 | — | Uniform 512px | PASS (0 err, 0 warn) |
| 1. SOLID | `Base AVQ (SR OFF, 0 KB)` | **0 KB** (-100%) | 23.7 KB | 51.12 | 0.9984 | 0.688 | — | 3.001 / 2.341 | 0.611 | 1152.7 | Off | PASS (0 err, 0 warn) |
| 1. SOLID | `RCAS (②, 0 KB)` | **0 KB** (-100%) | 23.7 KB | 51.12 | 0.9984 | 0.688 | — | 3.001 / 2.341 | 0.878 | 1415.4 | SR:RcasOnly | PASS (0 err, 0 warn) |
| 1. SOLID | `Anime4K+RCAS (①+②, 0 KB)` | **0 KB** (-100%) | 23.7 KB | 51.12 | 0.9984 | 0.688 | — | 3.001 / 2.341 | 0.567 | 1765.0 | SR:Anime4kEdgeAndRcas | PASS (0 err, 0 warn) |
| 1. SOLID | `Tiny SR-CNN (⑤, 0 KB)` | **0 KB** (-100%) | 24.1 KB | 51.12 | 0.9984 | 0.688 | — | 3.001 / 2.341 | 0.396 | 1968.6 | SR-CNN(Fallback 51.06dB) | PASS (0 err, 0 warn) |
| 2. GRADIENT | **Original (1024px)** | 1365 KB | 0.0 KB | Reference | Reference | 1.000 | Reference | 0.993 / 0.987 | 0.214 | — | Full 1024x1024 | PASS (0 err, 0 warn) |
| 2. GRADIENT | `Tex2D 512px (341 KB)` | 341 KB | 0.0 KB | 42.22 | 0.9912 | 1.237 | — | 1.415 / 1.328 | 0.200 | — | Uniform 512px | PASS (0 err, 0 warn) |
| 2. GRADIENT | `Base AVQ (SR OFF, 0 KB)` | **0 KB** (-100%) | 60.0 KB | 39.40 | 0.9942 | 0.890 | — | 4.974 / 4.812 | 0.582 | 2057.2 | Off | PASS (0 err, 0 warn) |
| 2. GRADIENT | `RCAS (②, 0 KB)` | **0 KB** (-100%) | 60.0 KB | 39.40 | 0.9942 | 0.891 | — | 4.982 / 4.818 | 0.318 | 2245.1 | SR:RcasOnly | PASS (0 err, 0 warn) |
| 2. GRADIENT | `Anime4K+RCAS (①+②, 0 KB)` | **0 KB** (-100%) | 60.0 KB | 39.40 | 0.9942 | 0.890 | — | 4.976 / 4.815 | 0.800 | 2018.8 | SR:Anime4kEdgeAndRcas | PASS (0 err, 0 warn) |
| 2. GRADIENT | `Tiny SR-CNN (⑤, 0 KB)` | **0 KB** (-100%) | 60.5 KB | 39.39 | 0.9941 | 0.915 | — | 4.574 / 4.582 | 0.770 | 2947.7 | SR-CNN(+1.97dB,243ms) | PASS (0 err, 0 warn) |
| 3. ANIME | **Original (1024px)** | 1365 KB | 0.0 KB | Reference | Reference | 1.000 | Reference | 1.371 / 2.628 | 0.162 | — | Full 1024x1024 | PASS (0 err, 0 warn) |
| 3. ANIME | `Tex2D 512px (341 KB)` | 341 KB | 0.0 KB | 31.58 | 0.9597 | 0.465 | 32.22 | 1.114 / 1.987 | 0.171 | — | Uniform 512px | PASS (0 err, 0 warn) |
| 3. ANIME | `Base AVQ (SR OFF, 0 KB)` | **0 KB** (-100%) | 60.0 KB | 33.72 | 0.9940 | 1.046 | 39.72 | 1.707 / 2.896 | 0.619 | 2136.8 | Off | PASS (0 err, 0 warn) |
| 3. ANIME | `RCAS (②, 0 KB)` | **0 KB** (-100%) | 60.0 KB | 33.73 | 0.9943 | 1.069 | 39.82 | 1.715 / 2.911 | 0.349 | 3263.8 | SR:RcasOnly | PASS (0 err, 0 warn) |
| 3. ANIME | `Anime4K+RCAS (①+②, 0 KB)` | **0 KB** (-100%) | 60.0 KB | 33.69 | 0.9948 | 1.071 | 39.38 | 1.740 / 2.957 | 0.542 | 3037.9 | SR:Anime4kEdgeAndRcas | PASS (0 err, 0 warn) |
| 3. ANIME | `Tiny SR-CNN (⑤, 0 KB)` | **0 KB** (-100%) | 60.4 KB | 33.54 | 0.9912 | 1.236 | 39.66 | 1.655 / 2.900 | 0.686 | 3033.6 | SR-CNN(+16.83dB,231ms) | PASS (0 err, 0 warn) |
| 4. LOGO | **Original (1024px)** | 1365 KB | 0.0 KB | Reference | Reference | 1.000 | Reference | 0.392 / 0.428 | 0.175 | — | Full 1024x1024 | PASS (0 err, 0 warn) |
| 4. LOGO | `Tex2D 512px (341 KB)` | 341 KB | 0.0 KB | 29.56 | 0.9834 | 0.258 | 28.72 | 0.922 / 0.488 | 0.179 | — | Uniform 512px | PASS (0 err, 0 warn) |
| 4. LOGO | `Base AVQ (SR OFF, 0 KB)` | **0 KB** (-100%) | 30.7 KB | 40.48 | 0.9973 | 0.925 | 38.18 | 0.473 / 0.600 | 0.435 | 1288.4 | Off | PASS (0 err, 0 warn) |
| 4. LOGO | `RCAS (②, 0 KB)` | **0 KB** (-100%) | 30.7 KB | 41.64 | 0.9982 | 1.029 | 38.26 | 0.477 / 0.608 | 0.433 | 1788.2 | SR:RcasOnly | PASS (0 err, 0 warn) |
| 4. LOGO | `Anime4K+RCAS (①+②, 0 KB)` | **0 KB** (-100%) | 30.7 KB | 41.66 | 0.9983 | 1.030 | 37.46 | 0.479 / 0.611 | 0.431 | 1377.0 | SR:Anime4kEdgeAndRcas | PASS (0 err, 0 warn) |
| 4. LOGO | `Tiny SR-CNN (⑤, 0 KB)` | **0 KB** (-100%) | 31.2 KB | 40.33 | 0.9976 | 1.107 | 37.53 | 0.513 / 0.581 | 0.930 | 2081.5 | SR-CNN(+14.14dB,270ms) | PASS (0 err, 0 warn) |

