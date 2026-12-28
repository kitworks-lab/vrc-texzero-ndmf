# TexZero NDMF Phase 12 Procedural GPU Benchmark Report (1024x1024 1:1 Native Basis)

- Unity Version: `2022.3.22f1` | Color Space: `Linear` | GPU: `NVIDIA GeForce RTX 3090 Ti`
- Native Evaluation Basis: **`1024x1024` (1:1 GPU Render & 1:1 PSNR/SSIM/Sharpness/Blockiness)** | Reference VRAM: **`1365 KB` (1.33 MB, BC7 w/ MipMaps)**
- Patterns: `1. GRADIENT`, `2. ANIME`, `3. LOGO`, `4. PLAID`, `5. HAIR` (+ 4x GPU Zoom on `ANIME`, `LOGO`, `PLAID`, `HAIR`)
- Comparison Sheet: `docs/benchmarks/comparison_sheet_phase12_gpu.png`

## 1. Fixed lilCustomShader Compilation Status (Including Phase 12 Tex2DCrispEdge + RCAS/MN/PD)
| Shader | Errors | Warnings |
| :--- | ---: | ---: |
| `TexZero/lilToon` | 0 | 0 |
| `TexZero/lilToonOutline` | 0 | 0 |
| `TexZero/lilToonCutout` | 0 | 0 |
| `TexZero/lilToonCutoutOutline` | 0 | 0 |
| `TexZero/lilToonTransparent` | 0 | 0 |
| `TexZero/lilToonTransparentOutline` | 0 | 0 |

