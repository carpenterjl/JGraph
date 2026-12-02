% record: -noFigureWindows
% Open item 357 (ADR 0391): an MException's methods called with a dot (me.addCause(c), me.getReport,
% me.throw()), their refusals, rethrow of an exception no catch bound, methods and ?MException's 24-entry
% method list, MException.last outside the prompt; a report's carets under a dynamic field reference.
me = MException('oi357:top', 'Top %d', 5);
c1 = MException('oi357:one', 'cause one');
c2 = MException('oi357:two', 'cause two');

% --- dot calls ----------------------------------------------------------------------------------
m2 = me.addCause(c1);
chk('dot_addcause', sprintf('%d %s %s', numel(m2.cause), m2.cause{1}.identifier, m2.message));
m3 = me;
m3 = m3.addCause(c2);
chk('dot_addcause_self', sprintf('%d %s', numel(m3.cause), m3.cause{1}.message));
m4 = me.addCause(c1).addCause(c2);
chk('dot_addcause_chain', sprintf('%d %s %s', numel(m4.cause), m4.cause{1}.identifier, m4.cause{2}.identifier));
chk('dot_addcause_message', me.addCause(c1).message);
chk('fn_addcause', sprintf('%d', numel(addCause(me, c2).cause)));
chk('dot_addcause_bad', caught(@() me.addCause(5)));
chk('dot_addcause_none', caught(@() me.addCause()));
chk('dot_getreport', me.getReport());
chk('dot_getreport_bare', me.getReport);
chk('dot_getreport_basic', me.getReport('basic'));
chk('dot_getreport_options', me.getReport('extended', 'hyperlinks', 'off'));
chk('dot_getreport_cause', strrep(m2.getReport(), newline, ' / '));
chk('dot_throw', caught(@() me.throw()));
chk('dot_throwascaller', caught(@() me.throwAsCaller()));
chk('dot_identifier', me.identifier);
chk('dot_isequal', sprintf('%d %d', me.isequal(me), me.isequal(c1)));
chk('dot_eq_ne', sprintf('%d %d', me.eq(me), me.ne(me)));
chk('dot_nosuch', caught(@() me.nosuch()));
chk('dot_nosuch_bare', caught(@() me.nosuch));
try
    throw(me);
catch err
end
chk('dot_rethrow_caught', caught(@() err.rethrow()));
err2 = err.addCause(c1);
chk('caught_addcause', sprintf('%d %s', numel(err2.cause), err2.identifier));
chk('caught_addcause_report', strrep(err2.getReport('basic'), newline, ' / '));

% --- rethrow takes only a caught exception ------------------------------------------------------
chk('rethrow_uncaught', caught(@() rethrow(me)));
chk('rethrow_uncaught_dot', caught(@() me.rethrow()));
chk('rethrow_uncaught_cause', caught(@() rethrow(addCause(me, err))));
try
    error('oi357:raised', 'raised');
catch e1
end
e2 = e1;
chk('rethrow_copy', caught(@() rethrow(e2)));
chk('rethrow_addcause', caught(@() rethrow(addCause(e1, me))));
holder = {e1};
chk('rethrow_cell', caught(@() rethrow(holder{1})));
s = struct('f', e1);
chk('rethrow_field', caught(@() rethrow(s.f)));
chk('rethrow_struct', caught(@() rethrow(struct('message', 'm', 'identifier', 'oi357:s'))));
chk('throw_extra', caught(@() throw(me, 1)));
chk('last_in_code', caught(@() MException.last));
chk('last_reset', caught(@() MException.last('reset')));

% --- methods and the metaclass ------------------------------------------------------------------
chk('ismethod', sprintf('%d %d %d %d %d', ismethod(me, 'addCause'), ismethod(me, 'getReport'), ismethod(me, 'last'), ...
    ismethod(me, 'getUsing'), ismethod(me, 'identifier')));
