# TexZero NDMF Phase 18 Procedural 2048x2048 CPU vs GPU ComputeShader Benchmark Report

- Unity Version: `2022.3.22f1` | Color Space: `Linear` | GPU: `NVIDIA GeForce RTX 3090 Ti`
- Active GPU Accelerator: `GPU Compute (NVIDIA GeForce RTX 3090 Ti)` (Available=`True`)
- Native Evaluation Basis: **`2048x2048` (1:1 GPU Render & 1:1 PSNR/SSIM/Sharpness)** | Reference VRAM: **`5.33 MB`**
- Comparison Sheet: `docs/benchmarks/comparison_sheet_phase18_gpu_encode.png`

## 1. 2048x2048 Procedural CPU Single-Threaded vs GPU ComputeShader Comparison
| Pattern | Condition | Routing | CPU Encode (ms) | GPU Encode (ms) | Speedup | CPU 2048 PSNR (SSIM) | GPU 2048 PSNR (SSIM) | PSNR Diff (GPU-CPU) | CPU 4x Zoom PSNR (SH) | GPU 4x Zoom PSNR (SH) | VRAM (KB) | GPU Determinism |
| :--- | :--- | :--- | ---: | ---: | ---: | :---: | :---: | ---: | :---: | :---: | ---: | :---: |
| 1. GRADIENT | `DataTex 128KB (1024)` | `YCoCgResidualDataTex` | 246.8 | **226.1** | **1.09x** | 53.86 (`0.9992`) | **53.86** (`0.9992`) | `+0.00 dB` | — | — | 30.0 | — |
| 1. GRADIENT | `DataTex 256KB (2048 L3)` | `YCoCgResidualDataTex` | 446.6 | **480.8** | **0.93x** | 54.26 (`0.9992`) | **54.26** (`0.9992`) | `+0.00 dB` | — | — | 53.0 | — |
| 1. GRADIENT | `DataTex 512KB (2048 L3)` | `YCoCgResidualDataTex` | 502.7 | **566.6** | **0.89x** | 54.62 (`0.9992`) | **54.62** (`0.9992`) | `+0.00 dB` | — | — | 80.0 | 100% BIT-EXACT |
| 2. ANIME | `DataTex 128KB (1024)` | `YCoCgResidualDataTex` | 409.9 | **258.8** | **1.58x** | 33.75 (`0.9913`) | **33.74** (`0.9913`) | `-0.01 dB` | 32.81 (`1.02`) | 32.62 (`1.01`) | 61.0 | — |
| 2. ANIME | `DataTex 256KB (2048 L3)` | `YCoCgResidualDataTex` | 970.6 | **509.0** | **1.91x** | 47.41 (`0.9982`) | **47.37** (`0.9982`) | `-0.04 dB` | 36.72 (`1.59`) | 36.76 (`1.58`) | 144.0 | — |
| 2. ANIME | `DataTex 512KB (2048 L3)` | `YCoCgResidualDataTex` | 865.6 | **524.2** | **1.65x** | 47.21 (`0.9973`) | **47.20** (`0.9973`) | `-0.02 dB` | 36.89 (`1.55`) | 36.81 (`1.55`) | 171.0 | 100% BIT-EXACT |
| 3. LOGO | `DataTex 128KB (1024)` | `AdaptiveVqBc1DataTex` | 386.6 | **186.6** | **2.07x** | 31.23 (`0.9923`) | **31.26** (`0.9924`) | `+0.03 dB` | 34.04 (`1.03`) | 34.04 (`1.03`) | 35.0 | — |
| 3. LOGO | `DataTex 256KB (2048 L3)` | `AdaptiveVqBc1DataTex` | 1339.4 | **458.5** | **2.92x** | 41.70 (`0.9983`) | **41.77** (`0.9983`) | `+0.07 dB` | 41.14 (`1.09`) | 43.04 (`1.08`) | 124.0 | — |
| 3. LOGO | `DataTex 512KB (2048 L3)` | `AdaptiveVqBc1DataTex` | 1244.1 | **475.1** | **2.62x** | 41.70 (`0.9983`) | **41.77** (`0.9983`) | `+0.07 dB` | 41.14 (`1.09`) | 43.04 (`1.08`) | 124.0 | 100% BIT-EXACT |
| 4. PLAID | `DataTex 128KB (1024)` | `AdaptiveVqBc1DataTex` | 1151.5 | **213.7** | **5.39x** | 26.14 (`0.9468`) | **26.04** (`0.9452`) | `-0.10 dB` | 28.82 (`0.81`) | 28.41 (`0.83`) | 105.0 | — |
| 4. PLAID | `DataTex 256KB (2048 L3)` | `AdaptiveVqBc1DataTex` | 3053.2 | **498.0** | **6.13x** | 30.85 (`0.9799`) | **30.55** (`0.9775`) | `-0.30 dB` | 31.14 (`1.16`) | 30.97 (`1.17`) | 257.0 | — |
| 4. PLAID | `DataTex 512KB (2048 L3)` | `AdaptiveVqBc1DataTex` | 4663.1 | **692.7** | **6.73x** | 39.55 (`0.9980`) | **38.81** (`0.9959`) | `-0.74 dB` | 32.99 (`1.32`) | 32.87 (`1.34`) | 429.0 | 100% BIT-EXACT |
| 5. HAIR | `DataTex 128KB (1024)` | `AdaptiveVqBc1DataTex` | 1013.4 | **255.7** | **3.96x** | 30.44 (`0.9720`) | **30.46** (`0.9731`) | `+0.02 dB` | 30.72 (`1.08`) | 30.84 (`1.07`) | 105.0 | — |
| 5. HAIR | `DataTex 256KB (2048 L3)` | `AdaptiveVqBc1DataTex` | 3147.3 | **582.5** | **5.40x** | 38.61 (`0.9912`) | **38.42** (`0.9900`) | `-0.19 dB` | 32.14 (`1.19`) | 32.34 (`1.20`) | 257.0 | — |
| 5. HAIR | `DataTex 512KB (2048 L3)` | `AdaptiveVqBc1DataTex` | 5139.7 | **680.6** | **7.55x** | 44.26 (`0.9938`) | **44.04** (`0.9940`) | `-0.23 dB` | 32.60 (`1.23`) | 32.38 (`1.21`) | 413.0 | 100% BIT-EXACT |
