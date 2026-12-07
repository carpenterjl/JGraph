% record: -noFigureWindows
% Open item 372 (ADR 0409): a figure's CurrentAxes after subplot; the properties the plotting
% functions set on their axes (polar Box, log minor ticks, Layer); set(h) and fieldnames(h) of
% graphics handles; a tiled layout's Text objects (lane 11F's probes pa to ph). The one div row,
% setlist_axes, is LineStyleOrderIndex held read-only here (ADR 0073).
close all force

% --- subplot and a figure's CurrentAxes -----------------------------------------------------------------
f1 = figure('Visible', 'off');
f2 = figure('Visible', 'off');
s = subplot(2, 1, 1, 'Parent', f1);
s2 = subplot(2, 1, 2, 'Parent', f1);
u9b_chk('sp_parent', @() {isequal(gcf, f2), isequal(f1.CurrentAxes, s2), isempty(f2.CurrentAxes)});
subplot(s);
u9b_chk('sp_ax_other', @() {isequal(gcf, f2), isequal(f1.CurrentAxes, s), isempty(f2.CurrentAxes), numel(f2.Children)});
u9b_chk('sp_ax_gca', @() {isequal(gca, s), isequal(gcf, f1), numel(f2.Children)});
close all force
f1 = figure('Visible', 'off');
a = subplot(2, 2, 1);
b = subplot(2, 2, 2);
c = subplot(2, 2, 1);
u9b_chk('sp_again', @() {isequal(a, c), isequal(gca, a), isequal(f1.CurrentAxes, a), numel(f1.Children)});
d = subplot(2, 2, 2);
u9b_chk('sp_again2', @() {isequal(b, d), isequal(gca, b), numel(f1.Children)});
subplot(a);
u9b_chk('sp_ax_same', @() {isequal(gca, a), isequal(f1.CurrentAxes, a)});
f2 = figure('Visible', 'off');
subplot(b);
u9b_chk('sp_ax_other2', @() {isequal(gcf, f2), isequal(f1.CurrentAxes, b), isempty(f2.CurrentAxes)});
e = subplot(2, 2, 3, 'Parent', f1);
u9b_chk('sp_new_parent', @() {isequal(gcf, f2), isequal(f1.CurrentAxes, e)});
g = subplot(2, 2, 1, 'Parent', f1);
u9b_chk('sp_again_parent', @() {isequal(g, a), isequal(gcf, f2), isequal(f1.CurrentAxes, a), numel(f1.Children)});
figure(f1);
u9b_chk('sp_figure_back', @() {isequal(gca, a), isequal(gcf, f1)});
subplot(2, 2, 4);
u9b_chk('sp_fourth', @() {numel(f1.Children), isequal(gca, f1.CurrentAxes)});
axes(b);
u9b_chk('sp_axes_b', @() {isequal(gca, b), isequal(f1.CurrentAxes, b)});
close all force
f1 = figure('Visible', 'off');
a = subplot(2, 1, 1);
b = subplot(1, 1, 1);
u9b_chk('sp_overlap', @() {isvalid(a), numel(f1.Children), isequal(gca, b)});
close all force

% --- what the plotting functions set on their axes ------------------------------------------------------
props = {'Box', 'XMinorTick', 'YMinorTick', 'ZMinorTick', 'XMinorGrid', 'YMinorGrid', 'Layer', 'XScale', ...
    'YScale', 'XGrid', 'YGrid', 'ZGrid', 'XLimitMethod', 'YDir', 'DataAspectRatioMode', 'View'};
