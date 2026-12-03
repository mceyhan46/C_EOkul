using EOkulStudio.Infrastructure;

namespace EOkulStudio.Desktop.Services;

/// <summary>Ekranların ortak hizmetleri.</summary>
public sealed class StudioContext
{
    public StudioContext(
        SettingsHolder settings, StudioProvider studio, JobStore jobs, IDialogs dialogs, IUiDispatcher ui,
        Action<string, Exception> onError, TimeProvider? time = null)
    {
        Settings = settings;
        Studio = studio;
        Jobs = jobs;
        Dialogs = dialogs;
        Ui = ui;
        OnError = onError;
        Time = time ?? TimeProvider.System;
        Thumbnails = new ThumbnailLoader(studio, onError);
        Review = new ReviewService(Time, onError);
    }

    public SettingsHolder Settings { get; }
    public StudioProvider Studio { get; }
    public JobStore Jobs { get; }
    public IDialogs Dialogs { get; }
    public IUiDispatcher Ui { get; }
    public Action<string, Exception> OnError { get; }
    public TimeProvider Time { get; }
    public ThumbnailLoader Thumbnails { get; }
    public ReviewService Review { get; }
    public PhotoScanner Scanner { get; } = new();
}
