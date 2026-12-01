using System.IO;
using EOkulStudio.Core.Results;
using EOkulStudio.Core.Review;
using EOkulStudio.Desktop.ViewModels;
using static EOkulStudio.Desktop.Tests.TestCommands;

namespace EOkulStudio.Desktop.Tests;

public sealed class ProcessingFlowTests : IDisposable
{
    private readonly TestStudio _app = new();

    public void Dispose() => _app.Dispose();

    private void ThreePhotos()
    {
        _app.Photo("a.jpg", "iyi");
        _app.Photo("b.jpg", "bulanık");
        _app.Photo("c.jpg", "yüzsüz");
    }

    [Fact]
    public async Task Choosing_a_folder_processes_it_and_opens_the_results()
    {
        ThreePhotos();
        var source = File.ReadAllBytes(Path.Combine(_app.Folder, "a.jpg"));

        var results = await _app.RunFolder();

        results.AllCount.Should().Be(3);
        results.SuccessCount.Should().Be(1);
        results.ReviewCount.Should().Be(1);
        results.FailedCount.Should().Be(1);
        results.ShowsReview.Should().BeTrue();
        results.ShowsFailed.Should().BeTrue();
        results.Visible.Select(i => i.FileName).Should().Equal("b.jpg", "c.jpg");
        results.Selected!.FileName.Should().Be("b.jpg");
        results.IsCancelled.Should().BeFalse();
        File.Exists(_app.Output("a.jpg")).Should().BeTrue();
        File.Exists(_app.Output("c.jpg")).Should().BeFalse();
        File.ReadAllBytes(Path.Combine(_app.Folder, "a.jpg")).SequenceEqual(source).Should().BeTrue();
        _app.Context.Jobs.Load().Should().BeNull();
        _app.Context.Settings.Current.RecentFolders.Contains(_app.Folder).Should().BeTrue();
    }

    [Fact]
    public async Task Without_auto_start_nothing_is_written_until_confirmed()
    {
        ThreePhotos();
        _app.Context.Settings.Update(s => s with { AutoStart = false });
        _app.Dialogs.Folder = _app.Folder;
        var start = (StartViewModel)_app.Shell.Screen;

        var running = start.PickFolderCommand.Run();
        var processing = (ProcessingViewModel)_app.Shell.Screen;
        await Until(() => processing.IsWaiting, "başlatma onayı");
        Directory.Exists(Path.Combine(_app.Folder, "E_Okul")).Should().BeFalse();
        processing.Heading.Should().Be("3 fotoğraf bulundu");
        await processing.StartCommand.Run();
        await running;

        _app.Shell.Screen.Should().BeOfType<ResultsViewModel>();
        File.Exists(_app.Output("a.jpg")).Should().BeTrue();
    }

    [Fact]
    public async Task Giving_up_before_the_start_returns_to_the_first_screen()
    {
        ThreePhotos();
        _app.Context.Settings.Update(s => s with { AutoStart = false });
        _app.Dialogs.Folder = _app.Folder;
        var running = ((StartViewModel)_app.Shell.Screen).PickFolderCommand.Run();
        var processing = (ProcessingViewModel)_app.Shell.Screen;
        await Until(() => processing.IsWaiting, "başlatma onayı");

        await processing.CancelCommand.Run();
        await running;

        _app.Shell.Screen.Should().BeOfType<StartViewModel>();
        _app.Dialogs.Asked.Should().BeEmpty();
        Directory.Exists(Path.Combine(_app.Folder, "E_Okul")).Should().BeFalse();
    }

    [Fact]
    public async Task An_empty_folder_is_explained()
    {
        _app.Dialogs.Folder = _app.Folder;

        await ((StartViewModel)_app.Shell.Screen).PickFolderCommand.Run();

        _app.Shell.Screen.Should().BeOfType<StartViewModel>();
        _app.Dialogs.Shown.Should().Equal("Fotoğraf bulunamadı");
    }

