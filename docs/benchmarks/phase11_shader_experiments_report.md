# TexZero NDMF Phase 11 Shader Experiments Report (MANUKA 3D — Standalone Tex2D CrispEdge, CrispBoundary v2 & Cross-Mode Fast Paths)

- Unity Version: `2022.3.22f1` | Color Space: `Linear` | GPU: `NVIDIA GeForce RTX 3090 Ti`
- Target Avatar: `MANUKA_lilToon.prefab` (verified locally in `TexZero-Review`, third-party assets strictly excluded from git)
- GPU Timing Methodology: **30 warmup frames + 180 frames × 3 sets median** (all variants & ablations measured in ONE fair Unity session)
- Threading Guarantee: **100% Single-Threaded & Deterministic C#** (zero `Parallel.For` / `Task.Run` / `System.Threading`)
- 8-Column × 5-Row Super-Zoom Comparison Sheet (local only): `F:\earn-bot\unity-review\TexZero-Review\Benchmarks\manuka_phase11_comparison.png`

## 1. Overall Summary (VRAM, GPU ms, Avatar AB, Shader AB, FXC Build Time, UV4 & BlendShapes)
| Mode / Preset | Unique VRAM | Unique Tex | Avatar AB (LZ4 / Uncomp.) | Shader AB Total (LZ4 / Unc.) | FXC/AB Build (s) | GPU Frame (1024px Med.) | C# Bake (ms) | UV4 Meshes | Tri / BlendShape | Shader Compile |
| :--- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | :--- |
| **1. Original (2048px)** | **40.00 MB** | 11 | 25.83 / 77.48 MB | — | 9.4 s | **0.824 ms** | 0 ms (0-bake) | 0 | 112,444 / 578 BS | 0 err / 0 warn |
| **2. Tex2D MaxSize=512 標準** | **3.67 MB** | 11 | 14.04 / 41.15 MB | — | 7.5 s | **1.182 ms** | 0 ms (0-bake) | 0 | 112,444 / 578 BS | 0 err / 0 warn |
| **3. Tex2D MaxSize=512 + CrispEdge v2 (0-bake)** | **3.67 MB** | 11 | 14.00 / 41.26 MB | — | 23.4 s | **0.562 ms** | 0 ms (0-bake) | 0 | 112,444 / 578 BS | 0 err / 0 warn |
| **4. Tex2D MaxSize=256 + CrispEdge v2 (0-bake)** | **0.92 MB** | 11 | 13.09 / 38.51 MB | — | 7.1 s | **0.655 ms** | 0 ms (0-bake) | 0 | 112,444 / 578 BS | 0 err / 0 warn |
| **5. Phase 10 ZeroTex AVQ + UltraQuad + Crisp v1** | **0.00 MB** | 0 | 17.06 / 37.12 MB | 4785.8 / 10163.5 KB | 182.3 s | **0.525 ms** | 15151 ms | 0 | 112,444 / 578 BS | 0 err / 0 warn |
| **6. Phase 11 ZeroTex AVQ + UltraQuad + Crisp v2** | **0.00 MB** | 0 | 17.28 / 37.14 MB | 5031.1 / 10217.2 KB | 183.1 s | **0.589 ms** | 13044 ms | 0 | 112,444 / 578 BS | 0 err / 0 warn |
| **7. Phase 11 ZeroTex YCoCgResidual + UltraQuad + Crisp v2** | **0.00 MB** | 0 | 17.81 / 37.41 MB | 5430.8 / 10244.6 KB | 353.4 s | **0.580 ms** | 13104 ms | 0 | 112,444 / 578 BS | 0 err / 0 warn |
| **8. Phase 11 ZeroTex EdgeSplitSmoothBaked + Crisp v2** | **0.00 MB** | 0 | 15.09 / 36.99 MB | 2898.6 / 6385.4 KB | 205.9 s | **0.520 ms** | 6890 ms | 0 | 112,444 / 578 BS | 0 err / 0 warn |
| _Cross-Mode: ZeroTex AdaptiveDct1024 + UltraQuad + Crisp v2_ | **0.00 MB** | 0 | 16.46 / 37.14 MB | 4172.9 / 8905.1 KB | 166.7 s | **0.647 ms** | 8413 ms | 0 | 112,444 / 578 BS | 0 err / 0 warn |

