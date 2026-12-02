import { Vector3, type TransformNode } from '@babylonjs/core';
import { curve, type Coachwork } from '../vehicle-coachwork';
import { rx7SurfaceNormal } from './rx7-surface';

export function buildRx7ASpecWing(
  b: Coachwork,
  root: TransformNode,
  mountHeight: (x: number, z: number) => number,
) {
  const span = 0.832;
  const front = curve([
    [0, 0.23],
    [0.08, 0.245],
    [0.25, 0.17],
    [0.55, 0.07],
    [0.85, -0.005],
    [0.95, -0.025],
    [1, -0.06],
  ]);
  const rear = curve([
    [0, -0.1],
    [0.15, -0.16],
    [0.6, -0.18],
    [0.9, -0.16],
    [1, -0.06],
  ]);
  const blade = (t: number, chord: number, skin: number) => [
    span * t,
    0.27 + 0.006 * t * t + (0.018 + 0.006 * skin) * Math.sin(Math.PI * chord),
    -0.18 + 0.16 * chord + 0.035 * t * t,
  ];
  const base = (t: number, chord: number, skin: number) => {
    const x = span * t;
    const z =
      (-0.1 + 0.015 * t * t) * (1 - chord) + (-0.025 + 0.255 * t * t) * chord;
    return [
      x,
      mountHeight(x, z) + 0.007 + 0.025 * chord * (1 - t * t) + 0.006 * skin,
      z,
    ];
  };
  for (const skin of [-1, 1]) {
    b.patch(
      'coupe-aspec-blade',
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
    b.patch(
      'coupe-aspec-crescent-base',
      20,
      2,
      (u, v) => base(2 * u - 1, v, skin),
      b.paint,
      new Vector3(0, skin, 0),
      (u, v) =>
        rx7SurfaceNormal(
          (a, c) => base(2 * a - 1, c, skin),
          u,
          v,
          new Vector3(0, skin, 0),
        ),
    ).parent = root;
  }
  for (const edge of [0, 1]) {
    b.patch(
      'coupe-aspec-base-edge',
      20,
      1,
      (u, v) => base(2 * u - 1, edge, 2 * v - 1),
      b.paint,
      new Vector3(0, 0, edge === 0 ? -1 : 1),
    ).parent = root;
  }
  for (const side of [-1, 1]) {
    const plate = (u: number, v: number, cheek: number) => {
      const x =
        side * (0.742 + 0.09 * Math.sin((Math.PI * v) / 2) + cheek * 0.019);
      const z = rear(v) * (1 - u) + front(v) * u;
      const rise = Math.sin((Math.PI * v) / 2);
      return [x, (mountHeight(x, z) - 0.008) * (1 - rise) + 0.29 * rise, z];
    };
    for (const cheek of [-1, 1]) {
      b.patch(
        'coupe-aspec-endplate',
        2,
        16,
        (u, v) => plate(u, v, cheek),
        b.paint,
        new Vector3(side * cheek, 0, 0),
        (u, v) =>
          rx7SurfaceNormal(
            (a, c) => plate(a, c, cheek),
            u,
            v,
            new Vector3(side * cheek, 0, 0),
          ),
      ).parent = root;
    }
    for (const edge of [0, 1]) {
      b.patch(
        'coupe-aspec-endplate-edge',
        1,
        16,
        (u, v) => plate(edge, v, 2 * u - 1),
        b.paint,
        new Vector3(0, 0, edge === 0 ? -1 : 1),
      ).parent = root;
    }
    b.patch(
      'coupe-aspec-blade-end',
      4,
      1,
      (u, v) => blade(side, u, 2 * v - 1),
      b.paint,
      new Vector3(side, 0, 0),
    ).parent = root;
    b.panel(
      'coupe-aspec-side-plaque',
      Array.from({ length: 20 }, (_, i) => {
        const angle = (i * Math.PI) / 10;
        const height = 0.225 + 0.03 * Math.sin(angle);
        const z = -0.071 + 0.076 * Math.cos(angle);
        let low = 0,
          high = 1;
        for (let step = 0; step < 20; step++) {
          const v = (low + high) / 2;
          const u = (z - rear(v)) / (front(v) - rear(v));
          if (plate(u, v, 1)[1] < height) low = v;
          else high = v;
        }
        const v = (low + high) / 2;
        const u = (z - rear(v)) / (front(v) - rear(v));
        const point = plate(u, v, 1);
        point[0] += side * 0.001;
        return point;
      }),
      b.alloy,
      new Vector3(side, 0, 0),
    ).parent = root;
  }
}
