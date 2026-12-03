using System.Security.Cryptography;
using System.Text;
using EOkulStudio.Core.Cropping;
using EOkulStudio.Core.Files;
using EOkulStudio.Core.Processing;
using EOkulStudio.Core.Records;
using EOkulStudio.Core.Results;
using EOkulStudio.Core.Settings;

namespace EOkulStudio.Infrastructure.Tests;

public sealed class BatchEntryTests : IDisposable
{
    private readonly TempFolder _temp = new();
    private readonly FakePipeline _pipeline = new();

    public void Dispose() => _temp.Dispose();

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_record_tells_whether_the_background_was_removed(bool removeBackground)
    {
        var photo = _temp.File("a.jpg", "a");
        var options = new BatchOptions(
            PipelineOptions.From(new AppSettings()) with { RemoveBackground = removeBackground },
            ExistingOutputPolicy.Skip);

        var results = await new BatchRunner(_pipeline)
            .RunAsync([photo], options, null, TestContext.Current.CancellationToken);

        results.Single().Entry!.BackgroundRemoved.Should().Be(removeBackground);
    }

    private async Task<BatchItem> Run(string photo, ExistingOutputPolicy policy = ExistingOutputPolicy.Skip, bool keepManual = false)
    {
        var options = new BatchOptions(PipelineOptions.From(new AppSettings()), policy, KeepManual: keepManual);
        var results = await new BatchRunner(_pipeline)
            .RunAsync([photo], options, null, TestContext.Current.CancellationToken);
        return results.Single();
    }

    private ProcessingRecordStore Store() => new(_temp.Combine("E_Okul"));

    [Fact]
    public async Task Processed_and_skipped_photos_carry_their_record()
    {
        var photo = _temp.File("a.jpg", "bulanık");

        var first = await Run(photo);
        var second = await Run(photo);

        first.Entry!.Status.Should().Be(PhotoStatus.NeedsReview);
        second.Skipped.Should().BeTrue();
        second.Entry!.Issues.Should().Equal(IssueCode.Blurry);
    }

    [Fact]
    public async Task A_skipped_unknown_file_has_no_record()
    {
        var photo = _temp.File("a.jpg", "a");
        _temp.File("E_Okul/a.jpg", "başkasının");

        var result = await Run(photo);

        result.Skipped.Should().BeTrue();
        result.Entry.Should().BeNull();
    }

    [Fact]
    public async Task Manual_output_survives_overwriting_when_asked()
    {
        var photo = _temp.File("a.jpg", "a");
        await Run(photo);
        Store().Upsert(Store().Load().Record.Find("a.jpg")! with { ManuallyAdjusted = true });

        var kept = await Run(photo, ExistingOutputPolicy.Overwrite, keepManual: true);
        kept.Skipped.Should().BeTrue();
        kept.Entry!.ManuallyAdjusted.Should().BeTrue();
        _pipeline.Processed.Should().HaveCount(1);

        var replaced = await Run(photo, ExistingOutputPolicy.Overwrite);
        replaced.Entry!.ManuallyAdjusted.Should().BeFalse();
        _pipeline.Processed.Should().HaveCount(2);
    }
}

public sealed class ReviewServiceTests : IDisposable
{
    private readonly TempFolder _temp = new();
    private readonly List<Exception> _errors = [];
    private static readonly PipelineOptions Pipeline = PipelineOptions.From(new AppSettings());
    private static readonly RotatedCrop Crop = new(10, 20, 133, 171, 3);

    public void Dispose() => _temp.Dispose();

    private ReviewService Service() => new(onError: (_, error) => _errors.Add(error));
    private ProcessingRecordStore Store() => new(_temp.Combine("E_Okul"));
    private string Output(string name) => _temp.Combine("E_Okul", name);

    private static PipelineResult Result(string content, params IssueCode[] issues) =>
        new(FakePipeline.Jpeg(133, 171, Encoding.UTF8.GetBytes(content)), issues, Crop);

    private SaveResult Save(string photo, PipelineResult result, bool manual = true) =>
        Service().Save(photo, File.ReadAllBytes(photo), result, Pipeline, "sahte", manual);

    private SaveResult Change(FakePhotoStudio studio, string photo, bool removeBackground) =>
        Service().ChangeBackground(
            studio, photo, Store().Load().Record.Find(Path.GetFileName(photo))!,
            Pipeline with { RemoveBackground = removeBackground }, TestContext.Current.CancellationToken);

