using EOkulStudio.Core.Cropping;
using EOkulStudio.Core.Imaging;
using EOkulStudio.Core.Processing;
using EOkulStudio.Core.Results;
using OpenCvSharp;

namespace EOkulStudio.Imaging;

/// <summary>
/// Elle düzeltme oturumu. Kaydedilen çıktı yalnız çerçeveye bağlıdır: programın kendi çerçevesi otomatik
/// işlemeyle aynı sonucu verir. Önizleme, hız için daha önce çıkarılan maskeyi yeniden kullanabilir.
/// </summary>
internal sealed class EditSession : IEditSession
{
    private const int DisplaySide = 1600;
    private const string Name = "elle düzeltme";

    /// <summary>Çerçeve hiçbir yüzü içermiyorsa kullanılan sıra.</summary>
    private const int NoFace = -1;

    /// <summary>Önizlemede yeniden kullanılacak maskenin en az çözünürlüğü (gerekenin oranı).</summary>
    private const double PreviewDetail = 0.7;

    /// <summary>Programın kendi kırpması. Maske önce saç tepesini ölçen bölgededir; temizleme istenince bir kez
    /// kırpılacak alanın dar bölgesinde yenilenir.</summary>
    private sealed class Auto(FaceData face, Matte? matte, CropPlan plan)
    {
        public FaceData Face { get; } = face;
        public Matte? Matte { get; set; } = matte;
        public CropPlan Plan { get; } = plan;
        public bool Refined { get; set; }
    }

    private sealed record Cached(int Face, Matte Matte, Mat Composite) : IDisposable
    {
        public void Dispose()
        {
            Matte.Dispose();
            Composite.Dispose();
        }
    }

    private readonly PhotoPipeline _pipeline;
    private readonly FaceAnalyzer _analyzer;
    private readonly Mat _image;
    private readonly PipelineOptions _options;
    private readonly CropRules _rules;
    private readonly IReadOnlyList<DetectedFace> _found;
    private readonly FaceData?[] _measured;
    private readonly Dictionary<int, Auto> _auto = [];
    private Cached? _preview;
    private bool _disposed;

    /// <summary>Görüntünün sahipliğini alır.</summary>
    public EditSession(PhotoPipeline pipeline, FaceAnalyzer analyzer, Mat image, PipelineOptions options)
    {
        _pipeline = pipeline;
        _analyzer = analyzer;
        _image = image;
        _options = options;
        _rules = options.Crop.Normalized();
        RemoveBackground = options.RemoveBackground;
        _found = analyzer.Locate(image);
        _measured = new FaceData?[_found.Count];
        Display = PhotoPipeline.Pixels(image, DisplaySide);
        Faces = _found.Select(f => f.Box).ToList();
    }

    public int Width => _image.Width;
    public int Height => _image.Height;
    public PixelImage Display { get; }
    public IReadOnlyList<RectD> Faces { get; }
    public bool RemoveBackground { get; set; }

    private PipelineOptions Current => _options with { RemoveBackground = RemoveBackground };

    public RotatedCrop AutoCrop(int face, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentOutOfRangeException.ThrowIfNegative(face);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(face, _found.Count);

        if (!_auto.TryGetValue(face, out var auto))
        {
            var data = Measured(face, cancellationToken);
            var (matte, plan) = _pipeline.PlanFace(_image, data, _rules, cancellationToken);
            _auto[face] = auto = new Auto(data, matte, plan);
        }
        return auto.Plan.Crop;
    }

    public PixelImage? Preview(RotatedCrop crop, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        cancellationToken.ThrowIfCancellationRequested();

        if (!RemoveBackground)
        {
            using var original = Renderer.Original(_image, crop, _rules.TargetWidth, _rules.TargetHeight);
            return Pixels(original);
        }

        if (FindAuto(crop) is { } auto)
        {
            if (Cleaned(auto, cancellationToken) is not { } autoMatte) return null;
            using var composite = Composite(auto.Face, autoMatte);
            return Output(composite, autoMatte.Region, crop);
        }

        var (index, face) = Choose(crop, cancellationToken);
        if (_preview is null || !Usable(_preview, index, crop))
        {
            var matte = _pipeline.FindMatte(_image, face, crop, cancellationToken);
            if (matte is null) return null;
            Cached next;
            try
            {
                next = new Cached(index, matte, Composite(face, matte));
            }
            catch
            {
                matte.Dispose();
                throw;
            }
            _preview?.Dispose();
            _preview = next;
        }
        return Output(_preview.Composite, _preview.Matte.Region, crop);
    }

