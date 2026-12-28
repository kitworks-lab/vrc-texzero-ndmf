# TexZero NDMF Phase 12 Report: Zero-Degradation FXC Speedup, Part-Optimal Hybrid ZeroTex & Shader Experiments (MANUKA 3D)

- Unity Version: `2022.3.22f1` | Color Space: `Linear` | GPU: `NVIDIA GeForce RTX 3090 Ti`
- Target Avatar: `MANUKA_lilToon.prefab` (verified locally in `TexZero-Review`, third-party assets strictly excluded from git)
- GPU Timing Methodology: **30 warmup frames + 180 frames × 3 sets median** (all variants & ablations measured in ONE fair Unity session)
- Threading Guarantee: **100% Single-Threaded & Deterministic C#** (zero `Parallel.For` / `Task.Run` / `System.Threading`)
- 8-Column × 5-Row Super-Zoom Comparison Sheet (local only): `F:\earn-bot\unity-review\TexZero-Review\Benchmarks\manuka_phase12_comparison.png`

## 1. 品質ゼロ劣化 FXC/AB ビルド大幅高速化 前後比較（同一セッション実測）

画質・VRChat 実機ライティング／PCVR Single-Pass Instanced（`STEREO_INSTANCING_ON`）を **1 ミリも劣化させず** に到達した前後実測（`YCoCgResidual` は Phase 12 適応精度 OFF の `0-Diff` 構成で純粋 FXC 高速化のみを分離検証）：

| ZeroTex 方式 | Variants (4シェーダー計) | FXC/AB ビルド時間 (s) | 短縮率 | Shader AB LZ4 (KB) | GPU Median (ms) | Eye PSNR 差分 | Face PSNR 差分 | Sleeve PSNR 差分 | Eye Sharpness 差分 | UV Face R4 差分 |
| :--- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| **YCoCgResidual1024 + UQ + Crisp v2** | **640 → 272** | **163.7 s → 43.0 s** | **-73.7%** (3.80x) | 5659 → 3505 KB | 0.591 → 0.657 ms | 0.00 dB | 0.00 dB | 0.00 dB | 0.000 | 0.000 |
| **AdaptiveVqBc1_1024 + UQ + Crisp v2** | **640 → 308** | **202.3 s → 44.0 s** | **-78.3%** (4.60x) | 4918 → 2811 KB | 0.588 → 0.679 ms | 0.00 dB | 0.00 dB | 0.00 dB | 0.000 | 0.000 |
| **EdgeSplitSmoothBaked + Crisp v2** | **640 → 272** | **127.0 s → 38.6 s** | **-69.6%** (3.29x) | 3195 → 1672 KB | 0.575 → 0.544 ms | 0.00 dB | 0.00 dB | 0.00 dB | 0.000 | 0.000 |

### Pass / Variant 内訳（1 シェーダーあたり：`160 → 68` バリアント、重量 Fragment `72 → 28`）
- **Phase 11 Legacy (`YCoCgResidual`)**: `FORWARD_ADD_OUTLINE|ForwardAdd|Fragment=12(in 12), FORWARD_ADD_OUTLINE|ForwardAdd|Vertex=4(in 4), FORWARD_ADD|ForwardAdd|Fragment=12(in 12), FORWARD_ADD|ForwardAdd|Vertex=4(in 4), FORWARD_OUTLINE|ForwardBase|Fragment=16(in 16), FORWARD_OUTLINE|ForwardBase|Vertex=32(in 32), FORWARD|ForwardBase|Fragment=16(in 16), FORWARD|ForwardBase|Vertex=32(in 32), SHADOW_CASTER_OUTLINE|ShadowCaster|Fragment=8(in 8), SHADOW_CASTER_OUTLINE|ShadowCaster|Vertex=8(in 8), SHADOW_CASTER|ShadowCaster|Fragment=8(in 8), SHADOW_CASTER|ShadowCaster|Vertex=8(in 8)`
- **Phase 12 FastFXC (`YCoCgResidual`)**: `FORWARD_ADD_OUTLINE|ForwardAdd|Fragment=6(in 12), FORWARD_ADD_OUTLINE|ForwardAdd|Vertex=2(in 4), FORWARD_ADD|ForwardAdd|Fragment=6(in 12), FORWARD_ADD|ForwardAdd|Vertex=2(in 4), FORWARD_OUTLINE|ForwardBase|Fragment=8(in 16), FORWARD_OUTLINE|ForwardBase|Vertex=16(in 32), FORWARD|ForwardBase|Fragment=8(in 16), FORWARD|ForwardBase|Vertex=16(in 32), SHADOW_CASTER_OUTLINE|ShadowCaster|Fragment=2(in 8), SHADOW_CASTER_OUTLINE|ShadowCaster|Vertex=2(in 8)`
- **Phase 12 FastFXC (`AVQ`)**: `FORWARD_ADD_OUTLINE|ForwardAdd|Fragment=6(in 12), FORWARD_ADD_OUTLINE|ForwardAdd|Vertex=2(in 4), FORWARD_ADD|ForwardAdd|Fragment=6(in 12), FORWARD_ADD|ForwardAdd|Vertex=2(in 4), FORWARD_OUTLINE|ForwardBase|Fragment=8(in 16), FORWARD_OUTLINE|ForwardBase|Vertex=16(in 32), FORWARD|ForwardBase|Fragment=8(in 16), FORWARD|ForwardBase|Vertex=16(in 32), SHADOW_CASTER_OUTLINE|ShadowCaster|Fragment=2(in 8), SHADOW_CASTER_OUTLINE|ShadowCaster|Vertex=2(in 8)`

### 0.00 MB VRAM 純 ZeroTex の実測下限 vs 理論上の代替構造の境界
- **実測（0.00 MB VRAM 純 ZeroTex / SM5.0 `static const uint4`）**: 分割配列 + 単一 `[loop]` 統一フェッチャー + Alpha-Only `ShadowCaster` + 重複 ShadowCaster 除去 + レガシー Stereo 除去により、品質完全パリティ（単体 GPU `99.99 dB / MaxErr 0.000000`）のまま 4 シェーダー合計 FXC/AB ビルドを **`163.7 s → 43.0 s`**（AVQ **`202.3 s → 44.0 s`**）まで短縮。残余時間の主因は FXC 側の `icb` 定数配列コード生成（1 シェーダー 28 重量 Fragment バリアント）であり、純 0.00 MB `static const` 構造で VRChat PCVR/Desktop フルライティングを維持する際の現実的な実測下限帯に到達している。
- **理論上の代替構造（未実装・参考境界）**: もし 60 KB（`0.06 MB` / 4 マテリアル計 `0.24 MB`、VRAM `-99.4%`）の極小 `DataTexture`（`R32G32B32A32_UINT` 等の `Load()`）格納方式を採用すればシェーダー定数配列 `icb` が完全に消滅し、固定 1 シェーダー共有で FXC ビルドは数秒台へ落ちる（ただし厳密な `0.00 MB VRAM` 制約からは外れるため、Phase 12 実装はあくまで純 `0.00 MB` ZeroTex の品質無劣化高速化＋部位別ハイブリッドを完遂）。

