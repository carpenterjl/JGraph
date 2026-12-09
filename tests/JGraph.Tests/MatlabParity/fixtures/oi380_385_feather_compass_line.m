% record: -noFigureWindows
% Open items 380 and 385 (ADR 0419, lane 12C): feather and compass take one real argument as R2025b's
% feather.m and compass.m do; a MATLAB-dialect compass draws through polar.m into Cartesian axes (the
% circles, spokes and labels as primitive lines, text and a patch, the axes hidden); line() makes a
% matlab.graphics.primitive.Line with its own names, defaults and colour rule, and leaves the axes'
% NextPlot alone; ind2rgb reads a char plane from its codes plus one.
close all force

% --- feather with one real argument ----------------------------------------------------------------------
f = figure('Visible', 'off');
h = feather(1:3);
u9b_chk('fr_size', @() size(h));
u9b_chk('fr_isa', @() {isa(h, 'matlab.graphics.chart.primitive.Line'), get(h(1), 'Type')});
u9b_chk('fr_x1', @() round(h(1).XData * 1e6) / 1e6);
u9b_chk('fr_y1', @() round(h(1).YData * 1e6) / 1e6);
u9b_chk('fr_x3', @() round(h(3).XData * 1e6) / 1e6);
u9b_chk('fr_base', @() {h(4).XData, h(4).YData});
u9b_chk('fr_seats', @() [h.SeriesIndex]);
u9b_chk('fr_lims', @() {gca().XLim, gca().YLim});
close all force
f = figure('Visible', 'off');
h = feather([1; -2]);
u9b_chk('fr_col', @() {size(h), round(h(2).XData * 1e6) / 1e6, h(3).XData});
close all force
f = figure('Visible', 'off');
u9b_chk('fr_spec', @() get(feather([1 2], 'r'), 'Color'));
u9b_chk('fr_nv', @() get(feather([1 2], 'LineWidth', 2), 'LineWidth'));
u9b_chk('fr_spec_nv', @() get(feather([1 2], 'r:', 'LineWidth', 2), {'LineWidth', 'LineStyle'}));
u9b_chk('fr_int', @() size(feather(int8([1 2]))));
u9b_chk('fr_logical', @() size(feather([true false])));
u9b_chk('fr_empty', @() size(feather([])));
u9b_chk('fr_char', @() feather('ab'));
u9b_chk('fr_scalar', @() {get(feather(2), 'XData')});
u9b_chk('fr_matrix', @() size(feather([1 2; 3 4])));
u9b_chk('fr_two', @() size(feather([1 2], [3 4])));
close all force
f = figure('Visible', 'off');
ax = axes(f);
h = feather(ax, [1 -1]);
u9b_chk('fr_axes', @() {size(h), isequal(h(1).Parent, ax)});
close all force

% --- compass with one real argument ----------------------------------------------------------------------
f = figure('Visible', 'off');
c = compass(1:3);
u9b_chk('cr_size', @() size(c));
u9b_chk('cr_isa', @() {isa(c, 'matlab.graphics.chart.primitive.Line'), get(c(1), 'Type')});
u9b_chk('cr_x2', @() round(c(2).XData * 1e6) / 1e6);
u9b_chk('cr_y2', @() round(c(2).YData * 1e6) / 1e6);
u9b_chk('cr_seats', @() [c.SeriesIndex]);
close all force
f = figure('Visible', 'off');
c = compass([1 2], 'r');
u9b_chk('cr_spec', @() {size(c), c(1).Color, c(2).Color});
close all force
f = figure('Visible', 'off');
u9b_chk('cr_nv', @() compass([1 2], 'LineWidth', 2));
close all force
f = figure('Visible', 'off');
u9b_chk('cr_scalar', @() {size(compass(5)), round(get(compass(5), 'XData') * 1e6) / 1e6});
close all force
f = figure('Visible', 'off');
u9b_chk('cr_int', @() size(compass(int8([1 2]))));
close all force
f = figure('Visible', 'off');
u9b_chk('cr_logical', @() size(compass([true true])));
close all force
f = figure('Visible', 'off');
u9b_chk('cr_char', @() size(compass('ab')));
close all force
f = figure('Visible', 'off');
u9b_chk('cr_empty', @() size(compass([])));
close all force
f = figure('Visible', 'off');
u9b_chk('cr_none', @() compass());
u9b_chk('cr_five', @() compass(1, 2, 'r', 4, 5));
u9b_chk('cr_three', @() size(compass([1 2], [3 4], 'g')));
close all force