    [Fact]
    public void Background_can_be_removed_and_brought_back()
    {
        var photo = _temp.File("a.jpg", "asıl");
        Save(photo, Result("ilk"), manual: false);
        var studio = new FakePhotoStudio();

        var cleaned = Change(studio, photo, removeBackground: true);
        var afterCleaning = File.ReadAllBytes(Output("a.jpg"));
        var restored = Change(studio, photo, removeBackground: false);

        cleaned.Saved.Should().BeTrue();
        cleaned.Entry!.BackgroundRemoved.Should().BeTrue();
        cleaned.Entry.ManuallyAdjusted.Should().BeFalse();
        restored.Entry!.HasCleanBackground.Should().BeFalse();
        File.ReadAllBytes(Output("a.jpg")).SequenceEqual(afterCleaning).Should().BeFalse();
        studio.Calls.Select(c => (c.Kind, c.RemoveBackground))
            .Should().Equal(("otomatik", true), ("otomatik", false));
        Directory.GetFiles(_temp.Combine("E_Okul"), "*.jpg").Should().ContainSingle();
        File.ReadAllText(photo).Should().Be("asıl");
        _errors.Should().BeEmpty();
    }

    [Fact]
    public void Changing_the_background_keeps_the_manual_frame()
    {
        var photo = _temp.File("a.jpg", "asıl");
        Save(photo, Result("elle", IssueCode.LowResolution));
        var studio = new FakePhotoStudio { Issues = [IssueCode.LowResolution] };

        var saved = Change(studio, photo, removeBackground: true);

        studio.Calls.Should().Equal(("çerçeve", true, (RotatedCrop?)Crop));
        saved.Status.Should().Be(PhotoStatus.Success);
        saved.Entry!.ManuallyAdjusted.Should().BeTrue();
        saved.Entry.Crop.Should().Be(Crop);
    }

    [Fact]
    public void An_uncertain_cleaning_of_a_manual_frame_needs_review()
    {
        var photo = _temp.File("a.jpg", "asıl");
        Save(photo, Result("elle"));
        var studio = new FakePhotoStudio { Issues = [IssueCode.UncertainBackground] };

        var saved = Change(studio, photo, removeBackground: true);

        saved.Status.Should().Be(PhotoStatus.NeedsReview);
        saved.Entry!.ManuallyAdjusted.Should().BeTrue();
    }

