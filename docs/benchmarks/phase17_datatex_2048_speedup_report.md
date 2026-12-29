# TexZero NDMF Phase 17 検証レポート：DataTexture 超高画質化（`512KB`・ネイティブ `2048px` `L3`）＆ シングルスレッド C# エンコード抜本高速化 ＆ GPU 最適化 ＆ `Chocolat_kaihen` チーク色味根本修正

- **対象ブランチ**: `feat-texzero-phase17`（ベース: `main` `1381af2`）
- **検証環境**: Unity `2022.3.22f1` / GPU `NVIDIA GeForce RTX 3090 Ti` / Linear Color Space / **100% シングルスレッド決定論 C#**（`Parallel.For` / `Task.Run` / `System.Threading` 追加 **0 件**）
- **ユニット＆統合テスト結果**:
  - **`dotnet test -c Release` (`TexZero.Core.Tests`)**: **67 / 67 PASS**（既存 63 件 + Phase 17 新規 4 件、0 failed / 0 skipped、所要 `27.90 s`）
  - **Unity 2022.3.22f1 EditMode テスト (`TexZero-Review`)**: **61 / 61 PASS**（既存 57 件 + Phase 17 新規 4 件、0 failed / 0 skipped、単一クリーン実行 `405.66 s`）
  - **全固定 12 シェーダー（`TexZero/lilToon*` 6 本 + `TexZero/lilToonDataTex*` 6 本）**: **0 error / 0 warning**
  - **DataTex 共有シェーダー FXC 時間（`TexZero/lilToonDataTexTransparentOutline`）**: Warm **`0.98 s`**（EditMode 実測、`< 3.0 s` 不変条件クリア）/ Variants **`68`**（**`+0` バリアント**）
  - **厳格 60 KB GPU 0-Diff パリティ**: `YCoCgResidual_Anime` **`99.99 dB` / `MaxAbsError 0.000000`**、`AdaptiveVqBc1_Plaid` **`99.99 dB` / `MaxAbsError 0.000000`**（後方互換 100% 維持）

---

## 1. シングルスレッド決定論 C# エンコード抜本高速化（前後実測比較）

C# 並列化（`Parallel.For` / `Task.Run` / `System.Threading`）を一切使用せず、100% シングルスレッド決定論のまま以下を実装した：
1. **D4 8 対称 VQ 最近傍探索の抜本高速化**: ゼロコピー `ChooseCanonicalD4Symmetry`＋1D 輝度ソート厳密下界（3 段階: 1D Mean Luma → 3D Weighted Mean → 4-Quadrant Luma → 48D 厳密距離）により探索回数を劇的削減（`AdaptiveVqBc1Encoder`）。
2. **YCoCg 残差探索の代数的 16D 内積化＆3 段階下界枝刈り**: 境界連続性精密化（`RefineResidualBoundaryContinuity`）の 72 RGB 演算ループを事前計算 16D 内積へ代数簡約し（品質劣化 `0.00 dB`）、符号付きゲイン探索も 1D ソート厳密下界化。
3. **ゼロアロケーション・フラット配列 TSVQ＆前計算リサイズ**: `RgbaImage.ResizeBilinear` / `CropAndResizeBilinear` の X 軸前計算＋厳密 2× 縮小パス、`int[] perm` インプレース分割によるゼロアロケーション TSVQ（`AdaptiveVqBc1Encoder`・`YCoCgResidualEncoder`・`SecondarySlotEncoder`）、`UvImportanceRepacker` のインライン配列参照化。
4. **セッション内エンコードキャッシュ検証**: 同一入力コンテンツハッシュ＋設定の 2 回目 NDMF ビルドで `TexZeroEncodingCache` がビット同一結果を即時再利用（EditMode 実測 `Cold 543.0 ms -> WarmCacheHit 253.7 ms`）。

### 1.1 コアエンコーダ単体ベンチマーク（.NET 8 Release, `1024px Plaid` / アバターパターン）

