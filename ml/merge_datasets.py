"""Merge and clean aircraft defect datasets into datasets/aircraft_defect_v2_merged/.

Sources:
  1. orig_   : datasets/aircraft_defect_yolo/ (5 classes, original splits preserved)
  2. v4_     : C:\\Users\\Emre\\Desktop\\Aircraft damage.v4-backup.yolov11.zip (4 classes)
  3. struct_ : C:\\Users\\Emre\\Desktop\\Aircraft-structural-damage.v3i.yolov11.zip (22 -> 5 classes)

Cleaning pipeline:
  - Validates every image via PIL (readable, width >= 32, height >= 32).
  - Converts polygon annotations (>5 columns) to normalized 5-column YOLO bboxes.
  - Clamps all bbox coordinates cleanly to [0, 1] and drops degenerate/invalid boxes
    (NaN/inf, malformed rows, w <= 0.002 or h <= 0.002).
  - Discards struct_ images that contain ONLY unmapped classes (or lose all mapped
    boxes after filtering), while keeping genuinely originally-empty negative images.
  - Routes struct_ images containing confusingly similar unmapped classes
    (corrosion, distortion, nick, burn_damage, missing_panel) to train if they
    originated in valid/test, keeping valid/test evaluation splits clean.
  - Prevents cross-split Roboflow augmented-sibling leakage in v4_ and struct_ by
    consolidating multi-split pre-'.rf.' base stems into train.
  - Deduplicates strictly by MD5 hash across ALL splits with priority:
    test > valid > train (and orig_ > v4_ > struct_ within the same split).
  - Downscales oversized (>1280px longest side) images to 1280px while preserving
    aspect ratio and normalized YOLO coordinates for fast dataloader I/O.
"""

from __future__ import annotations

import hashlib
import io
import math
import shutil
import zipfile
from collections import Counter, defaultdict
from concurrent.futures import ThreadPoolExecutor
from dataclasses import dataclass
from pathlib import Path
from typing import Dict, Iterable, List, Optional, Tuple

from PIL import Image


PROJECT_ROOT = Path(__file__).resolve().parent.parent
ORIG_DATASET_DIR = PROJECT_ROOT / "datasets" / "aircraft_defect_yolo"
V4_ZIP_PATH = Path(r"C:\Users\Emre\Desktop\Aircraft damage.v4-backup.yolov11.zip")
STRUCT_ZIP_PATH = Path(r"C:\Users\Emre\Desktop\Aircraft-structural-damage.v3i.yolov11.zip")
OUTPUT_DIR = PROJECT_ROOT / "datasets" / "aircraft_defect_v2_merged"

CLASS_NAMES = ["crack", "dent", "missing-head", "paint-off", "scratch"]
SPLITS_BY_PRIORITY = ("test", "valid", "train")
IMAGE_EXTENSIONS = {".jpg", ".jpeg", ".png", ".bmp", ".webp", ".tif", ".tiff"}

MIN_IMAGE_DIM = 32
MIN_BOX_SIZE = 0.002
MAX_LONG_SIDE = 1280
IO_WORKERS = 8

ORIG_CLASS_MAP: Dict[int, int] = {0: 0, 1: 1, 2: 2, 3: 3, 4: 4}
V4_CLASS_MAP: Dict[int, int] = {
    0: 0,  # Crack -> crack
    1: 1,  # Dent -> dent
    2: 2,  # Missing rivet -> missing-head
    3: 3,  # Paint-off -> paint-off
}
STRUCT_CLASS_MAP: Dict[int, int] = {
    4: 0,   # crack -> crack
    5: 1,   # dent -> dent
    10: 2,  # missing_fastener -> missing-head
    17: 3,  # paint_damage -> paint-off
    18: 4,  # scratch -> scratch
}
# Confusingly similar unmapped classes in struct_ (routed to train if in valid/test)
STRUCT_CONFUSING_UNMAPPED = {
    2,   # burn_damage
    3,   # corossion_damage
    7,   # distortion
    13,  # missing_panel
    14,  # nick
}


