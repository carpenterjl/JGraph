% record: -noFigureWindows
% Open item 366 (ADR 0402): the values and time leftovers after ADR 0392. Which paren writes delete - only the
% literal [] (and ([]), [[]]) or '' (and ['']) on the right, never a value that is empty - over a matrix of
% containers, right-hand sides and subscripts (dl); struct fields, odd literals, subsasgn, setfield and deal
% (sf, lt, vr, q, sa, ob); x(:) = v of a time or categorical v with no x (tm); a time against an integer,
% a single, a logical or a char, every operator, both orders (op); huge and tiny datetime years (dy, yr, ym,
% yb); a table's dot reads and deletes of a name it does not have (tl, td). Each row runs in a fresh workspace
% of a function's eval and prints r (class, size, value) or the error.

% --- dl: the deletion matrix ---------------------------------------------------------------------------------
targets = {
    'num', 'x = 1:3;'
    'mat', 'x = [1 2 3; 4 5 6];'
    'chr', 'x = ''abc'';'
    'cel', 'x = {1, 2, 3};'
    'sct', 'x = struct(''a'', {1, 2, 3});'
    'str', 'x = ["a" "b" "c"];'
    'i8', 'x = int8(1:3);'
    'lg', 'x = true(1, 3);'
    'dur', 'x = seconds(1:3);'
    'sc', 'x = 5;'
    'emp', 'x = [];'
};
rhs = {
    'e', '[]'
    'q', ''''''
    'dq', '""'
    'z00', 'zeros(0, 0)'
    'z10', 'zeros(1, 0)'
    'z01', 'zeros(0, 1)'
    'i8', 'int8([])'
    'sg', 'single([])'
    'f0', 'false(0)'
    'c0', '{}'
    'st0', 'struct([])'
    'ch00', 'char(zeros(0, 0))'
    'ev', 'E'
    'eq', 'Q'
    'pe', '([])'
    'ee', '[[]]'
    'ec', '[[], []]'
};
subs = {
    'l2', '(2)'
    'col', '(:)'
    'emp', '([])'
    'r2', '(2, :)'
    'c2', '(:, 2)'
    'lgc', '(logical([0 1 0]))'
    'oor', '(5)'
    'z', '(0)'
    'end', '(end)'
    'b', '(1, 2)'
    'cc', '(:, :)'
    'v13', '([1 3])'
    'r1', '(1, :)'
};
% R2025b's own oddities, left (ADR 0402): false(0) into a char row by two subscripts.
skip = {'chr_f0_r2'};
for i = 1:size(targets, 1)
    for j = 1:size(rhs, 1)
        for k = 1:size(subs, 1)
            key = sprintf('dl_%s_%s_%s', targets{i, 1}, rhs{j, 1}, subs{k, 1});
            if any(strcmp(key(4:end), skip))
                continue
            end
            code = sprintf('E = []; Q = ''''; %s x%s = %s; r = x;', targets{i, 2}, subs{k, 2}, rhs{j, 2});
            fprintf('CHK|%s|%s|exact\n', key, run_row(code));
        end
    end
end

% --- rows ----------------------------------------------------------------------------------------------------
rows = {
    'sf1', 's.a = 1; s.a(3) = []; r = s;'
    'sf2', 's = struct(''a'', []); s.a(3) = []; r = s;'
    'sf3', 's.a = 1:3; s.a(2) = []; r = s;'
    'sf4', 's.a = 1:3; s.a(5) = []; r = s;'
    'sf5', 's.a = 1:3; s.a(2) = zeros(0, 0); r = s;'
    'sf6', 's.a = 1:3; s.a(2) = ''''; r = s;'
    'sf7', 's.a = ''abc''; s.a(2) = []; r = s;'
    'sf8', 's.a = {1, 2}; s.a(3) = []; r = s;'
    'sf9', 's.a.b = 1:3; s.a.b(4) = []; r = s;'
    'sf10', 's(2).a = 1:3; s(2).a(4) = []; r = s;'
    'sf11', 's.a = 1:3; s.a(:) = []; r = s;'
    'sf12', 's.a = [1 2; 3 4]; s.a(3, :) = []; r = s;'
    'sf13', 's.a = [1 2; 3 4]; s.a(1, 2) = []; r = s;'
    'sf14', 's.a = 1:3; s.a(0) = []; r = s;'
    'sf15', 's.a = 1:3; s.a(int8(2)) = []; r = s;'
    'sf16', 's.a = 5; s.a(1) = []; r = s;'
    'sf17', 's.a = 1:3; E = []; s.a(2) = E; r = s;'
    'sf18', 'c = {1:3}; c{1}(5) = []; r = c;'
    'sf19', 'c = {1:3}; c{1}(2) = int8([]); r = c;'
    'sf20', 's.a = int8(1:3); s.a(4) = []; r = s;'
    'sf21', 's.a = true; s.a(2) = []; r = s;'
    'sf22', 's.a = "x"; s.a(2) = []; r = s;'
    'sf23', 's.a = {}; s.a(1) = []; r = s;'
    'lt3', 'x = 1:3; x(2) = ['''']; r = x;'
    'lt4', 'x = 1:3; x(2) = [''''  '''']; r = x;'
    'lt5', 'x = 1:3; x(2) = (''''); r = x;'
    'lt6', 'x = 1:3; x(2) = [ ]; r = x;'
    'lt7', 'x = 1:3; x(2) = ((([]))); r = x;'
    'lt8', 'x = 1:3; x(2) = [[[]]]; r = x;'
    'lt9', 'x = 1:3; x(2) = [[]; []]; r = x;'
    'lt10', 'x = 1:3; x(2) = [[] []]; r = x;'
    'lt11', 'x = 1:3; x(2) = [] + []; r = x;'
    'lt12', 'x = 1:3; x(2) = []''; r = x;'
    'lt13', 'x = 1:3; x(2) = {}; r = x;'
    'lt14', 'x = {1, 2, 3}; x(2) = {}; r = x;'
    'lt15', 'x = 1:3; x(2) = zeros(0); r = x;'
    'lt16', 'x = 1:3; x(2) = ""; r = x;'
    'lt17', 'x = "abc"; x(2) = []; r = x;'
    'lt18', 'x = "abc"; x(1) = []; r = x;'
    'vr1', 'x = 1:3; r = subsasgn(x, substruct(''()'', {2}), []);'
    'vr2', 'x = 1:3; r = subsasgn(x, substruct(''()'', {2}), zeros(0, 0));'
    'vr3', 'x = 1:3; r = subsasgn(x, substruct(''()'', {2}), int8([]));'
    'vr4', 'x = 1:3; r = subsasgn(x, substruct(''()'', {2}), '''');'
    'vr5', 'x = 1:3; [x(2), y] = deal([], 1); r = x;'
    'vr6', 'x = 1:3; [x(2)] = deal([]); r = x;'
    'vr7', 'x = 1:3; x(2) = deal([]); r = x;'
    'vr8', 's.a = 1:3; s = setfield(s, ''a'', {2}, []); r = s;'
    'vr9', 'x = 1:3; x(2) = []; x(2) = []; r = x;'
    'vr10', 'x = 1:5; x([2 2]) = []; r = x;'
    'vr11', 'x = 1:5; x([1 1 5]) = []; r = x;'
    'vr12', 'x = 1:3; x(true) = []; r = x;'
    'vr13', 'x = 1:3; x(logical([1 0 0 1])) = []; r = x;'
    'vr14', 'x = 1:3; x(logical([1 0 0 0])) = []; r = x;'
    'vr15', 'x = 1:3; x(2.5) = []; r = x;'
    'vr16', 'x = 1:3; x(-1) = []; r = x;'
    'vr17', 'x = 1:3; x(:, 4) = []; r = x;'
    'vr18', 'x = 1:3; x(1, 1, 2) = []; r = x;'
    'vr19', 'x = 1:3; x(1, :, 1) = []; r = x;'
    'vr20', 'x = ones(2, 2, 2); x(:, :, 3) = []; r = x;'
    'vr21', 'x = ones(2, 2, 2); x(:, :, 2) = []; r = x;'
    'vr22', 'x = 1:3; x(:, [1 4]) = []; r = x;'
    'vr23', 'x = 1:3; x([]) = zeros(0, 0); r = x;'
    'vr24', 'x = 1:3; x([]) = int8([]); r = x;'
    'vr25', 'x = 1:3; x(:) = zeros(0, 0); r = x;'
    'vr26', 'x = 1:3; x(logical([0 0 0])) = zeros(1, 0); r = x;'
    'vr27', 'x = 1:3; x(:, :) = zeros(0, 0); r = x;'
    'vr28', 'x = {1, 2, 3}; x{2} = []; r = x;'
    'vr29', 'x = sparse(1:3); x(2) = []; r = full(x);'
    'vr30', 'x = sparse(1:3); x(2) = zeros(0, 0); r = full(x);'
    'vr31', 'x = sparse(1:3); x(5) = []; r = full(x);'
    'vr32', 'x = categorical({''a'', ''b'', ''c''}); x(2) = []; r = x;'
    'vr33', 'x = categorical({''a'', ''b'', ''c''}); x(2) = zeros(0, 0); r = x;'
    'vr34', 'x = categorical({''a'', ''b'', ''c''}); x(5) = []; r = x;'
    'vr35', 'x = datetime(2020, 1, 1:3); x(2) = []; r = x;'
    'vr36', 'x = datetime(2020, 1, 1:3); x(2) = zeros(0, 0); r = x;'
    'vr37', 'x = datetime(2020, 1, 1:3); x(5) = []; r = x;'
    'vr38', 'x = datetime(2020, 1, 1:3); x(2) = ''''; r = x;'
    'vr39', 'x = seconds(1:3); x(5) = []; r = x;'
    'vr40', 'x = table((1:3)''); x(2, :) = []; r = size(x);'
    'vr41', 'x = table((1:3)''); x(5, :) = []; r = size(x);'
    'vr42', 'x = table((1:3)''); x(2, :) = zeros(0, 0); r = size(x);'
    'vr43', 'x = table((1:3)''); x.Var1(2) = []; r = x;'
    'vr44', 'x = calmonths(1:3); x(2) = []; r = x;'
    'vr45', 'x = calmonths(1:3); x(5) = []; r = x;'
    'vr46', 'x = calmonths(1:3); x(2) = zeros(0, 0); r = x;'
    'vr47', 'x = 1:3; x(2) = single([]); r = x;'
    'vr48', 'x = 1i * (1:3); x(2) = zeros(0, 0); r = x;'
    'vr49', 'x = 1i * (1:3); x(5) = []; r = x;'
    'vr50', 'x = int8(1:3); x(5) = []; r = x;'
    'vr51', 'x = ''abc''; x(5) = []; r = x;'
    'vr52', 'x = {1, 2, 3}; x(5) = []; r = x;'
    'vr53', 'x = struct(''a'', {1, 2, 3}); x(5) = []; r = x;'
    'vr54', 'x = ["a" "b" "c"]; x(5) = []; r = x;'
    'vr55', 'x = 1:3; x(2, 2) = []; r = x;'
    'vr56', 'x = 1:3; x(1, 5) = []; r = x;'
    'vr57', 'x = 1:3; x(1, [2 5]) = []; r = x;'
    'vr58', 'x = [1 2; 3 4]; x(5) = []; r = x;'
    'vr59', 'x = [1 2; 3 4]; x(:, 3) = []; r = x;'
    'vr60', 'x = [1 2; 3 4]; x(3, :) = []; r = x;'
    'q1', 'x = calmonths(1:3); x(2) = ''''; r = x;'
    'q2', 'x = categorical({''a'', ''b'', ''c''}); x(2) = ''''; r = x;'
    'q3', 'x = table((1:3)''); x(2, :) = ''''; r = size(x);'
    'q4', 'x = datetime(2020, 1, 1:3); x(2) = ['''']; r = x;'
    'q5', 'x = ["a" "b" "c"]; x(2) = ['''']; r = x;'
    'q6', 'x = seconds(1:3); x(:) = ''''; r = x;'
    'q7', 'x = ["a" "b" "c"]; x(:) = ''''; r = x;'
    'q8', 'x = sparse(1:3); x(2) = ''''; r = full(x);'
    'q9', 'x = {1, 2, 3}; x(2) = ['''']; r = x;'
    'q10', 'x = 1:3; x(2) = [[]]; r = x;'
    'q11', 'x = 1:3; x(2) = [[''''] ]; r = x;'
    'q12', 'c = {1:3}; c{1}(2) = ''''; r = c;'
    'q13', 's.a = 1:3; s.a(2) = ''''; r = s;'
    'q14', 's(2).a = 1:3; s(2).a(2) = ''''; r = s(2).a;'
    'q15', 'x = int8(1:3); x(2) = ''''; r = x;'
    'q16', 'x = ["a" "b" "c"]; x(5) = ''''; r = x;'
    'q17', 'x = seconds(1:3); x(5) = ''''; r = x;'
    'q18', 'x = 1:3; x(5) = ''''; r = x;'
    'q19', 'x = categorical({''a'', ''b'', ''c''}); x(2) = []; r = x;'
    'q20', 'x = 1:3; x(:, :) = ''''; r = x;'
    'sa1', 'x = 1:3; r = subsasgn(x, substruct(''()'', {2}), false(0));'
    'sa2', 'x = 1:3; r = subsasgn(x, substruct(''()'', {2}), single([]));'
    'sa3', 'x = 1:3; r = subsasgn(x, substruct(''()'', {2}), zeros(1, 0));'
    'sa4', 'x = 1:3; r = subsasgn(x, substruct(''()'', {2}), {});'
    'sa5', 'x = 1:3; r = subsasgn(x, substruct(''()'', {2}), char(zeros(0, 0)));'
    'sa6', 'x = ["a" "b"]; r = subsasgn(x, substruct(''()'', {2}), '''');'
    'sa7', 'x = ["a" "b"]; r = subsasgn(x, substruct(''()'', {2}), []);'
    'sa8', 'x = {1, 2}; r = subsasgn(x, substruct(''()'', {2}), []);'
    'sa9', 's.a = 1:3; r = subsasgn(s, substruct(''.'', ''a'', ''()'', {2}), []);'
    'sa10', 'x = 1:3; r = subsasgn(x, substruct(''()'', {5}), []);'
    'sa11', 'x = seconds(1:3); r = subsasgn(x, substruct(''()'', {2}), '''');'
    'sa13', 's.a = 1:3; r = setfield(s, ''a'', {2}, zeros(0, 0));'
    'sa14', 's.a = 1:3; r = setfield(s, ''a'', {2}, int8([]));'
    'sa15', 'x = 1:3; r = subsasgn(x, substruct(''()'', {2}), int8([]));'
    'sa16', 'x = 1:3; r = subsasgn(x, substruct(''()'', {2}), sparse([]));'
    'ob1', 'x = 1:3; x(2) = sparse([]); r = x;'
    'ob2', 'x = 1:3; E = []; x(2) = E; r = x;'
    'ob3', 'x = 1:3; x(2) = oi366_empty(); r = x;'
    'ob4', 'x = 1:3; for k = 1:1; x(2) = []; end; r = x;'
    'ob5', 'x = 1:3; y = 7; [x(2), y] = deal(zeros(0, 0), 1); r = x;'
    'ob6', 'x = {1, 2, 3}; [x{2}] = deal([]); r = x;'
    'ob7', 'x = struct(''a'', {1, 2}); x(2) = []; r = x;'
    'ob8', 'x = struct(''a'', {1, 2}); [x.a] = deal([]); r = x;'
    'tm1', 'x(:) = seconds(1); r = x;'
    'tm2', 'x(:) = seconds([1 2]); r = x;'
    'tm3', 'x(:) = datetime(2020, 1, 1); r = x;'
    'tm4', 'x(:) = calmonths(1); r = x;'
    'tm5', 'x(:) = categorical({''a''}); r = x;'
    'tm6', 'x(:) = seconds([1; 2]); r = x;'
    'tm7', 's.a(:) = seconds(1); r = s;'
    'tm8', 'x(:) = minutes(zeros(0, 3)); r = x;'
    'tm9', 'x(:) = seconds(ones(2)); r = x;'
    'tm10', 'x(:) = hours(2); r = class(x);'
    'tm11', 'x(:) = days([]); r = x;'
    'dy1', 'r = datetime(1e10, 1, 1);'
    'dy2', 'r = datetime(-1e10, 1, 1);'
    'dy3', 'r = datetime(1e6, 1, 1);'
    'dy4', 'r = datetime(-1e6, 1, 1);'
    'dy5', 'r = datetime(1e7, 1, 1);'
    'dy6', 'r = datetime(5e6, 1, 1);'
    'dy7', 'r = datetime(1e15, 1, 1);'
    'dy8', 'r = datetime(1e20, 1, 1);'
    'dy9', 'r = datetime(1e300, 1, 1);'
    'dy10', 'r = datetime(-1e300, 1, 1);'
    'dy11', 'd = datetime(1e10, 1, 1); r = year(d);'
    'dy14', 'd = datetime(-1e10, 1, 1); r = year(d);'
    'dy15', 'd = datetime(1e7, 6, 15); r = [year(d) month(d) day(d)];'
    'dy16', 'd = datetime(2020, 1e10, 1); r = d;'
    'dy17', 'd = datetime(2020, 1, 1e12); r = d;'
    'dy18', 'd = datetime(2020, 1, 1, 1e15, 0, 0); r = d;'
    'dy19', 'd = datetime(1e10, 1, 1); r = d + days(1);'
    'dy21', 'd = datetime(4.1e6, 1, 1); r = d;'
    'dy22', 'd = datetime(3.9e6, 1, 1); r = d;'
    'dy23', 'd = datetime(-3.9e6, 1, 1); r = d;'
    'dy24', 'd = datetime(1e10, 1, 1); r = string(d);'
    'dy25', 'd = datetime(1e10, 1, 1, ''Format'', ''yyyy-MM-dd''); r = d;'
    'dy26', 'd = datetime(1e9, 1, 1); r = d;'
    'dy27', 'd = datetime(2.5e8, 1, 1); r = d;'
    'dy28', 'd = datetime(1e8, 1, 1); r = d;'
    'dy31', 'd = datetime(1e10, 1, 1); r = isnat(d);'
    'dy32', 'd = datetime([1e10 2020], 1, 1); r = d;'
    'dy33', 'd = datetime(-1e10, 1, 1); r = d;'
    'dy35', 'd = datetime(1e10, 1, 1); r = d == d;'
    'dy36', 'r = datetime(2020, 120001, 1);'
    'dy37', 'r = datetime(2020, 13e6, 1);'
    'dy38', 'r = datetime(2020, -1e10, 1);'
    'dy39', 'r = datetime(2020, 1, -1e12);'
    'dy40', 'r = datetime(1e10, 1, 1) > datetime(9e9, 1, 1);'
    'dy41', 'r = datetime(1e7, 1, 1, ''Format'', ''MMM'');'
    'dy42', 'r = datetime(5e5, 3, 4, ''Format'', ''dd/MM/yyyy HH:mm'');'
    'dy43', 'r = datetime(144683, 1, 1);'
    'dy44', 'r = datetime(144684, 1, 1);'
    'dy45', 'r = datetime(-140743, 1, 1);'
    'dy46', 'r = datetime(-140744, 1, 1);'
    'dy47', 'r = datetime(150000, 1, 1, ''TimeZone'', ''UTC'');'
    'dy48', 'r = year(datetime(1e7, 1, 1) + calyears(5));'
    'dy49', 'r = datetime(1e7, 6, 15) - datetime(1e7, 1, 1);'
    'dy50', 'r = datetime(2147483647, 1, 1);'
    'tl1', 't = table(1); f = repmat(''a'', 1, 2049); r = t.(f);'
    'tl2', 't = table(1); f = repmat(''a'', 1, 64); r = t.(f);'
    'tl3', 't = table(1); r = t.nosuch;'
    'tl5', 't = timetable(seconds(1), 1); f = repmat(''a'', 1, 2049); r = t.(f);'
    'tl6', 't = table(1); f = repmat(''a'', 1, 2049); r = t.(f)(1);'
    'tl7', 't = table(1, ''DimensionNames'', {''R'', ''V''}); r = t.Variables;'
    'tl8', 't = table(1, ''DimensionNames'', {''Row'', ''V''}); r = t.Variables;'
    'tl9', 't = table(1, ''DimensionNames'', {''R'', ''Variables''}); r = t.Variables;'
    'tl10', 't = table(1); t.Properties.DimensionNames = {''R'', ''V''}; r = t.Variables;'
    'tl11', 't = table(1, ''DimensionNames'', {''R'', ''V''}); r = t.V;'
    'tl12', 't = table(1, ''DimensionNames'', {''R'', ''V''}); t.Variables = 2; r = t;'
    'tl13', 't = timetable(seconds(1), 1); t.Properties.DimensionNames = {''T'', ''V''}; r = t.Variables;'
    'tl14', 't = table(1, ''DimensionNames'', {''R'', ''V''}); r = t.R;'
    'tl15', 't = table(1); f = repmat(''a'', 1, 2049); r = isfield(t, f);'
    'tl16', 't = table(1); r = t.(''Var1 '');'
    'tl17', 't = table(1); f = repmat(''a'', 1, 2049); t.(f) = [];'
    'tl18', 't = table(1); r = t.("Var2");'
    'tl19', 't = table(1); f = repmat(''a'', 1, 2049); r = t{1, f};'
    'tl20', 't = table(1); f = repmat(''a'', 1, 2049); r = t(:, f);'
    'td1', 't = table(1); t.x = []; r = t;'
    'td2', 't = table(1); t.x = zeros(0); r = t;'
    'td3', 't = table(1); e = []; t.x = e; r = t;'
    'td4', 't = table([1;2]); t.Var1 = zeros(0); r = t;'
    'td5', 't = table([1;2]); e = []; t.Var1 = e; r = t;'
    'td6', 't = table([1;2]); t.Var1 = []; r = t;'
    'td7', 't = table([1;2]); t.x = ''''; r = t;'
    'td8', 't = timetable(seconds([1;2]), [1;2]); t.x = []; r = t;'
    'td9', 't = table(1, ''DimensionNames'', {''R'', ''V''}); t.Variables = []; r = t;'
    'td11', 't = table(1); t.(''Var 1'') = []; r = t;'
    'td12', 's.t = table(1); s.t.x = []; r = s.t;'
    'td13', 't = table(1); r = t.Row;'
    'td14', 't = table(1); r = t.Properties.RowNames;'
};
for i = 1:size(rows, 1)
    fprintf('CHK|%s|%s|exact\n', rows{i, 1}, run_row(rows{i, 2}));
end

% --- op: a time against an integer, a single, a logical or a char ----------------------------------------------
times = {
    'dt', 'datetime(2020, 1, 1)'
    'du', 'seconds(3)'
    'cd', 'calmonths(3)'
};
others = {
    'i8', 'int8(2)'
    'u16', 'uint16(2)'
    'sg', 'single(2)'
    'lg', 'true'
    'ch', '''a'''
    'i8v', 'int8([1 2])'
};
ops = {'plus', '+'; 'minus', '-'; 'mtimes', '*'; 'times', '.*'; 'mrdivide', '/'; 'rdivide', './';
       'mldivide', '\'; 'ldivide', '.\'; 'mpower', '^'; 'power', '.^'; 'eq', '=='; 'lt', '<'; 'ne', '~='};
% Left (ADR 0402): a logical added to or compared with a duration (ADR 0064 refuses a plain number there),
% a logical dividend of a duration, a datetime or a duration against text it parses.
opskip = {'du_lg_plus', 'lg_du_plus', 'du_lg_minus', 'lg_du_minus', 'du_lg_lt', 'lg_du_lt', 'du_lg_eq', 'lg_du_eq', ...
    'du_lg_ne', 'lg_du_ne', 'lg_du_mldivide', 'lg_du_ldivide', ...
    'dt_ch_plus', 'ch_dt_plus', 'dt_ch_minus', 'ch_dt_minus', 'dt_ch_eq', 'ch_dt_eq', 'dt_ch_lt', 'ch_dt_lt', ...
    'dt_ch_ne', 'ch_dt_ne', 'du_ch_eq', 'ch_du_eq', 'du_ch_lt', 'ch_du_lt', 'du_ch_ne', 'ch_du_ne'};
for i = 1:size(times, 1)
    for j = 1:size(others, 1)
        for k = 1:size(ops, 1)
            key = sprintf('%s_%s_%s', times{i, 1}, others{j, 1}, ops{k, 1});
            if ~any(strcmp(key, opskip))
                fprintf('CHK|op_%s|%s|exact\n', key, run_row(sprintf('r = %s %s %s;', times{i, 2}, ops{k, 2}, others{j, 2})));
            end
            key = sprintf('%s_%s_%s', others{j, 1}, times{i, 1}, ops{k, 1});
            if ~any(strcmp(key, opskip))
                fprintf('CHK|op_%s|%s|exact\n', key, run_row(sprintf('r = %s %s %s;', others{j, 2}, ops{k, 2}, times{i, 2})));
            end
        end
    end
end

% --- yr: huge and tiny years, displayed and read ---------------------------------------------------------------
ys = [9999 10000 99999 100000 262143 262144 300000 999999 1000000 1234567 4000001 99999999 999999999 ...
      2147483648 4294967296 9999999999 1e10 12345678901 1e12 1e16 1e20 1e100 1e297 1e298 1e299 ...
      -1 -9999 -10000 -99999 -100000 -999999 -1000000 -1234567 -99999999 -1e10 -1e12 -1e20 -1e298];
for k = 1:numel(ys)
    y = ys(k);
    try
        d = datetime(y, 6, 15, 12, 30, 45);
        parts = {char(string(d)), mat2str(year(d), 12), char(string(datetime(y, 6, 15, 'Format', 'yyyy-MM-dd'))), ...
            mat2str(datenum(datetime(y, 1, 1)), 12), char(string(datetime(y, 1, 1) + days(1))), mat2str(isinf(d)), ...
            char(string(datetime(y, 1, 1, 'Format', 'dd-MMM-uuuu')))};
        if abs(y) < 1e9
            parts{end + 1} = mat2str([month(d) day(d) hour(d) minute(d)]);
        end
        out = strjoin(parts, ' ! ');
    catch err__
        out = sprintf('ERR %s / %s', err__.identifier, err__.message);
    end
    fprintf('CHK|yr%d|%s|exact\n', k, out);
end

function out = run_row(code__)
lastwarn('', '');
try
    eval(code__);
    out = describe(r);
catch err__
    out = sprintf('ERR %s / %s', err__.identifier, strrep(err__.message, newline, ' / '));
end
[~, wid__] = lastwarn;
if ~isempty(wid__)
    out = sprintf('%s  WARN %s', out, wid__);
end
out = strrep(out, repmat('a', 1, 2049), '<2049>');
out = strrep(out, '|', '!');
end

function e = oi366_empty()
e = [];
end

function s = describe(v)
c = class(v);
z = mat2str(size(v));
if istable(v) || istimetable(v)
    vn = v.Properties.VariableNames;
    parts = cell(1, numel(vn));
    for q = 1:numel(vn)
        parts{q} = describe(v.(vn{q}));
    end
    s = sprintf('%s %s [%s] dims=%s : %s', c, z, strjoin(vn, ','), strjoin(v.Properties.DimensionNames, ','), strjoin(parts, ' ; '));
elseif isstruct(v)
    f = fieldnames(v);
    if isempty(v)
        s = sprintf('%s %s {%s}', c, z, strjoin(f', ','));
    else
        parts = cell(1, numel(v));
        for q = 1:numel(v)
            parts{q} = flat(v(q));
        end
        s = sprintf('%s %s {%s} %s', c, z, strjoin(f', ','), strjoin(parts, ' ; '));
    end
elseif iscell(v)
    parts = cellfun(@flat, v(:)', 'UniformOutput', false);
    s = sprintf('%s %s {%s}', c, z, strjoin(parts, ','));
elseif isdatetime(v) || isduration(v) || iscategorical(v) || iscalendarduration(v)
    if isempty(v)
        s = sprintf('%s %s []', c, z);
    else
        s = sprintf('%s %s [%s]', c, z, strjoin(cellstr(string(v(:)')), ','));
    end
elseif ischar(v) && size(v, 1) > 1
    s = sprintf('%s %s %s', c, z, strjoin(arrayfun(@(q) flat(v(q, :)), 1:size(v, 1), 'UniformOutput', false), '/'));
else
    s = sprintf('%s %s %s', c, z, flat(v));
end
end

function s = flat(v)
if isstruct(v) && ~isscalar(v)
    s = sprintf('<struct %s {%s}>', mat2str(size(v)), strjoin(fieldnames(v)', ','));
elseif isstruct(v)
    f = fieldnames(v);
    parts = cell(1, numel(f));
    for q = 1:numel(f)
        parts{q} = [f{q} '=' flat(v.(f{q}))];
    end
    s = ['<' strjoin(parts, ',') '>'];
elseif ischar(v) && size(v, 1) > 1
    s = sprintf('<char %s>', mat2str(size(v)));
elseif ischar(v)
    s = ['''' v ''''];
elseif isstring(v)
    if any(ismissing(v))
        s = '<missing>';
    else
        s = ['"' char(strjoin(v, '","')) '"'];
    end
elseif iscell(v)
    s = ['{' strjoin(cellfun(@flat, v(:)', 'UniformOutput', false), ',') '}'];
elseif isnumeric(v) || islogical(v)
    s = [class(v) ':' mat2str(v, 10)];
elseif isdatetime(v) || isduration(v) || iscategorical(v) || iscalendarduration(v)
    s = ['<' class(v) ' ' strjoin(cellstr(string(v(:)')), ',') '>'];
else
    s = ['<' class(v) ' ' mat2str(size(v)) '>'];
end
end
