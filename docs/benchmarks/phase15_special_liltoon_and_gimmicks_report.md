# TexZero NDMF Phase 15 検証レポート：特殊 lilToon シェーダー・特殊機能・パーティクル／衣装ギミック・パステル顔分類改善＆追加実アバター徹底検証

- **対象ブランチ**: `feat-texzero-phase15`（ベース: `main` `2f6392a`）
- **検証環境**: Unity `2022.3.22f1` / GPU `NVIDIA GeForce RTX 3090 Ti` / Linear Color Space / Single-Threaded Deterministic C#（並列化 0）
- **ユニット＆統合テスト結果**:
  - **`dotnet test` (`TexZero.Core.Tests`)**: **61 / 61 PASS**（既存 56 件 + Phase 15 新規 5 件、0 error / 0 warning）
  - **Unity 2022.3.22f1 EditMode テスト (`TexZero-Review`)**: **53 / 53 PASS**（既存 47 件 + Phase 15 新規 6 件、0 error / 0 warning）
  - **全固定 12 シェーダー（`TexZero/lilToon*` 6 本 + `TexZero/lilToonDataTex*` 6 本）**: **0 error / 0 warning**
  - **DataTex 共有シェーダー FXC 時間**: Cold **`10.06 s`**（Phase 14 の `11.32 s` より改善）/ Warm **`1.03 s`**（悪化ゼロ）

---

## 1. 特殊 lilToon シェーダーバリアント厳格ホワイトリスト＆自動保護マトリクス

`TexZeroLilToonPolicy.EvaluateShaderEligibility` および `TexZeroShaderResolver` に厳格なホワイトリスト判定を導入し、専用ジオメトリパス・GrabPass・独自 2 パス透過順を持つ特殊 lilToon シェーダーは **決して破壊的変換を行わず自動スキップ** し、`TexZeroBuildReport.SkippedMaterials` と Inspector の「Auto-Protected / Skipped Materials」欄へ理由コード付きで明示する設計とした。

| lilToon シェーダー名 / モード | 判定 | 診断 SkipCode | 保護理由 / 実測確認 |
| :--- | :--- | :--- | :--- |
| `lilToon` / `Hidden/lilToonOutline` / `Hidden/lilToonCutout` / `Hidden/lilToonCutoutOutline` / `Hidden/lilToonTransparent` / `Hidden/lilToonTransparentOutline` | **変換許可** | — | 標準 6 バリアント。`TexZero/lilToon*`・`TexZero/lilToonDataTex*`・Baked へ安全変換 |
| `_lil/lilToonMulti`（`_TransparentMode ∈ {0,1,2}` 標準 Opaque/Cutout/Transparent） | **変換許可** | — | `_UseOutline` に応じて標準 6 バリアントへ変換（EditMode テストで実証） |
| `_lil/lilToonMulti`（`_TransparentMode == 4` / Fur） | **自動保護スキップ** | `SkippedSpecialLilToon(Multi:Fur)` | Fur ジオメトリパス保全 |
| `_lil/lilToonMulti`（`_TransparentMode == 3` / Refraction） | **自動保護スキップ** | `SkippedSpecialLilToon(Multi:Refraction)` | GrabPass 屈折パス保全 |
| `_lil/lilToonMulti`（`_TransparentMode == 6` / Gem） | **自動保護スキップ** | `SkippedSpecialLilToon(Multi:Gem)` | Gem 複屈折パス保全 |
| `_lil/lilToonMulti`（`_TransparentMode == 5` / TwoPass または `OnePass`） | **自動保護スキップ** | `SkippedSpecialLilToon(Multi:TwoPassTransparent)` / `Multi:OnePassTransparent` | 独自 2 パス / 1 パス透過順保全 |
| `Hidden/lilToonFur` / `lilToonFurCutout` / `lilToonFurTwoPass` / `lilToonMultiFur` | **自動保護スキップ** | `SkippedSpecialLilToon(Fur)` | Fur 専用ジオメトリシェーダー保全 |
| `Hidden/lilToonRefraction` / `lilToonRefractionBlur` / `lilToonMultiRefraction` | **自動保護スキップ** | `SkippedSpecialLilToon(Refraction)` | GrabPass 屈折パス保全 |
| `Hidden/lilToonGem` | **自動保護スキップ** | `SkippedSpecialLilToon(Gem)` | Gem 複屈折シェーダー保全（`rurune` 実アバター `HeartGun` で実測確認） |
| `_lil/[Optional] lilToonFakeShadow` | **自動保護スキップ** | `SkippedSpecialLilToon(FakeShadow)` | 疑似影専用オフセットパス保全 |
| `_lil/[Optional] lilToonOverlay` / `lilToonBackface` / `lilToonOutlineOnly` / `Tessellation` | **自動保護スキップ** | `SkippedSpecialLilToon(Overlay / Backface / OutlineOnly / Tessellation)` | 専用レンダリングパス保全 |
| `Hidden/lilToonTwoPassTransparent*` / `Hidden/lilToonOnePassTransparent*` | **自動保護スキップ** | `SkippedSpecialLilToon(TwoPassTransparent)` / `SkippedSpecialLilToon(OnePassTransparent)` | 独自 2 パス透過順保全（`rurune` 実アバター `body` / `body_option` で実測確認） |
| `Hidden/lilToonLite*` / `_lil/lilToonLite*` | **自動保護スキップ** | `SkippedSpecialLilToon(Lite)` | Lite 独自簡略シェーディング・プロパティ差異による見た目破綻ゼロを保証 |

