import { expect, it } from 'vitest';
import { NullEngine, Scene, Vector3, VertexBuffer, Ray } from '@babylonjs/core';
import { createCar } from '../visuals';
import { VEHICLE_PROFILES } from '../vehicle-profiles';

it('RX-7 сохраняет заводскую длину и короткий передний свес', () => {
  // Arrange
  const engine = new NullEngine(),
    scene = new Scene(engine);
  const profile = VEHICLE_PROFILES['sport-coupe'];
  const car = createCar(
    scene,
    '#268fba',
    'rx-dimensions',
    'sport',
    false,
    'sport-coupe',
    'standard',
    {},
    { mergeCoachwork: false },
  );

  // Act
  const vertices = car.root
    .getChildMeshes()
    .filter((mesh) =>
      /coupe-quarter-panels|coupe-bumper$|coupe-decks/.test(mesh.name),
    )
    .flatMap((mesh) => {
      const positions = mesh.getVerticesData(VertexBuffer.PositionKind)!;
      const matrix = mesh.computeWorldMatrix(true);
      return Array.from({ length: positions.length / 3 }, (_, i) =>
        Vector3.TransformCoordinates(
          Vector3.FromArray(positions, 3 * i),
          matrix,
        ),
      );
    });
  const front = Math.max(...vertices.map((v) => v.z));
  const rear = Math.min(...vertices.map((v) => v.z));

  // Assert
  try {
    expect(front - rear).toBeCloseTo(profile.length, 2);
    expect(front - profile.wheelbase / 2).toBeGreaterThan(0.79);
    expect(front - profile.wheelbase / 2).toBeLessThan(0.85);
    expect(-rear - profile.wheelbase / 2).toBeGreaterThan(1.01);
    expect(-rear - profile.wheelbase / 2).toBeLessThan(1.07);
  } finally {
    scene.dispose();
    engine.dispose();
  }
});

it.each(['closed', 'raised'] as const)(
  'RX-7: крышки фар соответствуют состоянию %s',
  (headlights) => {
    // Arrange
    const engine = new NullEngine(),
      scene = new Scene(engine);
    const car = createCar(
      scene,
      '#268fba',
      'rx-lids',
      'sport',
      false,
      'sport-coupe',
      'standard',
      { headlights },
      { mergeCoachwork: false },
    );

    // Act
    const meshes = car.root.getChildMeshes();
    const lidGaps = meshes.filter((mesh) =>
      mesh.name.endsWith('coupe-popup-lid-gap'),
    );
    const housings = meshes.filter((mesh) =>
      mesh.name.endsWith('coupe-pop-up-housing'),
    );

    // Assert
    try {
      expect(lidGaps).toHaveLength(headlights === 'closed' ? 8 : 0);
      expect(housings).toHaveLength(headlights === 'raised' ? 2 : 0);
      expect(
        meshes.filter((mesh) =>
          mesh.name.endsWith('coupe-bumper-lens-housing'),
        ),
      ).toHaveLength(2);
      for (const mesh of meshes) {
        const positions = mesh.getVerticesData(VertexBuffer.PositionKind) ?? [];
        expect(
          Array.from(positions).every(
            (value) => Number.isFinite(value) && Math.abs(value) < 5,
          ),
        ).toBe(true);
      }
    } finally {
      scene.dispose();
      engine.dispose();
    }
  },
);

it.each(
  (['low', 'stock', 'sport'] as const).flatMap((rearSpoiler) =>
    [false, true].map(
      (frontFogLights) => [rearSpoiler, frontFogLights] as const,
    ),
  ),
)(
  'RX-7: крыло %s, туманки %s сохраняют бюджет модели',
  (rearSpoiler, frontFogLights) => {
    // Arrange
    const engine = new NullEngine(),
      scene = new Scene(engine);
    const car = createCar(
      scene,
      '#268fba',
      'rx-wing-budget',
      'sport',
      false,
      'sport-coupe',
      'standard',
      { rearSpoiler, frontFogLights },
      { mergeCoachwork: false },
    );

    // Act
    const triangleCount = car.root
      .getChildMeshes()
      .reduce((sum, mesh) => sum + mesh.getTotalIndices() / 3, 0);

    // Assert
    try {
      expect(triangleCount).toBeLessThan(14000);
    } finally {
      scene.dispose();
      engine.dispose();
    }
  },
);

