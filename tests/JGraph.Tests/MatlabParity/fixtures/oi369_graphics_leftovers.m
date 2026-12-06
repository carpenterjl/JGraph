% record: -noFigureWindows
% Open item 369 (ADR 0403): axes(f), axes(ax) and the current figure; the box and grids each maker
% leaves on a fresh axes; the tiled layout's geometry (probes p10a_cur, p10a_def, p10a_tl*).
close all force

% --- axes(f), axes(ax) and the current figure ------------------------------------------------------------
f1 = figure('Visible', 'off');
f2 = figure('Visible', 'off');
ax = axes(f1);
u9b_chk('axf_gcf', @() {isequal(gcf, f1), isequal(gcf, f2), isequal(get(groot, 'CurrentFigure'), f2)});
u9b_chk('axf_current_axes', @() {isequal(f1.CurrentAxes, ax), isempty(f2.CurrentAxes), numel(f2.Children)});
u9b_chk('axf_visible', @() {f1.Visible, f2.Visible});
ax2 = axes(f1);
u9b_chk('axf_second', @() {isequal(f1.CurrentAxes, ax2), isequal(gcf, f2)});
axes(ax);
u9b_chk('axax', @() {isequal(gcf, f1), isequal(gca, ax), isequal(f1.CurrentAxes, ax)});
u9b_chk('axax_visible', @() {f1.Visible, f2.Visible});
ax3 = axes('Parent', f2);
u9b_chk('axpar', @() {isequal(gcf, f1), isequal(f2.CurrentAxes, ax3), isequal(gca, ax)});
ax4 = axes(f1);
u9b_chk('axcur', @() {isequal(gca, ax4), isequal(gcf, f1)});
p = uipanel(f2);
ax5 = axes(p);
u9b_chk('axpanel', @() {isequal(gcf, f1), isequal(f2.CurrentAxes, ax5)});
set(groot, 'CurrentFigure', f1);
plot(ax3, 1:3);
u9b_chk('plotax', @() {isequal(gcf, f1), isequal(gca, ax4)});
ax6 = axes(f2, 'Units', 'pixels');
u9b_chk('axfnv', @() {isequal(gcf, f1), isequal(f2.CurrentAxes, ax6), ax6.Units});
close all force
f5 = figure('Visible', 'off');
set(groot, 'CurrentFigure', []);
ax7 = axes(f5);
u9b_chk('axf_nocurrent', @() {isempty(get(groot, 'CurrentFigure')), isequal(f5.CurrentAxes, ax7)});
close all force
f1 = figure('Visible', 'off');
f2 = figure('Visible', 'off');
set(groot, 'CurrentFigure', f1);
set(groot, 'CurrentFigure', f2);
ax = axes(f1);
u9b_chk('axf_after_root', @() {isequal(gcf, f2), isequal(ancestor(gca, 'figure'), f2), numel(findobj(f2, 'Type', 'axes'))});
close all force
f1 = figure('Visible', 'off');
t = tiledlayout(f1, 2, 2);
f2 = figure('Visible', 'off');
a1 = nexttile(t);
u9b_chk('nt_other', @() {isequal(gcf, f1), isequal(f1.CurrentAxes, a1), f1.Visible});
set(groot, 'CurrentFigure', f2);
a2 = axes(t);
u9b_chk('axt_other', @() {isequal(gcf, f2), isequal(f1.CurrentAxes, a2)});
a3 = axes('Parent', t);
u9b_chk('axpt_other', @() {isequal(gcf, f2), isequal(f1.CurrentAxes, a3)});
nexttile(t, 4);
u9b_chk('nt4_other', @() {isequal(gcf, f1), f1.Visible});
close all force
f1 = figure('Visible', 'off');
f2 = figure('Visible', 'off');
t = tiledlayout(f1, 1, 2);
u9b_chk('tl_other', @() isequal(gcf, f2));
close all force
f1 = figure('Visible', 'off');
f2 = figure('Visible', 'off');
s = subplot(2, 1, 1, 'Parent', f1);
u9b_chk('sp_other', @() {isequal(gcf, f2), isequal(f1.CurrentAxes, s)});
s2 = subplot(2, 1, 2, 'Parent', f1);
subplot(s);
u9b_chk('spax_other', @() {isequal(gcf, f2), f1.Visible});
u9b_chkdiv('spax_current_axes', @() isequal(f1.CurrentAxes, s), 'ADR0403');
close all force
h1 = figure('Visible', 'off');
c = axes(h1);
axes(c);
u9b_chk('axax_current_visible', @() h1.Visible);
close all force
h1 = figure('Visible', 'off');
h2 = figure('Visible', 'off');
pp = uipanel(h1);
d = axes(pp);
u9b_chk('pan_other', @() isequal(gcf, h2));
axes(d);
u9b_chk('pan_axax', @() {isequal(gcf, h1), h1.Visible});
close all force
k1 = figure('Visible', 'off');
k2 = figure('Visible', 'off');
close(k2);
e = axes(k1);
u9b_chk('axf_after_close', @() {isequal(gcf, k1), isequal(get(groot, 'CurrentFigure'), k1)});
close all force
% figure(f) and figure(n) show the figure they select; subplot(ax) neither selects nor shows
m1 = figure('Visible', 'off');
m2 = figure('Visible', 'off');
figure(m1);
u9b_chk('fig_f_shows', @() {m1.Visible, m2.Visible, isequal(gcf, m1)});
figure(m2.Number);
u9b_chk('fig_n_shows', @() {m2.Visible, isequal(gcf, m2)});
m3 = figure('Visible', 'off', 'HandleVisibility', 'off');
figure(m3);
u9b_chk('fig_hidden_handle', @() {m3.Visible, isequal(gcf, m2)});
m4 = figure('Visible', 'off', 'IntegerHandle', 'off');
figure(m4);
u9b_chk('fig_no_number', @() {m4.Visible, isequal(gcf, m4)});
close all force
uf = uifigure('Visible', 'off');
figure(uf);
u9b_chk('fig_uifigure', @() uf.Visible);
close all force