    [Fact]
    public async Task Cancelling_asks_first_and_the_work_can_be_resumed()
    {
        for (var i = 0; i < 40; i++) _app.Photo($"f{i:00}.jpg", "iyi " + i);
        using var gate = new ManualResetEventSlim();
        _app.Studio.Before = (name, token) =>
        {
            if (!name.EndsWith("f00.jpg", StringComparison.Ordinal)) gate.Wait(token);
        };
        _app.Dialogs.Folder = _app.Folder;
        var running = ((StartViewModel)_app.Shell.Screen).PickFolderCommand.Run();
        var processing = (ProcessingViewModel)_app.Shell.Screen;
        await Until(() => processing.Done >= 1, "ilk fotoğraf");

        // İlk soruda "Sürdür".
        _app.Dialogs.Answers.Enqueue(false);
        await processing.CancelCommand.Run();
        _app.Shell.Screen.Should().BeSameAs(processing);
        _app.Dialogs.Answers.Enqueue(true);
        await processing.CancelCommand.Run();
        await running;

        var results = _app.Shell.Screen.Should().BeOfType<ResultsViewModel>().Which;
        results.IsCancelled.Should().BeTrue();
        _app.Dialogs.Asked.Count.Should().Be(2);
        _app.Context.Jobs.Load()!.Total.Should().Be(40);

        _app.Studio.Before = null;
        await results.ResumeCommand.Run();

        var finished = _app.Shell.Screen.Should().BeOfType<ResultsViewModel>().Which;
        finished.IsCancelled.Should().BeFalse();
        finished.AllCount.Should().Be(40);
        finished.SuccessCount.Should().Be(40);
        _app.Context.Jobs.Load().Should().BeNull();
    }

    [Fact]
    public async Task An_unfinished_job_is_offered_on_the_first_screen_and_can_be_dismissed()
    {
        _app.Context.Jobs.Save(new Infrastructure.Job([_app.Folder], true, 10, 4));
        var start = new StartViewModel(_app.Context, (_, _, _) => Task.CompletedTask);

        start.HasResume.Should().BeTrue();
        start.ResumeText.Should().Contain("(4 / 10)");
        await start.DismissResumeCommand.Run();

        start.HasResume.Should().BeFalse();
        _app.Context.Jobs.Load().Should().BeNull();
    }
}

public sealed class ReviewScreenTests : IDisposable
{
    private readonly TestStudio _app = new();

    public void Dispose() => _app.Dispose();

    [Fact]
    public async Task Approving_marks_success_and_moves_on()
    {
        _app.Photo("a.jpg", "bulanık 1");
        _app.Photo("b.jpg", "bulanık 2");
        var results = await _app.RunFolder();
        var first = results.Selected!;
        var output = File.ReadAllBytes(_app.Output("a.jpg"));

        await results.ApproveCommand.Run();

        first.Status.Should().Be(PhotoStatus.Success);
        first.IssueTitle.Should().Be("Onaylandı.");
        results.Selected!.FileName.Should().Be("b.jpg");
        results.SuccessCount.Should().Be(1);
        results.Visible.Count.Should().Be(2);
        File.ReadAllBytes(_app.Output("a.jpg")).SequenceEqual(output).Should().BeTrue();
    }

    [Fact]
    public async Task Filters_change_the_visible_photos_and_the_selection()
    {
        _app.Photo("a.jpg", "iyi");
        _app.Photo("b.jpg", "bulanık");
        var results = await _app.RunFolder();

        await results.FilterCommand.Run(StatusFilter.All);
        results.Visible.Count.Should().Be(2);
        results.Step(-1);
        results.Selected!.FileName.Should().Be("a.jpg");
        await results.FilterCommand.Run(StatusFilter.Failed);

        results.IsEmpty.Should().BeTrue();
        results.HasSelection.Should().BeFalse();
        results.ApproveCommand.CanExecute(null).Should().BeFalse();
    }

    [Fact]
    public async Task A_corrected_crop_is_saved_and_retrying_asks_before_replacing_it()
    {
        _app.Photo("a.jpg", "bulanık");
        var results = await _app.RunFolder();
        var item = results.Selected!;
        var automatic = File.ReadAllBytes(_app.Output("a.jpg"));

        var editing = results.EditCommand.Run();
        var editor = _app.Shell.Screen.Should().BeOfType<EditorViewModel>().Which;
        await editing;
        await Until(() => editor.Preview is not null, "önizleme");
        editor.Nudge(1, 0, large: true);
        editor.RotateBy(2);
        editor.AngleText.Should().Be("1,0°");
        await editor.SaveCommand.Run();

        _app.Shell.Screen.Should().BeSameAs(results);
        item.Status.Should().Be(PhotoStatus.Success);
        item.Entry!.ManuallyAdjusted.Should().BeTrue();
        File.ReadAllBytes(_app.Output("a.jpg")).SequenceEqual(automatic).Should().BeFalse();

        var manual = File.ReadAllBytes(_app.Output("a.jpg"));
        _app.Dialogs.Answers.Enqueue(false);
        await results.RetryCommand.Run();
        File.ReadAllBytes(_app.Output("a.jpg")).SequenceEqual(manual).Should().BeTrue();
        _app.Dialogs.Answers.Enqueue(true);
        await results.RetryCommand.Run();

        File.ReadAllBytes(_app.Output("a.jpg")).SequenceEqual(automatic).Should().BeTrue();
        item.Status.Should().Be(PhotoStatus.NeedsReview);
        _app.Errors.Should().BeEmpty();
    }

