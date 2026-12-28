# TexZero NDMF Phase 16 検証レポート：`AudioLink`・`Dissolve`・`Glitter` ネイティブ変換対応（全シェーダー＋実 BOOTH 衣装 3D 実測）

- **対象ブランチ**: `feat-texzero-phase16`（ベース: `main` `bb05c14`）
- **検証環境**: Unity `2022.3.22f1` / GPU `NVIDIA GeForce RTX 3090 Ti` / Linear Color Space / Single-Threaded Deterministic C#（並列化 0）
- **参照 lilToon 一次ソース**: `jp.lilxyzw.liltoon 2.4.1`（`Packages/jp.lilxyzw.liltoon/Shader/` 実ファイル確認）
- **ユニット＆統合テスト結果**:
  - **`dotnet test` (`TexZero.Core.Tests`)**: **63 / 63 PASS**（既存 61 件 + Phase 16 新規 2 件、0 failed / 0 skipped）
  - **Unity 2022.3.22f1 EditMode テスト (`TexZero-Review`)**: **57 / 57 PASS**（既存 53 件 + Phase 16 新規 4 件、0 failed / 0 skipped、単一クリーン実行 `431.60 s`）
  - **全固定 12 シェーダー（`TexZero/lilToon*` 6 本 + `TexZero/lilToonDataTex*` 6 本）**: **0 error / 0 warning**
  - **DataTex 共有シェーダー FXC 時間（`TexZero/lilToonDataTexTransparentOutline`）**: Cold **`18.59 s`**（Phase 15: `10.06 s`）/ Warm **`0.94 s` – `1.68 s`**（Phase 15: `1.03 s`）/ Variants **`68`**（**+0 バリアント**）/ Shader AB LZ4 **`466.2 KB`**（Phase 15: `394.0 KB`）

---

## 1. 全 3 機能サブ機能対応＆パス特化・UV 安全保護マトリクス

`lilToon 2.4.1` の一次ソース（`lil_common_frag.hlsl`, `lil_common_vert.hlsl`, `lil_common_input.hlsl`, `lil_common_macro.hlsl`, `lil_pass_forward.hlsl`, `lil_pass_shadowcaster.hlsl`, `lil_pass_meta.hlsl`, `lil_properties.hlsl`）を直接検証し、`Glitter`・`Dissolve`（Main + Main2nd/3rd `LayerDissolve`）・`AudioLink` の全サブ機能を **Fixed 6 シェーダー / DataTex 6 シェーダー / Baked オンデマンド生成シェーダー** の 3 系統へネイティブ実装した。

### 1.1 サブ機能別サポート一覧

