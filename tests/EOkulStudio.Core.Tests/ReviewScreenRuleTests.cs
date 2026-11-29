using EOkulStudio.Core.Cropping;
using EOkulStudio.Core.Results;
using EOkulStudio.Core.Review;
using EOkulStudio.Core.Settings;

namespace EOkulStudio.Core.Tests;

public class ResultFilterTests
{
    [Theory]
    [InlineData(PhotoStatus.Success, StatusFilter.Success)]
    [InlineData(PhotoStatus.NeedsReview, StatusFilter.NeedsReview)]
    [InlineData(PhotoStatus.Failed, StatusFilter.Failed)]
    public void Each_status_has_one_filter(PhotoStatus status, StatusFilter filter)
    {
        ResultFilters.Of(status).Should().Be(filter);
        ResultFilters.Matches(filter, status).Should().BeTrue();
        ResultFilters.Matches(StatusFilter.All, status).Should().BeTrue();
        ResultFilters.Matches(StatusFilter.All ^ filter, status).Should().BeFalse();
    }

    [Theory]
    [InlineData(1, 0, StatusFilter.NeedsReview | StatusFilter.Failed)]
    [InlineData(0, 2, StatusFilter.NeedsReview | StatusFilter.Failed)]
    [InlineData(0, 0, StatusFilter.All)]
    public void Problems_are_shown_first(int review, int failed, StatusFilter expected) =>
        ResultFilters.Initial(review, failed).Should().Be(expected);

    [Theory]
    [InlineData(StatusFilter.All, StatusFilter.Failed, StatusFilter.Failed)]
    [InlineData(StatusFilter.Failed, StatusFilter.Success, StatusFilter.Failed | StatusFilter.Success)]
    [InlineData(StatusFilter.Failed | StatusFilter.Success, StatusFilter.Success, StatusFilter.Failed)]
    [InlineData(StatusFilter.Failed, StatusFilter.Failed, StatusFilter.All)]
    [InlineData(StatusFilter.Failed, StatusFilter.All, StatusFilter.All)]
    public void Buttons_toggle_their_own_status(StatusFilter current, StatusFilter clicked, StatusFilter expected) =>
        ResultFilters.Toggle(current, clicked).Should().Be(expected);
}

public class RemainingTimeTests
{
    [Fact]
    public void No_estimate_before_a_few_photos()
    {
        RemainingTime.Estimate(2, 10, TimeSpan.FromSeconds(2)).Should().BeNull();
        RemainingTime.Estimate(3, 10, TimeSpan.Zero).Should().BeNull();
        RemainingTime.Estimate(3, -1, TimeSpan.FromSeconds(1)).Should().BeNull();
        RemainingTime.Estimate(4, 10, TimeSpan.FromSeconds(2)).Should().Be(TimeSpan.FromSeconds(5));
    }

    [Theory]
    [InlineData(null, "Kalan süre hesaplanıyor")]
    [InlineData(3d, "Birkaç saniye kaldı")]
    [InlineData(33d, "Kalan süre: yaklaşık 35 sn")]
    [InlineData(58d, "Kalan süre: yaklaşık 1 dk")]
    [InlineData(200d, "Kalan süre: yaklaşık 3 dk")]
    [InlineData(3900d, "Kalan süre: yaklaşık 1 sa 5 dk")]
    public void Estimate_is_written_in_plain_words(double? seconds, string expected) =>
        RemainingTime.Describe(seconds is { } s ? TimeSpan.FromSeconds(s) : null).Should().Be(expected);

    [Theory]
    [InlineData(45.2, "45 sn")]
    [InlineData(185, "3 dk 5 sn")]
    [InlineData(-1, "0 sn")]
    public void Elapsed_time_is_written_in_plain_words(double seconds, string expected) =>
        RemainingTime.Elapsed(TimeSpan.FromSeconds(seconds)).Should().Be(expected);
}

