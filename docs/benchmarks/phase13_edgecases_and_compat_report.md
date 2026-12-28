# TexZero NDMF Phase 13: 別アバター・実運用エッジケース検証＆互換性・安全性強化レポート

- **実施環境**: Windows / Unity `2022.3.22f1` / GPU `NVIDIA GeForce RTX 3090 Ti` / Linear ColorSpace
- **ベースコミット**: `main` (`d0ce8ea`) → ブランチ `feat-texzero-phase13`
- **パッケージ環境実測**:
  - `F:\earn-bot\unity-review\TexZero-Review` (`Packages/vpm-manifest.json`):
    - `com.vrchat.avatars` `3.10.6` / `nadena.dev.ndmf` `1.14.8` / `jp.lilxyzw.liltoon` `2.4.1`
    - **MA / AAO は未導入**（EditMode テストでは実 NDMF フェーズ＋擬似 MA/AAO プラグインで検証）
  - `F:\earn-bot\unity-review\ClipGuardMA-Review` (`Packages/vpm-manifest.json`):
    - `com.vrchat.avatars` `3.10.6` / `nadena.dev.ndmf` `1.14.8` / `jp.lilxyzw.liltoon` `2.4.1`
    - **実 Modular Avatar (`nadena.dev.modular-avatar` `1.18.7`)** 導入済
    - **実 Avatar Optimizer (`com.anatawa12.avatar-optimizer` `1.9.22`)** 導入済
    - 実サードパーティ別アバター（`Chocolat` / `rurune` / `Chocolat_kaihen`）存在確認済（※読み取り専用でローカル実機検証のみ実施、`vrc-texzero-ndmf` リポジトリへは一切コピー・コミットしていない）

---

## 1. エグゼクティブサマリー（発見＆根治した実運用バグ 4 件）

Phase 13 の実運用エッジケース監査および 4 体の実アバター（`MANUKA(+Option)` / `Chocolat` / `rurune` / `Chocolat_kaihen`）での RTX 3090 Ti 3D 実機検証により、以下の **4 件の実運用クラッシュ／品質破綻バグ** を特定・根治した。

