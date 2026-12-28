# TexZero NDMF Phase 11 Procedural GPU Benchmark Report (1024x1024 1:1 Native Basis)

- Unity Version: `2022.3.22f1` | Color Space: `Linear` | GPU: `NVIDIA GeForce RTX 3090 Ti`
- Native Evaluation Basis: **`1024x1024` (1:1 GPU Render & 1:1 PSNR/SSIM/Sharpness/Blockiness)** | Reference VRAM: **`1365 KB` (1.33 MB, BC7 w/ MipMaps)**
- Patterns: `1. GRADIENT`, `2. ANIME`, `3. LOGO`, `4. PLAID`, `5. HAIR` (+ 4x GPU Zoom on `ANIME`, `LOGO`, `PLAID`, `HAIR`)
- Comparison Sheet: `docs/benchmarks/comparison_sheet_phase11_gpu.png`

## 1. Fixed lilCustomShader Compilation Status (Including Phase 11 Standalone Tex2DCrispEdge)
| Shader | Errors | Warnings |
| :--- | ---: | ---: |
| `TexZero/lilToon` | 0 | 0 |
| `TexZero/lilToonOutline` | 0 | 0 |
| `TexZero/lilToonCutout` | 0 | 0 |
| `TexZero/lilToonCutoutOutline` | 0 | 0 |
| `TexZero/lilToonTransparent` | 0 | 0 |
| `TexZero/lilToonTransparentOutline` | 0 | 0 |