% --- the box and grids a maker leaves ---------------------------------------------------------------------
makers = {
    'axes', @() axes
    'axes_f', @() axes(figure('Visible', 'off'))
    'gca', @() gca
    'plot', @() ancestor(plot(1:3), 'axes')
    'plot_hold', @() holdplot()
    'line', @() ancestor(line(1:3, 1:3), 'axes')
    'subplot', @() subplot(2, 2, 1)
    'subplot_plot', @() subplotplot()
    'nexttile', @() nexttile
    'nexttile_plot', @() nexttileplot()
    'tiledlayout_axes', @() tlaxes()
    'scatter', @() ancestor(scatter(1:3, 1:3), 'axes')
    'bar', @() ancestor(bar(1:3), 'axes')
    'histogram', @() ancestor(histogram([1 2 2 3]), 'axes')
    'area', @() ancestor(area(1:3), 'axes')
    'stairs', @() ancestor(stairs(1:3), 'axes')
    'stem', @() ancestor(stem(1:3), 'axes')
    'errorbar', @() ancestor(errorbar(1:3, [1 1 1]), 'axes')
    'fill', @() ancestor(fill([0 1 1], [0 0 1], 'r'), 'axes')
    'patch', @() ancestor(patch([0 1 1], [0 0 1], 'r'), 'axes')
    'image', @() ancestor(image(magic(3)), 'axes')
    'imagesc', @() ancestor(imagesc(magic(3)), 'axes')
    'surf', @() ancestor(surf(peaks(5)), 'axes')
    'mesh', @() ancestor(mesh(peaks(5)), 'axes')
    'plot3', @() ancestor(plot3(1:3, 1:3, 1:3), 'axes')
    'scatter3', @() ancestor(scatter3(1:3, 1:3, 1:3), 'axes')
    'pcolor', @() ancestor(pcolor(magic(3)), 'axes')
    'quiver', @() ancestor(quiver(1:3, 1:3, 1:3, 1:3), 'axes')
    'semilogy', @() ancestor(semilogy(1:3), 'axes')
    'fplot', @() ancestor(fplot(@sin), 'axes')
    'text', @() ancestor(text(0.5, 0.5, 'a'), 'axes')
    'rectangle', @() ancestor(rectangle, 'axes')
    'yyaxis', @() yyax()
    'axes_plot', @() axesplot()
    'cla_reset', @() clareset()
    'cla', @() clanoreset()
    'contour', @() conax(@contour)
    'contourf', @() conax(@contourf)
    'contour3', @() conax(@contour3)
    'surfc', @() conax(@surfc)
    'meshc', @() conax(@meshc)
    'waterfall', @() conax(@waterfall)
    'ribbon', @() conax(@ribbon)
    'bar3', @() conax(@bar3)
    'stem3', @() ancestor(stem3(1:3, 1:3, 1:3), 'axes')
    'quiver3', @() ancestor(quiver3(1:3, 1:3, 1:3, 1:3, 1:3, 1:3), 'axes')
    'fill3', @() ancestor(fill3([0 1 1], [0 0 1], [0 1 0], 'r'), 'axes')
    'loglog', @() ancestor(loglog(1:3), 'axes')
    'semilogx', @() ancestor(semilogx(1:3), 'axes')
    'barh', @() ancestor(barh(1:3), 'axes')
    'histogram2', @() ancestor(histogram2([1 2 3], [1 2 3]), 'axes')
    'bubblechart', @() ancestor(bubblechart(1:3, 1:3, 1:3), 'axes')
    'swarmchart', @() ancestor(swarmchart([1 1 2], [1 2 3]), 'axes')
    'fsurf', @() ancestor(fsurf(@(x, y) x + y), 'axes')
    'fmesh', @() ancestor(fmesh(@(x, y) x + y), 'axes')
    'fplot3', @() ancestor(fplot3(@sin, @cos, @(t) t), 'axes')
    'fimplicit', @() ancestor(fimplicit(@(x, y) x.^2 + y.^2 - 1), 'axes')
    'fcontour', @() ancestor(fcontour(@(x, y) x + y), 'axes')
    'comet', @() cometax()
    'plot_after_scatter', @() replaced(@() scatter(1:3, 1:3), @() plot(1:3))
    'scatter_after_plot', @() replaced(@() plot(1:3), @() scatter(1:3, 1:3))
    'surf_after_plot', @() replaced(@() plot(1:3), @() surf(peaks(5)))
    'plot_after_surf', @() replaced(@() surf(peaks(5)), @() plot(1:3))
    'scatter_held_box', @() heldbox(@() scatter(1:3, 1:3))
    'surf_held_box', @() heldbox(@() surf(peaks(5)))
    'plot_box_off_then_plot', @() boxoffplot()
    'subplot_scatter', @() subplotscatter()
    'imshow', @() ancestor(imshow(magic(3) / 9), 'axes')
    'histogram_held', @() heldbox(@() histogram([1 2 2 3]))
    'mesh_held', @() heldbox(@() mesh(peaks(5)))
    'surfc_held', @() heldbox(@() surfc(peaks(5)))
    'scatter3_held', @() heldbox(@() scatter3(1:3, 1:3, 1:3))
    'bar3_held', @() heldbox(@() bar3(peaks(3)))
    'stem3_held', @() heldbox(@() stem3(1:3, 1:3, 1:3))
    'quiver3_held', @() heldbox(@() quiver3(1:3, 1:3, 1:3, 1:3, 1:3, 1:3))
    'waterfall_held', @() heldbox(@() waterfall(peaks(5)))
    'fsurf_held', @() heldbox(@() fsurf(@(x, y) x + y))
    'fill3_held', @() heldbox(@() fill3([0 1 1], [0 0 1], [0 1 0], 'r'))
    'contour3_held', @() heldbox(@() contour3(peaks(5)))
    'swarmchart_held', @() heldbox(@() swarmchart([1 1 2], [1 2 3]))
    'plot_held_box_off', @() heldboxoff(@() plot(1:3))
    'bar_held_box_off', @() heldboxoff(@() bar(1:3))
    };
