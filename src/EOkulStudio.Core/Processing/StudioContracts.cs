using EOkulStudio.Core.Cropping;

namespace EOkulStudio.Core.Processing;

/// <summary>Ekranda gösterilecek görüntü: satır sıralı 8 bit BGR.</summary>
public sealed record PixelImage(int Width, int Height, byte[] Bgr);

/// <summary>
/// Bir fotoğrafın elle düzeltme oturumu. Aynı anda tek iş parçacığından kullanılır.
/// Koordinatlar yön düzeltmesi uygulanmış kaynak pikselidir.
/// </summary>
public interface IEditSession : IDisposable
{
    int Width { get; }
    int Height { get; }

    /// <summary>Kaynağın ekranda gösterilecek küçültülmüş hali.</summary>
    PixelImage Display { get; }

    /// <summary>Bulunan yüzlerin kutuları, soldan sağa.</summary>
    IReadOnlyList<RectD> Faces { get; }

    /// <summary>Seçilen yüz için programın kendi kırpması.</summary>
    RotatedCrop AutoCrop(int face, CancellationToken cancellationToken = default);

    /// <summary>
    /// Önizleme ve çıktıda arka plan temizlensin mi? Başlangıç değeri oturum açılırken verilen ayardır.
    /// </summary>
    bool RemoveBackground { get; set; }

    /// <summary>Çerçevenin çıktı boyutundaki önizlemesi; temizleme istenip arka plan ayrılamıyorsa null.</summary>
    PixelImage? Preview(RotatedCrop crop, CancellationToken cancellationToken = default);

    /// <summary>Çerçeveden kaydedilecek çıktıyı üretir.</summary>
    PipelineResult Render(RotatedCrop crop, CancellationToken cancellationToken = default);
}

/// <summary>Otomatik işleme ve arayüzün ihtiyaç duyduğu görüntü işlemleri.</summary>
public interface IPhotoStudio : IPhotoPipeline
{
    /// <exception cref="InvalidDataException">Dosya görüntü olarak açılamadı.</exception>
    IEditSession Open(byte[] source, PipelineOptions options, CancellationToken cancellationToken = default);

    /// <summary>Uzun kenarı en çok <paramref name="maxSide"/> olan küçük resim; açılamıyorsa null.</summary>
    PixelImage? Thumbnail(byte[] image, int maxSide);
}
