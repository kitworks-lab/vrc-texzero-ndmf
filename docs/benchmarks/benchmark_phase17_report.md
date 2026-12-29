# TexZero NDMF Phase 17 Procedural GPU Benchmark Report (2048x2048 1:1 Native Basis)

- Unity Version: `2022.3.22f1` | Color Space: `Linear` | GPU: `NVIDIA GeForce RTX 3090 Ti`
- Native Evaluation Basis: **`2048x2048` (1:1 GPU Render & 1:1 PSNR/SSIM/Sharpness/Blockiness)** | Reference VRAM: **`5.33 MB` (5461 KB, BC7 w/ MipMaps)**
- Patterns: `1. GRADIENT`, `2. ANIME`, `3. LOGO`, `4. PLAID`, `5. HAIR` (+ 4x GPU Zoom on `ANIME`, `LOGO`, `PLAID`, `HAIR`)
- Comparison Sheet: `docs/benchmarks/comparison_sheet_phase17_gpu.png`

## 1. All 12 Fixed Shader Compilation Status (0 Error / 0 Warning)
| Shader | Errors | Warnings |
| :--- | ---: | ---: |
| `TexZero/lilToon` | 0 | 0 |
| `TexZero/lilToonOutline` | 0 | 0 |
| `TexZero/lilToonCutout` | 0 | 0 |
| `TexZero/lilToonCutoutOutline` | 0 | 0 |
| `TexZero/lilToonTransparent` | 0 | 0 |
| `TexZero/lilToonTransparentOutline` | 0 | 0 |
| `TexZero/lilToonDataTex` | 0 | 0 |
| `TexZero/lilToonDataTexOutline` | 0 | 0 |
| `TexZero/lilToonDataTexCutout` | 0 | 0 |
| `TexZero/lilToonDataTexCutoutOutline` | 0 | 0 |
| `TexZero/lilToonDataTexTransparent` | 0 | 0 |
| `TexZero/lilToonDataTexTransparentOutline` | 0 | 0 |

