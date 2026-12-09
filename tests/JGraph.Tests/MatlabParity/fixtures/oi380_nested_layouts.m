% record: -noFigureWindows
% Open item 380 (ADR 0416): a tiled layout nested in a tiled layout's tile, tiledlayout(t, ...): its
% parent, children, place, Position/InnerPosition/OuterPosition in its outer layout's frame, its own
% spacing, padding and text, nexttile(t2) placing axes in it, and the tiles nexttile(t) passes over or
% takes back (probes pa to pe of lane 12B). Rectangles are in pixels of the figure to a ten-thousandth.
close all force
fsr([]); % the full font, measured once before any figure of the fixture is made

% --- the shape: a 1x2 layout in tile 1 of a 2x2 --------------------------------------------------------
f = figure('Visible', 'off', 'Position', [100 100 560 420]);
t = tiledlayout(f, 2, 2);
t2 = tiledlayout(t, 1, 2);
u9b_chk('nl_parent', @() {isa(t2.Parent, 'matlab.graphics.layout.TiledChartLayout'), isequal(t2.Parent, t), isa(t2.Layout, 'matlab.graphics.layout.TiledChartLayoutOptions')});
u9b_chk('nl_layout', @() {t2.Layout.Tile, t2.Layout.TileSpan});
u9b_chk('nl_children', @() {numel(t.Children), isa(t.Children(1), 'matlab.graphics.layout.TiledChartLayout'), numel(t2.Children), numel(f.Children)});
u9b_chk('nl_position', @() {fpx(t2.Position), fpx(t2.InnerPosition), fpx(t2.OuterPosition), t2.Units, t2.PositionConstraint});
u9b_chk('nl_outer_reads', @() {fpx(t.Position), fpx(t.OuterPosition), t.PositionConstraint});
u9b_chk('nl_grid', @() {t2.GridSize, t2.TileSpacing, t2.Padding, t2.TileIndexing, t2.TileArrangement});
u9b_chk('nl_type', @() {t2.Type, t2.Visible, isequal(ancestor(t2, 'figure'), f)});
a = nexttile(t2);
u9b_chk('nl_axes', @() {isequal(a.Parent, t2), a.Layout.Tile, r4(a.Position), r4(a.OuterPosition), r4(a.TightInset), fsr(a)});
u9b_chk('nl_axes_frame', @() {fpx(t2.Position), fpx(t2.OuterPosition)});
u9b_chk('nl_gca_inner', @() {isequal(gca, a), isequal(f.CurrentAxes, a), isequal(ancestor(a, 'figure'), f)});
b = nexttile(t2);
u9b_chk('nl_axes2', @() {b.Layout.Tile, r4(b.Position), r4(b.OuterPosition), numel(t2.Children), isequal(t2.Children(1), b)});
c = nexttile(t);
u9b_chk('nl_outer_next', @() {c.Layout.Tile, fpx(c.Position), numel(t.Children), isa(t.Children(1), 'matlab.graphics.axis.Axes'), isa(t.Children(2), 'matlab.graphics.layout.TiledChartLayout')});
u9b_chk('nl_gcf', @() {isequal(gcf, f), isequal(gca, c), numel(f.Children)});
u9b_chk('nl_inner_after', @() {fpx(t2.Position), fpx(t2.OuterPosition), r4(a.Position)});
t3 = tiledlayout(t, 2, 1);
u9b_chk('nl_third', @() {t3.Layout.Tile, fpx(t3.Position), numel(t.Children), isequal(t.Children(1), t3), isvalid(t2)});
t3.Layout.Tile = 4;
u9b_chk('nl_third_moved', @() {t3.Layout.Tile, fpx(t3.Position), fpx(t3.OuterPosition)});
t2.Layout.TileSpan = [1 2];
u9b_chk('nl_span', @() {t2.Layout.TileSpan, fpx(t2.Position), fpx(t2.OuterPosition), r4(a.Position), r4(b.Position)});
u9b_chk('nl_tile_zero', @() tilerr(t3, 0)); % R2025b's refusals, a nested layout's and an axes' alike (probe pg)
u9b_chk('nl_tile_half', @() tilerr(t3, 1.5));
u9b_chk('nl_tile_nan', @() tilerr(t3, NaN));
u9b_chk('nl_tile_logical', @() tilerr(t3, true));
u9b_chk('nl_axes_tile_negative', @() tilerr(c, -1));
u9b_chk('nl_axes_tile_inf', @() tilerr(c, Inf));
close all force
f = figure('Visible', 'off', 'Position', [100 100 560 420]);
t = tiledlayout(f, 1, 2);
t2 = tiledlayout(t, 2, 1);
t2.Layout.Tile = 2;
a = nexttile(t2);
b = nexttile(t2);
c = nexttile(t, 1);
u9b_chk('nl_moved', @() {fpx(t2.Position), fpx(t2.OuterPosition), t2.Layout.Tile, numel(t2.Children), numel(t.Children), c.Layout.Tile, r4(b.Position)});
close all force
f = figure('Visible', 'off', 'Position', [100 100 560 420]);
t = tiledlayout(f, 2, 2);
t2 = tiledlayout(t, 1, 1);
t2.Layout.Tile = 3;
title(t2, 'inner');
u9b_chk('nl_title', @() {t2.Title.String, t2.Title.FontSize, t2.Title.FontWeight, fpx(t2.Position), fpx(t2.OuterPosition), fpx(t.Position)});
close all force

