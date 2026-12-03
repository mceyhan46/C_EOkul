using System.Security.Cryptography;
using EOkulStudio.Core.Files;
using EOkulStudio.Core.Imaging;
using EOkulStudio.Core.Processing;
using EOkulStudio.Core.Records;
using EOkulStudio.Core.Results;

namespace EOkulStudio.Infrastructure;

/// <param name="Saved">Çıktı yazıldı ve kayda geçirildi mi?</param>
/// <param name="OutputPath">Yazılan çıktı; yazılmadıysa null.</param>
public sealed record SaveResult(
    bool Saved, PhotoStatus Status, IReadOnlyList<IssueCode> Issues, string? OutputPath, RecordEntry? Entry);

/// <summary>
/// İşlem bittikten sonraki tek fotoğraflık adımlar: onaylama, yeniden üretme, elle düzeltmeyi kaydetme.
/// Toplu işlem sürerken çağrılmaz. Programın yazmadığı bir dosyanın üzerine hiçbir zaman yazmaz.
/// </summary>
public sealed class ReviewService(TimeProvider? timeProvider = null, Action<string, Exception>? onError = null)
{
    private readonly TimeProvider _time = timeProvider ?? TimeProvider.System;

    /// <summary>Yalnız çıktısı olan "kontrol gerekli" sonuç onaylanır; boyut sınırı dışındaki dosya onaylanmaz.</summary>
    public static bool CanApprove(RecordEntry? entry) =>
        entry is { Status: PhotoStatus.NeedsReview } && !entry.Issues.Contains(IssueCode.FileSizeOutOfRange);

    /// <returns>Güncellenen kayıt; onaylanamıyorsa veya kaydedilemiyorsa null.</returns>
    public RecordEntry? Approve(string source)
    {
        try
        {
            var store = StoreFor(source);
            if (IsLinked(source)) return null;
            var entry = store.Load().Record.Find(Path.GetFileName(source));
            if (!CanApprove(entry)) return null;
            var approved = entry! with { Status = PhotoStatus.Success, Approved = true, UpdatedAt = _time.GetUtcNow() };
            return store.Upsert(approved) ? approved : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            onError?.Invoke(source, ex);
            return null;
        }
    }

    /// <summary>
    /// Tek fotoğrafın sonucunu kaydeder: kendi çıktısının üzerine yazar. Aynı adda programın yazmadığı bir
    /// dosya varsa "_N" ekli yeni ad kullanır.
    /// </summary>
    /// <param name="manual">
    /// Kullanıcı çerçeveyi kendisi kaydediyorsa true: sonucu gördüğü için, dosya boyutu dışındaki uyarılar
    /// durumu "kontrol gerekli" yapmaz; çıktı üretilemezse eski sonuç olduğu gibi kalır.
    /// </param>
    public SaveResult Save(
        string source, byte[] sourceBytes, PipelineResult result, PipelineOptions options, string modelId,
        bool manual) =>
        Save(source, sourceBytes, result, options, modelId, manual, seen: manual);

    /// <param name="manual">Çerçeveyi kullanıcı belirledi (kayda yazılır).</param>
    /// <param name="seen">Kullanıcı kaydedilen görüntüyü gördü.</param>
    private SaveResult Save(
        string source, byte[] sourceBytes, PipelineResult result, PipelineOptions options, string modelId,
        bool manual, bool seen)
    {
        ArgumentNullException.ThrowIfNull(sourceBytes);
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(options);

        var issues = result.Issues.Distinct().ToList();
        var status = StatusRules.Evaluate(issues);
        if (result.Jpeg is null && status != PhotoStatus.Failed)
        {
            issues.Add(IssueCode.ProcessingError);
            status = PhotoStatus.Failed;
        }
        if (seen && status != PhotoStatus.Failed)
            status = issues.Contains(IssueCode.FileSizeOutOfRange) ? PhotoStatus.NeedsReview : PhotoStatus.Success;
        if (seen && status == PhotoStatus.Failed) return new SaveResult(false, status, issues, null, null);

        if (OutputLocation.IsFileInOutputTree(source)) return NotSaved(IssueCode.InsideOutputFolder);
        try
        {
            if (IsLinked(source)) return NotSaved(IssueCode.OutputNotWritable);
            var directory = Path.GetDirectoryName(Path.GetFullPath(source))!;
            var outputDirectory = OutputLocation.DirectoryFor(Path.GetFullPath(source));
            var store = new ProcessingRecordStore(outputDirectory);
            var record = store.Load().Record;
            var sourceName = Path.GetFileName(source);
            var previous = record.Find(sourceName);
            var names = OutputFolderNames.Assign(directory, [sourceName], record, onError);
            var outputName = previous?.OutputName ?? names[sourceName];

            string? written = null;
            if (status != PhotoStatus.Failed)
            {
                var exists = File.Exists(Path.Combine(outputDirectory, outputName));
                var own = previous?.OutputSha256 is not null;
                if (exists && !own)
                {
                    var natural = Path.GetFileNameWithoutExtension(sourceName) + OutputNaming.Extension;
                    var assigned = names.Values.ToHashSet(StringComparer.OrdinalIgnoreCase);
                    outputName = OutputNaming.NextFree(natural, name =>
                        assigned.Contains(name) || Path.Exists(Path.Combine(outputDirectory, name)));
                    exists = false;
                }

                var size = (options.Crop.TargetWidth, options.Crop.TargetHeight);
                written = OutputWriter.WritePhoto(
                    source, outputName, result.Jpeg, overwrite: exists,
                    verify: path => JpegFile.ReadSize(File.ReadAllBytes(path)) == size);
            }

            var entry = new RecordEntry
            {
                SourceName = sourceName,
                SourceSha256 = Convert.ToHexStringLower(SHA256.HashData(sourceBytes)),
                OutputName = outputName,
                Status = status,
                Issues = issues,
                Crop = result.Crop,
                ManuallyAdjusted = manual,
                BackgroundRemoved = options.RemoveBackground,
                ModelId = modelId,
                SettingsVersion = options.Version,
                UpdatedAt = _time.GetUtcNow(),
            };
            try
            {
                store.Upsert(entry);
            }
            catch (Exception ex) when (written is not null && ex is IOException or UnauthorizedAccessException)
            {
                // Çıktı yazıldıysa geçerlidir.
                onError?.Invoke(store.FilePath, ex);
            }

            return new SaveResult(true, status, issues, written, entry);
        }
        catch (Exception ex)
        {
            onError?.Invoke(source, ex);
            return NotSaved(ex is OutputNotWritableException or UnauthorizedAccessException
                ? IssueCode.OutputNotWritable
                : IssueCode.ProcessingError);
        }
    }

