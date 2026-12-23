# TexZero NDMF Phase 6 Real-Avatar Optimization & Compression Breakthrough Report (MANUKA)

- Unity Version: `2022.3.22f1` | Color Space: `Linear` | GPU: `NVIDIA GeForce RTX 3090 Ti`
- Target Avatar: `MANUKA_lilToon.prefab` (verified locally in `TexZero-Review`, third-party assets strictly excluded from git)
- GPU Timing Methodology: **30 warmup frames + 180 frames × 3 sets median** (stable RTX 3090 Ti measurement)
- Threading Guarantee: **100% Single-Threaded & Deterministic C#** (zero `Parallel.For` / `Task.Run` / `System.Threading`)
- 6-Column × 5-Row Visual Comparison Sheet (local only): `F:\earn-bot\unity-review\TexZero-Review\Benchmarks\manuka_phase6_comparison.png`

## 1. Phase 5 (`f0eb99b`) vs Phase 6 Overall Summary (VRAM, GPU ms, C# Pre-Bake ms, Variants, Shader AB & Avatar AB)
| Mode / Preset | Unique VRAM | Unique Tex | Avatar AB (LZ4 / Uncomp.) | Shader AB Total (LZ4 / Unc.) | Variants (Post-Strip) | GPU Frame (1024px Med.) | C# Pre-Bake (ms) | UV4 Meshes | Tri / BlendShape | Shader Compile |
| :--- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | :--- |
| _Phase 5 Baseline (`f0eb99b`: AVQ1K + UV3)_ | _0.00 MB_ | _0_ | _26.35 / 55.38 MB_ | _6154.6 / 13857.8 KB_ | _792_ | _1.346 ms (90f)_ | _—_ | _All UV3_ | _112,444 / 578 BS_ | _0 err / 0 warn_ |
| **Original (2048/1024px)** | **40.00 MB** | 11 | 25.84 / 77.48 MB | — | 3,393 | **0.679 ms** | — | 0 | 112,444 / 578 BS | 0 err / 0 warn |
| **Tex2D MaxSize=512 (Baseline)** | **3.67 MB** | 11 | 14.03 / 41.15 MB | — | 3,393 | **0.851 ms** | — | 0 | 112,444 / 578 BS | 0 err / 0 warn |
| **Phase 5 Config Ref (AVQ + UV3 + NoLowStrip)** | **0.00 MB** | 0 | 22.37 / 37.82 MB | 9743.5 / 14090.1 KB | 704 | **0.654 ms** | 9130 ms | 20 | 112,444 / 578 BS | 0 err / 0 warn |
| **Phase 6 Enhanced AdaptiveVqBc1_1024 + UV0 + BC5 (0 MB)** | **0.00 MB** | 0 | 19.15 / 36.96 MB | 6973.6 / 11114.5 KB | 640 | **0.667 ms** | 16732 ms | 0 | 112,444 / 578 BS | 0 err / 0 warn |
| **Phase 6 New YCoCgResidual1024 + UV0 + BC5 (0 MB)** | **0.00 MB** | 0 | 19.41 / 37.14 MB | 7274.3 / 10964.5 KB | 640 | **0.494 ms** | 11467 ms | 0 | 112,444 / 578 BS | 0 err / 0 warn |
| **Phase 6 Practical Hybrid (Face KeepTex + Others 0 MB)** | **12.00 MB** | 4 | 20.21 / 51.97 MB | 6082.6 / 9273.0 KB | 560 | **0.536 ms** | 9135 ms | 0 | 112,444 / 578 BS | 0 err / 0 warn |

