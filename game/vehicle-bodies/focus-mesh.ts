import { buildFocusHeadlight } from './focus-headlight-geometry';
import { FOCUS_HEADLIGHT_CUTTERS } from './focus-headlight-data';
import { carveFocusHeadlights } from './focus-volume-cutouts';
import { TransformNode, Vector3, type Mesh } from '@babylonjs/core';
import earcut from 'earcut';
import { ROOF_SHOULDER_INSET, roofShoulderPoint } from './focus-roof-shoulder';
import {
  panelCutout,
  panelWithCutouts,
  type PanelPoint,
} from '../vehicle-panel-cutouts';
import {
  canopyWindow,
  curve,
  mirrorBridge,
  sidePanelNormal,
  wheelArchFloor,
  wheelArchStations,
  type Coachwork,
  type CoachworkParts,
  type VehicleTuning,
} from '../vehicle-coachwork';

const width = curve([
  [-0.5, 0.818],
  [-0.46, 0.947],
  [-0.387, 0.989],
  [-0.304, 1],
  [-0.12, 0.977],
  [0.15, 0.96],
  [0.306, 0.989],
  [0.413, 0.87],
  [0.5, 0.742],
]);
const belt = curve([
  [-0.5, 0.91],
  [-0.46, 1.02],
  [-0.415, 1.102],
  [-0.33, 1.08],
  [-0.23, 1.05],
  [-0.14, 1.001],
  [-0.04, 0.955],
  [0.06, 0.907],
  [0.16, 0.876],
  [0.25, 0.82],
  [0.33, 0.81],
  [0.5, 0.635],
]);
const roof = curve([
  [-0.455, 1.06],
  [-0.405, 1.252],
  [-0.348, 1.414],
  [-0.285, 1.478],
  [-0.092, 1.487],
  [0.018, 1.44],
  [0.087, 1.34],
  [0.23, 0.95],
  [0.279, 0.88],
]);
const sill = curve([
  [-0.5, 0.3],
  [-0.44, 0.24],
  [-0.36, 0.203],
  [-0.15, 0.176],
  [0.12, 0.171],
  [0.36, 0.181],
  [0.449, 0.206],
  [0.5, 0.237],
]);
const hoodCrown = curve([
  [0.2, 0.064],
  [0.282, 0.08],
  [0.352, 0.08],
  [0.425, 0.065],
  [0.5, 0.04],
]);
const rearInset = curve([
  [-0.5, 0.123],
  [-0.43, 0.073],
  [-0.37, 0],
]);
const roofWidth = curve([
  [-0.49, 0.76],
  [-0.37, 0.735],
  [-0.21, 0.744],
  [0, 0.76],
  [0.073, 0.78],
  [0.245, 0.79],
]);

// Контуры ближних стёкол сняты с бокового фото в координатах поверхности кузова.
const sideGlassContours: [number, number][][] = [
  [
    [0.2521, 0.144],
    [0.2266, 0.927],
    [0.1795, 0.901],
    [0.1299, 0.85],
    [0.0846, 0.877],
    [0.0388, 0.906],
    [-0.0033, 0.955],
    [-0.0286, 0.96],
    [-0.0466, 0.948],
    [-0.039, 0.05],
    [0.0397, 0.071],
    [0.1113, 0.078],
    [0.1746, 0.11],
    [0.2168, 0.105],
  ],
  [
    [-0.078, 0.966],
    [-0.1263, 0.959],
    [-0.1698, 0.932],
    [-0.2032, 0.891],
    [-0.2191, 0.73],
    [-0.2253, 0.441],
    [-0.2265, 0.058],
    [-0.1987, 0.068],
    [-0.1433, 0.078],
    [-0.0766, 0.063],
  ],
  [
    [-0.2335, 0.8],
    [-0.2738, 0.705],
    [-0.3122, 0.562],
    [-0.3405, 0.405],
    [-0.3348, 0.281],
    [-0.3126, 0.105],
    [-0.2927, 0.042],
    [-0.2575, 0.032],
    [-0.2479, 0.35],
  ],
];

