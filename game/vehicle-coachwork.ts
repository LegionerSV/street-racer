import {
  Vector3,
  type Material,
  type Mesh,
  type TransformNode,
} from '@babylonjs/core';
import { contourHeight, type Contour } from './vehicle-body-shape';
import type { VehicleProfile } from './vehicle-profiles';

export type VehicleTuning = {
  rearSpoiler?: 'stock' | 'sport' | 'low';
  rims?: 'stock' | 'sport';
  headlights?: 'raised' | 'closed';
  frontFogLights?: boolean;
};

export type Coachwork = {
  root: Mesh;
  profile: VehicleProfile;
  paint: Material;
  glass: Material;
  dark: Material;
  alloy: Material;
  lens: Material;
  front: Material;
  rear: Material;
  brake: Material;
  amber: Material;
  surface: (
    name: string,
    positions: number[],
    indices: number[],
    material: Material,
  ) => Mesh;
  panel: (
    name: string,
    points: number[][],
    material: Material,
    normal: Vector3,
  ) => Mesh;
  box: (
    name: string,
    x: number,
    y: number,
    z: number,
    w: number,
    h: number,
    d: number,
    material: Material,
  ) => Mesh;
  patch: (
    name: string,
    columns: number,
    rows: number,
    point: (u: number, v: number) => number[],
    material: Material,
    normal: Vector3,
    normalAt?: (u: number, v: number) => Vector3,
  ) => Mesh;
};

export type CoachworkParts = {
  lamps: Mesh[];
  brakeLights: Mesh[];
  indicators: [Mesh[], Mesh[]];
  rearSpoiler: TransformNode;
  frontLampY: number;
  rearLampY: number;
};

export function mirrorBridge(
  b: Pick<Coachwork, 'patch'>, name: string, from: number[], to: number[],
  material: Material, radiusY = 0.022, radiusZ = 0.034,
) {
  const start = Vector3.FromArray(from), end = Vector3.FromArray(to);
  const axis = end.subtract(start).normalize();
  const vertical = Vector3.Up().subtract(axis.scale(Vector3.Dot(axis, Vector3.Up()))).normalize();
  const lateral = Vector3.Cross(axis, vertical).normalize();
  b.patch(name, 12, 2, (u, v) => {
    const angle = -2 * Math.PI * u, taper = 1 - 0.18 * v;
    return Vector3.Lerp(start, end, v)
      .add(vertical.scale(0.01 * Math.sin(Math.PI * v) + radiusY * taper * Math.cos(angle)))
      .add(lateral.scale(radiusZ * taper * Math.sin(angle))).asArray();
  }, material, Vector3.Zero(), (u, v) => {
    const angle = -2 * Math.PI * u;
    const radial = vertical.scale(Math.cos(angle) / radiusY).add(lateral.scale(Math.sin(angle) / radiusZ));
    const tangent = end.subtract(start).add(vertical.scale(0.01 * Math.PI * Math.cos(Math.PI * v)))
      .add(vertical.scale(-0.18 * radiusY * Math.cos(angle)))
      .add(lateral.scale(-0.18 * radiusZ * Math.sin(angle)));
    return radial.subtract(axis.scale(Vector3.Dot(radial, tangent) / Vector3.Dot(axis, tangent))).normalize();
  });
}

export function canopyWindow(
  b: Coachwork,
  name: string,
  start: number,
  end: number,
  point: (station: number, across: number) => number[],
  columns: number,
  openingWidth = (v: number) => 0.92 - 0.05 * (2 * v - 1) ** 6,
) {
  const station = (v: number) => start + (end - start) * (0.04 + 0.92 * v);
  const width = openingWidth;
  b.patch(
    name,
    columns,
    9,
    (u, v) => point(station(v), (2 * u - 1) * width(v)),
    b.glass,
    Vector3.Up(),
  );
  for (const side of [-1, 1]) {
    b.patch(
      name + '-frame-side',
      1,
      9,
      (u, v) => point(station(v), side * (width(v) + (1 - width(v)) * u)),
      b.paint,
      Vector3.Up(),
    );
  }
  for (const back of [false, true]) {
    const edge = back ? 1 : 0;
    b.patch(
      name + '-frame-end',
      columns,
      1,
      (u, v) =>
        point(
          (back ? end : start) * (1 - v) + station(edge) * v,
          (2 * u - 1) * (1 - v + width(edge) * v),
        ),
      b.paint,
      Vector3.Up(),
    );
  }
}

export const wheelArchFloor = (
  profile: VehicleProfile,
  z: number,
  floor: number,
  clearance: number,
) => {
  const offset = Math.abs(Math.abs(z) - profile.wheelbase / 2);
  const radius = profile.wheelRadius + clearance;
  return offset < radius
    ? Math.max(
        floor,
        profile.wheelRadius + Math.sqrt(radius * radius - offset * offset),
      )
    : floor;
};

export function wheelArchStations(
  profile: VehicleProfile,
  start: number,
  end: number,
  clearance: number,
) {
  const stations = [start];
  const radius = profile.wheelRadius + clearance;
  const axle = profile.wheelbase / 2;
  const shoulder = 0.0005;
  const addStraight = (until: number, steps: number) => {
    const from = stations.at(-1)!;
    for (let step = 1; step <= steps; step++)
      stations.push(from + ((until - from) * step) / steps);
  };
  for (const centre of [-axle, axle]) {
    addStraight(centre - radius - shoulder, centre < 0 ? 6 : 13);
    for (let step = 0; step <= 12; step++)
      stations.push(
        centre - (radius - shoulder) * Math.cos((Math.PI * step) / 12),
      );
    stations.push(centre + radius + shoulder);
  }
  addStraight(end, 6);
  return stations;
}

export function sidePanelNormal(
  point: (station: number, height: number, side: number) => number[],
  station: number,
  height: number,
  side: number,
) {
  const step = 0.001;
  const along = Vector3.FromArray(point(station + step, height, side)).subtract(
    Vector3.FromArray(point(station - step, height, side)),
  );
  const up = Vector3.FromArray(point(station, height + step, side)).subtract(
    Vector3.FromArray(point(station, height - step, side)),
  );
  return Vector3.Cross(up, along).normalize().scale(side);
}

export const curve = (points: Contour) => (s: number) =>
  contourHeight(points, s);