for k = 1:size(makers, 1)
    close all force
    figure('Visible', 'off');
    u9b_chk(['def_' makers{k, 1}], @() boxgrid(makers{k, 2}()));
end
close all force
figure('Visible', 'off');
pax = polaraxes;
u9b_chk('def_polaraxes', @() {pax.Box, pax.RGrid, pax.ThetaGrid});
close all force
u9b_chk('def_factory', @() {get(groot, 'factoryAxesBox'), get(groot, 'factoryAxesXGrid'), get(groot, 'defaultAxesBox'), get(groot, 'defaultAxesYGrid')});
set(groot, 'defaultAxesBox', 'on');
set(groot, 'defaultAxesXGrid', 'on');
figure('Visible', 'off');
u9b_chk('def_root_default', @() boxgrid(axes));
u9b_chk('def_root_default_plot', @() boxgrid(ancestor(plot(1:3), 'axes')));
set(groot, 'defaultAxesBox', 'remove');
set(groot, 'defaultAxesXGrid', 'remove');
close all force
uf = uifigure('Visible', 'off');
uax = uiaxes(uf);
u9b_chk('def_uiaxes', @() boxgrid(uax));
plot(uax, 1:3);
u9b_chk('def_uiaxes_plot', @() boxgrid(uax));
close all force