public class LruCacheTests
{
    [Fact]
    public void Least_recently_used_item_leaves_first()
    {
        var cache = new LruCache<string, int>(2, StringComparer.OrdinalIgnoreCase);
        cache.Set("a", 1);
        cache.Set("b", 2);
        cache.TryGet("A", out var a).Should().BeTrue();
        a.Should().Be(1);
        cache.Set("c", 3);

        cache.TryGet("b", out _).Should().BeFalse();
        cache.TryGet("a", out _).Should().BeTrue();
        cache.Count.Should().Be(2);

        cache.Set("a", 4);
        cache.TryGet("a", out a);
        a.Should().Be(4);
        cache.Count.Should().Be(2);
        cache.Remove("a");
        cache.Count.Should().Be(1);
        cache.Clear();
        cache.Count.Should().Be(0);
    }
}

public class FrameEditorTests
{
    private static readonly CropRules Rules = new();
    private static readonly RotatedCrop Frame = new(500, 600, 399, 513, 0);

    private static double Ratio(RotatedCrop crop) => crop.Width / crop.Height;

    [Theory]
    [InlineData(1200, 1600)]
    [InlineData(1600, 900)]
    public void Starting_frame_fits_inside_the_photo(int width, int height)
    {
        var crop = FrameEditor.Default(width, height, Rules);

        Ratio(crop).Should().BeApproximately(Rules.Ratio, 1e-9);
        crop.OverflowOutside(width, height).Should().Be(default(Overflow));
        crop.Center.Should().Be(new PointD(width / 2.0, height / 2.0));
    }

    [Fact]
    public void Frame_centre_stays_on_the_photo()
    {
        FrameEditor.Move(Frame, -9000, 9000, 1000, 1200).Center.Should().Be(new PointD(0, 1200));
        FrameEditor.Move(Frame, 10, -20, 1000, 1200).Center.Should().Be(new PointD(510, 580));
    }

    [Fact]
    public void Arrow_keys_move_by_a_share_of_the_frame()
    {
        FrameEditor.Nudge(Frame, 1, 0, false, 2000, 2000).CenterX.Should().BeApproximately(500 + 513 * 0.005, 1e-9);
        FrameEditor.Nudge(Frame, 0, -1, true, 2000, 2000).CenterY.Should().BeApproximately(600 - 513 * 0.03, 1e-9);
    }

    [Fact]
    public void Zoom_keeps_the_ratio_and_the_point_under_the_mouse()
    {
        var anchor = Frame.ToSource(0.2, 0.7);

        var zoomed = FrameEditor.Zoom(Frame, 1.25, anchor, 2000, 2000);

        zoomed.Height.Should().BeApproximately(513 / 1.25, 1e-9);
        Ratio(zoomed).Should().BeApproximately(Ratio(Frame), 1e-9);
        zoomed.ToSource(0.2, 0.7).X.Should().BeApproximately(anchor.X, 1e-9);
        zoomed.ToSource(0.2, 0.7).Y.Should().BeApproximately(anchor.Y, 1e-9);
    }

    [Fact]
    public void Zoom_keeps_the_point_under_the_mouse_when_rotated()
    {
        var rotated = FrameEditor.Rotate(Frame, 12);
        var anchor = rotated.ToSource(0.8, 0.3);

        var zoomed = FrameEditor.Zoom(rotated, 0.8, anchor, 4000, 4000);

        zoomed.ToSource(0.8, 0.3).X.Should().BeApproximately(anchor.X, 1e-9);
        zoomed.ToSource(0.8, 0.3).Y.Should().BeApproximately(anchor.Y, 1e-9);
    }

    [Fact]
    public void Zoom_has_limits()
    {
        FrameEditor.Zoom(Frame, 1000, Frame.Center, 1000, 1200).Height.Should().Be(40);
        FrameEditor.Zoom(Frame, 0.0001, Frame.Center, 1000, 1200).Height.Should().Be(3600);
        FrameEditor.Zoom(Frame, 0, Frame.Center, 1000, 1200).Should().Be(Frame);
        FrameEditor.Zoom(Frame, double.NaN, Frame.Center, 1000, 1200).Should().Be(Frame);
        // Sınırın dışındaki bir çerçeve yakınlaştırma yönünün tersine sıçramaz.
        var tiny = Frame with { Height = 20, Width = 20 * Ratio(Frame) };
        FrameEditor.Zoom(tiny, 2, tiny.Center, 1000, 1200).Height.Should().Be(20);
    }