    /// <summary>
    /// Duran çıktıyı arka planı temizlenmiş veya asıl haliyle yeniden üretir. Elle düzeltilmiş çerçeve korunur.
    /// Yeni çıktı üretilemezse eski çıktı ve kaydı olduğu gibi kalır.
    /// </summary>
    /// <param name="options">İstenen durum <see cref="PipelineOptions.RemoveBackground"/> ile verilir.</param>
    public SaveResult ChangeBackground(
        IPhotoStudio studio, string source, RecordEntry entry, PipelineOptions options,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(studio);
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(options);
        if (OutputLocation.IsFileInOutputTree(source)) return NotSaved(IssueCode.InsideOutputFolder);

        byte[] bytes;
        try
        {
            bytes = File.ReadAllBytes(source);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return NotSaved(IssueCode.FileNotFound);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            onError?.Invoke(source, ex);
            return NotSaved(IssueCode.CorruptFile);
        }

        try
        {
            // Fotoğraf değiştiyse eski çerçeve geçersizdir; otomatik işlenir.
            var unchanged = string.Equals(
                entry.SourceSha256, Convert.ToHexString(SHA256.HashData(bytes)), StringComparison.OrdinalIgnoreCase);
            var manual = unchanged && entry is { ManuallyAdjusted: true, Crop: not null };
            PipelineResult result;
            if (manual)
            {
                using var session = studio.Open(bytes, options, cancellationToken);
                result = session.Render(entry.Crop!.Value, cancellationToken);
            }
            else
            {
                result = studio.Process(bytes, source, options, cancellationToken: cancellationToken);
            }

            cancellationToken.ThrowIfCancellationRequested();
            if (result.Jpeg is null) return new SaveResult(false, PhotoStatus.Failed, result.Issues, null, null);
            // Elle düzeltilen çerçeve daha önce görüldü; yalnız emin olunmayan temizlik yeniden denetlenir.
            var seen = manual && !result.Issues.Contains(IssueCode.UncertainBackground);
            return Save(source, bytes, result, options, studio.ModelId, manual, seen);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            onError?.Invoke(source, ex);
            return NotSaved(IssueCode.ProcessingError);
        }
    }

    /// <summary>"Üzerine yaz" seçiliyken sorulmak üzere: elle düzeltilmiş çıktısı duran fotoğraf sayısı.</summary>
    public int CountManualOutputs(IEnumerable<string> photos)
    {
        ArgumentNullException.ThrowIfNull(photos);
        var count = 0;
        foreach (var folder in photos.GroupBy(
                     p => Path.GetDirectoryName(Path.GetFullPath(p)) ?? string.Empty, StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                var outputDirectory = Path.Combine(folder.Key, OutputLocation.FolderName);
                if (!Directory.Exists(outputDirectory) || FolderLinks.IsLink(new DirectoryInfo(outputDirectory)))
                    continue;
                var record = new ProcessingRecordStore(outputDirectory).Load().Record;
                count += folder.Count(p => record.Find(Path.GetFileName(p)) is { ManuallyAdjusted: true } entry
                                           && File.Exists(Path.Combine(outputDirectory, entry.OutputName)));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                onError?.Invoke(folder.Key, ex);
            }
        }
        return count;
    }

    private static SaveResult NotSaved(IssueCode reason) =>
        new(false, PhotoStatus.Failed, [reason], null, null);

    private static bool IsLinked(string source) =>
        FolderLinks.IsLink(new DirectoryInfo(OutputLocation.DirectoryFor(Path.GetFullPath(source))));

    private static ProcessingRecordStore StoreFor(string source) =>
        new(OutputLocation.DirectoryFor(Path.GetFullPath(source)));
}