% --- the tiled layout's geometry, in pixels of the figure to a ten-thousandth ----------------------------
grids = [1 1; 1 2; 2 1; 2 2; 2 3; 3 3; 1 4];
for g = 1:size(grids, 1)
    tlchk(sprintf('tl_grid_%dx%d', grids(g, 1), grids(g, 2)), @() tlgeom([560 420], grids(g, :), {}, ''));
end
sizes = [300 250; 800 600; 1300 1000; 200 420; 560 150; 1200 900];
for s = 1:size(sizes, 1)
    tlchk(sprintf('tl_size_%dx%d_2x2', sizes(s, 1), sizes(s, 2)), @() tlgeom(sizes(s, :), [2 2], {}, ''));
    tlchk(sprintf('tl_size_%dx%d_1x3', sizes(s, 1), sizes(s, 2)), @() tlgeom(sizes(s, :), [1 3], {}, ''));
end
words = {'loose', 'compact', 'tight', 'none'};
for i = 1:4
    for j = 1:4
        tlchk(sprintf('tl_sp_%s_pd_%s', words{i}, words{j}), @() tlgeom([560 420], [2 2], {'TileSpacing', words{i}, 'Padding', words{j}}, ''));
        tlchk(sprintf('tl_small_sp_%s_pd_%s', words{i}, words{j}), @() tlgeom([300 250], [2 2], {'TileSpacing', words{i}, 'Padding', words{j}}, ''));
    end
end
tlchk('tl_big_compact', @() tlgeom([1300 1000], [2 2], {'TileSpacing', 'compact', 'Padding', 'compact'}, ''));
tlchk('tl_compact_3x3', @() tlgeom([560 420], [3 3], {'TileSpacing', 'compact'}, ''));
decor = {'t1title', 't3xlabel', 't1ylabel', 't2ylabel', 'alllabels', 'Ltitle', 'Lsub', 'Lxlabel', 'Lylabel', 'Lall', 'Ltitle20', 'Ltitle12n', 'data1000'};
for d = 1:numel(decor)
    tlchk(['tl_decor_' decor{d}], @() tlgeom([560 420], [2 2], {}, decor{d}));
end
tlchk('tl_decor_Lall_tight', @() tlgeom([560 420], [2 2], {'TileSpacing', 'tight', 'Padding', 'tight'}, 'Lall'));
tlchk('tl_decor_Lall_small', @() tlgeom([300 250], [2 2], {}, 'Lall'));
tlchk('tl_decor_Lall_big', @() tlgeom([1000 800], [2 2], {}, 'Lall'));
tlchk('tl_span', @() tlspan());
tlchk('tl_partial', @() tlpartial());
tlchk('tl_padding_none', @() tlpadnone());
tlchk('tl_tile_reads', @() tlreads());
flowsizes = [560 420; 400 300; 300 600; 900 300; 600 600; 800 300; 300 900; 1600 400; 250 250];
for s = 1:size(flowsizes, 1)
    tlchk(sprintf('tl_flow_%dx%d', flowsizes(s, 1), flowsizes(s, 2)), @() tlflow(flowsizes(s, :)));
