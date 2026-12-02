import { Vector3, VertexData } from '@babylonjs/core';
import earcut from 'earcut';
import type { Coachwork } from './vehicle-coachwork';

export type PanelPoint = [number, number];
type PanelCutout = {
  outline: PanelPoint[];
  boundary: number[][];
  returnToRim: boolean;
  pieces: PanelPoint[][];
  returnMaterial?: Coachwork['paint'];
  returnName?: string;
  returnRows?: number;
  returnDoubleSided?: boolean;
  returnPoint?: (
    outer: number[],
    normal: Vector3,
    inner: number[],
    across: number,
  ) => number[];
};
export type PanelBoundary = {
  hole: PanelCutout;
  edge: number;
  ends: {
    fraction: number;
    uv: PanelPoint;
    position: number[];
    normal: Vector3;
  }[];
};

export function panelCutout(
  points: number[][],
  project: (point: number[]) => PanelPoint,
  returnToRim = false,
  preserveContour = false,
): PanelCutout {
  const projected = points
    .map((point) => ({ uv: project(point), point }))
    .filter(
      (sample, index, list) =>
        list.findIndex(
          (other) =>
            Math.hypot(sample.uv[0] - other.uv[0], sample.uv[1] - other.uv[1]) <
            1e-9,
        ) === index,
    );
  const positions = new Map(projected.map(({ uv, point }) => [uv, point]));
  const outline = preserveContour
    ? projected.map(({ uv }) => uv)
    : convexContour(projected.map(({ uv }) => uv));
  const boundary = outline.map((uv) => positions.get(uv)!);
  const triangles = earcut(outline.flat());
  const pieces = Array.from({ length: triangles.length / 3 }, (_, i) =>
    triangles.slice(i * 3, i * 3 + 3).map((index) => outline[index]),
  );
  let merged = true;
  while (merged) {
    merged = false;
    outer: for (let i = 0; i < pieces.length; i++)
      for (let j = i + 1; j < pieces.length; j++) {
        if (pieces[i].filter((point) => pieces[j].includes(point)).length !== 2)
          continue;
        const hull = convexContour([...new Set([...pieces[i], ...pieces[j]])]);
        if (
          Math.abs(
            Math.abs(polygonArea(hull)) -
              Math.abs(polygonArea(pieces[i])) -
              Math.abs(polygonArea(pieces[j])),
          ) > 1e-10
        )
          continue;
        pieces[i] = hull;
        pieces.splice(j, 1);
        merged = true;
        break outer;
      }
  }
  return { outline, boundary, returnToRim, pieces };
}
export const polygonArea = (points: PanelPoint[]) =>
  points.reduce((sum, p, i) => {
    const q = points[(i + 1) % points.length];
    return sum + p[0] * q[1] - p[1] * q[0];
  }, 0) / 2;

export function mergeConvexPieces(input: PanelPoint[][]) {
  const pieces = input.slice();
  let merged = true;
  while (merged) {
    merged = false;
    outer: for (let i = 0; i < pieces.length; i++)
      for (let j = i + 1; j < pieces.length; j++) {
        const byPosition = new Map(
          [...pieces[i], ...pieces[j]].map((point) => [
            point.map((v) => v.toFixed(10)).join('/'),
            point,
          ]),
        );
        const hull = convexContour([...byPosition.values()]);
        if (
          Math.abs(
            Math.abs(polygonArea(hull)) -
              Math.abs(polygonArea(pieces[i])) -
              Math.abs(polygonArea(pieces[j])),
          ) > 1e-10
        )
          continue;
        pieces[i] = hull;
        pieces.splice(j, 1);
        merged = true;
        break outer;
      }
  }
  return pieces;
}

export function convexContour(points: PanelPoint[]) {
  const sorted = [...points].sort((a, b) => a[0] - b[0] || a[1] - b[1]);
  const turn = (a: PanelPoint, b: PanelPoint, c: PanelPoint) =>
    (b[0] - a[0]) * (c[1] - a[1]) - (b[1] - a[1]) * (c[0] - a[0]);
  const half = (values: PanelPoint[]) => {
    const output: PanelPoint[] = [];
    for (const p of values) {
      while (output.length > 1 && turn(output.at(-2)!, output.at(-1)!, p) <= 0)
        output.pop();
      output.push(p);
    }
    return output.slice(0, -1);
  };
  return [...half(sorted), ...half(sorted.reverse())];
}

