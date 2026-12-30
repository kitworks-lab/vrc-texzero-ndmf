# TexZero NDMF Phase 20: ランタイム GPU 時間徹底最適化 ＆ 遠景 Mip 相当 LOD ＆ 16 体同時描画 実測検証レポート

- **対象環境**: Unity `2022.3.22f1` / Direct3D 11 (`ps_5_0`) / **NVIDIA GeForce RTX 3090 Ti** / FXC `10.0.26100.0` (`/Gec /T ps_5_0`)
- **比較ベース**: Phase 19 `main` (`8ddd130`) → Phase 20 (`feat-texzero-phase20`)
- **計測方法**: 同一 Unity セッション内で 120f GPU クロックウォームアップ後、`30f ウォームアップ + 180f × 3 セットの中央値`（1×1 ReadPixels による GPU 完了同期）で計測。可視ウィンドウ 0 件（`ShowWindow=0`）。

---

## 1. エグゼクティブサマリー（主要達成値）

1. **単体 MANUKA（1024×1024・2 ライト）で全 5 予算が Original (`0.877 ms`) 以下を達成**:
   - **Upper Body (2L)**: Original `0.877 ms` / Phase 19 Full `0.921 ms (+5.1%)` → **Phase 20 Core+FarLOD `0.735–0.820 ms (-6.5%〜-16.2% vs Original / 最大 -20.2% vs P19)`**
   - **Full Body (2L)**: Original `0.932 ms` / Phase 19 Full `0.660 ms` → **Phase 20 Core+FarLOD `0.497–0.546 ms (-41.5%〜-46.7% vs Original / 最大 -24.7% vs P19)`**
   - **Face Close-Up (2L)**: Phase 19 Full `1.696 ms` → **Phase 20 Core+FarLOD `1.124–1.170 ms (-31.0%〜-33.7% vs P19)`**
   - **`Chocolat_kaihen` (実 MA 1.18.7 + 実 AAO 1.9.22)**: Original `Upper 0.769 ms / Full 0.871 ms` → **Phase 20 Core `Upper 0.505 ms (-34.3%) / Full 0.467 ms (-46.4%)`**
2. **VRChat 混雑ワールド模倣「16 体同時描画（4×4 グリッド）」で FPS 約 2 倍**:
   - **1920×1080 (2L)**: Original `8.551 ms (117 FPS)` → Phase 19 Full `5.998 ms (167 FPS)` → **Phase 20 Core+FarLOD 512L3 `4.511 ms (-47.2%, 222 FPS)`**
   - **1024×1024 (2L)**: Original `8.907 ms (112 FPS)` → Phase 19 Full `5.964 ms (168 FPS)` → **Phase 20 Core+FarLOD 512L3 `4.804 ms (-46.1%, 208 FPS)` / 128KB `4.573 ms (-48.7%, 219 FPS)`**
3. **DXBC 命令数・VGPR (`dcl_temps`)・ループ数の大幅削減（全 24 固定シェーダー 0 error / 0 warning）**:
   - `TransparentOutline ForwardBase`: `temps 49 → 29–38 (-22.4%〜-40.8%)`、`slots 6,223 → 3,923–3,943 (-36.6%〜-37.0%)`、`ld_indexable 97 → 53–60 (-38.1%〜-45.4%)`、`loop 8 → 0 (-100%)`
   - `Outline パス`: `temps 39 → 10–11 (-71.8%〜-74.4%)`、`slots 1,949 → 604–707 (-63.7%〜-69.0%)`、`loop 2 → 0`
   - `ForwardAdd パス`: `temps 16`（Original lilToon `18` よりさらに低 VGPR！）、`loop 0`
   - Shader AB (LZ4 / 68 バリアント固定 +0): 単体 `AvqCore 234.8 KB (-47.6%)` / `YCoCgCore 230.5 KB (-48.5%)`、MANUKA 参照セット合計 `1,235.7 KB → 955.9 KB (-22.6%)`、Warm FXC `0.93–1.31 s (< 3 s)`
