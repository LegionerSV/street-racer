"""Pack the local S3 mirror for random access without rebuilding any geometry."""
import argparse
from collections import defaultdict
import json
import math
from pathlib import Path
from shutil import copyfileobj
import subprocess
from tempfile import TemporaryFile
import xml.etree.ElementTree as ET
from zipfile import ZIP_DEFLATED, ZIP_STORED, ZipFile

REPO = Path(__file__).resolve().parents[1]
NAME = ".tile.json.br"
SIDEWALKS = "sidewalks/"


def sidewalk_tags(tags):
    if tags.get("footway") != "sidewalk" or tags.get("highway") not in {"footway", "path", "cycleway", None}:
        return None
    if tags.get("area") == "yes" or tags.get("indoor", "no") != "no":
        return None
    if tags.get("location") == "underground" or tags.get("tunnel", "no") not in {"no", "covered", "building_passage"}:
        return None
    bridge = tags.get("bridge", "no") != "no"
    if tags.get("layer", "0") != "0" and not bridge:
        return None
    return {key: tags[key] for key in ("surface", "width", "bridge", "layer") if key in tags}


def tile_at(lat, lon):
    count = 32768
    return (math.floor((lon + 180) / 360 * count),
            math.floor((1 - math.asinh(math.tan(math.radians(lat))) / math.pi) * count / 2))


def index_sidewalks(osm, tiles):
    points = {}
    indexed = defaultdict(list)
    ways = 0
    events = ET.iterparse(osm, events=("start", "end"))
    _, root = next(events)
    for event, element in events:
        if event != "end":
            continue
        if element.tag == "node":
            points[int(element.get("id"))] = [float(element.get("lat")), float(element.get("lon"))]
            root.remove(element)
        elif element.tag == "way":
            tags = sidewalk_tags({tag.get("k"): tag.get("v") for tag in element.findall("tag")})
            if tags is not None:
                coordinates = [points.get(int(node.get("ref"))) for node in element.findall("nd")]
                if len(coordinates) >= 2 and all(point is not None for point in coordinates):
                    touched = set()
                    for a, b in zip(coordinates, coordinates[1:]):
                        ax, ay = tile_at(*a)
                        bx, by = tile_at(*b)
                        for x in range(min(ax, bx), max(ax, bx) + 1):
                            for y in range(min(ay, by), max(ay, by) + 1):
                                tile = f"15/{x}/{y}{NAME}"
                                if tile in tiles:
                                    touched.add(f"{SIDEWALKS}15/{x}/{y}.json")
                    if touched:
                        way = {"id": int(element.get("id")), "points": coordinates, "tags": tags}
                        for tile in touched:
                            indexed[tile].append(way)
                        ways += 1
            root.remove(element)
        elif element.tag in {"bounds", "relation"}:
            root.remove(element)
    return indexed, ways


def add_sidewalks(archive, pbf, osmium, tiles):
    with TemporaryFile() as osm:
        subprocess.run([osmium, "tags-filter", str(pbf), "w/footway=sidewalk",
                        "--output-format=osm", "--output=-"], stdout=osm, check=True)
        osm.seek(0)
        indexed, ways = index_sidewalks(osm, tiles)
    if not indexed:
        raise ValueError(f"В {pbf} нет линий тротуаров для покрытия кэша")
    for tile, sidewalks in sorted(indexed.items()):
        archive.writestr(tile, json.dumps(sidewalks, ensure_ascii=False, separators=(",", ":")),
                         compress_type=ZIP_DEFLATED, compresslevel=3)
    print(f"{ways} тротуаров OSM в {len(indexed)} тайлах")


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("output", type=Path)
    parser.add_argument("--base", type=Path, default=REPO / "work/map-full/saint-petersburg")
    parser.add_argument("--overlays", type=Path, nargs="*")
    parser.add_argument("--from-cache", type=Path, help="Дополнить уже собранный .srtmap, сохранив его тайлы")
    parser.add_argument("--sidewalk-pbf", type=Path, help="Исходный снимок OSM для отдельных линий тротуаров")
    parser.add_argument("--osmium", default="osmium", help="Путь к исполняемому файлу osmium")
    args = parser.parse_args()
    if args.from_cache and args.overlays is not None:
        parser.error("--overlays применяется только при упаковке исходных тайлов")
    layers = args.overlays if args.overlays is not None else [
        REPO / "work/map-overlays/saint-petersburg-parts-20260919",
        REPO / "work/map-overlays/rail-ships-saint-petersburg-20260928",
        REPO / "work/map-overlays/spb-station-platforms-20261003",
        REPO / "work/map-overlays/towers-recovery-20261006",
    ]
    args.output.parent.mkdir(parents=True, exist_ok=True)
    temp = args.output.with_suffix(args.output.suffix + ".tmp")
    try:
        with ZipFile(temp, "w", compression=ZIP_STORED) as archive:
            if args.from_cache:
                with ZipFile(args.from_cache) as source:
                    tiles = {entry.filename for entry in source.infolist() if entry.filename.startswith("15/")
                             and entry.filename.endswith(NAME)}
                    if not tiles or source.read("version") != b"street-racer-source-1":
                        raise ValueError(f"Неподдерживаемый кэш {args.from_cache}")
                    for entry in source.infolist():
                        if args.sidewalk_pbf and entry.filename.startswith(SIDEWALKS):
                            continue
                        with source.open(entry) as before, archive.open(entry, "w") as after:
                            copyfileobj(before, after)
            else:
                tiles = {p.relative_to(args.base).as_posix(): p for p in args.base.glob(f"15/*/*{NAME}")}
                if not tiles:
                    raise ValueError(f"Нет исходных тайлов в {args.base}")
                for root in layers:
                    for p in root.glob(f"15/*/*{NAME}"):
                        key = p.relative_to(root).as_posix()
                        if key in tiles:
                            tiles[key] = p
                archive.writestr("version", "street-racer-source-1")
                for key, source in sorted(tiles.items()):
                    archive.write(source, key)
            if args.sidewalk_pbf:
                add_sidewalks(archive, args.sidewalk_pbf, args.osmium, tiles)
        temp.replace(args.output)
    finally:
        temp.unlink(missing_ok=True)
    print(f"{len(tiles)} tiles, {args.output.stat().st_size:,} bytes")


if __name__ == "__main__":
    main()
