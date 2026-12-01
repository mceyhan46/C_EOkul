using EOkulStudio.Core.Cropping;
using EOkulStudio.Core.Imaging;
using EOkulStudio.Core.Processing;
using EOkulStudio.Core.Results;
using OpenCvSharp;

namespace EOkulStudio.Imaging.Tests;

/// <summary>Elle kırpma düzeltme oturumu ve ekran görüntüleri.</summary>
public sealed class EditSessionTests(PipelineFixture fixture)
{
    private const int Width = 133;
    private const int Height = 171;

    private IEditSession Open(byte[] source) =>
        fixture.Pipeline.Open(source, PipelineFixture.Options, TestContext.Current.CancellationToken);

    private static byte[] TwoPeople() => TestImages.Transform(sample =>
    {
        var result = new Mat();
        Cv2.HConcat([sample, sample], result);
        return result;
    });

    private static double Difference(PixelImage preview, byte[] jpeg)
    {
        using var decoded = TestImages.DecodeColor(jpeg);
        var expected = Renderer.Bytes(decoded);
        preview.Bgr.Length.Should().Be(expected.Length);
        return preview.Bgr.Zip(expected).Average(p => (double)Math.Abs(p.First - p.Second));
    }

    [Fact]
    public void The_programs_own_frame_gives_the_automatic_output()
    {
        var source = TestImages.SampleBytes();
        var automatic = fixture.Run(source);
        using var session = Open(source);

        (session.Width, session.Height).Should().Be((512, 512));
        (session.Display.Width, session.Display.Height).Should().Be((512, 512));
        session.Display.Bgr.Length.Should().Be(512 * 512 * 3);
        session.Faces.Count.Should().Be(1);
        var crop = session.AutoCrop(0, TestContext.Current.CancellationToken);
        var rendered = session.Render(crop, TestContext.Current.CancellationToken);

        crop.Should().Be(automatic.Crop);
        rendered.Issues.Should().Equal(automatic.Issues);
        rendered.Jpeg!.SequenceEqual(automatic.Jpeg!).Should().BeTrue();
        var preview = session.Preview(crop, TestContext.Current.CancellationToken)!;
        (preview.Width, preview.Height).Should().Be((Width, Height));
        Difference(preview, rendered.Jpeg!).Should().BeLessThan(2);
    }

    [Fact]
    public void A_manual_frame_depends_only_on_the_frame()
    {
        var source = TestImages.SampleBytes();
        using var first = Open(source);
        using var second = Open(source);
        var auto = first.AutoCrop(0, TestContext.Current.CancellationToken);
        var manual = FrameEditor.Rotate(FrameEditor.Zoom(auto, 1.15, auto.Center, 512, 512), 4);

        // İlk oturumda arada başka önizlemeler yapılmış olsun.
        first.Preview(FrameEditor.Move(manual, 30, 10, 512, 512), TestContext.Current.CancellationToken);
        var preview = first.Preview(manual, TestContext.Current.CancellationToken)!;
        var a = first.Render(manual, TestContext.Current.CancellationToken);
        var b = second.Render(manual, TestContext.Current.CancellationToken);

        a.Crop.Should().Be(manual);
        a.Jpeg!.SequenceEqual(b.Jpeg!).Should().BeTrue();
        a.Issues.Should().Equal(b.Issues);
        JpegFile.ReadSize(a.Jpeg!).Should().Be((Width, Height));
        var difference = Difference(preview, a.Jpeg!);
        TestContext.Current.TestOutputHelper?.WriteLine($"önizleme ile çıktı farkı: {difference:0.000}");
        // Önizleme, sürüklerken yakın bir çerçevenin dar bölgesinde çıkan maskeyi yeniden kullanır; kayıt ise çerçevenin
        // kendi bölgesinde çıkar. Saç kenarlarında küçük fark beklenir; kaydedilen çıktının kendisi yukarıda birebir
        // denetlendi.
        difference.Should().BeLessThan(8);
    }

    [Fact]
    public void Moving_the_frame_moves_the_preview()
    {
        using var session = Open(TestImages.SampleBytes());
        var auto = session.AutoCrop(0, TestContext.Current.CancellationToken);

        var before = session.Preview(auto, TestContext.Current.CancellationToken)!;
        var after = session.Preview(
            FrameEditor.Nudge(auto, 1, 0, large: true, 512, 512), TestContext.Current.CancellationToken)!;

        before.Bgr.SequenceEqual(after.Bgr).Should().BeFalse();
    }

    [Fact]
    public void A_very_small_frame_is_marked_low_resolution()
    {
        using var session = Open(TestImages.SampleBytes());
        var auto = session.AutoCrop(0, TestContext.Current.CancellationToken);
        var small = FrameEditor.Zoom(auto, auto.Height / 120, auto.Center, 512, 512);

        var result = session.Render(small, TestContext.Current.CancellationToken);

        result.Issues.Should().Contain(IssueCode.LowResolution);
        JpegFile.ReadSize(result.Jpeg!).Should().Be((Width, Height));
    }

