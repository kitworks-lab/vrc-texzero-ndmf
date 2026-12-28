# TexZero NDMF Phase 14 Procedural GPU Benchmark Report (1024x1024 1:1 Native Basis)

- Unity Version: `2022.3.22f1` | Color Space: `Linear` | GPU: `NVIDIA GeForce RTX 3090 Ti`
- Native Evaluation Basis: **`1024x1024` (1:1 GPU Render & 1:1 PSNR/SSIM/Sharpness/Blockiness)** | Reference VRAM: **`1365 KB` (1.33 MB, BC7 w/ MipMaps)**
- Patterns: `1. GRADIENT`, `2. ANIME`, `3. LOGO`, `4. PLAID`, `5. HAIR` (+ 4x GPU Zoom on `ANIME`, `LOGO`, `PLAID`, `HAIR`)
- Comparison Sheet: `docs/benchmarks/comparison_sheet_phase14_gpu.png`

## 1. Shared DataTex Fixed Shader Compilation Status (Zero Per-Material `.shader` Generation)
| Shader | Errors | Warnings |
| :--- | ---: | ---: |
| `TexZero/lilToonDataTex` | 0 | 0 |
| `TexZero/lilToonDataTexOutline` | 0 | 0 |
| `TexZero/lilToonDataTexCutout` | 0 | 0 |
| `TexZero/lilToonDataTexCutoutOutline` | 0 | 0 |
| `TexZero/lilToonDataTexTransparent` | 0 | 0 |
| `TexZero/lilToonDataTexTransparentOutline` | 0 | 0 |

