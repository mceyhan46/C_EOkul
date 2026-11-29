using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using EOkulStudio.Core.Processing;
using EOkulStudio.Desktop.Services;
using EOkulStudio.Desktop.ViewModels;
using EOkulStudio.Desktop.Views;
using EOkulStudio.Imaging;
using EOkulStudio.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Serilog;
using Wpf.Ui.Appearance;

namespace EOkulStudio.Desktop;

/// <remarks>
/// Komut satırı: <c>--smoke</c> pencereyi açar, modelleri yükler ve kapanır (otomatik test);
/// <c>--data &lt;klasör&gt;</c> ayar ve günlük klasörü.
/// </remarks>
public partial class App : Application
{
    private IHost? _host;
    private AppPaths _paths = AppPaths.Default();
    private bool _smoke;

    /// <summary>Arayüz testleri pencereyi kendileri kurar: açılış atlanır.</summary>
    public bool SkipStartup { get; init; }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (SkipStartup) return;

        // Herhangi bir yerel kütüphane yüklenmeden önce.
        NativeRuntime.PreloadVcRuntime(AppContext.BaseDirectory);

        _smoke = e.Args.Contains("--smoke");
        var dataIndex = Array.IndexOf(e.Args, "--data");
        if (dataIndex >= 0 && dataIndex + 1 < e.Args.Length) _paths = new AppPaths(Path.GetFullPath(e.Args[dataIndex + 1]));

        DispatcherUnhandledException += OnDispatcherException;
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            Log.Fatal(args.ExceptionObject as Exception, "İşlenmeyen hata");
            Log.CloseAndFlush();
        };
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            Log.Error(args.Exception, "Gözlenmeyen görev hatası");
            args.SetObserved();
        };

        try
        {
            Start();
        }
        catch (Exception ex)
        {
            Log.Fatal(ex, "Program başlatılamadı");
            Report("Program başlatılamadı.");
            Quit(1);
        }
    }

    private void Start()
    {
        Log.Logger = new LoggerConfiguration()
            .MinimumLevel.Information()
            .WriteTo.File(
                Path.Combine(_paths.LogDirectory, "eokul-.log"),
                rollingInterval: RollingInterval.Day,
                retainedFileCountLimit: 14,
                formatProvider: CultureInfo.InvariantCulture)
            .CreateLogger();

        static void OnError(string subject, Exception ex) => Log.Error(ex, "Hata: {Subject}", subject);

        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
        {
            ContentRootPath = AppContext.BaseDirectory,
        });
        var services = builder.Services;
        services.AddSerilog(Log.Logger);
        services.AddSingleton(new SettingsStore(_paths.SettingsFile));
        services.AddSingleton(p => new SettingsHolder(p.GetRequiredService<SettingsStore>(), OnError));
        services.AddSingleton(_ => new StudioProvider(() => PhotoPipeline.Create(
            AppContext.BaseDirectory, ProcessingResources.For(Environment.ProcessorCount).ModelThreads)));
        services.AddSingleton(new JobStore(_paths.JobFile, OnError));
        services.AddSingleton<MainWindow>();
        services.AddSingleton<IDialogs>(p => new WpfDialogs(() => p.GetRequiredService<MainWindow>(), OnError));
        services.AddSingleton<IUiDispatcher>(new WpfDispatcher(Dispatcher));
        services.AddSingleton(p => new StudioContext(
            p.GetRequiredService<SettingsHolder>(),
            p.GetRequiredService<StudioProvider>(),
            p.GetRequiredService<JobStore>(),
            p.GetRequiredService<IDialogs>(),
            p.GetRequiredService<IUiDispatcher>(),
            OnError));
        services.AddSingleton<ShellViewModel>();
        _host = builder.Build();
        _host.Start();

        var settings = _host.Services.GetRequiredService<SettingsHolder>();
        var damaged = _host.Services.GetRequiredService<SettingsStore>().LastLoadFailed;
        if (damaged) Log.Warning("Ayar dosyası okunamadı; varsayılanlar kullanılıyor");
        Log.Information("Başlatıldı: {Version}", typeof(App).Assembly.GetName().Version);

        ApplicationThemeManager.ApplySystemTheme();
        var window = _host.Services.GetRequiredService<MainWindow>();
        window.Attach(_host.Services.GetRequiredService<ShellViewModel>(), settings);
        MainWindow = window;
        if (_smoke)
        {
            // Pakette yerel kütüphanelerin ve modellerin yüklendiğini de doğrular.
            Log.Information("Yerel kütüphaneler: {Libraries}", NativeRuntime.Describe());
            var studio = _host.Services.GetRequiredService<StudioProvider>();
            window.ContentRendered += async (_, _) => await SmokeAsync(studio);
        }
        else if (damaged)
        {
            var dialogs = _host.Services.GetRequiredService<IDialogs>();
            window.ContentRendered += async (_, _) => await dialogs.ShowAsync(
                "Ayarlar okunamadı", "Varsayılan ayarlar kullanılıyor. Eski ayar dosyasının bir kopyası saklandı.");
        }
        window.Show();
    }

    private async Task SmokeAsync(StudioProvider provider)
    {
        try
        {
            var studio = await provider.GetAsync();
            Log.Information("Modeller yüklendi: {Model}", studio.ModelId);
            Log.Information("Duman testi: pencere çizildi");
            Quit(0);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Duman testi başarısız");
            Quit(1);
        }
    }

    private void OnDispatcherException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Log.Error(e.Exception, "Arayüz hatası");
        e.Handled = true;
        if (_smoke) Quit(1);
        else Report("Beklenmeyen bir hata oluştu.");
    }

    private void Report(string message)
    {
        if (_smoke) return;
        System.Windows.MessageBox.Show(
            $"{message}\n\nProgram günlüğü: {_paths.LogDirectory}",
            "E-Okul Foto Studio",
            MessageBoxButton.OK,
            MessageBoxImage.Error);
    }

    private void Quit(int code)
    {
        Environment.ExitCode = code;
        Shutdown(code);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _host?.Dispose();
        Log.CloseAndFlush();
        base.OnExit(e);
    }
}