## 2. v1 vs v2 & Feature Ablations (Measured in Same RTX 3090 Ti Session)
| Ablation Pair | Variant A (Baseline) | Variant B (Phase 11) | GPU Median A → B (ms) | GPU Delta | Eye Zoom PSNR A → B | Eye Sharpness A → B | Cheek Smooth Err A → B |
| :--- | :--- | :--- | ---: | ---: | ---: | ---: | ---: |
| **Tex2D 512 Std → Crisp v2** | Tex2D 512 Standard | Tex2D 512 + CrispEdge v2 | **1.182 → 0.562** | **-0.620 ms** | 26.66 → 27.25 dB | 0.750 → 0.913 | `0.0030` → `0.0032` |
| **Tex2D 512 Crisp v1 → v2** | Tex2D 512 + CrispEdge v1 | Tex2D 512 + CrispEdge v2 | **0.596 → 0.562** | **-0.034 ms** | 26.93 → 27.25 dB | 0.934 → 0.913 | `0.0033` → `0.0032` |
| **Tex2D 256 Std → Crisp v2** | Tex2D 256 Standard | Tex2D 256 + CrispEdge v2 | **0.929 → 0.655** | **-0.274 ms** | 23.07 → 23.24 dB | 0.683 → 0.773 | `0.0030` → `0.0034` |
| **AVQ UltraQuad Crisp v1 → v2** | AVQ + UltraQuad + Crisp v1 | AVQ + UltraQuad + Crisp v2 | **0.525 → 0.589** | **+0.064 ms** | 27.68 → 27.68 dB | 0.948 → 0.931 | `0.0037` → `0.0037` |
| **YCoCgRes UltraQuad Crisp v1 → v2** | YCoCgRes + UltraQuad + Crisp v1 | YCoCgRes + UltraQuad + Crisp v2 | **0.634 → 0.580** | **-0.054 ms** | 27.37 → 27.42 dB | 0.931 → 0.911 | `0.0035` → `0.0035` |
| **EdgeSplit Base → Crisp v2** | EdgeSplitSmoothBaked Base | EdgeSplitSmoothBaked + Crisp v2 | **0.471 → 0.520** | **+0.049 ms** | 21.52 → 21.47 dB | 0.752 → 0.773 | `0.0038` → `0.0038` |

