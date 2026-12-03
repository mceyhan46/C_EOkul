using System.Collections.Concurrent;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using CommunityToolkit.Mvvm.Input;
using EOkulStudio.Core.Cropping;
using EOkulStudio.Core.Processing;
using EOkulStudio.Core.Results;
using EOkulStudio.Desktop.Services;
using EOkulStudio.Desktop.ViewModels;
using EOkulStudio.Infrastructure;

namespace EOkulStudio.Desktop.Tests;

/// <summary>
/// Sonucu kaynak dosyanın metnine göre belirlenen yapay görüntü işlemleri:
/// "yüzsüz" başarısız, "bulanık" kontrol gerekli, "iki yüz" birden fazla yüz, diğerleri başarılı.
/// İçinde "temizlenmez" geçen fotoğrafın arka planı ayrılamaz.
/// </summary>
internal sealed class FakeStudio : IPhotoStudio
{
    public ConcurrentQueue<string> Processed { get; } = new();

    /// <summary>Her fotoğraftan önce çağrılır (bekletmek veya durdurmak için).</summary>
    public Action<string, CancellationToken>? Before { get; set; }

    public string ModelId => "sahte";

    public PipelineResult Process(
        byte[] source, string sourceName, PipelineOptions options,
        IProgress<PipelineStage>? progress = null, CancellationToken cancellationToken = default)
    {
        Before?.Invoke(sourceName, cancellationToken);
        Processed.Enqueue(Path.GetFileName(sourceName));
        var text = Encoding.UTF8.GetString(source);
        if (options.RemoveBackground && Uncleanable(source)) return PipelineResult.Failed(IssueCode.BackgroundFailed);
        if (text.StartsWith("yüzsüz", StringComparison.Ordinal)) return PipelineResult.Failed(IssueCode.NoFace);
        if (text.StartsWith("iki yüz", StringComparison.Ordinal))
            return PipelineResult.Failed(IssueCode.MultipleFaces);
        IReadOnlyList<IssueCode> issues = text.StartsWith("bulanık", StringComparison.Ordinal)
            ? [IssueCode.Blurry]
            : [];
        return new PipelineResult(
            Jpeg(options.RemoveBackground ? [.. source, 1] : source), issues, new RotatedCrop(500, 400, 266, 342, 0));
    }

    public IEditSession Open(byte[] source, PipelineOptions options, CancellationToken cancellationToken = default) =>
        new FakeSession(source, Encoding.UTF8.GetString(source).StartsWith("iki yüz", StringComparison.Ordinal) ? 2 : 1)
        {
            RemoveBackground = options.RemoveBackground,
        };

    public static bool Uncleanable(byte[] source) =>
        Encoding.UTF8.GetString(source).Contains("temizlenmez", StringComparison.Ordinal);

    public PixelImage? Thumbnail(byte[] image, int maxSide) => new(2, 2, new byte[12]);

    /// <summary>133x171 başlıklı, içeriği kaynağa bağlı yapay JPEG.</summary>
    public static byte[] Jpeg(byte[] content) =>
    [
        0xFF, 0xD8, 0xFF, 0xC0, 0, 11, 8, 0, 171, 0, 133, 1, 1, 0x11, 0, .. SHA256.HashData(content), 0xFF, 0xD9,
    ];
}

internal sealed class FakeSession(byte[] source, int faces) : IEditSession
{
    public bool Disposed { get; private set; }
    public int Width => 1000;
    public int Height => 800;
    public PixelImage Display { get; } = new(2, 2, new byte[12]);

    public IReadOnlyList<RectD> Faces { get; } =
        Enumerable.Range(0, faces).Select(i => new RectD(150 + i * 450, 250, 200, 240)).ToList();

    public RotatedCrop AutoCrop(int face, CancellationToken cancellationToken = default) =>
        new(250 + face * 450, 400, 266, 342, 0);

    public bool RemoveBackground { get; set; }

    private bool Fails => RemoveBackground && FakeStudio.Uncleanable(source);

    /// <summary>Temizlenmiş önizleme beyaz (255), diğeri siyahtır.</summary>
    public PixelImage? Preview(RotatedCrop crop, CancellationToken cancellationToken = default) =>
        Fails ? null : new(1, 1, RemoveBackground ? [255, 255, 255] : new byte[3]);

