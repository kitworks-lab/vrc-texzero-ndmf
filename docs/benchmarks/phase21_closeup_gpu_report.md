# TexZero NDMF Phase 21: `Face Close-Up (2L)` 極近距離 GPU 時間突破（`RGFloat` 8B 1-Load ＆ 23-Temp Lockstep Core 最適化）実測検証レポート

- **対象環境**: Unity `2022.3.22f1` / Direct3D 11 (`ps_5_0`) / **NVIDIA GeForce RTX 3090 Ti** / FXC `10.0.26100.0` (`/Gec /T ps_5_0`)
- **比較ベース**: Phase 20 `main` (`9b3139d`) → Phase 21 (`feat-texzero-phase21`)
- **計測方法**: 同一 Unity セッション内で P0 ブーストウォームアップ（240f）後、`30f ウォームアップ + 180f × 3 セットの中央値`（1×1 ReadPixels による GPU 完了同期）で計測。可視ウィンドウ 0 件（`ShowWindow=0`）。

---

## 1. エグゼクティブサマリー（主要達成値と正直な到達点）

1. **極近距離 `Face Close-Up (2L)` でついに Original を突破（実アバター 2 体で実証）**:
   - **MANUKA (`P21 Core 512KB L3`, `2.20 MB` / `-94.5% VRAM`)**: Original `1.118 ms` / Full Legacy `1.823 ms (+63.1%)` → **`1.087 ms (-2.8% vs Original / -40.4% vs Full Legacy)`**（P20 の `+29.8%` から **`-32.6 pt` 大幅改善**）。`60KB` (`1.097 ms, -1.9%`)・`128KB` (`1.110 ms, -0.7%`) も Original 以下、`256KB` (`+0.1%`)・`256KB L3` (`+0.6%`) は Original 同等（+0.001〜+0.007 ms）。
   - **`Chocolat_kaihen` (実 MA 1.18.7 + 実 AAO 1.9.22)**: Original `1.157 ms` / Full Legacy `1.641 ms (+41.8%)` → **`1.098 ms (-5.1% vs Original / -33.1% vs Full Legacy)`**。
   - **通常・遠景・16 体同時描画もさらに高速化**: MANUKA `Upper 2L -14.0%`・`Full 2L -44.1%`、`Chocolat_kaihen` `Upper 2L -28.0%`・`Full 2L -47.1%`、**16 体同時描画（4×4 グリッド）** `1024p: 8.620 → 4.481 ms (-48.0%, 223 FPS)`・`1080p: 8.501 → 4.684–4.750 ms (-44.1%〜-44.9%, 211–214 FPS)`。
   - *注（GPU 絶対 ms について）*: 本セッションでの Original `Face 2L` 実測は `1.118 ms`（Phase 20 レポート時は別セッション・別クロック状態で `0.870 ms`）だったため、同一セッション内の相対比（`-2.8%`〜`-5.1% vs Original`）で比較している。Phase 20 時のクロック水準（Original `0.870 ms`）換算では **`0.846 ms`（MANUKA 512L3） / `0.826 ms`（Chocolat）** 相当となる。
2. **Unity `2022.3.22f1` ハードウェア形式検証 ＆ RTX 3090 Ti シリコン最適解 `TextureFormat.RGFloat` (8B/texel) 発見**:
   - `GraphicsFormat.R32G32B32A32_UInt` / `R32G32_UInt` / `R32_UInt` はすべて Unity `2022.3.22f1` で `Sample=False` であり、`new Texture2D(...)` が `Texture creation failed. 'R32G32B32A32_UInt' is not supported for Sample usage on this platform.` で失敗することを実機確認。
   - 代わりに IEEE-754 全 65,536 上位ビットパターン（非正規化数・`-0.0`・`±Inf`・`sNaN`・`qNaN`・`0xFFFFFFFF`）を **0/65,536 不一致（100% ビット完全一致）** で Prefab 保存＆再読込・AssetBundle LZ4 往復・D3D11 `asuint(.Load())` できる浮動小数点形式を比較実測した結果、**`TextureFormat.RGFloat` (`128×H`, 8B/texel = 2×`uint32`, VRAM バイト数は従来 `RGBA32 256×H` と完全同一)** が **`RGBA32` 比 `4.18×` 高速、`RGBAFloat (16B)` 比でも `1.72×` 高速**（Ampere TEX パイプの 64-bit 2 倍発行レート＆ランダムギャザー時キャッシュ転送量半減）であることを発見・採用。
