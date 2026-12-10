using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Godot;

public partial class StreamCityDetailsCheck : Node3D
{
    private sealed record Sample(CityStream Stream, Vector3 Point, SurfaceData Mesh);
    private readonly List<Sample> samples = [];
    private const float WallRayReach = .4f;
    private MapTileCache? cache;
    private int failures, settled;
    private ulong began;
    private PlayerCar? car;
    private Vector3? obeliskStep;
    private Vector3 driveStart, driveDirection;
    private int driveTicks;
    private bool droveOnJunction;
    private const float DriveLength = 16;

    public override void _Ready()
    {
        var city = CityData.Read();
        var arg = OS.GetCmdlineUserArgs().Single(a => a.StartsWith("--map-cache=", StringComparison.Ordinal));
        city.TileCache = cache = new MapTileCache(arg[12..], city.Center);
        var builder = new StreetMapBuilder(cache, city);

        var (park, avenue) = Build(59.86568, 30.32072);
        var wall = park.Surfaces.FirstOrDefault(item => StreamFacades.Texture(item.Key) is { } name && !name.StartsWith("bare-")).Value;
        Check(wall?.UV?.Length == wall?.Vertices.Length && wall?.UV?.Distinct().Count() > 4 &&
            park.Surfaces.ContainsKey(MapSurface.FacadeTrim),
            "Московский проспект: текстурированные фасады и объёмные карнизы");
        Check(park.Surfaces.Values.Any(surface => surface.CollisionVertices is { Length: > 0 } hull &&
                hull.Length < surface.Vertices.Length) && park.Surfaces.ContainsKey(MapSurface.FacadeGlass),
            "Московский проспект: окна рисуются отдельной геометрией");
        Check(park.Surfaces.TryGetValue(MapSurface.FacadeWindowTrim, out var trim) &&
            trim.Indices is { } indices && trim.Vertices.Length < indices.Length,
            "Московский проспект: общие вершины окон используются повторно");
        var (bank, embankment) = Build(59.9160078, 30.4139238);
        bank.Surfaces.TryGetValue(MapSurface.Quay, out var wallAtWater);
        Check(wallAtWater?.Normals.All(n => Math.Abs(n.Y) < .001f) == true &&
            bank.Surfaces.TryGetValue(MapSurface.Water, out var water) &&
            wallAtWater.Vertices.Max(p => p.Y) > water.Vertices.Max(p => p.Y) &&
            wallAtWater.Vertices.Max(p => p.Y) - water.Vertices.Min(p => p.Y) < 6 &&
            wallAtWater.Vertices.Min(p => p.Y) < water.Vertices.Min(p => p.Y),
            "Октябрьская набережная: вертикальная стена пересекает воду на местной отметке высоты");
        Check(wallAtWater?.UV is { } shoreUv && shoreUv.Length == wallAtWater.Vertices.Length &&
            shoreUv.Min(uv => uv.Y) < 0 && shoreUv.Max(uv => uv.Y) > 0,
            "Камень набережной получает высоту относительно местной воды");
        var (crossing, square) = Build(59.8616838, 30.3186354);
        crossing.Surfaces.TryGetValue(MapSurface.Junction, out var tarmac);
        Check(tarmac?.Normals.All(n => n.Y > .99f) == true,
            "Площадь Братьев Стругацких: единая площадка перекрёстка с опорой сверху");

        CheckFacadePolicy();
        CheckFacadeProfiles();
        CheckFacadePaint();
        CheckWindowLayouts();
        CheckLandmarkColour();
        var (petrikirche, _) = Build(59.93684, 30.32389);
        var churchFront = city.ToLocal(59.936600, 30.323786);
        var churchRoof = petrikirche.Surfaces.GetValueOrDefault(MapSurface.RoofSeam)?.Vertices
            .Where(p => Near(p, churchFront, 20) && p.Y > 27).ToArray() ?? [];
        Check(churchRoof.Any(p => p.X < churchFront.X - 7) && churchRoof.Any(p => p.X > churchFront.X + 7) &&
            churchRoof.All(p => Math.Abs(p.X - churchFront.X) > 4),
            "Петрикирхе: две раздельные квадратные башни над фасадом со стороны Невского");
        var (kioskBlock, kiosk) = Build(59.935929, 30.323614);
        var kioskMesh = kioskBlock.Surfaces[MapSurface.Buildings].Vertices.Where(point => Near(point, kiosk, 3)).ToArray();
        var kioskGround = kioskBlock.Surfaces[MapSurface.Terrain].Vertices.Where(point => Near(point, kiosk, 3)).ToArray();
        Check(kioskMesh.Length > 0 && kioskGround.Length > 0 &&
            kioskMesh.Max(point => point.Y) - kioskGround.Max(point => point.Y) is > 2.8f and < 3.4f,
            "Театральная касса у Петрикирхе: высота киоска соответствует одному этажу");
        CheckJunctionRules();
        CheckWaterfrontRules();
        (Vector3 Point, SurfaceData Mesh)? obeliskSample = null;
        if (OS.GetCmdlineUserArgs().Contains("--osm-monument-check"))
        {
            CheckRostralColumn(Build(59.94467, 30.3050313), "Северная Ростральная колонна");
            CheckRostralColumn(Build(59.9431034, 30.3068997), "Южная Ростральная колонна");
            var (monument, position) = Build(59.9390433, 30.3158163);
            Check(monument.Surfaces.TryGetValue(MapSurface.MonumentStone, out var stone) &&
                stone.Vertices.Any(p => Near(p, position, 8)) &&
                (monument.Surfaces.GetValueOrDefault(MapSurface.FacadeGlass)?.Vertices.All(p => !Near(p, position, 8)) ?? true),
                "Александровская колонна и её постамент собраны из тайла без фасадного стекла");
            var columnBase = stone?.Vertices.Where(p => Near(p, position, 8)).Select(p => p.Y).DefaultIfEmpty().Min() ?? 0;
            var sculpture = monument.Surfaces.GetValueOrDefault(MapSurface.MonumentBronze)?.Vertices
                .Where(p => Near(p, position, 8)).ToArray() ?? [];
            var wings = sculpture.Where(p => p.Y > columnBase + 43 && p.Y < columnBase + 45.5f).ToArray();
            Check(sculpture.Any(p => p.Y > columnBase + 5 && p.Y < columnBase + 8) && wings.Length > 100 &&
                Math.Abs(sculpture.Max(p => p.Y) - columnBase - 47.5f) < .35f,
                "Александровская колонна: бронзовые рельефы, объёмный ангел с крыльями и крест на высоте 47,5 м");

            var (obelisk, obeliskPosition) = Build(59.9309467, 30.3618665);
            var granite = Nearby(MapSurface.MonumentStone);
            var bronze = Nearby(MapSurface.MonumentBronze);
            var gold = Nearby(MapSurface.RoofGold);
            var baseHeight = granite.Select(p => p.Y).DefaultIfEmpty().Min();
            var shaft = granite.Where(p => p.Y > baseHeight + 20).ToArray();
            Check(shaft.Length > 0 && shaft.All(p => Near(p, obeliskPosition, 2)) &&
                bronze.Length > 0 && bronze.Max(p => p.Y) < baseHeight + 12 && gold.Length > 0 &&
                Math.Abs(gold.Max(p => p.Y) - baseHeight - 36) < 1,
                "Площадь Восстания: узкий гранитный обелиск с бронзовым декором и золотой звездой на высоте 36 м");
            if (obelisk.Surfaces.TryGetValue(MapSurface.MonumentStone, out var obeliskStone) && granite.Length > 0)
            {
                obeliskStep = (obeliskPosition with { Y = baseHeight + 1.18f }) + Vector3.Right * 3;
                obeliskSample = (obeliskPosition, obeliskStone);
            }

            Vector3[] Nearby(MapSurface surface) => obelisk.Surfaces.GetValueOrDefault(surface)?.Vertices
                .Where(p => Near(p, obeliskPosition, 9)).ToArray() ?? [];

            var (gate, gatePosition) = Build(59.8914036, 30.3194286);
            var gateStone = gate.Surfaces.GetValueOrDefault(MapSurface.BridgeStone)?.Vertices
                .Where(p => Near(p, gatePosition, 19)).ToArray() ?? [];
            var gateIron = gate.Surfaces.GetValueOrDefault(MapSurface.BridgeIron)?.Vertices
                .Where(p => Near(p, gatePosition, 19)).ToArray() ?? [];
            var gateFloor = gateStone.Select(p => p.Y).DefaultIfEmpty().Min();
            var gateBronze = gate.Surfaces.GetValueOrDefault(MapSurface.MonumentBronze)?.Vertices
                .Where(p => Near(p, gatePosition, 19)).ToArray() ?? [];
            var supports = new List<Vector3>();
            foreach (var point in gateIron.Where(p => Math.Abs(p.Y - gateFloor - 8.15f) < .02f))
                if (supports.All(center => !Near(point, center, 3))) supports.Add(point);
            Check(supports.Count == 12 && supports.All(p => !Near(p, gatePosition, 2)) && gateBronze.Length > 0 &&
                Math.Abs(gateBronze.Max(p => p.Y) - gateFloor - 23.89f) < .25f,
                "Московские ворота: двенадцать раздельных чугунных колонн и открытый центральный пролёт");
            Check(gate.Surfaces.GetValueOrDefault(MapSurface.GateInscription)?.UV is { Length: 12 } &&
                GD.Load<Texture2D>(MoscowGateArt.LetteringPath) is { } lettering && lettering.GetWidth() == 2048,
                "Московские ворота: русская и латинская надписи имеют раздельную развёртку и текстуру");

            var (pushkin, pushkinPosition) = Build(59.937269, 30.331653);
            var pedestal = pushkin.Surfaces.GetValueOrDefault(MapSurface.MonumentStone)?.Vertices
                .Where(p => Near(p, pushkinPosition, 2.5f)).ToArray() ?? [];
            var statue = pushkin.Surfaces.GetValueOrDefault(MapSurface.MonumentBronze)?.Vertices
                .Where(p => Near(p, pushkinPosition, 3)).ToArray() ?? [];
            var pushkinFloor = pedestal.Select(p => p.Y).DefaultIfEmpty().Min();
            Check(pedestal.Length > 0 && statue.Length > 0 && Math.Abs(pedestal.Max(p => p.Y) - pushkinFloor - 4.5f) < .25f &&
                Math.Abs(statue.Max(p => p.Y) - pushkinFloor - 8.6f) < .25f &&
                statue.Any(p => p.X < pushkinPosition.X - 1.65f && p.Y > pushkinFloor + 6 && p.Y < pushkinFloor + 8.2f),
                "Площадь Искусств: гранитный постамент и бронзовая фигура Пушкина с вытянутой правой рукой");

            var (singer, _) = Build(59.93587, 30.32590);
            var singerTower = city.ToLocal(59.935651, 30.325994);
            var glazing = singer.Surfaces.GetValueOrDefault(MapSurface.LandmarkGlazing)?.Vertices
                .Where(p => Near(p, singerTower, 3.4f)).ToArray() ?? [];
            var globeTop = glazing.Select(p => p.Y).DefaultIfEmpty().Max();
            var globe = glazing.Where(p => p.Y >= globeTop - 2.82f).ToArray();
            Check(globe.Length > 100 && Math.Abs(globe.Max(p => p.X) - globe.Min(p => p.X) - 2.8f) < .1f &&
                glazing.Any(p => p.Y < globeTop - 9),
                "Дом Зингера: стеклянный купол и отдельный глобус диаметром 2,8 м");

            var (dvor, _) = Build(59.9333878064, 30.3314889596);
            var nevskyArcade = city.ToLocal(59.9343556, 30.3315104);
            var plaster = dvor.Surfaces.GetValueOrDefault(MapSurface.MonumentPlaster);
            var arches = plaster?.Vertices.Where((p, index) => Near(p, nevskyArcade, 13) &&
                plaster.Normals[index].Y is > -.98f and < -.18f).ToArray() ?? [];
            Check(arches.Length > 80 && arches.Max(p => p.Y) - arches.Min(p => p.Y) > 4.5f &&
                dvor.Surfaces.GetValueOrDefault(MapSurface.FacadeGlass)?.Vertices.Any(p => Near(p, nevskyArcade, 13)) == true,
                "Гостиный двор: два яруса арок и ряд витрин в глубине наружной галереи");

            var (palace, _) = Build(59.93873, 30.33234);
            var portico = city.ToLocal(59.93848, 30.33221);
            var ornaments = palace.Surfaces.GetValueOrDefault(MapSurface.FacadeArchitecture)?.Vertices
                .Where(p => Near(p, portico, 17.5f)).ToArray() ?? [];
            var plinth = palace.Surfaces.GetValueOrDefault(MapSurface.MonumentStone)?.Vertices
                .Where(p => Near(p, portico, 17.5f)).ToArray() ?? [];
            var palaceFloor = plinth.Select(p => p.Y).DefaultIfEmpty().Min();
            var columns = new List<Vector3>();
            foreach (var point in ornaments.Where(p => Math.Abs(p.Y - palaceFloor - 10.64f) < .02f))
                if (columns.All(center => !Near(point, center, 2.4f))) columns.Add(point);
            Check(columns.Count == 8 && ornaments.Max(p => p.Y) > palaceFloor + 20,
                "Михайловский дворец: восемь раздельных колонн главного портика и фронтон");

            var (theatre, _) = Build(59.9318, 30.33618);
            var theatreFront = city.ToLocal(59.9321288, 30.3363403);
            var stageStone = theatre.Surfaces.GetValueOrDefault(MapSurface.MonumentStone)?.Vertices
                .Where(p => Near(p, theatreFront, 24)).ToArray() ?? [];
            var stageFloor = stageStone.Select(p => p.Y).DefaultIfEmpty().Min();
            var loggia = theatre.Surfaces.GetValueOrDefault(MapSurface.FacadeArchitecture)?.Vertices
                .Where(p => Near(p, theatreFront, 14) && Math.Abs(p.Y - stageFloor - 10.64f) < .02f) ?? [];
            var loggiaColumns = new List<Vector3>();
            foreach (var point in loggia)
                if (loggiaColumns.All(center => !Near(point, center, 2.4f))) loggiaColumns.Add(point);
            Check(loggiaColumns.Count == 6 && theatre.Surfaces.GetValueOrDefault(MapSurface.MonumentBronze)?.Vertices
                .Any(p => Near(p, theatreFront, 7) && p.Y > stageFloor + 27) == true,
                "Александринский театр: шестиколонная лоджия и квадрига над аттиком");

            var (exchange, exchangePosition) = Build(59.943486, 30.304601);
            var podium = exchange.Surfaces.GetValueOrDefault(MapSurface.MonumentStone)?.Vertices
                .Where(p => Near(p, exchangePosition, 60)).ToArray() ?? [];
            var exchangeFloor = podium.Select(p => p.Y).DefaultIfEmpty().Min();
            var peristyle = exchange.Surfaces.GetValueOrDefault(MapSurface.MonumentPlaster)?.Vertices
                .Where(p => Near(p, exchangePosition, 50) && Math.Abs(p.Y - exchangeFloor - 8.18f) < .02f) ?? [];
            var exchangeColumns = new List<Vector3>();
            foreach (var point in peristyle)
                if (exchangeColumns.All(center => !Near(point, center, 2.45f))) exchangeColumns.Add(point);
            Check(exchangeColumns.Count == 44 && podium.Any(p => Math.Abs(p.Y - exchangeFloor - 3.18f) < .04f) &&
                exchange.Surfaces.GetValueOrDefault(MapSurface.FacadeArchitecture)?.Vertices
                    .Any(p => Near(p, exchangePosition, 45) && p.Y > exchangeFloor + 29) == true,
                "Биржа: сорок четыре раздельные дорические колонны, гранитный стилобат и скульптура фронтона");

            var (museum, _) = Build(59.94159, 30.30424);
            var tower = city.ToLocal(59.94152, 30.30451);
            var museumBase = museum.Surfaces.GetValueOrDefault(MapSurface.MonumentStone)?.Vertices
                .Where(p => Near(p, tower, 45)).Select(p => p.Y).DefaultIfEmpty().Min() ?? 0;
            var towerCovers = museum.Surfaces.GetValueOrDefault(MapSurface.RoofCopper)?.Vertices
                .Where(p => Near(p, tower, 10)).ToArray() ?? [];
            var armillary = museum.Surfaces.GetValueOrDefault(MapSurface.RoofGold)?.Vertices
                .Where(p => Near(p, tower, 4) && p.Y > museumBase + 45).ToArray() ?? [];
            Check(towerCovers.Any(p => p.Y > museumBase + 29 && p.Y < museumBase + 36) &&
                towerCovers.Any(p => p.Y > museumBase + 41) && armillary.Length > 90 &&
                armillary.Max(p => p.Y) - museumBase is > 47 and < 50,
                "Кунсткамера: кровли ярусов центральной башни и ажурная армиллярная сфера");

            var (opera, _) = Build(59.92558, 30.29602);
            var entrance = city.ToLocal(59.925812, 30.296581);
            var operaBase = opera.Surfaces.GetValueOrDefault(MapSurface.MonumentStone)?.Vertices
                .Where(p => Near(p, entrance, 30)).Select(p => p.Y).DefaultIfEmpty().Min() ?? 0;
            var operaPortico = opera.Surfaces.GetValueOrDefault(MapSurface.FacadeArchitecture)?.Vertices
                .Where(p => Near(p, entrance, 14)).ToArray() ?? [];
            var operaRoof = opera.Surfaces.GetValueOrDefault(MapSurface.RoofCopper)?.Vertices
                .Where(p => Near(p, entrance, 51)).ToArray() ?? [];
            Check(operaPortico.Any(p => Math.Abs(p.Y - operaBase - 6.87f) < .02f) &&
                operaRoof.Any(p => p.Y > operaBase + 32) &&
                opera.Surfaces.GetValueOrDefault(MapSurface.FacadeGlass)?.Vertices
                    .Any(p => Near(p, entrance, 44) && p.Y > operaBase + 26) == true,
                "Мариинский театр: козырёк парадного входа, верхние окна зала и кровельный фонарь");

            var (institute, instituteFront) = Build(59.94628, 30.39624);
            var smolnySteps = institute.Surfaces.GetValueOrDefault(MapSurface.MonumentStone)?.Vertices
                .Where(p => Near(p, instituteFront, 17)).ToArray() ?? [];
            var smolnyFloor = smolnySteps.Select(p => p.Y).DefaultIfEmpty().Min();
            var instituteColumns = new List<Vector3>();
            var instituteTrim = institute.Surfaces.GetValueOrDefault(MapSurface.FacadeArchitecture)?.Vertices
                .Where(p => Near(p, instituteFront, 19) && Math.Abs(p.Y - smolnyFloor - 8.37f) < .02f) ?? [];
            foreach (var point in instituteTrim)
                if (instituteColumns.All(columnCenter => !Near(point, columnCenter, 2.5f))) instituteColumns.Add(point);
            Check(instituteColumns.Count == 8 && institute.Surfaces.GetValueOrDefault(MapSurface.RoofSeam)?.Vertices
                .Any(p => Near(p, instituteFront, 8) && p.Y > smolnyFloor + 18.6f) == true &&
                institute.Surfaces.GetValueOrDefault(MapSurface.FacadeGlass)?.Vertices
                    .Any(p => Near(p, instituteFront, 61) && !Near(p, instituteFront, 50)) == true,
                "Смольный институт: восемь колонн над аркадой, фронтон и окна парадных крыльев");

            var (horseman, riderPosition) = Build(59.9364084, 30.3021774);
            var boulder = horseman.Surfaces.GetValueOrDefault(MapSurface.MonumentStone)?.Vertices
                .Where(p => Near(p, riderPosition, 9)).ToArray() ?? [];
            var equestrian = horseman.Surfaces.GetValueOrDefault(MapSurface.MonumentBronze)?.Vertices
                .Where(p => Near(p, riderPosition, 7)).ToArray() ?? [];
            var boulderFloor = boulder.Select(p => p.Y).DefaultIfEmpty().Min();
            var senateAxis = new Vector3(-.592f, 0, -.806f);
            Check(boulder.Length > 240 && boulder.Max(p => p.Y) - boulderFloor is > 5 and < 5.5f &&
                equestrian.Length > 1600 && equestrian.Max(p => p.Y) - boulderFloor is > 9.5f and < 10.75f &&
                equestrian.Any(p => (p - riderPosition).Dot(senateAxis) > 3.8f && p.Y > boulderFloor + 7),
                "Медный всадник: гранитная скала, вздыбленный конь и силуэт вытянутой руки");

            var (nicholas, isaacCenter) = Build(59.9321040, 30.3084347);
            var monumentGranite = nicholas.Surfaces.GetValueOrDefault(MapSurface.MonumentStone)?.Vertices
                .Where(p => Near(p, isaacCenter, 8)).ToArray() ?? [];
            var isaacFloor = monumentGranite.Select(p => p.Y).DefaultIfEmpty().Min();
            var monumentBronze = nicholas.Surfaces.GetValueOrDefault(MapSurface.MonumentBronze)?.Vertices
                .Where(p => Near(p, isaacCenter, 7)).ToArray() ?? [];
            var allegories = monumentBronze.Where(p => !Near(p, isaacCenter, 2.8f) && p.Y - isaacFloor is > 7.3f and < 9).ToArray();
            var squareAcross = Vector3.Up.Cross(senateAxis);
            Check(monumentGranite.Length > 250 && monumentGranite.Max(p => p.Y) - isaacFloor is > 10 and < 10.65f &&
                monumentBronze.Length > 1500 && monumentBronze.Max(p => p.Y) - isaacFloor is > 16 and < 16.65f &&
                new[] { -1, 1 }.All(front => new[] { -1, 1 }.All(side => allegories.Any(p =>
                    front * (p - isaacCenter).Dot(senateAxis) > 1.02f && side * (p - isaacCenter).Dot(squareAcross) > 1.25f))),
                "Николай I: овальный многоярусный постамент, четыре аллегории и шестиметровая конная фигура");

            var (catherine, ostrovskyCenter) = Build(59.93335995, 30.33696255);
            var ostrovskyPedestal = catherine.Surfaces.GetValueOrDefault(MapSurface.MonumentStone)?.Vertices
                .Where(p => Near(p, ostrovskyCenter, 6)).ToArray() ?? [];
            var gardenHeight = ostrovskyPedestal.Select(p => p.Y).DefaultIfEmpty().Min();
            var catherineBronze = catherine.Surfaces.GetValueOrDefault(MapSurface.MonumentBronze)?.Vertices
                .Where(p => Near(p, ostrovskyCenter, 5)).ToArray() ?? [];
            var companionShoulders = catherineBronze.Where(p => Math.Abs(p.Y - gardenHeight - 8.44f) < .02f).ToArray();
            var nevskyAxis = new Vector3(.20f, 0, -.98f).Normalized();
            var companions = new[] { -159, -116, -77, -37, 0, 37, 76, 118, 160 }.Count(angle =>
            {
                var axis = nevskyAxis.Rotated(Vector3.Up, Mathf.DegToRad(angle));
                var side = axis.Cross(Vector3.Up);
                return companionShoulders.Any(p => (p - ostrovskyCenter).Dot(axis) > 2.35f &&
                    Math.Abs((p - ostrovskyCenter).Dot(side)) < .30f);
            });
            Check(ostrovskyPedestal.Length > 250 && ostrovskyPedestal.Max(p => p.Y) - gardenHeight is > 10.6f and < 11.05f &&
                catherineBronze.Any(p => p.Y - gardenHeight is > 14.85f and < 15.10f),
                "Екатерина II: пьедестал и бронзовая фигура высотой около 15 м");
            Check(companions == 9, $"Екатерина II: фигуры у основания присутствуют в девяти секторах, найдено {companions}");

            var (narva, stachek) = Build(59.900912, 30.273853);
            var narvaStone = narva.Surfaces.GetValueOrDefault(MapSurface.MonumentStone)?.Vertices
                .Where(p => Near(p, stachek, 15)).ToArray() ?? [];
            var gateGround = narvaStone.Select(p => p.Y).DefaultIfEmpty().Min() + .40f;
            var narvaAxis = new Vector3(.907f, 0, -.421f).Normalized();
            var narvaFront = narvaAxis.Cross(Vector3.Up);
            var narvaWalls = narva.Surfaces.GetValueOrDefault(MapSurface.MonumentBronze)?.Vertices
                .Where(p => Near(p, stachek, 15)).ToArray() ?? [];
            var inside = stachek with { Y = gateGround + 6 };
            var opens = narvaWalls.Chunk(3).Where(face => face.Length == 3).All(face =>
                Geometry3D.SegmentIntersectsTriangle(inside + narvaFront * 8, inside - narvaFront * 8,
                    face[0], face[1], face[2]).VariantType == Variant.Type.Nil);
            var narvaHorses = narvaWalls.Where(p => Math.Abs(p.Y - gateGround - 24.65f) < .19f &&
                (p - stachek).Dot(narvaFront) > 1).Select(p => (p - stachek).Dot(narvaAxis)).ToArray();
            Check(opens && narvaWalls.Any(p => Math.Abs(p.Y - gateGround - 14.85f) < .02f && Near(p, stachek, 6)) &&
                narvaHorses.Length > 30 && narvaHorses.Max() - narvaHorses.Min() > 8 &&
                narvaWalls.Any(p => p.Y > gateGround + 30.7f && Near(p, stachek, 7)),
                "Нарвские ворота: открытый арочный пролёт и шестёрка коней под фигурой Ники");
            var narvaLettering = narva.Surfaces.GetValueOrDefault(MapSurface.NarvaInscription);
            Check(GD.Load<Texture2D>(NarvaGateArt.LetteringPath)?.GetImage().HasMipmaps() == true &&
                narvaLettering?.UV?.Any(uv => uv.Y < .25f) == true && narvaLettering.UV.Any(uv => uv.Y > .75f),
                "Нарвские ворота: обе надписи используют текстуру с уровнями детализации");

            var (kazan, kazanCenter) = Build(59.934219, 30.324572);
            var kazanStone = kazan.Surfaces.GetValueOrDefault(MapSurface.MonumentStone)?.Vertices
                .Where(p => Near(p, kazanCenter, 100)).ToArray() ?? [];
            var kazanGround = kazanStone.Select(p => p.Y).DefaultIfEmpty().Min() + .55f;
            var kazanAxis = new Vector3(.956f, 0, .294f).Normalized();
            var kazanNorth = Vector3.Up.Cross(kazanAxis);
            var galleryColumns = new List<Vector3>();
            var galleryVertices = kazan.Surfaces.GetValueOrDefault(MapSurface.MonumentPlaster)?.Vertices
                .Where(p => (p - kazanCenter).Dot(kazanNorth) > 18 &&
                    Math.Abs((p - kazanCenter).Dot(kazanAxis)) > 14 && Math.Abs(p.Y - kazanGround - 8.29f) < .02f) ?? [];
            foreach (var point in galleryVertices)
                if (galleryColumns.All(columnCenter => !Near(point, columnCenter, 1.65f))) galleryColumns.Add(point);
            var cupola = kazan.Surfaces.GetValueOrDefault(MapSurface.RoofCopper)?.Vertices
                .Where(p => Near(p, kazanCenter, 20)).ToArray() ?? [];
            var cross = kazan.Surfaces.GetValueOrDefault(MapSurface.RoofGold)?.Vertices
                .Where(p => Near(p, kazanCenter, 5)).ToArray() ?? [];
            Check(galleryColumns.Count == 96 && cupola.Any(p => p.Y > kazanGround + 55) &&
                cross.Any(p => p.Y - kazanGround is > 71.2f and < 71.9f),
                $"Казанский собор: купол и крест около 71,5 м, раздельных колонн в крыльях {galleryColumns.Count} из 96 " +
                $"(основание {kazanGround:F2} м, купол {cupola.Select(p => p.Y).DefaultIfEmpty().Max():F2} м, " +
                $"крест {cross.Select(p => p.Y).DefaultIfEmpty().Max():F2} м)");

            var (staff, staffSquare) = Build(59.93806, 30.31724);
            var staffStone = staff.Surfaces.GetValueOrDefault(MapSurface.MonumentStone)?.Vertices
                .Where(p => Near(p, staffSquare, 22)).ToArray() ?? [];
            var staffGround = staffStone.Select(p => p.Y).DefaultIfEmpty().Min() + .52f;
            var staffAxis = new Vector3(.815f, 0, -.579f).Normalized();
            var staffFront = Vector3.Up.Cross(staffAxis);
            var mainArch = staff.Surfaces.GetValueOrDefault(MapSurface.MonumentPlaster)?.Vertices
                .Where(p => Near(p, staffSquare, 20)).ToArray() ?? [];
            var aperture = city.ToLocal(59.9381034, 30.317203) with { Y = staffGround + 4.5f };
            var throughArch = mainArch.Chunk(3).Where(face => face.Length == 3).All(face =>
                Geometry3D.SegmentIntersectsTriangle(aperture + staffFront * 5, aperture - staffFront * 13,
                    face[0], face[1], face[2]).VariantType == Variant.Type.Nil);
            var staffChariot = staff.Surfaces.GetValueOrDefault(MapSurface.MonumentBronze)?.Vertices
                .Where(p => Near(p, staffSquare, 13) && p.Y > staffGround + 28.5f).ToArray() ?? [];
            Check(throughArch && mainArch.Any(p => Near(p, staffSquare, 8) && p.Y - staffGround is > 19.8f and < 20.5f) &&
                staffChariot.Length > 800 && staffChariot.Max(p => p.Y) > staffGround + 34,
                "Главный штаб: проход под аркой сохранён, над сводом установлена колесница");

            var (admiralty, _) = Build(59.93746, 30.308646);
            var admiraltyTower = city.ToLocal(59.937489, 30.308588);
            var towerGold = admiralty.Surfaces.GetValueOrDefault(MapSurface.RoofGold)?.Vertices
                .Where(p => Near(p, admiraltyTower, 5)).ToArray() ?? [];
            var archTower = admiralty.Surfaces.GetValueOrDefault(MapSurface.MonumentPlaster)?.Vertices
                .Where(p => Near(p, admiraltyTower, 18)).ToArray() ?? [];
            var admiraltyBase = admiralty.Surfaces.GetValueOrDefault(MapSurface.MonumentStone)?.Vertices
                .Where(p => Near(p, admiraltyTower, 17)).Select(p => p.Y).DefaultIfEmpty().Min() + .51f ?? 0;
            var ship = towerGold.Where(p => p.Y > admiraltyBase + 70.45f).ToArray();
            Check(ship.Length > 90 && ship.Max(p => p.Y) - admiraltyBase is > 71.8f and < 72.65f &&
                ship.Max(p => p.X) - ship.Min(p => p.X) > 1.55f &&
                archTower.Any(p => p.Y - admiraltyBase is > 11.6f and < 12.35f),
                $"Адмиралтейство: арка, шпиль и кораблик (основание {admiraltyBase:F2} м, " +
                $"кораблик {ship.Select(p => p.Y).DefaultIfEmpty().Max():F2} м, {ship.Length} вершин, " +
                $"ширина {ship.Select(p => p.X).DefaultIfEmpty().Max() - ship.Select(p => p.X).DefaultIfEmpty().Min():F2} м, " +
                $"арка {archTower.Length} вершин)");

            var (fortressChurch, _) = Build(59.95020, 30.31650);
            var bellTower = city.ToLocal(59.9501033, 30.3160346);
            var bellStone = fortressChurch.Surfaces.GetValueOrDefault(MapSurface.MonumentStone)?.Vertices
                .Where(p => Near(p, bellTower, 13)).ToArray() ?? [];
            var bellFloor = bellStone.Select(p => p.Y).DefaultIfEmpty().Min() + .55f;
            var goldenSpire = fortressChurch.Surfaces.GetValueOrDefault(MapSurface.RoofGold)?.Vertices
                .Where(p => Near(p, bellTower, 6)).ToArray() ?? [];
            var belfry = fortressChurch.Surfaces.GetValueOrDefault(MapSurface.FacadeGlass)?.Vertices
                .Where(p => Near(p, bellTower, 9)).ToArray() ?? [];
            Check(goldenSpire.Any(p => p.Y - bellFloor is > 122 and < 123) &&
                goldenSpire.Where(p => p.Y > bellFloor + 118).Any(p => !Near(p, bellTower, 1.15f)) &&
                belfry.Any(p => p.Y - bellFloor is > 24 and < 37) && belfry.Any(p => p.Y - bellFloor is > 45 and < 58),
                "Петропавловский собор: многоярусная колокольня, золотой шпиль 122,5 м, ангел и крест");

            var (westFortress, trubetskoy) = Build(59.94810, 30.31270);
            var (eastFortress, gosudarev) = Build(59.95000, 30.32163);
            var westFacing = westFortress.Surfaces.GetValueOrDefault(MapSurface.FacadeArchitecture)?.Vertices
                .Where(p => Near(p, trubetskoy, 31)).ToArray() ?? [];
            var eastFacing = eastFortress.Surfaces.GetValueOrDefault(MapSurface.FacadeArchitecture)?.Vertices
                .Where(p => Near(p, gosudarev, 30)).ToArray() ?? [];
            Check(westFacing.Length > 240 && eastFacing.Length > 220 &&
                westFacing.Max(p => p.Y) - westFacing.Min(p => p.Y) > 8.5f &&
                eastFacing.Max(p => p.Y) - eastFacing.Min(p => p.Y) > 8.5f,
                "Петропавловская крепость: облицовка бастионов загружается в обоих крайних кварталах");

            var (smolny, _) = Build(59.94895, 30.39540);
            var smolnyCenter = city.ToLocal(59.9488764, 30.395446);
            var cathedralGold = smolny.Surfaces.GetValueOrDefault(MapSurface.RoofGold)?.Vertices
                .Where(p => Near(p, smolnyCenter, 19)).ToArray() ?? [];
            var cathedralsStone = smolny.Surfaces.GetValueOrDefault(MapSurface.MonumentStone)?.Vertices
                .Where(p => Near(p, smolnyCenter, 38)).ToArray() ?? [];
            var smolnyBase = cathedralsStone.Select(p => p.Y).DefaultIfEmpty().Min() + .55f;
            var cornerSpikes = new[] { -1, 1 }.Count(x => new[] { -1, 1 }.All(z => cathedralGold.Any(p =>
                x * (p.X - smolnyCenter.X) > 8 && z * (p.Z - smolnyCenter.Z) > 6 && p.Y - smolnyBase is > 79 and < 83)));
            Check(cornerSpikes == 2 && cathedralGold.Any(p => Near(p, smolnyCenter, 3) && p.Y - smolnyBase is > 93 and < 94.2f),
                $"Смольный собор: четыре звонницы и центральный крест около 94 м (пар звонниц {cornerSpikes}, " +
                $"отметка креста {cathedralGold.Select(p => p.Y).DefaultIfEmpty().Max() - smolnyBase:F2} м)");

            var (castle, _) = Build(59.940363, 30.337633);
            var castleGate = city.ToLocal(59.939907, 30.338067);
            var castleChurch = city.ToLocal(59.940218, 30.336722);
            var castleBase = castle.Surfaces.GetValueOrDefault(MapSurface.MonumentStone)?.Vertices
                .Where(p => Near(p, castleGate, 29)).Select(p => p.Y).DefaultIfEmpty().Min() + .55f ?? 0;
            var castleSpire = castle.Surfaces.GetValueOrDefault(MapSurface.RoofGold)?.Vertices
                .Where(p => Near(p, castleChurch, 10)).ToArray() ?? [];
            var castleFront = new Vector3(.326f, 0, .945f).Normalized();
            var passagePoint = castleGate with { Y = castleBase + 3.2f };
            var castleFacade = castle.Surfaces.GetValueOrDefault(MapSurface.MonumentPlaster)?.Vertices ?? [];
            var castlePassage = castleFacade.Chunk(3).Where(face => face.Length == 3 && face.Any(p => Near(p, castleGate, 22)))
                .All(face => Geometry3D.SegmentIntersectsTriangle(passagePoint + castleFront * 5, passagePoint - castleFront * 12,
                    face[0], face[1], face[2]).VariantType == Variant.Type.Nil);
            Check(castlePassage && castleFacade.Any(p => Near(p, castleGate, 13) && p.Y > castleBase + 17) &&
                castleSpire.Any(p => p.Y - castleBase is > 62 and < 66),
                "Михайловский замок: южный въезд сохранён, у западной церкви появился шпиль с крестом");

            var (lakhta, towerAnchor) = Build(59.987032, 30.178103);
            var towerSkin = lakhta.Surfaces.GetValueOrDefault(MapSurface.LakhtaGlazing)?.Vertices ?? [];
            var lakhtaFoot = towerSkin.Select(p => p.Y).DefaultIfEmpty().Min();
            var lakhtaPeak = towerSkin.Select(p => p.Y).DefaultIfEmpty().Max();
            var radiusAtBottom = towerSkin.Where(p => p.Y - lakhtaFoot < 6)
                .Select(p => new Vector2(p.X - towerAnchor.X, p.Z - towerAnchor.Z).Length()).DefaultIfEmpty().Max();
            var radiusAboveCrown = towerSkin.Where(p => p.Y - lakhtaFoot is > 429 and < 444)
                .Select(p => new Vector2(p.X - towerAnchor.X, p.Z - towerAnchor.Z).Length()).DefaultIfEmpty().Max();
            Check(towerSkin.Length > 2700 && Math.Abs(lakhtaPeak - lakhtaFoot - 462) < .20f &&
                radiusAtBottom is > 29 and < 42 && radiusAboveCrown > 1 && radiusAboveCrown < radiusAtBottom * .29f,
                "Лахта Центр: геометрия витого стеклянного фасада с плавным сужением к вершине 462 м");

            var (anichkov, _) = Build(59.93321, 30.34312);
            var horseGroups = new[] { (59.933479, 30.3430457), (59.9331359, 30.3428715),
                (59.9330404, 30.3436745), (59.933384, 30.3438784) };
            foreach (var (lat, lon) in horseGroups)
            {
                var pedestalPoint = city.ToLocal(lat, lon);
                var baseStone = anichkov.Surfaces.GetValueOrDefault(MapSurface.MonumentStone)?.Vertices
                    .Where(p => Near(p, pedestalPoint, 3.1f)).ToArray() ?? [];
                var bridgeStatue = anichkov.Surfaces.GetValueOrDefault(MapSurface.MonumentBronze)?.Vertices
                    .Where(p => Near(p, pedestalPoint, 3.5f)).ToArray() ?? [];
                var approach = anichkov.Roads.Where(road => road.Bridge && road.Name == "Аничков мост")
                    .SelectMany(road => road.Points.Skip(1).Select((point, index) =>
                    {
                        var a = CityData.Point(road.Points[index]);
                        var b = CityData.Point(point);
                        var delta = new Vector2(b.X - a.X, b.Z - a.Z);
                        var away = new Vector2(pedestalPoint.X - a.X, pedestalPoint.Z - a.Z);
                        var step = Mathf.Clamp(away.Dot(delta) / Math.Max(.001f, delta.LengthSquared()), 0, 1);
                        return (Deck: a.Lerp(b, step), road.Width);
                    })).OrderBy(item => new Vector2(item.Deck.X - pedestalPoint.X, item.Deck.Z - pedestalPoint.Z).LengthSquared())
                    .FirstOrDefault();
                var surfaceY = baseStone.Select(p => p.Y).DefaultIfEmpty().Max();
                Check(baseStone.Length > 30 && bridgeStatue.Length > 550 && Math.Abs(surfaceY - approach.Deck.Y - 1.90f) < .35f &&
                    bridgeStatue.Max(p => p.Y) - surfaceY is > 3 and < 4.2f &&
                    approach.Width > 0 && !Near(approach.Deck, pedestalPoint, approach.Width * .5f),
                    FormattableString.Invariant($"Кони Клодта: группа {lat:F6}, {lon:F7} стоит на уровне моста вне проезжей части"));
            }

            var (isaac, _) = Build(59.934075, 30.306121);
            var isaacDome = city.ToLocal(59.934086, 30.306146);
            var isaacStone = isaac.Surfaces.GetValueOrDefault(MapSurface.MonumentStone)?.Vertices
                .Where(p => Near(p, isaacDome, 65)).ToArray() ?? [];
            var cathedralGround = isaacStone.Select(p => p.Y).DefaultIfEmpty().Min() + .55f;
            var isaacColumns = new List<Vector3>();
            foreach (var point in isaacStone.Where(p => Math.Abs(p.Y - cathedralGround - 12.35f) < .02f))
                if (isaacColumns.All(columnCenter => !Near(point, columnCenter, 2.15f))) isaacColumns.Add(point);
            var isaacGold = isaac.Surfaces.GetValueOrDefault(MapSurface.RoofGold)?.Vertices
                .Where(p => Near(p, isaacDome, 51)).ToArray() ?? [];
            var belfries = new List<Vector3>();
            foreach (var point in isaacGold.Where(p => Math.Abs(p.Y - cathedralGround - 60.53f) < .02f))
                if (belfries.All(bellCenter => !Near(point, bellCenter, 6))) belfries.Add(point);
            Check(isaacColumns.Count == 48 && belfries.Count == 4 &&
                isaacGold.Any(p => Near(p, isaacDome, 3) && p.Y - cathedralGround is > 101.25f and < 101.75f),
                $"Исаакиевский собор: {isaacColumns.Count} колонн портиков, {belfries.Count} малых главы и крест около 101,5 м");

            var (saviour, churchCenter) = Build(59.94010, 30.32882);
            var saviourStone = saviour.Surfaces.GetValueOrDefault(MapSurface.MonumentStone)?.Vertices
                .Where(p => Near(p, churchCenter, 36)).ToArray() ?? [];
            var churchGround = saviourStone.Select(p => p.Y).DefaultIfEmpty().Min() + .55f;
            var saviourGold = saviour.Surfaces.GetValueOrDefault(MapSurface.RoofGold)?.Vertices
                .Where(p => Near(p, churchCenter, 34) && p.Y - churchGround > 20).ToArray() ?? [];
            float[] crossHeights = [81, 63, 59, 29, 26];
            var crosses = new List<Vector3>();
            foreach (var point in saviourGold.Where(p => crossHeights.Any(h => Math.Abs(p.Y - churchGround - h) < .018f))
                .OrderByDescending(p => p.Y))
                if (crosses.All(crossCenter => !Near(point, crossCenter, 3.1f))) crosses.Add(point);
            var enamel = saviour.Surfaces.GetValueOrDefault(MapSurface.RoofTile);
            var enamelColors = enamel?.Colors ?? [];
            var coloredDomes = enamel?.Vertices.Where((p, index) => Near(p, churchCenter, 26) &&
                p.Y - churchGround > 45 && index < enamelColors.Length &&
                enamelColors[index].G > enamelColors[index].R + .09f).ToArray() ?? [];
            Check(crosses.Count == 9 && crosses[0].Y - churchGround is > 80.8f and < 81.2f && coloredDomes.Length > 1200,
                $"Спас на Крови: {crosses.Count} крестов над главами, шатёр с крестом около 81 м и цветная эмаль");
        }
        if (wall == null || wallAtWater == null || tarmac == null)
        {
            GetTree().Quit(1);
            return;
        }
        Add(avenue, wall);
        Add(embankment, wallAtWater);
        Add(square, tarmac);
        if (obeliskSample is { } sample) Add(sample.Point, sample.Mesh);
        began = Time.GetTicksMsec();

        (StreamGeometry Geometry, Vector3 Point) Build(double lat, double lon)
        {
            var point = city.ToLocal(lat, lon);
            var cell = new Vector2I(Mathf.FloorToInt(point.X / city.Size), Mathf.FloorToInt(-point.Z / city.Size));
            GD.Print(FormattableString.Invariant($"{lat}, {lon}: {cell}"));
            return (builder.Build(cell, CancellationToken.None), point);
        }

        void Add(Vector3 point, SurfaceData mesh)
        {
            var stream = new CityStream(city) { Radius = 0 };
            AddChild(stream);
            samples.Add(new Sample(stream, point, mesh));
        }

        void CheckRostralColumn((StreamGeometry Geometry, Vector3 Point) sample, string name)
        {
            var (geometry, center) = sample;
            var stone = geometry.Surfaces.GetValueOrDefault(MapSurface.MonumentStone)?.Vertices
                .Where(p => Near(p, center, 18)).ToArray() ?? [];
            var ground = stone.Select(p => p.Y).DefaultIfEmpty().Min() + .32f;
            var copper = geometry.Surfaces.GetValueOrDefault(MapSurface.MonumentBronze)?.Vertices
                .Where(p => Near(p, center, 5)).ToArray() ?? [];
            var sculpture = geometry.Surfaces.GetValueOrDefault(MapSurface.FacadeArchitecture)?.Vertices
                .Where(p => Near(p, center, 8) && !Near(p, center, 3.8f) && p.Y > ground + 4.1f).ToArray() ?? [];
            var axis = new Vector3(.854f, 0, -.520f);
            Check(new[] { 5.2f, 11.6f, 17.1f, 23.3f }.All(y =>
                    copper.Any(p => Math.Abs(p.Y - ground - y) < 1.2f && !Near(p, center, 2.4f))) &&
                copper.Any(p => p.Y > ground + 31 && Near(p, center, 1.3f)) &&
                sculpture.Any(p => (p - center).Dot(axis) > 4) &&
                sculpture.Any(p => (p - center).Dot(axis) < -4),
                name + " собрана с четырьмя ярусами ростр, чашей и двумя речными аллегориями");
        }

        static bool Near(Vector3 a, Vector3 b, float radius) =>
            new Vector2(a.X - b.X, a.Z - b.Z).LengthSquared() < radius * radius;
    }