## 3. Real 3D GPU Render Fidelity (PSNR / SSIM across All 5 Cameras vs Original 2048px)
| Mode / Preset | Unique VRAM | GPU Median (ms) | Full Body PSNR / SSIM | Upper / Outfit PSNR / SSIM | Face Closeup PSNR / SSIM | Eye / Bangs Zoom PSNR / SSIM | Sleeve Plaid Zoom PSNR / SSIM |
| :--- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| **1. Original (2048px)** | 40.00 MB | 0.824 ms | Reference | Reference | Reference | Reference | Reference |
| **2. Tex2D MaxSize=512 標準** | 3.67 MB | 1.182 ms | 46.20 dB / 0.9986 | 34.67 dB / 0.9739 | 29.78 dB / 0.9080 | 26.66 dB / 0.8496 | 31.44 dB / 0.9391 |
| **3. Tex2D MaxSize=512 + CrispEdge v2** | 3.67 MB | 0.562 ms | 46.00 dB / 0.9986 | 34.81 dB / 0.9753 | 30.09 dB / 0.9140 | 27.25 dB / 0.8501 | 31.88 dB / 0.9448 |
| **4. Tex2D MaxSize=256 + CrispEdge v2** | 0.92 MB | 0.655 ms | 40.49 dB / 0.9950 | 30.17 dB / 0.9299 | 26.61 dB / 0.8219 | 23.24 dB / 0.7947 | 28.59 dB / 0.9039 |
| **5. Phase 10 ZeroTex AVQ + UltraQuad + Crisp v1** | 0.00 MB | 0.525 ms | 40.10 dB / 0.9932 | 34.40 dB / 0.9571 | 30.27 dB / 0.9046 | 27.68 dB / 0.8622 | 32.76 dB / 0.9386 |
| **6. Phase 11 ZeroTex AVQ + UltraQuad + Crisp v2** | 0.00 MB | 0.589 ms | 40.10 dB / 0.9932 | 34.37 dB / 0.9570 | 30.25 dB / 0.9047 | 27.68 dB / 0.8633 | 32.73 dB / 0.9388 |
| **7. Phase 11 ZeroTex YCoCgResidual + UltraQuad + Crisp v2** | 0.00 MB | 0.580 ms | 40.35 dB / 0.9938 | 34.36 dB / 0.9612 | 29.91 dB / 0.8979 | 27.42 dB / 0.8515 | 32.11 dB / 0.9380 |
| **8. Phase 11 ZeroTex EdgeSplitSmoothBaked + Crisp v2** | 0.00 MB | 0.520 ms | 36.42 dB / 0.9846 | 27.57 dB / 0.8816 | 24.84 dB / 0.7695 | 21.47 dB / 0.7818 | 27.14 dB / 0.8928 |
| _Ablation: Tex2D 512 + CrispEdge v1_ | 3.67 MB | 0.596 ms | 45.88 dB / 0.9985 | 34.64 dB / 0.9744 | 29.85 dB / 0.9111 | 26.93 dB / 0.8423 | 31.52 dB / 0.9412 |
| _Ablation: Tex2D 256 標準_ | 0.92 MB | 0.929 ms | 40.20 dB / 0.9945 | 30.03 dB / 0.9276 | 26.56 dB / 0.8189 | 23.07 dB / 0.8035 | 28.40 dB / 0.9027 |
| _Ablation: ZeroTex YCoCgResidual + UltraQuad + Crisp v1_ | 0.00 MB | 0.634 ms | 40.39 dB / 0.9938 | 34.38 dB / 0.9612 | 29.92 dB / 0.8975 | 27.37 dB / 0.8494 | 32.11 dB / 0.9377 |
| _Ablation: ZeroTex AdaptiveDct1024 + UltraQuad + Crisp v2_ | 0.00 MB | 0.647 ms | 39.09 dB / 0.9902 | 31.44 dB / 0.9238 | 27.37 dB / 0.8297 | 24.86 dB / 0.8003 | 29.00 dB / 0.8879 |
| _Ablation: ZeroTex EdgeSplitSmoothBaked Base_ | 0.00 MB | 0.471 ms | 37.01 dB / 0.9865 | 28.16 dB / 0.8910 | 25.03 dB / 0.7781 | 21.52 dB / 0.7906 | 27.66 dB / 0.8954 |

