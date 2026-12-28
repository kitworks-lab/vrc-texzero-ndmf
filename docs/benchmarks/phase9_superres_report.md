# TexZero NDMF Phase 9 High-Resolution Expression Full-Set Report (MANUKA)

- Unity Version: `2022.3.22f1` | Color Space: `Linear` | GPU: `NVIDIA GeForce RTX 3090 Ti`
- Target Avatar: `MANUKA_lilToon.prefab` (verified locally in `TexZero-Review`, third-party assets strictly excluded from git)
- GPU Timing Methodology: **30 warmup frames + 180 frames × 3 sets median**
- Threading Guarantee: **100% Single-Threaded & Deterministic C#** (zero `Parallel.For` / `Task.Run` / `System.Threading`)
- 6-Column × 5-Row Super-Zoom Comparison Sheet (local only): `F:\earn-bot\unity-review\TexZero-Review\Benchmarks\manuka_phase9_comparison.png`

## 1. Overall Summary (VRAM, Avatar AB, Shader AB, GPU ms, C# Bake/Train ms, Variants & Compile)
| Mode / Preset | Unique VRAM | Unique Tex | Avatar AB (LZ4 / Uncomp.) | Shader AB Total (LZ4 / Unc.) | Variants (Post-Strip) | GPU Frame (1024px Med.) | C# Bake/Train (ms) | UV4 Meshes | Tri / BlendShape | Shader Compile |
| :--- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | :--- |
| **1. Original (2048/1024px)** | **40.00 MB** | 11 | 25.83 / 77.48 MB | — | 3,393 | **1.411 ms** | — | 0 | 112,444 / 578 BS | 0 err / 0 warn |
| **2. Tex2D MaxSize=512** | **3.67 MB** | 11 | 14.07 / 41.15 MB | — | 3,393 | **1.080 ms** | — | 0 | 112,444 / 578 BS | 0 err / 0 warn |
| **3. Phase 7 Base: Anti-Mosaic AVQ (SR OFF)** | **0.00 MB** | 0 | 17.05 / 37.06 MB | 4861.9 / 10262.0 KB | 640 | **0.777 ms** | 18267 ms | 0 | 112,444 / 578 BS | 0 err / 0 warn |
| **4. Phase 9 ①+②+③: Anime4K + RCAS + MicroNormal** | **0.00 MB** | 0 | 17.60 / 37.10 MB | 5322.2 / 10440.0 KB | 640 | **1.042 ms** | 22984 ms | 0 | 112,444 / 578 BS | 0 err / 0 warn |
| **5. Phase 9 ①+②+③+④: + Procedural Micro-Detail** | **0.00 MB** | 0 | 17.54 / 37.10 MB | 5334.0 / 10453.4 KB | 640 | **1.449 ms** | 27211 ms | 0 | 112,444 / 578 BS | 0 err / 0 warn |
| **6. Phase 9 ⑤+③: Tiny SR-CNN (2048px) + MicroNormal** | **0.00 MB** | 0 | 17.45 / 37.09 MB | 5293.3 / 10385.3 KB | 640 | **1.481 ms** | 24347 ms | 0 | 112,444 / 578 BS | 0 err / 0 warn |

## 2. Real 3D GPU Render Fidelity (PSNR / SSIM across All 5 Cameras vs Original 2048/1024px)
| Mode / Preset | Unique VRAM | GPU Median (ms) | Full Body PSNR / SSIM | Upper / Outfit PSNR / SSIM | Face Closeup PSNR / SSIM | Eye / Bangs Zoom PSNR / SSIM | Sleeve Plaid Zoom PSNR / SSIM |
| :--- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| **1. Original (2048/1024px)** | 40.00 MB | 1.411 ms | Reference | Reference | Reference | Reference | Reference |
| **2. Tex2D MaxSize=512** | 3.67 MB | 1.080 ms | 46.20 dB / 0.9986 | 34.67 dB / 0.9739 | 29.78 dB / 0.9080 | 26.66 dB / 0.8496 | 31.44 dB / 0.9391 |
| **3. Phase 7 Base (SR OFF)** | 0.00 MB | 0.777 ms | 40.15 dB / 0.9935 | 34.65 dB / 0.9592 | 30.47 dB / 0.9109 | 27.73 dB / 0.8667 | 32.82 dB / 0.9407 |
| **4. Phase 9 ①+②+③ (A4K+RCAS+MN)** | 0.00 MB | 1.042 ms | 40.09 dB / 0.9934 | 34.28 dB / 0.9565 | 30.29 dB / 0.9072 | 28.01 dB / 0.8672 | 32.88 dB / 0.9448 |
| **5. Phase 9 ①〜④ (+ProcDetail)** | 0.00 MB | 1.449 ms | 40.04 dB / 0.9930 | 34.17 dB / 0.9540 | 30.17 dB / 0.9026 | 27.92 dB / 0.8659 | 32.80 dB / 0.9423 |
| **6. Phase 9 ⑤+③ (Tiny SR-CNN+MN)** | 0.00 MB | 1.481 ms | 40.14 dB / 0.9935 | 34.58 dB / 0.9592 | 30.59 dB / 0.9121 | 27.93 dB / 0.8671 | 33.07 dB / 0.9421 |