    private void CheckIndexedTrim(SurfaceData original, SurfaceData indexed)
    {
        Check(indexed.Indices is { } indices && indices.Length == original.Vertices.Length &&
            indexed.Vertices.Length < original.Vertices.Length &&
            indices.Select((index, source) => indexed.Vertices[index] == original.Vertices[source] &&
                indexed.Normals[index] == original.Normals[source] && indexed.Colors?[index] == original.Colors?[source] &&
                indexed.UV?[index] == original.UV?[source]).All(matches => matches),
            "Общие вершины сохраняют порядок треугольников, нормали, цвета и координаты текстур");
    }

    private void CheckLandmarkColour()
    {
        var church = new MapArea("way/870663628", 870663628, new() { ["wikidata"] = "Q1636756" },
            [new(-12, 0, -12), new(12, 0, -12), new(12, 0, 12), new(-12, 0, 12)], []);
        var parts = StreamLandmarks.Refine([church]).ToArray();
        Check(parts[0].Tag("building:colour") == "#af777b" && parts.Count(p => p.Tag("roof:shape") == "cone") == 5,
            "Чесменская церковь: исходный контур, розовый корпус и пять шатров");
        var dome = church with { Tags = new() { ["roof:material"] = "gold" } };
        Check(StreamFacades.RoofColour(dome, Colors.Black) == new Color("#bf9b49") &&
            StreamFacades.RoofColour(dome with { Tags = new(dome.Tags) { ["roof:colour"] = "unknown; #abc" } },
                Colors.Black) == new Color("#aabbcc"), "Материал и первый распознанный цвет кровли берутся из OSM");
        var monument = church with { Tags = new() { ["historic"] = "monument", ["building"] = "yes" } };
        var beacon = monument with { Tags = new() { ["building"] = "yes", ["man_made"] = "beacon", ["building:parts"] = "vertical" } };
        var part = monument with { Tags = new() { ["building:part"] = "yes", ["building"] = "yes" } };
        Check(!StreamFacades.HasWindows(monument) && !StreamFacades.HasWindows(beacon) &&
            !StreamFacades.HasWindows(part, monument) && !StreamFacades.HasWindows(part, beacon) &&
            !StreamFacades.HasWindows(monument with { Tags = new(monument.Tags) { ["windows"] = "unknown" } }) &&
            StreamFacades.HasWindows(part with { Tags = new(part.Tags) { ["windows"] = "2" } }, monument),
            "Разметка памятника и вертикального маяка наследуется частями. Явно отмеченные окна сохраняются");
        Check(StreamFacades.HasWindows(monument with { Tags = new() { ["building"] = "yes" } }) &&
            StreamFacades.HasWindows(monument with { Tags = new() { ["building"] = "church", ["historic"] = "monument" } }) &&
            StreamFacades.HasWindows(monument with { Tags = new() { ["building"] = "yes", ["historic"] = "memorial", ["memorial"] = "plaque" } }) &&
            !StreamFacades.HasWindows(monument with { Tags = new() { ["building"] = "yes", ["historic"] = "memorial", ["memorial"] = "statue" } }) &&
            !StreamFacades.HasWindows(part with { Tags = new(part.Tags) { ["window"] = "no", ["windows"] = "yes" } }, monument),
            "Обычные здания и здания с памятной табличкой сохраняют окна. Статуя и явный запрет окон дают глухой фасад");
        var roofTags = new Dictionary<string, string> { ["roof:material"] = "copper" };
        Check(StreamMaterials.Roof(dome) == MapSurface.RoofGold &&
            StreamMaterials.Roof(dome with { Tags = roofTags }) == MapSurface.RoofCopper &&
            StreamMaterials.Roof(church) == MapSurface.Buildings &&
            StreamMaterials.Paving("sett") == MapSurface.Sett && StreamMaterials.Paving("paving_stones") == MapSurface.PavingSlab &&
            StreamMaterials.Paving("asphalt") == MapSurface.Paved && StreamMaterials.Paving("") == MapSurface.Paved,
            "Тип кровли и мощения определяется по известному тегу с запасным материалом для незнакомого");
        CheckRoofShell();
    }

