% record: -noFigureWindows
% Open items 380 and 388 (ADR 0414): addprop on graphics objects and on a dynamicprops class, and the
% matlab.metadata.DynamicProperty handle it answers. A figure, an axes, a plotted line and a uifigure
% button each take a property: it reads [] and can be written, get/set/isprop/fieldnames/properties/
% findprop see it (names in exactly their case), a duplicate or a built-in name is PropertyInUse, and
% delete(p) removes it. Then GetMethod and SetMethod change reads and writes; Hidden, GetAccess,
% SetAccess and AbortSet as R2025b answers them; a class deriving from dynamicprops.
f = figure('Visible', 'off');
ax = axes(f);
ln = plot(ax, 1:3, 1:3);
uf = uifigure('Visible', 'off');
b = uibutton(uf);
objs = {f, ax, ln, b};
tags = {'fig', 'ax', 'line', 'btn'};
for k = 1:numel(objs)
    h = objs{k};
    t = tags{k};
    chk(t, 'isprop_before', @() isprop(h, 'Foo'));
    before = numel(fieldnames(h));
    p = addprop(h, 'Foo');
    out(t, 'addprop', sprintf('%s %s', class(p), mat2str(size(p))));
    chk(t, 'read', @() h.Foo);
    chk(t, 'get', @() get(h, 'Foo'));
    chk(t, 'isprop', @() isprop(h, 'Foo'));
    h.Foo = 5;
    chk(t, 'read5', @() h.Foo);
    set(h, 'Foo', 'abc');
    chk(t, 'get_abc', @() get(h, 'Foo'));
    chk(t, 'set_lower', @() setread(h, 'foo', 7));
    chk(t, 'get_lower', @() get(h, 'foo'));
    chk(t, 'dot_lower', @() h.foo);
    fn = fieldnames(h);
    out(t, 'fieldnames', sprintf('%s +%d', fn{end}, numel(fn) - before));
    pn = properties(h);
    out(t, 'properties', sprintf('%s %d', pn{end}, isequal(pn, fn)));
    g = get(h);
    out(t, 'get_struct', sprintf('%d', isfield(g, 'Foo')));
    q = findprop(h, 'Foo');
    out(t, 'findprop', sprintf('%s %d', class(q), q == p));
    out(t, 'p_name', p.Name);
    out(t, 'p_attrs', sprintf('Hidden=%d Transient=%d SetObs=%d GetObs=%d AbortSet=%d NonCopyable=%d Dependent=%d Constant=%d', ...
        p.Hidden, p.Transient, p.SetObservable, p.GetObservable, p.AbortSet, p.NonCopyable, p.Dependent, p.Constant));
    out(t, 'p_access', sprintf('%s %s %s', p.GetAccess, p.SetAccess, class(p.GetAccess)));
    out(t, 'p_methods', sprintf('%s %s %d', class(p.GetMethod), mat2str(size(p.SetMethod)), isempty(p.GetMethod)));
    out(t, 'p_defclass', sprintf('%s %s', class(p.DefiningClass), mat2str(size(p.DefiningClass))));
    out(t, 'p_isa', sprintf('%d %d %d %d', isa(p, 'handle'), isa(p, 'meta.property'), isa(p, 'matlab.metadata.Property'), isobject(p)));
    out(t, 'p_valid', sprintf('%d', isvalid(p)));
    chk(t, 'dup', @() addprop(h, 'Foo'));
    chk(t, 'clash_builtin', @() addprop(h, 'Visible'));
    chk(t, 'bad_name', @() addprop(h, '1abc'));
    chk(t, 'num_name', @() addprop(h, 5));
    delete(p);
    chk(t, 'after_delete_isprop', @() isprop(h, 'Foo'));
    chk(t, 'after_delete_read', @() h.Foo);
    out(t, 'p_valid_after', sprintf('%d', isvalid(p)));
    chk(t, 'readd', @() class(addprop(h, 'Foo')));
    chk(t, 'readd_read', @() h.Foo);
end

