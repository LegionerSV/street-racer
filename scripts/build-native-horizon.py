import argparse
import json
import math
import random
from pathlib import Path
import struct
import subprocess
from zipfile import ZipFile
from PIL import Image, ImageDraw, ImageFilter

parser = argparse.ArgumentParser(description="Собрать дальний рельеф и силуэты из нативного кэша")
parser.add_argument("cache", type=Path)
args = parser.parse_args()
out = Path(__file__).resolve().parents[1] / "native/nevsky/assets/city"
center = json.loads((out / "city.json").read_bytes())["center"]
latitude, longitude = center["lat"], center["lon"]
scale = 111320 * math.cos(math.radians(latitude))
sector_size = 4096
ground_step = 256

def world(lat, lon):
    return ((lon - longitude) * scale, (latitude - lat) * 111320)

source = r"""
const fs = require('node:fs');
const {brotliDecompressSync} = require('node:zlib');
const source = fs.readFileSync(0);
const areas = [];
const buildings = [];
const treeRows = [];

function cover(tags) {
    if (!tags) return '';
    const {natural, landuse, waterway, leisure} = tags;
    if (natural === 'water' || ['reservoir', 'basin'].includes(landuse) || waterway === 'riverbank') return 'water';
    if (natural === 'wood' || landuse === 'forest') return 'wood';
    if (['scrub', 'wetland', 'heath'].includes(natural)) return 'scrub';
    if (['meadow', 'grass', 'recreation_ground', 'greenery', 'orchard'].includes(landuse) ||
        ['grassland', 'meadow'].includes(natural) || ['park', 'garden', 'pitch'].includes(leisure)) return 'grass';
    if (['farmland', 'farmyard', 'allotments'].includes(landuse)) return 'fields';
    if (['residential', 'commercial', 'retail', 'industrial', 'construction'].includes(landuse)) return 'urban';
    return '';
}

function rings(members, ways, ring, inner) {
    const parts = members.filter(member => member.type === 'way' && (member.role === 'inner') === inner)
        .map(member => ways.get(member.ref)?.nodes).filter(part => part && part.length > 1);
    const result = [];
    while (parts.length) {
        const sequence = parts.pop().slice();
        while (sequence[0] !== sequence.at(-1)) {
            const tail = sequence.at(-1);
            const index = parts.findIndex(part => part[0] === tail || part.at(-1) === tail);
            if (index < 0) break;
            const part = parts.splice(index, 1)[0].slice();
            if (part.at(-1) === tail) part.reverse();
            sequence.push(...part.slice(1));
        }
        const boundary = ring(sequence);
        if (boundary) result.push(boundary);
    }
    return result;
}

function buildingHeight(tags) {
    const number = value => Number.parseFloat(typeof value === 'string' ? value.replace(',', '.') : value);
    const height = number(tags.height);
    if (Number.isFinite(height)) return height;
    const levels = number(tags['building:levels']);
    if (Number.isFinite(levels)) return levels * 3.1;
    if (['shed', 'garage', 'garages', 'service'].includes(tags.building)) return 3.5;
    if (['apartments', 'commercial', 'industrial', 'retail'].includes(tags.building)) return 10;
    return 6;
}

for (let offset = 0; offset < source.length;) {
    const length = source.readUInt32LE(offset);
    offset += 4;
    const {elements} = JSON.parse(brotliDecompressSync(source.subarray(offset, offset + length)));
    offset += length;
    const nodes = new Map(elements.filter(element => element.type === 'node').map(element => [element.id, element]));
    const ways = new Map(elements.filter(element => element.type === 'way').map(element => [element.id, element]));
    const point = node => [node.lat, node.lon];
    const ring = refs => {
        if (refs.length < 4 || refs[0] !== refs.at(-1)) return null;
        const points = refs.map(id => nodes.get(id));
        return points.every(Boolean) ? points.map(point) : null;
    };
    for (const element of elements) {
        const {id, tags} = element;
        const kind = cover(tags);
        if (element.type === 'relation' && tags?.type === 'multipolygon' && kind) {
            const outer = rings(element.members, ways, ring, false);
            if (outer.length) areas.push(['r'+id, kind, outer, rings(element.members, ways, ring, true)]);
        }
        if (element.type !== 'way') continue;
        if (tags?.natural === 'tree_row') {
            const points = element.nodes.map(ref => nodes.get(ref));
            if (points.length >= 2 && points.every(Boolean)) treeRows.push([id, points.map(point)]);
        }
        const boundary = ring(element.nodes);
        if (!boundary) continue;
        if (kind) areas.push(['w'+id, kind, [boundary], []]);
        if (!tags?.building || ['no', 'roof', 'construction', 'ruins'].includes(tags.building)) continue;
        const height = buildingHeight(tags);
        if (height < 3 || height > 210) continue;
        const latitudes = boundary.map(([lat]) => lat);
        const longitudes = boundary.map(([, lon]) => lon);
        buildings.push([id, Math.min(...latitudes), Math.min(...longitudes),
            Math.max(...latitudes), Math.max(...longitudes), height]);
    }
}
process.stdout.write(JSON.stringify({areas, buildings, treeRows}));
"""
areas = {}
boxes = {}
rows = {}
with ZipFile(args.cache) as archive:
    wanted = sorted(name for name in archive.namelist()
                    if name.startswith("15/") and name.endswith(".tile.json.br"))
    for start in range(0, len(wanted), 45):
        stream = bytearray()
        for name in wanted[start:start + 45]:
            data = archive.read(name)
            stream.extend(struct.pack("<I", len(data)))
            stream.extend(data)
        parsed = json.loads(subprocess.check_output(["node", "-e", source], input=stream))
        for area in parsed["areas"]:
            old = areas.get(area[0])
            if not old or sum(map(len, area[2])) > sum(map(len, old[2])):
                areas[area[0]] = area
        for item in parsed["buildings"]:
            boxes[item[0]] = item
        for key, row in parsed["treeRows"]:
            rows[key] = row

