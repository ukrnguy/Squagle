using System.Numerics;
using CSharpMath.Rendering.FrontEnd;
using DColor = System.Drawing.Color;
using MathPath = CSharpMath.Rendering.FrontEnd.Path;

namespace Squagle.Formulas;

public enum MathSegmentKind : byte { MoveTo, LineTo, QuadTo, CubicTo, Close }

/// <summary>One step of a glyph outline. Unused control points are zero.</summary>
public readonly record struct MathSegment(MathSegmentKind Kind, Vector2 P, Vector2 C1 = default, Vector2 C2 = default);

/// <summary>A filled outline (glyphs) or a line (fraction bars, radicals). Colour null = the block's colour.</summary>
public sealed record MathShape(IReadOnlyList<MathSegment> Path, Vector2 LineFrom, Vector2 LineTo, float LineWidth, uint? Color)
{
    public bool IsLine => Path.Count == 0;
}

/// <summary>A laid-out formula: outlines in its own coordinates, top left at (0, 0), y down.</summary>
public sealed record MathFigure(IReadOnlyList<MathShape> Shapes, float Width, float Height, string? Error)
{
    public bool Ok => Error is null;
}

/// <summary>
/// Lays out LaTeX with CSharpMath (bundled Latin Modern Math font) and records the result as outlines, so
/// the app only replays them with Win2D. Runs on any OS, which lets the formula test run in CI.
/// Not thread-safe: call from one thread.
/// </summary>
public static partial class MathLayout
{
    /// <summary>Space around the ink of the formula, in DIPs.</summary>
    public const float Padding = 4f;

    private static readonly Painter SharedPainter = new();

    public static MathFigure Layout(string latex, float fontSize)
    {
        // CSharpMath keeps shared tables that two threads must not fill at once.
        lock (OneAtATime) return LayOut(latex, fontSize);
    }

    private static readonly Lock OneAtATime = new();

    private static MathFigure LayOut(string latex, float fontSize)
    {
        if (string.IsNullOrWhiteSpace(latex)) return new MathFigure(Array.Empty<MathShape>(), 0, 0, "Empty formula");
        var painter = SharedPainter;
        painter.FontSize = fontSize;
        painter.DisplayErrorInline = false;
        painter.TextColor = DColor.Black;
        painter.LaTeX = latex;
        if (!string.IsNullOrEmpty(painter.ErrorMessage))
            return new MathFigure(Array.Empty<MathShape>(), 0, 0, CleanError(painter.ErrorMessage));

        var rec = new Recorder();
        try
        {
            painter.Draw(rec, new System.Drawing.PointF(0, 0));
        }
        catch (Exception ex)
        {
            return new MathFigure(Array.Empty<MathShape>(), 0, 0, ex.Message);
        }
        if (rec.Shapes.Count == 0) return new MathFigure(Array.Empty<MathShape>(), 0, 0, "Nothing to draw");

        // Normalise: top left of the ink at (Padding, Padding).
        float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
        void Grow(Vector2 p, float r = 0)
        {
            minX = MathF.Min(minX, p.X - r); minY = MathF.Min(minY, p.Y - r);
            maxX = MathF.Max(maxX, p.X + r); maxY = MathF.Max(maxY, p.Y + r);
        }
        foreach (var s in rec.Shapes)
        {
            if (s.IsLine) { Grow(s.LineFrom, s.LineWidth / 2); Grow(s.LineTo, s.LineWidth / 2); continue; }
            foreach (var seg in s.Path)
            {
                if (seg.Kind == MathSegmentKind.Close) continue;
                Grow(seg.P);
                if (seg.Kind is MathSegmentKind.QuadTo or MathSegmentKind.CubicTo) Grow(seg.C1);
                if (seg.Kind == MathSegmentKind.CubicTo) Grow(seg.C2);
            }
        }
        var shift = new Vector2(Padding - minX, Padding - minY);
        var shapes = rec.Shapes.Select(s => s with
        {
            Path = s.Path.Select(g => g with { P = g.P + shift, C1 = g.C1 + shift, C2 = g.C2 + shift }).ToList(),
            LineFrom = s.LineFrom + shift,
            LineTo = s.LineTo + shift,
        }).ToList();
        return new MathFigure(shapes, maxX - minX + 2 * Padding, maxY - minY + 2 * Padding, null);
    }

