# TexZero NDMF Real-Avatar End-to-End Report (MANUKA)

- Unity Version: `2022.3.22f1` | Color Space: `Linear` | GPU: `NVIDIA GeForce RTX 3090 Ti`
- Target Avatar: `MANUKA_lilToon.prefab` (verified locally in `TexZero-Review`, third-party assets strictly excluded from git)
- 3D Visual Comparison Sheet (local only): `F:\earn-bot\unity-review\TexZero-Review\Benchmarks\manuka_3d_comparison.png`

## 1. Avatar-Wide Texture Memory & Geometry Summary
| Preset | Unique Texture Memory (MB) | Reduction vs Original | Unique Textures | Active Triangles | Tri Delta | BlendShapes Preserved | Shader Errors / Warnings |
| :--- | ---: | ---: | ---: | ---: | ---: | ---: | :--- |
| **Original** | **40.00 MB** | — | 11 | 112,444 | +0 | 578 | 0 err / 0 warn |
| **Practical Auto** | **24.00 MB** | **-16.00 MB (-40.0%)** | 8 | 112,444 | +0 | 578 | 0 err / 0 warn |
| **Aggressive / ZeroTex** | **18.67 MB** | **-21.33 MB (-53.3%)** | 7 | 112,444 | +0 | 578 | 0 err / 0 warn |

## 2. Per-Material Breakdown — Practical Auto
| Material | Original Shader | Result Shader | Applied Mode | Mat VRAM Before -> After | Saved (MB) | Tri Delta | Encode (ms) | Notes |
| :--- | :--- | :--- | :--- | :--- | ---: | ---: | ---: | :--- |
| `Manuka_face_TexZero` | `Hidden/lilToonOutline` | `Hidden/lilToonOutline` | `KeepTexture` | 12.00 MB -> 12.00 MB | 0.00 | +0 | 0.0 | PracticalAuto protected delicate part (Manuka_face) |
| `Manuka_option_TexZero` | `Hidden/lilToonTransparent` | `Hidden/lilToonTransparent` | `KeepTexture` | 10.67 MB -> 10.67 MB | 0.00 | +0 | 0.0 | PracticalAuto protected delicate part (Manuka_face) |
| `Manuka_hair_TexZero` | `Hidden/lilToonTransparentOutline` | `Hidden/TexZero/Packed_5bc78f409d4e75f6_TransparentOutline` | `PackedPaletteShader` | 16.67 MB -> 6.00 MB | 10.67 | +0 | 31.9 | Auto -> PackedPaletteShader (Structured mid-high detail (HF=0.1126)) |
| `Manuka_body_TexZero` | `Hidden/lilToonOutline` | `TexZero/lilToonOutline` | `Parametric2DGS` | 3.33 MB -> 0.67 MB | 2.67 | +0 | 137.3 | Auto -> Parametric2DGS (Smooth tonal distribution (HF=0.0245)) |
| `Manuka_costume_TexZero` | `Hidden/lilToonOutline` | `Hidden/TexZero/Packed_275517a2f43e4f7b_OpaqueOutline` | `PackedPaletteShader` | 8.00 MB -> 5.33 MB | 2.67 | +0 | 29.0 | Auto -> PackedPaletteShader (Structured mid-high detail (HF=0.1014)) |

## 3. Per-Material Breakdown — Aggressive / ZeroTex
| Material | Original Shader | Result Shader | Applied Mode | Mat VRAM Before -> After | Saved (MB) | Tri Delta | Encode (ms) | Notes |
| :--- | :--- | :--- | :--- | :--- | ---: | ---: | ---: | :--- |
| `Manuka_face_TexZero` | `Hidden/lilToonOutline` | `TexZero/lilToonOutline` | `TinyNeuralMLP` | 12.00 MB -> 6.67 MB | 5.33 | +0 | 1006.8 | Auto -> TinyNeuralMLP (Moderate detail / cel-shaded gradient (HF=0.0547)) |
| `Manuka_option_TexZero` | `Hidden/lilToonTransparent` | `TexZero/lilToonTransparent` | `TinyNeuralMLP` | 10.67 MB -> 5.33 MB | 5.33 | +0 | 1.5 | Auto -> TinyNeuralMLP (Moderate detail / cel-shaded gradient (HF=0.0547)) |
| `Manuka_hair_TexZero` | `Hidden/lilToonTransparentOutline` | `Hidden/TexZero/Packed_5bc78f409d4e75f6_TransparentOutline` | `PackedPaletteShader` | 16.67 MB -> 6.00 MB | 10.67 | +0 | 27.5 | Auto -> PackedPaletteShader (Structured mid-high detail (HF=0.1126)) |
| `Manuka_body_TexZero` | `Hidden/lilToonOutline` | `TexZero/lilToonOutline` | `Parametric2DGS` | 3.33 MB -> 0.67 MB | 2.67 | +0 | 102.1 | Auto -> Parametric2DGS (Smooth tonal distribution (HF=0.0245)) |
| `Manuka_costume_TexZero` | `Hidden/lilToonOutline` | `Hidden/TexZero/Packed_275517a2f43e4f7b_OpaqueOutline` | `PackedPaletteShader` | 8.00 MB -> 5.33 MB | 2.67 | +0 | 27.4 | Auto -> PackedPaletteShader (Structured mid-high detail (HF=0.1014)) |

## 4. Remaining Unique Textures After Optimization
- **Practical Auto remaining**: `Manuka_face` (2048x2048, 5.33 MB), `Manuka_face_emi` (2048x2048, 5.33 MB), `Manuka_face_mask_2` (1024x1024, 0.67 MB), `Manuka_face_mask_1` (1024x1024, 0.67 MB), `Manuka_hair_normal` (2048x2048, 5.33 MB), `Manuka_hair_mask` (1024x1024, 0.67 MB), `Manuka_body_mask` (1024x1024, 0.67 MB), `Manuka_costume_normal` (2048x2048, 5.33 MB)
- **Aggressive remaining**: `Manuka_face_emi` (2048x2048, 5.33 MB), `Manuka_face_mask_2` (1024x1024, 0.67 MB), `Manuka_face_mask_1` (1024x1024, 0.67 MB), `Manuka_hair_normal` (2048x2048, 5.33 MB), `Manuka_hair_mask` (1024x1024, 0.67 MB), `Manuka_body_mask` (1024x1024, 0.67 MB), `Manuka_costume_normal` (2048x2048, 5.33 MB)