---

## 2. 特殊 lilToon 機能 完全監査＆対応／自動保護マトリクス

全 12 本の固定シェーダー（`TexZero_lilToon*.shader` 6 本 + `TexZero_lilToonDataTex*.shader` 6 本）、共通 HLSL（`TexZeroDataTexCommon.hlsl` / `TexZeroBlockCommon.hlsl`）、および Baked 生成器（`TexZeroBakedShaderGenerator.cs` — `BakedLilFeatureMask` を 64-bit `ulong` へ拡張）を全件監査・改修した。

### 2.1 機能別サポート・自動保護実測マトリクス

| lilToon 機能 | Fixed 6 | DataTex 6 | Baked | Phase 15 での挙動・対策 | 実測根拠 |
| :--- | :---: | :---: | :---: | :--- | :--- |
| **前髪透け Stencil**（`_StencilRef/Comp/Pass/Fail/ZFail/ReadMask/WriteMask`） | **完全対応** | **完全対応** | **完全対応** | 全 12 本＋Baked で宣言＆値保持を確認。3D テストで前髪越しに瞳が透ける挙動を完全実証 | EditMode 3D テスト **`45.25 dB` (SSIM `0.9998`)** / ストレスアバター **`44.75 dB` (SSIM `0.9991`)** |
| **カスタム Blend / Cull / ZWrite / ZTest / RenderQueue** | **完全対応** | **完全対応** | **完全対応** | 加算オーラ (`SrcAlpha One`)・両面 (`Cull Off`)・`ZTest Always`・RenderQueue を 100% 保全。さらに **一定値非不透明アルファ (`alpha=0.5` 一様)** が `HasVaryingAlpha=false` で欠落する潜在バグを 3D テストで発見し、`ImageAnalysisMetrics.HasNonOpaqueAlpha` + 4x4 (16B) アルファ面エンコードで根本修正（`20.94 dB -> 45.25 dB`） | `Phase15_UniformNonOpaqueAlpha_...` (dotnet) + `Phase15_BangsOverEyesStencil_AndCustomBlendCullZWrite_RenderParitiesIn3D` |
| **MainTex / Emission / EmissionMask / Outline UV ScrollRotate** | **完全対応** | **完全対応** | **完全対応** | `LIL_FEATURE_ANIMATE_EMISSION_UV` / `LIL_FEATURE_ANIMATE_EMISSION_MASK_UV` / `LIL_FEATURE_ANIMATE_OUTLINE_UV` を全シェーダー＋HLSL へ追加。`_MainTex_ScrollRotate` 非ゼロ時は UV0 Repack & Active-UV Crop を自動無効化しスクロール破壊を防止 | EditMode テスト + ストレスアバター |
| **マルチ UV（`UV3` 衝突回避）** | **完全対応** | **完全対応** | **完全対応** | `_Main2ndTex_UVMode` / `_Main3rdTex_UVMode` / `_AlphaMask_UVMode` / `_EmissionMap_UVMode` / `_Emission2ndMap_UVMode` / `_Bump2ndMap_UVMode` 等で `UV3` 使用を検知し、UV3 Repack 衝突を自動回避 | EditMode テスト (`Mat_Main2ndUv3`) |
| **Normal2nd (`_UseBump2ndMap`) / MatCap2nd (`_UseMatCap2nd`) / Emission2nd (`_UseEmission2nd`)** | **完全対応** | **完全対応** | **完全対応** | 全 12 本固定シェーダー＋Baked へプロパティ・`LIL_FEATURE_*` を実装し 0 err / 0 warn 達成。`Chocolat + Apatite` 実衣装の `_UseBump2ndMap` を実機検証 | EditMode テスト + `Chocolat + Apatite` 3D 実機 |
| **Shadow 1st / 2nd / 3rd**（`_UseShadow`, `_Shadow2ndColor`, `_Shadow3rdColor`） | **完全対応** | **完全対応** | **完全対応** | 既存ネイティブ対応＋プロパティ完全保持 | 全実アバター 3D 検証 |
| **AudioLink** (`_UseAudioLink` / Animator アニメ含む) | **自動保護** | **自動保護** | **自動保護** | 音声反応ギミック破壊防止のため自動スキップ (`SkippedUnsupportedLilFeature(AudioLink)`)。Inspector に理由表示＆明示オプトイン (`IgnoreUnsupportedFeatureGuard`) 許可 | dotnet + EditMode + ストレスアバター (`99.99 dB` 無傷) |
| **Dissolve** (`_DissolveParams.x` / Main2nd/3rd Dissolve / Animator 制御含む) | **自動保護** | **自動保護** | **自動保護** | 衣装切替・消滅ギミック破壊防止のため自動スキップ (`SkippedUnsupportedLilFeature(Dissolve)`)。`Chocolat + Apatite` の実衣装 `Mat_UV1_Shirts_A` で自動保護を実測確認 | dotnet + EditMode + `Chocolat + Apatite` 実機 |
| **Glitter** (`_UseGlitter` / Animator 含む) | **自動保護** | **自動保護** | **自動保護** | ラメ・グリッター演出保全のため自動スキップ (`SkippedUnsupportedLilFeature(Glitter)`)。`MANUKA + CitrusWhite` (`white`) および `rurune + SugaryMilk` (`plaid_pink`) で実機自動保護を確認 | dotnet + EditMode + 実衣装 2 種実機 |
| **Parallax / Anisotropy / MatCapCustomNormal / EmissionGradation / ShadowLUT / Dither / DistanceFade / IDMask / UDIMDiscard** | **自動保護** | **自動保護** | **自動保護** | 未コンパイル高度特殊機能を自動検知し `SkippedUnsupportedLilFeature(<Feature>)` で安全保護。`rurune` 実アバターの `hair_op` で `DistanceFade` を自動検知・保護したことを確認 | dotnet + EditMode + `rurune` 実機 |

