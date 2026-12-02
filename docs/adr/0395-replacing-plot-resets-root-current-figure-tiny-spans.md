# ADR 0395 — A replacing plot puts the axes back, the root's CurrentFigure is written, plot3 leaves a held axes alone, and the tick rule's regime for spans too small for their size

## Status

Accepted, 2026-12-01. Open item 360, and open item 354 but its window checks, the tiled layout's
geometry, a flowing grid's shape, a layout nested in a layout, a layout Text as an object and its
Children as a GraphicsPlaceholder, and the colour order (chips wave 9, lane 9C).

## Context

Every expectation below was measured in R2025b 25.2 headless (`-noFigureWindows -batch`), with
probes `p9ca` to `p9ck` in lane 9C's scratch (about 900 lines), one line per case in both engines
and diffed.

- **The root's CurrentFigure.** `set(groot, 'CurrentFigure', f)`, `set(0, ...)` and `r.CurrentFigure
  = f` make `f` current without raising or showing it (a figure made with `'Visible', 'off'` stays
  off); `gca` follows. `[]` and `gobjects(0)` leave no figure current, so the next `gcf` makes one.
  A uifigure is taken without a word and not made current. An axes is
  `MATLAB:root:InvalidCurrentFigureHandle` ("matlab.graphics.axis.Axes handle passed to
  'CurrentFigure' property - valid figure handle required"); a number that names nothing or a text
  is `MATLAB:datatypes:handleoremptydatatype:InvalidHGHandle` ("Error setting property
  'CurrentFigure' of class 'Root': The value set for this property must be a valid HG handle."); a
  deleted figure `MATLAB:class:InvalidHandle`. This build refused every write as read-only. The chip
  read the doubled quotes of that refusal (`class ''Root''`) as a bug: R2025b doubles them too, for
  `ScreenSize`, `MonitorPositions` and `Type` of the root as for every graphics class.
- **A replacing plot.** R2025b's `newplot` with `NextPlot` `'replace'` (the axes' `prepareForPlot`,
  built in) and `cla reset` put back every property of the axes but its place: 67 properties written
  then replaced (probe p9cb) read their defaults again - the colour, the font's size, name, weight
  and angle, the line width, the ruler and grid colours, alphas and styles, minor ticks, tick
  direction and length, limits' and ticks' modes, scales, directions, the layer, the colour and line
  style orders, the colour and alpha limits, aspect ratios, the view and projection, the title and
  label multipliers and weight, the ruler locations, clipping, hit test, pickable parts, tag, user
  data, tick label rotation and interpreter, the ambient light, the colour scale, visibility, handle
  visibility, interruptibility, busy action, the limit method, the title's alignment - and the
  defaults are the axes' own (a figure's `defaultAxesColor`, the root's `defaultAxesFontSize`).
  `Units`, `Position` and `PositionConstraint` stay. The title, the labels and the rulers are put
  back too (a title written 30 points red reads the default size and grey). `line`, `cla`, hold, a
  `'replacechildren'` axes, a uiaxes and the other side of `yyaxis` keep everything. This build put
  back only the tag and user data (ADR 0382).
- **plot3.** Into a held axes, R2025b's `plot3` takes its colour from the colour order (the second
  line the second row), leaves a 2-D view at `[0 90]` and turns neither the grid nor the box on;
  into a replaced axes it turns the view 3-D and leaves both off. Its line answers `XDataSource`,
  `YDataSource`, `ZDataSource` (empty) and `XDataMode`, `ZDataMode` (`'manual'`); `plot3({1}, 1, 1)`
  is `MATLAB:plot3:InvalidFirstInput` ("Invalid data argument."). This build read the colour as
  `'none'`, turned the held axes 3-D with grid and box, and had none of the five.
- **The colour order.** R2025b's colour order is the `gem` palette `[0.066 0.443 0.745; 0.866 0.329
  0; 0.929 0.694 0.125; 0.521 0.086 0.819; 0.231 0.666 0.196; 0.184 0.745 0.937; 0.819 0.015
  0.545]` in every case measured: the root's `defaultAxesColorOrder` and `factoryAxesColorOrder`, an
  axes in a figure, a uiaxes in a uifigure, a figure made with `'Theme', 'light'`, `lines(1)` and
  `orderedcolors('gem')`, with `usejava('desktop')` false and the figure's theme `light`; a
  `'Theme', 'dark'` figure's first row is `[0.149 0.549 0.866]`. The classic `[0 0.447 0.741]` is
  this build's, never R2025b's. No fixture caught it because the graphics fixtures compare a
  series' colour with its axes' `ColorOrder` row (`same_colour`), read an automatic colour as a
  word (ADR 0226), or record `lines` as ADR 0226's divergence. That is open item 105, already
  decided by the user on 2026-10-12 (ADR 0230): the classic order and ink stay in both dialects, so
  these measurements confirm a recorded divergence rather than open a question.
- **Spans too small for their size.** For data `[c, c + w eps(c)]` in a fresh axes (probes p9ce,
  p9cf, p9cg, p9cj), R2025b widens any span under `1000 eps |c|` about its middle to that width and
  aligns it as usual: `[5, 5 + 100 eps(5)]` is drawn over `[5 - 6e-13, 5 + 6e-13]`, `[1000, 1000 + 4
  eps(1000)]` over `[1000 - 1.5e-10, 1000 + 1.5e-10]`; from `1000 eps |c|` up the span keeps its own
  width. A span near zero is not small for its size (`[0 1e-15]` is not widened). An axes that showed
  a single value first keeps its unit either side for later tiny spans (p9cj): the answer depends on
  the axes' history, so the fixture draws each case in a fresh axes. Here a span of a few ulps was a
  single value or, at 5 to 5 + 1e-14, hung the tick generator: its minor step was under an ulp of 5
  and adding it never moved the tick. R2025b also writes a limit a tick sits an ulp or two from as
  the data's own (`[0 0.7]` stays `0.69999999999999996` where `7 x 0.1` is `0.70000000000000007`);
  this build wrote the tick.
- **A layout's annotation pane.** R2025b's figure has its annotation pane from `tiledlayout` on,
  before the first tile; this build's came with the first axes (`findall` one short, ADR 0382).
- **A histogram refused for a stairs face** (`histogram(..., 'DisplayStyle', 'stairs', 'FaceColor',
  'r')`, either order) stays drawn in R2025b, a stairs histogram with its face `'none'`; this build
  took it back with the refusal.
- **A text in a transform** (`text(..., 'Parent', tr)`) was already taken here by the time of this
  item (the maker's `'Parent'` peel and the group's `Admit`); the fixture keeps R2025b's answers.

## Decision

### The root's CurrentFigure (`SetRootCurrentFigure360`)

The root block's `CurrentFigure` has a write in both dialects: `JG.Figure(number)` for a figure whose
handle is visible (which selects without showing), `JG.ClearCurrentFigure` for an empty value,
nothing for a hidden-handle figure, and R2025b's three refusals.

### What a replacing plot puts back (`RememberReplacedPrior354`, `RestoreReplacedPriors354`)

`JgsGraphicsProperties.Set` remembers, in a MATLAB-dialect script, what a property of an axes, one of
its rulers or one of its title and label texts read before the script first wrote it, and its mode's
reading with it (`ReplacedPriors354`, per axes, per object). `ReplacingResets348` (the replacing
plot, through `JG.AxesEmptying`) and `ResetClearedAxes` (`cla reset`) write them back, modes last, and
forget them. A default a new object takes is no script's write (`t_quietPriors354` around
`ApplyDefaults` and `LabelMade`), so the value put back is the axes' default as R2025b's is.
`KeptOnReplace354` names what R2025b leaves: the place, the tree, the objects hung on the axes, the
orders' indices and `SortMethod`. A ruler is put back by its look only (`RulerStyles354`), and a
limit, tick list or tick label list (`RulerDataNames354`) by its mode, written `'auto'`: a
categorical or datetime ruler's values are the wrong kind for the numeric ruler a reset makes, and
its writes set the modes without passing the property table (`oi_categorical_ruler` caught both). Writes made by verbs that do not go through the property table
(`colormap(ax, ...)`, `grid`, `view`) are not remembered; the replacing plot's own resets cover the
grid, view, limits and labels as before. The JGS dialect keeps everything it kept.

### plot3 (`Plot3Settled354`, `AddLine3DColourAndSources354`)

A MATLAB-dialect `plot3` is an early block of `Plot3`: into a held axes it puts back the view, grid
and box it found; into a replaced one it turns the grid and box off. A 3-D line in a flat axes is
drawn from straight above (`Line3DPlot.DrawsInFlatAxes`). Its `Color` reads the colour order's row
(`PaletteColorFor`) until one is written, and it answers the three sources and two modes.

### The tick rule (`TickRule.WidenTinySpan`, `MoveToTicks`, `LinearTickGenerator.Generate`)

`TickRule.Align` widens a span under `1000 eps` of its larger limit about its middle to that width
first. `MoveToTicks` writes the data's own limit when the tick it moved to is within `1e-9` of a step
of it. The minor ticks are counted by index, not by adding the step. `Pad` (the padded limit method)
was not measured and is unchanged.

### The rest

`JgsAnnotationPane.Listed` takes a figure with a tiled layout as one with axes. A MATLAB-dialect
histogram's refused stairs face is thrown after the histogram is otherwise made, marked
(`KeepsWhatWasMade354`) so `MakeWithProperties` lets it through without taking the histogram back.

## Consequences

- New parity fixture `oi354_graphics_leftovers` (194 rows from R2025b 25.2; 187 agree, 7 recorded
  divergences, packed and boxed) and test class `GraphicsLeftovers354Tests` (the JGS dialect's kept
  answers, the root from the JGS dialect, MATLAB-dialect checks, the hang, the tiny-span regime).
- A MATLAB-dialect script that styles an axes and then plots into it now gets R2025b's fresh axes:
  `ax.FontSize = 14; plot(ax, x)` draws at the default size, as R2025b does. Scripts that style
  after plotting are unaffected.
- A limit that sits an ulp from a tick reads the data's value (`[0 0.7]` is `[0 0.7]` exactly).
- A held 2-D axes keeps its flat view under `plot3`; the line is drawn as seen from above (a window
  check).

## Divergences

- **A line turned by `pi/4` in a transform** fits `[-1 1]` here where R2025b fits `[0 1.2e-16]`:
  `makehgtform` takes .NET's `Math.Sin(pi/4)`, `0.70710678118654757`, one ulp above the correctly
  rounded `0.70710678118654746` R2025b answers, so the turned line's two x values are equal here and
  differ by an ulp there (`ulp_rot45`, `ulp_rot45_move`). The script `sin` builtin takes the same
  `Math.Sin`.
- **A layout Text's `Children`** reads a 0-by-0 double here, R2025b's empty
  `matlab.graphics.GraphicsPlaceholder` (this build has no placeholder arrays; `gobjects(0)` is a
  double too) (`lt_children_class`, `lt_get_children_class`, `lt_children_isempty`).
- **A layout Text is numeric** here (`isnumeric` true, `isobject` false): a handle is a number in
  this build (ADRs 0202, 0208) (`lt_isnumeric`, `lt_isobject`).

## Still open

- **The colour order** (open item 105, measurements above): R2025b's `gem` palette everywhere; the
  user's 2026-10-12 decision (ADR 0230, the classic order stays) stands, so nothing is open here.
- **The tiled layout's geometry**: R2025b lays tiles out by their decorations' extents. A 2-by-2 grid
  in a default figure has the layout's `Position` `[0.1117 0.11 0.7933 0.815]` and tile 1's
  `[0.1117 0.5875 0.3408 0.3375]` (`OuterPosition` `[0.0913 0.5592 0.3646 0.3762]`); `'none'` with
  `'tight'` `[0.0204 0.5089 0.4881 0.4806]` (layout `[0.0204 0.0283 0.9763 0.9613]`); `'compact'`
  `[0.065 0.54 0.4065 0.4225]`; this build's layout reads `[0 0 1 1]` and its tiles its own spacing
  bands. A flowing grid's shape depends on the size as well as the aspect (n = 1..7 tiles in a
  560-by-420 figure: `[1 1] [2 1] [2 2] [2 2] [2 3] [2 3] [3 3]`; in a 400-by-300 panel five tiles are
  `[3 2]`; three in 300-by-600 `[3 1]`, in 900-by-300 `[1 3]`); this build grows a column, then a
  row. Both need R2025b's decoration extents (probe p9cc), far more than this item.
- **A layout nested in a layout** (`tiledlayout(t, 1, 2)`: a `TiledChartLayout` child of `t`,
  `Layout.Tile` 1 and `TileSpan` `[1 1]`, tiles parented to it, `findall` 104 objects) is still
  refused here.
- **A layout Text as an object and its GraphicsPlaceholder `Children`** (the divergences above).
- **R2025b's own floating point at tiny spans**: ten spans of the form `k 10^e` (`[0 1e-15]` to
  `[0 1.2e-15]`, `[0 5e-16]` to `[0 6e-16]`, `[0 7e-15]` to `[0 8e-15]`, `[0 2.5e-11]`, `[0 5e-11]`,
  `[0 7e-11]`, ...) move a limit that sits on a tick one tick out, where neighbouring spans and every
  ordinary span keep it. No arithmetic tried (exact or tolerant ratios, R2025b's own `10^z`, which
  differs from the correctly rounded power at `z` = -5, -11, -17, -20, scaled ratios) separates them;
  they are left as this build answers them, and the fixture leaves them out. The tick values
  themselves can differ from R2025b's in the last place (R2025b multiplies by its own `10^z`), so the
  fixture prints 15 digits.
- **The window checks** of item 354: ADR 0372's thinner grey patch edge and grey flat face, ADR
  0376's grey 0.5 edges on area, bar, histogram and rectangle, markers written `'flat'`/`'auto'` on a
  surface or patch, a `'none'` histogram edge or face drawn as none, a stairs histogram's `'auto'` edge
  in the derived colour, the MATLAB-dialect layout text styles (13/12 pt normal-weight grey), a layout
  in a panel and in a tab; and this ADR's: a `plot3` line in a held flat axes drawn from above, a
  replaced `plot3` axes with neither grid nor box, an axes styled before a replacing plot drawn fresh,
  a histogram left drawn after its stairs-face refusal.
