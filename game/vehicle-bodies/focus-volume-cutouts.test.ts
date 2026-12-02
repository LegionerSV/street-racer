import { Vector3 } from '@babylonjs/core';
import { expect, it } from 'vitest';
import {
  subtractConvexVolumes,
  type SurfaceVertex,
} from './focus-volume-cutouts';

const vertex = (x: number, y: number, z = 0): SurfaceVertex => ({
  point: [x, y, z],
  normal: Vector3.Forward(),
});
const area = (pieces: SurfaceVertex[][]) =>
  pieces.reduce(
    (sum, piece) =>
      sum +
      piece
        .slice(1, -1)
        .reduce(
          (a, p, i) =>
            a +
            Vector3.Cross(
              Vector3.FromArray(p.point).subtract(
                Vector3.FromArray(piece[0].point),
              ),
              Vector3.FromArray(piece[i + 2].point).subtract(
                Vector3.FromArray(piece[0].point),
              ),
            ).length() /
              2,
          0,
        ),
    0,
  );

it.each([
  ['нет объёмов', [], 0.5],
  [
    'снаружи',
    [
      [
        [1, 0, 0, -2],
        [-1, 0, 0, 1],
      ],
    ],
    0.5,
  ],
  [
    'полностью внутри',
    [
      [
        [1, 0, 0, -2],
        [-1, 0, 0, -1],
      ],
    ],
    0,
  ],
  ['частично', [[[-1, 0, 0, 0.5]]], 0.375],
] as [string, number[][][], number][])(
  'трёхмерная апертура: %s',
  (_name, volumes, expected) => {
    // Arrange
    const triangle = [vertex(0, 0), vertex(1, 0), vertex(0, 1)];
    // Act
    const pieces = subtractConvexVolumes(triangle, volumes);
    // Assert
    expect(area(pieces)).toBeCloseTo(expected, 8);
    expect(
      pieces
        .flat()
        .every(
          (v) =>
            v.point.every(Number.isFinite) &&
            Math.abs(v.normal.length() - 1) < 1e-8,
        ),
    ).toBe(true);
  },
);

it('одна трёхмерная граница сохраняет общий шов соседних панелей', () => {
  // Arrange
  const first = [vertex(0, 0), vertex(1, 0), vertex(0, 1)];
  const second = [vertex(0, 0, 0), vertex(1, 0, 0), vertex(0, 0, 1)];
  const cut = [[[-1, 0, 0, 0.5]]];
  // Act
  const edges = [first, second].map((panel) =>
    subtractConvexVolumes(panel, cut)
      .flat()
      .filter(
        (v) =>
          Math.abs(v.point[0] - 0.5) < 1e-8 &&
          Math.abs(v.point[1]) + Math.abs(v.point[2]) < 1e-8,
      ),
  );
  // Assert
  expect(edges.every((edge) => edge.length > 0)).toBe(true);
  expect(edges[0][0].point).toEqual(edges[1][0].point);
});
