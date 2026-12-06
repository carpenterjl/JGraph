# ADR 0398 — A nested grid's fit from its real cell, a scrollable tab's grace and 17-pixel container bars, a button's picture icon, and a line's height

## Status

Accepted, 2026-12-06. Open item 367, ADR 0393's leftovers, but its window checks and the HTML,
TeX and LaTeX text of a label (chips wave 10, lane 10F).

## Context

Every expectation below was measured in R2025b 25.2 headless (`-noFigureWindows -batch`, a
`uifigure` that is never shown, a short wait after `drawnow`) with probes `pa` to `pg` in lane 10F's
scratch, one line per case in both engines and diffed, and read where it helped from the runtime
bundle (`toolbox\matlab\uitools\figurelibjs\release\bundle.mwBundle.gbtfigure-lib.js`).

- **A nested grid in a `'fit'` track.** R2025b's grid asks for its own fit size (`_computeFitSize`)
  from each child's current fit size; a `WordWrap` child's current fit height is the one it computed
  in the cell its grid really gave it (`recomputeFitHeight`, ADR 0393). Probe `pa`: a grid holding a
  wrapped label in a `'1x'` column, in the `'fit'` row of a grid 600, 300 and 150 pixels wide, is
  36.77, 51.53 and 81.06 high - the label's 1, 2 and 4 lines in 560, 260 and 110 pixels and the
  padding. This build asked from the label's answer at the nested grid's own fit layout, where its
  column is as wide as its unwrapped text, and gave one line, 36.77, at every width. The same holds
  two grids deep (71.53 and 51.53 at 300), beside a `'fit'` button and a fixed column, for a wrapped
  button, for a nested scrollable grid (its children's answers in its viewport, then its bars:
  461.53 for a `'fit'` label row over a 400-pixel row, no bar), and for a titled panel holding such a
  grid (the grid's 51.53 and the panel's 21.77). In a `'fit'` column the nested grid is as wide as
  the unwrapped text (408.89) and the label one line. A nested grid of buttons does not move.