| # | 発見した実運用バグ | 根本原因 | 修正内容 | 実測効果 |
|---|---|---|---|---|
| 1 | **Phase 12 検出課題: `Manuka_option` の事前ベイク不一致フォールバック** | `TexZeroTextureReader._sessionReadCache` のキーに `(DesiredWidth, DesiredHeight)` が含まれず、`Manuka_face.png` 共有時に GPU `Graphics.Blit(256)` と CPU `ResizeBilinear(256)` で ±1 LSB 差異が発生し、コンテンツハッシュが不一致になった。さらに PreBake / NDMF / Preview の収集ロジックが分散していた。 | セッションキャッシュキーを `(TextureId, LinearRead, IsNormalMap, DesiredWidth, DesiredHeight)` に統一し、`TexZeroMaterialConverter.CollectAvatarMaterials` で全経路の収集（非アクティブ GO 含む）・2-Pass（計画→適用）分離を統一。 | MANUKA (+Option) で `Manuka_option_TexZero -> YCoCgResidual1024 (fallback=False)` を達成。全 4 アバター × 全モードで **意図しないフォールバック 0 件**。 |
| 2 | **FX Guard の UV0 上書き判定とアニメ保護ポリシーの不整合** | `TexZeroGuardPolicy.CanSafelyOverwriteUv0` が旧来の `CanStripFeatureToggle` のみを参照しており、`_EmissionStrength` や `_AlphaMaskScaleOffset` がアニメされているケースで `CanStripOrFoldEmission` / `CanStripOrFoldAlphaMask` と判定がズレていた。 | `CanSafelyOverwriteUv0` を `CanStripOrFoldEmission` / `CanStripOrFoldAlphaMask` / `CanBakeSecondarySlot` と完全整合させ、さらに MA `MergeAnimator` の `Relative` パス、`PPtrCurve` のマテリアル＆テクスチャ差し替え検知を強化。 | FX Guard EditMode テストおよび Core テスト全項目 PASS。 |
| 3 | **Unity 2022+ Material Variant のシェーダー切替失敗（白飛び破綻）** | `Chocolat_kaihen` 等の改変アバターで多用される Unity 2022 Material Variant（`mat.isVariant == true`）に対し `new Material(srcMat)` 後に `mat.shader = targetShader` を呼ぶと、Unity が `"Trying to set shader on a Material Variant."` で拒否し、`_MainTex = null` だけが適用されて真っ白破綻（`23.68 dB`）していた。また単純な `mat.parent = null` は親から継承した未上書きプロパティ（例 `_ShadowBorder = 0.48`）をシェーダー既定値 `0.5` にリセットしてしまう。 | `TexZeroShaderResolver.FlattenMaterialVariantInPlace` を実装：`mat.parent = null` の**直前**に全シェーダープロパティ（Float/Range/Int/Color/Vector/Texture+ST）・キーワード・RenderQueue・RenderType タグをスナップショットし、親解除後に全実効値を書き戻す完全フラット化を導入。 | `Chocolat_kaihen` の Material Variant エラー **0 件**、親継承プロパティ保全テスト PASS、`AUTOHYBRID` が `23.68 dB -> 40.92 dB` へ復旧。 |
| 4 | **lilToon `Main2nd` / `Main3rd` 欠落＆UV3 `TEXCOORD3` 未要求＆AAO MipStreaming 警告** | Baked シェーダーおよび固定 6 シェーダー（`TexZero_lilToon*.shader`）が lilToon の `_UseMain2ndTex` / `_Main2ndTex` / `_UseMain3rdTex` / `_Main3rdTex` プロパティおよび `LIL_FEATURE_MAIN2ND` / `LIL_FEATURE_MAIN3RD` を宣言しておらず、改変アバターの 2nd/3rd レイヤー（髪グラデーション・瞳色変え等）が欠落していた。さらに UV3 リパック時に `LIL_REQUIRE_APP_TEXCOORD3` が未定義、動的縮小 `Texture2D` に `m_StreamingMipmaps` が未設定だった。 | `PackedPaletteEncoder`・`TexZeroBakedShaderGenerator`・`TexZeroMaterialConverter`・固定 6 シェーダーすべてに `Main2nd` / `Main3rd` を追加（Baked は使用時のみ最小フラグで有効化）、UV3 リパック時は `#define LIL_REQUIRE_APP_TEXCOORD3` を出力、生成テクスチャへ `m_StreamingMipmaps = true` を設定。 | `Chocolat_kaihen` `T2D 512 CRISP` が **`33.57 dB -> 47.31 dB` (+13.74 dB)** へ劇的改善。AAO MipStreaming 警告 **0 件**、全固定＆Baked シェーダー **0 error / 0 warning**。 |

---

## 2. エッジケース＆互換性 検証マトリクス（全項目 PASS）