@dataclass
class SampleRecord:
    source: str
    prefix: str
    split: str
    filename: str
    raw_md5: str
    out_bytes: bytes
    out_ext: str
    out_md5: str
    boxes: List[Tuple[int, float, float, float, float]]
    is_empty_negative: bool
    was_downscaled: bool = False


@dataclass
class RejectionStats:
    corrupt_images: int = 0
    unmapped_only_images: int = 0
    empty_after_box_filter: int = 0
    duplicate_images: int = 0
    bad_boxes: int = 0
    polygons_converted: int = 0
    routed_confusing_to_train: int = 0
    routed_stem_siblings_to_train: int = 0
    downscaled_images: int = 0


def base_stem(filename: str) -> str:
    """Return pre-'.rf.' stem for Roboflow-exported filenames."""
    stem = Path(filename).stem
    rf_idx = stem.find(".rf.")
    return stem[:rf_idx] if rf_idx != -1 else stem


def validate_and_prepare_image(
    image_bytes: bytes,
    ext: str,
    downscale: bool,
) -> Optional[Tuple[bytes, str, bool]]:
    """Verify image via PIL (readable, >= 32x32) and optionally downscale > MAX_LONG_SIDE."""
    try:
        with Image.open(io.BytesIO(image_bytes)) as img:
            width, height = img.size
            img.verify()
        if width < MIN_IMAGE_DIM or height < MIN_IMAGE_DIM:
            return None

        if downscale and max(width, height) > MAX_LONG_SIDE:
            with Image.open(io.BytesIO(image_bytes)) as img:
                scale = MAX_LONG_SIDE / float(max(width, height))
                new_size = (
                    max(MIN_IMAGE_DIM, int(round(width * scale))),
                    max(MIN_IMAGE_DIM, int(round(height * scale))),
                )
                resized = img.convert("RGB").resize(new_size, Image.Resampling.LANCZOS)
                out = io.BytesIO()
                out_ext = ".png" if ext.lower() == ".png" else ".jpg"
                fmt = "PNG" if out_ext == ".png" else "JPEG"
                save_kwargs = {"quality": 92, "optimize": True} if fmt == "JPEG" else {}
                resized.save(out, format=fmt, **save_kwargs)
                return out.getvalue(), out_ext, True

        return image_bytes, ext.lower(), False
    except Exception:
        return None