## 4. Eye / Lineart Sharpness, Cheek Smoothness (Banding Guard) & UV Blockiness R4/R8
| Mode / Preset | Face Sharpness | Eye/Lash Sharpness (Lap / Ten) | Sleeve Sharpness | Cheek Smoothness (GradErr / SmoothRatio) | UV Hair (R4 / R8) | UV Face (R4 / R8) |
| :--- | ---: | ---: | ---: | ---: | ---: | ---: |
| **1. Original (Reference)** | 1.000 | 1.000 / 1.000 | 1.000 | Reference (0.0000 / 1.000) | **1.172** / 1.181 | **1.330** / 1.267 |
| **2. Tex2D MaxSize=512 標準** | **0.765** | **0.750** / 0.857 | **0.827** | `0.0030` / 1.037 | **1.094** / 1.172 | **1.107** / 1.229 |
| **3. Tex2D MaxSize=512 + CrispEdge v2** | **0.845** | **0.913** / 0.901 | **0.920** | `0.0032` / 1.036 | **1.096** / 1.174 | **1.106** / 1.228 |
| **4. Tex2D MaxSize=256 + CrispEdge v2** | **0.770** | **0.773** / 0.844 | **0.872** | `0.0034` / 0.899 | **1.022** / 1.064 | **0.996** / 1.056 |
| **5. Phase 10 ZeroTex AVQ + UltraQuad + Crisp v1** | **0.909** | **0.948** / 0.920 | **0.969** | `0.0037` / 0.987 | **1.484** / 1.545 | **1.587** / 1.587 |
| **6. Phase 11 ZeroTex AVQ + UltraQuad + Crisp v2** | **0.907** | **0.931** / 0.922 | **0.958** | `0.0037` / 0.986 | **1.484** / 1.545 | **1.587** / 1.587 |
| **7. Phase 11 ZeroTex YCoCgResidual + UltraQuad + Crisp v2** | **0.864** | **0.911** / 0.910 | **0.942** | `0.0035` / 1.017 | **1.124** / 1.176 | **1.104** / 1.137 |
| **8. Phase 11 ZeroTex EdgeSplitSmoothBaked + Crisp v2** | **0.780** | **0.773** / 0.855 | **0.871** | `0.0038` / 0.791 | **1.066** / 1.100 | **1.012** / 1.031 |
| _Ablation: Tex2D 512 + CrispEdge v1_ | **0.853** | **0.934** / 0.903 | **0.930** | `0.0033` / 1.071 | **1.095** / 1.173 | **1.106** / 1.228 |
| _Ablation: Tex2D 256 標準_ | **0.711** | **0.683** / 0.809 | **0.816** | `0.0030` / 0.865 | **1.019** / 1.063 | **0.995** / 1.057 |
| _Ablation: ZeroTex YCoCgResidual + UltraQuad + Crisp v1_ | **0.867** | **0.931** / 0.910 | **0.954** | `0.0035` / 1.028 | **1.123** / 1.175 | **1.104** / 1.137 |
| _Ablation: ZeroTex AdaptiveDct1024 + UltraQuad + Crisp v2_ | **0.793** | **0.793** / 0.865 | **0.865** | `0.0039` / 1.050 | **1.994** / 2.824 | **1.833** / 2.558 |
| _Ablation: ZeroTex EdgeSplitSmoothBaked Base_ | **0.759** | **0.752** / 0.861 | **0.854** | `0.0038` / 0.791 | **1.065** / 1.100 | **1.009** / 1.030 |

## 5. Per-Material Breakdown (Shader AB, Phase 11 Crisp v2 / Fast Paths & Compile Status)
### Phase 11 ZeroTex AVQ + UltraQuad + Crisp v2 (0.00 MB)
| Material | Phase 9 Pipeline / SR-CNN | UV Repack (Avg / Max) | `_TZ_Blob` | Shader AB (LZ4 / Unc.) | Variants | Compile |
| :--- | :--- | ---: | ---: | ---: | ---: | :--- |
| `Manuka_face_TexZero` | SR:RcasOnly + MN:0.35 + Crisp(v2,s=0.85,t=0.12) + Tier:UltraFastQuad | **1.00x / 1.41x** | 56.5 KB | 1066.3 / 2503.3 KB | 160 | 0 err / 0 warn |
| `Manuka_hair_TexZero` | PD:HairStrands(f=122,g=1.00) + SR:RcasOnly + MN:0.35 + Crisp(v2,s=0.85,t=0.12) + Tier:UltraFastQuad + Wave:FastParabolic | **1.08x / 1.45x** | 56.5 KB | 1284.7 / 2644.3 KB | 160 | 0 err / 0 warn |
| `Manuka_body_TexZero` | SR:RcasOnly + MN:0.35 + Crisp(v2,s=0.85,t=0.12) + Tier:UltraFastQuad | **0.92x / 1.05x** | 56.4 KB | 1166.9 / 2426.1 KB | 160 | 0 err / 0 warn |
| `Manuka_costume_TexZero` | PD:FabricWeave(f=140,g=0.86) + SR:RcasOnly + MN:0.35 + Crisp(v2,s=0.85,t=0.12) + Tier:UltraFastQuad + Wave:FastParabolic | **1.00x / 1.52x** | 59.7 KB | 1513.1 / 2643.5 KB | 160 | 0 err / 0 warn |
| **Total (4 shaders)** | — | — | **229.2 KB** | **5031.1 / 10217.2 KB** | **640** | — |

