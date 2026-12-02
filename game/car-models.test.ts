import { expect, it } from 'vitest';
import {
  NullEngine,
  Scene,
  VertexBuffer,
  Vector3,
  Ray,
  Mesh,
  PBRMaterial,
  InstancedMesh,
} from '@babylonjs/core';
import { createCar, createTrafficCar, type CarKind } from './visuals';
import { VEHICLE_PROFILES, type VehicleModelId } from './vehicle-profiles';

it.each(Object.keys(VEHICLE_PROFILES) as VehicleModelId[])('оба зеркала %s соединены с основаниями и корпусами', (model) => {
  // Arrange
  const engine = new NullEngine(), scene = new Scene(engine);
  const car = createCar(scene, '#268fba', 'mounts', VEHICLE_PROFILES[model].kind, false, model,
    'standard', {}, { mergeCoachwork: false });
  // Act
  const all = car.root.getChildMeshes();
  const heads = all.filter(m => /-mirror$/.test(m.name));
  const stalks = all.filter(m => /-mirror-stalk$/.test(m.name));
  const bases = all.filter(m => /-mirror-base$/.test(m.name));
  all.forEach(m => m.computeWorldMatrix(true));
  const overlap = (a: typeof all[number], b: typeof all[number]) => {
    const A = a.getBoundingInfo().boundingBox, B = b.getBoundingInfo().boundingBox;
    return ['x', 'y', 'z'].every(key => {
      const axis = key as 'x' | 'y' | 'z';
      return A.minimumWorld[axis] <= B.maximumWorld[axis] && B.minimumWorld[axis] <= A.maximumWorld[axis];
    });
  };
  // Assert
  try {
    expect(heads).toHaveLength(2);
    expect(stalks).toHaveLength(2);
    expect(bases).toHaveLength(2);
    for (const stalk of stalks) {
      expect(heads.some(head => overlap(stalk, head))).toBe(true);
      expect(bases.some(base => overlap(stalk, base))).toBe(true);
    }
  } finally { scene.dispose(); engine.dispose(); }
});

it.each(['sport-coupe', 'urban-hatch'] as const)(
  'ширина основного кузова %s соответствует заводскому размеру',
  (model) => {
    // Arrange
    const engine = new NullEngine(),
      scene = new Scene(engine);
    const profile = VEHICLE_PROFILES[model];
    const car = createCar(
      scene,
      '#268fba',
      'dimensions',
      profile.kind,
      false,
      model,
      'standard',
      {},
      { mergeCoachwork: false },
    );

    // Act
    const shell = car.root
      .getChildMeshes()
      .filter((mesh) => /(?:focus-body-side|coupe-quarter-panels)$/.test(mesh.name));
    const xs = shell.flatMap((mesh) => {
      const world = mesh.computeWorldMatrix(true);
      const positions = mesh.getVerticesData(VertexBuffer.PositionKind)!;
      return Array.from(
        { length: positions.length / 3 },
        (_, i) =>
          Vector3.TransformCoordinates(
            Vector3.FromArray(positions, i * 3),
            world,
          ).x,
      );
    });

    // Assert
    try {
      expect(shell).toHaveLength(2);
      expect(
        Math.abs(Math.max(...xs) - Math.min(...xs) - profile.width),
      ).toBeLessThan(0.005);
    } finally {
      scene.dispose();
      engine.dispose();
    }
  },
);

