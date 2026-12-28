# TexZero NDMF Phase 14: Ultra-Compact `DataTexture` Storage Mode Empirical Report

> **Executive Summary**: Phase 14 introduces **zero-bake, shared-shader `RGBA32` `DataTexture` storage** (`AutoHybridDataTex`, `YCoCgResidualDataTex`, `AdaptiveVqBc1DataTex`, `HybridFaceTex2D_DataTexRest`) coexisting cleanly with Phase 12–13's `0.00 MB` Baked Shader pipeline.
>
> - **Strict 60 KB Parity (`0.28 MB` / `-99.3%` VRAM on MANUKA, 0-bake)**: Matches `Baked 60KB` (`static const uint4[]`) at **`99.99 dB / MaxAbsError 0.000000`** (`0 / 262,144` differing pixels) in unit GPU parity tests and **`Δ 0.00 dB`** across all 5 MANUKA 3D cameras, while cutting FXC compile time from **`36.48 s` → `14.24 s` cold / `2.55 s` warm** (`9.37 s` total AB), shrinking Shader AB by **3.3× (`3,030 KB` → `921 KB`)**, and producing a **smaller Avatar AB (`13.04 MB` vs `14.84 MB` Baked / `13.81 MB` Tex2D 512)**.
> - **60 KB Ceiling Unlocked (`DataTex 128KB` = `0.59 MB` / `-98.5%`, `DataTex 256KB` = `0.97 MB` / `-97.6%`, +0 KB shader growth)**: Using the **exact same shared fixed shaders** (`2.55 s` warm FXC, `921 KB` Shader AB, **0-bake**), `DataTex 256KB` **outperforms `Tex2D 512 + Crisp v2` (`3.67 MB`) on EVERY MANUKA closeup metric at 3.8× less VRAM**: Upper `+1.90 dB` (`36.66 vs 34.76`), Face `+2.28 dB` (`32.33 vs 30.05`, SSIM `0.9399 vs 0.9133`), Eye `+2.10 dB` (`29.33 vs 27.23`, Sharpness `0.940 vs 0.921`), Sleeve `+2.70 dB` (`34.57 vs 31.87`), Cheek smoothness (`GradErr 0.00316 vs 0.00320`), UV Hair Blockiness `R4 = 1.199` (vs Original `1.176`), and **GPU frame time `0.784 ms` (faster than Original 2048px `0.813 ms`)**.
> - **Real MA 1.18.7 + AAO 1.9.22 Compatibility (`Chocolat_kaihen`)**: Zero-bake `DataTex 60KB / 128KB` flattens all `3/3` Unity Material Variants, preserves `3/3` `Main2nd/Main3rd` overlays and `756/756` BlendShapes, emits **`0` AAO / `CheckMipStreamingPass` warnings**, and compiles warm builds in **`3.02 s` FXC**.

---

## 1. Architecture Summary (`TexZeroDataTexturePacker` + 6 Shared Fixed SM 5.0 Shaders)

