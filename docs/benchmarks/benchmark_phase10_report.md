# TexZero NDMF Phase 10 Procedural GPU Speedup & CrispColorBoundary Benchmark Report (1024x1024 1:1 Native Basis)

- Unity Version: `2022.3.22f1` | Color Space: `Linear` | GPU: `NVIDIA GeForce RTX 3090 Ti`
- Native Evaluation Basis: **`1024x1024` (1:1 GPU Render & 1:1 PSNR/SSIM/Sharpness/Blockiness)** | Reference VRAM: **`1365 KB` (1.33 MB, BC7 w/ MipMaps)**
- Comparison Sheet (4 Patterns + Real 4x GPU Zoom on `3. ANIME` & `4. LOGO`): `docs/benchmarks/comparison_sheet_phase10_gpu.png`

## 1. Fixed lilCustomShader Compilation Status
| Shader | Errors | Warnings |
| :--- | ---: | ---: |
| `TexZero/lilToon` | 0 | 0 |
| `TexZero/lilToonOutline` | 0 | 0 |
| `TexZero/lilToonCutout` | 0 | 0 |
| `TexZero/lilToonCutoutOutline` | 0 | 0 |
| `TexZero/lilToonTransparent` | 0 | 0 |
| `TexZero/lilToonTransparentOutline` | 0 | 0 |