| カテゴリ | 検証項目 | 結果 | 検証テスト / 実機証跡 | 実測結果 |
|---|---|---|---|---|
| **1. 補助マテリアル / 非アクティブ GO** | `Manuka_option` 事前ベイク一致・0 フォールバック | **PASS** | `Phase13_InactiveGameObject_SharedMaterial_OutOfRangeUv_NonSquare_AndNonLilToon_AreHandledSafely` + MANUKA 3D E2E | `Manuka_option_TexZero -> YCoCgResidual1024 (fallback=False)`, `UvRepack(UV0) avg=3.33x max=4.51x`。MANUKA 全体で `0.00 MB`, `FallbackMaterials=0`。 |
| **1. 補助マテリアル / 非アクティブ GO** | 非アクティブ GO (`SetActive(false)`) の収集・PreBake・NDMF 変換 | **PASS** | EditMode `Phase13_InactiveGameObject_SharedMaterial_...` | `GetComponentsInChildren<Renderer>(true)` で非アクティブ配下も漏れなく PreBake & 変換完了。 |
| **1. 共有マテリアル / メッシュ安全性** | 同一マテリアル共有する複数 Renderer / 同一 Mesh 共有時の独立性 | **PASS** | EditMode `Phase13_InactiveGameObject_SharedMaterial_...` | `rendererMeshClones` による Renderer 単位メッシュ分離＋共有マテリアル UV 統合により、片方メッシュ基準で他方 UV を破壊しないことを確認。 |
| **1. 非標準 UV / テクスチャ** | UV 範囲外 (`u < 0`, `u > 1`, `v > 1`) タイリング | **PASS** | EditMode `Phase13_InactiveGameObject_SharedMaterial_...` | 例外ゼロ・UV Repack 自動安全回避（UV0 破壊なし）。 |
| **1. 非標準 UV / テクスチャ** | `_MainTex_ST` が `(1,1,0,0)` 以外 | **PASS** | EditMode `Phase13_InactiveGameObject_SharedMaterial_...` | `VertexColorBake` を自動回避し、ST スケール・オフセットを保全して例外ゼロで変換。 |
| **1. 非標準 UV / テクスチャ** | 非正方形テクスチャ (`512×256` 等) | **PASS** | EditMode `Phase13_InactiveGameObject_SharedMaterial_...` | 正常エンコード・`0 error / 0 warning` で変換完了。 |
| **1. 非標準 UV / テクスチャ** | Read/Write Disabled (`isReadable == false`) テクスチャ | **PASS** | EditMode `Phase13_ReadWriteDisabledTexture_ConvertsSafelyWithoutException` | `RenderTexture` 経由の非破壊 GPU Blit 読み取りで例外ゼロ・正常変換。 |
| **1. 非 lilToon 混在** | `Standard` / `VRChat/Mobile/*` / 第三者シェーダー混在 | **PASS** | EditMode + `rurune` 実機（35 非 lilToon マテリアル混在） | 非 lilToon マテリアルを 100% 無傷スキップ・`SkippedNonLilToonCount=35` としてログ明記。 |
| **1. Unity 2022 Material Variant & Main2nd/3rd** | Material Variant フラット化（親継承プロパティ保全）＋ `Main2nd`/`Main3rd` 保全 | **PASS** | Core `Phase13_BakedShaderGenerator_EmitsMain2ndMain3rdAndTexcoord3_OnlyWhenNeeded` + EditMode `Phase13_UnityMaterialVariant_...` + `Chocolat_kaihen` 実機 | `isVariant == false` へフラット化しつつ親継承 `_ShadowBorder=0.48` を完全保全、`Main2nd`/`Main3rd` 描画一致、エラー 0 件。 |
| **2. MA / AAO 共存** | NDMF 実行順序 (`AfterPlugin("nadena.dev.modular-avatar")` / `BeforePlugin("com.anatawa12.avatar-optimizer")`) | **PASS** | EditMode `Phase13_ModularAvatar_And_Aao_Coexistence_Ordering_BlendShapes_AndUvProtection` + `ClipGuardMA-Review` 実 MA 1.18.7 / 実 AAO 1.9.22 | 実ログ確認: `Purge ModularAvatar components -> TexZero Texture-to-Shader Optimization -> Initial Step for Avatar Optimizer -> T&O`。BlendShape 100% 保全（MANUKA 578, Chocolat 756, rurune 731, Chocolat_kaihen 756）。 |
| **2. AAO UV 依存保護** | `RemoveMeshByMask` / `RemoveMeshByUVTile` 共存時の UV0 保護 | **PASS** | EditMode `Phase13_ModularAvatar_And_Aao_Coexistence_...` | リフレクション検知により UV0 上書きを自動回避し UV3 フォールバック（`LIL_REQUIRE_APP_TEXCOORD3` 自動付与）。 |
| **3. FX Animator Guard** | 全 Layer・再帰サブステートマシン・ネスト 1D/2D/Direct BlendTree 走査 | **PASS** | EditMode `Phase13_FxAnimatorGuard_RecursiveSubStateMachine_NestedBlendTree_MaterialSwap_AndStProtection` | 深いサブステートマシン＋ネスト BlendTree 内の全クリップを漏れなく走査。 |
| **3. FX Animator Guard** | `VRCAvatarDescriptor` 全 PlayableLayers（`FX`/`Gesture`/`Action`/`Additive`）検査 | **PASS** | EditMode `Phase13_FxAnimatorGuard_ScansAllVrcPlayableLayers_FxGestureActionAdditive` | 4 レイヤーすべてのアニメ対象マテリアルおよび差し替え先マテリアルを検知。 |
| **3. FX Animator Guard** | `PPtrCurve` マテリアル差し替え・テクスチャ差し替え保護 | **PASS** | Core + EditMode `Phase13_FxAnimatorGuard_...` | 差し替え元・差し替え先の双方を保護対象化（`HasMaterialSwap` / `HasMainTexTextureSwap`）。 |
| **3. FX Animator Guard** | `material._MainTex_ST` アニメ時の UV0 Repack 自動無効化 | **PASS** | Core + EditMode `Phase13_FxAnimatorGuard_...` | `_MainTex_ST` 検知時に UV0 上書きを確実に無効化し UV 破壊を防止。 |
| **3. FX Animator Guard** | `_Color`/`_EmissionColor`/`_EmissionStrength`/`_Cutoff`/`_OutlineColor`/`_OutlineWidth`/`_AlphaMaskScaleOffset` アニメ保護 | **PASS** | Core + EditMode `Phase13_FxAnimatorGuard_...` | シェーダー定数畳み込み・機能ストリップを自動抑制し、ランタイムアニメーションが効き続けることを保証。 |
| **3. FX Animator Guard** | MA `MergeAnimator` (`Relative` / `Absolute` パス) 経由の FX クリップ検査 | **PASS** | EditMode `Phase13_ModularAvatar_And_Aao_Coexistence_...` + `TexZeroAnimationGuard` | MA が `Transforming` でマージした後の FX コントローラおよび未マージ状態（PreBake 時）の相対パス解決の双方に対応。 |
| **4. Quest / Android 安全動作** | `SkipOnMobile`（既定値）での完全スキップ | **PASS** | Core + EditMode `Phase13_QuestAndroid_MobileBuildPolicy_SkipAndDownscaleOnly_WorkSafely` + MANUKA 実機 | Android ビルド時に PC 専用変換を 100% スキップ。元シェーダー・テクスチャ完全無傷（`40.00 -> 40.00 MB`, `Converted=0`）。 |
| **4. Quest / Android 安全動作** | `DownscaleTexturesOnlyOnMobile` でのシェーダー無改変＋VRAM 削減 | **PASS** | Core + EditMode + MANUKA 実機（512px 指定） | 元シェーダー 100% 維持のまま VRAM **`40.00 MB -> 3.67 MB (-90.8%)`**、`Full 46.12 dB / SSIM 0.9986`、`0 error / 0 warning`。 |