    [Fact]
    public void A_changed_source_is_processed_automatically()
    {
        var photo = _temp.File("a.jpg", "asıl");
        Save(photo, Result("elle"));
        File.WriteAllText(photo, "yeni");
        var studio = new FakePhotoStudio();

        var saved = Change(studio, photo, removeBackground: true);

        studio.Calls.Select(c => c.Kind).Should().Equal("otomatik");
        saved.Entry!.ManuallyAdjusted.Should().BeFalse();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_old_output_stays_when_the_background_cannot_be_removed(bool manual)
    {
        var photo = _temp.File("a.jpg", "asıl");
        Save(photo, Result("ilk"), manual);
        var before = File.ReadAllBytes(Output("a.jpg"));

        var saved = Change(new FakePhotoStudio { Fails = true }, photo, removeBackground: true);

        saved.Saved.Should().BeFalse();
        saved.Issues.Should().Equal(IssueCode.BackgroundFailed);
        File.ReadAllBytes(Output("a.jpg")).Should().Equal(before);
        Store().Load().Record.Find("a.jpg")!.HasCleanBackground.Should().BeFalse();
    }

    [Fact]
    public void A_missing_source_cannot_be_changed()
    {
        var photo = _temp.File("a.jpg", "asıl");
        Save(photo, Result("ilk"));
        var entry = Store().Load().Record.Find("a.jpg")!;
        File.Delete(photo);

        var saved = Service().ChangeBackground(
            new FakePhotoStudio(), photo, entry, Pipeline, TestContext.Current.CancellationToken);

        saved.Saved.Should().BeFalse();
        saved.Issues.Should().Equal(IssueCode.FileNotFound);
        File.Exists(Output("a.jpg")).Should().BeTrue();
    }

    [Fact]
    public void Manual_save_writes_the_output_and_records_it_as_adjusted()
    {
        var photo = _temp.File("a.jpg", "asıl");

        var saved = Save(photo, Result("elle", IssueCode.Blurry));

        saved.Saved.Should().BeTrue();
        saved.Status.Should().Be(PhotoStatus.Success);
        saved.Issues.Should().Equal(IssueCode.Blurry);
        saved.OutputPath.Should().Be(Output("a.jpg"));
        var entry = Store().Load().Record.Find("a.jpg")!;
        entry.ManuallyAdjusted.Should().BeTrue();
        entry.Crop.Should().Be(Crop);
        entry.ModelId.Should().Be("sahte");
        entry.SettingsVersion.Should().Be(Pipeline.Version);
        entry.SourceSha256.Should().Be(Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(photo))));
        File.ReadAllText(photo).Should().Be("asıl");
        _errors.Should().BeEmpty();
    }

    [Fact]
    public void Size_limit_still_needs_review_after_a_manual_save()
    {
        var photo = _temp.File("a.jpg", "asıl");

        var saved = Save(photo, Result("elle", IssueCode.FileSizeOutOfRange));

        saved.Status.Should().Be(PhotoStatus.NeedsReview);
        ReviewService.CanApprove(saved.Entry).Should().BeFalse();
        Service().Approve(photo).Should().BeNull();
    }

    [Fact]
    public void Retry_keeps_the_automatic_status_and_replaces_its_own_output()
    {
        var photo = _temp.File("a.jpg", "asıl");
        Save(photo, Result("bir"));
        var before = File.ReadAllBytes(Output("a.jpg"));

        var saved = Save(photo, Result("iki", IssueCode.Blurry), manual: false);

        saved.Status.Should().Be(PhotoStatus.NeedsReview);
        saved.Entry!.ManuallyAdjusted.Should().BeFalse();
        File.ReadAllBytes(Output("a.jpg")).SequenceEqual(before).Should().BeFalse();
        Directory.GetFiles(_temp.Combine("E_Okul"), "*.jpg").Should().ContainSingle();
    }

    [Fact]
    public void A_file_the_program_did_not_write_is_never_replaced()
    {
        var photo = _temp.File("a.jpg", "asıl");
        var other = _temp.File("E_Okul/a.jpg", "başkasının");
        _temp.File("E_Okul/a_2.jpg", "o da");

        var saved = Save(photo, Result("elle"));

        saved.OutputPath.Should().Be(Output("a_3.jpg"));
        File.ReadAllText(other).Should().Be("başkasının");
        Store().Load().Record.Find("a.jpg")!.OutputName.Should().Be("a_3.jpg");

        // İkinci kayıt artık kendi dosyasının üzerine yazar.
        Save(photo, Result("elle 2")).OutputPath.Should().Be(Output("a_3.jpg"));
    }

    [Fact]
    public void A_new_name_does_not_take_another_photos_name()
    {
        var photo = _temp.File("a.jpg", "asıl");
        _temp.File("a_2.jpg", "başka fotoğraf");
        _temp.File("E_Okul/a.jpg", "başkasının");

        Save(photo, Result("elle")).OutputPath.Should().Be(Output("a_3.jpg"));
    }

    [Fact]
    public void A_failed_manual_save_leaves_everything_as_it_was()
    {
        var photo = _temp.File("a.jpg", "asıl");
        Save(photo, Result("bir"));
        var before = _temp.Snapshot();

        var saved = Save(photo, PipelineResult.Failed(IssueCode.BackgroundFailed));

        saved.Saved.Should().BeFalse();
        saved.Issues.Should().Equal(IssueCode.BackgroundFailed);
        _temp.Snapshot().Should().Equal(before);
    }

    [Fact]
    public void A_failed_retry_is_recorded_and_keeps_the_old_output()
    {
        var photo = _temp.File("a.jpg", "asıl");
        Save(photo, Result("bir"));

        var saved = Save(photo, PipelineResult.Failed(IssueCode.NoFace), manual: false);

        saved.Saved.Should().BeTrue();
        saved.Status.Should().Be(PhotoStatus.Failed);
        saved.OutputPath.Should().BeNull();
        File.Exists(Output("a.jpg")).Should().BeTrue();
        var entry = Store().Load().Record.Find("a.jpg")!;
        entry.HasOutput.Should().BeFalse();
        entry.OutputSha256.Should().NotBeNull();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_result_without_a_picture_is_a_processing_error(bool manual)
    {
        var photo = _temp.File("a.jpg", "asıl");

        var saved = Save(photo, new PipelineResult(null, [], null), manual);

        saved.Issues.Should().Equal(IssueCode.ProcessingError);
        Directory.Exists(_temp.Combine("E_Okul")).Should().BeFalse();
    }

    [Fact]
    public void Wrong_size_output_is_not_written()
    {
        var photo = _temp.File("a.jpg", "asıl");

        var saved = Save(photo, new PipelineResult(FakePipeline.Jpeg(10, 10, [1]), [], null));

        saved.Saved.Should().BeFalse();
        saved.Issues.Should().Equal(IssueCode.ProcessingError);
        Directory.Exists(_temp.Combine("E_Okul")).Should().BeFalse();
        _errors.Should().ContainSingle();
    }

    [Fact]
    public void Linked_or_unwritable_output_folders_are_reported()
    {
        var photo = _temp.File("9A/a.jpg", "asıl");
        var link = _temp.Combine("9A", "E_Okul");
        Directory.CreateSymbolicLink(link, _temp.Combine("9A"));
        try
        {
            Save(photo, Result("elle")).Issues.Should().Equal(IssueCode.OutputNotWritable);
            Service().Approve(photo).Should().BeNull();
            File.ReadAllText(photo).Should().Be("asıl");
        }
        finally
        {
            Directory.Delete(link);
        }

        _temp.File("9A/E_Okul", "klasör yerine dosya");
        Save(photo, Result("elle")).Issues.Should().Equal(IssueCode.OutputNotWritable);
    }

    [Fact]
    public void A_photo_inside_an_output_folder_is_refused()
    {
        var photo = _temp.File("E_Okul/a.jpg", "asıl");

        Save(photo, Result("elle")).Issues.Should().Equal(IssueCode.InsideOutputFolder);
        File.ReadAllText(photo).Should().Be("asıl");
    }

    [Fact]
    public void Approval_turns_review_into_success_without_touching_the_file()
    {
        var photo = _temp.File("a.jpg", "asıl");
        Save(photo, Result("bir", IssueCode.Blurry), manual: false);
        var written = File.ReadAllBytes(Output("a.jpg"));

        var approved = Service().Approve(photo);

        approved!.Status.Should().Be(PhotoStatus.Success);
        approved.Approved.Should().BeTrue();
        approved.Issues.Should().Equal(IssueCode.Blurry);
        Store().Load().Record.Find("a.jpg")!.Approved.Should().BeTrue();
        File.ReadAllBytes(Output("a.jpg")).Should().Equal(written);
        Service().Approve(photo).Should().BeNull();
    }

    [Fact]
    public void Only_a_review_result_can_be_approved()
    {
        var photo = _temp.File("a.jpg", "asıl");

        ReviewService.CanApprove(null).Should().BeFalse();
        Service().Approve(photo).Should().BeNull();
        Save(photo, Result("bir"), manual: false);
        Service().Approve(photo).Should().BeNull();
    }

    [Fact]
    public void Manual_outputs_are_counted()
    {
        var a = _temp.File("a.jpg", "a");
        var b = _temp.File("b.jpg", "b");
        var c = _temp.File("başka/c.jpg", "c");
        Save(a, Result("a"));
        Save(b, Result("b"), manual: false);

        Service().CountManualOutputs([a, b, c]).Should().Be(1);
        File.Delete(Output("a.jpg"));
        Service().CountManualOutputs([a, b, c]).Should().Be(0);
    }
}