end
close all force

% --- a lone axes' tight inset at manual fonts: the room under the tick labels follows the font --------
fonts = [8 8.5 9 9.5 10 11 12];
for k = 1:numel(fonts)
    if fonts(k) == 9
        u9b_chkdiv('ti_font_9', @() tifont(9), 'ADR0403'); % this build's 9-point labels are a pixel narrower
    else
        u9b_chk(sprintf('ti_font_%g', fonts(k)), @() tifont(fonts(k)));
    end
end
close all force

function c = tlgeom(sz, grid, opts, decor)
% The layout's Position and OuterPosition, and each tile's Position and TightInset, in pixels.
close all force
f = figure('Visible', 'off', 'Position', [100 100 sz]);
t = tiledlayout(f, grid(1), grid(2), opts{:});
n = grid(1) * grid(2);
ax = gobjects(1, n);
for k = 1:n
    ax(k) = nexttile(t);
end
switch decor
    case 't1title'
        title(ax(1), 'Title');
    case 't3xlabel'
        xlabel(ax(3), 'X label');
    case 't1ylabel'
        ylabel(ax(1), 'Y label');
    case 't2ylabel'
        ylabel(ax(2), 'Y label');
    case 'alllabels'
        for k = 1:n
            title(ax(k), 'T'); xlabel(ax(k), 'X'); ylabel(ax(k), 'Y');
        end
    case 'Ltitle'
        title(t, 'Layout title');
    case 'Lsub'
        subtitle(t, 'Layout subtitle');
    case 'Lxlabel'
        xlabel(t, 'Layout X');
    case 'Lylabel'
        ylabel(t, 'Layout Y');
    case 'Lall'
        title(t, 'Layout title'); subtitle(t, 'Sub'); xlabel(t, 'Layout X'); ylabel(t, 'Layout Y');
    case 'Ltitle20'
        title(t, 'Layout title');
        t.Title.FontSize = 20;
    case 'Ltitle12n'
        title(t, 'Layout title');
        t.Title.FontSize = 12;
        t.Title.FontWeight = 'normal';
    case 'data1000'
        plot(ax(1), [0 1000], [0 1000]);
end
z = [sz sz];
c = {px4(t.Position .* z), px4(t.OuterPosition .* z)};
for k = 1:n
    c{end + 1} = px4(ax(k).Position .* z); %#ok<AGROW>
    c{end + 1} = px4(ax(k).TightInset .* z); %#ok<AGROW>
end
end

function tlchk(name, fn)
% A layout row, or a divergence row where this build's tick labels miss R2025b's: one pixel narrower
% at 9 points and the axis label and title heights at that size, turned labels in a tile under 62
% pixels wide, and a flowing grid's shape (ADR 0403).
divs = {...
    'tl_grid_1x2', 'tl_grid_2x1', 'tl_grid_2x2', 'tl_size_300x250_1x3', 'tl_size_800x600_1x3', ...
    'tl_size_200x420_2x2', 'tl_size_200x420_1x3', 'tl_sp_loose_pd_loose', 'tl_sp_loose_pd_compact', ...
    'tl_sp_loose_pd_tight', 'tl_sp_loose_pd_none', 'tl_sp_compact_pd_loose', ...
    'tl_sp_compact_pd_compact', 'tl_sp_compact_pd_tight', 'tl_sp_compact_pd_none', ...
    'tl_sp_tight_pd_loose', 'tl_sp_tight_pd_compact', 'tl_sp_tight_pd_tight', 'tl_sp_tight_pd_none', ...
    'tl_sp_none_pd_loose', 'tl_sp_none_pd_compact', 'tl_sp_none_pd_tight', 'tl_sp_none_pd_none', ...
    'tl_decor_t1title', 'tl_decor_t3xlabel', 'tl_decor_t1ylabel', 'tl_decor_t2ylabel', ...
    'tl_decor_alllabels', 'tl_decor_Ltitle', 'tl_decor_Lsub', 'tl_decor_Lxlabel', 'tl_decor_Lylabel', ...
    'tl_decor_Lall', 'tl_decor_Ltitle20', 'tl_decor_Ltitle12n', 'tl_decor_data1000', ...
    'tl_decor_Lall_tight', 'tl_tile_reads'};
