using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using EOkulStudio.Core.Processing;
using EOkulStudio.Core.Results;
using EOkulStudio.Core.Review;
using EOkulStudio.Desktop.Services;
using EOkulStudio.Desktop.ViewModels;
using EOkulStudio.Desktop.Views;
using EOkulStudio.Imaging;
using EOkulStudio.Infrastructure;
using Wpf.Ui.Appearance;
using Cv = OpenCvSharp;
using static EOkulStudio.Desktop.Tests.TestCommands;

namespace EOkulStudio.Desktop.Tests;

/// <summary>
/// Gerçek pencere, gerçek modeller ve kamu malı örnek görselle bütün ekranlardan geçer. Her ekranın görüntüsünü
/// alır; bağlama hatasında ve 1366x768 ekranda kaydırma gerektiren bölümde başarısız olur.
/// Görüntüler <c>EOKUL_SCREENSHOTS</c> klasörüne (yoksa test klasörünün altına) yazılır.
/// </summary>
public sealed class WalkthroughTests
{
    /// <summary>1366x768 ekranda görev çubuğu dışında kalan alan.</summary>
    private const double Width = 1366;

    private const double Height = 720;

    [Fact]
    public void Every_screen_draws_and_fits_a_small_laptop() => RunOnUiThread(Walk);

    private static async Task Walk(Application app)
    {
        var bindingErrors = new BindingErrors();
        PresentationTraceSources.Refresh();
        PresentationTraceSources.DataBindingSource.Switch.Level = SourceLevels.Error;
        PresentationTraceSources.DataBindingSource.Listeners.Add(bindingErrors);

        var root = Path.Combine(Path.GetTempPath(), "eokul-gezinti-" + Guid.NewGuid().ToString("N"));
        var photos = Path.Combine(root, "Okul Fotoğrafları", "5-A");
        Directory.CreateDirectory(photos);
        MakeSamples(photos);
        var screenshots = Environment.GetEnvironmentVariable("EOKUL_SCREENSHOTS")
            ?? Path.Combine(AppContext.BaseDirectory, "ekranlar");
        Directory.CreateDirectory(screenshots);

        var errors = new ConcurrentQueue<Exception>();
        var paths = new AppPaths(Path.Combine(root, "veri"));
        using var gate = new ManualResetEventSlim(initialState: false);
        GatedStudio? gated = null;
        using var provider = new StudioProvider(
            () => gated = new GatedStudio(PhotoPipeline.Create(AppContext.BaseDirectory, 2), gate));
        var settings = new SettingsHolder(new SettingsStore(paths.SettingsFile));
        settings.Update(s => (s with { AutoStart = false, Window = null }).WithRecentFolder(photos));
        var dialogs = new FakeDialogs { Folder = photos };
        var context = new StudioContext(
            settings, provider, new JobStore(paths.JobFile), dialogs, new WpfDispatcher(app.Dispatcher),
            (_, error) => errors.Enqueue(error));

        var shell = new ShellViewModel(context);
        var window = new MainWindow();
        window.Attach(shell, settings);
        window.Show();
        var surface = Detach(window, Width, Height);

        async Task Capture(string name, bool mustFit = true)
        {
            await Settle();
            Save(surface, Path.Combine(screenshots, name + ".png"));
            if (mustFit) Scrolled(surface).Should().BeEmpty(name + " ekranı kaydırma gerektirmemeli");
        }

        try
        {
            await Capture("01-baslangic");

            var running = ((StartViewModel)shell.Screen).PickFolderCommand.Run();
            var processing = (ProcessingViewModel)shell.Screen;
            await Until(() => processing.IsWaiting, "başlatma onayı");
            await Capture("02-baslatma-onayi");

            await processing.StartCommand.Run();
            await Until(() => processing.Done >= 2, "ilk iki fotoğraf");
            await Task.Delay(500);
            await Capture("03-isleniyor");
            gate.Set();
            await running;

            var results = shell.Screen.Should().BeOfType<ResultsViewModel>().Which;
            results.AllCount.Should().Be(6);
            await results.FilterCommand.Run(StatusFilter.All);
            var good = results.Items.Single(i => i.FileName == "ornek-01.png");
            results.Selected = good;
            await Until(() => results.Before is not null && results.After is not null, "öncesi ve sonrası");
            await Until(() => results.Items.Where(i => i.CanRetry && i.FileName != "bozuk.jpg")
                .All(i => i.Thumbnail is not null), "küçük resimler");
            await Capture("04-sonuclar");

            // İlk işlemede arka plana dokunulmaz; istenince tek fotoğrafta, sonra hepsinde temizlenir.
            good.HasCleanBackground.Should().BeFalse();
            await results.BackgroundCommand.Run();
            good.HasCleanBackground.Should().BeTrue();
            await Until(() => results.After is not null, "temizlenmiş sonuç");
            await Capture("04b-sonuclar-temizlenmis");
            gate.Reset();
            var cleaning = results.CleanAllCommand.Run();
            await Until(() => results.CleaningText.EndsWith("1 / 2", StringComparison.Ordinal), "toplu temizlik");
            await Capture("04c-toplu-temizlik");
            gate.Set();
            await cleaning;
            results.CleanableCount.Should().Be(0);
            await Until(() => results.After is not null, "toplu temizlik sonrası");

            // Klavye: oklar gezdirir, E düzeltir, Esc geri döner.
            results.Selected = results.Visible[0];
            Press(window, Key.Right);
            results.Selected.Should().BeSameAs(results.Visible[1]);

            var several = results.Items.Single(i => i.FileName == "iki-yuz.png");
            several.Issues.Should().Equal(IssueCode.MultipleFaces);
            results.Selected = several;
            await Capture("05-sonuclar-basarisiz");
            Press(window, Key.E);
            var editor = shell.Screen.Should().BeOfType<EditorViewModel>().Which;
            await Until(() => !editor.IsBusy && editor.Display is not null, "fotoğraf açıldı");
            editor.NeedsFaceChoice.Should().BeTrue();
            await Capture("06-duzeltme-yuz-secimi");
            Press(window, Key.D2);
            await Until(() => editor.Crop is not null && editor.Preview is not null, "ikinci yüz");
            await Capture("07-duzeltme-iki-yuz");
            Press(window, Key.Escape);
            shell.Screen.Should().BeSameAs(results);

            results.Selected = good;
            Press(window, Key.E);
            editor = (EditorViewModel)shell.Screen;
            await Until(() => !editor.IsBusy && editor.Preview is not null, "düzeltme önizlemesi");
            var automatic = editor.Crop!.Value;
            Press(window, Key.Left);
            editor.Crop!.Value.CenterX.Should().BeLessThan(automatic.CenterX);
            editor.RotateBy(8);
            await Task.Delay(800);
            await Capture("08-duzeltme");
            editor.RemoveBackground.Should().BeTrue();
            await editor.SaveCommand.Run();
            good.Entry!.ManuallyAdjusted.Should().BeTrue();
            good.HasCleanBackground.Should().BeTrue();
            while (shell.Screen is EditorViewModel next)
            {
                await Until(() => !next.IsBusy, "sıradaki fotoğraf");
                await next.CancelCommand.Run();
            }

            await shell.OpenSettingsCommand.Run();
            await Capture("09-ayarlar");
            Press(window, Key.Escape);
            shell.Screen.Should().BeSameAs(results);

            ApplicationThemeManager.Apply(ApplicationTheme.Dark, Wpf.Ui.Controls.WindowBackdropType.None, true);
            results.Selected = good;
            await Until(() => results.After is not null, "koyu tema sonucu");
            await Capture("10-sonuclar-koyu");
            ApplicationThemeManager.Apply(ApplicationTheme.Light, Wpf.Ui.Controls.WindowBackdropType.None, true);

            // En küçük pencerede kaydırma olabilir; yalnız görüntüsü alınır.
            surface.Width = 900;
            surface.Height = 500;
            await Capture("11-sonuclar-kucuk-pencere", mustFit: false);
            Press(window, Key.Escape);
            shell.Screen.Should().BeOfType<StartViewModel>();

            errors.Should().BeEmpty();
            bindingErrors.Messages.Should().BeEmpty();
        }
        finally
        {
            gate.Set();
            window.Close();
            gated?.Dispose();
            PresentationTraceSources.DataBindingSource.Listeners.Remove(bindingErrors);
        }

        Directory.Delete(root, recursive: true);
    }