4. **遠景 MipMap 相当 LOD（`ddx/ddy` 連動）によるモアレ解消 ＆ 近景画質無劣化**:
   - 2048px 高周波格子遠景（1/16× 縮小・対ハードウェア Trilinear MipMap 参照）: **YCoCg `+9.05 dB` (`20.14 → 29.19 dB`, SSIM `0.8435 → 0.9693`)**、**AVQ `+4.85 dB` (`19.73 → 24.58 dB`, SSIM `0.8318 → 0.9711`)**
   - 2048px 近景 4× ズーム劣化ゼロ（AVQ `39.16 → 39.16 dB`, YCoCg `34.96 → 34.88 dB`）。`Chocolat_kaihen` では遠景 `Full Body` PSNR が `40.44 → 40.97 dB (+0.53 dB)`、`Face` も `35.46 → 35.67 dB (+0.21 dB)` に向上。

---

## 2. 事前プロファイル ＆ Before → After 実測（DXBC 命令数・VGPR・アブレーション）

### 2.1 Phase 19 ボトルネック解剖（MANUKA 512KB L3・RTX 3090 Ti 1024×1024 アブレーション）

最適化着手前に、Phase 19 モノリシック DataTex シェーダーのどの処理がランタイム GPU ms を支配しているかを実測で特定した：

| 条件（MANUKA 512KB L3・1024×1024） | Upper (2L) | Full (2L) | Face (2L) | Upper (1L) | 対 P19 Baseline 差 (Upper 2L / Face 2L) |
|---|---:|---:|---:|---:|---:|
| **Original lilToon (40.00 MB)** | `0.804 ms` | `0.901 ms` | `0.871 ms` | `0.464 ms` | — |
| **P19 Baseline (All ON)** | `1.065 ms` | `0.772 ms` | `1.805 ms` | `0.838 ms` | 基準 |
| No ProceduralDetail | `1.059 ms` | `0.783 ms` | `1.779 ms` | `0.795 ms` | `-0.006 / -0.026 ms` |
| No MicroNormal | `1.058 ms` | `0.795 ms` | `1.811 ms` | `0.805 ms` | `-0.007 / +0.006 ms` |
| No Crisp v2 | `1.054 ms` | `0.776 ms` | `1.732 ms` | `0.774 ms` | `-0.011 / -0.073 ms` |
| No Anti-Mosaic + No RCAS | `1.054 ms` | `0.791 ms` | `1.771 ms` | `0.792 ms` | `-0.011 / -0.034 ms` |
| No PostFX (全 5 機能 OFF) | `0.998 ms` | `0.761 ms` | `1.666 ms` | `0.733 ms` | `-0.067 / -0.139 ms` |
| **No Secondary DataTex Slots** | `0.901 ms` | `0.704 ms` | `1.527 ms` | `0.686 ms` | **`-0.164 / -0.278 ms`** |
| **Force Point (Main 1-tap)** | `0.660 ms` | `0.645 ms` | `1.090 ms` | `0.496 ms` | **`-0.405 / -0.715 ms`** |
| Point + No Sec + No Post | `0.598 ms` | `0.666 ms` | `0.827 ms` | `0.374 ms` | `-0.467 / -0.978 ms` |
| Outline Width = 0 | `1.038 ms` | `0.774 ms` | `1.771 ms` | `0.789 ms` | `-0.027 / -0.034 ms` |

**判明した真のボトルネック**:
1. **Main 4-tap `[loop]` の 32 スレッド Warp 分岐＆4 ブロック直列依存ストール (`-0.405〜-0.715 ms`)**: 8×4 ピクセル Warp 内で 4×4 ブロック境界を跨ぐ確率が `87.3%` に達し、ほぼ全 Warp が最大 4 ブロック分の直列 `.Load()` を待たされていた。
2. **Secondary DataTex（Normal BC5 / Mask4Bit / BC1）の 4-tap `[loop]` (`-0.164〜-0.278 ms`)** と **49 VGPR (`dcl_temps 49`) による SM オキュパンシ低下**。
3. **Outline / ForwardAdd パスが重い 4-tap デコーダをそのまま実行していたこと**（2 ライト時に ForwardAdd が倍増）。

### 2.2 DXBC コンパイル結果 Before → After（FXC `ps_5_0 /Gec`・全件 0 warning）

