% record: -noFigureWindows
% Open items 354 and 360 (ADR 0395), the graphics leftovers of ADR 0382: the root's CurrentFigure
% written, what a replacing plot and cla reset put back on an axes, plot3's colour, view, grid and box,
% a 3-D line's sources, the tick rule's regime for spans too small for their size, a layout's Text and
% its Children, a text in a transform, and a histogram refused for a stairs face (probes p9ca-p9ci).
close all force

% --- the root's CurrentFigure (open item 360) ----------------------------------------------------------
f1 = figure('Visible', 'off');
f2 = figure('Visible', 'off');
u9b_chk('cf_start', @() isequal(gcf, f2));
set(groot, 'CurrentFigure', f1);
u9b_chk('cf_set', @() {isequal(gcf, f1), isequal(get(groot, 'CurrentFigure'), f1), f1.Visible, f2.Visible});
r = groot;
r.CurrentFigure = f2;
u9b_chk('cf_dot', @() isequal(gcf, f2));
set(0, 'CurrentFigure', f1);
u9b_chk('cf_zero', @() isequal(gcf, f1));
u9b_chk('cf_gca_follows', @() isequal(ancestor(gca, 'figure'), f1));
u9b_chk('cf_empty', @() setcf([]));
u9b_chk('cf_empty_count', @() numel(get(groot, 'Children')));
set(groot, 'CurrentFigure', f2);
ax = axes(f1);
u9b_chk('cf_axes', @() setcf(ax));
u9b_chk('cf_num', @() setcf(5.5));
u9b_chk('cf_text', @() setcf('x'));
f3 = figure('Visible', 'off');
delete(f3);
set(groot, 'CurrentFigure', f2);
u9b_chk('cf_deleted', @() setcf(f3));
u9b_chk('cf_still', @() isequal(gcf, f2));
u9b_chk('cf_gobjects', @() setcf(gobjects(0)));
u9b_chk('ro_screensize', @() set(groot, 'ScreenSize', [0 0 1 1]));
u9b_chk('ro_monitor', @() set(groot, 'MonitorPositions', [0 0 1 1]));
close all force
uf = uifigure('Visible', 'off');
f4 = figure('Visible', 'off');
set(groot, 'CurrentFigure', uf);
u9b_chk('cf_uifig', @() {isequal(get(groot, 'CurrentFigure'), uf), isequal(gcf, f4)});
close all force

% --- what a replacing plot and cla reset put back ------------------------------------------------------
props = {
    'Color', [1 0 0]
    'FontSize', 20
    'LineWidth', 3
    'FontName', 'Courier'
    'FontWeight', 'bold'
    'FontAngle', 'italic'
    'XColor', [1 0 0]
    'YColor', [0 1 0]
    'GridColor', [1 0 0]
    'GridAlpha', 0.5
    'GridLineStyle', '--'
    'XMinorTick', 'on'
    'TickDir', 'out'
    'TickLength', [0.05 0.05]
    'XLim', [0 10]
    'XScale', 'log'
    'XDir', 'reverse'
    'Layer', 'top'
    'ColorOrder', [1 0 0; 0 1 0]
    'LineStyleOrder', {'--'}
    'CLim', [0 5]
    'DataAspectRatio', [1 2 1]
    'View', [30 40]
    'Projection', 'perspective'
    'TitleFontSizeMultiplier', 2
    'LabelFontSizeMultiplier', 2
    'TitleFontWeight', 'normal'
    'XAxisLocation', 'top'
    'YAxisLocation', 'right'
    'Clipping', 'off'
    'HitTest', 'off'
    'PickableParts', 'none'
    'Tag', 'mine'
    'UserData', 7
    'Units', 'pixels'
    'XTick', [0 0.5 1]
    'XTickLabelRotation', 45
    'AmbientLightColor', [1 0 0]
    'ALim', [0 2]
    'ColorScale', 'log'
    'Visible', 'off'
    'HandleVisibility', 'callback'
    'Interruptible', 'off'
    'BusyAction', 'cancel'
    'TickLabelInterpreter', 'latex'
    'XLimitMethod', 'padded'
    'XTickLabel', {'a', 'b', 'c'}
    'XMinorGrid', 'on'
    'PositionConstraint', 'innerposition'
    'TitleHorizontalAlignment', 'left'
};
for k = 1:size(props, 1)
    name = props{k, 1};
    val = props{k, 2};
    f = figure('Visible', 'off');
    ax = axes(f);
    before = get(ax, name);
    set(ax, name, val);
    set1 = get(ax, name);
    plot(ax, 1:3);
    after = get(ax, name);
    set(ax, name, val);
    cla(ax, 'reset');
    reset = get(ax, name);
    fprintf('CHK|np_%s|%s %s|exact\n', name, tag(after, before, set1), tag(reset, before, set1));
    close(f);
