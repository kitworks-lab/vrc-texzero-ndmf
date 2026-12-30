# TexZero NDMF Phase 22 — v1.0.0 Release Readiness, Mutation Testing & Local Staging Report

- **Target Version**: `1.0.0` (`com.kitworks.texzero`)
- **Branch**: `feat-texzero-phase22-release` (branched from Phase 21 `main` `f360d69`)
- **Author / Maintainer**: KitWorks Lab (`MIT` License)
- **Verification Environment**: Windows 11, Unity `2022.3.22f1`, NVIDIA GeForce RTX 3090 Ti, .NET 8 / `dotnet-stryker 5.2.0` (`-c 2`), NDMF `1.x`, lilToon `1.x`
- **External Publishing Status**: **NOT PUBLISHED** — all distribution archives, PDFs, VPM drafts, and BOOTH assets are staged strictly locally at `F:\earn-bot\release-staging\vrc-texzero-ndmf-v1.0.0\` awaiting owner approval.

---

## 1. Executive Summary (Deliverables & Commits)

| # | Area | Commit | Summary |
|---|---|---|---|
| 1 | Out-of-Box Defaults & `Tex2DCrispEdge` Secondary Downscale | `1b11f46` | Switched out-of-the-box defaults to Phase 21 best config (`AutoHybridDataTex`, `Budget512KB`, `Max2048`, `EncodingBackend.Auto`, `RuntimeLodOptimization=true`, `SkipOnMobile`). Added `DownscaleSecondarySlotsInTex2DCrispEdge` (default `true`, `m_StreamingMipmaps=true`, cross-material cache, PC DXT5nm normal preservation) reducing MANUKA `Tex2DCrispEdge 512` from `20.33 MB` to **`3.67 MB (-90.8%)`**. Added `.unitypackage` ComputeShader fallback loader. |
| 2 | Non-Engineer Japanese / English ComboBox-First Inspector UI | `361fa45` | Rebuilt `TexZeroAvatarOptimizerEditor` around a clean top bar (`日本語` default / `English`), 4 curated presets + `Custom` ComboBox, Quest/Mobile ComboBox, live VRAM / GPU engine / plain-language auto-protection & Full-tier shader summary, and collapsed Advanced + Per-Material Override Foldouts preserving 100% of modes and controls. |
| 3 | Mutation Testing Hardening | `8b95fdb` | Ran `dotnet-stryker 5.2.0 -c 2` against core pure-C# policy/guard/packer/classifier modules; added 4 seam-based behavioral test suites in `TexZeroCoreTests.cs` lifting combined score from **`46.27%` → `69.31%`** (**+444 killed mutants**), including **`99.54%`** (`100.0%` non-equivalent) on `TexZeroLilToonPolicy.cs` and **`92.54%`** (+68.95 pt) on `TexZeroGuardPolicy.cs`. |
| 4 | VPM `package.json` v1.0.0 & Package Documentation | `5ab61f8` | Finalized `Packages/com.kitworks.texzero/package.json` (`1.0.0`, `MIT`, minimal `vpmDependencies`: `nadena.dev.ndmf` + `jp.lilxyzw.liltoon` only — zero MA/AAO/dev/VRC-SDK hard dependency), added package `README.md`, `LICENSE.md`, `CHANGELOG.md`, and updated root `README.md`. |
| 5 | Release Readiness Report & Local Staging | *(this commit)* | Verified clean zero-from-scratch VPM 1.0.0 Unity import, real MANUKA Phase 22 measurements, 100% real-screenshot JP/EN 5-page manuals, 4 `1200×1200` BOOTH gallery PNGs, `.unitypackage`, VPM `.zip`, and BOOTH `.zip` in local staging. |

---

## 2. Automated Test Suite Results

| Suite | Environment | Result | Notes |
|---|---|---|---|
| `tests/TexZero.Core.Tests` (`dotnet test`) | .NET 8 Release | **82 / 82 PASSED** (0 failed, 0 skipped) | 78 existing + 4 Phase 22 mutation-hardening behavioral suites |
| Unity EditMode GPU Tests (`TexZero-Review`) | Unity `2022.3.22f1`, RTX 3090 Ti, `-batchmode` | **68 / 68 PASSED** (0 failed, 0 skipped) | 66 existing + 2 new Phase 22 tests (`OutOfBoxDefaults`, `Tex2DCrispEdge_SecondaryDownscale`) |
| Unity EditMode CPU Fallback (`-nographics`) | Unity `2022.3.22f1`, `-batchmode -nographics` | **4 / 4 PASSED** (0 failed, 0 skipped) | `AutoMode_EndToEnd`, `Phase13_QuestAndroidMobilePolicies`, `Phase22_OutOfBoxDefaults`, `Phase22_Tex2DCrispEdge` |
| Clean Zero-From-Scratch VPM 1.0.0 Verification | Temp Unity `2022.3.22f1` project (`com.vrchat.base` + `com.vrchat.avatars` + `nadena.dev.ndmf` + `jp.lilxyzw.liltoon` + unzipped `com.kitworks.texzero-1.0.0.zip` ONLY) | **PASS (`TOTAL_FAILURES=0`, Exit 0)** | C# compiler issues: `0`; Fixed shaders: `24/24 (E=0, W=0)`; ComputeShaders: `4/4 (GpuReady=True)`; Default NDMF build: `2.00 MB → 0.16 MB (FB=0)`; Tex2D secondary build: `2.00 MB → 0.17 MB (Main=256px, Bump=256px)` |

---

## 3. Mutation Testing Report (BLUF — `dotnet-stryker 5.2.0 -c 2`)

Executed in an isolated temporary multi-project harness outside git (`F:\tmp\mutants\vrc-texzero-ndmf\`, deleted post-run) with `-c 2` concurrency limit. Timeouts are **never** counted as killed.

### Summary Table (Baseline → Post-Hardening)

| Target File | Baseline Score | Post-Hardening Score | Killed (Δ) | Survived | NoCov | Timeout | Equivalent Verified |
|---|---:|---:|---:|---:|---:|---:|---|
| `TexZeroLilToonPolicy.cs` | 87.50% (189/216) | **99.54%** (215/216) | 215 (+26) | 1 | 0 | 0 | **1/1 verified equivalent** (`100.0%` non-equivalent kill rate) |
| `TexZeroGuardPolicy.cs` | 23.59% (117/496) | **92.54%** (459/496) | 459 (+342) | 30 | 7 | 0 | Remaining survived are defensive edge regex/string-format variants |
| `TexZeroDataTexturePacker.cs` | 58.78% (394/670) | **62.20%** (418/672) | 418 (+24) | 194 | 59 | 1 | 59 NoCov includes L3 32-bit header branch exercised by excluded slow 2048px test; 1 timeout excluded |
| `HybridMaterialClassifier.cs` | 34.67% (177/510) | **43.87%** (229/522) | 229 (+52) | 284 | 5 | 4 | Remaining survived are mostly empirical float scoring weights/thresholds; 4 timeouts excluded |
| **Combined (4 Core Files)** | **46.27%** (877/1,892) | **69.31%** (`69.49%` excl. 5 timeouts) | **1,321 (+444)** | 509 | 71 | 5 | **+23.04 pt** overall improvement |

### Equivalent Mutant Proof (`TexZeroLilToonPolicy.cs` L487)
- **Mutant**: `ContainsOrdinalIgnoreCase(string source, string token)`: `source.IndexOf(token, StringComparison.OrdinalIgnoreCase) >= 0` mutated to `> 0`.
- **5-Check Verification**: `ContainsOrdinalIgnoreCase` is a private helper called exclusively after `isLilNamespace` guards that `shaderName` starts with a lilToon namespace prefix (`"lilToon"`, `"Hidden/lilToon"`, `"_lil/"`, `"lts/"`, minimum length ≥ 5 chars). No checked token (`"Fur"`, `"Gem"`, `"Refraction"`, `"FakeShadow"`, `"Overlay"`, `"Multi"`, `"Tess"`, `"Lite"`) can match at index `0` because index `0` is always occupied by the namespace prefix; every true match occurs at index ≥ 5. Thus `IndexOf >= 0` and `IndexOf > 0` are observationally identical for all reachable inputs.

---

## 4. Real Avatar (MANUKA) Phase 22 Verification

Measured in Unity `2022.3.22f1` (RTX 3090 Ti, `-batchmode`, `ShowWindow=0`) on MANUKA (`5` lilToon materials, `11` source textures, `40.00 MB` VRAM).

| Preset / Mode | Pre-Bake | VRAM (Textures) | VRAM Reduction | NDMF Build | Converted / Fallback | Full-Body PSNR (SSIM) | Face Close-Up PSNR (SSIM) | Shader E/W |
|---|---|---:|---:|---:|---:|---:|---:|---|
| Original (lilToon) | — | 40.00 MB (11t) | baseline | — | — | baseline | baseline | 0 / 0 |
| **Recommended (Default: DataTex 512KB L3, 2048px)** | **None** | **2.20 MB (5t)** | **-94.5%** | 5.50 s | 5 / 0 | **41.73 dB (0.9919)** | **34.76 dB (0.9576)** | **0 / 0** |
| **Balanced Ultra-Light (DataTex 128KB, 1024px)** | **None** | **0.61 MB (5t)** | **-98.5%** | 2.72 s | 5 / 0 | **39.62 dB (0.9853)** | **31.27 dB (0.9070)** | **0 / 0** |
| **Tex2DCrispEdge 512 (Secondary Downscale ON)** | **None** | **3.67 MB (11t)** | **-90.8%** | 1.52 s | 5 / 0 | **40.17 dB (0.9912)** | **29.93 dB (0.8990)** | **0 / 0** (`StreamMip=11/11`) |

- **Phase 13 Residual Resolved**: `Tex2DCrispEdge 512` secondary slot downscaling reduced MANUKA VRAM from `20.33 MB` (Phase 13) to **`3.67 MB (-90.8%)`** with `11/11` streaming mipmaps enabled and zero fallback.

---

## 5. Architecture & Safety Invariants Verification

- **No C# Threading Added**: `Parallel.For` / `Task.Run` / `System.Threading` in `Packages/com.kitworks.texzero`: **0 matches**.
- **Zero Dynamic Shaders / Array Uniforms**: `SetVectorArray` / `SetFloatArray`: **0 matches**; dynamic `.shader` generation: **0**; fixed shaders: **24 / 24 (0 errors, 0 warnings)**; ComputeShaders: **4 / 4 (0 errors, 0 warnings)**; fixed 68 shader variants unchanged.
- **Minimal VPM Dependencies**: `Packages/com.kitworks.texzero/package.json` declares strictly `nadena.dev.ndmf` (`>=1.4.0 <2.0.0`) and `jp.lilxyzw.liltoon` (`>=1.7.0 <3.0.0`).
- **Third-Party Asset Hygiene**: Zero MANUKA screenshots, PDFs, BOOTH PNGs, release ZIPs, or Stryker outputs inside `vrc-texzero-ndmf` git repository.

---

## 6. Local Release Staging Inventory (`F:\earn-bot\release-staging\vrc-texzero-ndmf-v1.0.0\`)

All release deliverables are stored strictly outside git in the local staging folder and verified for integrity (ZIP `testzip() == None`, `%PDF-1.4` headers, GNU tar + `archtemp.tar` gzip FNAME in `.unitypackage`, exact `zipSHA256` match in `vpm-entry-draft.json`).

| File | Size (bytes) | SHA-256 | Verification |
|---|---:|---|---|
| `TexZeroNDMF-v1.0.0-BOOTH.zip` | 8,052,427 | `b984d2b4cdf4e108f5fd9cf23ada01ca8fa83d0f934b8ea09f753f742adc8b9b` | 6 entries (`.unitypackage`, VPM `.zip`, JP/EN PDFs, `README.txt`, `LICENSE.txt`), `testzip=None` |
| `com.kitworks.texzero-1.0.0.zip` | 598,281 | `aa50856d270f4a9e2aa5eead5cb5a25e87ef73d6ba93d577546212243efc7b76` | 172 entries, `package.json` at root, clean VPM import PASS |
| `TexZeroNDMF-v1.0.0.unitypackage` | 538,438 | `0c3497141de5c4b545a5e6a3547a5d0b6d3d8707c55ca9aaa2acd4262df0a6cc` | GNU tar (90 dirs / 262 files), gzip `FNAME="archtemp.tar"`, rewritten `Assets/KitWorks/TexZero/` include paths |
| `vpm-entry-draft.json` | 1,366 | `7328a0224c4849866c00784542c3894f8774f5d761d1953fe28534eef162627a` | Exact `zipSHA256` match verified (`True`) |
| `TexZeroNDMF_はじめてガイド.pdf` | 3,629,522 | `553e820aaf086583dede0122bca0493d9069c755e9289fdcede4e8e3004320b5` | 5p A4, 100% real Unity sRGB (`#383838`) & MANUKA shots, visually QA'd |
| `TexZeroNDMF_QuickStart_EN.pdf` | 3,381,064 | `f346de9d9d2eb47788941f5dd4a24eb02a47cf760583329072c2df8cfacd594b` | 5p A4, 100% real Unity sRGB (`#383838`) & MANUKA shots, visually QA'd |
| `booth-gallery-01.png` | 714,706 | `56c3624765df5c7cb9a38ff6dcb8bcade8d89192151e30a8361d6fa3979155cb` | `1200×1200` Hero Before/After close-up + KPIs, visually QA'd PASS |
| `booth-gallery-02.png` | 165,042 | `65167a7c4bc3d2579bbf91216040949423281e5219a2c4f6ce8a04f9bad4efd8` | `1200×1200` 3-Step real Unity attach workflow, visually QA'd PASS |
| `booth-gallery-03.png` | 325,139 | `68f11b9dee846621306e5010f877ac9f9d90165e37c53eefe6f3130aad4aaacc` | `1200×1200` 3-Way full-body comparison + Tanaka Sayoko (2024) charts, visually QA'd PASS |
| `booth-gallery-04.png` | 208,152 | `0311cf4a12c1f4e671d185be1e63619cb9a35fede195e303480c4e5f05be99a3` | `1200×1200` Real Inspector auto-protection highlight + 4 presets, visually QA'd PASS |
| `booth-listing-draft.md` | 6,411 | `d693fbc1a2d261e482aa155ce04ad44b8a762cebe0bcfe903900963a36ddbdb0` | BOOTH product listing copy draft (JP/EN, pricing tiers, disclaimer, credits) |

### Visual QA Inspection Log
- **Pass 1** inspected all 10 rendered PDF pages (`jp_p1..5`, `en_p1..5`) and all 4 BOOTH gallery PNGs via `read_file`:
  - Confirmed 0 HTML/CSS UI mocks, true Unity `#383838` sRGB dark theme (no Linear/sRGB double-gamma washout), frameless minimal white canvas, Tanaka Sayoko (2024) fill-only CUD charts, and MANUKA credit (`※画面例モデル：マヌカ（ぽんでろ様）` / `Sample model: MANUKA (Ponderogen)`).
  - Caught and fixed 4 alignment issues: (1) `jp_p2`/`en_p2` clipping wrapper shifting overlay pins, (2) `booth-gallery-02` Pin 3 minor subtitle overlap, (3) `booth-gallery-03` square crop clipping full-body head (`object-fit: contain`), (4) `jp_p4`/`booth-gallery-04` auto-protection orange box vertical offset (`top: 68.6%; height: 6.8%`).
- **Pass 2 & Pass 3** re-inspected all regenerated pages and BOOTH PNGs and confirmed pixel-clean framing with zero overlap or clipping.
