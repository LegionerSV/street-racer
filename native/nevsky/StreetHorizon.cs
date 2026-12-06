using System;
using System.Collections.Generic;
using System.IO;
using Godot;
using FileAccess = Godot.FileAccess;

internal sealed partial class StreetHorizon : Node3D
{
    private const string DataPath = "res://assets/city/horizon.bin";
    private const uint RenderLayer = 131072;
    private const float TerrainLimit = 37000;
    private const int RecordBytes = 12;

    private sealed class Sector(Vector2I grid, int offset, int trees, int buildings)
    {
        internal readonly Vector2I Grid = grid;
        internal readonly int Offset = offset;
        internal readonly int Trees = trees;
        internal readonly int Buildings = buildings;
        internal Node3D? Root;
        internal MultiMeshInstance3D? Forest;
    }

    private readonly List<Sector> sectors = [];
    private readonly ShaderMaterial[] materials = new ShaderMaterial[4];
    private readonly Mesh house = new BoxMesh { Size = Vector3.One };
    private Mesh canopy = null!;
    private int sectorSize;
    private float vegetationRange;
    private float buildingRange;

    internal static StreetHorizon? Open(MapTileCache cache, Vector3 towerPosition)
    {
        if (!FileAccess.FileExists(DataPath)) return null;
        var horizon = new StreetHorizon { Name = "Horizon" };
        try { horizon.Load(cache, towerPosition); }
        catch (Exception error) when (error is IOException or InvalidDataException or InvalidOperationException or ArgumentException)
        {
            horizon.Free();
            GD.PushWarning("Не удалось загрузить дальний рельеф: " + error.Message);
            return null;
        }
        return horizon;
    }

    private void Load(MapTileCache cache, Vector3 towerPosition)
    {
        using var file = FileAccess.Open(DataPath, FileAccess.ModeFlags.Read);
        if (file == null || !file.GetBuffer(4).AsSpan().SequenceEqual("HRZ1"u8))
            throw new InvalidDataException("Неподдерживаемая версия слоя.");
        var origin = new Vector2(ReadInt(file), ReadInt(file));
        var step = ReadInt(file);
        var columns = ReadInt(file);
        var rows = ReadInt(file);
        sectorSize = ReadInt(file);
        var count = ReadInt(file);
        if (step is < 64 or > 1024 || columns is < 2 or > 512 || rows is < 2 or > 512 ||
            sectorSize is < 1024 or > 8192 || count is < 0 or > 2048)
            throw new InvalidDataException("Некорректные размеры слоя.");
        var size = new Vector2((columns - 1) * step, (rows - 1) * step);
        var offset = 32 + count * 20 + columns * rows * 2;
        var length = (long)file.GetLength();
        if (offset > length) throw new InvalidDataException("Данные дальнего рельефа обрезаны.");
        for (var i = 0; i < count; i++)
        {
            var grid = new Vector2I(ReadInt(file), ReadInt(file));
            var start = ReadInt(file);
            var trees = ReadInt(file);
            var buildings = ReadInt(file);
            if (start != offset || trees is < 0 or > 16000 || buildings is < 0 or > 16000)
                throw new InvalidDataException("Некорректные данные сектора.");
            offset += (trees + buildings) * RecordBytes;
            if (offset > length) throw new InvalidDataException("Данные сектора обрезаны.");
            sectors.Add(new Sector(grid, start, trees, buildings));
        }
        var shader = GD.Load<Shader>("res://StreetHorizon.gdshader")
            ?? throw new InvalidDataException("Отсутствует шейдер силуэтов.");
        var cover = GD.Load<Texture2D>("res://assets/city/horizon-cover.png")
            ?? throw new InvalidDataException("Отсутствует карта покрытия.");
        for (var i = 0; i < materials.Length; i++)
            materials[i] = new ShaderMaterial { Shader = shader, RenderPriority = i - 20 };
        materials[0].SetShaderParameter("enter_range", new Vector2(440, 1530));
        materials[1].SetShaderParameter("enter_range", new Vector2(660, 1420));
        materials[2].SetShaderParameter("enter_range", new Vector2(660, 1420));
        materials[0].SetShaderParameter("terrain_surface", true);
        materials[0].SetShaderParameter("land_cover", cover);
        materials[0].SetShaderParameter("cover_origin", origin);
        materials[0].SetShaderParameter("cover_size", size);

        var vertices = new Vector3[columns * rows];
        var indices = new int[(columns - 1) * (rows - 1) * 6];
        var written = 0;
        for (var z = 0; z < rows; z++)
        for (var x = 0; x < columns; x++)
        {
            var i = z * columns + x;
            vertices[i] = new Vector3(origin.X + x * step, ReadHeight(file), origin.Y + z * step);
            if (x + 1 == columns || z + 1 == rows) continue;
            indices[written++] = i;
            indices[written++] = i + 1;
            indices[written++] = i + columns + 1;
            indices[written++] = i;
            indices[written++] = i + columns + 1;
            indices[written++] = i + columns;
        }
        AddChild(Configure(new MeshInstance3D { Name = "Relief", Mesh = Indexed(vertices, indices) }, 0));
        canopy = Canopy();
        try
        {
            if (LakhtaTowerArt.FarSurface(cache, towerPosition) is { } geometry)
                AddChild(Configure(new MeshInstance3D { Name = "Tower", Mesh = StreamScene.UploadSurface(geometry) }, 3));
        }
        catch (Exception error) when (error is IOException or InvalidDataException or System.Text.Json.JsonException or
            KeyNotFoundException or InvalidOperationException or FormatException or ArgumentException)
        {
            GD.PushWarning("Не удалось построить дальний силуэт Лахта Центра: " + error.Message);
        }
    }

