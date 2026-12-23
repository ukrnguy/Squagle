namespace Squagle.Precision;

/// <summary>A very short, quiet tick as a WAV file in memory, so no sound file ships with the app.</summary>
public static class TickSound
{
    private const int Rate = 22050, Samples = Rate * 18 / 1000;

    public static byte[] Wav()
    {
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        w.Write("RIFF"u8); w.Write(36 + Samples * 2); w.Write("WAVEfmt "u8);
        w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(Rate); w.Write(Rate * 2); w.Write((short)2); w.Write((short)16);
        w.Write("data"u8); w.Write(Samples * 2);
        for (int i = 0; i < Samples; i++)
        {
            double t = i / (double)Rate;
            w.Write((short)(short.MaxValue * 0.08 * Math.Exp(-t * 400) * Math.Sin(2 * Math.PI * 1900 * t)));
        }
        w.Flush();
        return ms.ToArray();
    }
}