## 2. 1024x1024 1:1 Native GPU Evaluation (Phase 12 YCoCgRes Adaptive/FastFXC, Tex2D Crisp v2 + RCAS/MN & ZeroTex Fast Paths)
| Pattern | Mode | VRAM (KB) | Blob (KB) | 1024px PSNR (dB) | 1024px SSIM | Sharpness Ratio | 4x Zoom PSNR (dB) | 4x Zoom Sharpness | Blockiness (R4 / R8) | Avg GPU (ms) | C# Bake (ms) | Notes | Compile |
| :--- | :--- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | :--- | :--- |
| 1. GRADIENT | **Original (1024px)** | 1365 KB | 0.0 KB | Reference | Reference | 1.000 | Reference | 1.000 | 0.993 / 0.987 | 0.454 | — | Full 1024x1024 | PASS (0/0) |
| 1. GRADIENT | `Tex2D 512px + Crisp v2 Base (341 KB, 0-bake)` | 341 KB | 0.0 KB | 56.62 | 0.9992 | 1.021 | — | — | 1.245 / 1.196 | 0.332 | — | 0-Bake v2 (512px, RCAS=0.00, MN=0.00) | PASS (0/0) |
| 1. GRADIENT | `Tex2D 512px + Crisp v2 + RCAS/MN (341 KB, 0-bake)` | 341 KB | 0.0 KB | 56.98 | 0.9993 | 1.016 | — | — | 1.261 / 1.209 | 0.266 | — | 0-Bake v2 (512px, RCAS=0.45, MN=0.30) | PASS (0/0) |
| 1. GRADIENT | `Tex2D 256px + Crisp v2 Base (85 KB, 0-bake)` | 85 KB | 0.0 KB | 54.14 | 0.9985 | 1.012 | — | — | 1.200 / 1.160 | 0.223 | — | 0-Bake v2 (256px, RCAS=0.00, MN=0.00) | PASS (0/0) |
| 1. GRADIENT | `Tex2D 256px + Crisp v2 + RCAS/MN (85 KB, 0-bake)` | 85 KB | 0.0 KB | 54.42 | 0.9986 | 1.015 | — | — | 1.210 / 1.168 | 0.259 | — | 0-Bake v2 (256px, RCAS=0.45, MN=0.30) | PASS (0/0) |
| 1. GRADIENT | `Phase 11 YCoCgRes1024 Legacy + UQ + Crisp v2 (0 KB)` | **0 KB** (-100%) | 22.0 KB | 53.83 | 0.9989 | 0.986 | — | — | 1.030 / 1.019 | 0.339 | 721.2 | Base=80px RGB888 | L2(1024px)=0%(1) / L1(512px)=1%(6) / L0(Base)=99%(1017) | PASS (0/0) |
| 1. GRADIENT | `Phase 12 YCoCgRes1024 FastFXC + Adaptive + UQ + Crisp v2 (0 KB)` | **0 KB** (-100%) | 22.0 KB | 53.83 | 0.9989 | 0.986 | — | — | 1.030 / 1.019 | 0.235 | 609.1 | Base=80px RGB888 | L2(1024px)=0%(1) / L1(512px)=1%(6) / L0(Base)=99%(1017) | PASS (0/0) |
| 1. GRADIENT | `Phase 12 ZeroTex AVQ FastFXC + UQ + Crisp v2 (0 KB)` | **0 KB** (-100%) | 60.0 KB | 39.38 | 0.9939 | 0.904 | — | — | 4.354 / 4.147 | 0.767 | 1721.8 | L2(1024px)=50%(517) / L1(512px)=43%(444) / L0(Solid)=6%(63) | PASS (0/0) |
| 1. GRADIENT | `Phase 12 ZeroTex AdaptiveDct1024 FastFXC + UQ + Crisp v2 (0 KB)` | **0 KB** (-100%) | 60.0 KB | 43.89 | 0.9988 | 1.275 | — | — | 2.092 / 3.854 | 0.381 | 736.4 | L3(1024px)=27%(277) / L2(512px)=67%(684) / L1(256px)=0%(0) / L0=6% | PASS (0/0) |
| 1. GRADIENT | `Phase 12 ZeroTex EdgeSplitSmooth FastFXC + Crisp v2 (0 KB)` | **0 KB** (-100%) | 20.8 KB | 54.00 | 0.9989 | 0.986 | — | — | 1.073 / 1.075 | 0.226 | 477.0 | Base=80px RGB888, EdgeTiles=0/1024 (0 segs), SmoothOnly=1024 | PASS (0/0) |
| 2. ANIME | **Original (1024px)** | 1365 KB | 0.0 KB | Reference | Reference | 1.000 | Reference | 1.000 | 1.371 / 2.628 | 0.231 | — | Full 1024x1024 | PASS (0/0) |
| 2. ANIME | `Tex2D 512px + Crisp v2 Base (341 KB, 0-bake)` | 341 KB | 0.0 KB | 32.36 | 0.9895 | 0.887 | 33.22 | 0.745 | 3.466 / 6.408 | 0.257 | — | 0-Bake v2 (512px, RCAS=0.00, MN=0.00) | PASS (0/0) |
| 2. ANIME | `Tex2D 512px + Crisp v2 + RCAS/MN (341 KB, 0-bake)` | 341 KB | 0.0 KB | 32.31 | 0.9905 | 0.903 | 33.16 | 0.764 | 3.608 / 6.643 | 0.223 | — | 0-Bake v2 (512px, RCAS=0.45, MN=0.30) | PASS (0/0) |
| 2. ANIME | `Tex2D 256px + Crisp v2 Base (85 KB, 0-bake)` | 85 KB | 0.0 KB | 29.40 | 0.9761 | 0.906 | 29.01 | 0.868 | 9.714 / 14.800 | 0.216 | — | 0-Bake v2 (256px, RCAS=0.00, MN=0.00) | PASS (0/0) |
| 2. ANIME | `Tex2D 256px + Crisp v2 + RCAS/MN (85 KB, 0-bake)` | 85 KB | 0.0 KB | 29.38 | 0.9769 | 0.913 | 28.96 | 0.873 | 10.016 / 15.137 | 0.227 | — | 0-Bake v2 (256px, RCAS=0.45, MN=0.30) | PASS (0/0) |
| 2. ANIME | `Phase 11 YCoCgRes1024 Legacy + UQ + Crisp v2 (0 KB)` | **0 KB** (-100%) | 43.7 KB | 39.60 | 0.9909 | 1.254 | 37.95 | 1.571 | 1.286 / 2.066 | 0.509 | 1360.8 | Base=80px RGB888 | L2(1024px)=13%(136) / L1(512px)=16%(167) / L0(Base)=70%(721) | PASS (0/0) |
| 2. ANIME | `Phase 12 YCoCgRes1024 FastFXC + Adaptive + UQ + Crisp v2 (0 KB)` | **0 KB** (-100%) | 47.3 KB | 39.76 | 0.9918 | 1.233 | 38.66 | 1.537 | 1.279 / 2.103 | 0.629 | 1895.4 | Base=80px RGB888 | L2(1024px)=13%(136) / L1(512px)=16%(167) / L0(Base)=70%(721) | PASS (0/0) |
| 2. ANIME | `Phase 12 ZeroTex AVQ FastFXC + UQ + Crisp v2 (0 KB)` | **0 KB** (-100%) | 60.0 KB | 33.63 | 0.9953 | 1.098 | 38.00 | 1.220 | 1.745 / 2.961 | 0.689 | 1790.6 | L2(1024px)=51%(522) / L1(512px)=41%(423) / L0(Solid)=8%(79) | PASS (0/0) |
| 2. ANIME | `Phase 12 ZeroTex AdaptiveDct1024 FastFXC + UQ + Crisp v2 (0 KB)` | **0 KB** (-100%) | 60.0 KB | 30.02 | 0.9902 | 0.820 | 29.90 | 0.699 | 3.030 / 5.681 | 0.556 | 784.5 | L3(1024px)=29%(299) / L2(512px)=57%(579) / L1(256px)=7%(67) / L0=8% | PASS (0/0) |
| 2. ANIME | `Phase 12 ZeroTex EdgeSplitSmooth FastFXC + Crisp v2 (0 KB)` | **0 KB** (-100%) | 23.1 KB | 32.21 | 0.9530 | 1.141 | 30.14 | 1.143 | 1.075 / 1.599 | 0.312 | 463.3 | Base=80px RGB888, EdgeTiles=147/1024 (299 segs), SmoothOnly=877 | PASS (0/0) |
| 3. LOGO | **Original (1024px)** | 1365 KB | 0.0 KB | Reference | Reference | 1.000 | Reference | 1.000 | 0.392 / 0.428 | 0.297 | — | Full 1024x1024 | PASS (0/0) |
| 3. LOGO | `Tex2D 512px + Crisp v2 Base (341 KB, 0-bake)` | 341 KB | 0.0 KB | 28.71 | 0.9875 | 0.754 | 29.98 | 0.735 | 1.962 / 0.761 | 0.253 | — | 0-Bake v2 (512px, RCAS=0.00, MN=0.00) | PASS (0/0) |
| 3. LOGO | `Tex2D 512px + Crisp v2 + RCAS/MN (341 KB, 0-bake)` | 341 KB | 0.0 KB | 28.65 | 0.9879 | 0.781 | 29.95 | 0.747 | 2.070 / 0.802 | 0.248 | — | 0-Bake v2 (512px, RCAS=0.45, MN=0.30) | PASS (0/0) |
| 3. LOGO | `Tex2D 256px + Crisp v2 Base (85 KB, 0-bake)` | 85 KB | 0.0 KB | 25.60 | 0.9694 | 0.755 | 24.54 | 0.862 | 5.885 / 1.095 | 0.242 | — | 0-Bake v2 (256px, RCAS=0.00, MN=0.00) | PASS (0/0) |
| 3. LOGO | `Tex2D 256px + Crisp v2 + RCAS/MN (85 KB, 0-bake)` | 85 KB | 0.0 KB | 25.57 | 0.9701 | 0.768 | 24.51 | 0.873 | 6.183 / 1.134 | 0.254 | — | 0-Bake v2 (256px, RCAS=0.45, MN=0.30) | PASS (0/0) |
| 3. LOGO | `Phase 11 YCoCgRes1024 Legacy + UQ + Crisp v2 (0 KB)` | **0 KB** (-100%) | 60.0 KB | 40.13 | 0.9828 | 1.269 | 35.61 | 1.212 | 0.646 / 0.673 | 0.552 | 2103.3 | Base=80px RGB888 | L2(1024px)=26%(267) / L1(512px)=24%(249) / L0(Base)=50%(508) | PASS (0/0) |
| 3. LOGO | `Phase 12 YCoCgRes1024 FastFXC + Adaptive + UQ + Crisp v2 (0 KB)` | **0 KB** (-100%) | 60.0 KB | 40.12 | 0.9832 | 1.254 | 35.70 | 1.159 | 0.647 / 0.680 | 0.776 | 1918.6 | Base=80px RGB888 | L2(1024px)=26%(267) / L1(512px)=24%(249) / L0(Base)=50%(508) | PASS (0/0) |
| 3. LOGO | `Phase 12 ZeroTex AVQ FastFXC + UQ + Crisp v2 (0 KB)` | **0 KB** (-100%) | 30.7 KB | 41.74 | 0.9982 | 1.040 | 37.98 | 0.918 | 0.466 / 0.587 | 0.432 | 1160.7 | L2(1024px)=41%(424) / L1(512px)=0%(0) / L0(Solid)=59%(600) | PASS (0/0) |
| 3. LOGO | `Phase 12 ZeroTex AdaptiveDct1024 FastFXC + UQ + Crisp v2 (0 KB)` | **0 KB** (-100%) | 57.0 KB | 29.11 | 0.9832 | 0.553 | 27.08 | 0.648 | 1.884 / 2.353 | 0.507 | 753.1 | L3(1024px)=41%(424) / L2(512px)=0%(0) / L1(256px)=0%(0) / L0=59% | PASS (0/0) |
| 3. LOGO | `Phase 12 ZeroTex EdgeSplitSmooth FastFXC + Crisp v2 (0 KB)` | **0 KB** (-100%) | 26.8 KB | 29.72 | 0.9082 | 1.081 | 27.96 | 1.229 | 0.601 / 0.652 | 0.269 | 501.7 | Base=80px RGB888, EdgeTiles=458/1024 (767 segs), SmoothOnly=566 | PASS (0/0) |
| 4. PLAID | **Original (1024px)** | 1365 KB | 0.0 KB | Reference | Reference | 1.000 | Reference | 1.000 | 1.032 / 1.046 | 0.295 | — | Full 1024x1024 | PASS (0/0) |
| 4. PLAID | `Tex2D 512px + Crisp v2 Base (341 KB, 0-bake)` | 341 KB | 0.0 KB | 24.06 | 0.9249 | 0.707 | 28.37 | 1.157 | 1.960 / 1.786 | 0.269 | — | 0-Bake v2 (512px, RCAS=0.00, MN=0.00) | PASS (0/0) |
| 4. PLAID | `Tex2D 512px + Crisp v2 + RCAS/MN (341 KB, 0-bake)` | 341 KB | 0.0 KB | 24.01 | 0.9249 | 0.725 | 28.28 | 1.173 | 2.028 / 1.832 | 0.285 | — | 0-Bake v2 (512px, RCAS=0.45, MN=0.30) | PASS (0/0) |
| 4. PLAID | `Tex2D 256px + Crisp v2 Base (85 KB, 0-bake)` | 85 KB | 0.0 KB | 20.12 | 0.8099 | 0.726 | 22.49 | 1.430 | 3.666 / 2.744 | 0.262 | — | 0-Bake v2 (256px, RCAS=0.00, MN=0.00) | PASS (0/0) |
| 4. PLAID | `Tex2D 256px + Crisp v2 + RCAS/MN (85 KB, 0-bake)` | 85 KB | 0.0 KB | 20.09 | 0.8101 | 0.731 | 22.44 | 1.437 | 3.700 / 2.759 | 0.267 | — | 0-Bake v2 (256px, RCAS=0.45, MN=0.30) | PASS (0/0) |
| 4. PLAID | `Phase 11 YCoCgRes1024 Legacy + UQ + Crisp v2 (0 KB)` | **0 KB** (-100%) | 59.9 KB | 22.30 | 0.8193 | 0.855 | 25.05 | 1.478 | 1.810 / 1.870 | 1.058 | 2242.4 | Base=64px RGB888 | L2(1024px)=19%(195) / L1(512px)=75%(766) / L0(Base)=6%(63) | PASS (0/0) |
| 4. PLAID | `Phase 12 YCoCgRes1024 FastFXC + Adaptive + UQ + Crisp v2 (0 KB)` | **0 KB** (-100%) | 60.0 KB | 22.28 | 0.8402 | 0.875 | 25.07 | 1.478 | 1.870 / 1.958 | 0.844 | 2427.6 | Base=48px RGB888 | L2(1024px)=25%(255) / L1(512px)=69%(706) / L0(Base)=6%(63) | PASS (0/0) |
| 4. PLAID | `Phase 12 ZeroTex AVQ FastFXC + UQ + Crisp v2 (0 KB)` | **0 KB** (-100%) | 60.0 KB | 24.16 | 0.9342 | 0.917 | 26.60 | 1.565 | 1.542 / 1.592 | 0.709 | 1862.7 | L2(1024px)=50%(517) / L1(512px)=43%(444) / L0(Solid)=6%(63) | PASS (0/0) |
| 4. PLAID | `Phase 12 ZeroTex AdaptiveDct1024 FastFXC + UQ + Crisp v2 (0 KB)` | **0 KB** (-100%) | 60.0 KB | 17.85 | 0.6396 | 0.470 | 19.94 | 0.727 | 2.446 / 3.380 | 0.592 | 746.7 | L3(1024px)=28%(290) / L2(512px)=60%(619) / L1(256px)=5%(52) / L0=6% | PASS (0/0) |
| 4. PLAID | `Phase 12 ZeroTex EdgeSplitSmooth FastFXC + Crisp v2 (0 KB)` | **0 KB** (-100%) | 60.0 KB | 16.76 | 0.6167 | 0.508 | 17.86 | 1.312 | 1.028 / 1.216 | 0.507 | 595.2 | Base=80px RGB888, EdgeTiles=961/1024 (5020 segs), SmoothOnly=63 | PASS (0/0) |
| 5. HAIR | **Original (1024px)** | 1365 KB | 0.0 KB | Reference | Reference | 1.000 | Reference | 1.000 | 0.950 / 0.956 | 0.280 | — | Full 1024x1024 | PASS (0/0) |
| 5. HAIR | `Tex2D 512px + Crisp v2 Base (341 KB, 0-bake)` | 341 KB | 0.0 KB | 27.96 | 0.9659 | 0.671 | 28.80 | 1.004 | 1.628 / 1.457 | 0.238 | — | 0-Bake v2 (512px, RCAS=0.00, MN=0.00) | PASS (0/0) |
| 5. HAIR | `Tex2D 512px + Crisp v2 + RCAS/MN (341 KB, 0-bake)` | 341 KB | 0.0 KB | 27.92 | 0.9661 | 0.688 | 28.74 | 1.022 | 1.674 / 1.489 | 0.270 | — | 0-Bake v2 (512px, RCAS=0.45, MN=0.30) | PASS (0/0) |
| 5. HAIR | `Tex2D 256px + Crisp v2 Base (85 KB, 0-bake)` | 85 KB | 0.0 KB | 24.18 | 0.9219 | 0.681 | 23.11 | 1.105 | 2.938 / 2.220 | 0.267 | — | 0-Bake v2 (256px, RCAS=0.00, MN=0.00) | PASS (0/0) |
| 5. HAIR | `Tex2D 256px + Crisp v2 + RCAS/MN (85 KB, 0-bake)` | 85 KB | 0.0 KB | 24.15 | 0.9222 | 0.687 | 23.08 | 1.113 | 2.959 / 2.232 | 0.276 | — | 0-Bake v2 (256px, RCAS=0.45, MN=0.30) | PASS (0/0) |
| 5. HAIR | `Phase 11 YCoCgRes1024 Legacy + UQ + Crisp v2 (0 KB)` | **0 KB** (-100%) | 60.0 KB | 27.80 | 0.9370 | 0.900 | 29.74 | 1.284 | 1.357 / 1.369 | 0.814 | 2220.0 | Base=64px RGB888 | L2(1024px)=27%(276) / L1(512px)=43%(443) / L0(Base)=30%(305) | PASS (0/0) |
| 5. HAIR | `Phase 12 YCoCgRes1024 FastFXC + Adaptive + UQ + Crisp v2 (0 KB)` | **0 KB** (-100%) | 60.0 KB | 27.81 | 0.9371 | 0.896 | 29.76 | 1.292 | 1.354 / 1.372 | 0.583 | 2221.5 | Base=64px RGB888 | L2(1024px)=27%(276) / L1(512px)=43%(443) / L0(Base)=30%(305) | PASS (0/0) |
| 5. HAIR | `Phase 12 ZeroTex AVQ FastFXC + UQ + Crisp v2 (0 KB)` | **0 KB** (-100%) | 60.0 KB | 29.57 | 0.9631 | 1.002 | 30.12 | 1.165 | 1.273 / 1.335 | 0.537 | 1863.0 | L2(1024px)=50%(517) / L1(512px)=43%(443) / L0(Solid)=6%(64) | PASS (0/0) |
| 5. HAIR | `Phase 12 ZeroTex AdaptiveDct1024 FastFXC + UQ + Crisp v2 (0 KB)` | **0 KB** (-100%) | 60.0 KB | 23.06 | 0.8702 | 0.517 | 26.68 | 0.790 | 2.153 / 3.143 | 0.603 | 777.7 | L3(1024px)=34%(353) / L2(512px)=30%(304) / L1(256px)=30%(304) / L0=6% | PASS (0/0) |
| 5. HAIR | `Phase 12 ZeroTex EdgeSplitSmooth FastFXC + Crisp v2 (0 KB)` | **0 KB** (-100%) | 49.8 KB | 20.46 | 0.7666 | 0.393 | 21.36 | 0.976 | 0.965 / 1.031 | 0.305 | 504.8 | Base=80px RGB888, EdgeTiles=813/1024 (3715 segs), SmoothOnly=211 | PASS (0/0) |