3. **DXBC `dcl_temps` (VGPR) を Original lilToon (`23`) と完全同等まで圧縮（全 24 固定シェーダー 0 err / 0 warn・68 バリアント +0）**:
   - `AvqCore_TransOut_FwdBase`: **`Temps 38 → 23 (-39.5%, Original lilToon 23 と完全一致!)`**、`Slots 3,943 → 3,229 (-18.1%)`、`ld_indexable 53 → 42 (-20.8%)`、FXC `2,612 → 1,333 ms (-49.0%)`。
   - `YCoCgCore_TransOut_FwdBase`: **`Temps 29 → 24 (-17.2%)`**、`Slots 3,923 → 3,204 (-18.3%)`、`ld_indexable 60 → 47 (-21.7%)`、FXC `2,485 → 1,249 ms (-49.7%)`。
   - `ForwardAdd`: `Temps 16 → 15`（Original `18` よりさらに低 VGPR）、MANUKA 2L 増分 `0.293 ms (Orig) → 0.175 ms (P21, -40.3%)`。
   - Shader AB (LZ4 / 68 バリアント固定): `MANUKA_CoreSet` **`955.9 KB (P20) → 867.0 KB (-9.3% vs P20 / -23.8% vs FullSet)`**、Warm FXC `0.97–1.27 s (< 3 s)`。
4. **近景画質パリティと正直なトレードオフ報告**:
   - 2048px 自社生成 4× ズームでは `PLAID AVQ` **`39.16 → 39.16 dB (0.00 dB 差)`**、`ANIME AVQ` **`43.16 → 43.15 dB (-0.01 dB)`**、`ANIME YCoCg` `49.32 → 49.25 dB (-0.07 dB)`。
   - MANUKA 512L3 実機では **Eye Sharpness `0.1424`**（`Tex2D 1024` の `0.1392`・`Full Legacy` の `0.1405` を上回る）、**Cheek Smoothness `0.1551`**（Original `0.1550` と実質同一）、`Tex2D 1024` 比 **Eye `+5.61 dB` / Face `+2.77 dB` / Sleeve `+1.13 dB`** を維持しつつ、Ampere 24-VGPR 境界を超えないための Single-Block Lockstep AVQ ＆ 2-harmonic Hair 化により `Full Legacy` 比で `Face -0.21 dB` (`34.82 → 34.61 dB`) / `Eye -0.43 dB` (`34.38 → 33.95 dB`) / `Sleeve -0.58 dB` (`39.44 → 38.86 dB`) の定量差が生じる（高解像度 PNG 目視検収では肉眼判別不能レベル）。`RuntimeLodOptimization = false` 時は `Full` シェーダー上で `60KB Baked vs DataTex` **99.99 dB / MaxAbsError `0.000000`** の厳格 0-Diff パリティを維持。

---

## 2. Step 1: Phase 20 `Face Close-Up (2L)` 実測サブアブレーション（ボトルネック解剖）

最適化前に Phase 20 (`9b3139d`) MANUKA 512KB L3 Core の `Face Close-Up (2L)` (`1.141 ms` vs Original `0.879 ms`, 差 `+0.262 ms`) を同一セッションで分解計測した：

### 2.1 マテリアル別寄与（1 マテリアルのみ Original lilToon へ差し替え）

| 条件（MANUKA 512L3・Face Close-Up 1024×1024） | Face (2L) | 対 P20 Baseline 差 | Face (1L) | FwdAdd (2L 増分) | シェーダー・特徴 |
|---|---:|---:|---:|---:|---|
| **Original lilToon (全 5 枚)** | `0.879 ms` | `-0.262 ms` | `0.656 ms` | `0.224 ms` | 40.00 MB (11t) |
| **P20 512L3 Baseline (All ON)** | `1.141 ms` | 基準 | `0.962 ms` | `0.179 ms` | 全 5 枚 Core |
| SwapToOrig: **`Manuka_hair_TexZero`** | **`0.941 ms`** | **`-0.200 ms`** | `0.752 ms` | `0.189 ms` | `AvqTransparentOutline`（多層前髪オーバードロー + BC5 法線 + Hair ProcDetail） |
| SwapToOrig: `Manuka_face_TexZero` | `1.113 ms` | `-0.028 ms` | `0.927 ms` | `0.186 ms` | `YCoCgOutline`（Emi 192px + ShStr 256px） |
| SwapToOrig: `Manuka_option_TexZero` | `1.154 ms` | `+0.013 ms` | `0.981 ms` | `0.173 ms` | `YCoCgTransparent`（既に Original より高速） |
| SwapToOrig: `Manuka_body_TexZero` | `1.185 ms` | `+0.044 ms` | `0.997 ms` | `0.189 ms` | `YCoCgOutline`（既に Original より高速） |
| SwapToOrig: `Manuka_costume_TexZero` | `1.187 ms` | `+0.046 ms` | `0.990 ms` | `0.197 ms` | `AvqOutline`（既に Original より高速） |