## 3. Perceived Sharpness Ratio (Laplacian vs Original = 1.000) & Blockiness / Mosaic Metrics
| Mode / Preset | Upper Sharpness | Face Sharpness | Eye/Bangs Sharpness | Sleeve Sharpness | UV-Space Hair (R4 / R8) | UV-Space Face (R4 / R8) | Eye GradErr / Smooth | Sleeve GradErr / Smooth |
| :--- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| **1. Original (Reference)** | 1.000 | 1.000 | 1.000 | 1.000 | **1.172** / 1.181 | **1.330** / 1.267 | Reference | Reference |
| **2. Tex2D MaxSize=512** | **0.866** | **0.765** | **0.750** | **0.827** | **1.094** / 1.172 | **1.107** / 1.229 | `0.0076` / 0.743 | `0.0046` / 0.867 |
| **3. Phase 7 Base (SR OFF)** | **0.916** | **0.833** | **0.771** | **0.857** | **1.517** / 1.619 | **1.605** / 1.640 | `0.0079` / 0.773 | `0.0050` / 0.901 |
| **4. Phase 9 ①+②+③ (A4K+RCAS+MN)** | **0.976** | **0.938** | **0.934** | **0.970** | **1.524** / 1.612 | **1.601** / 1.634 | `0.0084` / 0.821 | `0.0051` / 0.932 |
| **5. Phase 9 ①〜④ (+ProcDetail)** | **0.980** | **0.944** | **0.936** | **0.975** | **1.518** / 1.605 | **1.592** / 1.624 | `0.0084` / 0.825 | `0.0051` / 0.938 |
| **6. Phase 9 ⑤+③ (Tiny SR-CNN+MN)** | **0.936** | **0.864** | **0.784** | **0.874** | **1.515** / 1.616 | **1.602** / 1.636 | `0.0080` / 0.805 | `0.0050` / 0.928 |

## 4. Per-Material Breakdown (Shader AB, Phase 9 Detail/SR-CNN Gains & Compile Status)
### Phase 7 Base: Anti-Mosaic AVQ + UV0 + BC5 Normal (0.00 MB)
| Material | Phase 9 Pipeline / SR-CNN | UV Repack (Avg / Max) | `_TZ_Blob` | Shader AB (LZ4 / Unc.) | Variants | Compile |
| :--- | :--- | ---: | ---: | ---: | ---: | :--- |
| `Manuka_face_TexZero` | SR OFF (Base AVQ) | **1.00x / 1.41x** | 56.5 KB | 1069.0 / 2515.8 KB | 160 | 0 err / 0 warn |
| `Manuka_hair_TexZero` | SR OFF (Base AVQ) | **1.08x / 1.45x** | 56.5 KB | 1303.6 / 2655.5 KB | 160 | 0 err / 0 warn |
| `Manuka_body_TexZero` | SR OFF (Base AVQ) | **0.92x / 1.05x** | 56.4 KB | 1161.5 / 2437.3 KB | 160 | 0 err / 0 warn |
| `Manuka_costume_TexZero` | SR OFF (Base AVQ) | **1.00x / 1.52x** | 59.7 KB | 1327.8 / 2653.4 KB | 160 | 0 err / 0 warn |
| **Total (4 shaders)** | — | — | **229.2 KB** | **4861.9 / 10262.0 KB** | **640** | — |

### Phase 9 ①+②+③: Anime4K + RCAS + MicroNormal (0.00 MB)
| Material | Phase 9 Pipeline / SR-CNN | UV Repack (Avg / Max) | `_TZ_Blob` | Shader AB (LZ4 / Unc.) | Variants | Compile |
| :--- | :--- | ---: | ---: | ---: | ---: | :--- |
| `Manuka_face_TexZero` | SR:Anime4kEdgeAndRcas + MN:0.35 | **1.00x / 1.41x** | 56.5 KB | 1075.3 / 2549.2 KB | 160 | 0 err / 0 warn |
| `Manuka_hair_TexZero` | SR:Anime4kEdgeAndRcas + MN:0.35 | **1.08x / 1.45x** | 56.5 KB | 1332.7 / 2737.9 KB | 160 | 0 err / 0 warn |
| `Manuka_body_TexZero` | SR:Anime4kEdgeAndRcas + MN:0.35 | **0.92x / 1.05x** | 56.4 KB | 1198.2 / 2470.8 KB | 160 | 0 err / 0 warn |
| `Manuka_costume_TexZero` | SR:Anime4kEdgeAndRcas + MN:0.35 | **1.00x / 1.52x** | 59.7 KB | 1716.0 / 2682.1 KB | 160 | 0 err / 0 warn |
| **Total (4 shaders)** | — | — | **229.2 KB** | **5322.2 / 10440.0 KB** | **640** | — |

