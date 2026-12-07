% record: -noFigureWindows
% Open items 373 and 374 (ADR 0408): text beside a datetime or a duration in a sum or a comparison, read as
% R2025b's autoConvertStrings (datetime) and detectFormatFromData (duration) read it, with their refusals (tx, f);
% a datetime, duration, calendarDuration or categorical on the left of a table or timetable refusing it in its
% own words, operators and functions (lt, lf, lr); the floating verbs and not refusing a categorical, a time, a
% cell, a struct or a string array, alone and as a table variable's own function (u, b, op, va, vf); sinpi and
% cospi (spi, sp). Lane 11C's probes p11c1, p11c2, p11c4. Each row runs in a fresh workspace of a function's
% eval and prints r (class, size, value) or the error with its first cause.

% --- tx: text operands -----------------------------------------------------------------------------------------
lefts = {'d', 'datetime(2020, 1, 1)'; 'dv', 'datetime(2020, 1, [1 2])'; 'dz', 'datetime(2020, 1, 1, ''TimeZone'', ''UTC'')';
    'df', 'datetime(2020, 1, 1, ''Format'', ''yyyy-MM-dd'')'; 'u', 'hours(1)'; 'uv', 'hours([1 2])'};
texts = {
    'hms', '''1:00:00'''
    'hms2', '''01:30:00'''
    'shms', '"1:00:00"'
    'chms', '{''1:00:00''}'
    'chms2', '{''1:00:00'', ''2:00:00''}'
    'shms2', '["1:00:00" "2:00:00"]'
    'dhms', '''1:02:00:00'''
    'hm', '''1:30'''
    'ms', '''00:01:30.5'''
    'date', '''2021-01-01'''
    'sdate', '"2021-01-01"'
    'cdate', '{''2021-01-01''}'
    'cdate2', '{''2021-01-01'', ''2019-01-01''}'
    'sdate2', '["2021-01-01" "2019-01-01"]'
    'ddate', '''01-Jan-2020'''
    'ddate2', '''02-Jan-2020'''
    'dtime', '''2020-01-01 12:00:00'''
    'abc', '''abc'''
    'sabc', '"abc"'
    'cabc2', '{''abc'', ''def''}'
    'blank', ''''''
    'sblank', '""'
    'smiss', 'string(missing)'
    'nan', '''NaN'''
    'inf', '''Inf'''
    'minf', '''-Inf'''
    'snan', '"nan"'
    'mixc', '{''1:00:00'', ''abc''}'
    'mixc2', '{''1:00:00'', ''2021-01-01''}'
    'mixc3', '{''2021-01-01'', ''1:00:00''}'
    'mixi', '{''Inf'', ''1:00:00''}'
    'mixb', '{'''', ''1:00:00''}'
    'chm', '[''1:00:00''; ''2:00:00'']'
    'cnum', '{1}'
    'cstr', '{"1:00:00"}'
    'col', '{''1:00:00''; ''2:00:00''}'
    'num1', '''5'''
    'today', '''today'''
    'isod', '''2020-01-01T10:00:00'''
    'dur1d', '''1d'''
};
ops = {'plus', '+'; 'minus', '-'; 'eq', '=='; 'lt', '<'; 'ge', '>='; 'ne', '~='};
for i = 1:size(lefts, 1)
    for j = 1:size(texts, 1)
        for k = 1:size(ops, 1)
            if strcmp(texts{j, 1}, 'today') && ~any(strcmp(ops{k, 1}, {'lt', 'ge'}))
                continue
            end
            fprintf('CHK|tx_%s_%s_%s|%s|exact\n', lefts{i, 1}, texts{j, 1}, ops{k, 1}, ...
                run_row(sprintf('r = %s %s %s;', lefts{i, 2}, ops{k, 2}, texts{j, 2})));
            fprintf('CHK|tx_%s_%s_%s|%s|exact\n', texts{j, 1}, lefts{i, 1}, ops{k, 1}, ...
                run_row(sprintf('r = %s %s %s;', texts{j, 2}, ops{k, 2}, lefts{i, 2})));
        end
    end
end
% Left (ADR 0408's Still open): isequal, max and min of a time beside text; R2025b's datetime guesses
% ('1/2/2020' with its AmbiguousDateString warning, 'Jan 1, 2019'); a size mismatch's MATLAB:dimagree.
rows = {
    'f1', 'r = plus(datetime(2020,1,1), ''1:00:00'');'
    'f2', 'r = minus(datetime(2020,1,1), ''2019-12-31'');'
    'f3', 'r = eq(hours(1), ''1:00:00'');'
    'f4', 'r = lt(datetime(2020,1,1), ''2021-01-01'');'
    'f8', 'r = datetime(2020,1,1) .* ''1:00:00'';'
    'f9', 'r = hours(1) .* ''1:00:00'';'
    'f11', 'r = datetime(2020,1,1) + ''1:00:00'' + ''1:00:00'';'
    'f12', 'r = hours(1) == ''60:00'';'
    'f13', 'r = hours(25) == ''1:01:00:00'';'
    'f14', 'r = hours([1 2]) == {''1:00:00'', ''abc''};'
    'f15', 'r = hours([1 2 3]) == ["1:00:00" "x" "3:00:00"];'
    'f16', 'r = datetime(2020,1,1) + {''1:00:00''; ''2:00:00''};'
    'f18', 'r = datetime(2020,1,1) < {''2019-01-01'', ''2021-01-01''};'
    'f19', 'r = hours(1) ~= "1:00:00";'
    'f20', 'r = datetime(2020,1,1) - ''1:00:00'';'
    'f21', 'r = ''2020-01-02'' - datetime(2020,1,1);'
    'f22', 'r = datetime(2020,1,1,''TimeZone'',''America/New_York'') == ''2020-01-01'';'
    'f23', 'r = datetime(2020,1,1) + ''00:00:01.5'';'
    'f25', 'r = seconds(90) == ''1:30'';'
    'f26', 'r = seconds(90) == ''00:01:30'';'
    'f27', 'r = days(1) == ''24:00:00'';'
    'f28', 'r = hours(1) < ''abc'';'
    'f29', 'r = datetime(2020,1,1) == ''NaT'';'
    'f30', 'r = datetime(2020,1,1) + ''NaT'';'
    'f31', 'd = datetime(2020,1,1,''TimeZone'',''America/New_York''); r = d - ''2020-01-01 05:00:00'';'
    'f32', 'r = datetime(2020,1,1) - {''Inf'', ''1:00:00''};'
    'f33', 'r = char(string(datetime(2020,1,1) + hours(1)));'
    'f34', 'r = char(string(datetime(2020,1,1) + ''1:00:00''));'
    'f35', 'r = char(join(string(datetime(2020,1,1) + {''1:00:00''; ''2:30:00''})));'
    'f36', 'r = char(string(datetime(2020,1,1,''Format'',''yyyy-MM-dd'') + ''1:00:00''));'
    'z1', 'r = datetime(2020,1,1) + {};'
    'z2', 'r = datetime(2020,1,1) < {};'
    'z3', 'r = hours(1) == {};'
    'z4', 'r = datetime.empty < ''2020-01-01'';'
    'z5', 'r = datetime.empty + ''1:00:00'';'
    'z6', 'r = NaT + ''1:00:00'';'
    'z7', 'r = NaT < ''2020-01-01'';'
    'z8', 'r = duration.empty == ''1:00:00'';'
    'z9', 'r = hours(1) == string.empty;'
    'z10', 'r = datetime(2020,1,1) + string.empty;'
    'z11', 'r = datetime(2020,1,1) + cell(1, 0);'
    'z12', 'r = hours([1 2]) == cell(1, 0);'
    'z13', 'r = seconds(1) + table();'
    'z14', 'r = datetime(2020,1,1) < table();'
    'z15', 'r = sin(table());'
    'z16', 'r = sinpi(table());'
    'z17', 'r = seconds(1) + table(zeros(0, 1));'
    'z18', 'r = sin(table(categorical(cell(0, 1))));'
};
for i = 1:size(rows, 1)
    fprintf('CHK|%s|%s|exact\n', rows{i, 1}, run_row(rows{i, 2}));
end
% A sum's datetime with the default format shows a time of day by its own moments.
fm = {'datetime(2020,1,1,1,0,0) - hours(1)', 'datetime(2020,1,1) + hours(1)', 'datetime(2020,1,1) + days(1)', ...
    'datetime(2020,1,1) + hours(24)', 'datetime(2020,1,[1 2]) + hours([0 1])', 'datetime(2020,1,1) + 1.5', ...
    'datetime(2020,1,1) - 0.25', 'datetime(2020,1,1,''TimeZone'',''America/New_York'') + hours(1)', ...
    'datetime(2020,1,1,''TimeZone'',''America/New_York'') + hours(24)', 'datetime(2020,1,1,1,0,0) + hours(23)', ...
    'datetime(2020,1,1) + caldays(1)', 'datetime(2020,1,1) + calendarDuration(0,0,0,1,0,0)', ...
    'datetime(2020,1,1) + seconds(0.5)', 'hours(1) + datetime(2020,1,1)', ...
    'datetime(2020,1,1,1,0,0) - hours(1) + hours(2)', 'NaT + hours(1)', 'datetime(2020,1,1) + milliseconds(1)', ...
    'datetime(2020,1,1,''Format'',''yyyy-MM-dd HH:mm'') + hours(1)', 'datetime(2020,1,1,1,0,0) - datetime(2020,1,1)'};
for i = 1:numel(fm)
    fprintf('CHK|fm%d|%s|exact\n', i, run_row(sprintf('x = %s; r = [strjoin(cellstr(string(x)), '','') '' / '' x.Format];', fm{i})));
end

% --- lt, lf: a time on the left of a table ----------------------------------------------------------------------
pre = ['t1 = table([1;2;3], [4;5;6], ''VariableNames'', {''x'', ''y''}); ' ...
       'tt = timetable(seconds([1;2;3]), [1;2;3], ''VariableNames'', {''x''}); ' ...
       'tdur = table(seconds([1;2;3]), [4;5;6], ''VariableNames'', {''d'', ''y''}); ' ...
       'tc = table([1;2;3], categorical({''a'';''b'';''a''}), ''VariableNames'', {''x'', ''c''}); ' ...
       'tdt = table(datetime(2020,1,[1;2;3]), ''VariableNames'', {''t''}); ' ...
       'tcd = table(calmonths([1;2;3]), ''VariableNames'', {''m''}); ' ...
       'ts = table({''a'';''b'';''c''}, ''VariableNames'', {''s''}); ' ...
       'du = seconds(1); dt = datetime(2020, 1, 1); cd = calmonths(1); ca = categorical({''a''}); '];
tleft = {'du', 'du'; 'dt', 'dt'; 'cd', 'cd'; 'duv', 'seconds([1;2;3])'; 'dtv', 'datetime(2020,1,[1;2;3])'};
tright = {'t1', 't1'; 'tt', 'tt'; 'tdur', 'tdur'; 'tdt', 'tdt'};
tops = {'plus', '+'; 'minus', '-'; 'times', '.*'; 'mtimes', '*'; 'rdivide', './'; 'mrdivide', '/'; ...
       'ldivide', '.\'; 'mldivide', '\'; 'power', '.^'; 'mpower', '^'; 'eq', '=='; 'ne', '~='; 'lt', '<'; ...
       'ge', '>='; 'and', '&'; 'or', '|'};
for i = 1:size(tleft, 1)
    for j = 1:size(tright, 1)
        for k = 1:size(tops, 1)
            fprintf('CHK|lt_%s_%s_%s|%s|exact\n', tleft{i, 1}, tright{j, 1}, tops{k, 1}, ...
                run_row([pre sprintf('r = %s %s %s;', tleft{i, 2}, tops{k, 2}, tright{j, 2})]));
        end
    end
end
% Left: bitand (R2025b's operandsNotNumeric) and kron's timetable name.
funs = {'max', 'min', 'atan2', 'atan2d', 'pow2', 'nthroot', 'realpow', 'rem', 'mod', 'hypot', 'xor', 'plus', ...
        'eq', 'lt', 'round', 'power', 'times', 'rdivide', 'minus', 'and', 'ne', 'ldivide', 'idivide'};
for i = 1:size(tleft, 1)
    for j = 1:2
        for k = 1:numel(funs)
            fprintf('CHK|lf_%s_%s_%s|%s|exact\n', tleft{i, 1}, tright{j, 1}, funs{k}, ...
                run_row([pre sprintf('r = %s(%s, %s);', funs{k}, tleft{i, 2}, tright{j, 2})]));
        end
    end
end
% Left: [du, t1]'s InvalidConcatenation, max(du, [], t1), mean(dt, t1); a table of durations plus a number
% (ADR 0064 refuses a duration plus a plain number, so the variable's plus refuses it here).
rows = {
    'ca_min', 'r = min(ca, t1);'
    'ca_max', 'r = max(ca, t1);'
    'ca_lt', 'r = ca < t1;'
    'ca_xor', 'r = xor(ca, t1);'
    'ca_round', 'r = round(ca, t1);'
    'du_max3', 'r = max(du, t1, ''omitnan'');'
    'du_sum', 'r = sum(du, t1);'
    'cd_plus_tt', 'r = cd + tt;'
    'du_plus_tc', 'r = du + tc;'
    'du_eq_ts', 'r = du == ts;'
    'dt_eq_tdt', 'r = dt == tdt;'
    'du_lt_tdur', 'r = du < tdur;'
    'dt_minus_tdt', 'r = dt - tdt;'
    'du_plus_tdur', 'r = du + tdur;'
    't1_plus_du', 'r = t1 + du;'
    'tdur_plus_du', 'r = tdur + du;'
    'tdt_minus_dt', 'r = tdt - dt;'
    'tdur_eq_du', 'r = tdur == du;'
    'tcd_plus_cd', 'r = tcd + cd;'
    'tdt_plus_cd', 'r = tdt + cd;'
};
for i = 1:size(rows, 1)
    fprintf('CHK|lr_%s|%s|exact\n', rows{i, 1}, run_row([pre rows{i, 2}]));
end

% --- vf, va: a variable's own function -------------------------------------------------------------------------
vfuns = {'sin', 'cos', 'tan', 'exp', 'log', 'sqrt', 'sinpi', 'cospi', 'log2', 'sind', 'asin', 'atan', 'tanh', ...
         'expm1', 'log1p', 'not'};
vvars = {'tc', 'tdur', 'tdt', 'tcd', 'ts', 't1'};
for i = 1:numel(vfuns)
    for j = 1:numel(vvars)
        fprintf('CHK|vf_%s_%s|%s|exact\n', vfuns{i}, vvars{j}, run_row([pre sprintf('r = %s(%s);', vfuns{i}, vvars{j})], 15));
    end
end
alone = {'categorical({''a'';''b''})', 'seconds([1;2])', 'datetime(2020,1,[1;2])', 'calmonths([1;2])', '{''a'';''b''}'};
for i = 1:numel(vfuns)
    for j = 1:numel(alone)
        fprintf('CHK|va_%s_%d|%s|exact\n', vfuns{i}, j, run_row(sprintf('r = %s(%s);', vfuns{i}, alone{j})));
    end
end

% --- u, b, op: the floating verbs and not over every non-number ---------------------------------------------------
% Left: realsqrt, reallog and nextpow2 (R2025b's mustBeReal and mixed refusals); gammaln and psi of a string.
names = {'sqrt', 'exp', 'expm1', 'pow2', 'log', 'log2', 'log10', 'log1p', ...
    'sin', 'cos', 'tan', 'sec', 'csc', 'cot', 'asin', 'acos', 'atan', 'asec', 'acsc', 'acot', ...
    'sinh', 'cosh', 'tanh', 'sech', 'csch', 'coth', 'asinh', 'acosh', 'atanh', 'asech', 'acsch', 'acoth', ...
    'sind', 'cosd', 'tand', 'secd', 'cscd', 'cotd', 'asind', 'acosd', 'atand', 'asecd', 'acscd', 'acotd', ...
    'sinpi', 'cospi', 'gamma', 'gammaln', 'psi', 'erf', 'erfc', 'erfinv', 'erfcinv', 'erfcx', 'not'};
two = {'hypot', 'atan2', 'atan2d', 'beta', 'betaln', 'pow2'};
vals = {'ca', 'categorical({''a'';''b''})'; 'du', 'seconds([1;2])'; 'dt', 'datetime(2020,1,[1;2])'; ...
    'cd', 'calmonths([1;2])'; 'ce', '{''a'';''b''}'; 'cn', '{1;2}'; 'st', 'struct(''a'', 1)'; 'str', '["a";"b"]'};
for i = 1:numel(names)
    for j = 1:size(vals, 1)
        if any(strcmp(names{i}, {'gammaln', 'psi'})) && strcmp(vals{j, 1}, 'str')
            continue
        end
        fprintf('CHK|u_%s_%s|%s|exact\n', names{i}, vals{j, 1}, run_row(sprintf('r = %s(%s);', names{i}, vals{j, 2})));
    end
end
for i = 1:numel(two)
    for j = 1:size(vals, 1)
        fprintf('CHK|b1_%s_%s|%s|exact\n', two{i}, vals{j, 1}, run_row(sprintf('r = %s(%s, 1);', two{i}, vals{j, 2})));
        fprintf('CHK|b2_%s_%s|%s|exact\n', two{i}, vals{j, 1}, run_row(sprintf('r = %s(1, %s);', two{i}, vals{j, 2})));
    end
end
for j = 1:size(vals, 1)
    fprintf('CHK|op_not_%s|%s|exact\n', vals{j, 1}, run_row(sprintf('x = %s; r = ~x;', vals{j, 2})));
end

% --- spi, sp: sinpi and cospi ------------------------------------------------------------------------------------
% Written to 15 places: R2025b's kernel and the correctly rounded value here can differ in the last bit.
xs = [0 -0 0.25 0.5 0.75 1 1.5 2 -0.5 -1 -1.5 2.5 3 1e15+0.5 1e16 2^53 -2^53 1/3 0.1 -0.1 Inf -Inf NaN ...
      1e-300 123.456 -7.25 4.5 5.5 0.125 2^52+1 -(2^52+1) 2^52+0.5 1e300 0.4999999999999999 0.2 0.3 0.7];
for k = 1:numel(xs)
    s = sinpi(xs(k)); c = cospi(xs(k));
    fprintf('CHK|spi%d|%s %s %s %s|exact\n', k, mat2str(s, 15), mat2str(1/s, 15), mat2str(c, 15), mat2str(1/c, 15));
end
rows = {
    'sp_single', 'r = sinpi(single([0.5 1 0.25]));'
    'cp_single', 'r = cospi(single([0.5 1 0.25]));'
    'sp_int', 'r = sinpi(int8(1));'
    'sp_cx', 'r = sinpi(1i);'
    'sp_lg', 'r = sinpi(true);'
    'sp_ch', 'r = sinpi(''a'');'
    'sp_mat', 'r = sinpi([0.5 1; 1.5 2]);'
    'sp_empty', 'r = sinpi(zeros(0, 3));'
    'sp_sparse', 'r = sinpi(sparse([0 0.5]));'
    'cp_sparse', 'r = cospi(sparse([0 0.5]));'
    'sp_two', 'r = sinpi(1, 2);'
    'sp_none', 'r = sinpi();'
    'sp_tab', 'r = sinpi(t1);'
    'cp_tab', 'r = cospi(t1);'
    'sp_du', 'r = sinpi(du);'
    'sp_str', 'r = sinpi("a");'
    'sp_cell', 'r = sinpi({1});'
    'cp_cx', 'r = cospi(2+1i);'
    'sp_cx2', 'r = sinpi(0.5+2i);'
    'cp_int', 'r = cospi(uint8(2));'
    'tc_sin', 'r = sin(tc);'
};
for i = 1:size(rows, 1)
    fprintf('CHK|%s|%s|exact\n', rows{i, 1}, run_row([pre rows{i, 2}], 15));
end

function out = run_row(code__, places__)
if nargin < 2
    places__ = 15;
end
lastwarn('', '');
try
    eval(code__);
    out = describe(r, places__);
catch err__
    out = sprintf('ERR %s / %s', err__.identifier, strrep(err__.message, newline, ' / '));
    if ~isempty(err__.cause)
        c__ = err__.cause{1};
        out = sprintf('%s CAUSE %s / %s', out, c__.identifier, strrep(c__.message, newline, ' / '));
    end
end
[~, wid__] = lastwarn;
if ~isempty(wid__)
    out = sprintf('%s  WARN %s', out, wid__);
end
out = strrep(out, '|', '!');
end

function s = describe(v, places)
c = class(v);
z = mat2str(size(v));
if istable(v) || istimetable(v)
    vn = v.Properties.VariableNames;
    parts = cell(1, numel(vn));
    for q = 1:numel(vn)
        parts{q} = describe(v.(vn{q}), places);
    end
    s = sprintf('%s %s [%s] : %s', c, z, strjoin(vn, ','), strjoin(parts, ' ; '));
elseif iscell(v)
    s = sprintf('%s %s', c, z);
elseif isdatetime(v)
    s = sprintf('%s %s ms=%s tz=%s', c, z, mat2str(milliseconds(v - datetime(2000, 1, 1, 'TimeZone', v.TimeZone)), 15), v.TimeZone);
elseif isduration(v)
    s = sprintf('%s %s ms=%s', c, z, mat2str(milliseconds(v), 15));
elseif iscategorical(v) || iscalendarduration(v)
    s = sprintf('%s %s [%s]', c, z, strjoin(cellstr(string(v(:)')), ','));
elseif ischar(v)
    s = sprintf('%s %s ''%s''', c, z, v(:)');
elseif isnumeric(v) || islogical(v)
    if issparse(v)
        c = ['sparse ' c];
        v = full(v);
    end
    s = [c ' ' z ' ' mat2str(v, places)];
else
    s = [c ' ' z];
end
end