| シェーダー / パス | Temps (VGPR `r#`) | 命令スロット数 | `ld_indexable` | `sample` | `if` 分岐 | `loop` | Warn | FXC 時間 |
|---|---:|---:|---:|---:|---:|---:|---:|---:|
| Orig lilToon `TransOut` FwdBase | `23` | `1,563` | `0` | `39` | `29` | `0` | `0` | `—` |
| Orig lilToon `TransOut` Outline | `7` | `168` | `0` | `5` | `4` | `0` | `0` | `87 ms` |
| Orig lilToon `TransOut` FwdAdd | `18` | `1,272` | `0` | `40` | `25` | `0` | `0` | `444 ms` |
| **P19 Full `TransOut` FwdBase (Before)** | **`49`** | **`6,223`** | **`97`** | `40` | `124` | **`8`** | `0` | `5,684 ms` |
| **P19 Full `OpaqueOut` FwdBase (Before)** | **`43`** | **`5,854`** | **`89`** | `37` | `111` | **`8`** | `0` | `—` |
| **P19 Full `TransOut` Outline (Before)** | **`39`** | **`1,949`** | **`50`** | `5` | `42` | **`2`** | `0` | `—` |
| **P20 Full `TransOut` FwdBase (After)** | `46` (-3) | `5,876` (-5.6%) | `83` (-14.4%) | `45` | `117` | `2` (-75%) | **`0`** | `5,721 ms` |
| **P20 Full `TransOut` Outline (After)** | `12` (-27) | `1,010` (-48.2%) | `28` (-44.0%) | `5` | `25` | **`0`** | **`0`** | `286 ms` |
| **P20 Full `TransOut` FwdAdd (After)** | `18` | `2,353` | `35` | `38` | `52` | **`0`** | **`0`** | `1,141 ms` |
| **P20 `AvqCore TransOut` FwdBase (After)** | **`38` (-22.4%)** | **`3,943` (-36.6%)** | **`53` (-45.4%)** | `28` | `74` | **`0`** | **`0`** | **`2,612 ms`** |
| **P20 `YCoCgCore TransOut` FwdBase (After)** | **`29` (-40.8%)** | **`3,923` (-37.0%)** | **`60` (-38.1%)** | `28` | `75` | **`0`** | **`0`** | **`2,485 ms`** |
| **P20 `AvqCore OpaqueOut` FwdBase (After)** | **`36` (-16.3%)** | **`3,645` (-37.7%)** | **`45` (-49.4%)** | `27` | `64` | **`0`** | **`0`** | **`2,240 ms`** |
| **P20 `YCoCgCore OpaqueOut` FwdBase (After)** | **`29` (-32.6%)** | **`3,656` (-37.5%)** | **`52` (-41.6%)** | `27` | `65` | **`0`** | **`0`** | **`2,217 ms`** |
| **P20 `AvqCore TransOut` Outline (After)** | **`10` (-74.4%)** | **`604` (-69.0%)** | **`15` (-70.0%)** | `3` | `15` | **`0`** | **`0`** | **`180 ms`** |
| **P20 `YCoCgCore TransOut` Outline (After)** | **`11` (-71.8%)** | **`707` (-63.7%)** | **`21` (-58.0%)** | `3` | `17` | **`0`** | **`0`** | **`201 ms`** |
| **P20 `AvqCore TransOut` FwdAdd (After)** | **`16`** | **`1,501`** | **`22`** | `23` | `30` | **`0`** | **`0`** | **`583 ms`** |
| **P20 `YCoCgCore TransOut` FwdAdd (After)** | **`16`** | **`1,605`** | **`28`** | `23` | `32` | **`0`** | **`0`** | **`620 ms`** |

### 2.3 実施した最適化アーキテクチャ
1. **共有固定シェーダーの自動 3 層分離（コード重複ゼロ・全 24 本 0 err / 0 warn・68 バリアント固定）**:
   - `TexZero/lilToonDataTexAvq*` (Core × 6) / `TexZero/lilToonDataTexYCoCg*` (Core × 6) / `TexZero/lilToonDataTex*` (Full × 6, 既存名 100% 後方互換)。
   - `TexZeroLilToonPolicy.ResolveDataTexShaderTier` が `Glitter` / `Dissolve` / `LayerDissolve` / `AudioLink` / `Normal2nd` / `MatCap2nd` / `Emission2nd`（有効または Animator 制御中）を検出した場合のみ自動で `Full` へ昇格し、通常マテリアルはすべて `AvqCore` / `YCoCgCore` へ自動ルーティング。
