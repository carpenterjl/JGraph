# ADR 0393 — A grid in a tab, a scrollable grid's bars in its fit size, and wrapped text's height in its cell

## Status

Accepted, 2026-12-01. Open item 312, the three parts ADR 0347 left under "Not measured" (chips wave
9, lane 9H).

## Context

ADR 0347 transcribed R2025b's grid code from its web bundle and measured it headless. Three pieces
of the same code were left out. They were read this time from the runtime bundle
(`toolbox\matlab\uitools\figurelibjs\release\bundle.mwBundle.gbtfigure-lib.js`), and every reading
below was measured in R2025b 25.2 headless (`-noFigureWindows -batch`, a `uifigure` that is never
shown, a short wait after `drawnow`) with probes `p312a`, `p312b`, `p312b1` and `p312c` in lane 9H's
scratch.

- **A grid in a tab.** `gbtshared/mixins/controller/ScrollableContentBoxControllerMixin
  .calculateScrollableState` asks, when only the content's width overflows, whether the minimum
  height and a bar fit: `Math.floor(minimum.height + bar - A) <= viewport.height`. `A` is 0 except
  where `ScrollableController`'s constructor called `enableTabGroupContentBoxHack` - a GridLayout
  whose parent is a Tab, or a Tab - and then it is the content box's height less the height of the
  box `_contentBoxHackFcn` makes of it: the box shrunk at the top and the bottom by the tab group's
  `getBorderWidth()`, which `gbtcomponents/view/TabGroup` answers as `BORDER_WIDTH`, 1. So a grid in a
  tab gets 2 pixels of grace. Probe `p312a`: a scrollable grid with a 500-pixel column in a
  300-by-200 group's tab (the grid is 298 by 175) takes no vertical bar up to a minimum height of
  160 and takes one from 161; the same grid in a borderless panel of the same size takes one from
  159. JGraph answered as the panel.
- **A scrollable grid's own fit size.** `gbtcomponents/controller/GridController._computeFitLength`
  ends in `_computeLength`, which adds `this.widget._getInsets()` to the tracks, the spacing and the
  padding. A grid view's insets are `_getScrollInsets()` (`gbtshared/mixins/view/ScrollableMixin`):
  the vertical bar's width on the right and the horizontal bar's height at the bottom, whatever the
  grid shows now. Probe `p312a`: a scrollable grid with one 800-pixel column and one 40-pixel row in
  the `'fit'` row of a grid 600 wide is 77 high, its 60 and the bar; one with a 40-pixel column and an
  800-pixel row in a `'fit'` column is 77 wide. JGraph gave 60 for both.
- **Wrapped text.** A `WordWrap` label, hyperlink, check box or button measures its fit height in its
  cell's width (`PlainTextStrategy._computeFitHeight`, `HyperlinkController._getFitHeight`,
  `CheckBoxController._computeFitHeight`, `AbstractButton._getFitHeight`, each through
  `VisualComponentsUtils.getTextPositionWithWordWrap`: a node `width` pixels wide with
  `white-space: pre-wrap` and `overflow-wrap: break-word`). The grid asks again whenever a column
  changes (`GridController._updateChildrenFitHeightIfNeeded`, which calls `recomputeFitHeight` on
  the children of the columns that changed and lays the rows out again), and a scrollable grid does
  it for the children of its weighted columns when its vertical bar comes or goes
  (`_doRelayoutChildren`). `UiFit` had no width-dependent heights: a wrapped label asked for its
  unwrapped height, one line. Probe `p312a`: a 74-character label in the `'fit'` row of a `'1x'`
  column is 1, 2 and 4 lines high (16.77, 31.53 and 61.06) at 580, 280 and 130 pixels.
- **How a browser wraps.** Probe `p312b`/`p312b1` swept eight texts (sentences, one-letter words,
  hyphens, runs of spaces, a forced line break, kerned capitals, digits, a 14-point bold one) at 61
  widths from 6 to 306 pixels, 488 heights in all. The rule that gives every one of them: a line may
  end after a run of spaces, which hang past the edge, or after a hyphen between two letters; a line
  holds as much as fits, where its text without the hanging spaces fits when it is no wider than the
  room and a 64th of a pixel; a word that does not fit on a line of its own is broken after its last
  letter that fits, and its spaces hang after that piece. The 64th is measured, not guessed: `n fox`
  (26.015625 pixels) shares a line in 26, `ragilisticex` (56.015625) in 56, `c d` (16.0078) in 16,
  while the bold `ers` (21.0205) does not in 21, nor the alphabet with its spaces (236.086) in 236.
  Without it two of the 488 heights are a line too many; with a whole-string cut to a 64th instead,
  two others are a line too few.