## 2. Real 3D GPU Render Fidelity (PSNR / SSIM vs Original 2048/1024px Render)
| Mode / Preset | Unique VRAM | GPU Median (ms) | Full Body PSNR / SSIM | Upper / Outfit PSNR / SSIM | Face Closeup PSNR / SSIM | Eye / Bangs Zoom PSNR / SSIM | Sleeve Plaid Zoom PSNR / SSIM |
| :--- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| _Phase 5 Baseline (`f0eb99b`: AVQ1K + UV3)_ | _0.00 MB_ | _1.346 ms_ | _39.44 dB / 0.9922_ | _33.57 dB / 0.9485_ | _29.82 dB / 0.8966_ | _26.85 dB / 0.8465_ | _31.40 dB / 0.9290_ |
| **Original** | 40.00 MB | 0.679 ms | Reference | Reference | Reference | Reference | Reference |
| **Tex2D MaxSize=512 (Baseline)** | 3.67 MB | 0.851 ms | 46.20 dB / 0.9986 | 34.67 dB / 0.9739 | 29.78 dB / 0.9080 | 26.66 dB / 0.8496 | 31.44 dB / 0.9391 |
| **Phase 5 Config Ref (AVQ + UV3)** | 0.00 MB | 0.654 ms | 39.90 dB / 0.9933 | 34.43 dB / 0.9583 | 30.35 dB / 0.9080 | 27.60 dB / 0.8608 | 32.48 dB / 0.9395 |
| **Phase 6 Enhanced AdaptiveVqBc1_1024 + UV0 + BC5 (0 MB)** | 0.00 MB | 0.667 ms | 40.07 dB / 0.9934 | 34.61 dB / 0.9593 | 30.44 dB / 0.9091 | 27.81 dB / 0.8597 | 32.76 dB / 0.9398 |
| **Phase 6 New YCoCgResidual1024 + UV0 + BC5 (0 MB)** | 0.00 MB | 0.494 ms | 40.34 dB / 0.9940 | 34.52 dB / 0.9622 | 29.93 dB / 0.9004 | 27.30 dB / 0.8467 | 32.33 dB / 0.9404 |
| **Phase 6 Practical Hybrid (Face KeepTex + Others 0 MB)** | 12.00 MB | 0.536 ms | 40.56 dB / 0.9938 | 34.64 dB / 0.9594 | 30.90 dB / 0.9148 | 28.09 dB / 0.8695 | 32.77 dB / 0.9402 |

## 3. Per-Material Breakdown (Blob Size, Variants, Shader AB, Baked Slots & UV Repack Density)
### Phase 6 Enhanced AdaptiveVqBc1_1024 + UV0 + BC5 Normal (0.00 MB)
| Material | 1024px Tiles (% Active) | Tile Distribution | UV Repack Density (Avg / Max) | `_TZ_Blob` | Shader AB (LZ4 / Unc.) | Variants | Compile |
| :--- | ---: | :--- | ---: | ---: | ---: | ---: | :--- |
| `Manuka_face_TexZero` | **37.3%** | L2(1024px)=30%(309) / L1(512px)=47%(484) / L0(Solid)=23%(231) | **1.00x / 1.41x** | 56.5 KB | 1176.6 / 2681.9 KB | 160 | 0 err / 0 warn |
| `Manuka_hair_TexZero` | **33.6%** | L2(1024px)=32%(323) / L1(512px)=62%(638) / L0(Solid)=6%(63) | **1.08x / 1.45x** | 56.5 KB | 1954.4 / 2906.2 KB | 160 | 0 err / 0 warn |
| `Manuka_body_TexZero` | **56.8%** | L2(1024px)=44%(449) / L1(512px)=33%(342) / L0(Solid)=23%(233) | **0.92x / 1.05x** | 56.4 KB | 1283.0 / 2625.5 KB | 160 | 0 err / 0 warn |
| `Manuka_costume_TexZero` | **44.3%** | L2(1024px)=40%(407) / L1(512px)=50%(510) / L0(Solid)=10%(107) | **1.00x / 1.52x** | 59.7 KB | 2559.6 / 2900.9 KB | 160 | 0 err / 0 warn |
| **Total (4 shaders)** | — | — | — | **229.2 KB** | **6973.6 / 11114.5 KB** | **640** | — |

