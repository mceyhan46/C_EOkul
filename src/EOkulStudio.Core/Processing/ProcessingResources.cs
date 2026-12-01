namespace EOkulStudio.Core.Processing;

/// <param name="Workers">Aynı anda işlenen fotoğraf sayısı.</param>
/// <param name="ModelThreads">Her model çalıştırmasının kullandığı iş parçacığı sayısı.</param>
public readonly record struct ProcessingResources(int Workers, int ModelThreads)
{
    public const int MaxWorkers = 2;

    /// <summary>Çekirdekleri paralel fotoğraflarla model iş parçacıkları arasında paylaştırır.</summary>
    /// <remarks>
    /// Arka plan modeli çalıştırmaları sıraya alınır; aynı anda açık tutulan her fotoğraf bellek kullanımını artırır.
    /// 8 GB bellekli bilgisayarlar düşünülerek kendiliğinden en çok <see cref="MaxWorkers"/> fotoğraf işlenir.
    /// </remarks>
    public static ProcessingResources For(int processorCount, int? requestedWorkers = null)
    {
        var cores = Math.Max(1, processorCount);
        var workers = requestedWorkers is { } requested
            ? Math.Clamp(requested, 1, 16)
            : Math.Clamp(cores / 2, 1, MaxWorkers);
        return new ProcessingResources(workers, Math.Max(1, cores / workers));
    }
}