end
% A fresh axes, plotted into, is what a replaced one is compared with: the default fonts, colours and
% widths are not this fixture's business.
rf = figure('Visible', 'off');
ref = axes(rf);
plot(ref, 1:3);
f = figure('Visible', 'off');
ax = axes(f);
title(ax, 'T', 'FontSize', 30, 'Color', 'r');
xlabel(ax, 'X', 'FontSize', 30);
plot(ax, 1:3);
u9b_chk('np_title', @() {ax.Title.String, fresh(ax.Title.FontSize, ref.Title.FontSize), fresh(ax.Title.Color, ref.Title.Color), fresh(ax.XLabel.FontSize, ref.XLabel.FontSize)});
ax.FontSize = 20;
plot(ax, 1:3);
u9b_chk('np_fs_title', @() {fresh(ax.FontSize, ref.FontSize), fresh(ax.Title.FontSize, ref.Title.FontSize), fresh(ax.XLabel.FontSize, ref.XLabel.FontSize)});
ax.XAxis.Color = [1 0 0];
ax.XAxis.FontSize = 25;
plot(ax, 1:3);
u9b_chk('np_ruler', @() {fresh(ax.XColor, ref.XColor), fresh(ax.XAxis.FontSize, ref.XAxis.FontSize)});
ax.Color = [1 0 0];
grid(ax, 'on');
axis(ax, [0 10 0 20]);
view(ax, 30, 40);
xlabel(ax, 'X', 'Color', 'r');
plot(ax, 1:3);
u9b_chk('np_verbs', @() {fresh(ax.Color, ref.Color), ax.XGrid, ax.XLim, ax.View, fresh(ax.XLabel.Color, ref.XLabel.Color), ax.XLabel.String});
ax.FontSize = 20;
hold(ax, 'on');
plot(ax, 1:3);
u9b_chk('np_held', @() ax.FontSize);
hold(ax, 'off');
plot(ax, 1:3);
u9b_chk('np_after_hold', @() fresh(ax.FontSize, ref.FontSize));
ax.FontSize = 20;
cla(ax);
u9b_chk('np_plain_cla', @() ax.FontSize);
plot(ax, 1:3);
u9b_chk('np_after_cla', @() fresh(ax.FontSize, ref.FontSize));
ax.FontSize = 20;
scatter(ax, 1:3, 1:3);
u9b_chk('np_scatter', @() fresh(ax.FontSize, ref.FontSize));
ax.FontSize = 20;
line(ax, 1:3, 1:3);
u9b_chk('np_line_keeps', @() ax.FontSize);
ax.FontSize = 20;
imagesc(ax, magic(3));
u9b_chk('np_imagesc', @() {fresh(ax.FontSize, ref.FontSize), ax.YDir});
ax.LineWidth = 2;
ax.FontSize = 15;
ax.Color = [0 0 1];
surf(ax, magic(3));
u9b_chk('np_surf', @() {fresh(ax.LineWidth, ref.LineWidth), fresh(ax.FontSize, ref.FontSize), fresh(ax.Color, ref.Color), ax.View});
ax.XLim = [0 100];
ax.XTick = [0 50 100];
plot(ax, 1:3);
u9b_chk('np_lim_tick', @() {ax.XLimMode, ax.XTickMode, ax.XLim});
ax.FontSize = 14;
ax.TitleFontSizeMultiplier = 2;
title(ax, 'Z');
plot(ax, 1:3);
u9b_chk('np_title_mult', @() {fresh(ax.FontSize, ref.FontSize), fresh(ax.Title.FontSize, ref.Title.FontSize), ax.Title.String});
ax.NextPlot = 'replacechildren';
ax.Color = [0 1 0];
plot(ax, 1:3);
u9b_chk('np_replacechildren', @() ax.Color);
close all force
f = figure('Visible', 'off');
ref = subplot(2, 1, 2);
plot(ref, 1:3);
ax = subplot(2, 1, 1);
ax.FontSize = 18;
ax.Color = 'y';
plot(1:3);
u9b_chk('np_subplot', @() {fresh(ax.FontSize, ref.FontSize), fresh(ax.Color, ref.Color), isequal(gca, ax)});
close all force
f = figure('Visible', 'off');
t = tiledlayout(f, 1, 2);
ax = nexttile(t);
ax.FontSize = 18;
plot(ax, 1:3);
ref = nexttile(t);
plot(ref, 1:3);
u9b_chk('np_tile', @() fresh(ax.FontSize, ref.FontSize));
close all force
rf = figure('Visible', 'off');
ref = axes(rf);
plot(ref, 1:3);
f = figure('Visible', 'off');
ax = axes(f, 'Color', 'r', 'FontSize', 15);
plot(ax, 1:3);
u9b_chk('np_ctor_opts', @() {fresh(ax.Color, ref.Color), fresh(ax.FontSize, ref.FontSize)});
close all force
f = figure('Visible', 'off');
set(f, 'defaultAxesColor', [0 1 1]);
ax = axes(f);
ax.Color = [1 0 0];
plot(ax, 1:3);
u9b_chk('np_figure_default', @() ax.Color);
close all force
set(groot, 'defaultAxesFontSize', 13);
f = figure('Visible', 'off');
ax = axes(f);
ax.FontSize = 20;
plot(ax, 1:3);
u9b_chk('np_root_default', @() ax.FontSize);
set(groot, 'defaultAxesFontSize', 'remove');
close all force
f = figure('Visible', 'off');
ax = axes(f);
plot(ax, 1:3);
ax.FontSize = 20;
ax.Color = 'g';
yyaxis(ax, 'right');
plot(ax, 1:3);
u9b_chk('np_yyaxis', @() {ax.FontSize, ax.Color});
close all force
f = uifigure('Visible', 'off');
ax = uiaxes(f);
ax.Color = [1 0 0];
ax.FontSize = 20;
plot(ax, 1:3);
u9b_chk('np_uiaxes', @() {ax.Color, ax.FontSize, ax.NextPlot});
close all force

