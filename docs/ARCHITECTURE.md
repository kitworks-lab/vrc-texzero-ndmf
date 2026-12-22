# TexZero NDMF Architecture & Real-World Inspection Notes

## 1. Verified Local Environment & Dependencies (Inspected Directly)

All paths, versions, and API hooks below were verified directly against the local installation and `ClipGuardMA-Review` reference project (read-only):

| Item | Verified Value |
| :--- | :--- |
| Unity Editor Version | `2022.3.22f1 (887be4894c44)` |
| Unity Executable Path | `E:\ProgramFiles\x64\Unity\Hub\Editor\2022.3.22f1\Editor\Unity.exe` |
| .NET SDK | `11.0.100` (tests target `net8.0`, `LangVersion 9.0` for Unity C# 9.0 compatibility) |
| `jp.lilxyzw.liltoon` | `2.4.1` (VPM package, asmdef `lilToon.Editor`) |
| `nadena.dev.ndmf` | `1.14.8` (`BuildPhase.Generating` / `Transforming` / `Optimizing`, `ObjectRegistry`, `AvatarProcessor.ProcessAvatar`) |
| `com.vrchat.avatars` | `3.10.6` |
| `nadena.dev.modular-avatar` | `1.18.7` |

### Verified `jp.lilxyzw.liltoon` 2.4.1 Custom Shader Architecture
- Core include chain per pass (verified in `Shader/ltspass_opaque.shader`, `ltspass_cutout.shader`, `ltspass_transparent.shader`, and `CustomShaderResources/BRP/Default.lilblock`):
  1. `HLSLINCLUDE`: `#define LIL_RENDER <0|1|2>` (`0` = Opaque, `1` = Cutout, `2` = Transparent), plus `LIL_FEATURE_*` feature defines and `#pragma target 3.5`.
  2. Per-pass `HLSLPROGRAM`:
     - Define custom macros (`LIL_CUSTOM_PROPERTIES`, `LIL_REQUIRE_APP_COLOR`, `LIL_CUSTOM_V2F_MEMBER`, `LIL_CUSTOM_VERT_COPY`) **before** `lil_common.hlsl` so `lil_common_input.hlsl` (lines 820–821) injects `LIL_CUSTOM_PROPERTIES` inside the shader uniform block and `lil_common_appdata.hlsl` (line 53) enables `float4 color : COLOR`.
     - `#include "Packages/jp.lilxyzw.liltoon/Shader/Includes/lil_pipeline_brp.hlsl"`
     - `#include "Packages/jp.lilxyzw.liltoon/Shader/Includes/lil_common.hlsl"`
     - Include custom evaluation logic (`TexZeroCustomInsert.hlsl`) which defines `OVERRIDE_MAIN` **before** the pass include.
     - `#include "Packages/jp.lilxyzw.liltoon/Shader/Includes/lil_pass_forward.hlsl"` (or `lil_pass_shadowcaster.hlsl`, `lil_pass_meta.hlsl`).
- Verified `OVERRIDE_MAIN` hook in `lil_common_frag.hlsl` (lines 352–357):
  ```hlsl
  #if !defined(OVERRIDE_MAIN)
      #define OVERRIDE_MAIN \
          LIL_GET_MAIN_TEX \
          LIL_APPLY_MAIN_TONECORRECTION \
          fd.col *= _Color;
  #endif
  ```
  - Invoked in `lil_pass_forward_normal.hlsl`, `lil_common_frag_alpha.hlsl` (used by `lil_pass_shadowcaster.hlsl` when `LIL_RENDER > 0`), and `lil_pass_meta.hlsl`.
  - Does **not** disrupt `LIL_OUTLINE` (which uses `OVERRIDE_OUTLINE_COLOR`), shadows (`_ShadowColor`, `_ShadowBorder`, `_ShadowBlur`), rim light (`_RimColor`), emission (`_EmissionColor`), matcap, cutout (`_Cutoff`), or transparent blending.
- Verified sRGB/Linear handling (`lil_common_functions_thirdparty.hlsl` lines 61–64):
  - `lilSRGBToLinear(float3 col)` is available natively in lilToon's includes.
  - Because Unity does not auto-convert `Vector` properties, `Mesh.colors`, or `static const uint` arrays from sRGB to Linear, all TexZero parametric/MLP/vertex/palette evaluators decode in perceptual sRGB `[0, 1]` and convert via `#if !defined(UNITY_COLORSPACE_GAMMA) col.rgb = lilSRGBToLinear(col.rgb); #endif`.
- Verified secondary texture default values & multiplicative semantics in `lil_common_frag.hlsl`:
  - `_MainTex`, `_EmissionMap`, `_EmissionBlendMask`, `_MatCapBlendMask`, `_MatCap2ndBlendMask`, `_ShadowStrengthMask`, `_RimColorTex`, `_BacklightColorTex`, `_OutlineTex`, `_OutlineWidthMask`, `_SmoothnessTex`, `_MetallicGlossMap`: default `"white" {}` (`(1,1,1,1)`), purely multiplicative against their paired color/scalar property. Constant textures can be folded into the paired property and nulled cleanly.
  - `_ShadowColorTex`: default `"black" {}` (`(0,0,0,0)`), blended via `lerp(fd.albedo, shadowColorTex.rgb, shadowColorTex.a) * _ShadowColor.rgb`. Transparent constant textures (`a < 0.01`) can be nulled directly; solid opaque shadow textures can be folded when main color is also solid and positive, or left intact otherwise.

### Verified `nadena.dev.ndmf` 1.14.8 APIs
- Plugin registration: `[assembly: ExportsPlugin(typeof(TexZeroPlugin))]`, `public sealed class TexZeroPlugin : Plugin<TexZeroPlugin>`.
- Phase scheduling: `InPhase(BuildPhase.Optimizing).BeforePlugin("com.anatawa12.avatar-optimizer").Run("TexZero Texture-to-Shader Optimization", ...)`.
- Non-destructive asset handling:
  - Clone `Material` (`new Material(srcMat)`) and `Mesh` (`UnityEngine.Object.Instantiate(srcMesh)`) before mutating.
  - Register replacements via `ObjectRegistry.RegisterReplacedObject(oldObj, newObj)` and save generated assets into `ctx.AssetSaver.SaveAsset(obj)` (via `context.AssetContainer` / `AssetDatabase` safety check) so NDMF preserves them cleanly into the built avatar without modifying source prefabs/materials/textures.
  - Testing entrypoint: `AvatarProcessor.ProcessAvatar(GameObject root)`.

---

## 2. Package & Module Design (`Packages/com.kitworks.texzero/`)

```
Packages/com.kitworks.texzero/
├── package.json
├── Runtime/
│   ├── KitWorks.TexZero.Runtime.asmdef        (NDMF runtime tag component)
│   ├── TexZeroAvatarOptimizer.cs              (MonoBehaviour + IEditorOnly, per-material/slot rules, presets, cache map)
│   ├── TexZeroBakedShaderCache.cs             (ScriptableObject referencing pre-baked PackedPaletteShader assets)
│   └── Core/
│       ├── KitWorks.TexZero.Core.asmdef       (noEngineReferences: true, pure C# shared with dotnet test)
│       ├── TexZeroTypes.cs                    (Enums, configs, RGBA image container, VRAM estimator)
│       ├── ImageAnalyzer.cs                   (Variance, unique colors, gradient energy, alpha analysis, Auto mode selector)
│       ├── ImageMetrics.cs                    (PSNR, SSIM, MAE, MaxAbsError)
│       ├── SimplePngWriter.cs                 (Dependency-free PNG encoder & comparison sheet compositor)
│       ├── SolidColorEncoder.cs               (Constant color folding + error tolerance check)
│       ├── Gaussian2DEncoder.cs               (Parametric 2D elliptical Gaussians: greedy OMP + ridge LS + Adam)
│       ├── TinyNeuralMlpEncoder.cs            (Fourier 8->12->8->4 SIREN/Tanh MLP + Adam + content-hash cache)
│       ├── VertexColorBaker.cs                (Bilinear UV->vertex color baking + manifold adaptive edge subdivision with triangle cap)
│       └── PackedPaletteEncoder.cs            (K-means/median-cut 16/64-color palette + 4bpp/6bpp bitpack + 64KB guard + HLSL emitter)
├── Shaders/
│   ├── Includes/
│   │   ├── TexZeroCustomProperties.hlsl       (LIL_CUSTOM_PROPERTIES for 64 Vector bank _TZ_P0.._TZ_P63 + mode/base uniforms)
│   │   ├── TexZeroCustomInsert.hlsl           (SolidColor, Parametric2DGS, TinyNeuralMLP, VertexColorBake evaluators + OVERRIDE_MAIN)
│   │   └── TexZeroPackedCommon.hlsl           (Shared bit-unpack & nearest/bilinear sampler for pre-baked PackedPalette shaders)
│   ├── TexZero_lilToon.shader                 (Opaque, LIL_RENDER 0)
│   ├── TexZero_lilToonOutline.shader          (Opaque + Outline)
│   ├── TexZero_lilToonCutout.shader           (Cutout, LIL_RENDER 1)
│   ├── TexZero_lilToonCutoutOutline.shader    (Cutout + Outline)
│   ├── TexZero_lilToonTransparent.shader      (Transparent, LIL_RENDER 2)
│   └── TexZero_lilToonTransparentOutline.shader (Transparent + Outline)
├── Editor/
│   ├── KitWorks.TexZero.Editor.asmdef
│   ├── TexZeroPlugin.cs                       (NDMF Optimizing pass)
│   ├── TexZeroShaderResolver.cs               (Maps original lilToon variant -> TexZero/lilToon* variant, preserves keywords/renderQueue/tags)
│   ├── TexZeroTextureReader.cs                (Safe readable pixel extraction via RenderTexture GPU blit without modifying import settings)
│   ├── TexZeroPackedShaderBaker.cs            (Explicit Editor Pre-Bake button -> generates static const uint[] .shader cache assets)
│   ├── TexZeroAvatarOptimizerEditor.cs        (Full Inspector UI: material list, VRAM savings, Auto recommendations, per-material mode, presets, Pre-Bake & Preview)
│   └── TexZeroShaderInspector.cs              (lilToonInspector subclass showing TexZero encoded info)
└── Tests/
    └── Editor/
        ├── KitWorks.TexZero.Editor.Tests.asmdef
        ├── TexZeroNdmfIntegrationTests.cs     (Unity EditMode + real lilToon + real NDMF tests + serialization roundtrip)
        └── TexZeroBenchmarkRunner.cs          (Unity render & PSNR/SSIM/VRAM benchmark + visual comparison PNG export)
```

---

## 3. Core Technical Invariants

1. **Zero `SetVectorArray` / `SetFloatArray`**: All material-baked parameters use explicit ShaderLab properties (`_TZ_Mode`, `_TZ_Flags`, `_TZ_ParamCount`, `_TZ_SolidColor`, `_TZ_BaseColor`, and `_TZ_P0`..`_TZ_P63`) so Unity serializes every float reliably into Prefabs and AssetBundles.
2. **Zero dynamic `.shader` creation or `AssetDatabase.Refresh()` during NDMF build**:
   - `SolidColor`, `Parametric2DGS`, `TinyNeuralMLP`, and `VertexColorBake` execute 100% through the 6 fixed package shaders.
   - `PackedPaletteShader` requires explicit Editor Pre-Bake into `TexZeroBakedShaderCache`; if missing at NDMF build time, NDMF logs a clear warning and safely falls back to `Parametric2DGS` (or `KeepTexture`).
3. **Strict Resource Guardrails**:
   - `VertexColorBake`: `maxAddedTriangles` hard cap + manifold adjacent-triangle bisection (no T-junctions) + full vertex attribute interpolation (position, normal, tangent, UV0–UV3, boneWeights, blendShapes).
   - `TinyNeuralMLP`: fixed `8 -> 12 -> 8 -> 4` topology (62 `float4` vectors, ~90 ALU ops), deterministic seed, per-material training time cap, and content-hash weight cache.
   - `PackedPaletteShader`: hard `static const` byte limit (`<= 61440` bytes, default `<= 32768` bytes) and `<= 4096` uints to prevent slow FXC/DXC compilation.
4. **Guaranteed Texture Memory Reduction**:
   - Every converted slot explicitly sets `material.SetTexture(propName, null)` and purges orphaned `m_SavedProperties.m_TexEnvs` references (without affecting active sibling slots that share the same `Texture2D`).
   - Secondary constant masks/maps (`_EmissionMap`, `_EmissionBlendMask`, `_MatCapBlendMask`, `_ShadowStrengthMask`, `_RimColorTex`, `_ShadowColorTex`, etc.) are automatically folded and nulled when constant.

---

## 4. Phase 3 Extensions (High-Fidelity SM 5.0 Block Shaders, Secondary Integration, FX Animator Guard & NDMF Preview)

### Empirical FXC D3D11 SM 5.0 `static const uint4` Limits (Unity `2022.3.22f1`, RTX 3090 Ti)
Directly measured by importing, compiling, and GPU-rendering SM 5.0 shaders with dynamic indexing into `static const uint4 _Data[N]`:

| `uint4` Count | Constant Size | Unity Import | FXC Compile + GPU Render | Errors / Warnings |
| ---: | ---: | ---: | ---: | :--- |
| 512 | 8 KB | 0.27 s | 0.13 s | 0 err / 0 warn |
| 1,024 | 16 KB | 0.27 s | 0.09 s | 0 err / 0 warn |
| 2,048 | 32 KB | 0.27 s | 0.30 s | 0 err / 0 warn |
| 2,560 | 40 KB | 0.23 s | 0.46 s | 0 err / 0 warn |
| 3,072 | 48 KB | 0.33 s | 0.71 s | 0 err / 0 warn |
| 3,584 | 56 KB | 0.22 s | 0.69 s | 0 err / 0 warn |
| 3,840 | 60 KB | 0.25 s | 0.78 s | 0 err / 0 warn |

- Hard safety budget in `BlockBC1Encoder` / `VqBc1Encoder` / `TexZeroBakedShaderGenerator`: **`<= 3,840 uint4` (60 KB)** — leaves 4 KB headroom below D3D11's 64 KB immediate constant buffer (`icb`) ceiling.
- All main + secondary baked payloads pack into ONE single `static const uint4 _TZ_Blob[TZ_BLOB_UINT4S]` array, guarded by Unity's predefined pass macros (`UNITY_PASS_FORWARDBASE` / `UNITY_PASS_FORWARDADD` / `UNITY_PASS_META` / `UNITY_PASS_SHADOWCASTER`) so Opaque `SHADOW_CASTER` passes never compile or duplicate `_TZ_Blob`.
- Unused `LIL_FEATURE_*` defines are pruned per material (`ComputeMinimalLilFeatures`), respecting FX Animator Guards so animated feature toggles are never stripped.

### High-Fidelity Runtime Decoders (`TexZeroBlockCommon.hlsl`)
- **`BlockBC1Shader`**: 4×4 BC1/DXT1 runtime GPU decode (128×128 = 8 KB, 256×256 = 32 KB), supporting 4-color opaque, 1-bit punchthrough alpha, optional 4-bit smooth alpha plane, Active-UV tight crop, and compile-time 1-sample (`TZ_STATIC_1SAMPLE`, default for low ALU) or 4-sample Bilinear filtering.
- **`VqBc1Shader`**: Vector-quantized 4×4 BC1 dictionary (variance-weighted LBG-TSVQ splitting), achieving 256×256 (~13 KB) and **512×512** (D=1024, 10-bit indices = 28 KB; D=2048, 11-bit = 38 KB) at 0.00 MB VRAM.
- **`Auto` Priority (VRAM × ALU optimal)**: `SolidColor` → `Parametric2DGS` / `VertexColorBake` → 1-sample `BlockBC1Shader` / `VqBc1Shader` (`TinyNeuralMLP` excluded from `Auto` due to higher ALU cost, kept available for manual selection).

### Verified `jp.lilxyzw.liltoon` 2.4.1 Secondary Bake Hooks
All hooks verified directly against `lil_common_frag.hlsl`, `lil_common_vert.hlsl`, `lil_pass_forward_normal.hlsl`, and `lil_pass_meta.hlsl`:
- `_AlphaMask` → `OVERRIDE_ALPHAMASK` (Forward + ShadowCaster alpha pass, 4-bit grayscale)
- `_BumpMap` → `OVERRIDE_NORMAL_1ST` (Forward/ForwardAdd, 2-channel XY 4/8-bpc packed normal with DXT5nm auto-unpack at bake time & `z = sqrt(saturate(1 - dot(xy, xy)))` reconstruction)
- `_EmissionMap` & `_EmissionBlendMask` → `OVERRIDE_EMISSION_1ST` (Forward + Meta, BC1 RGB + 4-bit mask)
- `_ShadowStrengthMask` & `_ShadowColorTex` → `OVERRIDE_SHADOW` (Forward/ForwardAdd)
- `_OutlineWidthMask` → `LIL_CUSTOM_VERTEX_OS` injecting 4-bit mask into `input.color.r` with `_OutlineVertexR2Width = 1` on the cloned material (omitting `LIL_FEATURE_OutlineWidthMask` so the Texture2D is never sampled)
- `_RimColorTex` → `OVERRIDE_RIMLIGHT`, `_MatCapBlendMask` → `OVERRIDE_MATCAP`, `_BacklightColorTex` → `OVERRIDE_BACKLIGHT`

### FX Animator Guard (`TexZeroAnimationGuard` + `TexZeroGuardPolicy`)
- Recursively scans `VRCAvatarDescriptor` (`baseAnimationLayers` + `specialAnimationLayers`), child `Animator`s, and `ModularAvatarMergeAnimator` (via safe reflection) across all `AnimatorStateMachine` sub-machines, `BlendTree`s, and `AnimatorOverrideController`s.
- Protects: `m_Materials.Array.data[i]` PPtr swaps (`KeepTexture`), `material.*_ST` / `_ScrollRotate` UV animations (forbids `VertexColorBake` & Active-UV crop), and animated property curves (`_Color`, `_EmissionColor`, `_UseBumpMap`, `_BumpScale`, etc.) — while allowing `_MainTex` → `SolidColor` even when `_Color` is animated because `_TZ_SolidColor` stays separate from `_Color`.

### NDMF 1.14.8 Real-Time Preview (`TexZeroPreviewFilter : IRenderFilter`)
- Registered via `.PreviewingWith(new TexZeroPreviewFilter())` with a persistent `TogglablePreviewNode` (`com.kitworks.texzero/preview`).
- Shares `TexZeroEncodingCache` & read-only `TexZeroBakedShaderCache`; NEVER generates `.shader` files or invokes `AssetDatabase.Refresh()` during preview; destroys all temporary cloned `Material` and `Mesh` objects in `IRenderFilterNode.Dispose()`.