    /// <summary>Kamu malı örnekten: iyi, döndürülmüş, soluk, iki yüzlü, yüzsüz ve bozuk dosyalar.</summary>
    private static void MakeSamples(string folder)
    {
        var sample = Path.Combine(AppContext.BaseDirectory, "samples", "astronaut.png");
        using var image = Cv.Cv2.ImDecode(File.ReadAllBytes(sample), Cv.ImreadModes.Color);

        void Write(string name, Cv.Mat picture)
        {
            Cv.Cv2.ImEncode(".png", picture, out var data).Should().BeTrue();
            File.WriteAllBytes(Path.Combine(folder, name), data);
        }

        Write("ornek-01.png", image);
        using (var matrix = Cv.Cv2.GetRotationMatrix2D(new Cv.Point2f(image.Width / 2f, image.Height / 2f), 7, 1))
        using (var rotated = new Cv.Mat())
        {
            Cv.Cv2.WarpAffine(image, rotated, matrix, image.Size(), Cv.InterpolationFlags.Linear, Cv.BorderTypes.Replicate);
            Write("ornek-02.png", rotated);
        }
        using (var blurred = new Cv.Mat())
        {
            Cv.Cv2.GaussianBlur(image, blurred, new Cv.Size(0, 0), 4);
            Write("ornek-bulanik.png", blurred);
        }
        using (var two = new Cv.Mat())
        {
            Cv.Cv2.HConcat([image, image], two);
            Write("iki-yuz.png", two);
        }
        using (var empty = new Cv.Mat(image.Size(), Cv.MatType.CV_8UC3, Cv.Scalar.All(128)))
            Write("yuzsuz.png", empty);
        File.WriteAllBytes(Path.Combine(folder, "bozuk.jpg"), [1, 2, 3, 4]);
    }