public sealed class JobStoreTests : IDisposable
{
    private readonly TempFolder _temp = new();
    private readonly List<Exception> _errors = [];

    public void Dispose() => _temp.Dispose();

    private JobStore Store() => new(_temp.Combine("veri", "job.json"), (_, error) => _errors.Add(error));

    [Fact]
    public void A_job_is_remembered_until_cleared()
    {
        Store().Load().Should().BeNull();
        Store().Save(new Job([@"D:\Fotoğraflar\5-A"], true, 120, 37));

        var job = Store().Load()!;

        job.Inputs.Should().Equal(@"D:\Fotoğraflar\5-A");
        job.IncludeSubfolders.Should().BeTrue();
        (job.Total, job.Done).Should().Be((120, 37));
        Store().Clear();
        Store().Load().Should().BeNull();
        Store().Clear();
        _errors.Should().BeEmpty();
    }

    [Theory]
    [InlineData("{ bozuk")]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("""{"inputs":[""],"includeSubfolders":true,"total":1,"done":0}""")]
    public void A_broken_job_file_is_ignored(string content)
    {
        _temp.File("veri/job.json", content);

        Store().Load().Should().BeNull();
    }

    [Fact]
    public void Saving_problems_do_not_stop_the_work()
    {
        _temp.File("veri", "klasör yerine dosya");

        Store().Save(new Job(["x"], false, 1, 0));

        _errors.Should().ContainSingle();
    }
}