% --- where it stands and how its tiles fill it ----------------------------------------------------------
u9b_chk('ng_empty', @() nlgeom([560 420], [2 2], {}, [1 2], {}, 1, [1 1], 0));
u9b_chk('ng_one', @() nlgeom([560 420], [2 2], {}, [1 2], {}, 1, [1 1], 1));
u9b_chkdiv('ng_1x1', @() nlgeom([560 420], [2 2], {}, [1 1], {}, 1, [1 1], 1), 'ADR0416'); % a lone tile's font, as a root 1x1 at 280x210 reads it (item 369's rule: 9.5 here, 9 there)
u9b_chkdiv('ng_grid13', @() nlgeom([560 420], [1 3], {}, [1 2], {}, 1, [1 1], 2), 'ADR0416'); % tiles 44 pixels wide (item 380's leftover)
u9b_chk('ng_span12', @() nlgeom([560 420], [2 2], {}, [1 2], {}, 1, [1 2], 2));
u9b_chk('ng_span21', @() nlgeom([560 420], [2 2], {}, [1 2], {}, 1, [2 1], 2));
u9b_chk('ng_big', @() nlgeom([800 600], [2 2], {}, [1 2], {}, 1, [1 1], 2));
u9b_chk('ng_huge', @() nlgeom([1300 1000], [2 2], {}, [1 2], {}, 1, [1 1], 2));
u9b_chk('ng_osp_compact', @() nlgeom([560 420], [2 2], {'TileSpacing', 'compact'}, [1 2], {}, 1, [1 1], 2));
u9b_chk('ng_opd_compact', @() nlgeom([560 420], [2 2], {'Padding', 'compact'}, [1 2], {}, 1, [1 1], 2));
u9b_chk('ng_otight', @() nlgeom([560 420], [2 2], {'TileSpacing', 'tight', 'Padding', 'tight'}, [1 2], {}, 1, [1 1], 2));
u9b_chk('ng_onone', @() nlgeom([560 420], [2 2], {'TileSpacing', 'none', 'Padding', 'none'}, [1 2], {}, 1, [1 1], 2));
u9b_chk('ng_ipd_compact', @() nlgeom([560 420], [2 2], {}, [1 2], {'Padding', 'compact'}, 1, [1 1], 2));
u9b_chk('ng_ipd_tight', @() nlgeom([560 420], [2 2], {}, [1 2], {'Padding', 'tight'}, 1, [1 1], 2));
u9b_chk('ng_isp_compact', @() nlgeom([560 420], [2 2], {}, [1 2], {'TileSpacing', 'compact'}, 1, [1 1], 2));
u9b_chk('ng_isp_tight', @() nlgeom([560 420], [2 2], {}, [1 2], {'TileSpacing', 'tight'}, 1, [1 1], 2));
u9b_chk('ng_isp_none', @() nlgeom([560 420], [2 2], {}, [1 2], {'TileSpacing', 'none'}, 1, [1 1], 2));
u9b_chk('ng_i22', @() nlgeom([560 420], [2 2], {}, [2 2], {}, 1, [1 1], 4));
u9b_chk('ng_i22_t4', @() nlgeom([560 420], [2 2], {}, [2 2], {}, 4, [1 1], 4));
u9b_chk('ng_o11', @() nlgeom([560 420], [1 1], {}, [1 2], {}, 1, [1 1], 2));
u9b_chk('ng_o11_i11', @() nlgeom([560 420], [1 1], {}, [1 1], {}, 1, [1 1], 1));
u9b_chk('ng_colmajor', @() nlgeom([560 420], [2 2], {'TileIndexing', 'columnmajor'}, [1 2], {}, 2, [1 1], 2));
u9b_chk('ng_past_grid', @() nlgeom([560 420], [2 2], {}, [1 1], {}, 5, [1 1], 0));
u9b_chk('ng_past_span', @() nlgeom([560 420], [2 2], {}, [1 1], {}, 5, [3 1], 0));

% --- its text, and the outer layout's ---------------------------------------------------------------------
u9b_chk('nt_title', @() nltext({}, 'title', 2));
u9b_chk('nt_subtitle', @() nltext({}, 'subtitle', 2));
u9b_chk('nt_xlabel', @() nltext({}, 'xlabel', 2));
u9b_chk('nt_ylabel', @() nltext({}, 'ylabel', 2));
u9b_chk('nt_all', @() nltext({}, 'all', 2));
u9b_chk('nt_all_otight', @() nltext({'TileSpacing', 'tight', 'Padding', 'tight'}, 'all', 2));
u9b_chk('nt_title_otight', @() nltext({'TileSpacing', 'tight', 'Padding', 'tight'}, 'title', 2));
u9b_chk('nt_outer_title', @() nltext({}, 'outer', 2));
u9b_chk('nt_outer_all', @() nltext({}, 'outerall', 2));
u9b_chk('nt_title_empty', @() nltext({}, 'title', 0));
u9b_chkdiv('nt_decorated', @() nldecor(), 'ADR0416'); % 9-point labels and titles (ADR 0403's)

% --- the tiles nexttile(t) passes over and takes back -----------------------------------------------------
f = figure('Visible', 'off', 'Position', [100 100 560 420]);
t = tiledlayout(f, 2, 2);
t2 = tiledlayout(t, 1, 1);
t2.Layout.Tile = 3;
a = nexttile(t);
b = nexttile(t);
c = nexttile(t);
u9b_chk('nn_skip', @() {a.Layout.Tile, b.Layout.Tile, c.Layout.Tile, fpx(t2.Position), numel(t.Children)});
e = nexttile(t, 3);
u9b_chk('nn_take', @() {e.Layout.Tile, numel(t.Children), isvalid(t2), isvalid(c)});
close all force
f = figure('Visible', 'off', 'Position', [100 100 560 420]);
t = tiledlayout(f, 2, 2);
t2 = tiledlayout(t, 1, 2);
t2.Layout.TileSpan = [1 2];
a = nexttile(t2);
e = nexttile(t, 2);
u9b_chk('nn_take_span', @() {e.Layout.Tile, numel(t.Children), isvalid(t2), isvalid(a)});
close all force
f = figure('Visible', 'off', 'Position', [100 100 560 420]);
t = tiledlayout(f, 2, 2);
t2 = tiledlayout(t, 1, 2);
a = nexttile(t2);
c = nexttile(t);
delete(t2);
u9b_chk('nn_delete', @() {isvalid(a), numel(t.Children), isvalid(c), numel(findobj(f, 'Type', 'axes')), fpx(c.Position)});
close all force

% --- frames: an outer layout moved, three levels, a flowing one ------------------------------------------
f = figure('Visible', 'off', 'Position', [100 100 560 420]);
t = tiledlayout(f, 1, 2);
t.OuterPosition = [0 0 0.5 1];
t2 = tiledlayout(t, 1, 1);
a = nexttile(t2);
u9b_chk('nf_moved_outer', @() {r4(t.Position), r4(t.OuterPosition), r4(t2.Position), r4(t2.OuterPosition), r4(a.Position)});
close all force
f = figure('Visible', 'off', 'Position', [100 100 560 420]);
t = tiledlayout(f, 2, 2);
t2 = tiledlayout(t, 1, 2);
t3 = tiledlayout(t2, 1, 2);
t3.Layout.Tile = 2;
a = nexttile(t2, 1);
b = nexttile(t3);
c = nexttile(t3);
u9b_chkdiv('nf_three', @() {fpx(t2.Position), fpx(t2.OuterPosition), r4(t3.Position), r4(t3.OuterPosition), r4(a.Position), r4(b.Position), r4(c.Position), isequal(t3.Parent, t2), isequal(b.Parent, t3)}, 'ADR0416'); % tiles 42 pixels wide (item 380's leftover)
close all force
f = figure('Visible', 'off', 'Position', [100 100 1300 1000]);
t = tiledlayout(f, 1, 1, 'Padding', 'tight');
t2 = tiledlayout(t, 1, 2);
t3 = tiledlayout(t2, 1, 1);
t3.Layout.Tile = 2;
u9b_chk('nf_share', @() {r4(t2.Position .* [1300 1000 1300 1000]), r4(t2.OuterPosition .* [1300 1000 1300 1000]), r4(t3.Position), r4(t3.OuterPosition)});
close all force
f = figure('Visible', 'off', 'Position', [100 100 560 420]);
t = tiledlayout(f, 2, 2);
t2 = tiledlayout(t, 'flow');
for k = 1:3
    nexttile(t2);
end
u9b_chk('nf_flow', @() {t2.GridSize, t2.TileArrangement, fpx(t2.Position)});
close all force

function c = nlgeom(sz, og, oopts, ig, iopts, tile, span, nin)
% The outer layout's Position, the nested layout's Position and OuterPosition, and each inner tile's
% plot box, all in pixels of the figure, with each tile's font.
close all force
f = figure('Visible', 'off', 'Position', [100 100 sz]);
t = tiledlayout(f, og(1), og(2), oopts{:});
t2 = tiledlayout(t, ig(1), ig(2), iopts{:});
t2.Layout.Tile = tile;
t2.Layout.TileSpan = span;
ax = gobjects(1, nin);
for k = 1:nin
    ax(k) = nexttile(t2);
end
z = [sz sz];
O = t2.OuterPosition .* z;
c = {r4(t.Position .* z), r4(t2.Position .* z), r4(O)};
for k = 1:nin
    p = ax(k).Position;
    c{end + 1} = r4([O(1:2) + p(1:2) .* O(3:4), p(3:4) .* O(3:4)]); %#ok<AGROW>
    c{end + 1} = fsr(ax(k)); %#ok<AGROW>
end
end

function c = nltext(oopts, which, nin)
% A 1x2 layout in tile 1 of a 2x2, with text on it or on the outer layout.
close all force
f = figure('Visible', 'off', 'Position', [100 100 560 420]);
t = tiledlayout(f, 2, 2, oopts{:});
t2 = tiledlayout(t, 1, 2);
ax = gobjects(1, nin);
for k = 1:nin
    ax(k) = nexttile(t2);
end
switch which
    case 'title'
        title(t2, 'Inner');
    case 'subtitle'
        subtitle(t2, 'Sub');
    case 'xlabel'
        xlabel(t2, 'X');
    case 'ylabel'
        ylabel(t2, 'Y');
    case 'all'
        title(t2, 'Title'); subtitle(t2, 'Sub'); xlabel(t2, 'X'); ylabel(t2, 'Y');
    case 'outer'
        title(t, 'Outer');
    case 'outerall'
        title(t, 'Title'); subtitle(t, 'Sub'); xlabel(t, 'X'); ylabel(t, 'Y');
end
z = [560 420 560 420];
O = t2.OuterPosition .* z;
c = {r4(t.Position .* z), r4(t2.Position .* z), r4(O)};
for k = 1:nin
    p = ax(k).Position;
    c{end + 1} = r4([O(1:2) + p(1:2) .* O(3:4), p(3:4) .* O(3:4)]); %#ok<AGROW>
end
end

function c = nldecor()
% Decorated tiles in a nested layout push a tight outer layout's edges and gaps.
close all force
f = figure('Visible', 'off', 'Position', [100 100 560 420]);
t = tiledlayout(f, 1, 2, 'TileSpacing', 'tight', 'Padding', 'tight');
t2 = tiledlayout(t, 2, 1);
a = nexttile(t2);
b = nexttile(t2);
ylabel(a, 'Why');
title(a, 'Top');
xlabel(b, 'Ex');
d = nexttile(t, 2);
z = [560 420 560 420];
c = {r4(t.Position .* z), r4(t2.Position .* z), r4(t2.OuterPosition .* z), r4(d.Position .* z), r4(a.Position), r4(b.Position)};
end

function v = fsr(ax)
% An axes' automatic font as a share of a lone axes' full font (10 in R2025b, 11 here: ADR 0231's).
persistent full
if isempty(full)
    g = figure('Visible', 'off', 'Position', [100 100 560 420]);
    lone = axes(g);
    full = lone.FontSize;
    close(g);
end
if isempty(ax)
    v = [];
    return
end
v = round(ax.FontSize / full * 1e4) / 1e4;
end

function c = tilerr(h, v)
% What writing v to h.Layout.Tile refuses with, and the tile it leaves.
try
    h.Layout.Tile = v;
    c = {'', '', h.Layout.Tile};
catch err
    c = {err.identifier, err.message, h.Layout.Tile};
end
end

function v = fpx(v)
% A rectangle in fractions of the 560x420 figure (or of its outer layout's box there), as pixels.
v = round(v .* [560 420 560 420] * 1e4) / 1e4;
end

function v = r4(v)
v = round(v * 1e4) / 1e4;
end
