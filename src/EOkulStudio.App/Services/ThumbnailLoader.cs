using System.IO;
using EOkulStudio.Core.Processing;
using EOkulStudio.Core.Review;
using EOkulStudio.Infrastructure;

namespace EOkulStudio.Desktop.Services;

/// <summary>
/// Küçük resimleri arka planda açar ve sınırlı sayıda saklar: bellek fotoğraf sayısıyla büyümez.
/// </summary>
public sealed class ThumbnailLoader(StudioProvider studio, Action<string, Exception>? onError = null)
{
    public const int SmallSide = 200;
    public const int LargeSide = 900;

    private readonly LruCache<(string, int), PixelImage> _small = new(240);
    private readonly LruCache<(string, int), PixelImage> _large = new(6);
    private readonly SemaphoreSlim _slots = new(2);

    private LruCache<(string, int), PixelImage> CacheFor(int side) => side > SmallSide ? _large : _small;

    public PixelImage? Peek(string path, int side) =>
        CacheFor(side).TryGet((path, side), out var image) ? image : null;

    /// <returns>Dosya yoksa veya açılamıyorsa null.</returns>
    public async Task<PixelImage?> LoadAsync(string path, int side)
    {
        if (Peek(path, side) is { } cached) return cached;
        try
        {
            var service = await studio.GetAsync();
            await _slots.WaitAsync();
            try
            {
                var image = await Task.Run(() =>
                {
                    if (!File.Exists(path)) return null;
                    using var content = new MemoryStream();
                    // Dosya çözülmeden kapatılır: açık kalırsa çıktının üzerine yazılamaz.
                    using (var stream = SourceFiles.OpenRead(path)) stream.CopyTo(content);
                    return service.Thumbnail(content.ToArray(), side);
                });
                if (image is not null) CacheFor(side).Set((path, side), image);
                return image;
            }
            finally
            {
                _slots.Release();
            }
        }
        catch (Exception ex)
        {
            // Küçük resim gösterilemezse işlem etkilenmez.
            onError?.Invoke(path, ex);
            return null;
        }
    }

    /// <summary>Dosya yeniden yazıldığında eski görüntüsü unutulur.</summary>
    public void Forget(string path)
    {
        _small.Remove((path, SmallSide));
        _large.Remove((path, LargeSide));
    }
}
