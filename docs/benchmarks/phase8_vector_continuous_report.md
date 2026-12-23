# TexZero NDMF Phase 8 Continuous & Vector 3-Method x No-Bake/Baked Report (MANUKA)

- Unity Version: `2022.3.22f1` | Color Space: `Linear` | GPU: `NVIDIA GeForce RTX 3090 Ti`
- Target Avatar: `MANUKA_lilToon.prefab` (verified locally in `TexZero-Review`, third-party assets strictly excluded from git)
- GPU Timing Methodology: **30 warmup frames + 180 frames × 3 sets median**
- Threading Guarantee: **100% Single-Threaded & Deterministic C#** (zero `Parallel.For` / `Task.Run` / `System.Threading`)
- Sheet A (No-Bake vs Baked 6 Patterns, 7 cols × 5 rows, local only): `F:\earn-bot\unity-review\TexZero-Review\Benchmarks\manuka_phase8_bake_vs_nobake.png`
- Sheet B (Showdown vs Original / Tex2D 512 / Phase 7 Anti-Mosaic AVQ, 6 cols × 5 rows, local only): `F:\earn-bot\unity-review\TexZero-Review\Benchmarks\manuka_phase8_showdown.png`

## 1. Overall Summary (All 9 Configurations: VRAM, Pre-Bake, AB Sizes, GPU ms, C# Encode ms, Variants)
| Mode / Preset | Pre-Bake | Unique VRAM | Unique Tex | Avatar AB (LZ4 / Uncomp.) | Shader AB Total (LZ4 / Unc.) | Variants (Post-Strip) | GPU Frame (1024px Med.) | C# Encode/Bake (ms) | UV4 Meshes | Tri / BlendShape | Shader Compile |
| :--- | :---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | :--- |
| **Original (2048/1024px)** | No | **40.00 MB** | 11 | 25.84 / 77.48 MB | — | 3,393 | **1.177 ms** | — | 0 | 112,444 / 578 BS | 0 err / 0 warn |
| **Tex2D MaxSize=512 (Target)** | No | **3.67 MB** | 11 | 14.06 / 41.15 MB | — | 3,393 | **0.878 ms** | — | 0 | 112,444 / 578 BS | 0 err / 0 warn |
| **Phase 7 Anti-Mosaic AVQ+UV0+BC5** | Yes | **0.00 MB** | 0 | 17.08 / 37.06 MB | 4858.8 / 10260.2 KB | 640 | **0.654 ms** | 15418 ms | 0 | 112,444 / 578 BS | 0 err / 0 warn |
| **①-a EdgeSplitSmooth (No-Bake 1KB)** | No | **0.00 MB** | 0 | 12.53 / 37.46 MB | — | 3,398 | **0.580 ms** | 257 ms | 0 | 112,444 / 578 BS | 0 err / 0 warn |
| **①-b EdgeSplitSmooth (Baked 60KB)** | Yes | **0.00 MB** | 0 | 14.85 / 36.84 MB | 2691.7 / 6206.0 KB | 640 | **0.821 ms** | 7758 ms | 0 | 112,444 / 578 BS | 0 err / 0 warn |
| **②-a Parametric2DGS (No-Bake 1KB)** | No | **0.00 MB** | 0 | 12.54 / 37.46 MB | — | 3,398 | **0.513 ms** | 425 ms | 0 | 112,444 / 578 BS | 0 err / 0 warn |
| **②-b TiledGaussian2D (Baked 60KB)** | Yes | **0.00 MB** | 0 | 14.93 / 37.25 MB | 2602.5 / 5907.3 KB | 640 | **0.681 ms** | 9653 ms | 0 | 112,444 / 578 BS | 0 err / 0 warn |
| **③-a DiffusionCurves (No-Bake 1KB)** | No | **0.00 MB** | 0 | 12.56 / 37.46 MB | — | 3,398 | **0.762 ms** | 100 ms | 0 | 112,444 / 578 BS | 0 err / 0 warn |
| **③-b DiffusionCurves (Baked 60KB)** | Yes | **0.00 MB** | 0 | 14.27 / 36.89 MB | 1991.5 / 4732.0 KB | 640 | **0.669 ms** | 17570 ms | 0 | 112,444 / 578 BS | 0 err / 0 warn |