### 2.2 全固定シェーダーコンパイル＆FXC 時間（Phase 15 機能追加後）

- `TexZero/lilToon*`（6 本）＋ `TexZero/lilToonDataTex*`（6 本）: **全 12 本 0 error / 0 warning**
- `TexZero/lilToonDataTexTransparentOutline`（最重バリアント）:
  - Cold FXC（EditMode テスト `Phase14_DataTex_FxcAssetBundleCompileTime`）: **`10.06 s`**（68 variants, LZ4 `394.0 KB`）
  - Warm FXC（ストレスアバター実測）: **`1.03 s`**（Phase 14 目標帯 `~2.5–4 s` を大幅に下回る高速ビルドを維持）

---

## 3. パーティクル・トレイル・ライン＆衣装ギミック保護の実測結果

`TexZeroShaderResolver.IsEligibleMeshRenderer(Renderer)` を導入し、`SkinnedMeshRenderer` / `MeshRenderer` のみを変換対象とし、以下のエフェクトレンダラーは **デフォルトで自動保護（`SkippedEffectRenderer(<Type>)`）** するようにした。

- **保護対象**: `ParticleSystemRenderer` / `TrailRenderer` / `LineRenderer` / `SpriteRenderer`
- **共有マテリアル安全処理**: 通常 `SkinnedMeshRenderer` と `ParticleSystemRenderer` が同一 `Material` を共有するエッジケースでも、変換はクローン先マテリアルを `SkinnedMeshRenderer` のみへ再バインドするため、**通常部位は VRAM 削減しつつパーティクル側の元マテリアル・元テクスチャは 100% 無傷** で残ることを EditMode テストおよび 3D ストレスアバターで実証した。
- **衣装ギミック**:
  - `MeshRenderer` 持ち物小物（ワンド等）: 正常に DataTex 変換・VRAM 削減
  - 非アクティブ衣装トグル (`SetActive(false)`): 非アクティブ状態と変換の整合性を保持
  - `Animator` マテリアルスワップ・Dissolve キーフレーム: `TexZeroAnimationGuard` が自動検知して保護

