import fs from 'node:fs';
import path from 'node:path';
import { NullEngine, PBRMaterial, Scene, StandardMaterial, Vector3 } from '@babylonjs/core';
import { createCar } from '../game/vehicle-model';
import { VEHICLE_PROFILES, type VehicleModelId } from '../game/vehicle-profiles';
import type { MeshData } from '../game/types';
import type { VehicleTuning } from '../game/vehicle-coachwork';
import { GltfScene } from './native-gltf';

const gameFolder = path.resolve('native/nevsky/assets/traffic');
const selection = process.argv.find(arg => arg.startsWith('--models='))?.slice(9);
const inspection = process.argv.includes('--inspection');
const referenceVariants = process.argv.includes('--reference-variants');
const preview = selection !== undefined || inspection || referenceVariants;
const folder = path.resolve(process.env.VEHICLE_PREVIEW_DIR ?? (preview ? 'work/vehicle-preview' : gameFolder));
if (preview && folder === gameFolder) throw new Error('Для выборочной проверки укажите отдельный каталог кузовов.');
const authoredFolder = path.resolve('native/vehicle-models');
type Dimensions = Pick<(typeof VEHICLE_PROFILES)[VehicleModelId],
  'length' | 'width' | 'height' | 'wheelbase' | 'track' | 'wheelRadius'>;
const authored = inspection
  ? {}
  : JSON.parse(fs.readFileSync(path.join(authoredFolder, 'dimensions.json'), 'utf8')) as
      Partial<Record<VehicleModelId, Dimensions>>;
const engine = new NullEngine();
const scene = new Scene(engine);
fs.mkdirSync(folder, { recursive: true });

function bakeModel(id: VehicleModelId, file: string = id, tuning: VehicleTuning = {}) {
  const profile = VEHICLE_PROFILES[id];
  const player = file !== id;
  const visual = createCar(scene, player ? '#268fba' : '#909090', file, profile.kind,
    profile.kind === 'sport' && !player, id, 'standard', tuning,
    { mergeCoachwork: !inspection });
  const gltf = new GltfScene();
  const wheels = visual.wheels.map((wheel, i) =>
    gltf.node('Wheel' + i, undefined, [wheel.position.x, wheel.position.y, -wheel.position.z]),
  );
  const spoiler = visual.rearSpoiler;
  const spoilerNode = spoiler && gltf.node('RearSpoiler', undefined,
    [spoiler.position.x, spoiler.position.y, -spoiler.position.z]);
  const lights = [
    [visual.brakeLights, gltf.node('BrakeLights')],
    [visual.indicators[0], gltf.node('LeftIndicator')],
    [visual.indicators[1], gltf.node('RightIndicator')],
  ] as const;
  const materials = new Map(visual.materials.map(mat => {
    const pbr = mat instanceof PBRMaterial ? mat : null;
    const color = pbr?.albedoColor ?? (mat as StandardMaterial).diffuseColor;
    return [mat, gltf.material(mat.name, [color.r, color.g, color.b], undefined,
      pbr?.metallic ?? 0, pbr?.roughness ?? .65)] as const;
  }));
  for (const mesh of visual.root.getChildMeshes()) {
    const light = lights.find(([parts]) => parts.includes(mesh));
    const positions = mesh.getVerticesData('position');
    const normals = mesh.getVerticesData('normal');
    const indices = mesh.getIndices();
    if ((!mesh.isVisible && !light) || !positions || !indices || !mesh.material) continue;
    const wheel = visual.wheels.findIndex(w => mesh.isDescendantOf(w));
    const attachment = spoiler && mesh.isDescendantOf(spoiler) ? spoiler : undefined;
    const origin = attachment?.position ?? visual.wheels[wheel]?.position ?? Vector3.Zero();
    const parent = light?.[1] ?? (attachment ? spoilerNode : wheels[wheel]);
    const data: MeshData = { positions: [], normals: [], indices: Array.from(indices) };
    const world = mesh.computeWorldMatrix(true);
    const normalTransform = world.clone();
    world.toNormalMatrix(normalTransform);
    for (let i = 0; i < positions.length; i += 3) {
      const p = Vector3.TransformCoordinates(Vector3.FromArray(positions, i), world).subtract(origin);
      data.positions.push(p.x, p.y, p.z);
      if (normals) {
        const n = Vector3.TransformNormal(Vector3.FromArray(normals, i), normalTransform).normalize();
        data.normals!.push(n.x, n.y, n.z);
      }
    }
    gltf.mesh(mesh.name, data, materials.get(mesh.material)!, parent);
  }
  gltf.save(folder + '/' + file + '.glb');
  visual.dispose();
}

try {
  const models = (selection?.split(',') ?? Object.keys(VEHICLE_PROFILES)) as VehicleModelId[];
  for (const model of models) if (!(model in VEHICLE_PROFILES)) throw new Error('Неизвестная модель: ' + model);
  for (const model of models) {
    if (authored[model]) {
      fs.copyFileSync(path.join(authoredFolder, model + '.glb'), path.join(folder, model + '.glb'));
    } else {
      bakeModel(model);
    }
  }
  if (models.includes('sport-coupe')) {
    if (authored['sport-coupe']) {
      fs.copyFileSync(path.join(folder, 'sport-coupe.glb'), path.join(folder, 'player.glb'));
      if (folder === gameFolder) {
        fs.copyFileSync(path.join(folder, 'sport-coupe.glb'), 'native/nevsky/assets/sport.glb');
      }
    } else {
      bakeModel('sport-coupe', 'player', { rearSpoiler: 'sport' });
    }
  }
  if (models.includes('sport-coupe') && referenceVariants) {
    bakeModel('sport-coupe', 'rx-high-raised', { rearSpoiler: 'sport' });
    bakeModel('sport-coupe', 'rx-oem-raised', { rearSpoiler: 'stock' });
    bakeModel('sport-coupe', 'rx-high-closed', { rearSpoiler: 'sport', headlights: 'closed' });
    bakeModel('sport-coupe', 'rx-low-closed', { rearSpoiler: 'low', headlights: 'closed' });
    bakeModel('sport-coupe', 'rx-factory-closed', { rearSpoiler: 'stock', headlights: 'closed', frontFogLights: true });
  }
  fs.writeFileSync(folder + '/fleet.json', JSON.stringify(models.map(id => ({
    id, ...VEHICLE_PROFILES[id], ...authored[id],
  }))));
  console.log('Подготовлено кузовов:', models.length);
} finally {
  scene.dispose();
  engine.dispose();
}