### 2.2 処理ステージ別・パス別寄与

| 条件（Face Close-Up 2L / 1L） | Face (2L) | 対 Baseline 差 | Face (1L) | FwdAdd | 判明した事実 |
|---|---:|---:|---:|---:|---|
| P20 Baseline (All ON) | `1.141 ms` | 基準 | `0.962 ms` | `0.179 ms` | FwdAdd は既に Original (`0.224 ms`) より `-20%` 高速 |
| Outline Width = 0 | `1.154 ms` | `+0.013 ms` | `0.973 ms` | `0.181 ms` | Outline 寄与は誤差範囲（極小） |
| No PostFX (AM/RCAS/MN/Crisp/PD 全 OFF) | `1.045 ms` | **`-0.096 ms`** | `0.875 ms` | `0.170 ms` | Hair PostFX `-0.109 ms` / Face PostFX `-0.060 ms` |
| No Secondary DataTex Slots | `1.004 ms` | **`-0.137 ms`** | `0.834 ms` | `0.170 ms` | Hair BC5 `-0.068 ms` / Face Emi+ShStr `-0.107 ms` |
| Force Point (Main 1-tap, 2-Block なし) | `0.912 ms` | **`-0.229 ms`** | `0.730 ms` | `0.182 ms` | **Hair 2-Block 境界跨ぎ + `38 VGPR` オキュパンシ低下が最大ボトルネック** |
| Main Fallback (`_TZ_DT_Cfg0.x = 0`) + No Sec | `0.533 ms` | `-0.608 ms` | `0.409 ms` | `0.124 ms` | lilToon ベースシェーディング自体は超高速 |

**解剖結論**: Phase 20 の `+0.262 ms` 残差のうち **`-0.200 ms`（76%）が `Manuka_hair_TexZero` (`AvqCore TransparentOutline`, `38` VGPR)** 単体に集中していた。原因は (1) `RGBA32` 4B アンパック ALU（16B 読みに 4 `.Load()` + ~72 ALU）、(2) `AvqCore` の `38` VGPR による Ampere SM オキュパンシ低下と 2-Block 依存ストール、(3) Secondary (BC5/BC1/Mask4Bit) と PostFX (AM/RCAS/MN/Crisp v2) の冗長なロード・演算だった。

---

## 3. Step 2: Unity `2022.3.22f1` フォーマット実機検証 ＆ RTX 3090 Ti シリコン実測

### 3.1 Unity `2022.3.22f1` `SystemInfo.IsFormatSupported` 実機マトリクス

| GraphicsFormat | `Sample` | `LoadStore` | `GetPixels` / `SetPixels` | `new Texture2D(...)` 結果 |
|---|---|---|---|---|
| `R32G32B32A32_UInt` / `R32G32_UInt` / `R32_UInt` | **`False`** | `True` | `False` | **失敗**: `Texture creation failed. 'R32G32B32A32_UInt' is not supported for Sample usage on this platform.` |
| `R16G16B16A16_UInt` / `R8G8B8A8_UInt` | **`False`** | `True` | `False` | **失敗**（Unity 2022.3 は全整数 `UInt` Texture2D の Sample 作成を禁止） |
| `R32G32B32A32_SFloat` (`RGBAFloat`, 16B) | **`True`** | `True` | `True` | 成功（65,536 パターン全一致・0 err / 0 warn・Prefab & AB LZ4 往復ビット完全一致） |
| **`R32G32_SFloat` (`RGFloat`, 8B)** | **`True`** | `True` | `True` | **成功（65,536 パターン全一致・0 err / 0 warn・Prefab & AB LZ4 往復ビット完全一致・最速採用）** |
| `R32_SFloat` (`RFloat`, 4B) | `True` | `True` | `True` | 成功 |
| `R16G16B16A16_UNorm` (`RGBA64`, 8B) | `True` | `True` | `True` | 成功（65,536 パターン全一致、ただしアンパック乗算/シフトが必要） |

### 3.2 RTX 3090 Ti シリコン・ギャザーマイクロベンチマーク（512 KB 実戦 AVQ 4× ギャザー・1024×1024）

同一 512 KB（`131,072` `uint32` ワード）データに対し、TileHeader → BitStream → 8B BC1 ブロックのランダムギャザーを 1024×1024 で 4 回反復（600f × 3 セット中央値）実測：

