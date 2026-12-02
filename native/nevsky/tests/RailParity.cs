using System;
using System.Linq;
using System.Threading;
using Godot;

public partial class RailParity : Node3D
{
    private CityStream stream = null!;
    private MapTileCache cache = null!;
    private RailTraffic traffic = null!;
    private Camera3D camera = null!;
    private Vector3 station;
    private Vector3 initial;
    private int tick;
    private ulong began;

    public override void _Ready()
    {
        var city = CityData.Read();
        city.TileCache = cache = MapTileCache.OpenForGame(city.Center);
        stream = new CityStream(city) { Radius = 2 };
        AddChild(stream);
        var track = new StreetMapBuilder(cache, city).Build(new Vector2I(-2, -7), CancellationToken.None)
            .Rails.Single(t => t.Id == 72301303);
        var path = new TravelPath(track.Points);
        var frame = path.Sample(path.Length * .45f);
        station = frame.Point;
        traffic = new RailTraffic(this, stream, [track]);
        camera = new Camera3D { Position = station + frame.Forward.Cross(Vector3.Up) * 28 + Vector3.Up * 5 };
        AddChild(camera);
        camera.LookAt(station);
        began = Time.GetTicksMsec();
    }

    public override void _PhysicsProcess(double delta)
    {
        stream.UpdateAround(station, station);
        if (stream.ErrorMessage != null || Time.GetTicksMsec() - began > 20000)
        {
            Require(false, stream.ErrorMessage ?? "Кварталы у Витебского вокзала не готовы.");
            return;
        }
        if (!stream.IsReady(station) || stream.SolidCount < 9) return;
        tick++;
        if (tick == 90)
        {
            traffic.Step(479, station, camera);
            Require(GetNodeOrNull("TrainEngine") == null, "Состав появился раньше восьми минут.");
            traffic.Step(1, station, camera);
            var engine = GetNodeOrNull<AnimatableBody3D>("TrainEngine");
            Require(engine != null && engine.Visible && engine.CollisionLayer == 4,
                "На реальных путях не появился состав с коллизией.");
            if (engine == null) return;
            initial = engine.Position;
            return;
        }
        if (tick == 120)
        {
            var engine = GetNodeOrNull<AnimatableBody3D>("TrainEngine");
            if (engine == null) return;
            Require(engine.Position.IsEqualApprox(initial), "Состав двигался без прошедшего игрового времени.");
            traffic.Step(.5f, station, camera);
            Require(Mathf.Abs(engine.Position.DistanceTo(initial) - 7) < .3f, "Скорость состава не соответствует 14 м/с.");
            GD.Print("PASS: состав на пути Витебского вокзала, 14 м/с, активная коллизия и пауза");
            GetTree().Quit(failed ? 1 : 0);
        }
    }

    private bool failed;
    public override void _ExitTree() => cache?.Dispose();
    private void Require(bool valid, string text)
    {
        if (valid) return;
        failed = true;
        GD.PushError("FAIL: " + text);
        GetTree().Quit(1);
    }
}