    public PipelineResult Render(RotatedCrop crop, CancellationToken cancellationToken = default)
    {
        if (Fails) return new PipelineResult(null, [IssueCode.BackgroundFailed], crop);
        byte[] flag = RemoveBackground ? [1] : [];
        return new(FakeStudio.Jpeg([.. source, .. Encoding.UTF8.GetBytes(crop.ToString()), .. flag]), [], crop);
    }

    public void Dispose() => Disposed = true;
}

internal sealed class FakeDialogs : IDialogs
{
    /// <summary>Sıradaki soruların yanıtları; boşsa "hayır".</summary>
    public Queue<bool> Answers { get; } = new();

    public List<string> Asked { get; } = [];
    public List<string> Shown { get; } = [];
    public List<string> Opened { get; } = [];
    public string? Folder { get; set; }

    public Task<bool> AskAsync(string title, string message, string yes, string no)
    {
        Asked.Add(title);
        return Task.FromResult(Answers.Count > 0 && Answers.Dequeue());
    }

    public Task ShowAsync(string title, string message)
    {
        Shown.Add(title);
        return Task.CompletedTask;
    }

    public string? PickFolder() => Folder;
    public IReadOnlyList<string> PickPhotos() => [];
    public void OpenFolder(string path) => Opened.Add(path);
}

/// <summary>Arayüz iş parçacığı yerine: işler geldiği anda, sırayla çalışır.</summary>
internal sealed class ImmediateDispatcher : IUiDispatcher
{
    private readonly Lock _gate = new();

    public void Post(Action action)
    {
        lock (_gate) action();
    }
}

/// <summary>Geçici klasörde bir program: ayarlar, yapay görüntü işlemleri ve ana ekran.</summary>
internal sealed class TestStudio : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "eokul-ekran-" + Guid.NewGuid().ToString("N"));

    public TestStudio()
    {
        Folder = Path.Combine(_root, "Okul İşleri çğşöü");
        Directory.CreateDirectory(Folder);
        Folder = Path.GetFullPath(Folder);
        var data = Path.Combine(_root, "veri");
        var paths = new AppPaths(data);
        var provider = new StudioProvider(() => Studio);
        Context = new StudioContext(
            new SettingsHolder(new SettingsStore(paths.SettingsFile)), provider, new JobStore(paths.JobFile),
            Dialogs, new ImmediateDispatcher(), (_, error) => Errors.Enqueue(error));
        Shell = new ShellViewModel(Context);
    }

    public string Folder { get; }
    public FakeStudio Studio { get; } = new();
    public FakeDialogs Dialogs { get; } = new();
    public StudioContext Context { get; }
    public ShellViewModel Shell { get; }
    public ConcurrentQueue<Exception> Errors { get; } = new();

    public string Photo(string name, string content)
    {
        var path = Path.Combine(Folder, name);
        File.WriteAllText(path, content);
        return path;
    }

    public string Output(string name) => Path.Combine(Folder, "E_Okul", name);

    /// <summary>Başlangıç ekranından klasörü seçer ve iş bitene kadar bekler.</summary>
    public async Task<ResultsViewModel> RunFolder()
    {
        Dialogs.Folder = Folder;
        await Shell.Screen.Should().BeOfType<StartViewModel>().Which.PickFolderCommand.Run();
        return Shell.Screen.Should().BeOfType<ResultsViewModel>().Which;
    }

    public void Dispose()
    {
        // Arka planda süren küçük resim okuması bitene kadar silme birkaç kez denenir.
        for (var attempt = 1; Directory.Exists(_root); attempt++)
        {
            try
            {
                Directory.Delete(_root, recursive: true);
            }
            catch (IOException) when (attempt < 40)
            {
                Thread.Sleep(50);
            }
        }
    }
}

internal static class TestCommands
{
    public static Task Run(this System.Windows.Input.ICommand command, object? parameter = null)
    {
        command.CanExecute(parameter).Should().BeTrue();
        if (command is IAsyncRelayCommand asynchronous) return asynchronous.ExecuteAsync(parameter);
        command.Execute(parameter);
        return Task.CompletedTask;
    }

    public static async Task Until(Func<bool> condition, string what)
    {
        // Gerçek model işlemciyi paylaşan başka test süreçleriyle yarıştığında adımlar dakikalarca sürebilir.
        for (var i = 0; i < 3600; i++)
        {
            if (condition()) return;
            await Task.Delay(50);
        }
        throw new TimeoutException("Beklenen durum oluşmadı: " + what);
    }
}
