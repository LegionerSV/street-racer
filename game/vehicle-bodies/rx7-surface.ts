import { Vector3 } from '@babylonjs/core';

export function rx7SurfaceNormal(
  point: (u: number, v: number) => number[],
  u: number,
  v: number,
  outward: Vector3,
) {
  const step = 0.0001;
  const du = Vector3.FromArray(point(Math.min(1, u + step), v)).subtract(
    Vector3.FromArray(point(Math.max(0, u - step), v)),
  );
  const dv = Vector3.FromArray(point(u, Math.min(1, v + step))).subtract(
    Vector3.FromArray(point(u, Math.max(0, v - step))),
  );
  const normal = Vector3.Cross(du, dv);
  if (normal.lengthSquared() < 0.000000000001) return outward.clone();
  normal.normalize();
  return Vector3.Dot(normal, outward) < 0 ? normal.negate() : normal;
}