it.each(
  (['closed', 'raised'] as const).flatMap((headlights) =>
    [false, true].map(
      (frontFogLights) => [headlights, frontFogLights] as const,
    ),
  ),
)(
  'RX-7: отдельные туманки %s/%s не зависят от подъёмных фар',
  (headlights, frontFogLights) => {
    // Arrange
    const engine = new NullEngine(),
      scene = new Scene(engine);
    const car = createCar(
      scene,
      '#268fba',
      'rx-fogs',
      'sport',
      false,
      'sport-coupe',
      'standard',
      { headlights, frontFogLights },
      { mergeCoachwork: false },
    );
    // Act
    const meshes = car.root.getChildMeshes();
    const lenses = meshes.filter((m) => m.name.endsWith('coupe-fog-headlight'));
    const housings = meshes.filter((m) =>
      m.name.endsWith('coupe-fog-headlight-housing'),
    );
    // Assert
    try {
      expect(lenses).toHaveLength(frontFogLights ? 2 : 0);
      expect(housings).toHaveLength(frontFogLights ? 2 : 0);
      for (const mesh of [...lenses, ...housings]) {
        expect(
          Array.from(mesh.getVerticesData(VertexBuffer.PositionKind)!).every(
            Number.isFinite,
          ),
        ).toBe(true);
      }
    } finally {
      scene.dispose();
      engine.dispose();
    }
  },
);

it('RX-7: высота носа и нижней оптики соответствует заводской проекции', () => {
  // Arrange
  const engine = new NullEngine(),
    scene = new Scene(engine);
  const car = createCar(
    scene,
    '#268fba',
    'rx-front-height',
    'sport',
    false,
    'sport-coupe',
    'standard',
    { headlights: 'closed' },
    { mergeCoachwork: false },
  );
  const points = (mesh: ReturnType<typeof car.root.getChildMeshes>[number]) => {
    const raw = mesh.getVerticesData(VertexBuffer.PositionKind)!;
    const matrix = mesh.computeWorldMatrix(true);
    return Array.from({ length: raw.length / 3 }, (_, i) =>
      Vector3.TransformCoordinates(Vector3.FromArray(raw, 3 * i), matrix),
    );
  };
  // Act
  const meshes = car.root.getChildMeshes();
  const seam = meshes
    .filter((m) => m.name.endsWith('coupe-bonnet-leading-seam'))
    .flatMap(points)
    .filter((v) => Math.abs(v.x) < 0.02);
  const lamps = meshes
    .filter((m) => m.name.endsWith('coupe-bumper-lens-housing'))
    .map(points);
  // Assert
  try {
    expect(seam).not.toHaveLength(0);
    expect(seam[0].y + car.profile.rideHeight).toBeGreaterThan(0.67);
    expect(seam[0].y + car.profile.rideHeight).toBeLessThan(0.72);
    for (const lamp of lamps) {
      const xs = lamp.map((v) => v.x),
        ys = lamp.map((v) => v.y + car.profile.rideHeight);
      expect((Math.min(...ys) + Math.max(...ys)) / 2).toBeGreaterThan(0.54);
      expect((Math.min(...ys) + Math.max(...ys)) / 2).toBeLessThan(0.58);
      expect(Math.max(...xs) - Math.min(...xs)).toBeGreaterThan(0.27);
      expect(Math.max(...xs) - Math.min(...xs)).toBeLessThan(0.33);
    }
  } finally {
    scene.dispose();
    engine.dispose();
  }
});