## 2. Real 3D GPU Render Fidelity (PSNR / SSIM across All 5 Cameras vs Original 2048/1024px)
| Mode / Preset | Pre-Bake | Unique VRAM | GPU Median (ms) | Full Body PSNR / SSIM | Upper / Outfit PSNR / SSIM | Face Closeup PSNR / SSIM | Eye / Bangs Zoom PSNR / SSIM | Sleeve Plaid Zoom PSNR / SSIM |
| :--- | :---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| **Original (2048/1024px)** | No | 40.00 MB | 1.177 ms | Reference | Reference | Reference | Reference | Reference |
| **Tex2D MaxSize=512** | No | 3.67 MB | 0.878 ms | 46.20 dB / 0.9986 | 34.67 dB / 0.9739 | 29.78 dB / 0.9080 | 26.66 dB / 0.8496 | 31.44 dB / 0.9391 |
| **Phase 7 Anti-Mosaic AVQ** | Yes | 0.00 MB | 0.654 ms | 40.15 dB / 0.9935 | 34.65 dB / 0.9592 | 30.47 dB / 0.9109 | 27.73 dB / 0.8667 | 32.82 dB / 0.9407 |
| **①-a EdgeSplit (No-Bake)** | No | 0.00 MB | 0.580 ms | 23.29 dB / 0.9176 | 17.74 dB / 0.7592 | 17.41 dB / 0.6203 | 14.20 dB / 0.5796 | 18.93 dB / 0.8506 |
| **①-b EdgeSplit (Baked)** | Yes | 0.00 MB | 0.821 ms | 36.95 dB / 0.9864 | 28.16 dB / 0.8910 | 25.02 dB / 0.7780 | 21.52 dB / 0.7903 | 27.66 dB / 0.8954 |
| **②-a 2DGS (No-Bake)** | No | 0.00 MB | 0.513 ms | 23.83 dB / 0.9260 | 16.91 dB / 0.7632 | 18.40 dB / 0.6286 | 15.46 dB / 0.5927 | 18.29 dB / 0.8496 |
| **②-b Tiled2DGS (Baked)** | Yes | 0.00 MB | 0.681 ms | 36.42 dB / 0.9851 | 28.94 dB / 0.8964 | 25.49 dB / 0.7872 | 23.57 dB / 0.7976 | 26.76 dB / 0.8951 |
| **③-a DiffCurve (No-Bake)** | No | 0.00 MB | 0.762 ms | 21.72 dB / 0.8954 | 17.08 dB / 0.7198 | 15.49 dB / 0.5262 | 15.89 dB / 0.5557 | 19.70 dB / 0.8531 |
| **③-b DiffCurve (Baked)** | Yes | 0.00 MB | 0.669 ms | 33.02 dB / 0.9774 | 25.09 dB / 0.8697 | 23.28 dB / 0.7428 | 21.32 dB / 0.7850 | 26.57 dB / 0.8888 |

## 3. Quantitative Mosaic / Blockiness Metrics (Closer to 1.00 / Original & Lower GradErr = Less Mosaic)
| Mode / Preset | UV-Space Hair (R4 / R8) | UV-Space Face (R4 / R8) | 3D Eye/Bangs Zoom (GradErr / Smooth) | 3D Sleeve Plaid Zoom (GradErr / Smooth) |
| :--- | ---: | ---: | ---: | ---: |
| **Original (Reference)** | **1.172** / 1.181 | **1.330** / 1.267 | Reference (1.000) | Reference (1.000) |
| **Tex2D MaxSize=512** | **1.094** / 1.172 | **1.107** / 1.229 | `0.0076` / 0.743 | `0.0046` / 0.867 |
| **Phase 7 Anti-Mosaic AVQ** | **1.517** / 1.619 | **1.605** / 1.640 | `0.0079` / 0.773 | `0.0050` / 0.901 |
| **①-a EdgeSplit (No-Bake)** | **1.011** / 1.011 | **1.018** / 1.012 | `0.0138` / 0.304 | `0.0082` / 0.891 |
| **①-b EdgeSplit (Baked)** | **1.064** / 1.100 | **1.009** / 1.030 | `0.0086` / 0.633 | `0.0056` / 0.825 |
| **②-a 2DGS (No-Bake)** | **0.997** / 1.009 | **0.996** / 0.996 | `0.0133` / 0.356 | `0.0083` / 0.898 |
| **②-b Tiled2DGS (Baked)** | **0.973** / 0.944 | **0.980** / 0.966 | `0.0088` / 0.662 | `0.0054` / 0.810 |
| **③-a DiffCurve (No-Bake)** | **0.997** / 1.036 | **1.001** / 1.003 | `0.0140` / 0.360 | `0.0077` / 0.854 |
| **③-b DiffCurve (Baked)** | **1.016** / 1.044 | **0.997** / 1.036 | `0.0088` / 0.581 | `0.0057` / 0.789 |