## 2. 1024x1024 1:1 Native GPU Evaluation (`Baked 60KB` vs `DataTex 60KB / 128KB / 256KB`)
| Pattern | Mode | GPU VRAM (KB) | 1024px PSNR (dB) | 1024px SSIM | Sharpness | 4x Zoom PSNR (dB) | 4x Zoom Sharpness | Blockiness (R4 / R8) | Avg GPU (ms) | C# Encode (ms) | Notes / Routing | Compile |
| :--- | :--- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | :--- | :--- |
| 1. GRADIENT | **Original (1024px)** | 1365 KB | Reference | Reference | 1.000 | Reference | 1.000 | 0.993 / 0.987 | 0.330 | — | Full 1024x1024 | PASS (0/0) |
| 1. GRADIENT | `Tex2D 512 + Crisp v2 (341 KB, 0-bake)` | 341 KB (-75.0%) | 56.98 | 0.9993 | 1.016 | — | — | 1.261 / 1.209 | 0.267 | — | 512px Crisp v2 + RCAS/MN | PASS (0/0) |
| 1. GRADIENT | `ZeroTex AutoHybrid Baked 60KB (0 KB, Pre-Bake)` | **0.0 KB** (-100.0%) | 53.83 | 0.9989 | 0.986 | — | — | 1.030 / 1.019 | 0.230 | 1086.0 | YCoCgResidual1024 | Base=80px RGB888 | L2(1024px)=0%(3) / L1(512px)=1%(12) / L0(Base)=99%(1009) | PASS (0/0) |
| 1. GRADIENT | `DataTex AutoHybrid 60KB (0-Diff, 0-bake)` | **23.0 KB** (-98.3%) | 53.83 | 0.9989 | 0.986 | — | — | 1.030 / 1.019 | 0.348 | 370.6 | YCoCgResidualDataTex | Base=80px RGB888 | L2(1024px)=0%(3) / L1(512px)=1%(12) / L0(Base)=99%(1009) | PASS (0/0) |
| 1. GRADIENT | `DataTex AutoHybrid 128KB (Unlocked, 0-bake)` | **30.0 KB** (-97.8%) | 53.92 | 0.9989 | 0.989 | — | — | 1.018 / 0.920 | 0.317 | 348.4 | YCoCgResidualDataTex | Base=96px RGB888 | L2(1024px)=0%(0) / L1(512px)=0%(0) / L0(Base)=100%(1024) | PASS (0/0) |
| 1. GRADIENT | `DataTex AutoHybrid 256KB (Unlocked, 0-bake)` | **51.0 KB** (-96.3%) | 54.28 | 0.9989 | 1.006 | — | — | 0.560 / 0.762 | 0.258 | 623.4 | YCoCgResidualDataTex | Base=128px RGB888 | L2(1024px)=0%(0) / L1(512px)=0%(0) / L0(Base)=100%(1024) | PASS (0/0) |
| 2. ANIME | **Original (1024px)** | 1365 KB | Reference | Reference | 1.000 | Reference | 1.000 | 1.371 / 2.628 | 0.204 | — | Full 1024x1024 | PASS (0/0) |
| 2. ANIME | `Tex2D 512 + Crisp v2 (341 KB, 0-bake)` | 341 KB (-75.0%) | 32.31 | 0.9905 | 0.903 | 33.16 | 0.764 | 3.608 / 6.643 | 0.229 | — | 512px Crisp v2 + RCAS/MN | PASS (0/0) |
| 2. ANIME | `ZeroTex AutoHybrid Baked 60KB (0 KB, Pre-Bake)` | **0.0 KB** (-100.0%) | 45.79 | 0.9936 | 1.254 | 38.67 | 1.540 | 1.268 / 2.105 | 0.372 | 2278.1 | YCoCgResidual1024 | Base=80px RGB888 | L2(1024px)=14%(140) / L1(512px)=17%(176) / L0(Base)=69%(708) | PASS (0/0) |
| 2. ANIME | `DataTex AutoHybrid 60KB (0-Diff, 0-bake)` | **49.0 KB** (-96.4%) | 45.79 | 0.9936 | 1.254 | 38.67 | 1.540 | 1.268 / 2.105 | 0.417 | 1698.3 | YCoCgResidualDataTex | Base=80px RGB888 | L2(1024px)=14%(140) / L1(512px)=17%(176) / L0(Base)=69%(708) | PASS (0/0) |
| 2. ANIME | `DataTex AutoHybrid 128KB (Unlocked, 0-bake)` | **61.0 KB** (-95.5%) | 46.58 | 0.9951 | 1.232 | 38.86 | 1.475 | 1.236 / 2.105 | 0.454 | 2802.3 | YCoCgResidualDataTex | Base=96px RGB888 | L2(1024px)=14%(140) / L1(512px)=17%(174) / L0(Base)=69%(710) | PASS (0/0) |
| 2. ANIME | `DataTex AutoHybrid 256KB (Unlocked, 0-bake)` | **79.0 KB** (-94.2%) | 46.52 | 0.9954 | 1.151 | 39.41 | 1.399 | 1.281 / 2.145 | 0.423 | 2448.6 | YCoCgResidualDataTex | Base=128px RGB888 | L2(1024px)=14%(139) / L1(512px)=10%(105) / L0(Base)=76%(780) | PASS (0/0) |
| 3. LOGO | **Original (1024px)** | 1365 KB | Reference | Reference | 1.000 | Reference | 1.000 | 0.392 / 0.428 | 0.207 | — | Full 1024x1024 | PASS (0/0) |
| 3. LOGO | `Tex2D 512 + Crisp v2 (341 KB, 0-bake)` | 341 KB (-75.0%) | 28.65 | 0.9879 | 0.781 | 29.95 | 0.747 | 2.070 / 0.802 | 0.216 | — | 512px Crisp v2 + RCAS/MN | PASS (0/0) |
| 3. LOGO | `ZeroTex AutoHybrid Baked 60KB (0 KB, Pre-Bake)` | **0.0 KB** (-100.0%) | 41.74 | 0.9982 | 1.040 | 37.98 | 0.918 | 0.466 / 0.587 | 0.297 | 1175.1 | AdaptiveVqBc1_1024 | L2(1024px)=41%(424) / L1(512px)=0%(0) / L0(Solid)=59%(600) | PASS (0/0) |
| 3. LOGO | `DataTex AutoHybrid 60KB (0-Diff, 0-bake)` | **31.0 KB** (-97.7%) | 41.74 | 0.9982 | 1.040 | 37.98 | 0.918 | 0.466 / 0.586 | 0.337 | 695.1 | AdaptiveVqBc1DataTex | L2(1024px)=41%(424) / L1(512px)=0%(0) / L0(Solid)=59%(600) | PASS (0/0) |
| 3. LOGO | `DataTex AutoHybrid 128KB (Unlocked, 0-bake)` | **31.0 KB** (-97.7%) | 41.74 | 0.9982 | 1.040 | 37.98 | 0.918 | 0.466 / 0.586 | 0.261 | 707.2 | AdaptiveVqBc1DataTex | L2(1024px)=41%(424) / L1(512px)=0%(0) / L0(Solid)=59%(600) | PASS (0/0) |
| 3. LOGO | `DataTex AutoHybrid 256KB (Unlocked, 0-bake)` | **31.0 KB** (-97.7%) | 41.74 | 0.9982 | 1.040 | 37.98 | 0.918 | 0.466 / 0.586 | 0.328 | 696.1 | AdaptiveVqBc1DataTex | L2(1024px)=41%(424) / L1(512px)=0%(0) / L0(Solid)=59%(600) | PASS (0/0) |
| 4. PLAID | **Original (1024px)** | 1365 KB | Reference | Reference | 1.000 | Reference | 1.000 | 1.032 / 1.046 | 0.181 | — | Full 1024x1024 | PASS (0/0) |
| 4. PLAID | `Tex2D 512 + Crisp v2 (341 KB, 0-bake)` | 341 KB (-75.0%) | 24.01 | 0.9249 | 0.725 | 28.28 | 1.173 | 2.028 / 1.832 | 0.198 | — | 512px Crisp v2 + RCAS/MN | PASS (0/0) |
| 4. PLAID | `ZeroTex AutoHybrid Baked 60KB (0 KB, Pre-Bake)` | **0.0 KB** (-100.0%) | 27.67 | 0.9604 | 0.943 | 26.69 | 1.542 | 1.533 / 1.573 | 0.457 | 2105.5 | AdaptiveVqBc1_1024 | L2(1024px)=48%(496) / L1(512px)=52%(528) / L0(Solid)=0%(0) | PASS (0/0) |
| 4. PLAID | `DataTex AutoHybrid 60KB (0-Diff, 0-bake)` | **61.0 KB** (-95.5%) | 27.67 | 0.9604 | 0.943 | 26.69 | 1.542 | 1.533 / 1.573 | 0.560 | 1651.0 | AdaptiveVqBc1DataTex | L2(1024px)=48%(496) / L1(512px)=52%(528) / L0(Solid)=0%(0) | PASS (0/0) |
| 4. PLAID | `DataTex AutoHybrid 128KB (Unlocked, 0-bake)` | **105.0 KB** (-92.3%) | 36.01 | 0.9960 | 1.030 | 27.14 | 1.715 | 1.231 / 1.207 | 0.507 | 2604.6 | AdaptiveVqBc1DataTex | L2(1024px)=100%(1024) / L1(512px)=0%(0) / L0(Solid)=0%(0) | PASS (0/0) |
| 4. PLAID | `DataTex AutoHybrid 256KB (Unlocked, 0-bake)` | **117.0 KB** (-91.4%) | 36.76 | 0.9976 | 1.016 | 27.26 | 1.709 | 1.180 / 1.167 | 0.574 | 3163.0 | AdaptiveVqBc1DataTex | L2(1024px)=100%(1024) / L1(512px)=0%(0) / L0(Solid)=0%(0) | PASS (0/0) |
| 5. HAIR | **Original (1024px)** | 1365 KB | Reference | Reference | 1.000 | Reference | 1.000 | 0.950 / 0.956 | 0.166 | — | Full 1024x1024 | PASS (0/0) |
| 5. HAIR | `Tex2D 512 + Crisp v2 (341 KB, 0-bake)` | 341 KB (-75.0%) | 27.92 | 0.9661 | 0.688 | 28.74 | 1.022 | 1.674 / 1.489 | 0.178 | — | 512px Crisp v2 + RCAS/MN | PASS (0/0) |
| 5. HAIR | `ZeroTex AutoHybrid Baked 60KB (0 KB, Pre-Bake)` | **0.0 KB** (-100.0%) | 34.72 | 0.9796 | 1.027 | 30.17 | 1.159 | 1.270 / 1.309 | 0.442 | 2080.0 | AdaptiveVqBc1_1024 | L2(1024px)=48%(496) / L1(512px)=51%(527) / L0(Solid)=0%(1) | PASS (0/0) |
| 5. HAIR | `DataTex AutoHybrid 60KB (0-Diff, 0-bake)` | **61.0 KB** (-95.5%) | 34.72 | 0.9796 | 1.027 | 30.17 | 1.159 | 1.270 / 1.309 | 0.494 | 1628.8 | AdaptiveVqBc1DataTex | L2(1024px)=48%(496) / L1(512px)=51%(527) / L0(Solid)=0%(1) | PASS (0/0) |
| 5. HAIR | `DataTex AutoHybrid 128KB (Unlocked, 0-bake)` | **105.0 KB** (-92.3%) | 43.13 | 0.9933 | 1.098 | 30.31 | 1.171 | 1.199 / 1.164 | 0.574 | 2792.6 | AdaptiveVqBc1DataTex | L2(1024px)=100%(1023) / L1(512px)=0%(0) / L0(Solid)=0%(1) | PASS (0/0) |
| 5. HAIR | `DataTex AutoHybrid 256KB (Unlocked, 0-bake)` | **117.0 KB** (-91.4%) | 43.47 | 0.9940 | 1.096 | 30.34 | 1.171 | 1.157 / 1.130 | 0.541 | 2944.5 | AdaptiveVqBc1DataTex | L2(1024px)=100%(1023) / L1(512px)=0%(0) / L0(Solid)=0%(1) | PASS (0/0) |

