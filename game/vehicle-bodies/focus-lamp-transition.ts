import { Vector3 } from '@babylonjs/core';

export function lampTransitionPoint(
  outer: number[],
  normal: Vector3,
  inner: number[],
  across: number,
) {
  const start = Vector3.FromArray(outer),
    end = Vector3.FromArray(inner);
  const delta = end.subtract(start);
  const tangent = delta
    .subtract(normal.scale(Vector3.Dot(delta, normal)))
    .scale(0.35);
  const t = across,
    t2 = t * t,
    t3 = t2 * t;
  return start
    .scale(2 * t3 - 3 * t2 + 1)
    .add(tangent.scale(t3 - 2 * t2 + t))
    .add(end.scale(-2 * t3 + 3 * t2))
    .add(delta.scale(0.2 * (t3 - t2)))
    .asArray();
}

export function fairLampTransition(
  positions: number[],
  columns: number,
  rows: number,
  outerNormals: Vector3[],
) {
  let grid = positions.slice();
  const sample = (values: number[], row: number, column: number) =>
    Vector3.FromArray(
      values,
      (row * columns + ((column + columns) % columns)) * 3,
    );
  for (let iteration = 0; iteration < 120; iteration++) {
    const next = grid.slice();
    for (let row = 1; row < rows; row++)
      for (let column = 0; column < columns; column++) {
        const current = sample(grid, row, column);
        const neighbours = [
          sample(grid, row, column - 1),
          sample(grid, row, column + 1),
          sample(grid, row - 1, column),
          sample(grid, row + 1, column),
        ];
        let total = 0,
          target = Vector3.Zero();
        for (let i = 0; i < neighbours.length; i++) {
          const weight = i < 2 ? 0.6 : 1;
          target.addInPlace(neighbours[i].scale(weight));
          total += weight;
        }
        target.scaleInPlace(1 / total);
        target = Vector3.Lerp(current, target, 0.35);
        if (row === 1) {
          const outer = sample(grid, 0, column),
            normal = outerNormals[column];
          const delta = target.subtract(outer);
          target = outer.add(
            delta.subtract(normal.scale(Vector3.Dot(delta, normal))),
          );
        }
        next.splice((row * columns + column) * 3, 3, ...target.asArray());
      }
    grid = next;
  }
  return grid;
}
