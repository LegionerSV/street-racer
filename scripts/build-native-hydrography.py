"""Build the native Baltic shoreline and Neva layer from the regional OSM extract."""

import argparse
import json
from pathlib import Path

import osmium
from shapely import STRtree, from_wkb
from shapely.geometry import LineString, Point, box
from shapely.ops import polygonize, unary_union


GULF_BOUNDS = (29.20, 59.60, 30.30, 60.28)
NEVA_RELATIONS = {72500, 1114249, 2599821}
TARGET = Path(__file__).resolve().parents[1] / "native/nevsky/assets/water/petersburg-hydrography.json"


class Coastline(osmium.SimpleHandler):
    def __init__(self, bounds):
        super().__init__()
        self.bounds = bounds
        self.lines = []
        self.sides = []

    def way(self, way):
        if way.tags.get("natural") != "coastline":
            return
        coords = [(node.lon, node.lat) for node in way.nodes if node.location.valid()]
        if len(coords) < 2:
            return
        local = self.bounds.intersection(LineString(coords))
        if local.is_empty or local.length == 0:
            return
        self.lines.append(local)
        for (x, y), (a, b) in zip(coords, coords[1:]):
            middle_x, middle_y = (x + a) / 2, (y + b) / 2
            if not self.bounds.contains(Point(middle_x, middle_y)):
                continue
            dx, dy = a - x, b - y
            length = (dx * dx + dy * dy) ** .5
            if not length:
                continue
            # OSM coastlines have water on the right of their direction.
            offset = min(.00003, length / 5) / length
            self.sides.append((
                Point(middle_x + dy * offset, middle_y - dx * offset),
                Point(middle_x - dy * offset, middle_y + dx * offset),
                length,
            ))

    def sea(self):
        faces = list(polygonize(unary_union([self.bounds.boundary, *self.lines])))
        index = STRtree(faces)
        votes = [0.] * len(faces)
        for water, land, length in self.sides:
            for side, weight in ((water, length), (land, -length)):
                for face in index.query(side, predicate="within"):
                    votes[face] += weight
        return unary_union([face for face, vote in zip(faces, votes) if vote > 0])


class Neva(osmium.SimpleHandler):
    def __init__(self):
        super().__init__()
        self.factory = osmium.geom.WKBFactory()
        self.rivers = []

    def area(self, area):
        if not area.from_way() and area.orig_id() in NEVA_RELATIONS:
            self.rivers.append(from_wkb(bytes.fromhex(self.factory.create_multipolygon(area))))


def encode(geometry):
    def coordinates(ring):
        return [[round(x, 6), round(y, 6)] for x, y in list(ring.coords)[:-1]]

    if geometry.is_empty:
        return []
    if geometry.geom_type == "Polygon":
        return [[coordinates(geometry.exterior), *(coordinates(ring) for ring in geometry.interiors)]]
    return [shape for part in geometry.geoms if part.area > 0 for shape in encode(part)]


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("extract", type=Path)
    parser.add_argument("--out", type=Path, default=TARGET)
    args = parser.parse_args()
    coast = Coastline(box(*GULF_BOUNDS))
    coast.apply_file(str(args.extract), locations=True)
    sea = coast.sea().simplify(.00002, preserve_topology=True)
    if not all(sea.covers(Point(*point)) for point in [(30.1475, 59.98205), (29.85, 59.96)]):
        raise SystemExit("Береговая линия не замкнула акваторию залива.")
    if any(sea.covers(Point(*point)) for point in [(30.210, 59.998), (29.771, 59.991), (30.0, 59.84)]):
        raise SystemExit("Полигон залива включает сушу.")
    neva = Neva()
    neva.apply_file(str(args.extract), locations=True)
    if len(neva.rivers) != len(NEVA_RELATIONS):
        raise SystemExit("В выгрузке отсутствуют один или несколько полигонов Невы.")
    river = unary_union(neva.rivers).simplify(.000012, preserve_topology=True)
    if not river.covers(Point(30.312, 59.94298)):
        raise SystemExit("Полигон Невы не покрыл контрольную точку.")
    data = {"source": args.extract.name, "sea": encode(sea), "rivers": encode(river)}
    args.out.parent.mkdir(parents=True, exist_ok=True)
    args.out.write_text(json.dumps(data, ensure_ascii=False, separators=(",", ":")) + "\n", encoding="utf-8")
    print(f"Морских полигонов: {len(data['sea'])}, речных: {len(data['rivers'])}")


if __name__ == "__main__":
    main()

