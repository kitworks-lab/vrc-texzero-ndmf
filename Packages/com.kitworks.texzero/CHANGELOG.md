# Changelog

All notable changes to **TexZero NDMF** (`com.kitworks.texzero`) are documented in this file.

## [1.0.0] - 2026-12-30

### Added
- **Zero-Bake RGFloat 8B 1-Load DataTexture Pipeline**: Packs `YCoCgResidual` / `AdaptiveVqBc1` (up to Native 2048px L3) and secondary slots (`_BumpMap` BC5, `_EmissionMap` BC1, 4-bit masks) into tiny linear `RGFloat` DataTextures with 100% bit-exact GPU loading and ~94.5–99.3% VRAM reduction.
- **24 Fixed lilToon Custom Shaders + 4 Pure-Unity HLSL ComputeShaders**: Core/Full automatic tier routing (`AvqCore` / `YCoCgCore` / `Full`) with ddx/ddy far-distance LOD and 23/24-VGPR lockstep optimization, beating original lilToon GPU frame time from face close-up to 16-avatar crowds.
- **Non-Engineer Japanese/English ComboBox-First Inspector UI**: Compact language switcher (`日本語` / `English`), 4 curated quick presets, live VRAM reduction summary, plain-language auto-protection status list, and organized Advanced Settings & Per-Material Overrides foldouts.
- **`Tex2DCrispEdge` Secondary Slot Downscaling**: Downscales `_MainTex` and secondary Texture2D slots (`_BumpMap`, `_EmissionMap`, masks, etc.) with DXT5nm normal preservation, cross-material deduplication, and Streaming Mipmaps enabled (~90.8% VRAM reduction with zero pre-bake).
- **Comprehensive Safety & Ecosystem Compatibility**: FX/Gesture/Action/MA Animator Guard, special lilToon variant & effect-renderer auto-protection, native `AudioLink` / `Dissolve` / `Glitter` / `Main2nd` / `Main3rd` / Unity 2022 `Material Variant` support, Quest/Mobile safety (`SkipOnMobile` / `DownscaleTexturesOnlyOnMobile`), and verified `Modular Avatar` + `Avatar Optimizer (AAO)` NDMF pass ordering.
- **Clean VPM Packaging**: Minimal `vpmDependencies` (`nadena.dev.ndmf`, `jp.lilxyzw.liltoon`), MIT license, and `.unitypackage` fallback support.