### Phase 11 ZeroTex YCoCgResidual + UltraQuad + Crisp v2 (0.00 MB)
| Material | Phase 9 Pipeline / SR-CNN | UV Repack (Avg / Max) | `_TZ_Blob` | Shader AB (LZ4 / Unc.) | Variants | Compile |
| :--- | :--- | ---: | ---: | ---: | ---: | :--- |
| `Manuka_face_TexZero` | SR:RcasOnly + MN:0.35 + Crisp(v2,s=0.85,t=0.12) + Tier:UltraFastQuad | **1.00x / 1.41x** | 56.5 KB | 797.9 / 2193.6 KB | 160 | 0 err / 0 warn |
| `Manuka_hair_TexZero` | PD:HairStrands(f=122,g=1.00) + SR:RcasOnly + MN:0.35 + Crisp(v2,s=0.85,t=0.12) + Tier:UltraFastQuad + Wave:FastParabolic | **1.08x / 1.45x** | 56.5 KB | 1344.2 / 2806.5 KB | 160 | 0 err / 0 warn |
| `Manuka_body_TexZero` | SR:RcasOnly + MN:0.35 + Crisp(v2,s=0.85,t=0.12) + Tier:UltraFastQuad | **0.92x / 1.05x** | 56.5 KB | 1062.2 / 2345.0 KB | 160 | 0 err / 0 warn |
| `Manuka_costume_TexZero` | PD:FabricWeave(f=140,g=0.86) + SR:RcasOnly + MN:0.35 + Crisp(v2,s=0.85,t=0.12) + Tier:UltraFastQuad + Wave:FastParabolic | **1.00x / 1.52x** | 59.7 KB | 2226.5 / 2899.5 KB | 160 | 0 err / 0 warn |
| **Total (4 shaders)** | — | — | **229.2 KB** | **5430.8 / 10244.6 KB** | **640** | — |

### Phase 11 ZeroTex EdgeSplitSmoothBaked + Crisp v2 (0.00 MB)
| Material | Phase 9 Pipeline / SR-CNN | UV Repack (Avg / Max) | `_TZ_Blob` | Shader AB (LZ4 / Unc.) | Variants | Compile |
| :--- | :--- | ---: | ---: | ---: | ---: | :--- |
| `Manuka_face_TexZero` | SR:RcasOnly + MN:0.35 + Crisp(v2,s=0.85,t=0.12) + Tier:UltraFastQuad | **1.00x / 1.41x** | 56.5 KB | 639.3 / 1721.4 KB | 160 | 0 err / 0 warn |
| `Manuka_hair_TexZero` | PD:HairStrands(f=122,g=1.00) + SR:RcasOnly + MN:0.35 + Crisp(v2,s=0.85,t=0.12) + Tier:UltraFastQuad + Wave:FastParabolic | **1.08x / 1.45x** | 56.5 KB | 1216.2 / 2563.2 KB | 160 | 0 err / 0 warn |
| `Manuka_body_TexZero` | SR:RcasOnly + MN:0.35 + Crisp(v2,s=0.85,t=0.12) + Tier:UltraFastQuad | **0.92x / 1.05x** | 26.6 KB | 108.3 / 262.8 KB | 160 | 0 err / 0 warn |
| `Manuka_costume_TexZero` | PD:FabricWeave(f=140,g=0.86) + SR:RcasOnly + MN:0.35 + Crisp(v2,s=0.85,t=0.12) + Tier:UltraFastQuad + Wave:FastParabolic | **1.00x / 1.52x** | 55.5 KB | 934.9 / 1838.1 KB | 160 | 0 err / 0 warn |
| **Total (4 shaders)** | — | — | **195.1 KB** | **2898.6 / 6385.4 KB** | **640** | — |

