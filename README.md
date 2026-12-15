# JexAi — Aircraft Surface Defect Detection System

[![.NET 10](https://img.shields.io/badge/.NET-10.0-512BD4?logo=dotnet)](https://dotnet.microsoft.com/)
[![C#](https://img.shields.io/badge/C%23-14.0-239120?logo=csharp)](https://learn.microsoft.com/dotnet/csharp/)
[![WPF](https://img.shields.io/badge/UI-WPF-0078D4?logo=windows)](https://learn.microsoft.com/dotnet/desktop/wpf/)
[![ONNX Runtime](https://img.shields.io/badge/ONNX_Runtime-1.32.0-005CED?logo=onnx)](https://onnxruntime.ai/)
[![Python](https://img.shields.io/badge/Python-3.12-3776AB?logo=python&logoColor=white)](https://www.python.org/)
[![YOLOv11s](https://img.shields.io/badge/Model-YOLOv11s-111111?logo=pytorch&logoColor=EE4C2C)](https://github.com/ultralytics/ultralytics)
[![Build](https://github.com/Jexoch/JexAi/actions/workflows/build.yml/badge.svg)](https://github.com/Jexoch/JexAi/actions/workflows/build.yml)
[![License: AGPL v3](https://img.shields.io/badge/License-AGPL_v3-blue.svg)](LICENSE)

**JexAi** is an academic desktop application for detecting five structural and surface defect classes on aircraft skin imagery using object detection. The model is trained in Python (PyTorch / Ultralytics YOLOv11), exported to static ONNX (opset 17), and executed on CPU inside a C# / .NET 10 WPF application using `Microsoft.ML.OnnxRuntime` and `SixLabors.ImageSharp` with zero Python or GPU runtime dependencies.

> **Status:** Academic school engineering project, not affiliated with any commercial entity. No automated unit test suite is included yet, and the model has **not** been validated or certified for real aviation maintenance or airworthiness decisions.

---

## System Architecture

```text
[Python / PyTorch (CUDA)]                 [ONNX Opset 17 (Static)]             [C# / .NET 10 WPF (CPU)]
Ultralytics YOLOv11s Training  ───►  models/jexai_yolo11s.onnx  ───►  JexAi.Core + JexAi.App
                                     Input  : images  [1, 3, 640, 640]  OnnxRuntime (CPU) + ImageSharp
                                     Output : output0 [1, 9, 8400]      Zero Python / GPU dependencies
```

- **Training & Verification Scripts (`ml/`):** Dataset audit, CUDA environment check, YOLOv11s training, static ONNX opset 17 export, and reference prediction generation for Python–C# parity checks.
- **Core Inference Library (`src/JexAi.Core` — `net10.0`):**
  - Single reused `InferenceSession` lifecycle via `Microsoft.ML.OnnxRuntime` (`1.32.0`, CPU).
  - Image loading, preprocessing, and box rendering via `SixLabors.ImageSharp` (`3.1.12`) and `SixLabors.ImageSharp.Drawing` (`2.1.*`).
  - Pure C# preprocessing (aspect-preserving letterbox resize, `(114, 114, 114)` gray padding, `0..1` normalization, `NCHW` tensor layout) and postprocessing (`[1, 9, 8400]` tensor decoding, inverse coordinate unscaling, confidence filtering, class-aware IoU, and NMS).
- **Desktop UI (`src/JexAi.App` — `net10.0-windows`, WPF):** English interface supporting single-image loading (`Add Photo`), asynchronous inference (`Task.Run`), 2D non-overlapping overlay labels, click-to-inspect defect details, Dark/Light monochrome theme switching, and annotated image export (`Save Annotated`). No user-adjustable confidence slider is exposed; the core default threshold is used.
- **Installer & Uninstaller (`installer/JexAi.Setup`):** Per-user WPF setup wizard installing to `%LocalAppData%\Programs\JexAi` without administrator privileges, creating a Desktop shortcut plus Start Menu `JexAi` and `Uninstall JexAi` shortcuts, registering Windows Settings → Apps uninstall support (`--uninstall`), and removing all shortcuts, caches, `%TEMP%\.net\JexAi*` extraction folders, and registry entries on uninstall.

---

## Dataset & Class Distribution

The model was trained and evaluated on **6,785** aircraft surface images in YOLO label format (`train`: 4,757, `valid`: 1,356, `test`: 672). Annotations contain **12,702** bounding-box rows and **1,574** polygon rows (converted automatically to bounding boxes by the Ultralytics loader); there are **0** empty/negative (defect-free) images (`empty = 0`).

| Class ID | Label | `train` | `valid` | `test` | Total | Final `yolo11s` `AP@50` |
| :---: | :--- | ---: | ---: | ---: | ---: | ---: |
| `0` | `crack` | 5,009 | 1,417 | 675 | 7,101 | 77.3% |
| `1` | `dent` | 4,444 | 1,330 | 654 | 6,428 | 72.4% |
| `2` | `missing-head` | 268 | 67 | 35 | 370 | 89.4% |
| `3` | `paint-off` | 196 | 52 | 46 | 294 | 53.0% |
| `4` | `scratch` | 64 | 13 | 6 | 83 | 48.7% |

---

## Model Training, ONNX Contract & Python–C# Parity

Training started with a lightweight baseline (`yolo11n`) followed by a higher-capacity `yolo11s` run (`imgsz=640`, `batch=8`, `cos_lr=True`, `patience=15`). Best validation performance was reached at **epoch 48**.

| Run | Parameters | Epochs (Best) | `Precision` | `Recall` | `mAP@50` | `mAP@50-95` | Best `F1` (Threshold) |
| :--- | :---: | :---: | :---: | :---: | :---: | :---: | :---: |
| **Baseline (`yolo11n`)** | 2.59 M | 30 (30) | 76.6% | 58.2% | 64.2% | 36.3% | 0.65 @ 0.370 |
| **Final (`yolo11s`)** | 9.41 M | 50 (48) | 67.6% | 65.6% | 68.2% | 38.9% | 0.66 @ 0.344 |

- **ONNX Contract:** `models/jexai_yolo11s.onnx` (`36.14 MB`, opset 17, static shapes); input `images` `[1, 3, 640, 640]` (`float32`), output `output0` `[1, 9, 8400]` (`4` box coordinates + `5` class probabilities).
- **Inference Thresholds:** The C# core (`AircraftDefectScanner`, `YoloPostProcessor`) defaults to **`conf = 0.344`** (from the `BoxF1_curve` peak) and **`iou = 0.45`**; `ml/reference_samples/python_reference.json` was generated with `conf = 0.35` and `iou = 0.45`.
- **Python–C# Parity Check (5 Test Images):** Across 5 held-out test images, Python ONNX produced **13** detections and the C# pipeline produced **12** detections (**12/13 matched**, maximum coordinate difference **`1.31 px`**, maximum confidence difference **`0.0301`**). One borderline `crack` detection (`0.3735` in Python) fell below the threshold in C# due to minor resampling differences (`ImageSharp` default bicubic vs. Ultralytics bilinear).

---

## Known Limitations

- **Severe class imbalance (~78×):** `crack` (5,009) and `dent` (4,444) dominate the training split, whereas `paint-off` (196) and `scratch` (64; only 6 in `test`) have very limited samples, constraining generalization on underrepresented classes.
- **No negative (defect-free) training samples (`empty = 0`):** Every image in the dataset contains at least one annotated defect, increasing false-positive risk on intact surface shadows, rivets, and panel seams.
- **Fixed confidence threshold & domain shift:** No confidence slider is provided in the UI (`conf = 0.344` is fixed); real-world images captured under lighting or surface conditions outside the dataset distribution may drop below `0.344`.
- **Preprocessing resampling variance:** `YoloPreProcessor` uses ImageSharp's default bicubic resampler, which can introduce small confidence score deviations (`≤ 0.03`) compared to Python Ultralytics bilinear preprocessing.
- **Missing application & test features:** Batch folder scanning, JSON/CSV/PDF inspection report export, and an automated unit test project (`xUnit`/`NUnit`) are not implemented; only single-image inspection and annotated image export are supported.
- **Distribution size & unsigned binaries:** Self-contained single-file executables bundle the .NET 10 runtime, native ONNX Runtime binaries, and the ONNX model (`106.22 MB` portable, `168.18 MB` setup) and are not Authenticode-signed, which may trigger Windows SmartScreen warnings.
- **Academic scope:** Developed strictly as a school engineering project and is not affiliated with any commercial entity; not validated or certified for real aviation maintenance or airworthiness decisions.

---

## Repository Structure

```text
JexAi/
├── .github/
│   └── workflows/
│       └── build.yml                     # GitHub Actions CI build workflow (windows-latest)
├── JexAi.slnx                          # .NET solution file
├── ml/                                   # Python training, audit, and ONNX export scripts
│   ├── audit_dataset.py                  # Dataset split/class distribution audit
│   ├── check_env.py                      # Python and CUDA environment check
│   ├── train.py                          # YOLOv11s training script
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
│       ├── App.xaml / App.xaml.cs        # Theme resources and --uninstall handler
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

- **`JexAi.exe` (`106.22 MB`):** Standalone portable single-file executable embedding `jexai_yolo11s.onnx` and all .NET/ONNX Runtime dependencies.
- **`JexAi-Setup.exe` (`168.18 MB`):** Zero-admin Windows installer placing the app in `%LocalAppData%\Programs\JexAi` and creating Desktop plus Start Menu (`JexAi` and `Uninstall JexAi`) shortcuts. Uninstalling via Start Menu, Windows Settings → Apps (`JexAi.exe --uninstall`), or `JexAi-Setup.exe` removes `%LocalAppData%\Programs\JexAi`, `%LocalAppData%\JexAi`, `%TEMP%\.net\JexAi`, `%TEMP%\.net\JexAi-Setup`, shortcuts, and the HKCU uninstall registry key without leaving leftovers.

---

## Roadmap

- [x] Dataset audit across 6,785 images and 5 aircraft surface defect classes
- [x] Baseline (`yolo11n`) to final (`yolo11s`) training and static ONNX opset 17 export
- [x] Pure C# inference core (`YoloPreProcessor` letterbox/NCHW, `YoloPostProcessor` IoU/NMS, `AircraftDefectScanner`)
- [x] English WPF desktop UI with 2D non-overlapping box labels, click-to-inspect details, and Dark/Light monochrome themes
- [x] Single-file portable `JexAi.exe` and zero-leftover `JexAi-Setup.exe` / `--uninstall` package
- [x] GitHub Actions CI build workflow
- [ ] Automated unit and parity test suite (`xUnit`/`NUnit`)
- [ ] Optional bilinear resampler in `YoloPreProcessor` for closer Python ONNX parity
- [ ] Defect-free (`empty`) negative training samples and class-balanced retraining for `paint-off` / `scratch`
- [ ] Batch folder inspection and JSON/CSV report export

---

## License

Licensed under the [GNU Affero General Public License v3.0](LICENSE).