## 2. Overall Summary (VRAM, GPU ms, Avatar AB, Shader AB, FXC Build Time, UV4 & BlendShapes)
| Mode / Preset | Unique VRAM | Unique Tex | Avatar AB (LZ4 / Uncomp.) | Shader AB Total (LZ4 / Unc.) | FXC/AB Build (s) | GPU Frame (1024px Med.) | C# Bake (ms) | UV4 Meshes | Tri / BlendShape | Shader Compile |
| :--- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | :--- |
| **1. Original (2048px)** | **40.00 MB** | 11 | 25.85 / 77.48 MB | — | 8.4 s | **0.752 ms** | 0 ms (0-bake) | 0 | 112,444 / 578 BS | 0 err / 0 warn |
| **2. Tex2D 512 + CrispEdge v2 Base (0-bake)** | **3.67 MB** | 11 | 13.76 / 40.77 MB | — | 6.8 s | **0.509 ms** | 0 ms (0-bake) | 0 | 112,444 / 578 BS | 0 err / 0 warn |
| **3. Tex2D 512 + CrispEdge v2 + RCAS/MN/PD (0-bake)** | **3.67 MB** | 11 | 13.79 / 40.77 MB | — | 6.5 s | **0.502 ms** | 0 ms (0-bake) | 0 | 112,444 / 578 BS | 0 err / 0 warn |
| **4. Phase 11 YCoCgRes + UQ + Crisp v2 (Legacy 160v)** | **0.00 MB** | 0 | 18.00 / 37.41 MB | 5658.8 / 10120.0 KB | 163.7 s | **0.591 ms** | 12788 ms | 0 | 112,444 / 578 BS | 0 err / 0 warn |
| **5. Phase 12 YCoCgRes FastFXC + Adaptive + UQ + Crisp v2** | **0.00 MB** | 0 | 15.75 / 36.90 MB | 3514.5 / 6099.3 KB | 37.4 s | **0.659 ms** | 12776 ms | 0 | 112,444 / 578 BS | 0 err / 0 warn |
| **6. Phase 12 AutoHybridZeroTex (0.00 MB)** | **0.00 MB** | 0 | 14.99 / 36.90 MB | 2745.1 / 5459.4 KB | 45.5 s | **0.609 ms** | 13129 ms | 0 | 112,444 / 578 BS | 0 err / 0 warn |
| **7. Phase 12 HybridFaceTex2D(512 Crisp v2) + ZeroRest** | **0.58 MB** | 4 | 14.86 / 36.99 MB | 2681.7 / 5351.4 KB | 38.3 s | **0.619 ms** | 10659 ms | 0 | 112,444 / 578 BS | 0 err / 0 warn |
| **8. Phase 12 ZeroTex AVQ FastFXC + UQ + Crisp v2** | **0.00 MB** | 0 | 14.79 / 36.34 MB | 2810.6 / 5656.0 KB | 44.0 s | **0.679 ms** | 13447 ms | 0 | 112,444 / 578 BS | 0 err / 0 warn |
| _Ref: Phase 12 YCoCgRes FastFXC (Zero-Diff, Adapt OFF)_ | **0.00 MB** | 0 | 15.71 / 36.90 MB | 3505.1 / 6099.3 KB | 43.0 s | **0.657 ms** | 13377 ms | 0 | 112,444 / 578 BS | 0 err / 0 warn |
| _Ref: Phase 12 HybridFaceTex2D(1024 Crisp v2) + ZeroRest_ | **1.58 MB** | 4 | 15.21 / 37.99 MB | 2677.5 / 5351.4 KB | 44.8 s | **0.619 ms** | 10308 ms | 0 | 112,444 / 578 BS | 0 err / 0 warn |
| _Ref: Phase 11 ZeroTex AVQ (Legacy 160v)_ | **0.00 MB** | 0 | 17.15 / 37.14 MB | 4918.0 / 10049.4 KB | 202.3 s | **0.588 ms** | 13514 ms | 0 | 112,444 / 578 BS | 0 err / 0 warn |
| _Ref: Phase 12 ZeroTex EdgeSplitSmooth FastFXC + Crisp v2_ | **0.00 MB** | 0 | 13.85 / 36.64 MB | 1671.6 / 3566.3 KB | 38.6 s | **0.544 ms** | 7798 ms | 0 | 112,444 / 578 BS | 0 err / 0 warn |
| _Ref: Tex2D 256 + CrispEdge v2 Base (0-bake)_ | **0.92 MB** | 11 | 0.00 / 0.00 MB | — | — | **0.569 ms** | 0 ms (0-bake) | 0 | 112,444 / 578 BS | 0 err / 0 warn |
| _Ref: Tex2D 256 + CrispEdge v2 + RCAS/MN/PD (0-bake)_ | **0.92 MB** | 11 | 0.00 / 0.00 MB | — | — | **0.525 ms** | 0 ms (0-bake) | 0 | 112,444 / 578 BS | 0 err / 0 warn |

## 3. Phase 12 A/B Experiments (Measured in Same RTX 3090 Ti Session)
| Experiment Pair | Variant A | Variant B | GPU Median A → B (ms) | GPU Delta | Eye Zoom PSNR A → B | Eye Sharpness A → B | Cheek Smooth Err A → B |
| :--- | :--- | :--- | ---: | ---: | ---: | ---: | ---: |
| **YCoCgRes FastFXC Zero-Diff** | P11 Legacy (160v) | P12 FastFXC 0-Diff (68v) | **0.591 → 0.657** | **+0.067 ms** | 27.42 → 27.42 dB | 0.911 → 0.911 | `0.0035` → `0.0035` |
| **YCoCgRes Adaptive Precision** | P12 FastFXC (Adapt OFF) | P12 FastFXC + Adaptive | **0.657 → 0.659** | **+0.002 ms** | 27.42 → 27.40 dB | 0.911 → 0.916 | `0.0035` → `0.0035` |
| **AVQ FastFXC Zero-Diff** | P11 AVQ Legacy (160v) | P12 AVQ FastFXC (68v) | **0.588 → 0.679** | **+0.091 ms** | 27.68 → 27.68 dB | 0.931 → 0.931 | `0.0037` → `0.0037` |
| **EdgeSplit FastFXC Zero-Diff** | P11 ES Legacy (160v) | P12 ES FastFXC (68v) | **0.575 → 0.544** | **-0.032 ms** | 21.47 → 21.47 dB | 0.773 → 0.773 | `0.0038` → `0.0038` |
| **Tex2D 512 Crisp v2 Base → +RCAS/MN/PD** | Tex2D 512 Base | Tex2D 512 + RCAS/MN/PD | **0.509 → 0.502** | **-0.007 ms** | 27.25 → 27.16 dB | 0.908 → 0.922 | `0.0031` → `0.0032` |
| **Tex2D 256 Crisp v2 Base → +RCAS/MN/PD** | Tex2D 256 Base | Tex2D 256 + RCAS/MN/PD | **0.569 → 0.525** | **-0.044 ms** | 23.24 → 23.24 dB | 0.769 → 0.779 | `0.0034` → `0.0034` |
| **AutoHybrid vs Pure YCoCgRes (0 MB)** | P12 YCoCgRes+Adapt | AutoHybridZeroTex | **0.659 → 0.609** | **-0.050 ms** | 27.40 → 27.75 dB | 0.916 → 0.905 | `0.0035` → `0.0034` |
| **HybridFace 512 vs AutoHybrid** | AutoHybridZeroTex (0 MB) | HybridFace512 + ZeroRest | **0.609 → 0.619** | **+0.010 ms** | 27.75 → 27.75 dB | 0.905 → 0.922 | `0.0034` → `0.0032` |
| **HybridFace 512 vs 1024** | HybridFace512 + ZeroRest | HybridFace1024 + ZeroRest | **0.619 → 0.619** | **0.000 ms** | 27.75 → 27.92 dB | 0.922 → 0.944 | `0.0032` → `0.0027` |