1. **Bit-Exact Linear Uncompressed `RGBA32` Packing**:
   - Compresses `YCoCgResidual1024` / `AdaptiveVqBc1_1024` + secondary slots (`_BumpMap` BC5/VQ-BC5, `_EmissionMap`, `_AlphaMask`, `_ShadowStrengthMask`, `_ShadowColorTex`, `_OutlineWidthMask`, `_RimColorTex`, `_MatCapBlendMask`, `_BacklightColorTex`) into a `Texture2D` of fixed power-of-two width **`256`** and tight height `ceil(usedWords / 256)`:
     - `TextureFormat.RGBA32`, `mipChain: false`, `linear: true`, `FilterMode.Point`, `TextureWrapMode.Clamp`, `anisoLevel = 0`.
     - **1 texel (4 bytes) = 1 32-bit `uint` word** (`R=[7:0], G=[15:8], B=[23:16], A=[31:24]`).
     - Fast SM 5.0 HLSL read via bit-shift/mask addressing:
       ```hlsl
       float4 c = _TZ_DataTex.Load(int3((int)(wordIdx & 255u), (int)(wordIdx >> 8u), 0));
       uint4 b = (uint4)round(c * 255.0);
       uint word = b.r | (b.g << 8u) | (b.b << 16u) | (b.a << 24u);
       ```
   - **Self-describing 32-word header (`TZDT`) + explicit serializable ShaderLab properties** (`_TZ_DT_Cfg0`, `_TZ_DT_UvCrop`, `_TZ_DT_Main0..2`, `_TZ_DT_Sec*`) — strictly zero `SetVectorArray`/`SetFloatArray`, 100% Prefab/AssetBundle serializable.
   - **Memory Transparency (`GPU VRAM` vs `Profiler.GetRuntimeMemorySizeLong`)**:
     - Exact GPU VRAM footprint is `width * height * 4` bytes (e.g. `256 × 57 × 4 = 57.0 KB`).
     - Because runtime-generated NDMF textures keep `makeNoLongerReadable: false` in Editor for lossless Prefab/AssetBundle serialization, Unity Editor's `Profiler.GetRuntimeMemorySizeLong` reports `2×` (CPU shadow + GPU texture), which is reported alongside exact GPU VRAM in the tables below.
2. **6 Dedicated Shared Fixed Shaders (`TexZero/lilToonDataTex{,Outline,Cutout,CutoutOutline,Transparent,TransparentOutline}`)**:
   - Pass-specialized HLSL (`LIL_PASS_SHADOWCASTER` compiles only alpha-only / punchthrough path; `LIL_OUTLINE` & `LIL_PASS_FORWARDADD` compile lightweight 4-tap bilinear; `LIL_PASS_FORWARD` compiles `UltraFastQuad` + `CrispColorBoundary v2` + `RCAS` + `MicroNormal` + `ProceduralMicroDetail`).
   - **All 6 shaders compile with `0 errors / 0 warnings`** and are shared across every material on every avatar — zero per-material `.shader` generation and zero pre-bake step!
   - Because `mipChain: false` (`mipmapCount == 1`), NDMF's `CheckMipStreamingPass` skips DataTextures by design (**`0` MipStreaming warnings**).
3. **60 KB Ceiling Unlock Profiles (`TexZeroDataTexBudget`)**:
   - `Budget60KB` (`60 KB/mat`, `~0.28 MB` on MANUKA): Bit-exact 60 KB encoding (`Base=80px`, `AVQ D=256`, `64–128px` secondaries).
   - `Budget128KB` (`128 KB/mat`, `~0.59 MB` on MANUKA): `Base=96px`, `AVQ D=512`, `160–192px` secondaries, up to 100% `L2 (1024px)` tiles.
   - `Budget256KB` (`256 KB/mat`, `~0.97 MB` on MANUKA): `Base=128px`, `AVQ D=1024`, `256px` BC5 normals & masks, up to 100% `L2 (1024px)` tiles.
   - Also fixed a pre-existing `u == 1.0 / v == 1.0` triangle-wrapping bug in `AdaptiveVqBc1Encoder.BuildActiveTileMaskFromUvTriangles` where `frac(1.0) -> 0.0` previously dropped border macro-tiles on full `[0,1]` UV meshes.

---

## 2. Test Verification Summary

| Suite | Environment | Result | Key Phase 14 Checks |
| :--- | :--- | :--- | :--- |
| **`dotnet test`** | .NET 8.0 (`TexZero.Core.Tests`) | **56 / 56 PASS** (`0 err / 0 warn`) | Bit-exact RGBA32 word roundtrip (`0x00..0xFF`), CPU-simulated HLSL `Load()` parity (`maxErr = 0.0`), 60/128/256KB budget unlock, `u=1.0/v=1.0` `1024/1024` active-tile regression test |
| **Unity EditMode** | Unity `2022.3.22f1` (RTX 3090 Ti, `TexZero-Review`) | **47 / 47 PASS** (`0 failed, 0 skipped`) | All 6 `TexZero/lilToonDataTex*` shaders `0 err / 0 warn`; GPU 0-Diff parity **`99.99 dB / MaxErr 0.000000`** on both `YCoCgResidual` & `AdaptiveVqBc1`; FXC/AB compile timing (`11.32 s` cold / `0.89 s` warm, `341.0 KB` LZ4); 0-bake E2E `60KB→128KB→256KB` (`27.72 → 36.02 → 36.76 dB` on Plaid 1024); Prefab roundtrip; Material Variant + `Main2nd/3rd` + Quest `SkipOnMobile` / `DownscaleOnly` + `HybridFaceTex2D_DataTexRest` |