grid = (out / "terrain.bin").read_bytes()
magic, dim, offset_x, offset_z, step = struct.unpack_from("<4sIfff", grid)
if magic != b"DEM1":
    raise ValueError("Неподдерживаемая сетка высот")

xmin = math.floor(offset_x / sector_size) * sector_size
zmin = math.floor(offset_z / sector_size) * sector_size
xmax = math.ceil((offset_x + (dim - 1) * step) / sector_size) * sector_size
zmax = math.ceil((offset_z + (dim - 1) * step) / sector_size) * sector_size
def height(x, z):
    tx = min(dim - 1, max(0, (x - offset_x) / step))
    tz = min(dim - 1, max(0, (z - offset_z) / step))
    ix, iz = min(int(tx), dim - 2), min(int(tz), dim - 2)
    a, b = struct.unpack_from("<ff", grid, 20 + 4 * (iz * dim + ix))
    c, d = struct.unpack_from("<ff", grid, 20 + 4 * ((iz + 1) * dim + ix))
    return (a + (b - a) * (tx - ix)) * (1 - (tz - iz)) + (c + (d - c) * (tx - ix)) * (tz - iz)

datum = height(0, 0)
texture_step = 64
w = round((xmax - xmin) / texture_step)
h = round((zmax - zmin) / texture_step)

def pixel(x, z):
    return ((x - xmin) * w / (xmax - xmin), (z - zmin) * h / (zmax - zmin))

def area(ring):
    return abs(sum(a[0] * b[1] - a[1] * b[0] for a, b in zip(ring, ring[1:] + ring[:1]))) * .5

cover_base = (129,130,131)
colors = {'grass':(125,130,124),'wood':(116,124,120),'fields':(132,131,123),'scrub':(126,129,124),
          'urban':(131,129,128),'water':(111,123,136)}
codes={'grass':1,'wood':2,'fields':3,'scrub':4,'urban':5,'water':6}
image=Image.new('RGB',(w,h),cover_base)
classes=Image.new('L',(w,h),0)
draw=ImageDraw.Draw(image)
kind_draw=ImageDraw.Draw(classes)
# Участки без данных получают нейтральный тон.
for yy in range(h):
    for xx in range(w):
        tint=round(2*math.sin(xx*.08+yy*.10)+2*math.sin(xx*.024-yy*.045))
        image.putpixel((xx,yy),tuple(c+tint for c in cover_base))

def project(ring):
    return [pixel(*world(lat,lon)) for lat,lon in ring]
def paint(outers,inners,kind,variance=0):
    color=tuple(min(255,max(0,ch+variance)) for ch in colors[kind])
    if not inners:
        for rim in outers:
            draw.polygon(rim, fill=color)
            kind_draw.polygon(rim,fill=codes[kind])
        return
    mask=Image.new('1',(w,h),0)
    md=ImageDraw.Draw(mask)
    for rim in outers: md.polygon(rim,fill=1)
    for hole in inners: md.polygon(hole,fill=0)
    image.paste(color,(0,0,w,h),mask)
    classes.paste(codes[kind],(0,0,w,h),mask)

items=[]
for key,kind,outer,inner in areas.values():
    outers=[project(r) for r in outer]
    holes=[project(r) for r in inner]
    size=sum(area(r) for r in outers)
    if size>=1:
        items.append((kind=='water',-size,key,kind,outers,holes))
for water,size,key,kind,outer,inner in sorted(items):
    jitter=0 if water else (int(key[1:])%9)-4
    paint(outer,inner,kind,jitter)