export function subtractConvexCutout(
  polygon: PanelPoint[],
  hole: PanelPoint[],
) {
  const orientation = Math.sign(polygonArea(hole));
  if (hole.length < 3 || orientation === 0) return [polygon];
  for (let i = 0; i < hole.length; i++) {
    const a = hole[i],
      c = hole[(i + 1) % hole.length];
    if (
      polygon.every(
        (p) =>
          orientation *
            ((c[0] - a[0]) * (p[1] - a[1]) - (c[1] - a[1]) * (p[0] - a[0])) <=
          0,
      )
    )
      return [polygon];
  }
  const clip = (
    input: PanelPoint[],
    a: PanelPoint,
    b: PanelPoint,
    inside: boolean,
  ) => {
    const distance = (p: PanelPoint) =>
      orientation *
      ((b[0] - a[0]) * (p[1] - a[1]) - (b[1] - a[1]) * (p[0] - a[0]));
    const output: PanelPoint[] = [];
    for (let i = 0; i < input.length; i++) {
      const p = input[i],
        q = input[(i + 1) % input.length];
      const dp = distance(p),
        dq = distance(q);
      const pIn = inside ? dp >= 0 : dp <= 0;
      const qIn = inside ? dq >= 0 : dq <= 0;
      if (pIn) output.push(p);
      if (pIn !== qIn) {
        const t = dp / (dp - dq);
        output.push([p[0] + t * (q[0] - p[0]), p[1] + t * (q[1] - p[1])]);
      }
    }
    return output;
  };
  const outside: PanelPoint[][] = [];
  let remaining = polygon;
  for (let i = 0; i < hole.length && remaining.length > 2; i++) {
    const a = hole[i],
      b = hole[(i + 1) % hole.length];
    const piece = clip(remaining, a, b, false);
    if (piece.length > 2 && Math.abs(polygonArea(piece)) > 1e-12)
      outside.push(piece);
    remaining = clip(remaining, a, b, true);
  }
  return outside;
}

