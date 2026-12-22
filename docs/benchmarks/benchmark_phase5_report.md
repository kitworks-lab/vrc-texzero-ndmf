# TexZero NDMF Phase 5 Procedural Benchmark Report (1024x1024 1:1 Native Basis — Adaptive 1024px & 4x RGSS / EdgeAdaptiveAA)

- Unity Version: `2022.3.22f1` | Color Space: `Linear` | GPU: `NVIDIA GeForce RTX 3090 Ti`
- Native Evaluation Basis: **`1024x1024` (1:1 GPU Render & 1:1 PSNR/SSIM)** | Reference VRAM: **`1365 KB` (1.33 MB, BC7 w/ MipMaps)**
- Comparison Sheet (4 Patterns + Real 4x GPU Zoom on `3. ANIME` & `4. LOGO`): `docs/benchmarks/comparison_sheet_phase5_gpu.png`

## 1. Fixed lilCustomShader Compilation Status
| Shader | Errors | Warnings |
| :--- | ---: | ---: |
| `TexZero/lilToon` | 0 | 0 |
| `TexZero/lilToonOutline` | 0 | 0 |
| `TexZero/lilToonCutout` | 0 | 0 |
| `TexZero/lilToonCutoutOutline` | 0 | 0 |
| `TexZero/lilToonTransparent` | 0 | 0 |
| `TexZero/lilToonTransparentOutline` | 0 | 0 |