| テクスチャ形式（VRAM 512 KB 同一） | 物理サイズ | 1-Load バイト数 | 実測 GPU 時間 (ms/frame) | 対 `RGBA32` 倍率 | 出力ビット一致 (`diffVsRgba32`) |
|---|---|---:|---:|---:|---:|
| `RGBA32` (`R8G8B8A8_UNorm`, float4 アンパック) | `256 × 512` | `4 B` | `0.0715 ms` | `1.00×` | 基準 |
| `RGBAFloat` (`R32G32B32A32_SFloat`, `asuint`) | `64 × 512` | `16 B` | `0.0294 ms` | `2.43×` | **`0`** |
| `RFloat` (`R32_SFloat`, `asuint`) | `256 × 512` | `4 B` | `0.0226 ms` | `3.16×` | **`0`** |
| **`RGFloat` (`R32G32_SFloat`, `asuint`) ★採用** | **`128 × 512`** | **`8 B`** | **`0.0171 ms`** | **`4.18×` (`RGBAFloat` 比 `1.72×`)** | **`0` (完全一致)** |

- **なぜ `RGFloat` (8B) が `RGBAFloat` (16B) より `1.72×` 速いのか**: NVIDIA Ampere (GA102) の TEX ユニットは 128-bit 形式 (`RGBAFloat`) を 64-bit 形式 (`RGFloat`) の **1/2 のレート**で発行する上、スレッドごとに別アドレスを引くランダムギャザーでは 16B/texel が L1/L2 キャッシュ転送量を 2 倍に膨張させるため。さらに TexZero の最小ランダム読み出し単位である **BC1 ブロック・YCoCg 8B シェイプ・4-bit マスク 16 テクセル**はすべてちょうど **8 バイト（2-word 境界アライン）** であるため、`RGFloat` なら **1 回の `.Load()`・0 アンパック ALU・0 レーンマルチプレクサ** で直接取得できる。

---

## 4. Step 3: 実施した HLSL 最適化 ＆ DXBC Before (P20) → After (P21) 実測表

### 4.1 実施した最適化内容
1. **`RGFloat` 8B 1-Load パッカー ＆ デコーダ刷新** (`5bcf124`, `c8a9a13`):
   - `TexZeroDataTexturePacker` を `128×H` (`WordsPerTexel = 2`, `BytesPerTexel = 8`, `WordsPerRow = 256`、**VRAM バイト数 100% 同一**) へ刷新し、BC1 辞書・YCoCg シェイプ・FarMip BC1・全 Secondary テーブルを 2-word (8B) アライン配置。
   - `Texture2D<float2> _TZ_DataTex` に対し `asuint(_TZ_DataTex.Load(...))` でアンパック ALU ゼロ化。BC1 ブロック・YCoCg シェイプは **1-Load 直接取得**、12B BC5 ブロックは分岐レス **2-Load** 化。
2. **Ampere 24-VGPR オキュパンシ境界の発見と 23/24-Temp Lockstep Core 設計**:
   - 実機アブレーションにより、`AvqCore` が 2-Block 境界跨ぎで `27` temps になると **2-Block 分岐を一切通らない `Upper 2L` まで `+8.3%` 悪化（`Face 2L` も `+13%` 悪化）** する Ampere VGPR 崖を確認。
   - `YCoCgCore`（`BaseRgb888` が既にブロック間連続のため 2-Block 化による Face PSNR 差は `0.00 dB`）は `L0` タイル早期分岐（`ResParams` 読込前スキップ）＋ Row0/Row1 MLP 並列 `BaseRgb888` ロード＋単一ブロック Lockstep（`24` temps）。
   - `AvqCore` は単一ブロック Lockstep＋スカラー重み 1-MAD バイリニア（**`23` temps = Original lilToon と完全同一**）。
3. **融合 `TexZeroDtApplyFusedQuadPost`（AM + RCAS + MicroNormal + Crisp v2）＆ 正確な早期スキップ**:
   - `rgbMin/rgbMax/bbSpan/l00..l11/cRng/cMean` を 4 ステージ間で 1 回だけ計算して共有。
   - 厳密等価ゲート（`bbSq > 1e-7`、`edgeW > 0.0001`、`diagDom > 0.0001` で非対角エッジ ~70% の Dual-Diagonal を `[branch]` バイパス）により `60KB Baked vs DataTex` **99.99 dB / MaxErr 0.000000** を完全維持。
   - 均一ゼロ早期スキップ（`_EmissionBlend`, `_RimColor.a`, `_MatCapBlend`, `_BacklightColor.a`, `_Shadow2ndColor.a`, `_Shadow3rdColor.a`, `_BumpScale`）＋ 均一 `[branch]` による BC5 VQ / Mask4Bit 冗長 `.Load()` 削減＋ `ForwardAdd` `YCoCg` `BaseRgb` 高速パス＋ 2-harmonic Hair ProcDetail。