it.each(['sport-coupe', 'urban-hatch'] as const)(
  'режим измерения %s сохраняет геометрию и названия деталей',
  (model) => {
    // Arrange
    const engine = new NullEngine();
    const scene = new Scene(engine);
    const kind = VEHICLE_PROFILES[model].kind;
    const car = createCar(scene, '#268fba', 'game', kind, false, model);
    const triangles = (root: Mesh) =>
      root
        .getChildMeshes()
        .reduce((sum, mesh) => sum + mesh.getTotalIndices() / 3, 0);

    // Act
    const measured = createCar(
      scene,
      '#268fba',
      'inspection',
      kind,
      false,
      model,
      'standard',
      {},
      { mergeCoachwork: false },
    );

    // Assert
    try {
      expect(triangles(measured.root)).toBe(triangles(car.root));
      expect(measured.profile).toBe(car.profile);
      expect(measured.wheels.map((wheel) => wheel.position.asArray())).toEqual(
        car.wheels.map((wheel) => wheel.position.asArray()),
      );
      expect(
        measured.root
          .getChildMeshes()
          .some((mesh) => mesh.name.includes('side-window')),
      ).toBe(true);
      expect(measured.root.getChildMeshes().length).toBeGreaterThan(
        car.root.getChildMeshes().length,
      );
    } finally {
      scene.dispose();
      engine.dispose();
    }
  },
);

it.each(['sport-coupe', 'urban-hatch'] as const)(
  'обвес %s сохраняет кузов и точки колёс',
  (model) => {
    // Arrange
    const engine = new NullEngine();
    const scene = new Scene(engine);
    const kind = VEHICLE_PROFILES[model].kind;
    const standard = createCar(
      scene,
      '#268fba',
      'standard',
      kind,
      false,
      model,
    );
    const positions = (mesh: Mesh | undefined) =>
      Array.from(mesh?.getVerticesData(VertexBuffer.PositionKind) ?? []);
    const paint = (car: typeof standard) =>
      car.root
        .getChildMeshes()
        .find(
          (mesh) =>
            mesh.name.includes('-trim-') &&
            mesh.material?.name.endsWith('-paint'),
        ) as Mesh;

    // Act
    const tuned = createCar(
      scene,
      '#bc493b',
      'tuned',
      kind,
      false,
      model,
      'standard',
      { rearSpoiler: 'sport', rims: 'sport' },
    );

    // Assert
    try {
      const originalSpoiler = standard.rearSpoiler!;
      const tunedSpoiler = tuned.rearSpoiler!;
      expect(originalSpoiler.position.asArray()).toEqual(
        tunedSpoiler.position.asArray(),
      );
      expect(
        positions(originalSpoiler.getChildMeshes()[0] as Mesh),
      ).not.toEqual(positions(tunedSpoiler.getChildMeshes()[0] as Mesh));
      expect(positions(paint(standard))).toEqual(positions(paint(tuned)));
      expect(
        positions(tuned.wheels[0].getChildMeshes()[0] as Mesh),
      ).not.toEqual(positions(standard.wheels[0].getChildMeshes()[0] as Mesh));
      expect(tuned.wheels.map((wheel) => wheel.position.asArray())).toEqual(
        standard.wheels.map((wheel) => wheel.position.asArray()),
      );
    } finally {
      scene.dispose();
      engine.dispose();
    }
  },
);

it.each(
  (['raised', 'closed'] as const).flatMap((headlights) =>
    [false, true].flatMap((frontFogLights) =>
      [false, true].map((differentColor) => [headlights, frontFogLights, differentColor] as const),
    ),
  ),
)('трафик RX-7: фары %s, туманки %s, другой цвет %s не смешивают варианты', (headlights, frontFogLights, differentColor) => {
  // Arrange
  const engine = new NullEngine(), scene = new Scene(engine);
  createTrafficCar(scene, '#334455', 'cached-default', 'sport', false, 'sport-coupe');
  const expected = createCar(scene, '#8899aa', 'expected-player', 'sport', false,
    'sport-coupe', 'standard', { headlights, frontFogLights });

  // Act
  const variant = createTrafficCar(scene, differentColor ? '#8899aa' : '#334455', 'variant',
    'sport', false, 'sport-coupe', 'standard', { headlights, frontFogLights });

  // Assert
  try {
    const lampTriangles = (car: typeof variant) => car.lamps
      .reduce((sum, mesh) => sum + mesh.getTotalIndices() / 3, 0);
    const bodyTriangles = (car: typeof variant) => car.root.getChildMeshes()
      .reduce((sum, mesh) => sum + mesh.getTotalIndices() / 3, 0);
    expect(lampTriangles(variant)).toBe(lampTriangles(expected));
    expect(bodyTriangles(variant)).toBe(bodyTriangles(expected));
  } finally {
    scene.dispose(); engine.dispose();
  }
});

