% record: -noFigureWindows
% Open item 153 (ADR 0347): a uigridlayout's arithmetic as R2025b's own grid code does it, in a
% uifigure that is never shown - a 0-pixel track that is not weighted gives up its spacing, a child
% spanning 'fit' tracks fills the ones no child sits in alone, largest child first, a grid's own fit
% size takes a weighted track's content times its weight over the smallest, and a scrollable grid
% scrolls only to its last occupied row and column. Fixed tracks are held to a hundredth; rectangles
% that come from measured text to a pixel or two. Open item 312 (ADR 0393) adds a grid in a tab, a
% scrollable grid's own bars in a 'fit' track, and WordWrap text wrapped in its cell.
uf = uifigure('Visible', 'off', 'Position', [100 100 600 400]);
warm = uilabel(uf); drawnow; pause(0.5); delete(warm);
z4 = [0 0 0 0];
start = [100 100 100 22];

% --- a 0-pixel track that is not weighted -------------------------------------------------------
g = uigridlayout(uf, [1 4], 'ColumnWidth', {10, 0, 0, 10}, 'Padding', z4);
a = uibutton(g); a.Layout.Column = 1; b = uibutton(g); b.Layout.Column = 4;
u5_settle(b, start); u5_settle(a, start);
u5_rect('zero_middle_columns', b.Position, 0.01);
delete(g);
g = uigridlayout(uf, [4 1], 'RowHeight', {10, 0, 0, 10}, 'Padding', z4);
a = uibutton(g); a.Layout.Row = 1; b = uibutton(g); b.Layout.Row = 4;
u5_settle(b, start); u5_settle(a, start);
u5_rect('zero_middle_rows', b.Position, 0.01);
delete(g);
g = uigridlayout(uf, [1 3], 'ColumnWidth', {10, '0x', '1x'}, 'Padding', z4);
a = uibutton(g); a.Layout.Column = 1; b = uibutton(g); b.Layout.Column = 3;
u5_settle(b, start);
u5_rect('zero_weight', b.Position, 0.01);
delete(g);
g = uigridlayout(uf, [1 3], 'ColumnWidth', {10, 0, '1x'}, 'Padding', z4);
a = uibutton(g); a.Layout.Column = 2; b = uibutton(g); b.Layout.Column = 3;
u5_settle(b, start); u5_settle(a, start);
u5_rect('zero_fixed_in', a.Position, 0.01);
u5_rect('zero_fixed_after', b.Position, 0.01);
delete(g);
g = uigridlayout(uf, [1 3], 'ColumnWidth', {'1x', 10, 0}, 'Padding', z4);
a = uibutton(g); a.Layout.Column = 1; b = uibutton(g); b.Layout.Column = 2; c = uibutton(g); c.Layout.Column = 3;
u5_settle(c, start); u5_settle(a, start); u5_settle(b, start);
u5_rect('zero_last_first', a.Position, 0.01);
u5_rect('zero_last_second', b.Position, 0.01);
u5_rect('zero_last_in', c.Position, 0.01);
delete(g);
g = uigridlayout(uf, [1 3], 'ColumnWidth', {'1x', 10, 0}, 'Padding', z4);
a = uibutton(g); a.Layout.Column = [1 3];
u5_settle(a, start);
u5_rect('zero_last_spanned', a.Position, 0.01);
delete(g);
g = uigridlayout(uf, [3 1], 'RowHeight', {20, 'fit', 20});
a = uibutton(g); a.Layout.Row = 1; b = uibutton(g); b.Layout.Row = 3;
u5_settle(b, start);
u5_rect('empty_fit_between', b.Position, 0.01);
delete(g);

% --- a child spanning 'fit' tracks --------------------------------------------------------------
g = uigridlayout(uf, [4 1], 'RowHeight', {'fit', 'fit', 'fit', '1x'});
a = uilabel(g, 'Text', 'a'); a.Layout.Row = 1;
l = uilistbox(g); l.Layout.Row = [1 3];
c = uibutton(g); c.Layout.Row = 4;
u5_settle(c, start); u5_settle(a, start); u5_settle(l, start);
u5_rect('span_alone_label', a.Position, 1);
u5_rect('span_alone_list', l.Position, 1);
u5_rect('span_alone_below', c.Position, 1);
delete(g);
g = uigridlayout(uf, [4 1], 'RowHeight', {'fit', 'fit', 'fit', '1x'});
t = uitextarea(g); t.Layout.Row = [2 3];
l = uilistbox(g); l.Layout.Row = [1 2];
c = uibutton(g); c.Layout.Row = 4;
u5_settle(c, start); u5_settle(t, start); u5_settle(l, start);
u5_rect('span_two_list', l.Position, 1);
u5_rect('span_two_text', t.Position, 1);
u5_rect('span_two_below', c.Position, 1);
delete(g);
g = uigridlayout(uf, [3 1], 'RowHeight', {'fit', 30, 'fit'});
l = uilistbox(g); l.Layout.Row = [1 3];
u5_settle(l, start);
u5_rect('span_over_fixed', l.Position, 1);
delete(g);

