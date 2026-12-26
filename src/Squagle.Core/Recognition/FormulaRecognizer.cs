using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace Squagle.Recognition;

/// <summary>One reading of a formula and how likely the model finds it (length-normalised log probability).</summary>
public sealed record FormulaGuess(string Latex, float Score);

/// <summary>
/// Handwriting (or printed) formula to LaTeX, on the device, with Pix2Text's MFR model (TrOCR-style
/// vision encoder-decoder, MIT licence). The model files are downloaded once by <see cref="FormulaModel"/>.
/// Input is a greyscale picture of the ink: dark strokes on a white background.
/// </summary>
public sealed class FormulaRecognizer : IDisposable
{
    public const int ImageSize = 384;
    public const int MaxTokens = 320;

    private readonly InferenceSession _encoder;
    private readonly InferenceSession _decoder;
    private readonly TokenDecoder _tokens;
    private readonly int _startId, _endId;

    public FormulaRecognizer(string modelDir)
    {
        var options = new SessionOptions { GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL };
        options.IntraOpNumThreads = Math.Max(1, Math.Min(4, Environment.ProcessorCount / 2));
        _encoder = new InferenceSession(Path.Combine(modelDir, "encoder_model.onnx"), options);
        _decoder = new InferenceSession(Path.Combine(modelDir, "decoder_model.onnx"), options);
        _tokens = TokenDecoder.FromJson(File.ReadAllText(Path.Combine(modelDir, "tokenizer.json")));
        (_startId, _endId) = FormulaModel.ReadStartEnd(modelDir);
    }

    /// <summary>How many guesses beam search keeps (v0.17 part D).</summary>
    public const int Beams = 5;

    /// <summary>
    /// Recognises the formula in a greyscale picture (one byte per pixel, row by row): beam search keeps five
    /// guesses, and the most likely one that renders cleanly wins.
    /// </summary>
    public string Recognize(byte[] gray, int width, int height, CancellationToken cancel = default)
    {
        var guesses = Candidates(gray, width, height, Beams, cancel);
        return guesses.FirstOrDefault(LatexCheck.IsWellFormed) ?? guesses.FirstOrDefault() ?? "";
    }

    /// <summary>Up to <paramref name="beams"/> guesses, most likely first (log probability, length-normalised).</summary>
    public List<string> Candidates(byte[] gray, int width, int height, int beams = Beams, CancellationToken cancel = default) =>
        Guesses(gray, width, height, beams, cancel).Select(g => g.Latex).ToList();

    /// <summary>The same guesses with their scores (0 is certain, lower is less likely).</summary>
    public List<FormulaGuess> Guesses(byte[] gray, int width, int height, int beams = Beams, CancellationToken cancel = default)
    {
        var pixels = FormulaImage.ToPixelValues(gray, width, height, ImageSize);
        var input = new DenseTensor<float>(pixels, new[] { 1, 3, ImageSize, ImageSize });
        string encIn = _encoder.InputMetadata.Keys.First();
        using var encOut = _encoder.Run(new[] { NamedOnnxValue.CreateFromTensor(encIn, input) });
        var hidden = encOut.First().AsTensor<float>().ToDenseTensor();

        var live = new List<(List<long> Ids, float Score)> { (new List<long> { _startId }, 0f) };
        var done = new List<(List<long> Ids, float Score)>();
        for (int step = 0; step < MaxTokens && live.Count > 0; step++)
        {
            cancel.ThrowIfCancellationRequested();
            var logProbs = Step(live.Select(b => b.Ids).ToList(), hidden);
            var next = new List<(List<long> Ids, float Score)>();
            for (int b = 0; b < live.Count; b++)
            {
                var row = logProbs[b];
                foreach (int v in TopK(row, beams))
                {
                    float score = live[b].Score + row[v];
                    if (v == _endId) done.Add((live[b].Ids, score));
                    else next.Add((new List<long>(live[b].Ids) { v }, score));
                }
            }
            live = next.OrderByDescending(x => x.Score).Take(beams).ToList();
            if (done.Count >= beams)
            {
                // Stop once no live guess can beat the finished ones (scores only fall as guesses grow).
                float worstDone = done.Select(d => Normalised(d)).OrderByDescending(x => x).Take(beams).Min();
                if (live.Count == 0 || live.Max(l => l.Score) / LengthPenalty(MaxTokens) < worstDone) break;
            }
        }
        done.AddRange(live);
        return done.OrderByDescending(Normalised)
            .Select(d => new FormulaGuess(LatexCleanup.Clean(_tokens.Decode(d.Ids.Skip(1).Select(i => (int)i))), Normalised(d)))
            .Where(g => g.Latex.Length > 0)
            .DistinctBy(g => g.Latex)
            .Take(beams)
            .ToList();
    }

