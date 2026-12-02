using EOkulStudio.Core.Imaging;
using OpenCvSharp;

namespace EOkulStudio.Imaging;

/// <summary>Dosya içeriğini yönü düzeltilmiş, 8 bit, 3 kanallı (BGR) görüntüye çevirir.</summary>
public static class ImageDecoder
{
    /// <summary>Tam boyutta açılacak JPEG'in en çok piksel sayısı; fazlası bellek tükettiği için bozuk sayılır.</summary>
    private const long MaxPixels = 100_000_000;

    /// <param name="minSide">
    /// Verilirse büyük JPEG, uzun kenarı bundan küçük olmayacak şekilde küçültülerek (daha hızlı) açılabilir.
    /// </param>
    /// <exception cref="InvalidDataException">İçerik okunabilen bir görüntü değil.</exception>
    public static Mat Decode(byte[] content, int? minSide = null)
    {
        ArgumentNullException.ThrowIfNull(content);
        if (content.Length == 0) throw new InvalidDataException("Dosya boş.");

        var jpeg = content.Length > 2 && content[0] == 0xFF && content[1] == 0xD8;
        // JPEG'de yön elle uygulanır; diğerleri saydamlık korunarak açılır.
        var flags = jpeg ? ImreadModes.Color | ImreadModes.IgnoreOrientation : ImreadModes.Unchanged;

        if (jpeg && JpegFile.ReadSize(content) is { } size)
        {
            var longest = Math.Max(size.Width, size.Height);
            if (minSide is { } wanted && longest / 2 >= wanted)
            {
                flags = (longest / 8 >= wanted ? ImreadModes.ReducedColor8
                    : longest / 4 >= wanted ? ImreadModes.ReducedColor4
                    : ImreadModes.ReducedColor2) | ImreadModes.IgnoreOrientation;
            }
            else if ((long)size.Width * size.Height > MaxPixels)
            {
                throw new InvalidDataException("Görüntü çok büyük.");
            }
        }

        // Her adım yeni bir görüntü üretirse öncekini bırakır; üretmezse (zaten 8 bit BGR, yön 1) aynı nesne kalır.
        var current = Cv2.ImDecode(content, flags);
        try
        {
            if (current.Empty() || current.Width < 1 || current.Height < 1)
                throw new InvalidDataException("Görüntü okunamadı.");

            current = Replace(current, ToBgr(current));
            // TIFF yönünü çözücü kendisi uygular; ExifOrientation bu tür için 1 döndürür.
            current = Replace(current, Orient(current, ExifOrientation.Read(content)));

            var result = current;
            current = null!;
            return result;
        }
        finally
        {
            current?.Dispose();
        }
    }

    private static Mat Replace(Mat old, Mat next)
    {
        if (!ReferenceEquals(old, next)) old.Dispose();
        return next;
    }

    /// <returns>Zaten 8 bit BGR ise <paramref name="raw"/>'ın kendisi, değilse yeni görüntü.</returns>
    private static Mat ToBgr(Mat raw)
    {
        var eight = raw;
        var ownsEight = false;
        switch (raw.Depth())
        {
            case MatType.CV_8U:
                break;
            case MatType.CV_16U:
                eight = new Mat();
                ownsEight = true;
                raw.ConvertTo(eight, MatType.CV_8U, 1.0 / 257.0);
                break;
            default:
                throw new InvalidDataException("Desteklenmeyen renk derinliği.");
        }

        try
        {
            switch (eight.Channels())
            {
                case 3:
                    ownsEight = false;
                    return eight;
                case 1:
                    var gray = new Mat();
                    Cv2.CvtColor(eight, gray, ColorConversionCodes.GRAY2BGR);
                    return gray;
                case 4:
                    var composite = new Mat();
                    CompositeOnWhite(eight, composite);
                    return composite;
                default:
                    throw new InvalidDataException("Desteklenmeyen kanal sayısı.");
            }
        }
        finally
        {
            if (ownsEight) eight.Dispose();
        }
    }

    /// <summary>Saydam bölgeler beyaz zemine oturtulur.</summary>
    private static void CompositeOnWhite(Mat bgra, Mat result)
    {
        bgra.GetArray(out Vec4b[] source);
        var target = new Vec3b[source.Length];
        for (var i = 0; i < source.Length; i++)
        {
            var pixel = source[i];
            int alpha = pixel.Item3, rest = 255 - alpha;
            target[i] = new Vec3b(
                (byte)((pixel.Item0 * alpha + 255 * rest + 127) / 255),
                (byte)((pixel.Item1 * alpha + 255 * rest + 127) / 255),
                (byte)((pixel.Item2 * alpha + 255 * rest + 127) / 255));
        }
        result.Create(bgra.Rows, bgra.Cols, MatType.CV_8UC3);
        result.SetArray(target);
    }

    /// <returns>Yönü düzeltilmiş yeni görüntü; yön zaten doğruysa <paramref name="image"/>'ın kendisi.</returns>
    private static Mat Orient(Mat image, int orientation)
    {
        if (orientation is < 2 or > 8) return image;

        var result = new Mat();
        switch (orientation)
        {
            case 2:
                Cv2.Flip(image, result, FlipMode.Y);
                break;
            case 3:
                Cv2.Rotate(image, result, RotateFlags.Rotate180);
                break;
            case 4:
                Cv2.Flip(image, result, FlipMode.X);
                break;
            case 5:
                Cv2.Transpose(image, result);
                break;
            case 6:
                Cv2.Rotate(image, result, RotateFlags.Rotate90Clockwise);
                break;
            case 7:
                using (var transposed = new Mat())
                {
                    Cv2.Transpose(image, transposed);
                    Cv2.Rotate(transposed, result, RotateFlags.Rotate180);
                }
                break;
            case 8:
                Cv2.Rotate(image, result, RotateFlags.Rotate90Counterclockwise);
                break;
        }
        return result;
    }
}
