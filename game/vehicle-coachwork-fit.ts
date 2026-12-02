import { Mesh, TransformNode, Vector3, VertexBuffer } from '@babylonjs/core';
import type { VehicleProfile } from './vehicle-profiles';

type CoachworkStage = {
  columns: number;
  rows: number;
  layers: number;
  stationStep: number;
  heightStep: number;
  offsets: readonly number[];
  lowWing: readonly number[];
  highWing: readonly number[];
  stockWing: readonly number[];
};

export type CoachworkFit = { stages: readonly CoachworkStage[] };

function smoothstep(value: number) {
  const t = Math.max(0, Math.min(1, value));
  return t * t * (3 - 2 * t);
}

function splineWeights(value: number) {
  return [
    (1 - value) ** 3 / 6,
    (3 * value ** 3 - 6 * value * value + 4) / 6,
    (-3 * value ** 3 + 3 * value * value + 3 * value + 1) / 6,
    value ** 3 / 6,
  ];
}

export function fitCoachwork(
  root: Mesh,
  profile: VehicleProfile,
  fit: CoachworkFit,
  spoiler: TransformNode,
  variant: 'low' | 'stock' | 'sport',
) {


  const deformStage = (
    point: Vector3,
    wing: boolean,
    stage: CoachworkStage,
  ) => {
    const { columns, rows, layers } = stage;
    const layerSize = columns * rows,
      axisSize = layerSize * layers;
    const { x, z } = point;
    const height = point.y + profile.rideHeight;
    if (wing) {
      const values =
        variant === 'low'
          ? stage.lowWing
          : variant === 'stock'
            ? stage.stockWing
            : stage.highWing;
      return new Vector3(
        x * (1 + values[0]),
        point.y + values[1] * (height - 0.86) + values[3],
        z + values[2] * (z + 1.95) + values[4] + values[5] * (x / 0.8) ** 2,
      );
    }
    const along = (z + 2.3) / stage.stationStep;
    const up = (height - 0.13) / stage.heightStep;
    const column = Math.floor(along),
      row = Math.floor(up);
    const horizontalWeights = splineWeights(along - column);
    const verticalWeights = splineWeights(up - row);
    const lateral = smoothstep((Math.abs(x) - 0.3) / 0.52);
    const offsets = [0, 0, 0];
    for (let layer = 0; layer < layers; layer++) {
      for (let i = 0; i < 4; i++) {
        for (let j = 0; j < 4; j++) {
          const s = Math.max(0, Math.min(columns - 1, column + i - 1));
          const h = Math.max(0, Math.min(rows - 1, row + j - 1));
          const across =
            layers === 2
              ? [1 - lateral, lateral]
              : [
                  (1 - lateral) ** 2,
                  2 * lateral * (1 - lateral),
                  lateral * lateral,
                ];
          const weight =
            horizontalWeights[i] * verticalWeights[j] * across[layer];
          const index = layer * layerSize + h * columns + s;
          for (let axis = 0; axis < 3; axis++)
            offsets[axis] += stage.offsets[axis * axisSize + index] * weight;
        }
      }
    }
    const weight = 1;
    return new Vector3(
      x + ((offsets[0] * x) / (profile.width / 2)) * weight,
      point.y + offsets[1] * weight,
      z + offsets[2] * weight,
    );
  };

  const deform = (point: Vector3, wing: boolean) =>
    fit.stages.reduce(
      (position, stage) => deformStage(position, wing, stage),
      point,
    );

  const offsets = [
    new Vector3(0.002, 0, 0),
    new Vector3(0, 0.002, 0),
    new Vector3(0, 0, 0.002),
  ];
  const inverseRoot = root.computeWorldMatrix(true).clone().invert();
  for (const child of root.getChildMeshes()) {
    if (!(child instanceof Mesh)) continue;
    const positions = child.getVerticesData(
      VertexBuffer.PositionKind,
      true,
      true,
    );
    const normals = child.getVerticesData(VertexBuffer.NormalKind, true, true);
    if (!positions || !normals) continue;
    const wing = child.isDescendantOf(spoiler);
    const toCar = child.computeWorldMatrix(true).multiply(inverseRoot);
    const toMesh = toCar.clone().invert();
    const normalToCar = toCar.clone(),
      normalToMesh = toMesh.clone();
    toCar.toNormalMatrix(normalToCar);
    toMesh.toNormalMatrix(normalToMesh);
    for (let index = 0; index < positions.length; index += 3) {
      const point = Vector3.TransformCoordinates(
        Vector3.FromArray(positions, index),
        toCar,
      );
      const position = deform(point, wing);
      const [dx, dy, dz] = offsets.map((offset) =>
        deform(point.add(offset), wing).subtract(
          deform(point.subtract(offset), wing),
        ),
      );
      const normal = Vector3.TransformNormal(
        Vector3.FromArray(normals, index),
        normalToCar,
      );
      const transformed = Vector3.Cross(dy, dz)
        .scaleInPlace(normal.x)
        .addInPlace(Vector3.Cross(dz, dx).scaleInPlace(normal.y))
        .addInPlace(Vector3.Cross(dx, dy).scaleInPlace(normal.z));
      Vector3.TransformCoordinates(position, toMesh).toArray(positions, index);
      Vector3.TransformNormal(transformed, normalToMesh)
        .normalize()
        .toArray(normals, index);
    }
    child.setVerticesData(VertexBuffer.PositionKind, positions);
    child.setVerticesData(VertexBuffer.NormalKind, normals);
    child.refreshBoundingInfo();
  }
}
