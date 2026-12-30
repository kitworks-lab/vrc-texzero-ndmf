# TexZero NDMF (`com.kitworks.texzero`) v1.0.0

Non-destructive VRChat NDMF texture-to-shader optimizer built on **lilToon Custom Shader**.

- **VRAM Reduction**: `-94.5%` to `-99.3%` with zero pre-bake (`AutoHybridDataTex` RGFloat 1-Load DataTexture, Native 2048px L3), or `0.00 MB` via Pre-Baked SM 5.0 shaders.
- **GPU Speed**: Faster than original lilToon across close-up, upper body, full body, and 16-avatar crowd benchmarks (Core/Full auto-routing + far-distance LOD).
- **Safe & Compatible**: Non-destructive NDMF pass (`After Modular Avatar` / `Before Avatar Optimizer`), FX Animator Guards, Quest/Mobile safety, native `AudioLink` / `Dissolve` / `Glitter` / `Material Variant` support, and automatic protection for special lilToon shaders & particle renderers.

See [Packages/com.kitworks.texzero/README.md](Packages/com.kitworks.texzero/README.md), [Packages/com.kitworks.texzero/CHANGELOG.md](Packages/com.kitworks.texzero/CHANGELOG.md), and [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) for details.
