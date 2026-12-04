using Godot;

internal sealed partial class PalaceWaterReflection : SubViewport
{
    private readonly CityStream city;
    private readonly StreamScene surfaces;
    private readonly PalaceSite site;
    private readonly float waterY;
    private readonly Camera3D mirror = new() { CullMask = PalaceSite.ReflectionLayer, Current = true };
    private Godot.Environment? environment;

    internal PalaceWaterReflection(CityStream city, StreamScene surfaces, PalaceSite site, MapTileCache cache)
    {
        this.city = city;
        this.surfaces = surfaces;
        this.site = site;
        var sample = site.RiverSample;
        waterY = (cache.Terrain?.At(sample.X, sample.Y) ?? cache.Datum) - cache.Datum - .4f;
        Name = "PalaceWaterReflection";
        TransparentBg = true;
        MeshLodThreshold = 2.5f;
        PositionalShadowAtlasSize = 0;
        RenderTargetUpdateMode = UpdateMode.Disabled;
        ProcessPriority = 30;
    }

    public override void _Ready() => AddChild(mirror);

    public override void _Process(double delta)
    {
        var viewport = city.GetViewport();
        var source = viewport.GetCamera3D();
        if (!city.ReflectionEnabled || !surfaces.HasPalaceWater || source == null || !site.CanReflect(source.GlobalPosition))
        {
            if (RenderTargetUpdateMode == UpdateMode.Disabled) return;
            RenderTargetUpdateMode = UpdateMode.Disabled;
            surfaces.SetRiverReflection(null);
            return;
        }

        var size = viewport.GetVisibleRect().Size;
        if (size.X < 2 || size.Y < 2) return;
        var resolution = (Vector2I)(size * Mathf.Min(1, 512 / Mathf.Max(size.X, size.Y)));
        if (Size != resolution) Size = resolution;
        if (environment == null && source.GetWorld3D().Environment is { } primary)
        {
            environment = (Godot.Environment)primary.Duplicate();
            environment.BackgroundMode = Godot.Environment.BGMode.ClearColor;
            environment.SsrEnabled = false;
            mirror.Environment = environment;
        }
        if (environment != null && source.GetWorld3D().Environment is { } current)
        {
            environment.AmbientLightEnergy = current.AmbientLightEnergy;
            environment.AmbientLightColor = current.AmbientLightColor;
            environment.FogDensity = current.FogDensity;
            environment.FogLightColor = current.FogLightColor;
        }

        var pose = source.GetCameraTransform();
        mirror.SetPerspective(source.Fov, source.Near, 560);
        mirror.KeepAspect = source.KeepAspect;
        mirror.GlobalPosition = pose.Origin with { Y = 2 * waterY - pose.Origin.Y };
        mirror.LookAt(mirror.GlobalPosition - FlipVertical(pose.Basis.Z), FlipVertical(pose.Basis.Y));
        if (RenderTargetUpdateMode == UpdateMode.Always) return;
        RenderTargetUpdateMode = UpdateMode.Always;
        surfaces.SetRiverReflection(GetTexture());
    }

    private static Vector3 FlipVertical(Vector3 axis) => axis with { Y = -axis.Y };
}
