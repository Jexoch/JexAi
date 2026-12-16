"""Train YOLOv11s on the merged and cleaned aircraft_defect_v2_merged dataset."""

from pathlib import Path
from ultralytics import YOLO


def main() -> None:
    project_root = Path(__file__).resolve().parent.parent
    data_yaml = project_root / "datasets" / "aircraft_defect_v2_merged" / "data.yaml"
    if not data_yaml.exists():
        raise FileNotFoundError(
            f"Merged dataset config not found: {data_yaml}. "
            "Run ml/merge_datasets.py first."
        )

    local_weights = project_root / "yolo11s.pt"
    weights = str(local_weights) if local_weights.exists() else "yolo11s.pt"
    project_dir = project_root / "runs" / "detect"

    model = YOLO(weights)
    model.train(
        data=str(data_yaml),
        epochs=50,
        imgsz=640,
        batch=8,
        cos_lr=True,
        patience=15,
        workers=4,
        device=0,
        project=str(project_dir),
        name="jexai_yolo11s_v2",
        exist_ok=False,
    )


if __name__ == "__main__":
    main()