    private static string CleanError(string message)
    {
        // CSharpMath appends the source and a caret line; keep the first line for the status text.
        var first = message.Split('\n')[0].Trim();
        return first.StartsWith("Error: ", StringComparison.Ordinal) ? first[7..] : first;
    }

    private static uint? ToArgb(DColor? c) =>
        c is { } v && !(v.R == 0 && v.G == 0 && v.B == 0 && v.A == 255) ? (uint)v.ToArgb() : null;

    private sealed class Painter : MathPainter<Recorder, DColor>
    {
        public override DColor UnwrapColor(DColor c) => c;
        public override DColor WrapColor(DColor c) => c;
        public override ICanvas WrapCanvas(Recorder c) => c;
    }

    private sealed class Recorder : ICanvas
    {
        private Matrix3x2 _m = Matrix3x2.Identity;
        private readonly Stack<Matrix3x2> _saved = new();
        public readonly List<MathShape> Shapes = new();

        public float Width => 100000;
        public float Height => 100000;
        public DColor DefaultColor { get; set; } = DColor.Black;
        public DColor? CurrentColor { get; set; }
        public PaintStyle CurrentStyle { get; set; }

        public Vector2 T(float x, float y) => Vector2.Transform(new Vector2(x, y), _m);
        private float ScaleOf => MathF.Sqrt(MathF.Abs(_m.GetDeterminant()));

        public MathPath StartNewPath() => new RecPath(this);

        public void DrawLine(float x1, float y1, float x2, float y2, float lineThickness) =>
            Shapes.Add(new MathShape(Array.Empty<MathSegment>(), T(x1, y1), T(x2, y2), lineThickness * ScaleOf, ToArgb(CurrentColor)));

        public void StrokeRect(float left, float top, float width, float height) { }

        public void FillRect(float left, float top, float width, float height)
        {
            // CSharpMath fills the background with the (transparent) highlight colour; only keep visible fills.
            if (CurrentColor is not { A: > 0 } c) return;
            var p = new List<MathSegment>
            {
                new(MathSegmentKind.MoveTo, T(left, top)),
                new(MathSegmentKind.LineTo, T(left + width, top)),
                new(MathSegmentKind.LineTo, T(left + width, top + height)),
                new(MathSegmentKind.LineTo, T(left, top + height)),
                new(MathSegmentKind.Close, default),
            };
            Shapes.Add(new MathShape(p, default, default, 0, ToArgb(c)));
        }

        public void Save() => _saved.Push(_m);
        public void Restore() => _m = _saved.Count > 0 ? _saved.Pop() : Matrix3x2.Identity;
        public void Translate(float dx, float dy) => _m = Matrix3x2.CreateTranslation(dx, dy) * _m;
        public void Scale(float sx, float sy) => _m = Matrix3x2.CreateScale(sx, sy) * _m;

        private sealed class RecPath(Recorder owner) : MathPath
        {
            private readonly List<MathSegment> _segs = new();
            private bool _open;

            public override DColor? Foreground { get; set; }

            public override void MoveTo(float x0, float y0)
            {
                if (_open) _segs.Add(new(MathSegmentKind.Close, default));
                _segs.Add(new(MathSegmentKind.MoveTo, owner.T(x0, y0)));
                _open = true;
            }

            public override void LineTo(float x1, float y1) { if (_open) _segs.Add(new(MathSegmentKind.LineTo, owner.T(x1, y1))); }

            public override void Curve3(float x1, float y1, float x2, float y2)
            {
                if (_open) _segs.Add(new(MathSegmentKind.QuadTo, owner.T(x2, y2), owner.T(x1, y1)));
            }

            public override void Curve4(float x1, float y1, float x2, float y2, float x3, float y3)
            {
                if (_open) _segs.Add(new(MathSegmentKind.CubicTo, owner.T(x3, y3), owner.T(x1, y1), owner.T(x2, y2)));
            }

            public override void CloseContour()
            {
                if (!_open) return;
                _segs.Add(new(MathSegmentKind.Close, default));
                _open = false;
            }

            public override void Dispose()
            {
                if (_open) CloseContour();
                if (_segs.Count > 0)
                    owner.Shapes.Add(new MathShape(_segs, default, default, 0, ToArgb(Foreground ?? owner.CurrentColor)));
            }
        }
    }
}
