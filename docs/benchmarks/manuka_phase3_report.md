# TexZero NDMF Phase 3 Real-Avatar Report (MANUKA — High-Fidelity BC1/VQ-BC1 + Secondary Integration + VRAM/ALU/AssetBundle)

- Unity Version: `2022.3.22f1` | Color Space: `Linear` | GPU: `NVIDIA GeForce RTX 3090 Ti`
- Target Avatar: `MANUKA_lilToon.prefab` (verified locally in `TexZero-Review`, third-party assets strictly excluded from git)
- 4-Preset 3D Visual Comparison Sheet (local only): `F:\earn-bot\unity-review\TexZero-Review\Benchmarks\manuka_phase3_comparison.png`

## 1. Avatar-Wide VRAM, AssetBundle, Shader Variants & GPU Render Time Summary
| Preset | Unique VRAM (MB) | VRAM Reduction | Unique Tex | Avatar AB (LZ4) | Avatar AB (Uncomp.) | Shader Variants | Avg GPU Frame (1024px) | Triangles (Delta) | BlendShapes | Shader Compile |
| :--- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | :--- |
| **Original** | **40.00 MB** | — | 11 | 25.83 MB (26447 KB) | 77.48 MB (79339 KB) | 3,393 | 1.460 ms | 112,444 (+0) | 578 | 0 err / 0 warn |
| **Practical Auto (1-sample)** | **24.00 MB** | -16.00 MB (-40.0%) | 8 | 20.77 MB (21272 KB) | 61.47 MB (62946 KB) | 6,112 | 0.532 ms | 112,444 (+0) | 578 | 0 err / 0 warn |
| **High Compression (1-sample)** | **10.67 MB** | -29.33 MB (-73.3%) | 2 | 13.92 MB (14257 KB) | 48.10 MB (49257 KB) | 6,115 | 0.716 ms | 112,444 (+0) | 578 | 0 err / 0 warn |
| **Extreme / True ZeroTex (1-sample)** | **0.00 MB** | -40.00 MB (-100.0%) | 0 | 12.24 MB (12537 KB) | 36.66 MB (37545 KB) | 6,114 | 1.186 ms | 112,444 (+0) | 578 | 0 err / 0 warn |
| _Extreme ZeroTex (4-sample Bilinear)_ | **0.00 MB** | -40.00 MB (-100.0%) | 0 | 12.96 MB (13272 KB) | 38.16 MB (39076 KB) | 6,114 | 0.730 ms | 112,444 (+0) | 578 | 0 err / 0 warn |

## 2. Real 3D GPU Render Fidelity & 1-Sample vs 4-Sample Bilinear Comparison
| Preset | Filter | Avg GPU Frame (ms) | Full Body PSNR / SSIM | Upper / Outfit PSNR / SSIM | Face Closeup PSNR / SSIM |
| :--- | :--- | ---: | ---: | ---: | ---: |
| **Original** | Texture2D | 1.460 ms | Reference | Reference | Reference |
| **Practical Auto** | 1-sample (Low ALU) | 0.532 ms | 38.09 dB / 0.9902 | 30.52 dB / 0.9249 | 27.22 dB / 0.8345 |
| **High Compression** | 1-sample (Low ALU) | 0.716 ms | 37.70 dB / 0.9893 | 30.21 dB / 0.9218 | 27.01 dB / 0.8237 |
| **Extreme / True ZeroTex** | 1-sample (Low ALU) | 1.186 ms | 37.47 dB / 0.9889 | 30.21 dB / 0.9216 | 26.77 dB / 0.8152 |
| _Extreme ZeroTex_ | 4-sample Bilinear | 0.730 ms | 39.21 dB / 0.9919 | 31.30 dB / 0.9345 | 27.43 dB / 0.8397 |

