# TexZero NDMF Phase 10 GPU Speedup, Lightweight Approximations & CrispColorBoundary Report (MANUKA)

- Unity Version: `2022.3.22f1` | Color Space: `Linear` | GPU: `NVIDIA GeForce RTX 3090 Ti`
- Target Avatar: `MANUKA_lilToon.prefab` (verified locally in `TexZero-Review`, third-party assets strictly excluded from git)
- GPU Timing Methodology: **30 warmup frames + 180 frames × 3 sets median** (all variants & ablations measured in ONE fair Unity session!)
- Threading Guarantee: **100% Single-Threaded & Deterministic C#** (zero `Parallel.For` / `Task.Run` / `System.Threading`)
- 7-Column × 5-Row Super-Zoom Comparison Sheet (local only): `F:\earn-bot\unity-review\TexZero-Review\Benchmarks\manuka_phase10_comparison.png`

## 1. Overall Summary (VRAM, Avatar AB, Shader AB, GPU ms vs Original/Phase 9, C# Bake/Train ms, Variants & Compile)
| Mode / Preset | Unique VRAM | Unique Tex | Avatar AB (LZ4 / Uncomp.) | Shader AB Total (LZ4 / Unc.) | Variants (Post-Strip) | GPU Frame (1024px Med.) | C# Bake/Train (ms) | UV4 Meshes | Tri / BlendShape | Shader Compile |
| :--- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | :--- |
| **1. Original (2048/1024px)** | **40.00 MB** | 11 | 25.84 / 77.48 MB | — | 3,393 | **1.020 ms** | — | 0 | 112,444 / 578 BS | 0 err / 0 warn |
| **2. Tex2D MaxSize=512** | **3.67 MB** | 11 | 14.05 / 41.15 MB | — | 3,393 | **0.796 ms** | — | 0 | 112,444 / 578 BS | 0 err / 0 warn |
| **3. Phase 9 Full ①〜④ (QualityFull + ExactTrig)** | **0.00 MB** | 0 | 17.59 / 37.10 MB | 5356.3 / 10468.3 KB | 640 | **1.374 ms** | 13291 ms | 0 | 112,444 / 578 BS | 0 err / 0 warn |
| **4. Phase 10 BalancedFast5 ①〜④ (5-tap + FastWave)** | **0.00 MB** | 0 | 17.51 / 37.08 MB | 5308.1 / 10415.0 KB | 640 | **1.288 ms** | 13008 ms | 0 | 112,444 / 578 BS | 0 err / 0 warn |
| **5. Phase 10 UltraFastQuad ①+③+④ (4-tap Quad)** | **0.00 MB** | 0 | 17.03 / 37.05 MB | 4788.2 / 10185.6 KB | 640 | **0.451 ms** | 13266 ms | 0 | 112,444 / 578 BS | 0 err / 0 warn |
| **6. Phase 10 UltraQuad + ⑥ CrispBoundary + ③+④** | **0.00 MB** | 0 | 16.94 / 37.06 MB | 4782.6 / 10163.5 KB | 640 | **0.515 ms** | 13103 ms | 0 | 112,444 / 578 BS | 0 err / 0 warn |
| **7. Phase 10 SR-CNN Fast5 (1L 96B + MicroNormal)** | **0.00 MB** | 0 | 17.28 / 37.08 MB | 5101.9 / 10371.9 KB | 640 | **1.099 ms** | 16732 ms | 0 | 112,444 / 578 BS | 0 err / 0 warn |