% Another case of a property's name is a new name.
f2 = figure('Visible', 'off');
chk('x', 'clash_lower', @() class(addprop(f2, 'visible')));
chk('x', 'clash_foo_lower', @() class(addprop(f2, 'foo')));
chk('x', 'num', @() addprop(5, 'Foo'));
chk('x', 'struct', @() addprop(struct('a', 1), 'Foo'));
r = addprop(groot, 'Oi380Root');
out('x', 'root', sprintf('%s %d', class(r), isprop(groot, 'Oi380Root')));
delete(r);
out('x', 'root_gone', sprintf('%d', isprop(groot, 'Oi380Root')));
a1 = axes(f2);
a2 = axes(f2);
pp = addprop([a1, a2], 'Arr');
out('x', 'arr', sprintf('%s %s %d %d', class(pp), mat2str(size(pp)), isprop(a1, 'Arr'), isprop(a2, 'Arr')));
chk('x', 'arr_same', @() addprop([f2, f2], 'Bar'));
pg = addprop(a1, 'Gone');
delete(a1);
out('x', 'owner_deleted', sprintf('%d', isvalid(pg)));
ps = addprop(a2, "StrName");
out('x', 'strname', sprintf('%s %s', ps.Name, class(ps.Name)));
s = set(a2);
out('x', 'setlist', class(s.StrName));
delete(f2);
chk('x', 'deleted', @() addprop(f2, 'Baz'));

% GetMethod and SetMethod.
l = ln;
p = addprop(l, 'Bar');
l.Bar = 3;
p.GetMethod = @(obj) 42;
chk('g', 'get_read', @() l.Bar);
chk('g', 'get_get', @() get(l, 'Bar'));
s = get(l);
chk('g', 'get_struct', @() s.Bar);
chk('g', 'getmethod', @() func2str(p.GetMethod));
p.GetMethod = @(obj) obj.Type;
chk('g', 'get_obj', @() l.Bar);
p.GetMethod = [];
chk('g', 'get_cleared', @() l.Bar);
chk('g', 'getmethod_cleared', @() sprintf('%s %s', class(p.GetMethod), mat2str(size(p.GetMethod))));
chk('g', 'getmethod_num', @() setmeta(p, 'GetMethod', 5));
chk('g', 'getmethod_char', @() setmeta(p, 'GetMethod', 'abc'));
p.GetMethod = @(obj) error('oi380:get', 'boom');
chk('g', 'get_no_output', @() l.Bar);
p.GetMethod = @(obj) obj.Bar + 1;
chk('g', 'get_self', @() l.Bar);
p.GetMethod = [];
p.SetMethod = @(obj, v) setuserdata(obj, v);
l.Bar = 10;
chk('g', 'set_after', @() l.Bar);
chk('g', 'set_userdata', @() l.UserData);
set(l, 'Bar', 20);
chk('g', 'set_after_set', @() l.Bar);
chk('g', 'set_userdata2', @() l.UserData);
p.SetMethod = @(obj, v) error('oi380:set', 'boomset');
chk('g', 'set_error', @() setread(l, 'Bar', 4));
p.SetMethod = @(obj, v) setinnerbar(obj, v);
chk('g', 'set_inner', @() setread(l, 'Bar', 9));
p.SetMethod = [];
l.Bar = 8;
chk('g', 'set_cleared', @() l.Bar);
p.AbortSet = true;
p.SetMethod = @(obj, v) setuserdata(obj, v);
l.Bar = 8;
chk('g', 'abort_same', @() l.UserData);
l.Bar = 9;
chk('g', 'abort_changed', @() l.UserData);
p.SetMethod = [];
p.AbortSet = false;