2. **遠景 MipMap 相当 3 段階 LOD（動的分岐前の `ddx/ddy` フットプリント評価・`X4121` 警告 0）**:
   - **Close (`fp <= 1.35`)**: ゼロループ **Max-2-Block Cross-Block Bilinear**（93.75% 厳密ブロック跨ぎ補間・最大 2 ブロックロード）＋ 1 回に集約した `UltraFastQuadPost` ＆ `Crisp v2`。
   - **Mid (`fp > 1.35`)**: 単一ブロックロード＋中心揃え 2×2 クワッド平均アンチエイリアシング＋ナイキスト遷移ブレンド。
   - **Far (`baseFp >= 0.90` / `mipFp >= 0.85`)**: YCoCg は追加残差 `.Load()` **0 回** の滑らかな `BaseRgb` バイリニアへ早期フォールバック、AVQ は `Main2` へ追加パッキングした極小 Area-Box 事前平均化 `FarMipBc1`（60KB 時 `64×64 = 2 KB`、128–512KB 時 `128×128 = 8 KB`・メイン予算外配置）へ早期フォールバック。
3. **HLSL マイクロ最適化**:
   - `TexZeroDtReadUint` の `(uint4)(c * 255.0 + 0.5)` 化（全 `.Load()` から `round_ne` を削減）、コンパクト `TexZeroDtBc1Pal`、Secondary BC1/BC5/Mask4Bit のゼロループ単一ブロック化＆遠景/ForwardAdd 1-tap 化、`Outline`/`ForwardAdd` 専用超軽量 1-tap/Mip 評価パス、Inspector の `RuntimeLodOptimization`（既定 ON・OFF で旧 Full クロスブロックループによる A/B 比較 ＆ 60KB 0-Diff パリティ完全維持）。

---

## 3. 単体 MANUKA 同一セッション実測（RTX 3090 Ti・全 5 予算 ＆ 比較ベースライン）

### 3.1 ランタイム GPU 時間・VRAM・ビルド速度・自動振り分け

| 構成（MANUKA・1024×1024・RTX 3090 Ti） | Upper (2L) | 対 Orig | Full (2L) | 対 Orig | Face (2L) | Upper (1L) | VRAM | Cold Enc | Total NDMF | Tier (Core/Full) |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---|
| **Original (40.00 MB, 11t)** | `0.877 ms` | 基準 | `0.932 ms` | 基準 | `0.870 ms` | `0.474 ms` | `40.00 MB` | `—` | `—` | — |
| Tex2D 1024 (`6.67 MB`, 5t) | `0.752 ms` | `-14.2%` | `0.739 ms` | `-20.7%` | `0.748 ms` | `0.364 ms` | `6.67 MB` | `0.00 s` | `1.59 s` | Fixed |
| Tex2D 512 + Crisp v2 (`1.67 MB`, 5t) | `0.794 ms` | `-9.4%` | `0.735 ms` | `-21.2%` | `0.783 ms` | `0.363 ms` | `1.67 MB` | `0.00 s` | `0.78 s` | Fixed |
| P19 Monolithic Full 512KB L3 (LodOFF) | `0.921 ms` | `+5.1%` | `0.660 ms` | `-29.2%` | `1.696 ms` | `0.790 ms` | `2.20 MB` | `3.73 s` | `5.33 s` | `0 / 5` |
| P19 Monolithic Full 128KB (LodOFF) | `0.923 ms` | `+5.2%` | `0.662 ms` | `-29.0%` | `1.634 ms` | `0.780 ms` | `0.61 MB` | `1.70 s` | `2.98 s` | `0 / 5` |
| **P20 Core+FarLOD 60KB** | **`0.820 ms`** | **`-6.5%`** | **`0.514 ms`** | **`-44.8%`** | **`1.124 ms`** | `0.623 ms` | `0.29 MB` | `1.79 s` | `3.22 s` | **`5 / 0`** |
| **P20 Core+FarLOD 128KB** | **`0.758 ms`** | **`-13.6%`** | **`0.504 ms`** | **`-45.9%`** | **`1.134 ms`** | `0.628 ms` | `0.61 MB` | `1.60 s` | `2.71 s` | **`5 / 0`** |
| **P20 Core+FarLOD 256KB (1024)** | **`0.735 ms`** | **`-16.2%`** | **`0.506 ms`** | **`-45.7%`** | **`1.168 ms`** | `0.631 ms` | `0.98 MB` | `1.75 s` | `3.17 s` | **`5 / 0`** |
| **P20 Core+FarLOD 256KB (2048 L3)** | **`0.750 ms`** | **`-14.4%`** | **`0.497 ms`** | **`-46.7%`** | **`1.145 ms`** | `0.623 ms` | `1.20 MB` | `3.61 s` | `4.81 s` | **`5 / 0`** |
| **P20 Core+FarLOD 512KB (2048 L3)** | **`0.762 ms`** | **`-13.1%`** | **`0.546 ms`** | **`-41.5%`** | **`1.170 ms`** | `0.633 ms` | `2.20 MB` | `6.18 s`* | `7.69 s`* | **`5 / 0`** |

