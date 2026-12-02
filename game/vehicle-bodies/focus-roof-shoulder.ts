export const ROOF_SHOULDER_INSET = 0.015;

export function roofShoulderPoint(
  roof: (s: number, t: number) => number[],
  sideWindow: (s: number, rise: number) => number[],
  station: number,
  side: number,
  across: number,
) {
  const edge = 1 - ROOF_SHOULDER_INSET;
  const step = 0.0001;
  const a = roof(station, side * edge);
  const c = sideWindow(station, edge);
  const aNext = roof(station, side * (edge + step));
  const cNext = sideWindow(station, edge - step);
  const t = across, tangentScale = (2 * ROOF_SHOULDER_INSET) / step;
  return a.map((value, axis) =>
    (2 * t ** 3 - 3 * t ** 2 + 1) * value +
    (t ** 3 - 2 * t ** 2 + t) * (aNext[axis] - value) * tangentScale +
    (-2 * t ** 3 + 3 * t ** 2) * c[axis] +
    (t ** 3 - t ** 2) * (cNext[axis] - c[axis]) * tangentScale,
  );
}
