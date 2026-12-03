namespace EOkulStudio.Core.Cropping;

/// <summary>
/// Elle kırpma düzeltmenin kuralları. Çerçevenin oranı her zaman hedef orandır; kaynak sabit durur,
/// çerçeve taşınır, büyütülür ve döndürülür.
/// </summary>
public static class FrameEditor
{
    /// <summary>Tekerleğin veya yakınlaştırma düğmesinin bir adımı.</summary>
    public const double ZoomStep = 1.05;

    /// <summary>Döndürmenin bir adımı (derece).</summary>
    public const double RotateStep = 0.5;

    public const double MaxAngle = 45;

    /// <summary>Ok tuşu adımı (çerçeve yüksekliğinin oranı); Shift ile büyük adım.</summary>
    public const double SmallNudge = 0.005;

    public const double LargeNudge = 0.03;

    private const double MinHeight = 40;

    /// <summary>Yüz yokken başlangıç çerçevesi: ortada, görüntüye sığan en büyük alanın %90'ı.</summary>
    public static RotatedCrop Default(int sourceWidth, int sourceHeight, CropRules rules)
    {
        CheckSize(sourceWidth, sourceHeight);
        var ratio = rules.Normalized().Ratio;
        var height = 0.9 * Math.Min(sourceHeight, sourceWidth / ratio);
        return new RotatedCrop(sourceWidth / 2.0, sourceHeight / 2.0, height * ratio, height, 0);
    }

    /// <summary>Çerçeveyi kaynak pikseli cinsinden taşır; merkez görüntünün içinde kalır.</summary>
    public static RotatedCrop Move(RotatedCrop crop, double dx, double dy, int sourceWidth, int sourceHeight)
    {
        CheckSize(sourceWidth, sourceHeight);
        return crop with
        {
            CenterX = Math.Clamp(crop.CenterX + dx, 0, sourceWidth),
            CenterY = Math.Clamp(crop.CenterY + dy, 0, sourceHeight),
        };
    }

    /// <param name="directionX">-1 sola, 1 sağa.</param>
    /// <param name="directionY">-1 yukarı, 1 aşağı.</param>
    public static RotatedCrop Nudge(
        RotatedCrop crop, int directionX, int directionY, bool large, int sourceWidth, int sourceHeight)
    {
        var step = crop.Height * (large ? LargeNudge : SmallNudge);
        return Move(crop, directionX * step, directionY * step, sourceWidth, sourceHeight);
    }

    /// <summary>
    /// <paramref name="factor"/> 1'den büyükse yakınlaştırır (çerçeve küçülür). <paramref name="anchor"/>
    /// noktasının çerçeve içindeki yeri değişmez.
    /// </summary>
    public static RotatedCrop Zoom(RotatedCrop crop, double factor, PointD anchor, int sourceWidth, int sourceHeight)
    {
        CheckSize(sourceWidth, sourceHeight);
        if (!double.IsFinite(factor) || factor <= 0) return crop;
        var largest = 3.0 * Math.Max(sourceWidth, sourceHeight);
        var height = Math.Clamp(crop.Height / factor, Math.Min(MinHeight, crop.Height), Math.Max(largest, crop.Height));
        var applied = crop.Height / height;
        var zoomed = crop with
        {
            CenterX = anchor.X + (crop.CenterX - anchor.X) / applied,
            CenterY = anchor.Y + (crop.CenterY - anchor.Y) / applied,
            Height = height,
            Width = crop.Width / applied,
        };
        return Move(zoomed, 0, 0, sourceWidth, sourceHeight);
    }

    /// <summary>Merkez çevresinde döndürür.</summary>
    public static RotatedCrop Rotate(RotatedCrop crop, double degrees) =>
        WithAngle(crop, crop.AngleDegrees + degrees);

    public static RotatedCrop WithAngle(RotatedCrop crop, double degrees) =>
        double.IsFinite(degrees) ? crop with { AngleDegrees = Math.Clamp(degrees, -MaxAngle, MaxAngle) } : crop;

    /// <summary>Kılavuz çizgilerinin çerçeve içindeki yüksekliği (0 üst, 1 alt).</summary>
    public static (double HeadTop, double Eyes, double Chin) Guides(CropRules rules)
    {
        rules = rules.Normalized();
        var top = rules.TopGap;
        var chin = 1 - rules.BottomGap;
        return (top, (top + chin) / 2, chin);
    }

    /// <summary>
    /// Kılavuzlara oturtulmuş bir başın yüz verisi. Yüz bulunamayan fotoğrafta arka plan temizliğine
    /// kişinin yerini bildirir.
    /// </summary>
    public static FaceData FaceFor(RotatedCrop crop, CropRules rules)
    {
        var (headTop, eyes, chin) = Guides(rules);
        var head = chin - headTop;
        // Yüz kutusu alından çeneye uzanır; saç payı üstte kalır.
        var top = headTop + 0.2 * head;
        var height = (chin - top) * crop.Height;
        var width = Math.Min(0.8 * height, 0.8 * crop.Width);
        var center = crop.ToSource(0.5, (top + chin) / 2);
        var offset = 0.2 * width / crop.Width;
        return new FaceData(
            new RectD(center.X - width / 2, center.Y - height / 2, width, height),
            crop.ToSource(0.5 - offset, eyes),
            crop.ToSource(0.5 + offset, eyes),
            Roll: crop.AngleDegrees);
    }

    /// <summary>
    /// Çerçevenin içinde merkezi bulunan yüzlerden kılavuzlara en yakını; hiçbiri içeride değilse null.
    /// </summary>
    public static FaceData? ChooseFace(IReadOnlyList<FaceData> faces, RotatedCrop crop, CropRules rules)
    {
        ArgumentNullException.ThrowIfNull(faces);
        var expected = FaceFor(crop, rules).Box.Center;
        return faces
            .Where(face => Contains(crop, face.Box.Center))
            .OrderBy(face => Distance(face.Box.Center, expected))
            .FirstOrDefault();
    }

    public static bool Contains(RotatedCrop crop, PointD point)
    {
        var upright = point.RotateAround(crop.Center, -crop.AngleDegrees);
        return Math.Abs(upright.X - crop.CenterX) <= crop.Width / 2
               && Math.Abs(upright.Y - crop.CenterY) <= crop.Height / 2;
    }

    private static double Distance(PointD a, PointD b) =>
        (a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y);

    private static void CheckSize(int width, int height)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
    }
}
