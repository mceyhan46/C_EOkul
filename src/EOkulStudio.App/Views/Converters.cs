using System.Globalization;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using EOkulStudio.Core.Processing;

namespace EOkulStudio.Desktop.Views;

/// <summary><see cref="PixelImage"/> değerini WPF görüntüsüne çevirir.</summary>
public sealed class PictureConverter : IValueConverter
{
    // Aynı görüntü bir kez çevrilir; görüntü bırakılınca çevrilmiş hali de bırakılır.
    private static readonly ConditionalWeakTable<PixelImage, BitmapSource> Converted = new();

    public static BitmapSource ToBitmap(PixelImage image) => Converted.GetValue(image, static source =>
    {
        var bitmap = BitmapSource.Create(
            source.Width, source.Height, 96, 96, PixelFormats.Bgr24, null, source.Bgr, source.Width * 3);
        bitmap.Freeze();
        return bitmap;
    });

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is PixelImage image ? ToBitmap(image) : null;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>Değer doğruysa öğe gizlenir.</summary>
public sealed class HiddenWhenTrueConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is true ? Visibility.Collapsed : Visibility.Visible;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