it('RX-7: скругление носа соответствует заводскому виду сверху', () => {
  // Arrange
  const engine = new NullEngine(),
    scene = new Scene(engine);
  const car = createCar(
    scene,
    '#268fba',
    'rx-planform',
    'sport',
    false,
    'sport-coupe',
    'standard',
    { headlights: 'closed' },
    { mergeCoachwork: false },
  );
  const points = (mesh: ReturnType<typeof car.root.getChildMeshes>[number]) => {
    const raw = mesh.getVerticesData(VertexBuffer.PositionKind)!;
    const matrix = mesh.computeWorldMatrix(true);
    return Array.from({ length: raw.length / 3 }, (_, i) =>
      Vector3.TransformCoordinates(Vector3.FromArray(raw, 3 * i), matrix),
    );
  };
  // Act
  const meshes = car.root.getChildMeshes();
  const body = meshes
    .filter((m) =>
      /coupe-quarter-panels$|coupe-bumper$|coupe-decks$/.test(m.name),
    )
    .flatMap(points);
  const tip = Math.max(...body.map((v) => v.z));
  const flank = Math.max(
    ...body
      .filter((v) => Math.abs(Math.abs(v.x) - 0.625) < 0.02)
      .map((v) => v.z),
  );
  const seam = meshes
    .filter((m) => m.name.endsWith('coupe-bonnet-leading-seam'))
    .flatMap(points)
    .find((v) => Math.abs(v.x) < 0.02)!;
  // Assert
  try {
    expect(tip - flank).toBeGreaterThan(0.14);
    expect(tip - flank).toBeLessThan(0.23);
    expect(tip - seam.z).toBeGreaterThan(0.13);
    expect(tip - seam.z).toBeLessThan(0.2);
  } finally {
    scene.dispose();
    engine.dispose();
  }
});

it('RX-7: швы закрытых фар лежат над реальными треугольниками капота', () => {
  // Arrange
  const engine = new NullEngine(),
    scene = new Scene(engine);
  const car = createCar(
    scene,
    '#268fba',
    'rx-lid-fit',
    'sport',
    false,
    'sport-coupe',
    'standard',
    { headlights: 'closed' },
    { mergeCoachwork: false },
  );
  const meshes = car.root.getChildMeshes();
  const deck = meshes.find((m) => m.name.endsWith('coupe-decks'))!;
  deck.computeWorldMatrix(true);
  // Act
  const clearances = meshes
    .filter((m) => m.name.endsWith('coupe-popup-lid-gap'))
    .flatMap((mesh) => {
      const positions = mesh.getVerticesData(VertexBuffer.PositionKind)!;
      const indices = mesh.getIndices()!;
      const matrix = mesh.computeWorldMatrix(true);
      const samples = Array.from({ length: positions.length / 3 }, (_, i) =>
        Vector3.FromArray(positions, 3 * i),
      );
      for (let i = 0; i < indices.length; i += 3) {
        const [a, b, c] = [0, 1, 2].map((j) =>
          Vector3.FromArray(positions, 3 * indices[i + j]),
        );
        samples.push(
          a
            .add(b)
            .add(c)
            .scale(1 / 3),
        );
      }
      return samples.map((sample) => {
        const point = Vector3.TransformCoordinates(sample, matrix);
        const hit = new Ray(
          new Vector3(point.x, 3, point.z),
          Vector3.Down(),
          6,
        ).intersectsMesh(deck);
        return hit.pickedPoint ? point.y - hit.pickedPoint.y : NaN;
      });
    });
  // Assert
  try {
    expect(clearances.every(Number.isFinite)).toBe(true);
    expect(Math.min(...clearances)).toBeGreaterThan(0.0005);
    expect(Math.max(...clearances)).toBeLessThan(0.004);
  } finally {
    scene.dispose();
    engine.dispose();
  }
});

it('RX-7: скруглённый капот не складывается сам на себя', () => {
  // Arrange
  const engine = new NullEngine(),
    scene = new Scene(engine);
  const car = createCar(
    scene,
    '#268fba',
    'rx-hood-topology',
    'sport',
    false,
    'sport-coupe',
    'standard',
    { headlights: 'closed' },
    { mergeCoachwork: false },
  );
  const deck = car.root
    .getChildMeshes()
    .find((m) => m.name.endsWith('coupe-decks'))!;
  const p = deck.getVerticesData(VertexBuffer.PositionKind)!;
  // Act
  const areas = Array.from({ length: 20 * 44 * 2 }, (_, i) => {
    const cell = Math.floor(i / 2),
      aIndex = Math.floor(cell / 20) * 21 + (cell % 20);
    const vertices =
      i % 2
        ? [aIndex, aIndex + 22, aIndex + 21]
        : [aIndex, aIndex + 1, aIndex + 22];
    const [a, b, c] = vertices.map((j) => Vector3.FromArray(p, 3 * j));
    return (b.x - a.x) * (c.z - a.z) - (b.z - a.z) * (c.x - a.x);
  });
  // Assert
  try {
    expect(Math.min(...areas)).toBeGreaterThan(0);
  } finally {
    scene.dispose();
    engine.dispose();
  }
});
