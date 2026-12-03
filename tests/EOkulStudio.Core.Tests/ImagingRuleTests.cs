using EOkulStudio.Core.Cropping;
using EOkulStudio.Core.Imaging;
using EOkulStudio.Core.Processing;
using EOkulStudio.Core.Results;
using EOkulStudio.Core.Settings;

namespace EOkulStudio.Core.Tests;

public class RollEstimatorTests
{
    /// <summary>Gerçek eğimi bilinen, eğimi eksik ölçen yapay yüz bulucu.</summary>
    private static ProbeLandmarks Detector(double trueRoll, double sensitivity)
    {
        return probe =>
        {
            var residual = (trueRoll - probe.AngleDegrees) * sensitivity;
            if (probe.Mirrored) residual = -residual;
            PointD[] upright = [new(40, 50), new(80, 50), new(60, 70), new(45, 90), new(75, 90)];
            return upright.Select(p => p.RotateAround(new PointD(60, 70), residual)).ToList();
        };
    }

    [Theory]
    [InlineData(0)]
    [InlineData(7)]
    [InlineData(-18)]
    [InlineData(30)]
    public void Finds_the_roll_even_when_each_measurement_is_too_small(double trueRoll)
    {
        // Gerçek yüz bulucu eğimi eksik ölçer (duyarlılık 1'den küçük); büyütme katsayısı buna göredir.
        foreach (var sensitivity in new[] { 0.8, 0.6, 0.4 })
        {
            var estimate = RollEstimator.Estimate(Detector(trueRoll, sensitivity), TestContext.Current.CancellationToken);

            estimate.Should().BeApproximately(trueRoll, 3.0, $"duyarlılık {sensitivity}");
        }
    }

    [Fact]
    public void Roll_is_limited()
    {
        RollEstimator.Estimate(Detector(80, 0.6), TestContext.Current.CancellationToken).Should().Be(RollEstimator.MaxRoll);
    }

    [Fact]
    public void No_detection_means_no_roll()
    {
        RollEstimator.Estimate(_ => null, TestContext.Current.CancellationToken).Should().Be(0);
        RollEstimator.Estimate(_ => [new PointD(0, 0)], TestContext.Current.CancellationToken).Should().Be(0);
    }

    [Fact]
    public void Cancellation_stops_the_estimate()
    {
        using var source = new CancellationTokenSource();
        source.Cancel();

        var act = () => RollEstimator.Estimate(_ => null, source.Token);

        act.Should().Throw<OperationCanceledException>();
    }

    [Fact]
    public void Probe_points_map_back_to_the_source()
    {
        var probe = new RollProbe(2.0, 200, 90, false);
        var center = new PointD(500, 400);

        RollEstimator.ToSource(new PointD(100, 100), probe, center, 300).Should().Be(center);
        // Örnekte sağa 10 piksel = kaynakta 30 piksel; 90 derece saat yönünde döndürülünce aşağı.
        var point = RollEstimator.ToSource(new PointD(110, 100), probe, center, 300);
        point.X.Should().BeApproximately(500, 1e-9);
        point.Y.Should().BeApproximately(430, 1e-9);
    }

    [Fact]
    public void Measured_roll_overrides_the_eye_line()
    {
        var face = new FaceData(new RectD(0, 0, 100, 120), new PointD(30, 40), new PointD(70, 40));

        face.RollDegrees.Should().Be(0);
        (face with { Roll = 12.5 }).RollDegrees.Should().Be(12.5);
    }
}