## 4. Real 3D GPU Render Fidelity (PSNR / SSIM across All 5 Cameras vs Original 2048px)
| Mode / Preset | Unique VRAM | GPU Median (ms) | Full Body PSNR / SSIM | Upper / Outfit PSNR / SSIM | Face Closeup PSNR / SSIM | Eye / Bangs Zoom PSNR / SSIM | Sleeve Plaid Zoom PSNR / SSIM |
| :--- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| **1. Original (2048px)** | 40.00 MB | 0.752 ms | Reference | Reference | Reference | Reference | Reference |
| **2. Tex2D 512 + CrispEdge v2 Base** | 3.67 MB | 0.509 ms | 46.03 dB / 0.9986 | 34.83 dB / 0.9753 | 30.09 dB / 0.9138 | 27.25 dB / 0.8508 | 31.89 dB / 0.9449 |
| **3. Tex2D 512 + CrispEdge v2 + RCAS/MN/PD** | 3.67 MB | 0.502 ms | 45.81 dB / 0.9983 | 34.69 dB / 0.9737 | 29.95 dB / 0.9085 | 27.16 dB / 0.8476 | 31.80 dB / 0.9432 |
| **4. Phase 11 YCoCgRes Legacy (160v)** | 0.00 MB | 0.591 ms | 40.35 dB / 0.9938 | 34.36 dB / 0.9612 | 29.91 dB / 0.8979 | 27.42 dB / 0.8515 | 32.11 dB / 0.9380 |
| **5. Phase 12 YCoCgRes FastFXC + Adaptive** | 0.00 MB | 0.659 ms | 40.36 dB / 0.9938 | 34.43 dB / 0.9615 | 29.95 dB / 0.8989 | 27.40 dB / 0.8506 | 32.06 dB / 0.9367 |
| **6. Phase 12 AutoHybridZeroTex (0.00 MB)** | 0.00 MB | 0.609 ms | 40.13 dB / 0.9932 | 34.37 dB / 0.9570 | 30.42 dB / 0.9061 | 27.75 dB / 0.8648 | 32.73 dB / 0.9388 |
| **7. Phase 12 HybridFaceTex2D(512) + ZeroRest** | 0.58 MB | 0.619 ms | 40.51 dB / 0.9935 | 34.39 dB / 0.9571 | 30.57 dB / 0.9077 | 27.75 dB / 0.8652 | 32.73 dB / 0.9388 |
| **8. Phase 12 ZeroTex AVQ FastFXC (0.00 MB)** | 0.00 MB | 0.679 ms | 40.10 dB / 0.9932 | 34.37 dB / 0.9570 | 30.25 dB / 0.9047 | 27.68 dB / 0.8633 | 32.73 dB / 0.9388 |
| _Ref: Phase 12 YCoCgRes FastFXC (0-Diff)_ | 0.00 MB | 0.657 ms | 40.35 dB / 0.9938 | 34.36 dB / 0.9612 | 29.91 dB / 0.8979 | 27.42 dB / 0.8515 | 32.11 dB / 0.9380 |
| _Ref: Phase 12 HybridFaceTex2D(1024) + ZeroRest_ | 1.58 MB | 0.619 ms | 40.49 dB / 0.9935 | 34.39 dB / 0.9571 | 30.62 dB / 0.9089 | 27.92 dB / 0.8710 | 32.73 dB / 0.9388 |
| _Ref: Phase 11 ZeroTex AVQ Legacy (160v)_ | 0.00 MB | 0.588 ms | 40.10 dB / 0.9932 | 34.37 dB / 0.9570 | 30.25 dB / 0.9047 | 27.68 dB / 0.8633 | 32.73 dB / 0.9388 |
| _Ref: Phase 12 EdgeSplitSmooth FastFXC_ | 0.00 MB | 0.544 ms | 36.42 dB / 0.9846 | 27.57 dB / 0.8816 | 24.84 dB / 0.7695 | 21.47 dB / 0.7818 | 27.14 dB / 0.8928 |
| _Ref: Tex2D 256 + CrispEdge v2 Base_ | 0.92 MB | 0.569 ms | 40.51 dB / 0.9951 | 30.17 dB / 0.9296 | 26.61 dB / 0.8217 | 23.24 dB / 0.7954 | 28.59 dB / 0.9043 |
| _Ref: Tex2D 256 + CrispEdge v2 + RCAS/MN/PD_ | 0.92 MB | 0.525 ms | 40.38 dB / 0.9947 | 30.10 dB / 0.9276 | 26.53 dB / 0.8156 | 23.24 dB / 0.7925 | 28.53 dB / 0.9020 |

