# JexAi — Aircraft Surface Defect Detection System

[![.NET 10](https://img.shields.io/badge/.NET-10.0-512BD4?logo=dotnet)](https://dotnet.microsoft.com/)
[![C#](https://img.shields.io/badge/C%23-14.0-239120?logo=csharp)](https://learn.microsoft.com/dotnet/csharp/)
[![WPF](https://img.shields.io/badge/UI-WPF-0078D4?logo=windows)](https://learn.microsoft.com/dotnet/desktop/wpf/)
[![ONNX Runtime](https://img.shields.io/badge/ONNX_Runtime-1.32.0-005CED?logo=onnx)](https://onnxruntime.ai/)
[![Python](https://img.shields.io/badge/Python-3.12-3776AB?logo=python&logoColor=white)](https://www.python.org/)
[![YOLOv11s](https://img.shields.io/badge/Model-YOLOv11s-111111?logo=pytorch&logoColor=EE4C2C)](https://github.com/ultralytics/ultralytics)
[![Build](https://github.com/Jexoch/JexAi/actions/workflows/build.yml/badge.svg)](https://github.com/Jexoch/JexAi/actions/workflows/build.yml)
[![License: AGPL v3](https://img.shields.io/badge/License-AGPL_v3-blue.svg)](LICENSE)

**JexAi** (`v2.1.1`) is an academic desktop application for detecting five structural and surface defect classes on aircraft skin imagery using object detection. The model is trained in Python (PyTorch / Ultralytics YOLOv11), exported to static ONNX (opset 17), and executed on CPU inside a C# / .NET 10 WPF application using `Microsoft.ML.OnnxRuntime`, `SixLabors.ImageSharp`, and `PDFsharp` (`6.1.1`) with zero Python or GPU runtime dependencies.

> **Status:** Academic school engineering project, not affiliated with any commercial entity. No automated unit test suite is included yet, and the model has **not** been validated or certified for real aviation maintenance or airworthiness decisions.

---

## System Architecture

```text
[Python / PyTorch (CUDA)]                 [ONNX Opset 17 (Static)]             [C# / .NET 10 WPF (CPU)]
Ultralytics YOLOv11s Training  ───►  models/jexai_yolo11s.onnx  ───►  JexAi.Core + JexAi.App
                                     Input  : images  [1, 3, 640, 640]  OnnxRuntime (CPU) + ImageSharp + PDFsharp
                                     Output : output0 [1, 9, 8400]      Zero Python / GPU dependencies
```

- **Training & Verification Scripts (`ml/`):** Dataset audit, CUDA environment check, YOLOv11s training, static ONNX opset 17 export, and reference prediction generation for Python–C# parity checks.
- **Core Inference Library (`src/JexAi.Core` — `net10.0`):**
  - Single reused `InferenceSession` lifecycle via `Microsoft.ML.OnnxRuntime` (`1.32.0`, CPU).
  - Image loading, preprocessing, and box rendering via `SixLabors.ImageSharp` (`3.1.12`) and `SixLabors.ImageSharp.Drawing` (`2.1.*`).
  - Pure C# preprocessing (aspect-preserving letterbox resize, `(114, 114, 114)` gray padding, `0..1` normalization, `NCHW` tensor layout) and postprocessing (`[1, 9, 8400]` tensor decoding, inverse coordinate unscaling, confidence filtering, class-aware IoU, and NMS).
- **Desktop UI & Application Services (`src/JexAi.App` — `net10.0-windows`, WPF):** English interface supporting single-image loading (`Add Photo`), asynchronous inference (`Task.Run`), 2D non-overlapping, edge-clamped labels across the interactive viewport, `Save Annotated` export, and PDF reports (via `AnnotatedImageRenderer`), plus click-to-inspect defect details. No user-adjustable confidence slider is exposed; the core default thresholds (`conf = 0.35`, `iou = 0.45`) are used. Built with `OnnxRuntime`, `ImageSharp`, and MIT-licensed `PDFsharp` (`6.1.1`), the application modules (`src/JexAi.App/Models/`, `src/JexAi.App/Services/`, and `src/JexAi.App/Reporting/`) provide:
  - **SAHI High-Resolution Tiled Scanning (`Deep Scan` via `JexAi.App.Services.TiledDefectScanner`):** For images with `max(width, height) >= 960 px`, slices the image into overlapping `640×640` tiles (`20%` overlap) plus an optional full-image pass, merges all candidates with `YoloPostProcessor.ApplyNms`, and suppresses nested duplicate boxes of the same class via same-class containment filtering. Images smaller than `960 px` run a single standard pass.
  - **Asynchronous Batch Folder Inspection (`Scan Folder` via `JexAi.App.Services.BatchInspectionService`):** Scans `.jpg`, `.jpeg`, `.png`, `.bmp`, and `.webp` images in a folder asynchronously with per-file progress tracking, cancellation support, per-file error handling, and an interactive filmstrip drawer supporting `All / Issues / Pass` filtering.
  - **Engineering PDF Inspection Report Export (`Export PDF` via `JexAi.App.Reporting.PdfReportGenerator`):** Generates monochrome A4 inspection reports using MIT-licensed `PDFsharp` (`6.1.1`) for both single-image inspections and batch folder runs, including executive metrics, class breakdowns, embedded annotated imagery (2D non-overlapping, edge-clamped labels via `AnnotatedImageRenderer`), and paginated defect tables.
- **Installer & Uninstaller (`installer/JexAi.Setup`):** Per-user WPF setup wizard installing to `%LocalAppData%\Programs\JexAi` without administrator privileges, optionally creating a Desktop shortcut, automatically registering Start Menu (`JexAi` and `Uninstall JexAi`) shortcuts, `HKCU\...\App Paths\JexAi.exe`, and Windows Search notifications (`SHChangeNotify`), registering Windows Settings → Apps uninstall support (`--uninstall`), and performing verified zero-leftover removal of all shortcuts, caches, `%TEMP%\.net\JexAi*` extraction folders, and registry entries on uninstall.

---

## Dataset & Class Distribution

In `v2.1.0`, the training and evaluation corpus was expanded to a merged, MD5-deduplicated dataset of **11,796** aircraft surface images in YOLO label format (`train`: 8,309, `valid`: 2,327, `test`: 1,160) containing **27,410** bounding-box annotations across five defect classes, **159** empty negative (defect-free) images (~1.3%), and **0** MD5 cross-split leakage.

| Class ID | Label | `train` | `valid` | `test` | Total | `v2` `AP@50` |
| :---: | :--- | ---: | ---: | ---: | ---: | ---: |
| `0` | `crack` | 6,619 | 1,846 | 890 | 9,355 | 69.7% |
| `1` | `dent` | 6,183 | 1,809 | 922 | 8,914 | 69.5% |
| `2` | `missing-head` | 4,075 | 1,193 | 648 | 5,916 | 41.0% |
| `3` | `paint-off` | 1,719 | 466 | 274 | 2,459 | 52.2% |
| `4` | `scratch` | 552 | 132 | 82 | 766 | 29.2% |

### Dataset Attribution (`CC BY 4.0`)

The merged dataset combines three public Roboflow Universe datasets licensed under **`CC BY 4.0`**:

- **`aircraft-defect-yolo` (v1)** (`CC BY 4.0`): https://universe.roboflow.com/-ovbwn/aircraft-defect-yolo/dataset/1
- **`aircraft-damage-yaked` (v4)** (`CC BY 4.0`): https://universe.roboflow.com/defect-detection-pmykt/aircraft-damage-yaked/dataset/4
- **`aircraft-structural-damage` (v3)** (`CC BY 4.0`): https://universe.roboflow.com/aircraftstructuraldamage/aircraft-structural-damage/dataset/3

---

## Model Training, ONNX Contract & Fair A/B Comparison

Training progressed from a lightweight `v1` baseline (`yolo11n`, 6,785 images) and `v1` `yolo11s` model (6,785 images) to the `v2` `yolo11s` model trained on the merged 11,796-image dataset (`imgsz=640`, `batch=8`, `cos_lr=True`, `patience=15`, 50 epochs, best validation performance at **epoch 50**).

| Run | Architecture | Dataset | Epochs (Best) | `Precision` | `Recall` | `mAP@50` | `mAP@50-95` | Best `F1` (Threshold) |
| :--- | :---: | :---: | :---: | :---: | :---: | :---: | :---: | :---: |
| **Baseline (`v1`)** | `yolo11n` | 6,785 imgs | 30 (30) | 76.6% | 58.2% | 64.2% | 36.3% | 0.65 @ 0.370 |
| **`v1`** | `yolo11s` | 6,785 imgs | 50 (48) | 67.6% | 65.6% | 68.2% | 38.9% | 0.66 @ 0.344 |
| **`v2`** | `yolo11s` | 11,796 merged imgs | 50 (50) | 60.8% | 51.4% | 52.3% | 29.0% | 0.55 @ 0.298 |

### Fair A/B Test Comparison (`v1` vs `v2`)

Evaluated on held-out test splits to compare cross-source generalization (`v1` vs `v2`):

| Held-Out Test Split | Model | `Precision` | `Recall` | `mAP@50` | `mAP@50-95` |
| :--- | :---: | :---: | :---: | :---: | :---: |
| **Multi-source merged `test`** (`1,160` imgs) | `v1` | 38.5% | 29.5% | 26.9% | 14.0% |
| **Multi-source merged `test`** (`1,160` imgs) | **`v2`** | **62.0%** | **46.8%** | **50.2%** | **27.4%** |
| **Original single-source `test`** (`672` imgs) | `v1` | **67.8%** | **54.3%** | **61.1%** | **34.0%** |
| **Original single-source `test`** (`672` imgs) | `v2` | 58.6% | 46.8% | 54.0% | 28.8% |

- **ONNX Contract:** `models/jexai_yolo11s.onnx` (`36.14 MB` / 37,894,948 bytes, opset 17, static shapes); input `images` `[1, 3, 640, 640]` (`float32`), output `output0` `[1, 9, 8400]` (`4` box coordinates + `5` class probabilities).
- **Inference Thresholds:** The C# core (`AircraftDefectScanner`, `YoloPostProcessor`) and `TiledScanOptions` default to **`conf = 0.35`** and **`iou = 0.45`**; `ml/reference_samples/python_reference.json` is generated with `conf = 0.35` and `iou = 0.45`. While the `v2` validation `BoxF1_curve` peaks at `0.298` (`0.55 @ 0.298`), `conf = 0.35` sits on the flat `v2` F1 plateau (`F1 ≈ 0.55`) while raising validation precision (`~61% -> ~65%`, `missing-head` `~54% -> ~60%`) to suppress `0.30–0.35` false positives.
- **Python–C# Parity Check (5 Test Images):** Across 5 held-out test images (`conf = 0.35`, `iou = 0.45`), Python ONNX produced **10** detections and the C# pipeline produced **9** detections (**9/10** Python detections matched, maximum coordinate difference **`2.75 px`**, maximum confidence difference **`0.0341`**). One borderline Python `crack` detection (`0.3540` confidence in `orig_100_4_JPG_jpg.rf.1d9ef5bd80460f84fd52980b854c521c.jpg`) shifts slightly below `0.35` due to minor resampling differences (`ImageSharp` default bicubic vs. Ultralytics bilinear), with **0** extra C# detections.

---

## Known Limitations

- **Class imbalance (~12×):** `crack` (6,619) and `dent` (6,183) have roughly 12× more training instances than `scratch` (552; 82 in `test`), which limits recall and `AP@50` (`29.2%`) on underrepresented scratch defects.
- **Limited negative (defect-free) coverage (`159` images, ~1.3%):** While the merged dataset introduces 159 empty negative samples, defect-free imagery remains a small fraction of the corpus, leaving some false-positive sensitivity on intact surface shadows, rivets, and panel seams.
- **Fixed confidence threshold (`conf = 0.35`) & domain shift:** No confidence slider is provided in the UI (`conf = 0.35` is fixed); real-world images captured under lighting or surface conditions outside the dataset distribution may drop below `0.35`.
- **Preprocessing resampling variance:** `YoloPreProcessor` uses ImageSharp's default bicubic resampler, which can introduce small confidence score deviations compared to Python Ultralytics bilinear preprocessing.
- **Missing export formats & automated test suite:** JSON and CSV report export and an automated unit test suite (`xUnit`/`NUnit`) remain unimplemented; only annotated image export and PDF inspection reports are currently supported.
- **Distribution size & unsigned binaries:** Self-contained single-file executables bundle the .NET 10 runtime, native ONNX Runtime binaries, and the ONNX model (`107.07 MB` portable, `169.03 MB` setup) and are not Authenticode-signed, which may trigger Windows SmartScreen warnings.
- **Academic scope:** Developed strictly as a school engineering project and is not affiliated with any commercial entity; not validated or certified for real aviation maintenance or airworthiness decisions.

---

## Repository Structure

```text
JexAi/
├── .github/
│   └── workflows/
│       └── build.yml                     # GitHub Actions CI build workflow (windows-latest)
├── JexAi.slnx                          # .NET solution file
├── ml/                                   # Python training, merge, audit, and ONNX export scripts
│   ├── audit_dataset.py                  # Dataset split/class distribution audit
│   ├── check_env.py                      # Python and CUDA environment check
│   ├── merge_datasets.py                 # Multi-source dataset merge, cleaning, and MD5 deduplication
│   ├── train.py                          # v1 YOLOv11s training script
│   ├── train_v2.py                       # v2 YOLOv11s training script (merged dataset)
│   └── export_and_verify.py              # ONNX opset 17 export and reference prediction generator
├── models/
│   └── jexai_yolo11s.onnx              # Static ONNX inference model (36.14 MB)
├── src/
│   ├── JexAi.Core/                     # Pure C# inference and image processing library (net10.0)
│   │   ├── Inference/                    # AircraftDefectScanner (ONNX session lifecycle)
│   │   ├── Models/                       # DetectionResult, DefectSummary
│   │   ├── Preprocessing/                # YoloPreProcessor, PreprocessResult (letterbox + NCHW)
│   │   ├── Postprocessing/               # YoloPostProcessor (tensor decoding, IoU, NMS)
│   │   └── Rendering/                    # DefectAnnotator (box and label rendering)
│   └── JexAi.App/                      # WPF desktop application (net10.0-windows)
│       ├── Assets/jexai.ico            # Application icon
│       ├── Models/                     # Batch/tiled scan data records and progress models
│       │   ├── BatchImageResult.cs     # Per-image batch inspection outcome record
│       │   ├── BatchInspectionReport.cs # Aggregated folder inspection summary record
│       │   ├── BatchScanProgress.cs    # Incremental batch progress reporting record
│       │   ├── TiledScanOptions.cs     # SAHI tiling, overlap, and threshold options
│       │   └── TiledScanResult.cs      # Tiled scan summary and pass-count record
│       ├── Reporting/                  # Annotated rendering, PDF generation, and font resolution
│       │   ├── AnnotatedImageRenderer.cs # 2D non-overlapping, edge-clamped labels (PDF & Save Annotated)
│       │   ├── PdfReportGenerator.cs   # A4 engineering PDF reports (PDFsharp 6.1.1)
│       │   └── WindowsSystemFontResolver.cs # Windows system font resolver for PDFsharp
│       ├── Services/                   # SAHI tiled scanning and batch inspection services
│       │   ├── BatchInspectionService.cs # Asynchronous folder batch scanning
│       │   └── TiledDefectScanner.cs   # Overlapping 640x640 tiled inference + NMS/containment
│       ├── App.xaml / App.xaml.cs        # Application startup and --uninstall handler
│       └── MainWindow.xaml / MainWindow.xaml.cs
└── installer/
    ├── JexAi.Setup/                    # Single-file Windows setup & uninstaller wizard
    ├── build-release.ps1                 # Build script for portable + setup executables
    └── JexAi.iss                       # Optional Inno Setup script
```

---

## Building, Running & Publishing

### Prerequisites

- Windows (`x64`)
- .NET 10 SDK (for building from source)

### 1. Build Solution

```powershell
dotnet build JexAi.slnx -c Release
```

### 2. Run Desktop App

```powershell
dotnet run --project src/JexAi.App
```

### 3. Build Single-File Portable & Setup Releases

To build both standalone single-file executables (`publish/portable/JexAi.exe` and `publish/setup/JexAi-Setup.exe`):

```powershell
.\installer\build-release.ps1
```

To publish only the standalone portable `JexAi.exe` (also configured as Visual Studio's one-click `FolderProfile`):

```powershell
dotnet publish src/JexAi.App/JexAi.App.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=none -p:DebugSymbols=false -o publish/portable
```

### GitHub Releases Artifacts

- **`JexAi.exe` (`107.07 MB`):** Standalone portable single-file executable embedding `jexai_yolo11s.onnx` and all .NET/ONNX Runtime dependencies (`FileVersion 2.1.1.0`).
- **`JexAi-Setup.exe` (`169.03 MB`):** Zero-admin Windows installer (`FileVersion 2.1.1.0`) placing the app in `%LocalAppData%\Programs\JexAi` and automatically registering Start Menu (`JexAi` and `Uninstall JexAi`), `HKCU\...\App Paths\JexAi.exe`, Windows Search (`SHChangeNotify`), and an optional Desktop shortcut. Uninstalling via Start Menu, Windows Settings → Apps (`JexAi.exe --uninstall`), or `JexAi-Setup.exe` removes `%LocalAppData%\Programs\JexAi`, `%LocalAppData%\JexAi`, `%TEMP%\.net\JexAi`, `%TEMP%\.net\JexAi-Setup`, shortcuts, and the HKCU registry entries without leaving leftovers.

---

## Roadmap

- [x] Dataset audit across 6,785 images and 5 aircraft surface defect classes
- [x] Baseline (`yolo11n`) to final (`yolo11s`) training and static ONNX opset 17 export
- [x] Pure C# inference core (`YoloPreProcessor` letterbox/NCHW, `YoloPostProcessor` IoU/NMS, `AircraftDefectScanner`)
- [x] SAHI high-resolution tiled scanning (`Deep Scan` via `TiledDefectScanner`)
- [x] Asynchronous batch folder inspection (`Scan Folder` via `BatchInspectionService`) with `All / Issues / Pass` filmstrip filtering
- [x] Engineering PDF inspection report export (`Export PDF` via `PdfReportGenerator` using `PDFsharp` `6.1.1`)
- [x] Single-file portable `JexAi.exe` and zero-leftover `JexAi-Setup.exe` / `--uninstall` package
- [x] GitHub Actions CI build workflow
- [x] Multi-source dataset expansion (11,796 MD5-deduplicated images, 159 negative background samples) and `v2` `yolo11s` retraining
- [ ] Automated unit and parity test suite (`xUnit`/`NUnit`)
- [ ] Optional bilinear resampler in `YoloPreProcessor` for closer Python ONNX parity
- [ ] Further class balancing for underrepresented `paint-off` and `scratch` defects
- [ ] JSON and CSV inspection report export

---

## License

Licensed under the [GNU Affero General Public License v3.0](LICENSE).