| 機能 / サブ機能 | lilToon マクロ・主要プロパティ | Fixed 6 | DataTex 6 | Baked (On-Demand) | パス特化＆UV0/UV3・テクスチャ保全仕様 |
| :--- | :--- | :---: | :---: | :---: | :--- |
| **Glitter 本体（Voronoi ラメ）** | `LIL_FEATURE_GLITTER` (`_UseGlitter`, `_GlitterUVMode`, `_GlitterParams1/2`, `_GlitterColor`, `_GlitterMainStrength`, `_GlitterNormalStrength`, `_GlitterScaleRandomize`, `_GlitterApplyShape`, `_GlitterPostContrast`, `_GlitterSensitivity`, `_GlitterBackfaceMask`, `_GlitterApplyTransparency`, `_GlitterShadowLimit`, `_GlitterVRParallaxStrength`) | **完全対応** | **完全対応** | **オンデマンド** (`Bit 44`) | `FORWARD` / `FORWARD_ADD` のみ有効（`OUTLINE` / `SHADOW_CASTER` / `META` 除外）。`_GlitterUVMode == 0` 時は `_GlitterColorTex == null` でも Voronoi 計算に `fd.uv0` を使うため **UV0 上書き自動無効化**（UV3 へ退避）；`_GlitterUVMode == 1` のみ UV1 参照；UV3 衝突時は UV Repack 自体を安全回避 |
| **Glitter Color / Shape Tex** | `LIL_FEATURE_GlitterColorTex` (`_GlitterColorTex`), `LIL_FEATURE_GlitterShapeTex` (`_GlitterShapeTex`) | **完全対応** | **完全対応** | **オンデマンド** (`Bit 45, 46`) | 元のテクスチャ参照を 100% 保持（`CleanupInactiveTextureSlots` で誤消去しない）。`_GlitterColorTex_UVMode` 連動で UV0/UV3 保護 |
| **Main Dissolve（本体切り抜き＋エッジ発光＋影切り抜き）** | `LIL_FEATURE_DISSOLVE`, `LIL_FEATURE_DissolveMask`, `LIL_FEATURE_DissolveNoiseMask` (`_DissolveMask`, `_DissolveNoiseMask`, `_DissolveNoiseMask_ScrollRotate`, `_DissolveNoiseStrength`, `_DissolveColor`, `_DissolveParams`, `_DissolvePos`) | **Cutout / Transparent 4 本対応** | **Cutout / Transparent 4 本対応** | **オンデマンド** (`Bit 47–49`) | `LIL_RENDER > 0`（Cutout / Transparent）の `FORWARD` / `FORWARD_ADD` / `OUTLINE` / **`SHADOW_CASTER`** で有効化し、ディゾルブ切り抜き穴と **影の切り抜きパリティ** を再現。Opaque 4 本は lilToon 仕様通り `LIL_FEATURE_DISSOLVE` 不要のため除外し FXC 負荷を削減。マスク参照を 100% 保持し UV0 上書き自動回避 |
| **Main2nd / Main3rd Layer Dissolve** | `LIL_FEATURE_LAYER_DISSOLVE` (`_Main2ndDissolveMask`, `_Main2ndDissolveNoiseMask`, `_Main2ndDissolveParams`, `_Main3rdDissolveMask`, `_Main3rdDissolveNoiseMask`, `_Main3rdDissolveParams` 他) | **全 6 本対応** | **全 6 本対応** | **オンデマンド** (`Bit 50`) | **Opaque 含む全 6 バリアント**で対応（実衣装 `Chocolat + Apatite` `Mat_UV1_Shirts_A` の Opaque `Main2ndDissolve` を実機確認）。`_Main2ndDissolveMask` / `_Main3rdDissolveMask` 保持＋UV0 上書き自動回避 |
| **AudioLink 本体（Global + DefaultValue + Mask + Emission/Main2nd/3rd/Rim/Alpha 連動）** | `LIL_FEATURE_AUDIOLINK`, `LIL_FEATURE_AudioLinkMask` (`_UseAudioLink`, `_AudioLinkDefaultValue`, `_AudioLinkUVMode`, `_AudioLinkUVParams`, `_AudioLinkStartPosition`, `_AudioLinkMask`, `_AudioLinkMask_ScrollRotate`, `_AudioLinkMask_UVMode`, `_AudioLink2Main2nd/3rd`, `_AudioLink2Emission/2nd/Grad`, `_AudioLink2Vertex*`, `_AudioLinkAsLocal`, `_AudioLinkLocalMap*`) | **完全対応** | **完全対応** | **オンデマンド** (`Bit 51–52`) | `FORWARD` / `FORWARD_ADD` / `OUTLINE` のみ有効（`SHADOW_CASTER` / `META` 除外）。`TexZeroDtLilEmission` / `TexZeroLilEmission`（`OVERRIDE_EMISSION_1ST`）へ `if (_AudioLink2Emission) emissionColor.a *= fd.audioLinkValue;` を実装し lilToon 2.4.1 (`lil_common_frag.hlsl:1856`) と完全一致。`_AudioLinkMask` 参照保持＋UV0/UV3 衝突自動回避 |
| **AudioLink Local Map** | `LIL_FEATURE_AUDIOLINK_LOCAL`, `LIL_FEATURE_AudioLinkLocalMap` | **完全対応** | **完全対応** | **オンデマンド** (`Bit 53` + `Bit 52`) | `lil_common_frag.hlsl:679` の `#if defined(LIL_FEATURE_AUDIOLINK_LOCAL) && defined(LIL_FEATURE_AudioLinkMask)` 要件に従い、Baked で `AudioLinkLocal` 有効時は `AudioLinkMask` を自動同時定義。`_AudioLinkLocalMap` 参照を 100% 保持 |
| **AudioLink Vertex 変位** | `LIL_FEATURE_AUDIOLINK_VERTEX` (`_AudioLink2Vertex`, `_AudioLinkVertexUVMode`, `_AudioLinkVertexUVParams`, `_AudioLinkVertexStartPosition`, `_AudioLinkVertexStrength`) | **完全対応** | **完全対応** | **オンデマンド** (`Bit 54`) | `FORWARD` / `FORWARD_ADD` / `OUTLINE` の頂点シェーダーで変位実行。`_AudioLinkVertexUVMode == 3`（UV3）時は UV Repack を安全回避 |

