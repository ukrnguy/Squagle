using System.Buffers.Binary;
using System.Numerics;
using Squagle.Ink;

namespace Squagle.Storage;

/// <summary>The extra data an undo step needs besides its list of strokes. Little-endian.</summary>
internal static class OpCodec
{
    public static byte[]? Encode(InkOp op)
    {
        switch (op)
        {
            case MoveOp m:
            {
                var d = new byte[8];
                BinaryPrimitives.WriteSingleLittleEndian(d, m.Dx);
                BinaryPrimitives.WriteSingleLittleEndian(d.AsSpan(4), m.Dy);
                return d;
            }
            case TransformOp t:
            {
                var d = new byte[24];
                var m = t.Matrix;
                float[] v = [m.M11, m.M12, m.M21, m.M22, m.M31, m.M32];
                for (int i = 0; i < 6; i++) BinaryPrimitives.WriteSingleLittleEndian(d.AsSpan(i * 4), v[i]);
                return d;
            }
            case RecolorOp r:
            {
                var d = new byte[4 + 4 * r.OldColors.Count];
                BinaryPrimitives.WriteUInt32LittleEndian(d, r.Color);
                for (int i = 0; i < r.OldColors.Count; i++) BinaryPrimitives.WriteUInt32LittleEndian(d.AsSpan(4 + i * 4), r.OldColors[i]);
                return d;
            }
            case ReplaceOp rep:
            {
                var d = new byte[4];
                BinaryPrimitives.WriteInt32LittleEndian(d, rep.Removed.Count);
                return d;
            }
            default:
                return null;
        }
    }

    public static TransformOp? DecodeTransform(IReadOnlyList<Stroke> strokes, byte[] d)
    {
        if (d.Length < 24) return null;
        float F(int i) => BinaryPrimitives.ReadSingleLittleEndian(d.AsSpan(i * 4));
        return new TransformOp(strokes, new Matrix3x2(F(0), F(1), F(2), F(3), F(4), F(5)));
    }

    public static RecolorOp? DecodeRecolor(IReadOnlyList<Stroke> strokes, byte[] d)
    {
        if (d.Length != 4 + 4 * strokes.Count) return null;
        var old = new uint[strokes.Count];
        for (int i = 0; i < old.Length; i++) old[i] = BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(4 + i * 4));
        return new RecolorOp(strokes, BinaryPrimitives.ReadUInt32LittleEndian(d), old);
    }

    public static ReplaceOp? DecodeReplace(IReadOnlyList<Stroke> strokes, byte[] d)
    {
        if (d.Length < 4) return null;
        int removed = BinaryPrimitives.ReadInt32LittleEndian(d);
        if (removed < 0 || removed > strokes.Count) return null;
        return new ReplaceOp(strokes.Take(removed).ToList(), strokes.Skip(removed).ToList());
    }
}