    [Fact]
    public async Task With_two_faces_one_must_be_chosen_and_cancel_changes_nothing()
    {
        _app.Photo("a.jpg", "iki yüz");
        var results = await _app.RunFolder();
        results.Selected!.Summary.Should().Be(IssueCatalog.ShortName(IssueCode.MultipleFaces));

        var editing = results.EditCommand.Run();
        var editor = (EditorViewModel)_app.Shell.Screen;
        await editing;

        editor.NeedsFaceChoice.Should().BeTrue();
        editor.SaveCommand.CanExecute(null).Should().BeFalse();
        editor.FaceChoices.Select(c => c.Text).Should().Equal("1. yüz (soldaki)", "2. yüz (sağdaki)");
        await editor.ChooseFaceCommand.Run(1);
        editor.Crop!.Value.CenterX.Should().Be(700);
        editor.NeedsFaceChoice.Should().BeFalse();
        await editor.CancelCommand.Run();

        _app.Shell.Screen.Should().BeSameAs(results);
        File.Exists(_app.Output("a.jpg")).Should().BeFalse();
    }

    [Fact]
    public async Task The_background_is_removed_only_when_asked_and_can_be_brought_back()
    {
        _app.Photo("a.jpg", "iyi");
        var results = await _app.RunFolder();
        var item = results.Selected!;
        var original = File.ReadAllBytes(_app.Output("a.jpg"));

        item.HasCleanBackground.Should().BeFalse();
        results.BackgroundText.Should().Be("Arka Planı Temizle");
        results.CleanableCount.Should().Be(1);
        await results.BackgroundCommand.Run();

        item.HasCleanBackground.Should().BeTrue();
        results.BackgroundText.Should().Be("Arka Planı Geri Al");
        results.CleanableCount.Should().Be(0);
        results.CleanAllCommand.CanExecute(null).Should().BeFalse();
        File.ReadAllBytes(_app.Output("a.jpg")).SequenceEqual(original).Should().BeFalse();

        // Yeniden üretim seçimi korur.
        await results.RetryCommand.Run();
        item.HasCleanBackground.Should().BeTrue();

        await results.BackgroundCommand.Run();

        item.HasCleanBackground.Should().BeFalse();
        File.ReadAllBytes(_app.Output("a.jpg")).SequenceEqual(original).Should().BeTrue();
        _app.Dialogs.Shown.Should().BeEmpty();
        _app.Errors.Should().BeEmpty();
    }

    [Fact]
    public async Task A_background_that_cannot_be_removed_leaves_the_output_and_says_so()
    {
        _app.Photo("a.jpg", "iyi temizlenmez");
        var results = await _app.RunFolder();
        var original = File.ReadAllBytes(_app.Output("a.jpg"));

        await results.BackgroundCommand.Run();

        results.Selected!.Status.Should().Be(PhotoStatus.Success);
        results.Selected.HasCleanBackground.Should().BeFalse();
        File.ReadAllBytes(_app.Output("a.jpg")).SequenceEqual(original).Should().BeTrue();
        _app.Dialogs.Shown.Should().Equal("Arka plan değiştirilemedi");
        results.IsBusy.Should().BeFalse();
    }

    [Fact]
    public async Task All_backgrounds_can_be_removed_at_once()
    {
        _app.Photo("a.jpg", "iyi");
        _app.Photo("b.jpg", "bulanık");
        _app.Photo("c.jpg", "iyi temizlenmez");
        _app.Photo("d.jpg", "yüzsüz");
        var results = await _app.RunFolder();
        results.CleanableCount.Should().Be(3);
        results.CleanAllText.Should().Be("Tümünün Arka Planını Temizle (3)");

        await results.CleanAllCommand.Run();

        results.Items.Where(i => i.HasCleanBackground).Select(i => i.FileName).Should().Equal("a.jpg", "b.jpg");
        results.CleanableCount.Should().Be(1);
        results.IsCleaningAll.Should().BeFalse();
        results.IsBusy.Should().BeFalse();
        File.Exists(_app.Output("c.jpg")).Should().BeTrue();
        _app.Dialogs.Shown.Should().Equal("Bazı fotoğraflar temizlenemedi");
        _app.Errors.Should().BeEmpty();
    }

