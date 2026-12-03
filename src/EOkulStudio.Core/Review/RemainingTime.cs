namespace EOkulStudio.Core.Review;

/// <summary>Kalan süre tahmini.</summary>
public static class RemainingTime
{
    /// <summary>Bundan az fotoğraf işlenmişken tahmin verilmez.</summary>
    public const int MinSamples = 3;

    /// <param name="processed">Gerçekten işlenen (atlanmayan) fotoğraf sayısı.</param>
    /// <param name="remaining">Kalan fotoğraf sayısı.</param>
    /// <param name="elapsed">İşlemin başından beri geçen süre.</param>
    public static TimeSpan? Estimate(int processed, int remaining, TimeSpan elapsed)
    {
        if (processed < MinSamples || remaining < 0 || elapsed <= TimeSpan.Zero) return null;
        return elapsed / processed * remaining;
    }

    public static string Describe(TimeSpan? remaining)
    {
        if (remaining is not { } value) return "Kalan süre hesaplanıyor";
        var seconds = value.TotalSeconds;
        if (seconds < 5) return "Birkaç saniye kaldı";
        if (seconds < 57.5) return $"Kalan süre: yaklaşık {(int)Math.Round(seconds / 5) * 5} sn";
        var minutes = Math.Max(1, (int)Math.Round(seconds / 60));
        if (minutes < 60) return $"Kalan süre: yaklaşık {minutes} dk";
        return $"Kalan süre: yaklaşık {minutes / 60} sa {minutes % 60} dk";
    }

    /// <summary>Geçen süre: "45 sn", "3 dk 5 sn".</summary>
    public static string Elapsed(TimeSpan time)
    {
        var seconds = (long)Math.Max(0, Math.Round(time.TotalSeconds));
        return seconds < 60 ? $"{seconds} sn" : $"{seconds / 60} dk {seconds % 60} sn";
    }
}
