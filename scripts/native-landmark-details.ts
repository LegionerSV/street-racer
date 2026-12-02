import { polygonContains, toLocal } from '../game/geo';
import type { Building, Center, Point, World } from '../game/types';

function circle(center: Point, radius: number, steps = 24): Point[] {
  return Array.from({ length: steps }, (_, index) => {
    const angle = 2 * Math.PI * index / steps;
    return { x: center.x + radius * Math.cos(angle), y: center.y, z: center.z + radius * Math.sin(angle) };
  });
}

function centroid(points: Point[]): Point {
  return points.reduce((a, p) => ({
    x: a.x + p.x / points.length, y: a.y + p.y / points.length, z: a.z + p.z / points.length,
  }), { x: 0, y: 0, z: 0 });
}

function addPart(world: World, base: Building, footprint: Point[], minHeight: number, height: number,
  facadeColour: string, roof: string, roofHeight?: number, roofColour = facadeColour) {
  world.buildings.push({
    id: -400000000 - world.buildings.length, part: true, footprint, minHeight, height, facadeColour, roof, roofHeight, roofColour,
    colour: base.colour, kind: base.kind, windowPolicy: 'forbid', material: base.material,
  });
}

function refineIsaac(world: World, dome: Building) {
  const center = centroid(dome.footprint);
  const radius = dome.footprint.reduce((sum, point) =>
    sum + Math.hypot(center.x - point.x, center.z - point.z) / dome.footprint.length, 0);
  dome.footprint = circle(center, radius, 40);
  dome.holes = [];
  dome.facadeColour = '#b29a58';
  dome.roofColour = '#c8a653';
  for (const part of world.buildings.filter(b => b.group === dome.group && b !== dome)) {
    part.facadeColour = part.minHeight && part.minHeight >= 75 ? '#b79a50' : '#999590';
    if ([3229922, 3229926, 3229927, 3229928].includes(part.id)) part.facadeColour = '#82686a';
    if (![3229921, 3229923, 3229924, 3229925].includes(part.id)) continue;
    const center = centroid(part.footprint);
    part.height = 54;
    addPart(world, part, circle(center, 3.2), 53.8, 60, '#746b5f', 'dome', 4.6, '#c2a153');
  }
}

function refineSaviour(world: World, church: Building, center: Center) {
  church.height = 26;
  church.facadeColour = '#94605a';
  church.roofColour = '#555d5b';
  church.windowPolicy = 'forbid';
  for (const [lat, lon, radius, drum, top, enamel] of [
    [59.940072, 30.328923, 5.2, 53, 81, '#567a66'],
    [59.940026, 30.328795, 2.75, 35, 49, '#3d768f'],
    [59.940016, 30.329047, 2.65, 37, 49, '#ad7760'],
    [59.940138, 30.328822, 2.75, 35, 50, '#9d8b52'],
    [59.940123, 30.329057, 2.70, 36, 50, '#557e8a'],
    [59.940103, 30.328455, 5.1, 48, 64, '#bb9a50'],
  ] as const) {
    const anchor = toLocal(lat, lon, center);
    if (!polygonContains(anchor, church.footprint)) continue;
    addPart(world, church, circle(anchor, radius * 1.12, 8), 25.8, drum + .2, '#986a61', 'flat');
    const main = top === 81;
    addPart(world, church, circle(anchor, radius), drum, top - 3, '#684d41',
      main ? 'cone' : 'onion', top - drum - 3, enamel);
    addPart(world, church, circle(anchor, .34, 8), top - 3.2, top, '#b99c57', 'cone', 1.3);
  }
}

function refineWinter(world: World, palace: Building) {
  palace.facadeColour = '#689387';
  palace.roofColour = '#4d665c';
  palace.windowPolicy = 'procedural';
  palace.part = false;
  if (palace.osmTags) {
    palace.osmTags = { ...palace.osmTags };
    delete palace.osmTags['building:part'];
  }
  const ring = palace.footprint;
  const sign = Math.sign(ring.reduce((area, point, i) => {
    const next = ring[(i + 1) % ring.length];
    return area + point.x * next.z - point.z * next.x;
  }, 0));
  for (let i = 0; i < ring.length; i++) {
    const a = ring[i], b = ring[(i + 1) % ring.length];
    const length = Math.hypot(b.x - a.x, b.z - a.z);
    if (length < 12) continue;
    const ux = (b.x - a.x) / length, uz = (b.z - a.z) / length;
    for (const distance of [2, length - 2]) {
      const x = a.x + ux * distance, z = a.z + uz * distance;
      const corners = ([[-.45, -.1], [.45, -.1], [.45, .42], [-.45, .42]] as const)
        .map(([along, out]) => ({
          x: x + ux * along + uz * sign * out, y: a.y, z: z + uz * along - ux * sign * out,
        }));
      addPart(world, palace, corners, 1, 20.8, '#eee1c8', 'flat');
    }
  }
}

function refinePeterAndPaul(world: World, spire: Building) {
  const base = toLocal(59.950105, 30.316005, world.center);
  const limestone = '#dac495';
  const square = (radius: number) => circle(base, radius, 4);
  addPart(world, spire, square(7.4), 25, 53, limestone, 'flat', undefined, '#8e8065');
  addPart(world, spire, square(5.8), 52.8, 64, limestone, 'flat', undefined, '#8e8065');
  addPart(world, spire, circle(base, 4.2), 63.9, 74, limestone, 'dome', 5.5, '#b49755');
  spire.footprint = circle(base, 2.2, 8);
  spire.holes = [];
  spire.minHeight = 73.4;
  spire.supportMinHeight = 73.4;
  spire.roof = 'pyramidal';
  spire.roofHeight = 49;
  spire.roofColour = '#b9964f';
  spire.facadeColour = limestone;
}

export function refineNativeLandmarks(world: World) {
  for (const building of world.buildings.slice()) {
    if (building.id === 3229898 && building.group === 'relation/3229838') refineIsaac(world, building);
    if (building.osmTags?.wikidata === 'Q215208') refineSaviour(world, building, world.center);
    if (building.osmTags?.wikidata === 'Q182147') refineWinter(world, building);
    if (building.id === 3080921 && building.group === 'relation/2594681') refinePeterAndPaul(world, building);
  }
}
