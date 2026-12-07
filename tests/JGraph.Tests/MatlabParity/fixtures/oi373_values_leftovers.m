% record: -noFigureWindows
% Open item 373 (ADR 0410): the values leftovers after ADR 0402. A literal's separators - [;], [,], {;}, a
% leading or doubled separator, a line break after a comma - read as R2025b reads them (ps, pn); two commas in
% a row and a line break inside brace indexing are parse errors in both (pe, printed without the wording);
% T.Row = [] and T.Properties.RowNames = ... set or remove a table's row names in R2025b's order of checks
% (tr, rw, rp, rn); an empty string, time or categorical written into a char array is char's empty of it, so
% strings(0) is 0-by-0-by-0 there, and an empty char row written into a string, time or categorical is one
% empty text (ez, cs); strings and char of N-D empty string arrays (cs); subsasgn and setfield with empties
% (sa). Each row runs in a fresh workspace of a function's eval and prints r (class, size, value) or the error.

nl = newline;

% --- ps, pn: a literal's separators --------------------------------------------------------------------------
rows = {
    'ps1', 'r = [;];'
    'ps2', 'r = [,];'
    'ps3', 'r = [;;];'
    'ps4', 'r = [,;];'
    'ps5', 'r = [;,];'
    'ps6', 'r = [ ; ];'
    'ps7', 'r = [ , ];'
    'ps8', 'r = [1;];'
    'ps9', 'r = [;1];'
    'ps10', 'r = [,1];'
    'ps11', 'r = [1,];'
    'ps13', 'r = [1;;2];'
    'ps14', 'r = {;};'
    'ps15', 'r = {,};'
    'ps16', 'r = {;;};'
    'ps17', 'r = {;1};'
    'ps18', 'r = {,1};'
    'ps19', ['r = [' nl ';' nl '];']
    'ps20', ['r = [' nl ',' nl '];']
    'ps21', 'r = [;1;2];'
    'ps22', 'r = [1 2;;3 4];'
    'ps23', 'r = [1;,2];'
    'ps25', 'r = [;,;];'
    'ps26', 'r = [1, ;2];'
    'ps27', 'r = [[;] 1];'
    'ps28', 'r = [;]'';'
    'ps29', 'r = {1;;2};'
    'ps30', 'r = {;,};'
    'ps31', 'r = {,;};'
    'ps32', 'r = [ ;; ];'
    'ps33', ['r = [;' nl '];']
    'ps34', ['r = [' nl ';];']
    'ps35', 'r = [1 ; ; 2];'
    'ps36', 'r = [;;1];'
    'ps37', 'r = [1;;];'
    'ps38', 'r = [1;2;];'
    'ps39', 'r = [;,1];'
    'ps40', 'r = [1,;];'
    'ps41', 'r = class([;]);'
    'ps42', 'r = {1,;2};'
    'ps43', 'r = [{;} {1}];'
    'ps44', 'r = [[,], 2];'
    'ps45', ['r = [1' nl nl '2];']
    'ps46', ['r = [' nl nl '];']
    'ps47', 'r = [,;,];'
    'ps48', 'r = [ ,1];'
    'ps50', 'r = {1 ,};'
    'ps51', 'r = [1 2 ;];'
    'ps52', 'x = 1:3; x(2) = [;]; r = x;'
    'ps53', 'x = 1:3; x(2) = [,]; r = x;'
    'ps54', 'x = 1:3; x(2) = [;;]; r = x;'
    'ps55', 'x = 1:3; x(2) = {;}; r = x;'
    'ps56', 'x = 1:3; x(2) = [ ; ]; r = x;'
    'ps57', 'x = {1,2}; x(2) = {;}; r = x;'
    'ps58', 'x = {1,2}; x(2) = {,}; r = x;'
    'pn1', ['r = [1,' nl '2];']
    'pn2', ['r = [1' nl ',2];']
    'pn3', ['r = [1;' nl ',2];']
    'pn4', ['r = [1,' nl ';2];']
    'pn5', ['r = {1,' nl '2};']
    'pn6', 'r = [1,;,2];'
    'pn8', ['r = [,' nl ',];']
    'pn9', ['r = [1,...' nl '2];']
    'pn10', ['r = [1 ...' nl ' 2];']
    'pn11', ['r = [...' nl ';];']
    'pn12', ['r = [;...' nl '1];']
    'pn13', 'r = [1 ,; 2];'
    'pn14', ['r = [1' nl nl ',2];']
    'pn15', 'r = [1;2,];'
    'pn16', 'r = [1,2;,];'
    'pn17', 'r = [, 1, 2];'
    'pn18', 'r = [; 1 2; 3 4];'
    'pn19', 'r = {, ''a''};'
    'pn21', 'r = [1;,;2];'
    'pn22', ['r = [' nl ',1];']
    'pn23', 'r = [1,2,;3,4];'
    'pn24', 'r = size([;]);'
    'pn25', 'r = size({;});'
    'pn26', ['r = [ ...' nl ' ];']
    'pn27', ['r = {''a'',' nl '''b''};']
    'pn28', ['r = [1, 2,' nl '3, 4];']
    'pn29', ['r = [1, 2, ...' nl '3, 4];']
    'pn30', ['r = [1, 2, % note' nl '3, 4];']
    'pn31', ['r = [1, 2; % note' nl '3, 4];']
};
for i = 1:size(rows, 1)
    fprintf('CHK|%s|%s|exact\n', rows{i, 1}, run_row(rows{i, 2}));
end

% --- pe: parse errors in both engines (the wording is each engine's own) ------------------------------------
rows = {
    'pe1', 'r = [1,,2];'
    'pe2', 'r = [,,];'
    'pe3', 'r = [1 , , 2];'
    'pe4', 'r = [1;,,2];'
    'pe5', 'r = [,,1];'
    'pe6', ['c = {1 2; 3 4}; r = c{1,' nl '2};']
    'pe7', ['c = {1 2; 3 4}; r = c{1' nl ',2};']
    'pe8', ['c = {1 2; 3 4}; r = c{1;' nl '2};']
    'pe9', ['c = {1 2; 3 4}; c{1,' nl '2} = 5; r = c{1, 2};']
};
for i = 1:size(rows, 1)
    fprintf('CHK|%s|%s|exact\n', rows{i, 1}, run_parse(rows{i, 2}));
end

% --- tr: a table's row names written through T.Row and T.Properties.RowNames ---------------------------------
mk = 't = table([1;2], ''RowNames'', {''a'';''b''}); ';
rows = {
    'tr1', [mk 't.Row = []; r = t;']
    'tr2', [mk 't.Properties.RowNames = {}; r = t;']
    'tr3', [mk 't.Properties.RowNames = []; r = t;']
    'tr4', [mk 't.Row = {}; r = t;']
    'tr5', [mk 't.Row = cell(0, 1); r = t;']
    'tr6', [mk 't.Row = ''''; r = t;']
    'tr7', [mk 't.Row = strings(0); r = t;']
    'tr8', [mk 't.Row = zeros(0, 1); r = t;']
    'tr9', [mk 't.Row = zeros(1, 0); r = t;']
    'tr10', 't = table([1;2]); t.Row = []; r = t;'
    'tr11', 't = table([1;2]); t.Properties.RowNames = {}; r = t;'
    'tr12', [mk 't.Properties.DimensionNames{1} = ''Name''; t.Name = []; r = t;']
    'tr13', [mk 't.Properties.DimensionNames{1} = ''Name''; t.Row = []; r = t;']
    'tr14', [mk 'E = []; t.Row = E; r = t;']
    'tr15', [mk 't.Row = ""; r = t;']
    'tr16', [mk 't.Properties.RowNames = ''''; r = t;']
    'tr17', [mk 't.Properties.RowNames = cell(1, 0); r = t;']
    'tr18', [mk 't = setfield(t, ''Row'', []); r = t;']
    'tr19', [mk 't.Row = [;]; r = t;']
    'tr20', [mk 't.Row(1) = []; r = t;']
    'tr21', [mk 't.Row{1} = ''z''; r = t;']
    'tr22', 't = table(zeros(0, 1), ''RowNames'', {}); t.Row = []; r = t;'
    'tr23', [mk 't.Row = zeros(0); r = t;']
    'tr24', [mk 't.Properties.RowNames = zeros(0, 0); r = t;']
    'tr25', [mk 't.Properties.RowNames = strings(0); r = t;']
    'tr26', 'tt = timetable(seconds([1;2]), [1;2]); tt.Time = []; r = tt;'
    'tr27', [mk 't.Row = {''c''; ''d''}; r = t;']
    'tr28', [mk 'r = t([], :);']
    'tr29', [mk 't.Row = ['''']; r = t;']
    'tr30', [mk 't.Row = ([]); r = t;']
    'tr31', [mk 't.Row(1) = ''z''; r = t;']
    'tr32', [mk 't.Row(1) = {''z''}; r = t;']
    'tr33', [mk 't.Row{3} = ''z''; r = t;']
    'tr34', [mk 't.Row{1} = ''b''; r = t;']
    'tr35', [mk 't.Row{1} = []; r = t;']
    'tr36', [mk 't.Row = {'' a''; ''b ''}; r = t;']
    'tr37', 't = table([1;2]); t.Row{1} = ''z''; r = t;'
    'tr38', [mk 't.Row{2} = ''''; r = t;']
    'tr39', [mk 't.Row(2) = {''q''}; r = t;']
    'tr40', [mk 't.Row(:) = {''p''; ''q''}; r = t;']
    'tr41', [mk 't.Row = ["a" "b"]; r = t;']
    'tr42', [mk 't.Row = {''a''; ''b''}''; r = t;']
    'tr43', [mk 't.Row = {''x'' ''y''; ''z'' ''w''}; r = t;']
    'tr44', 't = table; t.Row = {''x''; ''y''}; r = t;'
    'tr45', 't = table([1;2], [3;4]); t = setfield(t, ''Var1'', []); r = t;'
    'tr46', 't = table([1;2], [3;4]); r = subsasgn(t, substruct(''.'', ''Var1''), []);'
    'tr47', [mk 'r = subsasgn(t, substruct(''.'', ''Row''), []);']
};
for i = 1:size(rows, 1)
    fprintf('CHK|%s|%s|exact\n', rows{i, 1}, run_row(rows{i, 2}));
end

% the same values through T.Row (rw), T.Properties.RowNames (rp) and T.Row on a table without names (rn)
vals = {
    'c01', 'cell(0, 1)'
    'c10', 'cell(1, 0)'
    's10', 'strings(1, 0)'
    's01', 'strings(0, 1)'
    'dup', '{''a''; ''a''}'
    'emp', '{''a''; ''''}'
    'row', '{''a'', ''b''}'
    'str', '["a"; "b"]'
    'num', '[1; 2]'
    'cnum', '{1; 2}'
    'chr', '''ab'''
    'one', '{''a''}'
    'three', '{''a''; ''b''; ''c''}'
    'ok', '{''x''; ''y''}'
    'sms', '["x"; missing]'
    'c00', 'cell(0, 0)'
    'sp', '{'' ''; ''b''}'
    'chm', '[''ab''; ''cd'']'
    'cat', 'categorical({''a''; ''b''})'
    'lit', '[]'
    'dq', '""'
};
for i = 1:size(vals, 1)
    fprintf('CHK|rw_%s|%s|exact\n', vals{i, 1}, run_row([mk 't.Row = ' vals{i, 2} '; r = t;']));
    fprintf('CHK|rp_%s|%s|exact\n', vals{i, 1}, run_row([mk 't.Properties.RowNames = ' vals{i, 2} '; r = t;']));
    fprintf('CHK|rn_%s|%s|exact\n', vals{i, 1}, run_row(['t = table([1;2]); t.Row = ' vals{i, 2} '; r = t;']));
end

% --- ez, cs: empty sizes written into char, string, time and categorical arrays ------------------------------
rows = {
    'ez1', 'r = strings(0);'
    'ez2', 'x = ''abc''; x(1, 2) = strings(0); r = x;'
    'ez3', 'x = ''abc''; x(2) = strings(0); r = x;'
    'ez4', 'x = ''abc''; x(1, :) = strings(0); r = x;'
    'ez5', 'x = ''abc''; x(:, 2) = strings(0); r = x;'
    'ez6', 'x = ["a" "b" "c"]; x(2) = char(zeros(1, 0)); r = x;'
    'ez7', 'x = ["a" "b" "c"]; x(1, 2) = char(zeros(1, 0)); r = x;'
    'ez8', 'x = seconds(1:3); x(2) = char(zeros(1, 0)); r = x;'
    'ez9', 'x = seconds(1:3); x(1, 2) = char(zeros(1, 0)); r = x;'
    'ez10', 'x = ''abc''; x(1, 2) = seconds([]); r = x;'
    'ez11', 'x = ''abc''; x(2) = seconds([]); r = x;'
    'ez12', 'x = ''abc''; x(1, 2) = false(0); r = x;'
    'ez13', 'x = ''abc''; x(2) = false(0); r = x;'
    'ez14', 'x = ''abc''; x(1, 2) = zeros(0); r = x;'
    'ez15', 'x = ''abc''; x(1, 2) = char(zeros(1, 0)); r = x;'
    'ez16', 'x = ''abc''; x(1, 2) = char(zeros(0, 0)); r = x;'
    'ez17', 'x = ''abc''; x(1, 2) = int8([]); r = x;'
    'ez18', 'x = ''abc''; x(1, 2) = {}; r = x;'
    'ez19', 'x = ["a" "b" "c"]; x(2) = char(zeros(0, 0)); r = x;'
    'ez20', 'x = ["a" "b" "c"]; x(2) = zeros(1, 0); r = x;'
    'ez21', 'x = seconds(1:3); x(2) = char(zeros(0, 0)); r = x;'
    'ez22', 'x = seconds(1:3); x(2) = zeros(1, 0); r = x;'
    'ez23', 'x = ''abc''; x(1, 2) = strings(0, 1); r = x;'
    'ez24', 'x = ''abc''; x(1, 2) = strings(1, 0); r = x;'
    'ez25', 'x = 1:3; x(1, 2) = strings(0); r = x;'
    'ez26', 'x = 1:3; x(1, 2) = seconds([]); r = x;'
    'ez27', 'x = 1:3; x(1, 2) = false(0); r = x;'
    'ez28', 'x = ''abc''; x(1, 2) = seconds(zeros(1, 0)); r = x;'
    'ez29', 'x = ''abc''; x(1, 2) = false(1, 0); r = x;'
    'ez30', 'x = ''abc''; x(1, 2) = ""; r = x;'
    'ez31', 'x = ''abc''; x(1, 2) = datetime.empty; r = x;'
    'ez32', 'x = ''abc''; x(1, 2) = categorical([]); r = x;'
    'ez33', 'x = ["a" "b" "c"]; x(2) = char(zeros(2, 0)); r = x;'
    'ez34', 'x = ["a" "b" "c"]; x(2:3) = char(zeros(1, 0)); r = x;'
    'ez35', 'x = seconds(1:3); x(2:3) = char(zeros(1, 0)); r = x;'
    'ez36', 'x = days(1:3); x(2) = char(zeros(1, 0)); r = x;'
    'ez37', 'x = ["a" "b" "c"]; x(:) = char(zeros(1, 0)); r = x;'
    'ez38', 'x = "abc"; x(1) = char(zeros(1, 0)); r = x;'
    'ez39', 'x = ''abc''; x(1, 2) = true(0); r = x;'
    'ez40', 'x = ''abc''; x(3, 2) = seconds([]); r = x;'
    'ez41', 'x = ''abc''; x(1, 2) = strings(0, 0, 0); r = x;'
    'ez42', 'x = ''abc''; x(1, 2) = zeros(0, 0, 0); r = x;'
    'ez43', 'x = 1:3; x(1, 2) = strings(0, 0); r = x;'
    'ez44', 'x = ''abc''; x(1, 1:2) = strings(0); r = x;'
    'cs1', 'r = size(char(strings(0)));'
    'cs2', 'r = size(char(strings(1, 0)));'
    'cs3', 'r = size(char(strings(0, 1)));'
    'cs4', 'r = size(char(strings(0, 0, 0)));'
    'cs5', 'r = size(char(""));'
    'cs6', 'r = size(char(strings(2, 0)));'
    'cs7', 'r = size(char(seconds([])));'
    'cs8', 'r = size(char(seconds(zeros(1, 0))));'
    'cs9', 'r = size(char(datetime.empty));'
    'cs10', 'r = size(strings(0, 0, 0));'
    'cs11', 'r = size(strings(2, 3, 0));'
    'cs12', 'r = size(strings([0 0 0]));'
    'cs13', 'x = ''abc''; x(1, 2) = strings(2, 0); r = x;'
    'cs14', 'x = ''abc''; x(1, 2) = strings(0, 2); r = x;'
    'cs16', 'x = ''abc''; x(1, 2) = "z"; r = x;'
    'cs18', 'x = ''abc''; x(1, 2:3) = "zz"; r = x;'
    'cs21', 'x = ''abc''; x(2) = "z"; r = x;'
    'cs22', 'x = ''abc''; x(2) = seconds(1); r = x;'
    'cs24', 'x = ''abc''; x(1, 2:3) = strings(0); r = x;'
    'cs25', 'x = ''abc''; x(1, 2) = strings(1, 1, 0); r = x;'
    'cs26', 'x = [''ab''; ''cd'']; x(1, :) = strings(0); r = x;'
    'cs27', 'x = ''abc''; x(1, 2) = seconds(zeros(0, 1)); r = x;'
    'cs28', 'x = ''abc''; x(1, 2) = seconds(zeros(2, 0)); r = x;'
    'cs29', 'x = ''abc''; x(1, 2) = days([]); r = x;'
    'cs30', 'x = ''abc''; x(1, 2) = calmonths([]); r = x;'
    'cs31', 'r = size(char(strings(0, 3)));'
    'cs32', 'r = size(char(strings(3, 0)));'
    'cs33', 'x = ''abc''; x(:, :) = strings(0); r = x;'
    'cs35', 'x = ''abc''; x(1, 2, 1) = strings(0); r = x;'
    'cs36', 'x = ''abc''; x(1, 2) = string(zeros(0, 1)); r = x;'
    'cs37', 'x = seconds(1:3); x(1, 2) = char(zeros(1, 0)); r = x;'
    'cs38', 'x = datetime(2020, 1, 1:3); x(2) = char(zeros(1, 0)); r = x;'
    'cs39', 'x = categorical({''a'' ''b''}); x(2) = char(zeros(1, 0)); r = x;'
    'cs40', 'x = {1, 2}; x(2) = char(zeros(1, 0)); r = x;'
    'cs41', 'x = ["a" "b"]; x(2) = blanks(0); r = x;'
    'cs42', 'x = ["a" "b"]; x{2} = char(zeros(1, 0)); r = x;'
    'cs43', 'x = 1:3; x(2) = char(zeros(1, 0)); r = x;'
    'cs44', 'x = calmonths(1:3); x(2) = char(zeros(1, 0)); r = x;'
    'cs45', 'x = ["a" "b"]; x(3) = char(zeros(1, 0)); r = x;'
    'cs46', 'x = seconds(1:2); x(4) = char(zeros(0, 0)); r = x;'
    'cs47', 'x = calmonths(1:3); x(2) = ''''; r = x;'
    'cs48', 'x = calmonths(1:3); Q = ''''; x(2) = Q; r = x;'
    'cs49', 'x = ["a" "b"]; x{2} = ''''; r = x;'
    'cs50', 'x = categorical({''a'' ''b''}); Q = ''''; x(2) = Q; r = x;'
    'cs51', 'x = categorical({''a'' ''b''}); x(1, 2) = char(zeros(1, 0)); r = x;'
    'cs52', 'x = ["a" "b"]; x{1, 2} = char(zeros(0, 0)); r = x;'
    'cs53', 'x = []; x(1) = seconds([]); r = x;'
    'cs54', 'x = []; x(1) = seconds(1); r = x;'
};
for i = 1:size(rows, 1)
    fprintf('CHK|%s|%s|exact\n', rows{i, 1}, run_row(rows{i, 2}));
end

% --- sa: subsasgn with an empty right-hand side --------------------------------------------------------------
rows = {
    'sa3', 'x = seconds(1:3); r = subsasgn(x, substruct(''()'', {2}), seconds([]));'
    'sa7', 'x = 1:3; r = subsasgn(x, substruct(''()'', {2}), false(0));'
    'sa8', 'x = 1:3; r = subsasgn(x, substruct(''()'', {2}), strings(0));'
    'sa10', 'x = 1:3; r = subsasgn(x, substruct(''()'', {2}), {});'
    'sa11', 'x = 1:3; r = subsasgn(x, substruct(''()'', {2}), single([]));'
    'sa20', 'x = 1:3; x(2) = seconds([]); r = x;'
};
for i = 1:size(rows, 1)
    fprintf('CHK|%s|%s|exact\n', rows{i, 1}, run_row(rows{i, 2}));
end

% R2025b sends subsasgn(x, s, v) of a duration v to the duration class's own subsasgn, which reads x as a
% duration and fails on a dot index of it, an empty v or not; JGraph writes v into x as the statement
% x(2) = v would (ADR 0410).
fprintf('CHK|sa1|%s|div=ADR0410\n', run_row('x = 1:3; r = subsasgn(x, substruct(''()'', {2}), seconds([]));'));
fprintf('CHK|sa2|%s|div=ADR0410\n', run_row('x = 1:3; r = subsasgn(x, substruct(''()'', {2}), seconds(1));'));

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
out = strrep(out, '|', '!');
end

function out = run_parse(code__)
try
    eval(code__);
    out = describe(r);
catch err__
    if isempty(err__.identifier) || startsWith(err__.identifier, 'MATLAB:m_')
        out = 'parse error';
    else
        out = sprintf('ERR %s / %s', err__.identifier, strrep(err__.message, newline, ' / '));
    end
end
out = strrep(out, '|', '!');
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
    if istable(v)
        rn = sprintf('%s %s', mat2str(size(v.Properties.RowNames)), flat(v.Properties.RowNames));
    else
        rn = describe(v.Properties.RowTimes);
    end
    s = sprintf('%s %s [%s] dims=%s rows=%s : %s', c, z, strjoin(vn, ','), strjoin(v.Properties.DimensionNames, ','), rn, strjoin(parts, ' ; '));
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
