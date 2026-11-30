using EOkulStudio.Core.Cropping;
using EOkulStudio.Core.Imaging;
using Microsoft.ML.OnnxRuntime;
using OpenCvSharp;

namespace EOkulStudio.Imaging;

/// <summary>YuNet yüz bulucu (MIT), ONNX Runtime ile işlemcide. Giriş her zaman karedir.</summary>
public sealed class FaceDetector : IDisposable
{
    public const float MinScore = 0.3f;
    private const float NmsThreshold = 0.3f;
    private const int TopK = 100;

    /// <summary>Modelin ızgaraları tam bölünsün diye giriş bu sayının katına tamamlanır.</summary>
    private const int Divisor = 32;

    private static readonly int[] Strides = [8, 16, 32];
    private static readonly string[] OutputKinds = ["cls", "obj", "bbox", "kps"];

    private static readonly string[] OutputNames =
        [.. Strides.SelectMany(stride => OutputKinds.Select(kind => $"{kind}_{stride}"))];

    private readonly InferenceSession _session;

    /// <param name="threads">Bir model çalıştırmasının kullanacağı iş parçacığı sayısı.</param>
    public FaceDetector(LoadedModel model, int threads = 1)
    {
        ArgumentNullException.ThrowIfNull(model);
        using var options = new SessionOptions
        {
            IntraOpNumThreads = Math.Max(1, threads),
            InterOpNumThreads = 1,
            GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL,
        };
        _session = new InferenceSession(model.Content, options);
    }

    /// <summary>Görüntünün uzun kenarını en çok <paramref name="size"/> yapıp (büyütmeden) yüz arar.</summary>
    /// <returns>Görüntü koordinatında yüzler.</returns>
    public IReadOnlyList<DetectedFace> Detect(Mat image, int size)
    {
        ArgumentNullException.ThrowIfNull(image);
        var scale = Math.Min(1.0, (double)size / Math.Max(image.Width, image.Height));
        var width = Math.Clamp((int)Math.Round(image.Width * scale), 1, size);
        var height = Math.Clamp((int)Math.Round(image.Height * scale), 1, size);

        using var square = new Mat(size, size, MatType.CV_8UC3, Scalar.All(0));
        using (var target = new Mat(square, new Rect(0, 0, width, height)))
        {
            if (width == image.Width && height == image.Height) image.CopyTo(target);
            else Cv2.Resize(image, target, new Size(width, height), 0, 0, InterpolationFlags.Area);
        }

        double scaleX = (double)width / image.Width, scaleY = (double)height / image.Height;
        return DetectSquare(square)
            .Select(face => new DetectedFace(
                new RectD(face.Box.Left / scaleX, face.Box.Top / scaleY, face.Box.Width / scaleX, face.Box.Height / scaleY),
                face.Points.Select(p => new PointD(p.X / scaleX, p.Y / scaleY)).ToArray(),
                face.Score))
            .ToList();
    }

    /// <summary>Kare görüntüde yüz arar. Aynı anda birçok iş parçacığından çağrılabilir.</summary>
    public IReadOnlyList<DetectedFace> DetectSquare(Mat square)
    {
        ArgumentNullException.ThrowIfNull(square);
        if (square.Width != square.Height) throw new ArgumentException("Giriş kare olmalı.", nameof(square));
        if (square.Type() != MatType.CV_8UC3) throw new ArgumentException("Giriş 8 bit BGR olmalı.", nameof(square));

        var size = square.Width;
        var padded = (size + Divisor - 1) / Divisor * Divisor;
        square.GetArray(out Vec3b[] pixels);

        // NCHW, BGR, 0..255; tamamlanan sağ ve alt kenar sıfır kalır.
        var plane = padded * padded;
        var input = new float[3 * plane];
        for (var y = 0; y < size; y++)
        {
            for (var x = 0; x < size; x++)
            {
                var pixel = pixels[y * size + x];
                var i = y * padded + x;
                input[i] = pixel.Item0;
                input[plane + i] = pixel.Item1;
                input[2 * plane + i] = pixel.Item2;
            }
        }

        using var tensor = OrtValue.CreateTensorValueFromMemory(input, [1L, 3, padded, padded]);
        using var run = new RunOptions();
        var inputs = new Dictionary<string, OrtValue> { [_session.InputNames[0]] = tensor };
        using var outputs = _session.Run(run, inputs, OutputNames);

        var levels = new YuNetLevel[Strides.Length];
        for (var level = 0; level < Strides.Length; level++)
        {
            float[] Values(int kind) =>
                outputs[level * OutputKinds.Length + kind].GetTensorDataAsSpan<float>().ToArray();

            levels[level] = new YuNetLevel(Strides[level], Values(0), Values(1), Values(2), Values(3));
        }
        return YuNetDecoder.Decode(levels, padded, padded, MinScore, NmsThreshold, TopK);
    }

    public void Dispose() => _session.Dispose();
}