---

## 3. 実 MA 1.18.7 & 実 AAO 1.9.22 共存実測（`ClipGuardMA-Review`）

`ClipGuardMA-Review`（`nadena.dev.modular-avatar` `1.18.7` + `com.anatawa12.avatar-optimizer` `1.9.22` 導入済）にて `Chocolat_kaihen.prefab` に対してフル NDMF ビルドを実行し、実際のパス実行ログを確認した：

```text
Processed pass Purge ModularAvatar components in 0 ms
Processed pass Rebind humanoid avatar (again) in 0 ms
Processed pass Close extensions in 0 ms
...
Processed pass TexZero Texture-to-Shader Optimization in 481 ms
...
Processed pass Initial Step for Avatar Optimizer in 35 ms
Processed pass T&O: Load Configuration in 0 ms
Processed pass T&O: Remove Unused Material Properties in 0 ms
Processed pass T&O: Remove Unused Material Textures in 0 ms
...
Processed pass CheckMipStreamingPass in 10 ms
```

- **MA → TexZero → AAO** の厳格な順序が実環境で成立。
- AAO の `Remove Unused Material Properties` / `Remove Unused Material Textures` 実行後も TexZero 出力シェーダーおよびプロパティが誤削除されず、正常描画・**BlendShape 756/756 完全保全**・**0 error / 0 warning**・**MipStreaming 警告 0 件**を実証。

---

## 4. RTX 3090 Ti 3D 実機ベンチマーク結果（4 アバター実測）

ローカル比較画像（リポジトリ外・第三者アセット保護遵守）：
- `F:\earn-bot\unity-review\TexZero-Review\Benchmarks\manuka_phase13_edgecases.png`
- `F:\earn-bot\unity-review\TexZero-Review\Benchmarks\other_avatar_phase13_comparison.png`

### 4.1 MANUKA（`Manuka_option` 全有効化＋Quest モバイル検証）

