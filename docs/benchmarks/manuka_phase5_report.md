# TexZero NDMF Phase 5 Real-Avatar Report (MANUKA — 4x RGSS / EdgeAdaptiveAA, Adaptive 1024px VQ-BC1 & DCT, Non-Destructive Importance UV Repack)

- Unity Version: `2022.3.22f1` | Color Space: `Linear` | GPU: `NVIDIA GeForce RTX 3090 Ti`
- Target Avatar: `MANUKA_lilToon.prefab` (verified locally in `TexZero-Review`, third-party assets strictly excluded from git)
- 6-Column x 5-Row Visual Comparison Sheet (local only): `F:\earn-bot\unity-review\TexZero-Review\Benchmarks\manuka_phase5_comparison.png`

## 1. Avatar-Wide VRAM, AssetBundle, Shader AB, Variants, GPU Time & 1024px / UV Repack Summary
| Mode / Preset | Unique VRAM | Unique Tex | Avatar AB (LZ4 / Uncomp.) | Shader AB Total (LZ4 / Unc.) | Shader Variants (Post-Strip) | Avg GPU Frame (1024px) | Avg 1024px Tiles | UV Repack Density (Avg / Max) | Tri / BlendShape | Shader Compile |
| :--- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | :--- |
| **Original (2048/1024px)** | **40.00 MB** | 11 | 25.82 / 77.48 MB | — | 3,393 | 1.389 ms | — | — | 112,444 / 578 BS | 0 err / 0 warn |
| **Tex2D MaxSize=512 (Baseline)** | **3.67 MB** | 11 | 14.04 / 41.15 MB | — | 3,393 | 2.892 ms | — | — | 112,444 / 578 BS | 0 err / 0 warn |
| **VQ-BC1 512px (4x RGSS, 0 MB)** | **0.00 MB** | 0 | 14.16 / 35.90 MB | 2365.0 / 6607.9 KB | 792 | 2.572 ms | — | — | 112,444 / 578 BS | 0 err / 0 warn |
| **AdaptiveVqBc1_1024 (EdgeAA, 0 MB)** | **0.00 MB** | 0 | 19.78 / 42.03 MB | 5831.5 / 13479.5 KB | 792 | 0.515 ms | 43.7% | — | 112,444 / 578 BS | 0 err / 0 warn |
| **AdaptiveVqBc1_1024 + UV Repack (0 MB)** | **0.00 MB** | 0 | 26.35 / 55.38 MB | 6154.6 / 13857.8 KB | 792 | 1.346 ms | 48.0% | 1.46x / 4.51x | 112,444 / 578 BS | 0 err / 0 warn |
| **AdaptiveDct_1024 + UV Repack (0 MB)** | **0.00 MB** | 0 | 31.53 / 68.52 MB | 5525.5 / 12552.8 KB | 792 | 1.742 ms | 27.9% | 1.46x / 4.51x | 112,444 / 578 BS | 0 err / 0 warn |

## 2. Real 3D GPU Render Fidelity (PSNR / SSIM vs Original 2048/1024px Render)
| Mode / Preset | Unique VRAM | Avg GPU (ms) | Full Body PSNR / SSIM | Upper / Outfit PSNR / SSIM | Face Closeup PSNR / SSIM | Eye / Bangs Zoom PSNR / SSIM | Sleeve Plaid Zoom PSNR / SSIM |
| :--- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| **Original** | 40.00 MB | 1.389 ms | Reference | Reference | Reference | Reference | Reference |
| **Tex2D MaxSize=512 (Baseline)** | 3.67 MB | 2.892 ms | 46.20 dB / 0.9986 | 34.67 dB / 0.9739 | 29.78 dB / 0.9080 | 26.66 dB / 0.8496 | 31.44 dB / 0.9391 |
| **VQ-BC1 512px (4x RGSS, 0 MB)** | 0.00 MB | 2.572 ms | 39.33 dB / 0.9921 | 31.31 dB / 0.9343 | 27.45 dB / 0.8398 | 24.82 dB / 0.8136 | 28.74 dB / 0.8997 |
| **AdaptiveVqBc1_1024 (EdgeAA, 0 MB)** | 0.00 MB | 0.515 ms | 39.00 dB / 0.9914 | 33.08 dB / 0.9522 | 28.82 dB / 0.8763 | 26.05 dB / 0.8274 | 30.05 dB / 0.9175 |
| **AdaptiveVqBc1_1024 + UV Repack (0 MB)** | 0.00 MB | 1.346 ms | 39.44 dB / 0.9922 | 33.57 dB / 0.9485 | 29.82 dB / 0.8966 | 26.85 dB / 0.8465 | 31.40 dB / 0.9290 |
| **AdaptiveDct_1024 + UV Repack (0 MB)** | 0.00 MB | 1.742 ms | 38.68 dB / 0.9891 | 31.05 dB / 0.9195 | 27.19 dB / 0.8247 | 24.68 dB / 0.7917 | 28.59 dB / 0.8834 |

