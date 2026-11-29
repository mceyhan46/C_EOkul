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

/// <summary>Küçük resim ızgarasının bir satırı (liste satır satır sanallaştırılır).</summary>
public sealed record PhotoRow(IReadOnlyList<PhotoItemViewModel> Items);

/// <summary>Sonuç listesi, süzgeçler, öncesi/sonrası görünümü ve tek fotoğraflık işlemler.</summary>
public sealed class ResultsViewModel : ObservableObject
{
    public const int Columns = 4;

    private readonly StudioContext _context;
    private readonly SessionResult _session;
    private StatusFilter _filter;
    private PhotoItemViewModel? _selected;
    private PixelImage? _before;
    private PixelImage? _after;
    private bool _isBusy;
    private int _detail;

    public ResultsViewModel(
        StudioContext context,
        SessionResult session,
        Action newSession,
        Func<ResultsViewModel, PhotoItemViewModel, Task> edit,
        Func<SessionResult, Task> resume)
    {
        _context = context;
        _session = session;
        _filter = ResultFilters.Initial(ReviewCount, FailedCount);

        SelectCommand = new RelayCommand<PhotoItemViewModel>(item => Selected = item);
        FilterCommand = new RelayCommand<StatusFilter>(
            clicked => ApplyFilter(ResultFilters.Toggle(_filter, clicked)));
        ApproveCommand = new RelayCommand(Approve, () => !IsBusy && Selected?.CanApprove == true);
        EditCommand = new AsyncRelayCommand(
            () => Selected is { } item ? edit(this, item) : Task.CompletedTask,
            () => !IsBusy && Selected?.CanEdit == true);
        RetryCommand = new AsyncRelayCommand(RetryAsync, () => !IsBusy && Selected?.CanRetry == true);
        OpenFolderCommand = new RelayCommand(OpenFolder, () => Selected is not null);
        NewCommand = new RelayCommand(newSession, () => !IsBusy);
        ResumeCommand = new AsyncRelayCommand(() => resume(_session), () => !IsBusy);

        Rows = [];
        ApplyFilter(_filter);
    }

    public IReadOnlyList<PhotoItemViewModel> Items => _session.Items;

    /// <summary>Süzgece uyan fotoğraflar (süzgeç değişene kadar sabit kalır).</summary>
    public IReadOnlyList<PhotoItemViewModel> Visible { get; private set; } = [];

    public IReadOnlyList<PhotoRow> Rows { get; private set; }
    public bool IsEmpty => Visible.Count == 0;

    public StatusFilter Filter => _filter;
    public bool ShowsAll => _filter == StatusFilter.All;
    public bool ShowsReview => !ShowsAll && _filter.HasFlag(StatusFilter.NeedsReview);
    public bool ShowsFailed => !ShowsAll && _filter.HasFlag(StatusFilter.Failed);
    public bool ShowsSuccess => !ShowsAll && _filter.HasFlag(StatusFilter.Success);

    public int AllCount => Items.Count;
    public int ReviewCount => Items.Count(i => i.Status == PhotoStatus.NeedsReview);
    public int FailedCount => Items.Count(i => i.Status == PhotoStatus.Failed);
    public int SuccessCount => Items.Count(i => i.Status == PhotoStatus.Success);

    public string SummaryText
    {
        get
        {
            var where = _session.Inputs.Count == 1
                ? _session.Inputs[0]
                : $"{_session.Inputs[0]} ve {_session.Inputs.Count - 1} öğe daha";
            // Yer sığmazsa yol kısalır; sayı ve süre görünür kalır.
            return $"{_session.Total} fotoğraf · {RemainingTime.Elapsed(_session.Elapsed)} · {where}";
        }
    }

    public bool IsCancelled => _session.Cancelled;

    public string CancelledText =>
        $"İşlem iptal edildi: {_session.Total} fotoğraftan {_session.Items.Count} tanesinin sonucu var.";

    public PhotoItemViewModel? Selected
    {
        get => _selected;
        set
        {
            if (ReferenceEquals(value, _selected)) return;
            if (_selected is not null) _selected.IsSelected = false;
            SetProperty(ref _selected, value);
            if (value is not null) value.IsSelected = true;
            OnPropertyChanged(nameof(HasSelection));
            OnPropertyChanged(nameof(SelectedRowIndex));
            RefreshCommands();
            _ = LoadDetailAsync();
        }
    }

    public bool HasSelection => Selected is not null;

    /// <summary>Seçili fotoğrafın satırı; liste bu satıra kaydırılır.</summary>
    public int SelectedRowIndex => Selected is { } item && IndexOf(item) is var index and >= 0 ? index / Columns : -1;

    public PixelImage? Before
    {
        get => _before;
        private set => SetProperty(ref _before, value);
    }

