# ADR 0400 — rgb2ind answers each of its forms as R2025b's rgb2ind.m, cq and ditherc do, an OS/2 2.x BMP is described and read as imbmpinfo reads it, an Intent imbmpinfo cannot name is its unassigned output, and a TIFF is laid out as libtiff lays it

## Status

Accepted, 2026-12-06. Open item 363, all five parts (chips wave 10, lane 10E). The window check of an
animated GIF's colours, named with the item, is left for the main session.

## Context

Every expectation below was measured in R2025b 25.2 headless (`-noFigureWindows -batch`), with
probes `p1` to `p12` in lane 10E's scratch (sweeps of grey ramps, of one-entry and two-entry maps
through every map level, of random pictures against the map, count and tolerance forms, of OS/2 and
Version 5 headers and of RLE runs cut at every pixel of a unit) and the fixture itself, one line per
case in both engines and diffed, with candidate models fitted in Python where R2025b's code is
compiled (cq, ditherc). R2025b's own rgb2ind.m, dither.m, cmunique.m, imbmpinfo.m, readbmpdata.m and
bmpdrle.m were read for the argument checks and the order they run in.

- **`rgb2ind(RGB, map)`.** rgb2ind.m converts the picture to eight bits (grayto8: a uint16 sample is
  `(v + 128) / 257` truncated, a float one `round(255 · clamp(v))` with NaN as 0) and hands it to
  ditherc with the map. Dithered, it is the Floyd–Steinberg ditherer `GifFile.Dither` already
  transcribes (ADR 0389). With `'nodither'` it is `ditherc(..., 5, 4)` used as a lookup: a pixel
  level `v` is the five-bit cell `q = (31·v + 127) / 255` (integer division), a map entry the level
  `Q = floor(31·m + 0.5)` read from the double (0.016129 is level 0, 0.0161291 level 1), and the
  pixel takes the entry nearest the cell's centre, `Σ (2q + 1 − 2Q)²` over the three channels, the
  first of equal entries winning. A grey ramp over `gray(256)` reads 0–4 as entry 0, 5–12 as entry 5,
  13–20 as entry 13; pure red over `gray(256)` is entry 87. X is uint8 for a map of at most 256 rows,
  uint16 past that, zero-based; the map is answered as given. A two-dimensional picture under
  `'nodither'` is the lookup of `(v, v, v)` made logical (`X ~= 0`, ditherc's two-dimensional road),
  dithered it is dither.m's refusal. This build answered double one-based indices and, under
  `'nodither'`, the first entry for every pixel.
- **`rgb2ind(RGB, n)`.** cq is Xiaolin Wu's minimum variance quantizer (Graphics Gems II): a
  33-by-33-by-33 histogram of each channel's top five bits, cumulative moments, the box with the
  largest variance cut along the channel and plane that most reduce the summed squared error, until
  `n` boxes or no box can be cut; a box's colour is its pixels' mean truncated to an eight-bit level,
  over 255; X is the box, uint8 for at most 256 boxes, uint16 past. The squared moments, variances
  and scores are single precision (in double, a 300-colour cut of the fixture's 24-by-30 picture
  places two boxes differently). The answer is then dithered over its own map unless `'nodither'` or
  one colour. Refusals are cq's words (`firstInputMustBe3DUint8`, `firstInputMustBeUint8`,
  `secondArgMustBeDoubleScalar`, `tooManyColors` past 65,536).
- **`rgb2ind(RGB, tol)`.** `N = round(1/tol)` levels a channel (at most 39, with
  `MATLAB:rgb2ind:tooManyColors`, "Too many colors; increasing tolerance to 0.025641"), the grid map
  from `meshgrid((0:N)/N)`; undithered each channel is `round(v/255 · N)` and X
  `B·(N+1)² + R·(N+1) + G + 1`, dithered it is ditherc over the grid. cmunique then rounds the map to
  1/1024, sorts it stably by blue, green, red, merges equal rows and drops unused ones; X is
  `uint8(X − 1)` when at most 256 colours remain and double one-based past that.
