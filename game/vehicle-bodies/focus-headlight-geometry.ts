import { Vector3, VertexData, type Mesh } from '@babylonjs/core';
import type { Coachwork } from '../vehicle-coachwork';
import {
  FOCUS_HEADLIGHT_FACES,
  FOCUS_HEADLIGHT_POSITIONS,
  FOCUS_HEADLIGHT_REFLECTOR_FACES,
} from './focus-headlight-data';

export function buildFocusHeadlight(b: Coachwork, side: number): Mesh[] {
  const points = FOCUS_HEADLIGHT_POSITIONS.map(([x, y, z]) => [
    side * Math.abs(x),
    y - b.profile.rideHeight,
    z,
  ]);
  const centre = points
    .reduce((sum, p) => sum.add(Vector3.FromArray(p)), Vector3.Zero())
    .scale(1 / points.length);
  const faceKey = (face: number[]) =>
    face
      .slice()
      .sort((a, c) => a - c)
      .join('/');
  const reflectorFaces = new Set(FOCUS_HEADLIGHT_REFLECTOR_FACES.map(faceKey));
  const groups: [number[], number[], number[]] = [[], [], []];
  const indices = FOCUS_HEADLIGHT_FACES.flatMap((face) => {
    const [a, c, d] = face.map((index) => Vector3.FromArray(points[index]));
    const oriented =
      Vector3.Dot(
        Vector3.Cross(c.subtract(a), d.subtract(a)),
        a.subtract(centre),
      ) > 0
        ? face.slice().reverse()
        : face;
    const outward = Vector3.Cross(c.subtract(a), d.subtract(a));
    if (Vector3.Dot(outward, a.subtract(centre)) < 0) outward.scaleInPlace(-1);
    const back = outward.x * side < -1e-8 && outward.z < -1e-8;
    groups[back ? 2 : reflectorFaces.has(faceKey(face)) ? 1 : 0].push(
      ...oriented,
    );
    return oriented;
  });
  const normals: number[] = [];
  VertexData.ComputeNormals(points.flat(), indices, normals);
  const lamps = groups.map((faces, index) =>
    b.surface(
      index === 2
        ? 'focus-lamp-case'
        : index
          ? 'focus-headlight-reflector'
          : 'focus-headlight-cover',
      points.flat(),
      faces,
      index === 2 ? b.dark : index ? b.alloy : b.lens,
    ),
  );
  for (const lamp of lamps) lamp.setVerticesData('normal', normals);
  return lamps;
}