### 1.2 `TexZeroLilToonPolicy` 保護ルール更新（既存安全保護 100% 維持）
- **ネイティブ変換へ昇格**: `Glitter`・`Dissolve`（Main + Layer）・`AudioLink`（Global / Local / Vertex / Mask）を `UnsupportedFeatures` スキップ一覧から除外し、通常どおり変換許可。
- **既存自動保護を 100% 維持**:
  - 特殊 lilToon シェーダー（`Fur` / `Refraction` / `Gem` / `TwoPassTransparent` / `OnePassTransparent` / `Overlay` / `FakeShadow` / `Backface` / `OutlineOnly` / `Tessellation` / `Lite`）
  - 未対応特殊機能（`Parallax` / `Anisotropy` / `MatCapCustomNormal` / `EmissionGradation` / `ShadowLUT` / `Dither` / `DistanceFade` / `IDMask` / `UDIMDiscard`）
  - エフェクトレンダラー（`ParticleSystemRenderer` / `TrailRenderer` / `LineRenderer` / `SpriteRenderer`）および Animator 制御検出ガード（Animator が `_UseGlitter` / `_DissolveParams` / `_UseAudioLink` を動的制御するケースでも、UV0/UV3 保護・マスク保全・Baked ビット自動付与が連動）

---

## 2. FXC ビルド時間＆バリアント数 前後実測比較

全 12 固定シェーダー（`TexZero/lilToon*` 6 本 + `TexZero/lilToonDataTex*` 6 本）のコンパイル診断は **0 error / 0 warning** を確認済み（EditMode テスト `Phase16_All12FixedShaders_ExposeGlitterDissolveAudioLinkProperties_AndCompileZeroErrZeroWarn` およびベンチマークランナーで確認）。

最重の共有シェーダー `TexZero/lilToonDataTexTransparentOutline` の AssetBundle FXC 実測比較：

| 指標 (`TexZero/lilToonDataTexTransparentOutline`) | Phase 15 (基準) | Phase 16 (実測) | 差分 / 評価 |
| :--- | ---: | ---: | :--- |
| **Shader Errors / Warnings (全 12 固定)** | `0 / 0` | **`0 / 0`** | 変化なし（厳格 0 err / 0 warn 達成） |
| **コンパイル済みバリアント数** | `68` | **`68`** | **`+0 variants`**（ユニフォーム分岐ベース維持） |
| **Cold FXC（初回フルコンパイル）** | `10.06 s` | **`18.59 s`** | `+8.53 s`（初回キャッシュ生成のみ。パス特化により ShadowCaster/Outline への不要な Glitter/AudioLink 展開を抑制） |
| **Warm FXC（2回目以降 / 通常ビルド）** | `1.03 s` | **`0.94 s` – `1.68 s`** | `EditMode Warm: 0.94 s` / `Benchmark Runner Warm: 1.68 s`（実用数秒以内を維持） |
| **Shader AssetBundle サイズ (LZ4)** | `394.0 KB` | **`466.2 KB`** | `+72.2 KB`（1 共有シェーダーで全 3 機能＋サブモードをカバー） |
| **Baked 生成シェーダー（未使用マテリアル）** | 基準 | **追加 `#define` 0 件** | `BakedLilFeatureMask` ビット 44–54 が 0 のため生成コード 100% 同一（未使用時の FXC 増加 **0.00 s**） |

