# TexZero NDMF Phase 7 Anti-Mosaic & Smooth Reconstruction Report (MANUKA)

- Unity Version: `2022.3.22f1` | Color Space: `Linear` | GPU: `NVIDIA GeForce RTX 3090 Ti`
- Target Avatar: `MANUKA_lilToon.prefab` (verified locally in `TexZero-Review`, third-party assets strictly excluded from git)
- GPU Timing Methodology: **30 warmup frames + 180 frames × 3 sets median** (RTX 3090 Ti)
- Threading Guarantee: **100% Single-Threaded & Deterministic C#** (zero `Parallel.For` / `Task.Run` / `System.Threading`)
- 6-Column × 5-Row Visual Comparison Sheet (local only): `F:\earn-bot\unity-review\TexZero-Review\Benchmarks\manuka_phase7_comparison.png`

## 1. Overall Summary (VRAM, GPU ms, C# Pre-Bake ms, Variants, Shader AB & Avatar AB)
| Mode / Preset | Unique VRAM | Unique Tex | Avatar AB (LZ4 / Uncomp.) | Shader AB Total (LZ4 / Unc.) | Variants (Post-Strip) | GPU Frame (1024px Med.) | C# Pre-Bake (ms) | UV4 Meshes | Tri / BlendShape | Shader Compile |
| :--- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | :--- |
| **1. Original (2048/1024px)** | **40.00 MB** | 11 | 25.83 / 77.48 MB | — | 3,393 | **0.901 ms** | — | 0 | 112,444 / 578 BS | 0 err / 0 warn |
| **2. Tex2D MaxSize=512 (Smooth Target)** | **3.67 MB** | 11 | 14.06 / 41.15 MB | — | 3,393 | **0.864 ms** | — | 0 | 112,444 / 578 BS | 0 err / 0 warn |
| **3. Phase 6 Ref: AVQ+UV0+BC5 (Anti-Mosaic OFF)** | **0.00 MB** | 0 | 16.81 / 36.84 MB | 4706.1 / 10032.5 KB | 640 | **0.484 ms** | 17981 ms | 0 | 112,444 / 578 BS | 0 err / 0 warn |
| **4. Phase 7 Anti-Mosaic AVQ+UV0+BC5 (0 MB)** | **0.00 MB** | 0 | 17.00 / 36.85 MB | 4859.6 / 10254.8 KB | 640 | **0.601 ms** | 19478 ms | 0 | 112,444 / 578 BS | 0 err / 0 warn |
| **5. Phase 7 Anti-Mosaic YCoCgResidual+UV0+BC5 (0 MB)** | **0.00 MB** | 0 | 18.02 / 37.12 MB | 5774.2 / 10253.1 KB | 640 | **0.674 ms** | 12902 ms | 0 | 112,444 / 578 BS | 0 err / 0 warn |
| **6. Phase 7 Best Mix (Face/Body=RES + Hair/Costume=AVQ, 0 MB)** | **0.00 MB** | 0 | 19.09 / 52.86 MB | 4495.0 / 9854.2 KB | 640 | **0.678 ms** | 12926 ms | 0 | 112,444 / 578 BS | 0 err / 0 warn |

## 2. Real 3D GPU Render Fidelity (PSNR / SSIM vs Original 2048/1024px Render)
| Mode / Preset | Unique VRAM | GPU Median (ms) | Full Body PSNR / SSIM | Upper / Outfit PSNR / SSIM | Face Closeup PSNR / SSIM | Eye / Bangs Zoom PSNR / SSIM | Sleeve Plaid Zoom PSNR / SSIM |
| :--- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| **1. Original** | 40.00 MB | 0.901 ms | Reference | Reference | Reference | Reference | Reference |
| **2. Tex2D MaxSize=512** | 3.67 MB | 0.864 ms | 46.20 dB / 0.9986 | 34.67 dB / 0.9739 | 29.78 dB / 0.9080 | 26.66 dB / 0.8496 | 31.44 dB / 0.9391 |
| **3. Phase 6 Ref (Anti-Mosaic OFF)** | 0.00 MB | 0.484 ms | 40.08 dB / 0.9935 | 34.63 dB / 0.9594 | 30.45 dB / 0.9092 | 27.81 dB / 0.8597 | 32.77 dB / 0.9399 |
| **4. Phase 7 Anti-Mosaic AVQ+UV0+BC5** | 0.00 MB | 0.601 ms | 40.15 dB / 0.9935 | 34.65 dB / 0.9592 | 30.47 dB / 0.9109 | 27.73 dB / 0.8667 | 32.82 dB / 0.9407 |
| **5. Phase 7 Anti-Mosaic YCoCgResidual+UV0+BC5** | 0.00 MB | 0.674 ms | 40.42 dB / 0.9941 | 34.52 dB / 0.9623 | 29.96 dB / 0.9011 | 27.45 dB / 0.8563 | 32.10 dB / 0.9386 |
| **6. Phase 7 Best Mix (0 MB)** | 0.00 MB | 0.678 ms | 40.20 dB / 0.9936 | 34.65 dB / 0.9592 | 30.64 dB / 0.9122 | 27.78 dB / 0.8675 | 32.82 dB / 0.9407 |

