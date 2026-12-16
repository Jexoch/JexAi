import json
import shutil
from pathlib import Path
import onnxruntime as ort
from ultralytics import YOLO


def main():
    project_root = Path(__file__).resolve().parent.parent
    best_pt = project_root / "runs" / "detect" / "jexai_yolo11s_v2" / "weights" / "best.pt"
    models_dir = project_root / "models"
    target_onnx = models_dir / "jexai_yolo11s.onnx"

    if not best_pt.exists():
        raise FileNotFoundError(f"Trained weights not found: {best_pt}")

    models_dir.mkdir(parents=True, exist_ok=True)

    # 1. Export PyTorch weights (.pt) to static 640x640 ONNX
    pt_model = YOLO(str(best_pt))
    exported_file = Path(
        pt_model.export(
            format="onnx",
            imgsz=640,
            opset=17,
            dynamic=False,
            simplify=False,
        )
    )
    shutil.copy2(exported_file, target_onnx)
    size_mb = target_onnx.stat().st_size / (1024 * 1024)
    print(f"Exported ONNX saved to: {target_onnx} ({size_mb:.2f} MB)")

    # 2. Inspect exact ONNX input/output tensor contract via OnnxRuntime (CPU)
    session = ort.InferenceSession(str(target_onnx), providers=["CPUExecutionProvider"])
    input_meta = session.get_inputs()[0]
    output_meta = session.get_outputs()[0]

    print(f"Input  -> name='{input_meta.name}', shape={input_meta.shape}, type={input_meta.type}")
    print(f"Output -> name='{output_meta.name}', shape={output_meta.shape}, type={output_meta.type}")

    # 3. Run ONNX predictions on 5 test images and save reference JSON for C# parity check
    test_images_dir = project_root / "datasets" / "aircraft_defect_v2_merged" / "test" / "images"
    ref_dir = project_root / "ml" / "reference_samples"
    ref_images_dir = ref_dir / "images"
    ref_images_dir.mkdir(parents=True, exist_ok=True)

    conf_threshold = 0.298
    iou_threshold = 0.45
    onnx_model = YOLO(str(target_onnx), task="detect")
    class_names = pt_model.names

    sample_images = sorted(test_images_dir.glob("*.jpg"))[:5]
    reference_records = []

    for img_path in sample_images:
        copied_img = ref_images_dir / img_path.name
        shutil.copy2(img_path, copied_img)

        results = onnx_model.predict(
            source=str(copied_img),
            imgsz=640,
            conf=conf_threshold,
            iou=iou_threshold,
            verbose=False,
        )
        res = results[0]
        height, width = res.orig_shape

        detections = []
        for box in res.boxes:
            cls_id = int(box.cls[0].item())
            conf = float(box.conf[0].item())
            x1, y1, x2, y2 = [float(v) for v in box.xyxy[0].tolist()]
            detections.append(
                {
                    "class_id": cls_id,
                    "class_name": class_names[cls_id],
                    "confidence": round(conf, 4),
                    "x1": round(x1, 2),
                    "y1": round(y1, 2),
                    "x2": round(x2, 2),
                    "y2": round(y2, 2),
                }
            )

        reference_records.append(
            {
                "image": img_path.name,
                "width": width,
                "height": height,
                "detections": detections,
            }
        )
        print(f"  {img_path.name}: {len(detections)} detections")

    summary = {
        "model_file": target_onnx.name,
        "input_name": input_meta.name,
        "input_shape": input_meta.shape,
        "output_name": output_meta.name,
        "output_shape": output_meta.shape,
        "conf_threshold": conf_threshold,
        "iou_threshold": iou_threshold,
        "class_names": [class_names[i] for i in sorted(class_names.keys())],
        "samples": reference_records,
    }

    ref_json = ref_dir / "python_reference.json"
    with open(ref_json, "w", encoding="utf-8") as f:
        json.dump(summary, f, indent=2)

    print(f"Reference predictions saved to: {ref_json}")


if __name__ == "__main__":
    main()
