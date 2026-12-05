using System;
using System.Collections.Generic;
using Godot;

public partial class StreetWaterCheck : Node
{
    private int failures;

    public override void _Ready()
    {
        var empty = new StreamWaterSurface([]);
        var water = new StreamWaterSurface([
            new Vector3(-2, 1, -2), new Vector3(2, 3, -2), new Vector3(-2, 1, 2),
            new Vector3(32, 2, 0), new Vector3(32, 2, 5), new Vector3(38, 2, 0)
        ]);
        Check(empty.At(Vector3.Zero) == null && water.At(new Vector3(1, 0, 1)) == null &&
            water.At(new Vector3(20, 0, 0)) == null, "Пустая карта, вырез и промежуток между водоёмами остаются сухими");
        Check(Mathf.IsEqualApprox(water.At(new Vector3(0, 40, -1)) ?? float.NaN, 2) &&
            Mathf.IsEqualApprox(water.At(new Vector3(32, 0, 4)) ?? float.NaN, 2),
            "Высота совпадает с видимой плоскостью воды, включая границу ячейки");

        var area = new MapArea("river", 1, new() { ["water"] = "river" },
            [new(-30, 0, 0), new(30, 0, 0), new(30, 0, 30), new(-30, 0, 30)], []);
        var west = new StreamShoreTerrain(new Rect2(-20, -5, 20, 20), 5, [area]);
        var east = new StreamShoreTerrain(new Rect2(0, -5, 20, 20), 5, [area]);
        west.Add(area, _ => 1, []);
        east.Add(area, _ => 1, []);
        var seam = new Vector3(0, 0, 2);
        var shelf = east.BedHeight(seam, 4, 1);
        Check(Mathf.IsEqualApprox(west.BedHeight(seam, 4, 1), shelf) && shelf > -.1f && shelf < .25f,
            "Глубина у берега увеличивается и совпадает на шве кварталов");
        Check(east.BedHeight(new Vector3(4, 0, 10), 4, 1) < -1.4f && east.BedHeight(seam, -4, 1) == -4,
            "Вдали от берега дно уходит глубже, исходная впадина сохраняется");

        CheckJoinedWater();

        var position = new Vector3(-17, 0, 39);
        var wet = new List<Vector3>();
        var dry = new List<Vector3>();
        for (var x = 0; x < 42; x++)
        for (var z = 0; z < 22; z++)
        {
            var sample = position + new Vector3(x * .37f, 0, z * .33f);
            (StreetWater.Puddle(sample) > 0 ? wet : dry).Add(sample);
        }
        Check(wet.Count > 10 && dry.Count > wet.Count && StreetWater.Puddle(wet[0]) == StreetWater.Puddle(wet[0] + Vector3.Up * 30),
            "Маска луж детерминирована, разрежена и привязана к горизонтальным координатам");
        Check(StreetWater.PuddleDepth(wet[0], 0) == 0 && StreetWater.PuddleDepth(wet[0], .15f) == 0 &&
            StreetWater.PuddleDepth(dry[0], 1) == 0 && StreetWater.PuddleDepth(wet[0], .4f) > 0,
            "Лужи появляются с дождём и действуют только внутри своей границы");

        var velocity = new Vector3(12, -4, 4);
        var shallow = StreetWater.Drag(velocity, .2f);
        var deep = StreetWater.Drag(velocity, 1.3f);
        Check(StreetWater.InWater(2, 5, false) == 0 && StreetWater.InWater(2, 1, true) == 0 &&
            Mathf.IsEqualApprox(StreetWater.InWater(2, 1.8f, false), .2f) && StreetWater.InWater(null, 0, false) == 0,
            "Колесо над водой, под укрытием и в незагруженном квартале не погружается");
        Check(StreetWater.Drag(velocity, 0) == Vector3.Zero && StreetWater.Drag(Vector3.Zero, 1) == Vector3.Zero &&
            shallow.Dot(velocity) < 0 && deep.Length() > shallow.Length() && deep.Y == 0 &&
            StreetWater.Grip(1.3f) < StreetWater.Grip(.2f) && StreetWater.Grip(0) == 1,
            "Глубина усиливает горизонтальное сопротивление и снижает сцепление");
        Check(StreetWater.DeepFor(.4f, 1.3f, .1f) > .49f && StreetWater.DeepFor(.6f, .65f, .1f) == 0 &&
            StreetWater.DeepFor(0, .35f, .1f) == 0,
            "Задержка возврата на дорогу накапливается в глубокой воде и сбрасывается на мелководье");
        GetTree().Quit(failures == 0 ? 0 : 1);
    }

    private void CheckJoinedWater()
    {
        var left = new MapArea("left", 2, new() { ["water"] = "river" },
            [new(-30, 0, 0), new(0, 0, 0), new(0, 0, 30), new(-30, 0, 30)], []);
        var right = new MapArea("right", 3, new() { ["water"] = "river" },
            [new(0, 0, 0), new(30, 0, 0), new(30, 0, 30), new(0, 0, 30)], []);
        MapArea[] waters = [left, right];
        var west = new StreamShoreTerrain(new Rect2(-20, -5, 20, 20), 5, waters);
        var east = new StreamShoreTerrain(new Rect2(0, -5, 20, 20), 5, waters);
        foreach (var area in waters)
        {
            west.Add(area, _ => 1, []);
            east.Add(area, _ => 1, []);
        }

        var leftDepth = west.BedHeight(new(-1, 0, 12), 4, 1);
        var rightDepth = east.BedHeight(new(1, 0, 12), 4, 1);
        var leftBank = west.BedHeight(new(-1, 0, 2), 4, 1);
        var rightBank = east.BedHeight(new(1, 0, 2), 4, 1);

        Check(leftDepth < -1.4f && rightDepth < -1.4f, "Стык двух водных контуров остаётся глубоким по обе стороны");
        Check(Mathf.IsEqualApprox(leftBank, rightBank) && leftBank is > 0 and < .2f,
            "Настоящий берег сохраняет мелководье через стык водных контуров");

        var overlap = new MapArea("overlap", 4, new() { ["water"] = "river" },
            [new(-3, 0, 0), new(30, 0, 0), new(30, 0, 30), new(-3, 0, 30)], []);
        var seam = new StreamShoreTerrain(new Rect2(-10, 0, 20, 20), 5, [left, overlap]);
        seam.Add(left, _ => 1, []);
        seam.Add(overlap, _ => 1, []);
        Check(seam.BedHeight(new(-1, 0, 12), 4, 1) < -1.4f && seam.BedHeight(new(-2, 0, 12), 4, 1) < -1.4f,
            "При перекрытии водных контуров внутренние границы остаются глубокими");
    }

    private void Check(bool state, string description)
    {
        if (!state) failures++;
        GD.Print((state ? "PASS: " : "FAIL: ") + description);
    }
}
