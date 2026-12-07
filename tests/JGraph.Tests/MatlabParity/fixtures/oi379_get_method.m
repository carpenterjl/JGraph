% record: -noFigureWindows
% Open item 379 (ADR 0406): a metaproperty's GetMethod and SetMethod. A property with no accessor
% answers a 0-by-0 function_handle in R2025b (a class's property, a graphics object's, a property
% added to one object); one with get. or set. methods answers a handle. What the empty handle is:
% its class, size and emptiness, the class questions, equality with [], func2str's refusal, the echo.
mc = ?Oi379Cls;
names = {mc.PropertyList.Name};
for k = 1:numel(names)
    p = mc.PropertyList(k);
    fprintf('CHK|cls_%s_get|%s|exact\n', names{k}, describe(p.GetMethod));
    fprintf('CHK|cls_%s_set|%s|exact\n', names{k}, describe(p.SetMethod));
end

o = Oi379Cls;
q = findprop(o, 'Plain');
fprintf('CHK|find_plain_get|%s|exact\n', describe(q.GetMethod));
q = findprop(o, 'Both');
fprintf('CHK|find_both_set|%s|exact\n', describe(q.SetMethod));

g = mc.PropertyList(1).GetMethod;
fprintf('CHK|g_isa|%d %d %d %d %d|exact\n', isa(g, 'function_handle'), isnumeric(g), isstruct(g), isobject(g), iscell(g));
fprintf('CHK|g_empty|%d %d %d|exact\n', isempty(g), numel(g), ndims(g));
fprintf('CHK|g_eq|%d %d|exact\n', isequal(g, []), isequal(g, mc.PropertyList(2).SetMethod));
fprintf('CHK|g_eq_self|%d|exact\n', isequal(g, mc.PropertyList(1).SetMethod));
fprintf('CHK|g_cellfun|%d|exact\n', cellfun(@isempty, {g}));
try
    s = func2str(g);
    fprintf('CHK|g_func2str|%s|exact\n', s);
catch err
    fprintf('CHK|g_func2str|ERR %s / %s|exact\n', err.identifier, err.message);
end
txt = evalc('g');
fprintf('CHK|g_echo|%s|exact\n', strrep(txt, newline, '\n'));
txt = evalc('disp(g)');
fprintf('CHK|g_disp|[%s]|exact\n', strrep(txt, newline, '\n'));
c = [g, @sin];
fprintf('CHK|g_cat_handle|%s %s %s|exact\n', class(c), mat2str(size(c)), func2str(c));

f = figure('Visible', 'off');
l = line(axes(f), 1:3, 1:3);
pl = findprop(l, 'XData');
fprintf('CHK|line_get|%s|exact\n', describe(pl.GetMethod));
fprintf('CHK|line_set|%s|exact\n', describe(pl.SetMethod));
delete(f);

% A component's property with an accessor names R2025b's own internal file (MultilineTextComponent.m
% for a button's Text); this build has no such file, and answers the empty handle.
uf = uifigure('Visible', 'off');
pb = findprop(uibutton(uf), 'Text');
fprintf('CHK|div_button_text_get|%s|div=ADR0406\n', describe(pb.GetMethod));
delete(uf);

function s = describe(v)
if isa(v, 'function_handle') && ~isempty(v)
    s = sprintf('%s %s', class(v), mat2str(size(v)));
else
    s = sprintf('%s %s empty=%d', class(v), mat2str(size(v)), isempty(v));
end
end
