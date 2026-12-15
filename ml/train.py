from pathlib import Path
from ultralytics import YOLO


def main():
    project_root = Path(__file__).resolve().parent.parent
    data_yaml = project_root / "datasets" / "aircraft_defect_yolo" / "data.yaml"
    runs_dir = project_root / "runs"

    model = YOLO("yolo11s.pt")

    model.train(
        data=str(data_yaml),
        epochs=50,
        imgsz=640,
        batch=8,
        device=0,
        workers=4,
        patience=15,
        cos_lr=True,
        project=str(runs_dir),
        name="refined_yolo11s",
    )


if __name__ == "__main__":
    main()
