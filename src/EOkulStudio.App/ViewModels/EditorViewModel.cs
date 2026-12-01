using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using EOkulStudio.Core.Cropping;
using EOkulStudio.Core.Processing;
using EOkulStudio.Core.Results;
using EOkulStudio.Desktop.Services;

namespace EOkulStudio.Desktop.ViewModels;

/// <summary>Elle kırpma düzeltme. Görüntü işlemleri arka planda, sırayla yapılır.</summary>
public sealed class EditorViewModel : ObservableObject, IDisposable
{
    private static readonly CultureInfo Turkish = CultureInfo.GetCultureInfo("tr-TR");

    private readonly StudioContext _context;
    private readonly IReadOnlyList<PhotoItemViewModel> _queue;
    private readonly Action<PhotoItemViewModel> _close;
    private readonly SemaphoreSlim _work = new(1);
    private int _index;
    private int _generation;
    private bool _disposed;

    private IEditSession? _session;
    private PipelineOptions _options = null!;
    private byte[] _source = [];
    private RotatedCrop? _crop;
    private RotatedCrop _reference;
    private PixelImage? _display;
    private PixelImage? _preview;
    private string _message = string.Empty;
    private bool _isBusy = true;
    private bool _previewRunning;
    private bool _previewStale;
    private bool _isSaving;
    private bool _removeBackground;
    private int _face = -1;

    /// <param name="queue">"Kaydet ve Sonraki" ile gezilecek fotoğraflar.</param>
    /// <param name="close">Düzeltme ekranından çıkınca, son bakılan fotoğrafla çağrılır.</param>
    public EditorViewModel(
        StudioContext context, IReadOnlyList<PhotoItemViewModel> queue, PhotoItemViewModel first,
        Action<PhotoItemViewModel> close)
    {
        _context = context;
        _queue = queue.Where(i => i.CanEdit || ReferenceEquals(i, first)).ToList();
        _index = Math.Max(0, _queue.ToList().IndexOf(first));
        _close = close;
        CounterText = Counter();

        SaveCommand = new AsyncRelayCommand(SaveAsync, () => !IsBusy && Crop is not null);
        ResetCommand = new AsyncRelayCommand(ResetAsync, () => !IsBusy && Crop is not null);
        // Kayıt sürerken çıkılmaz: yazılan sonuç listeye işlenmeli.
        CancelCommand = new RelayCommand(() => _close(Item), () => !_isSaving);
        ChooseFaceCommand = new AsyncRelayCommand<int>(ChooseFaceAsync);
        ZoomInCommand = new RelayCommand(() => ZoomBy(1));
        ZoomOutCommand = new RelayCommand(() => ZoomBy(-1));
        RotateLeftCommand = new RelayCommand(() => RotateBy(-1));
        RotateRightCommand = new RelayCommand(() => RotateBy(1));
    }

    public PhotoItemViewModel Item => _queue[_index];
    public string Title => $"Kırpmayı Düzelt · {Item.FileName}";
    public string CounterText { get; private set; }
    public CropRules Rules => _options?.Crop ?? _context.Settings.Current.Crop;

    /// <summary>Asıl fotoğrafın ekran görüntüsü.</summary>
    public PixelImage? Display
    {
        get => _display;
        private set => SetProperty(ref _display, value);
    }

    public int SourceWidth { get; private set; }
    public int SourceHeight { get; private set; }

    /// <summary>Bulunan yüzler (kaynak koordinatı), soldan sağa.</summary>
    public IReadOnlyList<RectD> Faces { get; private set; } = [];

    /// <summary>Yüz seçme düğmeleri (birden fazla yüz varsa).</summary>
    public IReadOnlyList<FaceChoice> FaceChoices { get; private set; } = [];

    public bool HasSeveralFaces => Faces.Count > 1;

    /// <summary>Çerçeve henüz yok: kullanıcı yüz seçmeli.</summary>
    public bool NeedsFaceChoice => Display is not null && Faces.Count > 1 && Crop is null;

    public RotatedCrop? Crop
    {
        get => _crop;
        private set
        {
            if (!SetProperty(ref _crop, value)) return;
            OnPropertyChanged(nameof(HasCrop));
            OnPropertyChanged(nameof(NeedsFaceChoice));
            OnPropertyChanged(nameof(ZoomText));
            OnPropertyChanged(nameof(AngleText));
            RefreshCommands();
            _ = UpdatePreviewAsync();
        }
    }