---

## 4. 合成オールギミック総合ストレスアバター 3D 実機検証（RTX 3090 Ti）

同一アバター上に **通常 lilToon（パステル顔・タータンチェック衣装・髪）＋前髪透け Stencil＋加算オーラ＋UV Scroll＋Normal2nd/Emission2nd/MatCap2nd＋`lilToonFur` / `lilToonRefraction` / `lilToonGem` / `lilToonFakeShadow` / `lilToonTwoPassTransparent`＋`AudioLink` / `Dissolve` / `Glitter`＋`ParticleSystemRenderer`（単独＆共有）＋`TrailRenderer`＋`LineRenderer`＋`MeshRenderer` 小物＋非アクティブ衣装トグル＋Animator スワップ** を全載せした合成テストアバターで NDMF E2E 3D 検証を実施した。

- **比較シート（自社生成・コミット済）**: [`docs/benchmarks/comparison_sheet_phase15_gimmicks.png`](comparison_sheet_phase15_gimmicks.png)

| モード | 通常部位 VRAM (削減率) | 全体 VRAM (保護込) | 変換 / 保護内訳 | Full Overview PSNR / SSIM | Stencil+Aura PSNR / SSIM | Special Shaders PSNR / SSIM | FX+Gimmicks PSNR / SSIM | Shader Err/Warn | Warm FXC |
| :--- | ---: | ---: | :--- | ---: | ---: | ---: | ---: | :---: | ---: |
| **ORIGINAL (lilToon)** | 14.94 MB | 16.13 MB | — | Reference | Reference | Reference | Reference | 0 / 0 | — |
| **DataTex 60KB (Phase 15)** | **0.56 MB (-96.2%)** | 6.32 MB | Conv=10, Guard=4, Spec=5, Feat=3, Fx=4 | **37.24 dB** / `0.9971` | **44.75 dB** / `0.9991` | **99.99 dB** / `1.0000` | **34.61 dB** / `0.9945` | **0 / 0** | **1.03 s** |
| **DataTex 128KB (Phase 15)** | **0.71 MB (-95.2%)** | 6.51 MB | Conv=10, Guard=4, Spec=5, Feat=3, Fx=4 | **39.14 dB** / `0.9981` | **44.74 dB** / `0.9991` | **99.99 dB** / `1.0000` | **36.19 dB** / `0.9961` | **0 / 0** | — |