m = methods(me);
chk('methods_value', strjoin(m', ','));
m = methods('MException');
chk('methods_name', strjoin(m', ','));
m = methods('MException', '-full');
chk('methods_full_count', sprintf('%d', numel(m)));
for k = 1:numel(m)
    chk(sprintf('methods_full%d', k), m{k});
end
chk('methods_printed', strrep(evalc('methods(me)'), newline, '/'));
chk('methods_full_printed', strrep(evalc('methods(''MException'', ''-full'')'), newline, '/'));
mc = ?MException;
chk('mc_class', sprintf('%s # %s # sealed=%d # abstract=%d # handle=%d', mc.Name, mc.Description, mc.Sealed, mc.Abstract, mc.HandleCompatible));
ml = mc.MethodList;
chk('mc_nmethods', sprintf('%d %s', numel(ml), mat2str(size(ml))));
for k = 1:numel(ml)
    q = ml(k);
    chk(sprintf('mc_method%d', k), sprintf('%s # %s # static=%d # abstract=%d # sealed=%d # hidden=%d # in=%s %s # out=%s %s # %s # %s', ...
        q.Name, q.Access, q.Static, q.Abstract, q.Sealed, q.Hidden, strjoin(q.InputNames', ','), mat2str(size(q.InputNames)), ...
        strjoin(q.OutputNames', ','), mat2str(size(q.OutputNames)), q.Description, q.DefiningClass.Name));
end
chk('mc_names', strjoin({ml.Name}, ','));

% --- carets under a dynamic field ---------------------------------------------------------------
s = struct('a', 1, 'ab', [1 2], 'c', struct('b', 4), 'd', {{1}});
f = 'zz';
g = 'ab';
cases = {@() c01(s, f), @() c02(s), @() c03(s, f), @() c04(s, g), @() c05(s, g), @() c06(s), @() c07(s, f), ...
    @() c08(s, f), @() c09(f), @() c10(s, f), @() c11(s, f), @() c12(s, f), @() c13(s, f), @() c14(s, f), ...
    @() c15(s, g), @() c16(s, f), @() c17(s)};
for k = 1:numel(cases)
    try
        cases{k}();
        chk(sprintf('caret%02d', k), 'no error');
    catch e
        r = splitlines(e.getReport('extended', 'hyperlinks', 'off'));
        at = find(startsWith(r, 'Error in'), 1);
        chk(sprintf('caret%02d', k), sprintf('%s # %s / %s / %s', e.identifier, r{at}, r{at + 1}, r{at + 2}));
    end
end

function out = caught(h)
try
    h();
    out = 'no error';
catch e
    out = sprintf('ERR %s %s', e.identifier, strrep(e.message, newline, ' / '));
end
end

function chk(name, v, rule)
if nargin < 3
    rule = 'exact';
end
fprintf('CHK|%s|%s|%s\n', name, v, rule);
end

function c01(s, f)
v = s.(f); %#ok<NASGU>
end

function c02(s)
v = s.(['z' 'q']); %#ok<NASGU>
end

function c03(s, f)
v = s.c.(f); %#ok<NASGU>
end

function c04(s, g)
v = s.(g).b; %#ok<NASGU>
end

function c05(s, g)
v = s.(g)(3); %#ok<NASGU>
end

function c06(s)
v = s.('d'){2}; %#ok<NASGU>
end

function c07(s, f)
v = 1 + s.(f); %#ok<NASGU>
end

function c08(s, f)
v = s.(f) + 1; %#ok<NASGU>
end

function c09(f)
s = 5; s.(f) = 3; %#ok<NASGU>
end

function c10(s, f)
s2 = [s s]; v = s2(2).(f); %#ok<NASGU>
end

function c11(s, f)
v = s.(upper(f)); %#ok<NASGU>
end

function c12(s, f)
v = s.c.(f).(f); %#ok<NASGU>
end

function c13(s, f)
x = numel(s.(f)); %#ok<NASGU>
end

function c14(s, f)
   v   =   s . (f) ; %#ok<NASGU>
end

function c15(s, g)
v = s.(g)(1).x; %#ok<NASGU>
end

function c16(s, f)
x = s.(f), y = 2; %#ok<NASGU,NOPRT>
end

function c17(s)
v = s.zz; %#ok<NASGU>
end