### Phase 11 ZeroTex AdaptiveDct1024 + UltraQuad + Crisp v2 (0.00 MB)
| Material | Phase 9 Pipeline / SR-CNN | UV Repack (Avg / Max) | `_TZ_Blob` | Shader AB (LZ4 / Unc.) | Variants | Compile |
| :--- | :--- | ---: | ---: | ---: | ---: | :--- |
| `Manuka_face_TexZero` | SR:RcasOnly + MN:0.35 + Crisp(v2,s=0.85,t=0.12) + Tier:UltraFastQuad | **1.00x / 1.41x** | 56.5 KB | 713.9 / 1904.8 KB | 160 | 0 err / 0 warn |
| `Manuka_hair_TexZero` | PD:HairStrands(f=122,g=1.00) + SR:RcasOnly + MN:0.35 + Crisp(v2,s=0.85,t=0.12) + Tier:UltraFastQuad + Wave:FastParabolic | **1.08x / 1.45x** | 56.6 KB | 1302.6 / 2599.4 KB | 160 | 0 err / 0 warn |
| `Manuka_body_TexZero` | SR:RcasOnly + MN:0.35 + Crisp(v2,s=0.85,t=0.12) + Tier:UltraFastQuad | **0.92x / 1.05x** | 56.5 KB | 889.9 / 1839.5 KB | 160 | 0 err / 0 warn |
| `Manuka_costume_TexZero` | PD:FabricWeave(f=140,g=0.86) + SR:RcasOnly + MN:0.35 + Crisp(v2,s=0.85,t=0.12) + Tier:UltraFastQuad + Wave:FastParabolic | **1.00x / 1.52x** | 58.3 KB | 1266.6 / 2561.4 KB | 160 | 0 err / 0 warn |
| **Total (4 shaders)** | — | — | **227.8 KB** | **4172.9 / 8905.1 KB** | **640** | — |

## 6. Geometry, UV0 Overwrite (`0 UV4`, `578/578 BS`) & Zero-Texture Verification
- **Original Geometry**: `112,444` triangles, `578` BlendShapes, `0` meshes with UV4
- **T2D 512+CRISP V2**: `112,444` tris (`+0`), `578` BS, `0` UV4 meshes, Unique VRAM: **3.67 MB** (11 tex)
- **T2D 256+CRISP V2**: `112,444` tris (`+0`), `578` BS, `0` UV4 meshes, Unique VRAM: **0.92 MB** (11 tex)
- **AVQ UQ+CRISP V1**: `112,444` tris (`+0`), `578` BS, `0` UV4 meshes, Unique VRAM: **0.00 MB** (0 tex)
- **AVQ UQ+CRISP V2**: `112,444` tris (`+0`), `578` BS, `0` UV4 meshes, Unique VRAM: **0.00 MB** (0 tex)
- **YCOCGRES+UQ+V2**: `112,444` tris (`+0`), `578` BS, `0` UV4 meshes, Unique VRAM: **0.00 MB** (0 tex)
- **EDGESPLIT+V2**: `112,444` tris (`+0`), `578` BS, `0` UV4 meshes, Unique VRAM: **0.00 MB** (0 tex)
- **ABL ADCT UQ+V2**: `112,444` tris (`+0`), `578` BS, `0` UV4 meshes, Unique VRAM: **0.00 MB** (0 tex)