def parse_and_clean_labels(
    label_text: str,
    class_map: Dict[int, int],
    stats: RejectionStats,
    confusing_classes: Optional[set[int]] = None,
) -> Tuple[List[Tuple[int, float, float, float, float]], bool, bool, bool]:
    """Parse YOLO bbox/polygon lines, remap classes, clamp to [0, 1], drop tiny boxes.

    Returns:
        (clean_boxes, originally_empty, had_mapped_raw, has_confusing_unmapped)
    """
    lines = [ln.strip() for ln in label_text.splitlines() if ln.strip()]
    if not lines:
        return [], True, False, False

    clean_boxes: List[Tuple[int, float, float, float, float]] = []
    had_mapped_raw = False
    has_confusing_unmapped = False

    for line in lines:
        parts = line.split()
        if len(parts) < 5:
            stats.bad_boxes += 1
            continue

        try:
            raw_cls = int(float(parts[0]))
        except ValueError:
            stats.bad_boxes += 1
            continue

        if raw_cls not in class_map:
            if confusing_classes and raw_cls in confusing_classes:
                has_confusing_unmapped = True
            continue

        had_mapped_raw = True
        mapped_cls = class_map[raw_cls]

        try:
            coords = [float(v) for v in parts[1:]]
        except ValueError:
            stats.bad_boxes += 1
            continue

        if any(not math.isfinite(v) for v in coords):
            stats.bad_boxes += 1
            continue

        if len(coords) == 4:
            cx, cy, w, h = coords
            if w <= 0.0 or h <= 0.0:
                stats.bad_boxes += 1
                continue
            x1 = max(0.0, min(1.0, cx - w / 2.0))
            y1 = max(0.0, min(1.0, cy - h / 2.0))
            x2 = max(0.0, min(1.0, cx + w / 2.0))
            y2 = max(0.0, min(1.0, cy + h / 2.0))
        elif len(coords) >= 6 and len(coords) % 2 == 0:
            xs = coords[0::2]
            ys = coords[1::2]
            x1 = max(0.0, min(1.0, min(xs)))
            x2 = max(0.0, min(1.0, max(xs)))
            y1 = max(0.0, min(1.0, min(ys)))
            y2 = max(0.0, min(1.0, max(ys)))
            stats.polygons_converted += 1
        else:
            stats.bad_boxes += 1
            continue

        bw = x2 - x1
        bh = y2 - y1
        if bw <= MIN_BOX_SIZE or bh <= MIN_BOX_SIZE:
            stats.bad_boxes += 1
            continue

        bcx = max(0.0, min(1.0, (x1 + x2) / 2.0))
        bcy = max(0.0, min(1.0, (y1 + y2) / 2.0))
        bw = max(0.0, min(1.0, bw))
        bh = max(0.0, min(1.0, bh))

        clean_boxes.append((mapped_cls, bcx, bcy, bw, bh))

    return clean_boxes, False, had_mapped_raw, has_confusing_unmapped


def _process_candidate(
    item: Tuple[str, str, str, str, bytes, List[Tuple[int, float, float, float, float]], bool, bool]
) -> Optional[SampleRecord]:
    """Validate and optionally downscale a single candidate image (thread-safe)."""
    source, prefix, split, fname, raw_bytes, boxes, orig_empty, downscale = item
    ext = Path(fname).suffix.lower()
    prepared = validate_and_prepare_image(raw_bytes, ext, downscale=downscale)
    if prepared is None:
        return None
    out_bytes, out_ext, was_downscaled = prepared
    raw_md5 = hashlib.md5(raw_bytes).hexdigest()
    out_md5 = raw_md5 if out_bytes is raw_bytes else hashlib.md5(out_bytes).hexdigest()
    return SampleRecord(
        source=source,
        prefix=prefix,
        split=split,
        filename=fname,
        raw_md5=raw_md5,
        out_bytes=out_bytes,
        out_ext=out_ext,
        out_md5=out_md5,
        boxes=boxes,
        is_empty_negative=orig_empty,
        was_downscaled=was_downscaled,
    )


def load_directory_source(
    dataset_dir: Path,
    source_name: str,
    prefix: str,
    class_map: Dict[int, int],
    stats: RejectionStats,
) -> List[SampleRecord]:
    """Load samples from an unpacked YOLO dataset directory."""
    candidates = []
    for split in SPLITS_BY_PRIORITY:
        images_dir = dataset_dir / split / "images"
        labels_dir = dataset_dir / split / "labels"
        if not images_dir.exists():
            continue

        for img_path in sorted(images_dir.iterdir()):
            if not img_path.is_file() or img_path.suffix.lower() not in IMAGE_EXTENSIONS:
                continue

            lbl_path = labels_dir / f"{img_path.stem}.txt"
            label_text = lbl_path.read_text(encoding="utf-8") if lbl_path.exists() else ""

            boxes, orig_empty, had_mapped, _ = parse_and_clean_labels(
                label_text, class_map, stats
            )
            if not orig_empty and not had_mapped:
                stats.unmapped_only_images += 1
                continue
            if not orig_empty and not boxes:
                stats.empty_after_box_filter += 1
                continue

            candidates.append(
                (source_name, prefix, split, img_path.name, img_path.read_bytes(), boxes, orig_empty, False)
            )

    records: List[SampleRecord] = []
    with ThreadPoolExecutor(max_workers=IO_WORKERS) as pool:
        for res in pool.map(_process_candidate, candidates):
            if res is None:
                stats.corrupt_images += 1
            else:
                records.append(res)
    return records