## 2. 1024x1024 1:1 Native GPU Evaluation (Tex2D CrispEdge v1/v2 & Cross-Mode ZeroTex Fast Paths)
| Pattern | Mode | VRAM (KB) | Blob (KB) | 1024px PSNR (dB) | 1024px SSIM | Sharpness Ratio | 4x Zoom PSNR (dB) | 4x Zoom Sharpness | Blockiness (R4 / R8) | Avg GPU (ms) | C# Bake (ms) | Notes | Compile |
| :--- | :--- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | :--- | :--- |
| 1. GRADIENT | **Original (1024px)** | 1365 KB | 0.0 KB | Reference | Reference | 1.000 | Reference | 1.000 | 0.993 / 0.987 | 0.177 | — | Full 1024x1024 | PASS (0/0) |
| 1. GRADIENT | `Tex2D 512px Standard (341 KB)` | 341 KB | 0.0 KB | 42.22 | 0.9912 | 1.237 | — | — | 1.415 / 1.328 | 0.161 | — | Standard 512px | PASS (0/0) |
| 1. GRADIENT | `Tex2D 512px + CrispEdge v1 (341 KB, 0-bake)` | 341 KB | 0.0 KB | 56.85 | 0.9992 | 1.018 | — | — | 1.253 / 1.203 | 0.176 | — | 0-Bake v1 (512px) | PASS (0/0) |
| 1. GRADIENT | `Tex2D 512px + CrispEdge v2 (341 KB, 0-bake)` | 341 KB | 0.0 KB | 56.85 | 0.9992 | 1.018 | — | — | 1.253 / 1.203 | 0.180 | — | 0-Bake v2 (512px) | PASS (0/0) |
| 1. GRADIENT | `Tex2D 256px + CrispEdge v1 (85 KB, 0-bake)` | 85 KB | 0.0 KB | 54.34 | 0.9986 | 1.014 | — | — | 1.207 / 1.165 | 0.177 | — | 0-Bake v1 (256px) | PASS (0/0) |
| 1. GRADIENT | `Tex2D 256px + CrispEdge v2 (85 KB, 0-bake)` | 85 KB | 0.0 KB | 54.34 | 0.9986 | 1.014 | — | — | 1.207 / 1.165 | 0.183 | — | 0-Bake v2 (256px) | PASS (0/0) |
| 1. GRADIENT | `ZeroTex AVQ + UltraQuad + Crisp v1 (0 KB)` | **0 KB** (-100%) | 60.0 KB | 39.38 | 0.9939 | 0.904 | — | — | 4.354 / 4.147 | 0.297 | 2046.0 | SR:RcasOnly + Crisp(v1,s=0.88,t=0.12) + Tier:UltraFastQuad | PASS (0/0) |
| 1. GRADIENT | `ZeroTex AVQ + UltraQuad + Crisp v2 (0 KB)` | **0 KB** (-100%) | 60.0 KB | 39.38 | 0.9939 | 0.904 | — | — | 4.354 / 4.147 | 0.301 | 1705.3 | SR:RcasOnly + Crisp(v2,s=0.88,t=0.12) + Tier:UltraFastQuad | PASS (0/0) |
| 1. GRADIENT | `ZeroTex YCoCgRes1024 + UltraQuad + Crisp v1 (0 KB)` | **0 KB** (-100%) | 22.0 KB | 53.83 | 0.9989 | 0.986 | — | — | 1.030 / 1.019 | 0.197 | 626.5 | SR:RcasOnly + Crisp(v1,s=0.88,t=0.12) + Tier:UltraFastQuad | PASS (0/0) |
| 1. GRADIENT | `ZeroTex YCoCgRes1024 + UltraQuad + Crisp v2 (0 KB)` | **0 KB** (-100%) | 22.0 KB | 53.83 | 0.9989 | 0.986 | — | — | 1.030 / 1.019 | 0.184 | 777.6 | SR:RcasOnly + Crisp(v2,s=0.88,t=0.12) + Tier:UltraFastQuad | PASS (0/0) |
| 1. GRADIENT | `ZeroTex AdaptiveDct1024 + UltraQuad + Crisp v2 (0 KB)` | **0 KB** (-100%) | 60.0 KB | 43.89 | 0.9988 | 1.275 | — | — | 2.092 / 3.854 | 0.304 | 754.9 | SR:RcasOnly + Crisp(v2,s=0.88,t=0.12) + Tier:UltraFastQuad | PASS (0/0) |
| 1. GRADIENT | `ZeroTex EdgeSplitSmoothBaked + Crisp v2 (0 KB)` | **0 KB** (-100%) | 20.8 KB | 54.00 | 0.9989 | 0.986 | — | — | 1.073 / 1.075 | 0.167 | 496.5 | SR:RcasOnly + Crisp(v2,s=0.90,t=0.12) + Tier:UltraFastQuad | PASS (0/0) |
| 2. ANIME | **Original (1024px)** | 1365 KB | 0.0 KB | Reference | Reference | 1.000 | Reference | 1.000 | 1.371 / 2.628 | 0.221 | — | Full 1024x1024 | PASS (0/0) |
| 2. ANIME | `Tex2D 512px Standard (341 KB)` | 341 KB | 0.0 KB | 31.58 | 0.9597 | 0.465 | 32.22 | 0.379 | 1.114 / 1.987 | 0.202 | — | Standard 512px | PASS (0/0) |
| 2. ANIME | `Tex2D 512px + CrispEdge v1 (341 KB, 0-bake)` | 341 KB | 0.0 KB | 32.38 | 0.9898 | 0.854 | 33.47 | 0.729 | 3.310 / 6.316 | 0.178 | — | 0-Bake v1 (512px) | PASS (0/0) |
| 2. ANIME | `Tex2D 512px + CrispEdge v2 (341 KB, 0-bake)` | 341 KB | 0.0 KB | 32.35 | 0.9901 | 0.895 | 33.19 | 0.756 | 3.539 / 6.527 | 0.159 | — | 0-Bake v2 (512px) | PASS (0/0) |
| 2. ANIME | `Tex2D 256px + CrispEdge v1 (85 KB, 0-bake)` | 85 KB | 0.0 KB | 29.45 | 0.9764 | 0.879 | 29.54 | 0.893 | 8.845 / 14.289 | 0.171 | — | 0-Bake v1 (256px) | PASS (0/0) |
| 2. ANIME | `Tex2D 256px + CrispEdge v2 (85 KB, 0-bake)` | 85 KB | 0.0 KB | 29.39 | 0.9766 | 0.910 | 28.98 | 0.871 | 9.866 / 14.968 | 0.208 | — | 0-Bake v2 (256px) | PASS (0/0) |
| 2. ANIME | `ZeroTex AVQ + UltraQuad + Crisp v1 (0 KB)` | **0 KB** (-100%) | 60.0 KB | 33.63 | 0.9952 | 1.097 | 37.96 | 1.222 | 1.743 / 2.957 | 0.194 | 1889.8 | SR:RcasOnly + Crisp(v1,s=0.88,t=0.12) + Tier:UltraFastQuad | PASS (0/0) |
| 2. ANIME | `ZeroTex AVQ + UltraQuad + Crisp v2 (0 KB)` | **0 KB** (-100%) | 60.0 KB | 33.63 | 0.9953 | 1.098 | 38.00 | 1.220 | 1.745 / 2.961 | 0.287 | 1868.6 | SR:RcasOnly + Crisp(v2,s=0.88,t=0.12) + Tier:UltraFastQuad | PASS (0/0) |
| 2. ANIME | `ZeroTex YCoCgRes1024 + UltraQuad + Crisp v1 (0 KB)` | **0 KB** (-100%) | 43.7 KB | 39.61 | 0.9909 | 1.254 | 37.91 | 1.575 | 1.285 / 2.064 | 0.220 | 1382.1 | SR:RcasOnly + Crisp(v1,s=0.88,t=0.12) + Tier:UltraFastQuad | PASS (0/0) |
| 2. ANIME | `ZeroTex YCoCgRes1024 + UltraQuad + Crisp v2 (0 KB)` | **0 KB** (-100%) | 43.7 KB | 39.60 | 0.9909 | 1.254 | 37.95 | 1.571 | 1.286 / 2.066 | 0.251 | 1749.5 | SR:RcasOnly + Crisp(v2,s=0.88,t=0.12) + Tier:UltraFastQuad | PASS (0/0) |
| 2. ANIME | `ZeroTex AdaptiveDct1024 + UltraQuad + Crisp v2 (0 KB)` | **0 KB** (-100%) | 60.0 KB | 30.02 | 0.9902 | 0.820 | 29.90 | 0.699 | 3.030 / 5.681 | 0.212 | 904.4 | SR:RcasOnly + Crisp(v2,s=0.88,t=0.12) + Tier:UltraFastQuad | PASS (0/0) |
| 2. ANIME | `ZeroTex EdgeSplitSmoothBaked + Crisp v2 (0 KB)` | **0 KB** (-100%) | 23.1 KB | 32.21 | 0.9530 | 1.141 | 30.14 | 1.143 | 1.075 / 1.599 | 0.166 | 714.3 | SR:RcasOnly + Crisp(v2,s=0.90,t=0.12) + Tier:UltraFastQuad | PASS (0/0) |
| 3. LOGO | **Original (1024px)** | 1365 KB | 0.0 KB | Reference | Reference | 1.000 | Reference | 1.000 | 0.392 / 0.428 | 0.174 | — | Full 1024x1024 | PASS (0/0) |
| 3. LOGO | `Tex2D 512px Standard (341 KB)` | 341 KB | 0.0 KB | 29.56 | 0.9834 | 0.258 | 28.72 | 0.492 | 0.922 / 0.488 | 0.180 | — | Standard 512px | PASS (0/0) |
| 3. LOGO | `Tex2D 512px + CrispEdge v1 (341 KB, 0-bake)` | 341 KB | 0.0 KB | 28.72 | 0.9853 | 0.677 | 29.97 | 0.790 | 1.701 / 0.620 | 0.188 | — | 0-Bake v1 (512px) | PASS (0/0) |
| 3. LOGO | `Tex2D 512px + CrispEdge v2 (341 KB, 0-bake)` | 341 KB | 0.0 KB | 28.68 | 0.9877 | 0.766 | 29.97 | 0.740 | 2.009 / 0.784 | 0.181 | — | 0-Bake v2 (512px) | PASS (0/0) |
| 3. LOGO | `Tex2D 256px + CrispEdge v1 (85 KB, 0-bake)` | 85 KB | 0.0 KB | 25.58 | 0.9677 | 0.697 | 24.56 | 0.897 | 4.723 / 0.861 | 0.236 | — | 0-Bake v1 (256px) | PASS (0/0) |
| 3. LOGO | `Tex2D 256px + CrispEdge v2 (85 KB, 0-bake)` | 85 KB | 0.0 KB | 25.59 | 0.9699 | 0.761 | 24.53 | 0.867 | 6.033 / 1.115 | 0.159 | — | 0-Bake v2 (256px) | PASS (0/0) |
| 3. LOGO | `ZeroTex AVQ + UltraQuad + Crisp v1 (0 KB)` | **0 KB** (-100%) | 30.7 KB | 41.74 | 0.9982 | 1.040 | 38.23 | 0.911 | 0.466 / 0.586 | 0.184 | 1413.5 | SR:RcasOnly + Crisp(v1,s=0.88,t=0.12) + Tier:UltraFastQuad | PASS (0/0) |
| 3. LOGO | `ZeroTex AVQ + UltraQuad + Crisp v2 (0 KB)` | **0 KB** (-100%) | 30.7 KB | 41.74 | 0.9982 | 1.040 | 37.98 | 0.918 | 0.466 / 0.587 | 0.189 | 1162.5 | SR:RcasOnly + Crisp(v2,s=0.88,t=0.12) + Tier:UltraFastQuad | PASS (0/0) |
| 3. LOGO | `ZeroTex YCoCgRes1024 + UltraQuad + Crisp v1 (0 KB)` | **0 KB** (-100%) | 60.0 KB | 40.23 | 0.9831 | 1.258 | 35.74 | 1.202 | 0.639 / 0.667 | 0.220 | 2080.6 | SR:RcasOnly + Crisp(v1,s=0.88,t=0.12) + Tier:UltraFastQuad | PASS (0/0) |
| 3. LOGO | `ZeroTex YCoCgRes1024 + UltraQuad + Crisp v2 (0 KB)` | **0 KB** (-100%) | 60.0 KB | 40.13 | 0.9828 | 1.269 | 35.61 | 1.212 | 0.646 / 0.673 | 0.256 | 2130.9 | SR:RcasOnly + Crisp(v2,s=0.88,t=0.12) + Tier:UltraFastQuad | PASS (0/0) |
| 3. LOGO | `ZeroTex AdaptiveDct1024 + UltraQuad + Crisp v2 (0 KB)` | **0 KB** (-100%) | 57.0 KB | 29.11 | 0.9832 | 0.553 | 27.08 | 0.648 | 1.884 / 2.353 | 0.187 | 825.3 | SR:RcasOnly + Crisp(v2,s=0.88,t=0.12) + Tier:UltraFastQuad | PASS (0/0) |
| 3. LOGO | `ZeroTex EdgeSplitSmoothBaked + Crisp v2 (0 KB)` | **0 KB** (-100%) | 26.8 KB | 29.72 | 0.9082 | 1.081 | 27.96 | 1.229 | 0.601 / 0.652 | 0.221 | 622.6 | SR:RcasOnly + Crisp(v2,s=0.90,t=0.12) + Tier:UltraFastQuad | PASS (0/0) |
| 4. PLAID | **Original (1024px)** | 1365 KB | 0.0 KB | Reference | Reference | 1.000 | Reference | 1.000 | 1.032 / 1.046 | 0.184 | — | Full 1024x1024 | PASS (0/0) |
| 4. PLAID | `Tex2D 512px Standard (341 KB)` | 341 KB | 0.0 KB | 22.69 | 0.8699 | 0.289 | 28.96 | 0.809 | 0.946 / 0.976 | 0.184 | — | Standard 512px | PASS (0/0) |
| 4. PLAID | `Tex2D 512px + CrispEdge v1 (341 KB, 0-bake)` | 341 KB | 0.0 KB | 24.17 | 0.9234 | 0.544 | 28.85 | 0.999 | 1.454 / 1.426 | 0.209 | — | 0-Bake v1 (512px) | PASS (0/0) |
| 4. PLAID | `Tex2D 512px + CrispEdge v2 (341 KB, 0-bake)` | 341 KB | 0.0 KB | 24.03 | 0.9250 | 0.717 | 28.32 | 1.166 | 1.998 / 1.812 | 0.237 | — | 0-Bake v2 (512px) | PASS (0/0) |
| 4. PLAID | `Tex2D 256px + CrispEdge v1 (85 KB, 0-bake)` | 85 KB | 0.0 KB | 20.01 | 0.7971 | 0.609 | 23.30 | 1.213 | 2.753 / 2.282 | 0.235 | — | 0-Bake v1 (256px) | PASS (0/0) |
| 4. PLAID | `Tex2D 256px + CrispEdge v2 (85 KB, 0-bake)` | 85 KB | 0.0 KB | 20.10 | 0.8100 | 0.729 | 22.46 | 1.434 | 3.683 / 2.752 | 0.194 | — | 0-Bake v2 (256px) | PASS (0/0) |
| 4. PLAID | `ZeroTex AVQ + UltraQuad + Crisp v1 (0 KB)` | **0 KB** (-100%) | 60.0 KB | 24.28 | 0.9378 | 0.876 | 26.63 | 1.575 | 1.413 / 1.489 | 0.218 | 2035.4 | SR:RcasOnly + Crisp(v1,s=0.88,t=0.12) + Tier:UltraFastQuad | PASS (0/0) |
| 4. PLAID | `ZeroTex AVQ + UltraQuad + Crisp v2 (0 KB)` | **0 KB** (-100%) | 60.0 KB | 24.16 | 0.9342 | 0.917 | 26.60 | 1.565 | 1.542 / 1.592 | 0.249 | 2311.5 | SR:RcasOnly + Crisp(v2,s=0.88,t=0.12) + Tier:UltraFastQuad | PASS (0/0) |
| 4. PLAID | `ZeroTex YCoCgRes1024 + UltraQuad + Crisp v1 (0 KB)` | **0 KB** (-100%) | 59.9 KB | 22.47 | 0.8241 | 0.754 | 25.14 | 1.425 | 1.529 / 1.643 | 0.270 | 2483.9 | SR:RcasOnly + Crisp(v1,s=0.88,t=0.12) + Tier:UltraFastQuad | PASS (0/0) |
| 4. PLAID | `ZeroTex YCoCgRes1024 + UltraQuad + Crisp v2 (0 KB)` | **0 KB** (-100%) | 59.9 KB | 22.30 | 0.8193 | 0.855 | 25.05 | 1.478 | 1.810 / 1.870 | 0.374 | 2322.5 | SR:RcasOnly + Crisp(v2,s=0.88,t=0.12) + Tier:UltraFastQuad | PASS (0/0) |
| 4. PLAID | `ZeroTex AdaptiveDct1024 + UltraQuad + Crisp v2 (0 KB)` | **0 KB** (-100%) | 60.0 KB | 17.85 | 0.6396 | 0.470 | 19.94 | 0.727 | 2.446 / 3.380 | 0.312 | 928.0 | SR:RcasOnly + Crisp(v2,s=0.88,t=0.12) + Tier:UltraFastQuad | PASS (0/0) |
| 4. PLAID | `ZeroTex EdgeSplitSmoothBaked + Crisp v2 (0 KB)` | **0 KB** (-100%) | 60.0 KB | 16.76 | 0.6167 | 0.508 | 17.86 | 1.312 | 1.028 / 1.216 | 0.302 | 624.1 | SR:RcasOnly + Crisp(v2,s=0.90,t=0.12) + Tier:UltraFastQuad | PASS (0/0) |
| 5. HAIR | **Original (1024px)** | 1365 KB | 0.0 KB | Reference | Reference | 1.000 | Reference | 1.000 | 0.950 / 0.956 | 0.190 | — | Full 1024x1024 | PASS (0/0) |
| 5. HAIR | `Tex2D 512px Standard (341 KB)` | 341 KB | 0.0 KB | 26.47 | 0.9461 | 0.325 | 30.74 | 0.726 | 0.946 / 0.938 | 0.239 | — | Standard 512px | PASS (0/0) |
| 5. HAIR | `Tex2D 512px + CrispEdge v1 (341 KB, 0-bake)` | 341 KB | 0.0 KB | 28.21 | 0.9641 | 0.497 | 28.42 | 1.177 | 1.159 / 1.100 | 0.238 | — | 0-Bake v1 (512px) | PASS (0/0) |
| 5. HAIR | `Tex2D 512px + CrispEdge v2 (341 KB, 0-bake)` | 341 KB | 0.0 KB | 27.94 | 0.9660 | 0.680 | 28.76 | 1.017 | 1.653 / 1.475 | 0.244 | — | 0-Bake v2 (512px) | PASS (0/0) |
| 5. HAIR | `Tex2D 256px + CrispEdge v1 (85 KB, 0-bake)` | 85 KB | 0.0 KB | 23.83 | 0.9069 | 0.636 | 22.97 | 1.234 | 2.623 / 2.052 | 0.228 | — | 0-Bake v1 (256px) | PASS (0/0) |
| 5. HAIR | `Tex2D 256px + CrispEdge v2 (85 KB, 0-bake)` | 85 KB | 0.0 KB | 24.17 | 0.9221 | 0.684 | 23.09 | 1.110 | 2.951 / 2.227 | 0.184 | — | 0-Bake v2 (256px) | PASS (0/0) |
| 5. HAIR | `ZeroTex AVQ + UltraQuad + Crisp v1 (0 KB)` | **0 KB** (-100%) | 60.0 KB | 29.65 | 0.9633 | 0.988 | 30.02 | 1.218 | 1.237 / 1.306 | 0.210 | 2155.2 | SR:RcasOnly + Crisp(v1,s=0.88,t=0.12) + Tier:UltraFastQuad | PASS (0/0) |
| 5. HAIR | `ZeroTex AVQ + UltraQuad + Crisp v2 (0 KB)` | **0 KB** (-100%) | 60.0 KB | 29.57 | 0.9631 | 1.002 | 30.12 | 1.165 | 1.273 / 1.335 | 0.264 | 2221.6 | SR:RcasOnly + Crisp(v2,s=0.88,t=0.12) + Tier:UltraFastQuad | PASS (0/0) |
| 5. HAIR | `ZeroTex YCoCgRes1024 + UltraQuad + Crisp v1 (0 KB)` | **0 KB** (-100%) | 60.0 KB | 28.04 | 0.9378 | 0.838 | 29.70 | 1.345 | 1.209 / 1.251 | 0.214 | 2377.1 | SR:RcasOnly + Crisp(v1,s=0.88,t=0.12) + Tier:UltraFastQuad | PASS (0/0) |
| 5. HAIR | `ZeroTex YCoCgRes1024 + UltraQuad + Crisp v2 (0 KB)` | **0 KB** (-100%) | 60.0 KB | 27.80 | 0.9370 | 0.900 | 29.74 | 1.284 | 1.357 / 1.369 | 0.235 | 2426.0 | SR:RcasOnly + Crisp(v2,s=0.88,t=0.12) + Tier:UltraFastQuad | PASS (0/0) |
| 5. HAIR | `ZeroTex AdaptiveDct1024 + UltraQuad + Crisp v2 (0 KB)` | **0 KB** (-100%) | 60.0 KB | 23.06 | 0.8702 | 0.517 | 26.68 | 0.790 | 2.153 / 3.143 | 0.225 | 869.0 | SR:RcasOnly + Crisp(v2,s=0.88,t=0.12) + Tier:UltraFastQuad | PASS (0/0) |
| 5. HAIR | `ZeroTex EdgeSplitSmoothBaked + Crisp v2 (0 KB)` | **0 KB** (-100%) | 49.8 KB | 20.46 | 0.7666 | 0.393 | 21.36 | 0.976 | 0.965 / 1.031 | 0.294 | 624.7 | SR:RcasOnly + Crisp(v2,s=0.90,t=0.12) + Tier:UltraFastQuad | PASS (0/0) |