## 3. 4-Filter AA Comparison on MANUKA (`AdaptiveVqBc1_1024 + UV Repack`, 0.00 MB VRAM)
| Block AA Filter | Avg GPU (ms) | Full Body PSNR / SSIM | Upper PSNR / SSIM | Face PSNR / SSIM | Eye Zoom PSNR / SSIM | Sleeve Zoom PSNR / SSIM | Compile |
| :--- | ---: | ---: | ---: | ---: | ---: | ---: | :--- |
| `Point1Sample` | 1.765 ms | 37.41 dB / 0.9885 | 32.10 dB / 0.9364 | 28.77 dB / 0.8741 | 25.94 dB / 0.8025 | 30.52 dB / 0.9105 | 0 err / 0 warn |
| `Bilinear4Sample` | 2.012 ms | 38.74 dB / 0.9914 | 33.59 dB / 0.9487 | 29.86 dB / 0.8970 | 27.03 dB / 0.8515 | 31.54 dB / 0.9299 | 0 err / 0 warn |
| `Rgss4x` | 2.981 ms | 39.43 dB / 0.9922 | 33.55 dB / 0.9484 | 29.87 dB / 0.8970 | 27.03 dB / 0.8517 | 31.53 dB / 0.9298 | 0 err / 0 warn |
| `EdgeAdaptiveAA` | 1.346 ms | 39.44 dB / 0.9922 | 33.57 dB / 0.9485 | 29.82 dB / 0.8966 | 26.85 dB / 0.8465 | 31.40 dB / 0.9290 | 0 err / 0 warn |

## 4. Per-Material Breakdown (1024px Tile Achievement % & UV Repack Density Multiplier)
### AdaptiveVqBc1_1024 (EdgeAA, UV Repack OFF)
| Material | 1024px Tiles (% Active) | Tile Distribution | UV Repack Density (Avg / Max) | `_TZ_Blob` | Shader AB (LZ4 / Unc.) | Variants | Compile |
| :--- | ---: | :--- | ---: | ---: | ---: | ---: | :--- |
| `Manuka_face_TexZero` | **30.0%** | L2(1024px)=24%(250) / L1(512px)=52%(534) / L0(Solid)=23%(240) | OFF | 54.5 KB | 852.3 / 2393.6 KB | 176 | 0 err / 0 warn |
| `Manuka_option_TexZero` | **55.9%** | L2(1024px)=34%(348) / L1(512px)=0%(0) / L0(Solid)=66%(676) | OFF | 55.2 KB | 405.3 / 1169.9 KB | 88 | 0 err / 0 warn |
| `Manuka_hair_TexZero` | **45.0%** | L2(1024px)=42%(430) / L1(512px)=51%(526) / L0(Solid)=7%(68) | OFF | 56.0 KB | 1672.3 / 3715.6 KB | 176 | 0 err / 0 warn |
| `Manuka_body_TexZero` | **47.0%** | L2(1024px)=42%(434) / L1(512px)=48%(490) / L0(Solid)=10%(100) | OFF | 58.0 KB | 1545.2 / 3208.1 KB | 176 | 0 err / 0 warn |
| `Manuka_costume_TexZero` | **40.7%** | L2(1024px)=37%(375) / L1(512px)=53%(547) / L0(Solid)=10%(102) | OFF | 56.0 KB | 1356.4 / 2992.4 KB | 176 | 0 err / 0 warn |
| **Total (5 shaders)** | — | — | — | **279.7 KB** | **5831.5 / 13479.5 KB** | **792** | — |