def load_zip_source(
    zip_path: Path,
    source_name: str,
    prefix: str,
    class_map: Dict[int, int],
    stats: RejectionStats,
    confusing_classes: Optional[set[int]] = None,
    downscale: bool = False,
) -> List[SampleRecord]:
    """Load samples from a Roboflow YOLOv11 ZIP archive."""
    if not zip_path.exists():
        raise FileNotFoundError(f"Source archive not found: {zip_path}")

    candidates = []
    with zipfile.ZipFile(zip_path, "r") as zf:
        members: Dict[str, zipfile.ZipInfo] = {}
        for info in zf.infolist():
            if info.is_dir():
                continue
            norm = info.filename.replace("\\", "/").lstrip("./")
            if norm not in members:
                members[norm] = info

        split_images: Dict[str, List[Tuple[str, zipfile.ZipInfo]]] = defaultdict(list)
        split_labels: Dict[Tuple[str, str], zipfile.ZipInfo] = {}

        for norm_path, info in members.items():
            parts = norm_path.split("/")
            if len(parts) < 3:
                continue
            split, folder = parts[0], parts[1]
            if split not in SPLITS_BY_PRIORITY:
                continue
            fname = parts[-1]
            stem = Path(fname).stem
            ext = Path(fname).suffix.lower()

            if folder == "images" and ext in IMAGE_EXTENSIONS:
                split_images[split].append((fname, info))
            elif folder == "labels" and ext == ".txt":
                split_labels[(split, stem)] = info

        # Detect cross-split pre-'.rf.' base stems within this ZIP
        stem_splits: Dict[str, set[str]] = defaultdict(set)
        for split, img_list in split_images.items():
            for fname, _ in img_list:
                stem_splits[base_stem(fname)].add(split)
        multi_split_stems = {s for s, sp in stem_splits.items() if len(sp) > 1}

        for split in SPLITS_BY_PRIORITY:
            for fname, img_info in sorted(split_images.get(split, []), key=lambda x: x[0]):
                stem = Path(fname).stem
                lbl_info = split_labels.get((split, stem))
                label_text = (
                    zf.read(lbl_info).decode("utf-8", errors="replace")
                    if lbl_info is not None
                    else ""
                )

                boxes, orig_empty, had_mapped, has_confusing = parse_and_clean_labels(
                    label_text, class_map, stats, confusing_classes=confusing_classes
                )
                if not orig_empty and not had_mapped:
                    stats.unmapped_only_images += 1
                    continue
                if not orig_empty and not boxes:
                    stats.empty_after_box_filter += 1
                    continue

                target_split = split
                if target_split != "train" and base_stem(fname) in multi_split_stems:
                    target_split = "train"
                    stats.routed_stem_siblings_to_train += 1
                elif target_split != "train" and has_confusing:
                    target_split = "train"
                    stats.routed_confusing_to_train += 1

                raw_bytes = zf.read(img_info)
                candidates.append(
                    (source_name, prefix, target_split, fname, raw_bytes, boxes, orig_empty, downscale)
                )

    records: List[SampleRecord] = []
    with ThreadPoolExecutor(max_workers=IO_WORKERS) as pool:
        for res in pool.map(_process_candidate, candidates):
            if res is None:
                stats.corrupt_images += 1
            else:
                if res.was_downscaled:
                    stats.downscaled_images += 1
                records.append(res)
    return records


def format_yolo_labels(boxes: Iterable[Tuple[int, float, float, float, float]]) -> str:
    """Format 5-column YOLO label lines."""
    return "\n".join(
        f"{cls_id} {cx:.6f} {cy:.6f} {w:.6f} {h:.6f}"
        for cls_id, cx, cy, w, h in boxes
    )


