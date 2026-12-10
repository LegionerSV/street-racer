using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

internal static class StreamLandmarkArt
{
    private sealed record Replacement(Action<MapArea, Vector3, IReadOnlyDictionary<MapSurface, MeshTriangles>> Add,
        Func<MapArea, MapArea, bool>? ReplacesPart = null);

    private static readonly Dictionary<string, Replacement> Models = new()
    {
        [VosstaniyaObelisk.AreaKey] = new((_, origin, surfaces) =>
            VosstaniyaObelisk.Add(origin, surfaces[MapSurface.MonumentStone], surfaces[MapSurface.MonumentBronze],
                surfaces[MapSurface.RoofGold]), (_, area) => VosstaniyaObelisk.IsReplacedPart(area.Key)),
        [AlexanderColumnArt.AreaKey] = new((_, origin, surfaces) =>
            AlexanderColumnArt.Add(origin, surfaces[MapSurface.MonumentStone], surfaces[MapSurface.MonumentBronze]),
            (_, area) => AlexanderColumnArt.IsReplacedPart(area)),
        [MoscowGateArt.AreaKey] = new((area, origin, surfaces) =>
            MoscowGateArt.Add(area, origin, surfaces[MapSurface.BridgeStone], surfaces[MapSurface.BridgeIron],
                surfaces[MapSurface.MonumentBronze], surfaces[MapSurface.GateInscription])),
        [PushkinMonumentArt.AreaKey] = new((_, origin, surfaces) =>
            PushkinMonumentArt.Add(origin, surfaces[MapSurface.MonumentStone], surfaces[MapSurface.MonumentBronze])),
        [SingerHouseArt.AreaKey] = new(SingerHouseArt.Add, (_, area) => area.Key == "way/827660971"),
        [GostinyDvorArt.AreaKey] = new(GostinyDvorArt.Add, (_, area) => area.Id is 8605230 or 9241917),
        [MikhailovskyPalaceArt.AreaKey] = new(MikhailovskyPalaceArt.Add),
        [AlexandrinskyTheatreArt.AreaKey] = new(AlexandrinskyTheatreArt.Add),
        [StockExchangeArt.AreaKey] = new(StockExchangeArt.Add, StockExchangeArt.IsReplacedPart),
        [KunstkameraArt.AreaKey] = new(KunstkameraArt.Add, KunstkameraArt.IsReplacedPart),
        [MariinskyTheatreArt.AreaKey] = new(MariinskyTheatreArt.Add, MariinskyTheatreArt.IsReplacedPart),
        [SmolnyInstituteArt.AreaKey] = new(SmolnyInstituteArt.Add),
        [RostralColumnArt.North] = new(RostralColumnArt.Add, RostralColumnArt.IsReplacedPart),
        [RostralColumnArt.South] = new(RostralColumnArt.Add, RostralColumnArt.IsReplacedPart),
        [BronzeHorsemanArt.AreaKey] = new((_, origin, surfaces) =>
            BronzeHorsemanArt.Add(origin, surfaces[MapSurface.MonumentStone], surfaces[MapSurface.MonumentBronze])),
        [NicholasMonumentArt.AreaKey] = new((_, origin, surfaces) =>
            NicholasMonumentArt.Add(origin, surfaces[MapSurface.MonumentStone], surfaces[MapSurface.MonumentBronze],
                surfaces[MapSurface.RoofGold])),
        [CatherineMonumentArt.AreaKey] = new((_, origin, surfaces) =>
            CatherineMonumentArt.Add(origin, surfaces[MapSurface.MonumentStone], surfaces[MapSurface.MonumentBronze])),
        [NarvaGateArt.AreaKey] = new(NarvaGateArt.Add),
        [KazanCathedralArt.AreaKey] = new(KazanCathedralArt.Add, KazanCathedralArt.IsReplacedPart),
        [PetrikircheArt.AreaKey] = new(PetrikircheArt.Add),
        [GeneralStaffArt.ArchKey] = new(GeneralStaffArt.Add),
        [AdmiraltyArt.Tower] = new(AdmiraltyArt.Add, AdmiraltyArt.IsReplacedPart),
        [PeterPaulCathedralArt.AreaKey] = new(PeterPaulCathedralArt.Add, PeterPaulCathedralArt.IsReplacedPart),
        [SmolnyCathedralArt.AreaKey] = new(SmolnyCathedralArt.Add, SmolnyCathedralArt.IsReplacedPart),
        [LakhtaTowerArt.AreaKey] = new(LakhtaTowerArt.Add, LakhtaTowerArt.IsReplacedPart),
        [IsaacCathedralArt.AreaKey] = new(IsaacCathedralArt.Add, IsaacCathedralArt.IsReplacedPart),
        [SaviourChurchArt.AreaKey] = new(SaviourChurchArt.Add)
    };
    private static readonly (double Latitude, double Longitude, Func<Vector3, MapArea> Place)[] Standalone =
    [
        (PushkinMonumentArt.Latitude, PushkinMonumentArt.Longitude, PushkinMonumentArt.Footprint),
        (BronzeHorsemanArt.Latitude, BronzeHorsemanArt.Longitude, BronzeHorsemanArt.Footprint),
        (NicholasMonumentArt.Latitude, NicholasMonumentArt.Longitude, NicholasMonumentArt.Footprint),
        (CatherineMonumentArt.Latitude, CatherineMonumentArt.Longitude, CatherineMonumentArt.Footprint)
    ];

    internal static MapArea[] PrepareAreas(MapArea[] areas, CityData city, Rect2 bounds)
    {
        var active = areas.Select(area => (Area: area, Replaces: Models.GetValueOrDefault(area.Key)?.ReplacesPart))
            .Where(item => item.Replaces != null).ToArray();
        if (active.Length > 0)
            areas = areas.Where(area => !active.Any(item => item.Replaces!(item.Area, area))).ToArray();
        if (areas.Any(area => area.Id == FortressWallsArt.Fortress))
            areas = areas.Where(area => area.Id != FortressWallsArt.NikolskayaCurtain).ToArray();
        foreach (var (latitude, longitude, place) in Standalone)
        {
            var center = city.ToLocal(latitude, longitude);
            if (bounds.HasPoint(new Vector2(center.X, center.Z))) areas = [.. areas, place(center)];
        }
        foreach (var site in KlodtHorseArt.Sites)
        {
            var center = city.ToLocal(site.Latitude, site.Longitude);
            if (bounds.HasPoint(new Vector2(center.X, center.Z))) areas = [.. areas, KlodtHorseArt.Footprint(site, center)];
        }
        return areas;
    }

    internal static bool TryAdd(MapArea area, Vector3 origin, IReadOnlyDictionary<MapSurface, MeshTriangles> surfaces)
    {
        if (!Models.TryGetValue(area.Key, out var model)) return false;
        model.Add(area, origin, surfaces);
        return true;
    }

    internal static bool HasCustomFacade(MapArea area) => area.Id is 1453436 or 309796655 or 3229957 or 3229959;

    internal static bool TryAddFacade(MapArea area, Vector3 a, Vector3 b, float ground, CityData city,
        IReadOnlyDictionary<MapSurface, MeshTriangles> surfaces, StreamBuildingCuts cuts) => area.Id switch
    {
        1453436 or 309796655 => GeneralStaffArt.TryAddWingFace(area, a, b, ground,
            city.ToLocal(59.9390433, 30.3158163), surfaces, cuts),
        3229957 or 3229959 => AdmiraltyArt.TryAddWingFace(a, b, ground, surfaces, cuts),
        _ => false
    };
}
