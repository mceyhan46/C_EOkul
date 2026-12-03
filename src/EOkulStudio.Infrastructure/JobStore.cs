using System.Text.Json;

namespace EOkulStudio.Infrastructure;

/// <summary>Yarım kalan iş: açılışta "Devam Et" olarak sunulur.</summary>
/// <param name="Inputs">Kullanıcının seçtiği klasör ve dosyalar.</param>
public sealed record Job(IReadOnlyList<string> Inputs, bool IncludeSubfolders, int Total, int Done);

/// <summary>Yarım kalan işi program veri klasöründe saklar. Okunamayan kayıt yok sayılır.</summary>
public sealed class JobStore(string filePath, Action<string, Exception>? onError = null)
{
    private readonly Lock _gate = new();

    public Job? Load()
    {
        lock (_gate)
        {
            try
            {
                if (!File.Exists(filePath)) return null;
                var job = JsonSerializer.Deserialize<Job>(File.ReadAllBytes(filePath), JsonFiles.Options);
                return job is { Inputs.Count: > 0 } && job.Inputs.All(i => !string.IsNullOrWhiteSpace(i)) ? job : null;
            }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
            {
                onError?.Invoke(filePath, ex);
                return null;
            }
        }
    }

    /// <summary>Kaydedilemezse yalnızca günlüğe düşer: işlem bunun yüzünden durmaz.</summary>
    public void Save(Job job)
    {
        ArgumentNullException.ThrowIfNull(job);
        lock (_gate)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(filePath))!);
                SafeFileWriter.Write(
                    filePath, JsonSerializer.SerializeToUtf8Bytes(job, JsonFiles.Options), overwrite: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                onError?.Invoke(filePath, ex);
            }
        }
    }

    public void Clear()
    {
        lock (_gate)
        {
            try
            {
                if (File.Exists(filePath)) File.Delete(filePath);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                onError?.Invoke(filePath, ex);
            }
        }
    }
}