def write_data_yaml(output_dir: Path) -> None:
    """Write YOLOv11 data.yaml with relative paths and exact 5 class names."""
    yaml_content = (
        "train: train/images\n"
        "val: valid/images\n"
        "test: test/images\n"
        "\n"
        f"nc: {len(CLASS_NAMES)}\n"
        f"names: {CLASS_NAMES!r}\n"
    )
    (output_dir / "data.yaml").write_text(yaml_content, encoding="utf-8")


def print_summary(
    split_images: Counter,
    split_empty: Counter,
    split_source: Dict[str, Counter],
    split_class_boxes: Dict[str, Counter],
    stats: RejectionStats,
) -> None:
    """Print a clean, readable merge summary table."""
    print("\n=== Merged Dataset Summary (datasets/aircraft_defect_v2_merged) ===", flush=True)
    header = (
        f"{'Split':<8} | {'Images':>7} | {'Empty':>6} | "
        f"{'orig':>6} | {'v4':>6} | {'struct':>6} | "
        + " | ".join(f"{name:>12}" for name in CLASS_NAMES)
        + f" | {'TotalBoxes':>10}"
    )
    print(header, flush=True)
    print("-" * len(header), flush=True)

    tot_imgs = tot_empty = tot_boxes = 0
    tot_src = Counter()
    tot_cls = Counter()

    for split in ("train", "valid", "test"):
        n_img = split_images[split]
        n_emp = split_empty[split]
        s_orig = split_source[split]["orig"]
        s_v4 = split_source[split]["v4"]
        s_struct = split_source[split]["struct"]
        c_counts = [split_class_boxes[split][i] for i in range(len(CLASS_NAMES))]
        s_boxes = sum(c_counts)

        tot_imgs += n_img
        tot_empty += n_emp
        tot_boxes += s_boxes
        tot_src["orig"] += s_orig
        tot_src["v4"] += s_v4
        tot_src["struct"] += s_struct
        for i, cnt in enumerate(c_counts):
            tot_cls[i] += cnt

        cls_cols = " | ".join(f"{cnt:>12}" for cnt in c_counts)
        print(
            f"{split:<8} | {n_img:>7} | {n_emp:>6} | "
            f"{s_orig:>6} | {s_v4:>6} | {s_struct:>6} | "
            f"{cls_cols} | {s_boxes:>10}",
            flush=True,
        )

    print("-" * len(header), flush=True)
    tot_cls_cols = " | ".join(f"{tot_cls[i]:>12}" for i in range(len(CLASS_NAMES)))
    print(
        f"{'TOTAL':<8} | {tot_imgs:>7} | {tot_empty:>6} | "
        f"{tot_src['orig']:>6} | {tot_src['v4']:>6} | {tot_src['struct']:>6} | "
        f"{tot_cls_cols} | {tot_boxes:>10}",
        flush=True,
    )

    print("\n=== Cleaning & Rejection Counts ===", flush=True)
    print(f"  Corrupt / tiny images rejected     : {stats.corrupt_images}", flush=True)
    print(f"  Unmapped-only images rejected      : {stats.unmapped_only_images}", flush=True)
    print(f"  Empty-after-box-filter rejected    : {stats.empty_after_box_filter}", flush=True)
    print(f"  Duplicate MD5 images rejected      : {stats.duplicate_images}", flush=True)
    print(f"  Invalid/degenerate boxes dropped   : {stats.bad_boxes}", flush=True)
    print(f"  Polygon rows converted to bboxes   : {stats.polygons_converted}", flush=True)
    print(f"  Confusing-unmapped routed to train : {stats.routed_confusing_to_train}", flush=True)
    print(f"  Cross-split stems routed to train  : {stats.routed_stem_siblings_to_train}", flush=True)
    print(f"  Oversized images downscaled (<=1280): {stats.downscaled_images}", flush=True)