    private void CheckRoofShell()
    {
        const int sides = 12;
        var shell = new List<MapArea>();
        var lower = Enumerable.Range(0, sides).Select(i => Ring(i, 2)).ToArray();
        var upper = Enumerable.Range(0, sides).Select(i => Ring(i + .5f, 1.5f)).ToArray();
        for (var i = 0; i < sides; i++)
        {
            var next = (i + 1) % sides;
            AddFace($"left-{i}", [lower[i], lower[next], upper[i]], (lower[i] + lower[next]) / 2 - upper[i]);
            AddFace($"right-{i}", [upper[i], lower[next], upper[next]], lower[next] - (upper[i] + upper[next]) / 2);
        }
        var shells = StreamRoofShells.Assemble(shell);
        var incomplete = StreamRoofShells.Assemble(shell.SkipLast(1));
        var missingDirection = shell.Take(1).Select(area => area with { Tags = new(area.Tags) { ["roof:direction"] = "unknown" } })
            .Concat(shell.Skip(1));
        var conflicting = shell.Take(1).Select(area => area with { Tags = new(area.Tags) { ["roof:direction"] = "S" } })
            .Concat(shell.Skip(1));
        var otherShell = shell.Select(area => new MapArea("other/" + area.Key, area.Id, area.Tags,
            area.Outer.Select(point => point + Vector3.Right * 10).ToArray(), []));
        var mesh = new MeshTriangles();
        foreach (var roofShell in shells) roofShell.Draw(_ => mesh, 2);
        var surface = mesh.Finish();
        Check(shells.Length == 1 && surface.Vertices.Length > sides * 6 &&
            surface.Vertices.All(p => Mathf.IsEqualApprox(p.Y, 8.8f) || Mathf.IsEqualApprox(p.Y, 28.5f)) &&
            surface.Normals.Any(normal => normal.Y > .99f) && surface.Normals.Any(normal => normal.Y < -.99f),
            "По высотам и направлениям граней замыкается безымянная оболочка без идентификатора памятника");
        Check(incomplete.Length == 0 && StreamRoofShells.Assemble(missingDirection).Length == 0 &&
            StreamRoofShells.Assemble(conflicting).Length == 0 &&
            StreamRoofShells.Assemble(shell.Concat(otherShell)).Length == 2 &&
            StreamRoofShells.Assemble(shell.SkipLast(1).Concat(otherShell)).Length == 1,
            "Неполная или противоречивая разметка сохраняет старую геометрию. Соседние оболочки собираются раздельно");

        void AddFace(string key, Vector3[] points, Vector3 downhill)
        {
            var bearing = (Mathf.RadToDeg(Mathf.Atan2(downhill.X, -downhill.Z)) + 360) % 360;
            var tags = new Dictionary<string, string> { ["building:part"] = "yes", ["building:material"] = "metal",
                ["roof:shape"] = "skillion", ["min_height"] = "6.8", ["height"] = "26.5", ["roof:height"] = "19.7",
                ["roof:direction"] = FormattableString.Invariant($"{bearing:F3}") };
            shell.Add(new MapArea(key, shell.Count, tags, points, []));
        }

        static Vector3 Ring(float i, float radius)
        {
            var angle = i * Mathf.Tau / sides;
            return new Vector3(Mathf.Cos(angle), 0, Mathf.Sin(angle)) * radius;
        }
    }