    [Fact]
    public async Task Removing_all_backgrounds_can_be_stopped()
    {
        _app.Photo("a.jpg", "iyi 1");
        _app.Photo("b.jpg", "iyi 2");
        var results = await _app.RunFolder();
        var original = File.ReadAllBytes(_app.Output("a.jpg"));
        using var gate = new ManualResetEventSlim();
        _app.Studio.Before = (_, token) => gate.Wait(token);

        var cleaning = results.CleanAllCommand.Run();
        await Until(() => results.CleaningText.EndsWith("1 / 2", StringComparison.Ordinal), "ilk fotoğraf");
        results.IsCleaningAll.Should().BeTrue();
        results.NewCommand.CanExecute(null).Should().BeFalse();
        results.BackgroundCommand.CanExecute(null).Should().BeFalse();
        await results.StopCommand.Run();
        await cleaning;

        results.IsCleaningAll.Should().BeFalse();
        results.CleanableCount.Should().Be(2);
        results.NewCommand.CanExecute(null).Should().BeTrue();
        File.ReadAllBytes(_app.Output("a.jpg")).SequenceEqual(original).Should().BeTrue();
        _app.Dialogs.Shown.Should().BeEmpty();
        _app.Errors.Should().BeEmpty();
    }

    [Fact]
    public async Task The_editor_can_remove_the_background_while_saving_the_frame()
    {
        _app.Photo("a.jpg", "iyi");
        var results = await _app.RunFolder();
        var item = results.Selected!;

        var editing = results.EditCommand.Run();
        var editor = (EditorViewModel)_app.Shell.Screen;
        await editing;
        await Until(() => editor.Preview is not null, "önizleme");
        editor.RemoveBackground.Should().BeFalse();
        editor.RemoveBackground = true;
        await Until(() => editor.Preview?.Bgr[0] == 255, "temiz önizleme");
        await editor.SaveCommand.Run();

        item.HasCleanBackground.Should().BeTrue();
        item.Entry!.ManuallyAdjusted.Should().BeTrue();

        // Yeniden açılınca fotoğrafın durumu gelir; sonuç ekranından geri alınınca çerçeve korunur.
        var frame = item.Entry.Crop;
        var again = results.EditCommand.Run();
        editor = (EditorViewModel)_app.Shell.Screen;
        await again;
        editor.RemoveBackground.Should().BeTrue();
        await editor.CancelCommand.Run();
        await results.BackgroundCommand.Run();

        item.HasCleanBackground.Should().BeFalse();
        item.Entry!.ManuallyAdjusted.Should().BeTrue();
        item.Entry.Crop.Should().Be(frame);
        _app.Errors.Should().BeEmpty();
    }

    [Fact]
    public async Task Settings_reject_text_correct_the_range_and_return_to_the_screen()
    {
        var start = _app.Shell.Screen;
        await _app.Shell.OpenSettingsCommand.Run();
        var settings = _app.Shell.Screen.Should().BeOfType<SettingsViewModel>().Which;
        settings.MinFileSizeKb.Should().Be("20");
        settings.MaxFileSizeKb.Should().Be("150");

        settings.JpegQuality = "yüksek";
        await settings.SaveCommand.Run();
        _app.Dialogs.Shown.Should().Equal("Ayarlar kaydedilmedi");
        _app.Shell.Screen.Should().BeSameAs(settings);

        settings.JpegQuality = "20";
        await settings.SaveCommand.Run();
        settings.JpegQuality.Should().Be("70");
        _app.Shell.Screen.Should().BeSameAs(settings);

        settings.AutoStart = false;
        await settings.SaveCommand.Run();

        _app.Shell.Screen.Should().BeOfType<StartViewModel>();
        _app.Shell.Screen.Should().NotBe(start);
        _app.Context.Settings.Current.AutoStart.Should().BeFalse();
        _app.Context.Settings.Current.JpegQuality.Should().Be(70);
    }
}