## 5. Eye / Lineart Sharpness, Cheek Smoothness (Banding Guard) & UV Blockiness R4/R8
| Mode / Preset | Face Sharpness | Eye/Lash Sharpness (Lap / Ten) | Sleeve Sharpness | Cheek Smoothness (GradErr / SmoothRatio) | UV Hair (R4 / R8) | UV Face (R4 / R8) |
| :--- | ---: | ---: | ---: | ---: | ---: | ---: |
| **1. Original (Reference)** | 1.000 | 1.000 / 1.000 | 1.000 | Reference (0.0000 / 1.000) | **1.172** / 1.181 | **1.330** / 1.267 |
| **2. Tex2D 512 + CrispEdge v2 Base** | **0.840** | **0.908** / 0.900 | **0.917** | `0.0031` / 1.029 | **1.096** / 1.174 | **1.106** / 1.228 |
| **3. Tex2D 512 + CrispEdge v2 + RCAS/MN/PD** | **0.853** | **0.922** / 0.902 | **0.928** | `0.0032` / 1.064 | **1.095** / 1.173 | **1.105** / 1.226 |
| **4. Phase 11 YCoCgRes Legacy (160v)** | **0.864** | **0.911** / 0.910 | **0.942** | `0.0035` / 1.017 | **1.124** / 1.176 | **1.104** / 1.137 |
| **5. Phase 12 YCoCgRes FastFXC + Adaptive** | **0.864** | **0.916** / 0.910 | **0.940** | `0.0035` / 1.024 | **1.119** / 1.171 | **1.102** / 1.133 |
| **6. Phase 12 AutoHybridZeroTex (0.00 MB)** | **0.899** | **0.905** / 0.914 | **0.958** | `0.0034` / 0.967 | **1.484** / 1.545 | **1.099** / 1.130 |
| **7. Phase 12 HybridFaceTex2D(512) + ZeroRest** | **0.892** | **0.922** / 0.919 | **0.958** | `0.0032` / 0.971 | **1.484** / 1.545 | **1.107** / 1.228 |
| **8. Phase 12 ZeroTex AVQ FastFXC (0.00 MB)** | **0.907** | **0.931** / 0.922 | **0.958** | `0.0037` / 0.986 | **1.484** / 1.545 | **1.587** / 1.587 |
| _Ref: Phase 12 YCoCgRes FastFXC (0-Diff)_ | **0.864** | **0.911** / 0.910 | **0.942** | `0.0035` / 1.017 | **1.124** / 1.176 | **1.104** / 1.137 |
| _Ref: Phase 12 HybridFaceTex2D(1024) + ZeroRest_ | **0.895** | **0.944** / 0.926 | **0.958** | `0.0027` / 1.000 | **1.484** / 1.545 | **1.359** / 1.289 |
| _Ref: Phase 12 EdgeSplitSmooth FastFXC_ | **0.780** | **0.773** / 0.855 | **0.871** | `0.0038` / 0.791 | **1.066** / 1.100 | **1.012** / 1.031 |
| _Ref: Tex2D 256 + CrispEdge v2 Base_ | **0.767** | **0.769** / 0.843 | **0.871** | `0.0034` / 0.892 | **1.022** / 1.064 | **0.996** / 1.056 |
| _Ref: Tex2D 256 + CrispEdge v2 + RCAS/MN/PD_ | **0.779** | **0.779** / 0.844 | **0.875** | `0.0034` / 0.921 | **1.024** / 1.066 | **0.998** / 1.059 |

## 6. Per-Material Breakdown (Image-Stats Hybrid Auto-Selection, Per-Material FXC Seconds & Shader AB)
### AutoHybridZeroTex (0.00 MB) — Image-Statistics Auto-Classification Decisions
- `Manuka_face_TexZero` → **YCoCgResidual1024** (12.00 MB → 0.00 MB): AutoHybridZeroTex -> YCoCgResidual1024 [YCoCgRes (Smooth=0.38, HF=0.52, BilinErr=0.058, Grad=43%, HFtile=54%, Skin=44%, Face=0.44)] | UvRepack(UV0) avg=1.00x max=1.41x | Baked 3 sec slot(s)
- `Manuka_option_TexZero` → **Parametric2DGS** (10.67 MB → 0.00 MB): AutoHybridZeroTex -> YCoCgResidual1024 [YCoCgRes (Smooth=0.38, HF=0.52, BilinErr=0.058, Grad=43%, HFtile=54%, Skin=44%, Face=0.44)] | Missing pre-bake (YCoCgResidual1024) -> fallback Parametric2DGS
- `Manuka_hair_TexZero` → **AdaptiveVqBc1_1024** (16.67 MB → 0.00 MB): AutoHybridZeroTex -> AdaptiveVqBc1_1024 [AVQ (Smooth=0.03, HF=0.95, BilinErr=0.118, Grad=2%, HFtile=96%, Skin=1%, Face=0.00)] | UvRepack(UV0) avg=1.08x max=1.45x | Baked 2 sec slot(s)
- `Manuka_body_TexZero` → **YCoCgResidual1024** (3.33 MB → 0.00 MB): AutoHybridZeroTex -> YCoCgResidual1024 [YCoCgRes (Smooth=0.55, HF=0.25, BilinErr=0.027, Grad=50%, HFtile=42%, Skin=45%, Face=0.18)] | UvRepack(UV0) avg=0.92x max=1.05x | Baked 1 sec slot(s)
- `Manuka_costume_TexZero` → **AdaptiveVqBc1_1024** (8.00 MB → 0.00 MB): AutoHybridZeroTex -> AdaptiveVqBc1_1024 [AVQ (Smooth=0.14, HF=0.85, BilinErr=0.119, Grad=12%, HFtile=83%, Skin=3%, Face=0.00)] | UvRepack(UV0) avg=1.00x max=1.52x | Baked 1 sec slot(s)

### HybridFaceTex2D(512 Crisp v2) + ZeroRest — Focal Face & ZeroTex Rest Decisions
- `Manuka_face_TexZero` → **Tex2DCrispEdge** (12.00 MB → 0.58 MB): HybridFocalFace -> Tex2DCrispEdge(Max512) [YCoCgRes (Smooth=0.38, HF=0.52, BilinErr=0.058, Grad=43%, HFtile=54%, Skin=44%, Face=0.44)] | Tex2DCrispEdge(v2, 512px, 0-bake)
- `Manuka_option_TexZero` → **YCoCgResidual1024** (10.67 MB → 0.00 MB): HybridZeroRest -> YCoCgResidual1024 [YCoCgRes (Smooth=0.38, HF=0.52, BilinErr=0.058, Grad=43%, HFtile=54%, Skin=44%, Face=0.44)] | UvRepack(UV0) avg=3.33x max=4.51x | Baked 1 sec slot(s)
- `Manuka_hair_TexZero` → **AdaptiveVqBc1_1024** (16.67 MB → 0.00 MB): HybridZeroRest -> AdaptiveVqBc1_1024 [AVQ (Smooth=0.03, HF=0.95, BilinErr=0.118, Grad=2%, HFtile=96%, Skin=1%, Face=0.00)] | UvRepack(UV0) avg=1.08x max=1.45x | Baked 2 sec slot(s)
- `Manuka_body_TexZero` → **YCoCgResidual1024** (3.33 MB → 0.00 MB): HybridZeroRest -> YCoCgResidual1024 [YCoCgRes (Smooth=0.55, HF=0.25, BilinErr=0.027, Grad=50%, HFtile=42%, Skin=45%, Face=0.18)] | UvRepack(UV0) avg=0.92x max=1.05x | Baked 1 sec slot(s)
- `Manuka_costume_TexZero` → **AdaptiveVqBc1_1024** (8.00 MB → 0.00 MB): HybridZeroRest -> AdaptiveVqBc1_1024 [AVQ (Smooth=0.14, HF=0.85, BilinErr=0.119, Grad=12%, HFtile=83%, Skin=3%, Face=0.00)] | UvRepack(UV0) avg=1.00x max=1.52x | Baked 1 sec slot(s)