## 3. Pre-Baked Shader Size & Variant Breakdown (Dead `LIL_FEATURE_*` Pruned + Opaque ShadowCaster Excluded)
> Every pre-baked SM 5.0 shader prunes unused `LIL_FEATURE_*` defines per material, compiles 1-sample natively (`TZ_STATIC_1SAMPLE`), and excludes `_TZ_Blob` from Opaque `SHADOW_CASTER` via Unity predefined pass guards (`#if defined(UNITY_PASS_FORWARDBASE) || ...`).

### Practical Auto (1-sample) — Pre-Baked Shaders
| Material | Shader | Baked Content | Variants | `.shader` Source | `_TZ_Blob` Const | Shader AB (LZ4) | Shader AB (Uncomp.) | Compile |
| :--- | :--- | :--- | ---: | ---: | ---: | ---: | ---: | :--- |
| `Manuka_hair_TexZero` | `Hidden/TexZero/Baked_05fdc39508b96499_TransparentOutline` | _MainTex(VQ-BC1 512px D=1024) | 1,358 | 151.2 KB | 28.0 KB | 136.1 KB | 303.8 KB | 0 err / 0 warn |
| `Manuka_body_TexZero` | `Hidden/TexZero/Baked_80ee6be2fe759b31_OpaqueOutline` | _MainTex(BlockBC1 256px) | 1,358 | 168.3 KB | 32.0 KB | 116.1 KB | 274.8 KB | 0 err / 0 warn |
| `Manuka_costume_TexZero` | `Hidden/TexZero/Baked_3b6e8fae06da7d1e_OpaqueOutline` | _MainTex(VQ-BC1 512px D=1024) | 1,358 | 150.9 KB | 28.0 KB | 119.7 KB | 283.6 KB | 0 err / 0 warn |
| **Total (3 shaders)** | — | — | **4,074** | **470.5 KB** | **88.0 KB** | **371.9 KB** | **862.2 KB** | — |

### High Compression (1-sample) — Pre-Baked Shaders
| Material | Shader | Baked Content | Variants | `.shader` Source | `_TZ_Blob` Const | Shader AB (LZ4) | Shader AB (Uncomp.) | Compile |
| :--- | :--- | :--- | ---: | ---: | ---: | ---: | ---: | :--- |
| `Manuka_face_TexZero` | `Hidden/TexZero/Baked_7554881bb9bc0cde_OpaqueOutline` | _ShadowStrengthMask(96px), _OutlineWidthMask(96px) | 1,358 | 66.6 KB | 9.0 KB | 61.7 KB | 170.8 KB | 0 err / 0 warn |
| `Manuka_hair_TexZero` | `Hidden/TexZero/Baked_4ce2612535cf51ca_TransparentOutline` | _MainTex(VQ-BC1 512px D=1024), _AlphaMask(96px), _BumpMap(64px 8bpc) | 1,358 | 207.1 KB | 40.5 KB | 182.3 KB | 411.1 KB | 0 err / 0 warn |
| `Manuka_body_TexZero` | `Hidden/TexZero/Baked_55a4e77fb3eb4af5_OpaqueOutline` | _MainTex(BlockBC1 256px), _RimColorTex(96px) | 1,358 | 188.5 KB | 36.5 KB | 130.4 KB | 301.5 KB | 0 err / 0 warn |
| `Manuka_costume_TexZero` | `Hidden/TexZero/Baked_43ed0a4861c6ddc1_OpaqueOutline` | _MainTex(VQ-BC1 512px D=1024), _BumpMap(64px 8bpc) | 1,358 | 186.6 KB | 36.0 KB | 142.8 KB | 346.5 KB | 0 err / 0 warn |
| **Total (4 shaders)** | — | — | **5,432** | **648.8 KB** | **122.0 KB** | **517.2 KB** | **1229.9 KB** | — |

