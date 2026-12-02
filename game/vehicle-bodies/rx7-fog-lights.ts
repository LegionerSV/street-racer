import { Vector3, type Mesh } from '@babylonjs/core';
import type { Coachwork } from '../vehicle-coachwork';

export function buildRx7FogLights(
  b: Coachwork,
  fascia: (t: number, v: number, offset: number) => number[],
): Mesh[] {
  const lamps: Mesh[] = [];
  const t = 0.735,
    v = 0.32,
    radius = 0.055;
  for (const side of [-1, 1]) {
    const centre = fascia(side * t, v, 0.043);
    const dx =
      (fascia(side * (t + 0.001), v, 0)[0] -
        fascia(side * (t - 0.001), v, 0)[0]) /
      0.002;
    const dy =
      (fascia(side * t, v + 0.001, 0)[1] - fascia(side * t, v - 0.001, 0)[1]) /
      0.002;
    b.patch(
      'coupe-fog-headlight-housing',
      16,
      1,
      (u, depth) => {
        const angle = 2 * Math.PI * u;
        const x = radius * Math.cos(angle),
          y = radius * Math.sin(angle);
        const back = fascia(side * t + (x / dx) * side, v + y / dy, -0.002);
        const front = [centre[0] + x, centre[1] + y, centre[2]];
        return back.map((value, i) => value * (1 - depth) + front[i] * depth);
      },
      b.dark,
      new Vector3(0, 0, 1),
      (u) =>
        new Vector3(Math.cos(2 * Math.PI * u), Math.sin(2 * Math.PI * u), 0),
    );
    lamps.push(
      b.panel(
        'coupe-fog-headlight',
        Array.from({ length: 20 }, (_, i) => {
          const angle = (2 * Math.PI * i) / 20;
          return [
            centre[0] + radius * Math.cos(angle),
            centre[1] + radius * Math.sin(angle),
            centre[2] + 0.001,
          ];
        }),
        b.front,
        new Vector3(0, 0, 1),
      ),
    );
  }
  return lamps;
}
