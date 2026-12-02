import { VertexBuffer, type Mesh } from '@babylonjs/core';
import type { Coachwork } from '../vehicle-coachwork';

export function rx7DeckHeight(mesh: Mesh) {
  const positions = mesh.getVerticesData(VertexBuffer.PositionKind)!;
  const indices = mesh.getIndices()!;
  const triangles = Array.from({ length: indices.length / 3 }, (_, i) => {
    const points = [0, 1, 2].map((j) => {
      const index = indices[3 * i + j] * 3;
      return [positions[index], positions[index + 1], positions[index + 2]];
    });
    return {
      points,
      minX: Math.min(...points.map((p) => p[0])),
      maxX: Math.max(...points.map((p) => p[0])),
      minZ: Math.min(...points.map((p) => p[2])),
      maxZ: Math.max(...points.map((p) => p[2])),
    };
  });
  return (x: number, z: number, fallback: number) => {
    let height = -Infinity;
    for (const triangle of triangles) {
      if (
        x < triangle.minX - 0.00001 ||
        x > triangle.maxX + 0.00001 ||
        z < triangle.minZ - 0.00001 ||
        z > triangle.maxZ + 0.00001
      )
        continue;
      const [a, b, c] = triangle.points;
      const denominator =
        (b[2] - c[2]) * (a[0] - c[0]) + (c[0] - b[0]) * (a[2] - c[2]);
      if (Math.abs(denominator) < 0.000000001) continue;
      const u =
        ((b[2] - c[2]) * (x - c[0]) + (c[0] - b[0]) * (z - c[2])) / denominator;
      const v =
        ((c[2] - a[2]) * (x - c[0]) + (a[0] - c[0]) * (z - c[2])) / denominator;
      const w = 1 - u - v;
      if (Math.min(u, v, w) >= -0.00001)
        height = Math.max(height, u * a[1] + v * b[1] + w * c[1]);
    }
    return Number.isFinite(height) ? height : fallback;
  };
}

export function rx7DeckStrip(
  b: Coachwork,
  deck: Mesh,
  name: string,
  columns: number,
  rows: number,
  point: (u: number, v: number) => number[],
  lift: number,
) {
  const raw = deck.getVerticesData(VertexBuffer.PositionKind)!;
  const source = deck.getIndices()!;
  const positions: number[] = [],
    indices: number[] = [];
  const cross = (a: number[], c: number[], d: number[]) =>
    (c[0] - a[0]) * (d[2] - a[2]) - (c[2] - a[2]) * (d[0] - a[0]);
  for (let row = 0; row < rows; row++)
    for (let column = 0; column < columns; column++) {
      const corners = [
        [column, row],
        [column + 1, row],
        [column + 1, row + 1],
        [column, row + 1],
      ].map(([u, v]) => point(u / columns, v / rows));
      const minX = Math.min(...corners.map((p) => p[0])),
        maxX = Math.max(...corners.map((p) => p[0]));
      const minZ = Math.min(...corners.map((p) => p[2])),
        maxZ = Math.max(...corners.map((p) => p[2]));
      for (let k = 0; k < source.length; k += 3) {
        const triangle = [0, 1, 2].map((j) =>
          Array.from(raw.slice(3 * source[k + j], 3 * source[k + j] + 3)),
        );
        if (
          Math.max(...triangle.map((p) => p[0])) < minX ||
          Math.min(...triangle.map((p) => p[0])) > maxX ||
          Math.max(...triangle.map((p) => p[2])) < minZ ||
          Math.min(...triangle.map((p) => p[2])) > maxZ
        )
          continue;
        const orientation = Math.sign(
          cross(...(triangle as [number[], number[], number[]])),
        );
        if (!orientation) continue;
        let polygon = corners;
        for (let edge = 0; edge < 3 && polygon.length; edge++) {
          const a = triangle[edge],
            c = triangle[(edge + 1) % 3],
            input = polygon;
          polygon = [];
          for (let j = 0; j < input.length; j++) {
            const current = input[j],
              previous = input[(j + input.length - 1) % input.length];
            const d = orientation * cross(a, c, current),
              previousD = orientation * cross(a, c, previous);
            if (d >= -1e-10 !== previousD >= -1e-10) {
              const t = previousD / (previousD - d);
              polygon.push(
                previous.map(
                  (value, axis) => value + t * (current[axis] - value),
                ),
              );
            }
            if (d >= -1e-10) polygon.push(current);
          }
        }
        if (polygon.length < 3) continue;
        const [a, c, d] = triangle,
          denominator = cross(a, c, d);
        const start = positions.length / 3;
        for (const p of polygon) {
          const u = cross(p, c, d) / denominator,
            v = cross(a, p, d) / denominator;
          positions.push(
            p[0],
            u * a[1] + v * c[1] + (1 - u - v) * d[1] + lift,
            p[2],
          );
        }
        for (let j = 1; j < polygon.length - 1; j++) {
          if (Math.abs(cross(polygon[0], polygon[j], polygon[j + 1])) < 1e-12)
            continue;
          indices.push(
            ...(cross(polygon[0], polygon[j], polygon[j + 1]) > 0
              ? [start, start + j, start + j + 1]
              : [start, start + j + 1, start + j]),
          );
        }
      }
    }
  return b.surface(name, positions, indices, b.dark);
}