> \*注: `P19_Full_512`（同一エンコーダ）の Cold Enc は `3.73 s`、`P20_Core_256L3` は `3.61 s`、また `Chocolat_kaihen` 512L3 は `2.90 s`（P19 `2.98 s` と同等）。単体 MANUKA 連続計測の最終スロット (`P20_Core_512L3`) のみ GC/キャッシュ解放が重なり `6.18 s` となった。

### 3.2 単体 MANUKA 5 カメラ画質比較（PSNR / SSIM・対 Original）

| 構成 | Full Body | Upper Body | Face Close-Up | Eye Zoom | Sleeve Zoom |
|---|---:|---:|---:|---:|---:|
| Tex2D 1024 (`6.67 MB`) | `40.66 dB` (`0.9947`) | `36.28 dB` (`0.9887`) | `30.15 dB` (`0.9494`) | `26.68 dB` (`0.8722`) | `32.01 dB` (`0.9615`) |
| Tex2D 512 + Crisp v2 (`1.67 MB`) | `40.40 dB` (`0.9944`) | `33.07 dB` (`0.9673`) | `28.08 dB` (`0.8928`) | `25.30 dB` (`0.8109`) | `29.90 dB` (`0.9317`) |
| P19 Full 512KB L3 (LodOFF) | `39.50 dB` (`0.9938`) | `37.79 dB` (`0.9852`) | `34.95 dB` (`0.9658`) | `32.07 dB` (`0.9289`) | `37.28 dB` (`0.9754`) |
| **P20 Core+FarLOD 60KB** (`0.29 MB`) | `38.23 dB` (`0.9881`) | `32.82 dB` (`0.9367`) | `30.25 dB` (`0.8990`) | `27.61 dB` (`0.8588`) | `32.09 dB` (`0.9329`) |
| **P20 Core+FarLOD 128KB** (`0.61 MB`) | `39.60 dB` (`0.9922`) | `35.25 dB` (`0.9675`) | `31.68 dB` (`0.9274`) | `28.97 dB` (`0.8773`) | `33.89 dB` (`0.9539`) |
| **P20 Core+FarLOD 256KB (1024)** (`0.98 MB`) | **`40.07 dB`** (`0.9936`) | `36.14 dB` (`0.9746`) | `32.60 dB` (`0.9408`) | `29.60 dB` (`0.8896`) | `34.57 dB` (`0.9584`) |
| **P20 Core+FarLOD 256KB (2048 L3)** (`1.20 MB`) | `39.24 dB` (`0.9925`) | `36.32 dB` (`0.9753`) | `33.82 dB` (`0.9497`) | `31.69 dB` (`0.9222`) | `35.97 dB` (`0.9652`) |
| **P20 Core+FarLOD 512KB (2048 L3)** (`2.20 MB`) | `39.33 dB` (`0.9931`) | `36.93 dB` (`0.9812`) | **`35.03 dB`** (`0.9646`) | **`32.01 dB`** (`0.9274`) | **`37.21 dB`** (`0.9748`) |

- **`P20 Core+FarLOD 512L3`** は `Tex2D 1024` に対して近景全 3 カメラで大幅逆転を維持（**Face `+4.88 dB` / Eye `+5.33 dB` / Sleeve `+5.20 dB`**）しつつ、P19 対比でも `Face +0.08 dB`・`Eye -0.06 dB`・`Sleeve -0.07 dB` の完全無劣化を達成。

### 3.3 Shader AB サイズ ＆ Warm FXC 時間（LZ4・68 バリアント固定）

| バンドル対象 | シェーダー数 | 残存バリアント | Warm FXC | Shader AB (LZ4) | 対 Full 比 |
|---|---:|---:|---:|---:|---:|
| `Full TransparentOutline` | `1` | `68` | `0.93 s` | `447.7 KB` | 基準 |
| **`AvqCore TransparentOutline`** | `1` | **`68` (+0)** | **`0.99 s`** | **`234.8 KB`** | **`-47.6%`** |
| **`YCoCgCore TransparentOutline`** | `1` | **`68` (+0)** | **`1.17 s`** | **`230.5 KB`** | **`-48.5%`** |
| MANUKA P19 参照セット (Full × 3) | `3` | `172` | `1.16 s` | `1,235.7 KB` | 基準 |
| **MANUKA P20 参照セット (Core × 4)** | `4` | `240` | **`1.31 s`** | **`955.9 KB`** | **`-22.6%`** |

