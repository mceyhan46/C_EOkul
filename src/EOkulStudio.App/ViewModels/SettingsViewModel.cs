using System.Globalization;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using EOkulStudio.Core.Files;
using EOkulStudio.Core.Settings;
using EOkulStudio.Desktop.Services;

namespace EOkulStudio.Desktop.ViewModels;

/// <summary>Ayarlar. Değişiklikler yalnız "Kaydet" ile uygulanır.</summary>
public sealed class SettingsViewModel : ObservableObject
{
    private static readonly CultureInfo Turkish = CultureInfo.GetCultureInfo("tr-TR");
    private readonly StudioContext _context;

    public SettingsViewModel(StudioContext context, Action close)
    {
        _context = context;
        Load(context.Settings.Current);
        SaveCommand = new AsyncRelayCommand(async () =>
        {
            if (await SaveAsync()) close();
        });
        CancelCommand = new RelayCommand(close);
        DefaultsCommand = new RelayCommand(() =>
        {
            Load(new AppSettings());
            OnPropertyChanged(string.Empty);
        });
    }

    public bool AutoStart { get; set; }
    public bool SkipExisting { get; set; }
    public bool OverwriteExisting { get; set; }
    public bool SuffixExisting { get; set; }
    public string JpegQuality { get; set; } = string.Empty;
    public string MinFileSizeKb { get; set; } = string.Empty;
    public string MaxFileSizeKb { get; set; } = string.Empty;
    public string TopGap { get; set; } = string.Empty;
    public string BottomGap { get; set; } = string.Empty;
    public string LeftGap { get; set; } = string.Empty;
    public string RightGap { get; set; } = string.Empty;
    public string EyeLineMin { get; set; } = string.Empty;
    public string EyeLineMax { get; set; } = string.Empty;
    public string MaxTilt { get; set; } = string.Empty;
    public IReadOnlyList<string> Models { get; } = ["BiRefNet lite (varsayılan)"];

    public ICommand SaveCommand { get; }
    public ICommand CancelCommand { get; }
    public ICommand DefaultsCommand { get; }

    private void Load(AppSettings settings)
    {
        AutoStart = settings.AutoStart;
        SkipExisting = settings.ExistingOutput == ExistingOutputPolicy.Skip;
        OverwriteExisting = settings.ExistingOutput == ExistingOutputPolicy.Overwrite;
        SuffixExisting = settings.ExistingOutput == ExistingOutputPolicy.AddSuffix;
        JpegQuality = Number(settings.JpegQuality);
        MinFileSizeKb = Number(settings.MinFileSizeKb);
        MaxFileSizeKb = Number(settings.MaxFileSizeKb);
        TopGap = Percent(settings.Crop.TopGap);
        BottomGap = Percent(settings.Crop.BottomGap);
        LeftGap = Percent(settings.Crop.LeftGap);
        RightGap = Percent(settings.Crop.RightGap);
        EyeLineMin = Percent(settings.Crop.EyeLineMin);
        EyeLineMax = Percent(settings.Crop.EyeLineMax);
        MaxTilt = Number(settings.Crop.MaxTiltDegrees);
    }

    private async Task<bool> SaveAsync()
    {
        var invalid = new List<string>();
        double Read(string text, string name)
        {
            if (double.TryParse(text, NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingWhite
                    | NumberStyles.AllowTrailingWhite, Turkish, out var value)) return value;
            invalid.Add(name);
            return 0;
        }

        var quality = Read(JpegQuality, "JPEG kalitesi");
        var min = Read(MinFileSizeKb, "En küçük dosya boyutu");
        var max = Read(MaxFileSizeKb, "En büyük dosya boyutu");
        var top = Read(TopGap, "Saç üstünde boşluk");
        var bottom = Read(BottomGap, "Çene altında boşluk");
        var left = Read(LeftGap, "Sol boşluk");
        var right = Read(RightGap, "Sağ boşluk");
        var eyeMin = Read(EyeLineMin, "Göz hizası alt sınırı");
        var eyeMax = Read(EyeLineMax, "Göz hizası üst sınırı");
        var tilt = Read(MaxTilt, "Baş eğimi sınırı");
        if (invalid.Count > 0)
        {
            await _context.Dialogs.ShowAsync(
                "Ayarlar kaydedilmedi", "Şu alanlara sayı yazın: " + string.Join(", ", invalid) + ".");
            return false;
        }

        static int Whole(double value) => (int)Math.Round(Math.Clamp(value, 0, 100_000));
        var saved = _context.Settings.Update(current => current with
        {
            AutoStart = AutoStart,
            ExistingOutput = OverwriteExisting ? ExistingOutputPolicy.Overwrite
                : SuffixExisting ? ExistingOutputPolicy.AddSuffix
                : ExistingOutputPolicy.Skip,
            JpegQuality = Whole(quality),
            MinFileSizeKb = Whole(min),
            MaxFileSizeKb = Whole(max),
            Crop = current.Crop with
            {
                TopGap = top / 100,
                BottomGap = bottom / 100,
                LeftGap = left / 100,
                RightGap = right / 100,
                EyeLineMin = eyeMin / 100,
                EyeLineMax = eyeMax / 100,
                MaxTiltDegrees = tilt,
            },
        });
        if (!saved)
        {
            await _context.Dialogs.ShowAsync(
                "Ayarlar dosyaya yazılamadı", "Ayarlar program kapanana kadar geçerli olacak.");
        }

        // Aralık dışı değerler düzeltildiyse kullanıcı görsün.
        var before = Snapshot();
        Load(_context.Settings.Current);
        if (before.SequenceEqual(Snapshot())) return true;
        OnPropertyChanged(string.Empty);
        await _context.Dialogs.ShowAsync(
            "Bazı değerler düzeltildi", "İzin verilen aralığın dışındaki değerler sınıra çekilerek kaydedildi.");
        return false;
    }

    private double[] Snapshot() =>
        new[]
            {
                JpegQuality, MinFileSizeKb, MaxFileSizeKb, TopGap, BottomGap, LeftGap, RightGap,
                EyeLineMin, EyeLineMax, MaxTilt,
            }
            .Select(t => Math.Round(double.TryParse(t, NumberStyles.Float, Turkish, out var v) ? v : double.NaN, 2))
            .ToArray();

    private static string Number(double value) => Math.Round(value, 2).ToString("0.##", Turkish);
    private static string Percent(double value) => Number(value * 100);
}