- **How far a grid scrolls.** The wrapped label gives the grid a content height of 176.296875, and
  R2025b's `scroll(g, 'bottom')` reads back `[1 -25]`: the browser scrolls whole pixels. Probe
  `p312c`: rows of 50, 50.25, 50.5, 50.703125, 50.75 and 50.9 above a 100-pixel row in a 150-pixel
  grid scroll 30, 30, 31, 31, 31 and 31; columns the same way across. JGraph read `[1 -25.296875]`.

## Decision

### A grid in a tab

`UiGridMath.ArrangeScrolling` takes the tab group's border (`tabBorder`, default 0) and takes twice
it off the minimum height in the test above. `UiGridLayoutModel.TabBorder()` is
`UiGridMath.TabGroupBorder` (1) for a grid whose parent is a `UiTabModel`, and 0 otherwise; the model
(`Scrolled`, `Arrange`) and the frame (`UiGridFrame.TabBorder`, which `UiLayout` passes on) both
use it.

### A child that asks again in its cell

`UiGridItem` has an optional `FitIn`: what the child asks for once its cell has a given size. The
grid lays itself out, asks every child that has one for its fit in the cell it got, and lays itself
out again while any answer changes (at most four times more). `ArrangeScrolling` does this inside
each pass of its bar loop, so the minimum size and the content box of the scroll decision are
measured from what the children ask for in the viewport those bars leave, and the bars and the
answers settle together.

### Wrapped text

`UiFit.WrappedLines` is the wrapping rule above, measured with `UiFonts` as the unwrapped widths
are. `UiFit.WrapFitIn` gives a `WordWrap` caption's `FitIn`, with its width left at its unwrapped
text's: a label and a hyperlink wrap in the cell's width and add 2; a check box wraps in the cell
less its 14-pixel box and adds 2; a push or state button wraps in the whole pixels of the cell less
its 10 pixels of margins, less the icon and a 4-pixel gap beside an icon on the left or the right,
and adds 8 to the whole pixels of its lines, at least the icon beside it, plus the icon above or
below it. The icon is 16 pixels, as R2025b's stock icons are and as the button's fit width counts
it. A radio button and a toggle button sit only in a button group, never in a grid, and are left
out. The snapshot copies `FitIn` into the component's frame, so the window lays the text out as the
script's `Position` reads.

### A scrollable grid's bars

`UiGridLayoutModel.FitIn(cell)` is the grid's own fit size with the bars `ArrangeScrolling` gives it
at the cell's size (`UiGridMath.WithBars`); `UiFit.FitIn` hands it to the outer grid, and a panel
holding such a grid asks for it in what its border and title leave of its cell. The frame does the
same from its own copies (`UiGridFrame.Items`, `UiGridFrame.FitInOf`, `UiGridMath.ScrollingFitIn`).
At design time no grid scrolls, and none asks for bars.

### Whole pixels of scrolling

`UiScrolling.MeasureGrid` rounds the grid's content box to whole pixels, a half up, before it is
measured against the viewport, so `ScrollableViewportLocation` and `scroll` stop where R2025b's do.
The renderer's own clamp is unchanged. Panels, tabs and figures are not changed: their content is
their children's positions, which probe `probe_47` measured in whole pixels.

## Consequences

- `u5_grid_fit` gains 73 rows recorded from R2025b 25.2: the grid in a tab both sides of the line,
  the two scrollable grids in `'fit'` tracks, a wrapped label at three widths, a wrapped check box,
  button and hyperlink, a long word broken, the grid whose vertical bar makes its label wrap to
  three lines, and two fractional grids' scroll stops. The 99 rows ADR 0347 recorded do not move.
- New `UiGridWrapTests`: the 488 heights of the sweep (`GridWrapOracle.json`) against
  `UiFit.WrappedLines`, and worked cases for the tab border, the bars in a fit size and the rewrap
  under a bar.
- A `WordWrap` component in a `'fit'` row is now as high as R2025b makes it. It was one line high,
  so an app that wraps a long label in a fit row lays out taller than it did.
- `GridFitOracle.json` and `UiGridFitOracleTests` do not move: their children ask for nothing in
  their cells.

## Divergences

None new.

## Still open

- A grid nested in another asks for its own fit size from its children's fits at its own fit
  layout; R2025b's nested grid asks from its children's current fits, which a wrapped child computes
  at the cell the nested grid really has. Not measured.
- A scrollable tab (not a grid in one) also gets the 2 pixels in R2025b; a tab's own scrolling is
  the panel arithmetic of open item 47 (`UiScrolling.Measure`), which does not have R2025b's
  minimum-size test at all, and is not changed here.
- A button's icon is counted 16 pixels wide in its wrapped height as in its fit width; R2025b reads
  an image icon's own size (`IconID.width`). HTML, LaTeX and TeX text wrap by their own strategies
  and are measured as plain text here.