export function buildFocus(
  b: Coachwork,
  tuning: VehicleTuning,
): CoachworkParts {
  const { profile: p, paint, dark, glass, lens, rear, brake, amber, alloy } = b;
  const halfWidth = p.width / 2;
  const bonnet = (s: number, lateral: number) => {
    const blend = Math.max(0, Math.min(1, (s - 0.29) / 0.04));
    const edgeRadius = 0.075 * blend * blend * (3 - 2 * blend);
    const crown =
      (Math.sqrt(
        Math.max(
          edgeRadius * edgeRadius,
          1 - (1 - edgeRadius * edgeRadius) * lateral * lateral,
        ),
      ) -
        edgeRadius) /
      (1 - edgeRadius);
    return belt(s) + hoodCrown(s) * crown;
  };
  const station = (s: number) => s * p.length + rearInset(s);
  const frontCorner = (s: number, lateral: number) => {
    const t = Math.max(0, Math.min(1, (s - 0.39) / 0.11));
    return 0.18 * t * t * (3 - 2 * t) * Math.min(1, Math.abs(lateral)) ** 13;
  };
  const edgeStation = (s: number) => station(s) - frontCorner(s, 1);
  const flank = (s: number, height: number, side: number, lift = 0) => {
    const level = (height - 0.248) / (belt(s) - 0.248);
    const line = 0.8 - 0.102 * s;
    const creaseWeight = Math.max(0, Math.min(1, (0.44 - s) / 0.1));
    const crease =
      0.029 *
      creaseWeight *
      creaseWeight *
      (3 - 2 * creaseWeight) *
      Math.exp(-(((level - line) / 0.095) ** 2));
    const rocker =
      0.023 * Math.exp(-(((level - 0.22) / 0.11) ** 2)) * (1 - (2 * s) ** 6);
    const x =
      halfWidth *
        width(s) *
        (1 - 0.078 * (1 - level) ** 3 - 0.085 * level ** 5) +
      crease +
      rocker +
      lift;
    return [side * x, height - p.rideHeight, edgeStation(s)];
  };
  const archClearance = 0.035;
  const floorAt = (s: number) =>
    wheelArchFloor(p, s * p.length, sill(s), archClearance);
  const flankStations = wheelArchStations(
    p,
    -p.length / 2,
    p.length / 2,
    archClearance,
  );
  const flankLayer = (u: number, v: number): [number, number] => {
    const index = u * (flankStations.length - 1);
    const i = Math.min(
      flankStations.length - 2,
      Math.max(0, Math.floor(index)),
    );
    const fraction = index - i;
    const s =
      (flankStations[i] * (1 - fraction) + flankStations[i + 1] * fraction) /
      p.length;
    const bottom = floorAt(s);
    return [s, bottom + (belt(s) - bottom) * v];
  };

  const fascia = (end: number, t: number, v: number, offset = 0) => {
    const s = end / 2;
    const floor = floorAt(s);
    const h = floor + (bonnet(s, t) - floor) * v;
    const [sideX] = flank(s, Math.min(belt(s), h), 1);
    const bulge =
      (end < 0 ? 0.084 : 0.048) * (1 - t * t) * Math.sin(Math.PI * v);
    const recess =
      end < 0
        ? 0.036 *
          Math.max(0, 1 - (t / 0.53) ** 4) *
          Math.exp(-(((v - 0.625) / 0.16) ** 4))
        : 0;
    return [
      t * sideX,
      h - p.rideHeight,
      station(s) - frontCorner(s, t) + end * (bulge - recess + offset),
    ];
  };
  const lampBoundary = Array.from({ length: 32 }, (_, i): PanelPoint => {
    const t = (i % 8) / 8;
    return i < 8 ? [t, 0] : i < 16 ? [1, t] : i < 24 ? [1 - t, 1] : [0, 1 - t];
  });
  const tailInside = curve([
    [0, 0.81],
    [0.2, 0.76],
    [0.45, 0.8],
    [0.72, 0.88],
    [1, 0.94],
  ]);
  const lampLow = 0.79;
  const lampHigh = 1.15;
  const tailStation = (height: number) => {
    const t = Math.max(0, Math.min(1, (height - 0.95) / 0.21));
    return -0.5 + 0.105 * t * t * (3 - 2 * t);
  };
  const tailRearPoint = (
    side: number,
    u: number,
    v: number,
    offset: number,
  ) => {
    const inside = tailInside(v);
    const fraction = inside + (1 - inside) * u;
    const height = lampLow + (lampHigh - lampLow) * v;
    const along = tailStation(height);
    const edge = flank(along, Math.min(height, belt(along)), side);
    const rise = Math.max(0, (height - 0.97) / 0.18);
    const outside = edge[0] - side * 0.13 * rise * rise;
    return [
      fraction * outside + side * offset * u ** 3,
      height - p.rideHeight,
      station(along) + 0.08 * (1 - v) - offset,
    ];
  };
  const tailSidePoint = (
    side: number,
    u: number,
    v: number,
    offset: number,
  ) => {
    const low = lampLow + (1.08 - lampLow) * u ** 1.5;
    const high = lampHigh + (1.08 - lampHigh) * u ** 1.5;
    const height = low + (high - low) * v;
    const along = tailStation(height) * (1 - u) - 0.36 * u;
    const edge = flank(along, Math.min(height, belt(along)), side, offset);
    const rise = Math.max(0, (height - 0.97) / 0.18);
    return [
      edge[0] - side * 0.13 * rise * rise,
      height - p.rideHeight,
      station(along) + (0.08 * (1 - v) - offset) * (1 - u) ** 2,
    ];
  };
  const stationParameter = (z: number) => {
    let low = -0.65,
      high = 0.65;
    for (let i = 0; i < 22; i++) {
      const mid = (low + high) / 2;
      if (station(mid) < z) low = mid;
      else high = mid;
    }
    return (low + high) / 2;
  };
  const flankParameter = (z: number) => {
    let low = -0.65,
      high = 0.65;
    for (let i = 0; i < 22; i++) {
      const mid = (low + high) / 2;
      if (edgeStation(mid) < z) low = mid;
      else high = mid;
    }
    return (low + high) / 2;
  };
  const bonnetSurface = (s: number, lateral: number) => [
    lateral * flank(s, belt(s), 1)[0],
    bonnet(s, lateral) - p.rideHeight,
    station(s) - frontCorner(s, lateral),
  ];
  const bonnetParameter = (x: number, z: number) => {
    let low = -0.65,
      high = 0.65;
    for (let i = 0; i < 22; i++) {
      const mid = (low + high) / 2,
        lateral = x / flank(mid, belt(mid), 1)[0];
      if (station(mid) - frontCorner(mid, lateral) < z) low = mid;
      else high = mid;
    }
    return (low + high) / 2;
  };
  const bonnetUv = ([x, , z]: number[]): PanelPoint => [
    x / p.width + 0.5,
    z / p.length + 0.5,
  ];
  const fasciaUv = (_end: number, [x, y]: number[]): PanelPoint => [
    x / p.width + 0.5,
    (y + p.rideHeight) / p.height,
  ];
  const bonnetPoint = (u: number, v: number) => {
    const x = (u - 0.5) * p.width,
      z = (v - 0.5) * p.length;
    const along = bonnetParameter(x, z),
      edge = flank(along, belt(along), 1)[0];
    return [x, bonnet(along, x / edge) - p.rideHeight, z];
  };
  const fasciaPoint = (end: number, u: number, v: number) => {
    const x = (u - 0.5) * p.width,
      height = v * p.height,
      along = end / 2;
    const edge = flank(along, Math.min(height, belt(along)), 1)[0];
    const t = x / edge,
      floor = floorAt(along);
    return fascia(end, t, (height - floor) / (bonnet(along, t) - floor));
  };
  const tailBoundaries = [-1, 1].map((side) => [
    ...Array.from({ length: 8 }, (_, i) => tailRearPoint(side, i / 8, 0, 0)),
    ...Array.from({ length: 8 }, (_, i) => tailSidePoint(side, i / 8, 0, 0)),
    ...Array.from({ length: 8 }, (_, i) =>
      tailSidePoint(side, 1 - i / 8, 1, 0),
    ),
    ...Array.from({ length: 8 }, (_, i) =>
      tailRearPoint(side, 1 - i / 8, 1, 0),
    ),
    ...Array.from({ length: 8 }, (_, i) =>
      tailRearPoint(side, 0, 1 - i / 8, 0),
    ),
  ]);
  const bonnetHoles = tailBoundaries.map((points) =>
    panelCutout(points, bonnetUv, true, true),
  );
  bonnetHoles.push(
    panelCutout(
      [
        [-0.405, -0.98],
        [-0.445, 0],
        [-0.405, 0.98],
        [0.21, 0.98],
        [0.26, 0],
        [0.21, -0.98],
      ].map(([s, t]) => [
        t * flank(s, belt(s), 1)[0],
        bonnet(s, t) - p.rideHeight,
        s * p.length,
      ]),
      bonnetUv,
    ),
  );
  const fasciaHoles: ReturnType<typeof panelCutout>[] = [];
  const rearFasciaHoles = [-1, 1].map((side) =>
    panelCutout(
      lampBoundary.map(([u, v]) => tailRearPoint(side, u, v, 0)),
      (point) => fasciaUv(-1, point),
      true,
      true,
    ),
  );

  const flankUv = ([, y, z]: number[]): PanelPoint => [
    z / p.length + 0.5,
    (y + p.rideHeight) / p.height,
  ];
  const sideHoles = [
    panelCutout(
      lampBoundary.map(([u, v]) => tailSidePoint(1, u, v, 0)),
      flankUv,
      true,
      true,
    ),
  ];

  for (const side of [-1, 1]) {
    const normal = new Vector3(side, 0, 0);
    panelWithCutouts(
      b,
      'focus-body-side',
      flankStations.length - 1,
      7,
      (u, v) => flank(flankParameter((u - 0.5) * p.length), v * p.height, side),
      side === 1
        ? sideHoles
        : [
            panelCutout(
              lampBoundary.map(([u, v]) => tailSidePoint(-1, u, v, 0)),
              flankUv,
              true,
              true,
            ),
          ],
      paint,
      normal,
      (u, v) =>
        sidePanelNormal(
          flank,
          flankParameter((u - 0.5) * p.length),
          v * p.height,
          side,
        ),
      (u, v) => flankUv(flank(...flankLayer(u, v), side)),
    );
    for (const [station, sweep] of [
      [-0.326, 0.026],
      [-0.091, 0.019],
      [0.195, -0.032],
    ])
      b.patch(
        'focus-door-gap',
        1,
        15,
        (u, v) => {
          const s = station + sweep * (1 - v) ** 2 + 0.0016 * u;
          const floor = Math.max(0.24, floorAt(s));
          return flank(s, floor + (belt(s) - floor - 0.027) * v, side, 0.0028);
        },
        dark,
        normal,
      );
    for (const s of [-0.277, -0.051]) {
      const position = flank(s, belt(s) - 0.09, side, 0.014);
      b.box(
        'focus-door-handle',
        position[0],
        position[1],
        position[2],
        0.024,
        0.025,
        0.116,
        paint,
      );
    }
    b.patch(
      'focus-rocker-trim',
      18,
      1,
      (u, v) => {
        const s =
          ((p.wheelbase - 2 * (p.wheelRadius + archClearance + 0.012)) /
            p.length) *
          (u - 0.5);
        return flank(s, floorAt(s) + 0.064 * v, side, 0.001);
      },
      dark,
      normal,
    );
  }

  panelWithCutouts(
    b,
    'focus-bonnet-and-belt',
    20,
    50,
    bonnetPoint,
    bonnetHoles,
    paint,
    Vector3.Up(),
    undefined,
    (u, v) => {
      const t = 2 * u - 1,
        along = v - 0.5;
      return bonnetUv(bonnetSurface(along, t));
    },
  );

  for (const end of [-1, 1]) {
    panelWithCutouts(
      b,
      'focus-bumper',
      20,
      9,
      (u, v) => fasciaPoint(end, u, v),
      end === 1 ? fasciaHoles : rearFasciaHoles,
      paint,
      new Vector3(0, 0, end),
      undefined,
      (u, v) => fasciaUv(end, fascia(end, 2 * u - 1, v)),
    );
  }
  const screenSweep = curve([
    [-0.455, 0.045],
    [-0.348, 0],
    [0.078, 0],
    [0.16, -0.016],
    [0.279, -0.055],
  ]);
  const canopyStation = (s: number, t: number) => s + screenSweep(s) * t * t;
  const roofCrown = curve([
    [-0.455, 0.078],
    [0.018, 0.078],
    [0.078, 0.05],
    [0.238, 0.005],
    [0.279, 0],
  ]);
  const rawCanopy = (s: number, t: number) => {
    const along = canopyStation(s, t);
    const height = Math.max(
      roof(s) - roofCrown(s) * t * t,
      bonnet(along, t * 0.8),
    );
    return [
      halfWidth * roofWidth(s) * t,
      height - p.rideHeight,
      station(along),
    ];
  };
  const canopy = (s: number, t: number) =>
    rawCanopy(
      s,
      Math.max(-1 + ROOF_SHOULDER_INSET, Math.min(1 - ROOF_SHOULDER_INSET, t)),
    );
  for (const [start, end, material] of [
    [-0.455, -0.452, paint],
    [-0.452, -0.348, glass],
    [-0.348, 0.078, paint],
    [0.078, 0.238, glass],
    [0.238, 0.279, paint],
  ] as const) {
    if (material === glass) {
      canopyWindow(
        b,
        'focus-roof-and-windows',
        start,
        end,
        canopy,
        18,
        start > 0
          ? (v) => 0.79 + 0.18 * v - 0.025 * (2 * v - 1) ** 8
          : undefined,
      );
      continue;
    }
    b.patch(
      'focus-roof-and-windows',
      18,
      end - start < 0.03 ? 2 : 12,
      (u, v) => canopy(start + (end - start) * v, 2 * u - 1),
      material,
      Vector3.Up(),
    );
  }

  for (const side of [-1, 1]) {
    const normal = new Vector3(side, 0, 0);
    const sideWindow = (s: number, rise: number) => {
      const [x, y, z] = rawCanopy(s, side);
      const along = canopyStation(s, side);
      const foot = halfWidth * width(along) * 0.902 * side;
      const base = bonnet(along, 0.902 / 0.95) - p.rideHeight;
      return [foot + (x - foot) * rise, base + (y - base) * rise, z];
    };
    type SidePoint = [number, number];
    const pane = (
      name: string,
      outline: SidePoint[],
      holes: SidePoint[][],
      material: typeof paint,
    ) => {
      const points = [...outline, ...holes.flat()];
      let nextHole = outline.length;
      const starts = holes.map((hole) => {
        const index = nextHole;
        nextHole += hole.length;
        return index;
      });
      const triangles = earcut(points.flat(), starts);
      const positions: number[] = [],
        indices: number[] = [];
      const byPoint = new Map<string, number>();
      const vertex = (point: SidePoint) => {
        const key = point.map((value) => value.toFixed(7)).join('/');
        const old = byPoint.get(key);
        if (old !== undefined) return old;
        const index = positions.length / 3;
        byPoint.set(key, index);
        const position = sideWindow(
          point[0],
          material === paint
            ? Math.min(point[1], 1 - ROOF_SHOULDER_INSET)
            : point[1],
        );
        if (material === glass) position[0] -= side * 0.012;
        positions.push(...position);
        return index;
      };
      const mid = (a: SidePoint, b: SidePoint): SidePoint => [
        (a[0] + b[0]) / 2,
        (a[1] + b[1]) / 2,
      ];
      for (let i = 0; i < triangles.length; i += 3) {
        const [a, b, c] = triangles
          .slice(i, i + 3)
          .map((index) => points[index]);
        const ab = mid(a, b),
          bc = mid(b, c),
          ca = mid(c, a);
        const turn =
          (b[0] - a[0]) * (c[1] - a[1]) - (b[1] - a[1]) * (c[0] - a[0]);
        for (const tri of [
          [a, ab, ca],
          [ab, b, bc],
          [ab, bc, ca],
          [ca, bc, c],
        ]) {
          if (turn * side < 0) tri.reverse();
          indices.push(...tri.map(vertex));
        }
      }
      b.surface(name, positions, indices, material);
    };
    const edgeStations = Array.from(
      { length: 18 },
      (_, i) => -0.455 + (0.734 * i) / 17,
    );
    const perimeter: SidePoint[] = [
      ...edgeStations.map((station): SidePoint => [station, 0]),
      ...edgeStations
        .slice()
        .reverse()
        .map((station): SidePoint => [station, 1]),
    ];
    pane('focus-window-frame', perimeter, sideGlassContours, paint);
    for (const contour of sideGlassContours)
      pane('focus-side-window', contour, [], glass);
    for (const contour of sideGlassContours)
      for (let i = 0; i < contour.length; i++) {
        const a = contour[i],
          c = contour[(i + 1) % contour.length];
        b.patch(
          'focus-window-reveal',
          1,
          1,
          (u, v) => {
            const position = sideWindow(
              a[0] + (c[0] - a[0]) * u,
              a[1] + (c[1] - a[1]) * u,
            );
            position[0] -= side * 0.012 * v;
            return position;
          },
          dark,
          normal,
        );
      }
    const shoulderPoint = (u: number, v: number) =>
      roofShoulderPoint(rawCanopy, sideWindow, -0.455 + 0.734 * u, side, v);
    const shoulderNormal = new Vector3(side, 1, 0);
    b.patch(
      'focus-roof-shoulder',
      32,
      2,
      shoulderPoint,
      paint,
      shoulderNormal,
      (u, v) => {
        const step = 0.0001;
        const along = Vector3.FromArray(shoulderPoint(u + step, v)).subtract(
          Vector3.FromArray(shoulderPoint(u - step, v)),
        );
        const across = Vector3.FromArray(shoulderPoint(u, v + step)).subtract(
          Vector3.FromArray(shoulderPoint(u, v - step)),
        );
        const result = Vector3.Cross(along, across).normalize();
        return Vector3.Dot(result, shoulderNormal) < 0
          ? result.negate()
          : result;
      },
    );
    b.patch(
      'focus-window-sill',
      32,
      1,
      (u, v) => sideWindow(-0.455 + 0.734 * u, -0.04 + 0.064 * v),
      paint,
      normal,
    );
    for (const pillar of [
      [
        [-0.0466, 0.948],
        [-0.078, 0.966],
        [-0.0766, 0.063],
        [-0.039, 0.05],
      ],
      [
        [-0.2032, 0.891],
        [-0.2335, 0.8],
        [-0.2575, 0.032],
        [-0.2265, 0.058],
      ],
    ] as SidePoint[][]) {
      const points = pillar.map(([station, rise]) => {
        const position = sideWindow(station, rise);
        position[0] += side * 0.003;
        return position;
      });
      b.panel('focus-black-pillar', points, dark, normal);
    }
    const mirrorBase = (s: number, rise: number) => {
      const position = sideWindow(s, rise);
      position[0] += side * 0.003;
      return position;
    };
    b.panel(
      'focus-mirror-base',
      [mirrorBase(0.16, 0), mirrorBase(0.126, 0), mirrorBase(0.145, 0.45)],
      dark,
      normal,
    );
    const mirrorStart = mirrorBase(0.145, 0.32);
    mirrorStart[0] -= side * 0.014;
    mirrorBridge(
      b,
      'focus-mirror-stalk',
      mirrorStart,
      [side * (halfWidth - 0.021), 1.04 - p.rideHeight, 0.147 * p.length],
      paint,
    );
    const mirror = b.patch(
      'focus-mirror',
      12,
      6,
      (u, v) => {
        const around = -2 * Math.PI * u;
        const rise = Math.PI * v;
        return [
          side *
            (halfWidth + 0.0095 + 0.084 * Math.sin(rise) * Math.cos(around)),
          1.04 - p.rideHeight + 0.074 * Math.cos(rise),
          0.147 * p.length + 0.053 * Math.sin(rise) * Math.sin(around),
        ];
      },
      paint,
      Vector3.Zero(),
      (u, v) =>
        new Vector3(
          (side * Math.sin(Math.PI * v) * Math.cos(-2 * Math.PI * u)) / 0.084,
          Math.cos(Math.PI * v) / 0.074,
          (Math.sin(Math.PI * v) * Math.sin(-2 * Math.PI * u)) / 0.053,
        ).normalize(),
    );
    const mirrorPositions = mirror.getVerticesData('position')!;
    const mirrorIndices = mirror.getIndices()!;
    const nondegenerate: number[] = [];
    for (let i = 0; i < mirrorIndices.length; i += 3) {
      const face = Array.from(mirrorIndices.slice(i, i + 3));
      const [a, c, d] = face.map((index) =>
        Vector3.FromArray(mirrorPositions, index * 3),
      );
      if (Vector3.Cross(c.subtract(a), d.subtract(a)).lengthSquared() > 1e-16)
        nondegenerate.push(...face);
    }
    mirror.setIndices(nondegenerate);
    for (const z of [-0.65, 0.05])
      b.box(
        'focus-seat',
        side * 0.295,
        0.69 - p.rideHeight,
        z,
        0.36,
        0.49,
        0.22,
        dark,
      );
  }

  const frontNormal = new Vector3(0, 0, 1),
    rearNormal = new Vector3(0, 0, -1);
  b.patch(
    'focus-lower-grille',
    16,
    5,
    (u, v) => fascia(1, (2 * u - 1) * (0.43 + 0.1 * v), 0.13 + 0.57 * v, 0.005),
    dark,
    frontNormal,
  );
  b.patch(
    'focus-upper-grille',
    14,
    3,
    (u, v) =>
      fascia(1, (2 * u - 1) * (0.52 - 0.04 * v), 0.78 + 0.09 * v, 0.005),
    dark,
    frontNormal,
  );
  for (const side of [-1, 1])
    b.patch(
      'focus-side-intake',
      9,
      5,
      (u, v) =>
        fascia(
          1,
          side * (0.49 + 0.1 * v + (0.34 * (1 - v) + 0.035 * v) * u),
          0.13 + 0.57 * v,
          0.006,
        ),
      dark,
      frontNormal,
    );
  b.patch(
    'focus-liftgate-plate',
    12,
    3,
    (u, v) => fascia(-1, 0.61 * (u - 0.5), 0.55 + 0.135 * v, 0.009),
    alloy,
    rearNormal,
  );

  const lamps: Mesh[] = [],
    brakeLights: Mesh[] = [],
    indicators: [Mesh[], Mesh[]] = [[], []];
  for (const side of [-1, 1]) {
    lamps.push(...buildFocusHeadlight(b, side));

    const tailRear = (u: number, v: number, offset: number) =>
      tailRearPoint(side, u, v, offset);
    const sideNormal = new Vector3(side, 0, 0);
    const tailSide = (u: number, v: number, offset: number) =>
      tailSidePoint(side, u, v, offset);
    lamps.push(
      b.patch(
        'focus-tail-rear-cover',
        10,
        9,
        (u, v) => tailRear(u, v, 0.009),
        rear,
        rearNormal,
      ),
    );
    lamps.push(
      b.patch(
        'focus-tail-wing-cover',
        12,
        5,
        (u, v) => tailSide(u, v, 0.009),
        rear,
        sideNormal,
      ),
    );
    b.patch(
      'focus-tail-clear-band',
      8,
      1,
      (u, v) => tailRear(0.12 + 0.88 * u, 0.392 + 0.173 * v, 0.014),
      alloy,
      rearNormal,
    );
    b.patch(
      'focus-tail-wing-clear-band',
      7,
      1,
      (u, v) => tailSide(0.58 * u, 0.392 + 0.173 * v, 0.014),
      alloy,
      sideNormal,
    );
    brakeLights.push(
      b.patch(
        'focus-low-stop-segment',
        7,
        2,
        (u, v) => tailRear(0.14 + 0.73 * u, 0.085 + 0.224 * v, 0.017),
        brake,
        rearNormal,
      ),
    );
    indicators[side < 0 ? 0 : 1].push(
      b.patch(
        'focus-indicator',
        7,
        1,
        (u, v) => tailRear(0.18 + 0.71 * u, 0.423 + 0.109 * v, 0.018),
        amber,
        rearNormal,
      ),
    );

    for (let edge = 0; edge < 4; edge++)
      b.patch(
        'focus-bumper-reflector-housing',
        edge % 2 === 0 ? 9 : 2,
        1,
        (t, depth) => {
          const uv =
            edge === 0
              ? [t, 0]
              : edge === 1
                ? [1, t]
                : edge === 2
                  ? [1 - t, 1]
                  : [0, 1 - t];
          return fascia(
            -1,
            side * (0.66 + 0.22 * uv[0]),
            0.129 + 0.047 * uv[1] + 0.042 * uv[0],
            0.009 * depth,
          );
        },
        dark,
        rearNormal,
      );
    b.patch(
      'focus-fog-lamp-housing',
      20,
      1,
      (t, depth) => {
        const angle = 2 * Math.PI * t;
        return fascia(
          1,
          side * (0.823 + 0.075 * Math.cos(angle)),
          0.213 + 0.047 * Math.sin(angle),
          0.01 * depth,
        );
      },
      dark,
      frontNormal,
    );
    b.patch(
      'focus-bumper-reflector',
      9,
      2,
      (u, v) =>
        fascia(
          -1,
          side * (0.66 + 0.22 * u),
          0.129 + 0.047 * v + 0.042 * u,
          0.009,
        ),
      rear,
      rearNormal,
    );
    b.patch(
      'focus-hatch-shutline',
      2,
      11,
      (u, v) =>
        fascia(
          -1,
          side * (0.325 + 0.284 * Math.sin((v * Math.PI) / 2) + 0.006 * u),
          0.39 + 0.57 * v,
          0.004,
        ),
      dark,
      rearNormal,
    );
    b.panel(
      'focus-fog-lamp',
      Array.from({ length: 20 }, (_, i) => {
        const angle = (i * Math.PI) / 10;
        return fascia(
          1,
          side * (0.823 + 0.075 * Math.cos(angle)),
          0.213 + 0.047 * Math.sin(angle),
          0.01,
        );
      }),
      lens,
      frontNormal,
    );
  }

  b.patch(
    'focus-lower-rear-valance',
    20,
    4,
    (u, v) => {
      const t = 2 * u - 1;
      return fascia(-1, 0.964 * t, 0.036 + (0.121 + 0.032 * t * t) * v, 0.006);
    },
    dark,
    rearNormal,
  );
  const rearWiper = b.box(
    'focus-rear-wiper',
    -0.07,
    canopy(-0.448, 0)[1] + 0.006,
    station(-0.449),
    0.6,
    0.016,
    0.023,
    dark,
  );
  rearWiper.rotation.y = -0.11;

  const rearSpoiler = new TransformNode(
    b.root.name + '-rear-spoiler',
    b.root.getScene(),
  );
  rearSpoiler.parent = b.root;
  const mount = -0.364;
  rearSpoiler.position.set(0, roof(mount) - p.rideHeight, station(mount));
  const spoilerMountHeight = (x: number, localZ: number) => {
    const z = rearSpoiler.position.z + localZ;
    let s = stationParameter(z);
    for (let i = 0; i < 7; i++) {
      const t = x / (halfWidth * roofWidth(s));
      s -= (canopy(s, t)[2] - z) / p.length;
    }
    return (
      canopy(s, x / (halfWidth * roofWidth(s)))[1] - rearSpoiler.position.y
    );
  };
  const sport = tuning.rearSpoiler === 'sport';
  for (const skin of [-1, 1]) {
    b.patch(
      'focus-liftgate-spoiler',
      18,
      6,
      (u, v) => {
        const t = 2 * u - 1;
        const x = t * (sport ? 0.69 : 0.62);
        const frontZ = (sport ? 0.07 : 0.06) + 0.051 * t * t;
        const back = -0.031 * t * t + (sport ? 0.082 : 0);
        const front = spoilerMountHeight(x, frontZ) + 0.004 * skin;
        return [
          x,
          back * (1 - v) +
            front * v +
            (0.019 + 0.008 * skin) * Math.sin(Math.PI * v),
          (sport ? -0.23 : -0.15) * (1 - v) + frontZ * v,
        ];
      },
      paint,
      new Vector3(0, skin, 0),
    ).parent = rearSpoiler;
  }
  carveFocusHeadlights(b, FOCUS_HEADLIGHT_CUTTERS);
  return {
    lamps,
    brakeLights,
    indicators,
    rearSpoiler,
    frontLampY: 0.8 - p.rideHeight,
    rearLampY: 1.01 - p.rideHeight,
  };
}
