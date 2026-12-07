% record: -noFigureWindows
% Open item 377 (ADR 0411): what ADR 0398 left of a uifigure's layout that R2025b answers headless.
% A panel's, a button group's, a tab group's and a table's own place in a grid cell reads with its
% edges in whole pixels, a half up, and so does a panel's inner rectangle (from its content box in a
% grid); a tab is what its group leaves it, its width and height rounded; a free tab group's inner
% rectangle is measured in the box the browser draws it in; a strip of headings along a side is its
% widest heading and 29 pixels, rounded, between 66 and 101; a titled panel's content box is a band
% of a line, 4 pixels and its border width shorter, and a titled scrollable panel scrolls it in whole
% pixels with its location read from the exact viewport. Probes pa to pj in lane 11G's scratch.
uf = uifigure('Visible', 'off', 'Position', [100 100 600 500]);
warm = uilabel(uf); drawnow; pause(0.5); delete(warm);
bstart = [100 100 100 22];
pstart = [20 20 260 221];

% --- a container's own place in a grid cell, in whole pixels ------------------------------------
% Seven columns of 74.29 pixels: a panel at 95.29 reads x 95 and width 75, one at 179.57 180 and 74.
g = uigridlayout(uf, [3 7], 'ColumnWidth', repmat({'1x'}, 1, 7), 'RowHeight', {'1x', '1.3x', '1x'});
p = cell(1, 7);
for c = 1:7
    if mod(c, 2) == 1
        h = uipanel(g);
    else
        h = uibutton(g);
    end
    h.Layout.Row = 1; h.Layout.Column = c;
    p{c} = h;
end
bg = uibuttongroup(g, 'Title', 'B'); bg.Layout.Row = 2; bg.Layout.Column = 2;
tg = uitabgroup(g); tg.Layout.Row = 2; tg.Layout.Column = 4; tb = uitab(tg, 'Title', 'A');
tt = uitable(g); tt.Layout.Row = 2; tt.Layout.Column = 6;
pt = uipanel(g, 'Title', 'T'); pt.Layout.Row = 2; pt.Layout.Column = 7;
pn = uipanel(g, 'Title', 'T', 'BorderType', 'none'); pn.Layout.Row = 2; pn.Layout.Column = 1;
lb = uilistbox(g); lb.Layout.Row = 3; lb.Layout.Column = 2;
tr = uitree(g); tr.Layout.Row = 3; tr.Layout.Column = 4;
pu = uipanel(g, 'Units', 'normalized'); pu.Layout.Row = 3; pu.Layout.Column = 6;
q = uibutton(g); q.Layout.Row = 3; q.Layout.Column = 7;
u5_settle(q, bstart); u5_settle(p{1}, pstart);
for c = 1:7
    if mod(c, 2) == 1
        o377_chk(sprintf('row_panel_%d', c), p{c}.Position);
        o377_chk(sprintf('row_panel_%d_inner', c), p{c}.InnerPosition);
    else
        u5_rect(sprintf('row_button_%d', c), p{c}.Position, 0.01);
    end
end
o377_chk('row_panel_1_outer', p{1}.OuterPosition);
o377_chk('bgroup', bg.Position);
o377_chk('bgroup_inner', bg.InnerPosition);
o377_chk('tabgroup', tg.Position);
o377_chk('tabgroup_inner', tg.InnerPosition);
o377_chk('tabgroup_tab', tb.Position);
o377_chk('tabgroup_tab_inner', tb.InnerPosition);
o377_chk('table', tt.Position);
o377_chk('table_inner', tt.InnerPosition);
o377_chk('table_outer', tt.OuterPosition);
o377_chk('titled', pt.Position);
o377_chk('titled_inner', pt.InnerPosition);
o377_chk('borderless_titled', pn.Position);
o377_chk('borderless_titled_inner', pn.InnerPosition);
u5_rect('listbox', lb.Position, 0.01);
u5_rect('tree', tr.Position, 0.01);
u5_rect('normalized', pu.Position, 1e-6);
o377_chk('getpixelposition', getpixelposition(pu));
pu.Units = 'pixels';
o377_chk('normalized_back', pu.Position);
delete(g);

