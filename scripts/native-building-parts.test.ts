import { describe, expect, it } from 'vitest';
import { hasFacadeWindows } from '../game/buildings';
import type { Building } from '../game/types';
import { groupUnassignedBuildingParts } from './native-building-parts';

function building(id: number, x: number, z: number, width: number, size: number, part = false): Building {
  return {
    id, part, height: 12.8, colour: 0, roof: 'flat',
    footprint: [[x, z], [x + width, z], [x + width, z + size], [x, z + size]]
      .map(([x, z]) => ({ x, y: 0, z })),
    osmTags: part ? { 'building:part': 'yes' } : { building: 'office' },
  };
}

describe('Подготовка фасадов для Godot', () => {
  it('привязывает размеченную часть с общей стеной к самому тесному контуру', () => {
    const block = building(1, -2, -2, 26, 20);
    const outline = { ...building(2, 0, 0, 14, 12), osmType: 'relation' as const, group: 'relation/2' };
    const part = building(3, 0, 0, 14, 7, true);
    part.windowPolicy = 'forbid';

    groupUnassignedBuildingParts([block, outline, part]);

    expect(part.group).toBe('relation/2');
    expect(hasFacadeWindows(part)).toBe(true);
    expect(block.group).toBeUndefined();
  });

  it('учитывает отверстия и оставляет явные связи, крыши и частичное покрытие', () => {
    const outline = { ...building(1, 0, 0, 15, 15), holes: [building(5, 4, 4, 4, 4).footprint] };
    const part = building(2, 0, 0, 3, 5, true);
    const courtyard = building(3, 5, 5, 2, 2, true);
    const across = building(4, 13, 8, 5, 3, true);
    const explicit = { ...building(6, 10, 8, 2, 3, true), group: 'relation/57' };
    const roof = { ...building(7, 0, 0, 3, 5, true), osmTags: { 'building:part': 'roof' } };
    const windowless = { ...building(8, 0, 8, 3, 5, true), osmTags: { 'building:part': 'yes', windows: 'no' } };

    groupUnassignedBuildingParts([outline, part, courtyard, across, explicit, roof, windowless]);

    expect([part.group, courtyard.group, across.group, explicit.group, roof.group])
      .toEqual(['way/1', undefined, undefined, 'relation/57', undefined]);
    expect(hasFacadeWindows(windowless)).toBe(false);
  });
});