it('Focus в трафике делит сетку кузова между разными цветами', () => {
  // Arrange
  const engine = new NullEngine();
  const scene = new Scene(engine);
  const white = createTrafficCar(
    scene,
    '#dddddd',
    'white',
    'hatch',
    false,
    'urban-hatch',
  );
  // Act
  const red = createTrafficCar(
    scene,
    '#ab3f32',
    'red',
    'hatch',
    false,
    'urban-hatch',
  );
  // Assert
  try {
    const shell = (car: typeof white) =>
      car.root
        .getChildMeshes()
        .find(
          (mesh) =>
            mesh.name.includes('-trim-') &&
            mesh.material?.name.endsWith('-paint'),
        ) as InstancedMesh;
    expect(shell(white).sourceMesh.geometry).toBe(
      shell(red).sourceMesh.geometry,
    );
    expect(shell(white).material).not.toBe(shell(red).material);
  } finally {
    scene.dispose();
    engine.dispose();
  }
});

it('у купе низкая крыша, поднимаемые фары и штатное антикрыло выше задней оптики', () => {
  // Arrange
  const engine = new NullEngine();
  const scene = new Scene(engine);
  const coupe = createCar(scene, '#227cb6', 'coupe', 'sport', false, 'sport-coupe',
    'standard', {}, { mergeCoachwork: false });
  const closed = createCar(scene, '#227cb6', 'closed', 'sport', false, 'sport-coupe',
    'standard', { headlights: 'closed' }, { mergeCoachwork: false });
  // Act
  const headlights = coupe.lamps.find((mesh) =>
    mesh.name.endsWith('-coupe-projector-lens'),
  )!;
  const wingParts = coupe.rearSpoiler!.getChildMeshes();
  const tailLamps = coupe.lamps.filter(mesh => mesh.material?.name.endsWith('-rear'));
  const housings = coupe.root.getChildMeshes().filter(mesh => mesh.name.endsWith('-coupe-pop-up-housing'));
  housings.forEach(mesh => mesh.computeWorldMatrix(true));
  headlights.computeWorldMatrix(true);
  [...wingParts, ...tailLamps].forEach(mesh => mesh.computeWorldMatrix(true));
  // Assert
  try {
    expect(coupe.profile.height).toBeLessThan(1.31);
    const lensBox = headlights.getBoundingInfo().boundingBox;
    expect(housings).toHaveLength(2);
    expect(housings.some(mesh => {
      const box = mesh.getBoundingInfo().boundingBox;
      return box.maximumWorld.y - box.minimumWorld.y > 0.12 &&
        lensBox.maximumWorld.y <= box.maximumWorld.y + 0.003 &&
        lensBox.minimumWorld.y >= box.minimumWorld.y - 0.003 &&
        lensBox.minimumWorld.x >= box.minimumWorld.x - 0.003 &&
        lensBox.maximumWorld.x <= box.maximumWorld.x + 0.003;
    })).toBe(true);
    expect(closed.root.getChildMeshes().some(mesh => mesh.name.includes('coupe-pop-up-housing'))).toBe(false);
    expect(closed.root.getChildMeshes().filter(mesh => mesh.name.includes('coupe-popup-lid-gap'))).toHaveLength(8);
    expect(wingParts.length).toBeGreaterThan(0);
    expect(tailLamps.length).toBeGreaterThan(0);
    const wingTop = Math.max(...wingParts.map(mesh => mesh.getBoundingInfo().boundingBox.maximumWorld.y));
    const tailTop = Math.max(...tailLamps.map(mesh => mesh.getBoundingInfo().boundingBox.maximumWorld.y));
    expect(wingTop).toBeGreaterThan(tailTop);
    expect(wingTop + coupe.profile.rideHeight).toBeLessThan(coupe.profile.height);
  } finally {
    scene.dispose();
    engine.dispose();
  }
});