| モード | Texture VRAM | 削減率 | テクスチャ数 | 変換 / FB / NonLilスキップ | BlendShape | UV4 | Full PSNR / SSIM | Face PSNR / SSIM | Eye PSNR / SSIM | Err / Warn |
|---|---:|---:|---:|---|---:|---:|---|---|---|---:|
| `ORIGINAL` | 40.00 MB | — | 11 | 0 / 0 / 0 | 578 | 0 | REF | REF | REF | 0 / 0 |
| `AUTOHYBRID 0MB` | **0.00 MB** | **-100.0%** | **0** | 5 / **0** / 0 | **578** | **0** | **40.13 dB** / 0.9932 | 30.42 dB / 0.9061 | 27.75 dB / 0.8648 | **0 / 0** |
| `HYB FACE512` | **0.58 MB** | **-98.5%** | **4** | 5 / **0** / 0 | **578** | **0** | **40.51 dB** / 0.9935 | 30.57 dB / 0.9077 | 27.75 dB / 0.8652 | **0 / 0** |
| `T2D 512 CRISP` | 20.33 MB | -49.2% | 12 | 5 / **0** / 0 | **578** | **0** | **46.07 dB** / 0.9986 | 30.20 dB / 0.9186 | 27.37 dB / 0.8603 | **0 / 0** |
| `QUEST SKIP` (Android) | 40.00 MB | 0.0% | 11 | 0 / 0 / 0 | **578** | **0** | 元シェーダー完全維持 | 元シェーダー完全維持 | 元シェーダー完全維持 | **0 / 0** |
| `QUEST DOWN 512` (Android) | **3.67 MB** | **-90.8%** | 11 | 5(縮小のみ) / 0 / 0 | **578** | **0** | **46.12 dB** / 0.9986 | 29.78 dB / 0.9080 | 26.66 dB / 0.8495 | **0 / 0** |

> [!NOTE]
> `Manuka_option_TexZero` は `AutoHybridZeroTex` / `HybridFaceTex2D` の双方で `YCoCgResidual1024 (fallback=False)` へ完全ヒット（Phase 12 のフォールバック課題を完全根治）。

### 4.2 別アバター 3 体実機検証（`Chocolat` / `rurune` / `Chocolat_kaihen` [実 MA+AAO+MaterialVariant+Main2nd/3rd]）

| アバター | モード | Texture VRAM | 削減率 | 変換 / FB / NonLilスキップ | BlendShape | Full PSNR / SSIM | Face PSNR / SSIM | Eye PSNR / SSIM | Err / Warn |
|---|---|---:|---:|---|---:|---|---|---|---:|
| **Chocolat** | `ORIGINAL` | 18.18 MB (17t) | — | 0 / 0 / 0 | 756 | REF | REF | REF | 0 / 0 |
| **Chocolat** | `AUTOHYBRID 0MB` | **0.17 MB** (1t) | **-99.1%** | 5 / **0** / 0 | **756** | **41.69 dB** / 0.9944 | 31.73 dB / 0.9355 | 31.57 dB / 0.9398 | **0 / 0** |
| **Chocolat** | `HYB FACE512` | **0.63 MB** (4t) | **-96.5%** | 5 / **0** / 0 | **756** | **42.75 dB** / 0.9948 | 32.33 dB / 0.9399 | 31.61 dB / 0.9399 | **0 / 0** |
| **Chocolat** | `T2D 512 CRISP` | 3.52 MB (17t) | -80.6% | 5 / **0** / 0 | **756** | **49.90 dB** / 0.9994 | 33.58 dB / 0.9516 | 31.96 dB / 0.9271 | **0 / 0** |
| **rurune** | `ORIGINAL` | 65.64 MB (62t) | — | 0 / 0 / 0 | 731 | REF | REF | REF | 0 / 0 |
| **rurune** | `AUTOHYBRID 0MB` | **7.78 MB** (43t) | **-88.1%** | 10 / **0** / **35** | **731** | **40.20 dB** / 0.9921 | 36.56 dB / 0.9468 | 36.05 dB / 0.9553 | **0 / 0** |
| **rurune** | `HYB FACE512` | **8.12 MB** (44t) | **-87.6%** | 10 / **0** / **35** | **731** | **40.21 dB** / 0.9921 | 36.56 dB / 0.9468 | 36.05 dB / 0.9553 | **0 / 0** |
| **rurune** | `T2D 512 CRISP` | 41.97 MB (64t) | -36.1% | 10 / **0** / **35** | **731** | **47.35 dB** / 0.9983 | 36.18 dB / 0.9514 | 38.59 dB / 0.9667 | **0 / 0** |
| **Chocolat_kaihen** | `ORIGINAL` | 16.14 MB (26t) | — | 0 / 0 / 0 | 756 | REF | REF | REF | 0 / 0 |
| **Chocolat_kaihen** | `AUTOHYBRID 0MB` | **0.79 MB** (10t) | **-95.1%** | 5 / **0** / 0 | **756** | **40.92 dB** / 0.9946 | 30.22 dB / 0.9325 | 29.30 dB / 0.9373 | **0 / 0** |
| **Chocolat_kaihen** | `HYB FACE512` | **1.25 MB** (13t) | **-92.3%** | 5 / **0** / 0 | **756** | **41.60 dB** / 0.9950 | 30.60 dB / 0.9351 | 29.25 dB / 0.9364 | **0 / 0** |
| **Chocolat_kaihen** | `T2D 512 CRISP` | 4.14 MB (26t) | -74.4% | 5 / **0** / 0 | **756** | **47.31 dB** / 0.9992 | 29.94 dB / 0.9395 | 27.01 dB / 0.9021 | **0 / 0** |