% --- compass draws in Cartesian axes as polar.m does -----------------------------------------------------
f = figure('Visible', 'off');
c = compass(1:3);
ax = gca;
u9b_chk('cx_axes', @() {isa(ax, 'matlab.graphics.axis.Axes'), ax.Type});
u9b_chk('cx_lims', @() {ax.XLim, round(ax.YLim * 1e6) / 1e6, ax.XLimMode, ax.YLimMode});
u9b_chk('cx_dar', @() {ax.DataAspectRatio, ax.DataAspectRatioMode, ax.PlotBoxAspectRatioMode});
u9b_chk('cx_vis', @() {ax.Visible, ax.XLabel.Visible, ax.YLabel.Visible, ax.NextPlot, ishold(ax)});
u9b_chk('cx_view', @() ax.View);
u9b_chk('cx_kids', @() numel(ax.Children));
k = allchild(ax);
u9b_chk('cx_allkids', @() numel(k));
u9b_chk('cx_types', @() strjoin(get(k, 'Type'), ','));
u9b_chk('cx_hv', @() strjoin(get(k, 'HandleVisibility'), ','));
u9b_chk('cx_prim', @() arrayfun(@(o) isa(o, 'matlab.graphics.primitive.Line'), k(strcmp(get(k, 'Type'), 'line')))');
t = k(strcmp(get(k, 'Type'), 'text'));
u9b_chk('cx_texts', @() strjoin(get(t, 'String'), '/'));
u9b_chk('cx_textpos', @() round(cell2mat(get(t, 'Position')) * 1e4) / 1e4);
u9b_chk('cx_textha', @() strjoin(get(t, 'HorizontalAlignment'), ','));
u9b_chk('cx_textva', @() strjoin(get(t, 'VerticalAlignment'), ','));
u9b_chk('cx_textfont', @() {t(1).FontSize, t(1).Units, t(end).FontSize});
g = k(strcmp(get(k, 'Type'), 'line') & strcmp(get(k, 'HandleVisibility'), 'off'));
u9b_chk('cx_gridn', @() numel(g));
u9b_chk('cx_gridls', @() strjoin(get(g, 'LineStyle'), ','));
u9b_chk('cx_gridcolor', @() round(cell2mat(get(g, 'Color')) * 1e4) / 1e4);
u9b_chk('cx_gridwidth', @() cell2mat(get(g, 'LineWidth'))');
u9b_chk('cx_gridpts', @() cellfun(@numel, get(g, 'XData'))');
u9b_chk('cx_gridsi', @() strjoin(cellfun(@char, get(g, 'SeriesIndex'), 'UniformOutput', false), ','));
u9b_chk('cx_spoke1', @() {round(g(1).XData * 1e4) / 1e4, round(g(1).YData * 1e4) / 1e4});
u9b_chk('cx_circle', @() {round(max(g(end).XData) * 1e4) / 1e4, round(g(end).XData(1:3) * 1e4) / 1e4, round(g(end).YData(26) * 1e4) / 1e4});
p = k(strcmp(get(k, 'Type'), 'patch'));
u9b_chkdiv('cx_patch', @() {p.FaceColor, round(p.EdgeColor * 1e4) / 1e4, numel(p.XData), round(max(p.XData) * 1e4) / 1e4, p.HandleVisibility}, 'ADR0419');
u9b_chkdiv('cx_lines', @() {round(c(3).XData * 1e4) / 1e4, round(c(3).YData * 1e4) / 1e4, c(1).LineWidth}, 'ADR0419');
close all force
f = figure('Visible', 'off');
c = compass([0.3 0.1], [0.2 0]);
ax = gca;
t = findall(ax, 'Type', 'text', 'HandleVisibility', 'off', 'VerticalAlignment', 'bottom', 'HorizontalAlignment', 'left');
u9b_chk('cx_small', @() {strjoin(get(t, 'String'), '/'), round(ax.XLim * 1e6) / 1e6, round(ax.YLim * 1e6) / 1e6});
close all force
f = figure('Visible', 'off');
c = compass([30 -12], [45 7]);
ax = gca;
t = findall(ax, 'Type', 'text', 'HandleVisibility', 'off', 'VerticalAlignment', 'bottom', 'HorizontalAlignment', 'left');
u9b_chk('cx_big', @() {strjoin(get(t, 'String'), '/'), ax.XLim, round(ax.YLim * 1e6) / 1e6});
close all force
f = figure('Visible', 'off');
c = compass([1 2], [0 0]);
ax = gca;
t = findall(ax, 'Type', 'text', 'HandleVisibility', 'off', 'VerticalAlignment', 'bottom', 'HorizontalAlignment', 'left');
u9b_chk('cx_two', @() {strjoin(get(t, 'String'), '/'), ax.XLim, round(ax.YLim * 1e6) / 1e6});
close all force
f = figure('Visible', 'off');
c = compass([3 4], [4 -3]);
ax = gca;
t = findall(ax, 'Type', 'text', 'HandleVisibility', 'off', 'VerticalAlignment', 'bottom', 'HorizontalAlignment', 'left');
u9b_chk('cx_five', @() {strjoin(get(t, 'String'), '/'), ax.XLim, round(ax.YLim * 1e6) / 1e6});
close all force
f = figure('Visible', 'off');
c = compass(7, 0);
ax = gca;
t = findall(ax, 'Type', 'text', 'HandleVisibility', 'off', 'VerticalAlignment', 'bottom', 'HorizontalAlignment', 'left');
u9b_chk('cx_seven', @() {strjoin(get(t, 'String'), '/'), ax.XLim, round(ax.YLim * 1e6) / 1e6});
close all force
f = figure('Visible', 'off');
plot(1:3);
hold on
c = compass([1 2], [1 -1]);
ax = gca;
u9b_chk('cx_hold', @() {numel(ax.Children), numel(allchild(ax)), ax.Visible, ax.XLim, ax.DataAspectRatioMode, ishold(ax)});
close all force
f = figure('Visible', 'off');
ax2 = axes(f);
ax2.GridLineStyle = ':';
c = compass(ax2, [1 2], [1 1]);
u9b_chkdiv('cx_ax', @() {isequal(c(1).Parent, ax2), ax2.Visible, ax2.GridLineStyle}, 'ADR0419');
plot(ax2, 1:3);
u9b_chk('cx_replot', @() {ax2.Visible, ax2.DataAspectRatioMode, numel(allchild(ax2)), ax2.XLimMode, ax2.XLim});
close all force
f = figure('Visible', 'off');
c = compass([1 -1], [1 1], 'r--');
u9b_chkdiv('cx_spec', @() {c(1).Color, c(1).LineStyle, [c.SeriesIndex]}, 'ADR0419');
close all force
f = figure('Visible', 'off');
c = compass([1 2], [1 -1]);
ax = gca;
u9b_chk('cx_next', @() {[c.SeriesIndex], ax.ColorOrderIndex});
close all force

% --- line() is a primitive line --------------------------------------------------------------------------
f = figure('Visible', 'off');
l = line();
u9b_chk('ln_isa', @() {isa(l, 'matlab.graphics.primitive.Line'), isa(l, 'matlab.graphics.chart.primitive.Line'), l.Type, isgraphics(l, 'line')});
u9b_chk('ln_xyz', @() {l.XData, l.YData, l.ZData});
u9b_chkdiv('ln_look', @() {l.Color, l.LineStyle, l.LineWidth, l.Marker, l.SeriesIndex, l.ColorMode}, 'ADR0419');
u9b_chk('ln_fields', @() strjoin(fieldnames(l)', ','));
u9b_chk('ln_get', @() strjoin(fieldnames(get(l))', ','));
u9b_chk('ln_set', @() strjoin(fieldnames(set(l))', ','));
u9b_chk('ln_props', @() strjoin(properties(l)', ','));
u9b_chk('ln_isprop', @() {isprop(l, 'XDataMode'), isprop(l, 'SourceTable'), isprop(l, 'DataTipTemplate'), isprop(l, 'SeriesIndex')});
u9b_chk('ln_axes', @() {numel(f.Children), isa(f.Children, 'matlab.graphics.axis.Axes')});
l2 = line();
u9b_chkdiv('ln_bare2', @() {l2.SeriesIndex, l2.Color}, 'ADR0419');
l3 = line([0 1], [1 0]);
u9b_chkdiv('ln_after_bare', @() {l3.SeriesIndex, l3.Color, l3.ColorMode}, 'ADR0419');
l4 = line('XData', [0 1], 'YData', [1 2]);
u9b_chk('ln_nv', @() {l4.SeriesIndex, l4.XData, l4.YData});
u9b_chkdiv('ln_xonly', @() oi380_xonly(), 'ADR0419');
close all force
f = figure('Visible', 'off');
plot(1:3);
l = line([1 2], [3 4]);
ax = gca;
u9b_chk('ln_kept', @() {numel(ax.Children), isa(l, 'matlab.graphics.primitive.Line'), ax.NextPlot, ishold(ax)});
u9b_chkdiv('ln_seat', @() {l.Color, l.SeriesIndex, l.ColorMode}, 'ADR0419');
l2 = line([1 2], [3 5]);
u9b_chkdiv('ln_seat2', @() {l2.Color, l2.SeriesIndex}, 'ADR0419');
p2 = plot(1:2);
u9b_chk('ln_replot', @() {numel(ax.Children), isvalid(l), p2.SeriesIndex});
close all force
f = figure('Visible', 'off');
l = line([1 2; 3 4], [5 6; 7 8]);
u9b_chk('ln_matrix', @() {size(l), l(1).XData, l(2).XData, l(1).YData, [l.SeriesIndex]});
u9b_chk('ln_matrix_isa', @() isa(l, 'matlab.graphics.primitive.Line'));
u9b_chk('ln_vecmat', @() get(line([1 2], [1 2; 3 4]), 'YData'));
u9b_chk('ln_matvec', @() get(line([1 2; 3 4], [5 6]), 'XData'));
u9b_chk('ln_rowcol', @() size(line([1 2 3], [4; 5; 6])));
u9b_chk('ln_mat3', @() get(line([1 2; 3 4], [5 6; 7 8], [1 1; 2 2]), 'ZData'));
u9b_chk('ln_scalar', @() {get(line(1, 2), 'XData'), get(line(1, 2), 'YData')});
u9b_chk('ln_empty', @() size(line([], [])));
close all force
f = figure('Visible', 'off');
ax = axes(f);
l = line(ax, [1 2], [3 4], 'Color', 'r');
u9b_chk('ln_axes_arg', @() {isa(l, 'matlab.graphics.primitive.Line'), l.Color, isequal(l.Parent, ax), l.SeriesIndex, l.ColorMode});
l = line([1 2], [3 4]);
u9b_chk('ln_after_given', @() l.SeriesIndex);
l = line('XData', [1 2], 'YData', [5 6], 'LineWidth', 2, 'Parent', ax);
u9b_chk('ln_nv_parent', @() {isa(l, 'matlab.graphics.primitive.Line'), l.XData, l.YData, l.LineWidth});
l = line([1 2], [3 4], [5 6]);
u9b_chk('ln_3d', @() {isa(l, 'matlab.graphics.primitive.Line'), l.ZData, ax.View});
l = line([1 2], [3 4], 'Color', 'g', 'LineStyle', '--');
u9b_chk('ln_opts', @() {l.Color, l.LineStyle});
close all force
f = figure('Visible', 'off');
l = line([1 2 3], [3 4 6]);
ax = gca;
u9b_chk('ln_fresh', @() {ax.XLim, ax.YLim, ax.Box, ax.NextPlot, numel(f.Children)});
u9b_chk('ln_findobj', @() numel(findobj(ax, 'Type', 'line')));
u9b_chk('ln_dn', @() {l.DisplayName, l.Annotation.LegendInformation.IconDisplayStyle});
lg = legend;
u9b_chk('ln_legend', @() lg.String);
close all force
f = figure('Visible', 'off');
l = line(1:3, [2 2 2]);
u9b_chk('ln_modes', @() {l.SeriesIndex, l.ColorMode, l.LineStyleMode, l.MarkerMode});
l.SeriesIndex = 2;
u9b_chkdiv('ln_si2', @() {l.Color, get(l, 'Color')}, 'ADR0419');
l.SeriesIndex = 'none';
u9b_chkdiv('ln_si_none', @() {l.SeriesIndex, l.Color}, 'ADR0419');
close all force
f = figure('Visible', 'off');
plot(1:3);
line(1:2, 1:2);
line(1:2, 2:3);
p = plot(1:4);
ax = gca;
u9b_chk('ln_then_plot', @() {numel(ax.Children), p.SeriesIndex});
close all force
f = figure('Visible', 'off');
plot(1:3);
hold on;
line(1:2, 1:2);
p = plot(1:4);
u9b_chk('ln_hold_plot', @() p.SeriesIndex);
close all force
f = figure('Visible', 'off');
ax = gca;
line(1:2, 1:2);
line(1:2, 1:3 / 2);
u9b_chk('ln_nextplot', @() {ax.NextPlot, numel(ax.Children)});
close all force
f = figure('Visible', 'off');
u9b_chk('ln_fig_parent', @() line(1:2, 1:2, 'Parent', f));
u9b_chk('ln_badname', @() line('Foo', 1));
u9b_chk('ln_badspec', @() line(1:2, 1:2, 'r'));
u9b_chk('ln_one', @() line(5));
close all force
f = figure('Visible', 'off');
ax = axes(f);
hold(ax, 'on');
p = plot(ax, 1:3);
u9b_chk('ln_plot_still_chart', @() {isa(p, 'matlab.graphics.chart.primitive.Line'), isa(p, 'matlab.graphics.primitive.Line'), numel(fieldnames(p)), isprop(p, 'XDataMode')});
close all force

% --- ind2rgb with a char plane ---------------------------------------------------------------------------
u9b_chk('ic_row', @() ind2rgb('ab', gray(256)));
u9b_chk('ic_codes', @() ind2rgb(char([0 1 2]), [1 0 0; 0 1 0; 0 0 1]));
u9b_chk('ic_clamp', @() ind2rgb(char(5), gray(3)));
u9b_chk('ic_matrix', @() size(ind2rgb(['ab'; 'cd'], gray(256))));
u9b_chk('ic_matrix_vals', @() reshape(ind2rgb(['ab'; 'cd'], gray(256)), 4, 3));
u9b_chk('ic_empty', @() size(ind2rgb('', gray(3))));
u9b_chk('ic_three', @() oi380_three('a', jet(100)));
u9b_chk('ic_double', @() ind2rgb(double('a'), gray(256)));
close all force

function out = oi380_xonly()
% R2025b keeps an XData and a YData of different lengths; one line either way.
try
    l = line('XData', [1 2 3]);
    out = {l.XData, l.YData};
catch e
    out = e.identifier;
end
end

function out = oi380_three(a, m)
[r, g, b] = ind2rgb(a, m);
out = {size(r), round(r * 1e4) / 1e4, round(g * 1e4) / 1e4, round(b * 1e4) / 1e4};
end
