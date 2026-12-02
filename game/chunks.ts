import { treeDimensions } from './tree-dimensions';
import earcut from 'earcut';
import {
  bridgeRailingSpans,
  embankmentRailingSpans,
  facesWater,
} from './bridge-railings';
import { appendParapet } from './parapet';
import { shorelineSpans } from './shoreline';
import { parkFencePadding, parkFenceSpan } from './park-fences';
import { ASPHALT_COLOUR } from './surface-textures';
import { coverageBounds } from './stream-coverage';
import { carriagewayJoin, type CarriagewayJoin } from './carriageways';
import { cutSoil } from './terrain-cutouts';
import { junctionSurfaces } from './junction-surfaces';
import { blendGroundHeight } from './ground-height';
import {
  SpatialGrid,
  boundsOf,
  roadPrism,
  footprintPrism,
  surfacePrism,
  subtractPrisms,
  type Prism,
} from './geometry';
import {
  appendBuilding,
  appendBuildingSilhouette,
  buildingPartMasks,
  isRoofOnly,
} from './buildings';
import { worldLandmarks, appendLandmark } from './landmarks';
import { appendShip, isShipTags } from './ships';
import { dashSpans, periodicOffsets } from './markings';
import {
  BRIDGE_DECK_THICKNESS,
  SIDEWALK_WIDTH,
  CURB_WIDTH,
  CURB_HEIGHT,
} from './clearance';
import type {
  Building,
  ChunkData,
  Edge,
  MeshData,
  Point,
  ParkedWagon,
  Settings,
  World,
} from './types';
import {
  CHUNK_SIZE,
  distance2,
  mixPoint,
  polygonContains,
  projectOnSegment,
  resample,
  sampleElevation,
  seeded,
  smooth,
  tileKey,
} from './geo';

export class ChunkBudget<T> {
  private entries = new Map<string, T>();
  private weights = new Map<string, number>();
  private totalWeight = 0;
  constructor(
    public limit: number,
    readonly maxWeight = Infinity,
    private weightOf: (value: T) => number = () => 1,
  ) {}
  get weight() {
    return this.totalWeight;
  }
  private delete(key: string) {
    this.totalWeight -= this.weights.get(key) ?? 0;
    this.weights.delete(key);
    this.entries.delete(key);
  }
  private trim() {
    while (this.entries.size > this.limit || this.totalWeight > this.maxWeight)
      this.delete(this.entries.keys().next().value!);
  }
  setLimit(limit: number) {
    this.limit = Math.max(1, Math.floor(limit));
    this.trim();
  }
  get size() {
    return this.entries.size;
  }
  has(key: string) {
    return this.entries.has(key);
  }
  get(key: string) {
    const item = this.entries.get(key);
    if (item !== undefined) this.touch(key, item);
    return item;
  }
  touch(key: string, value: T) {
    this.delete(key);
    const weight = Math.max(0, this.weightOf(value));
    if (weight > this.maxWeight) return;
    this.entries.set(key, value);
    this.weights.set(key, weight);
    this.totalWeight += weight;
    this.trim();
  }
  invalidateChunks(keys: Iterable<string>) {
    const dirty = new Set(keys);
    for (const key of this.entries.keys())
      if (dirty.has(key.slice(0, key.lastIndexOf('/')))) this.delete(key);
  }
}
export function chunkCacheWeight(chunk: ChunkData) {
  const meshes = [
    chunk.terrain,
    chunk.road,
    chunk.shoulders,
    chunk.sidewalks,
    chunk.paved,
    chunk.landmarks,
    ...(chunk.facades ?? []),
    ...(chunk.bareFacades ?? []),
    chunk.markings,
    chunk.structures,
    chunk.treeTrunks,
    chunk.buildings,
    chunk.windows,
    chunk.water,
  ];
  // JS-массивы хранят числа и индексы; считаем минимум 8 байт на значение.
  return (
    meshes.reduce(
      (sum, mesh) =>
        sum +
        (mesh
          ? (mesh.positions.length +
              mesh.indices.length +
              (mesh.normals?.length ?? 0) +
              (mesh.colors?.length ?? 0) +
              (mesh.uvs?.length ?? 0)) *
            8
          : 0),
      0,
    ) +
    (chunk.trees.length + chunk.lamps.length + chunk.breakables.length) * 96
  );
}

export const RACE_PRELOAD_MAX_CHUNKS = 192;
export const RACE_PRELOAD_MAX_BYTES = 96 * 1024 * 1024;

export function racePreloadWithinBudget(chunkCount: number, bytes: number) {
  return (
    Number.isFinite(chunkCount) &&
    Number.isFinite(bytes) &&
    chunkCount >= 0 &&
    bytes >= 0 &&
    chunkCount <= RACE_PRELOAD_MAX_CHUNKS &&
    bytes <= RACE_PRELOAD_MAX_BYTES
  );
}

export function raceInstalledChunkWeight(
  keys: Iterable<string>,
  installed: ReadonlyMap<string, { weight: number }>,
) {
  let total = 0;
  for (const key of new Set(keys)) total += installed.get(key)?.weight ?? 0;
  return total;
}
export class ChunkInstallQueue<T> {
  private entries = new Map<string, T>();
  private active?: { key: string; steps: Iterator<void> };
  constructor(readonly budgetMs = 3) {}
  get size() {
    return this.entries.size + Number(!!this.active);
  }
  has(key: string) {
    return this.active?.key === key || this.entries.has(key);
  }
  enqueue(key: string, value: T) {
    if (this.active?.key === key) {
      this.active.steps.return?.();
      this.active = undefined;
    }
    this.entries.set(key, value);
  }
  delete(key: string) {
    if (this.active?.key === key) {
      this.active.steps.return?.();
      this.active = undefined;
    }
    this.entries.delete(key);
  }
  drain(install: (value: T) => void, now = () => performance.now()) {
    const started = now();
    let installed = 0,
      current = started;
    while (
      this.entries.size &&
      (installed === 0 || current - started < this.budgetMs)
    ) {
      const first = this.entries.entries().next().value as [string, T];
      this.entries.delete(first[0]);
      install(first[1]);
      installed++;
      current = now();
    }
    return { installed, installMs: current - started };
  }
  drainSteps(
    install: (value: T) => Iterator<void>,
    now = () => performance.now(),
  ) {
    const started = now();
    let completed = 0,
      steps = 0,
      current = started;
    while (
      (this.active || this.entries.size) &&
      (steps === 0 || current - started < this.budgetMs)
    ) {
      if (!this.active) {
        const first = this.entries.entries().next().value as [string, T];
        this.entries.delete(first[0]);
        this.active = { key: first[0], steps: install(first[1]) };
      }
      const result = this.active.steps.next();
      steps++;
      if (result.done) {
        this.active = undefined;
        completed++;
      }
      current = now();
    }
    return { completed, steps, installMs: current - started };
  }
}
export function desiredChunks(
  p: Point,
  heading: number,
  quality: Settings['quality'],
  streaming = false,
  speedMetersPerSecond = 0,
) {
  const mobile = quality === 'mobile',
    detail = mobile ? 250 : quality === 'high' ? 300 : 500;
  const far = mobile
    ? 400
    : quality === 'high'
      ? 500
      : quality === 'medium'
        ? 900
        : 800;
  const skyline = quality === 'high' ? 1800 : far;
  const result: { key: string; lod: number; priority: number }[] = [];
  // На скорости 200 км/ч запас в 18 секунд покрывает четыре квартала по 250 м.
  const lookahead = streaming
    ? Math.min(4 * CHUNK_SIZE, Math.max(0, speedMetersPerSecond) * 18)
    : 0;
  const critical = lookahead
    ? new Set(criticalChunks(p, heading, true))
    : new Set<string>();
  const reach = Math.ceil((Math.max(skyline, lookahead) + 177) / CHUNK_SIZE),
    cx = Math.floor(p.x / CHUNK_SIZE),
    cz = Math.floor(p.z / CHUNK_SIZE);
  for (
    let x = streaming ? cx - reach : -10;
    x < (streaming ? cx + reach + 1 : 10);
    x++
  )
    for (
      let z = streaming ? cz - reach : -10;
      z < (streaming ? cz + reach + 1 : 10);
      z++
    ) {
      const center = {
          x: (x + 0.5) * CHUNK_SIZE,
          y: 0,
          z: (z + 0.5) * CHUNK_SIZE,
        },
        d = distance2(center, p);
      const forward =
        ((center.x - p.x) * Math.sin(heading) +
          (center.z - p.z) * Math.cos(heading)) /
        (d || 1);
      const forwardMeters =
        (center.x - p.x) * Math.sin(heading) +
        (center.z - p.z) * Math.cos(heading);
      const lateralMeters = Math.abs(
        (center.x - p.x) * Math.cos(heading) -
          (center.z - p.z) * Math.sin(heading),
      );
      const ahead =
        lookahead > 0 &&
        forwardMeters > 0 &&
        forwardMeters <= lookahead &&
        lateralMeters <= CHUNK_SIZE * 1.5;
      if (d > skyline + 177 && !ahead) continue;
      const key = `${x},${z}`;
      result.push({
        key,
        lod:
          d <= detail + 177 || ahead ? 0 : d > far + 177 ? 3 : mobile ? 2 : 1,
        priority:
          (critical.has(key) ? -1_000_000 : ahead ? -10_000 : 0) +
          d -
          forward * 140,
      });
    }
  return result.sort((a, b) => a.priority - b.priority);
}

export function routeChunkPlan(points: Point[], quality: Settings['quality']) {
  if (!points.length) return [];
  const samples = resample(points, 50);
  const margin = quality === 'mobile' ? 40 : 60;
  const planned = new Map<
    string,
    { key: string; lod: number; priority: number }
  >();
  for (let index = 0; index < samples.length; index++) {
    const p = samples[index],
      previous = samples[Math.max(0, index - 1)],
      next = samples[Math.min(samples.length - 1, index + 1)];
    const heading = Math.atan2(next.x - previous.x, next.z - previous.z);
    const keys = new Set(criticalChunks(p, heading, true, 100));
    for (
      let x = Math.floor((p.x - margin) / CHUNK_SIZE);
      x <= Math.floor((p.x + margin) / CHUNK_SIZE);
      x++
    )
      for (
        let z = Math.floor((p.z - margin) / CHUNK_SIZE);
        z <= Math.floor((p.z + margin) / CHUNK_SIZE);
        z++
      )
        keys.add(`${x},${z}`);
    for (const key of keys)
      if (!planned.has(key)) planned.set(key, { key, lod: 0, priority: index });
  }
  return [...planned.values()];
}