## 3. Visual Inspection & Key Findings (`comparison_sheet_phase11_gpu.png`)

Visual inspection of `docs/benchmarks/comparison_sheet_phase11_gpu.png` across all 5 patterns (`GRADIENT`, `ANIME`, `LOGO`, `PLAID`, `HAIR`) and 4× GPU zooms confirms:

1. **Zero Banding / Posterization on Smooth Gradients (`1. GRADIENT`)**:
   - `Tex2D 512px + CrispEdge v1/v2` (`56.85 dB`, SSIM `0.9992`), `Tex2D 256px + CrispEdge v1/v2` (`54.34 dB`, SSIM `0.9986`), `ZeroTex YCoCgRes1024 + UltraQuad + Crisp v1/v2` (`53.83 dB`, R4 `1.030`), and `ZeroTex EdgeSplitSmoothBaked + Crisp v2` (`54.00 dB`, R4 `1.073`) render completely smooth gradients with zero visible banding or posterization. The color-difference gate cleanly attenuates edge snapping in low-contrast regions.
   - By contrast, `ZeroTex AVQ` (`39.38 dB`, R4 `4.354`) exhibits faint BC1 quantization rings on pure 2D gradients, confirming `YCoCgResidual1024` and `EdgeSplitSmoothBaked` as clearly superior for smooth gradient reproduction at 0 KB VRAM.
