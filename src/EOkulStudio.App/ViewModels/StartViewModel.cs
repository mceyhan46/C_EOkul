using System.IO;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using EOkulStudio.Desktop.Services;
using EOkulStudio.Infrastructure;

namespace EOkulStudio.Desktop.ViewModels;

/// <summary>Başlangıç ekranı: klasör veya fotoğraf seçimi, son klasörler, yarım kalan iş.</summary>
public sealed class StartViewModel : ObservableObject
{
    private readonly StudioContext _context;
    private readonly Func<IReadOnlyList<string>, bool, Job?, Task> _begin;
    private Job? _job;

    /// <param name="begin">Seçilenleri işlemeye başlar: girdiler, alt klasörler, sürdürülen iş.</param>
    public StartViewModel(StudioContext context, Func<IReadOnlyList<string>, bool, Job?, Task> begin)
    {
        _context = context;
        _begin = begin;
        _job = context.Jobs.Load();
        RecentFolders = context.Settings.Current.RecentFolders.Where(Directory.Exists).Take(5).ToList();
        PickFolderCommand = new AsyncRelayCommand(PickFolderAsync);
        PickPhotosCommand = new AsyncRelayCommand(PickPhotosAsync);
        OpenRecentCommand = new AsyncRelayCommand<string>(folder => StartAsync(folder is null ? [] : [folder]));
        ResumeCommand = new AsyncRelayCommand(ResumeAsync);
        DismissResumeCommand = new RelayCommand(DismissResume);
    }

    public IReadOnlyList<string> RecentFolders { get; }
    public bool HasRecentFolders => RecentFolders.Count > 0;

    public bool IncludeSubfolders
    {
        get => _context.Settings.Current.IncludeSubfolders;
        set
        {
            if (value == IncludeSubfolders) return;
            _context.Settings.Update(s => s with { IncludeSubfolders = value });
            OnPropertyChanged();
        }
    }

    public bool HasResume => _job is not null;

    public string ResumeText
    {
        get
        {
            if (_job is null) return string.Empty;
            var first = Path.GetFileName(Path.TrimEndingDirectorySeparator(_job.Inputs[0]));
            if (first.Length == 0) first = _job.Inputs[0];
            var more = _job.Inputs.Count > 1 ? $" ve {_job.Inputs.Count - 1} öğe daha" : string.Empty;
            return $"Yarım kalan bir iş var: {first}{more} ({_job.Done} / {_job.Total})";
        }
    }

    public ICommand PickFolderCommand { get; }
    public ICommand PickPhotosCommand { get; }
    public ICommand OpenRecentCommand { get; }
    public ICommand ResumeCommand { get; }
    public ICommand DismissResumeCommand { get; }

    /// <summary>Sürükleyip bırakılan klasör ve dosyalar.</summary>
    public Task DropAsync(IReadOnlyList<string> paths) => StartAsync(paths);

    private Task PickFolderAsync() =>
        _context.Dialogs.PickFolder() is { } folder ? StartAsync([folder]) : Task.CompletedTask;

    private Task PickPhotosAsync() => StartAsync(_context.Dialogs.PickPhotos());

    private Task StartAsync(IReadOnlyList<string> inputs) =>
        inputs.Count == 0 ? Task.CompletedTask : _begin(inputs, IncludeSubfolders, null);

    private Task ResumeAsync() =>
        _job is { } job ? _begin(job.Inputs, job.IncludeSubfolders, job) : Task.CompletedTask;

    private void DismissResume()
    {
        _context.Jobs.Clear();
        _job = null;
        OnPropertyChanged(nameof(HasResume));
    }
}