    public bool HasCrop => Crop is not null;

    /// <summary>Programın kırpmasına göre büyütme.</summary>
    public string ZoomText => Crop is { } crop && _reference.Height > 0
        ? "%" + Math.Round(_reference.Height / crop.Height * 100).ToString("0", Turkish)
        : "—";

    public string AngleText => Crop is { } crop
        ? (Math.Round(crop.AngleDegrees, 1) + 0.0).ToString("0.0", Turkish) + "°"
        : "—";

    public PixelImage? Preview
    {
        get => _preview;
        private set => SetProperty(ref _preview, value);
    }

    /// <summary>Kullanıcıya yol gösteren veya hatayı anlatan yazı.</summary>
    public string Message
    {
        get => _message;
        private set
        {
            if (SetProperty(ref _message, value)) OnPropertyChanged(nameof(HasMessage));
        }
    }

    public bool HasMessage => Message.Length > 0;

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value)) RefreshCommands();
        }
    }

    /// <summary>Önizleme ve kayıtta arka plan temizlensin mi? Her fotoğraf kendi durumuyla açılır.</summary>
    public bool RemoveBackground
    {
        get => _removeBackground;
        set
        {
            if (SetProperty(ref _removeBackground, value)) _ = UpdatePreviewAsync();
        }
    }

    public ICommand SaveCommand { get; }
    public ICommand ResetCommand { get; }
    public ICommand CancelCommand { get; }
    public ICommand ChooseFaceCommand { get; }
    public ICommand ZoomInCommand { get; }
    public ICommand ZoomOutCommand { get; }
    public ICommand RotateLeftCommand { get; }
    public ICommand RotateRightCommand { get; }

    /// <summary>Geçerli fotoğrafı açar.</summary>
    public async Task LoadAsync()
    {
        var generation = ++_generation;
        var item = Item;
        IsBusy = true;
        Message = "Fotoğraf açılıyor…";
        ClearPicture();
        _removeBackground = item.HasCleanBackground;
        OnPropertyChanged(nameof(RemoveBackground));
        try
        {
            var studio = await _context.Studio.GetAsync();
            _options = PipelineOptions.From(_context.Settings.Current) with { RemoveBackground = RemoveBackground };
            var options = _options;

            var loaded = await InTurnAsync(() =>
            {
                CloseSession();
                if (generation != _generation) return null;
                var source = File.ReadAllBytes(item.SourcePath);
                var session = studio.Open(source, options);
                _session = session;
                RotatedCrop? auto = session.Faces.Count == 1 ? session.AutoCrop(0) : null;
                return new Loaded(source, session, auto);
            });
            if (loaded is null || generation != _generation) return;

            _source = loaded.Source;
            SourceWidth = loaded.Session.Width;
            SourceHeight = loaded.Session.Height;
            Faces = loaded.Session.Faces;
            FaceChoices = Faces.Count > 1
                ? Enumerable.Range(0, Faces.Count).Select(i => new FaceChoice(i, Faces.Count)).ToList()
                : [];
            _face = Faces.Count == 1 ? 0 : -1;
            OnPropertyChanged(nameof(Faces));
            OnPropertyChanged(nameof(FaceChoices));
            OnPropertyChanged(nameof(HasSeveralFaces));
            OnPropertyChanged(nameof(Rules));
            Display = loaded.Session.Display;
            OnPropertyChanged(nameof(NeedsFaceChoice));

            // Bu fotoğraf için daha önce kaydedilmiş çerçeve varsa oradan devam edilir.
            var saved = SavedCrop(item, loaded.Source);
            var start = saved ?? loaded.Auto;
            if (start is null && Faces.Count == 0)
                start = FrameEditor.Default(SourceWidth, SourceHeight, Rules);
            _reference = loaded.Auto ?? start ?? default;
            Message = Faces.Count switch
            {
                0 => "Yüz bulunamadı. Çerçeveyi fotoğrafta kendiniz yerleştirin.",
                > 1 when start is null =>
                    "Birden fazla yüz var. Kullanılacak yüzü seçin: fotoğrafta tıklayın ya da rakam tuşuna basın.",
                _ => string.Empty,
            };
            Crop = start;
        }
        catch (Exception ex) when (generation == _generation)
        {
            _context.OnError(item.SourcePath, ex);
            Message = ex is FileNotFoundException or DirectoryNotFoundException
                ? IssueCatalog.Get(IssueCode.FileNotFound).Message
                : IssueCatalog.Get(IssueCode.CorruptFile).Message;
        }
        finally
        {
            if (generation == _generation) IsBusy = false;
        }
    }

    /// <summary>Çerçeveyi kaynak pikseli cinsinden taşır.</summary>
    public void MoveBy(double dx, double dy) =>
        Change(crop => FrameEditor.Move(crop, dx, dy, SourceWidth, SourceHeight));

    public void Nudge(int directionX, int directionY, bool large) =>
        Change(crop => FrameEditor.Nudge(crop, directionX, directionY, large, SourceWidth, SourceHeight));

    /// <param name="steps">Pozitif: yakınlaştır.</param>
    /// <param name="anchor">Yerinde kalacak nokta (kaynak); verilmezse çerçevenin merkezi.</param>
    public void ZoomBy(double steps, PointD? anchor = null) =>
        Change(crop => FrameEditor.Zoom(
            crop, Math.Pow(FrameEditor.ZoomStep, steps), anchor ?? crop.Center, SourceWidth, SourceHeight));

    /// <param name="steps">Pozitif: saat yönü.</param>
    public void RotateBy(double steps) => Change(crop => FrameEditor.Rotate(crop, steps * FrameEditor.RotateStep));

    public void SetAngle(double degrees) => Change(crop => FrameEditor.WithAngle(crop, degrees));

    /// <summary>Çerçeve yokken fotoğrafta tıklanan yüzü seçer.</summary>
    public Task ChooseFaceAtAsync(PointD point)
    {
        for (var i = 0; i < Faces.Count; i++)
        {
            var face = Faces[i];
            if (point.X >= face.Left && point.X <= face.Right && point.Y >= face.Top && point.Y <= face.Bottom)
                return ChooseFaceAsync(i);
        }
        return Task.CompletedTask;
    }

    public async Task ChooseFaceAsync(int face)
    {
        if (IsBusy || face < 0 || face >= Faces.Count || _session is not { } session) return;
        var generation = _generation;
        IsBusy = true;
        try
        {
            var crop = await InTurnAsync(() => session.AutoCrop(face));
            if (generation != _generation) return;
            _face = face;
            _reference = crop;
            Message = string.Empty;
            Crop = crop;
            OnPropertyChanged(nameof(ZoomText));
        }
        catch (Exception ex) when (generation == _generation)
        {
            _context.OnError(Item.SourcePath, ex);
            Message = IssueCatalog.Get(IssueCode.ProcessingError).Message;
        }
        finally
        {
            if (generation == _generation) IsBusy = false;
        }
    }

    private async Task ResetAsync()
    {
        if (Faces.Count == 0)
        {
            var crop = FrameEditor.Default(SourceWidth, SourceHeight, Rules);
            _reference = crop;
            Crop = crop;
        }
        else if (_face >= 0)
        {
            await ChooseFaceAsync(_face);
        }
        else
        {
            // Birden fazla yüz: seçim ekranına dönülür.
            Message = "Kullanılacak yüzü seçin.";
            Crop = null;
            Preview = null;
        }
    }

    private async Task SaveAsync()
    {
        if (Crop is not { } crop || _session is not { } session) return;
        var item = Item;
        var generation = _generation;
        SetSaving(true);
        IsBusy = true;
        Message = "Kaydediliyor…";
        try
        {
            var studio = await _context.Studio.GetAsync();
            var source = _source;
            var options = _options with { RemoveBackground = RemoveBackground };
            var saved = await InTurnAsync(() =>
            {
                session.RemoveBackground = options.RemoveBackground;
                return _context.Review.Save(
                    item.SourcePath, source, session.Render(crop), options, studio.ModelId, manual: true);
            });
            SetSaving(false);
            if (generation != _generation) return;
            if (!saved.Saved)
            {
                var code = saved.Issues.Count > 0 ? saved.Issues[0] : IssueCode.ProcessingError;
                var info = IssueCatalog.Get(code);
                Message = $"Kaydedilemedi: {info.Message} {info.Action}";
                IsBusy = false;
                return;
            }

            item.Update(saved.Status, saved.Issues, saved.Entry, saved.OutputPath);
            if (_index + 1 >= _queue.Count)
            {
                _close(item);
                return;
            }

            _index++;
            CounterText = Counter();
            OnPropertyChanged(nameof(Item));
            OnPropertyChanged(nameof(Title));
            OnPropertyChanged(nameof(CounterText));
            await LoadAsync();
        }
        catch (Exception ex) when (generation == _generation)
        {
            _context.OnError(item.SourcePath, ex);
            Message = IssueCatalog.Get(IssueCode.ProcessingError).Message;
            IsBusy = false;
        }
        finally
        {
            SetSaving(false);
        }
    }

    private void SetSaving(bool saving)
    {
        if (_isSaving == saving) return;
        _isSaving = saving;
        ((IRelayCommand)CancelCommand).NotifyCanExecuteChanged();
    }

    private void Change(Func<RotatedCrop, RotatedCrop> change)
    {
        if (IsBusy || Crop is not { } crop) return;
        Crop = change(crop);
    }

    /// <summary>Aynı anda tek önizleme üretilir; bu sırada çerçeve değiştiyse sonuncusu yeniden üretilir.</summary>
    private async Task UpdatePreviewAsync()
    {
        if (_previewRunning)
        {
            _previewStale = true;
            return;
        }

        _previewRunning = true;
        try
        {
            do
            {
                _previewStale = false;
                if (Crop is not { } crop || _session is not { } session)
                {
                    Preview = null;
                    continue;
                }

                var generation = _generation;
                var removeBackground = RemoveBackground;
                var image = await InTurnAsync(() =>
                {
                    if (!ReferenceEquals(session, _session)) return null;
                    session.RemoveBackground = removeBackground;
                    return session.Preview(crop);
                });
                if (generation != _generation) continue;
                Preview = image;
                if (image is null && Crop == crop)
                    Message = "Bu çerçevede arka plan ayrılamadı. Çerçeveyi kişinin üzerine getirin.";
                else if (Message.StartsWith("Bu çerçevede", StringComparison.Ordinal))
                    Message = string.Empty;
            }
            while (_previewStale && !_disposed);
        }
        catch (Exception ex)
        {
            _context.OnError(Item.SourcePath, ex);
            Preview = null;
            Message = "Önizleme üretilemedi.";
        }
        finally
        {
            _previewRunning = false;
        }
    }

    private RotatedCrop? SavedCrop(PhotoItemViewModel item, byte[] source) =>
        item.Entry is { Crop: { } crop, HasOutput: true } entry
        && string.Equals(entry.SourceSha256, Convert.ToHexString(SHA256.HashData(source)),
            StringComparison.OrdinalIgnoreCase)
            ? crop
            : null;

    private string Counter()
    {
        var status = Item.Status;
        var same = _queue.Where(i => i.Status == status).ToList();
        return $"{PhotoItemViewModel.TextFor(status)}: {same.IndexOf(Item) + 1} / {same.Count}";
    }

    private void ClearPicture()
    {
        Crop = null;
        Preview = null;
        Display = null;
        Faces = [];
        FaceChoices = [];
        _face = -1;
        OnPropertyChanged(nameof(Faces));
        OnPropertyChanged(nameof(FaceChoices));
        OnPropertyChanged(nameof(HasSeveralFaces));
        OnPropertyChanged(nameof(NeedsFaceChoice));
    }

    private async Task<T> InTurnAsync<T>(Func<T> work)
    {
        await _work.WaitAsync();
        try
        {
            return await Task.Run(work);
        }
        finally
        {
            _work.Release();
        }
    }

    /// <summary>Yalnız sırası gelmiş bir işin içinden çağrılır.</summary>
    private void CloseSession()
    {
        _session?.Dispose();
        _session = null;
    }

    private void RefreshCommands()
    {
        foreach (var command in (ICommand?[])[SaveCommand, ResetCommand])
        {
            if (command is IRelayCommand relay) relay.NotifyCanExecuteChanged();
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _generation++;
        // Süren görüntü işlemi bitince oturum kapatılır.
        _ = InTurnAsync(() =>
        {
            CloseSession();
            return true;
        });
    }

    private sealed record Loaded(byte[] Source, IEditSession Session, RotatedCrop? Auto);
}

/// <summary>Yüz seçme düğmesi.</summary>
public sealed record FaceChoice(int Index, int Count)
{
    public string Text
    {
        get
        {
            var side = Index == 0 ? " (soldaki)" : Index == Count - 1 ? " (sağdaki)" : string.Empty;
            return $"{Index + 1}. yüz{side}";
        }
    }
}