## 2. Individual Ablation Breakdown (Measured on MANUKA in Same Run — 30 Warmup + 180×3 Median)
| Ablation Pair | Variant A (Baseline) | Variant B (Optimized) | GPU Median A → B (ms) | GPU Speedup | Eye Zoom PSNR A → B | Eye Sharpness A → B | UV Hair R4 A → B |
| :--- | :--- | :--- | ---: | ---: | ---: | ---: | ---: |
| **① Tile Header Cache (Lossless)** | QualityFull A4K+MN (Cache OFF) | QualityFull A4K+MN (Cache ON) | **1.221 → 1.186** (-0.035 ms) | **+2.8%** | 27.96 → 27.96 dB | 0.935 → 0.935 | 1.538 → 1.538 |
| **④ Parabolic Wave Detail** | QualityFull ①〜④ ExactTrig (8 sin/cos) | QualityFull ①〜④ FastParabolic (0 trig) | **1.374 → 1.020** (-0.354 ms) | **+25.8%** | 27.86 → 27.85 dB | 0.937 → 0.937 | 1.532 → 1.533 |
| **② 5-tap Cross Anime4K** | QualityFull 16-tap A4K+MN | BalancedFast5 12-tap A4K+MN | **1.186 → 0.680** (-0.506 ms) | **+42.6%** | 27.96 → 27.93 dB | 0.935 → 0.902 | 1.538 → 1.537 |
| **② 1-Layer Fast5 SR-CNN** | QualityFull 2L SR-CNN (496 B, 16-tap) | BalancedFast5 1L SR-CNN (96 B, 12-tap) | **1.638 → 1.099** (-0.539 ms) | **+32.9%** | 27.93 → 27.99 dB | 0.784 → 0.783 | 1.539 → 1.540 |
| **③ UltraFastQuad (4-tap)** | Phase 9 Full ①〜④ (16-tap) | Phase 10 UltraFastQuad ①+③+④ (4-tap) | **1.374 → 0.451** (-0.922 ms) | **+67.1%** | 27.86 → 27.40 dB | 0.937 → 0.902 | 1.532 → 1.484 |
| **③ UltraFastQuad Pure Base** | Original (40 MB) | UltraFastQuad SR OFF (4-tap, 0 MB) | **1.020 → 0.528** (-0.493 ms) | **+48.3%** | Ref → 27.83 dB | 1.000 → 0.791 | 1.172 → 1.490 |
| **⑥ CrispColorBoundary (on UltraQuad)** | UltraFastQuad ①+③+④ | UltraFastQuad + CrispBoundary (#6) | **0.451 → 0.515** (+0.064 ms) | **-14.2%** | 27.40 → 27.68 dB | 0.902 → 0.948 | 1.484 → 1.484 |
| **⑥ CrispColorBoundary (on Fast5)** | BalancedFast5 ①〜④ | BalancedFast5 ①〜④ + CrispBoundary (#6) | **1.288 → 0.973** (-0.315 ms) | **+24.4%** | 27.82 → 27.73 dB | 0.905 → 0.979 | 1.532 → 1.532 |

## 3. Real 3D GPU Render Fidelity (PSNR / SSIM across All 5 Cameras vs Original 2048/1024px)
| Mode / Preset | Unique VRAM | GPU Median (ms) | Full Body PSNR / SSIM | Upper / Outfit PSNR / SSIM | Face Closeup PSNR / SSIM | Eye / Bangs Zoom PSNR / SSIM | Sleeve Plaid Zoom PSNR / SSIM |
| :--- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| **1. Original (2048/1024px)** | 40.00 MB | 1.020 ms | Reference | Reference | Reference | Reference | Reference |
| **2. Tex2D MaxSize=512** | 3.67 MB | 0.796 ms | 46.20 dB / 0.9986 | 34.67 dB / 0.9739 | 29.78 dB / 0.9080 | 26.66 dB / 0.8496 | 31.44 dB / 0.9391 |
| **3. Phase 9 Full ①〜④ (QualityFull)** | 0.00 MB | 1.374 ms | 40.06 dB / 0.9930 | 34.13 dB / 0.9538 | 30.14 dB / 0.9024 | 27.86 dB / 0.8667 | 32.85 dB / 0.9417 |
| **4. Phase 10 BalancedFast5 ①〜④** | 0.00 MB | 1.288 ms | 40.08 dB / 0.9931 | 34.24 dB / 0.9559 | 30.20 dB / 0.9039 | 27.82 dB / 0.8678 | 32.85 dB / 0.9410 |
| **5. Phase 10 UltraFastQuad ①+③+④** | 0.00 MB | 0.451 ms | 40.09 dB / 0.9931 | 34.30 dB / 0.9563 | 30.11 dB / 0.9023 | 27.40 dB / 0.8505 | 32.41 dB / 0.9354 |
| **6. Phase 10 UltraQuad + ⑥ CrispBoundary** | 0.00 MB | 0.515 ms | 40.10 dB / 0.9932 | 34.40 dB / 0.9571 | 30.27 dB / 0.9046 | 27.68 dB / 0.8622 | 32.76 dB / 0.9386 |
| **7. Phase 10 SR-CNN Fast5 (1L 96B)** | 0.00 MB | 1.099 ms | 40.14 dB / 0.9934 | 34.55 dB / 0.9587 | 30.62 dB / 0.9123 | 27.99 dB / 0.8681 | 33.06 dB / 0.9421 |
| _Ablation: UltraFastQuad Base (SR OFF)_ | 0.00 MB | 0.528 ms | 40.15 dB / 0.9935 | 34.61 dB / 0.9590 | 30.53 dB / 0.9116 | 27.83 dB / 0.8674 | 32.92 dB / 0.9409 |
| _Ablation: BalancedFast5 + ⑥ CrispBoundary_ | 0.00 MB | 0.973 ms | 40.09 dB / 0.9931 | 34.34 dB / 0.9564 | 30.26 dB / 0.9043 | 27.73 dB / 0.8617 | 32.86 dB / 0.9404 |

## 4. Perceived Sharpness Ratio (Laplacian vs Original = 1.000) & Blockiness / Mosaic Metrics
| Mode / Preset | Upper Sharpness | Face Sharpness | Eye/Bangs Sharpness | Sleeve Sharpness | UV-Space Hair (R4 / R8) | UV-Space Face (R4 / R8) | Eye GradErr / Smooth | Sleeve GradErr / Smooth |
| :--- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| **1. Original (Reference)** | 1.000 | 1.000 | 1.000 | 1.000 | **1.172** / 1.181 | **1.330** / 1.267 | Reference | Reference |
| **2. Tex2D MaxSize=512** | **0.866** | **0.765** | **0.750** | **0.827** | **1.094** / 1.172 | **1.107** / 1.229 | `0.0076` / 0.743 | `0.0046` / 0.867 |
| **3. Phase 9 Full ①〜④ (QualityFull)** | **0.983** | **0.946** | **0.937** | **0.978** | **1.532** / 1.625 | **1.624** / 1.648 | `0.0084` / 0.826 | `0.0052` / 0.942 |
| **4. Phase 10 BalancedFast5 ①〜④** | **0.972** | **0.934** | **0.905** | **0.962** | **1.532** / 1.625 | **1.624** / 1.648 | `0.0083` / 0.825 | `0.0051` / 0.944 |
| **5. Phase 10 UltraFastQuad ①+③+④** | **0.954** | **0.920** | **0.902** | **0.964** | **1.484** / 1.545 | **1.586** / 1.587 | `0.0088` / 0.853 | `0.0054` / 0.951 |
| **6. Phase 10 UltraQuad + ⑥ CrispBoundary** | **0.948** | **0.909** | **0.948** | **0.969** | **1.484** / 1.545 | **1.587** / 1.587 | `0.0087` / 0.819 | `0.0053` / 0.936 |
| **7. Phase 10 SR-CNN Fast5 (1L 96B)** | **0.938** | **0.865** | **0.783** | **0.876** | **1.540** / 1.635 | **1.636** / 1.662 | `0.0080` / 0.802 | `0.0050` / 0.928 |
| _Ablation: BalancedFast5 + ⑥ CrispBoundary_ | **0.963** | **0.931** | **0.979** | **0.986** | **1.532** / 1.626 | **1.624** / 1.649 | `0.0089` / 0.834 | `0.0053` / 0.944 |

## 5. Per-Material Breakdown (Shader AB, Phase 10 Tier/Crisp/SR-CNN Fast5 & Compile Status)
### Phase 9 Full ①〜④ (QualityFull + ExactTrig, 0.00 MB)
| Material | Phase 9 Pipeline / SR-CNN | UV Repack (Avg / Max) | `_TZ_Blob` | Shader AB (LZ4 / Unc.) | Variants | Compile |
| :--- | :--- | ---: | ---: | ---: | ---: | :--- |
| `Manuka_face_TexZero` | SR:Anime4kEdgeAndRcas + MN:0.35 | **1.00x / 1.41x** | 56.5 KB | 1076.5 / 2553.2 KB | 160 | 0 err / 0 warn |
| `Manuka_hair_TexZero` | PD:HairStrands(f=122,g=1.00) + SR:Anime4kEdgeAndRcas + MN:0.35 + Wave:ExactTrig | **1.08x / 1.45x** | 56.5 KB | 1349.1 / 2745.0 KB | 160 | 0 err / 0 warn |
| `Manuka_body_TexZero` | SR:Anime4kEdgeAndRcas + MN:0.35 | **0.92x / 1.05x** | 56.4 KB | 1201.4 / 2476.6 KB | 160 | 0 err / 0 warn |
| `Manuka_costume_TexZero` | PD:FabricWeave(f=140,g=0.86) + SR:Anime4kEdgeAndRcas + MN:0.35 + Wave:ExactTrig | **1.00x / 1.52x** | 59.7 KB | 1729.4 / 2693.5 KB | 160 | 0 err / 0 warn |
| **Total (4 shaders)** | — | — | **229.2 KB** | **5356.3 / 10468.3 KB** | **640** | — |

### Phase 10 BalancedFast5 ①〜④ (5-tap + FastParabolic + TileHdrCache, 0.00 MB)
| Material | Phase 9 Pipeline / SR-CNN | UV Repack (Avg / Max) | `_TZ_Blob` | Shader AB (LZ4 / Unc.) | Variants | Compile |
| :--- | :--- | ---: | ---: | ---: | ---: | :--- |
| `Manuka_face_TexZero` | SR:Anime4kEdgeAndRcas + MN:0.35 + Tier:BalancedFast5 | **1.00x / 1.41x** | 56.5 KB | 1071.3 / 2538.3 KB | 160 | 0 err / 0 warn |
| `Manuka_hair_TexZero` | PD:HairStrands(f=122,g=1.00) + SR:Anime4kEdgeAndRcas + MN:0.35 + Tier:BalancedFast5 + Wave:FastParabolic | **1.08x / 1.45x** | 56.5 KB | 1331.5 / 2732.9 KB | 160 | 0 err / 0 warn |
| `Manuka_body_TexZero` | SR:Anime4kEdgeAndRcas + MN:0.35 + Tier:BalancedFast5 | **0.92x / 1.05x** | 56.4 KB | 1194.3 / 2463.3 KB | 160 | 0 err / 0 warn |
| `Manuka_costume_TexZero` | PD:FabricWeave(f=140,g=0.86) + SR:Anime4kEdgeAndRcas + MN:0.35 + Tier:BalancedFast5 + Wave:FastParabolic | **1.00x / 1.52x** | 59.7 KB | 1711.0 / 2680.5 KB | 160 | 0 err / 0 warn |
| **Total (4 shaders)** | — | — | **229.2 KB** | **5308.1 / 10415.0 KB** | **640** | — |

### Phase 10 UltraFastQuad ①+③+④ (4-tap Quad, 0.00 MB)
| Material | Phase 9 Pipeline / SR-CNN | UV Repack (Avg / Max) | `_TZ_Blob` | Shader AB (LZ4 / Unc.) | Variants | Compile |
| :--- | :--- | ---: | ---: | ---: | ---: | :--- |
| `Manuka_face_TexZero` | SR:Anime4kEdgeAndRcas + MN:0.35 + Tier:UltraFastQuad | **1.00x / 1.41x** | 56.5 KB | 1057.1 / 2481.9 KB | 160 | 0 err / 0 warn |
| `Manuka_hair_TexZero` | PD:HairStrands(f=122,g=1.00) + SR:Anime4kEdgeAndRcas + MN:0.35 + Tier:UltraFastQuad + Wave:FastParabolic | **1.08x / 1.45x** | 56.5 KB | 1297.7 / 2675.1 KB | 160 | 0 err / 0 warn |
| `Manuka_body_TexZero` | SR:Anime4kEdgeAndRcas + MN:0.35 + Tier:UltraFastQuad | **0.92x / 1.05x** | 56.4 KB | 1108.6 / 2405.5 KB | 160 | 0 err / 0 warn |
| `Manuka_costume_TexZero` | PD:FabricWeave(f=140,g=0.86) + SR:Anime4kEdgeAndRcas + MN:0.35 + Tier:UltraFastQuad + Wave:FastParabolic | **1.00x / 1.52x** | 59.7 KB | 1324.7 / 2623.1 KB | 160 | 0 err / 0 warn |
| **Total (4 shaders)** | — | — | **229.2 KB** | **4788.2 / 10185.6 KB** | **640** | — |

### Phase 10 UltraFastQuad + ⑥ CrispColorBoundary + ③+④ (0.00 MB)
| Material | Phase 9 Pipeline / SR-CNN | UV Repack (Avg / Max) | `_TZ_Blob` | Shader AB (LZ4 / Unc.) | Variants | Compile |
| :--- | :--- | ---: | ---: | ---: | ---: | :--- |
| `Manuka_face_TexZero` | SR:RcasOnly + MN:0.35 + Crisp(s=0.85,t=0.12) + Tier:UltraFastQuad | **1.00x / 1.41x** | 56.5 KB | 1062.3 / 2489.5 KB | 160 | 0 err / 0 warn |
| `Manuka_hair_TexZero` | PD:HairStrands(f=122,g=1.00) + SR:RcasOnly + MN:0.35 + Crisp(s=0.85,t=0.12) + Tier:UltraFastQuad + Wave:FastParabolic | **1.08x / 1.45x** | 56.5 KB | 1296.0 / 2631.1 KB | 160 | 0 err / 0 warn |
| `Manuka_body_TexZero` | SR:RcasOnly + MN:0.35 + Crisp(s=0.85,t=0.12) + Tier:UltraFastQuad | **0.92x / 1.05x** | 56.4 KB | 1105.5 / 2412.7 KB | 160 | 0 err / 0 warn |
| `Manuka_costume_TexZero` | PD:FabricWeave(f=140,g=0.86) + SR:RcasOnly + MN:0.35 + Crisp(s=0.85,t=0.12) + Tier:UltraFastQuad + Wave:FastParabolic | **1.00x / 1.52x** | 59.7 KB | 1318.8 / 2630.3 KB | 160 | 0 err / 0 warn |
| **Total (4 shaders)** | — | — | **229.2 KB** | **4782.6 / 10163.5 KB** | **640** | — |

### Phase 10 SR-CNN Fast5 (1-Layer 96B + MicroNormal, 0.00 MB)
| Material | Phase 9 Pipeline / SR-CNN | UV Repack (Avg / Max) | `_TZ_Blob` | Shader AB (LZ4 / Unc.) | Variants | Compile |
| :--- | :--- | ---: | ---: | ---: | ---: | :--- |
| `Manuka_face_TexZero` | SR-CNN-Fast5(96B)(+0.11dB,152ms) + MN:0.35 + Tier:BalancedFast5 | **1.00x / 1.41x** | 56.5 KB | 1069.3 / 2531.4 KB | 160 | 0 err / 0 warn |
| `Manuka_hair_TexZero` | SR-CNN-Fast5(96B)(+0.22dB,108ms) + MN:0.35 + Tier:BalancedFast5 | **1.08x / 1.45x** | 56.5 KB | 1325.9 / 2718.2 KB | 160 | 0 err / 0 warn |
| `Manuka_body_TexZero` | SR-CNN-Fast5(96B)(+0.30dB,154ms) + MN:0.35 + Tier:BalancedFast5 | **0.92x / 1.05x** | 56.4 KB | 1188.8 / 2455.6 KB | 160 | 0 err / 0 warn |
| `Manuka_costume_TexZero` | SR-CNN-Fast5(96B)(+0.41dB,106ms) + MN:0.35 + Tier:BalancedFast5 | **1.00x / 1.52x** | 59.7 KB | 1517.9 / 2666.6 KB | 160 | 0 err / 0 warn |
| **Total (4 shaders)** | — | — | **229.2 KB** | **5101.9 / 10371.9 KB** | **640** | — |

## 6. Geometry, UV0 Overwrite (`0 UV4`, `578/578 BS`) & Zero-Texture Verification
- **Original Geometry**: `112,444` triangles, `578` BlendShapes, `0` meshes with UV4
- **P9 FULL 1-4**: `112,444` tris (`+0`), `578` BS, `0` UV4 meshes, Remaining Textures: **None (0.00 MB VRAM)**
- **P10 FAST5 1-4**: `112,444` tris (`+0`), `578` BS, `0` UV4 meshes, Remaining Textures: **None (0.00 MB VRAM)**
- **P10 ULTRAQUAD**: `112,444` tris (`+0`), `578` BS, `0` UV4 meshes, Remaining Textures: **None (0.00 MB VRAM)**
- **P10 UQ+CRISP**: `112,444` tris (`+0`), `578` BS, `0` UV4 meshes, Remaining Textures: **None (0.00 MB VRAM)**
- **P10 SRCNN F5**: `112,444` tris (`+0`), `578` BS, `0` UV4 meshes, Remaining Textures: **None (0.00 MB VRAM)**