- **A scrollable tab, and a panel's bars.** `ScrollableContentBoxControllerMixin
  .calculateScrollableState` takes a bar in a direction whose content box reaches past the viewport;
  when only one direction does, the other takes a bar only when `Math.floor(minimum + bar - A)` is
  more than the viewport, and otherwise the content box gives up the bar's room (`h.top -= u`,
  `h.right -= u`), so nothing scrolls that way. The minimum is the children's bounding box
  (`getBoundingBox`), and `A` is ADR 0393's tab-group hack, which `ScrollableController` enables for a
  `Tab` as for a grid in one: the group's 1-pixel border off the top and the bottom. Probes `pb`,
  `pf`, `pg` (a 300-by-200 group's tab is 298 by 175 inside; a borderless panel of that size): a
  500-pixel-wide child at `y = 1` takes no vertical bar in the tab up to 160.2 pixels high and takes
  one from 160.6, in the panel up to 158.4 and from 158.5; a 400-pixel-high child 281 wide takes no
  bar along the bottom in either and 282 takes one. Scrolled right, the 500-pixel child reads `x` 203
  without a vertical bar and 220 with one; a child 300 high scrolls to `y` 126 in the panel, 300.5
  high 127; 175.4 high it fits, 175.6 high it scrolls a pixel; 298.4 wide it fits, 298.6 scrolls a
  pixel, 400.4 scrolls 102. All of it, and probe_47's figure (a label at `[400 300 100 20]` in a
  300-by-200 figure scrolls to `[217 137]`), is one arithmetic: a child's far edge is `x - 1 + w`
  (`y - 1 + h`) in whole pixels, a half up, and a bar is 17 pixels, as a grid's. This build counted
  the far edge as `x + w`, unrounded, a bar as 16, and had no minimum-size test: once one direction
  overflowed it measured the other against the viewport less the bar with the inner area counted as
  content, so a child that overflowed one way always made both bars (ADR 0230's "a panel whose
  children overflow only to the right scrolls 16 pixels vertically"). With both bars the two
  arithmetics agree, which is why probe_47 matched.
- **A button's icon.** `AbstractButton._computeFitSize` and `_getFitHeight` read an icon's size
  from its `IconID`; a stock icon (`'success'`, `'warning'`, ...) is `ENUM_ICON_SIZE`, 16 by 16, and
  where the `IconID` has no size the icon stands in as `Math.ceil` of the text's height (in the fit
  size; a line of `"M"` in the wrapped height and with no text). Headless the `IconID` of a picture
  has no size: probe `pc`, pictures of 8 by 8 to 40 by 40, from a file or an array, all give the
  same answers, the 15 pixels of a 12-pixel line. Beside the text (`left`, `right`, `leftmargin`,
  `rightmargin`) the icon adds itself and 4 across and makes the button at least it and 6 high;
  above or below, at least it and 6 wide and it and 2 higher; in the centre at least it and 6 both
  ways; with no text the button is the icon and 6 each way. Two lines make a picture 30 pixels; a
  20-pixel font 25. This build added 20 across for any icon and nothing else.
- **A line's height.** Probe `pd`: a label's fit height in a `'fit'` cell, 26 sizes from 6 to 48
  pixels in Helvetica, Arial, Times New Roman, Courier New, Segoe UI and Consolas, is the same in
  every font, and less its 2 pixels is `floor(1.231 * size * 64) / 64`; three-line labels are three
  times that. Round to nearest, the chip's guess from 14 pixels, fails at 9 and 13; 1.23 rounded up,
  this build's rule, at 6, 10, 14 and 18. The sweep holds the factor between 1.230903 and 1.231027.
  A titled panel's title band (a line and 6) follows it (probe `pf`: 17.22 at 14 pixels, 22.16 at 18).
- **HTML, TeX and LaTeX text** (probe `pe`). An `'html'` label's fit size is its markup laid out:
  `<b>Bold</b> words here` is 91.38 wide where the plain text with its tags is 133.44, a `<br>` makes
  two lines, a 20-pixel span does not raise the height. A `'tex'` or `'latex'` label is measured by
  R2025b's equation renderer: plain words come out 105.5 by 18.78 (`'tex'`) and 98.5 by 18.78
  (`'latex'`) against 91.39 by 16.77 as plain text, and `x^2 + \alpha` under `'tex'` reads 0 by 0
  headless. This build draws a label's text as written whatever its `Interpreter`.

## Decision

### A nested grid asks in its real cell

`UiGridMath.GridFitIn` replaces `ScrollingFitIn`: a grid's answer in a cell lays the grid out at the
cell (`ArrangeScrolling` for a scrollable one, `ArrangeAsked`, the old `Arrange` with the children's
answers handed back, otherwise), takes what its children asked for there, and makes its fit size from
those answers with nobody asking again (`FitIn` cleared); a scrollable grid adds its bars as before.
`UiGridScrolled.Asked` carries the answers out of `ArrangeScrolling`. Every grid that is not at design
time now has a `FitIn` (`UiFit.FitIn`, `UiGridLayoutModel.FitIn`, the frame's `UiGridFrame.FitInOf`),
and so does a panel holding one (`PanelFitIn`, both sides). A design-time grid keeps its fit layout's
answer.

### A container's bars

`UiScrolling.Measure` is `calculateScrollableState`: overflow by the far edges against the inner area,
then the minimum-size test with the bar cut down to whole pixels (a tab's `tabBorder` taking 2 off
the vertical one), and the content gives the bar its room when the test passes. `UiScrolling.BarSize`
is 17. `UiScrolling.FarEdge` is a child's far edge, `floor(start - 1 + length + 0.5)`, which
`Extent` and the window's `UiLayout.ChildrenExtent` both use. `MeasureContainer` passes
`UiGridMath.TabGroupBorder` for a `UiTabModel`, the window for a tab page (`UiPanelFrame.FillsParent`).

### A button's icon

`UiFit.OfButton` is `_computeFitSize` with the icon as headless R2025b sizes it (`IsStockIcon`: a
stock word with no picture is 16; a picture the whole pixels of the text's height). `WrapFitIn`'s
button case is `_getFitHeight`: a stock icon 16, a picture the whole pixels of a line; the wrapped
text's height is its lines times `LineHeight`, in whole pixels.

### A line's height

`UiFit.LineHeight` is `floor(1.231 * size * 64) / 64` (`LineFactor`). Its other readers move with it:
a titled panel's title band (`GridInsets`, measured), the knob, switch and gauge labels
(`UiScales`, `UiShapedCells`), which ADR 0207 already holds a few pixels from R2025b.

## Consequences

- New fixture `oi367_grid_leftovers`, recorded from R2025b 25.2: the nested grids, the tab's and the
  panel's bars, the button icons, the line heights, three-line labels and buttons, title bands and
  wrapped labels at 14 and 18 pixels.
- New `UiGridLeftoversTests`; `UiGridWrapTests` calls `GridFitIn`; `OpenItemsBatch17Tests`' measure
  cases read the far edges and 17-pixel bars (probe_47's figure: the same 216 and 136).
- A wrapped label in a nested grid in a `'fit'` row is as high as it lays out; an app that put one
  there lays out taller than it did.
- A panel, tab or figure whose children overflow one way only no longer shows a bar the other way;
  its bars are a pixel wider; a child exactly as high as the inner area no longer scrolls a pixel.
- A button with an icon on top or below is taller, one with a picture beside its text 1 narrower at
  12 pixels; text at most sizes but 12 moves by a 64th a line.
- `oi_axes_box_styles_tables_scroll`'s `tab_right_y` is R2025b's 18 now.

## Divergences

None new.

- Closed: ADR 0230's "a panel whose children overflow only to the right scrolls 16 pixels
  vertically" and the tab's half of "a titled panel's scroll location counts from this build's inner
  area" (`tab_right_y`, 17 for 18).

## Still open

- **A panel's own `Position` in a grid** reads whole pixels in R2025b (73 for a 73.30 fit row,
  `y` 218 for 217.70); the layout inside it uses the exact size. This build reads the exact cell. The
  fixture holds the panel to a pixel.
- **HTML, TeX and LaTeX label text** is measured, and drawn, as plain text. An `'html'` label needs
  its markup laid out and drawn (bold runs, line breaks, sized spans) and TeX and LaTeX R2025b's
  equation renderer; neither is in this build.
- **A picture icon's own size**: a shown R2025b window may fill the `IconID`'s width and height once
  the picture loads, and size the button by the picture; headless it does not, and this build follows
  headless. A window check.
- **A titled panel's scroll location** (ADR 0230's other half: R2025b's title band is 8.77 pixels
  shorter in that probe's panel, and its positions carry DPI fractions).
- The window checks: a wrapped label while its window is resized, a grid in a tab with a bar, a
  nested scrollable grid in a `'fit'` row, a tab or panel that overflows one way only (one bar, the
  content not scrolling the other way), a button with a picture icon on top.