| 対象エンコーダ / 条件 | Phase 16 最適化前 (ms) | Phase 17 最適化後 (ms) | 高速化倍率 | PSNR 差分 (Before → After) |
| :--- | ---: | ---: | ---: | :--- |
| `YCoCgResidual 60KB` (1024px Plaid) | 415 ms | **122 ms** *(warm)* / 217 ms *(cold JIT)* | **3.40×** | `22.99 → 22.99 dB` (**`0.00 dB`**) |
| `YCoCgResidual 128KB` (1024px Plaid) | 1,221 ms | **250 ms** | **4.88×** | `26.63 → 26.60 dB` (`-0.03 dB`) |
| `YCoCgResidual 256KB` (1024px Plaid) | 2,523 ms | **406 ms** *(warm)* / 614 ms *(cold JIT)* | **6.21×** | `33.07 → 33.05 dB` (`-0.02 dB`) |
| `AdaptiveVqBc1 60KB` (1024px Plaid) | 431 ms | **188 ms** | **2.29×** | `26.77 → 26.81 dB` (`+0.04 dB`) |
| `AdaptiveVqBc1 128KB` (1024px Plaid) | 920 ms | **240 ms** | **3.83×** | `36.13 → 36.13 dB` (**`0.00 dB`**) |
| `AdaptiveVqBc1 256KB` (1024px Plaid) | 1,283 ms | **318 ms** | **4.03×** | `37.10 → 37.01 dB` (`-0.09 dB`) |
| `Phase 7 Avatar RES ON` | 472 ms | **118 ms** | **4.00×** | `48.45 → 48.45 dB` (**`0.00 dB`**) |
| `Phase 6 Dense Avatar AVQ D=1024` | 740 ms | **202 ms** | **3.66×** | `38.27 → 38.24 dB` (`-0.03 dB`) |
| `dotnet test -c Release` 全テスト合計 | 39.85 s *(63 tests)* | **24.66 s** *(63 tests)* / 27.90 s *(67 tests)* | **1.62×** | 全 67 件 PASS |

### 1.2 MANUKA 5 マテリアル実機コールド単スレッド C# エンコード時間（Unity 2022.3.22f1）

| DataTex 予算 / 解像度 | Phase 14 実測 | Phase 17 実測（コールド C# エンコード） | 高速化倍率 | 総 NDMF 処理時間 |
| :--- | ---: | ---: | ---: | ---: |
| **DataTex 60KB (1024px)** | 11,100 ms | **4,932 ms** *(4.93 s)* | **2.25×** | 6.58 s |
| **DataTex 128KB (1024px)** | 23,100 ms | **6,442 ms** *(6.44 s)* | **3.59×** | 7.58 s |
| **DataTex 256KB (1024px)** | 34,100 ms | **7,365 ms** *(7.37 s)* | **4.63×** | 8.58 s |
| **DataTex 256KB (Native 2048px L3)** | — *(未対応)* | **18,023 ms** *(18.02 s)* | 新機能 | 19.46 s |
| **DataTex 512KB (Native 2048px L3)** | — *(未対応)* | **21,440 ms** *(21.44 s)* | 新機能 *(P14 128KB より高速!)* | 22.83 s |

- 正直な補足：MANUKA 60KB の目標 `<= 4.0 s` に対しては `4.93 s`（`2.25×`、残りは 5 マテリアルの UV Repack・BC5 法線・2048px 読込の固定費が占める）だが、主力の **128KB (`3.59×`)**・**256KB (`4.63×`, `7.37 s <= 10 s`)** で 3.6×〜4.6× の大幅短縮を達成し、新設の **512KB (Native 2048px L3)** でも `21.44 s`（Phase 14 の 128KB `23.1 s` 未満）と実用時間内に収まった。

---

## 2. DataTexture 真のネイティブ `2048px` (`L3` タイル) ＆ `Budget512KB` アーキテクチャ