makers = {
    'plot', @() plot(1:3)
    'loglog', @() loglog(1:10, 1:10)
    'semilogx', @() semilogx(1:10, 1:10)
    'semilogy', @() semilogy(1:10, 1:10)
    'contour', @() contour(peaks(5))
    'contourf', @() contourf(peaks(5))
    'contour3', @() contour3(peaks(5))
    'imagesc', @() imagesc(magic(3))
    'image', @() image(magic(3))
    'pcolor', @() pcolor(peaks(5))
    'bar', @() bar(1:3)
    'barh', @() barh(1:3)
    'histogram', @() histogram([1 2 2 3 3 3])
    'histogram2', @() histogram2([1 2 2 3], [1 1 2 3])
    'area', @() area(1:3)
    'stairs', @() stairs(1:3)
    'stem', @() stem(1:3)
    'errorbar', @() errorbar(1:3, [1 1 1])
    'scatter', @() scatter(1:3, 1:3)
    'fill', @() fill([0 1 1], [0 0 1], 'r')
    'patch', @() patch([0 1 1], [0 0 1], 'r')
    'quiver', @() quiver(1:3, 1:3, 1:3, 1:3)
    'feather', @() feather([1 2 3] + 1i)
    'pie', @() pie([1 2 3])
    'fplot', @() fplot(@sin)
    'fimplicit', @() fimplicit(@(x, y) x.^2 + y.^2 - 1)
    'fcontour', @() fcontour(@(x, y) x.^2 + y.^2)
    'surf', @() surf(peaks(5))
    'mesh', @() mesh(peaks(5))
    'plot3', @() plot3(1:3, 1:3, 1:3)
    'line', @() line(1:2, 1:2)
    'spy', @() spy(eye(4))
    'imshow', @() imshow(magic(3), [])
    'text', @() text(0.5, 0.5, 'x')
    'rectangle', @() rectangle
    };
for i = 1:size(makers, 1)
    close all force
    figure('Visible', 'off');
    makers{i, 2}();
    ax = gca;
    u9b_chk(['mk_' makers{i, 1}], @() get(ax, props));
