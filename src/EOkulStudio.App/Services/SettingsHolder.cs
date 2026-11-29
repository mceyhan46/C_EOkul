using System.IO;
using EOkulStudio.Core.Settings;
using EOkulStudio.Infrastructure;

namespace EOkulStudio.Desktop.Services;

/// <summary>Geçerli ayarlar. Kaydedilemezse program bellekteki değerlerle çalışmaya devam eder.</summary>
public sealed class SettingsHolder(SettingsStore store, Action<string, Exception>? onError = null)
{
    public AppSettings Current { get; private set; } = store.Load();

    /// <returns>Dosyaya yazılabildiyse true.</returns>
    public bool Update(Func<AppSettings, AppSettings> change)
    {
        Current = change(Current).Normalized();
        try
        {
            store.Save(Current);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            onError?.Invoke(store.FilePath, ex);
            return false;
        }
    }
}
