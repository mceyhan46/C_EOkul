using EOkulStudio.Core.Cropping;
using EOkulStudio.Core.Imaging;
using EOkulStudio.Core.Results;
using OpenCvSharp;

namespace EOkulStudio.Imaging;

/// <param name="Face">Tek yüz bulunduysa verisi (görüntü koordinatında).</param>
/// <param name="Problem">Yüz yoksa veya birden fazlaysa nedeni.</param>
public sealed record FaceResult(FaceData? Face, IssueCode? Problem);

/// <summary>Fotoğraftaki yüzü bulur ve baş eğimini ölçer.</summary>
/// <param name="landmarks">
/// Eğim ölçümünde kullanılan yüz noktası modeli. Yoksa veya model yüzü göremezse eğim yüz bulucunun noktalarından
/// ölçülür (daha az doğru).
/// </param>
public sealed class FaceAnalyzer(FaceDetector detector, FaceLandmarker? landmarks = null)
{
    /// <summary>İlk aramada kabul edilen en düşük güven.</summary>
    public const float AcceptScore = 0.6f;

    /// <summary>En büyük yüzün bu oranından dar yüzler (arkadaki afiş vb.) sayılmaz.</summary>
    public const double IgnoreSmallerThan = 0.35;

    private const double ProbeFaceSide = 160;

    /// <summary>Yüz noktası örneği alınmadan önce yüzün küçültüldüğü boyut (en küçük örnek girişe yakın olur).</summary>
    private const double LandmarkFaceSide = 180;

    public FaceResult Find(Mat image, CancellationToken cancellationToken = default)
    {
        var faces = Locate(image);
        if (faces.Count == 0) return new FaceResult(null, IssueCode.NoFace);
        if (faces.Count > 1) return new FaceResult(null, IssueCode.MultipleFaces);

        return new FaceResult(Measure(image, faces[0], cancellationToken), null);
    }

    /// <summary>Sayılan yüzler, soldan sağa. Eğim ölçümü yapılmaz.</summary>
    public IReadOnlyList<DetectedFace> Locate(Mat image)
    {
        ArgumentNullException.ThrowIfNull(image);
        var faces = Search(image, 640);
        // Çok yakın çekimde yüz büyük girişte kaçabilir.
        if (faces.Count == 0) faces = Search(image, 320);
        if (faces.Count == 0) return faces;

        var widest = faces.Max(f => f.Box.Width);
        return faces
            .Where(f => f.Box.Width >= IgnoreSmallerThan * widest)
            .OrderBy(f => f.Box.Center.X)
            .ToList();
    }

    private List<DetectedFace> Search(Mat image, int size) =>
        detector.Detect(image, size).Where(f => f.Score >= AcceptScore).ToList();

    /// <summary>Bulunan yüzün eğimini ölçer; kutu ve noktaları dikleştirilmiş örnekten yeniden alır.</summary>
    public FaceData Measure(Mat image, DetectedFace face, CancellationToken cancellationToken = default)
    {
        var center = face.Box.Center;
        var side = Math.Max(face.Box.Width, face.Box.Height);
        var shrink = Math.Min(1.0, ProbeFaceSide / side);

        using var small = new Mat();
        if (shrink < 1) Cv2.Resize(image, small, default, shrink, shrink, InterpolationFlags.Area);
        else image.CopyTo(small);

        DetectedFace? Probe(RollProbe probe)
        {
            var sampleSide = side * shrink * probe.Scale;
            var pivot = new Point2f((float)(center.X * shrink), (float)(center.Y * shrink));
            using var matrix = Cv2.GetRotationMatrix2D(pivot, probe.AngleDegrees, probe.Size / sampleSide);
            matrix.Set(0, 2, matrix.Get<double>(0, 2) + probe.Size / 2.0 - pivot.X);
            matrix.Set(1, 2, matrix.Get<double>(1, 2) + probe.Size / 2.0 - pivot.Y);

            using var sample = new Mat();
            Cv2.WarpAffine(small, sample, matrix, new Size(probe.Size, probe.Size),
                InterpolationFlags.Linear, BorderTypes.Replicate);
            if (probe.Mirrored) Cv2.Flip(sample, sample, FlipMode.Y);

            // Karenin ortasındaki yüz aranır; komşu yüzler karışmasın.
            return detector.DetectSquare(sample)
                .Where(f => Math.Abs(f.Box.Center.X - probe.Size / 2.0) < 0.2 * probe.Size)
                .MaxBy(f => f.Box.Width * f.Box.Height);
        }

        var roll = MeasureWithLandmarks(image, face, cancellationToken)
                   ?? RollEstimator.Estimate(probe => Probe(probe)?.Points, cancellationToken);

        // Dikleştirilmiş örnekte son bir arama: kutu ve noktalar eğik fotoğraftakinden daha doğrudur.
        var upright = new RollProbe(2.5, 320, roll, false);
        if (Probe(upright) is not { } found)
            return new FaceData(face.Box, face.Points[0], face.Points[1], face.Points[2], roll);

        PointD Back(PointD point) => RollEstimator.ToSource(point, upright, center, side);
        var scale = side * upright.Scale / upright.Size;
        var middle = Back(found.Box.Center);
        double width = found.Box.Width * scale, height = found.Box.Height * scale;
        return new FaceData(
            new RectD(middle.X - width / 2, middle.Y - height / 2, width, height),
            Back(found.Points[0]), Back(found.Points[1]), Back(found.Points[2]), roll);
    }

    private double? MeasureWithLandmarks(Mat image, DetectedFace face, CancellationToken cancellationToken)
    {
        if (landmarks is null) return null;

        var center = face.Box.Center;
        var side = Math.Max(face.Box.Width, face.Box.Height);

        // En büyük örnek döndürüldüğünde de sığacak bölge; büyük fotoğrafın tamamı küçültülmez.
        var reach = side * 1.5;
        var left = Math.Clamp((int)(center.X - reach), 0, image.Width - 1);
        var top = Math.Clamp((int)(center.Y - reach), 0, image.Height - 1);
        var width = Math.Clamp((int)Math.Ceiling(center.X + reach) - left, 1, image.Width - left);
        var height = Math.Clamp((int)Math.Ceiling(center.Y + reach) - top, 1, image.Height - top);

        var shrink = Math.Min(1.0, LandmarkFaceSide / side);
        using var view = new Mat(image, new Rect(left, top, width, height));
        using var small = new Mat();
        if (shrink < 1) Cv2.Resize(view, small, default, shrink, shrink, InterpolationFlags.Area);
        else view.CopyTo(small);

        var pivot = new Point2f((float)((center.X - left) * shrink), (float)((center.Y - top) * shrink));
        const int size = FaceLandmarker.Size;

        return LandmarkRoll.Estimate((scale, angle) =>
        {
            using var matrix = Cv2.GetRotationMatrix2D(pivot, angle, size / (side * shrink * scale));
            matrix.Set(0, 2, matrix.Get<double>(0, 2) + size / 2.0 - pivot.X);
            matrix.Set(1, 2, matrix.Get<double>(1, 2) + size / 2.0 - pivot.Y);
            using var sample = new Mat();
            Cv2.WarpAffine(small, sample, matrix, new Size(size, size),
                InterpolationFlags.Linear, BorderTypes.Replicate);
            return landmarks.EyeLine(sample);
        }, cancellationToken);
    }
}
