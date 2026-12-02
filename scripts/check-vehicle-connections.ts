import fs from 'node:fs';
import path from 'node:path';
import { createHash } from 'node:crypto';
import { fileURLToPath } from 'node:url';
import assert from 'node:assert/strict';
import { NullEngine, Scene, Vector3 } from '@babylonjs/core';
import { createCar } from '../game/vehicle-model';
import {
  VEHICLE_PROFILES,
  type VehicleModelId,
} from '../game/vehicle-profiles';
import type { VehicleTuning } from '../game/vehicle-coachwork';

type V = [number, number, number];
type Bounds = { min: V; max: V };
type Triangle = { points: [V, V, V]; bounds: Bounds; part: string };
type Node = {
  bounds: Bounds;
  left?: Node;
  right?: Node;
  triangles?: Triangle[];
};
type Part = {
  id: string;
  name: string;
  material: string;
  side: number;
  wing: boolean;
  triangles: Triangle[];
  tree: Node;
  bounds: Bounds;
};
type Distance = {
  squared: number;
  a: V;
  b: V;
  method: 'intersection' | 'surface-distance';
  parts?: [string, string];
};
type Scenario = { model: VehicleModelId; id: string; tuning: VehicleTuning };
type Evidence = ReturnType<typeof evidence>;
type Check = Partial<Evidence> & {
  label: string;
  status: 'contact' | 'detached' | 'missing';
  from?: string[];
  to?: string[] | 'body';
  total_parts?: number;
  directly_attached_to_body?: number;
  reachable_from_body?: number;
  disconnected?: ({ part: string } & Evidence)[];
};
type WingContact = Evidence & { from: string; to: string };
type GeometrySnapshot = {
  model: string;
  sha256: string;
  triangles: number;
  parts: {
    name: string;
    material: string;
    wing: boolean;
    positions: number[];
    indices: number[];
  }[];
};
type ScenarioReport = Scenario & {
  triangle_count: number;
  raw_triangle_count: number;
  within_triangle_budget: boolean;
  body_parts: string[];
  mesh_parts: {
    id: string;
    material: string;
    triangles: number;
    bounds_m: Bounds;
  }[];
  checks: Check[];
  observations: Check[];
  wing_contacts: WingContact[];
  optics_contacts: WingContact[];
  duration_ms: number;
};
const tolerance =
  Number(
    process.argv.find((a) => a.startsWith('--tolerance-mm='))?.split('=')[1] ??
      3,
  ) / 1000;
if (!Number.isFinite(tolerance) || tolerance <= 0)
  throw new Error('--tolerance-mm must be a positive finite number');
const output = path.resolve(
  process.argv.find((a) => a.startsWith('--output='))?.slice(9) ??
    'work/attachment-audit',
);
const sub = (a: V, b: V): V => [a[0] - b[0], a[1] - b[1], a[2] - b[2]];
const add = (a: V, b: V): V => [a[0] + b[0], a[1] + b[1], a[2] + b[2]];
const scale = (a: V, s: number): V => [a[0] * s, a[1] * s, a[2] * s];
const dot = (a: V, b: V) => a[0] * b[0] + a[1] * b[1] + a[2] * b[2];
const cross = (a: V, b: V): V => [
  a[1] * b[2] - a[2] * b[1],
  a[2] * b[0] - a[0] * b[2],
  a[0] * b[1] - a[1] * b[0],
];
const squared = (a: V, b: V) => dot(sub(a, b), sub(a, b));
const clamp = (x: number) => Math.max(0, Math.min(1, x));