## 3. Strict 60 KB GPU 0-Diff Parity (`ZeroTex Baked 60KB` vs `DataTex 60KB`)
| Pattern | 1024px Direct Parity PSNR | 1024px MaxAbsError | 4x Zoom Direct Parity |
| :--- | ---: | ---: | :--- |
| 1. GRADIENT | **99.99 dB** | **`0.000000`** | — |
| 2. ANIME | **99.99 dB** | **`0.000000`** | 99.99 dB / MaxErr 0.000000 |
| 3. LOGO | **95.33 dB** | **`0.003922`** | 99.99 dB / MaxErr 0.000000 |
| 4. PLAID | **99.99 dB** | **`0.000000`** | 99.99 dB / MaxErr 0.000000 |
| 5. HAIR | **99.99 dB** | **`0.000000`** | 99.99 dB / MaxErr 0.000000 |

## 4. Visual Inspection Notes (`docs/benchmarks/comparison_sheet_phase14_gpu.png`)
- **Strict 60 KB Parity (`BAKED 60KB` vs `DTEX 60KB`)**: Visually 100% indistinguishable across all 9 rows (`1. GRADIENT` through `HAIR 4X`). Direct GPU pixel-by-pixel diff is literally `0.000000` (`99.99 dB`) on `GRADIENT`, `ANIME`, `PLAID`, `HAIR`, and all four `4x Zoom` crops (and `95.33 dB / 1 LSB = 0.003922` on a few diagonal boundary pixels of full-frame `LOGO`).
- **60 KB Ceiling Unlock (`DTEX 128KB` & `DTEX 256KB`) vs `Tex2D 512 + Crisp v2 (341 KB)`**:
  - **`1. GRADIENT`**: Smooth, banding-free from `23 KB` (`53.83 dB`) to `51 KB` (`54.28 dB`, `Base=128px`, `R4=0.560`).
  - **`2. ANIME` / `ANIME 4X`**: `DTEX 128KB` (`61 KB`, `46.58 dB`) and `DTEX 256KB` (`79 KB`, `4x Zoom 39.41 dB`) render razor-sharp ribbon/button borders and clean pleated fabric shading — visibly crisper than `T2D 512 V2` (`341 KB`, `32.31 dB` / `33.16 dB 4x`) at **4.3–5.6× less VRAM**.
  - **`3. LOGO` / `LOGO 4X`**: Already saturates at `31 KB` (`41.74 dB`, `SSIM 0.9982`, `+13.1 dB` over `T2D 512 V2`), keeping razor-sharp cyan diamond and yellow `T` edges.
  - **`4. PLAID` / `PLAID 4X`**: Unlocking `L2 (1024px)` from `48%` (`61 KB`, `27.67 dB`) to `100%` (`105 KB`, `36.01 dB`; `117 KB`, `36.76 dB`, `SSIM 0.9976`) removes all `L1 (512px)` soft patches across the plaid grid — achieving **`+9.09 dB` over `60KB`** and **`+12.75 dB` over `T2D 512 V2` (`24.01 dB` at `341 KB`)** at **2.9× less VRAM**.
  - **`5. HAIR` / `HAIR 4X`**: Unlocking to `100% L2` leaps from `34.72 dB` (`61 KB`) to `43.13 dB` (`105 KB`) and **`43.47 dB` (`117 KB`, `SSIM 0.9940`, `+15.55 dB` over `T2D 512 V2`)**. Individual hair highlights, the thin dark diagonal eyelash, and smooth cheek blush show zero banding or ringing.
- **GPU Frame Cost (`TEX L1 Load()` vs `static const icb`)**: On full-screen 1024×1024 quads on RTX 3090 Ti, `DataTex` adds only `+0.04` to `+0.12 ms` over `Baked 60KB` (`0.42–0.57 ms` vs `0.37–0.46 ms`).