public class LandmarkRollTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(7)]
    [InlineData(-18)]
    [InlineData(30)]
    public void Repeats_until_the_remaining_angle_is_small(double trueRoll)
    {
        var estimate = LandmarkRoll.Estimate(
            (_, angle) => (trueRoll - angle) * 0.8, TestContext.Current.CancellationToken);

        estimate.Should().NotBeNull();
        estimate!.Value.Should().BeApproximately(trueRoll, 0.5);
    }

    [Fact]
    public void Unseen_face_gives_no_result()
    {
        LandmarkRoll.Estimate((_, _) => null, TestContext.Current.CancellationToken).Should().BeNull();
    }

    [Fact]
    public void Scales_without_a_face_are_left_out()
    {
        var estimate = LandmarkRoll.Estimate(
            (scale, angle) => scale > 1.45 ? 10 - angle : null, TestContext.Current.CancellationToken);

        estimate.Should().Be(10);
    }

    [Fact]
    public void Keeps_the_last_value_when_the_face_is_lost()
    {
        var estimate = LandmarkRoll.Estimate(
            (_, angle) => angle == 0 ? 12.0 : null, TestContext.Current.CancellationToken);

        estimate.Should().Be(12);
    }

    [Fact]
    public void Landmark_roll_is_limited()
    {
        LandmarkRoll.Estimate((_, _) => 80, TestContext.Current.CancellationToken).Should().Be(RollEstimator.MaxRoll);
    }

    [Fact]
    public void Landmark_estimate_can_be_cancelled()
    {
        using var source = new CancellationTokenSource();
        source.Cancel();

        var act = () => LandmarkRoll.Estimate((_, _) => 0, source.Token);

        act.Should().Throw<OperationCanceledException>();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(15)]
    [InlineData(-30)]
    public void Eye_line_is_read_from_the_eye_corners(double angle)
    {
        var values = new float[478 * 3];
        void Put(int index, double x, double y)
        {
            var point = new PointD(x, y).RotateAround(new PointD(128, 128), angle);
            values[3 * index] = (float)point.X;
            values[3 * index + 1] = (float)point.Y;
        }
        Put(33, 70, 110);
        Put(133, 100, 110);
        Put(362, 156, 110);
        Put(263, 186, 110);

        LandmarkRoll.EyeLine(values).Should().BeApproximately(angle, 1e-3);
    }

    [Fact]
    public void Too_few_landmarks_are_rejected()
    {
        var act = () => LandmarkRoll.EyeLine(new float[30]);

        act.Should().Throw<ArgumentException>();
    }
}

public class MatteAnalysisTests
{
    private static float[] Mask(int width, int height, params (int X, int Y, int W, int H)[] boxes)
    {
        var alpha = new float[width * height];
        foreach (var box in boxes)
            for (var y = box.Y; y < box.Y + box.H; y++)
                for (var x = box.X; x < box.X + box.W; x++)
                    alpha[y * width + x] = 1;
        return alpha;
    }

    [Fact]
    public void Face_coverage_is_the_mean_of_the_inner_face_box()
    {
        var alpha = Mask(100, 100, (0, 0, 50, 100));

        MatteAnalysis.FaceCoverage(alpha, 100, 100, new RectD(0, 0, 40, 40)).Should().Be(1);
        MatteAnalysis.FaceCoverage(alpha, 100, 100, new RectD(60, 10, 30, 30)).Should().Be(0);
        MatteAnalysis.FaceCoverage(alpha, 100, 100, new RectD(30, 10, 40, 40)).Should().BeApproximately(0.5, 0.01);
        MatteAnalysis.FaceCoverage(alpha, 100, 100, new RectD(300, 300, 40, 40)).Should().Be(0);
    }

    [Fact]
    public void Keeps_only_the_region_that_holds_the_face()
    {
        // Gövde, ona bitişik saç ve kopuk bir nesne.
        var alpha = Mask(100, 100, (30, 30, 40, 70), (45, 12, 10, 18), (2, 2, 10, 10));

        var region = MatteAnalysis.FindPerson(alpha, 100, 100, new PointD(50, 50), 30, 0)!;

        region.Mask[50 * 100 + 50].Should().Be(255);
        region.Mask[15 * 100 + 50].Should().Be(255);
        region.Mask[5 * 100 + 5].Should().Be(0);
        region.HeadTop.Should().Be(new PointD(45.5, 12));
    }

    [Fact]
    public void Soft_threshold_joins_faint_strands_to_the_person()
    {
        var alpha = Mask(100, 100, (30, 30, 40, 70));
        for (var y = 10; y < 30; y++) alpha[y * 100 + 50] = 0.3f; // gövdeye bağlı soluk tel

        var strict = MatteAnalysis.FindPerson(alpha, 100, 100, new PointD(50, 50), 30, 0)!;
        var soft = MatteAnalysis.FindPerson(
            alpha, 100, 100, new PointD(50, 50), 30, 0, MatteAnalysis.SoftThreshold)!;

        strict.Mask[15 * 100 + 50].Should().Be(0);
        soft.Mask[15 * 100 + 50].Should().Be(255);
        strict.HeadTop!.Value.Y.Should().Be(30);
    }

    [Fact]
    public void Head_top_ignores_pixels_far_from_the_face_axis()
    {
        // Yana kaldırılmış el, başın üstünden yüksekte olsa da baş tepesi sayılmaz.
        var alpha = Mask(100, 100, (30, 30, 60, 70), (80, 5, 8, 25));

        var region = MatteAnalysis.FindPerson(alpha, 100, 100, new PointD(50, 55), 30, 0)!;

        region.HeadTop!.Value.Y.Should().Be(30);
    }

