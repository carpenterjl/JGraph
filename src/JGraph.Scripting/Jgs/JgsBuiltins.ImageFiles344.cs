using JGraph.Imaging;
using JGraph.Imaging.Codecs;

namespace JGraph.Scripting.Jgs;

/// <summary>
/// The image file leftovers of open item 344 (ADR 0380), in MATLAB code: GIF writes and reads with
/// writegif's and readgif's indices, BMP reads through every compression readbmp takes, imfinfo's
/// Format, BitDepth and ColorType for those files, and imwrite's signedPixelData warning.
/// </summary>
internal static partial class JgsBuiltins
{
    private const string GifOutOfRangeText =
        "Image data contains values that are out of range.  Out of range values will be given the nearest valid value.";

    /// <summary>
    /// imfinfo's Format in MATLAB code: the format the file's bytes say, in R2025b's spelling (lower
    /// case, <c>jpg</c> and <c>tif</c> for every spelling of the extension, and <c>GIF</c> in capitals
    /// because imgifinfo copies it from the file's signature); a file of no format known here keeps its
    /// extension, lower case.
    /// </summary>
    private static string MatlabImageFormat(string path) => ImageFormatOf(path) switch
    {
        ".gif" => "GIF",
        { } known => known.TrimStart('.'),
        null => Path.GetExtension(path).TrimStart('.').ToLowerInvariant(),
    };

    /// <summary>
    /// imfinfo of a BMP, GIF or TIFF file in MATLAB code, with imbmpinfo's, imgifinfo's or imtifinfo's fields
    /// (open items 344 and 352, ADRs 0380 and 0000). Null for any other file, which the general road
    /// describes.
    /// </summary>
    private static JgsValue? MatlabImfinfoFromHeader(string path)
    {
        byte[] bytes = File.ReadAllBytes(path);

        // imbmpinfo's, imgifinfo's and imtifinfo's whole field lists (open item 352, ADR 0389).
        if (BmpFile.ReadHeader(bytes) is { } described)
        {
            return MatlabBmpInfo(path, bytes, described);
        }

        if (GifFile.IsGif(bytes))
        {
            return MatlabGifInfo(path, bytes);
        }

        if (IsTiffBytes(bytes))
        {
            return MatlabTiffInfo(path, bytes.Length);
        }

        return null;
    }

    /// <summary>
    /// imwrite's warning before a writer sees a signed class (R2025b's imwrite.m): every format but
    /// JPEG (refused there) and TIFF (writetif's own refusal) warns, and the writer then refuses.
    /// </summary>
    private static void WarnMatlabSignedPixels(JGraphScriptGlobals host, JgsValue image, string path)
    {
        if (ClassOf(image, JgsDialect.Matlab) is "int8" or "int16" or "int32" or "int64"
            && Path.GetExtension(path).ToLowerInvariant() is ".png" or ".bmp" or ".gif")
        {
            Warn(host, "MATLAB:imagesci:imwrite:signedPixelData", "Data loss and unexpected results may occur with signed pixel data.");
        }
    }

    /// <summary>
    /// A BMP or GIF file's samples as R2025b's readbmp and readgif answer them in MATLAB code, or null
    /// for any other file: a BMP's indices or colours and its map (readbmp's warnings given on the
    /// way), a GIF frame's composed indices and the first frame's table.
    /// </summary>
    private static (ImageBuffer Image, double[,]? Palette, ImageBuffer? Alpha)? MatlabBmpOrGifSamples(
        string path, int frame, JGraphScriptGlobals? host)
    {
        byte[] bytes = File.ReadAllBytes(path);
        if (bytes.Length >= 2 && bytes[0] == (byte)'B' && bytes[1] == (byte)'M')
        {
            var warnings = new List<ImageFileWarning>();
            if (BmpFile.Read(bytes, warnings) is not { } read)
            {
                return null;
            }

            if (host is not null)
            {
                foreach (ImageFileWarning warning in warnings)
                {
                    Warn(host, warning.Identifier, warning.Text);
                }
            }

            return (read.Image, read.Map, null);
        }

        if (GifFile.IsGif(bytes))
        {
            (ImageBuffer indices, double[,] map) = GifFile.Read(bytes, frame);
            return (indices, map, null);
        }

        return null;
    }
}
