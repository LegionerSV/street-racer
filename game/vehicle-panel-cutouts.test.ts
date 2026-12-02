import { expect, it } from 'vitest';
import { Vector3 } from '@babylonjs/core';
import type { Coachwork } from './vehicle-coachwork';
import {
  panelCutout,
  panelWithCutouts,
  mergeConvexPieces,
  polygonArea,
  subtractConvexCutout,
  type PanelPoint,
} from './vehicle-panel-cutouts';

it('вырез не смещает исходную поверхность к чужой проекции контура', () => {
  // Arrange
  let positions: number[] = [],
    normals: number[] = [];
  const builder = {
    paint: {},
    surface: (_name: string, values: number[]) => {
      positions = values;
      return {
        setVerticesData: (_kind: string, values: number[]) => {
          normals = values;
        },
      };
    },
  } as unknown as Coachwork;
  const hole = panelCutout(
    [
      [0.4, 0.1, 0.4],
      [0.6, 0.1, 0.4],
      [0.6, 0.1, 0.6],
      [0.4, 0.1, 0.6],
    ],
    ([x, , z]) => [x, z],
  );
  // Act
  panelWithCutouts(
    builder,
    'panel',
    8,
    8,
    (u, v) => [u, 0, v],
    [hole],
    builder.paint,
    Vector3.Up(),
  );
  // Assert
  expect(
    positions
      .filter((_, index) => index % 3 === 1)
      .every((y) => Math.abs(y) < 1e-10),
  ).toBe(true);
  expect(
    normals
      .filter((_, index) => index % 3 === 1)
      .every((y) => Math.abs(y - 1) < 1e-10),
  ).toBe(true);
});

it('невыпуклый вырез сохраняет вогнутую часть панели', () => {
  // Arrange
  const boundary: PanelPoint[] = [
    [0.25, 0.25],
    [0.75, 0.25],
    [0.75, 0.5],
    [0.5, 0.5],
    [0.5, 0.75],
    [0.25, 0.75],
  ];
  const hole = panelCutout(
    boundary.map(([x, z]) => [x, 0, z]),
    ([x, , z]) => [x, z],
    false,
    true,
  );
  // Act
  let pieces: PanelPoint[][] = [
    [
      [0, 0],
      [1, 0],
      [1, 1],
      [0, 1],
    ],
  ];
  for (const cut of hole.pieces)
    pieces = pieces.flatMap((piece) => subtractConvexCutout(piece, cut));
  // Assert
  expect(
    pieces.reduce((sum, piece) => sum + Math.abs(polygonArea(piece)), 0),
  ).toBeCloseTo(0.8125, 8);
  expect(hole.outline).toHaveLength(6);
  expect(hole.pieces).toHaveLength(2);
});

it('склейка убирает только внутренние разбиения выпуклого объединения', () => {
  // Arrange
  const first: PanelPoint[] = [
    [0, 0],
    [1, 0],
    [1, 1],
  ];
  const second: PanelPoint[] = [
    [0, 0],
    [1, 1],
    [0, 1],
  ];
  const detached: PanelPoint[] = [
    [2, 0],
    [3, 0],
    [3, 1],
  ];
  // Act
  const joined = mergeConvexPieces([first, second, detached]);
  // Assert
  expect(joined).toHaveLength(2);
  expect(
    joined.reduce((sum, p) => sum + Math.abs(polygonArea(p)), 0),
  ).toBeCloseTo(1.5, 8);
  expect(
    mergeConvexPieces([
      [
        [0, 0],
        [1, 0],
        [1, 0.5],
        [0, 0.5],
      ],
      [
        [0, 0.5],
        [0.5, 0.5],
        [0.5, 1],
        [0, 1],
      ],
    ]),
  ).toHaveLength(2);
});