## 3. Quantitative Mosaic / Blockiness Metrics (Closer to 1.00 / Original & Lower GradErr = Less Mosaic!)
| Mode / Preset | UV-Space Hair (R4 / R8) | UV-Space Face (R4 / R8) | 3D Eye/Bangs Zoom (GradErr / Smooth) | 3D Sleeve Plaid Zoom (GradErr / Smooth) |
| :--- | ---: | ---: | ---: | ---: |
| **1. Original (Reference)** | **1.172** / 1.181 | **1.330** / 1.267 | Reference (1.000) | Reference (1.000) |
| **2. Tex2D MaxSize=512 (Target)** | **1.094** / 1.172 | **1.107** / 1.229 | `0.0076` / 0.743 | `0.0046` / 0.867 |
| **3. Phase 6 Ref (Anti-Mosaic OFF)** | **1.828** / 1.927 | **1.895** / 1.888 | `0.0084` / 0.814 | `0.0052` / 0.927 |
| **4. Phase 7 Anti-Mosaic AVQ+UV0+BC5** | **1.517** / 1.619 | **1.605** / 1.640 | `0.0079` / 0.773 | `0.0050` / 0.901 |
| **5. Phase 7 Anti-Mosaic YCoCgResidual+UV0+BC5** | **1.198** / 1.287 | **1.155** / 1.220 | `0.0079` / 0.760 | `0.0049` / 0.894 |
| **6. Phase 7 Best Mix (0 MB)** | **1.517** / 1.619 | **1.155** / 1.221 | `0.0078` / 0.758 | `0.0050` / 0.901 |

## 4. Per-Material Breakdown (Blob Size, Variants, Shader AB, Baked Slots & UV Repack Density)
### Phase 7 Anti-Mosaic AdaptiveVqBc1_1024 + UV0 + BC5 Normal (0.00 MB)
| Material | 1024px Tiles (% Active) | Tile Distribution | UV Repack Density (Avg / Max) | `_TZ_Blob` | Shader AB (LZ4 / Unc.) | Variants | Compile |
| :--- | ---: | :--- | ---: | ---: | ---: | ---: | :--- |
| `Manuka_face_TexZero` | **37.3%** | L2(1024px)=30%(309) / L1(512px)=47%(484) / L0(Solid)=23%(231) | **1.00x / 1.41x** | 56.5 KB | 1067.9 / 2513.9 KB | 160 | 0 err / 0 warn |
| `Manuka_hair_TexZero` | **33.6%** | L2(1024px)=32%(323) / L1(512px)=62%(638) / L0(Solid)=6%(63) | **1.08x / 1.45x** | 56.5 KB | 1304.4 / 2653.8 KB | 160 | 0 err / 0 warn |
| `Manuka_body_TexZero` | **56.8%** | L2(1024px)=44%(449) / L1(512px)=33%(342) / L0(Solid)=23%(233) | **0.92x / 1.05x** | 56.4 KB | 1159.5 / 2435.5 KB | 160 | 0 err / 0 warn |
| `Manuka_costume_TexZero` | **44.3%** | L2(1024px)=40%(407) / L1(512px)=50%(510) / L0(Solid)=10%(107) | **1.00x / 1.52x** | 59.7 KB | 1327.7 / 2651.7 KB | 160 | 0 err / 0 warn |
| **Total (4 shaders)** | — | — | — | **229.2 KB** | **4859.6 / 10254.8 KB** | **640** | — |