    internal void ApplyWeather(CityWeather conditions, Color skyHorizon, float daylight, int quality, bool mobile)
    {
        var clouds = Mathf.SmoothStep(.16f, .9f, conditions.Clouds);
        var rain = conditions.Rain;
        var damping = Mathf.Lerp(Mathf.Lerp(30000, 6400, clouds), 2100, rain);
        var limit = Mathf.Lerp(Mathf.Lerp(TerrainLimit, 16000, clouds), 6200, rain);
        vegetationRange = Mathf.Min(limit, mobile || quality >= 2 ? 8800 : 13200);
        buildingRange = Mathf.Min(limit, mobile || quality >= 2 ? 12200 : 22100);
        var atmosphere = new Color("#959ea6").Lerp(new Color("#a5aaab"), clouds)
            .Lerp(skyHorizon, (1 - daylight) * .85f);
        var whiten = 1 - rain * .54f;
        var startColor = Mathf.Lerp(1450, 600, clouds);
        var endColor = Mathf.Lerp(Mathf.Lerp(14200, 6800, clouds), 3100, rain);
        SetMaterial(0, new Color("#8b9497"), .84f, limit);
        SetMaterial(1, new Color("#586461").Lerp(new Color("#727b7a"), clouds), .48f, vegetationRange);
        SetMaterial(2, new Color("#626970").Lerp(new Color("#7f8389"), clouds), .54f, buildingRange);
        SetMaterial(3, new Color("#5d7189"), .75f, limit);

        void SetMaterial(int index, Color color, float opacity, float reach)
        {
            var material = materials[index];
            material.SetShaderParameter("silhouette_color", new Color("#222936").Lerp(color, daylight));
            material.SetShaderParameter("air_color", atmosphere);
            material.SetShaderParameter("daylight", daylight);
            material.SetShaderParameter("opacity", opacity * whiten);
            material.SetShaderParameter("damping", damping);
            material.SetShaderParameter("exit_range", new Vector2(reach * .81f, reach));
            material.SetShaderParameter("color_range", new Vector2(startColor, endColor));
        }
    }

    internal void SetViewRange(float cameraFar) =>
        materials[3].SetShaderParameter("enter_range", TowerEnterRange(cameraFar));

    internal static Vector2 TowerEnterRange(float cameraFar)
    {
        var fullOpacityAt = Mathf.Min(cameraFar, LakhtaTowerArt.ViewDistance) - 25;
        return new Vector2(fullOpacityAt - 245, fullOpacityAt);
    }

    internal void Follow(Camera3D camera)
    {
        var view = camera.GlobalPosition;
        var forward = -camera.GlobalBasis.Z;
        var heading = new Vector2(forward.X, forward.Z).Normalized();
        var halfDiagonal = sectorSize * .75f;
        Sector? next = null;
        var nearest = float.PositiveInfinity;
        foreach (var sector in sectors)
        {
            var center = (new Vector2(sector.Grid.X, sector.Grid.Y) + Vector2.One * .5f) * sectorSize;
            var delta = center - new Vector2(view.X, view.Z);
            var distance = delta.Length();
            var inRange = distance <= buildingRange + halfDiagonal;
            var facing = heading.Dot(delta) >= distance * .25f - halfDiagonal;
            if (sector.Root != null)
            {
                if (distance > buildingRange + sectorSize * 2)
                {
                    RemoveChild(sector.Root);
                    sector.Root.QueueFree();
                    sector.Root = null;
                    sector.Forest = null;
                    continue;
                }
                sector.Root.Visible = inRange && facing;
                if (sector.Forest != null) sector.Forest.Visible = distance <= vegetationRange + halfDiagonal;
            }
            else if (inRange && (facing || distance < sectorSize * 1.6f) && distance < nearest)
            {
                next = sector;
                nearest = distance;
            }
        }
        if (next != null) UploadSector(next);
    }