    private static float LengthPenalty(int length) => MathF.Pow((5 + length) / 6f, 0.6f);
    private static float Normalised((List<long> Ids, float Score) d) => d.Score / LengthPenalty(d.Ids.Count);

    private static IEnumerable<int> TopK(float[] row, int k)
    {
        var best = new List<int>(k + 1);
        for (int v = 0; v < row.Length; v++)
        {
            if (best.Count == k && row[v] <= row[best[^1]]) continue;
            int at = best.FindIndex(b => row[v] > row[b]);
            if (at < 0) best.Add(v); else best.Insert(at, v);
            if (best.Count > k) best.RemoveAt(k);
        }
        return best;
    }

    private bool _batchFailed;

    /// <summary>Next-token log probabilities for every guess, in one batched decoder run when the model allows.</summary>
    private float[][] Step(List<List<long>> seqs, DenseTensor<float> hidden)
    {
        if (seqs.Count > 1 && !_batchFailed)
        {
            try { return Decode(seqs, hidden); }
            catch (OnnxRuntimeException) { _batchFailed = true; }
        }
        return seqs.Select(s => Decode(new List<List<long>> { s }, hidden)[0]).ToArray();
    }

    private float[][] Decode(List<List<long>> seqs, DenseTensor<float> hidden)
    {
        int batch = seqs.Count, len = seqs[0].Count;
        int n = hidden.Dimensions[1], d = hidden.Dimensions[2];
        var hiddenBatch = hidden;
        if (batch > 1)
        {
            var data = new float[batch * n * d];
            var src = hidden.Buffer.Span;
            for (int b = 0; b < batch; b++) src.CopyTo(data.AsSpan(b * n * d, n * d));
            hiddenBatch = new DenseTensor<float>(data, new[] { batch, n, d });
        }
        var ids = new long[batch * len];
        for (int b = 0; b < batch; b++) seqs[b].CopyTo(ids, b * len);

        var inputs = new List<NamedOnnxValue>();
        foreach (var (name, meta) in _decoder.InputMetadata)
        {
            if (name.Contains("input_ids"))
                inputs.Add(NamedOnnxValue.CreateFromTensor(name, new DenseTensor<long>(ids, new[] { batch, len })));
            else if (name.Contains("encoder_hidden_states"))
                inputs.Add(NamedOnnxValue.CreateFromTensor(name, hiddenBatch));
            else if (name.Contains("encoder_attention_mask"))
                inputs.Add(NamedOnnxValue.CreateFromTensor(name, new DenseTensor<long>(Enumerable.Repeat(1L, batch * n).ToArray(), new[] { batch, n })));
            else if (name.Contains("attention_mask"))
                inputs.Add(NamedOnnxValue.CreateFromTensor(name, new DenseTensor<long>(Enumerable.Repeat(1L, batch * len).ToArray(), new[] { batch, len })));
            else if (meta.ElementType == typeof(bool))
                inputs.Add(NamedOnnxValue.CreateFromTensor(name, new DenseTensor<bool>(new[] { false }, new[] { 1 })));
        }
        using var outs = _decoder.Run(inputs);
        var logits = outs.First(o => o.Name.Contains("logits")).AsTensor<float>();
        int vocab = logits.Dimensions[^1];
        var result = new float[batch][];
        for (int b = 0; b < batch; b++)
        {
            var row = new float[vocab];
            float max = float.NegativeInfinity;
            for (int v = 0; v < vocab; v++) { row[v] = logits[b, len - 1, v]; max = MathF.Max(max, row[v]); }
            double sum = 0;
            for (int v = 0; v < vocab; v++) sum += Math.Exp(row[v] - max);
            float logZ = max + (float)Math.Log(sum);
            for (int v = 0; v < vocab; v++) row[v] -= logZ;
            result[b] = row;
        }
        return result;
    }

