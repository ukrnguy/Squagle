using System.Numerics;

namespace Squagle.Ink;

/// <summary>Why a touch was ignored. The test report counts each.</summary>
public enum PalmReason { PenInRange, AfterPen, PalmSize, HandZone }

/// <summary>
/// Palm rejection rules (v0.17 part C), kept free of UI so they can be tested: a grace period after the pen leaves
/// range, a zone below and right of the last pen stroke where a right hand rests, and a palm size learned from this
/// hand instead of a fixed 70 px.
/// </summary>
public static class PalmGuard
{
    public const float DefaultPalmSize = 70;
    public const int DefaultGraceMs = 500;

    /// <summary>How long after the last pen stroke the hand zone stays guarded.</summary>
    public const double ZoneMs = 3000;

    /// <summary>
    /// A touch that starts below and right of where the pen last wrote (a right hand's palm and little finger),
    /// within a few seconds of writing. A little slack up and left covers the heel of the hand next to the tip.
    /// </summary>
    public static bool InHandZone(Vector2 touch, Vector2 lastPen, double msSincePen, float slack = 40, float reach = 520)
    {
        if (msSincePen > ZoneMs) return false;
        var d = touch - lastPen;
        return d.X >= -slack && d.Y >= -slack && d.Length() <= reach;
    }

    /// <summary>Is a contact this large a palm, for the learned (or default) size?</summary>
    public static bool IsPalm(float width, float height, float palmSize) =>
        MathF.Max(width, height) > (palmSize > 0 ? palmSize : DefaultPalmSize);

    /// <summary>
    /// Learns the palm size from calibration: contacts recorded while the hand rested on the screen writing (palm)
    /// and finger taps. The line sits between the largest finger and the smaller palm contacts. Null when there
    /// aren't enough palm contacts to tell.
    /// </summary>
    public static float? LearnPalmSize(IReadOnlyList<float> palmSizes, IReadOnlyList<float> fingerSizes)
    {
        if (palmSizes.Count < 3) return null;
        var palms = palmSizes.OrderBy(x => x).ToList();
        float palmLow = palms[(int)(palms.Count * 0.2)];
        float finger = fingerSizes.Count > 0 ? fingerSizes.Max() : 0;
        float size;
        if (finger > 0)
        {
            if (palmLow <= finger * 1.15f) return null; // palms and fingers overlap: keep what we had
            size = (palmLow + finger) / 2;
        }
        else size = palmLow * 0.7f;
        return Math.Clamp(size, 25, 140);
    }
}