### Phase 7 Anti-Mosaic YCoCgResidual1024 + UV0 + BC5 Normal (0.00 MB)
| Material | 1024px Tiles (% Active) | Tile Distribution | UV Repack Density (Avg / Max) | `_TZ_Blob` | Shader AB (LZ4 / Unc.) | Variants | Compile |
| :--- | ---: | :--- | ---: | ---: | ---: | ---: | :--- |
| `Manuka_face_TexZero` | **9.0%** | Base=64px RGB888, L2(1024px)=7%(75) / L1(512px)=38%(394) / L0(Base)=54%(555) | **1.00x / 1.41x** | 56.5 KB | 810.8 / 2199.3 KB | 160 | 0 err / 0 warn |
| `Manuka_hair_TexZero` | **7.7%** | Base=64px RGB888, L2(1024px)=7%(74) / L1(512px)=80%(824) / L0(Base)=12%(126) | **1.08x / 1.45x** | 56.5 KB | 1352.6 / 2804.2 KB | 160 | 0 err / 0 warn |
| `Manuka_body_TexZero` | **14.0%** | Base=80px RGB888, L2(1024px)=11%(111) / L1(512px)=59%(600) / L0(Base)=31%(313) | **0.92x / 1.05x** | 56.5 KB | 1056.2 / 2349.5 KB | 160 | 0 err / 0 warn |
| `Manuka_costume_TexZero` | **17.1%** | Base=64px RGB888, L2(1024px)=15%(157) / L1(512px)=63%(646) / L0(Base)=22%(221) | **1.00x / 1.52x** | 59.7 KB | 2554.6 / 2900.1 KB | 160 | 0 err / 0 warn |
| **Total (4 shaders)** | — | — | — | **229.2 KB** | **5774.2 / 10253.1 KB** | **640** | — |

### Phase 7 Best Mix (Face/Body=YCoCgResidual + Hair/Costume=AVQ, 0.00 MB)
| Material | 1024px Tiles (% Active) | Tile Distribution | UV Repack Density (Avg / Max) | `_TZ_Blob` | Shader AB (LZ4 / Unc.) | Variants | Compile |
| :--- | ---: | :--- | ---: | ---: | ---: | ---: | :--- |
| `Manuka_face_TexZero` | **9.0%** | Base=64px RGB888, L2(1024px)=7%(75) / L1(512px)=38%(394) / L0(Base)=54%(555) | **1.00x / 1.41x** | 56.5 KB | 810.8 / 2199.3 KB | 160 | 0 err / 0 warn |
| `Manuka_hair_TexZero` | **33.6%** | L2(1024px)=32%(323) / L1(512px)=62%(638) / L0(Solid)=6%(63) | **1.08x / 1.45x** | 56.5 KB | 1304.9 / 2653.8 KB | 160 | 0 err / 0 warn |
| `Manuka_body_TexZero` | **14.0%** | Base=80px RGB888, L2(1024px)=11%(111) / L1(512px)=59%(600) / L0(Base)=31%(313) | **0.92x / 1.05x** | 56.5 KB | 1057.6 / 2349.4 KB | 160 | 0 err / 0 warn |
| `Manuka_costume_TexZero` | **44.3%** | L2(1024px)=40%(407) / L1(512px)=50%(510) / L0(Solid)=10%(107) | **1.00x / 1.52x** | 59.7 KB | 1321.7 / 2651.7 KB | 160 | 0 err / 0 warn |
| **Total (4 shaders)** | — | — | — | **229.2 KB** | **4495.0 / 9854.2 KB** | **640** | — |

## 5. Geometry, UV0 Overwrite (`mesh.uv4` Empty) & Remaining Textures Verification
- **Original Geometry**: `112,444` triangles, `578` BlendShapes, `0` meshes with UV4
- **Phase 7 Anti-Mosaic AVQ + UV0**: `112,444` tris (`+0`), `578` BlendShapes, **`0` meshes with UV4**
- **Phase 7 Anti-Mosaic YCoCgResidual + UV0**: `112,444` tris (`+0`), `578` BlendShapes, **`0` meshes with UV4**
- **Phase 7 Best Mix**: `112,444` tris (`+0`), `578` BlendShapes, **`0` meshes with UV4**
- **Phase 7 AVQ remaining textures**: **None — 0 Unique Textures (0.00 MB VRAM!)**
- **Phase 7 YCoCgResidual remaining textures**: **None — 0 Unique Textures (0.00 MB VRAM!)**
- **Phase 7 Best Mix remaining textures**: **None — 0 Unique Textures (0.00 MB VRAM!)**