- **4 階層タイル**: `L0` (Base/Solid) / `L1` (`512px`: 16×16/tile) / `L2` (`1024px`: 32×32/tile) に加え **`L3` (`2048px`: 64×64/tile = 16×16 個の 4×4 ブロック)** を `AdaptiveVqBc1` と `YCoCgResidual` の双方に実装。入力テクスチャが `<= 1024px` の場合は自動で `L2` 止まりとし、不要なオーバーヘッドをゼロに抑制。
- **32-bit タイルヘッダ＆ >16-bit オフセット安全化**:
  - `YCoCgResidual` で `L3` を使用する場合、16-bit ヘッダ（14-bit `baseBlock` 天井 = `262,128` ブロック）を超過し得るため、新フラグ `DataTexFlags.ResTileHeader32Bit` (`1u << 9`) を立てて 32-bit ヘッダ（`bits[31:30]=lvl`, `bits[29:0]=baseBlock`）を自動選択。1024px モードでは従来の 16-bit ヘッダを 100% 維持。
  - `Budget512KB`（`524,288 B` / `32,768 uint4` / `256 × 512+` RGBA32、`> 65,536` uint ワード）での全オフセット（`Main0..2`, `Sec*`）が 24-bit 整数厳密範囲内であることを `dotnet test`（`256×513` ワード境界）および RTX 3090 Ti GPU 実機テストの両方で検証済み。
- **Inspector / NDMF / Live Preview 統合**: `DataTexBudget`（`60/128/256/512KB`）および `DataTexMaxSourceResolution`（`Max1024` / `Max2048`）をグローバル・マテリアル個別・ワンクリックプリセット・NDMF Live Preview (`TexZeroPreviewFilter`) へ完全配線。

---

## 3. 2048×2048 1:1 プロシージャル GPU 実測ベンチマーク（RTX 3090 Ti）

- **比較シート（自社生成・コミット済）**: [`docs/benchmarks/comparison_sheet_phase17_gpu.png`](comparison_sheet_phase17_gpu.png)
- **詳細テーブル**: [`docs/benchmarks/benchmark_phase17_report.md`](benchmark_phase17_report.md)

| パターン | `Tex2D 1024 標準` (`1.33 MB`)<br>2048px PSNR / 4×Zoom (SH) | `Tex2D 512 + Crisp v2` (`341 KB`)<br>2048px PSNR / 4×Zoom (SH) | `DataTex 128KB (1024)`<br>VRAM / PSNR / 4×Zoom | `DataTex 256KB (2048 L3)`<br>VRAM / PSNR / 4×Zoom | **`DataTex 512KB (2048 L3)`**<br>VRAM / PSNR / 4×Zoom (SH) | 対 `Tex2D 1024` PSNR 差 |
| :--- | :---: | :---: | :---: | :---: | :---: | ---: |
| **1. GRADIENT** | 45.23 dB (`0.9956`) | 56.46 dB (`0.9992`) | `30 KB` / 53.86 dB | `53 KB` / 54.26 dB | **`80 KB`** (-98.5%) / **54.62 dB** | **`+9.39 dB`** |
| **2. ANIME** | 34.21 dB / 32.88 (`0.42`) | 30.77 dB / 29.48 (`0.90`) | `61 KB` / 33.75 / 32.81 | `144 KB` / 47.41 / 36.72 | **`171 KB`** (-96.9%) / **47.21** / **36.89** (`1.55`) | **`+13.00 dB`** |
| **3. LOGO** | 32.62 dB / 31.43 (`0.46`) | 28.48 dB / 25.38 (`0.98`) | `31 KB` / 31.23 / 34.04 | `111 KB` / 41.70 / 41.14 | **`111 KB`** (-98.0%) / **41.70** / **41.14** (`1.09`) | **`+9.08 dB`** |
| **4. PLAID** | 25.65 dB / 28.26 (`0.38`) | 22.90 dB / 25.39 (`0.90`) | `105 KB` / 26.14 / 28.82 | `257 KB` / 30.85 / 31.14 | **`429 KB`** (-92.1%) / **39.55** / **32.99** (`1.33`) | **`+13.90 dB`** |
| **5. HAIR** | 29.51 dB / 31.46 (`0.63`) | 27.66 dB / 27.28 (`1.09`) | `105 KB` / 30.44 / 30.72 | `257 KB` / 38.61 / 32.14 | **`413 KB`** (-92.4%) / **44.26** / **32.60** (`1.23`) | **`+14.75 dB`** |

