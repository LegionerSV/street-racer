import { expect, it } from 'vitest';
import { focusLightCoordinates } from './focus-light-shape';

it.each([0, 0.2, 0.5, 0.8, 1])(
  'поверхность фары не складывается на уровне %s',
  (edge) => {
    // Arrange
    const steps = Array.from({ length: 101 }, (_, i) => i / 100);
    // Act
    const across = steps.map((u) => focusLightCoordinates(u, edge)[0]);
    const upward = steps.map((v) => focusLightCoordinates(edge, v)[1]);
    // Assert
    for (const values of [across, upward]) {
      expect(values.every((v, i) => i === 0 || v > values[i - 1])).toBe(true);
      expect(
        Math.max(...values.slice(1).map((v, i) => v - values[i])),
      ).toBeLessThan(0.02);
    }
  },
);

it('соседние кромки фары имеют общую касательную в скруглённом углу', () => {
  // Arrange
  const step = 0.00001;
  const corner = focusLightCoordinates(1, 0);
  // Act
  const previous = focusLightCoordinates(1 - step, 0);
  const next = focusLightCoordinates(1, step);
  const a = [corner[0] - previous[0], corner[1] - previous[1]];
  const c = [next[0] - corner[0], next[1] - corner[1]];
  // Assert
  expect(
    Math.abs(a[0] * c[1] - a[1] * c[0]) / (Math.hypot(...a) * Math.hypot(...c)),
  ).toBeLessThan(0.001);
});
