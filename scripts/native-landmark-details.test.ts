import { expect, it } from 'vitest';
import { toLocal } from '../game/geo';
import { hasFacadeWindows } from '../game/buildings';
import type { Building, World } from '../game/types';
import { refineNativeLandmarks } from './native-landmark-details';

const center = { lat: 59.94, lon: 30.3289 };
function building(id: number, wikidata: string, height: number): Building {
  const footprint = [[59.9398, 30.3282], [59.9398, 30.3298], [59.9404, 30.3298], [59.9404, 30.3282]]
    .map(([lat, lon]) => toLocal(lat, lon, center));
  return { id, footprint, height, roof: 'flat', colour: .2, osmTags: { wikidata } };
}

it('сохраняет контур Спаса, делит 81 м между корпусом и главами и не меняет соседей', () => {
  const church = building(28966446, 'Q215208', 81);
  const ordinary = building(8101, '', 81);
  const world = { center, buildings: [church, ordinary] } as World;
  const footprint = church.footprint;

  refineNativeLandmarks(world);

  expect(church.footprint).toBe(footprint);
  expect(church.height).toBe(26);
  expect(world.buildings.slice(2).filter(part => part.roof === 'onion')).toHaveLength(5);
  expect(Math.max(...world.buildings.slice(2).map(part => part.height))).toBe(81);
  expect(ordinary.height).toBe(81);
});

it('возвращает окнам и светлому декору Зимнего дворца отдельные поверхности', () => {
  const palace = building(69424, 'Q182147', 22);
  palace.osmTags!['building:part'] = 'base';
  palace.windowPolicy = 'forbid';
  const world = { center, buildings: [palace] } as World;

  refineNativeLandmarks(world);

  expect(palace.facadeColour).toBe('#689387');
  expect(hasFacadeWindows(palace)).toBe(true);
  expect(world.buildings.slice(1).every(part => part.facadeColour === '#eee1c8')).toBe(true);
  expect(world.buildings.length).toBeGreaterThan(1);
});