2. **Diagonal & Oblique Line Reconstruction (`4. PLAID 4X` & `5. HAIR 4X`)**:
   - **Standalone `Tex2D 512px + CrispEdge v2` (341 KB, 0-bake)**: Restores blurry bilinear stripes (`Tex2D 512px Standard`: Plaid 1024px `SH=0.289`, 4× `SH=0.809`) into continuous crisp 45° plaid lines (`SH=0.717`, 4× `SH=1.166`, SSIM `0.9250` vs v1 `0.9234`). On `HAIR 4X` (shallow oblique eyelash arc over smooth peach cheek blush), `v2` eliminates the subtle stair-step visible in `v1` (`4x PSNR 28.76 vs 28.42 dB`, `4x SH=1.017` vs `v1` overshoot `1.177`) while leaving the peach cheek gradient completely smooth.
   - **Standalone `Tex2D 256px + CrispEdge v2` (85 KB, 0-bake)**: Outperforms `v1` on both `PLAID` (`20.10 vs 20.01 dB`, SSIM `0.8100 vs 0.7971`) and `HAIR` (`24.17 vs 23.83 dB`, SSIM `0.9221 vs 0.9069`, 4× `23.09 vs 22.97 dB`), keeping oblique tartan stripes and lashes continuous despite 1/16th texel count.