% Attributes.
p.Hidden = true;
fn = fieldnames(l);
chk('g', 'hidden_listed', @() any(strcmp(fn, 'Bar')));
chk('g', 'hidden_isprop', @() isprop(l, 'Bar'));
chk('g', 'hidden_read', @() l.Bar);
gs = get(l);
chk('g', 'hidden_get', @() isfield(gs, 'Bar'));
p.Hidden = false;
chk('g', 'hidden_2', @() setmeta(p, 'Hidden', 2));
chk('g', 'hidden_abc', @() setmeta(p, 'Hidden', 'abc'));
p.Hidden = false;
chk('g', 'transient_set', @() setmeta(p, 'Transient', true));
chk('g', 'name_set', @() setmeta(p, 'Name', 'Baz'));
chk('g', 'hasdefault_set', @() setmeta(p, 'HasDefault', true));
chk('g', 'default', @() p.DefaultValue);
chk('g', 'getacc_bogus', @() setmeta(p, 'GetAccess', 'bogus'));
p.SetAccess = 'protected';
chk('g', 'setacc_readonly', @() setread(l, 'Bar', 11));
p.GetAccess = 'private';
p.SetAccess = 'private';
chk('g', 'setacc_unsupported', @() setread(l, 'Bar', 11));
chk('g', 'getacc_read', @() l.Bar);
p.SetAccess = 'public';
p.GetAccess = 'public';
chk('g', 'description', @() setmeta(p, 'Description', "words"));
out('g', 'p_props', strjoin(properties(p)', ','));
txt = evalc('disp(p)');
out('g', 'p_disp', strrep(regexprep(txt, '<a href=[^>]*>|</a>', ''), newline, '\n'));
txt = evalc('p');
out('g', 'p_echo', strrep(regexprep(txt, '<a href=[^>]*>|</a>', ''), newline, '\n'));
delete(f);
out('g', 'p_valid_after_owner', sprintf('%d', isvalid(p)));
delete(uf);

% A class deriving from dynamicprops.
o = Oi380Dyn;
q = addprop(o, 'Foo');
chk('u', 'class', @() class(q));
chk('u', 'read', @() o.Foo);
o.Foo = 4;
chk('u', 'read4', @() o.Foo);
chk('u', 'isprop', @() isprop(o, 'Foo'));
chk('u', 'props', @() strjoin(properties(o)', ','));
chk('u', 'fieldnames', @() strjoin(fieldnames(o)', ','));
q.GetMethod = @(obj) obj.Base * 2;
chk('u', 'get_read', @() o.Foo);
q.GetMethod = @(obj) obj.Foo + 1;
chk('u', 'get_self', @() o.Foo);
q.GetMethod = [];
q.SetMethod = @(obj, v) setbase(obj, v);
o.Foo = 21;
chk('u', 'set_base', @() o.Base);
chk('u', 'set_foo', @() o.Foo);
q.SetMethod = @(obj, v) setinner(obj, v);
chk('u', 'set_inner', @() dotwrite(o, 'Foo', 5));
q.SetMethod = [];
q.SetAccess = 'private';
chk('u', 'setacc', @() dotwrite(o, 'Foo', 5));
q.SetAccess = 'public';
q.GetAccess = 'private';
chk('u', 'getacc', @() o.Foo);
q.GetAccess = 'public';
q.Hidden = true;
chk('u', 'hidden_props', @() strjoin(properties(o)', ','));
chk('u', 'hidden_isprop', @() isprop(o, 'Foo'));
q.Hidden = false;
chk('u', 'dup', @() addprop(o, 'Foo'));
chk('u', 'clash', @() addprop(o, 'Base'));
chk('u', 'findprop', @() class(findprop(o, 'Foo')));
chk('u', 'findprop_same', @() findprop(o, 'Foo') == q);
chk('u', 'bad_name', @() addprop(o, '_x'));
delete(q);
chk('u', 'after_delete', @() isprop(o, 'Foo'));
chk('u', 'after_delete_read', @() o.Foo);
o2 = Oi380Dyn;
chk('u', 'other_obj', @() isprop(o2, 'Foo'));
q2 = addprop(o2, 'Bar');
delete(o2);
chk('u', 'owner_deleted', @() isvalid(q2));
chk('u', 'handle_cls', @() addprop(Oi379Cls, 'Foo'));
chk('u', 'isa_dyn', @() isa(o, 'dynamicprops'));
chk('u', 'super', @() strjoin(superclasses(o)', ','));
chk('u', 'methods_has', @() any(strcmp(methods(o), 'addprop')));

function v = setread(h, n, v)
set(h, n, v);
v = h.(n);
end

function v = dotwrite(o, n, v)
o.(n) = v;
v = o.(n);
end

function v = setmeta(p, n, v)
p.(n) = v;
v = p.(n);
end

function setuserdata(obj, v)
obj.UserData = v * 2;
end

function setbase(obj, v)
obj.Base = v;
end

function setinner(obj, v)
obj.Foo = v + 100;
end

function setinnerbar(obj, v)
obj.Bar = v + 100;
end

function chk(t, key, fn)
try
    v = fn();
    out(t, key, desc(v));
catch e
    out(t, key, ['ERR ' e.identifier ' / ' e.message]);
end
end

function out(t, key, s)
s = strrep(s, newline, '\n');
fprintf('CHK|%s_%s|%s|exact\n', t, key, s);
end

function s = desc(v)
if ischar(v)
    s = sprintf('char %s %s', mat2str(size(v)), v);
elseif isnumeric(v) || islogical(v)
    s = sprintf('%s %s %s', class(v), mat2str(size(v)), mat2str(v));
else
    s = sprintf('%s %s', class(v), mat2str(size(v)));
end
end
