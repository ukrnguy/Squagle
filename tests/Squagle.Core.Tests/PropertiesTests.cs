using System.Numerics;
using Squagle.Ink;
using Squagle.Objects;
using Squagle.Pages;
using Squagle.Precision;
using Squagle.Storage;
using Xunit;

namespace Squagle.Tests;

public class PropertiesTests
{
    private const float Mm = PageGeometry.DipsPerMm;

    [Fact]
    public void Pressure_map_keeps_nominal_and_limits_variation()
    {
        var pen = new PenPreset("p", 0xFFFFFFFF, 2.4f);
        Assert.Equal(0.5f, pen.MapPressure(0.5f), 3);
        float hi = Stroke.WidthFor(pen.Width, false, pen.MapPressure(1f)) / pen.Width;
        float lo = Stroke.WidthFor(pen.Width, false, pen.MapPressure(0f)) / pen.Width;
        Assert.InRange(hi, 1.12f, 1.18f);
        Assert.InRange(lo, 0.82f, 0.88f);
        var full = pen with { Pressure = 1 };
        Assert.Equal(0.9f, full.MapPressure(0.9f), 3);
    }

    [Fact]
    public void Palette_has_twelve_colours_and_eight_favorites()
    {
        Assert.Equal(12, Palette.Quick.Count);
        Assert.Equal(12, Palette.Quick.Select(q => q.Color).Distinct().Count());
        var fav = Palette.Normalize([new PenPreset("", 0x00123456, 100f, 3f)]);
        Assert.Equal(8, fav.Count);
        Assert.Equal(0xFF123456u, fav[0].Color);
        Assert.Equal(3f * PenPreset.DipsPerMm, fav[0].Width);
        Assert.Equal(1f, fav[0].Pressure);
        Assert.Equal("White 0.5 mm", fav[0].Name);
        Assert.Equal(Palette.DefaultFavorites()[1], fav[1]);
        Assert.Equal(0xFFFF7A1Au, Palette.ParseHex("#ff7a1a"));
        Assert.Equal(0xFFFFAA00u, Palette.ParseHex("fa0"));
        Assert.Null(Palette.ParseHex("xyz123"));
    }

    [Fact]
    public void Settings_keep_favorites_and_shape_lists()
    {
        var path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"sq-settings-{Guid.NewGuid():N}.json");
        try
        {
            var favs = Palette.DefaultFavorites().ToList();
            favs[2] = new PenPreset("Mine", 0xFF00FF00, 3f, 0.4f);
            new AppSettings { Favorites = favs, RecentShapes = ["shape.circle"], FavoriteShapes = ["symbol.pin"] }.Save(path);
            var back = AppSettings.Load(path);
            Assert.Equal(favs[2], back.Pens[2]);
            Assert.Equal(["shape.circle"], back.RecentShapes);
            Assert.Equal(["symbol.pin"], back.FavoriteShapes);
            Assert.Equal(8, new AppSettings().Pens.Count);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Line_length_and_angle_set_exactly()
    {
        var line = new ShapeFit(ShapeKind.Line, [new(10, 10), new(40, 10)]);
        var props = ShapeProperties.Of(line);
        Assert.Equal(["length", "angle"], props.Select(p => p.Key));
        var l = ShapeProperties.Set(line, "length", 12 * Mm);
        Assert.Equal(12 * Mm, ShapeProperties.Value(l, "length"), 2);
        Assert.Equal(new Vector2(10, 10), l.Vertices[0]);
        var a = ShapeProperties.Set(l, "angle", 90);
        Assert.Equal(90, ShapeProperties.Value(a, "angle"), 1);
        Assert.True(a.Vertices[1].Y < a.Vertices[0].Y); // up the page
        Assert.Equal("L 12.0 mm · 90°", ShapeProperties.Chip(a));
    }

    [Fact]
    public void Circle_rectangle_ellipse_arc_set_exactly()
    {
        var c = ShapeProperties.Set(new ShapeFit(ShapeKind.Circle, [], new(0, 0), 10, 10), "radius", 12 * Mm);
        Assert.Equal("r 12.0 mm", ShapeProperties.Chip(c));
        Assert.Equal(24 * Mm, ShapeProperties.Value(c, "diameter"), 2);

        var rect = new ShapeFit(ShapeKind.Rectangle, [new(0, 0), new(30, 0), new(30, 20), new(0, 20)]);
        var r = ShapeProperties.Set(ShapeProperties.Set(rect, "width", 40 * Mm), "height", 20 * Mm);
        Assert.Equal("40.0 × 20.0 mm", ShapeProperties.Chip(r));
        var turned = ShapeProperties.Set(r, "angle", 30);
        Assert.Equal(30, ShapeProperties.Value(turned, "angle"), 1);
        Assert.Equal(40 * Mm, ShapeProperties.Value(turned, "width"), 2);
        Assert.Equal(20 * Mm, ShapeProperties.Value(turned, "height"), 2);
        // Still a rectangle: the corners stay square.
        var v = turned.Vertices;
        Assert.Equal(0, Vector2.Dot(v[1] - v[0], v[3] - v[0]), 1);

        var e = ShapeProperties.Set(new ShapeFit(ShapeKind.Ellipse, [], default, 10, 5), "height", 6 * Mm);
        Assert.Equal(3 * Mm, e.RadiusY, 2);
        var arc = ShapeProperties.Set(new ShapeFit(ShapeKind.Arc, [], default, 10, 10, 0, 0, -1f), "sweep", 90);
        Assert.Equal(-MathF.PI / 2, arc.Sweep, 3);
    }

    [Fact]
    public void Locks_survive_a_handle_drag()
    {
        var line = new ShapeFit(ShapeKind.Line, [new(0, 0), new(50, 0)]);
        var dragged = ShapeTools.MoveHandle(line, 1, new Vector2(80, 30));
        var kept = ShapeProperties.Enforce(dragged, line, ["length"]);
        Assert.Equal(50, ShapeProperties.Value(kept, "length"), 2);
        Assert.Equal(new Vector2(0, 0), kept.Vertices[0]);
        // Dragging the first end swings the line about the second.
        var first = ShapeTools.MoveHandle(line, 0, new Vector2(-20, 20));
        var kept0 = ShapeProperties.Enforce(first, line, ["length"]);
        Assert.Equal(new Vector2(50, 0), kept0.Vertices[1]);
        Assert.Equal(50, ShapeProperties.Value(kept0, "length"), 2);

        var circle = new ShapeFit(ShapeKind.Circle, [], new(0, 0), 12, 12);
        var grown = circle with { RadiusX = 30, RadiusY = 30 };
        Assert.Equal(12, ShapeProperties.Enforce(grown, circle, ["radius"]).RadiusX);
        Assert.Same(grown, ShapeProperties.Enforce(grown, circle, []));
    }

    [Theory]
    [InlineData("12", 12)]
    [InlineData("12 mm", 12)]
    [InlineData("1.2cm", 12)]
    [InlineData("0.5 in", 12.7)]
    [InlineData("2 sq", 10)]
    [InlineData("3,5 mm", 3.5)]
    public void Lengths_parse_in_mm(string text, float mm) =>
        Assert.Equal(mm, ShapeProperties.ParseLength(text)!.Value / Mm, 2);

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("-3 mm")]
    [InlineData("0")]
    [InlineData("5 furlongs")]
    public void Bad_lengths_are_rejected(string text) => Assert.Null(ShapeProperties.ParseLength(text));