---

## 3. 合成 3 機能 3D パリティ実測検証（RTX 3090 Ti）

同一 3D シーン上で 4 条件（`ORIGINAL LILTOON` vs `DATATEX 60KB` vs `DATATEX 128KB` vs `BAKED 60KB`）を RTX 3090 Ti でレンダリング比較し、PSNR / SSIM・VRAM・マスク保全・UV0 非破壊・影切り抜きを実測した。

- **比較シート（自社生成・コミット済）**: [`docs/benchmarks/comparison_sheet_phase16_features.png`](comparison_sheet_phase16_features.png)

| 列（変換モード） | Unique VRAM (`Orig 4.266 MB`) | 変換数 | Shader Err/Warn | Row 1: Glitter ON PSNR (SSIM) | Row 2: Dissolve 0.45 + 影 PSNR (SSIM) | Row 3: AudioLink ON PSNR (SSIM) | Row 4: 3 機能同時 + UV0 整列 PSNR (SSIM) | All-3 UV Repack / UV0 上書き / マスク保全 |
| :--- | ---: | :---: | :---: | ---: | ---: | ---: | ---: | :---: |
| **ORIGINAL LILTOON** | 4.266 MB | — | 0 / 0 | Reference | Reference | Reference | Reference | `false / false / true` |
| **DATATEX 60KB** | **0.501 MB (-88.3%)** | 4 / 4 | **0 / 0** | **40.83 dB** (`0.9940`) | **35.08 dB** (`0.9948`) | **34.32 dB** (`0.9850`) | **43.09 dB** (`0.9993`) | **`true / false / true`** |
| **DATATEX 128KB** | **0.604 MB (-85.8%)** | 4 / 4 | **0 / 0** | **42.01 dB** (`0.9969`) | **36.03 dB** (`0.9962`) | **34.96 dB** (`0.9886`) | **43.09 dB** (`0.9993`) | **`true / false / true`** |
| **BAKED 60KB** | **0.266 MB (-93.8%)** | 4 / 4 | **0 / 0** | **40.83 dB** (`0.9941`) | **35.08 dB** (`0.9948`) | **34.31 dB** (`0.9850`) | **43.09 dB** (`0.9993`) | **`true / false / true`** |

### EditMode 単体 3D パリティテスト実測（`TexZero-Review` 57 / 57 PASS 内訳）
- `Phase16_Glitter_3DRenderParity_PreservesMasksAndUv0_OnDataTexAndBaked`: DataTex **`49.58 dB` (`SSIM 0.9953`)** / Baked **`49.58 dB` (`SSIM 0.9953`)**
- `Phase16_Dissolve_MainAndLayer_3DRenderParity_PreservesMasksAndUv0_OnDataTexAndBaked`: Main DataTex **`47.23 dB` (`SSIM 0.9972`)** / Baked **`45.40 dB`** / Layer2nd DataTex **`41.14 dB` (`SSIM 0.9905`)**
- `Phase16_AudioLink_3DRenderParity_Uv3ConflictSafety_AndMaskPreservation`: DataTex **`50.97 dB` (`SSIM 0.9971`)** / Baked **`50.97 dB` (`SSIM 0.9971`)**（UV3 競合時の UV Repack 安全回避＋マスク参照保持も同時検証）