if any(strcmp(name, divs)) || strncmp(name, 'tl_flow_', 8)
    u9b_chkdiv(name, fn, 'ADR0403');
else
    u9b_chk(name, fn);
end
end

function c = tifont(fs)
close all force
f = figure('Visible', 'off', 'Position', [100 100 560 420]);
ax = axes(f);
ax.FontSize = fs;
c = {px4(ax.TightInset .* [560 420 560 420]), px4(ax.Position .* [560 420 560 420])};
end

function v = px4(v)
v = round(v * 1e4) / 1e4;
end

function c = tlspan()
close all force
f = figure('Visible', 'off', 'Position', [100 100 560 420]);
t = tiledlayout(f, 2, 2);
a1 = nexttile(t, [1 2]);
a2 = nexttile(t);
a3 = nexttile(t);
z = [560 420 560 420];
c = {px4(a1.Position .* z), px4(a2.Position .* z), px4(a3.Position .* z)};
end

function c = tlpartial()
close all force
f = figure('Visible', 'off', 'Position', [100 100 560 420]);
t = tiledlayout(f, 2, 3);
a1 = nexttile(t);
a4 = nexttile(t, 5);
z = [560 420 560 420];
c = {px4(t.Position .* z), px4(a1.Position .* z), px4(a4.Position .* z)};
end

function c = tlpadnone()
close all force
f = figure('Visible', 'off', 'Position', [100 100 560 420]);
t = tiledlayout(f, 1, 1, 'Padding', 'none');
nexttile(t);
c = {t.Padding, px4(t.Position .* [560 420 560 420])};
end

function c = tlreads()
close all force
f = figure('Visible', 'off', 'Position', [100 100 560 420]);
t = tiledlayout(f, 2, 2);
ax = nexttile(t, 4);
z = [560 420 560 420];
c = {ax.PositionConstraint, ax.Units, px4(ax.OuterPosition .* z), px4(ax.InnerPosition .* z), t.Units, t.PositionConstraint, px4(t.InnerPosition .* z)};
end

function c = tlflow(sz)
c = cell(1, 9);
for n = 1:9
    close all force
    f = figure('Visible', 'off', 'Position', [100 100 sz]);
    t = tiledlayout(f, 'flow');
    for k = 1:n
        nexttile(t);
    end
    c{n} = t.GridSize;
end
end

function c = boxgrid(ax)
c = {ax.Box, ax.XGrid, ax.YGrid, ax.ZGrid, ax.XMinorGrid, ax.View};
end

function ax = holdplot()
ax = axes;
hold on
plot(1:3);
end

function ax = subplotplot()
subplot(2, 2, 1);
plot(1:3);
ax = gca;
end

function ax = nexttileplot()
tiledlayout(2, 2);
nexttile;
plot(1:3);
ax = gca;
end

function ax = tlaxes()
t = tiledlayout(2, 2);
ax = axes(t);
end

function ax = yyax()
yyaxis left
ax = gca;
end

function ax = axesplot()
ax = axes;
plot(ax, 1:3);
end

function ax = clareset()
ax = axes;
ax.Box = 'on';
ax.XGrid = 'on';
cla reset
end

function ax = clanoreset()
ax = axes;
ax.Box = 'on';
ax.XGrid = 'on';
cla
end

function ax = conax(fn)
fn(peaks(5));
ax = gca;
end

function ax = cometax()
ax = axes;
comet(1:3);
end

function ax = replaced(first, second)
first();
second();
ax = gca;
end

function ax = heldbox(fn)
ax = axes;
ax.Box = 'on';
ax.XGrid = 'on';
hold on
fn();
end

function ax = heldboxoff(fn)
ax = axes;
hold on
fn();
end

function ax = boxoffplot()
plot(1:3);
box off
plot(1:3);
ax = gca;
end

function ax = subplotscatter()
subplot(1, 2, 1);
scatter(1:3, 1:3);
ax = gca;
end