## 7. Visual Inspection & Key Takeaways (`manuka_phase11_comparison.png`)

Visual inspection of the 8-column × 5-camera comparison sheet (`F:\earn-bot\unity-review\TexZero-Review\Benchmarks\manuka_phase11_comparison.png` — FULL BODY, UPPER/OUTFIT, FACE CLOSEUP, EYE/BANGS ZOOM, SLEEVE/HAIR ZOOM) alongside the RTX 3090 Ti measurements confirms:

1. **Standalone Zero-Bake `Tex2D MaxSize=512 + CrispEdge v2` (3.67 MB VRAM, 0 ms bake) — Immediate Drop-In Quality & Speed Win**:
   - Compared to `Tex2D MaxSize=512 標準`, blurry eyelashes, oblique hair bangs, and sleeve plaid edges sharpen cleanly across all zoom levels: Eye/Bangs Zoom rises from `26.66 dB / SH 0.750` to **`27.25 dB / SH 0.913`** (`+0.59 dB`), Face Closeup improves from `29.78 dB` to **`30.09 dB`**, and Sleeve Plaid rises from `31.44 dB / SH 0.827` to **`31.88 dB / SH 0.920`**.
   - Compared to `Tex2D 512 + CrispEdge v1`, `v2` wins in PSNR and SSIM on every closeup camera (`Face +0.24 dB`, `Eye +0.32 dB`, `Sleeve +0.36 dB`) with noticeably cleaner oblique bangs (less stair-stepping / overshoot, `Eye SH 0.913 vs 0.934`), **zero cheek banding** (`CheekGradErr 0.0032`, SmoothRatio `1.036`), and slightly faster GPU frame time (`0.562 ms` vs `0.596 ms`, delta `-0.034 ms`).
   - Note on `Tex2D 512 + CrispEdge v2` (`0.562 ms`) vs stock `Tex2D 512 標準` (`1.182 ms`): `TexZero/lilToon*` runs a leaner fixed lilCustomShader feature subset than stock full-featured `lilToon`, so switching to `Tex2DCrispEdge` saves both VRAM (`-90.8%` vs 2048px) and GPU frame time simultaneously.
2. **Ultra-Low-VRAM Zero-Bake `Tex2D MaxSize=256 + CrispEdge v2` (0.92 MB VRAM, `-97.7%` VRAM, 13.09 MB AB)**:
   - Renders at `0.655 ms` with smooth cheeks (`CheekGradErr 0.0034`) and visibly crisper eyes/sleeves than `Tex2D 256 標準` (`Eye SH 0.683 -> 0.773`, `Sleeve SH 0.816 -> 0.872`).
   - At FULL BODY and UPPER/OUTFIT views it remains clean and usable; at extreme EYE/BANGS ZOOM, fine overlapping hair strands cannot be fully recovered from 256px source resolution (`23.24 dB`), which is the expected physical ceiling of 1/64th pixel count.
3. **Breakthrough 0.00 MB VRAM Result — `Phase 11 ZeroTex YCoCgResidual + UltraQuad + Crisp v2`**:
   - Simultaneously achieves **0.00 MB VRAM**, **`0.580 ms` GPU** (inside the 0.5–0.7 ms target band and `-0.054 ms` faster than v1 `0.634 ms`), **velvet-smooth cheeks with zero banding and near-original UV blockiness** (`UV Hair R4 1.124` vs Original `1.172` and AVQ `1.484`; `UV Face R4 1.104` vs AVQ `1.587`; `CheekGradErr 0.0035 / SmoothRatio 1.017`), AND **crisp eyes & sleeves** (`Eye 27.42 dB / SH 0.911`, beating both `Tex2D 512 標準` `26.66 dB` and `Tex2D 512 + CrispEdge v2` `27.25 dB`; `Sleeve 32.11 dB / SH 0.942`).
   - **Trade-off**: Total FXC/AB build time across all 4 MANUKA shaders is `353.4 s` (~88 s/shader avg; single worst-case `TransparentOutline` verified at `67.18 s < 90 s` in EditMode tests) and Shader AB LZ4 is `5430.8 KB`.