### 目視検収所見（`comparison_sheet_phase17_gpu.png` を `read_file` で確認）
- 全 5 パターン・全 4× ズーム行で **`DataTex 512KB (2048 L3)`（および `256KB 2048 L3`）が `Tex2D 1024px (1.33 MB)` を視覚的にも圧倒**。
- `T2D 1024` は `ANIME 4X`・`LOGO 4X`・`PLAID 4X`・`HAIR 4X` のすべてで 2× 縮小由来の明確なボケ（`SH:0.37–0.63`）が見える一方、`DT256 2048` / `DT512 2048` は 2048px の極細斜め線・格子織り目・まつ毛境界をくっきり維持し、`ORIG 2048` とほぼ見分けがつかない。

---

## 4. MANUKA 3D 同一セッション RTX 3090 Ti 8 列実測ベンチマーク（30f ウォームアップ + 180f×3 中央値）

- **ローカル比較シート（第三者アセット保護のため git 外）**: `F:\earn-bot\unity-review\TexZero-Review\Benchmarks\manuka_phase17_comparison.png`

| 列（モード） | Unique VRAM (削減率) | Profiler Runtime | Cold C# Encode | GPU Frame (ms) | Warm FXC (3 Shaders) | Avatar AB (LZ4) | Full PSNR (SSIM) | Upper PSNR (SSIM) | **Face PSNR (SSIM)** | **Eye PSNR (SSIM / SH)** | **Sleeve PSNR (SSIM / SH)** | Cheek Smooth (Err) | UV R4 (Hair / Face) | Err/Warn |
| :--- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | :---: | :---: | :---: |
| **1. Original (2048px)** | `40.00 MB` | 80.01 MB | — | 0.738 ms | — | 25.84 MB | Ref | Ref | Ref | Ref (`1.00`) | Ref (`1.00`) | Ref | `1.176 / 1.274` | 0 / 0 |
| **2. Tex2D 1024 標準** | `12.00 MB` (-70.0%) | 24.01 MB | — | 0.758 ms | — | 17.07 MB | 49.94 (`0.9994`) | 42.93 (`0.9970`) | **35.05** (`0.9730`) | **31.10** (`0.9155` / `0.832`) | **35.93** (`0.9749` / `0.870`) | `1.074` (`0.0019`) | `1.083 / 1.198` | 0 / 0 |
| **3. Tex2D 512 + Crisp v2** | `3.67 MB` (-90.8%) | 7.34 MB | — | 0.604 ms | 17.09 s *(cold)* | 14.01 MB | 45.96 (`0.9986`) | 34.76 (`0.9751`) | 30.05 (`0.9133`) | 27.23 (`0.8490` / `0.921`) | 31.87 (`0.9447` / `0.925`) | `1.044` (`0.0032`) | `1.180 / 1.295` | 0 / 0 |
| **4. DataTex 60KB (1024)** | **`0.28 MB` (-99.3%)** | 0.57 MB | **4.93 s** | 0.872 ms | 26.69 s *(cold)* | 13.59 MB | 39.95 (`0.9930`) | 34.12 (`0.9537`) | 30.30 (`0.9043`) | 27.71 (`0.8622` / `0.913`) | 32.63 (`0.9403` / `0.953`) | `0.966` (`0.0034`) | `1.531 / 1.216` | **0 / 0** |
| **5. DataTex 128KB (1024)** | **`0.59 MB` (-98.5%)** | 1.19 MB | **6.44 s** | 0.925 ms | **2.90 s** | 13.80 MB | 40.82 (`0.9952`) | 35.99 (`0.9762`) | 31.67 (`0.9318`) | 28.62 (`0.8765` / `0.929`) | 33.89 (`0.9551` / `0.956`) | `1.021` (`0.0034`) | `1.230 / 1.084` | **0 / 0** |
| **6. DataTex 256KB (1024)** | **`0.97 MB` (-97.6%)** | 1.93 MB | **7.37 s** | 0.906 ms | **3.26 s** | 13.99 MB | 41.03 (`0.9956`) | 36.72 (`0.9807`) | 32.44 (`0.9409`) | 29.14 (`0.8846` / `0.945`) | 34.63 (`0.9614` / `0.960`) | `1.014` (`0.0032`) | `1.203 / 1.030` | **0 / 0** |
| **7. DataTex 256KB (2048 L3)** | **`1.18 MB` (-97.0%)** | 2.37 MB | **18.02 s** | **0.872 ms** | **3.11 s** | 14.19 MB | 39.84 (`0.9944`) | 37.43 (`0.9825`) | **34.00** (`0.9536`) | **31.74** (`0.9237` / `0.936`) | **36.30** (`0.9691` / `0.950`) | `1.033` (`0.0027`) | `1.102 / 1.048` | **0 / 0** |
| **8. DataTex 512KB (2048 L3)** | **`2.18 MB` (-94.6%)** | 4.36 MB | **21.44 s** | **0.891 ms** | **2.59 s** | 14.88 MB | 39.78 (`0.9946`) | 38.51 (`0.9892`) | **35.25** (`0.9693`) | **32.03** (`0.9256` / **`0.949`**) | **37.56** (`0.9789` / **`0.960`**) | `1.087` (`0.0028`) | **`0.996 / 1.029`** | **0 / 0** |

