using System.Text;
using System.Text.Json;

namespace Squagle.Recognition;

/// <summary>
/// Turns token ids back into text using a Hugging Face tokenizer.json. Handles the three common decoders:
/// byte-level BPE (GPT-2/RoBERTa, "Ġ" for spaces), Metaspace/SentencePiece ("▁") and WordPiece ("##").
/// Special tokens (start, end, padding) are skipped.
/// </summary>
public sealed class TokenDecoder
{
    private readonly string[] _tokens;
    private readonly HashSet<int> _special = new();
    private readonly string _kind;
    private static readonly Dictionary<char, byte> ByteOf = BuildByteMap();

    public int VocabSize => _tokens.Length;

    private TokenDecoder(string[] tokens, IEnumerable<int> special, string kind)
    {
        _tokens = tokens;
        foreach (var s in special) _special.Add(s);
        _kind = kind;
    }

    public static TokenDecoder FromJson(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var vocab = new Dictionary<int, string>();
        var model = root.GetProperty("model");
        var v = model.GetProperty("vocab");
        if (v.ValueKind == JsonValueKind.Object)
            foreach (var p in v.EnumerateObject()) vocab[p.Value.GetInt32()] = p.Name;
        else // Unigram: [[piece, score], ...]
        {
            int i = 0;
            foreach (var e in v.EnumerateArray()) vocab[i++] = e[0].GetString() ?? "";
        }
        var special = new List<int>();
        if (root.TryGetProperty("added_tokens", out var added) && added.ValueKind == JsonValueKind.Array)
            foreach (var t in added.EnumerateArray())
            {
                int id = t.GetProperty("id").GetInt32();
                vocab[id] = t.GetProperty("content").GetString() ?? "";
                if (t.TryGetProperty("special", out var sp) && sp.ValueKind == JsonValueKind.True) special.Add(id);
            }
        string kind = "ByteLevel";
        if (root.TryGetProperty("decoder", out var dec) && dec.ValueKind == JsonValueKind.Object)
            kind = FindKind(dec) ?? kind;
        int size = vocab.Count == 0 ? 0 : vocab.Keys.Max() + 1;
        var tokens = new string[size];
        foreach (var (id, s) in vocab) tokens[id] = s;
        return new TokenDecoder(tokens, special, kind);
    }

    private static string? FindKind(JsonElement dec)
    {
        string? type = dec.TryGetProperty("type", out var t) ? t.GetString() : null;
        if (type != "Sequence" || !dec.TryGetProperty("decoders", out var list)) return type;
        var kinds = list.EnumerateArray().Select(FindKind).ToList();
        if (kinds.Contains("ByteLevel")) return "ByteLevel";
        if (kinds.Contains("WordPiece")) return "WordPiece";
        return "Metaspace"; // Replace("▁", " ") + ByteFallback + Fuse is SentencePiece style
    }

    public string Decode(IEnumerable<int> ids)
    {
        var pieces = new List<string>();
        foreach (int id in ids)
        {
            if (id < 0 || id >= _tokens.Length || _special.Contains(id) || _tokens[id] is null) continue;
            pieces.Add(_tokens[id]);
        }
        switch (_kind)
        {
            case "WordPiece":
            {
                var sb = new StringBuilder();
                foreach (var p in pieces)
                {
                    if (p.StartsWith("##")) sb.Append(p, 2, p.Length - 2);
                    else { if (sb.Length > 0) sb.Append(' '); sb.Append(p); }
                }
                return sb.ToString();
            }
            case "Metaspace":
                return string.Concat(pieces).Replace('▁', ' ').Trim();
            default:
            {
                var bytes = new List<byte>();
                foreach (var p in pieces)
                    foreach (char c in p)
                    {
                        if (ByteOf.TryGetValue(c, out byte b)) bytes.Add(b);
                        else bytes.AddRange(Encoding.UTF8.GetBytes(c.ToString()));
                    }
                return Encoding.UTF8.GetString(bytes.ToArray()).Trim();
            }
        }
    }

    /// <summary>GPT-2's byte-to-unicode table, reversed: printable bytes map to themselves, the rest to 256+.</summary>
    private static Dictionary<char, byte> BuildByteMap()
    {
        var bs = new List<int>();
        for (int b = '!'; b <= '~'; b++) bs.Add(b);
        for (int b = 0xA1; b <= 0xAC; b++) bs.Add(b);
        for (int b = 0xAE; b <= 0xFF; b++) bs.Add(b);
        var cs = new List<int>(bs);
        int n = 0;
        for (int b = 0; b < 256; b++)
            if (!bs.Contains(b)) { bs.Add(b); cs.Add(256 + n); n++; }
        var map = new Dictionary<char, byte>();
        for (int i = 0; i < bs.Count; i++) map[(char)cs[i]] = (byte)bs[i];
        return map;
    }
}
