import { Vector3 } from '@babylonjs/core';
import { expect, it } from 'vitest';
import {
  fairLampTransition,
  lampTransitionPoint,
} from './focus-lamp-transition';

it('переход совпадает с краем панели и рамкой фары, касаясь исходной панели', () => {
  // Arrange
  const panel = [0, 0, 0],
    rim = [0.2, -0.1, 0.1],
    normal = Vector3.Up();
  // Act
  const start = lampTransitionPoint(panel, normal, rim, 0);
  const end = lampTransitionPoint(panel, normal, rim, 1);
  const near = Vector3.FromArray(
    lampTransitionPoint(panel, normal, rim, 0.00001),
  );
  // Assert
  expect(start).toEqual(panel);
  expect(end).toEqual(rim);
  expect(Math.abs(Vector3.Dot(near.normalize(), normal))).toBeLessThan(0.0001);
});

it('сглаживание сохраняет оба контура и касательную внешней панели', () => {
  // Arrange
  const columns = 16,
    rows = 5,
    positions: number[] = [];
  for (let row = 0; row <= rows; row++)
    for (let column = 0; column < columns; column++) {
      const angle = (2 * Math.PI * column) / columns;
      const radius = 1 - (0.4 * row) / rows;
      positions.push(
        radius * Math.cos(angle),
        row === 0 || row === rows ? 0 : column % 2 ? 0.05 : -0.05,
        radius * Math.sin(angle),
      );
    }
  // Act
  const smooth = fairLampTransition(
    positions,
    columns,
    rows,
    Array.from({ length: columns }, () => Vector3.Up()),
  );
  // Assert
  expect(smooth.slice(0, columns * 3)).toEqual(positions.slice(0, columns * 3));
  expect(smooth.slice(rows * columns * 3)).toEqual(
    positions.slice(rows * columns * 3),
  );
  expect(smooth.every(Number.isFinite)).toBe(true);
  expect(
    Math.max(...smooth.filter((_, i) => i % 3 === 1).map(Math.abs)),
  ).toBeLessThan(0.01);
  expect(
    smooth
      .slice(columns * 3, 2 * columns * 3)
      .filter((_, i) => i % 3 === 1)
      .every((y) => Math.abs(y) < 1e-10),
  ).toBe(true);
});