## 2. 1024x1024 1:1 Native GPU Evaluation (Original / Tex2D 512 / Phase 9 Full / Phase 10 Fast5 / UltraFastQuad / UltraQuad+Crisp / SR-CNN 2L vs Fast5 1L)
| Pattern | Mode | VRAM (KB) | Blob + SR (KB) | 1024px PSNR (dB) | 1024px SSIM | Sharpness Ratio | 4x Zoom PSNR (dB) | Blockiness (R4 / R8) | Avg GPU (ms) | C# Bake/Train (ms) | SR / Notes | Shader Compile |
| :--- | :--- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | :--- | :--- |
| 1. SOLID | **Original (1024px)** | 1365 KB | 0.0 KB | Reference | Reference | 1.000 | Reference | 1.500 / 1.400 | 0.276 | — | Full 1024x1024 | PASS (0 err, 0 warn) |
| 1. SOLID | `Tex2D 512px (341 KB)` | 341 KB | 0.0 KB | 52.90 | 0.9984 | 0.352 | — | 3.000 / 2.333 | 0.212 | — | Uniform 512px | PASS (0 err, 0 warn) |
| 1. SOLID | `Phase 9 Full (QualityFull A4K+RCAS, 16-tap)` | **0 KB** (-100%) | 23.7 KB | 51.12 | 0.9984 | 0.688 | — | 3.001 / 2.341 | 0.412 | 1030.7 | SR:Anime4kEdgeAndRcas | PASS (0 err, 0 warn) |
| 1. SOLID | `Phase 10 Fast5 (BalancedFast5 A4K+RCAS, 12-tap)` | **0 KB** (-100%) | 23.7 KB | 51.12 | 0.9984 | 0.688 | — | 3.001 / 2.341 | 0.369 | 1107.2 | SR:Anime4kEdgeAndRcas + Tier:BalancedFast5 | PASS (0 err, 0 warn) |
| 1. SOLID | `Phase 10 UltraFastQuad (4-tap quad-only)` | **0 KB** (-100%) | 23.7 KB | 51.12 | 0.9984 | 0.688 | — | 3.001 / 2.341 | 0.213 | 887.2 | SR:Anime4kEdgeAndRcas + Tier:UltraFastQuad | PASS (0 err, 0 warn) |
| 1. SOLID | `Phase 10 UltraQuad + CrispBoundary (4-tap + #6)` | **0 KB** (-100%) | 23.7 KB | 51.12 | 0.9984 | 0.688 | — | 3.001 / 2.341 | 0.233 | 883.0 | SR:RcasOnly + Crisp(s=0.90,t=0.12) + Tier:UltraFastQuad | PASS (0 err, 0 warn) |
| 1. SOLID | `Phase 9 SR-CNN 2L (QualityFull 496B)` | **0 KB** (-100%) | 24.1 KB | 51.12 | 0.9984 | 0.688 | — | 3.001 / 2.341 | 0.364 | 1528.0 | SR-CNN(496B)(Fallback 51.06dB) | PASS (0 err, 0 warn) |
| 1. SOLID | `Phase 10 SR-CNN Fast5 1L (BalancedFast5 96B)` | **0 KB** (-100%) | 23.8 KB | 51.12 | 0.9984 | 0.688 | — | 3.001 / 2.341 | 0.383 | 1516.1 | SR-CNN-Fast5(96B)(Fallback 51.05dB) + Tier:BalancedFast5 | PASS (0 err, 0 warn) |
| 2. GRADIENT | **Original (1024px)** | 1365 KB | 0.0 KB | Reference | Reference | 1.000 | Reference | 0.993 / 0.987 | 0.190 | — | Full 1024x1024 | PASS (0 err, 0 warn) |
| 2. GRADIENT | `Tex2D 512px (341 KB)` | 341 KB | 0.0 KB | 42.22 | 0.9912 | 1.237 | — | 1.415 / 1.328 | 0.167 | — | Uniform 512px | PASS (0 err, 0 warn) |
| 2. GRADIENT | `Phase 9 Full (QualityFull A4K+RCAS, 16-tap)` | **0 KB** (-100%) | 60.0 KB | 39.39 | 0.9942 | 0.908 | — | 5.240 / 4.946 | 0.993 | 1835.7 | SR:Anime4kEdgeAndRcas | PASS (0 err, 0 warn) |
| 2. GRADIENT | `Phase 10 Fast5 (BalancedFast5 A4K+RCAS, 12-tap)` | **0 KB** (-100%) | 60.0 KB | 39.39 | 0.9942 | 0.908 | — | 5.242 / 4.947 | 0.590 | 1768.8 | SR:Anime4kEdgeAndRcas + Tier:BalancedFast5 | PASS (0 err, 0 warn) |
| 2. GRADIENT | `Phase 10 UltraFastQuad (4-tap quad-only)` | **0 KB** (-100%) | 60.0 KB | 39.38 | 0.9939 | 0.905 | — | 4.358 / 4.151 | 0.268 | 1961.5 | SR:Anime4kEdgeAndRcas + Tier:UltraFastQuad | PASS (0 err, 0 warn) |
| 2. GRADIENT | `Phase 10 UltraQuad + CrispBoundary (4-tap + #6)` | **0 KB** (-100%) | 60.0 KB | 39.38 | 0.9939 | 0.904 | — | 4.354 / 4.147 | 0.203 | 1793.3 | SR:RcasOnly + Crisp(s=0.90,t=0.12) + Tier:UltraFastQuad | PASS (0 err, 0 warn) |
| 2. GRADIENT | `Phase 9 SR-CNN 2L (QualityFull 496B)` | **0 KB** (-100%) | 60.5 KB | 39.38 | 0.9940 | 0.946 | — | 4.733 / 4.650 | 0.842 | 2605.1 | SR-CNN(496B)(+1.91dB,258ms) | PASS (0 err, 0 warn) |
| 2. GRADIENT | `Phase 10 SR-CNN Fast5 1L (BalancedFast5 96B)` | **0 KB** (-100%) | 60.1 KB | 39.38 | 0.9939 | 0.946 | — | 4.784 / 4.664 | 0.334 | 2445.8 | SR-CNN-Fast5(96B)(+2.18dB,101ms) + Tier:BalancedFast5 | PASS (0 err, 0 warn) |
| 3. ANIME | **Original (1024px)** | 1365 KB | 0.0 KB | Reference | Reference | 1.000 | Reference | 1.371 / 2.628 | 0.153 | — | Full 1024x1024 | PASS (0 err, 0 warn) |
| 3. ANIME | `Tex2D 512px (341 KB)` | 341 KB | 0.0 KB | 31.58 | 0.9597 | 0.465 | 32.22 | 1.114 / 1.987 | 0.161 | — | Uniform 512px | PASS (0 err, 0 warn) |
| 3. ANIME | `Phase 9 Full (QualityFull A4K+RCAS, 16-tap)` | **0 KB** (-100%) | 60.0 KB | 33.70 | 0.9948 | 1.081 | 39.31 | 1.751 / 2.969 | 0.908 | 1811.5 | SR:Anime4kEdgeAndRcas | PASS (0 err, 0 warn) |
| 3. ANIME | `Phase 10 Fast5 (BalancedFast5 A4K+RCAS, 12-tap)` | **0 KB** (-100%) | 60.0 KB | 33.68 | 0.9947 | 1.072 | 39.37 | 1.747 / 2.966 | 0.560 | 1959.2 | SR:Anime4kEdgeAndRcas + Tier:BalancedFast5 | PASS (0 err, 0 warn) |
| 3. ANIME | `Phase 10 UltraFastQuad (4-tap quad-only)` | **0 KB** (-100%) | 60.0 KB | 33.63 | 0.9953 | 1.098 | 37.99 | 1.744 / 2.960 | 0.275 | 1802.3 | SR:Anime4kEdgeAndRcas + Tier:UltraFastQuad | PASS (0 err, 0 warn) |
| 3. ANIME | `Phase 10 UltraQuad + CrispBoundary (4-tap + #6)` | **0 KB** (-100%) | 60.0 KB | 33.63 | 0.9953 | 1.097 | 37.95 | 1.744 / 2.958 | 0.313 | 1825.2 | SR:RcasOnly + Crisp(s=0.90,t=0.12) + Tier:UltraFastQuad | PASS (0 err, 0 warn) |
| 3. ANIME | `Phase 9 SR-CNN 2L (QualityFull 496B)` | **0 KB** (-100%) | 60.4 KB | 33.33 | 0.9889 | 1.374 | 38.58 | 1.624 / 2.863 | 0.751 | 2728.4 | SR-CNN(496B)(+20.50dB,278ms) | PASS (0 err, 0 warn) |
| 3. ANIME | `Phase 10 SR-CNN Fast5 1L (BalancedFast5 96B)` | **0 KB** (-100%) | 60.0 KB | 33.38 | 0.9894 | 1.344 | 38.69 | 1.632 / 2.872 | 0.544 | 2538.1 | SR-CNN-Fast5(96B)(+15.45dB,104ms) + Tier:BalancedFast5 | PASS (0 err, 0 warn) |
| 4. LOGO | **Original (1024px)** | 1365 KB | 0.0 KB | Reference | Reference | 1.000 | Reference | 0.392 / 0.428 | 0.194 | — | Full 1024x1024 | PASS (0 err, 0 warn) |
| 4. LOGO | `Tex2D 512px (341 KB)` | 341 KB | 0.0 KB | 29.56 | 0.9834 | 0.258 | 28.72 | 0.922 / 0.488 | 0.226 | — | Uniform 512px | PASS (0 err, 0 warn) |
| 4. LOGO | `Phase 9 Full (QualityFull A4K+RCAS, 16-tap)` | **0 KB** (-100%) | 30.7 KB | 41.74 | 0.9983 | 1.042 | 37.35 | 0.479 / 0.611 | 0.728 | 1010.5 | SR:Anime4kEdgeAndRcas | PASS (0 err, 0 warn) |
| 4. LOGO | `Phase 10 Fast5 (BalancedFast5 A4K+RCAS, 12-tap)` | **0 KB** (-100%) | 30.7 KB | 41.47 | 0.9982 | 1.016 | 37.30 | 0.478 / 0.610 | 0.447 | 1000.4 | SR:Anime4kEdgeAndRcas + Tier:BalancedFast5 | PASS (0 err, 0 warn) |
| 4. LOGO | `Phase 10 UltraFastQuad (4-tap quad-only)` | **0 KB** (-100%) | 30.7 KB | 41.74 | 0.9983 | 1.040 | 38.16 | 0.468 / 0.590 | 0.134 | 989.0 | SR:Anime4kEdgeAndRcas + Tier:UltraFastQuad | PASS (0 err, 0 warn) |
| 4. LOGO | `Phase 10 UltraQuad + CrispBoundary (4-tap + #6)` | **0 KB** (-100%) | 30.7 KB | 41.74 | 0.9982 | 1.040 | 38.23 | 0.466 / 0.586 | 0.287 | 1012.6 | SR:RcasOnly + Crisp(s=0.90,t=0.12) + Tier:UltraFastQuad | PASS (0 err, 0 warn) |
| 4. LOGO | `Phase 9 SR-CNN 2L (QualityFull 496B)` | **0 KB** (-100%) | 31.2 KB | 39.72 | 0.9975 | 1.330 | 36.97 | 0.519 / 0.586 | 0.570 | 1902.5 | SR-CNN(496B)(+18.31dB,445ms) | PASS (0 err, 0 warn) |
| 4. LOGO | `Phase 10 SR-CNN Fast5 1L (BalancedFast5 96B)` | **0 KB** (-100%) | 30.8 KB | 39.50 | 0.9968 | 1.305 | 36.40 | 0.517 / 0.595 | 0.228 | 1496.6 | SR-CNN-Fast5(96B)(+11.67dB,98ms) + Tier:BalancedFast5 | PASS (0 err, 0 warn) |