it('зеркала Focus имеют высокий короткий корпус и заводскую ширину', () => {
  // Arrange
  const engine = new NullEngine(), scene = new Scene(engine);
  const car = createCar(scene, '#eeeeee', 'focus-mirrors', 'hatch', false,
    'urban-hatch', 'standard', {}, { mergeCoachwork: false });

  // Act
  const boxes = car.root.getChildMeshes().filter((mesh) => mesh.name.endsWith('focus-mirror'))
    .map((mesh) => { mesh.computeWorldMatrix(true); return mesh.getBoundingInfo().boundingBox; });

  // Assert
  try {
    expect(boxes).toHaveLength(2);
    for (const box of boxes) {
      expect(box.maximumWorld.y - box.minimumWorld.y).toBeGreaterThan(0.14);
      expect(box.maximumWorld.y - box.minimumWorld.y).toBeLessThan(0.17);
      expect(box.maximumWorld.z - box.minimumWorld.z).toBeGreaterThan(0.09);
      expect(box.maximumWorld.z - box.minimumWorld.z).toBeLessThan(0.13);
    }
    expect(Math.max(...boxes.map((b) => b.maximumWorld.x)) -
      Math.min(...boxes.map((b) => b.minimumWorld.x))).toBeCloseTo(2.01, 2);
  } finally {
    scene.dispose(); engine.dispose();
  }
});

it('переднее боковое стекло Focus спускается к основанию стойки по обеим сторонам', () => {
  // Arrange
  const engine = new NullEngine();
  const scene = new Scene(engine);
  const focus = createCar(scene, '#eeeeee', 'focus', 'hatch');
  // Act
  const glass = focus.root
    .getChildMeshes()
    .find((mesh) => mesh.material?.name.endsWith('-glass')) as Mesh;
  const positions = glass.getVerticesData(VertexBuffer.PositionKind)!;
  const tips = new Set<number>();
  for (let i = 0; i < positions.length; i += 3) {
    const [x, y, z] = positions.slice(i, i + 3);
    if (Math.abs(x) > 0.74 && y + focus.profile.rideHeight < 0.96 && z > 0.82) {
      tips.add(Math.sign(x));
    }
  }
  // Assert
  try {
    expect(tips).toEqual(new Set([-1, 1]));
  } finally {
    scene.dispose();
    engine.dispose();
  }
});

it('задние фонари Focus выходят на задние крылья и сохраняют отдельные стоп-сигналы', () => {
  // Arrange
  const engine = new NullEngine();
  const scene = new Scene(engine);
  const focus = createCar(scene, '#eeeeee', 'focus', 'hatch');
  // Act
  const tail = focus.lamps.find((mesh) => mesh.name.endsWith('-taillight'))!;
  tail.computeWorldMatrix(true);
  const bounds = tail.getBoundingInfo().boundingBox;
  // Assert
  try {
    expect(bounds.maximumWorld.x).toBeGreaterThan(0.78);
    expect(bounds.minimumWorld.x).toBeLessThan(-0.78);
    expect(bounds.maximumWorld.z - bounds.minimumWorld.z).toBeGreaterThan(0.22);
    expect(focus.brakeLights[0].isVisible).toBe(false);
  } finally {
    scene.dispose();
    engine.dispose();
  }
});