% --- a grid's own fit size ----------------------------------------------------------------------
g = uigridlayout(uf, [2 2], 'RowHeight', {'fit', '1x'}, 'ColumnWidth', {'fit', '1x'});
in = uigridlayout(g, [2 2], 'RowHeight', {'1x', '2x'}, 'ColumnWidth', {'0.5x', '1x'});
in.Layout.Row = 1; in.Layout.Column = 1;
x = uibutton(in); x.Layout.Row = 1; x.Layout.Column = 1;
y = uibutton(in); y.Layout.Row = 2; y.Layout.Column = 2;
u5_settle(y, start); u5_settle(x, start);
u5_rect('weighted_grid', in.Position, 2);
u5_rect('weighted_first', x.Position, 2);
u5_rect('weighted_second', y.Position, 2);
delete(g);
g = uigridlayout(uf, [2 2], 'RowHeight', {'fit', '1x'}, 'ColumnWidth', {'fit', '1x'});
in = uigridlayout(g, [2 1], 'RowHeight', {'0x', '1x'}, 'ColumnWidth', {'1x'});
in.Layout.Row = 1; in.Layout.Column = 1;
y = uibutton(in); y.Layout.Row = 2;
u5_settle(y, start);
u5_rect('zero_weight_grid', in.Position, 1);
delete(g);

% --- a scrollable grid --------------------------------------------------------------------------
p = uipanel(uf, 'Position', [10 10 200 150], 'BorderType', 'none');
g = uigridlayout(p, [5 1], 'RowHeight', {40, 40, 40, 40, 40}, 'Scrollable', 'on');
b = uibutton(g); b.Layout.Row = 2;
u5_settle(b, start);
u5_rect('scroll_second_row', b.Position, 0.01);
scroll(g, 'bottom'); drawnow; pause(0.5);
fprintf('CHK|scroll_second_row_bottom|%s|exact\n', mat2str(g.ScrollableViewportLocation));
was = b.Position; b.Layout.Row = 5; u5_settle(b, was);
u5_rect('scroll_fifth_row', b.Position, 0.01);
scroll(g, 'bottom'); drawnow; pause(0.5);
fprintf('CHK|scroll_fifth_row_bottom|%s|exact\n', mat2str(g.ScrollableViewportLocation));
delete(p);
p = uipanel(uf, 'Position', [10 10 200 150], 'BorderType', 'none');
g = uigridlayout(p, [1 5], 'ColumnWidth', {60, 60, 60, 60, 60}, 'RowHeight', {'1x'}, 'Scrollable', 'on');
b = uibutton(g); b.Layout.Column = 3;
u5_settle(b, start);
u5_rect('scroll_third_column', b.Position, 0.01);
scroll(g, 'right'); drawnow; pause(0.5);
fprintf('CHK|scroll_third_column_right|%s|exact\n', mat2str(g.ScrollableViewportLocation));
delete(p);

% --- open item 312 (ADR 0393): a grid in a tab, a scrollable grid's own bars, wrapped text -------
% In a tab, R2025b takes the tab group's 1-pixel border off the top and the bottom of a grid's
% content box before asking whether a bar along the bottom leaves room (_contentBoxHackFcn). The
% grid in a 300-by-200 group's tab is 298 by 175; a minimum height of 160 fits, 161 does not.
tg = uitabgroup(uf, 'Position', [10 10 300 200]);
t = uitab(tg, 'Title', 'A');
g = uigridlayout(t, [1 1], 'ColumnWidth', {500}, 'RowHeight', {140}, 'Scrollable', 'on');
b = uibutton(g);
u5_settle(b, start);
u5_rect('tab_grid', g.Position, 0.01);
u5_rect('tab_fits', b.Position, 0.01);
scroll(g, 'bottom'); drawnow; pause(0.5);
fprintf('CHK|tab_fits_bottom|%s|exact\n', mat2str(g.ScrollableViewportLocation));
delete(g);
g = uigridlayout(t, [1 1], 'ColumnWidth', {500}, 'RowHeight', {141}, 'Scrollable', 'on');
b = uibutton(g);
u5_settle(b, start);
u5_rect('tab_over', b.Position, 0.01);
scroll(g, 'bottom'); drawnow; pause(0.5);
fprintf('CHK|tab_over_bottom|%s|exact\n', mat2str(g.ScrollableViewportLocation));
delete(tg);