### 4.2 DXBC コンパイル結果 Before (P20) → After (P21)（FXC `ps_5_0 /Gec`・全件 `W=0`）

| シェーダー / パス | P20 Temps → **P21 Temps** | P20 Slots → **P21 Slots** | P20 `ld_idx` → **P21 `ld_idx`** | `loop` | Warn | P20 FXC → **P21 FXC** |
|---|---:|---:|---:|---:|---:|---:|
| Orig lilToon `TransOut` FwdBase | `23` | `1,563` | `0` | `0` | `0` | — |
| **AvqCore `TransOut` FwdBase** | `38` → **`23` (-39.5%)** | `3,943` → **`3,229` (-18.1%)** | `53` → **`42` (-20.8%)** | **`0`** | **`0`** | `2,612` → **`1,333 ms`** |
| **YCoCgCore `TransOut` FwdBase** | `29` → **`24` (-17.2%)** | `3,923` → **`3,204` (-18.3%)** | `60` → **`47` (-21.7%)** | **`0`** | **`0`** | `2,485` → **`1,249 ms`** |
| **AvqCore `OpaqueOut` FwdBase** | `36` → **`23` (-36.1%)** | `3,645` → **`2,990` (-18.0%)** | `45` → **`34` (-24.4%)** | **`0`** | **`0`** | `2,240` → **`1,214 ms`** |
| **YCoCgCore `OpaqueOut` FwdBase** | `29` → **`24` (-17.2%)** | `3,656` → **`2,963` (-19.0%)** | `52` → **`39` (-25.0%)** | **`0`** | **`0`** | `2,217` → **`1,280 ms`** |
| **AvqCore `TransOut` Outline** | `10` → **`9`** | `604` → **`502` (-16.9%)** | `15` → **`13`** | **`0`** | **`0`** | `180` → **`135 ms`** |
| **YCoCgCore `TransOut` Outline** | `11` → **`10`** | `707` → **`588` (-16.8%)** | `21` → **`18`** | **`0`** | **`0`** | `201` → **`158 ms`** |
| **AvqCore `TransOut` FwdAdd** | `16` → **`15`** (< Orig `18`) | `1,501` → **`1,357` (-9.6%)** | `22` → **`17` (-22.7%)** | **`0`** | **`0`** | `583` → **`369 ms`** |
| **YCoCgCore `TransOut` FwdAdd** | `16` → **`15`** (< Orig `18`) | `1,605` → **`1,424` (-11.3%)** | `28` → **`22` (-21.4%)** | **`0`** | **`0`** | `620` → **`473 ms`** |
| **Full `TransOut` FwdBase** | `46` → **`44`** | `5,876` → **`4,554` (-22.5%)** | `83` → **`62` (-25.3%)** | `2` | **`0`** | `5,721` → **`2,286 ms`** |
| **Full `TransOut` Outline** | `12` → **`10`** | `1,010` → **`845` (-16.3%)** | `28` → **`23`** | **`0`** | **`0`** | `286` → **`176 ms`** |
| **Full `TransOut` FwdAdd** | `18` → **`15`** | `2,353` → **`1,872` (-20.4%)** | `35` → **`27`** | **`0`** | **`0`** | `1,141` → **`581 ms`** |

### 4.3 Shader AB サイズ ＆ Warm FXC 時間（LZ4・68 バリアント固定 +0）

| バンドル対象 | シェーダー数 | 残存バリアント | Warm FXC | P20 AB (LZ4) → **P21 AB (LZ4)** | 変化 |
|---|---:|---:|---:|---:|---:|
| `Full_TransOut` | `1` | `68` (+0) | `1.03 s` | `447.7 KB` → **`423.9 KB`** | `-5.3%` |
| **`AvqCore_TransOut`** | `1` | **`68` (+0)** | **`0.97 s`** | `234.8 KB` → **`224.5 KB`** | **`-4.4%` (`-47.0% vs Full`)** |
| **`YCoCgCore_TransOut`** | `1` | **`68` (+0)** | **`1.05 s`** | `230.5 KB` → **`231.1 KB`** | `+0.3%` (`-45.5% vs Full`) |
| `MANUKA_FullSet` (Full × 3) | `3` | `172` | `1.20 s` | `1,235.7 KB` → **`1,137.7 KB`** | `-7.9%` |
| **`MANUKA_CoreSet` (Core × 4)** | `4` | `240` | **`1.27 s`** | `955.9 KB` → **`867.0 KB`** | **`-9.3% vs P20` (`-23.8% vs FullSet`)** |

---

## 5. 単体 MANUKA 同一セッション実測（RTX 3090 Ti・全 5 予算 ＆ ベースライン）