it('неокрашенные детали разных цветов попадают в одну группу инстансинга', () => {
  // Arrange
  const engine = new NullEngine(),
    scene = new Scene(engine);
  const first = createTrafficCar(scene, '#447788', 'first', 'sedan');
  // Act
  const second = createTrafficCar(scene, '#bb4433', 'second', 'sedan');
  // Assert
  try {
    const sources = (car: typeof first, paint: boolean) =>
      car.root
        .getChildMeshes()
        .filter((m) => m.material?.name.endsWith('-paint') === paint)
        .map((m) => (m as InstancedMesh).sourceMesh);
    expect(sources(second, false)).toEqual(sources(first, false));
    expect(sources(second, true)[0]).not.toBe(sources(first, true)[0]);
    expect(
      (sources(first, true)[0].material as PBRMaterial).albedoColor
        .toGammaSpace(true)
        .toHexString()
        .toLowerCase(),
    ).toBe('#447788');
    expect(
      (sources(second, true)[0].material as PBRMaterial).albedoColor
        .toGammaSpace(true)
        .toHexString()
        .toLowerCase(),
    ).toBe('#bb4433');
  } finally {
    scene.dispose();
    engine.dispose();
  }
});
it('цвет лака переводится из sRGB в линейное пространство PBR без потери оттенка', () => {
  // Arrange
  const engine = new NullEngine(),
    scene = new Scene(engine);
  // Act
  const car = createCar(scene, '#e94b18', 'colour');
  // Assert
  try {
    const paint = car.materials.find((m) =>
      m.name.endsWith('-paint'),
    ) as PBRMaterial;
    expect(
      paint.albedoColor.toGammaSpace(true).toHexString().toLowerCase(),
    ).toBe('#e94b18');
  } finally {
    car.dispose();
    scene.dispose();
    engine.dispose();
  }
});
it.each(['sport', 'sedan', 'hatch', 'suv', 'van'] as CarKind[])(
  'кузов %s закрыт снаружи, фары расположены перед ним',
  (kind) => {
    // Arrange
    const engine = new NullEngine(),
      scene = new Scene(engine),
      car = createCar(scene, '#447788', kind, kind);
    try {
      // Act — луч снаружи отбирает только лицевые стороны: тот же отсев, что при отрисовке.
      const paint = car.root
        .getChildMeshes()
        .find(
          (m) =>
            m.name.includes('trim-') && m.material?.name.endsWith('-paint'),
        )! as Mesh;
      paint.computeWorldMatrix(true);
      const frontFace = (a: Vector3, b: Vector3, c: Vector3, ray: Ray) =>
        Vector3.Dot(
          Vector3.Cross(a.subtract(b), c.subtract(b)),
          ray.direction,
        ) < 0;
      const front = new Ray(
        new Vector3(0, kind === 'sport' ? -0.43 : -0.1, 8),
        new Vector3(0, 0, -1),
      );
      const rear = new Ray(new Vector3(0, -0.1, -8), new Vector3(0, 0, 1));
      const top = new Ray(new Vector3(0, 4, -0.3), new Vector3(0, -1, 0));
      const left = new Ray(new Vector3(-4, -0.1, 0), new Vector3(1, 0, 0));
      const right = new Ray(new Vector3(4, -0.1, 0), new Vector3(-1, 0, 0));
      // Assert
      for (const ray of [front, rear, top, left, right])
        expect(paint.intersects(ray, false, frontFace).hit).toBe(true);
      expect(
        paint.intersects(front, false, frontFace).pickedPoint!.z,
      ).toBeGreaterThan(1.8);
      expect(
        paint.intersects(rear, false, frontFace).pickedPoint!.z,
      ).toBeLessThan(-1.8);
      expect(
        paint.intersects(left, false, frontFace).pickedPoint!.x,
      ).toBeLessThan(-0.7);
      expect(
        paint.intersects(right, false, frontFace).pickedPoint!.x,
      ).toBeGreaterThan(0.7);
      expect(
        paint.intersects(top, false, frontFace).pickedPoint!.y,
      ).toBeGreaterThan(car.profile.height - car.profile.rideHeight - 0.04);
      expect(paint.material!.needAlphaBlendingForMesh(paint)).toBe(false);
      expect(paint.material!.disableDepthWrite).toBe(false);
      expect(
        paint.getVerticesData(VertexBuffer.NormalKind)!.every(Number.isFinite),
      ).toBe(true);
      for (const lamp of car.lamps.filter(
        (m) => m.name.includes('headlight') && !m.name.includes('wrap'),
      )) {
        lamp.computeWorldMatrix(true);
        const pos = lamp.getAbsolutePosition();
        const hit = paint.intersects(
          new Ray(new Vector3(pos.x, pos.y, 8), new Vector3(0, 0, -1)),
          false,
        );
        expect(hit.hit && hit.pickedPoint!.z > pos.z).toBe(false);
      }
    } finally {
      car.dispose();
      scene.dispose();
      engine.dispose();
    }
  },
);

