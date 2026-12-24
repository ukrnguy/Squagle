using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Squagle.Table;

/// <summary>
/// The way into a table: a short room code the relay knows, and a second code it never sees. The page's key is worked
/// out from the second code. A link carries both after the "#", which browsers don't send to any server.
/// </summary>
public sealed record TableCode(string Room, string Secret)
{
    /// <summary>No 0, 1, I, L or O: people read these out loud.</summary>
    private const string Letters = "ABCDEFGHJKMNPQRSTUVWXYZ23456789";
    public const int RoomLength = 6, SecretLength = 12;

    public static TableCode New() => new(RandomNumberGenerator.GetString(Letters, RoomLength), RandomNumberGenerator.GetString(Letters, SecretLength));

    public string SecretInGroups => string.Join("-", Secret.Chunk(4).Select(c => new string(c)));

    public string Link(string page) => $"{page}#{Room}-{Secret}";

    /// <summary>Reads a link, or the two codes typed one after the other. Null when it is neither.</summary>
    public static TableCode? Parse(string text)
    {
        string s = text.Contains('#') ? text[(text.LastIndexOf('#') + 1)..] : text;
        s = string.Concat(s.ToUpperInvariant().Where(c => !char.IsWhiteSpace(c) && c != '-'));
        return s.Length == RoomLength + SecretLength && s.All(Letters.Contains) ? new TableCode(s[..RoomLength], s[RoomLength..]) : null;
    }

    public static TableCode? Parse(string room, string secret) => Parse(room.Contains('#') ? room : room + secret);

    /// <summary>The key, slow to work out on purpose, so the code can't be guessed from recorded messages.</summary>
    internal byte[] Key() => Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(Secret), Encoding.UTF8.GetBytes("squagle table " + Room), 200_000, HashAlgorithmName.SHA256, 32);
}

/// <summary>A line to the relay. It passes text to everyone else in the room, and may lose or reorder it.</summary>
public interface ITableChannel : IDisposable
{
    bool Online { get; }
    /// <summary>Both events can come from any thread.</summary>
    event Action<string>? Received;
    event Action? OnlineChanged;
    void Open(string room);
    void Send(string frame);
    /// <summary>Sends what is waiting, then hangs up.</summary>
    void Close();
}

/// <summary>What came out of a frame: a whole message, or nothing yet. Unreadable means a different key was used.</summary>
public readonly record struct Unpacked(string From, Message? Message, bool Unreadable);

/// <summary>
/// Messages to frames and back: JSON, gzip, AES-GCM, then pieces small enough for the relay (256 KB on the free plan).
/// The sender and message number are part of what is sealed, so a frame can't be changed, renamed or played again.
/// Frame: {"v":1,"f":sender,"n":number,"i":piece,"c":pieces,"d":base64 of nonce + sealed bytes + tag}.
/// </summary>
public sealed class TableWire
{
    public const int MaxFrame = 200_000;
    private const int Piece = 140_000, MaxPieces = 120, MaxMessage = 48 * 1024 * 1024;
    private const int NonceSize = 12, TagSize = 16;

    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        AllowOutOfOrderMetadataProperties = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private sealed record Frame(int V, string F, long N, int I, int C, string D);

    private sealed class Partial(int count, DateTime started)
    {
        public readonly byte[]?[] Pieces = new byte[]?[count];
        public readonly DateTime Started = started;
    }

    private readonly TableCode _code;
    private readonly byte[] _key;
    private readonly string _me;
    private long _next = 1;
    private readonly Dictionary<(string From, long N), Partial> _parts = new();
    private readonly Dictionary<string, (long Top, HashSet<long> Seen)> _done = new();

    public TableWire(TableCode code, string me) => (_code, _key, _me) = (code, code.Key(), me);

    private byte[] Sealed(string from, long n) => Encoding.UTF8.GetBytes($"1|{_code.Room}|{from}|{n}");

    public IEnumerable<string> Pack(Message message)
    {
        using var packed = new MemoryStream();
        using (var zip = new GZipStream(packed, CompressionLevel.Fastest, leaveOpen: true)) JsonSerializer.Serialize(zip, message, Json);
        var plain = packed.ToArray();
        long n = _next++;
        var all = new byte[NonceSize + plain.Length + TagSize];
        RandomNumberGenerator.Fill(all.AsSpan(0, NonceSize));
        using (var aes = new AesGcm(_key, TagSize))
            aes.Encrypt(all.AsSpan(0, NonceSize), plain, all.AsSpan(NonceSize, plain.Length), all.AsSpan(NonceSize + plain.Length), Sealed(_me, n));
        int count = (all.Length + Piece - 1) / Piece;
        var frames = new List<string>(count);
        for (int i = 0; i < count; i++)
            frames.Add(JsonSerializer.Serialize(new Frame(1, _me, n, i, count, Convert.ToBase64String(all, i * Piece, Math.Min(Piece, all.Length - i * Piece))), Json));
        return frames;
    }