    [Fact]
    public void Rotation_is_limited()
    {
        FrameEditor.Rotate(Frame, 0.5).AngleDegrees.Should().Be(0.5);
        FrameEditor.Rotate(Frame, 90).AngleDegrees.Should().Be(45);
        FrameEditor.WithAngle(Frame, -90).AngleDegrees.Should().Be(-45);
        FrameEditor.WithAngle(Frame, double.NaN).Should().Be(Frame);
    }

    [Fact]
    public void Guides_follow_the_crop_rules()
    {
        var (headTop, eyes, chin) = FrameEditor.Guides(Rules);

        headTop.Should().Be(Rules.TopGap);
        chin.Should().Be(1 - Rules.BottomGap);
        eyes.Should().BeInRange(headTop, chin);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-14)]
    public void A_face_placed_on_the_guides_lies_inside_the_frame(double angle)
    {
        var crop = Frame with { AngleDegrees = angle };

        var face = FrameEditor.FaceFor(crop, Rules);

        face.RollDegrees.Should().Be(angle);
        FrameEditor.Contains(crop, face.Box.Center).Should().BeTrue();
        face.Box.Height.Should().BeInRange(0.3 * crop.Height, 0.7 * crop.Height);
        face.Box.Width.Should().BeLessThanOrEqualTo(crop.Width);
        var angleOfEyes = Math.Atan2(
            face.ImageRightEye.Y - face.ImageLeftEye.Y, face.ImageRightEye.X - face.ImageLeftEye.X) * 180 / Math.PI;
        angleOfEyes.Should().BeApproximately(angle, 1e-9);
    }

    [Fact]
    public void The_face_nearest_to_the_guides_inside_the_frame_is_chosen()
    {
        var expected = FrameEditor.FaceFor(Frame, Rules);
        FaceData At(double dx) => expected with { Box = expected.Box with { Left = expected.Box.Left + dx } };
        var near = At(20);
        var far = At(150);
        var outside = At(900);

        FrameEditor.ChooseFace([far, near, outside], Frame, Rules).Should().BeSameAs(near);
        FrameEditor.ChooseFace([outside], Frame, Rules).Should().BeNull();
        FrameEditor.ChooseFace([], Frame, Rules).Should().BeNull();
    }

    [Fact]
    public void Containment_follows_the_rotation()
    {
        var corner = new PointD(Frame.CenterX + Frame.Width / 2 - 2, Frame.CenterY + Frame.Height / 2 - 2);

        FrameEditor.Contains(Frame, corner).Should().BeTrue();
        FrameEditor.Contains(Frame with { AngleDegrees = 30 }, corner).Should().BeFalse();
    }
}

public class WindowRuleTests
{
    private static readonly RectD Screen = new(0, 0, 1920, 1080);

    private static WindowPlacement? Fit(WindowPlacement? saved) => WindowRules.Fit(saved, Screen, 1000, 640);

    [Fact]
    public void A_visible_window_is_restored()
    {
        var saved = new WindowPlacement(100, 50, 1366, 728, false);

        Fit(saved).Should().Be(saved);
    }

    [Fact]
    public void Size_is_kept_within_limits()
    {
        Fit(new WindowPlacement(0, 0, 200, 9000, true))
            .Should().Be(new WindowPlacement(0, 0, 1000, 1080, true));
    }

    [Theory]
    [InlineData(2500, 100)]
    [InlineData(-1300, 100)]
    [InlineData(100, -200)]
    [InlineData(100, 1075)]
    [InlineData(double.NaN, 0)]
    public void A_window_left_off_screen_is_forgotten(double left, double top) =>
        Fit(new WindowPlacement(left, top, 1366, 728, false)).Should().BeNull();

    [Fact]
    public void Nothing_saved_or_no_screen_means_default()
    {
        Fit(null).Should().BeNull();
        WindowRules.Fit(new WindowPlacement(0, 0, 1000, 700, false), default, 1000, 640).Should().BeNull();
    }
}