export function mergePinnedChunks(
  wanted: { key: string; lod: number; priority: number }[],
  pinned: ReadonlyMap<string, number> | ReadonlySet<string>,
) {
  const pinnedEntries: [string, number][] =
      pinned instanceof Map ? [...pinned] : [...pinned].map((key) => [key, 0]),
    pinnedKeys = new Set(pinnedEntries.map(([key]) => key));
  return [
    ...pinnedEntries.map(([key, lod]) => ({
      key,
      lod,
      priority: -2_000_000 + lod,
    })),
    ...wanted.filter((chunk) => !pinnedKeys.has(chunk.key)),
  ];
}

export function startupDrivingChunks(
  p: Point,
  heading: number,
  quality: Settings['quality'],
) {
  const cx = Math.floor(p.x / CHUNK_SIZE),
    cz = Math.floor(p.z / CHUNK_SIZE);
  return desiredChunks(p, heading, quality, true)
    .filter((chunk) => {
      const [x, z] = chunk.key.split(',').map(Number);
      const radius = 1;
      return Math.abs(x - cx) <= radius && Math.abs(z - cz) <= radius;
    })
    .map((chunk) => ({ ...chunk, lod: 0 }));
}

// До начала движения нужны коллизии под машиной и впереди, включая запас
// у границы квартала; остальной район подгружается уже во время поездки.
export function criticalChunks(
  p: Point,
  heading: number,
  streaming = false,
  aheadMeters = 70,
) {
  const keys = new Set<string>();
  for (const ahead of [0, aheadMeters])
    for (const dx of [-20, 20])
      for (const dz of [-20, 20]) {
        const x = Math.floor(
            (p.x + Math.sin(heading) * ahead + dx) / CHUNK_SIZE,
          ),
          z = Math.floor((p.z + Math.cos(heading) * ahead + dz) / CHUNK_SIZE);
        if (streaming || (x >= -10 && x < 10 && z >= -10 && z < 10))
          keys.add(`${x},${z}`);
      }
  return [...keys];
}

const empty = (): MeshData => ({ positions: [], indices: [], colors: [] });
type Colour = [number, number, number];
function quad(
  mesh: MeshData,
  a: Point,
  b: Point,
  c: Point,
  d: Point,
  colour?: Colour,
) {
  const base = mesh.positions.length / 3;
  mesh.positions.push(
    a.x,
    a.y,
    a.z,
    b.x,
    b.y,
    b.z,
    c.x,
    c.y,
    c.z,
    d.x,
    d.y,
    d.z,
  );
  mesh.indices.push(base, base + 1, base + 2, base, base + 2, base + 3);
  if (colour) for (let i = 0; i < 4; i++) mesh.colors!.push(...colour, 1);
}

function pavedQuad(
  mesh: MeshData,
  points: [Point, Point, Point, Point],
  colour: Colour,
) {
  const lifted = points.map((point) => ({ ...point, y: point.y + 0.005 })) as [
    Point,
    Point,
    Point,
    Point,
  ];
  quad(mesh, ...lifted, colour);
  for (const point of lifted) mesh.uvs!.push(point.x * 0.35, point.z * 0.35);
}

function isPavedRoad(edge: Edge) {
  return ['sett', 'cobblestone', 'paving_stones'].includes(edge.surface ?? '');
}

function box(
  mesh: MeshData,
  p: Point,
  w: number,
  h: number,
  depth: number,
  color: Colour,
) {
  const a = { x: p.x - w / 2, y: p.y, z: p.z - depth / 2 },
    b = { ...a, x: p.x + w / 2 },
    c = { ...b, z: p.z + depth / 2 },
    d = { ...a, z: c.z };
  const up = (v: Point) => ({ ...v, y: v.y + h });
  quad(mesh, a, b, up(b), up(a), color);
  quad(mesh, b, c, up(c), up(b), color);
  quad(mesh, c, d, up(d), up(c), color);
  quad(mesh, d, a, up(a), up(d), color);
  quad(mesh, up(a), up(b), up(c), up(d), color);
}
function ribbon(
  mesh: MeshData,
  a: Point,
  b: Point,
  left: number,
  right: number,
  up = 0,
  color?: Colour,
  na?: { x: number; z: number },
  nb?: { x: number; z: number },
) {
  const length = distance2(a, b) || 1,
    nx = (b.z - a.z) / length,
    nz = -(b.x - a.x) / length;
  const offset = (p: Point, n: number) => {
    const normal = p === a ? na : nb;
    return {
      x: p.x + (normal?.x ?? nx) * n,
      y: p.y + up,
      z: p.z + (normal?.z ?? nz) * n,
    };
  };
  quad(
    mesh,
    offset(a, left),
    offset(b, left),
    offset(b, right),
    offset(a, right),
    color,
  );
}
type RailNormal = { x: number; z: number };
function railBridgeDeck(
  mesh: MeshData,
  a: Point,
  b: Point,
  lod: number,
  na?: RailNormal,
  nb?: RailNormal,
) {
  const halfWidth = lod >= 3 ? 1.7 : 2.3;
  const top = 0.03,
    bottom = -1.25;
  ribbon(mesh, a, b, -halfWidth, halfWidth, top, [0.33, 0.32, 0.28], na, nb);
  ribbon(mesh, a, b, -halfWidth, halfWidth, bottom, [0.22, 0.25, 0.27], na, nb);
  const length = distance2(a, b) || 1,
    nx = (b.z - a.z) / length,
    nz = -(b.x - a.x) / length;
  const corner = (point: Point, side: number, height: number): Point => ({
    x: point.x + ((point === a ? na : nb)?.x ?? nx) * side * halfWidth,
    y: point.y + height,
    z: point.z + ((point === a ? na : nb)?.z ?? nz) * side * halfWidth,
  });
  const leftTopA = corner(a, -1, top),
    leftTopB = corner(b, -1, top),
    rightTopA = corner(a, 1, top),
    rightTopB = corner(b, 1, top),
    leftBottomA = corner(a, -1, bottom),
    leftBottomB = corner(b, -1, bottom),
    rightBottomA = corner(a, 1, bottom),
    rightBottomB = corner(b, 1, bottom);
  const sideColour: Colour = [0.24, 0.27, 0.28];
  quad(mesh, leftBottomA, leftBottomB, leftTopB, leftTopA, sideColour);
  quad(mesh, rightTopA, rightTopB, rightBottomB, rightBottomA, sideColour);
  quad(mesh, leftTopA, rightTopA, rightBottomA, leftBottomA, sideColour);
  quad(mesh, rightTopB, leftTopB, leftBottomB, rightBottomB, sideColour);
}
function railEmbankment(
  mesh: MeshData,
  a: Point,
  b: Point,
  elevation: World['elevation'],
  na?: RailNormal,
  nb?: RailNormal,
  capStart = false,
  capEnd = false,
) {
  const length = distance2(a, b) || 1;
  const nx = (b.z - a.z) / length,
    nz = -(b.x - a.x) / length;
  const sections: {
    start: { top: Point; foot: Point };
    end: { top: Point; foot: Point };
  }[] = [];
  for (const side of [-1, 1]) {
    const section = (point: Point) => {
      const normal = (point === a ? na : nb) ?? { x: nx, z: nz };
      const top = {
        x: point.x + normal.x * side * 2.1,
        y: point.y + 0.07,
        z: point.z + normal.z * side * 2.1,
      };
      const ground = sampleElevation(elevation, top.x, top.z);
      const width = 2.1 + Math.max(0.1, top.y - ground) * 1.7;
      const foot = {
        x: point.x + normal.x * side * width,
        y: 0,
        z: point.z + normal.z * side * width,
      };
      foot.y =
        Math.min(top.y, sampleElevation(elevation, foot.x, foot.z)) - 0.05;
      return { top, foot };
    };
    const start = section(a),
      end = section(b);
    sections.push({ start, end });
    if (side < 0)
      quad(mesh, start.foot, end.foot, end.top, start.top, [0.27, 0.34, 0.19]);
    else
      quad(mesh, start.top, end.top, end.foot, start.foot, [0.27, 0.34, 0.19]);
  }
  for (const endpoint of ['start', 'end'] as const) {
    if (endpoint === 'start' ? !capStart : !capEnd) continue;
    const left = sections[0][endpoint],
      right = sections[1][endpoint];
    quad(mesh, left.foot, right.foot, right.top, left.top, [0.37, 0.35, 0.3]);
  }
}
type Segment = {
  a: Point;
  b: Point;
  edge: Edge;
  index: number;
  station: number;
  na?: { x: number; z: number };
  nb?: { x: number; z: number };
  join?: CarriagewayJoin;
};

// Один контур для асфальта и вырезания земли: прямоугольная маска не покрывает
// внешний угол полотна с усреднёнными нормалями на повороте.
function roadSurface(
  s: Segment,
  surfaceWidth = s.edge.width,
): [Point, Point, Point, Point] {
  const { a, b } = s,
    w = surfaceWidth / 2,
    length = distance2(a, b) || 1;
  const offset = (p: Point, normal: Segment['na'], d: number) => ({
    ...p,
    x: p.x + (normal?.x ?? (b.z - a.z) / length) * d,
    z: p.z + (normal?.z ?? -(b.x - a.x) / length) * d,
  });
  if (s.join) {
    const { nearA, nearB, farA, farB, side } = s.join;
    const centerA = mixPoint(nearA, farA, 0.5),
      centerB = mixPoint(nearB, farB, 0.5);
    const outerA = offset(a, s.na, -w * side),
      outerB = offset(b, s.nb, -w * side);
    return side > 0
      ? [outerA, outerB, centerB, centerA]
      : [centerA, centerB, outerB, outerA];
  }
  return [
    offset(a, s.na, -w),
    offset(b, s.nb, -w),
    offset(b, s.nb, w),
    offset(a, s.na, w),
  ];
}
type Paving = { id: string; segment: Segment; side: number; mask: Prism };
const isEmbankment = (edge: Pick<Edge, 'name'>) => /набережн/iu.test(edge.name);
const WATERFRONT_REACH = 60;
const sidewalkOn = (edge: Edge, side: number) =>
  isEmbankment(edge) ||
  (side < 0 ? edge.sidewalkLeft !== false : edge.sidewalkRight !== false);
