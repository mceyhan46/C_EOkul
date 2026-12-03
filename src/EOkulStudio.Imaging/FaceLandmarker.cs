using EOkulStudio.Core.Imaging;
using Microsoft.ML.OnnxRuntime;
using OpenCvSharp;

namespace EOkulStudio.Imaging;

/// <summary>
/// MediaPipe yüz noktası modeli (Face Mesh V2, Apache-2.0), ONNX Runtime ile işlemcide. Yalnız baş eğimi için
/// kullanılır.
/// </summary>
public sealed class FaceLandmarker : IDisposable
{
    /// <summary>Modelin kare giriş boyutu.</summary>
    public const int Size = 256;

    /// <summary>"Örnekte yüz var" olasılığının en düşük değeri.</summary>
    public const double MinPresence = 0.5;

    private readonly InferenceSession _session;

    public FaceLandmarker(LoadedModel model, int threads)
    {
        ArgumentNullException.ThrowIfNull(model);
        using var options = new SessionOptions
        {
            IntraOpNumThreads = Math.Max(1, threads),
            InterOpNumThreads = 1,
            GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL,
        };
        _session = new InferenceSession(model.Content, options);
        Id = model.Id;
    }

    public string Id { get; }

    /// <param name="sample"><see cref="Size"/> kenarlı, 8 bit BGR kare. Aynı anda birçok iş parçacığından çağrılabilir.</param>
    /// <returns>Göz çizgisinin eğimi (derece, saat yönü pozitif); model yüz görmediyse null.</returns>
    public double? EyeLine(Mat sample)
    {
        ArgumentNullException.ThrowIfNull(sample);
        if (sample.Width != Size || sample.Height != Size)
            throw new ArgumentException($"Örnek {Size}×{Size} olmalı.", nameof(sample));
        sample.GetArray(out Vec3b[] pixels);

        // NHWC, RGB, 0..1
        var input = new float[3 * pixels.Length];
        for (var i = 0; i < pixels.Length; i++)
        {
            input[3 * i] = pixels[i].Item2 / 255f;
            input[3 * i + 1] = pixels[i].Item1 / 255f;
            input[3 * i + 2] = pixels[i].Item0 / 255f;
        }

        using var tensor = OrtValue.CreateTensorValueFromMemory(input, [1L, Size, Size, 3]);
        using var run = new RunOptions();
        var inputs = new Dictionary<string, OrtValue> { [_session.InputNames[0]] = tensor };
        using var outputs = _session.Run(run, inputs, _session.OutputNames);

        // Çıkış sırası: noktalar, yüz var puanı (logit).
        var presence = 1.0 / (1.0 + Math.Exp(-outputs[1].GetTensorDataAsSpan<float>()[0]));
        return presence < MinPresence ? null : LandmarkRoll.EyeLine(outputs[0].GetTensorDataAsSpan<float>());
    }

    public void Dispose() => _session.Dispose();
}