% A scrollable grid in a 'fit' track asks for its bars too (_computeLength's insets).
g = uigridlayout(uf, [2 1], 'RowHeight', {'fit', '1x'}, 'ColumnWidth', {'1x'});
in = uigridlayout(g, [1 1], 'ColumnWidth', {800}, 'RowHeight', {40}, 'Scrollable', 'on');
in.Layout.Row = 1;
b = uibutton(in);
q = uibutton(g); q.Layout.Row = 2;
u5_settle(q, start); u5_settle(b, start);
u5_rect('fit_grid_bar_below', in.Position, 0.01);
u5_rect('fit_grid_bar_below_child', b.Position, 0.01);
u5_rect('fit_grid_bar_below_next', q.Position, 0.01);
delete(g);
g = uigridlayout(uf, [1 2], 'ColumnWidth', {'fit', '1x'}, 'RowHeight', {'1x'});
in = uigridlayout(g, [1 1], 'ColumnWidth', {40}, 'RowHeight', {800}, 'Scrollable', 'on');
in.Layout.Column = 1;
b = uibutton(in);
q = uibutton(g); q.Layout.Column = 2;
u5_settle(q, start); u5_settle(b, start);
u5_rect('fit_grid_bar_right', in.Position, 0.01);
u5_rect('fit_grid_bar_right_next', q.Position, 0.01);
delete(g);

% A WordWrap component in a 'fit' row is as high as its text wrapped in its cell's width.
words = 'The quick brown fox jumps over the lazy dog again and again until it tires';
for w = [600 300 150]
    p = uipanel(uf, 'Position', [1 1 w 300], 'BorderType', 'none');
    g = uigridlayout(p, [2 1], 'RowHeight', {'fit', '1x'}, 'ColumnWidth', {'1x'});
    l = uilabel(g, 'Text', words, 'WordWrap', 'on');
    q = uibutton(g); q.Layout.Row = 2;
    u5_settle(q, start); u5_settle(l, start);
    u5_rect(sprintf('wrap_label_%d', w), l.Position, 0.01);
    delete(p);
end
p = uipanel(uf, 'Position', [1 1 200 300], 'BorderType', 'none');
g = uigridlayout(p, [4 1], 'RowHeight', {'fit', 'fit', 'fit', '1x'}, 'ColumnWidth', {'1x'});
c = uicheckbox(g, 'Text', words, 'WordWrap', 'on');
k = uibutton(g, 'Text', words, 'WordWrap', 'on');
h = uihyperlink(g, 'Text', words, 'WordWrap', 'on');
q = uibutton(g); q.Layout.Row = 4;
u5_settle(q, start); u5_settle(c, start); u5_settle(k, start); u5_settle(h, start);
u5_rect('wrap_check', c.Position, 0.01);
u5_rect('wrap_button', k.Position, 0.01);
u5_rect('wrap_link', h.Position, 0.01);
delete(p);
p = uipanel(uf, 'Position', [1 1 80 300], 'BorderType', 'none');
g = uigridlayout(p, [2 1], 'RowHeight', {'fit', '1x'}, 'ColumnWidth', {'1x'}, 'Padding', [0 0 0 0]);
l = uilabel(g, 'Text', 'Supercalifragilisticexpialidocious is long', 'WordWrap', 'on');
q = uibutton(g); q.Layout.Row = 2;
u5_settle(q, start); u5_settle(l, start);
u5_rect('wrap_long_word', l.Position, 0.01);
delete(p);

% When a bar appears, the children of the weighted columns wrap again in what it leaves
% (recomputeFitHeight): two lines in 200 pixels, three in 183.
p = uipanel(uf, 'Position', [1 1 220 150], 'BorderType', 'none');
g = uigridlayout(p, [2 1], 'RowHeight', {'fit', 100}, 'ColumnWidth', {'1x'}, 'Scrollable', 'on');
l = uilabel(g, 'Text', words, 'WordWrap', 'on');
q = uibutton(g); q.Layout.Row = 2;
u5_settle(q, start); u5_settle(l, start);
u5_rect('wrap_bar_label', l.Position, 0.01);
u5_rect('wrap_bar_below', q.Position, 0.01);
scroll(g, 'bottom'); drawnow; pause(0.5);
fprintf('CHK|wrap_bar_bottom|%s|exact\n', mat2str(g.ScrollableViewportLocation));
delete(p);

% A grid scrolls whole pixels: as far as its content's size rounded, a half up.
for extra = [0.25 0.5]
    p = uipanel(uf, 'Position', [1 1 220 150], 'BorderType', 'none');
    g = uigridlayout(p, [2 1], 'RowHeight', {50 + extra, 100}, 'ColumnWidth', {'1x'}, 'Scrollable', 'on');
    q = uibutton(g); q.Layout.Row = 2;
    u5_settle(q, start);
    scroll(g, 'bottom'); drawnow; pause(0.5);
    fprintf('CHK|scroll_fraction_%d_bottom|%s|exact\n', round(100 * extra), mat2str(g.ScrollableViewportLocation));
    delete(p);
end
delete(uf);
