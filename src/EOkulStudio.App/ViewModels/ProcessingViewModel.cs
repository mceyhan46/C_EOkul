using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.IO;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using EOkulStudio.Core.Files;
using EOkulStudio.Core.Processing;
using EOkulStudio.Core.Results;
using EOkulStudio.Core.Review;
using EOkulStudio.Desktop.Services;
using EOkulStudio.Infrastructure;

namespace EOkulStudio.Desktop.ViewModels;

/// <param name="Items">Sonuçlar: önce işlenemeyen dosyalar, sonra fotoğraflar.</param>
/// <param name="Total">Bulunan fotoğraf ve işlenemeyen dosya sayısı.</param>
/// <param name="Cancelled">Kullanıcı işlemi yarıda kesti.</param>
public sealed record SessionResult(
    IReadOnlyList<string> Inputs,
    bool IncludeSubfolders,
    IReadOnlyList<PhotoItemViewModel> Items,
    int Total,
    TimeSpan Elapsed,
    bool Cancelled);

/// <summary>Tarama, gerekiyorsa başlatma onayı ve toplu işlemenin ilerlemesi.</summary>
public sealed class ProcessingViewModel : ObservableObject
{
    private const int RecentCount = 6;

    private readonly StudioContext _context;
    private readonly IReadOnlyList<string> _inputs;
    private readonly bool _includeSubfolders;
    private readonly Job? _resumed;
    private readonly CancellationTokenSource _cancel = new();
    private TaskCompletionSource<bool>? _confirmation;
    private long _started;
    private int _processed;
    private bool _finished;

    private string _heading = "Fotoğraflar aranıyor…";
    private string _remaining = string.Empty;
    private int _done;
    private int _total;
    private bool _isWaiting;
    private bool _isRunning;

    public ProcessingViewModel(StudioContext context, IReadOnlyList<string> inputs, bool includeSubfolders, Job? resumed)
    {
        _context = context;
        _inputs = inputs;
        _includeSubfolders = includeSubfolders;
        _resumed = resumed;
        FolderText = inputs.Count == 1 ? inputs[0] : $"{inputs[0]} ve {inputs.Count - 1} öğe daha";
        CancelCommand = new AsyncRelayCommand(CancelAsync);
        StartCommand = new RelayCommand(() => _confirmation?.TrySetResult(true));
    }

    public string FolderText { get; }

    public string Heading
    {
        get => _heading;
        private set => SetProperty(ref _heading, value);
    }

    public string RemainingText
    {
        get => _remaining;
        private set => SetProperty(ref _remaining, value);
    }

    public int Done
    {
        get => _done;
        private set
        {
            if (SetProperty(ref _done, value)) OnPropertyChanged(nameof(CountText));
        }
    }

    public int Total
    {
        get => _total;
        private set
        {
            if (SetProperty(ref _total, value)) OnPropertyChanged(nameof(CountText));
        }
    }

    public string CountText => $"{Done} / {Total}";

    /// <summary>"İşlemi Başlat" bekleniyor (otomatik başlatma kapalı).</summary>
    public bool IsWaiting
    {
        get => _isWaiting;
        private set => SetProperty(ref _isWaiting, value);
    }

    /// <summary>İlerleme gösterilsin mi?</summary>
    public bool IsRunning
    {
        get => _isRunning;
        private set => SetProperty(ref _isRunning, value);
    }

    public int SuccessCount { get; private set; }
    public int ReviewCount { get; private set; }
    public int FailedCount { get; private set; }

    /// <summary>Son işlenenler, en yenisi başta.</summary>
    public ObservableCollection<PhotoItemViewModel> Recent { get; } = [];

    public ICommand CancelCommand { get; }
    public ICommand StartCommand { get; }

