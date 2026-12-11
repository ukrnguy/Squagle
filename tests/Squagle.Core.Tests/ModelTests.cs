using System.Numerics;
using Squagle.Ink;
using Squagle.Pages;
using Squagle.Storage;

namespace Squagle.Tests;

public class ModelTests
{
    internal static Stroke Line(float x, float y, int points = 10, uint color = 0xFFEDEBE6)
    {
        var s = new Stroke(color, 2.4f, false);
        for (int i = 0; i < points; i++) s.Add(new InkPoint(x + i * 3, y + i, 0.5f, 10, -5, (ushort)(i * 4)));
        return s;
    }

    [Fact]
    public void Codec_round_trips_every_field()
    {
        var s = Line(10.25f, -3.5f);
        var back = StrokeCodec.Decode(StrokeCodec.Encode(s.Points));
        Assert.Equal(s.Points.Count, back.Count);
        for (int i = 0; i < back.Count; i++)
        {
            Assert.Equal(s.Points[i].X, back[i].X);
            Assert.Equal(s.Points[i].Y, back[i].Y);
            Assert.Equal(s.Points[i].Pressure, back[i].Pressure, 3);
            Assert.Equal(s.Points[i].TiltX, back[i].TiltX);
            Assert.Equal(s.Points[i].TiltY, back[i].TiltY);
            Assert.Equal(s.Points[i].TimeMs, back[i].TimeMs);
        }
        Assert.Equal(StrokeCodec.HeaderSize + 10 * 14, StrokeCodec.Encode(s.Points).Length);
    }

    [Fact]
    public void Codec_rejects_truncated_data()
    {
        var bytes = StrokeCodec.Encode(Line(0, 0).Points);
        Assert.Throws<InvalidDataException>(() => StrokeCodec.Decode(bytes.AsSpan(0, bytes.Length - 3)));
    }

    [Fact]
    public void Undoing_an_erase_restores_stacking_order()
    {
        var doc = new InkDocument();
        var a = Line(0, 0); var b = Line(0, 10); var c = Line(0, 20);
        foreach (var s in new[] { a, b, c }) { doc.Add(s); doc.Commit(new AddOp(new[] { s })); }

        doc.Remove(new[] { b, a });
        doc.Commit(new EraseOp(new[] { b, a }));
        Assert.Equal(new[] { c }, doc.Strokes);

        doc.Undo();
        Assert.Equal(new[] { a, b, c }, doc.Strokes);
        doc.Redo();
        Assert.Equal(new[] { c }, doc.Strokes);
    }

    [Fact]
    public void New_action_discards_redo_and_reports_it()
    {
        var doc = new InkDocument();
        HistoryChange? last = null;
        doc.HistoryChanged += h => last = h;
        var a = Line(0, 0);
        doc.Add(a); doc.Commit(new AddOp(new[] { a }));
        doc.Undo();
        var b = Line(5, 5);
        doc.Add(b); doc.Commit(new AddOp(new[] { b }));
        Assert.NotNull(last);
        Assert.Single(last!.Discarded);
        Assert.False(doc.CanRedo);
    }

    [Fact]
    public void Added_stroke_on_top_is_reported_as_appended()
    {
        var doc = new InkDocument();
        StrokeChange? last = null;
        doc.Changed += c => last = c;
        var a = Line(0, 0); var b = Line(0, 10);
        doc.Add(a); doc.Add(b);
        Assert.True(last!.AppendedOnTop);
        doc.Remove(a);
        doc.Add(a);
        Assert.False(last!.AppendedOnTop);
        Assert.Equal(new[] { a, b }, doc.Strokes);
    }

    [Fact]
    public void Moving_reports_old_and_new_area()
    {
        var doc = new InkDocument();
        var a = Line(0, 0);
        doc.Add(a);
        StrokeChange? last = null;
        doc.Changed += c => last = c;
        doc.Translate(new[] { a }, 100, 0);
        Assert.True(last!.Dirty.Contains(new Vector2(1, 1)));
        Assert.True(last.Dirty.Contains(new Vector2(101, 1)));
    }

    [Fact]
    public void Zoom_and_rotate_keep_the_point_under_the_fingers()
    {
        var v = new ViewState(40, 60, 1.25f, 0.3f);
        var screen = new Vector2(500, 300);
        var world = v.ToWorld(screen);
        var zoomed = v.ZoomAround(screen, 1.7f);
        Assert.True(Vector2.Distance(zoomed.ToScreen(world), screen) < 0.01f);
        var rotated = v.RotateAround(screen, 0.4f);
        Assert.True(Vector2.Distance(rotated.ToScreen(world), screen) < 0.01f);
    }

    [Theory]
    [InlineData(0.05f, 0f)]
    [InlineData(1.62f, MathF.PI / 2)]
    [InlineData(0.3f, 0.3f)]
    public void Rotation_snaps_to_straight_when_close(float input, float expected)
    {
        Assert.Equal(expected, ViewState.SnapRotation(input, 6 * MathF.PI / 180), 4);
    }

    [Fact]
    public void Page_stack_always_has_an_empty_sheet_after_the_ink()
    {
        Assert.Equal(2, PageGeometry.PageCount(PaperSize.Letter, float.NegativeInfinity));
        Assert.Equal(2, PageGeometry.PageCount(PaperSize.Letter, 500));
        var second = PageGeometry.PageRect(PaperSize.Letter, 1);
        Assert.Equal(3, PageGeometry.PageCount(PaperSize.Letter, second.Y + 10));
        Assert.Equal(816, PageGeometry.SizeOf(PaperSize.Letter).Width);
    }
}