end
close all force
figure('Visible', 'off');
polarplot(1:3, 1:3);
u9b_chk('polarplot_box', @() {gca().Box, gca().RMinorTick, gca().ThetaMinorTick, gca().RGrid, gca().ThetaGrid, gca().Layer, gca().RMinorGrid});
pax = gca;
pax.Box = 'off';
polarplot(1:3, 1:3);
u9b_chk('polarplot_rebox', @() pax.Box);
polarscatter(1:3, 1:3);
u9b_chk('polarscatter_after', @() pax.Box);
close all force
figure('Visible', 'off');
pax = polaraxes;
u9b_chk('polaraxes_box', @() {pax.Box, pax.RMinorTick, pax.ThetaMinorTick, pax.RGrid, pax.ThetaGrid, pax.Layer});
polarscatter(1:3, 1:3);
u9b_chk('polarscatter_into', @() {pax.Box, pax.RGrid});
hold on; polarplot(1:3, 1:3);
u9b_chk('polarplot_held', @() pax.Box);
close all force
figure('Visible', 'off');
polarhistogram([0.1 0.2 0.2 0.3 1 2]);
u9b_chk('polarhistogram_box', @() {gca().Box, gca().RGrid});
close all force
figure('Visible', 'off');
polarscatter(1:3, 1:3);
u9b_chk('polarscatter_box', @() {gca().Box, gca().RGrid});
close all force
figure('Visible', 'off');
plot(1:3); hold on; loglog(1:10, 1:10);
u9b_chk('hold_loglog', @() {gca().XScale, gca().XMinorTick, gca().YMinorTick, gca().Box});
hold off; loglog(1:10, 1:10);
u9b_chk('holdoff_loglog', @() {gca().XScale, gca().XMinorTick, gca().YMinorTick});
set(gca, 'XMinorTick', 'off');
loglog(1:10, 1:10);
u9b_chk('loglog_again', @() {gca().XMinorTick, gca().YMinorTick});
semilogy(1:10);
u9b_chk('semilogy_on_loglog', @() {gca().XScale, gca().XMinorTick, gca().YMinorTick});
plot(1:3);
u9b_chk('plot_after_loglog', @() {gca().XScale, gca().XMinorTick, gca().YMinorTick});
semilogx(1:3);
u9b_chk('semilogx_after', @() {gca().XScale, gca().YScale, gca().XMinorTick, gca().YMinorTick});
semilogy(1:3);
u9b_chk('semilogy_after', @() {gca().XScale, gca().YScale, gca().XMinorTick, gca().YMinorTick});
close all force
figure('Visible', 'off');
semilogx(1:10); hold on; semilogy(1:10);
u9b_chk('semilogx_held_semilogy', @() {gca().XScale, gca().YScale, gca().XMinorTick, gca().YMinorTick});
close all force
figure('Visible', 'off');
hold on; loglog(1:10, 1:10);
u9b_chk('hold_first_loglog', @() {gca().XScale, gca().XMinorTick});
close all force
figure('Visible', 'off');
ax = axes; set(ax, 'XMinorTick', 'off'); hold on; semilogx(1:10, 1:10);
u9b_chk('hold_semilogx', @() {ax.XScale, ax.XMinorTick, ax.YMinorTick});
close all force
figure('Visible', 'off');
ax = axes('XScale', 'log');
u9b_chk('axes_log', @() {ax.XMinorTick, ax.YMinorTick});
ax.YScale = 'log';
u9b_chk('axes_log2', @() {ax.XMinorTick, ax.YMinorTick});
ax.XScale = 'linear';
u9b_chk('axes_linear', @() {ax.XMinorTick, ax.YMinorTick});
ax.XMinorTick = 'on';
ax.XScale = 'log';
ax.XScale = 'linear';
u9b_chk('axes_linear_again', @() ax.XMinorTick);
ax.XScale = 'log';
ax.XMinorTick = 'off';
ax.XScale = 'log';
u9b_chk('axes_same_scale', @() ax.XMinorTick);
ax.ZScale = 'log';
u9b_chk('axes_zscale', @() ax.ZMinorTick);
cla(ax, 'reset');
u9b_chk('axes_reset', @() {ax.XMinorTick, ax.XScale});
ax.XAxis.Scale = 'log';
u9b_chk('ruler_scale', @() {ax.XMinorTick, ax.XAxis.MinorTick});
set(ax, 'YScale', 'log');
u9b_chk('set_scale', @() ax.YMinorTick);
close all force
figure('Visible', 'off');
ax = axes('XScale', 'log', 'XMinorTick', 'off');
u9b_chk('axes_pairs_scale_first', @() ax.XMinorTick);
ax = axes(gcf, 'XMinorTick', 'off', 'XScale', 'log');
u9b_chk('axes_pairs_scale_last', @() ax.XMinorTick);
close all force
figure('Visible', 'off');
ax = axes; loglog(ax, 1:10, 1:10);
u9b_chk('loglog_ax', @() {ax.XMinorTick, ax.YMinorTick, ax.XMinorGrid, ax.Box, ax.XGrid});
hold on; plot(ax, 1:3);
u9b_chk('loglog_hold_plot', @() {ax.XMinorTick, ax.XScale});
close all force
figure('Visible', 'off');
ax = axes('NextPlot', 'replacechildren'); contour(peaks(5));
u9b_chk('contour_replacechildren', @() {ax.Layer, ax.XLimitMethod});
loglog(1:10, 1:10);
u9b_chk('loglog_replacechildren', @() {ax.XScale, ax.XMinorTick});
close all force
figure('Visible', 'off');
plot(1:3); hold on; contour(peaks(5));
u9b_chk('hold_contour', @() {gca().Layer, gca().Box, gca().XLimitMethod});
hold off; contour(peaks(5));
u9b_chk('holdoff_contour', @() {gca().Layer, gca().XLimitMethod, gca().YLimitMethod, gca().ZLimitMethod});
set(gca, 'Layer', 'bottom');
contour(peaks(5));
u9b_chk('contour_relayer', @() gca().Layer);
plot(1:3);
u9b_chk('plot_after_contour', @() {gca().Layer, gca().XLimitMethod});
close all force
figure('Visible', 'off');
contourf(peaks(5)); hold on; plot(1:3);
u9b_chk('contourf_hold_plot', @() {gca().Layer, gca().Box});
close all force
figure('Visible', 'off');
plot(1:3); hold on; fplot(@sin);
u9b_chk('held_fplot', @() {gca().XLimitMethod, gca().YLimitMethod});
close all force
figure('Visible', 'off');
plot(1:3); hold on; spy(eye(3));
u9b_chk('held_spy', @() {gca().YDir, gca().Box});
close all force
figure('Visible', 'off');
imagesc(magic(3));
u9b_chk('imagesc_extra', @() {gca().Layer, gca().YDir, gca().XLimMode, gca().DataAspectRatioMode});
close all force
figure('Visible', 'off');
plot(1:3); hold on; imagesc(magic(3));
u9b_chk('held_imagesc', @() {gca().Layer, gca().YDir});
close all force