## 3. Phase 12 A/B Summary Tables (1024x1024 Native & 4x Zoom)

### 3.1 YCoCgResidual: Phase 11 Legacy vs Phase 12 FastFXC + Adaptive Precision
| Pattern | P11 PSNR (dB) | P12 PSNR (dB) | Delta | P11 SSIM -> P12 SSIM | 4x Zoom PSNR (P11 -> P12) | Avg GPU (P11 -> P12) |
| :--- | ---: | ---: | ---: | ---: | ---: | ---: |
| `1. GRADIENT` | 53.83 | 53.83 | +0.00 dB | 0.9989 -> 0.9989 | — | 0.339 -> **0.235 ms** |
| `2. ANIME` | 39.60 | **39.76** | **+0.16 dB** | 0.9909 -> **0.9918** | 37.95 -> **38.66 dB (+0.71 dB)** | 0.509 -> 0.629 ms |
| `3. LOGO` | 40.13 | 40.12 | -0.01 dB | 0.9828 -> **0.9832** | 35.61 -> **35.70 dB (+0.09 dB)** | 0.552 -> 0.776 ms |
| `4. PLAID` | 22.30 | 22.28 | -0.02 dB | 0.8193 -> **0.8402 (+0.0209)** | 25.05 -> **25.07 dB (+0.02 dB)** | 1.058 -> **0.844 ms** |
| `5. HAIR` | 27.80 | **27.81** | +0.01 dB | 0.9370 -> **0.9371** | 29.74 -> **29.76 dB (+0.02 dB)** | 0.814 -> **0.583 ms** |

