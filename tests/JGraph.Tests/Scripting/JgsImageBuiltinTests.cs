using JGraph.Api;
using JGraph.Core.Model;
using JGraph.Imaging;
using JGraph.Imaging.Codecs;
using JGraph.Objects;
using JGraph.Scripting;
using JGraph.Scripting.Jgs;
using Xunit;

namespace JGraph.Tests.Scripting;

/// <summary>
/// M24: the image builtins driven from JGS — imread/imwrite round-trips, and imshow producing the
/// right plot object (grayscale via ImagePlot, RGB via RgbImagePlot) with image-display axes styling.
/// </summary>
[Collection("JG facade")]
public sealed class JgsImageBuiltinTests : IDisposable
{
    private readonly JgsScriptEngine _engine = new();
    private readonly List<FigureModel> _figures = new();
    private readonly RecordingScriptOutput _output = new();
    private readonly string _directory;

    public JgsImageBuiltinTests()
    {
        JG.Reset();
        _directory = Path.Combine(Path.GetTempPath(), "jgraph-tests", Path.GetRandomFileName());
        Directory.CreateDirectory(_directory);
    }

    public void Dispose()
    {
        JG.Reset();
        try
        {
            Directory.Delete(_directory, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private Task<ScriptRunResult> Run(string code) =>
        _engine.RunAsync(code, new ScriptContext(_output, (_, figure) => _figures.Add(figure), _directory), default);

    private string WriteRgb(string name = "in.png")
    {
        using var image = new ImageBuffer(2, 2, 3);
        image[0, 0, 0] = 1.0;   image[0, 1, 1] = 1.0;
        image[1, 0, 2] = 1.0;   image[1, 1, 0] = image[1, 1, 1] = image[1, 1, 2] = 1.0;
        ImageCodec.Write(Path.Combine(_directory, name), image);
        return name;
    }

    private string WriteGray(string name = "g.png")
    {
        using var image = new ImageBuffer(3, 3, 1);
        image[1, 1, 0] = 204 / 255.0;
        ImageCodec.Write(Path.Combine(_directory, name), image);
        return name;
    }

    [Fact]
    public async Task Imwrite_ThenImread_RoundTripsPixels()
    {
        string source = WriteRgb();
        ScriptRunResult result = await Run($"""
            let a = imread('{source}');
            imwrite(a, 'out.png');
            let b = imread('out.png');
            print(b(0, 0, 0))
            print(b(0, 1, 1))
            print(b(1, 0, 2))
            """);

        Assert.True(result.Success, result.Message);
        Assert.Equal("1\n1\n1", _output.NormalText.Trim().ReplaceLineEndings("\n"));
        Assert.True(File.Exists(Path.Combine(_directory, "out.png")));
    }

    /// <summary>
    /// Open item 352: the GIF writer read a colour picture's interleaved samples as planes, so a JGS
    /// RGB GIF came back with its colours scrambled. Red, green, blue and white read back as themselves.
    /// </summary>
    [Fact]
    public async Task Imwrite_RgbGif_ThenImread_RoundTripsColours()
    {
        string source = WriteRgb();
        ScriptRunResult result = await Run($"""
            let a = imread('{source}');
            imwrite(a, 'out.gif');
            let b = imread('out.gif');
            print(b(0, 0, 0))
            print(b(0, 0, 1))
            print(b(0, 1, 1))
            print(b(1, 0, 2))
            print(b(1, 1, 0) + b(1, 1, 1) + b(1, 1, 2))
            """);

        Assert.True(result.Success, result.Message);
        Assert.Equal("1\n0\n1\n1\n3", _output.NormalText.Trim().ReplaceLineEndings("\n"));
    }

    [Fact]
    public async Task Imshow_Rgb_ProducesAnRgbImagePlotWithImshowAxes()
    {
        string source = WriteRgb();
        ScriptRunResult result = await Run($"""
            imshow(imread('{source}'));
            show()
            """);

        Assert.True(result.Success, result.Message);
        AxesModel axes = Assert.Single(_figures)!.Axes[^1];
        Assert.Contains(axes.Plots, p => p is RgbImagePlot);
        Assert.True(axes.EqualAspect);
        Assert.False(axes.FrameVisible);
        Assert.False(axes.PrimaryXAxis.ShowTickLabels);
        Assert.False(axes.PrimaryYAxis.ShowMajorTicks);
    }

    [Fact]
    public async Task Imshow_Grayscale_ProducesAGrayColormappedImagePlot()
    {
        string source = WriteGray();
        ScriptRunResult result = await Run($"""
            imshow(imread('{source}'));
            show()
            """);

        Assert.True(result.Success, result.Message);
        AxesModel axes = Assert.Single(_figures)!.Axes[^1];
        var plot = Assert.IsType<ImagePlot>(axes.Plots.First(p => p is ImagePlot));
        Assert.False(plot.AutoScaleColor);
        Assert.Equal(0, plot.ColorMin);
        Assert.Equal(1, plot.ColorMax);
        Assert.True(axes.EqualAspect);
    }

    [Fact]
    public async Task Imshow_TakesAMatrixAsReadilyAsAnImage()
    {
        // Before M46 wave G this pointed at imagesc instead. MATLAB draws no line between a picture
        // and a matrix, and by that wave nothing else in the imaging surface did either.
        ScriptRunResult result = await Run("imshow([[0.1, 0.2], [0.3, 0.4]])");
        Assert.True(result.Success, result.Message);
    }

    [Fact]
    public async Task Imread_MissingFile_ReportsAScriptError()
    {
        ScriptRunResult result = await Run("let x = imread('nope.png')");
        Assert.False(result.Success);
        Assert.Contains("imread", result.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Regionprops_AcceptsABinaryImageAndAnIntensityImage()
    {
        // A 5×5 gray image with one 1×3 bar whose right end is the brightest pixel.
        using (var image = new ImageBuffer(5, 5, 1))
        {
            image[2, 1, 0] = 64 / 255.0;
            image[2, 2, 0] = 64 / 255.0;
            image[2, 3, 0] = 192 / 255.0;
            ImageCodec.Write(Path.Combine(_directory, "bar.png"), image);
        }

        ScriptRunResult result = await Run("""
            let I = imread('bar.png');
            let BW = imbinarize(I, 0.05);
            let stats = regionprops(BW, I);
            print(rowcount(stats))
            print(column(stats, 'Area')(0))
            print(column(stats, 'CentroidX')(0))
            print(column(stats, 'WeightedCentroidX')(0) > column(stats, 'CentroidX')(0))
            """);

        Assert.True(result.Success, result.Message);
        // regionprops labels the binary image itself: one 3-pixel region centred on column 2, whose
        // intensity-weighted centre sits to the right of it because the last pixel is brightest.
        Assert.Equal("1\n3\n2\ntrue", _output.NormalText.Trim().ReplaceLineEndings("\n"));
    }

    [Fact]
    public async Task Imcentroid_WeighsTheWholeImage_NotJustOneComponent()
    {
        // Two separate bright pixels either side of the middle, plus a dim one that the mask drops.
        // regionprops would report the first component; the weighted centre of the pair is the middle.
        using (var image = new ImageBuffer(1, 5, 1))
        {
            image[0, 0, 0] = 1.0;
            image[0, 2, 0] = 8 / 255.0;
            image[0, 4, 0] = 1.0;
            ImageCodec.Write(Path.Combine(_directory, "pair.png"), image);
        }

        ScriptRunResult result = await Run("""
            let I = imread('pair.png');
            let mask = imbinarize(I, 0.5);
            let c = imcentroid(I, mask);
            print(c(0), c(1))
            print(column(regionprops(mask, I), 'WeightedCentroidX')(0))
            """);

        Assert.True(result.Success, result.Message);
        // The pair straddles column 2 on the single row; regionprops sees only column 0.
        Assert.Equal("2 0\n0", _output.NormalText.Trim().ReplaceLineEndings("\n"));
    }

    [Fact]
    public async Task Imcentroid_WithNothingAboveTheMask_ReportsAScriptError()
    {
        string source = WriteGray();
        ScriptRunResult result = await Run($"""
            let I = imread('{source}');
            let c = imcentroid(I, imbinarize(I, 0.99));
            """);

        Assert.False(result.Success);
        Assert.Contains("imcentroid", result.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Immultiply_MasksAnImageAndScalesIt()
    {
        using (var image = new ImageBuffer(1, 2, 1))
        {
            image[0, 0, 0] = 128 / 255.0;
            image[0, 1, 0] = 64 / 255.0;
            ImageCodec.Write(Path.Combine(_directory, "two.png"), image);
        }

        ScriptRunResult result = await Run("""
            let I = imread('two.png');
            let mask = imbinarize(I, 0.4);
            let masked = immultiply(I, mask);
            print(masked(0, 0))
            print(masked(0, 1))
            print(immultiply(I, 0)(0, 0))
            """);

        Assert.True(result.Success, result.Message);
        // The mask keeps the 128/255 sample and zeroes the 64/255 one.
        Assert.Equal($"{128 / 255.0:R}\n0\n0", _output.NormalText.Trim().ReplaceLineEndings("\n"));
    }

    [Fact]
    public async Task ShippedExample_RunsEndToEnd_AndFindsThreeRegions()
    {
        // Runs examples/image-processing.jgs against examples/sample-image.png exactly as
        // shipped, so the documented walkthrough (and the segmentation count) can never silently rot.
        string examples = LocateExamplesDirectory();
        string script = await File.ReadAllTextAsync(Path.Combine(examples, "image-processing.jgs"));

        ScriptRunResult result = await _engine.RunAsync(
            script, new ScriptContext(_output, (_, figure) => _figures.Add(figure), examples), default);

        try
        {
            Assert.True(result.Success, result.Message);
            Assert.Equal(2, _figures.Count); // the original and the Sobel-edge views
            Assert.Contains("Found 3 regions", _output.NormalText);
        }
        finally
        {
            // The example writes a mask next to the sources; keep the tree clean.
            string mask = Path.Combine(examples, "sample-mask.png");
            if (File.Exists(mask))
            {
                File.Delete(mask);
            }
        }
    }

    [Fact]
    public async Task ShippedLaserExample_RunsEndToEnd_AndSeparatesTheTwoCentres()
    {
        // Runs examples/laser-center.jgs exactly as shipped, so the walkthrough (and the two
        // centre estimates it prints) can never silently rot.
        string examples = LocateExamplesDirectory();
        string script = await File.ReadAllTextAsync(Path.Combine(examples, "laser-center.jgs"));

        ScriptRunResult result = await _engine.RunAsync(
            script, new ScriptContext(_output, (_, figure) => _figures.Add(figure), examples), default);

        Assert.True(result.Success, result.Message);
        Assert.Contains("Geometric Center (X, Y):", _output.NormalText);
        Assert.Contains("Intensity Center (X, Y):", _output.NormalText);

        // The overlay figure: the image plus one marker series per centre estimate.
        AxesModel axes = Assert.Single(_figures)!.Axes[^1];
        Assert.Contains(axes.Plots, p => p is ImagePlot);
        Assert.Equal(2, axes.Plots.Count(p => p is LinePlot));

        // The spot's bright lobe sits to the right of its geometric middle, so the
        // intensity-weighted x must exceed the geometric one — the whole point of the comparison.
        double geometric = ParseCentre("Geometric Center (X, Y):");
        double intensity = ParseCentre("Intensity Center (X, Y):");
        Assert.True(intensity > geometric,
            $"expected the weighted centre ({intensity}) right of the geometric one ({geometric})");
    }

    /// <summary>Reads the x coordinate out of one of the example's "…: x, y" report lines.</summary>
    private double ParseCentre(string label)
    {
        string text = _output.NormalText;
        int start = text.IndexOf(label, StringComparison.Ordinal);
        Assert.True(start >= 0, $"the example never printed '{label}'");
        start += label.Length;
        string line = text[start..].Split('\n')[0];
        return double.Parse(line.Split(',')[0].Trim(), System.Globalization.CultureInfo.InvariantCulture);
    }

    private static string LocateExamplesDirectory()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null)
        {
            string candidate = Path.Combine(dir.FullName, "examples");
            if (File.Exists(Path.Combine(candidate, "image-processing.jgs")))
            {
                return candidate;
            }

            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate the repository's examples directory.");
    }
}