it('боковой профиль Focus опускается к порогу, а капот купе сходит к носу', () => {
  // Arrange
  const engine = new NullEngine();
  const scene = new Scene(engine);
  const focus = createCar(scene, '#ebebeb', 'side-focus', 'hatch');
  const coupe = createCar(scene, '#ba2831', 'side-coupe');
  // Act
  const sideRay = (car: typeof focus, height: number, z: number) => {
    const paint = car.root
      .getChildMeshes()
      .find(
        (m) => m.name.includes('trim-') && m.material?.name.endsWith('-paint'),
      ) as Mesh;
    paint.computeWorldMatrix(true);
    return paint.intersects(
      new Ray(
        new Vector3(-4, height - car.profile.rideHeight, z),
        Vector3.Right(),
      ),
      false,
    ).hit;
  };
  // Assert
  try {
    expect(sideRay(focus, 0.21, 0)).toBe(true);
    expect(sideRay(focus, 0.14, 0)).toBe(false);
    expect(sideRay(coupe, 0.39, 1.7)).toBe(true);
    expect(sideRay(coupe, 0.75, 1.7)).toBe(false);
  } finally {
    scene.dispose();
    engine.dispose();
  }
});

it.each(Object.keys(VEHICLE_PROFILES) as VehicleModelId[])(
  'модель %s имеет настоящие арки, ограниченную геометрию и шины на земле',
  (model) => {
    // Arrange
    const engine = new NullEngine(),
      scene = new Scene(engine),
      profile = VEHICLE_PROFILES[model];
    const car = createCar(scene, '#447788', model, profile.kind, false, model);
    try {
      // Act
      const paint = car.root
        .getChildMeshes()
        .find((m) => m.material?.name.endsWith('-paint'))! as Mesh;
      paint.computeWorldMatrix(true);
      const triangleCount = car.root
        .getChildMeshes()
        .reduce((sum, m) => sum + m.getTotalIndices() / 3, 0);
      // Assert
      expect(triangleCount).toBeLessThan(14000);
      for (const wheel of car.wheels) {
        expect(
          wheel.position.y - profile.wheelRadius + profile.rideHeight,
        ).toBeCloseTo(0, 6);
        const ray = new Ray(
          new Vector3(-5, wheel.position.y, wheel.position.z),
          Vector3.Right(),
        );
        expect(paint.intersects(ray, false).hit).toBe(false);
      }
    } finally {
      car.dispose();
      scene.dispose();
      engine.dispose();
    }
  },
);