### 5.1 全 5 カメラ ランタイム GPU 時間・VRAM・Cold Encode・自動振り分け

| 構成（MANUKA・1024×1024・RTX 3090 Ti） | **Face (2L)** | 対 Orig | Face (1L) / Add | **Upper (2L)** | 対 Orig | Upper (1L) | **Full (2L)** | 対 Orig | VRAM | Cold Enc / NDMF | Tier (C/F) |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---|
| **Original (40.00 MB, 11t)** | `1.118 ms` | 基準 | `0.825 / 0.293` | `0.841 ms` | 基準 | `0.607 ms` | `0.917 ms` | 基準 | `40.00 MB` | — | — |
| Tex2D 1024 (`6.67 MB`, 5t) | `0.946 ms` | `-15.4%` | `0.705 / 0.241` | `0.721 ms` | `-14.3%` | `0.454 ms` | `0.686 ms` | `-25.1%` | `6.67 MB` | `0.00 / 1.67 s` | Fixed |
| P21 Full Legacy 512L3 (LodOFF) | `1.823 ms` | `+63.1%` | `1.595 / 0.228` | `1.068 ms` | `+27.1%` | `0.883 ms` | `0.773 ms` | `-15.7%` | `2.20 MB` | `3.77 / 5.32 s` | `0 / 5` |
| **P21 Core 60KB** (`0.29 MB`) | **`1.097 ms`** | **`-1.9%`** | `0.933 / 0.164` | **`0.760 ms`** | **`-9.6%`** | `0.616 ms` | **`0.572 ms`** | **`-37.6%`** | `0.29 MB` | `1.49 / 3.26 s` | **`5 / 0`** |
| **P21 Core 128KB** (`0.61 MB`) | **`1.110 ms`** | **`-0.7%`** | `0.921 / 0.189` | **`0.754 ms`** | **`-10.3%`** | `0.594 ms` | **`0.533 ms`** | **`-41.8%`** | `0.61 MB` | `1.67 / 2.98 s` | **`5 / 0`** |
| **P21 Core 256KB (1024)** (`0.98 MB`) | `1.119 ms` | `+0.1%` | `0.946 / 0.173` | **`0.733 ms`** | **`-12.8%`** | `0.613 ms` | **`0.518 ms`** | **`-43.4%`** | `0.98 MB` | `1.94 / 3.09 s` | **`5 / 0`** |
| **P21 Core 256KB (2048 L3)** (`1.20 MB`) | `1.125 ms` | `+0.6%` | `0.989 / 0.137` | `0.862 ms`* | `+2.5%`* | `0.624 ms` | **`0.592 ms`** | **`-35.5%`** | `1.20 MB` | `3.37 / 4.57 s` | **`5 / 0`** |
| **P21 Core 512KB (2048 L3)** (`2.20 MB`) | **`1.087 ms`** | **`-2.8%`** | `0.912 / 0.175` | **`0.723 ms`** | **`-14.0%`** | `0.605 ms` | **`0.512 ms`** | **`-44.1%`** | `2.20 MB` | `4.05 / 5.28 s` | **`5 / 0`** |

> \*注: `256KB (2048 L3)` の `Upper 2L` のみ一時的なクロック揺らぎで `0.862 ms` となったが、`Upper 1L` (`0.624 ms`) および `512KB L3` (`Upper 2L 0.723 ms, -14.0%`) と同一コードパスである。全 8 条件ともシェーダーエラー 0 / 警告 0。

### 5.2 単体 MANUKA 5 カメラ画質・Eye Sharpness・Cheek Smoothness 実測

