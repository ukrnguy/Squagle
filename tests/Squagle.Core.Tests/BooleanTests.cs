using System.Numerics;
using Squagle.Ink;
using Squagle.Objects;
using Squagle.Precision;
using Squagle.Storage;
using Xunit;

namespace Squagle.Tests;

public class BooleanTests
{
    private static ShapeFit Rect(float x, float y, float w, float h) =>
        new(ShapeKind.Rectangle, [new(x, y), new(x + w, y), new(x + w, y + h), new(x, y + h)]);

    [Fact]
    public void Union_of_overlapping_squares_has_the_combined_area()
    {
        var r = Booleans.Merge([Rect(0, 0, 10, 10), Rect(5, 0, 10, 10)], MergeOp.Union);
        Assert.Single(r);
        Assert.Equal(150, Booleans.Section(r[0]).Area, 1);
    }

    [Fact]
    public void Subtract_a_circle_leaves_a_hole_and_the_right_area()
    {
        var circle = new ShapeFit(ShapeKind.Circle, [], new Vector2(10, 10), 4, 4);
        var r = Booleans.Merge([Rect(0, 0, 20, 20), circle], MergeOp.Subtract);
        Assert.Single(r);
        Assert.NotNull(r[0].Holes);
        Assert.Equal(400 - Math.PI * 16, Booleans.Section(r[0]).Area, 0);
        var c = Booleans.Section(r[0]).Centroid;
        Assert.Equal(10, c.X, 1);
        Assert.Equal(2, ShapeGeometry.Figures(r[0]).Count);
    }

    [Fact]
    public void Intersect_and_disjoint_union()
    {
        var i = Booleans.Merge([Rect(0, 0, 10, 10), Rect(5, 5, 10, 10)], MergeOp.Intersect);
        Assert.Equal(25, Booleans.Section(i[0]).Area, 1);
        var u = Booleans.Merge([Rect(0, 0, 10, 10), Rect(50, 0, 10, 10)], MergeOp.Union);
        Assert.Equal(2, u.Count);
    }

    [Fact]
    public void Holes_survive_save_and_move()
    {
        var circle = new ShapeFit(ShapeKind.Circle, [], new Vector2(10, 10), 4, 4);
        var region = Booleans.Merge([Rect(0, 0, 20, 20), circle], MergeOp.Subtract)[0];
        var o = SmartObject.For(region) with { Kind = SmartObject.MergedKind };
        var back = SmartCodec.Decode(SmartCodec.Encode(o))!;
        Assert.Equal(region.Holes![0].Count, back.Geometry.Holes![0].Count);
        var moved = back.Transformed(Matrix3x2.CreateTranslation(100, 0));
        Assert.Equal(SmartObject.MergedKind, moved.Kind);
        Assert.Equal(110, Booleans.Section(moved.Geometry).Centroid.X, 1);
    }

    [Fact]
    public void Mirror_across_a_vertical_line()
    {
        var m = Booleans.MirrorAcross(new Vector2(5, 0), new Vector2(5, 10));
        var p = Vector2.Transform(new Vector2(2, 3), m);
        Assert.Equal(8, p.X, 4);
        Assert.Equal(3, p.Y, 4);
        var d = Booleans.MirrorAcross(Vector2.Zero, new Vector2(1, 1));
        var q = Vector2.Transform(new Vector2(1, 0), d);
        Assert.Equal(0, q.X, 4);
        Assert.Equal(1, q.Y, 4);
    }

    [Fact]
    public void Group_id_is_kept_by_copies_and_moves()
    {
        var s = new Stroke(0xFF000000, 2, false);
        s.Add(new InkPoint(0, 0, 0.5f));
        s.Add(new InkPoint(5, 5, 0.5f));
        var g = Guid.NewGuid();
        var grouped = s.WithGroup(g);
        Assert.Equal(g, grouped.GroupId);
        Assert.Equal(g, grouped.TransformedCopy(Matrix3x2.CreateTranslation(1, 1)).GroupId);
        Assert.Null(grouped.WithGroup(null).GroupId);
    }

    [Fact]
    public void Group_id_is_saved_with_the_page()
    {
        string file = Path.Combine(Path.GetTempPath(), $"squagle-group-{Guid.NewGuid():N}.squagle");
        var g = Guid.NewGuid();
        try
        {
            using (var store = NotebookStore.Open(file))
            {
                var page = store.OpenLastPage();
                var doc = new InkDocument();
                store.Attach(page.Id, doc);
                var s = new Stroke(0xFF000000, 2, false) { GroupId = g };
                s.Add(new InkPoint(0, 0, 0.5f));
                s.Add(new InkPoint(5, 5, 0.5f));
                doc.Add(s);
                doc.Commit(new AddOp(new[] { s }));
                store.Flush();
            }
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            using (var store = NotebookStore.Open(file))
            {
                var page = store.OpenLastPage();
                var doc = new InkDocument();
                store.Attach(page.Id, doc);
                Assert.Equal(g, Assert.Single(doc.Strokes).GroupId);
            }
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            try { File.Delete(file); } catch (IOException) { }
        }
    }
}