% Fractional padding and spacing; edges a half up (a cell from 2.5 starts at 3, one to 600.5 ends at 601).
g = uigridlayout(uf, [2 2], 'Padding', [7.3 3.6 5.2 9.9], 'ColumnSpacing', 10.4, 'RowSpacing', 7.7);
p = {uipanel(g), uipanel(g), uipanel(g), uibutton(g)};
u5_settle(p{4}, bstart); u5_settle(p{1}, pstart);
for k = 1:3
    o377_chk(sprintf('pad_%d', k), p{k}.Position);
end
u5_rect('pad_button', p{4}.Position, 0.01);
delete(g);
h = uipanel(uf, 'Position', [1 1 601 500], 'BorderType', 'none');
g = uigridlayout(h, [1 4], 'ColumnWidth', repmat({'1x'}, 1, 4), 'RowHeight', {'1x'}, 'Padding', [1.5 2.5 1.5 0.5], 'ColumnSpacing', 0);
p = {uipanel(g), uipanel(g), uipanel(g), uipanel(g)};
u5_settle(p{1}, pstart);
for k = 1:4
    o377_chk(sprintf('half_%d', k), p{k}.Position);
end
delete(h);
% A panel in a grid in a panel in a grid: each in whole pixels of its own grid, the grid between exact.
g = uigridlayout(uf, [1 3], 'ColumnWidth', {'1x', '1.3x', '2x'}, 'RowHeight', {'1x'});
p1 = uipanel(g); p1.Layout.Column = 2;
g2 = uigridlayout(p1, [2 2], 'ColumnWidth', {'1x', '1.7x'}, 'RowHeight', {'1.1x', '1x'});
p2 = uipanel(g2); b2 = uibutton(g2); p3 = uipanel(g2, 'BorderType', 'none');
u5_settle(b2, bstart); u5_settle(p2, pstart);
o377_chk('nest_outer', p1.Position);
u5_rect('nest_grid', g2.Position, 0.01);
o377_chk('nest_inner', p2.Position);
u5_rect('nest_button', b2.Position, 0.01);
o377_chk('nest_borderless', p3.Position);
delete(g);

% --- a tab ------------------------------------------------------------------------------------------
% In a grid cell of 74.29 by 112.5 pixels the group reads 75 by 112 and inside 73 by 87; its tab 72 by 88.
g = uigridlayout(uf, [4 7], 'ColumnWidth', repmat({'1x'}, 1, 7), 'RowHeight', repmat({'1x'}, 1, 4));
tg = uitabgroup(g); tg.Layout.Row = 1; tg.Layout.Column = 2; t = uitab(tg);
q = uibutton(g); q.Layout.Row = 4; q.Layout.Column = 7;
u5_settle(q, bstart); o377_wait(@() t.Position(4) < tg.Position(4) - 20);
o377_chk('cell_group', tg.Position);
o377_chk('cell_group_inner', tg.InnerPosition);
o377_chk('cell_tab', t.Position);
delete(g);
% A free group at a fractional place is drawn in whole pixels: left, width, top and height rounded.
places = [10 10 233.6 141.3; 10.5 10.5 233.6 141.3; 10.4 10.4 233.4 141.4; 10.6 10.7 233.7 141.6; 10.5 10.5 233.5 141.5];
for k = 1:size(places, 1)
    tg = uitabgroup(uf, 'Position', places(k, :)); t = uitab(tg, 'Title', 'A');
    o377_wait(@() t.Position(4) < tg.Position(4) - 20);
    o377_chk(sprintf('free_%d_inner', k), tg.InnerPosition);
    o377_chk(sprintf('free_%d_tab', k), t.Position);
    o377_chk(sprintf('free_%d_tab_outer', k), t.OuterPosition);
    delete(tg);