- **An empty map** makes each pixel its own colour: X is `0..n−1` (uint8 to 256 pixels, uint16 to
  65,536, double one-based past) and the map the pixels as doubles.
- **Zero-based planes read back.** R2025b's `ind2rgb` reads an integer or logical index plane from
  zero (uint8, uint16, int8 and logical alike; `ind2rgb(uint8([0 1; 2 3]), map)` is the map's four
  rows), a floating one from one; `ind2gray` answers a uint8 or uint16 plane's grey in that class
  (`[0 64; 128 255]` for a grey ramp of four). This build read every plane from one in MATLAB code and
  answered double from ind2gray, so rgb2ind's zero-based answer, read back through `ind2rgb`, took the
  wrong rows (`MatlabColorBuiltinTests.RgbToInd_ReducesToAPaletteAndBack` caught it).
- **The refusals** run in rgb2ind.m's order: `narginchk`, `obsoleteSyntaxNeedMoreArgs` for one
  argument, `rgbNotMbyNby3`, `negativeValuesInMap`, `invalidNumberOfColors` (a fractional count
  above one), `invalidMapSize`, `invalidMapIntensities`, validateattributes' `invalidType` and
  `expectedFinite` for the map, then the dither option (`ditherOptionNotString`,
  `unknownDitherOption`, `ambiguousDitherOption` for any prefix, the empty text included), then
  dither.m's and ditherc's (`imageMustBe3D`, `colormapMustBe2D`, `imageExpectedUINT8`,
  `colormapMustBeReal` for a single map, `colormapTooManyEntries` past 65,536 rows), and the
  tolerance form's index error for a two-dimensional picture.
- **An OS/2 2.x BMP.** imbmpinfo reads a 64-byte header with readOS2v2Info: FormatVersion
  `'OS/2 2.x'`, unsigned width and height, compression 3 is `'Huffman 1D'` and 4 `'24-bit RLE'`
  (readbmpdata refuses both, "Huffman 1D compression not supported."), and after NumImportantColors
  Units (`'pixels/meter'` for 0, else `'unknown'`), Recording, HalftoningAlgorithm (none, error
  diffusion, PANDA, super-circle, unknown), HalftoneField1 and 2, ColorEncoding (`'RGB'` for 0) and
  ApplicationIdentifier; no masks (`[]`); a palette of four bytes an entry from byte 78, so
  NumColormapEntries is `floor((offset − 78)/4)`, negative when the pixels start sooner. A header cut
  before Units, HalftoningAlgorithm or ColorEncoding is `MATLAB:imagesci:imbmpinfo:truncatedField`
  ("Truncated Units field."). This build read it on the general road with Version 3's fields.
