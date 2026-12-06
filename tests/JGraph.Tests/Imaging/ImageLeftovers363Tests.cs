using JGraph.Imaging;
using JGraph.Imaging.Codecs;
using Xunit;

namespace JGraph.Tests.Imaging;

/// <summary>
/// Open item 363 (ADR 0400): cq's minimum variance cut, ditherc's undithered five-bit lookup, an OS/2
/// 2.x BMP header, a Version 5 header's unnamed Intent, and a TIFF's strips starting after its header.
/// </summary>
public sealed class ImageLeftovers363Tests : IDisposable
{
    private readonly string _directory;

    public ImageLeftovers363Tests()
    {
        _directory = Path.Combine(Path.GetTempPath(), "jgraph-tests", Path.GetRandomFileName());
        Directory.CreateDirectory(_directory);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_directory, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    /// <summary>R2025b's <c>[X, map] = rgb2ind(RGB, 2, 'nodither')</c> on the fixture's 6-by-8 picture.</summary>
    [Fact]
    public void VarianceQuantizer_TwoColoursAreR2025bsCut()
    {
        (byte[] r, byte[] g, byte[] b) = Fixture();
        (int[,] map, int[] indices) = VarianceQuantizer.Quantize(r, g, b, 2);
        Assert.Equal(new[,] { { 111, 61, 113 }, { 138, 181, 133 } }, map);

        // Column by column, as rgb2ind's first row [0 0 1 0 0 1 0 1] reads.
        int[] firstRow = [.. Enumerable.Range(0, 8).Select(c => indices[c * 6])];
        Assert.Equal([0, 0, 1, 0, 0, 1, 0, 1], firstRow);
    }

    /// <summary>More colours asked for than the picture's cells hold stop at the cells (48 here).</summary>
    [Fact]
    public void VarianceQuantizer_StopsWhenNoBoxCanBeCut()
    {
        (byte[] r, byte[] g, byte[] b) = Fixture();
        (int[,] map, _) = VarianceQuantizer.Quantize(r, g, b, 100);
        Assert.Equal(48, map.GetLength(0));
        Assert.Equal(0, map[0, 0]);
        Assert.Equal(17, map[0, 1]);
        Assert.Equal(101, map[0, 2]);
    }

    /// <summary>No pixels: one box, black.</summary>
    [Fact]
    public void VarianceQuantizer_NoPixelsIsOneBlackBox()
    {
        (int[,] map, int[] indices) = VarianceQuantizer.Quantize([], [], [], 4);
        Assert.Equal(new[,] { { 0, 0, 0 } }, map);
        Assert.Empty(indices);
    }

    /// <summary>
    /// rgb2ind(gray ramp, gray(256), 'nodither') as R2025b answers it: 0-4 take entry 0, 5-12 entry 5,
    /// 13-20 entry 13 (each group's first entry), and a pure red takes the grey nearest its five-bit
    /// cell's centre (87 for 255).
    /// </summary>
    [Fact]
    public void DitherUndithered_IsTheFiveBitLookup()
    {
        var grey = new double[256, 3];
        for (int k = 0; k < 256; k++)
        {
            grey[k, 0] = grey[k, 1] = grey[k, 2] = k / 255.0;
        }

        int[,] pixels = { { 4, 4, 4 }, { 5, 5, 5 }, { 12, 12, 12 }, { 13, 13, 13 }, { 255, 0, 0 }, { 37, 22, 101 } };
        Assert.Equal([0, 5, 5, 13, 87, 54], GifFile.DitherUndithered(pixels, grey));

        // Map levels round to five bits, the first of equals wins: 0.03 is taken for black here.
        double[,] off = { { 0.03, 0.03, 0.03 }, { 0, 0, 0 }, { 0.02, 0.02, 0.02 } };
        Assert.Equal([0, 0], GifFile.DitherUndithered(new int[,] { { 0, 0, 0 }, { 12, 12, 12 } }, off));
    }

    [Fact]
    public void Os2Header_IsReadAsImbmpinfoReadsIt()
    {
        byte[] file = Os2Bmp(compression: 0, bits: 8, palette: 2, pixels: [0, 1, 0, 0]);
        BmpHeader header = BmpFile.ReadHeader(file)!;
        Assert.True(header.Os2);
        Assert.Equal(64, header.HeaderSize);
        Assert.Equal(file.Length, header.FileSize);
        Assert.Equal(2, header.Map!.GetLength(0));
        (ImageBuffer image, _, _) = BmpFile.Read(file, [])!.Value;
        using (image)
        {
            Assert.Equal(1, Math.Round(image[0, 1, 0] * 255));
        }
    }

    [Fact]
    public void Os2Header_Huffman1DIsRefusedWhenRead()
    {
        byte[] file = Os2Bmp(compression: 3, bits: 1, palette: 2, pixels: [0, 0, 0, 0]);
        Assert.NotNull(BmpFile.ReadHeader(file));
        ImageFileRefusal refusal = Assert.Throws<ImageFileRefusal>(() => BmpFile.Read(file, []));
        Assert.Equal("MATLAB:imagesci:readbmpdata:unsupportedCompressionScheme", refusal.Identifier);
        Assert.Equal("Huffman 1D compression not supported.", refusal.Message);
    }

    [Fact]
    public void Os2Header_CutBeforeUnitsIsRefused()
    {
        byte[] file = Os2Bmp(compression: 0, bits: 8, palette: 0, pixels: [])[..50];
        ImageFileRefusal refusal = Assert.Throws<ImageFileRefusal>(() => BmpFile.ReadHeader(file));
        Assert.Equal("MATLAB:imagesci:imbmpinfo:truncatedField", refusal.Identifier);
        Assert.Equal("Truncated Units field.", refusal.Message);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(4, false)]
    [InlineData(8, false)]
    [InlineData(3, true)]
    [InlineData(16, true)]
    public void Version5Header_AnIntentImbmpinfoCannotNameIsUnassigned(int intent, bool refused)
    {
        var file = new List<byte> { (byte)'B', (byte)'M' };
        file.AddRange(Le(14 + 124 + 4));
        file.AddRange(new byte[4]);
        file.AddRange(Le(14 + 124));
        file.AddRange(Le(124));
        file.AddRange(Le(1));
        file.AddRange(Le(1));
        file.AddRange([1, 0, 24, 0]);
        file.AddRange(new byte[124 - 16]);
        byte[] bytes = [.. file, 0, 0, 255, 0];
        Le(intent).CopyTo(bytes, 122);
        if (refused)
        {
            ImageFileRefusal refusal = Assert.Throws<ImageFileRefusal>(() => BmpFile.ReadHeader(bytes));
            Assert.Equal("MATLAB:unassignedOutputs", refusal.Identifier);
        }
        else
        {
            Assert.NotNull(BmpFile.ReadHeader(bytes));
        }
    }

    /// <summary>R2025b's wtifc puts the first strip right after the eight-byte header.</summary>
    [Fact]
    public void Tiff_FirstStripFollowsTheHeader()
    {
        string path = Path.Combine(_directory, "t.tif");
        using var image = new ImageBuffer(4, 6, 1) { Class = ImageClass.UInt8 };
        TiffCodec.Write(path, image, append: false, map: null, new TiffWriteOptions("none", null, 72, 72, null, null));
        TiffPageInfo page = TiffCodec.Describe(path)[0];
        byte[] head = File.ReadAllBytes(path)[..24];
        Assert.True(page.StripOffsets[0] == 8, $"strip at {page.StripOffsets[0]}, directory at {page.Offset}, size {new FileInfo(path).Length}, head {string.Join(' ', head)}");
        Assert.Equal(32, page.Offset);
    }

    /// <summary>
    /// <c>imwrite(uint8(reshape(0:23, 4, 6) * 10), f, 'Compression', 'none', 'RowsPerStrip', k)</c> is
    /// byte for byte the file R2025b writes: two strips with their counts in the entry, four with
    /// SHORT counts after the resolutions and before the offsets, one with a LONG count.
    /// </summary>
    [Theory]
    [InlineData(2, "73 73 42 0 32 0 0 0 0 40 80 120 160 200 10 50 90 130 170 210 20 60 100 140 180 220 30 70 110 150 190 230 14 0 0 1 3 0 1 0 0 0 6 0 0 0 1 1 3 0 1 0 0 0 4 0 0 0 2 1 3 0 1 0 0 0 8 0 0 0 3 1 3 0 1 0 0 0 1 0 0 0 6 1 3 0 1 0 0 0 1 0 0 0 17 1 4 0 2 0 0 0 222 0 0 0 18 1 3 0 1 0 0 0 1 0 0 0 21 1 3 0 1 0 0 0 1 0 0 0 22 1 3 0 1 0 0 0 2 0 0 0 23 1 3 0 2 0 0 0 12 0 12 0 26 1 5 0 1 0 0 0 206 0 0 0 27 1 5 0 1 0 0 0 214 0 0 0 28 1 3 0 1 0 0 0 1 0 0 0 40 1 3 0 1 0 0 0 2 0 0 0 0 0 0 0 72 0 0 0 1 0 0 0 72 0 0 0 1 0 0 0 8 0 0 0 20 0 0 0")]
    [InlineData(1, "73 73 42 0 32 0 0 0 0 40 80 120 160 200 10 50 90 130 170 210 20 60 100 140 180 220 30 70 110 150 190 230 14 0 0 1 3 0 1 0 0 0 6 0 0 0 1 1 3 0 1 0 0 0 4 0 0 0 2 1 3 0 1 0 0 0 8 0 0 0 3 1 3 0 1 0 0 0 1 0 0 0 6 1 3 0 1 0 0 0 1 0 0 0 17 1 4 0 4 0 0 0 230 0 0 0 18 1 3 0 1 0 0 0 1 0 0 0 21 1 3 0 1 0 0 0 1 0 0 0 22 1 3 0 1 0 0 0 1 0 0 0 23 1 3 0 4 0 0 0 222 0 0 0 26 1 5 0 1 0 0 0 206 0 0 0 27 1 5 0 1 0 0 0 214 0 0 0 28 1 3 0 1 0 0 0 1 0 0 0 40 1 3 0 1 0 0 0 2 0 0 0 0 0 0 0 72 0 0 0 1 0 0 0 72 0 0 0 1 0 0 0 6 0 6 0 6 0 6 0 8 0 0 0 14 0 0 0 20 0 0 0 26 0 0 0")]
    [InlineData(null, "73 73 42 0 32 0 0 0 0 40 80 120 160 200 10 50 90 130 170 210 20 60 100 140 180 220 30 70 110 150 190 230 14 0 0 1 3 0 1 0 0 0 6 0 0 0 1 1 3 0 1 0 0 0 4 0 0 0 2 1 3 0 1 0 0 0 8 0 0 0 3 1 3 0 1 0 0 0 1 0 0 0 6 1 3 0 1 0 0 0 1 0 0 0 17 1 4 0 1 0 0 0 8 0 0 0 18 1 3 0 1 0 0 0 1 0 0 0 21 1 3 0 1 0 0 0 1 0 0 0 22 1 3 0 1 0 0 0 85 5 0 0 23 1 4 0 1 0 0 0 24 0 0 0 26 1 5 0 1 0 0 0 206 0 0 0 27 1 5 0 1 0 0 0 214 0 0 0 28 1 3 0 1 0 0 0 1 0 0 0 40 1 3 0 1 0 0 0 2 0 0 0 0 0 0 0 72 0 0 0 1 0 0 0 72 0 0 0 1 0 0 0")]
    public void Tiff_IsTheFileR2025bWrites(int? rowsPerStrip, string expected)
    {
        string path = Path.Combine(_directory, $"r{rowsPerStrip}.tif");
        using var image = new ImageBuffer(4, 6, 1) { Class = ImageClass.UInt8 };
        for (int c = 0; c < 6; c++)
        {
            for (int r = 0; r < 4; r++)
            {
                image[r, c, 0] = (r + (4 * c)) * 10 / 255.0;
            }
        }

        TiffCodec.Write(path, image, append: false, map: null, new TiffWriteOptions("none", null, 72, 72, rowsPerStrip, null));
        Assert.Equal(expected, string.Join(' ', File.ReadAllBytes(path)));
    }

    private static (byte[] R, byte[] G, byte[] B) Fixture()
    {
        var r = new byte[48];
        var g = new byte[48];
        var b = new byte[48];
        for (int c = 0; c < 8; c++)
        {
            for (int row = 0; row < 6; row++)
            {
                int p = (c * 6) + row;
                r[p] = (byte)(((37 * row) + (11 * c)) % 256);
                g[p] = (byte)(((91 * c) + (5 * row) + 17) % 256);
                b[p] = (byte)(((13 * row * c) + 101) % 256);
            }
        }

        return (r, g, b);
    }

    private static byte[] Le(int value) => [(byte)value, (byte)(value >> 8), (byte)(value >> 16), (byte)(value >> 24)];

    /// <summary>An OS/2 2.x BMP: a 64-byte header, a grey palette of four bytes an entry, the pixels.</summary>
    private static byte[] Os2Bmp(int compression, int bits, int palette, byte[] pixels)
    {
        var info = new List<byte>();
        info.AddRange(Le(64));
        info.AddRange(Le(pixels.Length));
        info.AddRange(Le(1));
        info.AddRange([1, 0, (byte)bits, 0]);
        info.AddRange(Le(compression));
        info.AddRange(new byte[64 - 20]);
        var colours = new List<byte>();
        for (int i = 0; i < palette; i++)
        {
            colours.AddRange([(byte)(i * 40), (byte)(i * 40), (byte)(i * 40), 0]);
        }

        int offset = 14 + info.Count + colours.Count;
        var file = new List<byte> { (byte)'B', (byte)'M' };
        file.AddRange(Le(999));
        file.AddRange(new byte[4]);
        file.AddRange(Le(offset));
        file.AddRange(info);
        file.AddRange(colours);
        file.AddRange(pixels);
        return [.. file];
    }
}