    public PipelineResult Render(RotatedCrop crop, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        cancellationToken.ThrowIfCancellationRequested();

        if (FindAuto(crop) is { } auto)
        {
            if (!RemoveBackground)
                return PhotoPipeline.RenderOriginal(_image, auto.Plan, Current, cancellationToken);
            return Cleaned(auto, cancellationToken) is not { } autoMatte
                ? new PipelineResult(null, [IssueCode.BackgroundFailed], crop)
                : _pipeline.RenderCleaned(
                    _image, Name, auto.Face, autoMatte, auto.Plan, Current, cancellationToken);
        }

        var overflow = crop.OverflowOutside(Width, Height);
        var issues = new List<IssueCode>();
        // Yarım pikselden küçük farklar yuvarlamadır.
        if (crop.Height < _rules.TargetHeight - 0.5) issues.Add(IssueCode.LowResolution);
        if (overflow.Bottom > CropPlanner.BottomOverflowTolerance) issues.Add(IssueCode.ShouldersCut);
        var manual = new CropPlan(crop, issues, overflow);
        if (!RemoveBackground) return PhotoPipeline.RenderOriginal(_image, manual, Current, cancellationToken);

        var (_, face) = Choose(crop, cancellationToken);
        using var matte = _pipeline.FindMatte(_image, face, crop, cancellationToken);
        return matte is null
            ? new PipelineResult(null, [IssueCode.BackgroundFailed], crop)
            : _pipeline.RenderCleaned(_image, Name, face, matte, manual, Current, cancellationToken);
    }

    private Matte? Cleaned(Auto auto, CancellationToken cancellationToken)
    {
        if (!auto.Refined && auto.Matte is not null)
        {
            if (_pipeline.Refine(_image, auto.Face, auto.Matte, auto.Plan.Crop, cancellationToken) is { } refined)
            {
                auto.Matte.Dispose();
                auto.Matte = refined;
            }
            auto.Refined = true;
        }
        return auto.Matte;
    }

    private Auto? FindAuto(RotatedCrop crop) => _auto.Values.FirstOrDefault(a => a.Plan.Crop == crop);

    private FaceData Measured(int face, CancellationToken cancellationToken) =>
        _measured[face] ??= _analyzer.Measure(_image, _found[face], cancellationToken);

    /// <summary>Maskenin kime göre çıkarılacağı: çerçevedeki yüz, yoksa kılavuzlara oturan varsayılan yüz.</summary>
    private (int Index, FaceData Face) Choose(RotatedCrop crop, CancellationToken cancellationToken)
    {
        var candidates = _found.Select(f => new FaceData(f.Box, f.Points[0], f.Points[1])).ToList();
        if (FrameEditor.ChooseFace(candidates, crop, _rules) is { } chosen)
        {
            var index = candidates.IndexOf(chosen);
            return (index, Measured(index, cancellationToken));
        }
        return (NoFace, FrameEditor.FaceFor(crop, _rules));
    }

    private bool Usable(Cached cached, int face, RotatedCrop crop) =>
        cached.Face == face
        && cached.Matte.Region.Contains(RoiPlanner.CropBounds(crop, Width, Height))
        && cached.Matte.ScaleY >= PreviewDetail * RoiPlanner.MatteScale(RoiPlanner.Tight(crop, Width, Height));

    private static Mat Composite(FaceData face, Matte matte) =>
        Compositor.OnWhite(matte.Image, matte.Alpha, CropGeometry.FaceUnit(face.Box) * matte.ScaleX);

    private PixelImage Output(Mat composite, PixelRect region, RotatedCrop crop)
    {
        using var output = Renderer.Output(
            composite, region, crop, _rules.TargetWidth, _rules.TargetHeight, Scalar.All(255));
        return Pixels(output);
    }

    private static PixelImage Pixels(Mat output) => new(output.Width, output.Height, Renderer.Bytes(output));

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _preview?.Dispose();
        foreach (var auto in _auto.Values) auto.Matte?.Dispose();
        _image.Dispose();
    }
}