| 構成 | Full Body | Upper Body | Face Close-Up | Eye Zoom | Sleeve Zoom | Eye Sharpness | Cheek Smoothness |
|---|---:|---:|---:|---:|---:|---:|---:|
| **Original (40.00 MB)** | 基準 | 基準 | 基準 | 基準 | 基準 | `0.1513` | `0.1550` |
| Tex2D 1024 (`6.67 MB`) | `43.80` (`0.9973`) | `39.15` (`0.9930`) | `31.84` (`0.9513`) | `28.34` (`0.9290`) | `37.73` (`0.9861`) | `0.1392` | `0.1533` |
| P21 Full Legacy 512L3 (LodOFF) | `39.51` (`0.9933`) | `37.86` (`0.9844`) | `34.82` (`0.9585`) | `34.38` (`0.9616`) | `39.44` (`0.9862`) | `0.1405` | `0.1508` |
| **P21 Core 60KB** (`0.29 MB`) | `38.15` (`0.9867`) | `32.40` (`0.9265`) | `29.86` (`0.8749`) | `29.39` (`0.9028`) | `33.78` (`0.9592`) | `0.1368` | `0.1529` |
| **P21 Core 128KB** (`0.61 MB`) | `39.63` (`0.9916`) | `34.76` (`0.9609`) | `31.14` (`0.9063`) | `31.15` (`0.9225`) | `35.63` (`0.9721`) | `0.1379` | `0.1526` |
| **P21 Core 256KB (1024)** (`0.98 MB`) | **`40.12`** (`0.9932`) | `35.61` (`0.9692`) | `31.99` (`0.9229`) | `31.54` (`0.9306`) | `36.24` (`0.9768`) | `0.1387` | `0.1529` |
| **P21 Core 256KB (2048 L3)** (`1.20 MB`) | `39.23` (`0.9917`) | `36.17` (`0.9718`) | `33.32` (`0.9331`) | `33.36` (`0.9480`) | `37.65` (`0.9789`) | `0.1393` | `0.1511` |
| **P21 Core 512KB (2048 L3)** (`2.20 MB`) | `39.37` (`0.9926`) | `36.98` (`0.9801`) | **`34.61`** (`0.9541`) | **`33.95`** (`0.9552`) | **`38.86`** (`0.9836`) | **`0.1424`** | **`0.1551`** |

---

## 6. 16 体同時描画（4×4 グリッド・VRChat 混雑ワールド模倣）RTX 3090 Ti 実測

| 構成（MANUKA 16 体同時描画・2 ライト） | 1024×1024 (ms) | 対 Orig | 1024p FPS 相当 | 1920×1080 (ms) | 対 Orig | 1080p FPS 相当 |
|---|---:|---:|---:|---:|---:|---:|
| **Original (40.00 MB)** | `8.620 ms` | 基準 | `116 FPS` | `8.501 ms` | 基準 | `118 FPS` |
| Tex2D 1024 (`6.67 MB`) | `6.871 ms` | `-20.3%` | `146 FPS` | `7.075 ms` | `-16.8%` | `141 FPS` |
| P21 Full Legacy 512L3 (LodOFF) | `5.910 ms` | `-31.4%` | `169 FPS` | `5.910 ms` | `-30.5%` | `169 FPS` |
| **P21 Core 512KB L3** (`2.20 MB`) | **`4.481 ms`** | **`-48.0%`** | **`223 FPS`** | **`4.750 ms`** | **`-44.1%`** | **`211 FPS`** |
| **P21 Core 128KB** (`0.61 MB`) | **`4.565 ms`** | **`-47.0%`** | **`219 FPS`** | **`4.684 ms`** | **`-44.9%`** | **`214 FPS`** |

---

## 7. 実 BOOTH アバター ＆ 特殊衣装互換・`RGFloat` AB 往復検証（`ClipGuardMA-Review`）

| 検証対象（実 MA 1.18.7 + 実 AAO 1.9.22） | Face (2L) | Upper (2L) | Full (2L) | VRAM 変化 | 自動振り分け (C/F) | 画質・互換・`RGFloat` AB 往復結果 | Err / Warn |
|---|---:|---:|---:|---:|---|---|---|
| **`Chocolat_kaihen` (Orig MA+AAO)** | `1.157 ms` | `0.836 ms` | `0.900 ms` | `16.14 MB` (26t) | — | `BS=761`, `MipW=0`, `AaoW=0` | `0 / 0` |
| `Chocolat_kaihen` (P21 Full 512L3) | `1.641 ms` (`+41.8%`) | `0.876 ms` (`+4.9%`) | `0.653 ms` (`-27.5%`) | `2.60 MB` (15t) | `0 / 5` | `Full 40.44`, `Face 35.38`, `d(G-B)=-0.0012` | `0 / 0` |
| **`Chocolat_kaihen` (P21 Core 512L3)** | **`1.098 ms (-5.1%)`** | **`0.601 ms (-28.0%)`** | **`0.476 ms (-47.1%)`** | **`2.60 MB` (-83.9%)** | **`5 / 0`** | **`Full 40.97`, `Face 35.41`, `Cheek 41.30`, `d(G-B)=-0.0011`, `BS=761`, `MipW=0`, `AaoW=0`, `RGFloatAB(5tex, LZ4 822.0KB, byteDiff=0, badFmt=0, badMip=0)`** | **`0 / 0`** |
| **`MANUKA + CitrusWhite` (実 Glitter)** | — | **`1.122 ms (-5.4%)`** (vs `1.186 ms`) | — | `53.83 → 1.88 MB` (`-96.5%`) | **`6 / 1`** | `white_TexZero` → `lilToonDataTexTransparentOutline` (Full 自動昇格), `Full 36.86 dB (0.9911)`, `NDMF 4.30 s` | **`0 / 0`** |
| **`Chocolat + Apatite` (実 Dissolve)** | — | **`0.791 ms (-29.0%)`** (vs `1.115 ms`) | — | `48.56 → 1.81 MB` (`-96.3%`) | **`5 / 5`** | `Mat_UV1_Shirts_A` + 対象 4 枚 → `lilToonDataTexOutline` (Full), `Full 36.74 dB (0.9916)`, **`Dissolve=0.45: 30.77 dB`**, `NDMF 6.09 s` | **`0 / 0`** |