### 3.2 Standalone Tex2D CrispEdge v2 (0-Bake): Base vs +RCAS 0.45 / MN 0.30
| Pattern | Tex2D 512 Base -> +ENH (PSNR / SSIM) | 512 Sharpness (Base -> +ENH) | Tex2D 256 Base -> +ENH (PSNR / SSIM) | 256 Sharpness (Base -> +ENH) | GPU ms (512 Base -> +ENH) |
| :--- | ---: | ---: | ---: | ---: | ---: |
| `1. GRADIENT` | 56.62 / 0.9992 -> **56.98 / 0.9993** | 1.021 -> 1.016 (skin protected) | 54.14 / 0.9985 -> **54.42 / 0.9986** | 1.012 -> 1.015 | 0.332 -> 0.266 ms |
| `2. ANIME` | 32.36 / 0.9895 -> 32.31 / **0.9905** | 0.887 -> **0.903** | 29.40 / 0.9761 -> 29.38 / **0.9769** | 0.906 -> **0.913** | 0.257 -> 0.223 ms |
| `3. LOGO` | 28.71 / 0.9875 -> 28.65 / **0.9879** | 0.754 -> **0.781** | 25.60 / 0.9694 -> 25.57 / **0.9701** | 0.755 -> **0.768** | 0.253 -> 0.248 ms |
| `4. PLAID` | 24.06 / 0.9249 -> 24.01 / 0.9249 | 0.707 -> **0.725** | 20.12 / 0.8099 -> 20.09 / **0.8101** | 0.726 -> **0.731** | 0.269 -> 0.285 ms |
| `5. HAIR` | 27.96 / 0.9659 -> 27.92 / **0.9661** | 0.671 -> **0.688** | 24.18 / 0.9219 -> 24.15 / **0.9222** | 0.681 -> **0.687** | 0.238 -> 0.270 ms |