### Extreme / True ZeroTex (1-sample) — Pre-Baked Shaders
| Material | Shader | Baked Content | Variants | `.shader` Source | `_TZ_Blob` Const | Shader AB (LZ4) | Shader AB (Uncomp.) | Compile |
| :--- | :--- | :--- | ---: | ---: | ---: | ---: | ---: | :--- |
| `Manuka_face_TexZero` | `Hidden/TexZero/Baked_160db0ff84ed2fae_OpaqueOutline` | _MainTex(VQ-BC1 512px D=1024), _EmissionMap(96px BC1), _ShadowStrengthMask(96px), _OutlineWidthMask(96px) | 1,358 | 247.3 KB | 49.5 KB | 265.8 KB | 671.5 KB | 0 err / 0 warn |
| `Manuka_option_TexZero` | `Hidden/TexZero/Baked_d265138ca1b580cc_Transparent` | _MainTex(VQ-BC1 512px D=1024), _EmissionMap(128px BC1) | 682 | 218.1 KB | 44.0 KB | 83.6 KB | 210.0 KB | 0 err / 0 warn |
| `Manuka_hair_TexZero` | `Hidden/TexZero/Baked_4ce2612535cf51ca_TransparentOutline` | _MainTex(VQ-BC1 512px D=1024), _AlphaMask(96px), _BumpMap(64px 8bpc) | 1,358 | 207.1 KB | 40.5 KB | 182.3 KB | 411.1 KB | 0 err / 0 warn |
| `Manuka_body_TexZero` | `Hidden/TexZero/Baked_55a4e77fb3eb4af5_OpaqueOutline` | _MainTex(BlockBC1 256px), _RimColorTex(96px) | 1,358 | 188.5 KB | 36.5 KB | 130.4 KB | 301.5 KB | 0 err / 0 warn |
| `Manuka_costume_TexZero` | `Hidden/TexZero/Baked_43ed0a4861c6ddc1_OpaqueOutline` | _MainTex(VQ-BC1 512px D=1024), _BumpMap(64px 8bpc) | 1,358 | 186.6 KB | 36.0 KB | 142.8 KB | 346.5 KB | 0 err / 0 warn |
| **Total (5 shaders)** | — | — | **6,114** | **1047.6 KB** | **206.6 KB** | **804.9 KB** | **1940.6 KB** | — |

## 4. Per-Material Breakdown — Practical Auto
| Material | Applied Mode | Baked Sec | Fold/Strip Sec | ActiveUV | VRAM Before -> After | Saved (MB) | Notes |
| :--- | :--- | ---: | ---: | :---: | :--- | ---: | :--- |
| `Manuka_face_TexZero` | `KeepTexture` | 0 | 0 | No | 12.00 MB -> 12.00 MB | 0.00 | PracticalAuto protected delicate part (Manuka_face) |
| `Manuka_option_TexZero` | `KeepTexture` | 0 | 0 | No | 10.67 MB -> 10.67 MB | 0.00 | PracticalAuto protected delicate part (Manuka_face) |
| `Manuka_hair_TexZero` | `VqBc1Shader` | 0 | 0 | No | 16.67 MB -> 6.00 MB | 10.67 | Auto -> VqBc1Shader (Detailed avatar texture (HF=0.1126) -> 512px 1-sample VQ-BC1) |
| `Manuka_body_TexZero` | `BlockBC1Shader` | 0 | 0 | No | 3.33 MB -> 0.67 MB | 2.67 | Auto -> BlockBC1Shader (Smooth texture with subtle detail seams (HF=0.0245) -> BlockBC1) |
| `Manuka_costume_TexZero` | `VqBc1Shader` | 0 | 0 | No | 8.00 MB -> 5.33 MB | 2.67 | Auto -> VqBc1Shader (Detailed avatar texture (HF=0.1014) -> 512px 1-sample VQ-BC1) |