    public override void _PhysicsProcess(double delta)
    {
        if (samples.Count < 3) return;
        if (car != null)
        {
            CheckDrive();
            return;
        }
        foreach (var sample in samples) sample.Stream.UpdateAround(sample.Point, sample.Point);
        var error = samples.Select(sample => sample.Stream.ErrorMessage).FirstOrDefault(message => message != null);
        if (error != null || Time.GetTicksMsec() - began > 18000)
        {
            Check(false, error ?? "Контрольные кварталы не загрузились");
            GetTree().Quit(1);
            return;
        }
        if (!samples.All(sample => sample.Stream.IsReady(sample.Point)) || ++settled < 10) return;
        var facade = samples[0].Stream.FindChildren("facade-*", "MeshInstance3D", true, false).OfType<MeshInstance3D>();
        Check(facade.Any(mesh => mesh.MaterialOverride is ShaderMaterial material &&
                material.GetShaderParameter("scan_color").AsGodotObject() is Texture2D) &&
            Hits(samples[0].Mesh, name => name.StartsWith("facade-", StringComparison.Ordinal), WallRayReach),
            "Фасад получает текстуру отделки и участвует в физике");
        Check(Hits(samples[1].Mesh, name => name == "quay", WallRayReach),
            "Луч в сторону набережной попадает в стену");
        Check(Hits(samples[2].Mesh, name => name == "junction", .8f),
            "Асфальт в промежутке между улицами даёт физическую опору");
        if (obeliskStep is { } step)
        {
            var hit = Surface(step);
            Check(hit.Name == "monument-MonumentStone" && Math.Abs(hit.Point.Y - step.Y) < .15f,
                "Площадь Восстания: коллизия совпадает с гранитной ступенью обелиска");
        }
        if (!TryPlanDrive())
        {
            FinishDrive(false);
            return;
        }
        CallDeferred(nameof(SpawnDriveCar));
    }