## 4. Per-Material Breakdown (Baked 60 KB Shaders)
### ①-b EdgeSplitSmoothBaked + UV0 + BC5 Normal (0.00 MB)
| Material | 1024px Tiles (% Active) | Tile Distribution | UV Repack Density (Avg / Max) | `_TZ_Blob` | Shader AB (LZ4 / Unc.) | Variants | Compile |
| :--- | ---: | :--- | ---: | ---: | ---: | ---: | :--- |
| `Manuka_face_TexZero` | **49.9%** | Base=80px RGB888, EdgeTiles=414/1024 (1820 segs), SmoothOnly=610 | **1.00x / 1.41x** | 56.5 KB | 598.4 / 1679.6 KB | 160 | 0 err / 0 warn |
| `Manuka_hair_TexZero` | **89.8%** | Base=80px RGB888, EdgeTiles=863/1024 (3420 segs), SmoothOnly=161 | **1.08x / 1.45x** | 56.5 KB | 1148.7 / 2516.8 KB | 160 | 0 err / 0 warn |
| `Manuka_body_TexZero` | **11.5%** | Base=80px RGB888, EdgeTiles=91/1024 (169 segs), SmoothOnly=933 | **0.92x / 1.05x** | 26.6 KB | 93.8 / 223.8 KB | 160 | 0 err / 0 warn |
| `Manuka_costume_TexZero` | **86.9%** | Base=80px RGB888, EdgeTiles=798/1024 (3455 segs), SmoothOnly=226 | **1.00x / 1.52x** | 55.5 KB | 850.8 / 1785.9 KB | 160 | 0 err / 0 warn |
| **Total (4 shaders)** | — | — | — | **195.1 KB** | **2691.7 / 6206.0 KB** | **640** | — |

### ②-b TiledGaussian2DBaked + UV0 + BC5 Normal (0.00 MB)
| Material | 1024px Tiles (% Active) | Tile Distribution | UV Repack Density (Avg / Max) | `_TZ_Blob` | Shader AB (LZ4 / Unc.) | Variants | Compile |
| :--- | ---: | :--- | ---: | ---: | ---: | ---: | :--- |
| `Manuka_face_TexZero` | **72.5%** | Base=64px RGB888, 24x24 Tiles=371/576 (2652 2DGS) | **1.00x / 1.41x** | 56.5 KB | 689.3 / 1883.5 KB | 160 | 0 err / 0 warn |
| `Manuka_hair_TexZero` | **89.4%** | Base=64px RGB888, 24x24 Tiles=507/576 (3000 2DGS) | **1.08x / 1.45x** | 50.0 KB | 648.3 / 1442.1 KB | 160 | 0 err / 0 warn |
| `Manuka_body_TexZero` | **78.7%** | Base=64px RGB888, 24x24 Tiles=398/576 (3000 2DGS) | **0.92x / 1.05x** | 42.2 KB | 153.5 / 369.9 KB | 160 | 0 err / 0 warn |
| `Manuka_costume_TexZero` | **90.6%** | Base=64px RGB888, 24x24 Tiles=501/576 (3000 2DGS) | **1.00x / 1.52x** | 56.4 KB | 1111.4 / 2211.7 KB | 160 | 0 err / 0 warn |
| **Total (4 shaders)** | — | — | — | **205.0 KB** | **2602.5 / 5907.3 KB** | **640** | — |

### ③-b DiffusionCurvesBaked + UV0 + BC5 Normal (0.00 MB)
| Material | 1024px Tiles (% Active) | Tile Distribution | UV Repack Density (Avg / Max) | `_TZ_Blob` | Shader AB (LZ4 / Unc.) | Variants | Compile |
| :--- | ---: | :--- | ---: | ---: | ---: | ---: | :--- |
| `Manuka_face_TexZero` | **70.5%** | Guide=48px RGB888, 24x24 Tiles=361/576 (2601 curves) | **1.00x / 1.41x** | 50.8 KB | 276.5 / 768.0 KB | 160 | 0 err / 0 warn |
| `Manuka_hair_TexZero` | **99.8%** | Guide=48px RGB888, 24x24 Tiles=566/576 (4497 curves) | **1.08x / 1.45x** | 56.4 KB | 1070.6 / 2455.6 KB | 160 | 0 err / 0 warn |
| `Manuka_body_TexZero` | **46.6%** | Guide=48px RGB888, 24x24 Tiles=236/576 (724 curves) | **0.92x / 1.05x** | 19.2 KB | 89.8 / 214.8 KB | 160 | 0 err / 0 warn |
| `Manuka_costume_TexZero` | **99.1%** | Guide=48px RGB888, 24x24 Tiles=548/576 (4232 curves) | **1.00x / 1.52x** | 49.8 KB | 554.6 / 1293.6 KB | 160 | 0 err / 0 warn |
| **Total (4 shaders)** | — | — | — | **176.2 KB** | **1991.5 / 4732.0 KB** | **640** | — |

