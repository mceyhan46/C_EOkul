using EOkulStudio.Core.Results;

namespace EOkulStudio.Core.Review;

[Flags]
public enum StatusFilter
{
    None = 0,
    NeedsReview = 1,
    Failed = 2,
    Success = 4,
    All = NeedsReview | Failed | Success,
}

/// <summary>Sonuç listesindeki süzgeç düğmelerinin kuralları.</summary>
public static class ResultFilters
{
    public static StatusFilter Of(PhotoStatus status) => status switch
    {
        PhotoStatus.Success => StatusFilter.Success,
        PhotoStatus.NeedsReview => StatusFilter.NeedsReview,
        _ => StatusFilter.Failed,
    };

    public static bool Matches(StatusFilter filter, PhotoStatus status) => (filter & Of(status)) != 0;

    /// <summary>İlk açılışta sorunlu fotoğraflar seçilidir; sorun yoksa tümü.</summary>
    public static StatusFilter Initial(int needsReview, int failed) =>
        needsReview + failed > 0 ? StatusFilter.NeedsReview | StatusFilter.Failed : StatusFilter.All;

    /// <summary>
    /// "Tümü" seçiliyken bir düğme yalnız onu gösterir; sonrasında düğmeler tek tek açılıp kapanır.
    /// Hiçbiri kalmazsa tümüne dönülür.
    /// </summary>
    public static StatusFilter Toggle(StatusFilter current, StatusFilter clicked)
    {
        if (clicked == StatusFilter.All) return StatusFilter.All;
        if (current == StatusFilter.All) return clicked;
        var next = current ^ clicked;
        return next == StatusFilter.None ? StatusFilter.All : next;
    }
}