> [!NOTE]
> `rurune` の残余 7.78 MB（43t）の大部分は非 lilToon シェーダー（35 マテリアル、安全スキップ済）および未ベイク補助スロットによるもの。`Chocolat_kaihen` の残余 0.79 MB（10t）は改変用 `Main2nd` / `Main3rd` デカールテクスチャを忠実再現のために保全した結果。

### 4.3 目視検収所見（`read_file` による高解像度 PNG 確認）

- **`manuka_phase13_edgecases.png`**:
  - 全身・顔アップ・瞳/オプション小物拡大の 3 段すべてで `ORIG 40MB` と一致。`Manuka_option` の花飾り・前髪メッシュ・リボン・瞳ハイライトに色ズレ・シーム破綻・白飛び・ピンクエラーなし。
  - 瞳/前髪クローズアップでは、`AUTOHYBRID 0MB` / `HYB FACE512` がエッジ輪郭をくっきり保ち、`QUEST DOWN512` は 512px 縮小相応のわずかなバイリニア軟化はあるものの全身 46.1 dB で破綻ゼロ。
- **`other_avatar_phase13_comparison.png`**:
  - **`Chocolat`**: 暗紫色の髪・黄金色の瞳・ヘアピン・プリーツスカートとも 3 モードすべてで原画と視覚的一致（`AUTOHYBRID` 0.17 MB / 41.7 dB、`HYB FACE512` 0.63 MB / 42.8 dB、`T2D 512 CRISP` 3.52 MB / 49.9 dB）。
  - **`rurune`**: 銀髪・金瞳・黒コート・ティール色ネクタイ・チェーン小物とも破綻なし。35 個の非 lilToon マテリアルが一切破壊されずそのまま共存。
  - **`Chocolat_kaihen`**: 修正前は Material Variant 拒否により全身真っ白（`23.68 dB`）、かつ固定シェーダーの `Main2nd`/`Main3rd` 欠落により `T2D 512 CRISP` の瞳・髪グラデーションが変色（`33.57 dB`）していたが、修正後は **全 3 モードすべてで淡ピンク髪・ローズピンク瞳・白ピンク衣装が原画と完全一致**（`40.92 dB` / `41.60 dB` / `47.31 dB`）。

---

## 5. 自動テスト＆不変条件チェック結果

- **Core ユニットテスト (`dotnet test tests/TexZero.Core.Tests/TexZero.Core.Tests.csproj`)**:
  - **52 / 52 PASS**（既存 47 件 + Phase 13 新規 5 件、失敗 0、スキップ 0）
- **Unity `2022.3.22f1` EditMode テスト (`KitWorks.TexZero.Editor.Tests`)**:
  - **35 / 35 PASS**（既存 27 件 + Phase 13 新規 8 件、失敗 0、スキップ 0）
  - 固定 6 シェーダー (`TexZero_lilToon*.shader`) および動的 Baked シェーダーすべて **0 error / 0 warning** を自動検証済。
- **不変条件確認**:
  - C# シングルスレッド決定論維持（`Parallel.For` / `Task.Run` 使用箇所 **0 件**）。
  - `SetVectorArray` / `SetFloatArray` 使用 **0 件**、NDMF ビルド中の動的 `.shader` 生成 **0 件**。
  - `vrc-texzero-ndmf` リポジトリ内に第三者アセット混入 **0 件**。
  - `F:\earn-bot\unity-review\TexZero-Review\Packages\manifest.json` および `ClipGuardMA-Review` の `manifest.json` / `packages-lock.json` をすべて元の状態へ復元済。
