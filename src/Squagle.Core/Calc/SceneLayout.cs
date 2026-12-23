using System.Numerics;
using Squagle.Ink;
using Squagle.Pages;

namespace Squagle.Calc;

/// <summary>
/// Where the parts of a scene go, in the block's own coordinates: a picture, and under it a ruled table with the
/// given numbers on the left and the answers on the right. Every edge is on the 5 mm grid.
/// </summary>
public static class SceneLayout
{
    private const float G = PageGeometry.GridSpacing;
    public const float Width = 20 * G, PictureHeight = 9 * G, Row = G, Middle = 10 * G;
    /// <summary>The beam: its ends, its height, and how far it may bend in the picture.</summary>
    public const float BeamLeft = 3 * G, BeamRight = 17 * G, BeamY = 4.5f * G, MaxBend = 2 * G;
    /// <summary>The spring: where it hangs, its length without a load, and how far it may stretch in the picture.</summary>
    public const float SpringX = 5 * G, SpringTop = G, SpringRest = 3 * G, MaxStretch = 2 * G, MassSize = 2 * G;
    public const float Arrow = 2.5f * G;

    public static float HeightFor(int rows) => PictureHeight + rows * Row;

    /// <summary>The largest bend as a part of the beam's length, for <see cref="Scenes.Exaggeration"/>.</summary>
    public static double Limit(SceneKind kind) => kind == SceneKind.Spring ? MaxStretch / SpringRest : MaxBend / (BeamRight - BeamLeft);

    /// <summary>Points of the bent beam as drawn.</summary>
    public static Vector2[] BeamLine(SceneResult s, double factor)
    {
        float span = BeamRight - BeamLeft;
        return s.Bend.Select((b, i) => new Vector2(BeamLeft + span * i / (s.Bend.Count - 1), BeamY + Drop(s, b, factor, span, MaxBend))).ToArray();
    }

    public static float Stretch(SceneResult s, double factor) => Drop(s, s.Bend[0], factor, SpringRest, MaxStretch);

    private static float Drop(SceneResult s, double bend, double factor, float drawnLength, float most)
    {
        double d = bend / s.Length * factor * drawnLength;
        return double.IsFinite(d) ? (float)Math.Clamp(d, -most, most) : 0;
    }

    /// <summary>Where the load touches the bent beam.</summary>
    public static Vector2 LoadPoint(SceneResult s, IReadOnlyList<Vector2> beam)
    {
        float at = (float)Math.Clamp(s.LoadAt, 0, 1) * (beam.Count - 1);
        int i = Math.Min((int)at, beam.Count - 2);
        return Vector2.Lerp(beam[i], beam[i + 1], at - i);
    }

    /// <summary>The part of the picture that stands for the load: the arrow, or the hanging mass.</summary>
    public static RectF LoadBox(SceneResult s, double factor)
    {
        if (s.Kind == SceneKind.Spring)
            return new RectF(SpringX - MassSize / 2, SpringTop + SpringRest + Stretch(s, factor), MassSize, MassSize);
        var tip = LoadPoint(s, BeamLine(s, factor));
        return new RectF(tip.X - 0.4f * G, s.LoadUp ? tip.Y : tip.Y - Arrow, 0.8f * G, Arrow);
    }
}
