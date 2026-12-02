import { TransformNode, Vector3, type Mesh } from '@babylonjs/core';
import { buildRx7ASpecWing } from './rx7-aspec-wing';
import { buildRx7OemWing } from './rx7-oem-wing';
import { rx7SurfaceNormal } from './rx7-surface';
import { rx7CanopyCoachwork } from './rx7-canopy-frame';
import { buildRx7FogLights } from './rx7-fog-lights';
import { rx7DeckHeight, rx7DeckStrip } from './rx7-deck-surface';
import {
  buildRx7FrontBumper,
  RX7_BUMPER_LAMP,
  rx7BumperLampUV,
  rx7BumperLampContour,
} from './rx7-front-bumper';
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

const haunch = curve([
  [-0.5, 0.76],
  [-0.47, 0.91],
  [-0.39, 0.998],
  [-0.29, 1],
  [-0.14, 0.94],
  [0.08, 0.89],
  [0.22, 0.91],
  [0.29, 0.995],
  [0.373, 0.994],
  [0.43, 0.982],
  [0.5, 0.966],
]);
const shoulder = curve([
  [-0.525, 0.835],
  [-0.475, 0.835],
  [-0.44, 0.835],
  [-0.34, 0.81],
  [-0.24, 0.79],
  [-0.08, 0.81],
  [0.14, 0.77],
  [0.23, 0.745],
  [0.286, 0.746],
  [0.343, 0.73],
  [0.407, 0.7],
  [0.465, 0.65],
  [0.486, 0.638],
  [0.5, 0.632],
]);
const roof = curve([
  [-0.426, 0.88],
  [-0.365, 0.955],
  [-0.28, 1.1],
  [-0.2, 1.195],
  [-0.14, 1.229],
  [-0.08, 1.231],
  [-0.025, 1.215],
  [0.022, 1.105],
  [0.066, 1.002],
  [0.15, 0.805],
]);
const cabin = curve([
  [-0.43, 0.82],
  [-0.3, 0.8],
  [-0.145, 0.69],
  [-0.065, 0.716],
  [0.04, 0.745],
  [0.15, 0.85],
]);
const sill = curve([
  [-0.5, 0.295],
  [-0.46, 0.263],
  [-0.37, 0.18],
  [-0.2, 0.15],
  [0.12, 0.15],
  [0.36, 0.16],
  [0.5, 0.148],
]);
const deckCrown = curve([
  [-0.5, 0.035],
  [-0.42, 0.025],
  [-0.34, 0.075],
  [-0.2, 0.075],
  [-0.08, 0.06],
  [0.1, 0.035],
  [0.27, 0.038],
  [0.5, 0.058],
]);
const frontInset = curve([
  [0.365, 0],
  [0.44, 0.115],
  [0.5, 0.212],
]);
const glassLowerEdge = curve([
  [0, 0.22],
  [0.067, 0.07],
  [0.25, 0.065],
  [0.76, 0.072],
  [1, 0.055],
]);
const glassUpperEdge = curve([
  [0, 0.22],
  [0.062, 0.7],
  [0.17, 0.947],
  [0.43, 0.925],
  [0.66, 0.81],
  [0.88, 0.55],
  [1, 0.055],
]);