    [Fact]
    public void Head_top_follows_the_head_tilt()
    {
        var alpha = Mask(100, 100, (20, 20, 60, 80));

        var tilted = MatteAnalysis.FindPerson(alpha, 100, 100, new PointD(50, 60), 40, 30)!;

        // 30 derece sağa yatık başta "yukarı" sağ üsttür.
        tilted.HeadTop!.Value.Y.Should().Be(20);
        tilted.HeadTop!.Value.X.Should().BeGreaterThan(55);
    }

    [Fact]
    public void Face_on_background_gives_no_region()
    {
        var alpha = Mask(50, 50, (0, 0, 10, 10));

        MatteAnalysis.FindPerson(alpha, 50, 50, new PointD(30, 30), 10, 0).Should().BeNull();
        alpha[30 * 50 + 30] = float.NaN;
        MatteAnalysis.FindPerson(alpha, 50, 50, new PointD(30, 30), 10, 0).Should().BeNull();
    }

    [Fact]
    public void Clean_mask_is_not_doubtful()
    {
        var alpha = new byte[133 * 171];
        for (var y = 30; y < 171; y++)
            for (var x = 20; x < 110; x++)
                alpha[y * 133 + x] = 255;

        var stats = MatteAnalysis.Measure(alpha, 133, 171, 70);

        stats.Should().Be(new MatteStats(0, 0));
        stats.IsDoubtful.Should().BeFalse();
    }

    [Fact]
    public void Soft_or_edge_touching_masks_are_doubtful()
    {
        var soft = new byte[100 * 100];
        Array.Fill(soft, (byte)255, 0, 5000);
        Array.Fill(soft, (byte)128, 5000, 1000);
        MatteAnalysis.Measure(soft, 100, 100, 40).Uncertain.Should().BeApproximately(0.2, 1e-9);
        MatteAnalysis.Measure(soft, 100, 100, 40).IsDoubtful.Should().BeTrue();

        var side = new byte[100 * 100];
        for (var y = 0; y < 40; y++) side[y * 100 + 99] = 255;
        var stats = MatteAnalysis.Measure(side, 100, 100, 40);
        stats.SideForeground.Should().BeApproximately(0.1, 1e-9);
        stats.IsDoubtful.Should().BeTrue();
    }

    [Fact]
    public void Wrong_size_is_rejected()
    {
        var act = () => MatteAnalysis.Measure(new byte[10], 4, 4, 1);

        act.Should().Throw<ArgumentException>();
    }
}

public class RoiPlannerTests
{
    private static readonly RectD Face = new(900, 600, 200, 260);

    [Fact]
    public void Padded_region_adds_a_small_margin_inside_the_picture()
    {
        RoiPlanner.Padded(new RotatedCrop(500, 500, 200, 300, 0), 2000, 2000)
            .Should().Be(new PixelRect(380, 320, 240, 360));
        RoiPlanner.Padded(new RotatedCrop(0, 0, 200, 300, 0), 2000, 2000)
            .Should().Be(new PixelRect(0, 0, 120, 180));
    }

    [Fact]
    public void Region_covers_the_crop_and_the_shoulders()
    {
        var crop = new RotatedCrop(1000, 800, 500, 643, 10);

        var roi = RoiPlanner.Compute(Face, crop, 3000, 3000);

        roi.Contains(RoiPlanner.CropBounds(crop, 3000, 3000)).Should().BeTrue();
        var unit = CropGeometry.FaceUnit(Face);
        roi.X.Should().BeLessThanOrEqualTo((int)(1000 - 2 * unit));
        roi.Bottom.Should().BeGreaterThanOrEqualTo((int)(Face.Bottom + 1.6 * unit));
        RoiPlanner.Compute(Face, crop, 3000, 3000, wide: true).Contains(roi).Should().BeTrue();
    }

    [Fact]
    public void Region_stays_inside_the_image()
    {
        var crop = new RotatedCrop(1000, 600, 900, 1157, 0);

        var roi = RoiPlanner.Compute(Face, crop, 1100, 900);

        roi.Should().Be(new PixelRect(460, 0, 640, 900));
    }

    [Fact]
    public void Region_is_never_empty()
    {
        var outside = new RotatedCrop(-5000, -5000, 100, 128, 0);

        RoiPlanner.CropBounds(outside, 200, 200).Should().Be(new PixelRect(0, 0, 1, 1));
    }

