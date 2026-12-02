using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Godot;

public partial class StreetGame
{
    private Task<RaceInfo[]>? raceSearch;
    private CancellationTokenSource? raceSearchStop;
    private Vector3? raceSearchCenter;
    private readonly List<Node3D> streamedMarkers = [];

    public string VerificationStreamedRace() => TestRun && nearby != null && city != null && Array.IndexOf(city.StreamedRaces, nearby) >= 0
        ? System.Text.Json.JsonSerializer.Serialize(new { id = nearby.Id, points = nearby.Points, laps = nearby.Laps }) : "";

    private void UpdateStreamedRaceStarts()
    {
        if (city is not { TileCache: { } cache } map || stream == null || car == null) return;
        var point = car.Position;
        if (raceSearch is { IsCompleted: true } result)
        {
            raceSearch = null;
            raceSearchStop?.Dispose();
            raceSearchStop = null;
            try
            {
                var routes = result.GetAwaiter().GetResult();
                if (raceSearchCenter is { } start && point.DistanceSquaredTo(start) < 800 * 800)
                    ReplaceStreamedMarkers(map, routes);
            }
            catch (OperationCanceledException) { }
            catch (Exception e) { GD.PushWarning("Не удалось построить маршруты района. " + e.Message); }
        }
        if (raceSearch != null || map.HasCuratedRouteCell(stream.Cell(point)) || stream.GeneratedCount < 5 ||
            raceSearchCenter is { } last && point.DistanceSquaredTo(last) < 550 * 550) return;
        var key = stream.Cell(point);
        var anchor = new Vector3((key.X + .5f) * map.Size, 0, -(key.Y + .5f) * map.Size);
        raceSearchCenter = anchor;
        raceSearchStop = new CancellationTokenSource();
        var token = raceSearchStop.Token;
        raceSearch = Task.Run(() =>
        {
            var (roads, restrictions) = new StreetMapBuilder(cache, map).RoadNetwork(anchor, 2600, token);
            return StreamRoutes.Create(roads, restrictions.Ways, anchor, map.HasCoverage, token);
        }, token);
    }

    private void ReplaceStreamedMarkers(CityData map, RaceInfo[] routes)
    {
        foreach (var marker in streamedMarkers) marker.QueueFree();
        streamedMarkers.Clear();
        map.StreamedRaces = Array.FindAll(routes, map.HasRouteCoverage);
        if (raceMarkers == null) return;
        foreach (var route in map.StreamedRaces)
        {
            var marker = Marker(new Color(.34f, .92f, .60f));
            raceMarkers.AddChild(marker);
            marker.Position = map.RaceMarker(route);
            streamedMarkers.Add(marker);
        }
        mini.QueueRedraw();
    }

    private void ResetStreamedRaceStarts()
    {
        raceSearchStop?.Cancel();
        raceSearchStop?.Dispose();
        raceSearchStop = null;
        if (raceSearch != null)
            _ = raceSearch.ContinueWith(task => _ = task.Exception, TaskContinuationOptions.OnlyOnFaulted);
        raceSearch = null;
        raceSearchCenter = null;
        if (city != null) ReplaceStreamedMarkers(city, []);
    }
}