it('состаренный лак отличается от обычного, стекло и резина не становятся металлом', () => {
  // Arrange
  const engine = new NullEngine(),
    scene = new Scene(engine);
  const normal = createCar(scene, '#447788', 'normal'),
    aged = createCar(
      scene,
      '#447788',
      'aged',
      'sport',
      false,
      'sport-coupe',
      'aged',
    );
  try {
    // Act
    const get = (car: typeof normal, role: string) =>
      car.materials.find((m) => m.name.endsWith(role)) as PBRMaterial;
    // Assert
    expect(get(aged, 'paint').roughness).toBeGreaterThan(
      get(normal, 'paint').roughness!,
    );
    expect(get(aged, 'paint').clearCoat.intensity).toBeLessThan(
      get(normal, 'paint').clearCoat.intensity,
    );
    expect(get(normal, 'rubber').metallic).toBe(0);
    expect(get(normal, 'rubber').roughness).toBeGreaterThan(0.8);
    expect(get(normal, 'glass').metallic).toBe(0);
    expect(get(normal, 'alloy').metallic).toBeGreaterThan(0.8);
  } finally {
    normal.dispose();
    aged.dispose();
    scene.dispose();
    engine.dispose();
  }
});
it('пять типов кузова имеют разные пропорции и реальные размеры в метрах', () => {
  // Arrange
  const engine = new NullEngine(),
    scene = new Scene(engine),
    kinds: CarKind[] = ['sport', 'sedan', 'hatch', 'suv', 'van'];
  const cars = kinds.map((kind) => createCar(scene, '#447788', kind, kind));
  try {
    // Act
    const sizes = cars.map((car) => {
      const b = car.root.getHierarchyBoundingVectors(true);
      return b.max.subtract(b.min);
    });
    // Assert
    expect(new Set(sizes.map((s) => s.y.toFixed(2)))).toHaveLength(5);
    for (const s of sizes) {
      expect(s.x).toBeGreaterThan(1.7);
      expect(s.x).toBeLessThan(2.5);
      expect(s.z).toBeGreaterThan(3.7);
      expect(s.z).toBeLessThan(5.4);
    }
    expect(sizes[0].y).toBeLessThan(sizes[1].y);
    expect(sizes[2].z).toBeLessThan(sizes[1].z);
    expect(sizes[4].y).toBeGreaterThan(sizes[3].y);
  } finally {
    cars.forEach((c) => c.dispose());
    scene.dispose();
    engine.dispose();
  }
});
it('разные кузова одного цвета не подменяются общим прототипом, одинаковые используют его повторно', () => {
  // Arrange
  const engine = new NullEngine(),
    scene = new Scene(engine);
  const sedan = createTrafficCar(scene, '#447788', 'sedan', 'sedan'),
    van = createTrafficCar(scene, '#447788', 'van', 'van');
  const count = scene.materials.length;
  // Act
  const another = createTrafficCar(scene, '#447788', 'van-2', 'van');
  // Assert
  try {
    expect(scene.materials.length).toBe(count);
    expect(van.root.getHierarchyBoundingVectors(true).max.y).toBeGreaterThan(
      sedan.root.getHierarchyBoundingVectors(true).max.y + 0.4,
    );
    expect(another.wheels).toHaveLength(4);
  } finally {
    sedan.dispose();
    van.dispose();
    another.dispose();
    scene.dispose();
    engine.dispose();
  }
});
it('гоночный кузов получает номерные наклейки на обе двери', () => {
  // Arrange
  const engine = new NullEngine(),
    scene = new Scene(engine);
  // Act
  const racer = createCar(scene, '#447788', 'racer', 'sport', true),
    ordinary = createCar(scene, '#447788', 'ordinary', 'sport');
  // Assert
  try {
    const trim = (car: typeof racer) =>
      car.root
        .getChildMeshes()
        .find(
          (m) =>
            m.name.includes('trim-') && m.material?.name.endsWith('-alloy'),
        )!;
    expect(
      trim(racer).getVerticesData(VertexBuffer.PositionKind)!.length,
    ).toBeGreaterThan(
      trim(ordinary).getVerticesData(VertexBuffer.PositionKind)!.length,
    );
  } finally {
    racer.dispose();
    ordinary.dispose();
    scene.dispose();
    engine.dispose();
  }
});
it('разные цвета используют общую геометрию, удаление экземпляра не ломает остальные', () => {
  // Arrange
  const engine = new NullEngine(),
    scene = new Scene(engine);
  const first = createTrafficCar(scene, '#447788', 'first', 'sedan');
  const count = scene.geometries.length;
  // Act
  const second = createTrafficCar(scene, '#bb4433', 'second', 'sedan');
  first.dispose();
  // Assert
  try {
    expect(scene.geometries.length).toBe(count);
    expect(
      second.root.getChildMeshes().every((mesh) => mesh.getTotalVertices() > 0),
    ).toBe(true);
    const third = createTrafficCar(scene, '#447788', 'third', 'sedan');
    expect(third.wheels).toHaveLength(4);
    expect(scene.geometries.length).toBe(count);
    third.dispose();
  } finally {
    second.dispose();
    scene.dispose();
    engine.dispose();
  }
});
