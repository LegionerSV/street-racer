import { Vector3 } from '@babylonjs/core';
import type { Coachwork } from '../vehicle-coachwork';
import { rx7SurfaceNormal } from './rx7-surface';

export function rx7CanopyCoachwork(b: Coachwork, sealWidth: number): Coachwork {
  return {
    ...b,
    patch: (name, columns, rows, point, material, normal) => {
      const smooth = (
        id: string,
        surface: (u: number, v: number) => number[],
        mat = material,
      ) =>
        b.patch(id, columns, rows, surface, mat, normal, (u, v) =>
          rx7SurfaceNormal(surface, u, v, normal),
        );
      const sealName = name.replace('coupe-canopy', 'coupe-window-seal-canopy');
      if (material === b.paint && name.endsWith('frame-side')) {
        const ratio = (v: number) =>
          Math.min(
            0.95,
            sealWidth /
              Vector3.Distance(
                Vector3.FromArray(point(0, v)),
                Vector3.FromArray(point(1, v)),
              ),
          );
        smooth(sealName, (u, v) => point(u * ratio(v), v), b.dark);
        return smooth(name, (u, v) => point(ratio(v) + (1 - ratio(v)) * u, v));
      }
      if (material === b.paint && name.endsWith('frame-end')) {
        const ratio = (u: number) =>
          Math.min(
            0.95,
            sealWidth /
              Vector3.Distance(
                Vector3.FromArray(point(u, 0)),
                Vector3.FromArray(point(u, 1)),
              ),
          );
        smooth(
          sealName,
          (u, v) => point(u, 1 - ratio(u) + ratio(u) * v),
          b.dark,
        );
        return smooth(name, (u, v) => point(u, (1 - ratio(u)) * v));
      }
      return smooth(name, point);
    },
  };
}
