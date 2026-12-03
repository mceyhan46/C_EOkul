using EOkulStudio.Core.Cropping;

namespace EOkulStudio.Core.Imaging;

/// <summary>
/// Yüzün çevresinden alınan kare örnekte (kenar = yüz boyutu × <paramref name="scale"/>,
/// <paramref name="angleDegrees"/> kadar geri döndürülmüş) kalan göz çizgisi eğimini ölçer.
/// </summary>
/// <returns>Model örnekte yüz görmediyse null.</returns>
public delegate double? ProbeResidual(double scale, double angleDegrees);

/// <summary>Yüz noktası modeliyle baş eğimi: kalan eğim sıfıra yaklaşana kadar ölçüm yinelenir.</summary>
public static class LandmarkRoll
{
    public const int MaxIterations = 4;

    public const double Tolerance = 0.3;

    // MediaPipe yüz ağında göz köşelerinin sıra numaraları (görüntüde soldaki ve sağdaki göz).
    private const int LeftEyeOuter = 33, LeftEyeInner = 133, RightEyeInner = 362, RightEyeOuter = 263;

    /// <summary>Örnek kenarının yüz boyutuna oranları; ölçümlerin ortalaması alınır.</summary>
    public static IReadOnlyList<double> Scales { get; } = [1.4, 1.5, 1.65];

    /// <returns>Derece, saat yönü pozitif. Model yüzü hiç görmediyse null.</returns>
    public static double? Estimate(ProbeResidual measure, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(measure);
        double? total = null;
        for (var iteration = 0; iteration < MaxIterations; iteration++)
        {
            var sum = 0.0;
            var count = 0;
            foreach (var scale in Scales)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (measure(scale, total ?? 0) is not { } residual) continue;
                sum += residual;
                count++;
            }
            if (count == 0) break;

            var step = sum / count;
            total = Math.Clamp((total ?? 0) + step, -RollEstimator.MaxRoll, RollEstimator.MaxRoll);
            if (Math.Abs(step) < Tolerance) break;
        }
        return total;
    }

    /// <summary>İki gözün orta noktalarını birleştiren çizginin eğimi (derece, saat yönü pozitif).</summary>
    /// <param name="landmarks">Art arda x, y, z üçlüleri.</param>
    public static double EyeLine(ReadOnlySpan<float> landmarks)
    {
        if (landmarks.Length < 3 * (RightEyeInner + 1))
            throw new ArgumentException("Yüz noktası sayısı beklenenden az.", nameof(landmarks));

        var left = Middle(landmarks, LeftEyeOuter, LeftEyeInner);
        var right = Middle(landmarks, RightEyeInner, RightEyeOuter);
        return Math.Atan2(right.Y - left.Y, right.X - left.X) * 180.0 / Math.PI;
    }

    private static PointD Middle(ReadOnlySpan<float> landmarks, int first, int second) =>
        new((landmarks[3 * first] + landmarks[3 * second]) / 2.0,
            (landmarks[3 * first + 1] + landmarks[3 * second + 1]) / 2.0);
}