### 目視検収所見（`comparison_sheet_phase15_gimmicks.png` を `read_file` で確認）
- **1段目 (`FULL STRESS`)**: 通常部位の VRAM を **-96.2% (`14.94 MB -> 0.56 MB`)** 削減しつつ、パステル顔の滑らかなチーク・タータンチェック衣装の格子線・髪束すべてが鮮明（60KB で `37.2 dB`、128KB で `39.1 dB`）。
- **2段目 (`STENCIL+AURA`)**: 前髪越しにシアン色の瞳が完全に透過表示されており（中央 RGB `[0.200, 0.169, 0.255]` vs `[0.196, 0.161, 0.255]`）、PSNR **`44.75 dB` / SSIM `0.9991`** と見た目上オリジナルと区別がつかない。
- **3段目 (`SPEC SHADERS`)**: Fur・Refraction・Gem・AudioLink・Dissolve・Glitter の 6 演出＋FakeShadow / TwoPass は **`99.99 dB` / SSIM `1.0000`** で 1 ピクセルの劣化もなく完全無傷。
- **4段目 (`FX+GIMMICKS`)**: 単独パーティクル、**通常衣装とマテリアル共有するチェック柄パーティクル**、トレイルリボン、シアンラインリング、UV Scroll 紋章、Normal2nd/Emission2nd/MatCap2nd 球体、持ち物ワンド、Animator スワップ布のすべてが破綻なく描画されている。

---

## 5. パステル顔アトラス分類改善（`Chocolat_kaihen` 改善前後 3D 実測＆目視比較）

Phase 14 の `Chocolat_kaihen` 目視検収で見つかった「パステル色白肌＋細かい目・まつ毛アイランドを含む顔アトラス（`Skin=26%, HF=0.73`）が `AVQ` 側へ振り分けられ、頬チークに薄い黄緑〜黄味系の BC1 色ムラが出る」課題を、`HybridMaterialClassifier` の画像統計量判定（ファイル名非依存の低彩度・高輝度・滑らかパステル領域率 `SmoothPastelGradientFraction` + `SmoothVisibleTileFraction` の追加）で改善した。

- **ローカル比較シート（第三者アセット保護のため git 外）**: `F:\earn-bot\unity-review\ClipGuardMA-Review\Benchmarks\chocolat_kaihen_phase15_pastel_fix.png`
- **検証環境**: `Chocolat_kaihen.prefab`（実 Modular Avatar `1.18.7` + 実 Avatar Optimizer `1.9.22` + Unity Material Variant + Main2nd/3rd）

| 条件 | `Chocolat_Face_kaihen` ルーティング | VRAM | Face UV ブロック歪み (`R4` / `R8`) | Full Body PSNR | Face Close-up PSNR / SSIM | Cheek Zoom PSNR | Eye+Bangs PSNR | BlendShapes / 警告 |
| :--- | :--- | ---: | :---: | ---: | ---: | ---: | ---: | :---: |
| **ORIGINAL (MA+AAO)** | Original lilToon | 3.21 MB *(MA後)* | `1.228` / `1.220` | Reference | Reference | Reference | Reference | `756` / `0E 0W 0Mip 0AAO` |
| **Phase 14 BEFORE 60KB (AVQ)** | `AdaptiveVqBc1DataTex` | 1.06 MB | `1.395` / `1.390` | 42.26 dB | 30.33 dB / `0.9469` | 29.52 dB | 28.91 dB | `756` / `0E 0W 0Mip 0AAO` |
| **Phase 15 AFTER 60KB (自動)** | **`YCoCgResidualDataTex`** (`Pastel=33%`) | **1.06 MB** | **`1.259` / `1.255`** *(大幅改善)* | 42.25 dB | **30.43 dB** / **`0.9482`** | **29.74 dB** *(+0.22)* | 28.90 dB | `756` / `0E 0W 0Mip 0AAO` |
| **Phase 14 BEFORE 128KB (AVQ)** | `AdaptiveVqBc1DataTex` | 1.31 MB | `1.173` / `1.207` | 42.91 dB | 31.20 dB / `0.9638` | 30.77 dB | 30.44 dB | `756` / `0E 0W 0Mip 0AAO` |
| **Phase 15 AFTER 128KB (自動)** | **`YCoCgResidualDataTex`** (`Pastel=33%`) | **1.31 MB** | **`1.088` / `1.110`** *(大幅改善)* | 42.90 dB | **31.23 dB** / **`0.9650`** | **30.99 dB** *(+0.22)* | 30.42 dB | `756` / `0E 0W 0Mip 0AAO` |