% --- a figure's CurrentAxes and the figure properties set(h) lists --------------------------------------
f1 = figure('Visible', 'off');
a1 = axes(f1); a2 = axes(f1);
f2 = figure('Visible', 'off');
b1 = axes(f2);
set(f1, 'CurrentAxes', a1);
u9b_chk('ca_set_other', @() {isequal(gcf, f2), isequal(gca, b1), isequal(f1.CurrentAxes, a1)});
figure(f1);
u9b_chk('ca_figure_back', @() {isequal(gca, a1), isequal(f1.CurrentAxes, a1)});
f1.CurrentAxes = a2;
u9b_chk('ca_set_current', @() {isequal(gca, a2), isequal(gcf, f1)});
u9b_try('ca_not_child', f1, 'CurrentAxes', b1);
set(f1, 'CurrentAxes', []);
u9b_chk('ca_empty', @() {isequal(f1.CurrentAxes, a2), isequal(gca, a2)});
u9b_try('ca_not_handle', f1, 'CurrentAxes', 5);
a3 = axes(f2);
u9b_chk('ca_new_axes', @() {isequal(gcf, f1), isequal(f2.CurrentAxes, a3)});
close all force
f = figure('Visible', 'off');
ax = axes(f);
ln = plot(ax, 1:3);
set(f, 'CurrentObject', ln);
u9b_chk('co_set', @() {isequal(f.CurrentObject, ln), isequal(gco, ln)});
set(f, 'CurrentObject', []);
u9b_chk('co_empty', @() isempty(f.CurrentObject));
set(f, 'CurrentPoint', [10 20]);
u9b_chk('cp_set', @() f.CurrentPoint);
u9b_try('cp_bad', f, 'CurrentPoint', [1 2 3]);
set(f, 'PointerShapeHotSpot', [3 4]);
u9b_chk('ps_hotspot', @() f.PointerShapeHotSpot);
u9b_try('ps_hotspot_bad', f, 'PointerShapeHotSpot', [1 2 3]);
set(f, 'PointerShapeCData', ones(16));
u9b_chk('ps_cdata', @() {size(f.PointerShapeCData), f.PointerShapeCData(1)});
u9b_try('ps_cdata_bad', f, 'PointerShapeCData', ones(3));
set(f, 'PointerShapeCData', 2 * ones(32));
u9b_chk('ps_cdata_32', @() {size(f.PointerShapeCData), f.PointerShapeCData(end)});
u9b_try('nsi_read_only', ax, 'NextSeriesIndex', 2);
close all force