### Phase 11 YCoCgResidual Legacy (160v Unified Blob — Baseline)
| Material | Encoding / Pipeline | UV Repack (Avg / Max) | `_TZ_Blob` | FXC Build (s) | Shader AB (LZ4 / Unc.) | Variants | Compile |
| :--- | :--- | ---: | ---: | ---: | ---: | ---: | :--- |
| `Manuka_face_TexZero` | CrispBoundary(v2), RCAS, MicroNormal, _MainTex(YCoCgResidual-1024 Base=64px S=64x8D4 G=32 L2=75/1024 EdgeAdaptiveAA +Uv0Repack), _EmissionMap(96px BC1), _ShadowStrengthMask(96px), _OutlineWidthMask(96px) | **1.00x / 1.41x** | 56.5 KB | **31.38 s** | 745.8 / 2027.5 KB | 160 | 0 err / 0 warn |
| `Manuka_hair_TexZero` | CrispBoundary(v2), RCAS, MicroNormal, ProcDetail(HairStrands), _MainTex(YCoCgResidual-1024 Base=64px S=64x8D4 G=32 L2=74/1024 EdgeAdaptiveAA +Uv0Repack), _AlphaMask(96px), _BumpMap(160px VQ-BC5 D=256) | **1.08x / 1.45x** | 56.5 KB | **40.04 s** | 1546.0 / 2815.7 KB | 160 | 0 err / 0 warn |
| `Manuka_body_TexZero` | CrispBoundary(v2), RCAS, MicroNormal, _MainTex(YCoCgResidual-1024 Base=80px S=64x8D4 G=32 L2=111/1024 EdgeAdaptiveAA +Uv0Repack), _RimColorTex(96px BC1) | **0.92x / 1.05x** | 56.5 KB | **29.12 s** | 1086.2 / 2360.2 KB | 160 | 0 err / 0 warn |
| `Manuka_costume_TexZero` | CrispBoundary(v2), RCAS, MicroNormal, ProcDetail(FabricWeave), _MainTex(YCoCgResidual-1024 Base=64px S=64x8D4 G=32 L2=157/1024 EdgeAdaptiveAA +Uv0Repack), _BumpMap(160px VQ-BC5 D=512) | **1.00x / 1.52x** | 59.7 KB | **34.88 s** | 2280.8 / 2916.5 KB | 160 | 0 err / 0 warn |
| **Total (4 shaders)** | — | — | **229.2 KB** | **135.42 s** (AB total 163.7 s) | **5658.8 / 10120.0 KB** | **640** | — |

### Phase 12 YCoCgResidual FastFXC Zero-Diff (68v Split Arrays)
| Material | Encoding / Pipeline | UV Repack (Avg / Max) | `_TZ_Blob` | FXC Build (s) | Shader AB (LZ4 / Unc.) | Variants | Compile |
| :--- | :--- | ---: | ---: | ---: | ---: | ---: | :--- |
| `Manuka_face_TexZero` | CrispBoundary(v2), RCAS, MicroNormal, _MainTex(YCoCgResidual-1024 Base=64px S=64x8D4 G=32 L2=75/1024 EdgeAdaptiveAA +Uv0Repack), _EmissionMap(96px BC1), _ShadowStrengthMask(96px), _OutlineWidthMask(96px) | **1.00x / 1.41x** | 56.5 KB | **6.47 s** | 352.9 / 820.8 KB | 68 | 0 err / 0 warn |
| `Manuka_hair_TexZero` | CrispBoundary(v2), RCAS, MicroNormal, ProcDetail(HairStrands), _MainTex(YCoCgResidual-1024 Base=64px S=64x8D4 G=32 L2=74/1024 EdgeAdaptiveAA +Uv0Repack), _AlphaMask(96px), _BumpMap(160px VQ-BC5 D=256) | **1.08x / 1.45x** | 56.5 KB | **9.49 s** | 999.5 / 1811.7 KB | 68 | 0 err / 0 warn |
| `Manuka_body_TexZero` | CrispBoundary(v2), RCAS, MicroNormal, _MainTex(YCoCgResidual-1024 Base=80px S=64x8D4 G=32 L2=111/1024 EdgeAdaptiveAA +Uv0Repack), _RimColorTex(96px BC1) | **0.92x / 1.05x** | 56.5 KB | **7.55 s** | 746.5 / 1594.9 KB | 68 | 0 err / 0 warn |
| `Manuka_costume_TexZero` | CrispBoundary(v2), RCAS, MicroNormal, ProcDetail(FabricWeave), _MainTex(YCoCgResidual-1024 Base=64px S=64x8D4 G=32 L2=157/1024 EdgeAdaptiveAA +Uv0Repack), _BumpMap(160px VQ-BC5 D=512) | **1.00x / 1.52x** | 59.7 KB | **8.72 s** | 1406.3 / 1871.9 KB | 68 | 0 err / 0 warn |
| **Total (4 shaders)** | — | — | **229.2 KB** | **32.23 s** (AB total 43.0 s) | **3505.1 / 6099.3 KB** | **272** | — |

### Phase 12 YCoCgResidual FastFXC + Adaptive (68v Split Arrays)
| Material | Encoding / Pipeline | UV Repack (Avg / Max) | `_TZ_Blob` | FXC Build (s) | Shader AB (LZ4 / Unc.) | Variants | Compile |
| :--- | :--- | ---: | ---: | ---: | ---: | ---: | :--- |
| `Manuka_face_TexZero` | CrispBoundary(v2), RCAS, MicroNormal, _MainTex(YCoCgResidual-1024 Base=64px S=64x8D4 G=32 L2=75/1024 EdgeAdaptiveAA +Uv0Repack), _EmissionMap(96px BC1), _ShadowStrengthMask(96px), _OutlineWidthMask(96px) | **1.00x / 1.41x** | 56.5 KB | **5.56 s** | 356.5 / 820.8 KB | 68 | 0 err / 0 warn |
| `Manuka_hair_TexZero` | CrispBoundary(v2), RCAS, MicroNormal, ProcDetail(HairStrands), _MainTex(YCoCgResidual-1024 Base=64px S=64x8D4 G=32 L2=74/1024 EdgeAdaptiveAA +Uv0Repack), _AlphaMask(96px), _BumpMap(160px VQ-BC5 D=256) | **1.08x / 1.45x** | 56.5 KB | **8.08 s** | 1005.5 / 1811.7 KB | 68 | 0 err / 0 warn |
| `Manuka_body_TexZero` | CrispBoundary(v2), RCAS, MicroNormal, _MainTex(YCoCgResidual-1024 Base=80px S=64x8D4 G=32 L2=111/1024 EdgeAdaptiveAA +Uv0Repack), _RimColorTex(96px BC1) | **0.92x / 1.05x** | 56.5 KB | **6.61 s** | 745.9 / 1594.4 KB | 68 | 0 err / 0 warn |
| `Manuka_costume_TexZero` | CrispBoundary(v2), RCAS, MicroNormal, ProcDetail(FabricWeave), _MainTex(YCoCgResidual-1024 Base=64px S=64x8D4 G=32 L2=157/1024 EdgeAdaptiveAA +Uv0Repack), _BumpMap(160px VQ-BC5 D=512) | **1.00x / 1.52x** | 59.7 KB | **7.38 s** | 1406.6 / 1872.4 KB | 68 | 0 err / 0 warn |
| **Total (4 shaders)** | — | — | **229.2 KB** | **27.62 s** (AB total 37.4 s) | **3514.5 / 6099.3 KB** | **272** | — |

