using System.Buffers.Binary;
using System.Numerics;
using System.Text;
using Squagle.Calc;

namespace Squagle.Ink;

/// <summary>
/// What a block holds: typed text, a LaTeX formula or a picture. Width and Height are the block's size in
/// world DIPs before any resize or rotation; the block's three corner points (in <see cref="Stroke.Points"/>)
/// carry its position, scale and rotation, so lasso move, resize, rotate, undo and saving work unchanged.
/// </summary>
public abstract record BlockContent(float Width, float Height)
{
    public abstract BlockKind Kind { get; }
}

public enum BlockKind : byte { Text = 1, Math = 2, Image = 3, PdfPage = 4, Calc = 5, Plot = 6, Code = 7, Symbol = 8, Scene = 9, Graph3D = 10, Scene3D = 11 }

public sealed record TextContent(string Text, float FontSize, float Width, float Height) : BlockContent(Width, Height)
{
    public const float DefaultFontSize = 18f;
    public override BlockKind Kind => BlockKind.Text;
}

public sealed record MathContent(string Latex, float FontSize, float Width, float Height) : BlockContent(Width, Height)
{
    public const float DefaultFontSize = 22f;
    public override BlockKind Kind => BlockKind.Math;
}

/// <summary>A calculation: lines of maths worked out top to bottom, each answer shown at the right.</summary>
public sealed record CalcContent(string Source, float FontSize, float Width, float Height) : BlockContent(Width, Height)
{
    public const float DefaultFontSize = 16f;
    public override BlockKind Kind => BlockKind.Calc;
}

/// <summary>A graph of y = f(x) curves, with its ranges and definitions written as text.</summary>
public sealed record PlotContent(string Source, float Width, float Height) : BlockContent(Width, Height)
{
    public const float DefaultWidth = 380f, DefaultHeight = 260f;
    public override BlockKind Kind => BlockKind.Plot;
}

/// <summary>A moving scene (a beam that bends, a spring that stretches), its numbers written as text like a plot's.</summary>
public sealed record SceneContent(SceneKind Scene, string Source, float Width, float Height) : BlockContent(Width, Height)
{
    public override BlockKind Kind => BlockKind.Scene;

    /// <summary>A scene at its natural size, a whole number of grid squares.</summary>
    public static SceneContent Of(SceneKind scene, string source) =>
        new(scene, source, SceneLayout.Width, SceneLayout.HeightFor(Scenes.Rows(scene, source)));
}

/// <summary>A 3D picture that can be turned: its text, and where it is seen from.</summary>
public abstract record Turnable3D(string Source, View3D View, float Width, float Height) : BlockContent(Width, Height);

/// <summary>A surface z = f(x, y) and where it is seen from. Its text is written like a plot's.</summary>
public sealed record Graph3DContent(string Source, View3D View, float Width, float Height) : Turnable3D(Source, View, Width, Height)
{
    public override BlockKind Kind => BlockKind.Graph3D;

    /// <summary>A graph at its natural size, a whole number of grid squares.</summary>
    public static Graph3DContent Of(string source, View3D? view = null) =>
        new(source, view ?? View3D.Default, Graph3DLayout.Width, Graph3DLayout.Height);
}

/// <summary>Vectors and basic solids in space, one a line of its text (see <see cref="Scene3D"/>).</summary>
public sealed record Scene3DContent(string Source, View3D View, float Width, float Height) : Turnable3D(Source, View, Width, Height)
{
    public override BlockKind Kind => BlockKind.Scene3D;

    /// <summary>A picture at its natural size: one row under it for every vector and solid.</summary>
    public static Scene3DContent Of(string source, View3D? view = null) =>
        new(source, view ?? View3D.Default, Scene3DLayout.Width, Scene3DLayout.HeightFor(source));
}

/// <summary>Code (Python, MATLAB, C or plain), coloured, with the output of its last run underneath.</summary>
public sealed record CodeContent(string Language, string Source, string Output, float FontSize, float Width, float Height) : BlockContent(Width, Height)
{
    public const float DefaultFontSize = 13f;
    public override BlockKind Kind => BlockKind.Code;
}

/// <summary>An engineering symbol (support, spring, resistor…) from <see cref="Squagle.Diagrams.Symbols"/>.</summary>
public sealed record SymbolContent(string SymbolId, float Width, float Height) : BlockContent(Width, Height)
{
    public override BlockKind Kind => BlockKind.Symbol;
}

/// <param name="AssetId">SHA-256 of the image bytes, stored once per notebook in the assets table.</param>
public sealed record ImageContent(string AssetId, int PixelWidth, int PixelHeight, float Width, float Height) : BlockContent(Width, Height)
{
    public override BlockKind Kind => BlockKind.Image;
}

/// <summary>One page of an imported PDF (or slide deck exported to PDF), drawn from the stored file on demand.</summary>
/// <param name="AssetId">SHA-256 of the PDF file, stored once in the assets table.</param>
/// <param name="PageIndex">Zero-based page number in the PDF.</param>
public sealed record PdfPageContent(string AssetId, int PageIndex, float Width, float Height) : BlockContent(Width, Height)
{
    public override BlockKind Kind => BlockKind.PdfPage;
}

/// <summary>
/// Packs block content for the notebook file: format byte, kind byte, width and height, then the kind's
/// fields. Strings are a 4-byte length and UTF-8. Little-endian throughout.
/// </summary>
public static class BlockCodec
{
    public const byte Format = 1;

