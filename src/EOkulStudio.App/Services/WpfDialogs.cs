using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using EOkulStudio.Core.Files;
using Microsoft.Win32;
using Ui = Wpf.Ui.Controls;

namespace EOkulStudio.Desktop.Services;

/// <summary>Windows klasör ve dosya seçicileri ile onay kutuları.</summary>
public sealed class WpfDialogs(Func<Window?> owner, Action<string, Exception> onError) : IDialogs
{
    public async Task<bool> AskAsync(string title, string message, string yes, string no)
    {
        var box = Box(title, message);
        box.PrimaryButtonText = yes;
        box.CloseButtonText = no;
        return await box.ShowDialogAsync() == Ui.MessageBoxResult.Primary;
    }

    public async Task ShowAsync(string title, string message)
    {
        var box = Box(title, message);
        box.CloseButtonText = "Tamam";
        await box.ShowDialogAsync();
    }

    public string? PickFolder()
    {
        var dialog = new OpenFolderDialog { Title = "Fotoğraf klasörünü seçin" };
        return Show(dialog) ? dialog.FolderName : null;
    }

    public IReadOnlyList<string> PickPhotos()
    {
        var patterns = string.Join(";", SupportedFiles.PhotoExtensions.Order().Select(e => "*" + e));
        var dialog = new OpenFileDialog
        {
            Title = "Fotoğrafları seçin",
            Multiselect = true,
            Filter = $"Fotoğraflar|{patterns}|Tüm dosyalar|*.*",
        };
        return Show(dialog) ? dialog.FileNames : [];
    }

    public void OpenFolder(string path)
    {
        try
        {
            if (!Directory.Exists(path)) throw new DirectoryNotFoundException(path);
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is IOException or Win32Exception or UnauthorizedAccessException)
        {
            onError(path, ex);
            _ = ShowAsync("Klasör açılamadı", "Klasör taşınmış veya silinmiş olabilir.");
        }
    }

    private bool Show(CommonDialog dialog) =>
        (Owner() is { } window ? dialog.ShowDialog(window) : dialog.ShowDialog()) == true;

    /// <summary>Henüz gösterilmemiş pencere sahip yapılamaz.</summary>
    private Window? Owner() => owner() is { IsLoaded: true } window ? window : null;

    private Ui.MessageBox Box(string title, string message)
    {
        var box = new Ui.MessageBox
        {
            Title = title,
            // Kitaplığın varsayılanı iki yana yaslamadır.
            Content = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Left },
        };
        if (Owner() is { } window)
        {
            box.Owner = window;
            box.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        }
        else
        {
            box.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }
        return box;
    }
}