function bounds(points: V[]): Bounds {
  return {
    min: [0, 1, 2].map((k) => Math.min(...points.map((p) => p[k]))) as V,
    max: [0, 1, 2].map((k) => Math.max(...points.map((p) => p[k]))) as V,
  };
}
function union(list: Bounds[]): Bounds {
  return {
    min: [0, 1, 2].map((k) => Math.min(...list.map((b) => b.min[k]))) as V,
    max: [0, 1, 2].map((k) => Math.max(...list.map((b) => b.max[k]))) as V,
  };
}
function boundsDistance(a: Bounds, b: Bounds) {
  return [0, 1, 2].reduce(
    (sum, k) =>
      sum + Math.max(0, a.min[k] - b.max[k], b.min[k] - a.max[k]) ** 2,
    0,
  );
}
function bvh(triangles: Triangle[]): Node {
  const box = union(triangles.map((t) => t.bounds));
  if (triangles.length <= 8) return { bounds: box, triangles };
  const widths = box.max.map((v, k) => v - box.min[k]);
  const axis = widths.indexOf(Math.max(...widths));
  const sorted = [...triangles].sort(
    (a, b) =>
      a.bounds.min[axis] +
      a.bounds.max[axis] -
      b.bounds.min[axis] -
      b.bounds.max[axis],
  );
  const middle = Math.floor(sorted.length / 2);
  return {
    bounds: box,
    left: bvh(sorted.slice(0, middle)),
    right: bvh(sorted.slice(middle)),
  };
}
function closestOnTriangle(p: V, t: Triangle): V {
  const [a, b, c] = t.points,
    ab = sub(b, a),
    ac = sub(c, a),
    ap = sub(p, a);
  const d1 = dot(ab, ap),
    d2 = dot(ac, ap);
  if (d1 <= 0 && d2 <= 0) return a;
  const bp = sub(p, b),
    d3 = dot(ab, bp),
    d4 = dot(ac, bp);
  if (d3 >= 0 && d4 <= d3) return b;
  const vc = d1 * d4 - d3 * d2;
  if (vc <= 0 && d1 >= 0 && d3 <= 0) return add(a, scale(ab, d1 / (d1 - d3)));
  const cp = sub(p, c),
    d5 = dot(ab, cp),
    d6 = dot(ac, cp);
  if (d6 >= 0 && d5 <= d6) return c;
  const vb = d5 * d2 - d1 * d6;
  if (vb <= 0 && d2 >= 0 && d6 <= 0) return add(a, scale(ac, d2 / (d2 - d6)));
  const va = d3 * d6 - d5 * d4;
  if (va <= 0 && d4 - d3 >= 0 && d5 - d6 >= 0)
    return add(b, scale(sub(c, b), (d4 - d3) / (d4 - d3 + (d5 - d6))));
  const denominator = 1 / (va + vb + vc);
  return add(a, add(scale(ab, vb * denominator), scale(ac, vc * denominator)));
}
function segmentHit(p: V, q: V, triangle: Triangle): V | null {
  const [a, b, c] = triangle.points,
    direction = sub(q, p),
    e1 = sub(b, a),
    e2 = sub(c, a);
  const h = cross(direction, e2),
    determinant = dot(e1, h);
  if (Math.abs(determinant) < 1e-12) return null;
  const inv = 1 / determinant,
    s = sub(p, a),
    u = inv * dot(s, h);
  if (u < -1e-9 || u > 1 + 1e-9) return null;
  const qq = cross(s, e1),
    v = inv * dot(direction, qq);
  if (v < -1e-9 || u + v > 1 + 1e-9) return null;
  const distance = inv * dot(e2, qq);
  return distance >= -1e-9 && distance <= 1 + 1e-9
    ? add(p, scale(direction, clamp(distance)))
    : null;
}
function segments(p1: V, q1: V, p2: V, q2: V): [V, V] {
  const d1 = sub(q1, p1),
    d2 = sub(q2, p2),
    r = sub(p1, p2),
    a = dot(d1, d1),
    e = dot(d2, d2),
    f = dot(d2, r);
  let s = 0,
    t = 0;
  if (a <= 1e-16 && e <= 1e-16) return [p1, p2];
  if (a <= 1e-16) t = clamp(f / e);
  else {
    const c = dot(d1, r);
    if (e <= 1e-16) s = clamp(-c / a);
    else {
      const b = dot(d1, d2),
        denominator = a * e - b * b;
      if (denominator > 1e-16) s = clamp((b * f - c * e) / denominator);
      t = (b * s + f) / e;
      if (t < 0) {
        t = 0;
        s = clamp(-c / a);
      } else if (t > 1) {
        t = 1;
        s = clamp((b - c) / a);
      }
    }
  }
  return [add(p1, scale(d1, s)), add(p2, scale(d2, t))];
}
function triangleDistance(a: Triangle, b: Triangle): Distance {
  for (let i = 0; i < 3; i++) {
    const hit =
      segmentHit(a.points[i], a.points[(i + 1) % 3], b) ??
      segmentHit(b.points[i], b.points[(i + 1) % 3], a);
    if (hit) return { squared: 0, a: hit, b: hit, method: 'intersection' };
  }
  let best: Distance = {
    squared: Infinity,
    a: a.points[0],
    b: b.points[0],
    method: 'surface-distance',
  };
  const check = (p: V, q: V) => {
    const d = squared(p, q);
    if (d < best.squared)
      best = { squared: d, a: p, b: q, method: 'surface-distance' };
  };
  for (const p of a.points) check(p, closestOnTriangle(p, b));
  for (const p of b.points) check(closestOnTriangle(p, a), p);
  for (let i = 0; i < 3; i++)
    for (let j = 0; j < 3; j++) {
      const [p, q] = segments(
        a.points[i],
        a.points[(i + 1) % 3],
        b.points[j],
        b.points[(j + 1) % 3],
      );
      check(p, q);
    }
  return best;
}
function minimum(a: Node, b: Node, stopAtContact = true): Distance {
  let best: Distance = {
    squared: Infinity,
    a: a.bounds.min,
    b: b.bounds.min,
    method: 'surface-distance',
  };
  const pending: [Node, Node, number][] = [
    [a, b, boundsDistance(a.bounds, b.bounds)],
  ];
  while (pending.length) {
    pending.sort((x, y) => y[2] - x[2]);
    const [A, B, lower] = pending.pop()!;
    if (lower > best.squared) continue;
    if (A.triangles && B.triangles) {
      for (const ta of A.triangles)
        for (const tb of B.triangles) {
          if (boundsDistance(ta.bounds, tb.bounds) > best.squared) continue;
          const result = triangleDistance(ta, tb);
          if (result.squared < best.squared)
            best = { ...result, parts: [ta.part, tb.part] };
          if (stopAtContact && best.squared <= tolerance * tolerance)
            return best;
        }
    } else {
      const children: [Node, Node][] = A.triangles
        ? [
            [A, B.left!],
            [A, B.right!],
          ]
        : B.triangles
          ? [
              [A.left!, B],
              [A.right!, B],
            ]
          : [
              [A.left!, B.left!],
              [A.left!, B.right!],
              [A.right!, B.left!],
              [A.right!, B.right!],
            ];
      for (const [x, y] of children) {
        const lower = boundsDistance(x.bounds, y.bounds);
        if (lower <= best.squared) pending.push([x, y, lower]);
      }
    }
  }
  return best;
}
function makePart(
  name: string,
  material: string,
  wing: boolean,
  points: V[],
  indices: ArrayLike<number>,
  used: Map<string, number>,
): Part[] {
  const count = (used.get(name) ?? 0) + 1;
  used.set(name, count);
  const id = name + '#' + count;
  const triangles: Triangle[] = [];
  for (let i = 0; i < indices.length; i += 3) {
    const p = [points[indices[i]], points[indices[i + 1]], points[indices[i + 2]]] as [V, V, V];
    const normal = cross(sub(p[1], p[0]), sub(p[2], p[0]));
    if (dot(normal, normal) >= 1e-20)
      triangles.push({ points: p, bounds: bounds(p), part: id });
  }
  if (!triangles.length) return [];
  const box = bounds(points);
  return [{
    id, name, material, wing, triangles, bounds: box, tree: bvh(triangles),
    side: Math.sign((box.min[0] + box.max[0]) / 2),
  }];
}