end
for loc = {'bottom', 'left'}
    tg = uitabgroup(uf, 'Position', places(2, :), 'TabLocation', loc{1}); t = uitab(tg, 'Title', 'A');
    o377_wait(@() t.Position(3) < tg.Position(3) - 1.5 && t.Position(4) < tg.Position(4) - 1.5);
    o377_chk(sprintf('free_%s_inner', loc{1}), tg.InnerPosition);
    o377_chk(sprintf('free_%s_tab', loc{1}), t.Position);
    delete(tg);
end
% A strip along a side is the widest heading and 29 pixels, rounded, from 66 to 101 (the tab of a
% 300-pixel group reads 298 less it). The location is set once the tab is there.
titles = {'Mid siz', 'Mid size', 'Second', 'Second t', 'Second ta', 'Second tab', 'Twelve chars', 'MMMMMMM', 'Twelve charss'};
for k = 1:numel(titles)
    tg = uitabgroup(uf, 'Position', [10 10 300 200]); t = uitab(tg, 'Title', titles{k});
    o377_wait(@() t.Position(4) == 175);
    tg.TabLocation = 'right';
    o377_wait(@() t.Position(4) == 198);
    o377_chk(sprintf('side_%s', strrep(titles{k}, ' ', '_')), t.Position);
    o377_chk(sprintf('side_%s_group_inner', strrep(titles{k}, ' ', '_')), tg.InnerPosition);
    delete(tg);
end
tg = uitabgroup(uf, 'Position', [10 10 300 200]); uitab(tg, 'Title', 'A'); t = uitab(tg, 'Title', 'Second tab');
o377_wait(@() t.Position(4) == 175);
tg.TabLocation = 'left';
o377_wait(@() t.Position(4) == 198);
o377_chk('side_two', t.Position);
o377_chk('side_two_group_inner', tg.InnerPosition);
delete(tg);
% Made with its location: R2025b's group goes on reading the strip it had before its tabs came.
tg = uitabgroup(uf, 'Position', [10 10 300 200], 'TabLocation', 'left'); t = uitab(tg, 'Title', 'Second tab');
o377_wait(@() t.Position(4) == 198);
o377_chk('side_made_tab', t.Position);
fprintf('CHK|side_made_group_inner|%s|div=ADR0411\n', mat2str(tg.InnerPosition));
delete(tg);

% --- a titled panel's content box ---------------------------------------------------------------
% A band of a line, 4 pixels and the border width, with the border width round it when it is drawn.
cases = {
    'line1_12', {}
    'line1_9', {'FontSize', 9}
    'line1_20', {'FontSize', 20}
    'line0', {'BorderWidth', 0}
    'line3', {'BorderWidth', 3}
    'line1p5', {'BorderWidth', 1.5}
    'line3_bottom', {'BorderWidth', 3, 'TitlePosition', 'leftbottom'}
    'none1', {'BorderType', 'none'}
    'none3', {'BorderType', 'none', 'BorderWidth', 3}
    'none1_20', {'BorderType', 'none', 'FontSize', 20}
    };
for k = 1:size(cases, 1)
    h = uipanel(uf, 'Position', [10 10 200 100], 'Title', 'P', cases{k, 2}{:});
    g = uigridlayout(h, [1 1], 'Padding', [0 0 0 0]); b = uibutton(g);
    u5_settle(b, bstart);
    u5_rect(sprintf('box_%s', cases{k, 1}), g.Position, 0.01);
    o377_chk(sprintf('box_%s_inner', cases{k, 1}), h.InnerPosition);
    delete(h);
end
o = uipanel(uf, 'Position', [10.4 10.6 200.3 100.2], 'Title', 'P');
u5_settle(o, pstart);
o377_chk('free_panel_inner', o.InnerPosition);
delete(o);