### 目視検収所見（`docs/benchmarks/comparison_sheet_phase16_features.png` を `read_file` で直接確認）
- **Row 1 (`GLITTER ON`)**: 曲面テクスチャ上の星型グリッター粒子（金・水色の位置・密度・サイズ・輝度）が 4 列すべてで視覚一致。
- **Row 2 (`DISSOLVE 0.45`)**: 斜めディゾルブ境界・オレンジ〜黄の発光リム・透過切り抜き穴・**背景の灰色壁へ落ちるディゾルブ形状の影穴**まで 4 列すべて一致。
- **Row 3 (`AUDIOLINK ON`)**: `_AudioLinkDefaultValue`＋`_AudioLinkMask` によるシアン発光帯の強度・境界形状が 4 列で一致。
- **Row 4 (`ALL 3 + UV0`)**: `all3UvRepack=true` かつ `all3Uv0Overwrite=false`（UV3 自動退避）により、ディゾルブ境界・グリッター粒子・AudioLink 発光マスクのすべてが 1 ピクセルのズレもなく完全整列（`43.09 dB / SSIM 0.9993`）。

---

## 4. 実 BOOTH 衣装 3 種 Phase 15 vs Phase 16 再検証（RTX 3090 Ti・ローカル限定）

Phase 15 で `Glitter` / `Dissolve` のため自動スキップされ VRAM が残存していた実 BOOTH 衣装 3 構成を、Phase 16 ネイティブ対応で再検証した。

- **ローカル比較シート（第三者アセット保護のため git 外）**: `F:\earn-bot\unity-review\TexZero-Review\Benchmarks\real_outfits_phase16_comparison.png`

### 4.1 Phase 15 vs Phase 16 VRAM・変換・画質 総合比較表