function readParts(car: ReturnType<typeof createCar>): Part[] {
  const used = new Map<string, number>();
  return car.root
    .getChildMeshes()
    .filter((mesh) => mesh.isVisible)
    .flatMap((mesh) => {
      const raw = mesh.getVerticesData('position'),
        indices = mesh.getIndices();
      if (!raw || !indices) return [];
      const name = mesh.name.slice(car.root.name.length + 1),
        world = mesh.computeWorldMatrix(true),
        points: V[] = [];
      for (let i = 0; i < raw.length; i += 3) {
        const p = Vector3.TransformCoordinates(
          Vector3.FromArray(raw, i),
          world,
        );
        points.push([p.x, p.y + car.profile.rideHeight, p.z]);
      }
      return makePart(name, mesh.material?.name.slice(car.root.name.length + 1) ?? '',
        !!car.rearSpoiler && mesh.isDescendantOf(car.rearSpoiler), points, indices, used);
    });
}
function readSnapshot(snapshot: GeometrySnapshot, model: VehicleModelId): Part[] {
  const used = new Map<string, number>();
  const prefixes = [model, path.parse(snapshot.model).name];
  const normalise = (name: string) => {
    const prefix = prefixes.find((value) =>
      name.replaceAll('_', '-').startsWith(value.replaceAll('_', '-') + '-'));
    return (prefix ? name.slice(prefix.length + 1) : name).replace(/[._]?\d+$/, '');
  };
  return snapshot.parts.flatMap(({ name, material, wing, positions, indices }) => {
    if (positions.length % 3 || indices.length % 3 ||
      positions.some((value) => !Number.isFinite(value)) ||
      indices.some((value) => !Number.isSafeInteger(value) || value < 0 || value >= positions.length / 3))
      throw new Error('Некорректная поверхность: ' + name);
    const points: V[] = [];
    for (let i = 0; i < positions.length; i += 3)
      points.push([positions[i], positions[i + 1], positions[i + 2]]);
    return makePart(normalise(name), normalise(material), wing, points, indices, used);
  });
}
function isBody(part: Part) {
  if (part.wing) return false;
  return (
    /^(body-side|hood-and-deck|bumper|cabin-side|cabin-top|windscreen|rear-window|side-window|b-pillar|underbody|chassis-rail|cargo-frame|cargo-box|drop-tail|drop-side|bed-floor|rear-underrun|focus-body-side|focus-bonnet-and-belt|focus-bumper|focus-front-corner-transition|focus-window-frame|focus-side-window|focus-roof-and-windows.*|focus-roof-shoulder|focus-window-sill|focus-black-pillar|coupe-quarter-panels|coupe-decks|coupe-bumper|coupe-canopy.*|coupe-quarter-pillar|coupe-window-belt|coupe-window-frame|coupe-window-seal|coupe-side-window)$/.test(
      part.name,
    ) || /^(focus-(?:liftgate(?!-plate)|rear-quarter|rear-body)|coupe-(?:quarter-panels|decks|bumper)-skin|connected-canopy$)/.test(part.name)
  );
}
function isExternalOptics(part: Part) {
  return /^(headlight-lens|taillight|headlight-housing|taillight-housing|headlight-drl-housing|headlight-wrap|taillight-wrap|headlight-projector|headlight-drl|reflector|focus-headlight-surround|focus-headlight-cover|focus-tail-cover|focus-tail-rear-cover|focus-tail-wing-cover|focus-bumper-reflector|focus-bumper-reflector-housing|focus-fog-lamp|focus-fog-lamp-housing|coupe-tinted-tail-panel|coupe-taillight-housing-return|coupe-taillight-housing-end|coupe-bumper-lens-housing|coupe-bumper-lens-trim|coupe-pop-up-housing)$/.test(
    part.name,
  );
}
const rounded = (x: number) => Math.round(x * 1000000) / 1000000;
function evidence(distance: Distance) {
  return {
    distance_mm: rounded(Math.sqrt(distance.squared) * 1000),
    contact: distance.squared <= tolerance * tolerance,
    distance_is_upper_bound: distance.squared <= tolerance * tolerance,
    method: distance.method,
    witness_a_m: distance.a.map(rounded),
    witness_b_m: distance.b.map(rounded),
    parts: distance.parts,
  };
}
function contactGraph(label: string, parts: Part[], bodyTree: Node) {
  const adjacency = parts.map(() => new Set<number>());
  const attached = new Set<number>();
  const contacts: WingContact[] = [];
  const disconnected: ({ part: string } & Evidence)[] = [];
  parts.forEach((part, i) => {
    const distance = minimum(part.tree, bodyTree);
    if (distance.squared <= tolerance * tolerance) {
      attached.add(i);
      contacts.push({ from: part.id, to: 'body', ...evidence(distance) });
    }
  });
  for (let i = 0; i < parts.length; i++) {
    for (let j = i + 1; j < parts.length; j++) {
      if (
        boundsDistance(parts[i].bounds, parts[j].bounds) >
        tolerance * tolerance
      )
        continue;
      const distance = minimum(parts[i].tree, parts[j].tree);
      if (distance.squared <= tolerance * tolerance) {
        adjacency[i].add(j);
        adjacency[j].add(i);
        contacts.push({
          from: parts[i].id,
          to: parts[j].id,
          ...evidence(distance),
        });
      }
    }
  }
  const queue = [...attached],
    reachable = new Set(attached);
  while (queue.length) {
    const i = queue.pop()!;
    for (const j of adjacency[i]) {
      if (!reachable.has(j)) {
        reachable.add(j);
        queue.push(j);
      }
    }
  }
  parts.forEach((part, i) => {
    if (!reachable.has(i))
      disconnected.push({
        part: part.id,
        ...evidence(minimum(part.tree, bodyTree, false)),
      });
  });
  const check: Check = {
    label,
    status: parts.length
      ? disconnected.length
        ? 'detached'
        : 'contact'
      : 'missing',
    total_parts: parts.length,
    directly_attached_to_body: attached.size,
    reachable_from_body: reachable.size,
    disconnected,
  };
  return { check, contacts };
}
function sourceHashes() {
  const files: string[] = [];
  const walk = (folder: string) => {
    for (const entry of fs.readdirSync(folder, { withFileTypes: true })) {
      const file = path.join(folder, entry.name);
      if (entry.isDirectory()) walk(file);
      else if (file.endsWith('.ts') && !file.endsWith('.test.ts'))
        files.push(file);
    }
  };
  walk('game');
  return Object.fromEntries(
    files
      .sort()
      .map((file) => [
        file.replaceAll('\\', '/'),
        createHash('sha256').update(fs.readFileSync(file)).digest('hex'),
      ]),
  );
}
function selfTest() {
  const t = (points: [V, V, V]): Triangle => ({
    points,
    bounds: bounds(points),
    part: 'test',
  });
  const a = t([
    [0, 0, 0],
    [1, 0, 0],
    [0, 1, 0],
  ]);
  assert.equal(
    triangleDistance(
      a,
      t([
        [0.1, 0.1, -1],
        [0.1, 0.1, 1],
        [0.8, 0.1, 1],
      ]),
    ).squared,
    0,
  );
  assert.equal(
    triangleDistance(
      a,
      t([
        [0.1, 0.1, 0],
        [0.8, 0.1, 0],
        [0.1, 0.8, 0],
      ]),
    ).squared,
    0,
  );
  assert.ok(
    Math.abs(
      triangleDistance(
        a,
        t([
          [0, 0, 0.01],
          [1, 0, 0.01],
          [0, 1, 0.01],
        ]),
      ).squared - 0.0001,
    ) < 1e-12,
  );
  assert.ok(
    Math.abs(
      minimum(
        bvh([a]),
        bvh([
          t([
            [0, 0, 0.02],
            [1, 0, 0.02],
            [0, 1, 0.02],
          ]),
        ]),
        false,
      ).squared - 0.0004,
    ) < 1e-12,
  );
  const overlappingBounds = t([
    [0.8, 0.8, 0],
    [1, 0.8, 0],
    [0.8, 1, 0],
  ]);
  assert.equal(boundsDistance(a.bounds, overlappingBounds.bounds), 0);
  assert.ok(
    Math.abs(triangleDistance(a, overlappingBounds).squared - 0.18) < 1e-12,
  );
  const split = bvh(
    Array.from({ length: 17 }, (_, i) =>
      t([
        [i * 2, 0, 0],
        [i * 2 + 1, 0, 0],
        [i * 2, 1, 0],
      ]),
    ),
  );
  assert.ok(
    Math.abs(
      minimum(
        split,
        bvh([
          t([
            [32, 0, 0.02],
            [33, 0, 0.02],
            [32, 1, 0.02],
          ]),
        ]),
        false,
      ).squared - 0.0004,
    ) < 1e-12,
  );
  console.log(
    'Geometry self-check: 6 passed (including overlapping AABBs without triangle contact)',
  );
}
async function main() {
  selfTest();
  if (process.argv.includes('--self-test')) return;
  fs.mkdirSync(output, { recursive: true });
  const snapshotFile = process.argv.find((arg) => arg.startsWith('--snapshot='))?.slice(11);
  const snapshot: GeometrySnapshot | undefined = snapshotFile ? JSON.parse(fs.readFileSync(snapshotFile, 'utf8')) : undefined;
  const snapshotModel = process.argv.find((arg) => arg.startsWith('--model='))?.slice(8) as VehicleModelId | undefined;
  if (snapshot && (!snapshotModel || !(snapshotModel in VEHICLE_PROFILES)))
    throw new Error('Для --snapshot требуется известный --model');
  const currentHashes = () => snapshot && snapshotFile
    ? {
      geometry_snapshot: createHash('sha256').update(fs.readFileSync(snapshotFile)).digest('hex'),
      glb: createHash('sha256').update(fs.readFileSync(snapshot.model)).digest('hex'),
    }
    : sourceHashes();
  const before = currentHashes();
  if (snapshot && before.glb !== snapshot.sha256)
    throw new Error('GLB изменён после снятия геометрии: ' + snapshot.model);
  const engine = snapshot ? null : new NullEngine(),
    scene = engine ? new Scene(engine) : null,
    reports: ScenarioReport[] = [];
  let mandatoryFailures = 0,
    observedGaps = 0;
  const scenarios: Scenario[] = [];
  if (snapshot && snapshotModel) scenarios.push({model: snapshotModel, id: path.parse(snapshot.model).name, tuning: {}});
  for (const model of snapshot ? [] : Object.keys(VEHICLE_PROFILES) as VehicleModelId[]) {
    if (model === 'sport-coupe')
      for (const rearSpoiler of ['low', 'stock', 'sport'] as const)
        for (const headlights of ['raised', 'closed'] as const)
          scenarios.push({
            model,
            id: `${model}-${rearSpoiler}-${headlights}`,
            tuning: { rearSpoiler, headlights },
          });
    else if (model === 'urban-hatch')
      for (const rearSpoiler of ['stock', 'sport'] as const)
        scenarios.push({
          model,
          id: `${model}-${rearSpoiler}`,
          tuning: { rearSpoiler },
        });
    else scenarios.push({ model, id: model, tuning: {} });
  }
  try {
    for (const scenario of scenarios) {
      const start = Date.now(),
        profile = VEHICLE_PROFILES[scenario.model];
      const car = scene && createCar(
        scene,
        '#869baa',
        scenario.id,
        profile.kind,
        false,
        scenario.model,
        'standard',
        scenario.tuning,
        { mergeCoachwork: false },
      );
      const parts = snapshot ? readSnapshot(snapshot, scenario.model) : readParts(car!);
      const body = parts.filter(isBody);
      if (!body.length) throw new Error('Нет поверхности кузова для ' + scenario.id);
      const bodyTree = bvh(body.flatMap((p) => p.triangles));
      const triangleCount = snapshot?.triangles ?? car!.root.getChildMeshes()
        .reduce((sum, mesh) => sum + mesh.getTotalIndices() / 3, 0);
      const checks: Check[] = [],
        observations: Check[] = [];
      const check = (
        label: string,
        from: Part[],
        to: Part[] | Node,
        mandatory = true,
      ) => {
        let result: Check;
        if (!from.length || (Array.isArray(to) && !to.length))
          result = {
            label,
            status: 'missing',
            from: from.map((p) => p.id),
            to: Array.isArray(to) ? to.map((p) => p.id) : 'body',
          };
        else {
          const distance = minimum(
            bvh(from.flatMap((p) => p.triangles)),
            Array.isArray(to) ? bvh(to.flatMap((p) => p.triangles)) : to,
          );
          result = {
            label,
            status:
              distance.squared <= tolerance * tolerance
                ? 'contact'
                : 'detached',
            ...evidence(distance),
            from: from.map((p) => p.id),
            to: Array.isArray(to) ? to.map((p) => p.id) : 'body',
          };
        }
        (mandatory ? checks : observations).push(result);
        if (mandatory && result.status !== 'contact') mandatoryFailures++;
        if (!mandatory && result.status === 'detached') observedGaps++;
        return result;
      };
      for (const side of [-1, 1]) {
        const same = (regex: RegExp) =>
          parts.filter((p) => p.side === side && regex.test(p.name));
        const heads = same(/^(focus-)?mirror$/),
          stalks = same(/(?:^|-)mirror-stalk$/),
          bases = same(/(?:^|-)mirror-base$/);
        check(`mirror-${side}-head-to-stalk`, heads, stalks);
        check(`mirror-${side}-stalk-to-base`, stalks, bases);
        check(`mirror-${side}-base-to-body`, bases, bodyTree);
      }
      const wing = parts.filter((p) => p.wing);
      let wingContacts: WingContact[] = [];
      if (wing.length || snapshot && ['urban-hatch', 'sport-coupe'].includes(scenario.model)) {
        const graph = contactGraph('spoiler-contact-graph', wing, bodyTree);
        wingContacts = graph.contacts;
        if (graph.check.status !== 'contact') mandatoryFailures++;
        checks.push(graph.check);
      }
      for (const holder of parts.filter((p) =>
        /(?:number-plate-recess|coupe-plate-recess|coupe-front-plate-recess)$/.test(
          p.name,
        ),
      ))
        check('plate-holder-to-body:' + holder.id, [holder], bodyTree);
      for (const plate of parts.filter((p) =>
        /^(blank-number-plate|coupe-plate)$/.test(p.name),
      ))
        check(
          'plate-to-holder:' + plate.id,
          [plate],
          parts.filter((p) =>
            /(?:number-plate-recess|coupe-plate-recess)$/.test(p.name),
          ),
        );
      if (snapshot) {
        for (const plate of parts.filter((p) => p.name === 'focus-liftgate-plate'))
          check('plate-to-body:' + plate.id, [plate], bodyTree);
        for (const side of ['front', 'rear']) {
          const mounts = parts.filter((p) => p.name === `plate-${side}-panel`);
          if (!mounts.length) continue;
          const holders = parts.filter((p) => p.name === `intake-${side}-panel`);
          const graph = contactGraph(`plate-${side}-to-body`, [...mounts, ...holders], bodyTree);
          checks.push(graph.check);
          if (graph.check.status !== 'contact') mandatoryFailures++;
        }
      }
      for (const part of parts.filter((p) =>
        /^(bumper|focus-bumper|focus-front-corner-transition|coupe-bumper|sill|focus-rocker-trim|lower-cladding)$/.test(
          p.name,
        ),
      )) {
        const other = body.filter((p) => p.id !== part.id);
        check(
          'skin-seam:' + part.id,
          [part],
          bvh(other.flatMap((p) => p.triangles)),
          part.name === 'focus-front-corner-transition',
        );
      }
      for (const part of parts.filter((p) =>
        /(?:headlight-surround|tail-rear-cover|pop-up-housing|bumper-lens-trim|tinted-tail-panel|headlamp-surround|headlight-lens|taillight|headlight-wrap|taillight-wrap)$/.test(
          p.name,
        ),
      ))
        check('optics-frame-to-body:' + part.id, [part], bodyTree, false);
      const optics = parts.filter(
        (p) =>
          !isBody(p) &&
          /(?:headlight|headlamp|taillight|tail-|projector|reflector|bumper-lens|bumper-light|fog-lamp|pop-up|tinted-tail|brake-light)/.test(
            p.name,
          ),
      );
      const opticsGraph = contactGraph(
        'optics-contact-graph',
        optics,
        bodyTree,
      );
      observations.push(opticsGraph.check);
      if (opticsGraph.check.status === 'detached') observedGaps++;
      const externalOptics = optics.filter((part) =>
        isExternalOptics(part) || (snapshot && /^(coupe-projector-lens|headlight-front-panel|taillight-rear-panel|(?:headlight|taillight)-wrap-[LR])$/.test(part.name)),
      );
      const detachedExternal = (opticsGraph.check.disconnected ?? []).filter(
        (detached) => externalOptics.some((p) => p.id === detached.part),
      );
      checks.push({
        label: 'external-optics-contact-graph',
        status: externalOptics.length
          ? detachedExternal.length
            ? 'detached'
            : 'contact'
          : 'missing',
        total_parts: externalOptics.length,
        reachable_from_body: externalOptics.length - detachedExternal.length,
        disconnected: detachedExternal,
      });
      if (!externalOptics.length || detachedExternal.length)
        mandatoryFailures++;
      reports.push({
        ...scenario,
        triangle_count: parts.reduce((s, p) => s + p.triangles.length, 0),
        raw_triangle_count: triangleCount,
        within_triangle_budget: triangleCount < 14000,
        body_parts: body.map((p) => p.id),
        mesh_parts: parts.map((p) => ({
          id: p.id,
          material: p.material,
          triangles: p.triangles.length,
          bounds_m: p.bounds,
        })),
        checks,
        observations,
        wing_contacts: wingContacts,
        optics_contacts: opticsGraph.contacts,
        duration_ms: Date.now() - start,
      });
      console.log(
        scenario.id,
        checks.filter((c) => c.status !== 'contact').map((c) => c.label),
        `observations:${observations.filter((c) => c.status === 'detached').length}`,
      );
      car?.dispose();
    }
  } finally {
    scene?.dispose();
    engine?.dispose();
  }
  const after = currentHashes(),
    changed = JSON.stringify(before) !== JSON.stringify(after);
  const bundle = path.resolve(process.argv[1]);
  const report = {
    ...(snapshot && { glb: { path: snapshot.model, sha256: snapshot.sha256 } }),
    generated_at: new Date().toISOString(),
    tolerance_mm: tolerance * 1000,
    units: 'metres; X lateral, Y above ground, Z forward',
    scenario_count: scenarios.length,
    mandatory_failures: mandatoryFailures,
    observations_with_gap: observedGaps,
    source_changed_during_run: changed,
    bundle: {
      path: bundle,
      sha256: createHash('sha256')
        .update(fs.readFileSync(bundle))
        .digest('hex'),
    },
    source_hashes_before: before,
    source_hashes_after: after,
    scenarios: reports,
    limitations: [
      'Surface contacts and intersections establish geometric paths between named meshes; they do not prove watertight solids, connectivity within each mesh, sufficient attachment area, smooth normals, or correct appearance.',
      'For accepted contacts the recorded distance is an upper bound <= tolerance; for detached pairs it is the complete BVH surface minimum.',
      'Only the named structural checks are mandatory; layered optics/cladding observations need visual judgement.',
      'Source hashes describe the files on disk at runtime; the frozen bundle hash identifies the exact geometry-building code used.',
    ],
  };
  fs.writeFileSync(
    path.join(output, 'connections.json'),
    JSON.stringify(report, null, 2),
  );
  const lines = [
    '# Проверка соединений кузовных деталей',
    '',
    `Сценариев: ${scenarios.length}; допуск: ${tolerance * 1000} мм; обязательных проблем: ${mandatoryFailures}; наблюдений с зазором: ${observedGaps}.`,
    `Исходники изменились во время проверки: ${changed ? 'да — использовать frozen bundle для воспроизведения' : 'нет'}.`,
    '',
    '| Сценарий | Проверка | Статус | Зазор, мм |',
    '|---|---|---|---:|',
  ];
  for (const s of reports)
    for (const c of [...s.checks, ...s.observations])
      if (c.status !== 'contact')
        lines.push(
          `| ${s.id} | ${c.label} | ${c.status} | ${c.distance_mm ?? (c.disconnected?.map((d) => `${d.part}: ${d.distance_mm}`).join('; ') || '—')} |`,
        );
  lines.push(
    '',
    'Полные свидетели контактов, пути, хеши и ограничения находятся в connections.json. Успешный контакт не заменяет просмотр рендера.',
  );
  fs.writeFileSync(
    path.join(output, 'connections.md'),
    lines.join('\n'),
    'utf8',
  );
  console.log(
    JSON.stringify({
      scenarios: scenarios.length,
      mandatoryFailures,
      observedGaps,
      sourceChanged: changed,
      report: path.join(output, 'connections.json'),
    }),
  );
  if (mandatoryFailures || changed) process.exitCode = 1;
}
if (path.resolve(process.argv[1] ?? '') === fileURLToPath(import.meta.url))
  main().catch((error) => {
    console.error(error);
    process.exitCode = 2;
  });