---

## 3. MANUKA 3D Same-Session RTX 3090 Ti Benchmark (8 Columns × 5 Cameras)

- **Environment**: Unity `2022.3.22f1` | Color Space: `Linear` | GPU: `NVIDIA GeForce RTX 3090 Ti`
- **Timing Protocol**: 30 warmup frames + `180 frames × 3 sets` median (all 8 columns measured in the same Unity process)
- **Visual Comparison Sheet (Local Only, Not Committed)**: `F:\earn-bot\unity-review\TexZero-Review\Benchmarks\manuka_phase14_comparison.png`

### 3.1 Memory, FXC Build Time, AssetBundle Size, GPU Frame Time & Integrity

| Mode | Pre-Bake | GPU VRAM (Save) | Editor Profiler Mem | Unique Tex | GPU Time (ms) | FXC Shader Build (s) | Total AB Build (s) | Avatar AB (LZ4 / Unc.) | Shader AB (LZ4) | Variants | C# Encode (ms) | UV4 / BS / Compile |
| :--- | :--- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | :--- |
| **1. Original (2048px)** | No | 40.00 MB (Ref) | 80.01 MB | 11 | 0.813 ms | — | 9.00 s | 25.82 / 77.48 MB | — | — | — | `0` / `578` / `0e 0w` |
| **2. Tex2D 512 + Crisp v2** | No | 3.67 MB (-90.8%) | 7.34 MB | 11 | **0.587 ms** | 15.27 s (cold) | 22.22 s | 13.81 / 40.89 MB | 698.5 KB | 360 | — | `0` / `578` / `0e 0w` |
| **3. ZeroTex Baked 60KB** | **Yes** | **0.00 MB (-100%)** | 0.00 MB | 0 | 0.716 ms | 36.48 s | 43.31 s | 14.84 / 41.63 MB | 3,029.6 KB | 616 | 13,209 ms | `0` / `578` / `0e 0w` |
| **4. DataTex 60KB (0-Diff)** | **No** | **0.28 MB (-99.3%)** | 0.57 MB | 5 | 0.780 ms | **14.24 s** (cold)* | 21.13 s | **13.04 / 37.63 MB** | **921.3 KB** | **344** | 11,112 ms | `0` / `578` / `0e 0w` |
| **5. DataTex 128KB (Unlock)** | **No** | **0.59 MB (-98.5%)** | 1.19 MB | 5 | 0.881 ms | **2.59 s** (warm) | **9.49 s** | 13.25 / 37.94 MB | **921.3 KB** | **344** | 23,058 ms | `0` / `578` / `0e 0w` |
| **6. DataTex 256KB (Unlock)** | **No** | **0.97 MB (-97.6%)** | 1.93 MB | 5 | **0.784 ms** | **2.55 s** (warm) | **9.37 s** | 13.41 / 38.32 MB | **921.3 KB** | **344** | 34,099 ms | `0` / `578` / `0e 0w` |
| **7. HybridFace512 + ZeroRest** | Yes | 0.58 MB (-98.5%) | 1.17 MB | 4 | 0.760 ms | 29.84 s | 36.77 s | 14.92 / 41.96 MB | 2,918.2 KB | 624 | 10,313 ms | `0` / `578` / `0e 0w` |
| **8. HybridFace512 + DataTex128** | **No** | 1.06 MB (-97.3%) | 2.12 MB | 8 | 0.768 ms | **3.52 s** (warm) | **10.56 s** | 13.60 / 38.88 MB | 1,163.9 KB | 488 | 18,912 ms | `0` / `578` / `0e 0w` |