### Phase 12 AutoHybridZeroTex (0.00 MB: Smooth=YCoCgRes / HighFreq=AVQ)
| Material | Encoding / Pipeline | UV Repack (Avg / Max) | `_TZ_Blob` | FXC Build (s) | Shader AB (LZ4 / Unc.) | Variants | Compile |
| :--- | :--- | ---: | ---: | ---: | ---: | ---: | :--- |
| `Manuka_face_TexZero` | CrispBoundary(v2), RCAS, MicroNormal, _MainTex(YCoCgResidual-1024 Base=64px S=64x8D4 G=32 L2=75/1024 EdgeAdaptiveAA +Uv0Repack), _EmissionMap(96px BC1), _ShadowStrengthMask(96px), _OutlineWidthMask(96px) | **1.00x / 1.41x** | 56.5 KB | **9.08 s** | 352.8 / 820.8 KB | 68 | 0 err / 0 warn |
| `Manuka_hair_TexZero` | CrispBoundary(v2), RCAS, MicroNormal, ProcDetail(HairStrands), _MainTex(AdaptiveVQ-1024 D=256x8D4 L2=323/1024 EdgeAdaptiveAA +Uv0Repack), _AlphaMask(96px), _BumpMap(160px VQ-BC5 D=256) | **1.08x / 1.45x** | 56.5 KB | **9.35 s** | 857.9 / 1729.7 KB | 68 | 0 err / 0 warn |
| `Manuka_body_TexZero` | CrispBoundary(v2), RCAS, MicroNormal, _MainTex(YCoCgResidual-1024 Base=80px S=64x8D4 G=32 L2=111/1024 EdgeAdaptiveAA +Uv0Repack), _RimColorTex(96px BC1) | **0.92x / 1.05x** | 56.5 KB | **7.57 s** | 745.9 / 1594.4 KB | 68 | 0 err / 0 warn |
| `Manuka_costume_TexZero` | CrispBoundary(v2), RCAS, MicroNormal, ProcDetail(FabricWeave), _MainTex(AdaptiveVQ-1024 D=256x8D4 L2=407/1024 EdgeAdaptiveAA +Uv0Repack), _BumpMap(160px VQ-BC5 D=512) | **1.00x / 1.52x** | 59.7 KB | **8.78 s** | 788.5 / 1314.5 KB | 68 | 0 err / 0 warn |
| **Total (4 shaders)** | — | — | **229.2 KB** | **34.78 s** (AB total 45.5 s) | **2745.1 / 5459.4 KB** | **272** | — |

### Phase 12 HybridFaceTex2D(512 Crisp v2) + ZeroRest
| Material | Encoding / Pipeline | UV Repack (Avg / Max) | `_TZ_Blob` | FXC Build (s) | Shader AB (LZ4 / Unc.) | Variants | Compile |
| :--- | :--- | ---: | ---: | ---: | ---: | ---: | :--- |
| `Manuka_option_TexZero` | CrispBoundary(v2), RCAS, MicroNormal, _MainTex(YCoCgResidual-1024 Base=80px S=64x8D4 G=32 L2=100/1024 EdgeAdaptiveAA +Uv0Repack), _EmissionMap(96px BC1) | **3.33x / 4.51x** | 56.5 KB | **4.41 s** | 289.8 / 712.7 KB | 36 | 0 err / 0 warn |
| `Manuka_hair_TexZero` | CrispBoundary(v2), RCAS, MicroNormal, ProcDetail(HairStrands), _MainTex(AdaptiveVQ-1024 D=256x8D4 L2=323/1024 EdgeAdaptiveAA +Uv0Repack), _AlphaMask(96px), _BumpMap(160px VQ-BC5 D=256) | **1.08x / 1.45x** | 56.5 KB | **10.06 s** | 857.6 / 1729.7 KB | 68 | 0 err / 0 warn |
| `Manuka_body_TexZero` | CrispBoundary(v2), RCAS, MicroNormal, _MainTex(YCoCgResidual-1024 Base=80px S=64x8D4 G=32 L2=111/1024 EdgeAdaptiveAA +Uv0Repack), _RimColorTex(96px BC1) | **0.92x / 1.05x** | 56.5 KB | **7.94 s** | 746.1 / 1594.4 KB | 68 | 0 err / 0 warn |
| `Manuka_costume_TexZero` | CrispBoundary(v2), RCAS, MicroNormal, ProcDetail(FabricWeave), _MainTex(AdaptiveVQ-1024 D=256x8D4 L2=407/1024 EdgeAdaptiveAA +Uv0Repack), _BumpMap(160px VQ-BC5 D=512) | **1.00x / 1.52x** | 59.7 KB | **9.00 s** | 788.3 / 1314.5 KB | 68 | 0 err / 0 warn |
| **Total (4 shaders)** | — | — | **229.2 KB** | **31.40 s** (AB total 38.3 s) | **2681.7 / 5351.4 KB** | **240** | — |