% --- a titled scrollable panel ------------------------------------------------------------------
% It scrolls its content box: probe_47's panel shows 61.23 pixels of 169 at once, reads 108.77 at
% the top, scrolls 108 whole pixels to 0.77 at the bottom, and cuts an asked place down to a pixel.
w = uipanel(uf, 'Position', [10 10 200 100], 'Scrollable', 'on', 'Title', 'W');
uilabel(w, 'Position', [10 150 100 20]); o377_settled(w); delete(w);
cases = {
    'p12', {'Title', 'P'}, [10 10 200 100]
    'p9', {'Title', 'P', 'FontSize', 9}, [10 10 200 100]
    'p20', {'Title', 'P', 'FontSize', 20}, [10 10 200 100]
    'pbottom', {'Title', 'P', 'TitlePosition', 'leftbottom'}, [10 10 200 100]
    'pnone', {'Title', 'P', 'BorderType', 'none'}, [10 10 200 100]
    'pline3', {'Title', 'P', 'BorderWidth', 3}, [10 10 200 100]
    'ptall', {'Title', 'P'}, [10 10 200 150]
    'pplain', {}, [10 10 200 100]
    };
for k = 1:size(cases, 1)
    h = uipanel(uf, 'Position', cases{k, 3}, 'Scrollable', 'on', cases{k, 2}{:});
    uilabel(h, 'Position', [10 -50 100 20], 'Text', 'below');
    uilabel(h, 'Position', [300 10 100 20], 'Text', 'right');
    uilabel(h, 'Position', [10 150 100 20], 'Text', 'above');
    key = cases{k, 1};
    % Each step goes somewhere new, so that a read can wait for R2025b's view to have moved.
    v = o377_settled(h); o377_chk([key '_start'], v);
    v = o377_scrolled(h, v, 'bottom'); o377_chk([key '_bottom'], v);
    v = o377_scrolled(h, v, 'right'); o377_chk([key '_right'], v);
    v = o377_scrolled(h, v, 'top'); o377_chk([key '_top'], v);
    v = o377_scrolled(h, v, 50, 50); o377_chk([key '_pair'], v);
    v = o377_scrolled(h, v, 1, 1); o377_chk([key '_one'], v);
    v = o377_scrolled(h, v, 50.3, 50.3); o377_chk([key '_frac_low'], v);
    v = o377_scrolled(h, v, 'top'); o377_chk([key '_top_again'], v);
    v = o377_scrolled(h, v, 50.7, 50.7); o377_chk([key '_frac_high'], v);
    v = o377_scrolled(h, v, 1, 500); o377_chk([key '_over'], v);
    v = o377_scrolled(h, v, 1, -20); o377_chk([key '_under'], v);
    delete(h);
end
for t = {'P', ''}
    h = uipanel(uf, 'Position', [10 10 200 100], 'Scrollable', 'on', 'Title', t{1});
    uilabel(h, 'Position', [10 10 100 300]);
    key = sprintf('tall_only_%d', isempty(t{1}));
    v = o377_settled(h); o377_chk([key '_start'], v);
    v = o377_scrolled(h, v, 'bottom'); o377_chk([key '_bottom'], v);
    delete(h);
end
delete(uf);

function o377_chk(key, v)
% One rectangle or location, whole pixels or exact binary fractions, as one exact line.
fprintf('CHK|%s|%s|exact\n', key, mat2str(v));
end

function o377_wait(ready)
% Waits for R2025b's view to have laid a component out (ready() true), then a little longer. An
% engine that lays out at once is through at the first look.
t = tic;
while toc(t) < 10 && ~ready()
    drawnow;
    pause(0.2);
end
pause(0.3); drawnow;
end

function v = o377_settled(h)
% A scrollable panel's location once R2025b has measured it: it reads [1 1] until then.
t = tic;
v = h.ScrollableViewportLocation;
while toc(t) < 10 && isequal(v, [1 1])
    drawnow;
    pause(0.2);
    v = h.ScrollableViewportLocation;
end
pause(0.3); drawnow;
v = h.ScrollableViewportLocation;
end

function v = o377_scrolled(h, was, varargin)
% Scrolls and waits for the location to leave where it was (R2025b's view moves some tenths of a
% second later), then reads it once it has stood still.
scroll(h, varargin{:});
t = tic;
v = h.ScrollableViewportLocation;
while toc(t) < 5 && isequal(v, was)
    drawnow;
    pause(0.2);
    v = h.ScrollableViewportLocation;
end
pause(0.3); drawnow;
v = h.ScrollableViewportLocation;
end