    public override void _ExitTree() => cache?.Dispose();

    private bool Hits(SurfaceData mesh, Func<string, bool> accepts, float reach)
    {
        for (var i = 0; i < mesh.Vertices.Length; i += 3)
        {
            var center = (mesh.Vertices[i] + mesh.Vertices[i + 1] + mesh.Vertices[i + 2]) / 3;
            var offset = mesh.Normals[i] * reach;
            if (accepts(Hit(center + offset, center - offset).Name) || accepts(Hit(center - offset, center + offset).Name)) return true;
        }
        return false;
    }

    private (string Name, Vector3 Point) Hit(Vector3 from, Vector3 to)
    {
        using var ray = PhysicsRayQueryParameters3D.Create(from, to, 1);
        var hit = GetWorld3D().DirectSpaceState.IntersectRay(ray);
        return hit.TryGetValue("collider", out var item) && item.AsGodotObject() is Node node &&
            node.GetParent() is { } parent ? (parent.Name, hit["position"].AsVector3()) : ("", Vector3.Inf);
    }

    private (string Name, Vector3 Point) Surface(Vector3 point) =>
        Hit(point + Vector3.Up * 2, point - Vector3.Up * 1.5f);

    private bool TryPlanDrive()
    {
        var mesh = samples[2].Mesh;
        for (var i = 0; i < mesh.Vertices.Length; i += 3)
        {
            var center = (mesh.Vertices[i] + mesh.Vertices[i + 1] + mesh.Vertices[i + 2]) / 3;
            if (Surface(center).Name != "junction") continue;
            foreach (var direction in new[] { Vector3.Forward, Vector3.Right, new Vector3(1, 0, 1).Normalized(), new Vector3(1, 0, -1).Normalized() })
            {
                // Both wheel tracks must stay on the road throughout the maneuver.
                var side = direction.Cross(Vector3.Up) * .95f;
                if (Enumerable.Range(-10, 21).Any(step => !OnRoad(center + direction * step + side) ||
                    !OnRoad(center + direction * step - side))) continue;
                var support = Surface(center - direction * (DriveLength / 2));
                driveStart = support.Point + Vector3.Up * .85f;
                driveDirection = direction;
                return true;
            }
        }
        return false;

        bool OnRoad(Vector3 point)
        {
            var surface = Surface(point);
            return surface.Name is "road" or "junction" && Math.Abs(point.Y - surface.Point.Y) < .25f;
        }
    }