- **A Version 5 Intent imbmpinfo cannot name.** decodeIntent names 0, 1, 2, 4 and 8; any other value,
  or a header cut before it, leaves its output unassigned, and both imfinfo and imread raise
  `MATLAB:unassignedOutputs` ("Output argument "intent_str" (and possibly others) not assigned a value
  in the execution with "imbmpinfo>decodeIntent" function."). This build answered `''`.
- **An RLE run straddling the rows' end.** bmpdrle groups a run's units from the run's start; a unit
  counts as an overrun when any of its pixels is past the row, and the pixels inside are written —
  the model ADR 0389 used. Measured for absolute and encoded runs of RLE8 and RLE4, cut at every pixel
  of a unit; every case already agreed, so nothing changed.
- **A TIFF's layout.** libtiff, as R2025b's wtifc runs it, puts the first strip at byte 8, right
  after the header, then the directory, then the values too long for an entry (the resolutions, the
  strips' counts, their offsets, then custom tags such as ImageDescription, each at an even place).
  It writes StripByteCounts as SHORT values when a page has more than one strip and every count fits
  in sixteen bits (LONG for one strip or a larger count), and a resolution in lowest terms (72/1).
  libtiff.net, which writes JGraph's TIFF files, leaves eight unused bytes after the header (the
  first strip at 16), writes the counts as LONG and scales a resolution by 2^24, so StripOffsets,
  Offset and FileSize were 8 bytes larger, and a page of three strips or more larger again.

## Decision

### rgb2ind in MATLAB code

`RgbToIndOutputs` gains a separate early branch for MATLAB code, `MatlabRgb2indOutputs` (in
`JgsBuiltins.ImageLeftovers363.cs`), which checks the arguments in rgb2ind.m's order and dispatches
to the empty map, count, tolerance and map forms. The JGS dialect's rgb2ind is unchanged.

- `VarianceQuantizer` (JGraph.Imaging) is Wu's quantizer as cq runs it, single precision where Wu's
  code is.
- `GifFile.DitherUndithered` is ditherc's five-bit lookup; the dithered form uses `GifFile.Dither`.
- `Cmunique` is cmunique.m's rounding, sort, merge and pruning.
- `IndexPlane`, which ind2rgb, ind2gray, imapprox, cmpermute and cmunique read their plane with,
  reads an integer or logical plane in MATLAB code from its own numbers and from zero; ind2gray
  answers a uint8 or uint16 plane in its class.

### BMP

`BmpHeader` gains `Os2`; `BmpFile.ReadHeader` reads a 64-byte header with `Os2Header` (the truncated
field refusals, the palette from byte 78) and refuses a Version 5 Intent outside 0, 1, 2, 4 and 8 as
the unassigned output. `BmpFile.Read` refuses Huffman 1D for an OS/2 header (compression 3 is
bitfields elsewhere). imfinfo describes an OS/2 file with `MatlabOs2BmpInfo`.

### TIFF

`TiffCodec.Write` rewrites the file libtiff.net wrote: `CloseHeaderGap` takes the eight bytes out of
a new file and moves every offset in its directories back (strips, tiles, free space, sub-directories
and a JPEG stream by value, every out-of-entry value by place), and `ShortByteCounts` rewrites the
last directory with SHORT counts, its fractions in lowest terms (`LowestTerms`) and its values in
libtiff's order (`LibtiffFieldRank`) when that directory and its values close the file. A file that
is not the classic little-endian kind, has no zero gap, or points anywhere unexpected is left as
written. The three layouts of a 4-by-6 uint8 page (one, two and four
strips) are byte for byte R2025b's file.

## Consequences

- New parity fixture `oi363_image_leftovers` (229 rows) from R2025b 25.2, every row agreeing in the
  packed and boxed lanes.
- `ImageLeftovers363Tests` covers the quantizer's cuts, the lookup, the OS/2 header, the Intent and
  the TIFF bytes.
- In MATLAB code, `rgb2ind` answers zero-based uint8 or uint16 indices where it answered double
  one-based ones; a script that indexed its map with `map(X, :)` must add one, as in R2025b.
- Every TIFF JGraph writes, in either dialect, is 8 bytes shorter and its strips start at 8.
- In MATLAB code, imapprox, cmpermute and cmunique read a uint8 or uint16 plane from zero as R2025b
  does; what they answer for one (R2025b keeps its class) was not changed.

## Divergences

None opened.

## Still open

- The window check of an animated GIF's colours (left for the main session).
- A JPEG-compressed TIFF page's samples are still libtiff.net's JPEG coder's (ADR 0389), and its
  layout was not measured.
- imapprox, cmpermute and cmunique of an integer plane still answer double one-based indices
  (R2025b answers uint8 zero-based), and ind2gray of an int8, int16 or uint32 plane is not
  refused as R2025b refuses it (`MATLAB:ind2gray:invalidType`).
- A page appended to a TIFF whose last directory does not close the file, or that libtiff.net laid
  out another way, keeps libtiff.net's layout.
