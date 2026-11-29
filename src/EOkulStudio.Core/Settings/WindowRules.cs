using EOkulStudio.Core.Cropping;

namespace EOkulStudio.Core.Settings;

/// <summary>Hatırlanan pencere konumunun hâlâ kullanılabilir olup olmadığı.</summary>
public static class WindowRules
{
    private const double MinVisible = 120;

    /// <param name="screen">Tüm ekranları saran alan.</param>
    /// <returns>Uygulanabilecek konum; kayıt yoksa, bozuksa veya ekran dışında kaldıysa null.</returns>
    public static WindowPlacement? Fit(WindowPlacement? saved, RectD screen, double minWidth, double minHeight)
    {
        if (saved is null) return null;
        double[] values = [saved.Left, saved.Top, saved.Width, saved.Height];
        if (!values.All(double.IsFinite) || screen.Width <= 0 || screen.Height <= 0) return null;

        var width = Math.Clamp(saved.Width, minWidth, Math.Max(minWidth, screen.Width));
        var height = Math.Clamp(saved.Height, minHeight, Math.Max(minHeight, screen.Height));
        var visibleX = Math.Min(saved.Left + width, screen.Right) - Math.Max(saved.Left, screen.Left);
        // Başlık çubuğu ekranda kalmalı; yoksa pencere taşınamaz.
        var titleVisible = saved.Top >= screen.Top - 8 && saved.Top <= screen.Bottom - MinVisible / 3;
        if (visibleX < MinVisible || !titleVisible) return null;
        return saved with { Width = width, Height = height };
    }
}