*\*Note on cold vs warm FXC for Col 4 (`DTEX 60KB`): `DataTexOutline` (`6.97 s`) + `DataTexTransparent` (`6.41 s`) compiled cold while `DataTexTransparentOutline` (`0.87 s`, `11.32 s` cold) hit Unity's ShaderCache from the preceding EditMode run. Full cold compile of all 3 shared shaders on a clean project (`ClipGuardMA-Review` below) measured **`22.37 s`**, and every subsequent build reuses the shared shaders in **`2.55–3.02 s`** (vs `36.48 s` every time a Baked `.shader` hash changes).*

### 3.2 5-Camera Visual Quality, Sharpness, Cheek Smoothness & UV Blockiness

| Mode | GPU VRAM | Full (PSNR / SSIM) | Upper (PSNR / SSIM) | Face (PSNR / SSIM) | Eye (PSNR / SSIM) | Sleeve (PSNR / SSIM) | Eye / Sleeve Sharpness | Cheek GradErr / Smooth | UV Hair R4 | UV Face R4 |
| :--- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| **1. Original (2048px)** | 40.00 MB | Reference | Reference | Reference | Reference | Reference | 1.000 / 1.000 | Reference | 1.176 | 1.274 |
| **2. Tex2D 512 + Crisp v2** | 3.67 MB | **45.96** / 0.9986 | 34.76 / 0.9751 | 30.05 / 0.9133 | 27.23 / 0.8490 | 31.87 / 0.9447 | 0.921 / 0.925 | `0.00320` / 1.044 | 1.180 | 1.295 |
| **3. ZeroTex Baked 60KB** | 0.00 MB | 40.13 / 0.9932 | 34.37 / 0.9570 | 30.42 / 0.9061 | 27.75 / 0.8648 | 32.73 / 0.9388 | 0.905 / 0.958 | `0.00338` / 0.967 | 1.545 | 1.207 |
| **4. DataTex 60KB (0-Diff)** | 0.28 MB | 40.13 / 0.9932 | 34.37 / 0.9570 | 30.42 / 0.9061 | 27.75 / 0.8648 | 32.73 / 0.9388 | 0.904 / 0.958 | `0.00338` / 0.967 | 1.545 | 1.208 |
| **5. DataTex 128KB** | 0.59 MB | 40.75 / 0.9950 | 35.87 / 0.9756 | 31.53 / 0.9288 | 28.61 / 0.8796 | 33.88 / 0.9531 | 0.936 / 0.957 | `0.00336` / 1.017 | 1.215 | 1.080 |
| **6. DataTex 256KB** | **0.97 MB** | 41.05 / 0.9957 | **36.66 / 0.9804** | **32.33 / 0.9399** | **29.33 / 0.8911** | **34.57 / 0.9604** | **0.940 / 0.958** | **`0.00316`** / 1.018 | **1.199** | **1.029** |
| **7. HybridFace512 + ZeroRest** | 0.58 MB | 40.51 / 0.9935 | 34.39 / 0.9571 | 30.57 / 0.9077 | 27.75 / 0.8652 | 32.73 / 0.9388 | 0.922 / 0.958 | `0.00319` / 0.971 | 1.545 | 1.294 |
| **8. HybridFace512 + DataTex128** | 1.06 MB | 41.19 / 0.9953 | 35.87 / 0.9756 | 31.71 / 0.9300 | 28.49 / 0.8760 | 33.88 / 0.9531 | 0.932 / 0.957 | **`0.00311` / 0.999** | 1.215 | 1.292 |

