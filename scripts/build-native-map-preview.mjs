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
const waterAreas = new Map();
const waterOnly = process.argv.includes('--water-only');
const customTarget = process.argv.slice(2).find(arg => !arg.startsWith('--'));
const target = customTarget ?? 'native/nevsky/assets/city/overview.json';
const waterTarget = customTarget ? customTarget.replace(/\.json$/, '') + '-water.json' :
  'native/nevsky/assets/water/overview-water.json';
const base = roots.at(-1);
let count = 0;
for (const column of fs.readdirSync(path.join(base, '15'))) {
  for (const file of fs.readdirSync(path.join(base, '15', column))) {
    if (!file.endsWith('.tile.json.br')) continue;
    const entry = path.join('15', column, file);
    const source = roots.map(root => path.join(root, entry)).find(candidate => fs.existsSync(candidate));
    const { elements } = JSON.parse(brotliDecompressSync(fs.readFileSync(source)));
    const points = new Map();
    const ways = new Map();
    for (const element of elements)
      if (element.type === 'node') points.set(element.id, [element.lat, element.lon]);
      else if (element.type === 'way' && element.nodes) ways.set(element.id, element.nodes);
    for (const relation of elements) {
      if (relation.type !== 'relation' || relation.tags?.type !== 'multipolygon' ||
          (relation.tags.natural !== 'water' && relation.tags.waterway !== 'riverbank') ||
          waterAreas.has(relation.id)) continue;
      const members = relation.members?.filter(member => member.type === 'way') ?? [];
      const outer = rings(members.filter(member => member.role !== 'inner'), ways, points);
      const inner = rings(members.filter(member => member.role === 'inner'), ways, points);
      if (!outer?.length || !inner) continue;
      const polygons = outer.map(ring => [ring, ...inner.filter(hole => contains(ring, hole[0]))]);
      waterAreas.set(relation.id, polygons.map(polygon => polygon.map(ring => ring.flat())));
    }
    count++;
    if (waterOnly) continue;
    for (const way of elements) {
      if (way.type !== 'way' || !way.nodes || linework.has(way.id)) continue;
      const route = way.tags?.highway;
      const kind = major.has(route) ? 2 : minor.has(route) ? 1 :
        way.tags?.natural === 'water' || way.tags?.waterway === 'riverbank' ? 0 : -1;
      if (kind === -1 || !way.nodes.every(id => points.has(id))) continue;
      const line = clip(way.nodes.map(id => point(...points.get(id))), kind === 2 ? 22 : 12);
      if (line.length > 1) linework.set(way.id, [kind, ...line.flat()]);
    }
  }
}
fs.writeFileSync(waterTarget, '[\n' + [...waterAreas.entries()].sort(([a], [b]) => a - b)
  .flatMap(([, polygons]) => polygons.map(polygon => JSON.stringify(polygon))).join(',\n') + '\n]\n');
console.log(`${count} тайлов, ${waterAreas.size} водных отношений, ${fs.statSync(waterTarget).size} Б`);
if (waterOnly) process.exit(0);
const boundary = JSON.parse(fs.readFileSync('scripts/map-coverage/saint-petersburg.geojson', 'utf8'));
const polygons = boundary.features.flatMap(f => f.geometry.coordinates);
const projectRing = ring => ring.flatMap(([lon, lat]) => point(lat, lon));
const outlines = polygons.map(polygon => projectRing(polygon[0]));
const coverage = polygons.flatMap(polygon => polygon.map(projectRing));
fs.writeFileSync(target, JSON.stringify({ outlines, coverage, lines: [...linework.values()] }));
console.log(`${count} тайлов, ${linework.size} линий, ${fs.statSync(target).size} Б`);

function rings(members, ways, points) {
  const pending = members.map(({ref}) => ways.get(ref));
  if (pending.some(line => !line || line.length < 2)) return null;
  const result = [];
  while (pending.length) {
    const chain = [...pending.pop()];
    while (chain[0] !== chain.at(-1)) {
      const tail = chain.at(-1);
      const index = pending.findIndex(line => line[0] === tail || line.at(-1) === tail);
      if (index < 0) return null;
      const [next] = pending.splice(index, 1);
      chain.push(...(next[0] === tail ? next.slice(1) : next.slice(0, -1).reverse()));
    }
    if (chain.some(id => !points.has(id))) return null;
    const ring = chain.slice(0, -1).map(id => point(...points.get(id)))
      .filter(([x, y], i, vertices) => {
        const [lastX, lastY] = vertices.at(i - 1);
        return x !== lastX || y !== lastY;
      });
    if (ring.length >= 3) result.push(ring);
  }
  return result;
}

function contains(ring, [x, y]) {
  let inside = false;
  for (let i = 0, j = ring.length - 1; i < ring.length; j = i++) {
    const [a, b] = ring[i], [c, d] = ring[j];
    if ((b > y) !== (d > y) && x < (c - a) * (y - b) / (d - b) + a) inside = !inside;
  }
  return inside;
}
