import { writeFileSync } from 'node:fs';
import type { MeshData } from '../game/types';

type NodeData = {
  name: string;
  mesh?: number;
  translation?: number[];
  children?: number[];
};
type Material = {
  name: string;
  doubleSided: boolean;
  pbrMetallicRoughness: Record<string, unknown>;
};

// glTF uses right-handed coordinates. Reflect Z in positions and normals when writing Babylon geometry.
export class GltfScene {
  private binary: Buffer[] = [];
  private bytes = 0;
  private views: { buffer: number; byteOffset: number; byteLength: number }[] =
    [];
  private accessors: object[] = [];
  private materials: Material[] = [];
  private meshes: object[] = [];
  private nodes: NodeData[] = [];
  private roots: number[] = [];
  private images: object[] = [];
  private textures: object[] = [];

  private view(bytes: Buffer) {
    const index = this.views.length;
    this.views.push({
      buffer: 0,
      byteOffset: this.bytes,
      byteLength: bytes.length,
    });
    const pad = (4 - (bytes.length % 4)) % 4;
    this.binary.push(bytes, Buffer.alloc(pad));
    this.bytes += bytes.length + pad;
    return index;
  }

  private accessor(
    data: Float32Array | Uint32Array | Uint8Array,
    type: string,
    count: number,
    extra: object = {},
  ) {
    return (
      this.accessors.push({
        bufferView: this.view(
          Buffer.from(data.buffer, data.byteOffset, data.byteLength),
        ),
        componentType:
          data instanceof Float32Array
            ? 5126
            : data instanceof Uint32Array
              ? 5125
              : 5121,
        count,
        type,
        ...extra,
      }) - 1
    );
  }

  material(
    name: string,
    color: number[] = [1, 1, 1],
    png?: Buffer,
    metallic = 0,
    roughness = 0.85,
  ) {
    const pbr: Record<string, unknown> = {
      baseColorFactor: [...color, 1],
      metallicFactor: metallic,
      roughnessFactor: roughness,
    };
    if (png) {
      const source =
        this.images.push({
          bufferView: this.view(png),
          mimeType: 'image/png',
        }) - 1;
      pbr.baseColorTexture = { index: this.textures.push({ source }) - 1 };
    }
    return (
      this.materials.push({
        name,
        doubleSided: true,
        pbrMetallicRoughness: pbr,
      }) - 1
    );
  }

  node(name: string, parent?: number, translation?: number[]) {
    const index =
      this.nodes.push({ name, ...(translation ? { translation } : {}) }) - 1;
    if (parent === undefined) this.roots.push(index);
    else (this.nodes[parent].children ??= []).push(index);
    return index;
  }

  mesh(
    name: string,
    data: MeshData,
    material: number,
    parent?: number,
    ground = false,
  ) {
    if (!data.indices.length) return;
    const positions = Float32Array.from(data.positions);
    const min = [Infinity, Infinity, Infinity],
      max = [-Infinity, -Infinity, -Infinity];
    for (let i = 0; i < positions.length; i++) {
      const axis = i % 3;
      if (axis === 2) positions[i] = -positions[i];
      min[axis] = Math.min(min[axis], positions[i]);
      max[axis] = Math.max(max[axis], positions[i]);
    }
    const count = positions.length / 3;
    const attributes: Record<string, number> = {
      POSITION: this.accessor(positions, 'VEC3', count, { min, max }),
    };
    if (data.normals?.length) {
      const normals = Float32Array.from(data.normals, (v, i) =>
        i % 3 === 2 ? -v : v,
      );
      if (ground)
        for (let i = 0; i < normals.length; i += 3) {
          if (normals[i + 1] >= 0) continue;
          normals[i] *= -1;
          normals[i + 1] *= -1;
          normals[i + 2] *= -1;
        }
      attributes.NORMAL = this.accessor(normals, 'VEC3', count);
    }
    if (data.colors?.length) {
      attributes.COLOR_0 = this.accessor(
        Uint8Array.from(data.colors, (v) =>
          Math.round(Math.max(0, Math.min(1, v)) * 255),
        ),
        'VEC4',
        count,
        { normalized: true },
      );
    }
    if (data.uvs?.length)
      attributes.TEXCOORD_0 = this.accessor(
        Float32Array.from(data.uvs),
        'VEC2',
        count,
      );
    const faces = Uint32Array.from(data.indices);
    // Jolt's one-sided road triangles must face the suspension rays from above.
    if (ground)
      for (let i = 0; i < faces.length; i += 3) {
        const a = faces[i] * 3,
          b = faces[i + 1] * 3,
          c = faces[i + 2] * 3;
        const ny =
          (positions[b + 2] - positions[a + 2]) *
            (positions[c] - positions[a]) -
          (positions[b] - positions[a]) * (positions[c + 2] - positions[a + 2]);
        if (ny < 0) [faces[i + 1], faces[i + 2]] = [faces[i + 2], faces[i + 1]];
      }
    const indices = this.accessor(faces, 'SCALAR', data.indices.length);
    this.nodes[this.node(name, parent)].mesh =
      this.meshes.push({
        name,
        primitives: [{ attributes, indices, material }],
      }) - 1;
  }

  save(path: string) {
    const json = Buffer.from(
      JSON.stringify({
        asset: { version: '2.0', generator: 'Street Racer' },
        scene: 0,
        scenes: [{ nodes: this.roots }],
        nodes: this.nodes,
        meshes: this.meshes,
        materials: this.materials,
        ...(this.images.length
          ? { textures: this.textures, images: this.images }
          : {}),
        buffers: [{ byteLength: this.bytes }],
        bufferViews: this.views,
        accessors: this.accessors,
      }),
    );
    const jsonSize = Math.ceil(json.length / 4) * 4;
    const header = Buffer.alloc(20);
    header.write('glTF');
    header.writeUInt32LE(2, 4);
    header.writeUInt32LE(28 + jsonSize + this.bytes, 8);
    header.writeUInt32LE(jsonSize, 12);
    header.write('JSON', 16);
    const bin = Buffer.alloc(8);
    bin.writeUInt32LE(this.bytes);
    bin.write('BIN', 4);
    writeFileSync(
      path,
      Buffer.concat([
        header,
        json,
        Buffer.alloc(jsonSize - json.length, 32),
        bin,
        ...this.binary,
      ]),
    );
  }
}