function segmentPolygonSpans(
  a: Point,
  b: Point,
  outer: Point[],
  holes: Point[][] = [],
) {
  const cuts = new Set([0, 1]),
    dx = b.x - a.x,
    dz = b.z - a.z;
  for (const ring of [outer, ...holes])
    for (let i = 0; i < ring.length; i++) {
      const p = ring[i],
        q = ring[(i + 1) % ring.length],
        ex = q.x - p.x,
        ez = q.z - p.z,
        den = dx * ez - dz * ex;
      if (Math.abs(den) < 1e-8) continue;
      const t = ((p.x - a.x) * ez - (p.z - a.z) * ex) / den,
        u = ((p.x - a.x) * dz - (p.z - a.z) * dx) / den;
      if (t > 0 && t < 1 && u >= 0 && u <= 1) cuts.add(t);
    }
  const sorted = [...cuts].sort((x, y) => x - y),
    spans: [Point, Point][] = [];
  for (let i = 1; i < sorted.length; i++) {
    const start = mixPoint(a, b, sorted[i - 1]),
      end = mixPoint(a, b, sorted[i]),
      mid = mixPoint(start, end, 0.5);
    if (
      polygonContains(mid, outer) &&
      !holes.some((h) => polygonContains(mid, h))
    )
      spans.push([start, end]);
  }
  return spans;
}
function sidewalkShape(s: Segment, side: number) {
  const { a, b, edge } = s,
    length = distance2(a, b) || 1,
    normal = { x: (b.z - a.z) / length, z: -(b.x - a.x) / length },
    w = edge.width / 2,
    outer = w + CURB_WIDTH + SIDEWALK_WIDTH;
  const offset = (
    p: Point,
    n: { x: number; z: number },
    d: number,
    up = CURB_HEIGHT,
  ) => ({ x: p.x + n.x * d * side, y: p.y + up, z: p.z + n.z * d * side });
  const aa = (d: number, up = CURB_HEIGHT) => offset(a, s.na || normal, d, up),
    bb = (d: number, up = CURB_HEIGHT) => offset(b, s.nb || normal, d, up);
  return { aa, bb, w, outer, points: [aa(w), bb(w), bb(outer), aa(outer)] };
}
// Единое владение перекрытием: верхняя грань остаётся у одной полосы,
// а внутренние вертикальные борта убираются у обеих. Маски общие между кварталами.
function sidewalkPolygon(
  mesh: MeshData,
  polygon: Point[],
  colour: Colour,
  masks: Prism[],
) {
  for (const piece of subtractPrisms(polygon, masks)) {
    const base = mesh.positions.length / 3;
    for (const p of piece) {
      mesh.positions.push(p.x, p.y, p.z);
      mesh.colors!.push(...colour, 1);
    }
    for (let i = 1; i < piece.length - 1; i++)
      mesh.indices.push(base, base + i, base + i + 1);
  }
}
type Index = {
  segments: Map<string, Segment[]>;
  owned: Map<string, Segment[]>;
  buildings: Map<string, Building[]>;
  buildingParts: Map<string, Building[]>;
  junctions: Set<number>;
  gateNodes: Set<number>;
  crossings: SpatialGrid<{ points: Point[]; mask: Prism }>;
  spatial: SpatialGrid<Segment>;
  paving: SpatialGrid<Paving>;
  cavities: SpatialGrid<Prism>;
  ground: Map<string, number>;
  waters: SpatialGrid<World['areas'][number]>;
  rails: Map<
    string,
    {
      a: Point;
      b: Point;
      bridge: boolean;
      station: number;
      na: RailNormal;
      nb: RailNormal;
      capStart: boolean;
      capEnd: boolean;
    }[]
  >;
  wagons: Map<string, ParkedWagon[]>;
};
const worldIndices = new WeakMap<World, Index>();
function clipToChunk(polygon: Point[], x0: number, z0: number): Point[] {
  for (const [axis, bound, sign] of [
    ['x', x0, 1],
    ['x', x0 + 250, -1],
    ['z', z0, 1],
    ['z', z0 + 250, -1],
  ] as const) {
    const output: Point[] = [];
    for (let i = 0; i < polygon.length; i++) {
      const a = polygon[i],
        b = polygon[(i + 1) % polygon.length],
        ain = (a[axis] - bound) * sign >= 0,
        bin = (b[axis] - bound) * sign >= 0;
      if (ain) output.push(a);
      if (ain !== bin)
        output.push(mixPoint(a, b, (bound - a[axis]) / (b[axis] - a[axis])));
    }
    polygon = output;
  }
  return polygon;
}
export function indexWorld(world: World): Index {
  const steps = prepareWorldIndex(world);
  let step = steps.next();
  while (!step.done) step = steps.next();
  return step.value;
}

export function* prepareWorldIndex(world: World): Generator<void, Index> {
  const existing = worldIndices.get(world);
  if (existing) return existing;
  let operations = 0;
  const coverage = coverageBounds(world.loadedTiles, world.center);
  const index: Index = {
      segments: new Map(),
      owned: new Map(),
      buildings: new Map(),
      buildingParts: new Map(),
      junctions: new Set(),
      gateNodes: new Set(),
      crossings: new SpatialGrid(32, coverage),
      spatial: new SpatialGrid(32, coverage),
      paving: new SpatialGrid(32, coverage),
      cavities: new SpatialGrid(32, coverage),
      ground: new Map(),
      waters: new SpatialGrid(250, coverage),
      rails: new Map(),
      wagons: new Map(),
    },
    seen = new Set<string>();
  const links = new Map<number, Set<number>>(),
    normals = new Map<string, { x: number; z: number; count: number }>();
  for (const node of world.nodes) {
    if (++operations % 256 === 0) yield;
    if (node.gate) index.gateNodes.add(node.id);
  }
  const endpoints = new Map<
    number,
    { normal: { x: number; z: number }; x: number; z: number; sign: number }[]
  >();
  const normalAt = (edge: Edge, p: Point, x: number, z: number) => {
    const key = `${edge.way}/${p.x.toFixed(3)}/${p.y.toFixed(3)}/${p.z.toFixed(3)}`,
      normal = normals.get(key) || { x: 0, z: 0, count: 0 };
    normal.x += x;
    normal.z += z;
    normal.count++;
    normals.set(key, normal);
    return normal;
  };
  for (const edge of world.edges) {
    if (++operations % 32 === 0) yield;
    const id = `${edge.way}/${Math.min(edge.from, edge.to)}/${Math.max(edge.from, edge.to)}`;
    if (seen.has(id)) continue;
    seen.add(id);
    for (const [a, b] of [
      [edge.from, edge.to],
      [edge.to, edge.from],
    ]) {
      const neighbours = links.get(a) || new Set<number>();
      neighbours.add(b);
      links.set(a, neighbours);
    }
    let station = edge.markingStart || 0;
    for (let i = 0; i < edge.points.length - 1; i++) {
      const a = edge.points[i],
        b = edge.points[i + 1],
        length = distance2(a, b) || 1,
        nx = (b.z - a.z) / length,
        nz = -(b.x - a.x) / length;
      const segment: Segment = {
        a,
        b,
        edge,
        index: i,
        station,
        na: normalAt(edge, a, nx, nz),
        nb: normalAt(edge, b, nx, nz),
      };
      for (const [id, normal, sign] of [
        [i === 0 ? edge.from : null, segment.na!, 1],
        [i === edge.points.length - 2 ? edge.to : null, segment.nb!, -1],
      ] as const)
        if (id !== null) {
          const list = endpoints.get(id) || [];
          list.push({ normal, x: nx * sign, z: nz * sign, sign });
          endpoints.set(id, list);
        }
      index.spatial.add(segment, boundsOf([a, b], edge.width / 2 + 35));
      if (edge.tunnel || edge.tunnelApproach) {
        // Небольшое продольное перекрытие закрывает щели на стыках сегментов.
        const aa = mixPoint(a, b, -0.25 / length),
          bb = mixPoint(a, b, 1 + 0.25 / length);
        const cavity = roadPrism(
          aa,
          bb,
          edge.width + 2 * (SIDEWALK_WIDTH + CURB_WIDTH + 0.2),
          0.4,
          5.7,
        );
        index.cavities.add(cavity, cavity.bounds);
      }
      station += length * (edge.laneProfile?.direction || 1);
      const key = tileKey((a.x + b.x) / 2, (a.z + b.z) / 2),
        list = index.owned.get(key) || [];
      list.push(segment);
      index.owned.set(key, list);
      const extra = edge.width / 2 + 35;
      for (
        let x = Math.floor((Math.min(a.x, b.x) - extra) / 250);
        x <= Math.floor((Math.max(a.x, b.x) + extra) / 250);
        x++
      )
        for (
          let z = Math.floor((Math.min(a.z, b.z) - extra) / 250);
          z <= Math.floor((Math.max(a.z, b.z) + extra) / 250);
          z++
        ) {
          const k = `${x},${z}`,
            candidates = index.segments.get(k) || [];
          candidates.push(segment);
          index.segments.set(k, candidates);
        }
    }
  }
  for (const [id, neighbours] of links)
    if (neighbours.size > 2) index.junctions.add(id);
  for (const points of junctionSurfaces(world.edges)) {
    if (++operations % 32 === 0) yield;
    const mask = footprintPrism(
      points,
      { x: 0, y: 1, z: 0, w: -points[0].y },
      0.6,
      0.6,
    );
    index.crossings.add({ points, mask }, mask.bounds);
  }
  for (const normal of normals.values()) {
    normal.x /= normal.count;
    normal.z /= normal.count;
    const square = normal.x * normal.x + normal.z * normal.z;
    const factor = Math.min(1 / (square || 1), 1.8 / (Math.sqrt(square) || 1));
    normal.x *= factor;
    normal.z *= factor;
  }
  // Стык двух way тоже имеет общие поперечные вершины. Учитываем направление
  // каждого торца, в том числе когда один OSM-путь записан задом наперёд.
  for (const [id, ends] of endpoints)
    if (
      links.get(id)?.size === 2 &&
      ends.length === 2 &&
      ends[0].normal !== ends[1].normal
    ) {
      const [a, b] = ends,
        x = (a.x - b.x) / 2,
        z = (a.z - b.z) / 2,
        square = x * x + z * z;
      const factor = Math.min(
        1 / (square || 1),
        1.8 / (Math.sqrt(square) || 1),
      );
      a.normal.x = x * factor * a.sign;
      a.normal.z = z * factor * a.sign;
      b.normal.x = -x * factor * b.sign;
      b.normal.z = -z * factor * b.sign;
    }
  for (const segments of index.owned.values())
    for (const segment of segments) {
      if (++operations % 32 === 0) yield;
      if (!segment.edge.oneWay || segment.edge.bridge || segment.edge.tunnel)
        continue;
      segment.join = carriagewayJoin(
        segment,
        index.spatial.query(
          boundsOf([segment.a, segment.b], segment.edge.width / 2 + 22),
        ),
        world.drivingSide,
      );
      if (segment.join)
        segment.edge.combinedLanes =
          segment.edge.lanes + segment.join.other.lanes;
    }
  for (const segments of index.owned.values())
    for (const segment of segments)
      for (const side of [-1, 1]) {
        if (++operations % 32 === 0) yield;
        if (segment.join?.side === side) continue;
        if (!sidewalkOn(segment.edge, side)) continue;
        const { points } = sidewalkShape(segment, side),
          { a, b } = segment,
          dx = b.x - a.x,
          dz = b.z - a.z,
          slope = (b.y - a.y) / (dx * dx + dz * dz || 1);
        const height = {
          x: -dx * slope,
          y: 1,
          z: -dz * slope,
          w: -a.y - CURB_HEIGHT + (a.x * dx + a.z * dz) * slope,
        };
        const endpoints = [`${a.x},${a.z}`, `${b.x},${b.z}`].sort().join('/');
        const paving = {
          id: `${segment.edge.way}/${endpoints}/${side}`,
          segment,
          side,
          mask: footprintPrism(points, height, 0.6, 0.6),
        };
        index.paving.add(paving, paving.mask.bounds);
      }
  for (const area of world.areas)
    if (area.kind === 'water')
      index.waters.add(area, boundsOf(area.points, 18));
  const railNeighbors = new Map<string, Map<string, Point>>();
  const railPointKey = (point: Point) =>
    `${point.x.toFixed(6)}/${point.z.toFixed(6)}`;
  const bridgeEnds = new Set(
    (world.railways ?? [])
      .filter((line) => line.bridge)
      .flatMap((line) => [line.points[0], line.points.at(-1)!])
      .map(railPointKey),
  );
  for (const line of world.railways ?? [])
    for (let i = 1; i < line.points.length; i++) {
      for (const [a, b] of [
        [line.points[i - 1], line.points[i]],
        [line.points[i], line.points[i - 1]],
      ]) {
        if (distance2(a, b) < 0.001) continue;
        const key = railPointKey(a);
        const neighbors = railNeighbors.get(key) ?? new Map<string, Point>();
        neighbors.set(railPointKey(b), b);
        railNeighbors.set(key, neighbors);
      }
    }
  const railNormal = (point: Point, fallback: RailNormal): RailNormal => {
    const neighbors = [
      ...(railNeighbors.get(railPointKey(point))?.values() ?? []),
    ];
    if (neighbors.length !== 2) return fallback;
    const [a, b] = neighbors;
    const first = distance2(a, point),
      second = distance2(point, b);
    let x = ((point.z - a.z) / first + (b.z - point.z) / second) / 2;
    let z = ((a.x - point.x) / first + (point.x - b.x) / second) / 2;
    const square = x * x + z * z;
    if (square < 0.01) return fallback;
    const factor = Math.min(1 / square, 1.8 / Math.sqrt(square));
    if (x * fallback.x + z * fallback.z < 0) {
      x = -x;
      z = -z;
    }
    return { x: x * factor, z: z * factor };
  };
  for (const line of world.railways ?? []) {
    let station = 0;
    for (let i = 1; i < line.points.length; i++) {
      const from = line.points[i - 1],
        to = line.points[i];
      const length = distance2(from, to);
      const parts = Math.max(1, Math.ceil(length / 10));
      const normal = {
        x: (to.z - from.z) / (length || 1),
        z: -(to.x - from.x) / (length || 1),
      };
      for (let j = 0; j < parts; j++) {
        const a = mixPoint(from, to, j / parts),
          b = mixPoint(from, to, (j + 1) / parts);
        const key = tileKey((a.x + b.x) / 2, (a.z + b.z) / 2);
        const list = index.rails.get(key) ?? [];
        list.push({
          a,
          b,
          bridge: line.bridge,
          station: station + (length * j) / parts,
          na: j === 0 ? railNormal(from, normal) : normal,
          nb: j === parts - 1 ? railNormal(to, normal) : normal,
          capStart: j === 0 && bridgeEnds.has(railPointKey(from)),
          capEnd: j === parts - 1 && bridgeEnds.has(railPointKey(to)),
        });
        index.rails.set(key, list);
      }
      station += length;
    }
  }
  for (const wagon of world.parkedWagons ?? []) {
    const key = tileKey(wagon.point.x, wagon.point.z);
    const list = index.wagons.get(key) ?? [];
    list.push(wagon);
    index.wagons.set(key, list);
  }
  for (const b of world.buildings) {
    if (++operations % 32 === 0) yield;
    if (b.part && b.group) {
      const parts = index.buildingParts.get(b.group) || [];
      parts.push(b);
      index.buildingParts.set(b.group, parts);
    }
    const center = b.footprint.reduce(
      (a, p) => ({
        x: a.x + p.x / b.footprint.length,
        y: 0,
        z: a.z + p.z / b.footprint.length,
      }),
      { x: 0, y: 0, z: 0 },
    );
    const key = tileKey(center.x, center.z),
      list = index.buildings.get(key) || [];
    list.push(b);
    index.buildings.set(key, list);
  }
  worldIndices.set(world, index);
  return index;
}