    [Fact]
    public void One_of_several_faces_can_be_chosen()
    {
        var source = TwoPeople();
        fixture.Run(source).Issues.Should().Equal(IssueCode.MultipleFaces);
        using var session = Open(source);

        session.Faces.Count.Should().Be(2);
        session.Faces[0].Center.X.Should().BeLessThan(512);
        session.Faces[1].Center.X.Should().BeGreaterThan(512);
        var right = session.AutoCrop(1, TestContext.Current.CancellationToken);
        var left = session.AutoCrop(0, TestContext.Current.CancellationToken);

        left.CenterX.Should().BeLessThan(512);
        right.CenterX.Should().BeGreaterThan(512);
        var result = session.Render(right, TestContext.Current.CancellationToken);
        JpegFile.ReadSize(result.Jpeg!).Should().Be((Width, Height));
        result.Issues.Should().NotContain(IssueCode.MultipleFaces);
    }

    [Fact]
    public void A_picture_without_a_person_gives_no_output()
    {
        var source = TestImages.Transform(sample => new Mat(sample.Size(), MatType.CV_8UC3, Scalar.All(128)));
        using var session = Open(source);

        session.Faces.Count.Should().Be(0);
        var frame = FrameEditor.Default(512, 512, PipelineFixture.Options.Crop);
        var result = session.Render(frame, TestContext.Current.CancellationToken);

        result.Issues.Should().Equal(IssueCode.BackgroundFailed);
        result.Jpeg.Should().BeNull();
        session.Preview(frame, TestContext.Current.CancellationToken).Should().BeNull();
    }

    [Fact]
    public void Without_cleaning_the_session_gives_the_automatic_output_and_can_switch()
    {
        var source = TestImages.SampleBytes();
        var kept = fixture.Run(source, options: PipelineFixture.Keep);
        var cleaned = fixture.Run(source);
        using var session = fixture.Pipeline.Open(
            source, PipelineFixture.Keep, TestContext.Current.CancellationToken);
        session.RemoveBackground.Should().BeFalse();
        var crop = session.AutoCrop(0, TestContext.Current.CancellationToken);

        var first = session.Render(crop, TestContext.Current.CancellationToken);
        var preview = session.Preview(crop, TestContext.Current.CancellationToken)!;
        session.RemoveBackground = true;
        var second = session.Render(crop, TestContext.Current.CancellationToken);

        crop.Should().Be(kept.Crop);
        first.Jpeg!.SequenceEqual(kept.Jpeg!).Should().BeTrue();
        first.Issues.Should().Equal(kept.Issues);
        second.Jpeg!.SequenceEqual(cleaned.Jpeg!).Should().BeTrue();
        Difference(preview, first.Jpeg!).Should().BeLessThan(3);
    }

    [Fact]
    public void A_manual_frame_can_keep_the_background()
    {
        using var session = fixture.Pipeline.Open(
            TestImages.SampleBytes(), PipelineFixture.Keep, TestContext.Current.CancellationToken);
        var auto = session.AutoCrop(0, TestContext.Current.CancellationToken);
        var manual = FrameEditor.Rotate(FrameEditor.Zoom(auto, 1.15, auto.Center, 512, 512), 4);

        var preview = session.Preview(manual, TestContext.Current.CancellationToken)!;
        var result = session.Render(manual, TestContext.Current.CancellationToken);

        result.Crop.Should().Be(manual);
        Difference(preview, result.Jpeg!).Should().BeLessThan(3);
    }

    [Fact]
    public void Without_cleaning_a_picture_without_a_person_can_still_be_cropped()
    {
        var source = TestImages.Transform(sample => new Mat(sample.Size(), MatType.CV_8UC3, Scalar.All(128)));
        using var session = fixture.Pipeline.Open(
            source, PipelineFixture.Keep, TestContext.Current.CancellationToken);

        var frame = FrameEditor.Default(512, 512, PipelineFixture.Keep.Crop);
        var result = session.Render(frame, TestContext.Current.CancellationToken);

        JpegFile.ReadSize(result.Jpeg!).Should().Be((Width, Height));
        session.Preview(frame, TestContext.Current.CancellationToken).Should().NotBeNull();
    }

    [Fact]
    public void A_broken_file_cannot_be_opened()
    {
        var act = () => { Open([1, 2, 3]); };

        act.Should().Throw<InvalidDataException>();
        fixture.Pipeline.Thumbnail([1, 2, 3], 100).Should().BeNull();
    }

    [Theory]
    [InlineData(200, 150)]
    [InlineData(800, 600)]
    [InlineData(5000, 4000)]
    public void Thumbnails_are_reduced_but_never_enlarged(int maxSide, int expectedHeight)
    {
        var source = TestImages.Transform(sample => TestImages.Resized(sample, 3200, 2400));
        using var decoded = ImageDecoder.Decode(source);
        var jpeg = TestImages.Encode(decoded, ".jpg");

        foreach (var content in (byte[][])[source, jpeg])
        {
            var thumbnail = fixture.Pipeline.Thumbnail(content, maxSide)!;

            thumbnail.Width.Should().Be(Math.Min(maxSide, 3200));
            thumbnail.Height.Should().Be(Math.Min(expectedHeight, 2400));
            thumbnail.Bgr.Length.Should().Be(thumbnail.Width * thumbnail.Height * 3);
        }
    }

    [Fact]
    public void A_closed_session_refuses_work()
    {
        var session = Open(TestImages.SampleBytes());
        session.Dispose();
        session.Dispose();

        var act = () => { session.AutoCrop(0); };

        act.Should().Throw<ObjectDisposedException>();
    }
}
