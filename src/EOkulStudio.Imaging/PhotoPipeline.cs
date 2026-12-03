using EOkulStudio.Core.Cropping;
using EOkulStudio.Core.Imaging;
using EOkulStudio.Core.Processing;
using EOkulStudio.Core.Results;
using OpenCvSharp;

namespace EOkulStudio.Imaging;

/// <summary>Karşılaştırma görselleri için ara görüntüler. Çağrı bittiğinde yok edilirler.</summary>
/// <param name="Original">Aynı kırpma, arka plan temizlenmeden.</param>
/// <param name="Alpha">Kişi maskesi (gri).</param>
/// <param name="WithoutDecontamination">Renk arındırma yapılmadan beyaza oturtulmuş hali.</param>
/// <param name="OnDark">Arındırılmış kişi koyu zeminde: beyaz hale burada görünür.</param>
/// <param name="Result">Kaydedilen JPEG'in açılmış hali (hedef boyutta).</param>
public sealed record PipelineImages(
    Mat Original, Mat Alpha, Mat WithoutDecontamination, Mat OnDark, Mat Result, MatteStats Stats, double Roll);

public interface IPipelineInspector
{
    void Inspect(string sourceName, PipelineImages images);
}

/// <summary>
/// Bir fotoğrafı sırayla işler: açma ve yön düzeltme, yüz bulma, kişi maskesi (baş tepesini ölçmek için), istenirse
/// renk arındırma ve beyaza oturtma, eğimi düzelterek kırpma, küçültme ve JPEG.
/// </summary>
public sealed class PhotoPipeline : IPhotoStudio, IDisposable
{
    /// <summary>Karşılaştırma görsellerinin hedef boyuta oranı.</summary>
    private const int InspectionScale = 3;

    /// <summary>Saç tepesi ölçülmeden önce yüzün üstünde maskeye katılan boşluk (yüz birimi).</summary>
    private const double HeadroomUnits = 1.0;

    /// <summary>İlk maskenin, dar bölgenin ayrıntısına oranı bundan düşük değilse maske yenilenmez.</summary>
    private const double SufficientDetail = 0.9;

    private static readonly Scalar White = Scalar.All(255);
    private static readonly Scalar Dark = new(60, 40, 30);

    private readonly FaceDetector _detector;
    private readonly FaceAnalyzer _faces;
    private readonly IMattingModel _matting;
    private readonly IPipelineInspector? _inspector;
    private readonly FaceLandmarker? _landmarks;

    public PhotoPipeline(
        FaceDetector detector, IMattingModel matting, string modelId, IPipelineInspector? inspector = null,
        FaceLandmarker? landmarks = null)
    {
        _detector = detector;
        _landmarks = landmarks;
        _faces = new FaceAnalyzer(detector, landmarks);
        _matting = matting;
        _inspector = inspector;
        ModelId = modelId;
    }

    public string ModelId { get; }

    /// <summary>Modelleri program klasöründen yükler.</summary>
    /// <param name="modelThreads">
    /// Yüz modellerinin bir çalıştırmada kullanacağı iş parçacığı sayısı. Arka plan modeli çalıştırmaları sıraya
    /// alındığı için her seferinde bütün çekirdekleri kullanır.
    /// </param>
    public static PhotoPipeline Create(string baseDirectory, int modelThreads, IPipelineInspector? inspector = null)
    {
        NativeRuntime.PreloadVcRuntime(baseDirectory);
        var store = ModelStore.InDirectory(baseDirectory);
        var face = store.Load(ModelStore.FaceFile);
        var matting = new BiRefNetModel(store.Load(ModelStore.MattingFile));
        FaceLandmarker? landmarks = null;
        try
        {
            landmarks = new FaceLandmarker(store.Load(ModelStore.LandmarkFile), modelThreads);
            Cv2.SetNumThreads(Math.Max(1, modelThreads));
            return new PhotoPipeline(
                new FaceDetector(face, modelThreads), matting, $"{matting.Id} {face.Id} {landmarks.Id}", inspector,
                landmarks);
        }
        catch
        {
            // Açılmış oturumlar (yüzlerce MB) başlangıç hatasında sızmasın.
            landmarks?.Dispose();
            matting.Dispose();
            throw;
        }
    }

