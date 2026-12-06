% record: -noFigureWindows
% Open item 367 (ADR 0398): what ADR 0393 left of R2025b's grid code, in a uifigure that is never
% shown. A nested grid asks for its fit size from what its children ask for in the cell it really
% has (a wrapped label wraps there, not at the nested grid's own fit layout); a scrollable tab has
% its group's 2 pixels of grace in its minimum-size test, and a panel's or a tab's bars are 17
% pixels and take room only when the far edge and the bar do not fit; a button's picture icon stands
% in as its text's height, whatever its size (headless R2025b reads no size from it), a stock icon is
% 16; and a line of text is 1.231 times its font size cut down to a 64th, in every font.
uf = uifigure('Visible', 'off', 'Position', [100 100 600 400]);
warm = uilabel(uf); drawnow; pause(0.5); delete(warm);
start = [100 100 100 22];
words = 'The quick brown fox jumps over the lazy dog again and again until it tires';

% --- a nested grid in a 'fit' row asks from its children in its real cell -----------------------
for w = [600 300 150]
    p = uipanel(uf, 'Position', [1 1 w 300], 'BorderType', 'none');
    g = uigridlayout(p, [2 1], 'RowHeight', {'fit', '1x'}, 'ColumnWidth', {'1x'});
    in = uigridlayout(g, [1 1], 'RowHeight', {'fit'}, 'ColumnWidth', {'1x'});
    l = uilabel(in, 'Text', words, 'WordWrap', 'on');
    q = uibutton(g); q.Layout.Row = 2;
    u5_settle(q, start); u5_settle(l, start);
    u5_rect(sprintf('nest_%d', w), in.Position, 0.01);
    u5_rect(sprintf('nest_%d_label', w), l.Position, 0.01);
    u5_rect(sprintf('nest_%d_below', w), q.Position, 0.01);
    delete(p);
end
p = uipanel(uf, 'Position', [1 1 300 300], 'BorderType', 'none');
g = uigridlayout(p, [2 1], 'RowHeight', {'fit', '1x'}, 'ColumnWidth', {'1x'});
in = uigridlayout(g, [1 2], 'RowHeight', {'fit'}, 'ColumnWidth', {'fit', '1x'});
b = uibutton(in); l = uilabel(in, 'Text', words, 'WordWrap', 'on');
q = uibutton(g); q.Layout.Row = 2;
u5_settle(q, start); u5_settle(l, start);
u5_rect('nest_beside', in.Position, 0.01);
u5_rect('nest_beside_button', b.Position, 0.01);
u5_rect('nest_beside_label', l.Position, 0.01);
delete(p);
% In a 'fit' column the nested grid is as wide as the label's unwrapped text, which is one line.
p = uipanel(uf, 'Position', [1 1 300 300], 'BorderType', 'none');
g = uigridlayout(p, [1 2], 'RowHeight', {'1x'}, 'ColumnWidth', {'fit', '1x'});
in = uigridlayout(g, [1 1], 'RowHeight', {'fit'}, 'ColumnWidth', {'1x'});
l = uilabel(in, 'Text', words, 'WordWrap', 'on');
q = uibutton(g); q.Layout.Column = 2;
u5_settle(q, start); u5_settle(l, start);
u5_rect('nest_fit_column', in.Position, 0.01);
u5_rect('nest_fit_column_label', l.Position, 0.01);
delete(p);
p = uipanel(uf, 'Position', [1 1 200 300], 'BorderType', 'none');
g = uigridlayout(p, [2 1], 'RowHeight', {'fit', '1x'}, 'ColumnWidth', {'1x'});
in = uigridlayout(g, [1 1], 'RowHeight', {'fit'}, 'ColumnWidth', {'1x'});
k = uibutton(in, 'Text', words, 'WordWrap', 'on');
q = uibutton(g); q.Layout.Row = 2;
u5_settle(q, start); u5_settle(k, start);
u5_rect('nest_button', in.Position, 0.01);
u5_rect('nest_button_button', k.Position, 0.01);
delete(p);
p = uipanel(uf, 'Position', [1 1 300 300], 'BorderType', 'none');
g = uigridlayout(p, [2 1], 'RowHeight', {'fit', '1x'}, 'ColumnWidth', {'1x'});
in = uigridlayout(g, [2 2]);
b1 = uibutton(in); b2 = uibutton(in); b3 = uibutton(in);
q = uibutton(g); q.Layout.Row = 2;
u5_settle(q, start); u5_settle(b3, start);
u5_rect('nest_buttons', in.Position, 0.01);
u5_rect('nest_buttons_third', b3.Position, 0.01);
delete(p);
p = uipanel(uf, 'Position', [1 1 300 300], 'BorderType', 'none');
g = uigridlayout(p, [2 1], 'RowHeight', {'fit', '1x'}, 'ColumnWidth', {'1x'});
mid = uigridlayout(g, [1 1], 'RowHeight', {'fit'}, 'ColumnWidth', {'1x'});
in = uigridlayout(mid, [1 1], 'RowHeight', {'fit'}, 'ColumnWidth', {'1x'});
l = uilabel(in, 'Text', words, 'WordWrap', 'on');
q = uibutton(g); q.Layout.Row = 2;
u5_settle(q, start); u5_settle(l, start);
u5_rect('nest_two_deep', mid.Position, 0.01);
u5_rect('nest_two_deep_inner', in.Position, 0.01);
u5_rect('nest_two_deep_label', l.Position, 0.01);
delete(p);
p = uipanel(uf, 'Position', [1 1 250 300], 'BorderType', 'none');
g = uigridlayout(p, [2 1], 'RowHeight', {'fit', '1x'}, 'ColumnWidth', {'1x'});
in = uigridlayout(g, [1 2], 'RowHeight', {'fit'}, 'ColumnWidth', {60, '1x'}, 'Padding', [0 0 0 0]);
b = uibutton(in); l = uilabel(in, 'Text', words, 'WordWrap', 'on');
q = uibutton(g); q.Layout.Row = 2;
u5_settle(q, start); u5_settle(l, start);
u5_rect('nest_fixed_beside', in.Position, 0.01);
u5_rect('nest_fixed_beside_label', l.Position, 0.01);
delete(p);
% A nested scrollable grid in a 'fit' row: its children's answers in its viewport, and no bar.
p = uipanel(uf, 'Position', [1 1 300 300], 'BorderType', 'none');
g = uigridlayout(p, [2 1], 'RowHeight', {'fit', '1x'}, 'ColumnWidth', {'1x'});
in = uigridlayout(g, [1 1], 'RowHeight', {'fit'}, 'ColumnWidth', {'1x'}, 'Scrollable', 'on');
l = uilabel(in, 'Text', words, 'WordWrap', 'on');
q = uibutton(g); q.Layout.Row = 2;
u5_settle(q, start); u5_settle(l, start);
u5_rect('nest_scroll', in.Position, 0.01);
u5_rect('nest_scroll_label', l.Position, 0.01);
delete(p);
p = uipanel(uf, 'Position', [1 1 300 300], 'BorderType', 'none');
g = uigridlayout(p, [2 1], 'RowHeight', {'fit', '1x'}, 'ColumnWidth', {'1x'});
in = uigridlayout(g, [2 1], 'RowHeight', {'fit', 400}, 'ColumnWidth', {'1x'}, 'Scrollable', 'on');
l = uilabel(in, 'Text', words, 'WordWrap', 'on');
b = uibutton(in); b.Layout.Row = 2;
q = uibutton(g); q.Layout.Row = 2;
u5_settle(q, start); u5_settle(l, start);
u5_rect('nest_scroll_tall', in.Position, 0.01);
u5_rect('nest_scroll_tall_label', l.Position, 0.01);
u5_rect('nest_scroll_tall_below', q.Position, 0.01);
delete(p);
% A panel holding such a grid asks for it and its border and title. R2025b reads the panel's own
% Position in whole pixels (73 for 73.30), so the panel is held to a pixel.
p0 = uipanel(uf, 'Position', [1 1 300 300], 'BorderType', 'none');
g = uigridlayout(p0, [2 1], 'RowHeight', {'fit', '1x'}, 'ColumnWidth', {'1x'});
pn = uipanel(g, 'Title', 'T');
in = uigridlayout(pn, [1 1], 'RowHeight', {'fit'}, 'ColumnWidth', {'1x'});
l = uilabel(in, 'Text', words, 'WordWrap', 'on');
q = uibutton(g); q.Layout.Row = 2;
u5_settle(q, start); u5_settle(l, start);
u5_rect('nest_panel', pn.Position, 1);
u5_rect('nest_panel_grid', in.Position, 0.01);
u5_rect('nest_panel_label', l.Position, 0.01);
u5_rect('nest_panel_below', q.Position, 0.01);
delete(p0);

% --- a scrollable tab's grace, and a panel's or a tab's 17-pixel bars ---------------------------
% A 500-pixel-wide child in a 300-by-200 group's tab (298 by 175 inside): no vertical bar up to 160
% pixels high, a bar from 160.6. Each row is x scrolled right, then the location scrolled to the top.
tg = uitabgroup(uf, 'Position', [10 10 300 200]);
t = uitab(tg, 'Title', 'A', 'Scrollable', 'on');
drawnow; pause(1);
for h = [159 160 160.2 160.6 161]
    b = uibutton(t, 'Position', [1 1 500 h]);
    drawnow; pause(0.6);
    scroll(t, 'right'); drawnow; pause(0.4);
    a = t.ScrollableViewportLocation;
    scroll(t, 'top'); drawnow; pause(0.4);
    c = t.ScrollableViewportLocation;
    fprintf('CHK|tab_wide_%s|%d %s|exact\n', strrep(num2str(h), '.', 'p'), a(1), mat2str(c));
    delete(b); scroll(t, 'left'); scroll(t, 'bottom'); drawnow; pause(0.3);
end
% No grace across: a 400-pixel-high child 281 wide fits, 282 takes a bar along the bottom.
for w = [281 282]
    b = uibutton(t, 'Position', [1 1 w 400]);
    drawnow; pause(0.6);
    scroll(t, 'right'); drawnow; pause(0.4);
    a = t.ScrollableViewportLocation;
    fprintf('CHK|tab_tall_%d|%s|exact\n', w, mat2str(a));
    delete(b); scroll(t, 'left'); drawnow; pause(0.3);
end
delete(tg);
% A borderless panel of the same inner size: a bar from 158.5, and the far edges in whole pixels.
p = uipanel(uf, 'Position', [10 10 298 175], 'BorderType', 'none', 'Scrollable', 'on');
drawnow; pause(1);
for h = [158 158.4 158.5 159]
    b = uibutton(p, 'Position', [1 1 500 h]);
    drawnow; pause(0.6);
    scroll(p, 'right'); drawnow; pause(0.4);
    a = p.ScrollableViewportLocation;
    scroll(p, 'top'); drawnow; pause(0.4);
    c = p.ScrollableViewportLocation;
    fprintf('CHK|panel_wide_%s|%d %s|exact\n', strrep(num2str(h), '.', 'p'), a(1), mat2str(c));
    delete(b); scroll(p, 'left'); scroll(p, 'bottom'); drawnow; pause(0.3);
end
for h = [175 175.4 175.6 300 300.5]
    b = uibutton(p, 'Position', [1 1 100 h]);
    drawnow; pause(0.6);
    scroll(p, 'top'); drawnow; pause(0.4);
    a = p.ScrollableViewportLocation;
    fprintf('CHK|panel_tall_%s|%s|exact\n', strrep(num2str(h), '.', 'p'), mat2str(a));
    delete(b); scroll(p, 'bottom'); drawnow; pause(0.3);
end
for w = [298.4 400.4] % 298.6 scrolls a pixel or none, run to run
    b = uibutton(p, 'Position', [1 1 w 100]);
    drawnow; pause(0.6);
    scroll(p, 'right'); drawnow; pause(0.4);
    a = p.ScrollableViewportLocation;
    fprintf('CHK|panel_across_%s|%s|exact\n', strrep(num2str(w), '.', 'p'), mat2str(a));
    delete(b); scroll(p, 'left'); drawnow; pause(0.3);
end
delete(p);

% --- a button's icon in a 'fit' cell --------------------------------------------------------------
red = @(h, w) uint8(repmat(reshape([200 30 30], 1, 1, 3), h, w));
icons = {red(8, 8), red(40, 40), red(32, 20)};
names = {'8', '40', '20x32'};
aligns = {'left', 'right', 'top', 'bottom', 'center', 'leftmargin'};
for k = 1:numel(icons)
    for a = 1:numel(aligns)
        if k > 1 && ~any(strcmp(aligns{a}, {'left', 'top'}))
            continue
        end
        g = uigridlayout(uf, [2 2], 'RowHeight', {'fit', '1x'}, 'ColumnWidth', {'fit', '1x'});
        b = uibutton(g, 'Icon', icons{k}, 'IconAlignment', aligns{a});
        q = uibutton(g); q.Layout.Row = 2; q.Layout.Column = 2;
        u5_settle(q, start); u5_settle(b, start);
        u5_rect(sprintf('icon_%s_%s', names{k}, aligns{a}), b.Position, 0.01);
        delete(g);
    end
end
folder = tempname; mkdir(folder);
file = fullfile(folder, 'icon24.png');
imwrite(red(24, 24), file);
cases = {
    'icon_file_left', 'Button', file, 'left', 12
    'icon_success_left', 'Button', 'success', 'left', 12
    'icon_success_top', 'Button', 'success', 'top', 12
    'icon_alone', '', red(24, 24), 'left', 12
    'icon_alone_success', '', 'success', 'left', 12
    'icon_none_empty', '', '', 'left', 12
    'icon_two_left', {'One', 'Two'}, red(24, 24), 'left', 12
    'icon_two_top', {'One', 'Two'}, red(24, 24), 'top', 12
    'icon_two_center', {'One', 'Two'}, red(24, 24), 'center', 12
    'icon_two_success', {'One', 'Two'}, 'success', 'left', 12
    'icon_big_left', 'Big', red(24, 24), 'left', 20
    };
for k = 1:size(cases, 1)
    g = uigridlayout(uf, [2 2], 'RowHeight', {'fit', '1x'}, 'ColumnWidth', {'fit', '1x'});
    b = uibutton(g, 'Text', cases{k, 2}, 'Icon', cases{k, 3}, 'IconAlignment', cases{k, 4}, 'FontSize', cases{k, 5});
    q = uibutton(g); q.Layout.Row = 2; q.Layout.Column = 2;
    u5_settle(q, start); u5_settle(b, start);
    u5_rect(cases{k, 1}, b.Position, 0.01);
    delete(g);
end
g = uigridlayout(uf, [2 2], 'RowHeight', {'fit', '1x'}, 'ColumnWidth', {'fit', '1x'});
b = uibutton(g, 'state', 'Icon', red(24, 24), 'IconAlignment', 'top');
q = uibutton(g); q.Layout.Row = 2; q.Layout.Column = 2;
u5_settle(q, start); u5_settle(b, start);
u5_rect('icon_state_top', b.Position, 0.01);
delete(g);
delete(file); rmdir(folder);
% A wrapped button: beside a picture its text wraps in the cell less 14 and a line of "M".
for a = {'left', 'top', 'center', 'rightmargin'}
    p = uipanel(uf, 'Position', [1 1 200 300], 'BorderType', 'none');
    g = uigridlayout(p, [2 1], 'RowHeight', {'fit', '1x'}, 'ColumnWidth', {'1x'});
    b = uibutton(g, 'Text', words, 'WordWrap', 'on', 'Icon', red(40, 40), 'IconAlignment', a{1});
    q = uibutton(g); q.Layout.Row = 2;
    u5_settle(q, start); u5_settle(b, start);
    u5_rect(sprintf('wrapicon_%s', a{1}), b.Position, 0.01);
    delete(p);
end
p = uipanel(uf, 'Position', [1 1 200 300], 'BorderType', 'none');
g = uigridlayout(p, [2 1], 'RowHeight', {'fit', '1x'}, 'ColumnWidth', {'1x'});
b = uibutton(g, 'Text', words, 'WordWrap', 'on', 'Icon', red(24, 24), 'IconAlignment', 'left', 'FontSize', 20);
q = uibutton(g); q.Layout.Row = 2;
u5_settle(q, start); u5_settle(b, start);
u5_rect('wrapicon_left20', b.Position, 0.01);
b.IconAlignment = 'top'; was = b.Position; u5_settle(b, was);
u5_rect('wrapicon_top20', b.Position, 0.01);
b.Icon = 'success'; was = b.Position; u5_settle(b, was);
u5_rect('wrapicon_top20_success', b.Position, 0.01);
b.IconAlignment = 'left'; was = b.Position; u5_settle(b, was);
u5_rect('wrapicon_left20_success', b.Position, 0.01);
delete(p);

% --- a line of text is 1.231 times its font size, cut down to a 64th -----------------------------
fonts = {'Helvetica', 'Helvetica', 'Helvetica', 'Helvetica', 'Helvetica', 'Helvetica', 'Helvetica', ...
    'Helvetica', 'Helvetica', 'Helvetica', 'Courier New', 'Times New Roman', 'Consolas'};
sizes = [6 9 10 13 14 17 18 23 36 48 14 18 10];
for k = 1:numel(sizes)
    g = uigridlayout(uf, [2 2], 'RowHeight', {'fit', '1x'}, 'ColumnWidth', {'fit', '1x'});
    l = uilabel(g, 'Text', 'Hg', 'FontName', fonts{k}, 'FontSize', sizes(k));
    q = uibutton(g); q.Layout.Row = 2; q.Layout.Column = 2;
    u5_settle(q, start); u5_settle(l, start);
    r = l.Position;
    fprintf('CHK|line_%s_%d|%.6f|abs=0.001\n', strrep(fonts{k}, ' ', '_'), sizes(k), r(4));
    delete(g);
end
for s = [14 23]
    g = uigridlayout(uf, [2 2], 'RowHeight', {'fit', '1x'}, 'ColumnWidth', {'fit', '1x'});
    l = uilabel(g, 'Text', {'a', 'b', 'c'}, 'FontSize', s);
    k = uibutton(g, 'Text', {'a', 'b', 'c'}, 'FontSize', s);
    q = uibutton(g); q.Layout.Row = 2; q.Layout.Column = 2;
    u5_settle(q, start); u5_settle(l, start); u5_settle(k, start);
    fprintf('CHK|lines3_label_%d|%.6f|abs=0.001\n', s, l.Position(4));
    fprintf('CHK|lines3_button_%d|%.6f|abs=0.001\n', s, k.Position(4));
    delete(g);
end
for s = [10 14 18]
    pn = uipanel(uf, 'Position', [10 10 200 150], 'Title', 'Title', 'FontSize', s);
    in = uigridlayout(pn, [1 1]);
    b = uibutton(in);
    u5_settle(b, start);
    u5_rect(sprintf('title_%d_grid', s), in.Position, 0.01);
    delete(pn);
end
for s = [14 18]
    p = uipanel(uf, 'Position', [1 1 200 300], 'BorderType', 'none');
    g = uigridlayout(p, [2 1], 'RowHeight', {'fit', '1x'}, 'ColumnWidth', {'1x'});
    l = uilabel(g, 'Text', words, 'WordWrap', 'on', 'FontSize', s);
    q = uibutton(g); q.Layout.Row = 2;
    u5_settle(q, start); u5_settle(l, start);
    u5_rect(sprintf('wrap_label_%d', s), l.Position, 0.01);
    delete(p);
end
delete(uf);