    public void Dispose()
    {
        _encoder.Dispose();
        _decoder.Dispose();
    }
}

/// <summary>Turns a greyscale ink picture into the model's input: RGB, 384×384, scaled to [-1, 1].</summary>
public static class FormulaImage
{
    /// <summary>
    /// Resizes (area average when shrinking, bilinear when growing) to size×size like the TrOCR processor,
    /// then normalises with mean 0.5 and std 0.5 into three identical channels (CHW order).
    /// </summary>
    public static float[] ToPixelValues(byte[] gray, int width, int height, int size)
    {
        var plane = Resize(gray, width, height, size, size);
        var result = new float[3 * size * size];
        for (int i = 0; i < plane.Length; i++)
        {
            float v = (plane[i] / 255f - 0.5f) / 0.5f;
            result[i] = v;
            result[plane.Length + i] = v;
            result[2 * plane.Length + i] = v;
        }
        return result;
    }

    public static float[] Resize(byte[] src, int w, int h, int ow, int oh)
    {
        var dst = new float[ow * oh];
        float sx = (float)w / ow, sy = (float)h / oh;
        for (int y = 0; y < oh; y++)
            for (int x = 0; x < ow; x++)
            {
                if (sx > 1 || sy > 1)
                {
                    // Average every source pixel the destination pixel covers.
                    int x0 = (int)(x * sx), x1 = Math.Max(x0 + 1, Math.Min(w, (int)Math.Ceiling((x + 1) * sx)));
                    int y0 = (int)(y * sy), y1 = Math.Max(y0 + 1, Math.Min(h, (int)Math.Ceiling((y + 1) * sy)));
                    float sum = 0;
                    int n = 0;
                    for (int yy = y0; yy < y1 && yy < h; yy++)
                        for (int xx = x0; xx < x1 && xx < w; xx++) { sum += src[yy * w + xx]; n++; }
                    dst[y * ow + x] = n == 0 ? 255 : sum / n;
                }
                else
                {
                    float fx = Math.Clamp((x + 0.5f) * sx - 0.5f, 0, w - 1), fy = Math.Clamp((y + 0.5f) * sy - 0.5f, 0, h - 1);
                    int ix = (int)fx, iy = (int)fy;
                    int ix1 = Math.Min(ix + 1, w - 1), iy1 = Math.Min(iy + 1, h - 1);
                    float ax = fx - ix, ay = fy - iy;
                    float top = src[iy * w + ix] * (1 - ax) + src[iy * w + ix1] * ax;
                    float bottom = src[iy1 * w + ix] * (1 - ax) + src[iy1 * w + ix1] * ax;
                    dst[y * ow + x] = top * (1 - ay) + bottom * ay;
                }
            }
        return dst;
    }
}

/// <summary>Tidies the model's spaced-out LaTeX ("\frac { a } { b }") so it reads like hand-typed LaTeX.</summary>
public static class LatexCleanup
{
    public static string Clean(string latex)
    {
        var s = System.Text.RegularExpressions.Regex.Replace(latex.Trim(), @"\s+", " ");
        // Drop spaces that LaTeX ignores anyway: around braces, ^, _ and between single symbols.
        s = System.Text.RegularExpressions.Regex.Replace(s, @"\s*([{}^_()\[\]=+,])\s*", "$1");
        // Re-space binary relations and plus for readability.
        s = System.Text.RegularExpressions.Regex.Replace(s, @"(?<![{^_])([=+])(?![}])", " $1 ");
        s = System.Text.RegularExpressions.Regex.Replace(s, @"\s+", " ").Trim();
        // Pix2Text sometimes wraps everything in \begin{array}...; leave that alone, it renders.
        return s;
    }
}
