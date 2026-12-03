using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using EOkulStudio.Core.Files;
using EOkulStudio.Core.Processing;
using EOkulStudio.Core.Records;
using EOkulStudio.Core.Results;
using EOkulStudio.Desktop.Services;
using EOkulStudio.Infrastructure;

namespace EOkulStudio.Desktop.ViewModels;

/// <summary>Sonuç listesindeki bir fotoğraf (veya işlenemeyen dosya, okunamayan klasör).</summary>
public sealed class PhotoItemViewModel : ObservableObject
{
    private readonly ThumbnailLoader _thumbnails;
    private bool _loading;
    private bool _isSelected;
    private string? _unavailable;

    private PhotoItemViewModel(ThumbnailLoader thumbnails, string path)
    {
        _thumbnails = thumbnails;
        SourcePath = path;
    }

    public static PhotoItemViewModel From(ThumbnailLoader thumbnails, BatchItem item)
    {
        var model = new PhotoItemViewModel(thumbnails, item.SourcePath);
        if (item.Status is { } status)
        {
            model.Set(status, item.Issues, item.Entry, item.Entry?.HasOutput == false ? null : item.OutputPath);
        }
        else if (item.Entry is { } entry)
        {
            model.Set(entry.Status, entry.Issues, entry, item.OutputPath);
        }
        else
        {
            // Programın yazmadığı bir dosya yüzünden atlandı.
            model.Set(PhotoStatus.NeedsReview, [IssueCode.ExistingOutputKept], null, item.OutputPath);
        }
        return model;
    }

    public static PhotoItemViewModel Rejected(ThumbnailLoader thumbnails, string path, IssueCode reason)
    {
        var model = new PhotoItemViewModel(thumbnails, path);
        model.Set(PhotoStatus.Failed, [reason], null, null);
        return model;
    }

    public string SourcePath { get; }
    public string FileName => Path.GetFileName(SourcePath) is { Length: > 0 } name ? name : SourcePath;
    public string FolderPath => Path.GetDirectoryName(SourcePath) ?? SourcePath;
    public PhotoStatus Status { get; private set; }

    /// <summary>Engelleyen sorunlar başta.</summary>
    public IReadOnlyList<IssueCode> Issues { get; private set; } = [];

    public RecordEntry? Entry { get; private set; }

    /// <summary>E_Okul içindeki çıktı; yoksa null.</summary>
    public string? OutputPath { get; private set; }

    public bool IsSelected
    {
        get => _isSelected;
        set => SetProperty(ref _isSelected, value);
    }

    public string StatusText => TextFor(Status);

    public static string TextFor(PhotoStatus status) => status switch
    {
        PhotoStatus.Success => "Başarılı",
        PhotoStatus.NeedsReview => "Kontrol gerekli",
        _ => "Başarısız",
    };

    /// <summary>Küçük resmin altındaki satır.</summary>
    public string Summary => Status == PhotoStatus.Success || Issues.Count == 0
        ? StatusText
        : IssueCatalog.ShortName(Issues[0]);

    public string AccessibleName => $"{FileName}, {StatusText}{(Summary == StatusText ? "" : ", " + Summary)}";

    public bool HasIssue => Issues.Count > 0;

    public string IssueTitle
    {
        get
        {
            if (Entry?.Approved == true) return "Onaylandı.";
            if (Issues.Count == 0) return "Sorun bulunmadı.";
            var message = IssueCatalog.Get(Issues[0]).Message;
            return Status == PhotoStatus.Success ? message : $"{StatusText}: {message}";
        }
    }

    public string IssueDetail
    {
        get
        {
            if (Issues.Count == 0) return Entry?.ManuallyAdjusted == true ? "Kırpma elle düzeltildi." : string.Empty;
            var lines = new List<string>();
            if (Entry?.ManuallyAdjusted == true) lines.Add("Kırpma elle düzeltildi.");
            if (Status != PhotoStatus.Success) lines.Add(IssueCatalog.Get(Issues[0]).Action);
            lines.AddRange(Issues.Skip(1).Select(code => "Ayrıca: " + IssueCatalog.Get(code).Message));
            return string.Join(Environment.NewLine, lines);
        }
    }

    /// <summary>Dosya fotoğraf olarak yeniden işlenebilir mi?</summary>
    public bool CanRetry => !Issues.Any(code => code is IssueCode.UnsupportedFormat or IssueCode.InsideOutputFolder
        or IssueCode.FolderUnreadable) && SupportedFiles.Classify(SourcePath) == FileKind.Photo;

    /// <summary>Elle kırpma düzeltilebilir mi?</summary>
    public bool CanEdit => CanRetry
        && !Issues.Any(code => code is IssueCode.FileNotFound or IssueCode.CorruptFile);

    public bool CanApprove => ReviewService.CanApprove(Entry);

    /// <summary>Duran bir çıktının arka planı temizlenebilir veya geri alınabilir mi?</summary>
    public bool CanChangeBackground => CanEdit && OutputPath is not null && Entry is { HasOutput: true };

    /// <summary>Duran çıktının arka planı temiz mi?</summary>
    public bool HasCleanBackground => Entry?.HasCleanBackground == true;

    /// <summary>Çıktı varsa çıktının, yoksa asıl fotoğrafın küçük resmi. Gerektiğinde yüklenir.</summary>
    public PixelImage? Thumbnail
    {
        get
        {
            if (!CanRetry) return null;
            var path = OutputPath ?? SourcePath;
            var image = _thumbnails.Peek(path, ThumbnailLoader.SmallSide);
            if (image is null && !_loading && _unavailable != path) _ = LoadAsync(path);
            return image;
        }
    }

    private async Task LoadAsync(string path)
    {
        _loading = true;
        var image = await _thumbnails.LoadAsync(path, ThumbnailLoader.SmallSide);
        _loading = false;
        if (image is null) _unavailable = path;
        OnPropertyChanged(nameof(Thumbnail));
    }

    /// <summary>Onaylama, yeniden işleme veya elle kayıt sonrası.</summary>
    public void Update(PhotoStatus status, IReadOnlyList<IssueCode> issues, RecordEntry? entry, string? outputPath)
    {
        if (OutputPath is not null) _thumbnails.Forget(OutputPath);
        if (outputPath is not null) _thumbnails.Forget(outputPath);
        _unavailable = null;
        Set(status, issues, entry, outputPath);
        OnPropertyChanged(string.Empty);
    }

    private void Set(PhotoStatus status, IReadOnlyList<IssueCode> issues, RecordEntry? entry, string? outputPath)
    {
        Status = status;
        Issues = issues.OrderByDescending(code => IssueCatalog.Get(code).BlocksOutput).ToList();
        Entry = entry;
        OutputPath = status == PhotoStatus.Failed ? null : outputPath;
    }
}