export function panelWithCutouts(
  b: Coachwork,
  name: string,
  columns: number,
  rows: number,
  point: (u: number, v: number) => number[],
  holes: PanelCutout[],
  material: Coachwork['paint'],
  normal: Vector3,
  normalAt?: (u: number, v: number) => Vector3,
  gridPoint = (u: number, v: number): PanelPoint => [u, v],
) {
  const positions: number[] = [],
    indices: number[] = [];
  const normals: Vector3[] = [];
  const vertices = new Map<string, number>();
  const returns = new Map<
    string,
    {
      a: PanelPoint;
      c: PanelPoint;
      innerA: number[];
      innerC: number[];
      hole: PanelCutout;
      edge: number;
      ta: number;
      tc: number;
    }
  >();
  const findReturn = (a: PanelPoint, c: PanelPoint) => {
    for (const hole of holes)
      for (let i = 0; i < hole.outline.length; i++) {
        const start = hole.outline[i],
          end = hole.outline[(i + 1) % hole.outline.length];
        const dx = end[0] - start[0],
          dy = end[1] - start[1],
          length = dx * dx + dy * dy;
        if (length < 1e-16) continue;
        const parameter = (point: PanelPoint) =>
          ((point[0] - start[0]) * dx + (point[1] - start[1]) * dy) / length;
        const ta = parameter(a),
          tc = parameter(c);
        const distance = (p: PanelPoint, t: number) =>
          Math.hypot(p[0] - start[0] - t * dx, p[1] - start[1] - t * dy);
        if (distance(a, ta) > 1e-7 || distance(c, tc) > 1e-7) continue;
        const low = Math.max(0, Math.min(ta, tc)),
          high = Math.min(1, Math.max(ta, tc));
        if (high - low < 1e-10) continue;
        const fractionA = ta < tc ? low : high,
          fractionC = ta < tc ? high : low;
        const interpolate = (t: number): PanelPoint => [
          start[0] + t * dx,
          start[1] + t * dy,
        ];
        const segmentA = interpolate(fractionA),
          segmentC = interpolate(fractionC);
        const inner = (t: number) =>
          hole.boundary[i].map(
            (v, j) =>
              v + t * (hole.boundary[(i + 1) % hole.boundary.length][j] - v),
          );
        returns.set(
          [segmentA, segmentC]
            .map((p) => p.map((v) => v.toFixed(8)).join('/'))
            .sort()
            .join(':'),
          {
            a: segmentA,
            c: segmentC,
            innerA: inner(fractionA),
            innerC: inner(fractionC),
            hole,
            edge: i,
            ta: fractionA,
            tc: fractionC,
          },
        );
      }
  };
  const fieldNormal = (p: PanelPoint) => {
    const step = 0.0001;
    const across = Vector3.FromArray(point(p[0] + step, p[1])).subtract(
      Vector3.FromArray(point(p[0] - step, p[1])),
    );
    const up = Vector3.FromArray(point(p[0], p[1] + step)).subtract(
      Vector3.FromArray(point(p[0], p[1] - step)),
    );
    const n = Vector3.Cross(across, up);
    if (n.lengthSquared() < 1e-16) return normal;
    if (Vector3.Dot(n, normal) < 0) n.scaleInPlace(-1);
    return n.normalize();
  };
  const vertex = (p: PanelPoint) => {
    const key = p.map((v) => v.toFixed(8)).join('/');
    const old = vertices.get(key);
    if (old !== undefined) return old;
    const index = positions.length / 3;
    vertices.set(key, index);
    positions.push(...point(...p));
    normals.push(normalAt ? normalAt(...p) : fieldNormal(p));
    return index;
  };
  for (let y = 0; y < rows; y++)
    for (let x = 0; x < columns; x++) {
      const a = gridPoint(x / columns, y / rows);
      const b = gridPoint((x + 1) / columns, y / rows);
      const c = gridPoint((x + 1) / columns, (y + 1) / rows);
      const d = gridPoint(x / columns, (y + 1) / rows);
      const triangles: PanelPoint[][] = [
        [a, b, c],
        [a, c, d],
      ];
      for (const triangle of triangles) {
        let pieces = [triangle];
        for (const hole of holes)
          for (const cut of hole.pieces)
            pieces = pieces.flatMap((polygon) =>
              subtractConvexCutout(polygon, cut),
            );
        pieces = mergeConvexPieces(pieces);
        for (const piece of pieces) {
          for (let i = 0; i < piece.length; i++)
            findReturn(piece[i], piece[(i + 1) % piece.length]);
          for (let i = 1; i < piece.length - 1; i++) {
            const face = [
              vertex(piece[0]),
              vertex(piece[i]),
              vertex(piece[i + 1]),
            ];
            const [p, q, r] = face.map((index) =>
              Vector3.FromArray(positions, index * 3),
            );
            const cross = Vector3.Cross(q.subtract(p), r.subtract(p));
            if (cross.lengthSquared() < 1e-16) continue;
            if (Vector3.Dot(cross, normal) > 0) face.reverse();
            indices.push(...face);
          }
        }
      }
    }
  const mesh = b.surface(name, positions, indices, material);
  mesh.setVerticesData(
    'normal',
    normals.flatMap((n) => n!.asArray()),
  );
  mesh.metadata = {
    ...mesh.metadata,
    apertureBoundary: Array.from(
      returns.values(),
      ({ a, c, hole, edge, ta, tc }): PanelBoundary => ({
        hole,
        edge,
        ends: [
          [a, ta],
          [c, tc],
        ].map(([uv, fraction]) => ({
          fraction: fraction as number,
          uv: uv as PanelPoint,
          position: point(...(uv as PanelPoint)),
          normal: normalAt
            ? normalAt(...(uv as PanelPoint))
            : fieldNormal(uv as PanelPoint),
        })),
      }),
    ),
  };
  for (const returnHole of holes) {
    if (!returnHole.returnToRim) continue;
    const returnPositions: number[] = [],
      returnIndices: number[] = [];
    const byPosition = new Map<string, number>(),
      edgeNormals = new Map<number, Vector3>();
    const rows = returnHole.returnRows ?? 1;
    const returnVertex = (uv: PanelPoint, inner: number[], across: number) => {
      const outer = point(...uv),
        n = normalAt ? normalAt(...uv) : fieldNormal(uv);
      const position = returnHole.returnPoint
        ? returnHole.returnPoint(outer, n, inner, across)
        : outer.map((v, i) => v + across * (inner[i] - v));
      const key = position.map((v) => v.toFixed(8)).join('/');
      const previous = byPosition.get(key);
      if (previous !== undefined) return previous;
      const index = returnPositions.length / 3;
      byPosition.set(key, index);
      returnPositions.push(...position);
      if (across === 0) edgeNormals.set(index, n);
      return index;
    };
    for (const { a, c, innerA, innerC, hole } of returns.values()) {
      if (hole !== returnHole) continue;
      for (let row = 0; row < rows; row++) {
        const v = row / rows,
          next = (row + 1) / rows;
        const corners = [
          returnVertex(a, innerA, v),
          returnVertex(c, innerC, v),
          returnVertex(c, innerC, next),
          returnVertex(a, innerA, next),
        ];
        for (const triangle of [
          [corners[0], corners[1], corners[2]],
          [corners[0], corners[2], corners[3]],
        ]) {
          const [a, c, d] = triangle.map((i) =>
            Vector3.FromArray(returnPositions, i * 3),
          );
          const cross = Vector3.Cross(c.subtract(a), d.subtract(a));
          if (cross.lengthSquared() < 1e-20) continue;
          if (Vector3.Dot(cross, normal) > 0) triangle.reverse();
          returnIndices.push(...triangle);
        }
      }
    }
    if (!returnIndices.length) continue;
    const count = returnPositions.length / 3;
    if (returnHole.returnDoubleSided) {
      returnPositions.push(...returnPositions);
      returnIndices.push(
        ...returnIndices
          .slice()
          .flatMap((_, i, values) =>
            i % 3 === 0
              ? [
                  values[i + 2] + count,
                  values[i + 1] + count,
                  values[i] + count,
                ]
              : [],
          ),
      );
    }
    const returnNormals: number[] = [];
    VertexData.ComputeNormals(returnPositions, returnIndices, returnNormals);
    for (const [index, n] of edgeNormals) {
      returnNormals.splice(index * 3, 3, ...n.asArray());
      if (returnHole.returnDoubleSided)
        returnNormals.splice((index + count) * 3, 3, ...n.scale(-1).asArray());
    }
    b.surface(
      returnHole.returnName ?? name + '-aperture-return',
      returnPositions,
      returnIndices,
      returnHole.returnMaterial ?? material,
    ).setVerticesData('normal', returnNormals);
  }
  return mesh;
}
