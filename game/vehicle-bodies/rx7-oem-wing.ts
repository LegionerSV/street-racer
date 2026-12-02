import { Vector3, type TransformNode } from '@babylonjs/core';
import type { Coachwork } from '../vehicle-coachwork';
import { rx7SurfaceNormal } from './rx7-surface';

export function buildRx7OemWing(
  b: Coachwork,
  root: TransformNode,
  mountHeight: (x: number, z: number) => number,
  angle = 1,
) {
  const span = 0.655;
  const capSpan = 0.62;
  const blade = (t: number, chord: number, skin: number) => [
    span * t,
    0.164 +
      0.22 * Math.tan((angle * Math.PI) / 180) * (1 - chord) +
      0.008 * t ** 4 +
      (0.009 + 0.015 * skin) * Math.sin(Math.PI * chord),
    -0.17 + 0.24 * chord + 0.06 * t * t,
  ];
  for (const skin of [-1, 1]) {
    b.patch(
      'coupe-oem-spoiler-blade',
      20,
      4,
      (u, v) => blade(2 * u - 1, v, skin),
      b.paint,
      new Vector3(0, skin, 0),
      (u, v) =>
        rx7SurfaceNormal(
          (a, c) => blade(2 * a - 1, c, skin),
          u,
          v,
          new Vector3(0, skin, 0),
        ),
    ).parent = root;
  }
  for (const side of [-1, 1]) {
    const support = (u: number, v: number, cheek: number) => {
      const rise = Math.sin((Math.PI * v) / 2);
      const footX = 0.65 - 0.32 * u;
      const x =
        side *
        (footX +
          (capSpan - footX) * (rise + (1 - (1 - rise) ** 3 - rise) * u ** 3) +
          0.05 * Math.sin(Math.PI * rise) +
          cheek * (0.018 - 0.004 * rise));
      const footZ = 0.11 + 0.01 * u;
      const z =
        footZ * (1 - rise) +
        blade(side, u, 1)[2] * rise +
        (0.035 * u ** 3 - 0.075 * (1 - u) ** 3) * Math.sin(Math.PI * rise) ** 2;
      const top = 0.212 + 0.004 * (1 - u) + 0.008 * Math.sin(Math.PI * u);
      return [x, (mountHeight(x, z) - 0.003) * (1 - rise) + top * rise, z];
    };
    for (const cheek of [-1, 1]) {
      b.patch(
        'coupe-oem-spoiler-endplate',
        4,
        12,
        (u, v) => support(u, v, cheek),
        b.paint,
        new Vector3(side * cheek, 0, 0),
        (u, v) =>
          rx7SurfaceNormal(
            (a, c) => support(a, c, cheek),
            u,
            v,
            new Vector3(side * cheek, 0, 0),
          ),
      ).parent = root;
    }
    b.patch(
      'coupe-oem-spoiler-fin-cap',
      4,
      1,
      (u, v) => support(u, 1, 2 * v - 1),
      b.paint,
      Vector3.Up(),
      (u, v) =>
        rx7SurfaceNormal(
          (a, c) => support(a, 1, 2 * c - 1),
          u,
          v,
          Vector3.Up(),
        ),
    ).parent = root;
    for (const edge of [0, 1]) {
      b.patch(
        'coupe-oem-spoiler-endplate-edge',
        1,
        12,
        (u, v) => support(edge, v, 2 * u - 1),
        b.paint,
        new Vector3(0, 0, edge ? 1 : -1),
      ).parent = root;
    }
    b.patch(
      'coupe-oem-spoiler-blade-end',
      4,
      1,
      (u, v) => blade(side, u, 2 * v - 1),
      b.paint,
      new Vector3(side, 0, 0),
    ).parent = root;
    const foot = (u: number, v: number, top: boolean) => {
      const x = side * (0.65 - 0.32 * v + (u - 0.5) * 0.0016);
      const z = 0.11 + 0.01 * v + (u - 0.5) * 0.05;
      return [
        x,
        mountHeight(x, z) + (top ? 0.005 + 0.02 * (1 - v) ** 0.7 : -0.002),
        z,
      ];
    };
    for (const top of [false, true])
      b.patch(
        'coupe-oem-spoiler-foot',
        1,
        6,
        (u, v) => foot(u, v, top),
        b.paint,
        new Vector3(0, top ? 1 : -1, 0),
      ).parent = root;
    for (const edge of [0, 1]) {
      b.patch(
        'coupe-oem-spoiler-foot-side',
        1,
        6,
        (u, v) => {
          const bottom = foot(edge, v, false),
            top = foot(edge, v, true);
          return bottom.map((value, i) => value * (1 - u) + top[i] * u);
        },
        b.paint,
        new Vector3(0, 0, edge ? 1 : -1),
      ).parent = root;
      b.patch(
        'coupe-oem-spoiler-foot-end',
        1,
        1,
        (u, v) => {
          const bottom = foot(u, edge, false),
            top = foot(u, edge, true);
          return bottom.map((value, i) => value * (1 - v) + top[i] * v);
        },
        b.paint,
        new Vector3(side * (edge ? -1 : 1), 0, 0),
      ).parent = root;
    }
  }
}
