# ADR 0389 — writetif's and writegif's options, a 4-D GIF as indices, readgif's Frames, a recast GIF frame dithered as ditherc dithers, imfinfo's BMP, GIF and TIFF fields, readbmp's refusals, bmpdrle's warning a unit, and the JGS GIF writer's colours

## Status

Accepted, 2026-12-01. Open item 352, all of it (chips wave 9, lane 9A).

## Context

Every expectation was measured in R2025b 25.2 headless (`-noFigureWindows -batch`): probes `p1` to
`p6` in lane 9A's scratch (about 350 cases: every compression into every class of TIFF, each
writetif option and its refusals, imtifinfo's whole struct for twelve kinds of page; every writegif
option, 4-D frames with 2-D and 3-D maps, the bytes wgifc writes for twenty files, readgif's Frames
in every form; imbmpinfo's struct for 12-, 40-, 108- and 124-byte headers; bmpdrle's warnings for
thirty overruns; rgb2ind on 480 pixels over four maps), one line per case in both engines and
diffed. The rules are R2025b's own sources: writetif.m, writegif.m, readgif.m, imgifinfo.m,
imbmpinfo.m, readbmp.m, readtif.m, cielab2icclab.m, icclab2cielab.m, rgb2ind.m and dither.m;
wtifc, wgifc, rtifc, tifftagsread, bmpdrle and ditherc are compiled and were measured.

