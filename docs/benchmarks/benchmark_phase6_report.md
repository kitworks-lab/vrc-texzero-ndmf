# TexZero NDMF Phase 6 Procedural Benchmark Report (1024x1024 1:1 Native Basis — YCoCgResidual1024, D4+RGB888+LBG AdaptiveVqBc1 & Block-Shared GPU Fetch)

- Unity Version: `2022.3.22f1` | Color Space: `Linear` | GPU: `NVIDIA GeForce RTX 3090 Ti`
- Native Evaluation Basis: **`1024x1024` (1:1 GPU Render & 1:1 PSNR/SSIM)** | Reference VRAM: **`1365 KB` (1.33 MB, BC7 w/ MipMaps)**
- Comparison Sheet (4 Patterns + Real 4x GPU Zoom on `3. ANIME` & `4. LOGO`): `docs/benchmarks/comparison_sheet_phase6_gpu.png`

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
| 1. SOLID | **Original (1024px)** | 1365 KB | 0.0 KB | Reference | Reference | 0.194 | — | Full 1024x1024 | PASS (0 err, 0 warn) |
| 1. SOLID | `Tex2D 512px (341 KB)` | 341 KB | 0.0 KB | 52.90 | 0.9984 | 0.178 | — | Uniform 512px | PASS (0 err, 0 warn) |
| 1. SOLID | `VQ-BC1 512px (4x RGSS)` | **0 KB** (-100%) | 2.0 KB | 52.90 | 0.9984 | 0.125 | 529.9 | — | PASS (0 err, 0 warn) |
| 1. SOLID | `Phase6 AdaptiveVqBc1_1024 (Point 1-smp)` | **0 KB** (-100%) | 23.7 KB | 50.03 | 0.9986 | 0.199 | 711.3 | L2(1024px)=50%(517) / L1(512px)=43%(444) / L0(Solid)=6%(63) | PASS (0 err, 0 warn) |
| 1. SOLID | `Phase6 AdaptiveVqBc1_1024 (Bilinear 4-smp)` | **0 KB** (-100%) | 23.7 KB | 51.13 | 0.9985 | 0.164 | 706.8 | L2(1024px)=50%(517) / L1(512px)=43%(444) / L0(Solid)=6%(63) | PASS (0 err, 0 warn) |
| 1. SOLID | `Phase6 AdaptiveVqBc1_1024 (4x RGSS)` | **0 KB** (-100%) | 23.7 KB | 51.13 | 0.9985 | 0.173 | 747.9 | L2(1024px)=50%(517) / L1(512px)=43%(444) / L0(Solid)=6%(63) | PASS (0 err, 0 warn) |
| 1. SOLID | `Phase6 AdaptiveVqBc1_1024 (EdgeAdaptiveAA)` | **0 KB** (-100%) | 23.7 KB | 51.13 | 0.9985 | 0.291 | 857.1 | L2(1024px)=50%(517) / L1(512px)=43%(444) / L0(Solid)=6%(63) | PASS (0 err, 0 warn) |
| 1. SOLID | `Phase6 YCoCgResidual1024 (Bilinear 4-smp)` | **0 KB** (-100%) | 54.4 KB | 53.72 | 0.9978 | 0.236 | 914.9 | Base=80px RGB888 | L2(1024px)=27%(279) / L1(512px)=20%(201) / L0(Base)=53%(544) | PASS (0 err, 0 warn) |
| 1. SOLID | `Phase6 YCoCgResidual1024 (EdgeAdaptiveAA)` | **0 KB** (-100%) | 54.4 KB | 53.72 | 0.9978 | 0.211 | 1057.1 | Base=80px RGB888 | L2(1024px)=27%(279) / L1(512px)=20%(201) / L0(Base)=53%(544) | PASS (0 err, 0 warn) |
| 1. SOLID | `Phase6 AdaptiveDct_1024 (4x RGSS)` | **0 KB** (-100%) | 60.0 KB | 42.74 | 0.9971 | 0.122 | 868.6 | L3(1024px)=27%(277) / L2(512px)=67%(684) / L1(256px)=0%(0) / L0=6% | PASS (0 err, 0 warn) |
| 2. GRADIENT | **Original (1024px)** | 1365 KB | 0.0 KB | Reference | Reference | 0.178 | — | Full 1024x1024 | PASS (0 err, 0 warn) |
| 2. GRADIENT | `Tex2D 512px (341 KB)` | 341 KB | 0.0 KB | 42.22 | 0.9912 | 0.194 | — | Uniform 512px | PASS (0 err, 0 warn) |
| 2. GRADIENT | `VQ-BC1 512px (4x RGSS)` | **0 KB** (-100%) | 28.0 KB | 41.42 | 0.9979 | 0.223 | 697.4 | — | PASS (0 err, 0 warn) |
| 2. GRADIENT | `Phase6 AdaptiveVqBc1_1024 (Point 1-smp)` | **0 KB** (-100%) | 60.0 KB | 38.47 | 0.9939 | 0.141 | 1317.7 | L2(1024px)=50%(517) / L1(512px)=43%(444) / L0(Solid)=6%(63) | PASS (0 err, 0 warn) |
| 2. GRADIENT | `Phase6 AdaptiveVqBc1_1024 (Bilinear 4-smp)` | **0 KB** (-100%) | 60.0 KB | 38.61 | 0.9937 | 0.834 | 1375.4 | L2(1024px)=50%(517) / L1(512px)=43%(444) / L0(Solid)=6%(63) | PASS (0 err, 0 warn) |
| 2. GRADIENT | `Phase6 AdaptiveVqBc1_1024 (4x RGSS)` | **0 KB** (-100%) | 60.0 KB | 38.61 | 0.9937 | 1.321 | 1438.7 | L2(1024px)=50%(517) / L1(512px)=43%(444) / L0(Solid)=6%(63) | PASS (0 err, 0 warn) |
| 2. GRADIENT | `Phase6 AdaptiveVqBc1_1024 (EdgeAdaptiveAA)` | **0 KB** (-100%) | 60.0 KB | 38.61 | 0.9937 | 0.188 | 1285.6 | L2(1024px)=50%(517) / L1(512px)=43%(444) / L0(Solid)=6%(63) | PASS (0 err, 0 warn) |
| 2. GRADIENT | `Phase6 YCoCgResidual1024 (Bilinear 4-smp)` | **0 KB** (-100%) | 22.8 KB | 53.94 | 0.9989 | 0.519 | 605.1 | Base=80px RGB888 | L2(1024px)=0%(1) / L1(512px)=1%(11) / L0(Base)=99%(1012) | PASS (0 err, 0 warn) |
| 2. GRADIENT | `Phase6 YCoCgResidual1024 (EdgeAdaptiveAA)` | **0 KB** (-100%) | 22.8 KB | 53.94 | 0.9989 | 0.120 | 809.1 | Base=80px RGB888 | L2(1024px)=0%(1) / L1(512px)=1%(11) / L0(Base)=99%(1012) | PASS (0 err, 0 warn) |
| 2. GRADIENT | `Phase6 AdaptiveDct_1024 (4x RGSS)` | **0 KB** (-100%) | 60.0 KB | 43.53 | 0.9989 | 1.317 | 758.8 | L3(1024px)=27%(277) / L2(512px)=67%(684) / L1(256px)=0%(0) / L0=6% | PASS (0 err, 0 warn) |
| 3. ANIME | **Original (1024px)** | 1365 KB | 0.0 KB | Reference | Reference | 0.156 | — | Full 1024x1024 | PASS (0 err, 0 warn) |
| 3. ANIME | `Tex2D 512px (341 KB)` | 341 KB | 0.0 KB | 31.58 | 0.9597 | 0.165 | — | Uniform 512px | PASS (0 err, 0 warn) |
| 3. ANIME | `VQ-BC1 512px (4x RGSS)` | **0 KB** (-100%) | 21.6 KB | 32.59 | 0.9700 | 0.321 | 765.2 | — | PASS (0 err, 0 warn) |
| 3. ANIME | `Phase6 AdaptiveVqBc1_1024 (Point 1-smp)` | **0 KB** (-100%) | 60.0 KB | 33.47 | 0.9960 | 0.835 | 1475.5 | L2(1024px)=51%(522) / L1(512px)=41%(423) / L0(Solid)=8%(79) | PASS (0 err, 0 warn) |
| 3. ANIME | `Phase6 AdaptiveVqBc1_1024 (Bilinear 4-smp)` | **0 KB** (-100%) | 60.0 KB | 33.62 | 0.9948 | 1.431 | 1577.2 | L2(1024px)=51%(522) / L1(512px)=41%(423) / L0(Solid)=8%(79) | PASS (0 err, 0 warn) |
| 3. ANIME | `Phase6 AdaptiveVqBc1_1024 (4x RGSS)` | **0 KB** (-100%) | 60.0 KB | 33.62 | 0.9948 | 0.653 | 1505.0 | L2(1024px)=51%(522) / L1(512px)=41%(423) / L0(Solid)=8%(79) | PASS (0 err, 0 warn) |
| 3. ANIME | `Phase6 AdaptiveVqBc1_1024 (EdgeAdaptiveAA)` | **0 KB** (-100%) | 60.0 KB | 33.47 | 0.9957 | 1.119 | 1347.2 | L2(1024px)=51%(522) / L1(512px)=41%(423) / L0(Solid)=8%(79) | PASS (0 err, 0 warn) |
| 3. ANIME | `Phase6 YCoCgResidual1024 (Bilinear 4-smp)` | **0 KB** (-100%) | 44.1 KB | 39.60 | 0.9936 | 0.182 | 1414.8 | Base=80px RGB888 | L2(1024px)=13%(136) / L1(512px)=8%(77) / L0(Base)=79%(811) | PASS (0 err, 0 warn) |
| 3. ANIME | `Phase6 YCoCgResidual1024 (EdgeAdaptiveAA)` | **0 KB** (-100%) | 44.1 KB | 39.49 | 0.9936 | 1.224 | 1581.3 | Base=80px RGB888 | L2(1024px)=13%(136) / L1(512px)=8%(77) / L0(Base)=79%(811) | PASS (0 err, 0 warn) |
| 3. ANIME | `Phase6 AdaptiveDct_1024 (4x RGSS)` | **0 KB** (-100%) | 60.0 KB | 29.99 | 0.9905 | 0.105 | 788.8 | L3(1024px)=29%(299) / L2(512px)=57%(579) / L1(256px)=7%(67) / L0=8% | PASS (0 err, 0 warn) |
| 4. LOGO | **Original (1024px)** | 1365 KB | 0.0 KB | Reference | Reference | 0.135 | — | Full 1024x1024 | PASS (0 err, 0 warn) |
| 4. LOGO | `Tex2D 512px (341 KB)` | 341 KB | 0.0 KB | 29.56 | 0.9834 | 0.134 | — | Uniform 512px | PASS (0 err, 0 warn) |
| 4. LOGO | `VQ-BC1 512px (4x RGSS)` | **0 KB** (-100%) | 12.5 KB | 29.31 | 0.9820 | 0.720 | 783.0 | — | PASS (0 err, 0 warn) |
| 4. LOGO | `Phase6 AdaptiveVqBc1_1024 (Point 1-smp)` | **0 KB** (-100%) | 30.7 KB | 41.73 | 0.9985 | 0.648 | 765.6 | L2(1024px)=41%(424) / L1(512px)=0%(0) / L0(Solid)=59%(600) | PASS (0 err, 0 warn) |
| 4. LOGO | `Phase6 AdaptiveVqBc1_1024 (Bilinear 4-smp)` | **0 KB** (-100%) | 30.7 KB | 41.73 | 0.9982 | 0.146 | 757.5 | L2(1024px)=41%(424) / L1(512px)=0%(0) / L0(Solid)=59%(600) | PASS (0 err, 0 warn) |
| 4. LOGO | `Phase6 AdaptiveVqBc1_1024 (4x RGSS)` | **0 KB** (-100%) | 30.7 KB | 41.73 | 0.9982 | 0.117 | 761.4 | L2(1024px)=41%(424) / L1(512px)=0%(0) / L0(Solid)=59%(600) | PASS (0 err, 0 warn) |
| 4. LOGO | `Phase6 AdaptiveVqBc1_1024 (EdgeAdaptiveAA)` | **0 KB** (-100%) | 30.7 KB | 41.10 | 0.9979 | 0.740 | 754.6 | L2(1024px)=41%(424) / L1(512px)=0%(0) / L0(Solid)=59%(600) | PASS (0 err, 0 warn) |
| 4. LOGO | `Phase6 YCoCgResidual1024 (Bilinear 4-smp)` | **0 KB** (-100%) | 60.0 KB | 40.09 | 0.9858 | 1.403 | 1370.4 | Base=80px RGB888 | L2(1024px)=26%(265) / L1(512px)=25%(257) / L0(Base)=49%(502) | PASS (0 err, 0 warn) |
| 4. LOGO | `Phase6 YCoCgResidual1024 (EdgeAdaptiveAA)` | **0 KB** (-100%) | 60.0 KB | 39.76 | 0.9852 | 0.666 | 1469.3 | Base=80px RGB888 | L2(1024px)=26%(265) / L1(512px)=25%(257) / L0(Base)=49%(502) | PASS (0 err, 0 warn) |
| 4. LOGO | `Phase6 AdaptiveDct_1024 (4x RGSS)` | **0 KB** (-100%) | 57.0 KB | 29.10 | 0.9846 | 0.589 | 830.8 | L3(1024px)=41%(424) / L2(512px)=0%(0) / L1(256px)=0%(0) / L0=59% | PASS (0 err, 0 warn) |

## 3. 4-Filter AA Comparison on `AdaptiveVqBc1_1024` (4. LOGO — 1:1 Native, 4x Closeup Zoom, and Oblique 58° Minification Aliasing)
| Filter Mode | 1:1 1024px PSNR / SSIM | 4x Closeup Zoom PSNR / SSIM | Oblique 58° Minified PSNR / SSIM (vs SSAA Ref) | Avg GPU (ms) |
| :--- | ---: | ---: | ---: | ---: |
| `Point1Sample` | 41.73 dB / 0.9985 | 30.82 dB / 0.9919 | **31.32 dB / 0.9881** | 0.648 ms |
| `Bilinear4Sample` | 41.73 dB / 0.9982 | 38.20 dB / 0.9970 | **33.02 dB / 0.9931** | 0.146 ms |
| `Rgss4x` | 41.73 dB / 0.9982 | 38.19 dB / 0.9970 | **33.24 dB / 0.9935** | 0.117 ms |
| `EdgeAdaptiveAA` | 41.10 dB / 0.9979 | 38.26 dB / 0.9970 | **33.13 dB / 0.9934** | 0.740 ms |

