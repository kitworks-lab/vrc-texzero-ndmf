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
   - Every converted slot explicitly sets `material.SetTexture(propName, null)` so the texture reference is completely detached and excluded from the VRChat AssetBundle.
   - Secondary constant masks/maps (`_EmissionMap`, `_EmissionBlendMask`, `_MatCapBlendMask`, `_ShadowStrengthMask`, `_RimColorTex`, `_ShadowColorTex`, etc.) are automatically folded and nulled when constant.
