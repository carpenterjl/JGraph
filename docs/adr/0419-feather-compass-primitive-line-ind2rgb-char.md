# ADR 0419 — feather and compass take one real argument, compass draws through polar.m, line makes a primitive line, and ind2rgb reads a char plane

## Status

Accepted, 2026-12-08. Open items 380 (feather, compass and the line constructor's class) and 385
(ind2rgb with a char index plane), but the window checks and the JPEG-compressed TIFF sample
difference (chips wave 12, lane 12C).

## Context

Every expectation below was measured in R2025b 25.2 headless (`-noFigureWindows -batch`, figures
never shown), with probes in lane 12C's scratch and the new fixture `oi380_385_feather_compass_line`.
The arithmetic was read from R2025b's own `feather.m`, `compass.m` and `polar.m`.

- **One real argument.** `feather(1:3)` and `compass(1:3)` are `feather(real(z), imag(z))`: three
  arrows along the x axis (four lines for feather with its baseline), all on the first seat. This
  build refused a single real array ("feather takes both components"). A char is refused by
  feather.m (`MATLAB:feather:FirstNumericInput`) and read as its codes by compass.m (datachk); an
  integer or logical is read as doubles; `[]` draws nothing. feather.m reads one optional line spec
  by the call's parity and then name/value pairs, refusing a pair whose name is not text
  (`MATLAB:class:BadParamValuePairs`) and a bad spec (`MATLAB:colstyle:InvalidLinespec`); compass.m
  takes at most four arguments (`MATLAB:narginchk:tooManyInputs`) and leaves a fourth unread.
- **compass draws in Cartesian axes.** compass.m turns its arrows to angles and radii and hands them
  to `polar(cax, th, r)`. polar.m works on a plain `axes`: a temporary square line sizes the radial
  ticks from the automatic `YLim` and `YTick`, then a background patch, one ring and one label per
  tick (the outer ring solid), six spokes and twelve angle labels, all with hidden handles and
  `SeriesIndex 'none'`, `view(2)`, `axis(rmax*[-1 1 -1.15 1.15])`, the arrows by `plot`, then
  `DataAspectRatio [1 1 1]`, `axis off` and the axes' `NextPlot` put back. A polar axes is refused
  (`MATLAB:polar:PolarAxes`). This build drew the arrows into a polar axes.
- **line makes `matlab.graphics.primitive.Line`.** 39 names, the chart line's less `XDataMode`,
  `XVariable`, `YDataMode`, `YVariable`, `ZDataMode`, `ZVariable`, the three data sources,
  `DataTipTemplate` and `SourceTable` (the data modes stay as hidden names, so `isprop(l,
  'XDataMode')` is true and `isprop(l, 'SourceTable')` false); `isa(l,
  'matlab.graphics.chart.primitive.Line')` is false.
  `line(x, y)` takes the next seat of the colour order even with a colour given; `line()` and the
  property-only form take none and read `SeriesIndex 'none'` in the axes' ink with `ColorMode
  'auto'`; an explicit `SeriesIndex` takes none. Matrices make a line per column, a vector beside a
  matrix shares a dimension, a scalar beside a vector makes a line per point, empty data makes a
  0-by-1. line never resets the axes and leaves `NextPlot` alone. Refusals: `line(5)`
  (`MATLAB:plot:minrhs`), `line(x, y, 'r')` (`MATLAB:plot3:InvalidThirdInput`), an odd property list
  (`MATLAB:plot3:InvalidFirstInput`), a figure parent. A line in space (`line(x, y, z)`) leaves the
  view at `[0 90]`. This build made a chart line.
- **SeriesIndex 'none'** on any line gives up its seat and, while its colour is automatic, takes the
  axes' ink; a colour written stays and reads `ColorMode 'manual'`; a number written back gives the
  seat's colour again; any other word is `MATLAB:datatypes:InvalidSeriesIndex`. This build refused
  `'none'` on a line (ADR 0228).
- **ind2rgb of a char plane** reads `double(a) + 1`, clamped to the map, as ind2rgbPreProcess reads
  any plane that is not floating; `''` is 0-by-0-by-3. This build refused text.
- **Children.** R2025b lists an axes' texts among its series in the order they were made (polar.m's
  rings and labels alternate); this build listed every series before every text.

## Decision

### feather and compass (`JgsBuiltins.MatlabFeather380`, `MatlabCompass380`, `PolarArrows380`)

In MATLAB code `feather` and `compass` are registered to new partial `JgsBuiltins.FeatherCompass380.cs`;
the JGS dialect keeps its own `Feather` and `Compass` (keep-JGraph-extras rule). `MatlabFeather380`
is feather.m's argument reading over the existing `MatlabArrowLines`. `MatlabCompass380` is
compass.m's, and `PolarArrows380` transcribes polar.m step by step through the MATLAB-dialect
builtins a script would call (`newplot`, `get`, `ishold`, `hold`, `line`, `set`, `delete`, `patch`,
`text`, `num2str`, `colon`, `view`, `axis`, `plot`), so each piece is exactly what those builtins
make for a script: `CallBuiltin380` asks for a value, `DoBuiltin380` calls a statement with no
outputs. The old MATLAB branches of `Compass` (into a polar axes) and `Feather` are gone.

### line (`JgsBuiltins.MatlabLine380`, `LineColumns380`, `IsPrimitiveLine380`)

`LinePrimitive` hands MATLAB code to `MatlabLine380` (new partial `JgsBuiltins.PrimitiveLine380.cs`),
which reads R2025b's forms and marks each line it makes in a `ConditionalWeakTable`
(`PrimitiveLines380`). A marked line is `lineprim` to `JgsGraphicsClasses.KeyOf` (the isa chain, a
new generated row in `JgsGraphicsClasses.Table.cs`) and `matlab.graphics.primitive.Line` to
`R2025bClassesOf` (names, hidden names, set words, members, all regenerated from new R2025b rows in
the three graphics probes). Its recorded defaults are the chart line's for the names it shares
(`WithTwins`), and `TwinOf` names the chart line so the chart line's own names are refused as
R2025b refuses them; `RecordedNames` no longer lists a name the class hides. `plot`'s lines are
unchanged. A drawn object given a figure for its parent is refused in R2025b's words in MATLAB code
(`MATLAB:handle_graphics:exceptions:HandleGraphicsException`, "Line cannot be a child of Figure.").

### SeriesIndex 'none' (`JgsGraphicsProperties.SeriesNone380.cs`)

A line's `SeriesIndex` setter in MATLAB code takes `'none'` (`WriteSeriesIndexWord380`): the seat
goes and, while automatic, the colour is the axes' ink (`NoSeriesColor380`); `ColorMode` reads
`'auto'` for that ink, a written colour clears it (`NoteLineColorWritten380`), `ColorMode 'auto'`
brings it back, a number leaves it (`LeaveSeriesNone380`).

### ind2rgb (`JgsBuiltins.Ind2rgbCharPlane385`)

In MATLAB code a char index plane is turned into its codes plus one, in its shape, before the
existing double path clamps and reads it; the three-output form follows.

### Children in creation order (`JgsGraphicsProperties.AddDrawnChildren`)

In MATLAB code an axes' series, texts and lights are merged by creation (`ByCreation`), each list
keeping its own order; the JGS dialect keeps series before texts.

## Consequences

- New fixture `oi380_385_feather_compass_line` (131 lines); new `FeatherCompassLine380Tests`;
  `MatlabCompassFeatherTests` and `OpenItemsBatch16Tests` read the Cartesian compass and the one-
  argument forms; `MatlabLivingGraphicsTests` reads R2025b's "Line cannot be a child of Figure.".
- A MATLAB script's `line` handles answer the primitive class: `isa` with the chart class is false,
  `fieldnames` has 39 names, and the chart line's variables, sources, data tip template and source
  table are refused.
- An axes' `Children` and `allchild` in MATLAB code list a text made between two series between them.
- A MATLAB-dialect compass figure looks like R2025b's: rings, spokes and degree labels on hidden
  plain axes, not a polar axes.

## Divergences

- **A line's automatic colour with no seat** and polar.m's background edge are this build's axes
  ink, `[0.251 0.251 0.251]`, where R2025b's is `[33 33 33]/255`, by the user's decision on the ink
  (ADR 0230) (`ln_look`, `ln_bare2`, `ln_si_none`, `cx_patch`).
- **The colour order's colours** are this build's classic seven (ADR 0230): a line's seat colour
  reads `[0 0.447 0.741]`-style bytes where R2025b reads its gem palette (`ln_after_bare`,
  `ln_seat`, `ln_seat2`, `ln_si2`).
- **A line's default width** is this build's 1.5 where R2025b's is 0.5 (`ln_look`, `cx_lines`).
- **A line with an XData and a YData of different lengths** is refused here
  (`JGraph:line:lengthMismatch`); R2025b keeps both and draws nothing (`ln_xonly`). This build's line
  holds points.
- **compass into an axes whose GridLineStyle was set** draws its rings in that style here: this
  build's replacing `newplot` does not reset the axes as R2025b's does (`cx_ax`).
- **plot with a line spec** takes no seat here (`SeriesIndex` 0), where R2025b's takes seats 1, 2,
  ...: a compass with a spec reads `[0 0]` (`cx_spec`).
- **compass with more than four arguments** is this build's own form, kept: `(u, v[, spec])` then
  name/value pairs set on every arrow, `'ShowArrowHead'` among them; R2025b refuses five or more.

## Still open

- The window checks: a compass figure, a primitive line's 'none' grey, the polar box, log minor
  ticks, the contour grid on top and item 372's list.
- The JPEG-compressed TIFF sample difference of item 385.
- **text's default VerticalAlignment** is `'bottom'` here and `'middle'` in R2025b; polar.m's angle
  labels name `'middle'` here so they read and draw as R2025b's. Not changed (every MATLAB text).
- A property-form line with `ZData` (`line('XData', ..., 'ZData', ...)`) still turns the view 3-D.
- SeriesIndex `'none'` on a scatter is still refused (ADR 0228).