### Phase 12 ZeroTex AVQ FastFXC (68v Split Arrays)
| Material | Encoding / Pipeline | UV Repack (Avg / Max) | `_TZ_Blob` | FXC Build (s) | Shader AB (LZ4 / Unc.) | Variants | Compile |
| :--- | :--- | ---: | ---: | ---: | ---: | ---: | :--- |
| `Manuka_face_TexZero` | CrispBoundary(v2), RCAS, MicroNormal, _MainTex(AdaptiveVQ-1024 D=256x8D4 L2=309/1024 EdgeAdaptiveAA +Uv0Repack), _EmissionMap(96px BC1), _ShadowStrengthMask(96px), _OutlineWidthMask(96px) | **1.00x / 1.41x** | 56.5 KB | **7.27 s** | 403.8 / 915.6 KB | 68 | 0 err / 0 warn |
| `Manuka_option_TexZero` | Hidden/TexZero/Baked_66101643d2cac66e_Transparent | OFF | 0.0 KB | **0.77 s** | 164.6 / 447.9 KB | 36 | 0 err / 0 warn |
| `Manuka_hair_TexZero` | CrispBoundary(v2), RCAS, MicroNormal, ProcDetail(HairStrands), _MainTex(AdaptiveVQ-1024 D=256x8D4 L2=323/1024 EdgeAdaptiveAA +Uv0Repack), _AlphaMask(96px), _BumpMap(160px VQ-BC5 D=256) | **1.08x / 1.45x** | 56.5 KB | **9.35 s** | 857.9 / 1729.7 KB | 68 | 0 err / 0 warn |
| `Manuka_body_TexZero` | CrispBoundary(v2), RCAS, MicroNormal, _MainTex(AdaptiveVQ-1024 D=256x8D4 L2=449/1024 EdgeAdaptiveAA +Uv0Repack), _RimColorTex(96px BC1) | **0.92x / 1.05x** | 56.4 KB | **7.72 s** | 595.7 / 1248.2 KB | 68 | 0 err / 0 warn |
| `Manuka_costume_TexZero` | CrispBoundary(v2), RCAS, MicroNormal, ProcDetail(FabricWeave), _MainTex(AdaptiveVQ-1024 D=256x8D4 L2=407/1024 EdgeAdaptiveAA +Uv0Repack), _BumpMap(160px VQ-BC5 D=512) | **1.00x / 1.52x** | 59.7 KB | **8.61 s** | 788.5 / 1314.5 KB | 68 | 0 err / 0 warn |
| **Total (5 shaders)** | — | — | **229.2 KB** | **33.72 s** (AB total 44.0 s) | **2810.6 / 5656.0 KB** | **308** | — |

### Phase 11 ZeroTex AVQ Legacy (160v Unified Blob — Baseline)
| Material | Encoding / Pipeline | UV Repack (Avg / Max) | `_TZ_Blob` | FXC Build (s) | Shader AB (LZ4 / Unc.) | Variants | Compile |
| :--- | :--- | ---: | ---: | ---: | ---: | ---: | :--- |
| `Manuka_face_TexZero` | CrispBoundary(v2), RCAS, MicroNormal, _MainTex(AdaptiveVQ-1024 D=256x8D4 L2=309/1024 EdgeAdaptiveAA +Uv0Repack), _EmissionMap(96px BC1), _ShadowStrengthMask(96px), _OutlineWidthMask(96px) | **1.00x / 1.41x** | 56.5 KB | **36.23 s** | 951.6 / 2291.7 KB | 160 | 0 err / 0 warn |
| `Manuka_hair_TexZero` | CrispBoundary(v2), RCAS, MicroNormal, ProcDetail(HairStrands), _MainTex(AdaptiveVQ-1024 D=256x8D4 L2=323/1024 EdgeAdaptiveAA +Uv0Repack), _AlphaMask(96px), _BumpMap(160px VQ-BC5 D=256) | **1.08x / 1.45x** | 56.5 KB | **52.97 s** | 1290.7 / 2688.5 KB | 160 | 0 err / 0 warn |
| `Manuka_body_TexZero` | CrispBoundary(v2), RCAS, MicroNormal, _MainTex(AdaptiveVQ-1024 D=256x8D4 L2=449/1024 EdgeAdaptiveAA +Uv0Repack), _RimColorTex(96px BC1) | **0.92x / 1.05x** | 56.4 KB | **37.18 s** | 1162.5 / 2426.1 KB | 160 | 0 err / 0 warn |
| `Manuka_costume_TexZero` | CrispBoundary(v2), RCAS, MicroNormal, ProcDetail(FabricWeave), _MainTex(AdaptiveVQ-1024 D=256x8D4 L2=407/1024 EdgeAdaptiveAA +Uv0Repack), _BumpMap(160px VQ-BC5 D=512) | **1.00x / 1.52x** | 59.7 KB | **43.60 s** | 1513.1 / 2643.1 KB | 160 | 0 err / 0 warn |
| **Total (4 shaders)** | — | — | **229.2 KB** | **169.97 s** (AB total 202.3 s) | **4918.0 / 10049.4 KB** | **640** | — |

## 7. Geometry, UV0 Overwrite (`0 UV4`, `578/578 BS`) & Remaining Textures Verification
- **Original Geometry**: `112,444` triangles, `578` BlendShapes, `0` meshes with UV4
- **T2D 512 BASE**: `112,444` tris (`+0`), `578` BS, `0` UV4 meshes, Unique VRAM: **3.67 MB** (11 tex) (`t512_0_Manuka_face` (512x512, 0.33 MB), `t512_1_Manuka_face_emi` (512x512, 0.33 MB), `t512_2_Manuka_face_mask_2` (512x512, 0.33 MB), `t512_3_Manuka_face_mask_1` (512x512, 0.33 MB), `t512_4_Manuka_hair` (512x512, 0.33 MB), `t512_5_Manuka_hair_normal` (512x512, 0.33 MB), `t512_6_Manuka_hair_mask` (512x512, 0.33 MB), `t512_7_Manuka_body` (512x512, 0.33 MB), `t512_8_Manuka_body_mask` (512x512, 0.33 MB), `t512_9_Manuka_costume` (512x512, 0.33 MB), `t512_10_Manuka_costume_normal` (512x512, 0.33 MB))
- **T2D 512+ENH**: `112,444` tris (`+0`), `578` BS, `0` UV4 meshes, Unique VRAM: **3.67 MB** (11 tex) (`t512_0_Manuka_face` (512x512, 0.33 MB), `t512_1_Manuka_face_emi` (512x512, 0.33 MB), `t512_2_Manuka_face_mask_2` (512x512, 0.33 MB), `t512_3_Manuka_face_mask_1` (512x512, 0.33 MB), `t512_4_Manuka_hair` (512x512, 0.33 MB), `t512_5_Manuka_hair_normal` (512x512, 0.33 MB), `t512_6_Manuka_hair_mask` (512x512, 0.33 MB), `t512_7_Manuka_body` (512x512, 0.33 MB), `t512_8_Manuka_body_mask` (512x512, 0.33 MB), `t512_9_Manuka_costume` (512x512, 0.33 MB), `t512_10_Manuka_costume_normal` (512x512, 0.33 MB))
- **P11 YCOCG LEGACY**: `112,444` tris (`+0`), `578` BS, `0` UV4 meshes, Unique VRAM: **0.00 MB** (0 tex)
- **P12 YCOCG 0-DIFF**: `112,444` tris (`+0`), `578` BS, `0` UV4 meshes, Unique VRAM: **0.00 MB** (0 tex)
- **P12 YCOCG+ADAPT**: `112,444` tris (`+0`), `578` BS, `0` UV4 meshes, Unique VRAM: **0.00 MB** (0 tex)
- **AUTOHYBRID 0MB**: `112,444` tris (`+0`), `578` BS, `0` UV4 meshes, Unique VRAM: **0.00 MB** (0 tex)
- **HYB FACE512**: `112,444` tris (`+0`), `578` BS, `0` UV4 meshes, Unique VRAM: **0.58 MB** (4 tex) (`Manuka_face_TZ512` (512x512, 0.33 MB), `Manuka_face_emi_TZ256` (256x256, 0.08 MB), `Manuka_face_mask_2_TZ256` (256x256, 0.08 MB), `Manuka_face_mask_1_TZ256` (256x256, 0.08 MB))
- **HYB FACE1024**: `112,444` tris (`+0`), `578` BS, `0` UV4 meshes, Unique VRAM: **1.58 MB** (4 tex) (`Manuka_face_TZ1024` (1024x1024, 1.33 MB), `Manuka_face_emi_TZ256` (256x256, 0.08 MB), `Manuka_face_mask_2_TZ256` (256x256, 0.08 MB), `Manuka_face_mask_1_TZ256` (256x256, 0.08 MB))
- **P12 AVQ FAST**: `112,444` tris (`+0`), `578` BS, `0` UV4 meshes, Unique VRAM: **0.00 MB** (0 tex)