    public PixelImage? After
    {
        get => _after;
        private set => SetProperty(ref _after, value);
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value)) RefreshCommands();
        }
    }

    public ICommand SelectCommand { get; }
    public ICommand FilterCommand { get; }
    public ICommand ApproveCommand { get; }
    public ICommand EditCommand { get; }
    public ICommand RetryCommand { get; }
    public ICommand OpenFolderCommand { get; }
    public ICommand NewCommand { get; }
    public ICommand ResumeCommand { get; }

    /// <summary>Görünen listede ileri veya geri gider.</summary>
    public void Step(int offset)
    {
        if (Visible.Count == 0) return;
        var current = Selected is null ? -1 : IndexOf(Selected);
        Selected = Visible[current < 0 ? 0 : Math.Clamp(current + offset, 0, Visible.Count - 1)];
    }

    /// <summary>Bir fotoğrafın durumu değiştikten sonra sayaçları ve ayrıntıyı yeniler.</summary>
    public void Refresh()
    {
        OnPropertyChanged(nameof(ReviewCount));
        OnPropertyChanged(nameof(FailedCount));
        OnPropertyChanged(nameof(SuccessCount));
        RefreshCommands();
        _ = LoadDetailAsync();
    }

    private void ApplyFilter(StatusFilter filter)
    {
        _filter = filter;
        var visible = Items.Where(i => ResultFilters.Matches(filter, i.Status)).ToList();
        Visible = visible;
        Rows = visible.Chunk(Columns).Select(chunk => new PhotoRow(chunk)).ToList();
        OnPropertyChanged(nameof(Filter));
        OnPropertyChanged(nameof(ShowsAll));
        OnPropertyChanged(nameof(ShowsReview));
        OnPropertyChanged(nameof(ShowsFailed));
        OnPropertyChanged(nameof(ShowsSuccess));
        OnPropertyChanged(nameof(Visible));
        OnPropertyChanged(nameof(Rows));
        OnPropertyChanged(nameof(IsEmpty));

        if (Selected is null || IndexOf(Selected) < 0) Selected = visible.FirstOrDefault();
        else OnPropertyChanged(nameof(SelectedRowIndex));
    }

    private int IndexOf(PhotoItemViewModel item)
    {
        for (var i = 0; i < Visible.Count; i++)
            if (ReferenceEquals(Visible[i], item)) return i;
        return -1;
    }

    private async Task LoadDetailAsync()
    {
        var request = ++_detail;
        var item = Selected;
        Before = null;
        After = null;
        if (item is null || !item.CanRetry) return;

        var before = await _context.Thumbnails.LoadAsync(item.SourcePath, ThumbnailLoader.LargeSide);
        if (request != _detail) return;
        Before = before;
        if (item.OutputPath is not { } output) return;
        var after = await _context.Thumbnails.LoadAsync(output, ThumbnailLoader.SmallSide);
        if (request == _detail) After = after;
    }

    private void Approve()
    {
        if (Selected is not { CanApprove: true } item) return;
        if (_context.Review.Approve(item.SourcePath) is not { } entry)
        {
            _ = _context.Dialogs.ShowAsync(
                "Onay kaydedilemedi", "E_Okul klasörüne yazılamadı. Klasörün yazılabilir olduğunu kontrol edin.");
            return;
        }

        item.Update(entry.Status, entry.Issues, entry, item.OutputPath);
        Refresh();
        Step(1);
    }

    private async Task RetryAsync()
    {
        if (Selected is not { CanRetry: true } item) return;
        if (item.Entry?.ManuallyAdjusted == true && !await _context.Dialogs.AskAsync(
                "Elle düzeltilen çıktı değişecek",
                "Bu fotoğrafın kırpması elle düzeltilmiş. Otomatik sonuçla üzerine yazılsın mı?",
                "Üzerine yaz", "Vazgeç"))
        {
            return;
        }

        IsBusy = true;
        try
        {
            var studio = await _context.Studio.GetAsync();
            var options = PipelineOptions.From(_context.Settings.Current);
            var saved = await Task.Run(() =>
            {
                if (OutputLocation.IsFileInOutputTree(item.SourcePath))
                    return Unsaved(IssueCode.InsideOutputFolder);
                byte[] source;
                try
                {
                    source = File.ReadAllBytes(item.SourcePath);
                }
                catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
                {
                    return Unsaved(IssueCode.FileNotFound);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    _context.OnError(item.SourcePath, ex);
                    return Unsaved(IssueCode.CorruptFile);
                }

                var result = studio.Process(source, item.SourcePath, options);
                return _context.Review.Save(item.SourcePath, source, result, options, studio.ModelId, manual: false);
            });
            item.Update(saved.Status, saved.Issues, saved.Entry, saved.OutputPath);
        }
        catch (Exception ex)
        {
            _context.OnError(item.SourcePath, ex);
            item.Update(PhotoStatus.Failed, [IssueCode.ProcessingError], item.Entry, null);
        }
        finally
        {
            IsBusy = false;
            Refresh();
        }
    }

    private static SaveResult Unsaved(IssueCode reason) => new(false, PhotoStatus.Failed, [reason], null, null);

    private void OpenFolder()
    {
        if (Selected is not { } item) return;
        var folder = item.OutputPath is { } output ? Path.GetDirectoryName(output)! : item.FolderPath;
        var outputFolder = Path.Combine(item.FolderPath, OutputLocation.FolderName);
        if (item.OutputPath is null && Directory.Exists(outputFolder)) folder = outputFolder;
        _context.Dialogs.OpenFolder(folder);
    }

    private void RefreshCommands()
    {
        foreach (var command in (ICommand?[])[ApproveCommand, EditCommand, RetryCommand, OpenFolderCommand, NewCommand, ResumeCommand])
        {
            if (command is IRelayCommand relay) relay.NotifyCanExecuteChanged();
        }
    }
}
