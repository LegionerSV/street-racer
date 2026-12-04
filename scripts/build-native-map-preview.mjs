import fs from 'node:fs';
import path from 'node:path';
import { brotliDecompressSync } from 'node:zlib';

const center = { lat: 59.9345, lon: 30.3355 };
const roots = [
  'work/map-overlays/towers-recovery-20261006',
  'work/map-overlays/spb-station-platforms-20261003',
  'work/map-overlays/rail-ships-saint-petersburg-20260928',
  'work/map-overlays/saint-petersburg-parts-20260919',
  'work/map-full/saint-petersburg',
];
const major = new Set(['motorway', 'trunk', 'primary', 'secondary']);
const minor = new Set(['tertiary', 'residential', 'unclassified', 'living_street', 'service']);
const factor = 111320 * Math.cos(center.lat * Math.PI / 180);
const point = (lat, lon) => [
  Math.round((lon - center.lon) * factor), Math.round((center.lat - lat) * 111320),
];
const clip = (line, step) => line.filter((p, i) => !i || i === line.length - 1 ||
  Math.hypot(p[0] - line[i - 1][0], p[1] - line[i - 1][1]) >= step ||
  Math.hypot(p[0] - line[i + 1][0], p[1] - line[i + 1][1]) >= step || i % 4 === 0);
const linework = new Map();
const base = roots.at(-1);
let count = 0;
for (const column of fs.readdirSync(path.join(base, '15'))) {
  for (const file of fs.readdirSync(path.join(base, '15', column))) {
    if (!file.endsWith('.tile.json.br')) continue;
    const entry = path.join('15', column, file);
    const source = roots.map(root => path.join(root, entry)).find(candidate => fs.existsSync(candidate));
    const { elements } = JSON.parse(brotliDecompressSync(fs.readFileSync(source)));
    const points = new Map();
    for (const element of elements)
      if (element.type === 'node') points.set(element.id, [element.lat, element.lon]);
    for (const way of elements) {
      if (way.type !== 'way' || !way.nodes || linework.has(way.id)) continue;
      const route = way.tags?.highway;
      const kind = major.has(route) ? 2 : minor.has(route) ? 1 :
        way.tags?.natural === 'water' || way.tags?.waterway === 'riverbank' ? 0 : -1;
      if (kind === -1 || !way.nodes.every(id => points.has(id))) continue;
      const line = clip(way.nodes.map(id => point(...points.get(id))), kind === 2 ? 22 : 12);
      if (line.length > 1) linework.set(way.id, [kind, ...line.flat()]);
    }
    count++;
  }
}
const boundary = JSON.parse(fs.readFileSync('scripts/map-coverage/saint-petersburg.geojson', 'utf8'));
const polygons = boundary.features.flatMap(f => f.geometry.coordinates);
const projectRing = ring => ring.flatMap(([lon, lat]) => point(lat, lon));
const outlines = polygons.map(polygon => projectRing(polygon[0]));
const coverage = polygons.flatMap(polygon => polygon.map(projectRing));
const target = process.argv[2] ?? 'native/nevsky/assets/city/overview.json';
fs.writeFileSync(target, JSON.stringify({ outlines, coverage, lines: [...linework.values()] }));
console.log(`${count} тайлов, ${linework.size} линий, ${fs.statSync(target).size} Б`);