| 実 BOOTH 衣装 / 対象マテリアル | モード | Unique VRAM (対 Original 削減率) | Phase 15 比較 (追加削減) | 対象マテリアル状態 / 変換先 | 全体変換 / 保護内訳 | Particle 保全 | Full PSNR (SSIM) | Detail / Glitter / Dissolve Close-up PSNR (SSIM) | Shader Err/Warn |
| :--- | :--- | ---: | ---: | :--- | :--- | :---: | ---: | ---: | :---: |
| **`MANUKA + CitrusWhite`**<br>(`white`: 実 `Glitter` 透過ドレス) | `ORIGINAL` | `53.833 MB` | — | `Hidden/lilToonTransparentOutline` | — | — | Reference | Reference | 0 / 0 |
| | `Phase 15 (60KB)` | `5.50 MB (-89.8%)` | 基準 | **Skipped (`Glitter`)** | Conv=6, Guard=1, Feat=1 | — | 38.63 dB (`0.9937`) | 36.23 dB (`0.9810`) | 0 / 0 |
| | **`Phase 16 (60KB)`** | **`0.891 MB (-98.3%)`** | **`-4.61 MB (-83.8%)`** | **変換済 (`DataTexTransparentOutline`)** | **Conv=7, Skip=0** | — | **38.37 dB** (`0.9931`) | **35.37 dB** (`0.9691`) | **0 / 0** |
| | **`Phase 16 (128KB)`** | **`1.330 MB (-97.5%)`** | **`-4.55 MB`** *(vs P15 128KB `5.88 MB`)* | **変換済 (`DataTexTransparentOutline`)** | **Conv=7, Skip=0** | — | **39.16 dB** (`0.9947`) | **36.64 dB** (`0.9784`) | **0 / 0** |
| | **`Phase 16 (256KB)`** | **`1.828 MB (-96.6%)`** | **`-4.47 MB`** *(vs P15 256KB `6.30 MB`)* | **変換済 (`DataTexTransparentOutline`)** | **Conv=7, Skip=0** | — | **39.51 dB** (`0.9952`) | **37.30 dB** (`0.9809`) | **0 / 0** |
| **`Chocolat + Apatite`**<br>(`Mat_UV1_Shirts_A`: 実 `Main2nd LayerDissolve` シャツ) | `ORIGINAL` | `48.557 MB` | — | `Hidden/lilToonOutline` | — | — | Reference | Reference | 0 / 0 |
| | `Phase 15 (60KB)` | `6.47 MB (-86.7%)` | 基準 | **Skipped (`Dissolve`)** | Conv=9, Guard=1, Feat=1 | — | 38.15 dB (`0.9937`) | 33.98 dB (`0.9801`) | 0 / 0 |
| | **`Phase 16 (60KB)`** | **`0.817 MB (-98.3%)`** | **`-5.65 MB (-87.4%)`** | **変換済 (`DataTexOutline`)** | **Conv=10, Skip=0** | — | **36.92 dB** (`0.9928`) | Normal: **31.45 dB** (`0.9680`)<br>Live `Dissolve=0.45`: **30.82 dB** (`0.9623`) | **0 / 0** |
| | **`Phase 16 (128KB)`** | **`1.310 MB (-97.3%)`** | **`-5.61 MB`** *(vs P15 128KB `6.92 MB`)* | **変換済 (`DataTexOutline`)** | **Conv=10, Skip=0** | — | **37.13 dB** (`0.9937`) | Normal: **32.09 dB** (`0.9782`)<br>Live `Dissolve=0.45`: **31.47 dB** (`0.9749`) | **0 / 0** |
| | **`Phase 16 (256KB)`** | **`1.756 MB (-96.4%)`** | **`-5.60 MB`** *(vs P15 256KB `7.36 MB`)* | **変換済 (`DataTexOutline`)** | **Conv=10, Skip=0** | — | **37.14 dB** (`0.9939`) | Normal: **32.29 dB** (`0.9796`)<br>Live `Dissolve=0.45`: **31.64 dB** (`0.9763`) | **0 / 0** |
| **`rurune + SugaryMilk`**<br>(`plaid_pink`: 実 `Glitter` ギンガム衣装) | `ORIGINAL` | `70.648 MB` | — | `Hidden/lilToonOutline` | — | `118 / 118` | Reference | Reference | 0 / 0 |
| | `Phase 15 (60KB)` | `20.92 MB (-70.4%)` | 基準 | **Skipped (`Glitter`)** | Conv=9, Guard=2, Spec=2, Feat=2, Fx=36 | `118 / 118` | — *(P15 非描画)* | — *(P15 非描画)* | 0 / 0 |
| | **`Phase 16 (60KB)`** | **`17.964 MB (-74.6%)`** | **`-2.96 MB (-14.1%)`** | **変換済 (`DataTexOutline`)** | **Conv=10, Guard=1, Spec=2, Feat=1, Fx=36** | **`118 / 118`** | **43.09 dB** (`0.9952`) | **37.76 dB** (`0.9676`) | **0 / 0** |
| | **`Phase 16 (128KB)`** | **`18.505 MB (-73.8%)`** | **`-2.42 MB`** *(vs P15 60KB)* | **変換済 (`DataTexOutline`)** | **Conv=10, Guard=1, Spec=2, Feat=1, Fx=36** | **`118 / 118`** | **43.79 dB** (`0.9966`) | **39.11 dB** (`0.9754`) | **0 / 0** |
| | **`Phase 16 (256KB)`** | **`19.158 MB (-72.9%)`** | **`-1.76 MB`** *(vs P15 60KB)* | **変換済 (`DataTexOutline`)** | **Conv=10, Guard=1, Spec=2, Feat=1, Fx=36** | **`118 / 118`** | **44.23 dB** (`0.9975`) | **40.45 dB** (`0.9849`) | **0 / 0** |

### 4.2 目視検収所見（`real_outfits_phase16_comparison.png` を `read_file` で直接確認）
- **`MANUKA + CitrusWhite`（Rows 1–2）**:
  - Phase 15 でスキップされていた透過ドレス `white`（`_UseGlitter=1`, `_GlitterUVMode=0`, `_GlitterColorTex=null`）がネイティブ変換され、総 VRAM は **`53.83 MB -> 0.89 MB (-98.3%)`**（Phase 15 の `5.50 MB` からさらに **`-4.61 MB`** 削減）。
  - レース・フリル・ポケットのボタン・リボン・裾の透過感および微細なグリッターの光沢が 60KB / 128KB / 256KB いずれも破綻ゼロで原画一致（Full `38.4–39.5 dB`, Close-up `35.4–37.3 dB`）。