    private void SpawnDriveCar()
    {
        foreach (var action in new[] { "accelerate", "brake", "left", "right", "handbrake", "boost" })
            if (!InputMap.HasAction(action)) InputMap.AddAction(action);
        car = new PlayerCar { Name = "JunctionCar", StreetMode = true };
        var player = GD.Load<PackedScene>("res://assets/traffic/player.glb");
        car.AddChild(player.Instantiate<Node3D>());
        AddChild(car);
        car.ResetPose(driveStart, Mathf.Atan2(-driveDirection.X, -driveDirection.Z));
    }

    private void CheckDrive()
    {
        var player = car!;
        driveTicks++;
        if (driveTicks == 30) Input.ActionPress("accelerate");
        var distance = (player.Position - driveStart).Dot(driveDirection);
        if (driveTicks > 30)
        {
            droveOnJunction |= player.Grounded && Surface(player.Position).Name == "junction";
            if (!player.Grounded || player.BodyContact)
            {
                FinishDrive(false);
                return;
            }
        }
        if (distance >= DriveLength) FinishDrive(droveOnJunction);
        else if (driveTicks > 240) FinishDrive(false);
    }

    private void FinishDrive(bool passed)
    {
        Input.ActionRelease("accelerate");
        SetPhysicsProcess(false);
        Check(passed, "Машина проехала 16 м через площадку с опорой на колёса и без контакта кузова");
        GetTree().Quit(failures == 0 ? 0 : 1);
    }