    [Fact]
    public void Rectangles_unite_and_contain()
    {
        var union = new PixelRect(0, 0, 10, 10).Union(new PixelRect(5, 20, 10, 5));

        union.Should().Be(new PixelRect(0, 0, 15, 25));
        union.Contains(new PixelRect(5, 20, 10, 5)).Should().BeTrue();
        union.Contains(new PixelRect(10, 20, 10, 5)).Should().BeFalse();
    }

    [Fact]
    public void Tight_region_is_a_square_hugging_the_crop()
    {
        var crop = new RotatedCrop(1000, 800, 500, 643, 0);

        var roi = RoiPlanner.Tight(crop, 3000, 3000);

        roi.Contains(RoiPlanner.CropBounds(crop, 3000, 3000)).Should().BeTrue();
        roi.Width.Should().BeInRange(720, 725);
        roi.Height.Should().BeInRange(720, 725);
        RoiPlanner.Compute(Face, crop, 3000, 3000).Contains(roi).Should().BeTrue();
    }

    [Fact]
    public void Tight_region_reaches_the_top_limit_and_stays_inside_the_image()
    {
        var crop = new RotatedCrop(1000, 800, 500, 643, 0);

        var roomy = RoiPlanner.Tight(crop, 3000, 3000, topLimit: 300);

        roomy.Y.Should().Be(300);
        roomy.Height.Should().BeGreaterThan(RoiPlanner.Tight(crop, 3000, 3000).Height);
        var clipped = RoiPlanner.Tight(crop, 1100, 900, topLimit: -50);
        clipped.X.Should().BeGreaterThanOrEqualTo(0);
        clipped.Y.Should().Be(0);
        clipped.Right.Should().BeLessThanOrEqualTo(1100);
        clipped.Bottom.Should().BeLessThanOrEqualTo(900);
    }

    [Fact]
    public void Matte_scale_shrinks_only_regions_larger_than_the_model_input()
    {
        RoiPlanner.MatteScale(new PixelRect(0, 0, 600, 700)).Should().Be(1);
        RoiPlanner.MatteScale(new PixelRect(0, 0, 1024, 900)).Should().Be(1);
        RoiPlanner.MatteScale(new PixelRect(0, 0, 2048, 1500)).Should().Be(0.5);
    }

    [Fact]
    public void Only_large_crops_are_scaled_down()
    {
        RoiPlanner.WorkingScale(400).Should().Be(1);
        RoiPlanner.WorkingScale(684).Should().Be(1);
        RoiPlanner.WorkingScale(1368).Should().Be(0.5);
    }
}

public class ImageMatrixTests
{
    [Fact]
    public void Matrix_for_a_scaled_region_maps_pixel_centres()
    {
        var crop = new RotatedCrop(300, 400, 200, 260, 0);

        var m = crop.OutputToImageMatrix(100, 130, new PointD(100, 100), 0.5, 0.25);

        // Çıktının ilk pikselinin merkezi kaynakta (201, 271), bölge görüntüsünde (50.5, 42.75) noktasıdır.
        m[0, 2].Should().BeApproximately(50.0, 1e-9);
        m[1, 2].Should().BeApproximately(42.25, 1e-9);
        m[0, 0].Should().BeApproximately(1.0, 1e-9);
        m[1, 1].Should().BeApproximately(0.5, 1e-9);
        m[0, 1].Should().BeApproximately(0, 1e-9);
        m[1, 0].Should().BeApproximately(0, 1e-9);
    }
}

public class PipelineOptionTests
{
    [Fact]
    public void Options_come_from_normalized_settings()
    {
        var options = PipelineOptions.From(new AppSettings { JpegQuality = 500 });

        options.JpegQuality.Should().Be(100);
        options.MinBytes.Should().Be(20 * 1024 + 200);
        options.MaxBytes.Should().Be(150 * 1024);
        (options with { MinFileSizeKb = 0 }).MinBytes.Should().Be(0);
    }

    [Fact]
    public void Version_changes_only_when_an_output_setting_changes()
    {
        var first = PipelineOptions.From(new AppSettings());
        var same = PipelineOptions.From(new AppSettings { AutoStart = false });
        var other = PipelineOptions.From(new AppSettings { JpegQuality = 90 });

        first.Version.Should().MatchRegex("^2:[0-9a-f]{8}$");
        same.Version.Should().Be(first.Version);
        other.Version.Should().NotBe(first.Version);
        (first with { RemoveBackground = true }).Version.Should().NotBe(first.Version);
    }

    [Fact]
    public void Background_is_left_alone_unless_asked() =>
        PipelineOptions.From(new AppSettings()).RemoveBackground.Should().BeFalse();