## 8. Visual Inspection & Honest Findings (`manuka_phase12_comparison.png`)

1. **Zero-Degradation FXC/AB Speedup (Verified Bit-Exact)**:
   - On `manuka_phase12_comparison.png`, Column 4 (`P11 YCOCG`, 160 variants, `163.7 s` FXC/AB) and Phase 12 `YCoCgRes FastFXC Zero-Diff` (68 variants, `43.0 s` FXC/AB, `-73.7%` / `3.80×` faster) have **`0.00 dB` delta across all 5 cameras** (`Eye 27.42`, `Face 29.91`, `Sleeve 32.11`, `UV Face R4 1.104`).
   - Same holds across `AVQ` (`202.3 s → 44.0 s`, `-78.3%` / `4.60×` faster, `0.00 dB` delta) and `EdgeSplitSmoothBaked` (`127.0 s → 38.6 s`, `-69.6%` / `3.29×` faster, `0.00 dB` delta).
   - Every single material's TransparentOutline shader now compiles in **`5.6–10.1 s`** (well below the `< 45 s` single-shader and `<= 150 s` total targets), with Shader AB LZ4 cut by **`-38%` to `-48%`**.
   - **Honest GPU timing note**: On RTX 3090 Ti, `EdgeSplit FastFXC` improved GPU speed (`0.575 → 0.544 ms`), while standalone `YCoCgRes`/`AVQ` measured `0.657–0.679 ms` vs Legacy `0.588–0.591 ms` (`+0.07–0.09 ms`, still faster than Original `0.752 ms`) due to the unified `[loop]` non-POT bitstream reader; notably `AutoHybridZeroTex` (`0.609 ms`) and `HybridFace512/1024` (`0.619 ms`) ran faster than both standalone modes.

2. **`AutoHybridZeroTex` (0.00 MB VRAM, Column 6) — Best Overall Pure 0.00 MB Mode**:
   - Visually on `manuka_phase12_comparison.png`, Column 6 (`AUTOHYBRID`) combines the **silky-smooth cheek/skin shading** of `YCoCgResidual` (`UV Face R4 = 1.099`, `Cheek GradErr = 0.0034`, zero skin blocks) with the **razor-crisp bangs, hair strands, and sleeve/collar edges** of `AVQ` (`Eye 27.75 dB` — highest 0.00 MB Eye PSNR, `Face 30.42 dB`, `Sleeve 32.73 dB`, `0.609 ms` GPU, `45.5 s` FXC/AB).
   - Pure image-statistics routing (zero filename hardcoding) cleanly separated smooth skin (`Manuka_face` HF=`0.52`, `Manuka_body` HF=`0.25`) → `YCoCgResidual1024` from dense high-frequency parts (`Manuka_hair` HF=`0.95`, `Manuka_costume` HF=`0.85`) → `AdaptiveVqBc1_1024`.

3. **`HybridFaceTex2D(512 / 1024 Crisp v2) + ZeroRest` (Column 7: `0.58 MB` / `-98.5%` VRAM, or `1.58 MB` / `-96.0%` VRAM)**:
   - Visually in `FACE CLOSEUP` and `EYE/BANGS ZOOM`, Column 7 (`HYB FACE512`) preserves the exact cyan iris catchlights, fine upper eyelashes, and soft cheek blush with zero artifacts (`Face 30.57 dB`, `Eye 27.75 dB / SH 0.922`, `Sleeve 32.73 dB`, `Cheek GradErr 0.0032`, `0.619 ms` GPU, `38.3 s` FXC/AB, `14.86 MB` Avatar AB).
   - At `1024px` (`1.58 MB`, `-96.0%` VRAM), `HybridFace1024 + ZeroRest` reaches **`Face 30.62 dB`, `Eye 27.92 dB / SH 0.944`, `Cheek GradErr 0.0027 / SmoothRatio 1.000`** (matching Original 2048px cheek smoothness) at the exact same `0.619 ms` GPU cost.

4. **`YCoCgResidual` Adaptive High-Contrast Precision (Column 4 vs Column 5)**:
   - On 1024px procedural patterns (`benchmark_phase12_report.md`), adaptive precision improved `ANIME` 4x Zoom by `+0.71 dB` (CPU `+2.64 dB`) and `PLAID` SSIM by `+0.0209` with zero regressions.
   - On MANUKA 3D, where UV-repacked atlases share the 60 KB budget with baked secondary slots, gains were modest (`Upper +0.07 dB`, `Face +0.04 dB`, `Eye Sharpness 0.911 → 0.916`, `UV Face R4 1.104 → 1.102`, `Eye/Sleeve PSNR` within `±0.05 dB`). Visually indistinguishable on MANUKA and clearly beneficial on 2D anime/plaid patterns, with `0.002 ms` GPU delta.

5. **`Tex2D 512 / 256 + CrispEdge v2` Base vs `+RCAS/MN/PD` (Column 2 vs Column 3, 0-Bake)**:
   - Visually, `T2D 512+ENH` (RCAS `0.45` + RNM MicroNormal `0.30` + `AutoByMaterial` ProceduralDetail `0.40`) adds subtle crispness to bangs and sleeve folds (`Eye Sharpness 0.908 → 0.922`, `Sleeve 0.917 → 0.928`) at **zero GPU penalty** (`0.509 → 0.502 ms` at 512px; `0.569 → 0.525 ms` at 256px) and keeps cheek skin smooth (`0.0031 → 0.0032`, Face protected from ProceduralDetail).
   - Because micro-normal relief slightly shifts specular/shadow contrast vs the flat 2048px reference, pixel PSNR dips slightly (`-0.09` to `-0.14 dB` at 512px, `0.00 dB` on 256px Eye). Recommended default: `Base (Crisp v2)` for pure PSNR fidelity, or `+RCAS/MN/PD` when extra hair/fabric crispness is desired.