## 5. Per-Material Breakdown — High Compression
| Material | Applied Mode | Baked Sec | Fold/Strip Sec | ActiveUV | VRAM Before -> After | Saved (MB) | Notes |
| :--- | :--- | ---: | ---: | :---: | :--- | ---: | :--- |
| `Manuka_face_TexZero` | `KeepTexture` | 2 | 1 | No | 12.00 MB -> 10.67 MB | 1.33 | HighCompression protected delicate part (Manuka_face) | Baked 2 sec slot(s) |
| `Manuka_option_TexZero` | `KeepTexture` | 0 | 0 | No | 10.67 MB -> 10.67 MB | 0.00 | HighCompression protected delicate part (Manuka_face) |
| `Manuka_hair_TexZero` | `VqBc1Shader` | 2 | 0 | No | 16.67 MB -> 0.00 MB | 16.67 | Auto -> VqBc1Shader (Detailed avatar texture (HF=0.1126) -> 512px 1-sample VQ-BC1) | Baked 2 sec slot(s) |
| `Manuka_body_TexZero` | `BlockBC1Shader` | 1 | 0 | No | 3.33 MB -> 0.00 MB | 3.33 | Auto -> BlockBC1Shader (Smooth texture with subtle detail seams (HF=0.0245) -> BlockBC1) | Baked 1 sec slot(s) |
| `Manuka_costume_TexZero` | `VqBc1Shader` | 1 | 0 | No | 8.00 MB -> 0.00 MB | 8.00 | Auto -> VqBc1Shader (Detailed avatar texture (HF=0.1014) -> 512px 1-sample VQ-BC1) | Baked 1 sec slot(s) |

## 6. Per-Material Breakdown — Extreme / True ZeroTex
| Material | Applied Mode | Baked Sec | Fold/Strip Sec | ActiveUV | VRAM Before -> After | Saved (MB) | Notes |
| :--- | :--- | ---: | ---: | :---: | :--- | ---: | :--- |
| `Manuka_face_TexZero` | `VqBc1Shader` | 3 | 0 | No | 12.00 MB -> 0.00 MB | 12.00 | Auto -> VqBc1Shader (Detailed avatar texture (HF=0.0547) -> 512px 1-sample VQ-BC1) | Baked 3 sec slot(s) |
| `Manuka_option_TexZero` | `VqBc1Shader` | 1 | 0 | YES | 10.67 MB -> 0.00 MB | 10.67 | Auto -> VqBc1Shader (Detailed avatar texture (HF=0.0547) -> 512px 1-sample VQ-BC1) | ActiveUV 14% | Baked 1 sec slot(s) |
| `Manuka_hair_TexZero` | `VqBc1Shader` | 2 | 0 | No | 16.67 MB -> 0.00 MB | 16.67 | Auto -> VqBc1Shader (Detailed avatar texture (HF=0.1126) -> 512px 1-sample VQ-BC1) | Baked 2 sec slot(s) |
| `Manuka_body_TexZero` | `BlockBC1Shader` | 1 | 0 | No | 3.33 MB -> 0.00 MB | 3.33 | Auto -> BlockBC1Shader (Smooth texture with subtle detail seams (HF=0.0245) -> BlockBC1) | Baked 1 sec slot(s) |
| `Manuka_costume_TexZero` | `VqBc1Shader` | 1 | 0 | No | 8.00 MB -> 0.00 MB | 8.00 | Auto -> VqBc1Shader (Detailed avatar texture (HF=0.1014) -> 512px 1-sample VQ-BC1) | Baked 1 sec slot(s) |

## 7. Animator Guard & Remaining Unique Textures
- **FX Animator Guard Scan**: Scanned `4` controller(s) / `88` clip(s) on MANUKA (`0` material(s) had material-swap/property curves).
- **Practical Auto remaining**: `Manuka_face` (2048x2048, 5.33 MB), `Manuka_face_emi` (2048x2048, 5.33 MB), `Manuka_face_mask_2` (1024x1024, 0.67 MB), `Manuka_face_mask_1` (1024x1024, 0.67 MB), `Manuka_hair_normal` (2048x2048, 5.33 MB), `Manuka_hair_mask` (1024x1024, 0.67 MB), `Manuka_body_mask` (1024x1024, 0.67 MB), `Manuka_costume_normal` (2048x2048, 5.33 MB)
- **High Compression remaining**: `Manuka_face` (2048x2048, 5.33 MB), `Manuka_face_emi` (2048x2048, 5.33 MB)
- **Extreme / True ZeroTex remaining**: **None — 0 Unique Textures (0.00 MB VRAM!)**

