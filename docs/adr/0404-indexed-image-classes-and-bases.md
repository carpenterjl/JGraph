# ADR 0404 — imapprox, cmpermute, cmunique and gray2ind answer in R2025b's classes and index bases, ind2gray refuses the classes R2025b refuses, and ind2rgb has its three outputs

## Status

Accepted, 2026-12-06. Open item 376 (chips wave 11, lane 11D): the indexed-image leftovers ADR 0400
listed. The JPEG-compressed TIFF page's samples (libtiff.net's coder) and the animated-GIF window check,
named with the item, are not part of this lane (see Still open).

## Context

Probes `p1` to `p5` (about 290 rows, R2025b 25.2, `-noFigureWindows -batch`) ran each case as one
line in both engines and were diffed; R2025b's imapprox.m, cmpermute.m, cmunique.m, gray2ind.m, ind2gray.m,
ind2rgb.m (and its ind2rgbPreProcess), dither.m, rgb2gray.m and iptcheckmap.m were read and are
transcribed, not modelled.

- **imapprox.** A colour count or tolerance turns the map into an M-by-1-by-3 picture and cuts it with
  `rgb2ind(rgb, n, 'n')` (cq's cut or the tolerance grid, ADR 0400); 'nodither' then reads each
  pixel's entry of the cut (`ndx(a)`, so the cut's class: uint8 zero-based), anything else dithers
  `ind2rgb(a, cm)` over the cut. A map as the third argument finds, for each old entry, the first new
  entry nearest in the summed absolute difference ('nodither', double one-based before the last step)
  or dithers. A dither option alone leaves a map of at most 256 entries as it is and otherwise removes
  `floor((1:n)/(n+1)·size(cm,1)+1)` for `n = size(cm,1) − 256`, the removed entries taking their nearest
  kept one. A count above the map's size answers the plane and map as given. Before reading the plane
  as a subscript imapprox writes `double(a) + 1` for any plane that is not double, so a single plane
  is read from two (`imapprox(single(X + 1), map, 4, 'nodither')` is an index past the end) and a
  logical or int8 one from one. The last step: a plane that is not uint8 with a map of at most 256
  entries is `uint8(c − 1)` when floating and `uint8(c)` otherwise (an int8 plane's negatives and a
  uint16 plane's values past 255 saturate), and a uint16 answer is `double(c) + 1`; so a uint16 plane
  over a 300-entry map, nothing cut, comes back double one-based. The count and tolerance forms test
  the option's first letter as given (`'NODITHER'` dithers, `''` is `Index exceeds array bounds.`), the
  map and option-only forms lower it first (any word not starting with n dithers, `'xyz'` included).
  A third argument that is none of these leaves `c` unassigned (`MATLAB:UndefinedFunction`). This build
  answered double one-based indices, through its own median cut and nearest-colour search, and refused
  any option but 'dither' and 'nodither'.
- **cmpermute** takes only a real, full uint8 or double plane (validateattributes' `invalidType`,
  `expectedNonsparse`, `expectedReal`), answers `pos(a)` for the inverse of the order, uint8
  zero-based for a uint8 plane and double one-based for a double one, a repeated order entry leaving
  zeros (`uint8(0 − 1)` is 0), and refuses an order of the wrong length (`wrongLength`), a zero
  (`Array indices must be…`) and an entry past the map (`Index in position 1 exceeds array bounds.`).
  This build took every class and answered double.
- **cmunique** takes only a real, full double, uint8 or uint16 X; with a map it reads an integer plane
  from zero, rounds the map to 1/1024, sorts it by blue, green and red, merges and prunes it
  (ADR 0400's `Cmunique`); with one argument it makes every pixel of an RGB or grey picture its own
  entry first (an M-by-N-by-4 picture is reshape's `notSameNumel`). Y is uint8 zero-based when at most
  256 entries remain and double one-based past that, the map in the sorted order. This build kept the
  colours in the order the picture first showed them and answered double.
- **gray2ind** (probed under part 3, as an indexed-image helper on the same convention) checks N with
  validateattributes (`invalidType`, `expectedReal`, `expectedInteger`) and its range
  (`images:gray2ind:inputOutOfRange`, 1 to 65536), then I (uint8, int16, uint16, double, logical or
  single, real and full). A mask is `n − 1` where set; any other picture is `imlincomb((n − 1)/range,
  I)`, rounded half away from zero and saturated to the class (a double 1.5 over four levels is 5, Inf
  255, NaN 0), an int16 picture moved to uint16 first, any shape (an RGB picture is levelled
  sample by sample). imlincomb takes only a double K1, so an integer or single N is
  `MATLAB:imlincomb:invalidType` except for a mask. X is uint8 for at most 256 levels, uint16 past,
  zero-based; the map `gray(n)`. This build answered double one-based levels clamped to n − 1.
- **ind2gray** takes uint8, single, logical, double and uint16 (validateattributes' `invalidType`;
  for a char the message has no "Instead" sentence) and refuses an empty plane (`expectedNonempty`);
  a logical plane warns `images:ind2gray:invalidType` and is read as `im2double(X, 'indexed')`, which
  for a mask is `double(X)` with no offset, so 0 and 1 both read the first entry once clamped. The map
  goes through iptcheckmap (`MATLAB:images:validate:badMapMatrix` for a map that is not a nonempty
  double 2-D matrix with three columns, a single map included; `badMapValues` outside [0, 1]). A
  floating plane is clamped to the map (a NaN is the last entry, as `min` and `max` leave it) and
  answered in its own class (single for single, sparse for sparse), each entry's grey rgb2gray's
  colormap road: `X * coef'` with the first row of `inv(YIQ)` in full, clamped to [0, 1]. This build
  answered every integer class, logical (from one) and char, and its double grey was a different
  rounding (0.45377122074033149 for R2025b's ...199).
- **ind2rgb.** Every class matched already (ADR 0400's zero-based integer reading). The three-output
  form `[r, g, b] = ind2rgb(X, map)` was refused (`maxlhs`), and a fractional floating index was read
  rounded where R2025b refuses `cm(X, 1)`.

## Decision

### The MATLAB road

A new partial, `JgsBuiltins.ImageLeftovers376.cs`, holds `MatlabImapproxOutputs`,
`MatlabCmpermuteOutputs`, `MatlabCmuniqueOutputs`, `MatlabGray2indOutputs` and `MatlabInd2gray` (with
`MatlabInd2grayChecks`), each reached from a separate early `if` at the top of `ImApproxOutputs`,
`CmPermuteOutputs`, `CmUniqueOutputs`, `GrayToIndOutputs` and the `ind2gray` builtin in MATLAB code.
The JGS dialect's answers are unchanged.

- imapprox's count and tolerance forms call `MatlabRgb2indOutputs` with the map as a picture, and the
  dithered forms ADR 0400's `Rgb2indDither` over `ind2rgb`'s eight-bit picture (`ImapproxDither`).
  `NearestRows` is imapprox's `[~, loc] = min(…)`, `TakeByPlane` its `table(double(a) + 1)`.
- imapprox, cmunique and ind2gray hand a plane or map without readable samples (sparse, complex) to the
  general road, as before.
- `ind2rgb` is wrapped with `Ind2rgbPlanes` after `cmunique` in `RegisterImagingMultiOutputForms`; one
  output is the picture as before. Its builtin refuses a fractional floating index in MATLAB code
  (`RefuseFractionalIndices`).

## Consequences

- New parity fixture `oi376_indexed_image_leftovers` (283 rows) from R2025b 25.2, every row agreeing
  in the packed and boxed lanes.
- `IndexedImageLeftovers376Tests` covers each function's class and base, the refusals, the logical
  ind2gray warning and the three-output ind2rgb. `MatlabColorBuiltinTests.IndexedImages_RoundTripThroughAPalette`
  now expects gray2ind's zero-based uint8 levels and ind2gray's uint8 grey of them.
- In MATLAB code a script that indexed a map with imapprox's, cmpermute's, cmunique's or gray2ind's
  answer (zero-based now wherever R2025b's is) must add one, as in R2025b. The
  random `cmpermute(X, map)` keeps the session generator's shuffle (JGraph's `randperm` is not
  R2025b's stream).

## Divergences

None opened.

## Still open

- A complex uint8 or uint16 plane in ind2gray (intlut's `expectedReal`) waits for complex integer
  arrays (item 339); the refusal is written but cannot be reached.
- A char plane in ind2rgb is read from its codes plus one in R2025b; a char matrix or a char row is not
  an index plane here (refused or read as text).
- The JPEG-compressed TIFF page's samples (libtiff.net's coder, ADR 0389) and the window check of an
  animated GIF's colours, named with item 376, were not part of this lane.