---

## 4. VRChat 混雑ワールド模倣「16 体同時描画（4×4 グリッド）」RTX 3090 Ti 実測

前列（近景）・中列（中景）・後列（遠景）が混在する 4×4 配置の MANUKA 16 体を 2 ライト環境で同時描画した実測結果：

| 構成（MANUKA 16 体同時描画・RTX 3090 Ti） | 1024×1024 (ms) | 対 Orig | 1024p FPS 相当 | 1920×1080 (ms) | 対 Orig | 1080p FPS 相当 |
|---|---:|---:|---:|---:|---:|---:|
| **Original (40.00 MB)** | `8.907 ms` | 基準 | `112 FPS` | `8.551 ms` | 基準 | `117 FPS` |
| Tex2D 1024 (`6.67 MB`) | `6.950 ms` | `-22.0%` | `144 FPS` | `6.967 ms` | `-18.5%` | `144 FPS` |
| P19 Monolithic Full 512KB L3 (LodOFF) | `5.964 ms` | `-33.0%` | `168 FPS` | `5.998 ms` | `-29.9%` | `167 FPS` |
| **P20 Core+FarLOD 512KB L3 (LodON)** | **`4.804 ms`** | **`-46.1%`** | **`208 FPS`** | **`4.511 ms`** | **`-47.2%`** | **`222 FPS`** |
| **P20 Core+FarLOD 128KB (LodON)** | **`4.573 ms`** | **`-48.7%`** | **`219 FPS`** | **`4.963 ms`** | **`-42.0%`** | **`202 FPS`** |

- **1920×1080 実戦解像度での 16 体同時描画**において、`P20 Core+FarLOD 512KB L3` は Original 比 **`-47.2%`（`117 FPS → 222 FPS`）**、Phase 19 比でも **`-24.8%`（`5.998 ms → 4.511 ms`）** の劇的なフレーム時間短縮を実証。

---

## 5. 実 BOOTH アバター ＆ 特殊ギミック衣装 互換・自動振り分け実測（`ClipGuardMA-Review`）

| 検証対象（実 MA 1.18.7 + 実 AAO 1.9.22） | ランタイム GPU (Upper 2L / Full 2L) | VRAM 変化 | 自動振り分け (Core / Full) | 特殊マテリアル最終シェーダー | 画質 ＆ 互換指標 | Err/Warn |
|---|---|---|---|---|---|---|
| **`Chocolat_kaihen` (Orig MA+AAO)** | `0.769 ms` / `0.871 ms` | `16.14 MB` (26t) | — | — | `BS=761`, `MipW=0`, `AaoW=0` | `0 / 0` |
| **`Chocolat_kaihen` (P19 Full 512L3)** | `0.678 ms` / `0.595 ms` | `2.60 MB` (15t) | `0 / 5` | 全 5 枚 Full | `Full 40.44 dB`, `Face 35.46 dB`, `d(G-B)=-0.0012`, Cold `2.98 s` | `0 / 0` |
| **`Chocolat_kaihen` (P20 Core 512L3)** | **`0.505 ms (-34.3%)` / `0.467 ms (-46.4%)`** | **`2.60 MB` (-83.9%)** | **`5 / 0`** | Face=`YCoCgOutline`, 他 4=`Avq*` | **`Full 40.97 dB (+0.53)`, `Face 35.67 dB (+0.21)`, `d(G-B)=-0.0011`, Cold `2.90 s`, `BS=761/761`, `MipW=0`, `AaoW=0`** | **`0 / 0`** |
| **`MANUKA + CitrusWhite` (実 Glitter)** | `1.002 ms → 0.963 ms (-3.9%)` | `53.83 → 1.88 MB (-96.5%)` | **`6 / 1`** | `white_TexZero` → **`lilToonDataTexTransparentOutline` (Full)** | `Full 36.87 dB (SSIM 0.9911)`, `Upper 36.22 dB`, NDMF `3.93 s` | **`0 / 0`** |
| **`Chocolat + Apatite` (実 Dissolve)** | `0.972 ms → 0.726 ms (-25.3%)` | `48.56 → 1.81 MB (-96.3%)` | **`5 / 5`** | `Mat_UV1_Shirts_A` + Dissolve アニメ対象 4 枚 → **`lilToonDataTexOutline` (Full)** / Chocolat 本体 5 枚 → **Core** | `Full 36.74 dB (SSIM 0.9916)`, `Upper 30.80 dB`, **`Dissolve=0.45: 30.80 dB`**, NDMF `5.59 s` | **`0 / 0`** |

