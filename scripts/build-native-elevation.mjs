import { readdir, readFile, writeFile } from 'node:fs/promises';
import path from 'node:path';
import { createDemElevationSource } from './local-map-data.ts';
import { smoothElevation, toLocal } from '../game/geo.ts';
import { SOURCE_TILE_ZOOM, sourceTileBounds } from '../game/source-tiles.ts';
import { TERRAIN_GRID_SIZE, TERRAIN_GRID_WIDTH } from '../game/terrain-policy.ts';

const tiles = 'work/map-full/saint-petersburg/15';
const { center } = JSON.parse(await readFile('native/nevsky/assets/city/city.json', 'utf8'));
const step = TERRAIN_GRID_SIZE / (TERRAIN_GRID_WIDTH - 1);
let west = Infinity, east = -Infinity, south = Infinity, north = -Infinity;
for (const column of await readdir(tiles)) {
  for (const file of await readdir(path.join(tiles, column))) {
    if (!file.endsWith('.tile.json.br')) continue;
    const box = sourceTileBounds({ z: SOURCE_TILE_ZOOM, x: Number(column), y: parseInt(file) });
    west = Math.min(west, box.west);
    east = Math.max(east, box.east);
    south = Math.min(south, box.south);
    north = Math.max(north, box.north);
  }
}
if (!Number.isFinite(west)) throw new Error('В кэше Петербурга нет тайлов.');

const sw = toLocal(south, west, center);
const ne = toLocal(north, east, center);
const margin = TERRAIN_GRID_SIZE / 2;
const size = Math.ceil((Math.max(ne.x - sw.x, ne.z - sw.z) + 2 * margin) / step) * step;
const shape = {
  size,
  width: size / step + 1,
  offsetX: (sw.x + ne.x) / 2,
  offsetZ: (sw.z + ne.z) / 2,
};
const dem = createDemElevationSource({
  cache: 'work/map-cache/terrarium',
  downloadMissing: process.argv.includes('--download-dem'),
});
const raw = await dem(center, new AbortController().signal, shape);
const { width, values } = smoothElevation(raw);
const binary = Buffer.alloc(20 + values.length * 4);
binary.write('DEM1', 0, 'ascii');
binary.writeInt32LE(width, 4);
binary.writeFloatLE(shape.offsetX - size / 2, 8);
binary.writeFloatLE(-shape.offsetZ - size / 2, 12);
binary.writeFloatLE(step, 16);
for (let z = 0; z < width; z++)
  for (let x = 0; x < width; x++)
    binary.writeFloatLE(values[(width - z - 1) * width + x], 20 + (z * width + x) * 4);
const output = 'native/nevsky/assets/city/terrain.bin';
await writeFile(output, binary);
console.log(`${output}, ${width} × ${width}, ${binary.length} байт`);
