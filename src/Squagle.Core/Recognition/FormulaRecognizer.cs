using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace Squagle.Recognition;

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

    /// <summary>Recognises the formula in a greyscale picture (one byte per pixel, row by row).</summary>
    public string Recognize(byte[] gray, int width, int height, CancellationToken cancel = default)
    {
        var pixels = FormulaImage.ToPixelValues(gray, width, height, ImageSize);
        var input = new DenseTensor<float>(pixels, new[] { 1, 3, ImageSize, ImageSize });
        string encIn = _encoder.InputMetadata.Keys.First();
        using var encOut = _encoder.Run(new[] { NamedOnnxValue.CreateFromTensor(encIn, input) });
        var hidden = encOut.First().AsTensor<float>().ToDenseTensor();

        var ids = new List<long> { _startId };
        for (int step = 0; step < MaxTokens; step++)
        {
            cancel.ThrowIfCancellationRequested();
            var inputs = new List<NamedOnnxValue>();
            foreach (var (name, meta) in _decoder.InputMetadata)
            {
                if (name.Contains("input_ids"))
                    inputs.Add(NamedOnnxValue.CreateFromTensor(name, new DenseTensor<long>(ids.ToArray(), new[] { 1, ids.Count })));
                else if (name.Contains("encoder_hidden_states"))
                    inputs.Add(NamedOnnxValue.CreateFromTensor(name, hidden));
                else if (name.Contains("encoder_attention_mask"))
                {
                    int n = hidden.Dimensions[1];
                    inputs.Add(NamedOnnxValue.CreateFromTensor(name, new DenseTensor<long>(Enumerable.Repeat(1L, n).ToArray(), new[] { 1, n })));
                }
                else if (name.Contains("attention_mask"))
                    inputs.Add(NamedOnnxValue.CreateFromTensor(name, new DenseTensor<long>(Enumerable.Repeat(1L, ids.Count).ToArray(), new[] { 1, ids.Count })));
                else if (meta.ElementType == typeof(bool))
                    inputs.Add(NamedOnnxValue.CreateFromTensor(name, new DenseTensor<bool>(new[] { false }, new[] { 1 })));
            }
            using var outs = _decoder.Run(inputs);
            var logits = outs.First(o => o.Name.Contains("logits")).AsTensor<float>();
            int vocab = logits.Dimensions[^1];
            int last = ids.Count - 1;
            int best = 0;
            float bestScore = float.NegativeInfinity;
            for (int v = 0; v < vocab; v++)
            {
                float s = logits[0, last, v];
                if (s > bestScore) { bestScore = s; best = v; }
            }
            if (best == _endId) break;
            ids.Add(best);
        }
        return LatexCleanup.Clean(_tokens.Decode(ids.Skip(1).Select(i => (int)i)));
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
