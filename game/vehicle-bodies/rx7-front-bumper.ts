import { Vector3 } from '@babylonjs/core';
import type { Coachwork } from '../vehicle-coachwork';
import { rx7SurfaceNormal } from './rx7-surface';

export const RX7_BUMPER_LAMP = {
  centre: 0.8,
  v: 0.74,
  width: 0.18,
  height: 0.1,
  shear: 0.560514,
  boxLeft: 0.52,
  boxRight: 0.96,
  boxBottom: 0.62,
};

const lampRadii = [
  0.373679, 0.7133, 1.552717, 2.080882, 0.634606, 0.474867, 0.72465, 0.575834,
];

export function rx7BumperLampContour(u: number, scale = 1) {
  const position = (((u % 1) + 1) % 1) * lampRadii.length;
  const index = Math.floor(position),
    t = position - index;
  const weights = [
    (1 - t) ** 3 / 6,
    (3 * t ** 3 - 6 * t * t + 4) / 6,
    (-3 * t ** 3 + 3 * t * t + 3 * t + 1) / 6,
    t ** 3 / 6,
  ];
  const radius =
    scale *
    weights.reduce((sum, w, j) => sum + w * lampRadii[(index + j + 7) % 8], 0);
  const angle = 2 * Math.PI * u;
  return rx7BumperLampUV(
    RX7_BUMPER_LAMP.width * radius * Math.cos(angle),
    RX7_BUMPER_LAMP.height * radius * Math.sin(angle),
  );
}

export const rx7BumperLampUV = (x: number, y: number) => [
  RX7_BUMPER_LAMP.centre + x,
  RX7_BUMPER_LAMP.v + RX7_BUMPER_LAMP.shear * x + y,
];

export function buildRx7FrontBumper(
  b: Coachwork,
  fascia: (t: number, v: number) => number[],
) {
  const shape = RX7_BUMPER_LAMP;
  const normal = new Vector3(0, 0, 1);
  const panel = (
    columns: number,
    rows: number,
    point: (u: number, v: number) => number[],
  ) =>
    b.patch('coupe-bumper', columns, rows, point, b.paint, normal, (u, v) =>
      rx7SurfaceNormal(point, u, v, normal),
    );
  panel(12, 8, (u, v) => fascia(shape.boxLeft * (2 * u - 1), v));
  for (const side of [-1, 1]) {
    panel(1, 8, (u, v) =>
      fascia(side * (shape.boxRight + (1 - shape.boxRight) * u), v),
    );
    panel(4, 4, (u, v) =>
      fascia(
        side * (shape.boxLeft + (shape.boxRight - shape.boxLeft) * u),
        shape.boxBottom * v,
      ),
    );
    const angles = Array.from({ length: 32 }, (_, i) => (2 * Math.PI * i) / 32);
    for (const x of [shape.boxLeft, shape.boxRight])
      for (const y of [shape.boxBottom, 1]) {
        const dx = x - shape.centre,
          dy = y - shape.v;
        const angle = Math.atan2(
          (dy - shape.shear * dx) / shape.height,
          dx / shape.width,
        );
        angles.push((angle + 2 * Math.PI) % (2 * Math.PI));
      }
    angles.sort((a, c) => a - c);
    angles.push(2 * Math.PI);
    panel(angles.length - 1, 1, (u, v) => {
      const index = Math.min(
        angles.length - 2,
        Math.floor(u * (angles.length - 1)),
      );
      const blend = u * (angles.length - 1) - index;
      const angle = angles[index] * (1 - blend) + angles[index + 1] * blend;
      const contour = rx7BumperLampContour(angle / (2 * Math.PI));
      const dx = contour[0] - shape.centre;
      const dy = contour[1] - shape.v;
      const sx = dx === 0 ? Infinity :
        (dx > 0 ? shape.boxRight - shape.centre : shape.boxLeft - shape.centre) / dx;
      const sy = dy === 0 ? Infinity :
        (dy > 0 ? 1 - shape.v : shape.boxBottom - shape.v) / dy;
      const scale = 1 + (Math.min(sx, sy) - 1) * v;
      return fascia(side * (shape.centre + dx * scale), shape.v + dy * scale);
    });
  }
}
