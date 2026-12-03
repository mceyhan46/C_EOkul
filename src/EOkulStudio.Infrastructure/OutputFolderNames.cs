using EOkulStudio.Core.Files;
using EOkulStudio.Core.Records;

namespace EOkulStudio.Infrastructure;

/// <summary>Bir kaynak klasördeki fotoğrafların çıktı adları.</summary>
public static class OutputFolderNames
{
    /// <summary>
    /// Adlar klasördeki tüm fotoğraflara ve kayda göre verilir: yalnız bir kısmı işlense de aynı ad çıkar.
    /// </summary>
    /// <param name="directory">Kaynak klasör.</param>
    /// <param name="selected">İşlenecek dosyalar (yol veya ad).</param>
    public static IReadOnlyDictionary<string, string> Assign(
        string directory,
        IEnumerable<string> selected,
        ProcessingRecord record,
        Action<string, Exception>? onError = null)
    {
        var names = selected.Select(p => Path.GetFileName(p)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        try
        {
            names.UnionWith(Directory.EnumerateFiles(directory)
                .Select(p => Path.GetFileName(p))
                .Where(n => SupportedFiles.Classify(n) == FileKind.Photo));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            onError?.Invoke(directory, ex);
        }

        return OutputNaming.Assign(names, record.OutputNames());
    }
}
