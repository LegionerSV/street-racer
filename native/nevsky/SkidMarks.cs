using Godot;

internal sealed partial class SkidMarks : MultiMeshInstance3D
{
    private const int Capacity = 512, FadeSlots = 128;
    private const float Lifetime = 9, FadeTime = 3;
    private static readonly Color Rubber = new(.022f, .022f, .022f);
    private readonly TyreSlip?[] previous = new TyreSlip?[4];
    private readonly (float Until, float Opacity)[] marks = new (float, float)[Capacity];
    private float elapsed;
    private int next;
    internal float Lift { get; init; } = .012f;
    internal int Count { get; private set; }

    public override void _Ready()
    {
        CastShadow = ShadowCastingSetting.Off;
        var edge = new GradientTexture2D
        {
            Width = 64, Height = 4,
            FillFrom = new Vector2(0, .5f), FillTo = new Vector2(1, .5f),
            Gradient = new Gradient
            {
                Offsets = [0, .14f, .86f, 1],
                Colors = [new Color(1, 1, 1, 0), Colors.White, Colors.White, new Color(1, 1, 1, 0)]
            }
        };
        var mesh = new QuadMesh
        {
            Size = Vector2.One,
            Material = new StandardMaterial3D
            {
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                CullMode = BaseMaterial3D.CullModeEnum.Disabled,
                VertexColorUseAsAlbedo = true, AlbedoTexture = edge, RenderPriority = -1,
            }
        };
        Multimesh = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            UseColors = true, Mesh = mesh, InstanceCount = Capacity, VisibleInstanceCount = 0,
        };
    }

    internal void Record(TyreSlip[] wheels)
    {
        for (int i = 0; i < previous.Length; i++)
        {
            var sample = wheels[i];
            var start = previous[i];
            if (sample.Skid < .05f)
            {
                previous[i] = null;
                continue;
            }
            if (start is { } point)
            {
                var span = sample.Position - point.Position;
                var length = span.Length();
                if (length < .14f) continue;
                if (length < 2.4f)
                {
                    var direction = span / length;
                    var normal = (point.Normal + sample.Normal).Normalized();
                    var width = direction.Cross(normal).Normalized() * Mathf.Lerp(.16f, .23f, sample.Skid);
                    var center = (point.Position + sample.Position) * .5f + normal * Lift;
                    var basis = new Basis(width, direction * (length + .045f), normal);
                    AddMark(new Transform3D(basis, center), Mathf.Lerp(.33f, .75f, sample.Skid));
                }
            }
            previous[i] = sample;
        }
    }

    internal void BreakStrokes() => System.Array.Clear(previous);

    public override void _Process(double delta) => Age((float)delta);

    internal void Age(float seconds)
    {
        elapsed += seconds;
        if (Count == 0) return;
        for (int i = 0; i < Multimesh.VisibleInstanceCount; i++)
        {
            var (until, opacity) = marks[i];
            if (opacity == 0) continue;
            var slotsLeft = (i - next + Capacity) % Capacity;
            if (until - elapsed >= FadeTime && slotsLeft >= FadeSlots) continue;
            var fade = Mathf.Clamp(Mathf.Min((until - elapsed) / FadeTime, slotsLeft / (float)FadeSlots), 0, 1);
            Multimesh.SetInstanceColor(i, Rubber with { A = opacity * fade });
            if (fade > 0) continue;
            marks[i] = default;
            Count--;
        }
        if (Count == 0) Multimesh.VisibleInstanceCount = next = 0;
    }

    private void AddMark(Transform3D transform, float opacity)
    {
        if (marks[next].Opacity == 0) Count++;
        marks[next] = (elapsed + Lifetime, opacity);
        Multimesh.SetInstanceTransform(next, transform);
        Multimesh.SetInstanceColor(next, Rubber with { A = opacity });
        if (next >= Multimesh.VisibleInstanceCount) Multimesh.VisibleInstanceCount = next + 1;
        next = (next + 1) % Capacity;
    }
}