## 4. Visual Inspection Notes (`docs/benchmarks/comparison_sheet_phase12_gpu.png`)
- **Smooth Gradient (`1. GRADIENT`)**: `P12 YCoCg+A` (`53.8 dB`, `R4=1.030`) and `T2D 512/256` (`54.1–57.0 dB`) are visually indistinguishable from `ORIG 1024` with zero banding. In stark contrast, `P12 AVQ` (`39.4 dB`, `R4=4.354`) exhibits visible concentric 4x4 BC1 block quantization rings — directly demonstrating why `AutoHybridZeroTex` routes smooth/skin materials to `YCoCgResidual`.
- **Anime Ribbon (`2. ANIME` / `ANIME 4X`)**: `P12 YCoCg+A` (`4x Zoom 38.7 dB`) produces a visibly cleaner ribbon edge than `P11 YCoCg` (`38.0 dB`) and edges out `P12 AVQ` (`38.0 dB`), with zero artifacts on the white fabric shading.
- **Dense Plaid & Fine Hair (`4. PLAID 4X` / `5. HAIR`)**: `P12 AVQ` (`26.6 dB` Plaid 4x, `29.6 dB` Hair) and `T2D 512 V2/+ENH` (`28.4 dB` Plaid 4x) preserve crisp diagonal plaid crossbars and individual hair strand highlights better than `P12 YCoCg+A` (`25.1 dB` Plaid 4x, `27.8 dB` Hair), although `P12 YCoCg+A` improved Plaid SSIM by `+0.0209` over `P11 YCoCg`. This confirms `AutoHybridZeroTex`'s split routing (Smooth -> `YCoCgRes`, Plaid/Hair -> `AVQ`).
- **Eyelash & Cheek Blush (`HAIR 4X`)**: All `Tex2D 512` and ZeroTex `YCoCg/AVQ` columns render the thin dark diagonal eyelash crisply with zero cheek-blush banding. `T2D 512+ENH` adds subtle contrast tightness (`+0.016–0.027` sharpness) with zero ringing or skin degradation on unlit 2D quads (3D MicroNormal relief is evaluated under directional lighting in the MANUKA 3D report).
