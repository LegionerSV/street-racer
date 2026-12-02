import fs from 'node:fs';
import path from 'node:path';
import { brotliDecompressSync } from 'node:zlib';
import { buildWorld, createRoutes, outgoing, allowedTurn } from '../game/network';
import { CHUNK_SIZE, toGeo, toLocal } from '../game/geo';
import { respawnPose } from '../game/driving-safety';
import { laneOffsets } from '../game/lanes';
import { signalApproaches } from '../game/signal-approaches';
import { sourceTilesForLocalBounds } from '../game/stream-coverage';
import { sourceTileKey } from '../game/source-tiles';
import type { Edge, ElevationGrid, OSMElement, Point, RegionData } from '../game/types';

const folder = 'native/nevsky/assets/city';
const inputs = process.argv.slice(2);
if (inputs.length > 1 || inputs.some(arg => arg.startsWith('--')))
  throw new Error('Укажите один каталог исходных тайлов или запустите без аргументов.');
const tiles = inputs[0] ?? 'work/map-full/saint-petersburg';
const tileSources = path.resolve(tiles) === path.resolve('work/map-full/saint-petersburg')
  ? ['work/map-overlays/spb-station-platforms-20261003',
     'work/map-overlays/rail-ships-saint-petersburg-20260928',
     'work/map-overlays/saint-petersburg-parts-20260919', tiles]
  : [tiles];
const [minX, maxX, minZ, maxZ] = [-8, 10, -12, 7];
const center = { lat: 59.9345, lon: 30.3355 };
const read = (file: string) => JSON.parse(brotliDecompressSync(fs.readFileSync(file)).toString());
const position = (p: Point) => [p.x, p.y, -p.z].map(n => Math.round(n * 1000) / 1000);
const grid = (raw: ElevationGrid): ElevationGrid => ({
  ...raw, values: Float32Array.from(raw.values), patches: raw.patches?.map(grid),
});
const bounds = {
  minX: minX * CHUNK_SIZE, maxX: maxX * CHUNK_SIZE,
  minZ: minZ * CHUNK_SIZE, maxZ: maxZ * CHUNK_SIZE,
};
const inside = (p: Point, pad: number) => p.x > bounds.minX + pad && p.x < bounds.maxX - pad &&
  p.z > bounds.minZ + pad && p.z < bounds.maxZ - pad;
const insideRace = (p: Point, pad: number) => inside(p, pad) && p.z > -1500 + pad;
const fixture: RegionData = read('game/fixtures/nevsky-video.json.br');
const elements = new Map<string, OSMElement>();
const loadedTiles: string[] = [];
const tileBounds = {
  minX: bounds.minX - 360, maxX: bounds.maxX + 360,
  minZ: bounds.minZ - 360, maxZ: bounds.maxZ + 360,
};
for (const id of sourceTilesForLocalBounds(center, tileBounds)) {
  const name = path.join('15', String(id.x), id.y + '.tile.json.br');
  const file = tileSources.map(folder => path.join(folder, name)).find(candidate => fs.existsSync(candidate));
  if (!file) throw new Error('Исходный тайл отсутствует: ' + name);
  const tile = read(file);
  if (!tile.elements?.length) throw new Error('Пустой исходный тайл: ' + file);
  loadedTiles.push(sourceTileKey(id));
  for (const element of tile.elements as OSMElement[]) elements.set(element.type + element.id, element);
}
for (const element of fixture.elements) elements.set(element.type + element.id, element);
console.log('Исходные тайлы', loadedTiles.length, 'объекты', elements.size);
const world = buildWorld({
  ...fixture, center, elements: [...elements.values()], loadedTiles,
  elevation: grid(read('game/fixtures/nevsky-wide-elevation.json.br')),
}, false);
console.log('Дорожная сеть', world.edges.length, 'дуг');

const graphEdges = world.edges.filter(e => !e.unloaded && !e.blocked && e.length > 1 &&
  e.points.every(p => inside(p, 18)));
const allowed = new Set(graphEdges.map(e => e.stableId));
const districtOptions = [
  { name: 'Невский проспект', target: { x: -505, y: 0, z: 4 }, avenue: true },
  { name: 'Канал Грибоедова', target: toLocal(59.93420, 30.32670, center), avenue: false },
  { name: 'Набережная Фонтанки', target: toLocal(59.93290, 30.34890, center), avenue: false },
  { name: 'Витебский вокзал', target: toLocal(59.91973, 30.32948, center), avenue: false },
];
function spawn(edge: Edge, at: number) {
  const pose = respawnPose(edge, world.drivingSide, at);
  return [...position(pose.point), -pose.heading];
}
const starts = districtOptions.map(opt => {
  const candidates = graphEdges.filter(e => e.length > 28 && e.category !== 'service' &&
    !e.tunnel && !e.bridge && (!opt.avenue || e.name === opt.name && e.points.at(-1)!.x > e.points[0].x));
  const best = candidates.flatMap(e => {
    const poses = [];
    for (let at = 12; at < e.length - 8; at += 10) {
      const p = respawnPose(e, world.drivingSide, at).point;
      poses.push({ edge: e, at, distance: Math.hypot(p.x - opt.target.x, p.z - opt.target.z) });
    }
    return poses;
  }).sort((a, b) => a.distance - b.distance)[0];
  if (!best) throw new Error('Нет полосы для старта: ' + opt.name);
  const geo = toGeo(opt.target, center);
  return { id: opt.name, name: opt.name, lat: geo.lat, lon: geo.lon, start: spawn(best.edge, best.at),
    edge: best.edge.stableId };
});
const signals = new Map(world.nodes.filter(n => n.signal)
  .flatMap(n => signalApproaches(world, n.id).map(a => [a.edge, a.axis] as const)));