### AdaptiveVqBc1_1024 + UV Repack (EdgeAA, UV Repack ON)
| Material | 1024px Tiles (% Active) | Tile Distribution | UV Repack Density (Avg / Max) | `_TZ_Blob` | Shader AB (LZ4 / Unc.) | Variants | Compile |
| :--- | ---: | :--- | ---: | ---: | ---: | ---: | :--- |
| `Manuka_face_TexZero` | **48.3%** | L2(1024px)=39%(400) / L1(512px)=38%(390) / L0(Solid)=23%(234) | **1.00x / 1.41x** | 54.5 KB | 942.3 / 2553.6 KB | 176 | 0 err / 0 warn |
| `Manuka_option_TexZero` | **46.1%** | L2(1024px)=38%(386) / L1(512px)=9%(91) / L0(Solid)=53%(547) | **3.33x / 4.51x** | 56.4 KB | 378.6 / 1116.8 KB | 88 | 0 err / 0 warn |
| `Manuka_hair_TexZero` | **44.5%** | L2(1024px)=42%(428) / L1(512px)=52%(533) / L0(Solid)=6%(63) | **1.08x / 1.45x** | 56.0 KB | 1846.8 / 3850.8 KB | 176 | 0 err / 0 warn |
| `Manuka_body_TexZero` | **60.4%** | L2(1024px)=47%(478) / L1(512px)=31%(313) / L0(Solid)=23%(233) | **0.92x / 1.05x** | 58.0 KB | 1569.4 / 3229.2 KB | 176 | 0 err / 0 warn |
| `Manuka_costume_TexZero` | **41.0%** | L2(1024px)=37%(376) / L1(512px)=53%(541) / L0(Solid)=10%(107) | **1.00x / 1.52x** | 56.0 KB | 1417.5 / 3107.4 KB | 176 | 0 err / 0 warn |
| **Total (5 shaders)** | — | — | — | **280.9 KB** | **6154.6 / 13857.8 KB** | **792** | — |

### AdaptiveDct_1024 + UV Repack (4x RGSS, UV Repack ON)
| Material | 1024px Tiles (% Active) | Tile Distribution | UV Repack Density (Avg / Max) | `_TZ_Blob` | Shader AB (LZ4 / Unc.) | Variants | Compile |
| :--- | ---: | :--- | ---: | ---: | ---: | ---: | :--- |
| `Manuka_face_TexZero` | **20.7%** | L3(1024px)=17%(172) / L2(512px)=19%(199) / L1(256px)=41%(419) / L0=23% | **1.00x / 1.41x** | 54.5 KB | 836.2 / 2391.0 KB | 176 | 0 err / 0 warn |
| `Manuka_option_TexZero` | **32.5%** | L3(1024px)=27%(272) / L2(512px)=18%(187) / L1(256px)=2%(18) / L0=53% | **3.33x / 4.51x** | 56.5 KB | 315.8 / 997.0 KB | 88 | 0 err / 0 warn |
| `Manuka_hair_TexZero` | **20.5%** | L3(1024px)=19%(197) / L2(512px)=54%(550) / L1(256px)=21%(214) / L0=6% | **1.08x / 1.45x** | 56.0 KB | 1564.5 / 3247.7 KB | 176 | 0 err / 0 warn |
| `Manuka_body_TexZero` | **37.0%** | L3(1024px)=29%(293) / L2(512px)=46%(468) / L1(256px)=3%(30) / L0=23% | **0.92x / 1.05x** | 58.0 KB | 1310.1 / 2801.9 KB | 176 | 0 err / 0 warn |
| `Manuka_costume_TexZero` | **29.0%** | L3(1024px)=26%(266) / L2(512px)=40%(412) / L1(256px)=23%(239) / L0=10% | **1.00x / 1.52x** | 56.0 KB | 1499.0 / 3115.0 KB | 176 | 0 err / 0 warn |
| **Total (5 shaders)** | — | — | — | **281.0 KB** | **5525.5 / 12552.8 KB** | **792** | — |

## 5. Remaining Unique Textures & Geometry Integrity Verification
- **Original Geometry**: `112,444` triangles, `578` BlendShapes
- **AdaptiveVqBc1_1024 + UV Repack Geometry**: `112,444` triangles (`+0`), `578` BlendShapes (100% preserved!)
- **AdaptiveDct_1024 + UV Repack Geometry**: `112,444` triangles (`+0`), `578` BlendShapes (100% preserved!)
- **VQ-BC1 512 RGSS remaining**: **None — 0 Unique Textures (0.00 MB VRAM!)**
- **AdaptiveVqBc1_1024 + UV Repack remaining**: **None — 0 Unique Textures (0.00 MB VRAM!)**
- **AdaptiveDct_1024 + UV Repack remaining**: **None — 0 Unique Textures (0.00 MB VRAM!)**