    public PipelineResult Process(
        byte[] source,
        string sourceName,
        PipelineOptions options,
        IProgress<PipelineStage>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(options);

        void Enter(PipelineStage stage)
        {
            cancellationToken.ThrowIfCancellationRequested();
            progress?.Report(stage);
        }

        Enter(PipelineStage.Reading);
        Mat image;
        try
        {
            image = ImageDecoder.Decode(source);
        }
        catch (Exception ex) when (ex is InvalidDataException or OpenCVException)
        {
            return PipelineResult.Failed(IssueCode.CorruptFile);
        }

        using (image)
        {
            Enter(PipelineStage.FindingFace);
            var found = _faces.Find(image, cancellationToken);
            if (found.Face is not { } face) return PipelineResult.Failed(found.Problem ?? IssueCode.NoFace);

            // Maske, arka plan temizlenmeyecekse de baş tepesini (saç, başörtüsü) ölçmek için çıkarılır: iki
            // seçenekte kırpma aynıdır.
            Enter(PipelineStage.RemovingBackground);
            var (measured, plan) = PlanFace(image, face, options.Crop.Normalized(), cancellationToken);
            using (measured)
            {
                // Temizleme için maske, kırpılacak alanın tam çözünürlüklü dar bölgesinde yeniden çıkarılır.
                using var refined = options.RemoveBackground
                    ? Refine(image, face, measured, plan.Crop, cancellationToken)
                    : null;
                var matte = refined ?? measured;

                Enter(PipelineStage.Rendering);
                if (!options.RemoveBackground) return RenderOriginal(image, plan, options, cancellationToken);
                return matte is null
                    ? new PipelineResult(null, [IssueCode.BackgroundFailed], plan.Crop)
                    : RenderCleaned(image, sourceName, face, matte, plan, options, cancellationToken);
            }
        }
    }

    public IEditSession Open(byte[] source, PipelineOptions options, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(options);
        cancellationToken.ThrowIfCancellationRequested();
        Mat image;
        try
        {
            image = ImageDecoder.Decode(source);
        }
        catch (OpenCVException ex)
        {
            throw new InvalidDataException("Görüntü okunamadı.", ex);
        }

        try
        {
            return new EditSession(this, _faces, image, options);
        }
        catch
        {
            image.Dispose();
            throw;
        }
    }