% --- set(h) and fieldnames(h) ---------------------------------------------------------------------------
f = figure('Visible', 'off');
ax = axes(f);
ln = plot(ax, 1:3);
uc = uicontrol(f, 'Style', 'pushbutton');
objs = {'figure', f; 'axes', ax; 'line', ln; 'uicontrol', uc};
for i = 1:size(objs, 1)
    h = objs{i, 2};
    u9b_chk(['fn_' objs{i, 1}], @() strjoin(fieldnames(h)', ','));
    if strcmp(objs{i, 1}, 'axes')
        u9b_chkdiv(['setlist_' objs{i, 1}], @() strjoin(fieldnames(set(h))', ','), 'ADR0409');
    else
        u9b_chk(['setlist_' objs{i, 1}], @() strjoin(fieldnames(set(h))', ','));
    end
    u9b_chk(['getlist_' objs{i, 1}], @() strjoin(fieldnames(get(h))', ','));
end
u9b_chk('set_values', @() {subsref(set(ln), substruct('.', 'LineStyle')), size(subsref(set(ln), substruct('.', 'Color'))), size(subsref(set(ln), substruct('.', 'Visible')))});
u9b_chk('fn_hidden', @() {any(strcmp(fieldnames(ax), 'LooseInset')), any(strcmp(fieldnames(ax), 'XLimSpec'))});
u9b_chk('fn_array', @() numel(fieldnames([ln; ln])));
u9b_chk('fn_root', @() strjoin(fieldnames(groot)', ','));
u9b_chk('fn_full', @() numel(fieldnames(ax, '-full')));
u9b_chk('fn_properties', @() isequal(fieldnames(ax), properties(ax)));
u9b_chk('fn_class', @() {class(fieldnames(f)), size(fieldnames(f), 2)});
delete(ln);
u9b_chk('fn_deleted', @() numel(fieldnames(ln)));
close all force


% --- a tiled layout's Text ------------------------------------------------------------------------------
f = figure('Visible', 'off');
t = tiledlayout(f, 2, 2);
u9b_chk('lt_class', @() {isa(t.Title, 'matlab.graphics.layout.Text'), isa(t.Subtitle, 'matlab.graphics.layout.Text'), isa(t.XLabel, 'matlab.graphics.layout.Text'), isa(t.YLabel, 'matlab.graphics.layout.Text')});
u9b_chk('lt_title', @() {t.Title.String, t.Title.Visible, t.Title.FontSize, t.Title.FontWeight, t.Title.Color, t.Title.Interpreter, t.Title.FontName, t.Title.HorizontalAlignment});
u9b_chk('lt_subtitle', @() {t.Subtitle.String, t.Subtitle.FontSize, t.Subtitle.FontWeight, t.Subtitle.Color});
u9b_chk('lt_xlabel', @() {t.XLabel.String, t.XLabel.FontSize, t.XLabel.FontWeight, t.XLabel.Rotation});
u9b_chk('lt_ylabel', @() {t.YLabel.String, t.YLabel.FontSize, t.YLabel.FontWeight, t.YLabel.Rotation});
u9b_chk('lt_parent', @() {class(t.Title.Parent), isequal(t.Title.Parent, t), t.Title.Type});
u9b_chk('lt_isgraphics', @() {isgraphics(t.Title), ishghandle(t.Title), isvalid(t.Title)});
u9b_chk('lt_fn', @() strjoin(fieldnames(t.Title)', ','));
u9b_chk('lt_setlist', @() strjoin(fieldnames(set(t.Title))', ','));
title(t, 'Big');
u9b_chk('lt_title_after', @() {t.Title.String, t.Title.FontSize, t.Title.FontWeight});
tt = title(t, 'Big2', 'FontSize', 20);
u9b_chk('lt_title_ret', @() {isa(tt, 'matlab.graphics.layout.Text'), isequal(tt, t.Title), tt.String, tt.FontSize});
st = subtitle(t, 'Sub');
u9b_chk('lt_sub_ret', @() {isa(st, 'matlab.graphics.layout.Text'), isequal(st, t.Subtitle), st.String, st.FontSize, st.FontWeight});
xl = xlabel(t, 'XX');
u9b_chk('lt_xl_ret', @() {isa(xl, 'matlab.graphics.layout.Text'), isequal(xl, t.XLabel), xl.String, xl.FontSize});
yl = ylabel(t, 'YY');
u9b_chk('lt_yl_ret', @() {isa(yl, 'matlab.graphics.layout.Text'), yl.String, yl.FontSize, yl.Rotation});
t.Title.String = 'Set';
u9b_chk('lt_set_string', @() t.Title.String);
set(t.Title, 'Color', [1 0 0], 'FontWeight', 'normal');
u9b_chk('lt_set_color', @() {get(t.Title, 'Color'), get(t.Title, 'FontWeight')});
t.Title.FontSize = 11;
u9b_chk('lt_set_fontsize', @() t.Title.FontSize);
u9b_chk('lt_position', @() t.Title.Position);
u9b_try_set372 = @() set(t, 'Title', 'abc');
u9b_chk('lt_assign', u9b_try_set372);
h = t.Title;
delete(h);
u9b_chk('lt_deleted', @() {isvalid(h), isa(t.Title, 'matlab.graphics.layout.Text'), isvalid(t.Title)});
close all force
