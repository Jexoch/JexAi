from pathlib import Path
import yaml


project_root = Path(__file__).resolve().parent.parent
datasets_path = project_root / "datasets"

if datasets_path.exists() and datasets_path.is_dir():
    for dataset_dir in sorted(datasets_path.iterdir()):
        if not dataset_dir.is_dir():
            continue

        yaml_path = dataset_dir / "data.yaml"
        if not yaml_path.exists():
            print(f"[{dataset_dir.name}] data.yaml not found")
            continue

        with open(yaml_path, "r", encoding="utf-8") as f:
            config = yaml.safe_load(f) or {}

        nc = config.get("nc")
        names = config.get("names", [])
        print(f"\n=== {dataset_dir.name} (nc={nc}, names={names}) ===")

        for split in ["train", "valid", "test"]:
            images_dir = dataset_dir / split / "images"
            labels_dir = dataset_dir / split / "labels"

            if not images_dir.exists() or not labels_dir.exists():
                continue

            image_files = list(images_dir.glob("*.*"))
            label_files = list(labels_dir.glob("*.txt"))

            empty_files = 0
            bbox_rows = 0
            polygon_rows = 0
            class_counts = {}

            for label_file in label_files:
                with open(label_file, "r", encoding="utf-8") as lf:
                    raw_text = lf.read().strip()

                if raw_text == "":
                    empty_files += 1
                    continue

                for line in raw_text.splitlines():
                    parts = line.strip().split()
                    if len(parts) == 0:
                        continue

                    class_id = int(parts[0])
                    class_counts[class_id] = class_counts.get(class_id, 0) + 1

                    if len(parts) == 5:
                        bbox_rows += 1
                    elif len(parts) > 5:
                        polygon_rows += 1

            print(
                f"  {split}: images={len(image_files)} | labels={len(label_files)} "
                f"| empty={empty_files} | bbox={bbox_rows} | polygon={polygon_rows}"
            )
            print(f"    class_counts: {class_counts}")