### Phase 9 ①+②+③+④: + Procedural Micro-Detail (Auto Face/Skin Protected, 0.00 MB)
| Material | Phase 9 Pipeline / SR-CNN | UV Repack (Avg / Max) | `_TZ_Blob` | Shader AB (LZ4 / Unc.) | Variants | Compile |
| :--- | :--- | ---: | ---: | ---: | ---: | :--- |
| `Manuka_face_TexZero` | SR:Anime4kEdgeAndRcas + MN:0.35 (Face AutoProtect=Off) | **1.00x / 1.41x** | 56.5 KB | 1075.3 / 2549.1 KB | 160 | 0 err / 0 warn |
| `Manuka_hair_TexZero` | PD:HairStrands(f=122,g=1.00) + SR:Anime4kEdgeAndRcas + MN:0.35 | **1.08x / 1.45x** | 56.5 KB | 1338.2 / 2743.8 KB | 160 | 0 err / 0 warn |
| `Manuka_body_TexZero` | SR:Anime4kEdgeAndRcas + MN:0.35 (Body AutoProtect=Off) | **0.92x / 1.05x** | 56.4 KB | 1199.0 / 2471.9 KB | 160 | 0 err / 0 warn |
| `Manuka_costume_TexZero` | PD:FabricWeave(f=140,g=0.86) + SR:Anime4kEdgeAndRcas + MN:0.35 | **1.00x / 1.52x** | 59.7 KB | 1721.5 / 2688.6 KB | 160 | 0 err / 0 warn |
| **Total (4 shaders)** | — | — | **229.2 KB** | **5334.0 / 10453.4 KB** | **640** | — |

### Phase 9 ⑤+③: Tiny SR-CNN (2048px Teacher, 496 B/mat) + MicroNormal (0.00 MB)
| Material | Phase 9 Pipeline / SR-CNN | UV Repack (Avg / Max) | `_TZ_Blob` | Shader AB (LZ4 / Unc.) | Variants | Compile |
| :--- | :--- | ---: | ---: | ---: | ---: | :--- |
| `Manuka_face_TexZero` | SR-CNN(+0.13dB,516ms) + MN:0.35 | **1.00x / 1.41x** | 56.5 KB | 1071.9 / 2536.7 KB | 160 | 0 err / 0 warn |
| `Manuka_hair_TexZero` | SR-CNN(+0.27dB,310ms) + MN:0.35 | **1.08x / 1.45x** | 56.5 KB | 1331.0 / 2727.9 KB | 160 | 0 err / 0 warn |
| `Manuka_body_TexZero` | SR-CNN(Fallback 39.20dB) + MN:0.35 | **0.92x / 1.05x** | 56.4 KB | 1183.9 / 2448.3 KB | 160 | 0 err / 0 warn |
| `Manuka_costume_TexZero` | SR-CNN(+0.75dB,372ms) + MN:0.35 | **1.00x / 1.52x** | 59.7 KB | 1706.5 / 2672.4 KB | 160 | 0 err / 0 warn |
| **Total (4 shaders)** | — | — | **229.2 KB** | **5293.3 / 10385.3 KB** | **640** | — |

## 5. Geometry, UV0 Overwrite (`0 UV4`, `578/578 BS`) & Zero-Texture Verification
- **Original Geometry**: `112,444` triangles, `578` BlendShapes, `0` meshes with UV4
- **P7 BASE AVQ**: `112,444` tris (`+0`), `578` BS, `0` UV4 meshes, Remaining Textures: **None (0.00 MB VRAM)**
- **P9 A4K+RCAS+MN**: `112,444` tris (`+0`), `578` BS, `0` UV4 meshes, Remaining Textures: **None (0.00 MB VRAM)**
- **P9 FULL+DETAIL**: `112,444` tris (`+0`), `578` BS, `0` UV4 meshes, Remaining Textures: **None (0.00 MB VRAM)**
- **P9 SRCNN+MN**: `112,444` tris (`+0`), `578` BS, `0` UV4 meshes, Remaining Textures: **None (0.00 MB VRAM)**

