import fs from 'node:fs';
import path from 'node:path';
import { brotliDecompressSync } from 'node:zlib';
import sharpImport from 'sharp';
import {
  NullEngine,
  Scene,
  Vector3,
  PBRMaterial,
  StandardMaterial,
} from '@babylonjs/core';
import { buildWorld } from '../game/network';
import { buildChunk } from '../game/chunks';
import { prepareChunkTransfer } from '../game/chunk-transfer';
import { respawnPose } from '../game/driving-safety';
import { facadeSurface } from '../game/surface-textures';
import { createCar } from '../game/vehicle-model';
import type {
  ElevationGrid,
  MeshData,
  OSMElement,
  RegionData,
} from '../game/types';
import { GltfScene } from './native-gltf';

const dest = 'native/nevsky/assets';
const sharp = sharpImport as (
  pixels: Uint8Array,
  options: { raw: { width: number; height: number; channels: 4 } },
) => { png(): { toBuffer(): Promise<Buffer> } };
const read = (file: string) =>
  JSON.parse(brotliDecompressSync(fs.readFileSync(file)).toString());
function grid(raw: ElevationGrid): ElevationGrid {
  return {
    ...raw,
    values: Float32Array.from(raw.values),
    patches: raw.patches?.map(grid),
  };
}

async function bakeCity() {
  const region: RegionData = read('game/fixtures/nevsky-video.json.br');
  region.elevation = grid(read('game/fixtures/nevsky-wide-elevation.json.br'));
  const elements = new Map<string, OSMElement>();
  for (const x of [19144, 19145, 19146]) {
    for (const y of [9527, 9528]) {
      const tile = read(
        path.join(
          process.argv[2] ?? 'work/map-full/saint-petersburg',
          '15',
          String(x),
          y + '.tile.json.br',
        ),
      );
      for (const e of tile.elements as OSMElement[])
        elements.set(e.type + e.id, e);
    }
  }
  for (const e of region.elements) elements.set(e.type + e.id, e);
  region.elements = [...elements.values()];
  const world = buildWorld(region, false);
  const city = new GltfScene(),
    base = city.material('Окраска по вершинам'),
    water = city.material('Вода', [0.032, 0.147, 0.216]);
  const facades: number[][] = [];
  for (const withWindows of [true, false]) {
    const styles: number[] = [];
    for (const style of ['brick', 'stone', 'modern', 'wood'] as const) {
      const { diffuse } = facadeSurface(style, 128, withWindows);
      const png = await sharp(diffuse, {
        raw: { width: 128, height: 128, channels: 4 },
      })
        .png()
        .toBuffer();
      styles.push(
        city.material(style + (withWindows ? '' : '-solid'), [1, 1, 1], png),
      );
    }
    facades.push(styles);
  }
  for (let x = -3; x < 3; x++)
    for (let z = -1; z < 1; z++) {
      const { chunk } = prepareChunkTransfer(buildChunk(world, x + ',' + z, 0));
      const group = city.node('Block_' + (x + 3) + '_' + (z + 1));
      for (const role of [
        'terrain',
        'shoulders',
        'sidewalks',
        'paved',
        'road',
        'structures',
        'buildings',
        'landmarks',
        'markings',
        'windows',
        'water',
      ] as const) {
        const mesh = chunk[role];
        const collide = !['markings', 'windows', 'water'].includes(role);
        const ground = [
          'road',
          'terrain',
          'shoulders',
          'sidewalks',
          'paved',
          'markings',
          'water',
        ].includes(role);
        if (mesh)
          city.mesh(role + (collide ? '-col' : ''), mesh, role === 'water' ? water : base, group, ground);
      }
      for (const [i, layers] of [chunk.facades, chunk.bareFacades].entries()) {
        layers?.forEach((mesh, index) => {
          if (mesh.uvs) mesh.uvs = mesh.uvs.map((v) => v * 0.5);
          city.mesh(
            'Facade' + i + '_' + index + '-col',
            mesh,
            facades[i][index],
            group,
          );
        });
      }
    }
  const poses = world.edges
    .filter(
      (e) =>
        !e.blocked &&
        !e.unloaded &&
        e.name === 'Невский проспект' &&
        e.points.at(-1)!.x > e.points[0].x &&
        e.length > 5,
    )
    .flatMap((edge) => {
      const poses = [];
      for (
        let distance = Math.min(edge.length / 2, 8);
        distance < edge.length;
        distance += 14
      ) {
        const { point: p, heading } = respawnPose(edge, 'right', distance);
        if (Math.abs(p.x) < 725 && Math.abs(p.z) < 225)
          poses.push([p.x, p.y, -p.z, -heading]);
      }
      return poses;
    })
    .sort((a, b) => a[0] - b[0]);
  if (poses.length < 20 || poses.at(-1)![0] - poses[0][0] < 1050)
    throw new Error('Недостаточная длина Невского');
  const start = poses.reduce((best, p) =>
    Math.abs(p[0] + 505) < Math.abs(best[0] + 505) ? p : best,
  );
  city.save(dest + '/nevsky.glb');
  fs.writeFileSync(
    dest + '/route.json',
    JSON.stringify({ bounds: [-750, 750, -250, 250], start, poses }),
  );
  console.log('Точки проезда:', poses.length, 'старт:', start);
}

function bakeCar() {
  const engine = new NullEngine(),
    scene = new Scene(engine),
    visual = createCar(scene, '#268fba', 'player');
  const gltf = new GltfScene();
  const wheels = visual.wheels.map((wheel, i) =>
    gltf.node('Wheel' + i, undefined, [
      wheel.position.x,
      wheel.position.y,
      -wheel.position.z,
    ]),
  );
  const materials = new Map(
    visual.materials.map((mat) => {
      const pbr = mat instanceof PBRMaterial ? mat : null;
      const color = pbr?.albedoColor ?? (mat as StandardMaterial).diffuseColor;
      return [
        mat,
        gltf.material(
          mat.name,
          [color.r, color.g, color.b],
          undefined,
          pbr?.metallic ?? 0,
          pbr?.roughness ?? 0.65,
        ),
      ];
    }),
  );
  for (const mesh of visual.root.getChildMeshes()) {
    const p = mesh.getVerticesData('position'),
      normals = mesh.getVerticesData('normal'),
      indices = mesh.getIndices();
    if (!mesh.isVisible || !p || !indices || !mesh.material) continue;
    const wheel = visual.wheels.findIndex((w) => mesh.isDescendantOf(w));
    const origin = wheel < 0 ? Vector3.Zero() : visual.wheels[wheel].position;
    const data: MeshData = {
      positions: [],
      indices: Array.from(indices),
      normals: [],
    };
    const transform = mesh.computeWorldMatrix(true);
    const normalMatrix = transform.clone();
    transform.toNormalMatrix(normalMatrix);
    for (let i = 0; i < p.length; i += 3) {
      const v = Vector3.TransformCoordinates(
        Vector3.FromArray(p, i),
        transform,
      ).subtract(origin);
      data.positions.push(v.x, v.y, v.z);
      if (normals) {
        const n = Vector3.TransformNormal(
          Vector3.FromArray(normals, i),
          normalMatrix,
        ).normalize();
        data.normals!.push(n.x, n.y, n.z);
      }
    }
    gltf.mesh(mesh.name, data, materials.get(mesh.material)!, wheels[wheel]);
  }
  gltf.save(dest + '/sport.glb');
  scene.dispose();
  engine.dispose();
}

fs.mkdirSync(dest, { recursive: true });
await bakeCity();
bakeCar();
