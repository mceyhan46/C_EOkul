using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using EOkulStudio.Desktop.Services;
using EOkulStudio.Infrastructure;

namespace EOkulStudio.Desktop.ViewModels;

/// <summary>Tek pencerede hangi ekranın gösterileceği.</summary>
public sealed class ShellViewModel : ObservableObject
{
    private readonly StudioContext _context;
    private object _screen;
    private bool _starting;

    public ShellViewModel(StudioContext context)
    {
        _context = context;
        OpenSettingsCommand = new RelayCommand(OpenSettings, () => CanOpenSettings);
        _screen = NewStart();
    }

    public string Title => "E-Okul Foto Studio";

    public object Screen
    {
        get => _screen;
        private set
        {
            var previous = _screen;
            if (!SetProperty(ref _screen, value)) return;
            if (previous is EditorViewModel editor) editor.Dispose();
            OnPropertyChanged(nameof(CanOpenSettings));
            ((IRelayCommand)OpenSettingsCommand).NotifyCanExecuteChanged();
        }
    }

    /// <summary>Ayarlar açılıp ekran değişse de süren toplu temizlik kapanışta durdurulur.</summary>
    private ResultsViewModel? _results;

    public bool CanOpenSettings => Screen is StartViewModel or ResultsViewModel;

    public ICommand OpenSettingsCommand { get; }

    /// <summary>Seçilen klasör ve dosyaları işler; sonuç ekranına geçer.</summary>
    public async Task BeginAsync(IReadOnlyList<string> inputs, bool includeSubfolders, Job? resumed)
    {
        // Sürükle-bırak ile düğme aynı anda ikinci bir iş başlatmasın.
        if (_starting || Screen is ProcessingViewModel) return;
        _starting = true;
        ProcessingViewModel processing;
        try
        {
            processing = new ProcessingViewModel(_context, inputs, includeSubfolders, resumed);
            Screen = processing;
        }
        finally
        {
            _starting = false;
        }

        var result = await processing.RunAsync();
        if (!ReferenceEquals(Screen, processing)) return;
        Screen = result is null ? NewStart() : NewResults(result);
    }

    /// <summary>Program kapanırken süren işi durdurur.</summary>
    public void Close()
    {
        _results?.Stop();
        if (Screen is ProcessingViewModel processing) processing.Abort();
        if (Screen is EditorViewModel editor) editor.Dispose();
    }

    private StartViewModel NewStart() => new(_context, BeginAsync);

    private ResultsViewModel NewResults(SessionResult result) => _results = new(
        _context,
        result,
        () => Screen = NewStart(),
        EditAsync,
        session => BeginAsync(
            session.Inputs, session.IncludeSubfolders, _context.Jobs.Load()
                ?? new Job(session.Inputs, session.IncludeSubfolders, session.Total, session.Items.Count)));

    private Task EditAsync(ResultsViewModel results, PhotoItemViewModel item)
    {
        var editor = new EditorViewModel(_context, results.Visible, item, last =>
        {
            Screen = results;
            results.Selected = last;
            results.Refresh();
        });
        Screen = editor;
        return editor.LoadAsync();
    }

    private void OpenSettings()
    {
        var previous = Screen;
        Screen = new SettingsViewModel(_context, () =>
            // Başlangıç ekranı yeni ayarlarla yeniden kurulur; sonuç ekranı olduğu gibi kalır.
            Screen = previous is StartViewModel ? NewStart() : previous);
    }
}