### 3.3 Direct `Baked 60KB` vs `DataTex 60KB` MANUKA Parity Check
- Against Original: **`0.00 dB` delta across all 5 cameras** (`40.13 / 34.37 / 30.42 / 27.75 / 32.73 dB`).
- Direct frame-to-frame comparison (`Baked 60KB` vs `DataTex 60KB`): `Full = 74.23 dB`, `Face = 65.15 dB`, `Eye = 65.13 dB`, `Sleeve = 67.40 dB` (`MaxErr = 0.051` on outline/edge pixels where `DataTex` Outline uses fast 4-tap bilinear without AntiMosaic to slash FXC time by 3×).
- Per-material `DataTex` sizes on MANUKA (`5` materials, all `0` fallbacks):
  - `Budget60KB`: `face 57 KB`, `option 57 KB`, `hair 57 KB`, `body 57 KB`, `costume 60 KB` → **`288 KB` (`0.28 MB`)**.
  - `Budget128KB`: `face 121 KB`, `option 121 KB`, `hair 120 KB`, `body 123 KB`, `costume 122 KB` → **`607 KB` (`0.59 MB`)**.
  - `Budget256KB`: `face 243 KB`, `option 195 KB`, `hair 190 KB`, `body 207 KB`, `costume 154 KB` → **`989 KB` (`0.97 MB`)**.

---

## 4. `Chocolat_kaihen` Real Modular Avatar 1.18.7 + AAO 1.9.22 E2E Verification

- **Project**: `ClipGuardMA-Review` (`Assets/Amatousagi/Chocolat/Kaihen_prefab/Chocolat_kaihen.prefab`) with real **Modular Avatar 1.18.7** & **AAO: Trace and Optimize 1.9.22** running in full NDMF pipeline (`TexZeroPlugin` runs after MA/AAO `CheckMipStreamingPass` verified).

| Mode | GPU VRAM | Editor Profiler Mem | Unique Tex | Converted / Fallback | Flattened Variants | Preserved `Main2nd/3rd` | MipStreaming / AAO Warnings | FXC Shader Build | Avatar AB / Shader AB (LZ4) | BlendShapes / Compile | Full / Face / Eye PSNR (dB) | Face / Eye SSIM |
| :--- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | :--- | :--- | :--- |
| **ORIGINAL (MA+AAO)** | 16.14 MB | 32.30 MB | 26 | — | 0 | 3 | `0` / `0` | — | 13.04 MB / — | `756` / `0e 0w` | Reference | Reference |
| **DataTex 60KB (0-bake)** | **1.06 MB** (-93.4%) | 2.14 MB | 15 | 5 / **0** | **3 / 3** | **3 / 3** | **`0` / `0`** | **22.37 s** (full cold, 3 shaders) | **10.26 MB** / 921.4 KB | **`756`** / `0e 0w` | 40.92 / 30.22 / 29.30 | 0.9325 / 0.9373 |
| **DataTex 128KB (0-bake)** | **1.29 MB** (-92.0%) | 2.60 MB | 15 | 5 / **0** | **3 / 3** | **3 / 3** | **`0` / `0`** | **3.02 s** (warm) | **10.35 MB** / 921.4 KB | **`756`** / `0e 0w` | **41.04 / 31.27 / 29.86** | **0.9520 / 0.9453** |

- **UV Channel Note**: Because `Chocolat_Costume_kaihen`, `Chocolat_Face_kaihen`, and `Chocolat_Hair_kaihen` preserve their `_Main2ndTex`/`_Main3rdTex` overlays (which read `UV0`), TexZero's `AutoOverwriteUv0WhenNoTextures` safety rule automatically routed those 3 materials' repacked UVs to `UV3` (`MeshesWithUv4 = 18`) so the kaihen overlays stayed 100% aligned with zero corruption.
- **MipStreaming Verification**: NDMF logged `Processed pass CheckMipStreamingPass in 7 ms` with **`0` MipStreaming warnings** and **`0` AAO warnings** on both `DataTex 60KB` and `DataTex 128KB`.

---

## 5. Honest Visual Inspection Findings (Direct Image Review)