    /// <returns>Gösterilecek sonuç; başlangıç ekranına dönülecekse null.</returns>
    public async Task<SessionResult?> RunAsync()
    {
        var results = new ConcurrentQueue<BatchItem>();
        List<PhotoItemViewModel> rejected = [];
        var total = 0;
        try
        {
            var token = _cancel.Token;
            var scan = await Task.Run(() => _context.Scanner.Scan(_inputs, _includeSubfolders, token), token);
            rejected = scan.UnreadableFolders
                .Select(f => PhotoItemViewModel.Rejected(_context.Thumbnails, f, IssueCode.FolderUnreadable))
                .Concat(scan.Rejected.Select(
                    r => PhotoItemViewModel.Rejected(_context.Thumbnails, r.Path, r.Reason)))
                .ToList();
            total = scan.Photos.Count + rejected.Count;

            if (total == 0)
            {
                if (_resumed is not null) _context.Jobs.Clear();
                await _context.Dialogs.ShowAsync(
                    "Fotoğraf bulunamadı",
                    _includeSubfolders
                        ? "Seçilen yerde işlenecek JPG veya PNG fotoğraf yok."
                        : "Seçilen yerde işlenecek JPG veya PNG fotoğraf yok. Alt klasörleri dahil etmeyi deneyin.");
                return null;
            }

            var settings = _context.Settings.Current;
            if (scan.Photos.Count > 0)
            {
                if (!settings.AutoStart && _resumed is null)
                {
                    _confirmation = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                    using var registration = token.Register(() => _confirmation.TrySetResult(false));
                    Heading = $"{scan.Photos.Count} fotoğraf bulundu";
                    IsWaiting = true;
                    var start = await _confirmation.Task;
                    IsWaiting = false;
                    if (!start) return null;
                }

                var keepManual = false;
                if (settings.ExistingOutput == ExistingOutputPolicy.Overwrite && _resumed is null)
                {
                    var manual = await Task.Run(() => _context.Review.CountManualOutputs(scan.Photos), token);
                    if (manual > 0)
                    {
                        keepManual = !await _context.Dialogs.AskAsync(
                            "Elle düzeltilen fotoğraflar var",
                            $"{manual} fotoğrafın çıktısı elle düzeltilmiş. Bunların da üzerine yazılsın mı?",
                            "Üzerine yaz", "Elle düzeltilenleri koru");
                    }
                }

                RememberFolders();
                _context.Jobs.Save(new Job(_inputs, _includeSubfolders, scan.Photos.Count, 0));
                Total = scan.Photos.Count;
                Heading = "Hazırlanıyor…";
                IsRunning = true;
                var studio = await _context.Studio.GetAsync();
                token.ThrowIfCancellationRequested();

                Heading = "Fotoğraflar işleniyor";
                RemainingText = RemainingTime.Describe(null);
                _started = _context.Time.GetTimestamp();
                var resources = ProcessingResources.For(Environment.ProcessorCount);
                var options = new BatchOptions(
                    PipelineOptions.From(settings), settings.ExistingOutput, _resumed is not null,
                    resources.Workers, keepManual);
                var progress = new Relay(report =>
                {
                    results.Enqueue(report.Item);
                    _context.Ui.Post(() => Apply(report));
                });
                var runner = new BatchRunner(studio, _context.Time, _context.OnError);
                await runner.RunAsync(scan.Photos, options, progress, token);
            }
            else
            {
                _started = _context.Time.GetTimestamp();
            }

            _finished = true;
            // İşlenecek fotoğraf yoksa önceki yarım iş kaydına dokunulmaz.
            if (scan.Photos.Count > 0 || _resumed is not null) _context.Jobs.Clear();
            return Result(rejected, results, total, cancelled: false);
        }
        catch (OperationCanceledException) when (_cancel.IsCancellationRequested)
        {
            _finished = true;
            if (results.IsEmpty && _started == 0) return null;
            return Result(rejected, results, total, cancelled: true);
        }
        catch (Exception ex)
        {
            _finished = true;
            _context.OnError(FolderText, ex);
            await _context.Dialogs.ShowAsync(
                "İşlem yapılamadı",
                "Fotoğraflar işlenirken beklenmeyen bir hata oluştu. Programı yeniden açıp tekrar deneyin; "
                + "sürerse program günlüğünü gönderin.");
            return null;
        }
        finally
        {
            _finished = true;
        }
    }

    /// <summary>Program kapanırken: soru sormadan durdurur; iş sonra sürdürülebilir.</summary>
    public void Abort() => _cancel.Cancel();

    private SessionResult Result(
        List<PhotoItemViewModel> rejected, ConcurrentQueue<BatchItem> results, int total, bool cancelled)
    {
        var items = rejected.Concat(results
                .OrderBy(r => r.SourcePath, StringComparer.CurrentCultureIgnoreCase)
                .Select(r => PhotoItemViewModel.From(_context.Thumbnails, r)))
            .ToList();
        var elapsed = _started == 0 ? TimeSpan.Zero : _context.Time.GetElapsedTime(_started);
        return new SessionResult(_inputs, _includeSubfolders, items, total, elapsed, cancelled);
    }

    private void Apply(BatchProgress report)
    {
        // Raporlar sırayla gelir; geç kalan eski bir rapor sayacı geriye almaz.
        Done = Math.Max(Done, report.Done);
        var item = PhotoItemViewModel.From(_context.Thumbnails, report.Item);
        switch (item.Status)
        {
            case PhotoStatus.Success:
                SuccessCount++;
                OnPropertyChanged(nameof(SuccessCount));
                break;
            case PhotoStatus.NeedsReview:
                ReviewCount++;
                OnPropertyChanged(nameof(ReviewCount));
                break;
            default:
                FailedCount++;
                OnPropertyChanged(nameof(FailedCount));
                break;
        }

        Recent.Insert(0, item);
        while (Recent.Count > RecentCount) Recent.RemoveAt(Recent.Count - 1);

        if (!report.Item.Skipped) _processed++;
        RemainingText = RemainingTime.Describe(RemainingTime.Estimate(
            _processed, report.Total - Done, _context.Time.GetElapsedTime(_started)));

        // Program kapanırsa "Devam Et" önerisi güncel sayıyı gösterir.
        if (!_finished) _context.Jobs.Save(new Job(_inputs, _includeSubfolders, report.Total, Done));
    }

    private void RememberFolders()
    {
        var folders = _inputs
            .Select(i => Directory.Exists(i) ? i : Path.GetDirectoryName(i))
            .OfType<string>()
            .Where(f => f.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Reverse()
            .ToList();
        _context.Settings.Update(s => folders.Aggregate(s, (current, folder) => current.WithRecentFolder(folder)));
    }

    private async Task CancelAsync()
    {
        if (!IsRunning)
        {
            await _cancel.CancelAsync();
            return;
        }

        var stop = await _context.Dialogs.AskAsync(
            "İşlem iptal edilsin mi?",
            "Tamamlanan fotoğraflar E_Okul klasörlerinde kalır. Daha sonra kaldığınız yerden devam edebilirsiniz.",
            "İptal et", "Sürdür");
        if (stop && !_finished) await _cancel.CancelAsync();
    }

    private sealed class Relay(Action<BatchProgress> report) : IProgress<BatchProgress>
    {
        public void Report(BatchProgress value) => report(value);
    }
}