    /// <summary>
    /// Pencere içeriğini ekran boyutundan bağımsız, istenen ölçüde yerleştirir (sunucu ekranı daha küçüktür).
    /// </summary>
    private static FrameworkElement Detach(Window window, double width, double height)
    {
        var content = (FrameworkElement)window.Content;
        var canvas = new Canvas();
        window.Content = canvas;
        canvas.Children.Add(content);
        content.Width = width;
        content.Height = height;
        return content;
    }

    private static async Task Settle()
    {
        for (var i = 0; i < 3; i++)
        {
            await Task.Delay(150);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        }
    }

    private static void Save(FrameworkElement element, string path)
    {
        element.UpdateLayout();
        var bitmap = new RenderTargetBitmap(
            (int)element.ActualWidth, (int)element.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(element);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(path);
        encoder.Save(stream);
    }

    /// <summary>Dikey kaydırma gerektiren bölümler. Küçük resim listesi bilerek kayar.</summary>
    private static List<string> Scrolled(DependencyObject root)
    {
        var found = new List<string>();

        void Visit(DependencyObject node)
        {
            if (node is System.Windows.Controls.ListBox or System.Windows.Controls.TextBox) return;
            if (node is ScrollViewer { IsVisible: true, ScrollableHeight: > 0.5 } viewer)
                found.Add($"{viewer.ScrollableHeight:0} piksel taşan bölüm");
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++) Visit(VisualTreeHelper.GetChild(node, i));
        }

        Visit(root);
        return found;
    }

    private static void Press(Window window, Key key)
    {
        Keyboard.ClearFocus();
        window.RaiseEvent(new System.Windows.Input.KeyEventArgs(
            Keyboard.PrimaryDevice, PresentationSource.FromVisual(window)!, 0, key)
        {
            RoutedEvent = Keyboard.PreviewKeyDownEvent,
        });
    }

    /// <summary>WPF için tek iş parçacıklı bölmede, ileti döngüsüyle çalıştırır.</summary>
    private static void RunOnUiThread(Func<Application, Task> scenario)
    {
        ExceptionDispatchInfo? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var dispatcher = Dispatcher.CurrentDispatcher;
                SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
                var app = new App { SkipStartup = true };
                app.InitializeComponent();
                app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
                app.DispatcherUnhandledException += (_, e) =>
                {
                    failure ??= ExceptionDispatchInfo.Capture(e.Exception);
                    e.Handled = true;
                };
                dispatcher.InvokeAsync(async () =>
                {
                    try
                    {
                        await scenario(app);
                    }
                    catch (Exception ex)
                    {
                        failure ??= ExceptionDispatchInfo.Capture(ex);
                    }
                    finally
                    {
                        dispatcher.BeginInvokeShutdown(DispatcherPriority.Background);
                    }
                });
                Dispatcher.Run();
            }
            catch (Exception ex)
            {
                failure ??= ExceptionDispatchInfo.Capture(ex);
            }
        })
        {
            IsBackground = true,
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join(TimeSpan.FromMinutes(8)).Should().BeTrue("ekran gezintisi zamanında bitmeli");
        failure?.Throw();
    }

    private sealed class BindingErrors : TraceListener
    {
        public List<string> Messages { get; } = [];

        public override void Write(string? message)
        {
        }

        public override void WriteLine(string? message)
        {
        }

        public override void TraceEvent(
            TraceEventCache? eventCache, string source, TraceEventType eventType, int id, string? message) =>
            Messages.Add(message ?? string.Empty);

        public override void TraceEvent(
            TraceEventCache? eventCache, string source, TraceEventType eventType, int id, string? format,
            params object?[]? args) =>
            Messages.Add(args is null || format is null ? format ?? string.Empty : string.Format(format, args));
    }

    /// <summary>Gerçek işlemleri yapar; ikinci fotoğraftan sonrasını kapı açılana kadar bekletir.</summary>
    private sealed class GatedStudio(PhotoPipeline pipeline, ManualResetEventSlim gate) : IPhotoStudio, IDisposable
    {
        private int _count;
        private bool _disposed;

        public string ModelId => pipeline.ModelId;

        public PipelineResult Process(
            byte[] source, string sourceName, PipelineOptions options,
            IProgress<PipelineStage>? progress = null, CancellationToken cancellationToken = default)
        {
            if (Interlocked.Increment(ref _count) > 2) gate.Wait(cancellationToken);
            return pipeline.Process(source, sourceName, options, progress, cancellationToken);
        }

        public IEditSession Open(byte[] source, PipelineOptions options, CancellationToken cancellationToken = default) =>
            pipeline.Open(source, options, cancellationToken);

        public PixelImage? Thumbnail(byte[] image, int maxSide) => pipeline.Thumbnail(image, maxSide);

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            pipeline.Dispose();
        }
    }
}