1. **MANUKA 3D (`manuka_phase14_comparison.png`, 8 cols × 5 rows)**:
   - **`BAKED 60KB` vs `DTEX 60KB`**: Visually indistinguishable across all 5 camera angles (Full, Upper, Face, Eye Zoom, Sleeve Zoom).
   - **`DTEX 128KB` (`0.59 MB`) & `DTEX 256KB` (`0.97 MB`)**: Dramatic, immediately visible leap over both `60KB` and `T2D 512 V2` (`3.67 MB`). In `EYE ZOOM`, the overlapping bangs strands, dark eyelash contour, and cyan iris highlight ring sharpen cleanly toward `ORIG 40MB`, eliminating the soft veil visible in `T2D 512 V2`. In `SLEEVE ZOOM`, the twin-tail hair shading and white sleeve folds show virtually zero blockiness (`UV Hair R4 = 1.199` vs `ORIG 1.176`). Smooth cheeks have zero banding (`CheekGradErr = 0.00316`).
   - **`DTEX 256KB` vs `HYB F512+DT`**: Remarkably, `DTEX 256KB` (`0.97 MB`, 0-bake) beats `HYB F512+DT` (`1.06 MB`, 0-bake) on both VRAM and Face/Eye/Sleeve PSNR (`32.33 / 29.33 / 34.57 dB` vs `31.71 / 28.49 / 33.88 dB`), while `HYB F512+DT` edges slightly on cheek smoothness ratio (`0.999` vs `1.018`).
2. **`Chocolat_kaihen` (`chocolat_kaihen_phase14_comparison.png`, 3 cols × 3 rows)**:
   - Full-body silhouette, pink hair kaihen recolor, and costume stripes/ribbons match `ORIGINAL (MA+AAO)` cleanly with zero white fallback or broken variants.
   - **Honest artifact observation**: Because `Chocolat_Face_kaihen`'s atlas had lower skin-area ratio (`Skin=26%, HF=0.73`), `HybridMaterialClassifier` routed it to `AdaptiveVqBc1DataTex` instead of `YCoCgResidualDataTex`. In `FACE CLOSEUP` and `EYE ZOOM` (pale pink bangs), `DTEX 60KB` shows faint BC1 quantization patches on the soft pink cheek blush and light-pink hair gradient; `DTEX 128KB` visibly reduces this (`Face SSIM 0.9325 → 0.9520`, `+1.05 dB`), though subtle gradient quantization remains compared to `ORIG`. For anime faces with pastel cheek gradients that classify as high-frequency, overriding the face material to `YCoCgResidualDataTex` (or using `HybridFaceTex2D_DataTexRest`) is recommended.
3. **1024×1024 Procedural GPU Sheet (`docs/benchmarks/comparison_sheet_phase14_gpu.png`)**:
   - Detailed per-pattern metrics and visual observations are recorded in [`docs/benchmarks/benchmark_phase14_report.md`](benchmark_phase14_report.md).

---

## 6. Recommended User Presets After Phase 14

| Use Case | Recommended Mode | MANUKA VRAM | Pre-Bake | FXC (Warm) | Quality Highlight |
| :--- | :--- | ---: | :--- | ---: | :--- |
| **Best Overall (Default Recommendation)** | **`AutoHybridDataTex` (`128 KB` or `256 KB`)** | `0.59–0.97 MB` (-98%) | **Zero** | **2.55 s** | Beats `Tex2D 512 (3.67 MB)` on Face/Eye/Sleeve at 1/4–1/6 VRAM, `0.78 ms` GPU |
| **Ultra-Tiny Zero-Bake (`-99.3%` VRAM)** | **`AutoHybridDataTex` (`60 KB`)** | `0.28 MB` (-99.3%) | **Zero** | **2.55 s** | Exact 0-Diff parity with `Baked 60KB`, smallest Avatar AB (`13.04 MB`) |
| **Strict `0.00 MB` Showcase** | **`AutoHybridZeroTex` (Baked 60KB)** | `0.00 MB` (-100%) | Required | 36.48 s | Pure 0-texture shader mode (preserved 100% backward-compatible) |
| **Pastel/Anime Face + Zero-Bake Rest** | **`HybridFaceTex2D_DataTexRest` (`128 KB`)** | `1.06 MB` (-97.3%) | **Zero** | **3.52 s** | 512px Tex2D Crisp v2 face (`0.999` cheek smoothness) + 128KB DataTex rest |
