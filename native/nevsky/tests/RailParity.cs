using System;
using System.Linq;
using Godot;

public partial class RailParity : Node3D
{
    private CityStream stream = null!;
    private RailTraffic traffic = null!;
    private Camera3D camera = null!;
    private Vector3 station;
    private Vector3 initial;
    private int tick;

    public override void _Ready()
    {
        var city = CityData.Read();
        stream = new CityStream(city) { Radius = 2 };
        AddChild(stream);
        var track = city.Details.Rails.Single(t => t.Id == 72301303);
        var path = new TravelPath(track.Points);
        var frame = path.Sample(path.Length * .45f);
        station = frame.Point;
        traffic = new RailTraffic(this, stream, [track]);
        camera = new Camera3D { Position = station + frame.Forward.Cross(Vector3.Up) * 28 + Vector3.Up * 5 };
        AddChild(camera);
        camera.LookAt(station);
    }

    public override void _PhysicsProcess(double delta)
    {
        tick++;
        stream.UpdateAround(station, station);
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
    private void Require(bool valid, string text)
    {
        if (valid) return;
        failed = true;
        GD.PushError("FAIL: " + text);
        GetTree().Quit(1);
    }
}