### Phase 7 Anti-Mosaic AVQ + UV0 + BC5 Normal (0.00 MB)
| Material | 1024px Tiles (% Active) | Tile Distribution | UV Repack Density (Avg / Max) | `_TZ_Blob` | Shader AB (LZ4 / Unc.) | Variants | Compile |
| :--- | ---: | :--- | ---: | ---: | ---: | ---: | :--- |
| `Manuka_face_TexZero` | **37.3%** | L2(1024px)=30%(309) / L1(512px)=47%(484) / L0(Solid)=23%(231) | **1.00x / 1.41x** | 56.5 KB | 1066.7 / 2515.4 KB | 160 | 0 err / 0 warn |
| `Manuka_hair_TexZero` | **33.6%** | L2(1024px)=32%(323) / L1(512px)=62%(638) / L0(Solid)=6%(63) | **1.08x / 1.45x** | 56.5 KB | 1303.7 / 2655.2 KB | 160 | 0 err / 0 warn |
| `Manuka_body_TexZero` | **56.8%** | L2(1024px)=44%(449) / L1(512px)=33%(342) / L0(Solid)=23%(233) | **0.92x / 1.05x** | 56.4 KB | 1160.3 / 2436.8 KB | 160 | 0 err / 0 warn |
| `Manuka_costume_TexZero` | **44.3%** | L2(1024px)=40%(407) / L1(512px)=50%(510) / L0(Solid)=10%(107) | **1.00x / 1.52x** | 59.7 KB | 1328.0 / 2652.9 KB | 160 | 0 err / 0 warn |
| **Total (4 shaders)** | — | — | — | **229.2 KB** | **4858.8 / 10260.2 KB** | **640** | — |

## 5. Geometry, UV0 Overwrite & Zero-Texture Verification
- **Original Geometry**: `112,444` triangles, `578` BlendShapes, `0` meshes with UV4
- **ES NO-BAKE**: `112,444` tris (`+0`), `578` BS, `0` UV4 meshes, Remaining Textures: **None (0.00 MB VRAM)**
- **ES BAKED**: `112,444` tris (`+0`), `578` BS, `0` UV4 meshes, Remaining Textures: **None (0.00 MB VRAM)**
- **2DGS NO-BAKE**: `112,444` tris (`+0`), `578` BS, `0` UV4 meshes, Remaining Textures: **None (0.00 MB VRAM)**
- **TILED2DGS BAKED**: `112,444` tris (`+0`), `578` BS, `0` UV4 meshes, Remaining Textures: **None (0.00 MB VRAM)**
- **DC NO-BAKE**: `112,444` tris (`+0`), `578` BS, `0` UV4 meshes, Remaining Textures: **None (0.00 MB VRAM)**
- **DC BAKED**: `112,444` tris (`+0`), `578` BS, `0` UV4 meshes, Remaining Textures: **None (0.00 MB VRAM)**
- **P7 AM AVQ**: `112,444` tris (`+0`), `578` BS, `0` UV4 meshes, Remaining Textures: **None (0.00 MB VRAM)**

## 6. Visual Inspection & Honest Pros / Cons (Verified on Sheet A & Sheet B PNGs)
1. **True Zero-Mosaic Achieved Across All 6 Patterns**:
   - In UV-space blockiness (Table 3), all 6 Phase 8 patterns hit **`R4 = 0.973–1.064` (Hair)** and **`R4 = 0.980–1.018` (Face)** — completely eliminating the 4×4 / 8×8 grid structure (`Phase 7 Anti-Mosaic AVQ` still measures `1.517 / 1.605`).
   - On `FACE CLOSEUP`, skin, cheek blush, and smooth cloth surfaces look silky smooth with zero block seams and zero contour banding.
