import { expect, it } from 'vitest';
import { roofShoulderPoint } from './focus-roof-shoulder';

it.each([-1, 1])('переход крыши касается обеих поверхностей без залома, сторона %s', side => {
  // Arrange
  const roof = (s: number, t: number) => [t, 1 - 0.08 * t * t, s + 0.02 * t * t];
  const window = (s: number, rise: number) => [side * (1 + 0.2 * (1 - rise)), 0.92 - 0.5 * (1 - rise), s + 0.02];
  const seam = (t: number) => roofShoulderPoint(roof, window, 0, side, t);
  const delta = (a: number[], b: number[]) => a.map((value, i) => value - b[i]);
  const cosine = (a: number[], b: number[]) => a.reduce((n, value, i) => n + value * b[i], 0) / Math.hypot(...a) / Math.hypot(...b);
  // Act
  const start = seam(0), end = seam(1), step = 0.00001;
  const startTangent = delta(seam(step), start), endTangent = delta(end, seam(1 - step));
  // Assert
  expect(start).toEqual(roof(0, side * 0.985));
  expect(end).toEqual(window(0, 0.985));
  expect(cosine(startTangent, delta(roof(0, side * 0.98501), start))).toBeGreaterThan(0.99999);
  expect(cosine(endTangent, delta(window(0, 0.98499), end))).toBeGreaterThan(0.99999);
  for (let i = 0; i <= 100; i++) expect(seam(i / 100).every(Number.isFinite)).toBe(true);
});