const roadData = graphEdges.map(e => ({
  id: e.stableId, name: e.name, width: e.width, lanes: e.combinedLanes ?? e.lanes,
  estimated: e.laneProfile?.source !== 'osm', offsets: laneOffsets(e, world.drivingSide),
  speed: e.speed, bridge: e.bridge, tunnel: e.tunnel, points: e.points.map(position),
  from: e.from, to: e.to, way: e.way, category: e.category, shared: e.laneProfile?.shared ?? false,
  signal: signals.get(e.stableId) ?? -1,
  next: outgoing(world, e.to).filter(next => allowed.has(next.stableId) &&
    allowedTurn(world, e, next)).map(next => next.stableId),
}));
const insideRoads = new Set(graphEdges.filter(e => e.points.every(p => insideRace(p, 100))).map(e => e.stableId));
const excludedFromRace = world.edges.filter(edge => !edge.blocked && !insideRoads.has(edge.stableId));
for (const edge of excludedFromRace) edge.blocked = true;

const raceRoutes = new Map<string, ReturnType<typeof createRoutes>[number]>();
for (const district of starts) {
  const first = graphEdges.find(e => e.stableId === district.edge)!;
  const choices = graphEdges.filter(e => !e.blocked && e.length > 40 && !e.tunnel &&
    e.category !== 'service' && Math.hypot(e.points[0].x - first.points[0].x, e.points[0].z - first.points[0].z) < 480)
    .sort((a, b) => Number(b.name === first.name) - Number(a.name === first.name) || b.width - a.width);
  const local = new Map<string, string>();
  for (const edge of [first, ...choices.slice(0, 8)]) {
    if (edge.blocked) continue;
    for (const route of createRoutes(world, edge.stableId, true)) {
      if (local.has(route.kind) || !route.points.every(p => insideRace(p, 70))) continue;
      local.set(route.kind, route.id);
      raceRoutes.set(route.id, route);
      console.log(district.name, route.kind, Math.round(route.length), route.id);
    }
    if (local.size === 2) break;
  }
}
const routes = [...raceRoutes.values()].map((route, index) => {
  if (index !== 0 || route.kind !== 'sprint') return route;
  const end = route.cumulative.findIndex(distance => distance >= 2300);
  if (end < 1 || end === route.points.length - 1) return route;
  const point = route.points[end];
  const finalEdge = route.edges.findIndex(id => graphEdges.find(e => e.stableId === id)
    ?.points.some(p => p.x === point.x && p.y === point.y && p.z === point.z));
  return { ...route, id: route.id + '-nevsky', points: route.points.slice(0, end + 1),
    length: route.cumulative[end], edges: route.edges.slice(0, finalEdge < 0 ? undefined : finalEdge + 1) };
}).map(r => ({
  id: r.id, kind: r.kind, title: r.title, laps: r.laps,
  length: r.length, points: r.points.map(position), edges: r.edges,
}));
const drive = graphEdges.filter(e => e.name === 'Невский проспект' &&
  e.points.at(-1)!.x > e.points[0].x).flatMap(e => {
  const points = [];
  for (let at = Math.min(6, e.length / 2); at < e.length; at += 9) points.push(spawn(e, at));
  return points;
}).sort((a, b) => a[0] - b[0]);

type NativeRoute = typeof routes[number];
const verifiedRoutes = (JSON.parse(fs.readFileSync('game/fixtures/native-spb-routes.json', 'utf8')) as NativeRoute[])
  .filter(route => route.edges.every(id => allowed.has(id)));
const newRoutes = routes.filter(route => !verifiedRoutes.some(original => original.id === route.id ||
  original.kind === route.kind && Math.hypot(original.points[0][0] - route.points[0][0], original.points[0][2] - route.points[0][2]) < 45));
for (const edge of excludedFromRace) edge.blocked = false;

fs.mkdirSync(folder, { recursive: true });
const chunks: { x: number; z: number }[] = [];
for (let x = minX; x < maxX; x++) {
  for (let z = minZ; z < maxZ; z++) {
    chunks.push({ x, z });
  }
}
const meta = { center, size: CHUNK_SIZE, districts: starts, chunks, roads: roadData,
  routes: [...verifiedRoutes, ...newRoutes], drive,
  water: world.areas.filter(a => a.kind === 'water' && a.points.some(p => inside(p, 0))).map(a => a.points.map(position)) };
fs.writeFileSync(path.join(folder, 'city.json'), JSON.stringify(meta));
console.log('Готово:', starts.length, 'стартов,', meta.routes.length, 'маршрутов');