% --- plot3 ---------------------------------------------------------------------------------------------
f = figure('Visible', 'off');
ax = axes(f);
hold(ax, 'on');
was = [char(ax.XGrid) char(ax.YGrid) char(ax.ZGrid) char(ax.Box)];
h = plot3(ax, 1:3, 1:3, 1:3);
u9b_chk('p3_held', @() {isequal(h.Color, ax.ColorOrder(1, :)), ax.View, isequal([char(ax.XGrid) char(ax.YGrid) char(ax.ZGrid) char(ax.Box)], was)});
h2 = plot3(ax, 1:3, 1:3, 1:3);
u9b_chk('p3_held2', @() isequal(h2.Color, ax.ColorOrder(2, :)));
u9b_chk('p3_sources', @() {h.ZDataSource, h.ZDataMode, h.XDataSource, h.XDataMode, h.YDataSource});
u9b_chk('p3_zsrc_set', @() setget(h, 'ZDataSource', 'zz'));
u9b_chk('p3_zmode_auto', @() setget(h, 'ZDataMode', 'auto'));
u9b_chk('p3_zmode_manual', @() setget(h, 'ZDataMode', 'manual'));
u9b_chk('p3_props_z', @() strjoin(intersect(properties(h), {'ZData', 'ZDataMode', 'ZDataSource'})', ' '));
u9b_chk('p3_color_get', @() isequal(get(h, 'Color'), ax.ColorOrder(1, :)));
h.Color = [1 0 0];
u9b_chk('p3_color_set', @() h.Color);
hold(ax, 'off');
cla(ax, 'reset');
h = plot3(ax, 1:3, 1:3, 1:3);
u9b_chk('p3_fresh', @() {isequal(h.Color, ax.ColorOrder(1, :)), ax.View, ax.XGrid, ax.Box});
cla(ax, 'reset');
h = plot(ax, 1:3, 1:3);
u9b_chk('p2_sources', @() {h.ZDataSource, h.ZDataMode, h.ZData});
u9b_chk('p3_cell', @() plot3(ax, {1}, 1, 1));
close all force

% --- spans too small for their size ------------------------------------------------------------------
% A fresh axes a case: R2025b's answer for a tiny span depends on what the axes showed before
% (an axes that showed a single value keeps its unit either side; probe p9cj).
for c = [2 3 5 7 10 0.5 1000 -5]
    for w = [0 4 10 100 1000 10000]
        s = [c c + w * eps(c)];
        f = figure('Visible', 'off');
        ax = axes(f);
        plot(ax, s, s);
        drawnow;
        fprintf('CHK|span_%g_%d|%s|exact\n', c, w, sprintf('%.15g ', ax.XLim));
        close(f);
    end
end
f = figure('Visible', 'off');
ax = axes(f);
for x = [0.009 0.7 0.3 0.35 6e-15 1e-14 9e-9 7e-10 3e-9 1.1e-16 4e-15 2e-15 3e-16 1.1e-15 1.5e-15]
    cla(ax);
    plot(ax, [0 x], [0 x]);
    drawnow;
    fprintf('CHK|zero_to_%g|%s|exact\n', x, sprintf('%.15g ', ax.XLim));
end
cla(ax, 'reset');
tr = hgtransform(ax);
tr.Matrix = makehgtform('zrotate', pi/4);
line(ax, [0 1], [0 1], 'Parent', tr);
drawnow;
u9b_chkdiv('ulp_rot45', @() [ax.XLim, ax.YLim], 'ADR0395');
cla(ax, 'reset');
tr = hgtransform(ax);
tr.Matrix = makehgtform('translate', [0.5 0 0]) * makehgtform('zrotate', pi/4);
line(ax, [0 1], [0 1], 'Parent', tr);
drawnow;
u9b_chkdiv('ulp_rot45_move', @() [ax.XLim, ax.YLim], 'ADR0395');
close all force

% --- a layout's Text, its Children, findall with a layout ----------------------------------------------
f = figure('Visible', 'off');
t = tiledlayout(f, 2, 2);
u9b_chkdiv('lt_children_class', @() class(t.Title.Children), 'ADR0395');
u9b_chk('lt_children_size', @() size(t.Title.Children));
u9b_chkdiv('lt_get_children_class', @() class(get(t.Title, 'Children')), 'ADR0395');
u9b_chkdiv('lt_children_isempty', @() {isempty(t.Title.Children), isa(t.Title.Children, 'matlab.graphics.Graphics')}, 'ADR0395');
u9b_chkdiv('lt_isnumeric', @() isnumeric(t.Title), 'ADR0395');
u9b_chkdiv('lt_isobject', @() isobject(t.Title), 'ADR0395');
u9b_chk('findall_layout', @() strjoin(sort(nomenus(findall(f)))', ' '));
nexttile(t);
u9b_chk('findall_layout_tile', @() strjoin(sort(nomenus(findall(f)))', ' '));
u9b_chk('findobj_layout_tile', @() numel(findobj(f)));
close all force

% --- a text in a transform, and a histogram refused for a stairs face ------------------------------------
f = figure('Visible', 'off');
ax = axes(f);
tr = hgtransform(ax);
u9b_chk('tx_tr', @() isequal(get(text(0.5, 0.5, 'hi', 'Parent', tr), 'Parent'), tr));
u9b_chk('tx_tr_ax', @() isequal(get(text(ax, 0.5, 0.5, 'hi', 'Parent', tr), 'Parent'), tr));
u9b_chk('tx_tr_count', @() {numel(tr.Children), numel(ax.Children)});
tx = text(ax, 1, 1, 'm');
tx.Parent = tr;
u9b_chk('tx_tr_set', @() {isequal(tx.Parent, tr), numel(tr.Children)});
cla(ax);
u9b_chk('st_refuse', @() histogram(ax, [1 2 2 3], 'DisplayStyle', 'stairs', 'FaceColor', 'r'));
u9b_chk('st_refuse_state', @() {numel(ax.Children), ax.Children(1).DisplayStyle, ax.Children(1).FaceColor, ax.Children(1).Values});
cla(ax);
u9b_chk('st_refuse2', @() histogram(ax, [1 2 2 3], 'FaceColor', 'r', 'DisplayStyle', 'stairs'));
u9b_chk('st_refuse2_state', @() {numel(ax.Children), ax.Children(1).DisplayStyle, ax.Children(1).FaceColor});
cla(ax);
h = histogram(ax, [1 2 2 3], 'DisplayStyle', 'stairs');
u9b_chk('st_set_refuse', @() set(h, 'FaceColor', 'r'));
u9b_chk('st_set_state', @() {numel(ax.Children), isvalid(h), h.FaceColor});
close all force

function v = setcf(x)
set(groot, 'CurrentFigure', x);
v = get(groot, 'CurrentFigure');
if isempty(v)
    v = 'empty';
else
    v = isa(v, 'matlab.ui.Figure');
end
end

function s = fresh(v, ref)
% Whether a replaced axes reads what a fresh one does.
if isequal(v, ref)
    s = 'fresh';
else
    s = 'kept';
end
end

function t = nomenus(h)
t = get(h, 'Type');
t = t(~strcmp(t, 'uimenu'));
end

function v = setget(h, name, value)
set(h, name, value);
v = get(h, name);
end

function s = tag(v, before, set1)
if isequal(v, before)
    s = 'reset';
elseif isequal(v, set1)
    s = 'kept';
else
    s = 'other';
end
end