    private void CheckFacadePolicy()
    {
        Vector3[] footprint = [new(0, 0, 0), new(7.2f, 0, 0), new(7.2f, 0, 4), new(0, 0, 4)];
        var area = new MapArea("test", 1, new() { ["building:part"] = "yes" }, footprint, []);
        var apartments = area with { Tags = new() { ["building"] = "apartments" } };
        Check(!StreamFacades.HasWindows(area) && StreamFacades.HasWindows(area, apartments) &&
            StreamFacades.HasWindows(area with { Tags = new() { ["building:part"] = "yes", ["windows"] = "yes" } }),
            "Неизвестная часть здания получает глухой фасад; жилой или явно размеченной части доступны окна");
        Check(!StreamFacades.HasWindows(area with { Tags = new() { ["building"] = "apartments", ["window"] = "no", ["windows"] = "yes" } }) &&
            !StreamFacades.HasWindows(area with { Tags = new() { ["building:part"] = "roof" } }, apartments),
            "Явный запрет окон и секция крыши сохраняются");
        var mesh = new MeshTriangles();
        StreamFacades.AddWall(mesh, footprint[0], footprint[1], 3, 9.2f, 9.2f, 0, 7.2f, 3, 3.1f);
        var uv = mesh.Finish().UV;
        Check(uv is { Length: 6 } && Mathf.IsEqualApprox(uv.Max(v => v.X), 1) && Mathf.IsEqualApprox(uv.Max(v => v.Y), 1),
            "Одна текстура покрывает две секции шириной 3,6 м и два этажа");

        var classical = area with { Tags = new() { ["building:architecture"] = " Stalinist neoclassicism; modern" } };
        var mixed = area with { Tags = new() { ["building:architecture"] = "modern;classicISm" } };
        var empty = area with { Tags = new() { ["building:architecture"] = "" } };
        Check(StreamFacades.HasClassicalDetails(classical, null) && StreamFacades.HasClassicalDetails(area, classical) &&
            !StreamFacades.HasClassicalDetails(mixed, classical) && !StreamFacades.HasClassicalDetails(empty, classical) &&
            !StreamFacades.HasClassicalDetails(area, null), "Классический декор определяется явным основным стилем OSM");
        var clad = area with { Tags = new() { ["building:cladding"] = "plaster" } };
        var unknown = area with { Tags = new() { ["building:cladding"] = "mixed" } };
        Check(StreamFacades.VisibleMaterial(clad, "brick") == "plaster" && StreamFacades.VisibleMaterial(unknown, "stone") == "stone" &&
            StreamFacades.Recessed(MapSurface.StoneFacade, "plaster") == MapSurface.PlasterRecessedFacade &&
            StreamFacades.Recessed(MapSurface.StoneFacade, "stone") == MapSurface.StoneRecessedFacade,
            "Разметка внешней отделки отличает штукатурку от камня и сохраняет запасной материал при неизвестном значении");
        var officeFinish = StreamFacades.VisibleMaterial(clad, "brick");
        Check(StreamFacades.Recessed(StreamFacades.Surface(officeFinish, "office", true), officeFinish) ==
            MapSurface.PlasterRecessedFacade && StreamFacades.Surface(officeFinish, "office", false) == MapSurface.BarePlasterFacade &&
            StreamFacades.Surface("stone", "office", true) == MapSurface.StoneFacade &&
            StreamFacades.Surface("", "office", true) == MapSurface.ModernFacade,
            "Явная облицовка офиса имеет приоритет над назначением здания на стенах с окнами и без окон");

        var colouredBrick = apartments with { Tags = new() {
            ["building"] = "apartments", ["building:cladding"] = "brick", ["building:colour"] = "lightgrey"
        } };
        var paintedPart = area with { Tags = new() {
            ["building:part"] = "yes", ["building:color"] = "white", ["facade:colour"] = "unknown; #CFC7B8"
        } };
        var invalidPart = area with { Tags = new() { ["building:colour"] = "mixed", ["building:color"] = "" } };
        var stonePart = area with { Tags = new() { ["building:cladding"] = "stone" } };
        Check(StreamFacades.WallFinish(colouredBrick, null, .3f) == ("brick", new Color("#d3d3d3")) &&
            StreamFacades.WallFinish(paintedPart, colouredBrick, .3f) == ("brick", new Color("#cfc7b8")) &&
            StreamFacades.WallFinish(invalidPart, colouredBrick, .3f) == ("brick", new Color("#d3d3d3")) &&
            StreamFacades.WallFinish(area, null, .3f) == StreamFacades.WallFinish(invalidPart, null, .3f) &&
            StreamFacades.WallFinish(stonePart, colouredBrick, .3f).Colour != new Color("#d3d3d3"),
            "Цвет кладки из OSM, отдельный цвет части, наследование, пустая и неизвестная отделка");
        Check(StreamFacades.Surface("marble", "office", false) == MapSurface.BareMarbleFacade &&
            StreamFacades.Recessed(StreamFacades.Surface("marble", "office", true), "marble") == MapSurface.MarbleRecessedFacade,
            "Явная мраморная облицовка сохраняется на глухой стене и возле окон");

        var wall = new MeshTriangles();
        var trim = new MeshTriangles();
        var glass = new MeshTriangles();
        var ornaments = new MeshTriangles();
        var a = footprint[1];
        var b = footprint[0];
        var painted = StreamFacadeWindows.TryAdd(area, a, b, 0, 6.2f, 3.1f, Colors.White, false, wall, trim, glass, ornaments);
        Check(painted && wall.Count > 6 && trim.Count > 0 && ornaments.Count == 0 && glass.Count == 24 &&
            glass.Finish().Vertices.All(p => Mathf.IsEqualApprox(p.Z, .2f)) && wall.Finish().Vertices.All(p => p.Z == 0),
            "Два этажа с двумя секциями: стекло на 20 см глубже стены без архитектурного декора");
        var raisedGlass = new MeshTriangles();
        var stoneBase = new MeshTriangles();
        var upperBrick = new MeshTriangles();
        var stepped = StreamFacadeWindows.TryAdd(apartments, a, b, 0, 6.2f, 3.1f, Colors.White, false, upperBrick,
            new MeshTriangles(), raisedGlass, new MeshTriangles(), groundHeight: _ => .76f,
            baseCourse: new(stoneBase, new Color("#606469")));
        Check(stepped && Mathf.IsEqualApprox(raisedGlass.Finish().Vertices.Min(p => p.Y), 1.74f) &&
            stoneBase.Finish().Vertices.All(p => p.Y <= 3.1f) && upperBrick.Finish().Vertices.All(p => p.Y >= 3.1f),
            "Жилой подоконник поднимается над тротуаром, камень и кирпич встречаются на границе первого этажа");
        var steepGlass = new MeshTriangles();
        StreamFacadeWindows.TryAdd(apartments, a, b, 0, 6.2f, 3.1f, Colors.White, false, new MeshTriangles(),
            new MeshTriangles(), steepGlass, new MeshTriangles(), groundHeight: _ => 1.9f);
        Check(steepGlass.Finish().Vertices.All(p => p.Y > 3.1f),
            "На высоком тротуаре верхние окна остаются, а у первого этажа хватает высоты для стены");
        var indexedTrim = new MeshTriangles(indexQuads: true);
        StreamFacadeWindows.TryAdd(area, a, b, 0, 6.2f, 3.1f, Colors.White, false,
            new MeshTriangles(), indexedTrim, new MeshTriangles(), new MeshTriangles());
        var folded = new Vector3(1, 1, 1);
        trim.Quad(Vector3.Zero, Vector3.Right, folded, Vector3.Back, true);
        indexedTrim.Quad(Vector3.Zero, Vector3.Right, folded, Vector3.Back, true);
        CheckIndexedTrim(trim.Finish(), indexedTrim.Finish());
        painted = StreamFacadeWindows.TryAdd(area, a, b, 0, 6.2f, 3.1f, Colors.White, true, wall, trim, glass, ornaments);
        Check(painted && ornaments.Count > 0 && ornaments.Finish().Vertices.Any(p => p.Z < -.2f),
            "Явный классический стиль даёт выступающие наличники и межэтажные пояса");

        var before = (wall.Count, trim.Count, glass.Count, ornaments.Count);
        var shortEdge = StreamFacadeWindows.TryAdd(area, a, a.Lerp(b, .1f), 0, 6.2f, 3.1f, Colors.White, true, wall, trim, glass, ornaments);
        var low = StreamFacadeWindows.TryAdd(area, a, b, 0, 2, 2, Colors.White, true, wall, trim, glass, ornaments);
        var outside = StreamFacadeWindows.TryAdd(area, b, a, 0, 6.2f, 3.1f, Colors.White, true, wall, trim, glass, ornaments);
        Check(!shortEdge && !low && !outside && before == (wall.Count, trim.Count, glass.Count, ornaments.Count),
            "Узкая, низкая и выходящая за контур ниша оставляют фасад без новых деталей");

        var masks = new StreamBuildingCuts();
        var passage = new StreamBuildingCuts.Passage(new Vector3(3.6f, 0, -2), new Vector3(3.6f, 0, 5), 2);
        Check(!masks.TouchesFacade(a, b, 0, 6.2f), "Свободная стена доступна для оконных ниш");
        masks.AddPassage(passage);
        Check(masks.TouchesFacade(a, b, 0, 6.2f) && !masks.TouchesFacade(a, b, 6, 9.1f) &&
            !masks.TouchesFacade(a, a.Lerp(b, .15f), 0, 6.2f), "Проезд блокирует ниши только на пересекающейся стене и высоте");
        var cutWall = new MeshTriangles();
        var cutGlass = new MeshTriangles();
        var keptWall = StreamFacadeWindows.TryAdd(apartments, a, b, 0, 3.1f, 3.1f, Colors.White, false,
            cutWall, new MeshTriangles(), cutGlass, new MeshTriangles(), masks, _ => 1.9f);
        Check(keptWall && cutWall.Count > 0 && cutGlass.Count == 0,
            "На одноэтажной стене у высокого тротуара проезд не возвращает нарисованные окна");
        var diagonal = new StreamBuildingCuts();
        diagonal.AddPassage(new StreamBuildingCuts.Passage(new Vector3(0, 0, 0), new Vector3(10, 0, 10), 2));
        Check(diagonal.TouchesFacade(new Vector3(0, 0, 1), new Vector3(10, 0, 11), 0, 6) &&
            !diagonal.TouchesFacade(new Vector3(0, 0, 4), new Vector3(10, 0, 14), 0, 6),
            "Диагональная дорога возле стены не убирает окна, когда проезд проходит в стороне");
        var partial = new StreamBuildingCuts();
        partial.AddPassage(passage with { A = passage.A with { X = 1.8f }, B = passage.B with { X = 1.8f } }, 4.5f);
        var remaining = new MeshTriangles();
        painted = StreamFacadeWindows.TryAdd(area, a, b, 0, 9.3f, 3.1f, Colors.White, false,
            new MeshTriangles(), new MeshTriangles(), remaining, new MeshTriangles(), partial);
        Check(painted && remaining.Count == 24 && remaining.Finish().Vertices.Where(p => p.Y < 4.5f).All(p => p.X > 3.6f),
            "У проезда остаются свободные окна сбоку и над ним");
    }

    private void CheckFacadePaint()
    {
        Vector3[] outline = [new(0, 0, 0), new(8, 0, 0), new(8, 0, 5), new(0, 0, 5)];
        var house = new MapArea("way/17", 17, new() { ["building"] = "apartments" }, outline, []);
        var green = house with { Tags = new(house.Tags) { ["building:colour"] = "green" } };
        var red = house with { Tags = new(house.Tags) { ["building:material"] = "brick", ["building:colour"] = "red" } };
        var firebrick = red with { Tags = new(red.Tags) { ["building:colour"] = "firebrick" } };
        var precise = green with { Tags = new(green.Tags) { ["building:colour"] = "#9ca4a7" } };
        var unknown = green with { Tags = new(green.Tags) { ["building:colour"] = "mixed" } };
        var part = house with { Tags = new() { ["building:part"] = "yes" } };

        var mutedGreen = StreamFacades.WallFinish(green, null, .3f).Colour;
        var mutedRed = StreamFacades.WallFinish(red, null, .3f).Colour;
        var mutedFirebrick = StreamFacades.WallFinish(firebrick, null, .3f).Colour;
        var inherited = StreamFacades.WallFinish(part, green, .3f).Colour;
        var palette = Enumerable.Range(0, 24).Select(index =>
        {
            var (_, colour) = StreamFacades.WallFinish(house, null, (index + .5f) / 24, out var fromMap);
            return StreamFacades.RefinedColour(MapSurface.PlasterFacade, colour, fromMap);
        }).Distinct().ToArray();

        Check(mutedGreen == new Color("#9ca685") && inherited == mutedGreen,
            "Названный зелёный оттенок читается как краска фасада и наследуется частями здания");
        Check(mutedRed == new Color("#a56d5c") && mutedFirebrick == new Color("#9a6253"),
            "Красные оттенки кирпича сохраняют разницу без цифровой насыщенности");
        Check(StreamFacades.WallFinish(precise, null, .3f).Colour == new Color("#9ca4a7") &&
            StreamFacades.WallFinish(unknown, null, .3f) == StreamFacades.WallFinish(house, null, .3f),
            "Точный цвет стены имеет приоритет, а неизвестная краска использует палитру материала");
        Check(palette.Length >= 8 && palette.Any(c => c.B > c.R) && palette.Any(c => c.R - c.B > .17f),
            "В нетегированной штукатурке есть различимые холодные и тёплые фасады");
    }

    private void CheckFacadeProfiles()
    {
        Vector3[] footprint = [new(0, 0, 0), new(7.2f, 0, 0), new(7.2f, 0, 4), new(0, 0, 4)];
        var house = new MapArea("way/17", 17, new() { ["building"] = "apartments", ["building:cladding"] = "brick" }, footprint, []);
        var tagged = house with { Tags = new(house.Tags) { ["building:colour"] = "#9ca4a7" } };
        var unknown = house with { Key = "way/42", Id = 42, Tags = new(house.Tags) { ["building:colour"] = "mixed" } };
        var (material, colour) = StreamFacades.WallFinish(house, null, .3f, out var fromMap);
        var (otherMaterial, otherColour) = StreamFacades.WallFinish(unknown, null, .3f, out var otherFromMap);
        var (_, explicitColour) = StreamFacades.WallFinish(tagged, null, .3f, out var explicitFromMap);
        var surface = StreamFacades.Surface(material, "apartments", true);
        var otherSurface = StreamFacades.Surface(otherMaterial, "apartments", true);
        var wall = StreamFacades.RefinedColour(surface, colour, fromMap);
        var profile = StreamFacades.WindowProfile(surface, wall);
        Check(profile == StreamFacades.WindowProfile(otherSurface,
                  StreamFacades.RefinedColour(otherSurface, otherColour, otherFromMap)) &&
              profile.Recess == .33f && profile.MasonryDetails,
            "Кирпичные фасады разных домов получают общий профиль при пустом и неизвестном цвете OSM");
        Check(wall != colour &&
              StreamFacades.RefinedColour(surface, explicitColour, explicitFromMap) == new Color("#9ca4a7") &&
              StreamFacades.RefinedColour(surface, new Color("#ab8977"), true) == new Color("#ab8977"),
            "Действительный цвет OSM имеет приоритет, запасные оттенки кирпича уточняются");
        var modern = StreamFacades.WindowProfile(MapSurface.ModernFacade, Colors.White);
        var wood = StreamFacades.WindowProfile(MapSurface.WoodFacade, Colors.White);
        Check(!modern.MasonryDetails && modern.Recess < profile.Recess &&
              !wood.MasonryDetails && wood.Recess < profile.Recess,
            "Стеклянные и деревянные фасады используют подходящие откосы и обрамления");

        var masonry = new MeshTriangles();
        var stone = new MeshTriangles();
        var glass = new MeshTriangles();
        var ornaments = new MeshTriangles();
        var applied = StreamFacadeWindows.TryAdd(house, footprint[1], footprint[0], 0, 6.2f, 3.1f, wall,
            false, masonry, new MeshTriangles(), glass, ornaments, groundHeight: _ => .76f,
            baseCourse: new(stone, new Color("#625d55")), profile: profile);
        var floor = 3.1f * 1.18f;
        var windows = glass.Finish().Vertices;
        Check(applied && windows.Length == 24 && windows.All(p => Mathf.IsEqualApprox(p.Z, .33f)) &&
              Mathf.IsEqualApprox(windows.Min(p => p.Y), 1.91f) && ornaments.Finish().Vertices.Any(p => p.Z < -.28f),
            "Профиль строит откосы 33 см, корректирует первый ряд и усиливает вылет карниза");
        Check(stone.Count > 0 && masonry.Count > 0 && stone.Finish().Vertices.All(p => p.Y <= floor) &&
              masonry.Finish().Vertices.All(p => p.Y >= floor && p.Y <= 6.2f),
            "Камень доходит до нового перекрытия первого этажа внутри прежней высоты дома");

        var thin = house with { Outer = [footprint[0], footprint[1], new(7.2f, 0, .28f), new(0, 0, .28f)] };
        var empty = new MeshTriangles();
        Check(!StreamFacadeWindows.TryAdd(thin, footprint[1], footprint[0], 0, 6.2f, 3.1f, Colors.White, false,
                empty, empty, empty, empty, profile: profile) && empty.Count == 0,
            "Глубокая ниша за тонкой стеной уступает сплошной геометрии");
    }

