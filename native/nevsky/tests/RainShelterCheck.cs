using System;
using Godot;

public partial class RainShelterCheck : Node3D
{
    public override async void _Ready()
    {
        var viewport = GetViewport();
        viewport.Msaa3D = Viewport.Msaa.Disabled;
        var sky = new WorldEnvironment
        {
            Environment = new Godot.Environment { BackgroundMode = Godot.Environment.BGMode.Color, BackgroundColor = new Color(.05f, .05f, .05f) }
        };
        AddChild(sky);
        var camera = new Camera3D { Current = true, Position = new Vector3(0, 1.65f, 4), Fov = 70 };
        AddChild(camera);
        var dark = new StandardMaterial3D { AlbedoColor = new Color(.05f, .05f, .05f), ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded };
        var geometry = new StreamScene();
        var roof = new MeshTriangles();
        roof.Quad(new Vector3(-12, 4, -5), new Vector3(12, 4, -5), new Vector3(12, 4, 9), new Vector3(-12, 4, 9), top: true);
        geometry.AddSurface(this, MapSurface.Structures, roof.Finish());
        GetNode<MeshInstance3D>("structures").MaterialOverride = dark;
        var ground = new MeshTriangles();
        ground.Quad(new Vector3(-60, 0, -60), new Vector3(60, 0, -60), new Vector3(60, 0, 60), new Vector3(-60, 0, 60), top: true);
        geometry.AddSurface(this, MapSurface.Terrain, ground.Finish());
        GetNode<MeshInstance3D>("terrain").MaterialOverride = dark;

        var weather = new StreetWeatherEffects();
        AddChild(weather);
        weather.SetRain(1, 0, camera);
        for (var i = 0; i < 12; i++)
        {
            await ToSignal(GetTree().CreateTimer(.12), Timer.SignalName.Timeout);
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        }

        var covered = await ReadRain();
        var collision = weather.GetNode<Node3D>("RainCover");
        var originalPosition = collision.GlobalPosition;
        camera.Position += Vector3.Right * 4;
        weather.Follow(camera);
        var noSmallRefresh = collision.GlobalPosition == originalPosition;
        camera.Position += Vector3.Right * 4;
        weather.Follow(camera);
        var coverFollowed = collision.GlobalPosition.X > originalPosition.X;
        camera.Position -= Vector3.Right * 4;
        weather.SetRain(0, 0, camera);
        weather.Follow(camera);
        var tail = await ReadRain(3);
        await ToSignal(GetTree().CreateTimer(.75), Timer.SignalName.Timeout);
        var dry = await ReadRain();
        camera.Position += Vector3.Forward * 13;
        weather.SetRain(1, 0, camera);
        await ToSignal(GetTree().CreateTimer(.9), Timer.SignalName.Timeout);
        var open = await ReadRain();
        var afterExit = open.Near + open.Far;
        var pass = covered.Near <= 4 && covered.Far >= 12 && noSmallRefresh && coverFollowed && tail.Near <= 4 && tail.Far >= 12 &&
            dry.Near + dry.Far <= 4 && afterExit >= 50;
        GD.Print($"{(pass ? "PASS" : "FAIL")}: под крышей {covered.Near}, за выездом {covered.Far}, после остановки {tail.Near}/{tail.Far}, " +
            $"в сухую погоду {dry.Near + dry.Far}, после выезда {afterExit}, малый сдвиг {noSmallRefresh}, смена области {coverFollowed}");
        GetTree().Quit(pass ? 0 : 1);
    }

    private async System.Threading.Tasks.Task<(int Near, int Far)> ReadRain(int samples = 8)
    {
        var near = 0;
        var far = 0;
        for (var sample = 0; sample < samples; sample++)
        {
            await ToSignal(GetTree().CreateTimer(.07), Timer.SignalName.Timeout);
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            using var image = GetViewport().GetTexture().GetImage();
            image.Convert(Image.Format.Rgba8);
            var pixels = image.GetData();
            var size = image.GetSize();
            for (var y = size.Y * 9 / 20; y < size.Y * 4 / 5; y++)
            for (var x = size.X / 4; x < size.X * 3 / 4; x++)
            {
                if (pixels[(y * size.X + x) * 4 + 2] < 31) continue;
                if (y >= size.Y * 17 / 25) near++;
                else if (y < size.Y * 11 / 20) far++;
            }
        }
        return (near, far);
    }
}