    [Fact]
    public void Angles_parse()
    {
        Assert.Equal(30, ShapeProperties.ParseAngle("30"));
        Assert.Equal(30, ShapeProperties.ParseAngle("30°"));
        Assert.Equal(45, ShapeProperties.ParseAngle("45 deg"));
        Assert.Equal(180, ShapeProperties.ParseAngle("3.14159265 rad")!.Value, 2);
        Assert.Null(ShapeProperties.ParseAngle("north"));
    }

    [Fact]
    public void Shape_menu_lists_real_items_and_places_shapes()
    {
        Assert.Equal("Statics", ShapeMenu.Categories[0].Title);
        Assert.Equal("Physics", ShapeMenu.Categories[1].Title);
        Assert.Equal("Calculus and graphs", ShapeMenu.Categories[2].Title);
        foreach (var id in ShapeMenu.Categories.SelectMany(c => c.Items))
            Assert.NotNull(Registry.Find(id));
        foreach (var kind in Registry.All.Where(k => k.Shape is not null))
        {
            var g = ShapeMenu.Geometry(kind, new Vector2(100, 100), 40);
            Assert.NotNull(g);
            Assert.Equal(kind.Shape, g!.Kind);
            Assert.NotEmpty(ShapeGeometry.Figures(g));
        }
        Assert.Null(ShapeMenu.Geometry(Registry.Find("symbol.pin")!, default, 40));
        var boxed = ShapeMenu.Geometry(Registry.Find("shape.ellipse")!, default, 40, new RectF(0, 0, 60, 30))!;
        Assert.Equal(new Vector2(30, 15), boxed.Center);
        Assert.Equal(30, boxed.RadiusX);
    }

    [Fact]
    public void Recents_and_favorites()
    {
        var r = ShapeMenu.Push(null, "shape.circle");
        r = ShapeMenu.Push(r, "symbol.pin");
        r = ShapeMenu.Push(r, "shape.circle");
        r = ShapeMenu.Push(r, "nope");
        Assert.Equal(["shape.circle", "symbol.pin"], r);
        for (int i = 0; i < 20; i++) r = ShapeMenu.Push(r, Registry.All[i].Id);
        Assert.Equal(ShapeMenu.RecentCount, r.Count);
        var f = ShapeMenu.Toggle(null, "shape.line");
        Assert.Equal(["shape.line"], f);
        Assert.Empty(ShapeMenu.Toggle(f, "shape.line"));
    }

    [Fact]
    public void Every_menu_item_has_an_icon_inside_its_box()
    {
        foreach (var kind in Registry.All)
        {
            var icon = IconPaths.For(kind);
            Assert.NotEmpty(icon);
            foreach (var p in icon)
            {
                Assert.StartsWith("M", p.Data);
                var numbers = System.Text.RegularExpressions.Regex.Matches(p.Data, @"-?\d+(\.\d+)?")
                    .Select(m => float.Parse(m.Value, System.Globalization.CultureInfo.InvariantCulture));
                Assert.All(numbers, n => Assert.InRange(n, -0.5f, 28.5f));
            }
        }
    }
}