## 2. 1024x1024 1:1 Native GPU Evaluation
| Pattern | Mode | VRAM (KB) | Shader Blob (KB) | 1024px GPU PSNR (dB) | 1024px GPU SSIM | Avg GPU (ms) | Bake (ms) | Tile Breakdown | Shader Compile |
| :--- | :--- | ---: | ---: | ---: | ---: | ---: | ---: | :--- | :--- |
| 1. SOLID | **Original (1024px)** | 1365 KB | 0.0 KB | Reference | Reference | 0.273 | — | Full 1024x1024 | PASS (0 err, 0 warn) |
| 1. SOLID | `Tex2D 512px (341 KB)` | 341 KB | 0.0 KB | 52.90 | 0.9984 | 0.207 | — | Uniform 512px | PASS (0 err, 0 warn) |
| 1. SOLID | `VQ-BC1 512px (Point 1-smp)` | **0 KB** (-100%) | 2.0 KB | 49.89 | 0.9987 | 0.130 | 708.3 | — | PASS (0 err, 0 warn) |
| 1. SOLID | `VQ-BC1 512px (4x RGSS)` | **0 KB** (-100%) | 2.0 KB | 52.90 | 0.9984 | 0.180 | 389.1 | — | PASS (0 err, 0 warn) |
| 1. SOLID | `AdaptiveVqBc1_1024 (Point 1-smp)` | **0 KB** (-100%) | 4.0 KB | 39.58 | 0.9971 | 0.140 | 756.7 | L2(1024px)=0%(0) / L1(512px)=0%(0) / L0(Solid)=100%(1024) | PASS (0 err, 0 warn) |
| 1. SOLID | `AdaptiveVqBc1_1024 (Bilinear 4-smp)` | **0 KB** (-100%) | 4.0 KB | 39.58 | 0.9971 | 0.128 | 734.3 | L2(1024px)=0%(0) / L1(512px)=0%(0) / L0(Solid)=100%(1024) | PASS (0 err, 0 warn) |
| 1. SOLID | `AdaptiveVqBc1_1024 (4x RGSS)` | **0 KB** (-100%) | 4.0 KB | 39.58 | 0.9971 | 0.389 | 723.9 | L2(1024px)=0%(0) / L1(512px)=0%(0) / L0(Solid)=100%(1024) | PASS (0 err, 0 warn) |
| 1. SOLID | `AdaptiveVqBc1_1024 (EdgeAdaptiveAA)` | **0 KB** (-100%) | 4.0 KB | 39.58 | 0.9971 | 0.471 | 723.0 | L2(1024px)=0%(0) / L1(512px)=0%(0) / L0(Solid)=100%(1024) | PASS (0 err, 0 warn) |
| 1. SOLID | `AdaptiveDct_1024 (4x RGSS)` | **0 KB** (-100%) | 4.0 KB | 39.58 | 0.9971 | 0.979 | 1042.9 | L3(1024px)=0%(0) / L2(512px)=0%(0) / L1(256px)=0%(0) / L0=100% | PASS (0 err, 0 warn) |
| 2. GRADIENT | **Original (1024px)** | 1365 KB | 0.0 KB | Reference | Reference | 2.343 | — | Full 1024x1024 | PASS (0 err, 0 warn) |
| 2. GRADIENT | `Tex2D 512px (341 KB)` | 341 KB | 0.0 KB | 42.22 | 0.9912 | 1.591 | — | Uniform 512px | PASS (0 err, 0 warn) |
| 2. GRADIENT | `VQ-BC1 512px (Point 1-smp)` | **0 KB** (-100%) | 28.0 KB | 40.96 | 0.9981 | 1.330 | 667.0 | — | PASS (0 err, 0 warn) |
| 2. GRADIENT | `VQ-BC1 512px (4x RGSS)` | **0 KB** (-100%) | 28.0 KB | 41.42 | 0.9979 | 1.106 | 743.6 | — | PASS (0 err, 0 warn) |
| 2. GRADIENT | `AdaptiveVqBc1_1024 (Point 1-smp)` | **0 KB** (-100%) | 60.0 KB | 40.68 | 0.9949 | 0.120 | 1496.2 | L2(1024px)=49%(498) / L1(512px)=45%(463) / L0(Solid)=6%(63) | PASS (0 err, 0 warn) |
| 2. GRADIENT | `AdaptiveVqBc1_1024 (Bilinear 4-smp)` | **0 KB** (-100%) | 60.0 KB | 40.87 | 0.9948 | 1.056 | 1392.7 | L2(1024px)=49%(498) / L1(512px)=45%(463) / L0(Solid)=6%(63) | PASS (0 err, 0 warn) |
| 2. GRADIENT | `AdaptiveVqBc1_1024 (4x RGSS)` | **0 KB** (-100%) | 60.0 KB | 40.87 | 0.9948 | 1.053 | 1491.0 | L2(1024px)=49%(498) / L1(512px)=45%(463) / L0(Solid)=6%(63) | PASS (0 err, 0 warn) |
| 2. GRADIENT | `AdaptiveVqBc1_1024 (EdgeAdaptiveAA)` | **0 KB** (-100%) | 60.0 KB | 40.87 | 0.9948 | 0.165 | 1437.9 | L2(1024px)=49%(498) / L1(512px)=45%(463) / L0(Solid)=6%(63) | PASS (0 err, 0 warn) |
| 2. GRADIENT | `AdaptiveDct_1024 (4x RGSS)` | **0 KB** (-100%) | 60.0 KB | 43.09 | 0.9989 | 0.161 | 1165.4 | L3(1024px)=27%(277) / L2(512px)=67%(684) / L1(256px)=0%(0) / L0=6% | PASS (0 err, 0 warn) |
| 3. ANIME | **Original (1024px)** | 1365 KB | 0.0 KB | Reference | Reference | 0.197 | — | Full 1024x1024 | PASS (0 err, 0 warn) |
| 3. ANIME | `Tex2D 512px (341 KB)` | 341 KB | 0.0 KB | 31.58 | 0.9597 | 0.185 | — | Uniform 512px | PASS (0 err, 0 warn) |
| 3. ANIME | `VQ-BC1 512px (Point 1-smp)` | **0 KB** (-100%) | 21.6 KB | 31.62 | 0.9902 | 0.449 | 739.0 | — | PASS (0 err, 0 warn) |
| 3. ANIME | `VQ-BC1 512px (4x RGSS)` | **0 KB** (-100%) | 21.6 KB | 32.59 | 0.9700 | 0.164 | 740.3 | — | PASS (0 err, 0 warn) |
| 3. ANIME | `AdaptiveVqBc1_1024 (Point 1-smp)` | **0 KB** (-100%) | 58.5 KB | 33.41 | 0.9961 | 0.886 | 1852.4 | L2(1024px)=51%(525) / L1(512px)=35%(354) / L0(Solid)=14%(145) | PASS (0 err, 0 warn) |
| 3. ANIME | `AdaptiveVqBc1_1024 (Bilinear 4-smp)` | **0 KB** (-100%) | 58.5 KB | 33.55 | 0.9949 | 0.165 | 1694.7 | L2(1024px)=51%(525) / L1(512px)=35%(354) / L0(Solid)=14%(145) | PASS (0 err, 0 warn) |
| 3. ANIME | `AdaptiveVqBc1_1024 (4x RGSS)` | **0 KB** (-100%) | 58.5 KB | 33.55 | 0.9949 | 0.160 | 1596.5 | L2(1024px)=51%(525) / L1(512px)=35%(354) / L0(Solid)=14%(145) | PASS (0 err, 0 warn) |
| 3. ANIME | `AdaptiveVqBc1_1024 (EdgeAdaptiveAA)` | **0 KB** (-100%) | 58.5 KB | 33.41 | 0.9958 | 0.185 | 1687.4 | L2(1024px)=51%(525) / L1(512px)=35%(354) / L0(Solid)=14%(145) | PASS (0 err, 0 warn) |
| 3. ANIME | `AdaptiveDct_1024 (4x RGSS)` | **0 KB** (-100%) | 60.0 KB | 29.96 | 0.9905 | 0.146 | 1147.4 | L3(1024px)=30%(304) / L2(512px)=56%(575) / L1(256px)=0%(0) / L0=14% | PASS (0 err, 0 warn) |
| 4. LOGO | **Original (1024px)** | 1365 KB | 0.0 KB | Reference | Reference | 0.194 | — | Full 1024x1024 | PASS (0 err, 0 warn) |
| 4. LOGO | `Tex2D 512px (341 KB)` | 341 KB | 0.0 KB | 29.56 | 0.9834 | 0.176 | — | Uniform 512px | PASS (0 err, 0 warn) |
| 4. LOGO | `VQ-BC1 512px (Point 1-smp)` | **0 KB** (-100%) | 12.5 KB | 27.80 | 0.9861 | 0.151 | 617.3 | — | PASS (0 err, 0 warn) |
| 4. LOGO | `VQ-BC1 512px (4x RGSS)` | **0 KB** (-100%) | 12.5 KB | 29.31 | 0.9820 | 0.456 | 654.8 | — | PASS (0 err, 0 warn) |
| 4. LOGO | `AdaptiveVqBc1_1024 (Point 1-smp)` | **0 KB** (-100%) | 24.3 KB | 39.36 | 0.9980 | 0.136 | 1089.5 | L2(1024px)=41%(424) / L1(512px)=0%(0) / L0(Solid)=59%(600) | PASS (0 err, 0 warn) |
| 4. LOGO | `AdaptiveVqBc1_1024 (Bilinear 4-smp)` | **0 KB** (-100%) | 24.3 KB | 39.36 | 0.9977 | 0.158 | 1089.7 | L2(1024px)=41%(424) / L1(512px)=0%(0) / L0(Solid)=59%(600) | PASS (0 err, 0 warn) |
| 4. LOGO | `AdaptiveVqBc1_1024 (4x RGSS)` | **0 KB** (-100%) | 24.3 KB | 39.36 | 0.9977 | 0.186 | 1293.1 | L2(1024px)=41%(424) / L1(512px)=0%(0) / L0(Solid)=59%(600) | PASS (0 err, 0 warn) |
| 4. LOGO | `AdaptiveVqBc1_1024 (EdgeAdaptiveAA)` | **0 KB** (-100%) | 24.3 KB | 38.98 | 0.9974 | 0.166 | 1185.8 | L2(1024px)=41%(424) / L1(512px)=0%(0) / L0(Solid)=59%(600) | PASS (0 err, 0 warn) |
| 4. LOGO | `AdaptiveDct_1024 (4x RGSS)` | **0 KB** (-100%) | 57.0 KB | 28.93 | 0.9840 | 2.315 | 1161.4 | L3(1024px)=41%(424) / L2(512px)=0%(0) / L1(256px)=0%(0) / L0=59% | PASS (0 err, 0 warn) |

## 3. 4-Filter AA Comparison on `AdaptiveVqBc1_1024` (4. LOGO — 1:1 Native, 4x Closeup Zoom, and Oblique 58° Minification Aliasing)
| Filter Mode | 1:1 1024px PSNR / SSIM | 4x Closeup Zoom PSNR / SSIM | Oblique 58° Minified PSNR / SSIM (vs SSAA Ref) | Avg GPU (ms) |
| :--- | ---: | ---: | ---: | ---: |
| `Point1Sample` | 39.36 dB / 0.9980 | 30.89 dB / 0.9931 | **31.18 dB / 0.9883** | 0.136 ms |
| `Bilinear4Sample` | 39.36 dB / 0.9977 | 38.59 dB / 0.9981 | **32.81 dB / 0.9932** | 0.158 ms |
| `Rgss4x` | 39.36 dB / 0.9977 | 38.58 dB / 0.9982 | **33.02 dB / 0.9936** | 0.186 ms |
| `EdgeAdaptiveAA` | 38.98 dB / 0.9974 | 38.66 dB / 0.9982 | **32.92 dB / 0.9935** | 0.166 ms |