hydro=json.loads((out.parent / "water/petersburg-hydrography.json").read_bytes())
for polygons in (hydro['sea'],hydro['rivers']):
    for rings in polygons:
        ps=[[pixel(*world(lat,lon)) for lon,lat in ring] for ring in rings]
        paint(ps[:1],ps[1:],'water')
image.filter(ImageFilter.GaussianBlur(radius=.75)).save(out / "horizon-cover.png", optimize=True)

def land_class(x,z):
    u,v=pixel(x,z)
    if 0<=u<w and 0<=v<h:
        return classes.getpixel((int(u),int(v)))
    return 0

def tile_key(x, z):
    return int(x // sector_size), int(z // sector_size)

def terrain_y(x, z):
    if land_class(x, z) == codes["water"]:
        return -datum + .2
    return height(x, z) - datum

def woodland():
    cells = {}
    spacing = 58
    rng = random.Random(3317)
    for z in range(zmin + spacing // 2, zmax, spacing):
        for x in range(xmin + spacing // 2, xmax, spacing):
            if land_class(x, z) != codes["wood"]:
                continue
            ax, az = x + rng.uniform(-17, 17), z + rng.uniform(-17, 17)
            if land_class(ax, az) != codes["wood"]:
                ax, az = x, z
            cells[round(ax / 18), round(az / 18)] = (
                ax, az, rng.uniform(19, 28), rng.uniform(10.5, 20.5), rng.randrange(360)
            )
    return cells

def add_tree_rows(cells):
    for row in rows.values():
        points = [world(*p) for p in row]
        for (x, z), (end_x, end_z) in zip(points, points[1:]):
            length = math.hypot(end_x - x, end_z - z)
            if not 0 < length <= 550:
                continue
            for i in range(math.ceil(length / 15)):
                fraction = i * 15 / length
                px, pz = x + (end_x - x) * fraction, z + (end_z - z) * fraction
                key = round(px / 18), round(pz / 18)
                if xmin <= px < xmax and zmin <= pz < zmax and land_class(px, pz) != codes["water"]:
                    cells.setdefault(key, (px, pz, 4.2, 9.5 + (sum(key) % 5), (sum(key) * 67) % 360))

def buildings():
    bins = {}
    for _, la, lo, lb, le, high in boxes.values():
        x, z = world(la, lo)
        u, v = world(lb, le)
        xc, zc = (x + u) * .5, (z + v) * .5
        width, depth = u - x, z - v
        if not (xmin <= xc < xmax and zmin <= zc < zmax and 5 <= min(width, depth) and max(width, depth) <= 260):
            continue
        key = math.floor(xc / 65), math.floor(zc / 65)
        base = height(xc, zc) - datum
        previous = bins.get(key)
        if previous is None or base + high > previous[2] + previous[5]:
            bins[key] = (xc, zc, base, width, depth, high)
    return bins.values()

woods = woodland()
add_tree_rows(woods)
roofs = list(buildings())
chunks = {}
for x, z, radius, high, angle in woods.values():
    key = tile_key(x, z)
    foliage, _ = chunks.setdefault(key, ([], []))
    foliage.append((round(x - key[0] * sector_size), round(z - key[1] * sector_size),
                    round(terrain_y(x, z) * 10), round(radius * 10), round(high * 10), angle))
for x, z, base, width, depth, high in roofs:
    key = tile_key(x, z)
    _, buildings_in_chunk = chunks.setdefault(key, ([], []))
    buildings_in_chunk.append((round(x - key[0] * sector_size), round(z - key[1] * sector_size),
                               round(base * 10), round(width * 10), round(depth * 10), round(high * 10)))

columns = (xmax - xmin) // ground_step + 1
rows_count = (zmax - zmin) // ground_step + 1
with (out / "horizon.bin").open("wb") as file:
    file.write(struct.pack("<4s7i", b"HRZ1", xmin, zmin, ground_step, columns, rows_count, sector_size, len(chunks)))
    offset = file.tell() + len(chunks) * 20 + columns * rows_count * 2
    for (x, z), (foliage, buildings_in_chunk) in sorted(chunks.items()):
        file.write(struct.pack("<5i", x, z, offset, len(foliage), len(buildings_in_chunk)))
        offset += (len(foliage) + len(buildings_in_chunk)) * 12
    for z in range(zmin, zmax + 1, ground_step):
        for x in range(xmin, xmax + 1, ground_step):
            file.write(struct.pack("<h", round((terrain_y(x, z) - .3) * 10)))
    for foliage, buildings_in_chunk in (value for _, value in sorted(chunks.items())):
        for record in (*foliage, *buildings_in_chunk):
            file.write(struct.pack("<6h", *record))

print(f"{len(wanted)} tiles, {len(items)} cover polygons, {len(woods)} vegetation groups, "
      f"{len(roofs)} building profiles, {len(chunks)} sectors, {columns}x{rows_count} terrain samples")
