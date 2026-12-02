import { Mesh, Vector3 } from '@babylonjs/core';
import type { Coachwork } from '../vehicle-coachwork';
import { mergeConvexPieces, type PanelPoint } from '../vehicle-panel-cutouts';

export type VolumePlane = readonly number[];
export type SurfaceVertex = { point: number[]; normal: Vector3 };

function clipPlane(
  input: SurfaceVertex[],
  plane: VolumePlane,
  inside: boolean,
) {
  const distance = ({ point }: SurfaceVertex) =>
    plane[0] * point[0] + plane[1] * point[1] + plane[2] * point[2] + plane[3];
  const output: SurfaceVertex[] = [];
  for (let i = 0; i < input.length; i++) {
    const a = input[i],
      c = input[(i + 1) % input.length];
    const da = distance(a),
      dc = distance(c);
    const aIn = inside ? da <= 0 : da >= 0,
      cIn = inside ? dc <= 0 : dc >= 0;
    if (aIn) output.push(a);
    if (aIn !== cIn) {
      const t = da / (da - dc);
      output.push({
        point: a.point.map((v, j) => v + t * (c.point[j] - v)),
        normal: Vector3.Lerp(a.normal, c.normal, t).normalize(),
      });
    }
  }
  return output;
}

export function subtractConvexVolumes(
  polygon: SurfaceVertex[],
  volumes: readonly (readonly VolumePlane[])[],
) {
  let pieces = [polygon];
  for (const volume of volumes)
    pieces = pieces.flatMap((piece) => {
      if (
        volume.some((plane) =>
          piece.every(
            ({ point }) =>
              plane[0] * point[0] +
                plane[1] * point[1] +
                plane[2] * point[2] +
                plane[3] >=
              0,
          ),
        )
      )
        return [piece];
      const outside: SurfaceVertex[][] = [];
      let remaining = piece;
      for (const plane of volume) {
        const out = clipPlane(remaining, plane, false);
        if (out.length > 2) outside.push(out);
        remaining = clipPlane(remaining, plane, true);
        if (remaining.length < 3) break;
      }
      return outside;
    });
  if (!pieces.length) return pieces;
  const direction = Vector3.Cross(
    Vector3.FromArray(polygon[1].point).subtract(
      Vector3.FromArray(polygon[0].point),
    ),
    Vector3.FromArray(polygon[2].point).subtract(
      Vector3.FromArray(polygon[0].point),
    ),
  ).asArray();
  const dominant = direction
    .map(Math.abs)
    .indexOf(Math.max(...direction.map(Math.abs)));
  const axes = [0, 1, 2].filter((axis) => axis !== dominant);
  const key = (uv: PanelPoint) => uv.map((v) => v.toFixed(10)).join('/');
  const byUv = new Map<string, SurfaceVertex>();
  const projected = pieces.map((piece) =>
    piece.map((vertex) => {
      const uv: PanelPoint = [vertex.point[axes[0]], vertex.point[axes[1]]];
      byUv.set(key(uv), vertex);
      return uv;
    }),
  );
  return mergeConvexPieces(projected).map((piece) =>
    piece.map((uv) => byUv.get(key(uv))!),
  );
}

export function carveFocusHeadlights(
  b: Coachwork,
  volumes: readonly (readonly VolumePlane[])[],
) {
  const localVolumes = volumes.map((volume) =>
    volume.map((plane) => [
      plane[0],
      plane[1],
      plane[2],
      plane[3] + plane[1] * b.profile.rideHeight,
    ]),
  );
  for (const mesh of b.root.getChildMeshes()) {
    if (!(mesh instanceof Mesh) || mesh.material !== b.paint) continue;
    const oldPositions = mesh.getVerticesData('position');
    const oldNormals = mesh.getVerticesData('normal');
    const oldIndices = mesh.getIndices();
    if (!oldPositions || !oldNormals || !oldIndices) continue;
    if (!Array.from(oldPositions).some((v, i) => i % 3 === 2 && v > 1.3))
      continue;
    const positions: number[] = [],
      normals: number[] = [],
      indices: number[] = [];
    const byVertex = new Map<string, number>();
    for (let i = 0; i < oldIndices.length; i += 3) {
      const triangle = Array.from(oldIndices.slice(i, i + 3)).map((index) => ({
        point: Array.from(oldPositions.slice(index * 3, index * 3 + 3)),
        normal: Vector3.FromArray(oldNormals, index * 3),
      }));
      const originalNormal = Vector3.Cross(
        Vector3.FromArray(triangle[1].point).subtract(
          Vector3.FromArray(triangle[0].point),
        ),
        Vector3.FromArray(triangle[2].point).subtract(
          Vector3.FromArray(triangle[0].point),
        ),
      );
      const pieces =
        Math.max(...triangle.map((v) => v.point[2])) > 1.3
          ? subtractConvexVolumes(triangle, localVolumes)
          : [triangle];
      for (const piece of pieces)
        for (let k = 1; k < piece.length - 1; k++) {
          const face = [piece[0], piece[k], piece[k + 1]];
          const [a, c, d] = face.map((v) => Vector3.FromArray(v.point));
          const cross = Vector3.Cross(c.subtract(a), d.subtract(a));
          if (cross.lengthSquared() < 1e-20) continue;
          if (Vector3.Dot(cross, originalNormal) < 0) face.reverse();
          for (const vertex of face) {
            const n = vertex.normal.asArray();
            const key = [...vertex.point, ...n]
              .map((v) => v.toFixed(9))
              .join('/');
            const previous = byVertex.get(key);
            if (previous !== undefined) {
              indices.push(previous);
              continue;
            }
            const index = positions.length / 3;
            byVertex.set(key, index);
            indices.push(index);
            positions.push(...vertex.point);
            normals.push(...n);
          }
        }
    }
    mesh.setVerticesData('position', positions);
    mesh.setVerticesData('normal', normals);
    mesh.setVerticesData('uv', Array.from({length: positions.length/3*2},()=>0));
    mesh.setIndices(indices);
    mesh.refreshBoundingInfo();
  }
}