- **writetif's options.** `Compression` is `validatestring`'d among packbits, ccitt, deflate, fax3,
  fax4, jpeg, lzw and none (packbits by default, ccitt for a 2-D logical picture without a map);
  jpeg needs a `RowsPerStrip` that is a multiple of 8 (`badRowsPerStripForJpegCompression`, so
  plain `'Compression', 'jpeg'` is always refused) and refuses a logical picture
  (`badDatatypeForJpegCompression`) and a 16-bit one (libtiff's `JPEGSetupEncode` error); ccitt,
  fax3 and fax4 refuse anything but a logical picture (`wtifc:notBinaryAndCCITT`).
  `RowsPerStrip` is a numeric scalar of at least 1, truncated, written even past the height; by
  default it is `floor(8192 / (width * samples))` whatever the depth. `Description` is the
  ImageDescription tag. `Resolution` is a double vector: XResolution its first element, YResolution
  its second (or the first again), 72 by default, the unit inches; a negative one is libtiff's
  `_TIFFVSetField` error. `ColorSpace` (gray, rgb, cielab, icclab) warns `ignoredColorspaceInput`
  for a 2-D picture; a double three-plane picture becomes eight-bit codes (`round(255 L / 100)`,
  `round(a + 128)`), cielab stores a* and b* signed (and a 16-bit L* scaled by 65535/65280), and
  readtif moves a CIELab page back with `CielabConversion`; 'gray' given for three planes is written
  as CIELab without that shift. Names are lower-cased and completed (`ambiguousParameterName` for
  two matches, inputParser's `UnmatchedParameter` for none); the refusals are inputParser's and
  validateattributes' words. A four-plane picture is CMYK and reads back M-by-N-by-4. JGraph took
  none of these options (unknown option), wrote LZW with libtiff's strip height and no resolution,
  and read a CMYK, CIELab or ICCLab page through its RGBA road.
- **imtifinfo.** One entry a page: Filename, FileModDate, FileSize, Format, FormatVersion, Width,
  Height, BitDepth, ColorType, FormatSignature, ByteOrder, NewSubFileType, BitsPerSample,
  Compression, PhotometricInterpretation, StripOffsets, SamplesPerPixel, RowsPerStrip,
  StripByteCounts, XResolution, YResolution, ResolutionUnit, Colormap, PlanarConfiguration,
  TileWidth, TileLength, TileOffsets, TileByteCounts, Orientation, AutoOrientedWidth,
  AutoOrientedHeight, FillOrder, GrayResponseUnit, MaxSampleValue, MinSampleValue, Thresholding,
  Offset, then ImageDescription and JPEGTables when the page has them (TIFF's defaults for a tag a
  page lacks). JGraph gave its own nine fields.
- **writegif.** A 4-D array (M-by-N-by-1-by-P) is P frames of indices with the same delay,
  disposal, transparency and location; a 3-D map gives frame 1 the global table and each later
  frame its own; `indexedOnly`, `badSize` and `badColormapForSingleFrame` refuse the rest. A map
  past 256 rows warns `tooManyColormapEntries` and is cut; imwrite refuses one without three
  columns (`invalidColormap`). `TransparentColor` and `BackgroundColor` are integer scalars (one-based
  for a double picture); out of the table they warn `transparentcolorNotUsed` /
  `backgroundcolorNotUsed` and become -1 (no transparency; a background byte of 255).
  `DisposalMethod` is `validatestring`'d, but writegif switches on the text as given, so an
  abbreviation is written as "not specified". `Location` is [left top] and `ScreenSize`
  [width height] as written into the file (the help text says the other way round). `DelayTime` is
  a double in [0, 655], in hundredths rounded; `LoopCount` any numeric scalar in [0, 65535] or Inf.
  `Comment` (char, string or a cell of char, each line ended by CR LF) is written before the loop
  block. In append mode Comment, LoopCount, ScreenSize and BackgroundColor warn
  `badParameterInAppendMode` and are dropped. wgifc writes the packed byte `0xF0 | (bits - 1)`, each
  table level `floor(255 x)` (0.5 is 127), the graphic control block's disposal in bits 2 to 4 and
  bit 0 for a transparent index, and codes an appended frame's pixels from eight bits whatever its
  table. JGraph wrote a 4-D array as colours with its own table, took none of these options, and
  wrote JGraph's own header byte, levels and control block.
- **readgif's Frames.** A number first is the frames; `'Frames'` takes a numeric vector, 'all' or
  "all" (validateFrames' type, emptiness and vector refusals in the arguments block's words);
  any other name is `MATLAB:TooManyInputs` ("Name must be 'Frames' or 'AutoOrient'"); a frame out
  of range is `frameCount` ("Frames must be in the range 1 to n."), a fraction the index's own
  `badsubscript`. Text other than 'all' that validatestring accepts ('al') is read as character
  codes (so `frameCount`). Several frames are M-by-N-by-1-by-P uint8. JGraph read one frame.
- **A recast frame dithers.** When the frames' tables differ, readgif calls `rgb2ind(ind2rgb(X,
  table), map)`, which dithers through ditherc. Its rules, fitted to 480 measured pixels over four
  maps (eight primaries, five near colours, `gray(4)`, two colours) and confirmed on readgif's own
  recasts: Floyd-Steinberg down each column in turn, the next pixel down taking 7/16, the next
  column's pixels up, level and down 3/16, 5/16 and 1/16, each share rounded half away from zero to
  an integer, the pixel plus its error clamped to [0, 255] and indexed through a 32-level inverse
  colour map (cell centre `8 q + 4`, nearest map colour, first of equals) of the map's levels
  `round(255 x)`. Every pixel of the fixture's three recasts matches. JGraph took the nearest colour.
- **BMP.** readbmp's arguments block refuses a frame index ("Too many input arguments.") and any
  name but AutoOrient ("Invalid argument name 'Frames'. Use 'AutoOrient'."), both
  `MATLAB:TooManyInputs`; a 2-bit file (any depth readbmpdata's switch lacks) is
  `MATLAB:unassignedOutputs`. imbmpinfo's struct is the common fields, FormatSignature,
  NumColormapEntries, Colormap, the three masks, ImageDataOffset, BitmapHeaderSize, NumPlanes,
  CompressionType, then for a 40-byte or longer header BitmapSize, HorzResolution, VertResolution,
  NumColorsUsed, NumImportantColors, for 108 bytes AlphaMask, ColorspaceType, the nine
  endpoints and three gammas, for 124 Intent, ProfileDataOffset and ProfileSize, and
  AutoOrientedWidth/Height; Height keeps the header's sign (a top-down file is negative) and
  FileSize is the header's. bmpdrle warns once for each unit written past the rows with no limit:
  a pixel of an RLE8 run, a byte (two pixels) of an RLE4 run, a 16-bit word of an absolute run
  (two RLE8 or four RLE4 pixels). JGraph refused the frame index nowhere, read a 2-bit file through
  Skia, gave its own nine fields, and stopped warning after a hundred pixels.
- **imgifinfo.** One entry a frame: the common fields with Left, Top, Width and Height (uint16,
  one-based), FormatSignature, BackgroundColor (uint8, the byte plus one, saturating; [] without a
  global table), AspectRatio (uint8), ColorTable, Interlaced, then the control block's DelayTime,
  TransparentColor (only when some frame has one, [] for the others) and DisposalMethod in the
  order imgifinfo first assigns them, CommentExtension when the file has a comment, and
  AutoOrientedWidth/Height.
- **The JGS GIF writer.** `GifEncoder.Rgb` read an interleaved `ImageBuffer` as planes, so a JGS RGB
  GIF scrambled its colours; and the control byte 0x04 written for each frame is disposal method 1,
  "do not dispose", not "restore background" as its comment said.

## Decision

### Codecs

`TiffCodec.Write` takes a `TiffWriteOptions` (compression, description, resolution, strip height,
a forced CIELab or ICCLab photometric); without one it writes as before (LZW, the JGS dialect).
`TiffCodec.Read` keeps the samples of a CMYK, CIELab (with readtif's cielab2icclab) or ICCLab page;
`TiffCodec.Describe` reads every page's tags (opened with `"rc"` so libtiff does not chop a single
uncompressed strip) into `TiffPageInfo`, and `TiffCodec.PhotometricOf` tells imread to warn.
`GifEncoder.WriteMatlab` writes `GifIndexedFrame`s with `GifWriteSettings` as wgifc does
(`WriteIndexed` is now a call of it); `GifEncoder.Rgb` reads the interleaved samples. `GifFile`
gains `ReadFrames`, `FrameCount`, `Describe` (a `GifHeader`), the frame's delay and interlace flag,
and `Dither` (ditherc as measured), which `Recast` now uses. `BmpFile` refuses a depth readbmpdata
lacks with `unassignedOutputs` and warns a unit at a time.

### MATLAB code (`JgsBuiltins.ImageFiles352.cs`)

`MatlabImwriteTifOrGif` sits at the top of imwrite (a separate early block) and takes every TIFF
and GIF write of an array: `MatlabWritetif` and `MatlabWritegif` transcribe writetif.m and
writegif.m (option completion, inputParser's and validateattributes' refusals, the order of the
checks). `MatlabImreadGifOrBmp` sits at the top of the imread wrapper and takes every GIF and BMP
with readgif's and readbmp's argument rules. `MatlabImfinfoFromHeader` now answers imbmpinfo's,
imgifinfo's and imtifinfo's structs (`MatlabBmpInfo`, `MatlabGifInfo`, `MatlabTiffInfo`). The JGS
dialect keeps its roads; ADR 0380's `MatlabGifWrite` is gone (`MatlabWritegif` replaces it).

## Consequences

- New parity fixture `oi352_image_options` (324 rows from R2025b 25.2, one of them a divergence),
  packed and boxed alike; new tests `BmpGifFileTests.JgsRgbGif_RoundTripsItsColours`,
  `BmpGifFileTests.Dither_MidGreyIsTheMeasuredCheckerboard` and
  `JgsImageBuiltinTests.Imwrite_RgbGif_ThenImread_RoundTripsColours`.
- A MATLAB script's TIFF is PackBits with 72-dpi resolution tags where it was LZW, and its imfinfo
  has imtifinfo's fields (no NumberOfSamples or Comment); a BMP's and a GIF's imfinfo likewise.
- A JGS GIF of a colour picture (imwrite, and the figure exporter's animation) keeps its colours.

## Divergences

- **A LoopCount of an integer class is the count it says.** writegif hands `round(uint8(3))` to
  wgifc, which reads it as a double and writes a loop count of 0 (forever); JGraph writes 3.
  Fixture row `oi352_image_options/o_loop_u8`.

## Still open

- ~~imtifinfo's StripOffsets, StripByteCounts, Offset and FileSize are libtiff.net's layout, not
  wtifc's (the fixture leaves them out)~~ **Closed by ADR 0400** (open item 363): the file is laid
  out as libtiff lays it. A JPEG-compressed page's samples are still libtiff.net's JPEG coder's
  (within 12 levels of R2025b's on the fixture's pictures, not equal).
- ~~An OS/2 2.x (64-byte header) BMP keeps the general road; imbmpinfo's Intent of an unknown value
  (R2025b leaves it unassigned) is ''.~~ **Closed by ADR 0400**: readOS2v2Info's fields and
  refusals, and the unassigned output's error.
- ~~An absolute or encoded RLE run that straddles the rows' end mid-unit was not measured (the
  fixture's runs start at a row); a unit counts here when any of its pixels is past the end.~~
  **Closed by ADR 0400**: measured, and the model here is R2025b's.
- ~~`rgb2ind(RGB, map)` itself in MATLAB code answers double one-based indices and its 'nodither'
  takes the first entry for every pixel~~ **Closed by ADR 0400**: every form of rgb2ind is
  R2025b's.