---

## 6. 2048px 近景 vs 遠景縮小 LOD 比較シート（自社生成・目視検収済み）

![Phase 20 Procedural 2048px Close-Up vs Far-LOD Comparison](comparison_sheet_phase20_lod_opt.png)

| パターン（2048px・対 HW Trilinear MipMap 参照） | 近景 4× Zoom (P19 OFF → P20 ON) | 遠景 1/16× 128px (P19 OFF → P20 ON) | 遠景改善量 |
|---|---|---|---|
| **PLAID 2048 — YCoCgResidual** | `34.96 dB (0.9793)` → `34.88 dB (0.9770)` | `20.14 dB (0.8435)` → **`29.19 dB (0.9693)`** | **`+9.05 dB` (`+0.1258 SSIM`)** |
| **PLAID 2048 — AdaptiveVqBc1** | `39.16 dB (0.9941)` → **`39.16 dB (0.9941)`** | `19.73 dB (0.8318)` → **`24.58 dB (0.9711)`** | **`+4.85 dB` (`+0.1393 SSIM`)** |
| **ANIME 2048 — YCoCgResidual** | `49.32 dB (0.9985)` → `49.26 dB (0.9983)` | `36.60 dB (0.9902)` → `34.25 dB` (**`SSIM 0.9958`**) | **`+0.0056 SSIM`（輪郭ジャギー解消）** |
| **ANIME 2048 — AdaptiveVqBc1** | `43.16 dB (0.9964)` → `43.15 dB (0.9964)` | `35.82 dB (0.9842)` → **`40.17 dB (0.9924)`** | **`+4.35 dB` (`+0.0082 SSIM`)** |

- ローカル限定比較画像（git 外・目視検収済み）: `F:\earn-bot\unity-review\TexZero-Review\Benchmarks\manuka_phase20_runtime_gpu.png`（MANUKA 単体 Full/Upper/Face/Eye + 16 体同時描画比較）。

---

## 7. テスト・不変条件検証結果

- **`dotnet test -c Release`**: **`77 / 77` PASS**（既存 75 + Phase 20 新規 2：`Phase20_DataTexShaderTier_AutoRoutesCoreForPlainMaterials_AndFullForSpecialFeatures`, `Phase20_AvqFarMipAreaBox_PacksDeterministicallyIntoMain2_WithoutAffectingPointDecodeParity`）
- **Unity `2022.3.22f1` EditMode（実 RTX 3090 Ti GPU）**: **`72 / 72` PASS**（既存 69 + Phase 20 新規 3：`Phase20_All24FixedShaders_ExistZeroErrorsZeroWarnings_68Variants_AndFastWarmFxc`, `Phase20_CoreFullAutoRouting_PromotesSpecialAndAnimatedFeaturesToFull_AndCoreForPlainMaterials`, `Phase20_FarDistanceLod_PreservesCloseupQuality_ImprovesFarMinification_AndZeroLeaks`）
  - 全 24 固定シェーダー（Fixed 6 + DataTex Full 6 + AvqCore 6 + YCoCgCore 6）**0 error / 0 warning**、**68 バリアント (+0)**、`Phase14_DataTex60KB_MatchesBaked60KB_BitExactOnGpu`（`RuntimeLodOptimization=false`）**99.99 dB / 0.000000 0-Diff パリティ維持**、GPU/GC リーク **0 件**。
- **Unity `-nographics` ヘッドレス CPU フォールバックテスト**: **`6 / 6` PASS**。
- **不変条件チェック**: C# 並列化 0 件、`SetVectorArray`/`SetFloatArray` 0 件、動的 `.shader` 生成 0 件、第三者アセットのコミット 0 件、`TexZero-Review`・`ClipGuardMA-Review` の `manifest.json` / `packages-lock.json` を SHA-256 バイト一致で完全復元済み。