export function buildSportCoupe(
  b: Coachwork,
  tuning: VehicleTuning,
  racing: boolean,
): CoachworkParts {
  const {
    profile: p,
    paint,
    dark,
    alloy,
    glass,
    lens,
    front,
    rear,
    brake,
    amber,
  } = b;
  const halfWidth = p.width / 2;
  const deck = (s: number, t: number) =>
    shoulder(s) + deckCrown(s) * Math.sqrt(Math.max(0, 1 - t * t));
  const station = (s: number) => s * p.length - frontInset(s);
  const sidePoint = (s: number, height: number, side: number, offset = 0) => {
    const t = (height - sill(s)) / (shoulder(s) - sill(s));
    const x =
      side *
      (halfWidth *
        haunch(s) *
        (1 -
          0.1 * (1 - t) ** 3 -
          0.04 * t ** 5 +
          0.01 * Math.sin(Math.PI * t)) +
        offset);
    return [x, height - p.rideHeight, station(s) - nosePlanRecess(s, x)];
  };
  const top = (s: number, t: number) => [
    t * halfWidth * haunch(s) * 0.96,
    deck(s, t) - p.rideHeight,
    station(s) - nosePlanRecess(s, t * halfWidth * haunch(s) * 0.96),
  ];
  const archClearance = 0.026;
  const floorAt = (s: number) =>
    wheelArchFloor(p, s * p.length, sill(s), archClearance);
  const bumperCorner = 0.421;
  const bumperSweep = curve([
    [0, 0.5],
    [0.48, 0.5],
    [0.7, 0.495],
    [0.87, 0.49],
    [0.92, 0.477],
    [0.96, 0.451],
    [1, bumperCorner],
  ]);
  const frontStation = (t: number) => bumperSweep(Math.abs(t));
  const rearStation = (t: number) => -0.511 + 0.032 * t * t;
  const nosePlanRecess = (s: number, x: number) => {
    const along = Math.max(0, Math.min(1, (s - 0.35) / 0.15));
    const t = Math.max(0, Math.min(1, Math.abs(x) / (halfWidth * 0.96)));
    const correction =
      station(frontStation(t)) - station(0.5) + 0.34 * t * t - 0.105 * t ** 6;
    return Math.max(0, correction) * along * along * (3 - 2 * along);
  };
  const flankStations = wheelArchStations(
    p,
    rearStation(1) * p.length,
    bumperCorner * p.length,
    archClearance,
  );
  const flankLayer = (u: number, v: number): [number, number] => {
    const s =
      flankStations[Math.round(u * (flankStations.length - 1))] / p.length;
    const floor = floorAt(s);
    return [s, floor + (shoulder(s) - floor) * v];
  };

  for (const side of [-1, 1]) {
    const normal = new Vector3(side, 0, 0);
    b.patch(
      'coupe-quarter-panels',
      flankStations.length - 1,
      7,
      (u, v) => sidePoint(...flankLayer(u, v), side),
      paint,
      normal,
      (u, v) => sidePanelNormal(sidePoint, ...flankLayer(u, v), side),
    );
    b.patch(
      'coupe-door-gap',
      1,
      15,
      (u, v) => {
        const s = -0.17 + 0.217 * (1 - v) ** 3 + 0.0017 * u;
        return sidePoint(s, 0.261 + (shoulder(s) - 0.279) * v, side, 0.0035);
      },
      dark,
      normal,
    );
    if (racing) {
      b.patch(
        'coupe-number-panel',
        6,
        4,
        (u, v) => sidePoint(-0.1 + 0.14 * u, 0.45 + 0.23 * v, side, 0.005),
        alloy,
        normal,
      );
      b.patch(
        'coupe-number',
        2,
        3,
        (u, v) => sidePoint(-0.033 + 0.018 * u, 0.477 + 0.18 * v, side, 0.007),
        dark,
        normal,
      );
    }
  }
  const deckPoint = (u: number, v: number) => {
    const t = 2 * u - 1;
    const start = rearStation(t);
    return top(start + (frontStation(t) - start) * v, t);
  };
  const deckMesh = b.patch(
    'coupe-decks',
    20,
    44,
    deckPoint,
    paint,
    Vector3.Up(),
    (u, v) => rx7SurfaceNormal(deckPoint, u, v, Vector3.Up()),
  );
  const deckHeight = rx7DeckHeight(deckMesh);

  const screenSweep = curve([
    [-0.426, 0.055],
    [-0.3, 0.014],
    [-0.164, 0],
    [-0.04, 0],
    [0.04, -0.01],
    [0.14, -0.048],
    [0.15, -0.053],
  ]);
  const canopyStation = (s: number, t: number) => s + screenSweep(s) * t * t;
  const canopyDrop = curve([
    [-0.43, 0.015],
    [-0.37, 0.095],
    [-0.3, 0.16],
    [-0.218, 0.125],
    [-0.16, 0.085],
    [0.15, 0.085],
  ]);
  const canopyTop = (s: number, t: number) => {
    const along = canopyStation(s, t);
    const body = deck(along, (t * cabin(s)) / (haunch(along) * 0.96)) + 0.008;
    const crownBlend = (value: number) => {
      const a = Math.max(0, Math.min(1, value));
      return a * a * (3 - 2 * a);
    };
    const rearCrown =
      crownBlend((s + 0.36) / 0.1) * crownBlend((-s - 0.16) / 0.058);
    const cap =
      roof(along) - canopyDrop(s) * t * t * (1 - rearCrown + rearCrown * t * t);
    const height =
      Math.max(body, cap) +
      Math.max(0, 0.02 - Math.abs(body - cap)) ** 2 / 0.08;
    return [t * halfWidth * cabin(s), height - p.rideHeight, along * p.length];
  };
  const rearScreenWidth = (v: number) =>
    0.94 - 0.04 * v - 0.025 * (2 * v - 1) ** 6;
  const rearScreen = (s: number, t: number) => {
    const start = -0.408,
      end = -0.208;
    const v = (s - start) / (end - start);
    const ease = (value: number) => {
      const a = Math.max(0, Math.min(1, value));
      return a * a * (3 - 2 * a);
    };
    const along = ease(v / 0.04) * ease((1 - v) / 0.04);
    const width = rearScreenWidth(Math.max(0, Math.min(1, (v - 0.04) / 0.92)));
    const across =
      Math.abs(t) <= width ? 1 : 1 - ease((Math.abs(t) - width) / (1 - width));
    const weight = along * across;
    const point = canopyTop(s, t);
    point[1] -= 0.014 * weight;
    point[2] -= 0.015 * weight;
    return point;
  };
  const frontScreenWidth = curve([
    [0, 0.68],
    [0.08, 0.76],
    [0.22, 0.86],
    [0.6, 0.96],
    [1, 0.99],
  ]);
  const frontScreen = (s: number, t: number) => {
    const start = -0.04,
      end = 0.14;
    const innerStart = start + (end - start) * 0.04;
    const innerEnd = end - (end - start) * 0.04;
    const ease = (value: number) => {
      const v = Math.max(0, Math.min(1, value));
      return v * v * (3 - 2 * v);
    };
    const v = Math.max(
      0,
      Math.min(1, (s - innerStart) / (innerEnd - innerStart)),
    );
    const width = frontScreenWidth(v);
    const bow =
      s < innerStart
        ? 0.024 * ease((s - start) / (innerStart - start))
        : s > innerEnd
          ? -0.02 * (1 - ease((s - innerEnd) / (end - innerEnd)))
          : 0.024 - 0.044 * ease(v);
    const shape = Math.max(0, 1 - (t / width) ** 2) ** 2;
    const point = canopyTop(s + bow * shape, t);
    const along =
      ease((s - start) / (innerStart - start)) *
      ease((end - s) / (end - innerEnd));
    const across =
      Math.abs(t) <= width ? 1 : 1 - ease((Math.abs(t) - width) / (1 - width));
    point[1] -= 0.03 * along * across;
    point[2] += 0.012 * along * across;
    return point;
  };
  for (const [start, end, material] of [
    [-0.426, -0.408, paint],
    [-0.408, -0.208, glass],
    [-0.208, -0.04, paint],
    [-0.04, 0.14, glass],
    [0.14, 0.15, paint],
  ] as const) {
    if (material === glass) {
      canopyWindow(
        rx7CanopyCoachwork(b, end < 0 ? 0.016 : 0.004),
        'coupe-canopy',
        start,
        end,
        end < 0 ? rearScreen : frontScreen,
        16,
        end < 0 ? rearScreenWidth : frontScreenWidth,
      );
      continue;
    }
    const surface = (u: number, v: number) =>
      canopyTop(start + (end - start) * v, 2 * u - 1);
    b.patch(
      'coupe-canopy',
      16,
      end - start < 0.03 ? 2 : 12,
      surface,
      material,
      Vector3.Up(),
      (u, v) => rx7SurfaceNormal(surface, u, v, Vector3.Up()),
    );
  }

  for (const side of [-1, 1]) {
    const point = (s: number, rise: number) => {
      const [x, y, z] = canopyTop(s, side);
      const along = canopyStation(s, side);
      const foot = halfWidth * Math.min(cabin(s) + 0.11, haunch(along) * 0.96);
      const base =
        deck(along, foot / (halfWidth * haunch(along) * 0.96)) - p.rideHeight;
      return [
        side * foot + (x - side * foot) * rise,
        base + (y - base) * rise,
        z,
      ];
    };
    const normal = new Vector3(side, 0, 0);
    const start = -0.192,
      end = 0.146;
    for (const [a, bound] of [
      [-0.426, start],
      [end, 0.15],
    ]) {
      b.patch(
        'coupe-quarter-pillar',
        9,
        3,
        (u, v) => point(a + (bound - a) * u, v),
        paint,
        normal,
      );
    }
    const glassRim = (u: number) => [glassLowerEdge(u), glassUpperEdge(u)];
    const sideGlass = (u: number, rise: number, offset = 0) => {
      const vertex = point(start + (end - start) * u, rise);
      vertex[0] += side * offset;
      return vertex;
    };
    b.patch(
      'coupe-window-belt',
      25,
      1,
      (u, v) => sideGlass(u, glassRim(u)[0] * v),
      paint,
      normal,
    );
    b.patch(
      'coupe-window-frame',
      25,
      1,
      (u, v) => sideGlass(u, glassRim(u)[1] + (1 - glassRim(u)[1]) * v),
      paint,
      normal,
    );
    b.patch(
      'coupe-window-seal',
      25,
      1,
      (u, v) => {
        const [low, high] = glassRim(u);
        return sideGlass(u, low + (high - low) * v, 0.001);
      },
      dark,
      normal,
    );
    b.patch(
      'coupe-side-window',
      23,
      1,
      (u, v) => {
        const station = 0.015 + 0.97 * u;
        const [low, high] = glassRim(station);
        return sideGlass(station, low + (high - low) * (0.05 + 0.9 * v), 0.003);
      },
      glass,
      normal,
    );
    b.patch(
      'coupe-mirror-base',
      12,
      1,
      (u, v) => {
        const angle = -2 * Math.PI * u;
        const position = point(
          0.045 + 0.012 * v * Math.cos(angle),
          0.05 + 0.055 * v * Math.sin(angle),
        );
        position[0] += side * 0.003;
        return position;
      },
      dark,
      normal,
    );
    const mirrorStart = point(0.045, 0.05);
    mirrorStart[0] -= side * 0.012;
    mirrorBridge(
      b,
      'coupe-mirror-stalk',
      mirrorStart,
      [
        side * (halfWidth * 1.006 - 0.04),
        0.89 - p.rideHeight,
        0.043 * p.length,
      ],
      paint,
    );
    b.patch(
      'mirror',
      12,
      4,
      (u, v) => {
        const around = -2 * Math.PI * u;
        const rise = Math.PI * v;
        return [
          side *
            (halfWidth * 1.006 + 0.085 * Math.sin(rise) * Math.cos(around)),
          0.89 - p.rideHeight + 0.055 * Math.cos(rise),
          0.043 * p.length + 0.105 * Math.sin(rise) * Math.sin(around),
        ];
      },
      paint,
      Vector3.Zero(),
      (u, v) =>
        new Vector3(
          (side * Math.sin(Math.PI * v) * Math.cos(-2 * Math.PI * u)) / 0.085,
          Math.cos(Math.PI * v) / 0.055,
          (Math.sin(Math.PI * v) * Math.sin(-2 * Math.PI * u)) / 0.105,
        ).normalize(),
    );
    b.box(
      'seat',
      side * 0.3,
      0.53 - p.rideHeight,
      -0.23,
      0.37,
      0.46,
      0.2,
      dark,
    );
  }

  const fascia = (end: number, t: number, v: number, offset = 0) => {
    const s = end === 1 ? frontStation(t) : rearStation(t);
    const floor = floorAt(s);
    const h = floor + (deck(s, t) - floor) * v;
    const [sideX] = sidePoint(s, shoulder(s) + (h - shoulder(s)) * t ** 4, 1);
    const bulge = Math.max(0, Math.sin(Math.PI * v));
    const crown =
      end === 1
        ? 0.105 * Math.max(0, Math.sin(Math.PI * v ** 3)) ** 0.62 * (1 - t ** 6)
        : 0.074 * bulge * (1 - t * t);
    const lowerTaper = (end === 1 ? 0.023 : 0.099) * (1 - v) ** 3 * (1 - t * t);
    const intakeRecess =
      end === 1
        ? 0.019 *
          Math.max(0, 1 - (t / 0.63) ** 8) *
          Math.exp(-(((v - 0.24) / 0.19) ** 4))
        : 0;
    return [
      sideX * t,
      h - p.rideHeight,
      station(s) +
        end * (crown - intakeRecess - lowerTaper + offset) -
        nosePlanRecess(s, sideX * t),
    ];
  };
  buildRx7FrontBumper(b, (t, v) => fascia(1, t, v));
  for (const end of [-1])
    b.patch(
      'coupe-bumper',
      20,
      8,
      (u, v) => fascia(end, 2 * u - 1, v),
      paint,
      new Vector3(0, 0, end),
      (u, v) =>
        rx7SurfaceNormal(
          (a, c) => fascia(end, 2 * a - 1, c),
          u,
          v,
          new Vector3(0, 0, end),
        ),
    );

  const nose = new Vector3(0, 0, 1);
  b.patch(
    'coupe-centre-intake',
    14,
    5,
    (u, v) =>
      fascia(
        1,
        (2 * u - 1) * (0.465 + 0.04 * v),
        0.33 + (v - 0.5) * 0.6 * (0.82 + 0.18 * Math.sin(Math.PI * u)),
        0.026,
      ),
    dark,
    nose,
  );
  for (const side of [-1, 1])
    b.patch(
      'coupe-side-intake',
      10,
      5,
      (u, v) =>
        fascia(
          1,
          side * (0.67 + 0.268 * u - 0.01 * v),
          0.04 + 0.55 * v * (0.85 + 0.15 * Math.sin(Math.PI * u)) - 0.01 * u,
          0.026,
        ),
      dark,
      nose,
    );
  b.patch(
    'coupe-splitter',
    18,
    3,
    (u, v) => {
      const t = 1.99 * (u - 0.5);
      const point = fascia(1, t, 0.014 + 0.054 * v, 0.025);
      point[0] += 0.026 * t ** 3 * (1 - v);
      return point;
    },
    dark,
    nose,
  );
  b.patch(
    'coupe-front-plate-recess',
    8,
    4,
    (u, v) => fascia(1, 0.55 * (u - 0.5), 0.58 + 0.38 * v, 0.0015),
    dark,
    nose,
  );
  b.patch(
    'coupe-bonnet-leading-seam',
    28,
    1,
    (u, v) => {
      const t = 1.85 * (u - 0.5);
      const point = top(frontStation(t) - 0.022 + 0.0017 * v, t);
      point[1] = deckHeight(point[0], point[2], point[1]) + 0.0018;
      return point;
    },
    dark,
    Vector3.Up(),
  );

  const lamps: Mesh[] = [],
    brakeLights: Mesh[] = [],
    indicators: [Mesh[], Mesh[]] = [[], []];
  if (tuning.frontFogLights)
    lamps.push(
      ...buildRx7FogLights(b, (t, v, offset) => fascia(1, t, v, offset)),
    );
  const rearNormal = new Vector3(0, 0, -1);
  const rearSkin = (x: number, h: number, offset = 0) => {
    let low = 0,
      high = 1.15;
    for (let i = 0; i < 24; i++) {
      const t = (low + high) / 2;
      const s = rearStation(t),
        floor = floorAt(s);
      const point = fascia(-1, t, (h - floor) / (deck(s, t) - floor));
      if (point[0] < Math.abs(x)) low = t;
      else high = t;
    }
    const t = (Math.sign(x) * (low + high)) / 2;
    const s = rearStation(t),
      floor = floorAt(s);
    return fascia(-1, t, (h - floor) / (deck(s, t) - floor), 0.008 + offset);
  };
  const tailPanel = (u: number, v: number, offset = 0) => {
    const t = 2 * u - 1;
    const turn = Math.max(0, Math.min(1, (Math.abs(t) - 0.38) / 0.16));
    const low = 0.798 - 0.115 * turn * turn * (3 - 2 * turn);
    const high = 0.87 - 0.1 * t * t - 0.045 * t ** 20;
    return rearSkin(0.8 * t, low + (high - low) * v, offset);
  };
  b.patch(
    'coupe-tinted-tail-panel',
    32,
    6,
    tailPanel,
    dark,
    rearNormal,
    (u, v) => rx7SurfaceNormal(tailPanel, u, v, rearNormal),
  );
  for (const edge of [0, 1]) {
    b.patch(
      'coupe-taillight-housing-return',
      32,
      1,
      (u, v) => tailPanel(u, edge, -0.01 * v),
      dark,
      new Vector3(0, edge ? 1 : -1, 0),
    );
    b.patch(
      'coupe-taillight-housing-end',
      1,
      6,
      (u, v) => tailPanel(edge, v, -0.01 * u),
      dark,
      new Vector3(edge ? 1 : -1, 0, 0),
    );
  }

  const disc = (
    id: string,
    x: number,
    h: number,
    rx: number,
    ry: number,
    project: (x: number, h: number) => number[],
    material: typeof paint,
    normal: Vector3,
  ) =>
    b.panel(
      id,
      Array.from({ length: id === 'coupe-stop' ? 16 : 20 }, (_, index) => {
        const angle = (index * 2 * Math.PI) / (id === 'coupe-stop' ? 16 : 20);
        return project(x + rx * Math.cos(angle), h + ry * Math.sin(angle));
      }),
      material,
      normal,
    );

  b.patch(
    'coupe-diffuser',
    16,
    3,
    (u, v) => fascia(-1, 1.52 * (u - 0.5), 0.053 + 0.081 * v, 0.006),
    dark,
    rearNormal,
  );
  const plateHeight = 0.4;
  const plateMountZ = rearSkin(0, plateHeight, -0.005)[2];
  b.box(
    'coupe-plate-recess',
    0,
    plateHeight - p.rideHeight,
    plateMountZ + 0.004,
    0.4,
    0.18,
    0.012,
    dark,
  );
  b.box(
    'coupe-plate',
    0,
    plateHeight - p.rideHeight,
    plateMountZ - 0.004,
    0.33,
    0.165,
    0.006,
    alloy,
  );
  for (const side of [-1, 1]) {
    for (const x of [0.477, 0.588]) {
      lamps.push(
        disc(
          'coupe-tail-lens',
          side * x,
          0.763,
          0.045,
          0.047,
          (u, v) => rearSkin(u, v, 0.006),
          rear,
          rearNormal,
        ),
      );
      brakeLights.push(
        disc(
          'coupe-stop',
          side * x,
          0.763,
          0.035,
          0.036,
          (u, v) => rearSkin(u, v, 0.01),
          brake,
          rearNormal,
        ),
      );
    }
    indicators[side < 0 ? 0 : 1].push(
      disc(
        'coupe-indicator',
        side * 0.692,
        0.749,
        0.033,
        0.038,
        (u, v) => rearSkin(u, v, 0.011),
        amber,
        rearNormal,
      ),
    );

    lamps.push(
      disc(
        'coupe-tail-lens',
        side * 0.692,
        0.749,
        0.035,
        0.04,
        (x, h) => rearSkin(x, h, 0.005),
        lens,
        rearNormal,
      ),
    );
    disc(
      'coupe-taillight-reflector-trim',
      side * 0.585,
      0.493,
      0.133,
      0.032,
      (x, h) => rearSkin(x, h, -0.005),
      dark,
      rearNormal,
    );
    lamps.push(
      disc(
        'coupe-taillight-reflector',
        side * 0.585,
        0.493,
        0.127,
        0.029,
        (x, h) => rearSkin(x, h, -0.004),
        rear,
        rearNormal,
      ),
    );
    disc(
      'coupe-taillight-reversing-lens',
      side * 0.515,
      0.493,
      0.044,
      0.019,
      (x, h) => rearSkin(x, h, -0.003),
      lens,
      rearNormal,
    );

    if (tuning.headlights === 'closed') {
      const lid = (u: number, v: number) => {
        const a = u + (1 - 2 * u) * 0.08 * (2 * v - 1) ** 8;
        const c = v + (1 - 2 * v) * 0.08 * (2 * u - 1) ** 8;
        const s = 0.345 + 0.082 * c + 0.008 * (2 * a - 1);
        const t = (side * (0.51 + 0.278 * a)) / (halfWidth * haunch(s) * 0.96);
        const result = top(s, t);
        return result;
      };
      for (const edge of [0, 1]) {
        rx7DeckStrip(
          b,
          deckMesh,
          'coupe-popup-lid-gap',
          12,
          1,
          (u, v) => lid(u, edge + (edge ? -1 : 1) * 0.006 * v),
          0.001,
        );
        rx7DeckStrip(
          b,
          deckMesh,
          'coupe-popup-lid-gap',
          1,
          12,
          (u, v) => lid(edge + (edge ? -1 : 1) * 0.007 * u, v),
          0.001,
        );
      }
    } else {
      const podX = side * 0.626;
      const podZ = station(0.455) - nosePlanRecess(0.455, podX);
      const noseHeight = 0.7;
      const podFace = (u: number, v: number, depth = 0) => {
        const t = 2 * u - 1;
        return [
          podX + t * (0.143 - 0.017 * (2 * v - 1) ** 6),
          noseHeight -
            p.rideHeight +
            0.011 +
            0.135 * v -
            0.018 * t ** 4 * v -
            0.076 * (1 - v),
          podZ - 0.024 * t * t - 0.037 * v + depth,
        ];
      };
      b.patch(
        'coupe-pop-up-housing',
        10,
        7,
        (u, v) => podFace(u, v),
        dark,
        nose,
      );
      b.patch(
        'coupe-pop-up-painted-cover',
        12,
        5,
        (u, v) => {
          const face = podFace(u, 1);
          const z = face[2] - 0.247 * v;
          const h = deck(
            z / p.length,
            Math.abs(face[0]) / (halfWidth * haunch(z / p.length)),
          );
          return [
            face[0],
            face[1] * (1 - v) +
              (h - p.rideHeight) * v +
              0.038 * Math.sin(Math.PI * v),
            z,
          ];
        },
        paint,
        Vector3.Up(),
      );
      for (const cheek of [-1, 1]) {
        b.patch(
          'coupe-pop-up-side',
          9,
          1,
          (u, v) => {
            const [x, y, startZ] = podFace(cheek < 0 ? 0 : 1, v);
            const z = startZ - 0.2 * u;
            const hood =
              deck(
                z / p.length,
                Math.abs(x) / (halfWidth * haunch(z / p.length)),
              ) - p.rideHeight;
            return [x, y * (1 - u) + hood * u, z];
          },
          paint,
          new Vector3(cheek, 0, 0),
        );
      }
      const projector = (x: number, h: number, offset: number) => [
        x,
        h - p.rideHeight,
        podZ - 0.023 + offset,
      ];
      lamps.push(
        disc(
          'coupe-projector-bezel',
          podX,
          noseHeight + 0.075,
          0.09,
          0.067,
          (x, h) => projector(x, h, 0.016),
          alloy,
          nose,
        ),
      );
      lamps.push(
        disc(
          'coupe-projector-lens',
          podX,
          noseHeight + 0.075,
          0.068,
          0.057,
          (x, h) => projector(x, h, 0.024),
          lens,
          nose,
        ),
      );
      lamps.push(
        disc(
          'coupe-projector-reflector',
          podX,
          noseHeight + 0.075,
          0.045,
          0.045,
          (x, h) => projector(x, h, 0.028),
          front,
          nose,
        ),
      );
    }
    const lowerLamp = (
      name: string,
      center: number,
      width: number,
      height: number,
      offset: number,
      material: typeof paint,
    ) =>
      b.patch(
        name,
        32,
        1,
        (u, v) => {
          if (
            name === 'coupe-bumper-lens-trim' ||
            name === 'coupe-bumper-lens'
          ) {
            const [t, y] = rx7BumperLampContour(
              u,
              (width / RX7_BUMPER_LAMP.width) * v,
            );
            return fascia(1, side * t, y, offset);
          }
          const angle = u * 2 * Math.PI;
          const x = center + width * v * Math.cos(angle);
          const [t, y] = rx7BumperLampUV(x, height * v * Math.sin(angle));
          return fascia(1, side * t, y, offset);
        },
        material,
        nose,
      );
    b.patch(
      'coupe-bumper-lens-housing',
      32,
      1,
      (u, v) => {
        const [t, y] = rx7BumperLampContour(u);
        return fascia(1, side * t, y, -0.02 * v);
      },
      dark,
      nose,
    );
    lamps.push(
      lowerLamp(
        'coupe-bumper-lens-trim',
        0,
        RX7_BUMPER_LAMP.width,
        RX7_BUMPER_LAMP.height,
        -0.02,
        dark,
      ),
      lowerLamp(
        'coupe-bumper-lens',
        0,
        RX7_BUMPER_LAMP.width * 0.94,
        0.076,
        -0.012,
        lens,
      ),
    );
    for (const [centre, radius] of [
      [0.029, 0.041],
      [-0.046, 0.03],
    ])
      lamps.push(
        lowerLamp('coupe-bumper-light', centre, radius, 0.058, -0.007, front),
      );
    indicators[side < 0 ? 0 : 1].push(
      lowerLamp('coupe-front-indicator', 0.081, 0.025, 0.043, -0.006, amber),
    );

    b.patch(
      'coupe-side-duct',
      8,
      5,
      (u, v) => {
        const s =
          0.132 + (0.043 + 0.01 * Math.sin(Math.PI * v)) * u + 0.006 * v;
        const h = 0.301 + 0.163 * v;
        return sidePoint(s, h, side, 0.005);
      },
      dark,
      new Vector3(side, 0, 0),
    );
  }
  const tailpipe = (x: number, height: number, depth: number) => [
    x,
    height - p.rideHeight,
    -p.length / 2 - 0.11 - depth,
  ];
  b.patch(
    'coupe-exhaust-pipe',
    20,
    1,
    (u, v) => {
      const angle = -2 * Math.PI * u;
      return tailpipe(
        0.55 + 0.067 * Math.cos(angle),
        0.313 + 0.045 * Math.sin(angle),
        -0.18 + 0.204 * v,
      );
    },
    alloy,
    Vector3.Zero(),
    (u) =>
      new Vector3(
        Math.cos(-2 * Math.PI * u) / 0.067,
        Math.sin(-2 * Math.PI * u) / 0.045,
        0,
      ).normalize(),
  );
  disc(
    'coupe-exhaust-rim',
    0.55,
    0.313,
    0.067,
    0.045,
    (x, h) => tailpipe(x, h, 0.024),
    alloy,
    rearNormal,
  );
  disc(
    'coupe-exhaust-outlet',
    0.55,
    0.313,
    0.05,
    0.031,
    (x, h) => tailpipe(x, h, 0.027),
    dark,
    rearNormal,
  );

  const rearSpoiler = new TransformNode(
    b.root.name + '-rear-spoiler',
    b.root.getScene(),
  );
  rearSpoiler.parent = b.root;
  rearSpoiler.position.set(0, 0.835 - p.rideHeight, -0.456 * p.length);
  const mountHeight = (x: number, z: number) => {
    const s = (rearSpoiler.position.z + z) / p.length;
    const t = Math.max(-1, Math.min(1, x / (halfWidth * haunch(s) * 0.96)));
    return deck(s, t) - p.rideHeight - rearSpoiler.position.y;
  };
  const sport = tuning.rearSpoiler === 'sport';
  if (sport) {
    buildRx7ASpecWing(b, rearSpoiler, mountHeight);
  } else if (tuning.rearSpoiler !== 'low') {
    buildRx7OemWing(b, rearSpoiler, mountHeight);
  } else {
    const span = 0.777;
    const wingHeight = tuning.rearSpoiler === 'low' ? 0.105 : 0.085;
    const wingPoint = (t: number, v: number, skin: number) => [
      span * t,
      wingHeight +
        (0.026 + 0.013 * skin) * Math.sin(Math.PI * v) +
        (tuning.rearSpoiler === 'low' ? 0.02 : 0.022) * t ** 4 +
        (tuning.rearSpoiler === 'low' ? 0.04 : 0.054) * (1 - v),
      -0.159 + (0.207 + 0.031 * t * t) * v + 0.082 * t * t,
    ];
    for (const skin of [-1, 1]) {
      b.patch(
        'coupe-spoiler',
        22,
        7,
        (u, v) => wingPoint(2 * u - 1, v, skin),
        paint,
        new Vector3(0, skin, 0),
      ).parent = rearSpoiler;
    }
    const postPoint = (side: number, cheek: number, u: number, v: number) => {
      const width = (tuning.rearSpoiler === 'low' ? 0.17 : 0.18) - 0.038 * v;
      const x =
        side *
        (span -
          0.105 +
          0.075 * Math.sin((v * Math.PI) / 2) +
          cheek * (0.03 + 0.014 * Math.sin(v * Math.PI)));
      const z = -0.063 + width * (u - 0.5) + 0.051 * v;
      const t = x / span;
      const chord = Math.max(
        0,
        Math.min(1, (z + 0.159 - 0.082 * t * t) / (0.207 + 0.031 * t * t)),
      );
      const height = wingPoint(t, chord, 0)[1];
      return [x, (mountHeight(x, z) - 0.008) * (1 - v) + height * v, z];
    };
    for (const side of [-1, 1]) {
      b.patch(
        'coupe-wing-tip',
        7,
        1,
        (u, v) => wingPoint(side, u, 2 * v - 1),
        paint,
        new Vector3(side, 0, 0),
      ).parent = rearSpoiler;
      for (const cheek of [-1, 1]) {
        b.patch(
          'coupe-spoiler-stanchion',
          2,
          8,
          (u, v) => postPoint(side, cheek, u, v),
          paint,
          new Vector3(cheek * side, 0, 0),
        ).parent = rearSpoiler;
      }
      for (const end of [-1, 1]) {
        b.patch(
          'coupe-spoiler-post-cap',
          1,
          8,
          (u, v) => postPoint(side, 2 * u - 1, (end + 1) / 2, v),
          paint,
          new Vector3(0, 0, end),
        ).parent = rearSpoiler;
      }
      b.patch(
        'coupe-wing-foot',
        2,
        5,
        (u, v) => {
          const x = side * (span - 0.105) + (u - 0.5) * 0.134;
          const z = -0.176 + 0.263 * v;
          return [
            x,
            mountHeight(x, z) - 0.002 + 0.018 * Math.sin(Math.PI * v),
            z,
          ];
        },
        paint,
        Vector3.Up(),
      ).parent = rearSpoiler;
    }
    const basePoint = (t: number, chord: number, skin: number) => {
      const x = span * 0.84 * t;
      const z = -0.13 + 0.2 * chord + 0.05 * t * t;
      return [x, mountHeight(x, z) + 0.006 + 0.006 * skin, z];
    };
    for (const skin of [-1, 1]) {
      b.patch(
        'coupe-spoiler-base',
        12,
        1,
        (u, v) => basePoint(2 * u - 1, v, skin),
        paint,
        new Vector3(0, skin, 0),
      ).parent = rearSpoiler;
    }
    for (const edge of [0, 1]) {
      b.patch(
        'coupe-spoiler-base-edge',
        12,
        1,
        (u, v) => basePoint(2 * u - 1, edge, 2 * v - 1),
        paint,
        new Vector3(0, 0, edge ? 1 : -1),
      ).parent = rearSpoiler;
      b.patch(
        'coupe-spoiler-base-edge',
        1,
        1,
        (u, v) => basePoint(2 * edge - 1, u, 2 * v - 1),
        paint,
        new Vector3(edge ? 1 : -1, 0, 0),
      ).parent = rearSpoiler;
    }
  }
  return {
    lamps,
    brakeLights,
    indicators,
    rearSpoiler,
    frontLampY: 0.69 - p.rideHeight,
    rearLampY: 0.82 - p.rideHeight,
  };
}
