"""Pack the local S3 mirror for random access without rebuilding any geometry."""
import argparse
from pathlib import Path
from zipfile import ZIP_STORED, ZipFile

REPO = Path(__file__).resolve().parents[1]
NAME = ".tile.json.br"


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("output", type=Path)
    parser.add_argument("--base", type=Path, default=REPO / "work/map-full/saint-petersburg")
    parser.add_argument("--overlays", type=Path, nargs="*")
    args = parser.parse_args()
    layers = args.overlays if args.overlays is not None else [
        REPO / "work/map-overlays/saint-petersburg-parts-20260919",
        REPO / "work/map-overlays/rail-ships-saint-petersburg-20260928",
        REPO / "work/map-overlays/spb-station-platforms-20261003",
        REPO / "work/map-overlays/towers-recovery-20261006",
    ]
    tiles = {p.relative_to(args.base).as_posix(): p for p in args.base.glob(f"15/*/*{NAME}")}
    if not tiles:
        raise ValueError(f"Нет исходных тайлов в {args.base}")
    for root in layers:
        for p in root.glob(f"15/*/*{NAME}"):
            key = p.relative_to(root).as_posix()
            if key in tiles:
                tiles[key] = p
    args.output.parent.mkdir(parents=True, exist_ok=True)
    temp = args.output.with_suffix(args.output.suffix + ".tmp")
    with ZipFile(temp, "w", compression=ZIP_STORED) as archive:
        archive.writestr("version", "street-racer-source-1")
        for key, source in sorted(tiles.items()):
            archive.write(source, key)
    temp.replace(args.output)
    print(f"{len(tiles)} tiles, {args.output.stat().st_size:,} bytes")


if __name__ == "__main__":
    main()