    public PixelImage? Thumbnail(byte[] image, int maxSide)
    {
        ArgumentNullException.ThrowIfNull(image);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxSide);
        try
        {
            using var decoded = ImageDecoder.Decode(image, maxSide);
            return Pixels(decoded, maxSide);
        }
        catch (Exception ex) when (ex is InvalidDataException or OpenCVException)
        {
            return null;
        }
    }

    /// <summary>Ekran için görüntü: uzun kenar en çok <paramref name="maxSide"/> (büyütülmez).</summary>
    internal static PixelImage Pixels(Mat image, int maxSide)
    {
        var shrink = (double)maxSide / Math.Max(image.Width, image.Height);
        if (shrink >= 1) return new PixelImage(image.Width, image.Height, Renderer.Bytes(image));

        using var small = new Mat();
        var size = new Size(
            Math.Max(1, (int)Math.Round(image.Width * shrink)),
            Math.Max(1, (int)Math.Round(image.Height * shrink)));
        Cv2.Resize(image, small, size, 0, 0, InterpolationFlags.Area);
        return new PixelImage(small.Width, small.Height, Renderer.Bytes(small));
    }

    /// <summary>Bir yüz için programın kendi kırpması ve o kırpmanın maskesi.</summary>
    /// <returns>Arka plan ayrılamadıysa maske null, kırpma geçicidir.</returns>
    internal (Matte? Matte, CropPlan Plan) PlanFace(
        Mat image, FaceData face, CropRules rules, CancellationToken cancellationToken)
    {
        var provisional = CropPlanner.Plan(face, null, image.Width, image.Height, rules);
        var matte = FindMatte(image, face, provisional.Crop, cancellationToken, headroom: true);
        if (matte is null) return (null, provisional);

        try
        {
            var plan = CropPlanner.Plan(face, matte.HeadTop, image.Width, image.Height, rules);

            // Ölçülen saç tepesiyle kırpma bölgenin dışına taştıysa maske geniş bölgede yeniden çıkarılır.
            var needed = RoiPlanner.CropBounds(plan.Crop, image.Width, image.Height);
            if (!matte.Region.Contains(needed))
            {
                var wider = matte.Region.Union(needed);
                var again = Matting.Compute(_matting, image, face, wider, RoiPlanner.MatteScale(wider), cancellationToken);
                if (again is not null)
                {
                    matte.Dispose();
                    matte = again;
                    plan = CropPlanner.Plan(face, matte.HeadTop, image.Width, image.Height, rules);
                }
            }
            return (matte, plan);
        }
        catch
        {
            matte.Dispose();
            throw;
        }
    }

    /// <param name="headroom">Kırpma geçiciyse (saç tepesi henüz ölçülmediyse) yüzün üstüne boşluk bırakılır.</param>
    internal Matte? FindMatte(
        Mat image, FaceData face, RotatedCrop crop, CancellationToken cancellationToken, bool headroom = false)
    {
        // Önce dar bölge (kırpılacak alan tam çözünürlükte); model yüzü göremezse geniş bölge.
        double? topLimit = headroom ? face.Box.Top - HeadroomUnits * CropGeometry.FaceUnit(face.Box) : null;
        PixelRect[] regions =
        [
            RoiPlanner.Tight(crop, image.Width, image.Height, topLimit),
            RoiPlanner.Compute(face.Box, crop, image.Width, image.Height, wide: true),
        ];
        foreach (var region in regions)
        {
            var matte = Matting.Compute(_matting, image, face, region, RoiPlanner.MatteScale(region), cancellationToken);
            if (matte is not null) return matte;
        }
        return null;
    }

    /// <summary>
    /// Kesinleşen kırpma için maskeyi, ilk (saç tepesini ölçen) maske kırpmayı yeterli ayrıntıyla kapsamıyorsa dar
    /// bölgede yeniden çıkarır. Küçük fotoğraflarda ilk maske de kaynağın tam çözünürlüğündedir; o zaman model bir
    /// daha çalıştırılmaz. Yeni maske çıkmazsa eski kalır; o zaman null döner.
    /// </summary>
    internal Matte? Refine(
        Mat image, FaceData face, Matte? measured, RotatedCrop crop, CancellationToken cancellationToken)
    {
        if (measured is null) return null;
        var region = RoiPlanner.Tight(crop, image.Width, image.Height);
        var enough = measured.Region.Contains(RoiPlanner.CropBounds(crop, image.Width, image.Height))
            && measured.ScaleY >= SufficientDetail * RoiPlanner.MatteScale(region);
        if (enough) return null;
        return Matting.Compute(_matting, image, face, region, RoiPlanner.MatteScale(region), cancellationToken);
    }

    /// <summary>Arka plan olduğu gibi kalır.</summary>
    internal static PipelineResult RenderOriginal(
        Mat image, CropPlan plan, PipelineOptions options, CancellationToken cancellationToken)
    {
        var rules = options.Crop.Normalized();
        cancellationToken.ThrowIfCancellationRequested();
        using var output = Renderer.Original(image, plan.Crop, rules.TargetWidth, rules.TargetHeight);
        return Finish(image, output, plan, options, plan.Issues.ToList());
    }

    /// <summary>Arka plan temizlenip beyaz yapılır.</summary>
    internal PipelineResult RenderCleaned(
        Mat image, string sourceName, FaceData face, Matte matte, CropPlan plan, PipelineOptions options,
        CancellationToken cancellationToken)
    {
        int width = options.Crop.Normalized().TargetWidth, height = options.Crop.Normalized().TargetHeight;
        var unit = CropGeometry.FaceUnit(face.Box) * matte.ScaleX;

        using var composite = Compositor.OnWhite(matte.Image, matte.Alpha, unit);
        cancellationToken.ThrowIfCancellationRequested();
        using var output = Renderer.Output(composite, matte.Region, plan.Crop, width, height, White);
        var stats = MeasureMatte(matte, face, plan.Crop, width, height);

        var issues = plan.Issues.ToList();
        if (stats.IsDoubtful) issues.Add(IssueCode.UncertainBackground);
        var result = Finish(image, output, plan, options, issues);

        if (_inspector is not null)
            Inspect(sourceName, matte, plan.Crop, unit, result.Jpeg!, width, height, stats, face.RollDegrees);

        return result;
    }

    /// <summary>Netlik ve ışık denetimi, sonra boyut sınırlarına uyan JPEG.</summary>
    private static PipelineResult Finish(
        Mat image, Mat output, CropPlan plan, PipelineOptions options, List<IssueCode> issues)
    {
        var quality = MeasureQuality(image, plan.Crop);
        if (quality.IsBlurry) issues.Add(IssueCode.Blurry);
        if (quality.IsDark) issues.Add(IssueCode.LowLight);

        var jpeg = JpegFile.Fit(
            q => Renderer.EncodeJpeg(output, q), options.JpegQuality, options.MinBytes, options.MaxBytes);
        if (!jpeg.WithinLimits) issues.Add(IssueCode.FileSizeOutOfRange);

        return new PipelineResult(jpeg.Data, issues, plan.Crop);
    }

    private static MatteStats MeasureMatte(Matte matte, FaceData face, RotatedCrop crop, int width, int height)
    {
        using var scaled = new Mat();
        matte.Alpha.ConvertTo(scaled, MatType.CV_32FC1, 255);
        using var warped = Renderer.Warp(scaled, matte.Region, crop, width, height, InterpolationFlags.Linear, Scalar.All(0));
        using var bytes = new Mat();
        warped.ConvertTo(bytes, MatType.CV_8UC1);
        bytes.GetArray(out byte[] alpha);

        // Göz hizasının çıktıdaki satırı.
        var eyes = new PointD((face.EyeA.X + face.EyeB.X) / 2, (face.EyeA.Y + face.EyeB.Y) / 2)
            .RotateAround(crop.Center, -crop.AngleDegrees);
        var eyeRow = (int)((eyes.Y - (crop.CenterY - crop.Height / 2)) / crop.Height * height);
        return MatteAnalysis.Measure(alpha, width, height, eyeRow);
    }

    private static QualityReport MeasureQuality(Mat image, RotatedCrop crop)
    {
        const int maxWidth = 640;
        var bounds = RoiPlanner.CropBounds(crop, image.Width, image.Height);
        using var view = new Mat(image, new Rect(bounds.X, bounds.Y, bounds.Width, bounds.Height));
        using var sample = new Mat();
        if (view.Width > maxWidth)
        {
            var size = new Size(maxWidth, Math.Max(1, (int)Math.Round((double)view.Height * maxWidth / view.Width)));
            Cv2.Resize(view, sample, size, 0, 0, InterpolationFlags.Area);
        }
        else
        {
            view.CopyTo(sample);
        }
        return Quality.Analyze(Renderer.Bytes(sample), sample.Width, sample.Height,
            new RectD(0, 0, sample.Width, sample.Height));
    }

    private void Inspect(
        string sourceName, Matte matte, RotatedCrop crop, double unit, byte[] jpeg, int width, int height,
        MatteStats stats, double roll)
    {
        int w = width * InspectionScale, h = height * InspectionScale;
        Mat Large(Mat image, Scalar fill) =>
            Renderer.Warp(image, matte.Region, crop, w, h, InterpolationFlags.Cubic, fill);

        using var original = Large(matte.Image, White);
        using var gray = new Mat();
        matte.Alpha.ConvertTo(gray, MatType.CV_8UC1, 255);
        using var alpha = Large(gray, Scalar.All(0));
        using var plain = Compositor.Plain(matte.Image, matte.Alpha, White);
        using var plainLarge = Large(plain, White);
        using var dark = Compositor.On(matte.Image, matte.Alpha, unit, Dark);
        using var darkLarge = Large(dark, Dark);
        using var result = Cv2.ImDecode(jpeg, ImreadModes.Color);
        _inspector!.Inspect(sourceName,
            new PipelineImages(original, alpha, plainLarge, darkLarge, result, stats, roll));
    }

    public void Dispose()
    {
        _detector.Dispose();
        _matting.Dispose();
        _landmarks?.Dispose();
    }
}