export function buildChunk(
  world: World,
  key: string,
  lod: number,
  closeCourtyards = false,
): ChunkData {
  const index = indexWorld(world),
    segments = index.segments.get(key) || [],
    owned = index.owned.get(key) || [];
  const [cx, cz] = key.split(',').map(Number),
    x0 = cx * 250,
    z0 = cz * 250;
  const result: ChunkData = {
    key,
    lod,
    terrain: empty(),
    road: empty(),
    shoulders: empty(),
    sidewalks: empty(),
    paved: { ...empty(), uvs: [] },
    landmarks: empty(),
    facades: [empty(), empty(), empty(), empty()],
    bareFacades: [empty(), empty(), empty(), empty()],
    markings: empty(),
    structures: empty(),
    treeTrunks: empty(),
    buildings: empty(),
    windows: empty(),
    water: empty(),
    trees: [],
    lamps: [],
    breakables: [],
  };
  const flatWaterLevels = new Map<World['areas'][number], number>();
  if (lod >= 3) {
    for (const rail of index.rails.get(key) ?? []) {
      if (rail.bridge)
        railBridgeDeck(
          result.structures,
          rail.a,
          rail.b,
          lod,
          rail.na,
          rail.nb,
        );
      else {
        railEmbankment(
          result.structures,
          rail.a,
          rail.b,
          world.elevation,
          rail.na,
          rail.nb,
          rail.capStart,
          rail.capEnd,
        );
        ribbon(
          result.structures,
          rail.a,
          rail.b,
          -2.1,
          2.1,
          0.07,
          [0.28, 0.28, 0.27],
          rail.na,
          rail.nb,
        );
      }
    }
    const ground = (building: Building): Building => {
      if (building.kind === 'bridge') return building;
      const point = (p: Point) => ({
        ...p,
        y: sampleElevation(world.elevation, p.x, p.z),
      });
      return {
        ...building,
        footprint: building.footprint.map(point),
        holes: building.holes?.map((ring) => ring.map(point)),
      };
    };
    for (const building of index.buildings.get(key) || []) {
      if (building.part && isShipTags(building.groupTags ?? {})) continue;
      if (
        !building.part &&
        (building.kind === 'ship' || isShipTags(building.osmTags ?? {}))
      ) {
        const center = building.footprint.reduce(
          (sum, p) => ({
            x: sum.x + p.x / building.footprint.length,
            y: 0,
            z: sum.z + p.z / building.footprint.length,
          }),
          { x: 0, y: 0, z: 0 },
        );
        const water = world.areas.find(
          (area) =>
            area.kind === 'water' &&
            polygonContains(center, area.points) &&
            !(area.holes || []).some((hole) => polygonContains(center, hole)),
        );
        appendShip(
          building,
          result.structures,
          water
            ? waterLevel(water, center)
            : sampleElevation(world.elevation, center.x, center.z) - 0.4,
          lod,
        );
        continue;
      }
      const masks = building.part
        ? []
        : buildingPartMasks(
            (index.buildingParts.get(building.group || '') || []).map(ground),
          );
      appendBuildingSilhouette(
        ground(building),
        result.buildings,
        undefined,
        masks,
      );
    }
    return result;
  }
  for (const rail of index.rails.get(key) ?? []) {
    const { a, b, bridge, station, na, nb } = rail;
    if (bridge) railBridgeDeck(result.structures, a, b, lod, na, nb);
    else {
      railEmbankment(
        result.structures,
        a,
        b,
        world.elevation,
        na,
        nb,
        rail.capStart,
        rail.capEnd,
      );
      ribbon(
        result.structures,
        a,
        b,
        -2.1,
        2.1,
        0.07,
        [0.33, 0.32, 0.28],
        na,
        nb,
      );
    }
    if (bridge) {
      const length = distance2(a, b) || 1;
      for (const distance of periodicOffsets(station, length, 1, 30, 15)) {
        const midpoint = mixPoint(a, b, distance / length);
        const terrain = sampleElevation(
          world.elevation,
          midpoint.x,
          midpoint.z,
        );
        const water = index.waters
          .query(boundsOf([midpoint]))
          .find(
            (area) =>
              polygonContains(midpoint, area.points) &&
              !(area.holes || []).some((hole) =>
                polygonContains(midpoint, hole),
              ),
          );
        const bottom =
          Math.min(terrain, water ? waterLevel(water, midpoint) - 3 : terrain) -
          0.5;
        const top = midpoint.y - 1.05;
        if (top - bottom > 2)
          box(
            result.structures,
            { ...midpoint, y: bottom },
            1.3,
            top - bottom,
            1.3,
            [0.32, 0.34, 0.35],
          );
      }
    }
    for (const side of [-1, 1])
      ribbon(
        result.structures,
        a,
        b,
        side * 0.7 - 0.06,
        side * 0.7 + 0.06,
        0.22,
        [0.68, 0.71, 0.7],
        na,
        nb,
      );
    if (lod === 0) {
      const length = distance2(a, b);
      for (const d of periodicOffsets(station, length, 1, 3, 0)) {
        const before = mixPoint(a, b, Math.max(0, d - 0.17) / length);
        const after = mixPoint(a, b, Math.min(length, d + 0.17) / length);
        ribbon(
          result.structures,
          before,
          after,
          -1.25,
          1.25,
          0.13,
          [0.27, 0.2, 0.14],
        );
      }
    }
  }
  if (lod === 0)
    for (const wagon of index.wagons.get(key) ?? []) {
      const p = wagon.point,
        forward = { x: Math.sin(wagon.heading), z: Math.cos(wagon.heading) };
      const right = { x: forward.z, z: -forward.x };
      const corner = (
        length: number,
        width: number,
        height: number,
      ): Point => ({
        x: p.x + forward.x * length + right.x * width,
        y: p.y + height,
        z: p.z + forward.z * length + right.z * width,
      });
      const base = [
        corner(-6, -1.35, 0.45),
        corner(6, -1.35, 0.45),
        corner(6, 1.35, 0.45),
        corner(-6, 1.35, 0.45),
      ];
      const top = [
        corner(-6, -1.35, 3.1),
        corner(6, -1.35, 3.1),
        corner(6, 1.35, 3.1),
        corner(-6, 1.35, 3.1),
      ];
      const colour: Colour =
        Number(wagon.id.split(':')[0]) % 2
          ? [0.48, 0.22, 0.15]
          : [0.27, 0.38, 0.42];
      for (let i = 0; i < 4; i++)
        quad(
          result.structures,
          base[i],
          base[(i + 1) % 4],
          top[(i + 1) % 4],
          top[i],
          colour,
        );
      quad(
        result.structures,
        top[0],
        top[1],
        top[2],
        top[3],
        [0.25, 0.27, 0.28],
      );
    }
  function waterLevel(area: World['areas'][number], point: Point) {
    if (area.railing === 'river' && area.waterKind !== 'canal')
      return sampleElevation(world.elevation, point.x, point.z) - 0.4;
    let level = flatWaterLevels.get(area);
    if (level === undefined) {
      level =
        area.waterKind === 'canal'
          ? area.points.map((p) => p.y).sort((a, b) => a - b)[
              Math.floor(area.points.length / 2)
            ] - 0.4
          : area.points.reduce((lowest, p) => Math.min(lowest, p.y), Infinity) -
            0.4;
      flatWaterLevels.set(area, level);
    }
    return level;
  }
  const quayHeight = (point: Point) => {
    let distance = WATERFRONT_REACH,
      height: number | undefined;
    for (const s of index.spatial.query(boundsOf([point], WATERFRONT_REACH))) {
      if (s.edge.bridge || s.edge.tunnel || s.edge.tunnelApproach) continue;
      const projected = projectOnSegment(point, s.a, s.b);
      if (projected.distance < distance) {
        distance = projected.distance;
        height = projected.point.y - 0.3;
      }
    }
    return height;
  };
  // Одинаковая сетка на обоих LOD сохраняет стыки; различается детализация объектов.
  const n = 20,
    terrain = result.terrain;
  function ground(x: number, z: number) {
    const cacheKey = `${x},${z}`,
      cached = index.ground.get(cacheKey);
    if (cached !== undefined) return cached;
    const query = { minX: x, maxX: x, minZ: z, maxZ: z },
      near = index.spatial.query(query);
    const y = sampleElevation(world.elevation, x, z);
    let roadHeight = y;
    const roadSamples: { height: number; influence: number }[] = [];
    const groundSegments = near.filter(
      (s) => !s.edge.bridge && !s.edge.tunnel && s.edge.layer === 0,
    );
    for (const s of groundSegments) {
      const projected = projectOnSegment({ x, y: 0, z }, s.a, s.b),
        limit = s.edge.width / 2 + 7;
      if (projected.distance < limit) {
        const influence =
            1 - smooth((projected.distance - s.edge.width / 2 - 3) / 4),
          height = projected.point.y - 0.3;
        roadSamples.push({ height, influence });
      }
    }
    roadHeight = blendGroundHeight(y, roadSamples);
    const p = { x, y: 0, z };
    for (const area of index.waters.query(query)) {
      const inside =
        polygonContains(p, area.points) &&
        !(area.holes || []).some((h) => polygonContains(p, h));
      const bank = [area.points, ...(area.holes || [])].some((ring) =>
        ring.some(
          (a, i) =>
            projectOnSegment(p, a, ring[(i + 1) % ring.length]).distance < 18,
        ),
      );
      const quay = bank && area.railing === 'river' ? quayHeight(p) : undefined;
      if (quay !== undefined) roadHeight = quay;
      else if (inside && area.railing === 'river' && !roadSamples.length)
        roadHeight = Math.min(roadHeight, waterLevel(area, p) - 3);
    }
    index.ground.set(cacheKey, roadHeight);
    return roadHeight;
  }
  for (let j = 0; j <= n; j++)
    for (let i = 0; i <= n; i++) {
      const x = x0 + (i * 250) / n,
        z = z0 + (j * 250) / n,
        y = ground(x, z);
      terrain.positions.push(x, y, z);
      const shade = 0.9 + seeded(Math.round(x * 7 + z * 13)) * 0.16;
      terrain.colors!.push(0.105 * shade, 0.16 * shade, 0.125 * shade, 1);
    }
  for (let j = 0; j < n; j++)
    for (let i = 0; i < n; i++) {
      // Треугольники вырезаются по объёму тоннеля после построения откосов,
      // без удаления целых ячеек и дыр в поверхности над крышей.
      const k = j * (n + 1) + i;
      terrain.indices.push(k, k + n + 1, k + 1, k + 1, k + n + 1, k + n + 2);
    }
  const circles = new Set<string>();
  const terrainHeight = (x: number, z: number) => {
    const gx = x / 12.5,
      gz = z / 12.5,
      ix = Math.floor(gx),
      iz = Math.floor(gz),
      tx = gx - ix,
      tz = gz - iz;
    const h = (a: number, b: number) => ground(a * 12.5, b * 12.5);
    return tx + tz <= 1
      ? h(ix, iz) * (1 - tx - tz) + h(ix + 1, iz) * tx + h(ix, iz + 1) * tz
      : h(ix + 1, iz + 1) * (tx + tz - 1) +
          h(ix, iz + 1) * (1 - tx) +
          h(ix + 1, iz) * (1 - tz);
  };
  for (const s of owned) {
    const { a, b, edge } = s,
      w = edge.width / 2;
    const outer =
      w +
      (edge.sidewalkLeft !== false || edge.sidewalkRight !== false
        ? CURB_WIDTH + SIDEWALK_WIDTH
        : 0.2);
    for (const side of [-1, 1]) {
      if (s.join?.side === side) continue;
      if (!sidewalkOn(edge, side)) continue;
      const { aa, bb, points } = sidewalkShape(s, side),
        bounds = boundsOf(points);
      const candidates = index.paving.query(bounds),
        own = candidates.find((p) => p.segment === s && p.side === side)!;
      const roads = index.spatial
        .query(bounds)
        .filter((other) => other.edge.way !== edge.way)
        .map((other) =>
          roadPrism(other.a, other.b, other.edge.width + 0.5, 0.6, 0.6),
        );
      roads.push(...index.crossings.query(bounds).map((c) => c.mask));
      const tops = [
        ...roads,
        ...candidates.filter((p) => p.id < own.id).map((p) => p.mask),
      ];
      const walls = [
        ...roads,
        ...candidates.filter((p) => p !== own).map((p) => p.mask),
      ];
      for (const [left, right, color] of [
        [w, w + CURB_WIDTH, [0.58, 0.59, 0.57]],
        [w + CURB_WIDTH, outer, [0.4, 0.42, 0.42]],
      ] as [number, number, Colour][])
        sidewalkPolygon(
          result.sidewalks!,
          [aa(left), bb(left), bb(right), aa(right)],
          color,
          tops,
        );
      sidewalkPolygon(
        result.sidewalks!,
        [aa(w, 0), bb(w, 0), bb(w), aa(w)],
        [0.52, 0.53, 0.51],
        walls,
      );
      const groundA = aa(outer, 0),
        groundB = bb(outer, 0);
      if (edge.bridge || edge.tunnel || edge.tunnelApproach) {
        groundA.y = aa(outer, -0.08).y;
        groundB.y = bb(outer, -0.08).y;
      } else {
        groundA.y = terrainHeight(groundA.x, groundA.z) - 0.02;
        groundB.y = terrainHeight(groundB.x, groundB.z) - 0.02;
      }
      sidewalkPolygon(
        result.sidewalks!,
        [groundA, aa(outer), bb(outer), groundB],
        [0.34, 0.35, 0.35],
        walls,
      );
    }
    if (!edge.bridge && !edge.tunnel)
      for (const side of [-1, 1]) {
        if (s.join?.side === side) continue;
        const len = distance2(a, b) || 1,
          normal = { x: (b.z - a.z) / len, z: -(b.x - a.x) / len };
        const offset = (p: Point, n: { x: number; z: number }, d: number) => ({
          x: p.x + n.x * d * side,
          y: p.y - 0.08,
          z: p.z + n.z * d * side,
        });
        const sideOuter =
            w + (sidewalkOn(edge, side) ? CURB_WIDTH + SIDEWALK_WIDTH : 0.2),
          aa = offset(a, s.na || normal, sideOuter),
          bb = offset(b, s.nb || normal, sideOuter);
        const cc = offset(b, s.nb || normal, w + 7),
          dd = offset(a, s.na || normal, w + 7);
        cc.y = terrainHeight(cc.x, cc.z) + 0.02;
        dd.y = terrainHeight(dd.x, dd.z) + 0.02;
        if (side > 0)
          quad(result.shoulders, aa, bb, cc, dd, [0.23, 0.27, 0.22]);
        else quad(result.shoulders, dd, cc, bb, aa, [0.23, 0.27, 0.22]);
      }
    ribbon(
      result.road,
      a,
      b,
      -w - 1.3,
      w + 1.3,
      -0.08,
      [0.29, 0.32, 0.34],
      s.na,
      s.nb,
    );
    if (s.join) {
      const { nearA, nearB, farA, farB } = s.join;
      const centerA = mixPoint(nearA, farA, 0.5),
        centerB = mixPoint(nearB, farB, 0.5);
      // Каждая половина заканчивается на общей оси: и промежуток, и небольшое
      // перекрытие OSM-полотен превращаются в одну поверхность без наложений.
      if (lod === 0 && s.join.owner)
        ribbon(
          result.markings,
          centerA,
          centerB,
          -0.075,
          0.075,
          0.05,
          [0.82, 0.84, 0.8],
        );
    }
    const surface = roadSurface(s);
    if (isPavedRoad(edge))
      pavedQuad(
        result.paved!,
        surface,
        edge.surface === 'paving_stones'
          ? [0.52, 0.51, 0.47]
          : [0.48, 0.45, 0.41],
      );
    else quad(result.road, ...surface, ASPHALT_COLOUR);
    // Площадки нужны только на перекрёстках. На склонах полотно сшивается боковыми вершинами.
    const junctionPoints = [
      s.index === 0 && index.junctions.has(edge.from) ? a : null,
      s.index === edge.points.length - 2 && index.junctions.has(edge.to)
        ? b
        : null,
    ].filter(Boolean) as Point[];
    for (const p of junctionPoints) {
      const id = `${p.x.toFixed(2)},${p.z.toFixed(2)},${p.y.toFixed(2)}`;
      if (circles.has(id)) continue;
      circles.add(id);
      for (let k = 0; k < 12; k++) {
        const base = result.road.positions.length / 3,
          aa = (k / 12) * Math.PI * 2,
          bb = ((k + 1) / 12) * Math.PI * 2;
        result.road.positions.push(
          p.x,
          p.y - 0.015,
          p.z,
          p.x + Math.cos(aa) * w,
          p.y - 0.015,
          p.z + Math.sin(aa) * w,
          p.x + Math.cos(bb) * w,
          p.y - 0.015,
          p.z + Math.sin(bb) * w,
        );
        result.road.indices.push(base, base + 2, base + 1);
        for (let l = 0; l < 3; l++)
          result.road.colors!.push(...ASPHALT_COLOUR, 1);
      }
    }
    const crossing = segments.some(
      (other) =>
        other.edge.way !== edge.way &&
        other.edge.layer === edge.layer &&
        Math.abs(other.a.y - a.y) < 2 &&
        projectOnSegment(mixPoint(a, b, 0.5), other.a, other.b).distance <
          other.edge.width / 2 + 1,
    );
    if (lod === 0 && !crossing) {
      if (s.join?.side !== -1)
        ribbon(
          result.markings,
          a,
          b,
          -w + 0.25,
          -w + 0.36,
          0.045,
          [0.85, 0.87, 0.83],
          s.na,
          s.nb,
        );
      if (s.join?.side !== 1)
        ribbon(
          result.markings,
          a,
          b,
          w - 0.36,
          w - 0.25,
          0.045,
          [0.85, 0.87, 0.83],
          s.na,
          s.nb,
        );
      const separators =
        edge.laneProfile?.separators ||
        Array.from({ length: Math.max(0, edge.lanes - 1) }, (_, i) => ({
          offset: -w + ((i + 1) * edge.width) / edge.lanes,
          kind: 'lane' as const,
        }));
      const length = distance2(a, b);
      for (const line of separators)
        for (const [start, end] of dashSpans(
          s.station,
          length,
          edge.laneProfile?.direction || 1,
        )) {
          const normal = (t: number) =>
            s.na && s.nb
              ? {
                  x: s.na.x + (s.nb.x - s.na.x) * t,
                  z: s.na.z + (s.nb.z - s.na.z) * t,
                }
              : undefined;
          const half = line.kind === 'divider' ? 0.075 : 0.055;
          ribbon(
            result.markings,
            mixPoint(a, b, start / length),
            mixPoint(a, b, end / length),
            line.offset - half,
            line.offset + half,
            0.05,
            [0.82, 0.84, 0.8],
            normal(start / length),
            normal(end / length),
          );
        }
    }
    if (edge.bridge) {
      ribbon(
        result.structures,
        a,
        b,
        -outer,
        outer,
        -BRIDGE_DECK_THICKNESS,
        [0.24, 0.29, 0.3],
        s.na,
        s.nb,
      );
      for (const side of [-1, 1]) {
        const length = distance2(a, b),
          nx = (b.z - a.z) / length,
          nz = -(b.x - a.x) / length;
        const aa = {
            x: a.x + (s.na?.x ?? nx) * outer * side,
            y: a.y,
            z: a.z + (s.na?.z ?? nz) * outer * side,
          },
          bb = {
            x: b.x + (s.nb?.x ?? nx) * outer * side,
            y: b.y,
            z: b.z + (s.nb?.z ?? nz) * outer * side,
          };
        const normalAt = (p: Point) => {
          const t = projectOnSegment(p, aa, bb).t;
          return {
            x: (s.na?.x ?? nx) * (1 - t) + (s.nb?.x ?? nx) * t,
            z: (s.na?.z ?? nz) * (1 - t) + (s.nb?.z ?? nz) * t,
          };
        };
        for (const rail of bridgeRailingSpans(
          aa,
          bb,
          edge,
          index.spatial.query(boundsOf([aa, bb], 0.2)),
        ))
          appendParapet(
            result.structures,
            rail.a,
            rail.b,
            side,
            normalAt(rail.a),
            normalAt(rail.b),
          );
      }
      for (const d of periodicOffsets(
        s.station,
        distance2(a, b),
        edge.laneProfile?.direction || 1,
        70,
        35,
      )) {
        const p = mixPoint(a, b, d / distance2(a, b)),
          base = sampleElevation(world.elevation, p.x, p.z);
        const free = segments.every(
          (other) =>
            other.edge.layer >= edge.layer ||
            projectOnSegment(p, other.a, other.b).distance >
              other.edge.width / 2 + SIDEWALK_WIDTH + 1,
        );
        if (free && p.y - base > 2)
          box(
            result.structures,
            { ...p, y: base },
            1.4,
            p.y - base - BRIDGE_DECK_THICKNESS,
            1.4,
            [0.23, 0.27, 0.28],
          );
      }
    }
    if (edge.tunnel) {
      const length = distance2(a, b),
        nx = (b.z - a.z) / length,
        nz = -(b.x - a.x) / length;
      const offset = (p: Point, side: number) => ({
        x: p.x + nx * (outer + 0.2) * side,
        y: p.y - 0.3,
        z: p.z + nz * (outer + 0.2) * side,
      });
      for (const side of [-1, 1]) {
        const aa = offset(a, side),
          bb = offset(b, side);
        quad(
          result.structures,
          aa,
          bb,
          { ...bb, y: bb.y + 6 },
          { ...aa, y: aa.y + 6 },
          [0.26, 0.29, 0.28],
        );
      }
      ribbon(
        result.structures,
        a,
        b,
        -outer - 0.2,
        outer + 0.2,
        5.7,
        [0.25, 0.28, 0.27],
      );
      if (lod === 0)
        for (const [start, end] of dashSpans(
          s.station,
          length,
          edge.laneProfile?.direction || 1,
          30,
          3,
        ))
          ribbon(
            result.windows,
            mixPoint(a, b, start / length),
            mixPoint(a, b, end / length),
            w - 0.4,
            w - 0.1,
            5.6,
            [0.7, 0.85, 0.85],
          );
    }
    if (
      edge.blocked &&
      (!edge.blockedReasons?.length ||
        edge.blockedReasons.some((reason) => reason !== 'coverage')) &&
      !edge.unloaded
    ) {
      const covered = (p: Point) => world.loadedTiles || (Math.abs(p.x) < 2490 && Math.abs(p.z) < 2490);
      const length = distance2(a, b),
        nx = (b.z - a.z) / length,
        nz = -(b.x - a.x) / length;
      const gradeOnly = edge.blockedReasons?.length && edge.blockedReasons.every(reason => reason === 'grade');
      const fromGate = gradeOnly && index.gateNodes.has(edge.from);
      const toGate = gradeOnly && index.gateNodes.has(edge.to);
      if (fromGate || toGate) {
        const start = fromGate && s.index === 0 ? a : null;
        const finish = toGate && s.index === edge.points.length - 2 ? b : null;
        for (const point of [start, finish]) {
          if (!point || !covered(point)) continue;
          const end = (offset: number, height: number) =>
            ({ x: point.x + nx * offset, y: point.y + height, z: point.z + nz * offset });
          const width = Math.max(1.4, w - 0.15);
          const metal: Colour = [0.26, 0.30, 0.27];
          for (const side of [-1, 1])
            box(result.structures, end(side * width, 0), 0.22, 1.3, 0.22, metal);
          for (const height of [0.35, 0.7, 1.05])
            quad(result.structures, end(-width, height), end(width, height),
              end(width, height + .10), end(-width, height + .10), metal);
        }
      } else if (s.index === 0 && covered(a)) {
        for (let k = -Math.floor(w / 1.4); k <= Math.floor(w / 1.4); k++)
          box(
            result.structures,
            { x: a.x + nx * k * 1.4, y: a.y, z: a.z + nz * k * 1.4 },
            1.3,
            0.9,
            1.3,
            k % 2 ? [0.8, 0.33, 0.12] : [0.67, 0.68, 0.58],
          );
      }
    }
    if (lod === 0 && !edge.tunnel && s.join?.side !== 1)
      for (const d of periodicOffsets(
        s.station,
        distance2(a, b),
        edge.laneProfile?.direction || 1,
      )) {
        const l = distance2(a, b),
          anchor = mixPoint(a, b, d / l),
          p = {
            x: anchor.x + ((b.z - a.z) / l) * (w + 1.6),
            y: anchor.y,
            z: anchor.z - ((b.x - a.x) / l) * (w + 1.6),
          };
        const free = segments.every(
          (other) =>
            Math.abs(other.a.y - p.y) > 3 ||
            projectOnSegment(p, other.a, other.b).distance >
              other.edge.width / 2 + 0.6,
        );
        if (free) {
          result.breakables.push({ kind: 'pole', point: p, heading: 0 });
          result.lamps.push({ ...p, y: p.y + 6.7 });
        }
      }
    // Речное ограждение принадлежит дороге: так оно следует тротуару и его высоте,
    // а неточный контур воды используется только для выбора стороны набережной.
    if (
      lod === 0 &&
      !edge.bridge &&
      !edge.tunnel &&
      !edge.tunnelApproach &&
      (isEmbankment(edge) ||
        index.waters
          .query(boundsOf([a, b], WATERFRONT_REACH))
          .some((area) => area.railing === 'river') ||
        index.spatial
          .query(boundsOf([a, b], 18))
          .some((other) => other.edge.tunnel || other.edge.tunnelApproach))
    ) {
      const length = distance2(a, b) || 1,
        nx = (b.z - a.z) / length,
        nz = -(b.x - a.x) / length;
      const choices = [-1, 1]
        .filter((side) => s.join?.side !== side)
        .map((side) => {
          const outer =
              w + CURB_WIDTH + (sidewalkOn(edge, side) ? SIDEWALK_WIDTH : 0),
            aa = {
              x: a.x + (s.na?.x ?? nx) * outer * side,
              y: a.y + CURB_HEIGHT,
              z: a.z + (s.na?.z ?? nz) * outer * side,
            },
            bb = {
              x: b.x + (s.nb?.x ?? nx) * outer * side,
              y: b.y + CURB_HEIGHT,
              z: b.z + (s.nb?.z ?? nz) * outer * side,
            },
            mid = mixPoint(aa, bb, 0.5);
          const waters = index.waters
            .query(boundsOf([aa, bb], WATERFRONT_REACH))
            .filter((area) => area.railing === 'river');
          let score = Infinity,
            shoreDistance = Infinity,
            shore: Point | undefined;
          for (const area of waters) {
            const inside =
              polygonContains(mid, area.points) &&
              !(area.holes || []).some((hole) => polygonContains(mid, hole));
            for (const ring of [area.points, ...(area.holes || [])])
              for (let i = 0; i < ring.length; i++) {
                const nearest = projectOnSegment(
                  mid,
                  ring[i],
                  ring[(i + 1) % ring.length],
                );
                const distance = inside ? 0 : nearest.distance;
                if (
                  distance < score ||
                  (distance === score && nearest.distance < shoreDistance)
                ) {
                  score = distance;
                  shoreDistance = nearest.distance;
                  shore = nearest.point;
                }
              }
          }
          const drop = index.spatial
            .query(boundsOf([aa, bb], 18))
            .some((other) => {
              if (
                other.edge.way === edge.way ||
                other.edge.bridge ||
                !(other.edge.tunnel || other.edge.tunnelApproach)
              )
                return false;
              const p = projectOnSegment(mid, other.a, other.b),
                dx = other.b.x - other.a.x,
                dz = other.b.z - other.a.z,
                along = (mid.x - other.a.x) * dx + (mid.z - other.a.z) * dz;
              return (
                along >= 0 &&
                along <= dx * dx + dz * dz &&
                (p.point.x - mid.x) * nx * side +
                  (p.point.z - mid.z) * nz * side >
                  0 &&
                p.distance < other.edge.width / 2 + 12 &&
                mid.y - p.point.y > 2.5
              );
            });
          return { aa, bb, score, mid, shore, drop };
        })
        .sort((x, y) => x.score - y.score);
      const waterBanks =
        choices[0]?.score < WATERFRONT_REACH &&
        (!choices[1] || choices[1].score - choices[0].score > CURB_WIDTH)
          ? [choices[0]]
          : [];
      const banks = choices.filter(
        (choice) => choice.drop || waterBanks.includes(choice),
      );
      for (const bank of banks)
        if (
          bank.drop ||
          (bank.shore &&
            facesWater(
              bank.mid,
              bank.shore,
              edge,
              index.spatial.query(boundsOf([bank.mid, bank.shore], 1)),
            ))
        )
          for (const span of embankmentRailingSpans(
            bank.aa,
            bank.bb,
            index.spatial
              .query(boundsOf([bank.aa, bank.bb], 20))
              .filter((other) => other.edge.way !== edge.way),
          )) {
            const spanLength = distance2(span.a, span.b),
              parts = Math.max(1, Math.ceil(spanLength / 10));
            for (let j = 0; j < parts; j++) {
              const p = mixPoint(span.a, span.b, j / parts),
                q = mixPoint(span.a, span.b, (j + 1) / parts),
                mid = mixPoint(p, q, 0.5);
              result.breakables.push({
                kind: 'fence',
                fenceType: 'embankment',
                point: mid,
                heading: Math.atan2(q.x - p.x, q.z - p.z),
                length: distance2(p, q),
                rise: q.y - p.y,
              });
            }
          }
    }
  }
  const models = worldLandmarks(world).filter(
    (model) => model.key === key && (lod === 0 || model.asset.far),
  );
  for (const model of models) appendLandmark(result.landmarks!, model, lod);
  for (const building of index.buildings.get(key) || []) {
    if (
      models.some(
        (model) =>
          model.asset.kind === 'building' &&
          model.asset.osm.some(
            (ref) =>
              ref.type === (building.osmType || 'way') &&
              ref.id === building.id,
          ),
      )
    )
      continue;
    if (building.part && isShipTags(building.groupTags ?? {})) continue;
    if (
      !building.part &&
      (building.kind === 'ship' || isShipTags(building.osmTags ?? {}))
    ) {
      const center = building.footprint.reduce(
        (sum, p) => ({
          x: sum.x + p.x / building.footprint.length,
          y: 0,
          z: sum.z + p.z / building.footprint.length,
        }),
        { x: 0, y: 0, z: 0 },
      );
      const water = world.areas.find(
        (area) =>
          area.kind === 'water' &&
          polygonContains(center, area.points) &&
          !(area.holes || []).some((hole) => polygonContains(center, hole)),
      );
      appendShip(
        building,
        result.structures,
        water
          ? waterLevel(water, center)
          : sampleElevation(world.elevation, center.x, center.z) - 0.4,
        lod,
      );
      continue;
    }
    const tags = building.osmTags ?? {},
      significant = !!(
        building.part ||
        building.group ||
        tags.name ||
        tags['name:ru'] ||
        tags.historic ||
        tags.tourism ||
        building.kind === 'bridge' ||
        building.kind === 'wall' ||
        isRoofOnly(tags, building.kind) ||
        ['cathedral', 'church', 'chapel', 'mosque', 'tower'].includes(
          building.kind || '',
        )
      );
    const frontageEdges = new Set<number>();
    if (closeCourtyards && !significant) {
      const publicSegments = index.spatial
        .query(boundsOf(building.footprint, 24))
        .filter((s) => s.edge.category !== 'service');
      for (let i = 0; i < building.footprint.length; i++) {
        const a = building.footprint[i],
          b = building.footprint[(i + 1) % building.footprint.length],
          length = distance2(a, b) || 1;
        if (
          publicSegments.some((s) => {
            const roadLength = distance2(s.a, s.b) || 1,
              parallel = Math.abs(
                ((b.x - a.x) * (s.b.x - s.a.x) +
                  (b.z - a.z) * (s.b.z - s.a.z)) /
                  (length * roadLength),
              );
            if (parallel < 0.5) return false;
            return [a, mixPoint(a, b, 0.5), b].some(
              (p) => projectOnSegment(p, s.a, s.b).distance <= 24,
            );
          })
        )
          frontageEdges.add(i);
      }
      if (!frontageEdges.size) {
        const grounded = {
          ...building,
          footprint: building.footprint.map((p) => ({
            ...p,
            y: terrainHeight(p.x, p.z),
          })),
          holes: building.holes?.map((r) =>
            r.map((p) => ({ ...p, y: terrainHeight(p.x, p.z) })),
          ),
        };
        appendBuildingSilhouette(grounded, result.buildings);
        continue;
      }
    }
    const groundRing = (ring: Point[]) =>
      ring.flatMap((p, i) => {
        const q = ring[(i + 1) % ring.length],
          cuts = new Set([0, 1]);
        // Внутри треугольника земля линейна: минимумы на пересечениях
        // ребра дома с линиями сетки и диагоналями, в том числе в соседнем квартале.
        for (const [a, b] of [
          [p.x, q.x],
          [p.z, q.z],
          [p.x + p.z, q.x + q.z],
        ])
          if (a !== b)
            for (
              let line = Math.ceil(Math.min(a, b) / 12.5);
              line <= Math.floor(Math.max(a, b) / 12.5);
              line++
            )
              cuts.add((line * 12.5 - a) / (b - a));
        return [...cuts].map((t) => {
          const v = mixPoint(p, q, t);
          return { ...v, y: terrainHeight(v.x, v.z) };
        });
      });
    const foundationFloor = Math.min(
      ...[building.footprint, ...(building.holes || [])]
        .flatMap(building.kind === 'bridge' ? (ring) => ring : groundRing)
        .map((p) => p.y),
    );
    const groundVertex = (p: Point) =>
      building.kind === 'bridge' ? p : { ...p, y: terrainHeight(p.x, p.z) };
    const grounded = {
      ...building,
      footprint: building.footprint.map(groundVertex),
      holes: building.holes?.map((r) => r.map(groundVertex)),
    };
    const roads = index.spatial
      .query(boundsOf(building.footprint))
      .filter((s) => !s.edge.tunnel && !s.edge.bridge)
      .map((s) =>
        roadPrism(
          s.a,
          s.b,
          s.edge.width + 0.6,
          10000,
          s.edge.passage ? 5.5 : 4.5,
        ),
      );
    appendBuilding(
      grounded,
      lod,
      result.buildings,
      result.facades!,
      [
        ...roads,
        ...(!building.part && building.group
          ? buildingPartMasks(
              (index.buildingParts.get(building.group) || []).map((part) => ({
                ...part,
                footprint: part.footprint.map(groundVertex),
                holes: part.holes?.map((ring) => ring.map(groundVertex)),
              })),
            )
          : []),
      ],
      foundationFloor,
      closeCourtyards && !significant
        ? (ring, i) => ring === grounded.footprint && frontageEdges.has(i)
        : undefined,
      result.bareFacades!,
    );
    for (const s of index.spatial
      .query(boundsOf(building.footprint))
      .filter((s) => s.edge.passage)) {
      const length = distance2(s.a, s.b) || 1,
        nx = (s.b.z - s.a.z) / length,
        nz = -(s.b.x - s.a.x) / length;
      for (const side of [-1, 1]) {
        const d = (s.edge.width + 0.6) / 2,
          aa = { ...s.a, x: s.a.x + nx * d * side, z: s.a.z + nz * d * side },
          bb = { ...s.b, x: s.b.x + nx * d * side, z: s.b.z + nz * d * side };
        for (const [p, q] of segmentPolygonSpans(
          aa,
          bb,
          grounded.footprint,
          grounded.holes,
        ))
          quad(
            result.structures,
            { ...p, y: p.y - 0.25 },
            { ...q, y: q.y - 0.25 },
            { ...q, y: q.y + 5.5 },
            { ...p, y: p.y + 5.5 },
            [0.4, 0.42, 0.4],
          );
      }
    }
  }
  const pavedCuts = new SpatialGrid<Prism>(32);
  const crossingMasks = index.crossings.query({
    minX: x0,
    maxX: x0 + 250,
    minZ: z0,
    maxZ: z0 + 250,
  });
  for (const crossing of crossingMasks) {
    const points = clipToChunk(
      crossing.points.map((p) => ({ ...p, y: p.y - 0.02 })),
      x0,
      z0,
    );
    sidewalkPolygon(result.road, points, ASPHALT_COLOUR, []);
  }
  result.breakables = result.breakables.filter(
    (b) =>
      !crossingMasks.some(
        (c) =>
          Math.abs(b.point.y - c.points[0].y) < 1.5 &&
          polygonContains(b.point, c.points),
      ),
  );
  const lampPoles = new Set(
    result.breakables
      .filter((b) => b.kind === 'pole')
      .map((b) => `${b.point.x},${b.point.z}`),
  );
  result.lamps = result.lamps.filter((p) => lampPoles.has(`${p.x},${p.z}`));
  const waterCuts = new SpatialGrid<Prism>(32);
  for (const area of world.areas) {
    const minx = Math.min(...area.points.map((p) => p.x)),
      maxx = Math.max(...area.points.map((p) => p.x)),
      minz = Math.min(...area.points.map((p) => p.z)),
      maxz = Math.max(...area.points.map((p) => p.z));
    if (maxx < x0 || minx > x0 + 250 || maxz < z0 || minz > z0 + 250) {
      if (lod !== 0 || !area.railing || area.railing === 'river') continue;
      const padding = parkFencePadding(
        index.spatial.query(boundsOf(area.points, 20)),
      );
      if (
        maxx + padding < x0 ||
        minx - padding > x0 + 250 ||
        maxz + padding < z0 ||
        minz - padding > z0 + 250
      )
        continue;
    }
    if (area.kind === 'water') {
      const y = waterLevel(area, { x: x0, y: 0, z: z0 }),
        rings = [area.points, ...(area.holes || [])],
        vertices = rings.flat(),
        holes: number[] = [];
      let count = area.points.length;
      for (const hole of rings.slice(1)) {
        holes.push(count);
        count += hole.length;
      }
      const triangles = earcut(
        vertices.flatMap((p) => [p.x, p.z]),
        holes,
      );
      for (let i = 0; i < triangles.length; i += 3) {
        const clipped = clipToChunk(
            triangles
              .slice(i, i + 3)
              .map((index) => ({ ...vertices[index], y })),
            x0,
            z0,
          ),
          base = result.water.positions.length / 3;
        for (const p of clipped)
          result.water.positions.push(p.x, waterLevel(area, p), p.z);
        for (let j = 1; j < clipped.length - 1; j++)
          result.water.indices.push(base, base + j, base + j + 1);
        if (clipped.length >= 3) {
          const mask = footprintPrism(
            clipped,
            { x: 0, y: 1, z: 0, w: -y },
            10000,
            10000,
          );
          waterCuts.add(mask, mask.bounds);
        }
      }
      if (area.railing === 'river')
        for (const ring of rings)
          for (let i = 0; i < ring.length; i++) {
            const a = ring[i],
              b = ring[(i + 1) % ring.length];
            if (
              Math.max(a.x, b.x) < x0 ||
              Math.min(a.x, b.x) > x0 + 250 ||
              Math.max(a.z, b.z) < z0 ||
              Math.min(a.z, b.z) > z0 + 250
            )
              continue;
            for (const { a: p, b: q } of shorelineSpans(a, b)) {
              const mid = mixPoint(p, q, 0.5);
              if (tileKey(mid.x, mid.z) !== key) continue;
              if (quayHeight(p) === undefined || quayHeight(q) === undefined)
                continue;
              const py = terrainHeight(p.x, p.z),
                qy = terrainHeight(q.x, q.z);
              quad(
                result.structures,
                { ...p, y: waterLevel(area, p) - 3 },
                { ...q, y: waterLevel(area, q) - 3 },
                { ...q, y: qy },
                { ...p, y: py },
                [0.46, 0.44, 0.41],
              );
            }
          }
    } else if (area.kind === 'platform') {
      const rings = [area.points, ...(area.holes || [])],
        vertices = rings.flat(),
        holes: number[] = [];
      let count = area.points.length;
      for (const hole of rings.slice(1)) {
        holes.push(count);
        count += hole.length;
      }
      const triangles = earcut(
        vertices.flatMap((p) => [p.x, p.z]),
        holes,
      );
      const height = area.platformHeight ?? 1.1;
      const top = (p: Point) => ({
        ...p,
        y: sampleElevation(world.elevation, p.x, p.z) + height,
      });
      for (let i = 0; i < triangles.length; i += 3) {
        const clipped = clipToChunk(
          triangles.slice(i, i + 3).map((j) => top(vertices[j])),
          x0,
          z0,
        );
        const base = result.structures.positions.length / 3;
        for (const p of clipped) {
          result.structures.positions.push(p.x, p.y, p.z);
          result.structures.colors!.push(0.55, 0.54, 0.5, 1);
        }
        for (let j = 1; j < clipped.length - 1; j++)
          result.structures.indices.push(base, base + j, base + j + 1);
      }
      for (const ring of rings)
        for (let i = 0; i < ring.length; i++) {
          const a = ring[i],
            b = ring[(i + 1) % ring.length];
          const clipped = clipToChunk(
            [
              top(a),
              top(b),
              { ...top(b), y: top(b).y - height },
              { ...top(a), y: top(a).y - height },
            ],
            x0,
            z0,
          );
          const base = result.structures.positions.length / 3;
          for (const p of clipped) {
            result.structures.positions.push(p.x, p.y, p.z);
            result.structures.colors!.push(0.43, 0.42, 0.39, 1);
          }
          for (let j = 1; j < clipped.length - 1; j++)
            result.structures.indices.push(base, base + j, base + j + 1);
        }
    } else if (area.kind === 'paved') {
      const rings = [area.points, ...(area.holes || [])],
        vertices = rings.flat(),
        holes: number[] = [];
      let count = area.points.length;
      for (const hole of rings.slice(1)) {
        holes.push(count);
        count += hole.length;
      }
      const triangles = earcut(
        vertices.flatMap((p) => [p.x, p.z]),
        holes,
      );
      const colour: Colour =
        area.surface === 'asphalt'
          ? ASPHALT_COLOUR
          : area.surface === 'sett' || area.surface === 'cobblestone'
            ? [0.48, 0.45, 0.41]
            : [0.52, 0.51, 0.47];
      const clippedTriangles: [Point, Point, Point][] = [];
      for (let i = 0; i < triangles.length; i += 3) {
        const clipped = clipToChunk(
          triangles.slice(i, i + 3).map((index) => vertices[index]),
          x0,
          z0,
        );
        for (let j = 1; j < clipped.length - 1; j++)
          clippedTriangles.push([clipped[0], clipped[j], clipped[j + 1]]);
      }
      for (const [a, b, c] of clippedTriangles) {
        const points = [a, b, c].map((point) => ({
            ...point,
            y: ground(point.x, point.z) + 0.035,
          })) as [Point, Point, Point],
          base = result.paved!.positions.length / 3;
        for (const point of points) {
          result.paved!.positions.push(point.x, point.y, point.z);
          result.paved!.colors!.push(...colour, 1);
          result.paved!.uvs!.push(point.x * 0.35, point.z * 0.35);
        }
        result.paved!.indices.push(base, base + 1, base + 2);
        if (lod === 0) {
          const mask = surfacePrism(points, 0.08, 10000);
          if (mask) pavedCuts.add(mask, mask.bounds);
        }
      }
    } else if (lod === 0) {
      for (let i = 0; i < 24; i++) {
        const p = {
          x: x0 + seeded(area.id + cx * 771 + cz * 991 + i * 31) * 250,
          y: 0,
          z: z0 + seeded(area.id + cx * 887 + cz * 773 + i * 87) * 250,
        };
        if (
          !polygonContains(p, area.points) ||
          (area.holes || []).some((h) => polygonContains(p, h)) ||
          segments.some(
            (s) =>
              projectOnSegment(p, s.a, s.b).distance < s.edge.width / 2 + 3,
          )
        )
          continue;
        p.y = ground(p.x, p.z);
        result.trees.push({ ...p, id: area.id * 31 + cx * 771 + cz * 991 + i });
      }
    }
    if (lod === 0 && area.railing && area.railing !== 'river')
      for (const ring of [area.points])
        for (let i = 0; i < ring.length; i++) {
          const a = ring[i],
            b = ring[(i + 1) % ring.length],
            length = distance2(a, b),
            parts = Math.max(1, Math.ceil(length / 10)),
            nearbyRoads = index.spatial.query(boundsOf([a, b], 20));
          for (let j = 0; j < parts; j++) {
            const span = parkFenceSpan(
              mixPoint(a, b, j / parts),
              mixPoint(a, b, (j + 1) / parts),
              nearbyRoads,
              terrainHeight,
              {
                previous:
                  j === 0
                    ? ring[(i + ring.length - 1) % ring.length]
                    : undefined,
                next: j === parts - 1 ? ring[(i + 2) % ring.length] : undefined,
              },
            );
            if (!span) continue;
            const [p, q] = span,
              mid = mixPoint(p, q, 0.5);
            if (tileKey(mid.x, mid.z) !== key) continue;
            result.breakables.push({
              kind: 'fence',
              fenceType: 'park',
              point: mid,
              heading: Math.atan2(q.x - p.x, q.z - p.z),
              length: distance2(p, q),
              rise: q.y - p.y,
            });
          }
        }
  }
  if (lod === 0)
    for (const tree of world.trees)
      if (
        tileKey(tree.x, tree.z) === key &&
        segments.every(
          (s) =>
            projectOnSegment(tree, s.a, s.b).distance > s.edge.width / 2 + 2,
        )
      )
        result.trees.push({ ...tree, y: ground(tree.x, tree.z) });
  if (lod === 0)
    for (const tree of result.trees) {
      const size = treeDimensions(tree);
      box(
        result.treeTrunks,
        tree,
        0.55 * size.horizontal,
        7 * size.vertical,
        0.55 * size.horizontal,
        [0.23, 0.24, 0.2],
      );
    }
  const roadCuts = new SpatialGrid<Prism>(32),
    surfaceCuts = new SpatialGrid<Prism>(32);
  for (const crossing of crossingMasks) {
    const mask = footprintPrism(
      crossing.points,
      { x: 0, y: 1, z: 0, w: -crossing.points[0].y },
      0.1,
      10000,
    );
    surfaceCuts.add(mask, mask.bounds);
  }
  for (const s of segments) {
    if (s.edge.bridge) {
      const polygon = roadSurface(s, s.edge.width + 1);
      const underside = BRIDGE_DECK_THICKNESS + 0.2;
      for (const triangle of [
        [polygon[0], polygon[1], polygon[2]],
        [polygon[0], polygon[2], polygon[3]],
      ] as [Point, Point, Point][]) {
        const mask = surfacePrism(triangle, underside, 10000);
        if (mask) surfaceCuts.add(mask, mask.bounds);
      }
      continue;
    }
    if (!s.edge.tunnel) {
      const length = distance2(s.a, s.b) || 1,
        aa = mixPoint(s.a, s.b, -0.3 / length),
        bb = mixPoint(s.a, s.b, 1 + 0.3 / length);
      const cut = roadPrism(aa, bb, s.edge.width + 14, 10000, 10000);
      roadCuts.add(cut, cut.bounds);
      const polygon = roadSurface(s);
      for (const triangle of [
        [polygon[0], polygon[1], polygon[2]],
        [polygon[0], polygon[2], polygon[3]],
      ] as [Point, Point, Point][]) {
        const mask = surfacePrism(triangle, 0.1, 10000);
        if (mask) surfaceCuts.add(mask, mask.bounds);
      }
      for (const p of [
        s.index === 0 && index.junctions.has(s.edge.from) ? s.a : null,
        s.index === s.edge.points.length - 2 && index.junctions.has(s.edge.to)
          ? s.b
          : null,
      ])
        if (p) {
          const ring = Array.from({ length: 12 }, (_, i) => ({
            ...p,
            x: p.x + (Math.cos((i / 12) * Math.PI * 2) * s.edge.width) / 2,
            z: p.z + (Math.sin((i / 12) * Math.PI * 2) * s.edge.width) / 2,
          }));
          const mask = footprintPrism(
            ring,
            { x: 0, y: 1, z: 0, w: -p.y },
            0.1,
            10000,
          );
          surfaceCuts.add(mask, mask.bounds);
        }
    }
  }
  cutSoil(result.terrain, roadCuts);
  if (lod === 0) cutSoil(result.terrain, pavedCuts);
  // Откос одной улицы не может выступать на асфальт соседней или поперечной.
  // Вырезаем только проезжую часть: широкая маска земли удалила бы сам откос.
  for (const mesh of [result.terrain, result.shoulders]) {
    cutSoil(mesh, surfaceCuts);
    cutSoil(mesh, waterCuts);
  }
  if (segments.some((s) => s.edge.tunnel || s.edge.tunnelApproach)) {
    cutSoil(result.terrain, index.cavities);
    cutSoil(result.shoulders, index.cavities);
  }
  return result;
}
