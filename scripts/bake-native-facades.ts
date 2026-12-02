import fs from 'node:fs/promises';
import path from 'node:path';
import sharpImport from 'sharp';
import { facadeSurface } from '../game/surface-textures';

const directory = 'native/nevsky/assets/facades';
const size = 128;
const sharp = sharpImport as (
  pixels: Uint8Array,
  options: { raw: { width: number; height: number; channels: 4 } },
) => { png(): { toFile(path: string): Promise<unknown> } };
await fs.mkdir(directory, { recursive: true });

for (const style of ['brick', 'stone', 'modern', 'wood'] as const) {
  for (const windows of [true, false]) {
    const { diffuse } = facadeSurface(style, size, windows);
    await sharp(diffuse, { raw: { width: size, height: size, channels: 4 } })
      .png()
      .toFile(path.join(directory, `${windows ? '' : 'bare-'}${style}.png`));
  }
}