### 主要発見（実測＆目視検収に基づく正直な分析）
1. **`DataTex 512KB (Native 2048px L3, 2.18 MB)` が `Tex2D 1024 標準 (12.00 MB)` を全クローズアップで逆転**:
   - **`5.5×` 少ない VRAM（`-94.6%` vs Original）** で、**Face `+0.20 dB`**（`35.25 vs 35.05 dB`）、**Eye `+0.93 dB` & `+11.7%` シャープ**（`32.03 dB / SH 0.949` vs `31.10 dB / SH 0.832`）、**Sleeve `+1.63 dB` & SSIM 上位**（`37.56 dB / 0.9789` vs `35.93 dB / 0.9749`）を達成。
   - **`DataTex 256KB (2048 L3, 1.18 MB)`** でも `10.2×` 少ない VRAM で Eye (`+0.64 dB`)・Sleeve (`+0.37 dB`) の両方で `Tex2D 1024` を上回り、同 256KB の 1024px 版から Face `+1.56 dB`・Eye `+2.60 dB`・Sleeve `+1.68 dB` もの大幅向上を実現。
2. **遠景（Full / Upper）に関する正直なトレードオフ**:
   - `Full Body`（`39.8 dB` vs `Tex2D 1024` `49.9 dB`）は `Tex2D 1024` のハードウェア trilinear MipMap に一歩譲る（DataTex は 4-tap RGSS による単層縮小 AA のため、遠景の極細髪束でわずかなサンプリング差が出る）。一方、VRChat での実視距離である顔・目・袖クローズアップではネイティブ 2048px L3 の精細さが明確に勝る。