3. **Cross-Mode ZeroTex Fast Paths (0 KB VRAM)**:
   - **`YCoCgRes1024 + UltraQuad + Crisp v2`**: Reaches `39.60 dB` on `ANIME` (+5.97 dB over AVQ, +8.02 dB over Tex2D 512 Std), `53.83 dB` on `GRADIENT` (R4 `1.030`), and crisp `HAIR 4X` (`29.74 dB`) with smooth cheek blush and fast GPU execution (`0.184–0.374 ms`).
   - **`AVQ + UltraQuad + Crisp v2`**: Highest 0 KB fidelity on dense high-frequency `LOGO` (`41.74 dB`, SSIM `0.9982`), `PLAID` (`24.16 dB`, SSIM `0.9342`), and `HAIR 4X` (`30.12 dB`, `SH=1.165` vs v1 `1.218`).
   - **`EdgeSplitSmoothBaked + Crisp v2`**: Near-1.0 zero-mosaic blockiness across every pattern (`R4 = 1.073 / 1.075 / 0.601 / 1.028 / 0.965`) and crisp vector contours on `ANIME` / `LOGO`, though dense overlapping textures (`PLAID` `16.76 dB`, `HAIR` `20.46 dB`) hit the per-tile segment budget cap.
   - **`AdaptiveDct1024 + UltraQuad + Crisp v2`**: Compiles cleanly and renders fast (`0.187–0.312 ms`), but 8×8 DCT grid artifacts remain visible (`R8 = 2.353–5.681`) compared to `YCoCgResidual1024` and `AVQ`.
