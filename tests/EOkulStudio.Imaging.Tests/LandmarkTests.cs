using EOkulStudio.Imaging;
using OpenCvSharp;

namespace EOkulStudio.Imaging.Tests;

public class LandmarkTests
{
    private static readonly Point2f[] Centers = [new(222, 120), new(222, 200), new(256, 256)];
    private static readonly double[] Angles = [-30, -22, -15, -12, -8, 8, 12, 15, 22, 30];

    private static LoadedModel Load(string file) => ModelStore.InDirectory(AppContext.BaseDirectory).Load(file);

    /// <summary>Kamu malı tek örneğin yapay döndürmeleri; gerçek eğik baş fotoğraflarının yerini tutmaz.</summary>
    [Fact]
    public void Landmark_model_measures_roll_better_than_the_face_detector()
    {
        using var detector = new FaceDetector(Load(ModelStore.FaceFile).Path);
        using var landmarks = new FaceLandmarker(Load(ModelStore.LandmarkFile), 2);
        var old = Errors(new FaceAnalyzer(detector));
        var mesh = Errors(new FaceAnalyzer(detector, landmarks));

        TestContext.Current.TestOutputHelper?.WriteLine(
            $"yüz bulucu: ortalama {old.Average():0.00}, en çok {old.Max():0.00}; " +
            $"yüz noktası: ortalama {mesh.Average():0.00}, en çok {mesh.Max():0.00} ({mesh.Count} örnek)");
        mesh.Average().Should().BeLessThan(old.Average());
        mesh.Average().Should().BeLessThan(0.5);
        mesh.Max().Should().BeLessThan(1.5);
    }

    [Fact]
    public void Picture_without_a_face_is_not_measured()
    {
        using var landmarks = new FaceLandmarker(Load(ModelStore.LandmarkFile), 2);
        using var gray = new Mat(FaceLandmarker.Size, FaceLandmarker.Size, MatType.CV_8UC3, Scalar.All(128));

        landmarks.EyeLine(gray).Should().BeNull();
    }

    private static List<double> Errors(FaceAnalyzer analyzer)
    {
        using var sample = TestImages.Sample();
        var baseline = Roll(analyzer, sample);
        var errors = new List<double>();
        foreach (var center in Centers)
        {
            foreach (var angle in Angles)
            {
                // Pozitif açı: saat yönü.
                using var matrix = Cv2.GetRotationMatrix2D(center, -angle, 1);
                using var turned = new Mat();
                Cv2.WarpAffine(sample, turned, matrix, sample.Size(), InterpolationFlags.Cubic, BorderTypes.Reflect101);
                errors.Add(Math.Abs(Roll(analyzer, turned) - baseline - angle));
            }
        }
        return errors;
    }

    private static double Roll(FaceAnalyzer analyzer, Mat image)
    {
        var faces = analyzer.Locate(image);
        faces.Should().NotBeEmpty();
        var largest = faces.MaxBy(f => f.Box.Width * f.Box.Height)!;
        return analyzer.Measure(image, largest, TestContext.Current.CancellationToken).RollDegrees;
    }
}