## 2. 2048x2048 1:1 Native GPU Evaluation (`Tex2D 1024` vs `Tex2D 512 Crisp v2` vs `DataTex 128KB / 256KB L3 / 512KB L3`)
| Pattern | Mode | GPU VRAM | 2048px PSNR (dB) | 2048px SSIM | Sharpness | 4x Zoom PSNR (dB) | 4x Zoom Sharpness | Blockiness (R4 / R8) | Avg GPU (ms) | Cold C# Encode (ms) | Routing / Tile Levels | Compile |
| :--- | :--- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | :--- | :--- |
| 1. GRADIENT | **Original (2048px)** | 5.33 MB | Reference | Reference | 1.000 | Reference | 1.000 | 1.026 / 1.014 | 2.645 | — | Full 2048x2048 | PASS (0/0) |
| 1. GRADIENT | `Tex2D 1024px Standard (1.33 MB)` | 1.33MB (-75.0%) | 45.23 | 0.9956 | 1.210 | — | — | 1.429 / 1.336 | 0.367 | — | Standard 1024px Bilinear | PASS (0/0) |
| 1. GRADIENT | `Tex2D 512px + Crisp v2 (341 KB)` | 341KB (-93.7%) | 56.46 | 0.9992 | 1.028 | — | — | 1.235 / 1.201 | 0.419 | — | 512px Crisp v2 + RCAS/MN | PASS (0/0) |
| 1. GRADIENT | `DataTex 128KB (1024)` | **30.0 KB** (-99.5%) | 53.86 | 0.9992 | 0.992 | — | — | 1.020 / 1.026 | 1.062 | 415.1 | YCoCgResidualDataTex | Base=96px RGB888 | L2(1024px)=0%(0) / L1(512px)=0%(0) / L0(Base)=100%(1024) | PASS (0/0) |
| 1. GRADIENT | `DataTex 256KB (2048 L3)` | **53.0 KB** (-99.0%) | 54.26 | 0.9992 | 1.002 | — | — | 0.873 / 0.568 | 0.786 | 606.5 | YCoCgResidualDataTex | Base=128px RGB888 | L2(1024px)=0%(0) / L1(512px)=0%(0) / L0(Base)=100%(1024) | PASS (0/0) |
| 1. GRADIENT | `DataTex 512KB (2048 L3)` | **80.0 KB** (-98.5%) | 54.62 | 0.9992 | 0.997 | — | — | 1.001 / 1.021 | 0.525 | 589.6 | YCoCgResidualDataTex | Base=160px RGB888 | L2(1024px)=0%(0) / L1(512px)=0%(0) / L0(Base)=100%(1024) | PASS (0/0) |
| 2. ANIME | **Original (2048px)** | 5.33 MB | Reference | Reference | 1.000 | Reference | 1.000 | 0.302 / 0.325 | 0.540 | — | Full 2048x2048 | PASS (0/0) |
| 2. ANIME | `Tex2D 1024px Standard (1.33 MB)` | 1.33MB (-75.0%) | 34.21 | 0.9833 | 0.419 | 32.88 | 0.416 | 0.947 / 1.608 | 0.586 | — | Standard 1024px Bilinear | PASS (0/0) |
| 2. ANIME | `Tex2D 512px + Crisp v2 (341 KB)` | 341KB (-93.7%) | 30.77 | 0.9846 | 0.908 | 29.48 | 0.897 | 9.268 / 14.157 | 0.823 | — | 512px Crisp v2 + RCAS/MN | PASS (0/0) |
| 2. ANIME | `DataTex 128KB (1024)` | **61.0 KB** (-98.9%) | 33.75 | 0.9913 | 1.049 | 32.81 | 1.017 | 1.840 / 3.051 | 1.032 | 337.6 | YCoCgResidualDataTex | Base=96px RGB888 | L2(1024px)=14%(139) / L1(512px)=17%(169) / L0(Base)=70%(716) | PASS (0/0) |
| 2. ANIME | `DataTex 256KB (2048 L3)` | **144.0 KB** (-97.4%) | 47.41 | 0.9982 | 1.174 | 36.72 | 1.587 | 0.365 / 0.402 | 0.835 | 769.1 | YCoCgResidualDataTex | Base=128px RGB888 | L3(2048px)=13%(138) / L2(1024px)=0%(0) / L1(512px)=6%(63) / L0(Base)=80%(823) | PASS (0/0) |
| 2. ANIME | `DataTex 512KB (2048 L3)` | **171.0 KB** (-96.9%) | 47.21 | 0.9973 | 1.260 | 36.89 | 1.548 | 0.439 / 0.447 | 0.943 | 800.7 | YCoCgResidualDataTex | Base=160px RGB888 | L3(2048px)=13%(138) / L2(1024px)=0%(0) / L1(512px)=5%(48) / L0(Base)=82%(838) | PASS (0/0) |
| 3. LOGO | **Original (2048px)** | 5.33 MB | Reference | Reference | 1.000 | Reference | 1.000 | 0.394 / 0.430 | 0.507 | — | Full 2048x2048 | PASS (0/0) |
| 3. LOGO | `Tex2D 1024px Standard (1.33 MB)` | 1.33MB (-75.0%) | 32.62 | 0.9933 | 0.266 | 31.43 | 0.459 | 0.846 / 0.413 | 0.540 | — | Standard 1024px Bilinear | PASS (0/0) |
| 3. LOGO | `Tex2D 512px + Crisp v2 (341 KB)` | 341KB (-93.7%) | 28.48 | 0.9852 | 0.743 | 25.38 | 0.975 | 5.825 / 0.884 | 0.860 | — | 512px Crisp v2 + RCAS/MN | PASS (0/0) |
| 3. LOGO | `DataTex 128KB (1024)` | **31.0 KB** (-99.4%) | 31.23 | 0.9923 | 0.790 | 34.04 | 1.030 | 2.405 / 0.735 | 0.961 | 358.4 | AdaptiveVqBc1DataTex | L2(1024px)=41%(424) / L1(512px)=0%(0) / L0(Solid)=59%(600) | PASS (0/0) |
| 3. LOGO | `DataTex 256KB (2048 L3)` | **111.0 KB** (-98.0%) | 41.70 | 0.9983 | 1.043 | 41.14 | 1.094 | 0.459 / 0.567 | 2.639 | 1178.5 | AdaptiveVqBc1DataTex | L3(2048px)=41%(424) / L2(1024px)=0%(0) / L1(512px)=0%(0) / L0(Solid)=59%(600) | PASS (0/0) |
| 3. LOGO | `DataTex 512KB (2048 L3)` | **111.0 KB** (-98.0%) | 41.70 | 0.9983 | 1.043 | 41.14 | 1.094 | 0.459 / 0.567 | 2.622 | 1176.0 | AdaptiveVqBc1DataTex | L3(2048px)=41%(424) / L2(1024px)=0%(0) / L1(512px)=0%(0) / L0(Solid)=59%(600) | PASS (0/0) |
| 4. PLAID | **Original (2048px)** | 5.33 MB | Reference | Reference | 1.000 | Reference | 1.000 | 0.930 / 0.913 | 0.391 | — | Full 2048x2048 | PASS (0/0) |
| 4. PLAID | `Tex2D 1024px Standard (1.33 MB)` | 1.33MB (-75.0%) | 25.65 | 0.9019 | 0.292 | 28.26 | 0.375 | 0.906 / 0.928 | 0.378 | — | Standard 1024px Bilinear | PASS (0/0) |
| 4. PLAID | `Tex2D 512px + Crisp v2 (341 KB)` | 341KB (-93.7%) | 22.90 | 0.8702 | 0.743 | 25.39 | 0.901 | 3.724 / 2.750 | 0.844 | — | 512px Crisp v2 + RCAS/MN | PASS (0/0) |
| 4. PLAID | `DataTex 128KB (1024)` | **105.0 KB** (-98.1%) | 26.14 | 0.9468 | 0.733 | 28.82 | 0.815 | 1.967 / 1.913 | 1.060 | 991.1 | AdaptiveVqBc1DataTex | L2(1024px)=100%(1024) / L1(512px)=0%(0) / L0(Solid)=0%(0) | PASS (0/0) |
| 4. PLAID | `DataTex 256KB (2048 L3)` | **257.0 KB** (-95.3%) | 30.85 | 0.9799 | 0.909 | 31.14 | 1.159 | 1.323 / 1.259 | 0.922 | 2720.5 | AdaptiveVqBc1DataTex | L3(2048px)=46%(469) / L2(1024px)=50%(516) / L1(512px)=4%(39) / L0(Solid)=0%(0) | PASS (0/0) |
| 4. PLAID | `DataTex 512KB (2048 L3)` | **429.0 KB** (-92.1%) | 39.55 | 0.9980 | 1.018 | 32.99 | 1.325 | 1.039 / 1.006 | 0.908 | 4378.0 | AdaptiveVqBc1DataTex | L3(2048px)=100%(1024) / L2(1024px)=0%(0) / L1(512px)=0%(0) / L0(Solid)=0%(0) | PASS (0/0) |
| 5. HAIR | **Original (2048px)** | 5.33 MB | Reference | Reference | 1.000 | Reference | 1.000 | 1.081 / 0.958 | 0.365 | — | Full 2048x2048 | PASS (0/0) |
| 5. HAIR | `Tex2D 1024px Standard (1.33 MB)` | 1.33MB (-75.0%) | 29.51 | 0.9658 | 0.358 | 31.46 | 0.628 | 0.968 / 0.930 | 0.384 | — | Standard 1024px Bilinear | PASS (0/0) |
| 5. HAIR | `Tex2D 512px + Crisp v2 (341 KB)` | 341KB (-93.7%) | 27.66 | 0.9526 | 0.749 | 27.28 | 1.093 | 2.686 / 2.044 | 0.684 | — | 512px Crisp v2 + RCAS/MN | PASS (0/0) |
| 5. HAIR | `DataTex 128KB (1024)` | **105.0 KB** (-98.1%) | 30.44 | 0.9720 | 0.698 | 30.72 | 1.084 | 1.784 / 1.647 | 1.301 | 901.8 | AdaptiveVqBc1DataTex | L2(1024px)=100%(1023) / L1(512px)=0%(0) / L0(Solid)=0%(1) | PASS (0/0) |
| 5. HAIR | `DataTex 256KB (2048 L3)` | **257.0 KB** (-95.3%) | 38.61 | 0.9912 | 1.028 | 32.14 | 1.190 | 1.332 / 1.203 | 0.827 | 2925.4 | AdaptiveVqBc1DataTex | L3(2048px)=52%(528) / L2(1024px)=22%(222) / L1(512px)=27%(273) / L0(Solid)=0%(1) | PASS (0/0) |
| 5. HAIR | `DataTex 512KB (2048 L3)` | **413.0 KB** (-92.4%) | 44.26 | 0.9938 | 1.099 | 32.60 | 1.230 | 1.415 / 1.222 | 0.863 | 4431.2 | AdaptiveVqBc1DataTex | L3(2048px)=95%(972) / L2(1024px)=5%(50) / L1(512px)=0%(1) / L0(Solid)=0%(1) | PASS (0/0) |