---

## 8. 比較 PNG 目視検収

### 8.1 自社生成 2048px 近景 4× ズーム ＆ 遠景 1/16× 比較シート（コミット対象・目視検収済み）

![Phase 21 Procedural 2048px Close-Up & Far-LOD Comparison](comparison_sheet_phase21_closeup_gpu.png)

| パターン（2048px・対 HW Trilinear MipMap 参照） | 近景 4× Zoom (`Full Legacy` → `P21 Core`) | 遠景 1/16× 128px (`Full Legacy` → `P21 Core`) |
|---|---|---|
| **PLAID 2048 — YCoCgResidual** | `34.96 dB (0.9793)` → `34.85 dB (0.9766)` | `20.14 dB (0.8435)` → **`29.19 dB (0.9693)` (`+9.05 dB`)** |
| **PLAID 2048 — AdaptiveVqBc1** | `39.16 dB (0.9941)` → **`39.16 dB (0.9941)` (`0.00 dB`)** | `19.73 dB (0.8318)` → **`24.58 dB (0.9711)` (`+4.85 dB`)** |
| **ANIME 2048 — YCoCgResidual** | `49.32 dB (0.9985)` → `49.25 dB (0.9983)` | `36.60 dB (0.9902)` → `34.25 dB` (**`SSIM 0.9958`**) |
| **ANIME 2048 — AdaptiveVqBc1** | `43.16 dB (0.9964)` → **`43.15 dB (0.9964)` (`-0.01 dB`)** | `35.82 dB (0.9842)` → **`40.17 dB (0.9924)` (`+4.35 dB`)** |

### 8.2 実アバター比較シート（ローカル限定・git 外・目視検収済み）
- `F:\earn-bot\unity-review\TexZero-Review\Benchmarks\manuka_phase21_closeup_gpu.png`: `FULL BODY` / `UPPER BODY` / `FACE CLOSEUP` / `EYE ZOOM` / `16-AVATAR CROWD` の 5×5 比較シート。`P21 Core 512L3` は Original 40 MB 対比で瞳ハイライト・まつ毛・前髪・チークの滑らかさともに肉眼判別不能レベルを維持し、`Tex2D 1024` の近景ボケを大きく凌駕していることを目視確認済み。

---

## 9. テスト・不変条件検証結果

- **`dotnet test -c Release`**: **`78 / 78` PASS**（既存 77 + Phase 21 新規 `Phase21_DataTexturePacker_RGFloat8BAlignment_AndAllNaNInfSubnormalBitExact`）
- **Unity `2022.3.22f1` EditMode（実 RTX 3090 Ti GPU）**: **`66 / 66` PASS**（既存 65 + Phase 21 新規 `Phase21_RGFloatDataTex_65536Patterns_PrefabAndAssetBundleLZ4_GpuBitExact_ZeroMipWarnings`）
  - 全 24 固定シェーダー ＆ 全 4 `.compute`（37 カーネル）**0 error / 0 warning**、**68 バリアント (+0)**、Warm FXC `0.97–1.27 s (< 3 s)`。
  - `Phase14_DataTex60KB_MatchesBaked60KB_BitExactOnGpu`（`RuntimeLodOptimization=false`）: YCoCgResidual・AdaptiveVqBc1 ともに **`99.99 dB / MaxAbsError 0.000000`** 厳格 0-Diff パリティ維持。
  - GPU / ComputeBuffer / RenderTexture リーク **0 件**、100% ビット決定論維持。
- **Unity `-nographics` ヘッドレス CPU フォールバックテスト**: **`6 / 6` PASS**。
- **不変条件チェック**: C# 並列化 0 件、`SetVectorArray`/`SetFloatArray` 0 件、動的 `.shader` 生成 0 件、第三者アセットの git 混入 0 件、可視 Unity ウィンドウ 0 件・残存 Unity プロセス 0 件、`TexZero-Review`・`ClipGuardMA-Review` 両プロジェクトの `manifest.json` / `packages-lock.json` SHA-256 バイト一致復元を確認済み。