    public static byte[] Encode(BlockContent c)
    {
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms, Encoding.UTF8);
        w.Write(Format);
        w.Write((byte)c.Kind);
        w.Write(c.Width);
        w.Write(c.Height);
        switch (c)
        {
            case TextContent t: w.Write(t.FontSize); WriteString(w, t.Text); break;
            case MathContent m: w.Write(m.FontSize); WriteString(w, m.Latex); break;
            case ImageContent i: w.Write(i.PixelWidth); w.Write(i.PixelHeight); WriteString(w, i.AssetId); break;
            case PdfPageContent pp: w.Write(pp.PageIndex); WriteString(w, pp.AssetId); break;
            case CalcContent k: w.Write(k.FontSize); WriteString(w, k.Source); break;
            case PlotContent pl: WriteString(w, pl.Source); break;
            case SceneContent sc: w.Write((byte)sc.Scene); WriteString(w, sc.Source); break;
            case Turnable3D g: w.Write(g.View.Turn); w.Write(g.View.Tilt); w.Write(g.View.Zoom); WriteString(w, g.Source); break;
            case SymbolContent sy: WriteString(w, sy.SymbolId); break;
            case CodeContent cd: w.Write(cd.FontSize); WriteString(w, cd.Language); WriteString(w, cd.Source); WriteString(w, cd.Output); break;
        }
        w.Flush();
        return ms.ToArray();
    }

    public static BlockContent Decode(byte[] bytes)
    {
        if (bytes.Length < 10) throw new InvalidDataException("Block data is too short.");
        if (bytes[0] != Format) throw new InvalidDataException($"Unknown block format {bytes[0]}.");
        try
        {
            using var r = new BinaryReader(new MemoryStream(bytes), Encoding.UTF8);
            r.ReadByte();
            var kind = (BlockKind)r.ReadByte();
            float width = r.ReadSingle(), height = r.ReadSingle();
            return kind switch
            {
                BlockKind.Text => ReadText(r, width, height),
                BlockKind.Math => ReadMath(r, width, height),
                BlockKind.Image => ReadImage(r, width, height),
                BlockKind.PdfPage => ReadPdfPage(r, width, height),
                BlockKind.Calc => ReadCalc(r, width, height),
                BlockKind.Plot => new PlotContent(ReadString(r), width, height),
                BlockKind.Code => ReadCode(r, width, height),
                BlockKind.Symbol => new SymbolContent(ReadString(r), width, height),
                BlockKind.Scene => ReadScene(r, width, height),
                BlockKind.Graph3D => ReadGraph3D(r, width, height),
                BlockKind.Scene3D => ReadScene3D(r, width, height),
                _ => throw new InvalidDataException($"Unknown block kind {(byte)kind}."),
            };
        }
        catch (EndOfStreamException)
        {
            throw new InvalidDataException("Block data is truncated.");
        }
    }

    private static TextContent ReadText(BinaryReader r, float w, float h)
    {
        float size = r.ReadSingle();
        return new TextContent(ReadString(r), size, w, h);
    }

    private static MathContent ReadMath(BinaryReader r, float w, float h)
    {
        float size = r.ReadSingle();
        return new MathContent(ReadString(r), size, w, h);
    }

    private static SceneContent ReadScene(BinaryReader r, float w, float h)
    {
        var scene = (SceneKind)r.ReadByte();
        if (!Enum.IsDefined(scene)) throw new InvalidDataException($"Unknown scene {(byte)scene}.");
        return new SceneContent(scene, ReadString(r), w, h);
    }

    private static Graph3DContent ReadGraph3D(BinaryReader r, float w, float h)
    {
        var view = new View3D(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
        return new Graph3DContent(ReadString(r), view, w, h);
    }

    private static Scene3DContent ReadScene3D(BinaryReader r, float w, float h)
    {
        var view = new View3D(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
        return new Scene3DContent(ReadString(r), view, w, h);
    }

    private static ImageContent ReadImage(BinaryReader r, float w, float h)
    {
        int pw = r.ReadInt32(), ph = r.ReadInt32();
        return new ImageContent(ReadString(r), pw, ph, w, h);
    }

    private static PdfPageContent ReadPdfPage(BinaryReader r, float w, float h)
    {
        int index = r.ReadInt32();
        return new PdfPageContent(ReadString(r), index, w, h);
    }

    private static CodeContent ReadCode(BinaryReader r, float w, float h)
    {
        float size = r.ReadSingle();
        string lang = ReadString(r), source = ReadString(r), output = ReadString(r);
        return new CodeContent(lang, source, output, size, w, h);
    }

    private static CalcContent ReadCalc(BinaryReader r, float w, float h)
    {
        float size = r.ReadSingle();
        return new CalcContent(ReadString(r), size, w, h);
    }

    private static void WriteString(BinaryWriter w, string s)
    {
        var b = Encoding.UTF8.GetBytes(s);
        w.Write(b.Length);
        w.Write(b);
    }

    private static string ReadString(BinaryReader r)
    {
        int n = r.ReadInt32();
        if (n < 0 || n > 64 * 1024 * 1024) throw new InvalidDataException("Bad string length.");
        var b = r.ReadBytes(n);
        if (b.Length != n) throw new EndOfStreamException();
        return Encoding.UTF8.GetString(b);
    }
}

/// <summary>Where the pictures live: the notebook file, or memory in tests.</summary>
public interface IAssetStore
{
    /// <summary>Stores the bytes once (by their SHA-256) and returns the id.</summary>
    string Put(byte[] bytes, string mime);

    byte[]? Load(string id);
}

public sealed class MemoryAssetStore : IAssetStore
{
    private readonly Dictionary<string, byte[]> _assets = new();

    public string Put(byte[] bytes, string mime)
    {
        string id = AssetId(bytes);
        _assets.TryAdd(id, bytes);
        return id;
    }

    public byte[]? Load(string id) => _assets.TryGetValue(id, out var b) ? b : null;

    public static string AssetId(byte[] bytes) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)).ToLowerInvariant();
}
