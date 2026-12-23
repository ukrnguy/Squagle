using System.Numerics;
using Squagle.Ink;

namespace Squagle.Calc;

/// <summary>
/// Where the scale and the Keep and Put back cells go when a number is held (screens board, frame 1), in page
/// coordinates: every edge on the sheet's grid, the scale under the number, the cells to its right.
/// </summary>
public sealed record NumberPanel(RectF Frame, RectF Ruler, RectF Keep, RectF PutBack, float Unit)
{
    /// <param name="number">The held number.</param>
    /// <param name="block">The block it is in; the panel is at least as wide.</param>
    /// <param name="top">The panel opens at the first grid line below this.</param>
    /// <param name="grid">Grid spacing, and <paramref name="origin"/> any grid crossing.</param>
    /// <param name="scale">Zoom: far out, cells take more squares so a pen can still hit them.</param>
    public static NumberPanel Layout(RectF number, RectF block, float top, float grid, Vector2 origin, float scale)
    {
        float u = grid * MathF.Max(1, MathF.Ceiling(36 / (2 * grid * MathF.Max(scale, 0.01f)) - 0.001f));
        float Down(float v, float o) => o + MathF.Floor((v - o) / grid + 0.001f) * grid;
        float Up(float v, float o) => o + MathF.Ceiling((v - o) / grid - 0.001f) * grid;

        float cx = number.Center.X;
        float left = Down(MathF.Min(block.X, cx - 3.5f * u), origin.X);
        float right = Up(MathF.Max(block.Right, cx + 3.5f * u + 9 * u), origin.X);
        float y = Up(top, origin.Y);
        var frame = new RectF(left, y, right - left, 4 * u);
        var put = new RectF(right - 5 * u, y + 2 * u, 5 * u, 2 * u);
        var keep = new RectF(put.X - 4 * u, y + 2 * u, 4 * u, 2 * u);
        return new NumberPanel(frame, new RectF(cx - 3 * u, y + u, 6 * u, 3 * u), keep, put, u);
    }
}