    /// <summary>Takes one frame. Anything odd is dropped without a sound: the relay's rooms are open to strangers.</summary>
    public Unpacked Unpack(string text, DateTime now)
    {
        var nothing = new Unpacked("", null, false);
        if (text.Length > MaxFrame * 2) return nothing;
        Frame? f;
        byte[] piece;
        try
        {
            f = JsonSerializer.Deserialize<Frame>(text, Json);
            if (f is not { V: 1, F.Length: 8, D: not null, C: > 0 and <= MaxPieces } || f.I < 0 || f.I >= f.C || f.F == _me) return nothing;
            piece = Convert.FromBase64String(f.D);
        }
        catch (Exception ex) when (ex is JsonException or FormatException or InvalidOperationException) { return nothing; }

        nothing = new Unpacked(f.F, null, false);
        if (_done.TryGetValue(f.F, out var done) && (f.N <= done.Top - 1000 || done.Seen.Contains(f.N))) return nothing;
        foreach (var old in _parts.Where(p => now - p.Value.Started > TimeSpan.FromSeconds(60)).Select(p => p.Key).ToList()) _parts.Remove(old);
        if (!_parts.TryGetValue((f.F, f.N), out var part))
        {
            if (_parts.Count >= 40) return nothing;
            _parts[(f.F, f.N)] = part = new Partial(f.C, now);
        }
        if (part.Pieces.Length != f.C) return nothing;
        part.Pieces[f.I] = piece;
        if (part.Pieces.Any(p => p is null)) return nothing;
        _parts.Remove((f.F, f.N));

        var all = part.Pieces.SelectMany(p => p!).ToArray();
        if (all.Length < NonceSize + TagSize) return nothing;
        var plain = new byte[all.Length - NonceSize - TagSize];
        try
        {
            using var aes = new AesGcm(_key, TagSize);
            aes.Decrypt(all.AsSpan(0, NonceSize), all.AsSpan(NonceSize, plain.Length), all.AsSpan(NonceSize + plain.Length), plain, Sealed(f.F, f.N));
        }
        catch (CryptographicException) { return new Unpacked(f.F, null, true); }

        if (done.Seen is null) done = (0, new HashSet<long>());
        done.Seen.Add(f.N);
        done.Top = Math.Max(done.Top, f.N);
        if (done.Seen.Count > 2000) done.Seen.RemoveWhere(n => n <= done.Top - 1000);
        _done[f.F] = done;
        try
        {
            using var zip = new GZipStream(new MemoryStream(plain), CompressionMode.Decompress);
            using var open = new MemoryStream();
            var buffer = new byte[81920];
            for (int n; (n = zip.Read(buffer)) > 0;)
            {
                open.Write(buffer, 0, n);
                if (open.Length > MaxMessage) return nothing;
            }
            return new Unpacked(f.F, JsonSerializer.Deserialize<Message>(open.GetBuffer().AsSpan(0, (int)open.Length), Json), false);
        }
        catch (Exception ex) when (ex is JsonException or InvalidDataException or NotSupportedException) { return nothing; } // from a newer version
    }
}

/// <summary>A relay inside the program, for tests and CI. It can lose and shuffle messages like a real one.</summary>
public sealed class MemoryHub
{
    private readonly List<Line> _lines = new();
    private List<(Line From, string Frame)> _waiting = new();

    public int Sent { get; private set; }
    public Func<string, bool>? Drop { get; set; }

    public ITableChannel Connect() => new Line(this);

    /// <summary>Hands over everything sent so far; what that leads to waits for the next call.</summary>
    public void Deliver(Random? shuffle = null)
    {
        var now = _waiting;
        _waiting = new();
        if (shuffle is not null) now = now.OrderBy(_ => shuffle.Next()).ToList();
        foreach (var (from, frame) in now)
            foreach (var line in _lines.Where(l => l != from && l.Online && l.Room == from.Room).ToList())
                if (Drop?.Invoke(frame) != true) line.Take(frame);
    }

    public void SetOnline(ITableChannel line, bool on) => ((Line)line).Set(on);

    private sealed class Line(MemoryHub hub) : ITableChannel
    {
        public string Room { get; private set; } = "";
        public bool Online { get; private set; }
        public event Action<string>? Received;
        public event Action? OnlineChanged;

        public void Open(string room)
        {
            Room = room;
            hub._lines.Add(this);
            Set(true);
        }

        public void Set(bool on)
        {
            Online = on;
            OnlineChanged?.Invoke();
        }

        public void Take(string frame) => Received?.Invoke(frame);

        public void Send(string frame)
        {
            if (!Online) return;
            hub.Sent++;
            hub._waiting.Add((this, frame));
        }

        public void Close()
        {
            Online = false;
            hub._lines.Remove(this);
        }

        public void Dispose() => Close();
    }
}