def main() -> None:
    stats = RejectionStats()

    print("Loading source 1/3: datasets/aircraft_defect_yolo ...", flush=True)
    orig_records = load_directory_source(
        ORIG_DATASET_DIR, "orig", "orig_", ORIG_CLASS_MAP, stats
    )
    print(f"  Loaded {len(orig_records)} valid images from orig", flush=True)

    print(f"Loading source 2/3: {V4_ZIP_PATH.name} ...", flush=True)
    v4_records = load_zip_source(
        V4_ZIP_PATH, "v4", "v4_", V4_CLASS_MAP, stats, downscale=True
    )
    print(f"  Loaded {len(v4_records)} valid images from v4", flush=True)

    print(f"Loading source 3/3: {STRUCT_ZIP_PATH.name} ...", flush=True)
    struct_records = load_zip_source(
        STRUCT_ZIP_PATH,
        "struct",
        "struct_",
        STRUCT_CLASS_MAP,
        stats,
        confusing_classes=STRUCT_CONFUSING_UNMAPPED,
        downscale=True,
    )
    print(f"  Loaded {len(struct_records)} valid images from struct", flush=True)

    # Organize by split priority (test > valid > train) and source priority (orig > v4 > struct)
    by_split: Dict[str, List[SampleRecord]] = {s: [] for s in SPLITS_BY_PRIORITY}
    for rec in orig_records + v4_records + struct_records:
        by_split[rec.split].append(rec)

    # Prepare clean output directory
    if OUTPUT_DIR.exists():
        shutil.rmtree(OUTPUT_DIR)
    for split in ("train", "valid", "test"):
        (OUTPUT_DIR / split / "images").mkdir(parents=True, exist_ok=True)
        (OUTPUT_DIR / split / "labels").mkdir(parents=True, exist_ok=True)

    seen_raw_md5: set[str] = set()
    seen_out_md5: set[str] = set()
    used_stems: Dict[str, set[str]] = defaultdict(set)

    split_images: Counter = Counter()
    split_empty: Counter = Counter()
    split_source: Dict[str, Counter] = defaultdict(Counter)
    split_class_boxes: Dict[str, Counter] = defaultdict(Counter)

    print(f"Writing cleaned dataset to {OUTPUT_DIR} ...", flush=True)
    for split in SPLITS_BY_PRIORITY:
        img_out_dir = OUTPUT_DIR / split / "images"
        lbl_out_dir = OUTPUT_DIR / split / "labels"

        for rec in by_split[split]:
            if rec.raw_md5 in seen_raw_md5 or rec.out_md5 in seen_out_md5:
                stats.duplicate_images += 1
                continue

            seen_raw_md5.add(rec.raw_md5)
            seen_out_md5.add(rec.out_md5)

            stem = f"{rec.prefix}{Path(rec.filename).stem}"
            unique_stem = stem
            counter = 1
            while unique_stem in used_stems[split]:
                unique_stem = f"{stem}_{counter}"
                counter += 1
            used_stems[split].add(unique_stem)

            (img_out_dir / f"{unique_stem}{rec.out_ext}").write_bytes(rec.out_bytes)
            label_content = format_yolo_labels(rec.boxes)
            (lbl_out_dir / f"{unique_stem}.txt").write_text(
                label_content + ("\n" if label_content else ""),
                encoding="utf-8",
            )

            split_images[split] += 1
            split_source[split][rec.source] += 1
            if rec.is_empty_negative:
                split_empty[split] += 1
            for cls_id, *_ in rec.boxes:
                split_class_boxes[split][cls_id] += 1

    write_data_yaml(OUTPUT_DIR)
    print_summary(split_images, split_empty, split_source, split_class_boxes, stats)
    print(f"\nDone. Wrote {OUTPUT_DIR / 'data.yaml'}", flush=True)


if __name__ == "__main__":
    main()
