using System.Buffers.Binary;
using Squagle.Ink;

namespace Squagle.Storage;

/// <summary>
/// Packs stroke points into the notebook file: a 1-byte format number and a 4-byte count,
/// then 14 bytes per point (x and y as 32-bit floats, pressure as 16 bits, tilt as two signed bytes,
/// time offset in ms as 16 bits). Little-endian throughout.
/// </summary>
public static class StrokeCodec
{
    public const byte Format = 1;
    public const int HeaderSize = 5;
    public const int PointSize = 14;

    public static byte[] Encode(IReadOnlyList<InkPoint> points)
    {
        var bytes = new byte[HeaderSize + points.Count * PointSize];
        var span = bytes.AsSpan();
        span[0] = Format;
        BinaryPrimitives.WriteInt32LittleEndian(span[1..], points.Count);
        int o = HeaderSize;
        foreach (var p in points)
        {
            BinaryPrimitives.WriteSingleLittleEndian(span[o..], p.X);
            BinaryPrimitives.WriteSingleLittleEndian(span[(o + 4)..], p.Y);
            BinaryPrimitives.WriteUInt16LittleEndian(span[(o + 8)..], (ushort)MathF.Round(Math.Clamp(p.Pressure, 0f, 1f) * ushort.MaxValue));
            span[o + 10] = (byte)p.TiltX;
            span[o + 11] = (byte)p.TiltY;
            BinaryPrimitives.WriteUInt16LittleEndian(span[(o + 12)..], p.TimeMs);
            o += PointSize;
        }
        return bytes;
    }

    public static List<InkPoint> Decode(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < HeaderSize) throw new InvalidDataException("Stroke data is too short.");
        if (bytes[0] != Format) throw new InvalidDataException($"Unknown stroke format {bytes[0]}.");
        int count = BinaryPrimitives.ReadInt32LittleEndian(bytes[1..]);
        if (count < 0 || HeaderSize + (long)count * PointSize > bytes.Length)
            throw new InvalidDataException("Stroke data is truncated.");
        var points = new List<InkPoint>(count);
        int o = HeaderSize;
        for (int i = 0; i < count; i++)
        {
            float x = BinaryPrimitives.ReadSingleLittleEndian(bytes[o..]);
            float y = BinaryPrimitives.ReadSingleLittleEndian(bytes[(o + 4)..]);
            float pressure = BinaryPrimitives.ReadUInt16LittleEndian(bytes[(o + 8)..]) / (float)ushort.MaxValue;
            sbyte tx = (sbyte)bytes[o + 10];
            sbyte ty = (sbyte)bytes[o + 11];
            ushort t = BinaryPrimitives.ReadUInt16LittleEndian(bytes[(o + 12)..]);
            points.Add(new InkPoint(x, y, pressure, tx, ty, t));
            o += PointSize;
        }
        return points;
    }
}