it('возвратная стенка соединяет неизменный край выреза с рамкой', () => {
  // Arrange
  const surfaces: { name: string; positions: number[] }[] = [];
  const builder = {
    paint: {},
    surface: (name: string, positions: number[]) => {
      surfaces.push({ name, positions });
      return { setVerticesData: () => {} };
    },
  } as unknown as Coachwork;
  const hole = panelCutout(
    [
      [0.4, 0.1, 0.4],
      [0.6, 0.1, 0.4],
      [0.6, 0.1, 0.6],
      [0.4, 0.1, 0.6],
    ],
    ([x, , z]) => [x, z],
    true,
  );
  // Act
  panelWithCutouts(
    builder,
    'panel',
    8,
    8,
    (u, v) => [u, 0, v],
    [hole],
    builder.paint,
    Vector3.Up(),
  );
  // Assert
  expect(surfaces).toHaveLength(2);
  const heights = surfaces[1].positions.filter((_, i) => i % 3 === 1);
  expect(heights.some((y) => Math.abs(y) < 1e-10)).toBe(true);
  expect(heights.some((y) => Math.abs(y - 0.1) < 1e-10)).toBe(true);
});

it('возвратная стенка закрывает кромку с несколькими коллинеарными отрезками', () => {
  // Arrange
  let returnArea = 0;
  const builder = {
    paint: {},
    surface: (name: string, positions: number[], indices: number[]) => {
      if (name.endsWith('aperture-return'))
        for (let i = 0; i < indices.length; i += 3) {
          const [a, c, d] = indices
            .slice(i, i + 3)
            .map((index) => Vector3.FromArray(positions, index * 3));
          returnArea +=
            Vector3.Cross(c.subtract(a), d.subtract(a)).length() / 2;
        }
      return { setVerticesData: () => {} };
    },
  } as unknown as Coachwork;
  const hole = panelCutout(
    [
      [0.25, 0.1, 0.25],
      [0.4, 0.1, 0.25],
      [0.75, 0.1, 0.25],
      [0.75, 0.1, 0.75],
      [0.25, 0.1, 0.75],
    ],
    ([x, , z]) => [x, z],
    true,
    true,
  );
  // Act
  panelWithCutouts(
    builder,
    'panel',
    1,
    1,
    (u, v) => [u, 0, v],
    [hole],
    builder.paint,
    Vector3.Up(),
  );
  // Assert
  expect(returnArea).toBeCloseTo(0.2, 8);
});

it.each([
  [
    'снаружи',
    [
      [2, 2],
      [3, 2],
      [3, 3],
      [2, 3],
    ],
    1,
  ],
  [
    'внутри',
    [
      [0.25, 0.25],
      [0.75, 0.25],
      [0.75, 0.75],
      [0.25, 0.75],
    ],
    0.75,
  ],
  [
    'перекрывает панель',
    [
      [-1, -1],
      [2, -1],
      [2, 2],
      [-1, 2],
    ],
    0,
  ],
  [
    'пересекает край',
    [
      [0.5, 0.25],
      [1.5, 0.25],
      [1.5, 0.75],
      [0.5, 0.75],
    ],
    0.75,
  ],
  [
    'совпадает с краем',
    [
      [1, 0],
      [2, 0],
      [2, 1],
      [1, 1],
    ],
    1,
  ],
] as [string, PanelPoint[], number][])(
  'вырез %s сохраняет площадь и конечные координаты',
  (_, hole, expected) => {
    // Arrange
    const panel: PanelPoint[] = [
      [0, 0],
      [1, 0],
      [1, 1],
      [0, 1],
    ];
    for (const boundary of [hole, [...hole].reverse()]) {
      // Act
      const pieces = subtractConvexCutout(panel, boundary);
      // Assert
      expect(
        pieces.reduce(
          (sum, polygon) => sum + Math.abs(polygonArea(polygon)),
          0,
        ),
      ).toBeCloseTo(expected, 8);
      expect(pieces.flat(2).every(Number.isFinite)).toBe(true);
    }
  },
);