    private void CheckWindowLayouts()
    {
        Vector3[] ring = [new(4.5f, 0, 0), new(6, 0, .02f), new(12, 0, 0),
            new(12, 0, 4), new(0, 0, 4), Vector3.Zero, new(1.9f, 0, 0)];
        var spans = StreamFacadeWindows.WallSpans(ring, combine: true).ToArray();
        Check(spans.Length == 4 && spans.Any(span => span.Start == 5 && span.Edges == 4) &&
              StreamFacadeWindows.WallSpans(ring, combine: false).All(span => span.Edges == 1),
            "Одна почти прямая сторона получает общую сетку окон через начало контура");
        var bay = (Vector3[])ring.Clone();
        bay[1] = bay[1] with { Z = .28f };
        Check(StreamFacadeWindows.WallSpans(bay, combine: true).All(span => span.Edges < 4),
            "Выступающий эркер сохраняет отдельные грани");

        var points = ring.Select((point, index) => new MapPoint(index + 1, point, null, null,
            Entrance: index == 1 ? "shop" : null)).ToDictionary(point => point.Id);
        var way = new MapWay(10, [.. points.Keys, 1], new() { ["building"] = "apartments", ["building:cladding"] = "brick" });
        var area = MapAreas.Read(points, new Dictionary<long, MapWay> { [way.Id] = way }, []).Single();
        Check(area.Entrances is [{ Shop: true }] && area.Entrances[0].Position == ring[1],
            "Вход магазина принадлежит контуру здания и сохраняет свои координаты");

        var wall = new Color("#b7a792");
        var house = area with { Entrances = [] };
        var normalDoor = area with { Entrances = [new(ring[1], false)] };
        var shopDoor = Generate(area);
        var solidDoor = Generate(normalDoor);
        var houseWindows = Generate(house);
        Check(shopDoor.Glass.Any(p => Math.Abs(p.X - 6) < .75f && Mathf.IsEqualApprox(p.Y, .675f)) &&
              !solidDoor.Glass.Any(p => Math.Abs(p.X - 6) < .85f && p.Y < 3.2f) &&
              solidDoor.Glass.Any(p => Math.Abs(p.X - 6) < .85f && p.Y > 3.2f) &&
              !houseWindows.Glass.Any(p => p.Y < 1.15f),
            "Вход меняет свой проём первого этажа и оставляет верхние окна на оси");

        var retail = house with { Tags = new(house.Tags) { ["building:use"] = "retail" } };
        var commercial = house with { Tags = new(house.Tags) { ["building:use"] = "commercial" } };
        var street = Generate(retail, streetFacing: true);
        var backyard = Generate(retail);
        Check(street.Glass.Min(p => p.Y) < 1.1f && backyard.Glass.Min(p => p.Y) > 1.15f &&
              !StreamFacadeWindows.IsRetail(commercial),
            "Размеченная торговля получает витрины со стороны улицы");

        var office = house with { Tags = new(house.Tags) { ["building:use"] = "office" } };
        var officeWindows = Generate(office);
        Check(Width(officeWindows.Glass) > Width(houseWindows.Glass) && officeWindows.TrimVertices > houseWindows.TrimVertices,
            "Офисный проём шире жилого и имеет дополнительную вертикальную стойку");

        var cuts = new StreamBuildingCuts();
        cuts.AddPassage(new StreamBuildingCuts.Passage(new Vector3(6, 0, -2), new Vector3(6, 0, 5), 2), 3.5f);
        var passage = Generate(area, cuts: cuts);
        Check(!passage.Glass.Any(p => Math.Abs(p.X - 6) < .75f && p.Y < 3.5f),
            "Вход и витрины уступают геометрии проезда");

        (Vector3[] Glass, int TrimVertices) Generate(MapArea sample, bool streetFacing = false, StreamBuildingCuts? cuts = null)
        {
            var glass = new MeshTriangles();
            var trim = new MeshTriangles();
            var profile = StreamFacades.WindowProfile(MapSurface.BrickFacade, wall);
            StreamFacadeWindows.TryAdd(sample, new Vector3(12, 0, 0), Vector3.Zero, 0, 6.4f, 3.2f, wall, false,
                new MeshTriangles(), trim, glass, new MeshTriangles(), cuts, _ => .64f, profile: profile, streetFacing: streetFacing);
            return (glass.Finish().Vertices, trim.Count);
        }

        static float Width(Vector3[] vertices)
        {
            var pane = vertices.Take(6).ToArray();
            return pane.Max(v => v.X) - pane.Min(v => v.X);
        }
    }

    private void CheckJunctionRules()
    {
        Vector3[] corners = [new(0, 0, 0), new(14, 0, 0), new(14, 0, 14), new(0, 0, 14)];
        var roads = corners.SelectMany((p, i) =>
        {
            var next = (i + 1) % 4;
            return new[]
            {
                new StreamJunctions.Link(i, next, p, corners[next], 10, 14),
                new StreamJunctions.Link(i, i + 4, p, p + Vector3.Right * 100, 10, 100)
            };
        }).ToArray();
        var complete = StreamJunctions.Build(roads);
        Check(complete is { Length: 1 } && complete[0].Covers(new Vector3(7, 0, 7), .01f),
            "Компактный цикл из четырёх узлов закрывает середину");
        Check(StreamJunctions.Build([]).Length == 0 && StreamJunctions.Build(roads.Skip(1).ToArray()).Length == 0 &&
            StreamJunctions.Build(roads.Select(r => r with { Length = r.Length * 5 }).ToArray()).Length == 0 &&
            StreamJunctions.Build(roads.Select(r => r with { A = Raised(r.A), B = Raised(r.B) }).ToArray()).Length == 0 &&
            StreamJunctions.Build(roads.Select(r => r with { A = r.A with { Y = float.NaN } }).ToArray()).Length == 0,
            "Пустой, неполный, широкий, разноуровневый и неизвестный узел не перекрываются асфальтом");
        var atGrade = new MeshTriangles();
        var bridge = new MeshTriangles();
        var block = new Rect2(-30, -30, 60, 60);
        StreamJunctions.AddOutside(atGrade, Sidewalk(0), block, complete);
        StreamJunctions.AddOutside(bridge, Sidewalk(5), block, complete);
        Check(atGrade.Count == 0 && bridge.Count == 6, "Тротуар убирается в пределах площадки только на её уровне");

        static Vector3 Raised(Vector3 p) => p with { Y = p.X > 0 ? 5 : 0 };
        static List<Vector3> Sidewalk(float y) => [new(6, y, 6), new(8, y, 6), new(8, y, 8), new(6, y, 8)];
    }

    private void CheckWaterfrontRules()
    {
        Vector3[] polygon = [new(-10, 0, 2), new(10, 0, 2), new(10, 0, 14), new(-10, 0, 14)];
        var area = new MapArea("water", 1, new() { ["water"] = "river" }, polygon, []);
        var west = new Rect2(-20, -1, 20, 8);
        var east = new Rect2(0, -1, 20, 8);
        var roads = new StreamRoadside();
        static float WaterLevel(Vector3 p) => 1;
        var unavailable = new MeshTriangles();
        var overpass = new MeshTriangles();
        StreamWaterfront.Add(area, WaterLevel, east, 5, roads, _ => 4, unavailable);
        var road = new StreamRoadside.Road(new Vector3(-10, 5, 0), new Vector3(10, 5, 0), 4, 1, true, false, false, false);
        roads.Add(road);
        StreamWaterfront.Add(area, WaterLevel, east, 5, roads, _ => 4, overpass);
        roads.Add(road with { Bridge = false });
        var left = new MeshTriangles();
        var right = new MeshTriangles();
        var invalid = new MeshTriangles();
        StreamWaterfront.Add(area, WaterLevel, west, 5, roads, p => 4 + p.X / 20, left);
        StreamWaterfront.Add(area, WaterLevel, east, 5, roads, p => 4 + p.X / 20, right);
        StreamWaterfront.Add(area, WaterLevel, east, 5, roads, _ => float.NaN, invalid);
        Check(unavailable.Count == 0 && overpass.Count == 0 && invalid.Count == 0 &&
            !StreamWaterfront.IsRiver(area with { Tags = new() { ["water"] = "pond" } }),
            "Пруд, неподтверждённая отметка берега и один мост над берегом не создают стену");
        var seamA = left.Finish().Vertices.Where(p => Mathf.IsZeroApprox(p.X)).Distinct().ToHashSet();
        var seamB = right.Finish().Vertices.Where(p => Mathf.IsZeroApprox(p.X)).Distinct().ToHashSet();
        Check(seamA.Count == 2 && seamA.SetEquals(seamB), "Две секции подпорной стены совпадают по высоте на шве");
        var terrain = new StreamShoreTerrain(new Rect2(0, 0, 5, 5), 5, [area]);
        terrain.Add(area, WaterLevel, [new Rect2(0, 1.9f, 5, .2f)]);
        var cell = new MeshTriangles();
        terrain.AddCell(cell, Vector2I.Zero, new Vector3(0, 4, 0), new Vector3(5, 4, 0),
            new Vector3(5, 4, 5), new Vector3(0, 4, 5));
        var ground = cell.Finish().Vertices;
        Check(ground.Any(p => Mathf.IsEqualApprox(p.Z, 2) && Mathf.IsEqualApprox(p.Y, 4)) &&
            ground.Where(p => p.Z > 2.001f).All(p => p.Y < .11f),
            "Сухой берег доходит до верха стены, рельеф со стороны воды уходит под поверхность");
    }

    private void Check(bool ok, string description)
    {
        if (!ok) failures++;
        GD.Print((ok ? "PASS: " : "FAIL: ") + description);
    }
}
