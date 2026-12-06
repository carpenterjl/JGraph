% record: -noFigureWindows
% Open item 365 (ADR 0399): evalc's capture of a warning keeps R2025b's bracket marks, its linked backtrace
% (a built-in's ends in a blank line) and the verbose line, shown with \b for a backspace and \n for a line end,
% this file as <F>; the verbose and backtrace settings read as settings, not as a message; the out-of-order
% warning; an MException's dot methods asked too much; MException arrays from brackets, subscripts and the
% shape verbs, their read-only properties and their methods; addCorrection; matlab.desktop.commandwindow.size
% asked for two outputs and which/exist of it; a called file's syntax error in getReport.
global OI365LIB
lib = tempname;
mkdir(lib);
OI365LIB = lib;
put(fullfile(lib, 'oi365bad.m'), {'function oi365bad()', 'a = 1;', 'b = (a + 2;', 'end'});
addpath(lib);
A = [1 1; 1 1];
b = [1; 2];
warning('on', 'backtrace');
warning('off', 'verbose');

% --- evalc's capture of a warning ---------------------------------------------------------------
chk('cap_id', cap(evalc('wid()')));
chk('cap_plain', cap(evalc('wplain()')));
chk('cap_deep', cap(evalc('wdeep()')));
chk('cap_builtin', cap(evalc('wbuiltin(A, b)')));
chk('cap_anon', cap(evalc('wanon()')));
chk('cap_anon_text', cap(evalc('f = @() warning(''anon t''); f();')));
chk('cap_two', cap(evalc('wplain(); wplain()')));
chk('cap_mid', cap(evalc('fprintf(''a\n''); wplain(); fprintf(''b\n'')')));
chk('cap_long', cap(evalc('wlong()')));
chk('cap_count', sprintf('%d', numel(strrep(evalc('wplain()'), [mfilename('fullpath') '.m'], '<F>'))));
warning('off', 'backtrace');
chk('cap_id_off', cap(evalc('wid()')));
chk('cap_deep_off', cap(evalc('wdeep()')));
chk('cap_builtin_off', cap(evalc('wbuiltin(A, b)')));
chk('cap_count_off', sprintf('%d', numel(evalc('wplain()'))));
warning('on', 'backtrace');
warning('on', 'verbose');
chk('cap_verbose', cap(evalc('wid()')));
chk('cap_verbose_noid', cap(evalc('wplain()')));
chk('cap_verbose_builtin', cap(evalc('wbuiltin(A, b)')));
warning('off', 'backtrace');
chk('cap_verbose_off', cap(evalc('wid()')));
warning('on', 'backtrace');
warning('off', 'verbose');
warning('off', 'oi365:w');
chk('cap_disabled', cap(evalc('wid()')));
warning('on', 'oi365:w');

% --- the verbose and backtrace settings ---------------------------------------------------------
r = warning('verbose'); q = warning('query', 'verbose');
chk('set_verbose_bare', sprintf('%s %s %s', r.identifier, r.state, q.state));
warning('off', 'verbose');
r = warning('verbose', 'on'); q = warning('query', 'verbose');
chk('set_verbose_on', sprintf('%s %s %s', r.identifier, r.state, q.state));
r = warning('verbose', 'off'); q = warning('query', 'verbose');
chk('set_verbose_off', sprintf('%s %s %s', r.identifier, r.state, q.state));
r = warning('backtrace'); q = warning('query', 'backtrace');
chk('set_backtrace_bare', sprintf('%s %s %s', r.identifier, r.state, q.state));
r = warning('backtrace', 'OFF'); q = warning('query', 'backtrace');
chk('set_backtrace_off', sprintf('%s %s %s', r.identifier, r.state, q.state));
warning('on', 'backtrace');
r = warning('VERBOSE'); q = warning('query', 'verbose');
chk('set_verbose_upper', sprintf('%s %s %s', r.identifier, r.state, q.state));
warning('off', 'verbose');
warning('on', 'Verbose'); q = warning('query', 'verbose');
chk('set_on_upper', q.state);
warning('off', 'verbose');
chk('set_silent', cap(evalc('warning(''verbose'', ''on''); warning(''verbose'', ''off'')')));
chk('set_query', caught(@() warning('verbose', 'query')));
chk('set_bogus', caught(@() warning('backtrace', 'error')));
chk('set_badopt', caught(@() warning('verbose', 1)));
chk('set_maxrhs', caught(@() warning('verbose', 'on', 'extra')));
chk('set_error_verbose', caught(@() warning('error', 'Verbose')));
chk('set_debug_on', caught(@() warning('debug', 'on')));
chk('set_debug_off', caught(@() warning('debug', 'off')));
chk('set_debug_bare', caught(@() warning('debug')));
warning('off', 'all'); q = warning('query', 'backtrace'); warning('on', 'all'); r = warning('query', 'verbose');
chk('set_all_leaves', sprintf('%s %s', q.state, r.state));
chk('order_id_on', ordered('oi365:x', 'on'));
chk('order_id_query', ordered('oi365:x', 'query'));
chk('order_all_off', ordered('all', 'off'));
chk('order_text_on', ordered('x %s', 'on'));
warning('off', 'backtrace');
chk('order_id_on_off', ordered('oi365:x', 'ON'));
warning('on', 'backtrace');

% --- an MException's dot methods asked too much -------------------------------------------------
me = MException('oi365:top', 'Top %d', 5);
m2 = MException('oi365:two', 'second');
try
    error('oi365:caught', 'was caught');
catch was
end
chk('dot_throw_arg', caught(@() me.throw(1)));
chk('dot_throwascaller_arg', caught(@() me.throwAsCaller(1)));
chk('dot_rethrow_arg', caught(@() was.rethrow(1)));
chk('fn_throw_arg', caught(@() throw(me, 1)));
try
    x = me.throw(); %#ok<NASGU>
    chk('dot_throw_out', 'no error');
catch e
    chk('dot_throw_out', said(e));
end
try
    x = was.rethrow(); %#ok<NASGU>
    chk('dot_rethrow_out', 'no error');
catch e
    chk('dot_rethrow_out', said(e));
end
try
    x = me.throwAsCaller(); %#ok<NASGU>
    chk('dot_throwascaller_out', 'no error');
catch e
    chk('dot_throwascaller_out', said(e));
end
try
    x = throw(me); %#ok<NASGU>
    chk('fn_throw_out', 'no error');
catch e
    chk('fn_throw_out', said(e));
end
try
    [x, y] = me.getReport(); %#ok<ASGLU>
    chk('dot_getreport_two', 'no error');
catch e
    chk('dot_getreport_two', said(e));
end
try
    [x, y] = me.addCause(m2); %#ok<ASGLU>
    chk('dot_addcause_two', 'no error');
catch e
    chk('dot_addcause_two', said(e));
end
chk('dot_addcorrection', caught(@() me.addCorrection(1)));
chk('fn_addcorrection', caught(@() addCorrection(me, 1)));
chk('dot_addcorrection_none', caught(@() me.addCorrection()));
chk('fn_addcorrection_none', caught(@() addCorrection()));
chk('fn_addcorrection_type', caught(@() addCorrection('x', 1)));
chk('fn_addcorrection_three', caught(@() addCorrection(me, 1, 2)));
chk('dot_addcorrection_three', caught(@() me.addCorrection(1, 2)));

% --- MException arrays --------------------------------------------------------------------------
arr = [me m2];
chk('arr_row', shown(arr));
chk('arr_col', shown([me; m2]));
chk('arr_empty_piece', shown([me, []]));
chk('arr_empty_first', shown([[] me]));
chk('arr_struct', caught(@() [me, struct('a', 1)]));
chk('arr_number', caught(@() [me, 1]));
chk('arr_char', caught(@() [me, 'x']));
chk('arr_cell', caught(@() [me, {1}]));
chk('arr_ids', strjoin({arr.identifier}, ','));
chk('arr_messages', strjoin({arr.message}, ','));
chk('arr_pick', sprintf('%s %s %s', shown(arr(2)), arr(2).identifier, arr(end).message));
chk('arr_pick_many', sprintf('%s %s', shown(arr([2 1])), shown(arr(logical([1 0])))));
chk('arr_pick_none', class(arr(1:0)));
chk('arr_cat', sprintf('%s %s %s', shown(cat(1, me, m2)), shown(horzcat(me, m2)), shown(vertcat(me, m2))));
chk('arr_repmat', shown(repmat(me, 2, 2)));
chk('arr_turn', sprintf('%s %s', shown(arr'), shown(arr.')));
chk('arr_reshape', shown(reshape([me m2 me m2], 2, 2)));
t = fliplr(arr);
chk('arr_fliplr', sprintf('%s %s', shown(t), t(1).identifier));
x = me;
x(2) = m2;
chk('arr_grow', sprintf('%s %s', shown(x), x(2).message));
chk('arr_gap', caught(@() gapped(me, m2)));
z = arr;
z(1) = [];
chk('arr_delete', sprintf('%s %s', shown(z), z.identifier));
chk('arr_is', sprintf('%d %d %d %d %d %d', isa(arr, 'MException'), isstruct(arr), isobject(arr), ...
    ismethod(arr, 'throw'), isscalar(arr), isempty(arr)));
chk('arr_isequal', sprintf('%d %d', isequal(arr, arr), isequal(arr(1), me)));
chk('empty_bare', shown(MException.empty));
chk('empty_sized', shown(MException.empty(0, 3)));
chk('empty_nonzero', caught(@() MException.empty(2, 3)));
chk('empty_joined', shown([MException.empty(1, 0) me]));
chk('arr_getreport', caught(@() arr.getReport()));
chk('arr_addcause', caught(@() arr.addCause(me)));
chk('arr_throw', caught(@() arr.throw()));
chk('arr_rethrow', caught(@() arr.rethrow()));
chk('arr_throwascaller', caught(@() arr.throwAsCaller()));
chk('arr_addcorrection', caught(@() arr.addCorrection(1)));
chk('arr_nosuch', caught(@() arr.nosuch));
chk('arr_length', caught(@() arr.length()));
try
    arr(1).message = 'z';
    chk('arr_write_element', 'no error');
catch e
    chk('arr_write_element', said(e));
end
y = arr;
try
    [y.message] = deal('p', 'q');
    chk('arr_write_list', 'no error');
catch e
    chk('arr_write_list', said(e));
end
w = me;
try
    w.message = 'z';
    chk('me_write', 'no error');
catch e
    chk('me_write', said(e));
end
try
    w.newfield = 1;
    chk('me_write_new', 'no error');
catch e
    chk('me_write_new', said(e));
end

% --- matlab.desktop.commandwindow.size ----------------------------------------------------------
try
    [c1, c2] = matlab.desktop.commandwindow.size; %#ok<ASGLU>
    chk('cw_two_bare', 'no error');
catch e
    chk('cw_two_bare', said(e));
end
try
    [c1, c2] = matlab.desktop.commandwindow.size(); %#ok<ASGLU>
    chk('cw_two_paren', 'no error');
catch e
    chk('cw_two_paren', said(e));
end
try
    [c1, c2, c3] = matlab.desktop.commandwindow.size; %#ok<ASGLU>
    chk('cw_three_bare', 'no error');
catch e
    chk('cw_three_bare', said(e));
end
chk('cw_input', caught(@() matlab.desktop.commandwindow.size(1)));
chk('cw_which', ml(which('matlab.desktop.commandwindow.size')));
wa = which('matlab.desktop.commandwindow.size', '-all');
chk('cw_which_all', sprintf('%s %s %s', class(wa), mat2str(size(wa)), ml(wa{1})));
chk('cw_which_said', ml(strtrim(evalc('which matlab.desktop.commandwindow.size'))));
chk('cw_exist', sprintf('%d %d %d', exist('matlab.desktop.commandwindow.size'), ...
    exist('matlab.desktop.commandwindow.size', 'file'), exist('matlab.desktop.commandwindow.size', 'builtin')));

% --- a called file's syntax error ---------------------------------------------------------------
try
    oi365bad();
catch e
    r = splitlines(e.getReport());
    chk('syn_header', regexprep(r{1}, 'File: .*\\', 'File: '));
    at = find(startsWith(r, 'Error in'), 1);
    chk('syn_error_in', sprintf('%s / %s / %s', r{at}, strtrim(r{at + 1}), strtrim(r{at + 2})));
    chk('syn_stack', sprintf('%d', numel(e.stack)));
    chk('syn_basic', sprintf('%d', numel(splitlines(e.getReport('basic')))));
end
rmpath(lib);
rmdir(lib, 's');

function wid()
warning('oi365:w', 'hello %d', 3);
end

function wplain()
warning('plain one');
end

function wdeep()
wid();
end

function wbuiltin(A, b)
x = A \ b; %#ok<NASGU>
end

function wanon()
f = @() warning('anon w');
f();
end

function wlong()
warning([repmat('a', 1, 200) ' bbb']);
end

function gapped(me, m2)
y = me;
y(3) = m2; %#ok<NASGU>
end

function out = ordered(first, second)
lastwarn('', '');
s = evalc('warning(first, second)');
[m, id] = lastwarn;
out = sprintf('%s # %s # %s', cap(s), id, m);
end

function s = cap(s)
s = strrep(s, [mfilename('fullpath') '.m'], '<F>');
s = strrep(s, char(8), '\b');
s = strrep(s, char(13), '\r');
s = strrep(s, newline, '\n');
end

function s = ml(s)
s = regexprep(s, '^.*\\toolbox\\', '<ML>\\toolbox\\');
end

function s = shown(v)
s = sprintf('%s%s', class(v), mat2str(size(v)));
end

function out = said(e)
out = sprintf('ERR %s %s', e.identifier, strrep(e.message, newline, ' / '));
end

function out = caught(h)
try
    h();
    out = 'no error';
catch e
    out = said(e);
end
end

function put(path, lines)
fid = fopen(path, 'w');
for q = 1:numel(lines)
    fprintf(fid, '%s\n', lines{q});
end
fclose(fid);
end

function chk(name, v, rule)
if nargin < 3
    rule = 'exact';
end
fprintf('CHK|%s|%s|%s\n', name, v, rule);
end
