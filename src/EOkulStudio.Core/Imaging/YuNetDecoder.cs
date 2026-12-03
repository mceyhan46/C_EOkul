using EOkulStudio.Core.Cropping;

namespace EOkulStudio.Core.Imaging;

/// <param name="Box">Yüz kutusu.</param>
/// <param name="Points">Göz, göz, burun ucu, ağız köşesi, ağız köşesi.</param>
public sealed record DetectedFace(RectD Box, IReadOnlyList<PointD> Points, float Score);

/// <summary>Modelin bir ölçekteki ham çıktısı; her dizide ızgara hücresi başına satır satır değerler.</summary>
/// <param name="Stride">Izgara hücresinin piksel boyutu.</param>
/// <param name="Class">Hücre başına 1 değer.</param>
/// <param name="Objectness">Hücre başına 1 değer.</param>
/// <param name="Boxes">Hücre başına 4 değer.</param>
/// <param name="Points">Hücre başına 10 değer.</param>
public sealed record YuNetLevel(int Stride, float[] Class, float[] Objectness, float[] Boxes, float[] Points);

/// <summary>
/// YuNet yüz bulucunun ham çıktısını yüzlere çevirir. Hesap OpenCV'nin FaceDetectorYN sınıfıyla aynıdır;
/// böylece OpenCV'nin dnn ve objdetect modülleri pakete girmez.
/// </summary>
public static class YuNetDecoder
{
    private const int PointCount = 5;

    /// <param name="width">Modele verilen girişin genişliği (32'nin katı).</param>
    /// <param name="height">Modele verilen girişin yüksekliği (32'nin katı).</param>
    /// <returns>Güveni yüksekten düşüğe yüzler; üst üste binenlerden yalnız en güvenlisi kalır.</returns>
    public static IReadOnlyList<DetectedFace> Decode(
        IReadOnlyList<YuNetLevel> levels, int width, int height, float minScore, float overlapLimit, int topCount)
    {
        ArgumentNullException.ThrowIfNull(levels);
        var found = new List<DetectedFace>();
        foreach (var level in levels)
        {
            if (level.Stride <= 0) throw new InvalidDataException("Yüz bulucunun adım değeri geçersiz.");
            int columns = width / level.Stride, rows = height / level.Stride, cells = columns * rows;
            if (level.Class.Length != cells || level.Objectness.Length != cells ||
                level.Boxes.Length != 4 * cells || level.Points.Length != 2 * PointCount * cells)
                throw new InvalidDataException("Yüz bulucunun çıktı boyutu beklenenden farklı.");

            for (var cell = 0; cell < cells; cell++)
            {
                var score = MathF.Sqrt(
                    Math.Clamp(level.Class[cell], 0f, 1f) * Math.Clamp(level.Objectness[cell], 0f, 1f));
                if (!(score >= minScore)) continue;

                int column = cell % columns, row = cell / columns;
                float stride = level.Stride;
                var b = 4 * cell;
                var centerX = (column + level.Boxes[b]) * stride;
                var centerY = (row + level.Boxes[b + 1]) * stride;
                var boxWidth = MathF.Exp(level.Boxes[b + 2]) * stride;
                var boxHeight = MathF.Exp(level.Boxes[b + 3]) * stride;

                var points = new PointD[PointCount];
                for (var p = 0; p < PointCount; p++)
                {
                    var o = 2 * PointCount * cell + 2 * p;
                    points[p] = new PointD((level.Points[o] + column) * stride, (level.Points[o + 1] + row) * stride);
                }

                found.Add(new DetectedFace(
                    new RectD(centerX - boxWidth / 2, centerY - boxHeight / 2, boxWidth, boxHeight), points, score));
            }
        }

        var kept = new List<DetectedFace>();
        foreach (var face in found.OrderByDescending(f => f.Score).Take(topCount))
        {
            if (kept.All(other => Overlap(face.Box, other.Box) <= overlapLimit)) kept.Add(face);
        }
        return kept;
    }

    /// <summary>Kesişimin birleşime oranı; OpenCV gibi tam sayıya kırpılmış kutularla.</summary>
    private static double Overlap(RectD a, RectD b)
    {
        int ax = (int)a.Left, ay = (int)a.Top, aw = (int)a.Width, ah = (int)a.Height;
        int bx = (int)b.Left, by = (int)b.Top, bw = (int)b.Width, bh = (int)b.Height;
        var width = Math.Max(0, Math.Min(ax + aw, bx + bw) - Math.Max(ax, bx));
        var height = Math.Max(0, Math.Min(ay + ah, by + bh) - Math.Max(ay, by));
        double common = (double)width * height;
        var union = (double)aw * ah + (double)bw * bh - common;
        return union > 0 ? common / union : 0;
    }
}