2. **Pre-Bake vs No-Bake (Sheet A — 7 cols × 5 rows)**:
   - **No-Bake 1 KB (`EdgeSplit Fixed` / `2DGS Fixed` / `DiffCurve Fixed`)**:
     - *Pros*: Zero `.shader` generation, instant NDMF build (`100–425 ms` C# encode), fastest GPU (`0.51–0.76 ms`), smallest Avatar AB (`12.53–12.56 MB` vs `25.84 MB` Original), `0.00 MB` VRAM.
     - *Cons*: 1 KB (16 edges / 32 Gaussians / 24 curves) cannot capture intricate anime face/eye/hair atlases (`Face 15.5–18.4 dB`, `Eye Zoom 14.2–15.9 dB`). `DiffCurve No-Bake` also exhibits global color bleed from dark eye/hair contours darkening the skin via unbounded `1/(d²+ε)`. Best suited for simple gradients, props, and smooth body/accessory materials.
   - **Baked 60 KB (`EdgeSplit Baked` / `Tiled2DGS Baked` / `DiffCurve Baked`)**:
     - Massive +11 to +14 dB jump over No-Bake across all cameras (`Full Body 33.0–37.0 dB`, `Face 23.3–25.5 dB`), **~50% smaller Shader AB (`1.99–2.69 MB LZ4`)** than `Phase 7 AVQ` (`4.86 MB`), fast single-loop FXC compile (`11–17 s` per `TransparentOutline` shader), and faster GPU (`0.67–0.82 ms`) than `Original` (`1.18 ms`) and `Tex2D 512` (`0.88 ms`).
3. **Method-by-Method Showdown vs Phase 7 Anti-Mosaic AVQ & Tex2D 512 (Sheet B — 6 cols × 5 rows)**:
   - **①-b `EdgeSplitSmoothBaked` (80px RGB888 Base + 32×32 Crisp Contours)**:
     - *Pros*: Best Full Body (`36.95 dB`) & Sleeve (`27.66 dB`) among Phase 8 modes, fastest pre-bake (`7.76 s` — 2× faster than Phase 7 AVQ), clean eyes & smooth skin, beats `Tex2D 512px` on crisp graphic/logo/cel-shaded textures.
     - *Cons*: On ultra-dense thin parallel hair strands and fine woven plaid (>6 edges per 32×32 tile), detail softens (`Upper 28.16 dB`, `Eye Zoom 21.52 dB`) compared to `Phase 7 Anti-Mosaic AVQ` (`34.65 dB / 27.73 dB`).
   - **②-b `TiledGaussian2DBaked` (64px RGB888 Base + 24×24 Seamless 2DGS)**:
     - *Pros*: Best Face (`25.49 dB`), Upper (`28.94 dB`), and Eye Zoom (`23.57 dB`) PSNR among Phase 8 modes; eyes & iris look detailed and smooth (`0.681 ms` GPU, `2.60 MB` Shader AB, `R4 = 0.97–0.98`).
     - *Cons*: Visually exhibits **beaded/spotted elliptical splat artifacts** along long thin curved dark hair strands (visible on left forehead bangs and sleeve hair strands in Sheet A/B).
   - **③-b `DiffusionCurvesBaked` (48px RGB888 Guide + 24×24 Real-Time GPU Diffusion Curves)**:
     - *Pros*: **Smallest Shader AB of all baked modes (`1.99 MB LZ4`)**, fastest baked GPU (`0.669 ms`), zero beading, and strongest on clean vector/cel-shaded patterns (`3. ANIME = 34.73 dB` in 14.5 KB!).
     - *Cons*: Softest painterly/watercolor look on dense multi-frequency avatar textures (`Upper 25.09 dB`, `Face 23.28 dB`, `Eye Zoom 21.32 dB`) and longest C# bake (`17.57 s`).
   - **Practical Recommendation**:
     - For **dense painterly anime hair strands, intricate woven fabric, and high-frequency character textures**, **Phase 7 Anti-Mosaic AVQ / YCoCgResidual1024** remains the highest-fidelity 0.00 MB choice (+5–6 dB over continuous/vector modes on MANUKA).
     - For **cel-shaded outfits, smooth skin/body, crisp logos/ribbons, and Shader-AB-constrained builds (~2.0–2.7 MB)**, **`EdgeSplitSmoothBaked`** and **`DiffusionCurvesBaked`** deliver true mathematical zero-mosaic (`R4 ≈ 1.00`) and infinite-resolution edges.


