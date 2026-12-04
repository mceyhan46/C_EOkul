using Microsoft.ML.OnnxRuntime;
using OpenCvSharp;

namespace EOkulStudio.Imaging;

/// <summary>Arka plan ayırma modeli. Başka bir model bu arayüzle takılabilir.</summary>
public interface IMattingModel : IDisposable
{
    string Id { get; }

    /// <returns>
    /// 0..1 arası kişi maskesi (CV_32FC1), modelin kendi çözünürlüğünde. Aynı anda birçok iş parçacığından çağrılabilir.
    /// </returns>
    Mat Predict(Mat bgr, CancellationToken cancellationToken = default);
}

/// <summary>
/// Modeli ilk kullanıma kadar yüklemez: arka plan temizlenmedikçe 90 MB'lık model okunmaz, doğrulanmaz ve
/// oturumu kurulmaz (kurulum birkaç saniye sürer).
/// </summary>
public sealed class LazyMattingModel(string id, Func<IMattingModel> create) : IMattingModel
{
    private readonly Lazy<IMattingModel> _model = new(create, LazyThreadSafetyMode.ExecutionAndPublication);

    public string Id { get; } = id;

    public Mat Predict(Mat bgr, CancellationToken cancellationToken = default) =>
        _model.Value.Predict(bgr, cancellationToken);

    public void Dispose()
    {
        if (_model.IsValueCreated) _model.Value.Dispose();
    }
}

/// <summary>BiRefNet lite (MIT), ONNX Runtime ile işlemcide.</summary>
/// <remarks>
/// 1024 girişte bir çalıştırma yaklaşık 2 GB bellek ister; bu yüzden çalıştırmalar sıraya alınır ve her biri bütün
/// çekirdekleri kullanır. Bellek, çalıştırmalar arasında tutulmaz (tutulursa en yüksek kullanım yaklaşık iki katıdır).
/// </remarks>
public sealed class BiRefNetModel : IMattingModel
{
    private static readonly float[] Mean = [0.485f, 0.456f, 0.406f];
    private static readonly float[] Deviation = [0.229f, 0.224f, 0.225f];

    private readonly InferenceSession _session;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly int _size;
    private RunOptions? _running;
    private int _disposed;

    /// <param name="threads">Bir çalıştırmanın iş parçacığı sayısı; 0 ise fiziksel çekirdek sayısı.</param>
    public BiRefNetModel(LoadedModel model, int threads = 0)
    {
        ArgumentNullException.ThrowIfNull(model);
        using var options = new SessionOptions
        {
            IntraOpNumThreads = Math.Max(0, threads),
            InterOpNumThreads = 1,
            EnableCpuMemArena = false,
            EnableMemoryPattern = false,
            GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL,
        };
        _session = new InferenceSession(model.Content, options);

        // Giriş boyutu modelde sabittir: [1, 3, N, N].
        var shape = _session.InputMetadata[_session.InputNames[0]].Dimensions;
        if (shape is not [1, 3, var height, var width] || height != width || width <= 0)
        {
            _session.Dispose();
            throw new InvalidDataException("Arka plan modelinin giriş boyutu beklenenden farklı.");
        }
        _size = width;
        Id = model.Id;
    }

    public string Id { get; }

    public Mat Predict(Mat bgr, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(bgr);
        ObjectDisposedException.ThrowIf(_disposed != 0, this);

        // Model, görüntüyü en-boy oranına bakmadan kareye getirilmiş bekler.
        using var resized = new Mat();
        Cv2.Resize(bgr, resized, new Size(_size, _size), 0, 0,
            bgr.Width > _size && bgr.Height > _size ? InterpolationFlags.Area : InterpolationFlags.Linear);
        resized.GetArray(out Vec3b[] pixels);

        // NCHW, RGB, (x / 255 - ortalama) / sapma
        var plane = _size * _size;
        var input = new float[3 * plane];
        for (var i = 0; i < plane; i++)
        {
            input[i] = (pixels[i].Item2 / 255f - Mean[0]) / Deviation[0];
            input[plane + i] = (pixels[i].Item1 / 255f - Mean[1]) / Deviation[1];
            input[2 * plane + i] = (pixels[i].Item0 / 255f - Mean[2]) / Deviation[2];
        }

        using var tensor = OrtValue.CreateTensorValueFromMemory(input, [1L, 3, _size, _size]);
        using var run = new RunOptions();
        using var registration = cancellationToken.Register(() => run.Terminate = true);
        _gate.Wait(cancellationToken);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed != 0, this);
            _running = run;
            var inputs = new Dictionary<string, OrtValue> { [_session.InputNames[0]] = tensor };
            using var outputs = _session.Run(run, inputs, _session.OutputNames);
            var values = outputs[0].GetTensorDataAsSpan<float>();
            if (values.Length != plane)
                throw new InvalidDataException("Modelin çıktı boyutu beklenenden farklı.");

            var mask = new Mat(_size, _size, MatType.CV_32FC1);
            mask.SetArray(values.ToArray());
            return mask;
        }
        catch (OnnxRuntimeException) when (cancellationToken.IsCancellationRequested || _disposed != 0)
        {
            throw new OperationCanceledException(cancellationToken);
        }
        finally
        {
            _running = null;
            _gate.Release();
        }
    }

    /// <summary>
    /// Süren bir çalıştırma varsa durdurulur ve bitmesi beklenir: oturum çalışırken serbest bırakılırsa süreç çöker.
    /// Bundan sonraki çağrılar <see cref="ObjectDisposedException"/> verir.
    /// </summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        try
        {
            _running?.Terminate = true;
        }
        catch (ObjectDisposedException)
        {
            // Çalıştırma bu sırada bitti.
        }
        _gate.Wait();
        try
        {
            _session.Dispose();
        }
        finally
        {
            _gate.Release();
        }
    }
}