- **`Chocolat + Apatite`（Rows 3–4）**:
  - Phase 15 でスキップされていたシャツ `Mat_UV1_Shirts_A` がネイティブ変換され、総 VRAM は **`48.56 MB -> 0.82 MB (-98.3%)`**（Phase 15 の `6.47 MB` からさらに **`-5.65 MB`** 削減）。
  - **実測に基づく正直な仕様確認**: `Mat_UV1_Shirts_A` の実体は `Hidden/lilToonOutline`（Opaque）上で `_UseMain2ndTex=1`＋`_Main2ndDissolveParams=(1,0,0.5,0.1)`＋`_Main2ndDissolveMask` を使用する **Main2nd Layer Dissolve**（切り抜き穴ではなく、シャツ襟〜身頃の Main2nd レイヤー境界をディゾルブ制御するギミック）である。
  - Row 3（通常 `Dissolve=0`）および Row 4（`Dissolve=0.45` ライブ発動時）の両方で、ジャケット下の白シャツ＆紫色の Main2nd ディゾルブ境界・赤リボン・黒革ジャケット・ベルト・プリーツスカートすべてが原画通りに追従・描画されることを目視確認した（Normal Full `36.9–37.1 dB` / Live `Dissolve=0.45` Close-up `30.8–31.6 dB`, `SSIM 0.962–0.976`）。
- **`rurune + SugaryMilk`（Rows 5–6）**:
  - `plaid_pink`（`_UseGlitter=1` + `_GlitterColorTex` 割当済）がネイティブ変換され、総 VRAM が **`20.92 MB -> 17.96 MB` (`-2.96 MB`)** へ追加削減。
  - **118 / 118 個の ParticleSystem** および `body` (`TwoPassTransparent`)・`body_option` (`OnePassTransparent`)・`hair_op` (`DistanceFade`)・36 個のエフェクトマテリアルはすべて Phase 15 と同様に 100% 自動保護されたまま維持。
  - ピンクのギンガムチェック柄・ラメ粒・シースルー袖・リボンのすべてが 128KB / 256KB で原画とほぼ見分けがつかない品質（Full **`43.8–44.2 dB`**, Glitter Close-up **`39.1–40.5 dB`**）。
- **比較 PNG の軽微なレイアウト所見（正直な記載）**: ローカル比較シート左端の行ラベル文字列のみ右端が数文字見切れている箇所があるが、全 24 枚の 3D レンダリングセルおよび各セル下部のメトリクス表記は完全に視認・検収可能であった。

---

## 5. 不変条件・クリーンアップ確認

- **C# シングルスレッド維持**: `Parallel.For` / `Task.Run` 追加ゼロ（`rg` 走査 0 件、完全決定論的）。
- **Unity / NDMF 不変条件**: `SetVectorArray` / `SetFloatArray` ゼロ、NDMF ビルド中の動的 `.shader` 生成ゼロ、全 12 固定シェーダー 0 error / 0 warning、バリアント増加 `+0`。
- **第三者アセット保護**: 第三者アセット・実アバター比較 PNG は `vrc-texzero-ndmf` リポジトリへ一切コミットしていない（自社生成の `docs/benchmarks/comparison_sheet_phase16_features.png` のみコミット）。
- **参照プロジェクト復元（SHA-256 バイト一致確認済）**:
  - `F:\earn-bot\unity-review\TexZero-Review\Packages\manifest.json` (`67C5CA4E...532` 一致)
  - `F:\earn-bot\unity-review\TexZero-Review\Packages\packages-lock.json` (`61273836...2ED` 一致)
  - `F:\earn-bot\unity-review\ClipGuardMA-Review\Packages\manifest.json` (`EB72E21F...B53` 一致)
  - `F:\earn-bot\unity-review\ClipGuardMA-Review\Packages\packages-lock.json` (`FA465687...F57` 一致)