### 目視検収所見（`chocolat_kaihen_phase15_pastel_fix.png` を `read_file` で確認）
- **2段目 (`FACE`) の頬チーク比較が極めて明確**:
  - `P14 BEFORE 60KB (AVQ)` では両目の下〜頬にかけて、BC1 ブロック量子化由来の薄い黄味・斑点状のムラが目視ではっきり確認できる（`Face UV R4 = 1.395`）。
  - `P15 AFTER 60KB (YCoCgResidual)` では **その BC1 斑点・黄味ムラが綺麗に取り除かれ、頬の桃色チークが滑らかなグラデーションへ回復** している（`Face UV R4 = 1.259`、Original の `1.228` に肉薄）。VRAM 増加は `0.00 MB`（同一 `1.06 MB`）。
  - `P15 AFTER 128KB (YCoCgResidual)` では `Face UV R4 = 1.088` と極めて滑らかで、瞳ハイライト・まつ毛のシャープさと両立し、見た目上 Original に極めて近い仕上がり。
- **正直な補足**:
  - 比較シートの 3段目 (`CHEEK ZOOM`) はカメラ高さがやや高めで下まぶた〜瞳寄りのフレーミングになったが、2段目 (`FACE`) にて両頬全体が十分な解像度で比較可能であり、改善効果を目視確認済み。
  - **他アバターへの悪影響（リグレッション）確認**: `MANUKA`（`face`/`option`/`body` -> `YCoCgRes`、`hair`/`costume` -> `AVQ`、`40.00 MB -> 0.28 MB`）、`Chocolat`（`Face` -> `YCoCgRes`、髪・衣装 -> `AVQ`）、`rurune`（`body_b` -> `YCoCgRes`、`hair`/`chain` -> `AVQ`）のすべてで一切の誤分類・劣化なし。

---

## 6. ローカル実アバター探索＆追加実アバター／特殊ギミック衣装 3D 実測検証

