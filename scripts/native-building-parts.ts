import { buildingCoveredByParts, genericPartMayHaveFacadeWindows, windowsForbiddenByTags } from '../game/buildings';
import { boundsOf, SpatialGrid, type Bounds } from '../game/geometry';
import type { Building } from '../game/types';

export function groupUnassignedBuildingParts(buildings: Building[]) {
  const outlines = new SpatialGrid<{ building: Building; bounds: Bounds; size: number }>(250);
  for (const building of buildings) {
    const kind = building.osmTags?.building;
    if (building.part || !kind || kind === 'no' || kind === 'roof' || building.kind === 'ship') continue;
    const bounds = boundsOf(building.footprint);
    const size = (bounds.maxX - bounds.minX) * (bounds.maxZ - bounds.minZ);
    outlines.add({ building, bounds, size }, bounds);
  }

  for (const part of buildings) {
    if (!part.part || part.group || part.osmTags?.['building:part'] === 'roof') continue;
    const bounds = boundsOf(part.footprint);
    const outer = outlines.query(bounds).filter(({ bounds: candidate }) =>
      candidate.minX <= bounds.minX && candidate.maxX >= bounds.maxX &&
      candidate.minZ <= bounds.minZ && candidate.maxZ >= bounds.maxZ)
      .sort((a, b) => a.size - b.size || a.building.id - b.building.id)
      .find(candidate => buildingCoveredByParts(part, [candidate.building]))?.building;
    if (!outer) continue;
    outer.group ??= `${outer.osmType ?? 'way'}/${outer.id}`;
    part.group = outer.group;
    part.groupTags ??= outer.groupTags ?? outer.osmTags;
    const tags = part.osmTags ?? {};
    if (!genericPartMayHaveFacadeWindows(tags) && genericPartMayHaveFacadeWindows(tags, part.groupTags) &&
        !windowsForbiddenByTags(tags)) {
      part.windowPolicy = 'procedural';
      part.kind ??= part.groupTags?.building;
      part.material ??= outer.material;
      part.facadeColour ??= outer.facadeColour;
      if (!part.facadeColour) part.colour = outer.colour;
    }
  }
}
