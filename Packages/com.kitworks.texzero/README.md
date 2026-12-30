# TexZero NDMF v1.0.0

Non-destructive VRChat NDMF texture-to-shader optimizer built on **lilToon Custom Shader**.
Attach `TexZero Avatar Optimizer` to your avatar root and upload normally—no manual baking, no destructive edits, and automatic protection for gimmicks and special shaders.

## Key Features

- **Zero-Bake Out-of-the-Box Default (`Recommended`)**: Uses `AutoHybridDataTex` (512 KB RGFloat 1-Load DataTexture, Native 2048px L3, Runtime GPU LOD & Core/Full auto-routing) to cut avatar texture VRAM by **~94–95%** while preserving close-up quality and beating original lilToon GPU frame time across distances.
- **4 Curated Quick Presets**:
  1. `Recommended (Ultra Quality & Fast / DataTex 512KB 2048px)` — default zero-bake best balance
  2. `Balanced Ultra-Light (DataTex 128KB 1024px)` — ~98.5% VRAM reduction for heavy avatars / crowded worlds
  3. `Extreme 0 MB Texture (Baked 60KB)` — targets 0.00 MB texture memory (pre-bake button included)
  4. `Standard Tex2D 512 + CrispEdge v2` — zero-bake downscale of main & secondary slots (~90% VRAM reduction) with crisp color boundaries
- **GPU Compute Acceleration**: Pure Unity HLSL ComputeShader encoding (~2.6–4.4 s cold build) with automatic single-threaded deterministic CPU fallback.
- **Full Safety & Ecosystem Compatibility**:
  - Automatic protection for FX / Gesture / Action / Additive / Modular Avatar Animator swaps & UV animations
  - Strict whitelist protection for special lilToon shaders (`Fur`, `Refraction`, `Gem`, `FakeShadow`, `Overlay`, `Lite`, `TwoPassTransparent`, etc.), particle/trail renderers, and unsupported special features (`Parallax`, `Anisotropy`, `DistanceFade`, `UDIMDiscard`, etc.)
  - Native support for `AudioLink`, `Dissolve` (main + Main2nd/3rd), `Glitter`, `Main2nd/3rd`, Unity 2022 `Material Variant`, `Modular Avatar`, and `Avatar Optimizer (AAO)`
  - Quest / Android / iOS safe defaults (`SkipOnMobile` default + 1-click `DownscaleTexturesOnlyOnMobile`)
- **Bilingual Inspector UI**: Switch between Japanese (`日本語`, default) and English (`English`) directly from the Inspector header.

## Requirements

- Unity `2022.3.22f1`
- `nadena.dev.ndmf` `>= 1.4.0 < 2.0.0`
- `jp.lilxyzw.liltoon` `>= 1.7.0 < 3.0.0`

## Quick Start

1. Install via ALCOM / VCC (VPM) or import the `.unitypackage` (choose one method only).
2. Select your avatar root GameObject in the Hierarchy.
3. Click **Add Component** → **TexZero** → **TexZero Avatar Optimizer**.
4. Keep the default **Recommended** preset and upload to VRChat normally.

## License

MIT License — see [LICENSE.md](LICENSE.md).