    [Fact]
    public void Failed_result_has_no_output()
    {
        var result = PipelineResult.Failed(IssueCode.NoFace);

        result.Jpeg.Should().BeNull();
        result.Crop.Should().BeNull();
        result.Issues.Should().Equal(IssueCode.NoFace);
    }

    [Theory]
    [InlineData(1, null, 1, 1)]
    [InlineData(2, null, 1, 2)]
    [InlineData(4, null, 2, 2)]
    [InlineData(8, null, 2, 4)]
    [InlineData(32, null, 2, 16)]
    [InlineData(8, 8, 8, 1)]
    [InlineData(4, 99, 16, 1)]
    [InlineData(0, 0, 1, 1)]
    public void Cores_are_shared_between_photos_and_model_threads(int cores, int? requested, int workers, int threads)
    {
        ProcessingResources.For(cores, requested).Should().Be(new ProcessingResources(workers, threads));
    }
}

public class YuNetDecoderTests
{
    private static YuNetLevel Level(int stride, int size, params (int Column, int Row, float Score, float Shift, float Side)[] faces)
    {
        var columns = size / stride;
        var cells = columns * columns;
        var level = new YuNetLevel(
            stride, new float[cells], new float[cells], new float[4 * cells], new float[10 * cells]);
        foreach (var (column, row, score, shift, side) in faces)
        {
            var cell = row * columns + column;
            level.Class[cell] = score;
            level.Objectness[cell] = score;
            level.Boxes[4 * cell] = shift;
            level.Boxes[4 * cell + 1] = shift;
            level.Boxes[4 * cell + 2] = MathF.Log(side / stride);
            level.Boxes[4 * cell + 3] = MathF.Log(side / stride);
            for (var p = 0; p < 5; p++)
            {
                level.Points[10 * cell + 2 * p] = p;
                level.Points[10 * cell + 2 * p + 1] = -p;
            }
        }
        return level;
    }

    private static IReadOnlyList<DetectedFace> Decode(params YuNetLevel[] levels) =>
        YuNetDecoder.Decode(levels, 64, 64, 0.3f, 0.3f, 100);

    [Fact]
    public void A_cell_becomes_a_box_and_five_points_in_input_pixels()
    {
        var faces = Decode(Level(8, 64, (3, 2, 0.81f, 0.5f, 16)));

        faces.Should().HaveCount(1);
        var face = faces[0];

        face.Score.Should().BeApproximately(0.81f, 1e-6f);
        // Merkez: (3 + 0,5) * 8 = 28; (2 + 0,5) * 8 = 20; kenar 16.
        face.Box.Left.Should().BeApproximately(20, 1e-4);
        face.Box.Top.Should().BeApproximately(12, 1e-4);
        face.Box.Width.Should().BeApproximately(16, 1e-4);
        face.Box.Height.Should().BeApproximately(16, 1e-4);
        face.Points.Should().HaveCount(5);
        face.Points[2].Should().Be(new PointD(40, 0));
    }

    [Fact]
    public void Weak_cells_are_ignored_and_the_score_joins_both_outputs()
    {
        var level = Level(16, 64, (0, 0, 0.9f, 0, 20), (2, 2, 0.29f, 0, 20));
        level.Objectness[0] = 0.4f;

        var faces = Decode(level);

        faces.Should().HaveCount(1);
        faces[0].Score.Should().BeApproximately(MathF.Sqrt(0.9f * 0.4f), 1e-6f);
    }

    [Fact]
    public void Overlapping_boxes_keep_only_the_most_certain_one_across_levels()
    {
        var faces = Decode(
            Level(8, 64, (2, 2, 0.6f, 0, 24), (6, 6, 0.5f, 0, 10)),
            Level(16, 64, (1, 1, 0.95f, 0, 24)));

        faces.Select(f => Math.Round(f.Score, 2)).Should().Equal(0.95, 0.5);
    }

    [Fact]
    public void Only_the_best_candidates_are_considered()
    {
        var level = Level(8, 64, (0, 0, 0.5f, 0, 8), (4, 0, 0.9f, 0, 8), (0, 4, 0.7f, 0, 8));

        var faces = YuNetDecoder.Decode([level], 64, 64, 0.3f, 0.3f, 2);

        faces.Select(f => Math.Round(f.Score, 2)).Should().Equal(0.9, 0.7);
    }

    [Fact]
    public void An_output_of_the_wrong_size_is_rejected()
    {
        var decode = () => YuNetDecoder.Decode([Level(8, 32)], 64, 64, 0.3f, 0.3f, 100);

        decode.Should().Throw<InvalidDataException>();
    }
}