### Phase 6 New YCoCgResidual1024 + UV0 + BC5 Normal (0.00 MB)
| Material | 1024px Tiles (% Active) | Tile Distribution | UV Repack Density (Avg / Max) | `_TZ_Blob` | Shader AB (LZ4 / Unc.) | Variants | Compile |
| :--- | ---: | :--- | ---: | ---: | ---: | ---: | :--- |
| `Manuka_face_TexZero` | **8.7%** | Base=64px RGB888 | L2(1024px)=7%(72) / L1(512px)=40%(406) / L0(Base)=53%(546) | **1.00x / 1.41x** | 56.5 KB | 955.1 / 2380.6 KB | 160 | 0 err / 0 warn |
| `Manuka_hair_TexZero` | **7.5%** | Base=64px RGB888 | L2(1024px)=7%(72) / L1(512px)=81%(832) / L0(Base)=12%(120) | **1.08x / 1.45x** | 56.5 KB | 2100.9 / 2954.5 KB | 160 | 0 err / 0 warn |
| `Manuka_body_TexZero` | **12.9%** | Base=80px RGB888 | L2(1024px)=10%(102) / L1(512px)=62%(636) / L0(Base)=28%(286) | **0.92x / 1.05x** | 56.5 KB | 1241.5 / 2542.9 KB | 160 | 0 err / 0 warn |
| `Manuka_costume_TexZero` | **16.7%** | Base=64px RGB888 | L2(1024px)=15%(153) / L1(512px)=65%(662) / L0(Base)=20%(209) | **1.00x / 1.52x** | 59.7 KB | 2976.9 / 3086.5 KB | 160 | 0 err / 0 warn |
| **Total (4 shaders)** | — | — | — | **229.2 KB** | **7274.3 / 10964.5 KB** | **640** | — |

### Phase 6 Practical Hybrid (Face KeepTex + Others 0.00 MB)
| Material | 1024px Tiles (% Active) | Tile Distribution | UV Repack Density (Avg / Max) | `_TZ_Blob` | Shader AB (LZ4 / Unc.) | Variants | Compile |
| :--- | ---: | :--- | ---: | ---: | ---: | ---: | :--- |
| `Manuka_option_TexZero` | **51.1%** | L2(1024px)=42%(428) / L1(512px)=5%(53) / L0(Solid)=53%(543) | **3.33x / 4.51x** | 56.4 KB | 326.9 / 923.1 KB | 80 | 0 err / 0 warn |
| `Manuka_hair_TexZero` | **33.6%** | L2(1024px)=32%(323) / L1(512px)=62%(638) / L0(Solid)=6%(63) | **1.08x / 1.45x** | 56.5 KB | 1955.0 / 2906.0 KB | 160 | 0 err / 0 warn |
| `Manuka_body_TexZero` | **12.9%** | Base=80px RGB888 | L2(1024px)=10%(102) / L1(512px)=62%(636) / L0(Base)=28%(286) | **0.92x / 1.05x** | 56.5 KB | 1241.5 / 2542.9 KB | 160 | 0 err / 0 warn |
| `Manuka_costume_TexZero` | **44.3%** | L2(1024px)=40%(407) / L1(512px)=50%(510) / L0(Solid)=10%(107) | **1.00x / 1.52x** | 59.7 KB | 2559.3 / 2900.9 KB | 160 | 0 err / 0 warn |
| **Total (4 shaders)** | — | — | — | **229.2 KB** | **6082.6 / 9273.0 KB** | **560** | — |

## 4. Geometry, UV0 Overwrite (`mesh.uv4` Empty) & Remaining Textures Verification
- **Original Geometry**: `112,444` triangles, `578` BlendShapes, `0` meshes with UV4
- **Phase 5 Config Ref (UV3)**: `112,444` tris (`+0`), `578` BlendShapes, **`20` meshes with UV4**
- **Phase 6 Enhanced AVQ + UV0**: `112,444` tris (`+0`), `578` BlendShapes (100% preserved!), **`0` meshes with UV4 (0 bytes mesh overhead!)**
- **Phase 6 New YCoCgResidual1024 + UV0**: `112,444` tris (`+0`), `578` BlendShapes (100% preserved!), **`0` meshes with UV4 (0 bytes mesh overhead!)**
- **Phase 6 Practical Hybrid**: `112,444` tris, `578` BlendShapes, `0` meshes with UV4
- **Phase 6 Enhanced AVQ remaining textures**: **None — 0 Unique Textures (0.00 MB VRAM!)**
- **Phase 6 New YCoCgResidual1024 remaining textures**: **None — 0 Unique Textures (0.00 MB VRAM!)**
- **Phase 6 Practical Hybrid remaining textures**: `Manuka_face` (2048x2048, 5.33 MB), `Manuka_face_emi` (2048x2048, 5.33 MB), `Manuka_face_mask_2` (1024x1024, 0.67 MB), `Manuka_face_mask_1` (1024x1024, 0.67 MB)

