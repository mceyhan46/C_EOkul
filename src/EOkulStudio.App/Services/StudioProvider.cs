using EOkulStudio.Core.Processing;

namespace EOkulStudio.Desktop.Services;

/// <summary>
/// Modeller ilk gerektiğinde, arayüzü bekletmeden bir kez yüklenir. Yükleme başarısız olursa sonraki istekte
/// yeniden denenir.
/// </summary>
public sealed class StudioProvider(Func<IPhotoStudio> create) : IDisposable
{
    private readonly Lock _gate = new();
    private Task<IPhotoStudio>? _studio;
    private bool _disposed;

    public Task<IPhotoStudio> GetAsync()
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_studio is null or { IsFaulted: true } or { IsCanceled: true }) _studio = Task.Run(create);
            return _studio;
        }
    }

    public void Dispose()
    {
        Task<IPhotoStudio>? studio;
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            studio = _studio;
        }
        if (studio is { IsCompletedSuccessfully: true }) (studio.Result as IDisposable)?.Dispose();
    }
}