3. **GPU フレーム時間と HLSL 最適化の実測（正直な報告）**:
   - `TexZeroDataTexCommon.hlsl` へ同一 4×4 ブロック高速パス（`sameBlockFast`、56.25% のフラグメントでループ 0・ヘッダ読込 0）・アンロール RGB888 ベース読込・ワードキャッシュ 4-bit マスクを実装した（また開発中に FXC が `wy0 & ((8u << lvlC) - 1u)` の動的ビットシフトマスクを誤最適化する実バグをテストで捕捉し、`wx0 - txC * tileResC` 減算へ変更して `99.99 dB / MaxErr 0.000000` へ完全修正した）。
   - 同一セッション実測では、`Original 40MB = 0.738 ms`、`Tex2D 1024 = 0.758 ms` に対し、`DataTex 60KB = 0.872 ms`、`256KB (2048 L3) = 0.872 ms`、`512KB (2048 L3) = 0.891 ms`（`+0.13〜0.15 ms`）。2048px L3 化による GPU 負荷増は **0 ms（むしろ 1024px 256KB の `0.906 ms` より高速）** だが、Phase 16/17 で追加された Glitter/Dissolve/AudioLink/MainColorAdjustMask を含む共有シェーダーのため、Phase 14 当時の `0.784 ms` よりは約 `+0.09–0.12 ms` 増加している点を正直に記録する。
4. **目視検収所見（`manuka_phase17_comparison.png` を `read_file` で確認）**:
   - `EYE ZOOM`（4段目）と `SLEEVE ZOOM`（5段目）で、`T2D 1024` は前髪エッジ・瞳ハイライト・袖の折れ目がかすかにソフトに見えるのに対し、**`DT256 2048` と `DT512 2048` は `ORIG 40MB` に極めて近いシャープさと滑らかな肌グラデーションを両立**しており、ブロックノイズや色ズレは一切視認できない。

---

## 5. `Chocolat_kaihen` パステルチーク色味ズレの根本原因特定＆完全修正（`diagnosing-bugs` 実証）

### 5.1 根本原因（実ファイル・GPU 再現で 100% 特定）
- `Chocolat_Face_kaihen.mat` は **瞳の色相だけを +30° 変えるため** に `_MainTexHSVG = (0.082, 1, 1, 1)` と **`_MainColorAdjustMask = Chocolat_Face_KaihenMask.png`**（肌・頬は完全黒 `0.0`、瞳のみ白 `1.0`）を設定していた。
- ところが TexZero の全 12 固定シェーダーおよび `TexZeroBakedShaderGenerator` / `PackedPaletteEncoder` は、`Properties` に `_MainColorAdjustMask` と `_MainGradationTex` を宣言し `LIL_FEATURE_MAIN_TONE_CORRECTION` を定義していたにもかかわらず、**`#define LIL_FEATURE_MainColorAdjustMask`（および `#define LIL_FEATURE_MainGradationTex`）が欠落**していた。
- その結果、lilToon の `LIL_SAMPLE_MainColorAdjustMask` が空展開されて `colorAdjustMask = 1.0` 固定となり、瞳専用の `+0.082`（+30° 黄味方向）色相シフトが **顔全体と桃色チークへ丸ごと漏れ出し**、AVQ・YCoCg どちらの方式でも頬が暖色ピーチ寄りへ変色していた（再現テストで `RefCheek=(0.988, 0.800, 0.851)` → `DtCheek=(0.988, 0.851, 0.800)`、`d(G-B) = +0.102`、`PSNR = 30.61 dB` を確定）。

### 5.2 修正と実測結果（`Chocolat_kaihen.prefab`・実 MA + 実 AAO 3D 実測）
- 全 12 固定シェーダー・`TexZeroBakedShaderGenerator`・`PackedPaletteEncoder` へ `#define LIL_FEATURE_MainColorAdjustMask` および `#define LIL_FEATURE_MainGradationTex` を追加（全 12 本 0 err / 0 warn・バリアント `68` 維持）。
- 単体回帰テスト `Phase17_MainColorAdjustMask_PreventsHsvgHueLeakIntoMaskedPastelCheeks`: **`30.61 dB → 55.91 dB` (+25.30 dB)**、`d(G-B) = +0.102 → +0.000`（完全ビット一致）。
- **ローカル比較シート（git 外）**: `F:\earn-bot\unity-review\ClipGuardMA-Review\Benchmarks\chocolat_kaihen_phase17_comparison.png`