    private void UploadSector(Sector sector)
    {
        using var file = FileAccess.Open(DataPath, FileAccess.ModeFlags.Read);
        if (file == null) return;
        file.Seek((ulong)sector.Offset);
        var treeData = ReadInstances(file, sector.Trees, true);
        var buildingData = ReadInstances(file, sector.Buildings, false);
        var root = new Node3D
        {
            Name = $"Sector_{sector.Grid.X}_{sector.Grid.Y}",
            Position = new Vector3(sector.Grid.X * sectorSize, 0, sector.Grid.Y * sectorSize)
        };
        if (sector.Trees > 0)
        {
            sector.Forest = Configure(new MultiMeshInstance3D
                { Multimesh = Instances(canopy, sector.Trees, treeData) }, 1);
            root.AddChild(sector.Forest);
        }
        if (sector.Buildings > 0)
            root.AddChild(Configure(new MultiMeshInstance3D
                { Multimesh = Instances(house, sector.Buildings, buildingData) }, 2));
        AddChild(root);
        sector.Root = root;
    }

    private T Configure<T>(T instance, int material) where T : GeometryInstance3D
    {
        instance.MaterialOverride = materials[material];
        instance.Layers = RenderLayer;
        instance.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
        instance.ExtraCullMargin = TerrainLimit;
        instance.IgnoreOcclusionCulling = true;
        return instance;
    }

    private static MultiMesh Instances(Mesh mesh, int count, float[] buffer)
    {
        return new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = mesh,
            InstanceCount = count, Buffer = buffer
        };
    }

    private static float[] ReadInstances(FileAccess file, int count, bool tree)
    {
        var data = new float[count * 12];
        for (var i = 0; i < data.Length; i += 12)
        {
            var x = (short)file.Get16();
            var z = (short)file.Get16();
            var y = ReadHeight(file);
            var width = ReadHeight(file);
            var depth = ReadHeight(file);
            var top = (short)file.Get16();
            var height = tree ? depth : top * .1f;
            var angle = tree ? Mathf.DegToRad(top) : 0;
            var cosine = Mathf.Cos(angle);
            var sine = Mathf.Sin(angle);
            if (tree) depth = width;
            data[i] = width * cosine;
            data[i + 2] = depth * sine;
            data[i + 3] = x;
            data[i + 5] = height;
            data[i + 7] = tree ? y - .6f : y + height * .5f;
            data[i + 8] = -width * sine;
            data[i + 10] = depth * cosine;
            data[i + 11] = z;
        }
        return data;
    }

    private static ArrayMesh Canopy()
    {
        const int sides = 7;
        var vertices = new Vector3[sides * 2 + 1];
        var indices = new int[sides * 9];
        vertices[^1] = new Vector3(.17f, 1, -.12f);
        for (var i = 0; i < sides; i++)
        {
            var angle = Mathf.Tau * i / sides;
            var radius = .89f + .11f * Mathf.Sin(i * 1.6f);
            var outward = new Vector3(Mathf.Cos(angle), 0, Mathf.Sin(angle)) * radius;
            vertices[i] = outward * .85f;
            vertices[i + sides] = outward + Vector3.Up * (.48f + .15f * Mathf.Sin(5 * angle));
            var j = (i + 1) % sides;
            var k = i * 9;
            indices[k] = i;
            indices[k + 1] = j;
            indices[k + 2] = j + sides;
            indices[k + 3] = i;
            indices[k + 4] = j + sides;
            indices[k + 5] = i + sides;
            indices[k + 6] = i + sides;
            indices[k + 7] = j + sides;
            indices[k + 8] = vertices.Length - 1;
        }
        return Indexed(vertices, indices);
    }

    private static ArrayMesh Indexed(Vector3[] vertices, int[] indices)
    {
        using var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = vertices;
        arrays[(int)Mesh.ArrayType.Index] = indices;
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        return mesh;
    }

    private static int ReadInt(FileAccess file) => (int)file.Get32();
    private static float ReadHeight(FileAccess file) => (short)file.Get16() * .1f;
}