### 6.1 ローカル実アバター走査結果（正直な報告）
`F:\earn-bot\unity-review\` 配下の全 4 Unity プロジェクト（`TexZero-Review`・`ClipGuardMA-Review`・`BlockCraft-Review`・`PoseReel-Review`）を走査した結果：
- 収録されていたベース実アバターは **`MANUKA` / `Chocolat` / `rurune`** の 3 体（および改変版 `Chocolat_kaihen` / `Chocolat_kaihen_kisekae` / `rurune_kaihen`）であり、**これ以外の第 4 の別ベースアバターはローカル環境上に存在しなかった**。
- 一方で、`ClipGuardMA-Review` 内に Phase 14 で未検証だった **実運用 BOOTH 衣装＆特殊 lilToon ギミック構成** が多数確認できたため、以下 **8 構成**（うち 4 構成で 3D 比較レンダリング PNG 生成）を RTX 3090 Ti で徹底実測した。

### 6.2 RTX 3090 Ti 3D 実測比較結果（`extra_avatars_phase15_comparison.png`）
- **ローカル比較シート（git 外）**: `F:\earn-bot\unity-review\TexZero-Review\Benchmarks\extra_avatars_phase15_comparison.png`

| 実アバター / 衣装構成 | モード | VRAM (削減率) | 変換 / 保護内訳 | Particle 保全 | Full PSNR (SSIM) | Face / Outfit Close-up PSNR (SSIM) | 警告 (Shader/Mip/AAO) | 実測で自動保護された特殊 lilToon 要素 |
| :--- | :--- | ---: | :--- | :---: | ---: | ---: | :---: | :--- |
| **`rurune`** (`rurune.prefab`) | `ORIGINAL` | 65.64 MB | — | 114 / 114 | Reference | Reference | 0/0/0/0 | 114 個の ParticleSystem + `lilToonGem` + TwoPass/OnePass + `DistanceFade` |
| **`rurune`** | **`DTEX 60KB`** | **15.91 MB (-75.8%)** | Conv=8, Guard=1, Spec=2, Feat=1, Fx=34 | **114 / 114** | **41.72 dB** (`0.9945`) | **37.49 dB** (`0.9558`) | **0/0/0/0** | `body` (`TwoPassTransparent`), `body_option` (`OnePassTransparent`), `hair_op` (`DistanceFade`), `HeartGun` (`lilToonGem`) 他 34 Effect Mat |
| **`rurune`** | **`DTEX 128KB`** | **16.39 MB (-75.0%)** | 同上 | **114 / 114** | **41.97 dB** (`0.9952`) | **39.53 dB** (`0.9715`) | **0/0/0/0** | 同上 |
| **`rurune`** | **`DTEX 256KB`** | **16.93 MB (-74.2%)** | 同上 | **114 / 114** | **42.09 dB** (`0.9955`) | **39.75 dB** (`0.9734`) | **0/0/0/0** | 同上 |
| **`Chocolat`** (`Chocolat.prefab`) | `ORIGINAL` | 18.18 MB | — | 0 / 0 | Reference | Reference | 0/0/0/0 | Stencil + パステル顔 |
| **`Chocolat`** | **`DTEX 60KB`** | **0.44 MB (-97.6%)** | Conv=5 | 0 / 0 | **43.24 dB** (`0.9960`) | **31.87 dB** (`0.9457`) | **0/0/0/0** | `Chocolat_Face` が自動 `YCoCgResidual` ルート (`Pastel=33%`) |
| **`Chocolat`** | **`DTEX 128KB`** | **0.69 MB (-96.2%)** | Conv=5 | 0 / 0 | **43.95 dB** (`0.9970`) | **33.90 dB** (`0.9666`) | **0/0/0/0** | 同上 |
| **`Chocolat`** | **`DTEX 256KB`** | **1.03 MB (-94.3%)** | Conv=5 | 0 / 0 | **44.08 dB** (`0.9973`) | **34.65 dB** (`0.9712`) | **0/0/0/0** | 同上 |
| **`MANUKA + CitrusWhite`** (MA 実衣装) | `ORIGINAL` | 53.83 MB | — | 0 / 0 | Reference | Reference | 0/0/0/0 | 実衣装 Glitter 演出 (`white`) |
| **`MANUKA + CitrusWhite`** | **`DTEX 60KB`** | **5.50 MB (-89.8%)** | Conv=6, Guard=1, Feat=1 | 0 / 0 | **38.63 dB** (`0.9937`) | **36.23 dB** (`0.9810`) | **0/0/0/0** | `white` (`Hidden/lilToonTransparentOutline`) の **`Glitter`** を自動保護 |
| **`MANUKA + CitrusWhite`** | **`DTEX 128KB`** | **5.88 MB (-89.1%)** | Conv=6, Guard=1, Feat=1 | 0 / 0 | **39.44 dB** (`0.9951`) | **37.64 dB** (`0.9874`) | **0/0/0/0** | 同上 |
| **`MANUKA + CitrusWhite`** | **`DTEX 256KB`** | **6.30 MB (-88.3%)** | Conv=6, Guard=1, Feat=1 | 0 / 0 | **39.79 dB** (`0.9956`) | **38.38 dB** (`0.9889`) | **0/0/0/0** | 同上 |
| **`Chocolat + Apatite`** (MA 実衣装) | `ORIGINAL` | 48.56 MB | — | 0 / 0 | Reference | Reference | 0/0/0/0 | 実衣装 Normal2nd (`_UseBump2ndMap`) + Dissolve |
| **`Chocolat + Apatite`** | **`DTEX 60KB`** | **6.47 MB (-86.7%)** | Conv=9, Guard=1, Feat=1 | 0 / 0 | **38.15 dB** (`0.9937`) | **33.98 dB** (`0.9801`) | **0/0/0/0** | `Mat_UV1_Shirts_A` の **`Dissolve`** を自動保護、他 9 部位変換 |
| **`Chocolat + Apatite`** | **`DTEX 128KB`** | **6.92 MB (-85.7%)** | Conv=9, Guard=1, Feat=1 | 0 / 0 | **38.34 dB** (`0.9945`) | **34.60 dB** (`0.9866`) | **0/0/0/0** | 同上 |
| **`Chocolat + Apatite`** | **`DTEX 256KB`** | **7.36 MB (-84.8%)** | Conv=9, Guard=1, Feat=1 | 0 / 0 | **38.37 dB** (`0.9946`) | **34.83 dB** (`0.9876`) | **0/0/0/0** | 同上 |

### 6.3 追加 E2E 監査（非ビジュアル 4 構成 — `DTEX 60KB`）

| 構成 | VRAM (削減率) | 変換 / 保護 | Particle 保全 | 警告 | 確認事項 |
| :--- | ---: | :--- | :---: | :---: | :--- |
| **`MANUKA_lilToon`** (回帰検証) | **40.00 -> 0.28 MB (-99.3%)** | Conv=5, Guard=0 | 0 / 0 | 0/0/0/0 | Phase 14 と完全同一ルーティング（劣化ゼロ） |
| **`rurune_kaihen`** | **65.64 -> 15.91 MB (-75.8%)** | Conv=8, Guard=1, Spec=2, Feat=1, Fx=34 | **114 / 114** | 0/0/0/0 | 全 114 Particle・TwoPass・OnePass・`DistanceFade` 完全保護 |
| **`rurune + SugaryMilk`** (MA 実衣装) | **70.65 -> 20.92 MB (-70.4%)** | Conv=9, Guard=2, Spec=2, Feat=2, Fx=36 | **118 / 118** | 0/0/0/0 | 全 118 Particle + `plaid_pink` の **`Glitter`** + `hair_op` の `DistanceFade` 自動保護 |
| **`Chocolat_kaihen_kisekae`** | **3.21 -> 1.04 MB (-67.5%)** | Conv=5, Guard=0 | 0 / 0 | 0/0/0/0 | `Chocolat_Face_kaihen` が `YCoCgResidualDataTex` へ自動ルート |

### 目視検収所見（`extra_avatars_phase15_comparison.png` を `read_file` で確認）
- **`RURUNE`（1〜2段目）**: 114 個のパーティクルと TwoPass 肌・OnePass オプション・DistanceFade 髪オプションを無傷のまま VRAM `-75.8%`。極白パステル顔と繊細なピンクチーク・金色の瞳・半透明前髪が `DTEX 128KB / 256KB` で Original と見分けがつかないレベル（`39.5–39.8 dB`）。
- **`CHOCOLAT`（3〜4段目）**: VRAM **`-97.6%` (`18.18 MB -> 0.44 MB`)** にもかかわらず、Phase 15 のパステル顔分類改善により頬のチークが滑らかに再現され、BC1 色ムラなし（`43.2–44.1 dB` Full）。
- **`MANUKA + CitrusWhite`（5〜6段目）**: `Glitter` 有効な透過ドレス部位が自動保護されつつ、全体の VRAM を **`-89.8%` (`53.83 -> 5.50 MB`)** 削減。白ワンピースのフリル・リボン・ポケット装飾も `36.2–38.4 dB` と極めて鮮明。
- **`Chocolat + Apatite`（7〜8段目）**: `Dissolve` 有効なシャツ部位を自動保護しつつ、黒革ジャケット・銀スタッズ・赤リボン・ベルト・プリーツスカートが VRAM **`-86.7%` (`48.56 -> 6.47 MB`)** で破綻なく再現。
- **正直な補足**: `rurune` で `15.91 MB` が残るのは、意図通り自動保護した 34 個の Particle テクスチャおよび TwoPass 透過肌 (`body`)・OnePass (`body_option`)・カスタム `water_shader`/`butterfly` の VRAM であり、通常 lilToon 8 マテリアル分（約 `49.7 MB`）は DataTex へ正常に大幅圧縮されている。

---

## 7. 不変条件・クリーンアップ確認

- **C# シングルスレッド維持**: `Parallel.For` / `Task.Run` 追加ゼロ（100% 決定論的）。
- **Unity / NDMF 不変条件**: `SetVectorArray`/`SetFloatArray` ゼロ、NDMF ビルド中の動的 `.shader` 生成ゼロ、全固定 12 シェーダー 0 error / 0 warning、Warm FXC `1.03 s`（悪化なし）。
- **第三者アセット保護＆参照プロジェクト復元**: 第三者アセットはリポジトリへ一切混入せず、`TexZero-Review`・`ClipGuardMA-Review` の `Packages/manifest.json` / `Packages/packages-lock.json` を SHA-256 バイト一致で元状態へ完全復元済み。