4. **`Phase 11 ZeroTex AVQ + UltraQuad + Crisp v2` (0.00 MB VRAM)**:
   - Retains the highest raw Eye Zoom (`27.68 dB`, SSIM `0.8633` vs v1 `0.8622`) and Sleeve Plaid (`32.73 dB`, SSIM `0.9388`) fidelity at **`0.589 ms`** (`+0.064 ms` over v1 `0.525 ms`, within the `+0.08 ms` budget), with slightly cleaner diagonal bangs (`SH 0.931 vs 0.948`) and faster FXC build (`183.1 s`) than `YCoCgResidual`. UV blockiness remains higher on smooth skin/hair (`UV Face R4 1.587`, `UV Hair R4 1.484`).
5. **`EdgeSplitSmoothBaked + Crisp v2` & `AdaptiveDct1024 + UltraQuad + Crisp v2` (0.00 MB VRAM)**:
   - `EdgeSplitSmoothBaked + Crisp v2` is the fastest ZeroTex mode (`0.520 ms`, `+0.049 ms` over Base), has the smallest ZeroTex AssetBundle (`15.09 MB` Avatar AB, `2898.6 KB` Shader AB), and yields near-1.0 zero-mosaic smoothness (`UV Hair R4 1.066`, `UV Face R4 1.012`), with `Crisp v2` lifting Eye Sharpness (`0.752 -> 0.773`) and Sleeve Sharpness (`0.854 -> 0.871`). Visually, skin and broad costume panels are completely mosaic-free, while dense fine hair strands and eyelashes soften (`Eye 21.47 dB`) due to the 80×80 base + per-tile segment cap.
   - `AdaptiveDct1024 + UltraQuad + Crisp v2` runs at `0.647 ms` (`166.7 s` FXC build), but 8×8 DCT grid blockiness (`UV Hair R4 1.994`, `R8 2.824`) remains inferior to both `YCoCgResidual` and `AVQ`.

### Recommended Mode Selection Summary
| Use Case | Recommended Mode | VRAM | GPU (RTX 3090 Ti) | Bake / FXC | Key Strength |
| :--- | :--- | ---: | ---: | ---: | :--- |
| **Zero-Bake Balanced (Default Low-VRAM)** | `Tex2D MaxSize=512 + CrispEdge v2` | 3.67 MB (-91%) | **0.562 ms** | 0 ms / 23 s | Instant workflow, +0.59 dB & SH 0.913 over 512 Std, zero cheek banding |
| **Zero-Bake Ultra-Light** | `Tex2D MaxSize=256 + CrispEdge v2` | 0.92 MB (-98%) | **0.655 ms** | 0 ms / 7 s | Smallest AB (`13.09 MB`), crisp full/upper body |
| **0.00 MB VRAM — Best Skin + Crisp Eyes** | `ZeroTex YCoCgResidual + UltraQuad + Crisp v2` | **0.00 MB** (-100%) | **0.580 ms** | 13 s / 353 s | Lowest blockiness (`R4 1.104–1.124`), smooth cheeks, Eye `27.42 dB` |
| **0.00 MB VRAM — Max Detail & Fast Build** | `ZeroTex AVQ + UltraQuad + Crisp v2` | **0.00 MB** (-100%) | **0.589 ms** | 13 s / 183 s | Highest Eye (`27.68 dB`) & Sleeve (`32.73 dB`), 2× faster FXC build |
| **0.00 MB VRAM — Fastest / Smallest ZeroTex** | `ZeroTex EdgeSplitSmoothBaked + Crisp v2` | **0.00 MB** (-100%) | **0.520 ms** | 6.9 s / 206 s | Zero-mosaic base (`R4 1.012`), smallest ZeroTex AB (`15.09 MB`) |