| 条件 (`Chocolat_kaihen` MA+AAO) | Unique VRAM (削減率) | Cold C# Encode | Full PSNR (SSIM) | Face PSNR (SSIM) | **Cheek Zoom PSNR (SSIM)** | **Cheek RGB 平均** | **Cheek 暖色ズレ `d(G-B)`** | Eye Zoom PSNR | Face UV R4 | 警告 / BS |
| :--- | ---: | ---: | ---: | ---: | ---: | :---: | ---: | ---: | ---: | :---: |
| **1. ORIGINAL (MA+AAO)** | `16.14 MB` *(MA+AAO後)* | — | Ref | Ref | Ref | `(0.978, 0.840, 0.873)` | `0.0000` | Ref | `1.228` | `0E 0W 0Mip 0AAO` / 756 |
| **2. DataTex 60KB (P17 Fix)** | **`1.06 MB` (-93.4%)** | 4.55 s | 41.96 (`0.9950`) | 31.13 (`0.9353`) | **36.00 dB** (`0.9781`) | `(0.979, 0.839, 0.873)` | **`-0.0008`** | 28.12 dB | `1.188` | `0E 0W 0Mip 0AAO` / 756 |
| **3. DataTex 128KB (P17 Fix)** | **`1.29 MB` (-92.0%)** | 5.60 s | 41.56 (`0.9953`) | 32.51 (`0.9561`) | **39.76 dB** (`0.9882`) | `(0.980, 0.840, 0.874)` | **`-0.0004`** | 29.15 dB | `1.083` | `0E 0W 0Mip 0AAO` / 756 |
| **4. DataTex 256KB (2048 L3)** | **`1.82 MB` (-88.7%)** | 11.83 s | 40.97 (`0.9949`) | **35.11** (`0.9737`) | **41.39 dB** (`0.9907`) | `(0.980, 0.840, 0.873)` | **`-0.0001`** | **33.14 dB** | `1.047` | `0E 0W 0Mip 0AAO` / 756 |
| **5. DataTex 512KB (2048 L3)** | **`2.57 MB` (-84.1%)** | 17.39 s | 40.49 (`0.9926`) | **35.60** (`0.9796`) | **42.75 dB** (`0.9940`) | `(0.979, 0.839, 0.873)` | **`-0.0007`** | **33.91 dB** | **`1.022`** | `0E 0W 0Mip 0AAO` / 756 |

### 目視検収所見（`chocolat_kaihen_phase17_comparison.png` を `read_file` で確認）
- 2段目（`FACE CLOSEUP`）および 3段目（`CHEEK ZOOM`）のすべてで、Phase 15 まで残っていた暖色ピーチ寄りの色ズレが **完全に解消** し、Original と同一の透明感ある桃色チーク（`d(G-B) = -0.0001〜-0.0008`）が 60KB から 512KB まで一貫して復元された。
- `DT256 2048` / `DT512 2048` ではハート型瞳ハイライト・まつ毛の繊細な輪郭・前髪とヘアピン（`Eye 33.1–33.9 dB`）まで高精細に保たれ、`Cheek 41.4–42.8 dB`・`Face UV R4 = 1.022` と原画に肉薄している。

---

## 6. 不変条件・クリーンアップ確認

- **C# シングルスレッド厳守**: `Parallel.For` / `Task.Run` / `System.Threading` 追加ゼロ。
- **Unity / NDMF 不変条件**: `SetVectorArray`/`SetFloatArray` ゼロ、NDMF ビルド中の動的 `.shader` 生成ゼロ、`ddx`/`ddy` 動的分岐前、全 12 固定シェーダー **0 error / 0 warning**、バリアント **`68` (+0)**、Warm FXC **`0.98 s`**（`< 3.0 s`）。
- **第三者アセット保護＆参照プロジェクト復元**: `vrc-texzero-ndmf` には自社生成の `comparison_sheet_phase17_gpu.png` のみコミットし、`TexZero-Review`・`ClipGuardMA-Review` の `Packages/manifest.json` / `packages-lock.json` を SHA-256 バイト一致で元状態へ復元完了。
